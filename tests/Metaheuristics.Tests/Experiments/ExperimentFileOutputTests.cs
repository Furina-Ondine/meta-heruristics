using System.Text.Json;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Tests.Experiments;

public sealed class ExperimentFileOutputTests
{
    private static readonly string[] TraceCaseIds = ["slash/name", "slash_name", "Case", "case"];

    [Xunit.Fact]
    public async Task RunAsyncWritesSharedTablesWithSortedConditionsAndCsvEscaping()
    {
        using var directory = new ExperimentTemporaryDirectory();
        const string escapedValue = "中文, \"quoted\"\nsecond line";
        var first = CreateCase("first", new Dictionary<string, object?> { ["zeta"] = escapedValue });
        var second = CreateCase("second", new Dictionary<string, object?> { ["alpha"] = true });
        var options = CreateOptions(directory.Path, "batch", ExperimentSummaryMetrics.None, savePosition: false, saveTrace: false);

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([first, second]),
            options,
            Xunit.TestContext.Current.CancellationToken);

        var batchPath = System.IO.Path.Combine(directory.Path, "batch");
        var runs = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(batchPath, "runs.csv"));
        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(batchPath, "summary.csv"));
        var runHeader = runs[0];
        var summaryHeader = summary[0];

        Xunit.Assert.DoesNotContain("position", runHeader);
        Xunit.Assert.Contains("trace_file", runHeader);
        Xunit.Assert.Equal("alpha", runHeader[^2]);
        Xunit.Assert.Equal("zeta", runHeader[^1]);
        Xunit.Assert.Equal("alpha", summaryHeader[^2]);
        Xunit.Assert.Equal("zeta", summaryHeader[^1]);
        Xunit.Assert.Equal(3, runs.Count);
        Xunit.Assert.Equal("", runs[1][Array.IndexOf(runHeader, "trace_file")]);
        Xunit.Assert.Equal("", runs[1][Array.IndexOf(runHeader, "alpha")]);
        Xunit.Assert.Equal(escapedValue, runs[1][Array.IndexOf(runHeader, "zeta")]);
        Xunit.Assert.Equal("True", runs[2][Array.IndexOf(runHeader, "alpha")]);
        Xunit.Assert.Equal(3, summary.Count);
    }

    [Xunit.Fact]
    public async Task RunAsyncSavesPositionAndTraceAsSeparateReadableFields()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var experimentCase = new ExperimentCase<object>(
            "position-trace",
            new object(),
            1,
            static (_, _) => new ExperimentGroupSetup(
                new ContinuousProblem(4, new ConstantObjective(), CandidateRepairs.DoNothing),
                new SpecialPositionOptimizer(),
                new OptimizationRunOptions(StoppingConditions.MaxIterations(2))
                {
                    Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
                }));
        var options = new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, directory.Path)
        {
            BatchId = "position-trace",
            SummaryMetrics = ExperimentSummaryMetrics.None,
        });

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            options,
            Xunit.TestContext.Current.CancellationToken);

        var batchPath = System.IO.Path.Combine(directory.Path, "position-trace");
        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(batchPath, "runs.csv"));
        var header = rows[0];
        var row = Xunit.Assert.Single(rows.Skip(1));
        using var position = JsonDocument.Parse(row[Array.IndexOf(header, "position")]);
        Xunit.Assert.Equal(JsonValueKind.Number, position.RootElement[0].ValueKind);
        Xunit.Assert.Equal("NaN", position.RootElement[1].GetString());
        Xunit.Assert.Equal("Infinity", position.RootElement[2].GetString());
        Xunit.Assert.Equal("-Infinity", position.RootElement[3].GetString());

        var traceRelativePath = row[Array.IndexOf(header, "trace_file")];
        Xunit.Assert.Equal("traces/case-position-trace-run-0000.csv", traceRelativePath);
        var tracePath = System.IO.Path.Combine(batchPath, traceRelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        Xunit.Assert.True(File.Exists(tracePath));
        var traceRows = ExperimentCsvTestSupport.ReadCsv(tracePath);
        Xunit.Assert.Equal(
            ["iterations", "evaluations", "elapsed_ms", "objective", "is_feasible", "total_violation", "max_violation", "violated_count"],
            traceRows[0]);
        Xunit.Assert.True(traceRows.Count > 1);
    }

    [Xunit.Fact]
    public async Task RunAsyncNormalizesAndDisambiguatesTraceNamesInCaseOrder()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var cases = TraceCaseIds
            .Select(CreateTraceCase)
            .ToArray();
        var options = new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, directory.Path)
        {
            BatchId = "trace-names",
            SummaryMetrics = ExperimentSummaryMetrics.None,
            SavePosition = false,
        })
        {
            GlobalMaxConcurrency = 1,
        };

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition(cases),
            options,
            Xunit.TestContext.Current.CancellationToken);

        var batchPath = System.IO.Path.Combine(directory.Path, "trace-names");
        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(batchPath, "runs.csv"));
        var header = rows[0];
        var paths = rows.Skip(1).Select(row => row[Array.IndexOf(header, "trace_file")]).ToArray();
        Xunit.Assert.Equal(
            [
                "traces/case-slash_name-run-0000.csv",
                "traces/case-slash_name-01-run-0000.csv",
                "traces/case-Case-run-0000.csv",
                "traces/case-case-01-run-0000.csv",
            ],
            paths);
        Xunit.Assert.Equal(paths.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Xunit.Assert.All(paths, relative => Xunit.Assert.True(File.Exists(System.IO.Path.Combine(
            batchPath,
            relative.Replace('/', System.IO.Path.DirectorySeparatorChar)))));
    }

    [Xunit.Fact]
    public async Task RunAsyncRejectsReservedConditionBeforeStartingGroupFactory()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>(
            "reserved",
            new object(),
            1,
            (_, _) =>
            {
                Interlocked.Increment(ref factoryCalls);
                return CreateSetup();
            },
            conditions: new Dictionary<string, object?> { ["trace_file"] = "reserved even when omitted" });
        var options = CreateOptions(directory.Path, "batch", ExperimentSummaryMetrics.None, savePosition: false, saveTrace: false);

        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            options,
            Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, factoryCalls);
    }

    [Xunit.Fact]
    public async Task RunAsyncRejectsInvalidMetricsAndBatchNamesBeforeStartingGroupFactory()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>(
            "invalid-options",
            new object(),
            1,
            (_, _) =>
            {
                Interlocked.Increment(ref factoryCalls);
                return CreateSetup();
            });

        foreach (var (batchId, metrics) in new (string, ExperimentSummaryMetrics)[]
        {
            ("invalid-metrics", (ExperimentSummaryMetrics)(1UL << 63)),
            ("../invalid", ExperimentSummaryMetrics.None),
        })
        {
            await Xunit.Assert.ThrowsAnyAsync<ArgumentException>(() => ExperimentRunner.RunAsync(
                new ExperimentDefinition([experimentCase]),
                CreateOptions(directory.Path, batchId, metrics, savePosition: false, saveTrace: false),
                Xunit.TestContext.Current.CancellationToken));
        }

        Xunit.Assert.Equal(0, factoryCalls);
    }

    [Xunit.Fact]
    public async Task RunAsyncRejectsOccupiedBatchDirectoryBeforeStartingGroupFactory()
    {
        using var directory = new ExperimentTemporaryDirectory();
        Directory.CreateDirectory(System.IO.Path.Combine(directory.Path, "batch"));
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>(
            "occupied",
            new object(),
            1,
            (_, _) =>
            {
                Interlocked.Increment(ref factoryCalls);
                return CreateSetup();
            });

        await Xunit.Assert.ThrowsAsync<IOException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(directory.Path, "batch", ExperimentSummaryMetrics.None, savePosition: false, saveTrace: false),
            Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, factoryCalls);
    }

    [Xunit.Fact]
    public async Task RunAsyncAllowsOnlyOneConcurrentOwnerOfAnExplicitBatchId()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var factoryCalls = 0;
        var first = CreateContendedCase("first", () => Interlocked.Increment(ref factoryCalls));
        var second = CreateContendedCase("second", () => Interlocked.Increment(ref factoryCalls));
        var firstTask = Task.Run(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([first]),
            CreateOptions(directory.Path, "shared", ExperimentSummaryMetrics.None, savePosition: false, saveTrace: false),
            Xunit.TestContext.Current.CancellationToken),
            Xunit.TestContext.Current.CancellationToken);
        var secondTask = Task.Run(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([second]),
            CreateOptions(directory.Path, "shared", ExperimentSummaryMetrics.None, savePosition: false, saveTrace: false),
            Xunit.TestContext.Current.CancellationToken),
            Xunit.TestContext.Current.CancellationToken);
        var outcomes = await Task.WhenAll(Capture(firstTask), Capture(secondTask));

        Xunit.Assert.Equal(1, outcomes.Count(static error => error is null));
        Xunit.Assert.IsType<IOException>(Xunit.Assert.Single(outcomes, static error => error is not null));
        Xunit.Assert.Equal(1, factoryCalls);
    }

    [Xunit.Fact]
    public async Task RunAsyncUsesDistinctAutomaticBatchIdsWhenTheTimestampCollides()
    {
        using var directory = new ExperimentTemporaryDirectory();
        var experimentCase = CreateCase("automatic", new Dictionary<string, object?>());
        var experiment = new ExperimentDefinition([experimentCase]);
        var options = new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, directory.Path)
        {
            SummaryMetrics = ExperimentSummaryMetrics.None,
            SavePosition = false,
            SaveTrace = false,
        });

        await ExperimentRunner.RunAsync(experiment, options, Xunit.TestContext.Current.CancellationToken);
        await ExperimentRunner.RunAsync(experiment, options, Xunit.TestContext.Current.CancellationToken);

        var batchIds = Directory.GetDirectories(directory.Path).Select(System.IO.Path.GetFileName).Order().ToArray();
        Xunit.Assert.Equal(2, batchIds.Length);
        Xunit.Assert.NotEqual(batchIds[0], batchIds[1]);
        Xunit.Assert.Contains(batchIds, static id => id is not null && id.StartsWith("batch-", StringComparison.Ordinal));
    }

    private static ExperimentCase<object> CreateCase(string id, IReadOnlyDictionary<string, object?> conditions)
    {
        return new ExperimentCase<object>(id, new object(), 1, static (_, _) => CreateSetup(), conditions: conditions);
    }

    private static ExperimentCase<object> CreateContendedCase(string id, Action started)
    {
        return new ExperimentCase<object>(
            id,
            new object(),
            1,
            (_, _) =>
            {
                started();
                return CreateSetup();
            });
    }

    private static ExperimentCase<object> CreateTraceCase(string id)
    {
        return new ExperimentCase<object>(
            id,
            new object(),
            1,
            static (_, _) => new ExperimentGroupSetup(
                new ContinuousProblem(1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing),
                new FixedPositionOptimizer(),
                new OptimizationRunOptions(StoppingConditions.MaxIterations(0))
                {
                    Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
                }));
    }

    private static async Task<Exception?> Capture(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }

    private static ExperimentExecutionOptions CreateOptions(
        string outputPath,
        string batchId,
        ExperimentSummaryMetrics metrics,
        bool savePosition,
        bool saveTrace)
    {
        return new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, outputPath)
        {
            BatchId = batchId,
            SummaryMetrics = metrics,
            SavePosition = savePosition,
            SaveTrace = saveTrace,
        })
        {
            GlobalMaxConcurrency = 1,
            Seeds = [7],
        };
    }

    private static ExperimentGroupSetup CreateSetup()
    {
        return new ExperimentGroupSetup(
            new ContinuousProblem(1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing),
            new FixedPositionOptimizer(),
            new OptimizationRunOptions(StoppingConditions.MaxIterations(0)));
    }

    private sealed class FirstCoordinateObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class ConstantObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => 5;
    }

    private sealed class FixedPositionOptimizer : IOptimizer
    {
        private readonly double[] _position = [42];

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context) => BestEvaluation = context.Evaluate(_position);

        public void Advance()
        {
        }
    }

    private sealed class SpecialPositionOptimizer : IOptimizer
    {
        private readonly double[] _position = [1.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity];

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context) => BestEvaluation = context.Evaluate(_position);

        public void Advance()
        {
        }
    }
}
