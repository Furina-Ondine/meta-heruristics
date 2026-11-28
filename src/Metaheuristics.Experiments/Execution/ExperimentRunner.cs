using System.Text;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Output;

namespace Anastasya.Metaheuristics.Experiments.Execution;

/// <summary>
/// 规划并有界并发执行多个实验 Case，将每次运行及 Case 汇总写入文件。
/// </summary>
public static class ExperimentRunner
{
    /// <summary>
    /// 在新建批次目录中逐 run 保存明细，并在每个 Case 完成时保存汇总。
    /// </summary>
    /// <param name="experiment">包含至少一个 Case 的实验定义。</param>
    /// <param name="options">必需输出、全局并发度和共享 seed 配置。</param>
    /// <param name="cancellationToken">用于停止投放新 Group 并协作取消正在求解的令牌。</param>
    /// <returns>在明细、汇总及文件关闭完成后结束的任务。协作取消时补齐尚未开始的记录，任务正常完成。</returns>
    /// <remarks>
    /// Runner 在启动工厂前准备批次输出及条件列。明细与汇总各自缓冲，执行中可见的进度可能不同。
    /// 工厂或求解失败由文件中的状态和错误字段报告。输出准备或保存失败会使任务失败，即使调用方已请求取消。
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="experiment"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</exception>
    /// <exception cref="ArgumentOutOfRangeException">全局并发度不是正数，或汇总统计选择含有未定义的位。</exception>
    /// <exception cref="ArgumentException">显式 seed 数量不足，输出路径或批次标识无效，或条件名与保留列名冲突。</exception>
    /// <exception cref="IOException">输出位置已被占用，或准备、保存或关闭文件失败。</exception>
    /// <exception cref="UnauthorizedAccessException">调用方没有创建目录或写入结果文件所需的权限。</exception>
    public static async Task RunAsync(
        ExperimentDefinition experiment,
        ExperimentExecutionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(experiment);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.GlobalMaxConcurrency);

        var cases = experiment.Cases;
        var seeds = ResolveSeeds(options, cases.Max(static experimentCase => experimentCase.Repetitions));
        var groups = CreatePlans(cases, seeds, cancellationToken);
        var caseStates = cases.Select(experimentCase => new CaseState(experimentCase.Repetitions, options.Output.SummaryMetrics)).ToArray();
        var nextOffsets = new int[groups.Length];

        var output = await ExperimentCsvOutput.CreateAsync(cases, options.Output).ConfigureAwait(false);
        await using (output.ConfigureAwait(false))
        {
            // 单独处理调用方令牌，避免循环将同时发生的保存故障报告为取消。
            await Parallel.ForEachAsync(
                PendingGroups(groups.Length, cancellationToken),
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = options.GlobalMaxConcurrency,
                    TaskScheduler = TaskScheduler.Default,
                },
                async (index, loopToken) =>
                {
                    var group = groups[index];
                    nextOffsets[index] = await ExecuteGroupAsync(
                        group, cases[group.CaseIndex], caseStates[group.CaseIndex], output, loopToken).ConfigureAwait(false);
                }).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                // 各 Group 退出后，其独占的游标才交给 Runner 补齐未开始的 repetition。
                var row = new StringBuilder();
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    await WriteRemainingAsync(output, row, group, caseStates[group.CaseIndex], nextOffsets[index], ExperimentStatus.NotStarted)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private static IEnumerable<int> PendingGroups(int count, CancellationToken cancellationToken)
    {
        for (var index = 0; index < count && !cancellationToken.IsCancellationRequested; index++)
        {
            yield return index;
        }
    }

    private static async Task<int> ExecuteGroupAsync(
        ExperimentGroupContext group,
        ExperimentCase experimentCase,
        CaseState state,
        ExperimentCsvOutput output,
        CancellationToken loopToken)
    {
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(group.CancellationToken, loopToken);
        var stop = linkedCancellation.Token;
        var row = new StringBuilder();
        ExperimentGroupSetup? setup = null;
        var nextOffset = 0;

        while (nextOffset < group.RepetitionCount && !stop.IsCancellationRequested)
        {
            if (setup is null)
            {
                setup = TryCreateSetup(experimentCase, group, state, nextOffset == 0, stop, out var error);
                if (setup is null)
                {
                    if (error is null)
                    {
                        return nextOffset;
                    }

                    await WriteRemainingAsync(output, row, group, state, nextOffset, ExperimentStatus.Failed, error)
                        .ConfigureAwait(false);
                    return group.RepetitionCount;
                }
            }

            var status = await ExecuteRunAsync(output, row, group, state, setup, nextOffset, stop).ConfigureAwait(false);
            if (status is null)
            {
                break;
            }

            nextOffset++;
            if (status == ExperimentStatus.Canceled)
            {
                break;
            }

            if (status == ExperimentStatus.Failed)
            {
                setup = null;
            }
        }

        return nextOffset;
    }

    private static ExperimentGroupSetup? TryCreateSetup(
        ExperimentCase experimentCase,
        ExperimentGroupContext group,
        CaseState state,
        bool firstAttempt,
        CancellationToken stop,
        out Exception? error)
    {
        error = null;
        if (firstAttempt)
        {
            // 进入首次工厂便算启动，工厂取消时据此区分未调度的 Case。
            state.MarkStarted();
        }

        try
        {
            var setup = experimentCase.CreateGroup(group);
            ArgumentNullException.ThrowIfNull(setup.RunOptions.Trace);
            state.ValidateDimension(setup.Problem.Dimension);
            return stop.IsCancellationRequested ? null : setup;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            error = exception;
            return null;
        }
    }

    private static async Task<ExperimentStatus?> ExecuteRunAsync(
        ExperimentCsvOutput output,
        StringBuilder row,
        ExperimentGroupContext group,
        CaseState state,
        ExperimentGroupSetup setup,
        int offset,
        CancellationToken stop)
    {
        OptimizationRunSummary? summary = null;
        ReadOnlySpan<double> position = default;
        Exception? error = null;
        var status = ExperimentStatus.Succeeded;
        try
        {
            summary = Solve(setup, state, group.Seeds[offset], stop, out position);
        }
        catch (Exception exception)
        {
            status = ExperimentStatus.Failed;
            if (exception is OperationCanceledException)
            {
                var stopped = stop.IsCancellationRequested;
                if (group.CancellationToken.IsCancellationRequested)
                {
                    status = ExperimentStatus.Canceled;
                }
                else if (stopped)
                {
                    // 仅循环停止时，另一个 Group 已发生保存故障，当前 run 无需提交取消记录。
                    return null;
                }
            }

            error = exception;
        }

        // 保存放在计算的 catch 之外，且不能打断既定的取消收尾。
        await output.WriteRunAsync(row, group, offset, status, summary, error, position).ConfigureAwait(false);
        await RecordAsync(output, row, group.CaseIndex, state, status, summary).ConfigureAwait(false);
        return status;
    }

    private static OptimizationRunSummary Solve(
        ExperimentGroupSetup setup,
        CaseState state,
        ulong seed,
        CancellationToken stop,
        out ReadOnlySpan<double> position)
    {
        OptimizationRunSummary summary;
        state.EnterRun();
        try
        {
            summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, seed, stop);
        }
        finally
        {
            state.ExitRun();
        }

        // 在 Group 下一次 Reset 前消费借用位置，位置长度检查归入当前 run 的计算失败边界。
        var bestPosition = setup.Optimizer.BestPosition;
        if (bestPosition.Length != setup.Problem.Dimension)
        {
            throw new InvalidOperationException("The best position length must match the problem dimension.");
        }

        position = bestPosition;
        return summary;
    }

    private static async Task WriteRemainingAsync(
        ExperimentCsvOutput output,
        StringBuilder row,
        ExperimentGroupContext group,
        CaseState state,
        int offset,
        ExperimentStatus status,
        Exception? error = null)
    {
        for (; offset < group.RepetitionCount; offset++)
        {
            await output.WriteRunAsync(row, group, offset, status, error: error).ConfigureAwait(false);
            await RecordAsync(output, row, group.CaseIndex, state, status).ConfigureAwait(false);
        }
    }

    private static async Task RecordAsync(
        ExperimentCsvOutput output,
        StringBuilder row,
        int caseIndex,
        CaseState state,
        ExperimentStatus status,
        OptimizationRunSummary? summary = null)
    {
        if (state.Record(status, summary))
        {
            await output.WriteSummaryAsync(row, caseIndex, state, state.CalculateStatistics()).ConfigureAwait(false);
            state.ReleaseSamples();
        }
    }

    private static ExperimentGroupContext[] CreatePlans(
        IReadOnlyList<ExperimentCase> cases,
        ulong[] seeds,
        CancellationToken cancellationToken)
    {
        var maxGroups = cases.Max(static experimentCase => experimentCase.CaseMaxConcurrency);
        var groups = new ExperimentGroupContext[cases.Sum(static experimentCase => experimentCase.CaseMaxConcurrency)];
        var index = 0;
        for (var groupIndex = 0; groupIndex < maxGroups; groupIndex++)
        {
            for (var caseIndex = 0; caseIndex < cases.Count; caseIndex++)
            {
                var experimentCase = cases[caseIndex];
                var groupCount = experimentCase.CaseMaxConcurrency;
                if (groupIndex >= groupCount)
                {
                    continue;
                }

                var baseSize = experimentCase.Repetitions / groupCount;
                var remainder = experimentCase.Repetitions % groupCount;
                var first = (groupIndex * baseSize) + Math.Min(groupIndex, remainder);
                var count = baseSize + (groupIndex < remainder ? 1 : 0);
                groups[index++] = new ExperimentGroupContext(
                    caseIndex, experimentCase.Id, groupIndex, first, count, seeds, cancellationToken);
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
                throw new ArgumentException(
                    "The explicit seed list must cover the largest case repetition count.",
                    nameof(options));
            }

            return options.Seeds.Take(requiredCount).ToArray();
        }

        var seeds = new ulong[requiredCount];
        for (var repetitionIndex = 0; repetitionIndex < seeds.Length; repetitionIndex++)
        {
            seeds[repetitionIndex] = unchecked(options.BaseSeed + (ulong)repetitionIndex);
        }

        return seeds;
    }
}

internal enum ExperimentStatus
{
    Succeeded,
    Failed,
    Canceled,
    NotStarted,
}
