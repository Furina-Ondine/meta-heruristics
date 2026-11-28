using System.Collections.Concurrent;
using System.Globalization;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>验证实验计划、并发、失败恢复和文件结果。</summary>
public sealed class ExperimentRunnerTests
{
    [Xunit.Fact]
    public async Task RunAsyncPreservesGroupMappingAndSharedSeedsInCsv()
    {
        using var output = new ExperimentTemporaryDirectory();
        var factoryCalls = new ConcurrentQueue<string>();
        var optimizers = new ConcurrentBag<SeedPositionOptimizer>();
        var first = CreateRecordingCase("first", 5, 2, factoryCalls, optimizers);
        var second = CreateRecordingCase("second", 5, 2, factoryCalls, optimizers);
        var options = CreateOptions(output.Path, "mapping", [11, 22, 33, 44, 55]);

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([first, second]),
            options,
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(
            ["first:0:0,1,2", "second:0:0,1,2", "first:1:3,4", "second:1:3,4"],
            factoryCalls);
        Xunit.Assert.Equal([2, 2, 3, 3], optimizers.Select(static optimizer => optimizer.ResetCount).Order());

        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "mapping", "runs.csv"));
        var header = rows[0];
        var firstRows = rows.Skip(1).Where(row => row[Column(header, "case_id")] == "first").OrderBy(row => int.Parse(row[Column(header, "repetition_index")], CultureInfo.InvariantCulture)).ToArray();
        var secondRows = rows.Skip(1).Where(row => row[Column(header, "case_id")] == "second").OrderBy(row => int.Parse(row[Column(header, "repetition_index")], CultureInfo.InvariantCulture)).ToArray();

        Xunit.Assert.Equal(["0", "1", "2", "3", "4"], firstRows.Select(row => row[Column(header, "repetition_index")]));
        Xunit.Assert.Equal(["0", "0", "0", "1", "1"], firstRows.Select(row => row[Column(header, "group_index")]));
        Xunit.Assert.Equal(["11", "22", "33", "44", "55"], firstRows.Select(row => row[Column(header, "seed")]));
        Xunit.Assert.Equal(firstRows.Select(row => row[Column(header, "seed")]), secondRows.Select(row => row[Column(header, "seed")]));
    }

    [Xunit.Fact]
    public async Task RunAsyncHonorsGlobalConcurrencyAndReportsCasePeak()
    {
        using var output = new ExperimentTemporaryDirectory();
        using var probe = new ConcurrencyProbe(requiredConcurrency: 2);
        var experimentCase = new ExperimentCase<ConcurrencyProbe>(
            "parallel",
            probe,
            repetitions: 4,
            static (configuration, _) => new ExperimentGroupSetup(
                CreateProblem(),
                new ProbedOptimizer(configuration),
                StopImmediately()),
            caseMaxConcurrency: 4);

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(output.Path, "parallel", [1, 2, 3, 4], globalConcurrency: 2),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, probe.MaximumConcurrency);
        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "parallel", "summary.csv"));
        Xunit.Assert.Equal("2", Xunit.Assert.Single(summary.Skip(1))[Column(summary[0], "peak_concurrent_runs")]);
    }

    [Xunit.Fact]
    public async Task RunAsyncRebuildsFailedGroupAndRecordsEveryRun()
    {
        using var output = new ExperimentTemporaryDirectory();
        var factoryCalls = 0;
        var experimentCase = new ExperimentCase<object>(
            "rebuild",
            new object(),
            repetitions: 3,
            (_, _) => new ExperimentGroupSetup(
                CreateProblem(),
                new AdvanceFailureOptimizer(Interlocked.Increment(ref factoryCalls) == 1),
                StopAfterOneIteration()),
            caseMaxConcurrency: 1);

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(output.Path, "rebuild", [1, 2, 3]),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, factoryCalls);
        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "rebuild", "runs.csv"));
        var header = rows[0];
        Xunit.Assert.Equal(
            ["Failed", "Succeeded", "Succeeded"],
            rows.Skip(1).OrderBy(row => int.Parse(row[Column(header, "repetition_index")], CultureInfo.InvariantCulture))
                .Select(row => row[Column(header, "status")]));
        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "rebuild", "summary.csv"));
        var summaryRow = Xunit.Assert.Single(summary.Skip(1));
        Xunit.Assert.Equal("Failed", summaryRow[Column(summary[0], "status")]);
        Xunit.Assert.Equal("2", summaryRow[Column(summary[0], "succeeded_count")]);
        Xunit.Assert.Equal("1", summaryRow[Column(summary[0], "failed_count")]);
    }

    [Xunit.Fact]
    public async Task RunAsyncRejectsInsufficientSeedsBeforeCreatingOutput()
    {
        using var output = new ExperimentTemporaryDirectory();
        var experimentCase = CreateRecordingCase(
            "seeds",
            3,
            1,
            new ConcurrentQueue<string>(),
            new ConcurrentBag<SeedPositionOptimizer>());

        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(output.Path, "invalid", [1, 2]),
            Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.False(Directory.Exists(System.IO.Path.Combine(output.Path, "invalid")));
    }

    [Xunit.Fact]
    public async Task RunAsyncCompletesCancellationAndPreCanceledRunsInFiles()
    {
        using var output = new ExperimentTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var experimentCase = new ExperimentCase<CancellationTokenSource>(
            "cancel",
            cancellation,
            repetitions: 3,
            static (source, _) => new ExperimentGroupSetup(
                CreateProblem(),
                new CancelOnSecondAdvanceOptimizer(source),
                StopAfterOneIteration()),
            caseMaxConcurrency: 1);

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(output.Path, "cancel", [1, 2, 3]),
            cancellation.Token);

        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "cancel", "runs.csv"));
        var header = rows[0];
        Xunit.Assert.Equal(
            ["Succeeded", "Canceled", "NotStarted"],
            rows.Skip(1).OrderBy(row => int.Parse(row[Column(header, "repetition_index")], CultureInfo.InvariantCulture))
                .Select(row => row[Column(header, "status")]));
        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "cancel", "summary.csv"));
        Xunit.Assert.Equal("Canceled", Xunit.Assert.Single(summary.Skip(1))[Column(summary[0], "status")]);

        using var preCanceled = new CancellationTokenSource();
        preCanceled.Cancel();
        var factoryCalls = 0;
        var notStarted = new ExperimentCase<object>(
            "pre-canceled",
            new object(),
            2,
            (_, _) =>
            {
                Interlocked.Increment(ref factoryCalls);
                return CreateSetup();
            });
        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([notStarted]),
            CreateOptions(output.Path, "pre-canceled", [4, 5]),
            preCanceled.Token);
        Xunit.Assert.Equal(0, factoryCalls);
        var preCanceledRuns = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "pre-canceled", "runs.csv"));
        Xunit.Assert.All(preCanceledRuns.Skip(1), row => Xunit.Assert.Equal("NotStarted", row[Column(preCanceledRuns[0], "status")]));
    }

    [Xunit.Fact]
    public async Task RunAsyncCompletesFactoryCooperativeCancellationAsNotStartedRuns()
    {
        using var output = new ExperimentTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var experimentCase = new ExperimentCase<CancellationTokenSource>(
            "factory-cancel",
            cancellation,
            repetitions: 2,
            static (source, _) =>
            {
                source.Cancel();
                throw new OperationCanceledException(source.Token);
            });

        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            CreateOptions(output.Path, "factory-cancel", [1, 2]),
            cancellation.Token);

        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "factory-cancel", "runs.csv"));
        Xunit.Assert.All(rows.Skip(1), row => Xunit.Assert.Equal("NotStarted", row[Column(rows[0], "status")]));
        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "factory-cancel", "summary.csv"));
        Xunit.Assert.Equal("Canceled", Xunit.Assert.Single(summary.Skip(1))[Column(summary[0], "status")]);
    }

    [Xunit.Fact]
    public async Task RunAsyncUsesFeasibleObjectiveSamplesAndWritesOnlySelectedMetric()
    {
        using var output = new ExperimentTemporaryDirectory();
        var experimentCase = new ExperimentCase<ulong[]>(
            "mixed",
            [1, 2],
            repetitions: 2,
            static (seeds, context) => new ExperimentGroupSetup(
                new ContinuousProblem(
                    1,
                    new FirstCoordinateObjective(),
                    CandidateRepairs.DoNothing,
                    constraints: context.Seeds[0] == 2 ? [new FixedViolationConstraint(1)] : null),
                new SeedPositionOptimizer(),
                StopImmediately()),
            caseMaxConcurrency: 2);
        var options = new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, output.Path)
        {
            BatchId = "mixed",
            SummaryMetrics = ExperimentSummaryMetrics.ObjectiveSampleCount
                | ExperimentSummaryMetrics.ObjectiveStandardDeviation
                | ExperimentSummaryMetrics.IterationsStandardDeviation
                | ExperimentSummaryMetrics.EvaluationsStandardDeviation
                | ExperimentSummaryMetrics.DurationStandardDeviation,
            SavePosition = false,
            SaveTrace = false,
        })
        {
            GlobalMaxConcurrency = 1,
            Seeds = [1, 2],
        };

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), options, Xunit.TestContext.Current.CancellationToken);

        var summary = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "mixed", "summary.csv"));
        var header = summary[0];
        var row = Xunit.Assert.Single(summary.Skip(1));
        Xunit.Assert.Equal(
            [
                "objective_sample_count",
                "objective_standard_deviation",
                "iterations_standard_deviation",
                "evaluations_standard_deviation",
                "duration_standard_deviation_ms",
            ],
            header.Skip(header.Length - 5));
        Xunit.Assert.Equal("1", row[^5]);
        Xunit.Assert.Equal("", row[^4]);
        Xunit.Assert.Equal("0", row[^3]);
        Xunit.Assert.Equal("0", row[^2]);
        Xunit.Assert.NotEqual("", row[^1]);

        var standardDeviationOnly = new ExperimentCase<object>("single-std", new object(), 1, static (_, _) => CreateSetup());
        var onlyStdOptions = new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, output.Path)
        {
            BatchId = "only-std",
            SummaryMetrics = ExperimentSummaryMetrics.ObjectiveStandardDeviation
                | ExperimentSummaryMetrics.IterationsStandardDeviation
                | ExperimentSummaryMetrics.EvaluationsStandardDeviation
                | ExperimentSummaryMetrics.DurationStandardDeviation,
            SavePosition = false,
            SaveTrace = false,
        });
        await ExperimentRunner.RunAsync(
            new ExperimentDefinition([standardDeviationOnly]),
            onlyStdOptions,
            Xunit.TestContext.Current.CancellationToken);
        var onlyStd = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "only-std", "summary.csv"));
        Xunit.Assert.Equal(
            [
                "objective_standard_deviation",
                "iterations_standard_deviation",
                "evaluations_standard_deviation",
                "duration_standard_deviation_ms",
            ],
            onlyStd[0].Skip(onlyStd[0].Length - 4));
        Xunit.Assert.All(Xunit.Assert.Single(onlyStd.Skip(1)).TakeLast(4), static value => Xunit.Assert.Equal("", value));
    }

    [Xunit.Fact]
    public async Task RunAsyncPropagatesSaveFailureEvenWhenCallerCancellationIsRequested()
    {
        using var output = new ExperimentTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var experimentCase = new ExperimentCase<SaveFailureConfiguration>(
            "save-failure",
            new SaveFailureConfiguration(cancellation, System.IO.Path.Combine(output.Path, "save-failure")),
            1,
            static (configuration, _) =>
            {
                File.WriteAllText(System.IO.Path.Combine(configuration.BatchPath, "traces"), "block trace directory");
                return new ExperimentGroupSetup(
                    CreateProblem(),
                    new CancelWhenPositionReadOptimizer(configuration.Cancellation),
                    new OptimizationRunOptions(StoppingConditions.MaxIterations(1))
                    {
                        Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
                    });
            });

        var exception = await Xunit.Assert.ThrowsAnyAsync<IOException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, output.Path)
            {
                BatchId = "save-failure",
                SummaryMetrics = ExperimentSummaryMetrics.None,
                SavePosition = false,
            })
            {
                GlobalMaxConcurrency = 1,
                Seeds = [1],
            },
            cancellation.Token));

        Xunit.Assert.True(cancellation.IsCancellationRequested);
    }

    [Xunit.Fact]
    public async Task RunAsyncSaveFaultCancelsPeerWithLoopTokenWithoutCancellationTailRows()
    {
        using var output = new ExperimentTemporaryDirectory();
        using var peerEnteredSolve = new ManualResetEventSlim();
        using var callerCancellation = new CancellationTokenSource();
        var peerObservedLoopCancellation = false;
        var experimentCase = new ExperimentCase<SaveFaultPeerConfiguration>(
            "save-fault-peer",
            new SaveFaultPeerConfiguration(output.Path, peerEnteredSolve, () => peerObservedLoopCancellation = true),
            repetitions: 2,
            static (configuration, group) =>
            {
                if (group.GroupIndex == 0)
                {
                    return new ExperimentGroupSetup(
                        CreateProblem(),
                        new WaitForLoopCancellationOptimizer(configuration.PeerEnteredSolve, configuration.MarkLoopCancellationObserved),
                        new OptimizationRunOptions(StoppingConditions.MaxIterations(1)));
                }

                if (!configuration.PeerEnteredSolve.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("The peer Group did not enter synchronous optimization.");
                }

                var batchPath = System.IO.Path.Combine(configuration.OutputRoot, "save-fault-peer");
                File.WriteAllText(System.IO.Path.Combine(batchPath, "traces"), "block trace directory");
                return new ExperimentGroupSetup(
                    CreateProblem(),
                    new SeedPositionOptimizer(),
                    new OptimizationRunOptions(StoppingConditions.MaxIterations(1))
                    {
                        Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
                    });
            },
            caseMaxConcurrency: 2);

        var exception = await Xunit.Assert.ThrowsAnyAsync<IOException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]),
            new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, output.Path)
            {
                BatchId = "save-fault-peer",
                SummaryMetrics = ExperimentSummaryMetrics.None,
                SavePosition = false,
                SaveTrace = true,
            })
            {
                GlobalMaxConcurrency = 2,
                Seeds = [1, 2],
            },
            callerCancellation.Token));

        Xunit.Assert.NotNull(exception);
        Xunit.Assert.True(peerObservedLoopCancellation);
        Xunit.Assert.False(callerCancellation.IsCancellationRequested);
        var rows = ExperimentCsvTestSupport.ReadCsv(System.IO.Path.Combine(output.Path, "save-fault-peer", "runs.csv"));
        Xunit.Assert.Single(rows);
    }

    [Xunit.Fact]
    public void CaseRejectsConcurrencyAboveRepetitionCount()
    {
        Xunit.Assert.Throws<ArgumentOutOfRangeException>(() => new ExperimentCase<object>(
            "invalid",
            new object(),
            repetitions: 1,
            static (_, _) => CreateSetup(),
            caseMaxConcurrency: 2));
    }

    private static ExperimentCase<RecordingCaseConfiguration> CreateRecordingCase(
        string id,
        int repetitions,
        int caseMaxConcurrency,
        ConcurrentQueue<string> factoryCalls,
        ConcurrentBag<SeedPositionOptimizer> optimizers)
    {
        return new ExperimentCase<RecordingCaseConfiguration>(
            id,
            new RecordingCaseConfiguration(factoryCalls, optimizers),
            repetitions,
            static (configuration, context) =>
            {
                configuration.FactoryCalls.Enqueue(
                    $"{context.CaseId}:{context.GroupIndex}:{string.Join(',', Enumerable.Range(context.FirstRepetition, context.RepetitionCount))}");
                var optimizer = new SeedPositionOptimizer();
                configuration.Optimizers.Add(optimizer);
                return new ExperimentGroupSetup(CreateProblem(), optimizer, StopImmediately());
            },
            caseMaxConcurrency);
    }

    private static ExperimentExecutionOptions CreateOptions(
        string root,
        string batchId,
        IReadOnlyList<ulong> seeds,
        int globalConcurrency = 1)
    {
        return new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, root)
        {
            BatchId = batchId,
            SummaryMetrics = ExperimentSummaryMetrics.None,
            SavePosition = false,
            SaveTrace = false,
        })
        {
            GlobalMaxConcurrency = globalConcurrency,
            Seeds = seeds,
        };
    }

    private static int Column(string[] header, string name) => Array.IndexOf(header, name);

    private static ContinuousProblem CreateProblem() =>
        new(1, new FirstCoordinateObjective(), CandidateRepairs.DoNothing);

    private static ExperimentGroupSetup CreateSetup() =>
        new(CreateProblem(), new SeedPositionOptimizer(), StopImmediately());

    private static OptimizationRunOptions StopImmediately() =>
        new(StoppingConditions.MaxIterations(0));

    private static OptimizationRunOptions StopAfterOneIteration() =>
        new(StoppingConditions.MaxIterations(1));

    private sealed record RecordingCaseConfiguration(
        ConcurrentQueue<string> FactoryCalls,
        ConcurrentBag<SeedPositionOptimizer> Optimizers);

    private sealed record SaveFailureConfiguration(CancellationTokenSource Cancellation, string BatchPath);

    private sealed record SaveFaultPeerConfiguration(
        string OutputRoot,
        ManualResetEventSlim PeerEnteredSolve,
        Action MarkLoopCancellationObserved);

    private sealed class FirstCoordinateObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class SeedPositionOptimizer : IOptimizer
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

    private sealed class CancelWhenPositionReadOptimizer(CancellationTokenSource cancellation) : IOptimizer
    {
        private readonly double[] _position = [1];

        public ReadOnlySpan<double> BestPosition
        {
            get
            {
                cancellation.Cancel();
                return _position;
            }
        }

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context) => BestEvaluation = context.Evaluate(_position);

        public void Advance()
        {
        }
    }

    private sealed class WaitForLoopCancellationOptimizer(
        ManualResetEventSlim enteredSolve,
        Action markLoopCancellationObserved) : IOptimizer
    {
        private readonly double[] _position = [1];
        private CancellationToken _loopToken;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _loopToken = context.CancellationToken;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
            enteredSolve.Set();
            if (!_loopToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException("The peer Group did not observe loop cancellation.");
            }

            markLoopCancellationObserved();
            throw new OperationCanceledException(_loopToken);
        }
    }

    private sealed class CancelOnSecondAdvanceOptimizer(CancellationTokenSource cancellation) : IOptimizer
    {
        private readonly double[] _position = [1];
        private OptimizationRunContext? _context;
        private int _advanceCount;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _context = context;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
            if (++_advanceCount == 2)
            {
                cancellation.Cancel();
                return;
            }

            BestEvaluation = _context!.Evaluate(_position);
        }
    }

    private sealed class FixedViolationConstraint(double violation) : IConstraint
    {
        public double EvaluateViolation(ReadOnlySpan<double> position) => violation;
    }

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

        public void Exit() => Interlocked.Decrement(ref _active);

        public void Dispose() => _requiredConcurrencyReached.Dispose();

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
