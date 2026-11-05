using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>验证 Experiment 的规划、并发、复用、容错、取消及文件统计契约。</summary>
public sealed class ExperimentRunnerTests
{
    [Xunit.Fact]
    public async Task RunAsyncPlansGroupsRoundRobinAndReusesEachOptimizer()
    {
        using var directory = new CsvTestDirectory();
        var creationOrder = new ConcurrentQueue<string>();
        var optimizers = new ConcurrentBag<SeedValueOptimizer>();
        var experiment = new ExperimentDefinition([
            CreateRecordingCase("first", 5, 2, creationOrder, optimizers),
            CreateRecordingCase("second", 5, 2, creationOrder, optimizers)]);

        await ExperimentRunner.RunAsync(experiment, directory.Options(seeds: [11, 22, 33, 44, 55]),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(["first:0:0,1,2", "second:0:0,1,2", "first:1:3,4", "second:1:3,4"], creationOrder);
        Xunit.Assert.Equal([2, 2, 3, 3], optimizers.Select(static optimizer => optimizer.ResetCount).Order());
        var first = directory.Runs("first");
        var second = directory.Runs("second");
        Xunit.Assert.Equal(first.Select(static row => row["seed"]), second.Select(static row => row["seed"]));
        Xunit.Assert.Equal(["0", "0", "0", "1", "1"], first.Select(static row => row["group_index"]));
        Xunit.Assert.Equal(["0", "0", "0", "1", "1"], second.Select(static row => row["group_index"]));
        Xunit.Assert.Equal("Succeeded", directory.Summary("first")["status"]);
        Xunit.Assert.Equal("Succeeded", directory.Summary("second")["status"]);
        using var firstPosition = JsonDocument.Parse(first[0]["position"]);
        using var lastPosition = JsonDocument.Parse(second[4]["position"]);
        Xunit.Assert.Equal(11, firstPosition.RootElement[0].GetDouble());
        Xunit.Assert.Equal(55, lastPosition.RootElement[0].GetDouble());
    }

    [Xunit.Fact]
    public async Task RunAsyncHonorsTheGlobalConcurrencyLimit()
    {
        using var directory = new CsvTestDirectory();
        using var probe = new ConcurrencyProbe(requiredConcurrency: 2);
        var experimentCase = new ExperimentCase<ConcurrencyProbe>("parallel", probe, 4,
            static (configuration, _) => new ExperimentGroupSetup(CreateProblem(), new ProbedOptimizer(configuration), StopImmediately()),
            runGroupCount: 4);

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(concurrency: 2),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal("Succeeded", directory.Summary("parallel")["status"]);
        Xunit.Assert.Equal(4, directory.Runs("parallel").Count);
        Xunit.Assert.Equal(2, probe.MaximumConcurrency);
    }

    [Xunit.Fact]
    public async Task RunAsyncRebuildsTheGroupAfterARunFailure()
    {
        using var directory = new CsvTestDirectory();
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>("rebuild", new object(), 3,
            (_, _) => new ExperimentGroupSetup(CreateProblem(), new AdvanceFailureOptimizer(Interlocked.Increment(ref factoryCalls) == 1),
                new OptimizationRunOptions(StoppingConditions.MaxIterations(1))));

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(seeds: [1, 2, 3]),
            Xunit.TestContext.Current.CancellationToken);

        var rows = directory.Runs("rebuild");
        var summary = directory.Summary("rebuild");
        Xunit.Assert.Equal("Failed", summary["status"]);
        Xunit.Assert.Equal(2, factoryCalls);
        Xunit.Assert.Equal(["Failed", "Succeeded", "Succeeded"], rows.Select(static row => row["status"]));
        Xunit.Assert.Empty(rows[0]["position"]);
        Xunit.Assert.Equal("[2]", rows[1]["position"]);
        Xunit.Assert.Equal("[3]", rows[2]["position"]);
        Xunit.Assert.Equal("2", summary["succeeded_count"]);
        Xunit.Assert.Equal("1", summary["failed_count"]);
    }

    [Xunit.Fact]
    public async Task RunAsyncMarksAllRunsFailedWhenGroupCreationFails()
    {
        using var directory = new CsvTestDirectory();
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>("factory-failure", new object(), 4, (_, _) =>
        {
            Interlocked.Increment(ref factoryCalls);
            throw new InvalidOperationException("factory failed");
        }, runGroupCount: 2);

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(concurrency: 2),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, factoryCalls);
        Xunit.Assert.All(directory.Runs("factory-failure"), static row =>
        {
            Xunit.Assert.Equal("Failed", row["status"]);
            Xunit.Assert.Empty(row["position"]);
            Xunit.Assert.Equal("factory failed", row["error_message"]);
        });
        var summary = directory.Summary("factory-failure");
        Xunit.Assert.Equal("Failed", summary["status"]);
        Xunit.Assert.Equal("4", summary["failed_count"]);
        AssertNoSuccessfulSamples(summary);
    }

    [Xunit.Fact]
    public async Task RunAsyncMarksOnlyRemainingRunsFailedWhenRebuildingFails()
    {
        using var directory = new CsvTestDirectory();
        var calls = 0;
        var experimentCase = new ExperimentCase<object>("rebuild-failed", new object(), 4, (_, _) =>
        {
            if (++calls > 1)
            {
                throw new InvalidOperationException("rebuild failed");
            }

            return new ExperimentGroupSetup(CreateProblem(), new AdvanceFailureOptimizer(true),
                new OptimizationRunOptions(StoppingConditions.MaxIterations(1)));
        });

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), Xunit.TestContext.Current.CancellationToken);

        var rows = directory.Runs("rebuild-failed");
        Xunit.Assert.Equal(2, calls);
        Xunit.Assert.Equal("run failed", rows[0]["error_message"]);
        Xunit.Assert.All(rows.Skip(1), static row => Xunit.Assert.Equal("rebuild failed", row["error_message"]));
        Xunit.Assert.All(rows, static row => Xunit.Assert.Equal("Failed", row["status"]));
        Xunit.Assert.Equal("4", directory.Summary("rebuild-failed")["failed_count"]);
    }

    [Xunit.Fact]
    public async Task RunAsyncSavesPartialResultsForCancellation()
    {
        using var directory = new CsvTestDirectory();
        using var cancellation = new CancellationTokenSource();
        var experimentCase = new ExperimentCase<CancellationTokenSource>("cancel", cancellation, 3,
            static (source, _) => new ExperimentGroupSetup(CreateProblem(), new CancelOnSecondResetOptimizer(source), StopImmediately()));

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), cancellation.Token);

        var rows = directory.Runs("cancel");
        var summary = directory.Summary("cancel");
        Xunit.Assert.Equal("Canceled", summary["status"]);
        Xunit.Assert.Equal(["Succeeded", "Canceled", "NotStarted"], rows.Select(static row => row["status"]));
        Xunit.Assert.Equal("1", summary["succeeded_count"]);
        Xunit.Assert.Equal("1", summary["canceled_count"]);
        Xunit.Assert.Equal("1", summary["not_started_count"]);
        Xunit.Assert.NotEmpty(rows[0]["position"]);
        Xunit.Assert.All(rows.Skip(1), static row => Xunit.Assert.Empty(row["position"]));
    }

    [Xunit.Fact]
    public async Task RunAsyncSavesNotStartedWhenAlreadyCanceled()
    {
        using var directory = new CsvTestDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var creations = new ConcurrentQueue<string>();
        var experimentCase = CreateRecordingCase("not-started", 5, 2, creations, new ConcurrentBag<SeedValueOptimizer>());

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), cancellation.Token);

        Xunit.Assert.Empty(creations);
        Xunit.Assert.Equal("NotStarted", directory.Summary("not-started")["status"]);
        var rows = directory.Runs("not-started");
        Xunit.Assert.All(rows, static row =>
        {
            Xunit.Assert.Equal("NotStarted", row["status"]);
            Xunit.Assert.Empty(row["position"]);
        });
        Xunit.Assert.Equal(["0", "0", "0", "1", "1"], rows.Select(static row => row["group_index"]));
    }

    [Xunit.Fact]
    public async Task FactoryCancellationPreservesTheStartedCaseFact()
    {
        using var directory = new CsvTestDirectory();
        using var cancellation = new CancellationTokenSource();
        var experimentCase = new ExperimentCase<object>("factory-canceled", new object(), 3, (_, _) =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Unreachable.");
        });

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), cancellation.Token);

        Xunit.Assert.Equal("Canceled", directory.Summary("factory-canceled")["status"]);
        Xunit.Assert.Equal("3", directory.Summary("factory-canceled")["not_started_count"]);
        Xunit.Assert.All(directory.Runs("factory-canceled"), static row => Xunit.Assert.Equal("NotStarted", row["status"]));
    }

    [Xunit.Fact]
    public async Task RunAsyncCalculatesBasicSampleStatistics()
    {
        using var directory = new CsvTestDirectory();
        var experimentCase = CreateRecordingCase("statistics", 3, 1, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(seeds: [1, 2, 3]), Xunit.TestContext.Current.CancellationToken);

        var summary = directory.Summary("statistics");
        Xunit.Assert.Equal("2", summary["objective_mean"]);
        Xunit.Assert.Equal("2", summary["objective_median"]);
        Xunit.Assert.Equal("1", summary["objective_minimum"]);
        Xunit.Assert.Equal("3", summary["objective_maximum"]);
        Xunit.Assert.Equal("1", summary["objective_standard_deviation"]);
        Xunit.Assert.Equal("0", summary["iterations_standard_deviation"]);
        Xunit.Assert.Equal("0", summary["evaluations_standard_deviation"]);
        foreach (var metric in new[] { "objective", "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("3", summary[$"{metric}_sample_count"]);
        }

        Xunit.Assert.Equal("3", summary["feasible_count"]);
        Xunit.Assert.Equal("0", summary["infeasible_count"]);
        Xunit.Assert.Equal("1", summary["feasible_rate"]);
        Xunit.Assert.NotEmpty(summary["duration_standard_deviation_ms"]);
    }

    [Xunit.Fact]
    public async Task SingleSampleWritesAllFourStandardDeviationsAsMissing()
    {
        using var directory = new CsvTestDirectory();
        var experimentCase = CreateRecordingCase("single", 1, 1, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(seeds: [17]), Xunit.TestContext.Current.CancellationToken);

        var row = Xunit.Assert.Single(directory.Runs("single"));
        var summary = directory.Summary("single");
        Xunit.Assert.Equal("[17]", row["position"]);
        foreach (var metric in new[] { "objective", "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("1", summary[$"{metric}_sample_count"]);
            var suffix = metric == "duration" ? "_ms" : string.Empty;
            Xunit.Assert.Empty(summary[$"{metric}_standard_deviation{suffix}"]);
            var value = row[metric == "duration" ? "duration_ms" : metric];
            foreach (var statistic in new[] { "mean", "median", "minimum", "maximum" })
            {
                Xunit.Assert.Equal(value, summary[$"{metric}_{statistic}{suffix}"]);
            }
        }
    }

    [Xunit.Fact]
    public async Task RunAsyncUsesFeasibleObjectivesAndAllSuccessfulCostSamples()
    {
        using var directory = new CsvTestDirectory();
        await RunConstrainedStatisticsAsync(directory, [2, 8, -100, null]);
        var summary = directory.Summary("feasibility-statistics");

        Xunit.Assert.Equal("3", summary["succeeded_count"]);
        Xunit.Assert.Equal("1", summary["failed_count"]);
        Xunit.Assert.Equal("2", summary["feasible_count"]);
        Xunit.Assert.Equal("1", summary["infeasible_count"]);
        Xunit.Assert.Equal(2.0 / 3, double.Parse(summary["feasible_rate"], CultureInfo.InvariantCulture));
        Xunit.Assert.Equal("2", summary["objective_sample_count"]);
        Xunit.Assert.Equal("5", summary["objective_mean"]);
        Xunit.Assert.Equal("5", summary["objective_median"]);
        Xunit.Assert.Equal("2", summary["objective_minimum"]);
        Xunit.Assert.Equal("8", summary["objective_maximum"]);
        Xunit.Assert.Equal(Math.Sqrt(18), double.Parse(summary["objective_standard_deviation"], CultureInfo.InvariantCulture), precision: 12);
        Xunit.Assert.Equal("2", summary["iterations_mean"]);
        Xunit.Assert.Equal("1", summary["iterations_standard_deviation"]);
        Xunit.Assert.Equal("3", summary["evaluations_mean"]);
        Xunit.Assert.Equal("1", summary["evaluations_standard_deviation"]);
        foreach (var metric in new[] { "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("3", summary[$"{metric}_sample_count"]);
        }

        var infeasible = directory.Runs("feasibility-statistics")[2];
        Xunit.Assert.Equal("-100", infeasible["objective"]);
        Xunit.Assert.Equal("false", infeasible["is_feasible"]);
    }

    [Xunit.Fact]
    public async Task RunAsyncKeepsSuccessfulCostStatisticsWithoutFeasibleSamples()
    {
        using var directory = new CsvTestDirectory();
        await RunConstrainedStatisticsAsync(directory, [-1, -2]);
        var summary = directory.Summary("feasibility-statistics");
        Xunit.Assert.Equal("0", summary["feasible_count"]);
        Xunit.Assert.Equal("2", summary["infeasible_count"]);
        Xunit.Assert.Equal("0", summary["feasible_rate"]);
        Xunit.Assert.Equal("0", summary["objective_sample_count"]);
        Xunit.Assert.Empty(summary["objective_mean"]);
        foreach (var metric in new[] { "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("2", summary[$"{metric}_sample_count"]);
        }
    }

    [Xunit.Fact]
    public async Task RunAsyncUsesEachMetricSampleCountForStandardDeviation()
    {
        using var directory = new CsvTestDirectory();
        await RunConstrainedStatisticsAsync(directory, [7, -2]);
        var summary = directory.Summary("feasibility-statistics");
        Xunit.Assert.Equal("0.5", summary["feasible_rate"]);
        Xunit.Assert.Equal("1", summary["objective_sample_count"]);
        Xunit.Assert.Equal("7", summary["objective_mean"]);
        Xunit.Assert.Empty(summary["objective_standard_deviation"]);
        foreach (var metric in new[] { "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("2", summary[$"{metric}_sample_count"]);
            Xunit.Assert.NotEmpty(summary[$"{metric}_standard_deviation{(metric == "duration" ? "_ms" : string.Empty)}"]);
        }
    }

    [Xunit.Fact]
    public async Task RunAsyncKeepsDerivedSeedsStableAcrossGroupLayouts()
    {
        using var directory = new CsvTestDirectory();
        var first = CreateRecordingCase("sequential", 4, 1, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        var second = CreateRecordingCase("parallel", 4, 4, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        await ExperimentRunner.RunAsync(new ExperimentDefinition([first, second]), directory.Options(concurrency: 2, baseSeed: 1234), Xunit.TestContext.Current.CancellationToken);

        var seeds = directory.Runs("sequential").Select(static row => row["seed"]).ToArray();
        Xunit.Assert.Equal(4, seeds.Distinct().Count());
        Xunit.Assert.Equal(seeds, directory.Runs("parallel").Select(static row => row["seed"]));
    }

    [Xunit.Fact]
    public async Task RunAsyncDerivesSeedsWithUnsignedWraparound()
    {
        using var directory = new CsvTestDirectory();
        var experimentCase = CreateRecordingCase("wrap", 3, 1, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(baseSeed: ulong.MaxValue - 1), Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(["18446744073709551614", "18446744073709551615", "0"], directory.Runs("wrap").Select(static row => row["seed"]));
    }

    [Xunit.Fact]
    public async Task RunAsyncRejectsAnInsufficientSeedList()
    {
        using var directory = new CsvTestDirectory();
        var experimentCase = CreateRecordingCase("seeds", 3, 1, new ConcurrentQueue<string>(), new ConcurrentBag<SeedValueOptimizer>());
        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(seeds: [1, 2]), Xunit.TestContext.Current.CancellationToken));
        Xunit.Assert.Empty(Directory.GetFileSystemEntries(directory.Path));
    }

    [Xunit.Fact]
    public async Task GroupDimensionConflictFailsBeforeResettingThatGroup()
    {
        using var directory = new CsvTestDirectory();
        var conflicting = new ShapedOptimizer(2);
        var experimentCase = new ExperimentCase<object>("dimension", new object(), 4, (_, context) =>
            new ExperimentGroupSetup(
                new ContinuousProblem(context.GroupIndex + 1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing),
                context.GroupIndex == 0 ? new ShapedOptimizer(1) : conflicting, StopImmediately()), runGroupCount: 2);

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(["Succeeded", "Succeeded", "Failed", "Failed"], directory.Runs("dimension").Select(static row => row["status"]));
        Xunit.Assert.Equal(0, conflicting.ResetCount);
        Xunit.Assert.Equal("2", directory.Summary("dimension")["failed_count"]);
    }

    [Xunit.Fact]
    public async Task RebuildDimensionConflictFailsAllRemainingRuns()
    {
        using var directory = new CsvTestDirectory();
        var calls = 0;
        var conflicting = new ShapedOptimizer(2);
        var experimentCase = new ExperimentCase<object>("rebuild-dimension", new object(), 3, (_, _) =>
        {
            var initial = ++calls == 1;
            return new ExperimentGroupSetup(
                new ContinuousProblem(initial ? 1 : 2, new FirstCoordinateObjective(), CandidateRepairs.DoNothing),
                initial ? new ShapedOptimizer(1, failOnAdvance: true) : conflicting,
                new OptimizationRunOptions(StoppingConditions.MaxIterations(1)));
        });

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, calls);
        Xunit.Assert.Equal(0, conflicting.ResetCount);
        Xunit.Assert.All(directory.Runs("rebuild-dimension"), static row => Xunit.Assert.Equal("Failed", row["status"]));
        Xunit.Assert.Equal("3", directory.Summary("rebuild-dimension")["failed_count"]);
    }

    [Xunit.Theory]
    [Xunit.InlineData(false)]
    [Xunit.InlineData(true)]
    public async Task PositionLengthIsCheckedEvenWhenPositionSavingIsDisabled(bool savePosition)
    {
        using var directory = new CsvTestDirectory();
        var calls = 0;
        var experimentCase = new ExperimentCase<object>("shape", new object(), 2, (_, _) =>
            new ExperimentGroupSetup(CreateProblem(), new ShapedOptimizer(++calls == 1 ? 2 : 1), StopImmediately()));

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(savePosition: savePosition), Xunit.TestContext.Current.CancellationToken);

        var rows = directory.Runs("shape");
        Xunit.Assert.Equal(2, calls);
        Xunit.Assert.Equal(["Failed", "Succeeded"], rows.Select(static row => row["status"]));
        Xunit.Assert.Empty(rows[0]["objective"]);
        if (savePosition)
        {
            Xunit.Assert.Empty(rows[0]["position"]);
            Xunit.Assert.Equal("[72]", rows[1]["position"]);
        }
        else
        {
            Xunit.Assert.All(rows, static row => Xunit.Assert.False(row.ContainsKey("position")));
        }
    }

    [Xunit.Fact]
    public void CaseRejectsTooManyRunGroups()
    {
        Xunit.Assert.Throws<ArgumentOutOfRangeException>(() => new ExperimentCase<object>("invalid", new object(), 1,
            static (_, _) => new ExperimentGroupSetup(CreateProblem(), new SeedValueOptimizer(), StopImmediately()), runGroupCount: 2));
    }

    private static void AssertNoSuccessfulSamples(Dictionary<string, string> summary)
    {
        Xunit.Assert.Equal("0", summary["feasible_count"]);
        Xunit.Assert.Equal("0", summary["infeasible_count"]);
        Xunit.Assert.Empty(summary["feasible_rate"]);
        foreach (var metric in new[] { "objective", "iterations", "evaluations", "duration" })
        {
            Xunit.Assert.Equal("0", summary[$"{metric}_sample_count"]);
            var suffix = metric == "duration" ? "_ms" : string.Empty;
            foreach (var statistic in new[] { "mean", "median", "minimum", "maximum", "standard_deviation" })
            {
                Xunit.Assert.Empty(summary[$"{metric}_{statistic}{suffix}"]);
            }
        }
    }

    private static ExperimentCase<RecordingCaseConfiguration> CreateRecordingCase(string id, int repetitions, int runGroupCount,
        ConcurrentQueue<string> creationOrder, ConcurrentBag<SeedValueOptimizer> optimizers)
    {
        return new ExperimentCase<RecordingCaseConfiguration>(id, new RecordingCaseConfiguration(creationOrder, optimizers), repetitions,
            static (configuration, context) =>
            {
                configuration.CreationOrder.Enqueue($"{context.CaseId}:{context.GroupIndex}:{string.Join(',', context.RepetitionIndices)}");
                var optimizer = new SeedValueOptimizer();
                configuration.Optimizers.Add(optimizer);
                return new ExperimentGroupSetup(CreateProblem(), optimizer, StopImmediately());
            }, runGroupCount);
    }

    private static ContinuousProblem CreateProblem() => new(1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing);

    private static OptimizationRunOptions StopImmediately() => new(StoppingConditions.MaxIterations(0));

    private static Task RunConstrainedStatisticsAsync(CsvTestDirectory directory, double?[] values)
    {
        var experimentCase = new ExperimentCase<double?[]>("feasibility-statistics", values, values.Length,
            static (configuration, context) =>
            {
                var value = configuration[context.GroupIndex] ?? throw new InvalidOperationException("The sample factory failed.");
                return new ExperimentGroupSetup(
                    new ContinuousProblem(1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing,
                        constraints: [new NonNegativeCoordinateConstraint()]),
                    new SequenceValueOptimizer([value], context.GroupIndex + 2),
                    new OptimizationRunOptions(StoppingConditions.MaxIterations(context.GroupIndex + 1)));
            }, runGroupCount: values.Length);
        return ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), Xunit.TestContext.Current.CancellationToken);
    }
    private sealed record RecordingCaseConfiguration(
        ConcurrentQueue<string> CreationOrder,
        ConcurrentBag<SeedValueOptimizer> Optimizers);

    private sealed class ShapedOptimizer(int length, bool failOnAdvance = false) : IOptimizer
    {
        private readonly double[] _position = new double[length];
        public ReadOnlySpan<double> BestPosition => _position;
        public Evaluation BestEvaluation { get; private set; }
        public int ResetCount { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            ResetCount++;
            _position[0] = context.Seed;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
            if (failOnAdvance)
            {
                throw new InvalidOperationException("run failed");
            }
        }
    }

    /// <summary>
    /// 返回第一个位置分量，便于按 seed 构造可验证结果。
    /// </summary>
    private sealed class FirstCoordinateObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class NonNegativeCoordinateConstraint : IConstraint
    {
        public double EvaluateViolation(ReadOnlySpan<double> position) => position[0] < 0 ? 1 : 0;
    }

    /// <summary>
    /// 每次 Reset 将 seed 写入同一位置数组，用于验证复用和 seed 对齐。
    /// </summary>
    private sealed class SeedValueOptimizer : IOptimizer
    {
        private readonly double[] _position = new double[1];

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public int ResetCount { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _position[0] = context.Seed;
            BestEvaluation = context.Evaluate(_position);
            ResetCount++;
        }

        public void Advance()
        {
        }
    }

    private sealed class SequenceValueOptimizer(double[] values, int initialEvaluationCount = 1) : IOptimizer
    {
        private readonly double[] _position = new double[1];
        private int _nextValue;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _position[0] = values[_nextValue++];
            for (var index = 0; index < initialEvaluationCount; index++)
            {
                BestEvaluation = context.Evaluate(_position);
            }
        }

        public void Advance()
        {
        }
    }

    /// <summary>
    /// 在 Reset 临界区记录同时运行的 Group 数量。
    /// </summary>
    private sealed class ProbedOptimizer(ConcurrencyProbe probe) : IOptimizer
    {
        private readonly double[] _position = new double[1];

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            probe.Enter();
            try
            {
                BestEvaluation = context.Evaluate(_position);
            }
            finally
            {
                probe.Exit();
            }
        }

        public void Advance()
        {
        }
    }

    /// <summary>
    /// 让首次创建的 Optimizer 在 Advance 中失败，重建实例正常完成。
    /// </summary>
    private sealed class AdvanceFailureOptimizer(bool shouldFail) : IOptimizer
    {
        private readonly double[] _position = new double[1];
        private OptimizationRunContext? _context;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _context = context;
            _position[0] = context.Seed;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
            if (shouldFail)
            {
                throw new InvalidOperationException("run failed");
            }

            BestEvaluation = _context!.Evaluate(_position);
        }
    }

    /// <summary>
    /// 在第二次 Reset 时请求取消，用于构造部分结果。
    /// </summary>
    private sealed class CancelOnSecondResetOptimizer(CancellationTokenSource cancellation) : IOptimizer
    {
        private readonly double[] _position = new double[1];
        private int _resetCount;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _resetCount++;
            if (_resetCount == 2)
            {
                cancellation.Cancel();
            }

            _position[0] = context.Seed;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
        }
    }

    /// <summary>
    /// 使用短暂屏障验证两个 Group 能够同时进入算法代码。
    /// </summary>
    private sealed class ConcurrencyProbe(int requiredConcurrency) : IDisposable
    {
        private readonly ManualResetEventSlim _requiredConcurrencyReached = new(false);
        private int _active;
        private int _maximumConcurrency;

        public int MaximumConcurrency => Volatile.Read(ref _maximumConcurrency);

        public void Enter()
        {
            var active = Interlocked.Increment(ref _active);
            UpdateMaximum(active);
            if (active >= requiredConcurrency)
            {
                _requiredConcurrencyReached.Set();
            }

            if (!_requiredConcurrencyReached.Wait(TimeSpan.FromSeconds(2)))
            {
                throw new TimeoutException("The expected experiment concurrency was not reached.");
            }
        }

        public void Exit()
        {
            Interlocked.Decrement(ref _active);
        }

        public void Dispose()
        {
            _requiredConcurrencyReached.Dispose();
        }

        private void UpdateMaximum(int value)
        {
            var observed = Volatile.Read(ref _maximumConcurrency);
            while (value > observed)
            {
                var original = Interlocked.CompareExchange(ref _maximumConcurrency, value, observed);
                if (original == observed)
                {
                    return;
                }

                observed = original;
            }
        }
    }
}
