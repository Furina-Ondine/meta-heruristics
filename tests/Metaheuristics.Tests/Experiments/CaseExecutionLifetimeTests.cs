using System.Reflection;
using System.Runtime.CompilerServices;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>验证文件输出前后的结果所有权和统计样本释放。</summary>
public sealed class CaseExecutionLifetimeTests
{
    /// <summary>Case 保持存活时，已提交的完整 run 数据仍可回收；汇总后统计样本也释放。</summary>
    [Xunit.Fact]
    public void CaseRetainsOnlyStatisticsAndReleasesSamplesAfterSummary()
    {
        var root = Path.Combine(Path.GetTempPath(), $"meta-lifetime-{Guid.NewGuid():N}");
        try
        {
            var item = new ExperimentCase<object>("lifetime", new object(), 2, static (_, _) => Setup());
            var group = new RunGroupPlan(0, item, 0, [0, 1], [1, 2]);
            using var output = CsvExperimentOutput.Prepare([item], new ExperimentOutputOption(ExperimentOutputType.Csv, root), 1);
            var execution = new CaseExecution(item, [group], output.Cases[0]);
            execution.GroupStarted();
            execution.EnsureDimension(1);
            var transient = SubmitRuns(execution, group);
            Collect();
            Xunit.Assert.All(transient, static reference => Xunit.Assert.False(reference.IsAlive));

            var samples = CaptureSampleReferences(execution);
            Xunit.Assert.Equal(2, samples.Length);
            Xunit.Assert.All(samples, static reference => Xunit.Assert.True(reference.IsAlive));
            execution.Complete();
            Collect();
            Xunit.Assert.All(samples, static reference => Xunit.Assert.False(reference.IsAlive));
            var summary = Xunit.Assert.Single(CsvTestData.Read(Path.Combine(output.OutputTarget, "case-lifetime", "summary.csv")));
            Xunit.Assert.Equal("1", summary["succeeded_count"]);
            Xunit.Assert.Equal("1", summary["failed_count"]);
            Xunit.Assert.Equal("1", summary["objective_sample_count"]);
            GC.KeepAlive(execution);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] SubmitRuns(CaseExecution execution, RunGroupPlan group)
    {
        var setup = Setup();
        var summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, 1);
        var position = ((FixedOptimizer)setup.Optimizer).Position;
        var failure = new InvalidOperationException("calculation failed");
        var references = new[] { new WeakReference(summary), new WeakReference(summary.Trace), new WeakReference(position), new WeakReference(failure) };
        execution.Record(group, 0, ExperimentExecutionStatus.Succeeded, summary, position, null);
        execution.Record(group, 1, ExperimentExecutionStatus.Failed, null, default, failure);
        return references;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CaptureSampleReferences(CaseExecution execution)
        => typeof(CaseExecution).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(field => field.GetValue(execution))
            .Where(static value => value is IEnumerable<RunMetrics> or IEnumerable<double>)
            .Select(static value => new WeakReference(value)).ToArray();

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static ExperimentGroupSetup Setup() => new(
        new ContinuousProblem(1, new CoordinateObjective(), CandidateRepairs.DoNothing),
        new FixedOptimizer(), new OptimizationRunOptions(StoppingConditions.MaxIterations(0))
        {
            Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
        });

    private sealed class CoordinateObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class FixedOptimizer : IOptimizer
    {
        internal double[] Position { get; } = [7];
        public ReadOnlySpan<double> BestPosition => Position;
        public Evaluation BestEvaluation { get; private set; }
        public void ResetForRun(OptimizationRunContext context) => BestEvaluation = context.Evaluate(Position);
        public void Advance() { }
    }
}
