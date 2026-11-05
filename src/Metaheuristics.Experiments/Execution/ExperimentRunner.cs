using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Experiments.Execution;

/// <summary>规划并有界并发执行实验，将逐 run 明细和 Case 汇总保存到文件。</summary>
public static class ExperimentRunner
{
    /// <summary>执行并保存实验；协作取消后补齐未开始记录并排空输出。</summary>
    /// <param name="experiment">包含至少一个 Case 的实验定义。</param>
    /// <param name="options">必需的文件输出及并发、seed 配置。</param>
    /// <param name="cancellationToken">停止投放 Group 并协作取消优化，不取消文件收尾。</param>
    /// <returns>执行及保存收尾完成的任务；计算失败或协作取消的具体状态记录在文件中。</returns>
    /// <exception cref="ArgumentNullException">实验或执行配置为空。</exception>
    /// <exception cref="ArgumentOutOfRangeException">并发度不是正数。</exception>
    /// <exception cref="ArgumentException">seed 不足，或条件键为空白、重复或与固定列冲突。</exception>
    /// <exception cref="IOException">准备、写入或关闭文件失败；异常不改记为计算失败。</exception>
    /// <exception cref="UnauthorizedAccessException">输出目标不允许访问。</exception>
    /// <remarks>条件值在启动工厂前转换一次，转换异常直接传播。保存失败会协作停止其他工作并等待 Worker 退出。
    /// 任务正常完成不代表所有 run 成功；通过配置的输出根目录读取状态与结果。
    /// 仅保留 Case 统计所需标量直至该 Case 汇总写完，不累计已完成 run 的完整结果。</remarks>
    public static Task RunAsync(ExperimentDefinition experiment, ExperimentExecutionOptions options, CancellationToken cancellationToken = default)
        => RunAsync(experiment, options, CsvExperimentOutput.DefaultBufferCapacity, cancellationToken);

    internal static async Task RunAsync(ExperimentDefinition experiment, ExperimentExecutionOptions options, int outputBufferCapacity, CancellationToken cancellationToken, Func<string, FileMode, Stream>? openStream = null)
    {
        ArgumentNullException.ThrowIfNull(experiment);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.GlobalMaxConcurrency);
        var seeds = ResolveSeeds(options, experiment.Cases.Max(static item => item.Repetitions));
        var groups = CreatePlans(experiment.Cases, seeds);
        var caseGroups = experiment.Cases.Select(static item => new RunGroupPlan[item.RunGroupCount]).ToArray();
        foreach (var group in groups)
        {
            caseGroups[group.CaseIndex][group.GroupIndex] = group;
        }

        CsvExperimentOutput? output = null;
        CaseExecution[] cases = [];
        var failed = false;
        try
        {
            output = options.Output.OutputType switch
            {
                ExperimentOutputType.Csv => CsvExperimentOutput.Prepare(experiment.Cases, options.Output, options.GlobalMaxConcurrency, outputBufferCapacity, openStream),
                _ => throw new InvalidOperationException("No writer exists for the configured output type."),
            };
            cases = experiment.Cases.Select((item, index) => new CaseExecution(item, caseGroups[index], output.Cases[index])).ToArray();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (!stop.IsCancellationRequested)
            {
                using IEnumerator<RunGroupPlan> plans = groups.GetEnumerator();
                var planGate = new object();
                var workers = new Task[Math.Min(options.GlobalMaxConcurrency, groups.Count)];
                for (var index = 0; index < workers.Length; index++)
                {
                    workers[index] = Task.Run(() => RunWorker(plans, planGate, cases, stop), CancellationToken.None);
                }

                await Task.WhenAll(workers).ConfigureAwait(false);
            }

            foreach (var item in cases)
            {
                item.Complete();
            }
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            foreach (var item in cases)
            {
                item.ReleaseSamples();
            }

            try
            {
                output?.Dispose();
            }
            catch when (failed)
            {
                // 保留触发失败的异常，不用清理错误覆盖它。
            }
        }
    }

    private static void RunWorker(IEnumerator<RunGroupPlan> plans, object planGate, CaseExecution[] cases, CancellationTokenSource stop)
    {
        try
        {
            while (TryTakePlan(plans, planGate, stop.Token, out var plan))
            {
                var execution = cases[plan!.CaseIndex];
                ExecutePlan(plan, execution, stop.Token);
                execution.GroupCompleted();
            }
        }
        catch
        {
            try
            {
                stop.Cancel();
            }
            catch (AggregateException)
            {
                // 取消回调错误不能覆盖触发停止的基础设施异常。
            }

            throw;
        }
    }

    private static bool TryTakePlan(IEnumerator<RunGroupPlan> plans, object planGate, CancellationToken cancellationToken, out RunGroupPlan? plan)
    {
        lock (planGate)
        {
            if (cancellationToken.IsCancellationRequested || !plans.MoveNext())
            {
                plan = null;
                return false;
            }

            plan = plans.Current;
            return true;
        }
    }

    private static void ExecutePlan(RunGroupPlan plan, CaseExecution execution, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        execution.GroupStarted();
        ExperimentGroupSetup? setup = null;
        for (var offset = 0; offset < plan.RepetitionIndices.Length; offset++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (setup is null)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    setup = plan.Case.CreateGroup(new ExperimentGroupContext(plan.Case.Id, plan.GroupIndex, plan.RepetitionIndices, plan.Seeds, cancellationToken));
                    ArgumentNullException.ThrowIfNull(setup.RunOptions.Trace);
                    execution.EnsureDimension(setup.Problem.Dimension);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    for (var remaining = offset; remaining < plan.RepetitionIndices.Length; remaining++)
                    {
                        execution.Record(plan, remaining, ExperimentExecutionStatus.Failed, null, default, exception);
                    }

                    return;
                }
            }

            OptimizationRunSummary? summary = null;
            ReadOnlySpan<double> position = default;
            Exception? error = null;
            var status = ExperimentExecutionStatus.Succeeded;
            try
            {
                summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, plan.Seeds[offset], cancellationToken);
                position = setup.Optimizer.BestPosition;
                execution.EnsurePositionLength(position.Length);
            }
            catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
            {
                status = ExperimentExecutionStatus.Canceled;
                error = exception;
                summary = null;
                position = default;
            }
            catch (Exception exception)
            {
                status = ExperimentExecutionStatus.Failed;
                error = exception;
                summary = null;
                position = default;
                setup = null;
            }

            // 输出和累计在计算 catch 之外完成，I/O 失败不能触发算法重建。
            execution.Record(plan, offset, status, summary, position, error);
            if (status == ExperimentExecutionStatus.Canceled)
            {
                return;
            }
        }
    }

    private static List<RunGroupPlan> CreatePlans(IReadOnlyList<ExperimentCase> cases, ulong[] seeds)
    {
        var groups = new List<RunGroupPlan>(cases.Sum(static item => item.RunGroupCount));
        var maximumGroupCount = cases.Max(static item => item.RunGroupCount);
        for (var groupIndex = 0; groupIndex < maximumGroupCount; groupIndex++)
        {
            for (var caseIndex = 0; caseIndex < cases.Count; caseIndex++)
            {
                var item = cases[caseIndex];
                if (groupIndex >= item.RunGroupCount)
                {
                    continue;
                }

                var baseSize = item.Repetitions / item.RunGroupCount;
                var remainder = item.Repetitions % item.RunGroupCount;
                var size = baseSize + (groupIndex < remainder ? 1 : 0);
                var start = (groupIndex * baseSize) + Math.Min(groupIndex, remainder);
                var indices = new int[size];
                var groupSeeds = new ulong[size];
                for (var offset = 0; offset < size; offset++)
                {
                    indices[offset] = start + offset;
                    groupSeeds[offset] = seeds[start + offset];
                }

                groups.Add(new RunGroupPlan(caseIndex, item, groupIndex, indices, groupSeeds));
            }
        }

        return groups;
    }

    private static ulong[] ResolveSeeds(ExperimentExecutionOptions options, int requiredCount)
    {
        if (options.Seeds is not null)
        {
            if (options.Seeds.Count < requiredCount)
            {
                throw new ArgumentException("The explicit seed list must cover the largest case repetition count.", nameof(options));
            }

            return options.Seeds.Take(requiredCount).ToArray();
        }

        var seeds = new ulong[requiredCount];
        for (var index = 0; index < seeds.Length; index++)
        {
            seeds[index] = unchecked(options.BaseSeed + (ulong)index);
        }

        return seeds;
    }
}
