using System.Globalization;
using System.Text.Json;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>通过公共执行入口验证输出生命周期、计算隔离和错误边界。</summary>
public sealed class ExperimentOutputIntegrationTests
{
    [Xunit.Fact]
    public async Task CompletedCaseIsSavedBeforeAnotherCaseFinishes()
    {
        using var directory = new CsvTestDirectory();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var first = CreateCase("first", 3);
        var second = new ExperimentCase<object>("blocked", new object(), 1, (_, _) =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken))
            {
                throw new TimeoutException("The test did not release the second case.");
            }

            return Setup();
        });
        var execution = ExperimentRunner.RunAsync(new ExperimentDefinition([first, second]), directory.Options(), Xunit.TestContext.Current.CancellationToken);
        try
        {
            Xunit.Assert.True(entered.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken));
            var summary = directory.Summary("first");
            Xunit.Assert.Equal("Succeeded", summary["status"]);
            Xunit.Assert.Equal("3", summary["objective_sample_count"]);
            Xunit.Assert.Equal(3, directory.Runs("first").Count);
            using var exclusive = File.Open(System.IO.Path.Combine(directory.BatchPath, "case-first", "runs.csv"),
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            release.Set();
            await execution;
        }
    }

    [Xunit.Theory]
    [Xunit.InlineData(false)]
    [Xunit.InlineData(true)]
    public async Task CancellationDrainsAndSummarizesEveryPlannedRun(bool beforeStart)
    {
        using var directory = new CsvTestDirectory();
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var experimentCase = CreateCase("cancel", 4, onReset: _ =>
        {
            if (++calls == 2)
            {
                cancellation.Cancel();
            }
        });
        if (beforeStart)
        {
            cancellation.Cancel();
        }

        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), directory.Options(), cancellation.Token);
        var rows = directory.Runs("cancel");
        var summary = directory.Summary("cancel");
        Xunit.Assert.Equal(4, rows.Count);
        Xunit.Assert.Equal(beforeStart ? "NotStarted" : "Canceled", summary["status"]);
        string[] expectedStates = beforeStart ? ["NotStarted", "NotStarted", "NotStarted", "NotStarted"]
            : ["Succeeded", "Canceled", "NotStarted", "NotStarted"];
        Xunit.Assert.Equal(expectedStates, rows.Select(static row => row["status"]));
        Xunit.Assert.All(rows, static row => Xunit.Assert.Equal(row["status"] != "Succeeded", row["objective"].Length == 0));
        Xunit.Assert.Equal(beforeStart ? "0" : "1", summary["succeeded_count"]);
        Xunit.Assert.Equal(beforeStart ? "0" : "1", summary["canceled_count"]);
        Xunit.Assert.Equal(beforeStart ? "4" : "2", summary["not_started_count"]);
        Xunit.Assert.Equal(beforeStart ? 0 : 2, calls);
    }

    [Xunit.Fact]
    public async Task OutputFailureIsPropagatedWithoutRebuildingTheOptimizer()
    {
        using var directory = new CsvTestDirectory();
        var factoryCalls = 0;
        var resets = 0;
        FileStream? blocker = null;
        var experimentCase = new ExperimentCase<object>("io", new object(), 3, (_, _) =>
        {
            factoryCalls++;
            var runs = System.IO.Path.Combine(directory.BatchPath, "case-io", "runs.csv");
            blocker = new FileStream(runs, FileMode.Open, FileAccess.Read, FileShare.None);
            return Setup(_ => resets++);
        });

        try
        {
            await Xunit.Assert.ThrowsAnyAsync<IOException>(() => ExperimentRunner.RunAsync(
                new ExperimentDefinition([experimentCase]), directory.Options(), Xunit.TestContext.Current.CancellationToken));
        }
        finally
        {
            blocker?.Dispose();
        }

        Xunit.Assert.Equal(1, factoryCalls);
        Xunit.Assert.InRange(resets, 1, 3);
        Xunit.Assert.False(File.Exists(System.IO.Path.Combine(directory.BatchPath, "case-io", "summary.csv")));
    }

    [Xunit.Fact]
    public async Task OutputFailureCancelsOtherWorkersAndWaitsForThemToExit()
    {
        using var directory = new CsvTestDirectory();
        using var otherStarted = new ManualResetEventSlim();
        using var otherLeaving = new ManualResetEventSlim();
        using var releaseExit = new ManualResetEventSlim();
        using var otherExited = new ManualResetEventSlim();
        FileStream? blocker = null;
        var badFactories = 0;
        var otherFactories = 0;
        var bad = new ExperimentCase<object>("io", new object(), 2, (_, _) =>
        {
            Interlocked.Increment(ref badFactories);
            if (!otherStarted.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken))
            {
                throw new TimeoutException("The other worker did not start.");
            }

            blocker = new FileStream(System.IO.Path.Combine(directory.BatchPath, "case-io", "runs.csv"),
                FileMode.Open, FileAccess.Read, FileShare.None);
            return Setup();
        });
        var other = new ExperimentCase<object>("other", new object(), 2, (_, _) =>
        {
            Interlocked.Increment(ref otherFactories);
            return Setup(context =>
            {
                try
                {
                    using var canceled = new ManualResetEventSlim();
                    using var registration = context.CancellationToken.Register(canceled.Set);
                    otherStarted.Set();
                    if (!canceled.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken))
                    {
                        throw new TimeoutException("The output failure did not cancel the other worker.");
                    }

                    otherLeaving.Set();
                    if (!releaseExit.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken))
                    {
                        throw new TimeoutException("The test did not release the other worker.");
                    }

                    context.CancellationToken.ThrowIfCancellationRequested();
                }
                finally
                {
                    otherExited.Set();
                }
            });
        });
        var execution = ExperimentRunner.RunAsync(new ExperimentDefinition([bad, other]), directory.Options(concurrency: 2), Xunit.TestContext.Current.CancellationToken);
        var observedCancellation = false;
        var completedBeforeExit = false;
        try
        {
            try
            {
                observedCancellation = otherLeaving.Wait(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken);
                completedBeforeExit = execution.IsCompleted;
            }
            finally
            {
                releaseExit.Set();
            }

            await Xunit.Assert.ThrowsAnyAsync<IOException>(() => execution);
        }
        finally
        {
            blocker?.Dispose();
        }

        Xunit.Assert.True(observedCancellation);
        Xunit.Assert.False(completedBeforeExit);
        Xunit.Assert.True(otherExited.IsSet);
        Xunit.Assert.Equal(1, badFactories);
        Xunit.Assert.Equal(1, otherFactories);
        Xunit.Assert.False(File.Exists(System.IO.Path.Combine(directory.BatchPath, "case-io", "summary.csv")));
    }

    [Xunit.Fact]
    public async Task OutputKeepsFixedBudgetResultsAndWritesTraceCombinations()
    {
        foreach (var collectTrace in new[] { false, true })
        {
            foreach (var saveTrace in new[] { false, true })
            {
                using var directory = new CsvTestDirectory();
                var experiment = new ExperimentDefinition([CreateCase("stable", 4, collectTrace: collectTrace)]);
                await ExperimentRunner.RunAsync(experiment, directory.Options(saveTrace: saveTrace), Xunit.TestContext.Current.CancellationToken);
                foreach (var row in directory.Runs("stable"))
                {
                    var repetition = int.Parse(row["repetition_index"], CultureInfo.InvariantCulture);
                    var seed = (ulong)(71 + repetition);
                    var setup = Setup(collectTrace: collectTrace);
                    var expected = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, seed, Xunit.TestContext.Current.CancellationToken);
                    Xunit.Assert.Equal(seed.ToString(CultureInfo.InvariantCulture), row["seed"]);
                    Xunit.Assert.Equal(expected.BestEvaluation.Objective.ToString("R", CultureInfo.InvariantCulture), row["objective"]);
                    Xunit.Assert.Equal("true", row["is_feasible"]);
                    Xunit.Assert.Equal("0", row["total_violation"]);
                    Xunit.Assert.Equal("0", row["max_violation"]);
                    Xunit.Assert.Equal("0", row["violated_count"]);
                    Xunit.Assert.Equal(expected.Iterations.ToString(CultureInfo.InvariantCulture), row["iterations"]);
                    Xunit.Assert.Equal(expected.Evaluations.ToString(CultureInfo.InvariantCulture), row["evaluations"]);
                    using var position = JsonDocument.Parse(row["position"]);
                    Xunit.Assert.Equal(setup.Optimizer.BestPosition.ToArray(), position.RootElement.EnumerateArray().Select(static value => value.GetDouble()));
                    if (collectTrace && saveTrace)
                    {
                        var trace = CsvTestData.Read(System.IO.Path.Combine(directory.BatchPath, "case-stable", row["trace_file"]));
                        Xunit.Assert.Equal(expected.Trace.Count, trace.Count);
                        for (var index = 0; index < trace.Count; index++)
                        {
                            var point = expected.Trace[index];
                            Xunit.Assert.Equal(row["seed"], trace[index]["seed"]);
                            Xunit.Assert.Equal(point.Iteration.ToString(CultureInfo.InvariantCulture), trace[index]["iterations"]);
                            Xunit.Assert.Equal(point.Evaluations.ToString(CultureInfo.InvariantCulture), trace[index]["evaluations"]);
                            Xunit.Assert.Equal(point.BestEvaluation.Objective.ToString("R", CultureInfo.InvariantCulture), trace[index]["objective"]);
                            Xunit.Assert.Equal(row["is_feasible"], trace[index]["is_feasible"]);
                            Xunit.Assert.Matches("^[0-9]+\\.[0-9]{3}$", trace[index]["elapsed_ms"]);
                        }
                    }
                    else
                    {
                        Xunit.Assert.Empty(row["trace_file"]);
                    }
                }
            }
        }
    }

    [Xunit.Fact]
    public async Task ParallelCasesPreserveConditionsSeedsAndUniqueRows()
    {
        using var directory = new CsvTestDirectory();
        var marker = new CountingText("中文,\"名称\"\n下一行");
        var source = new Dictionary<string, object?> { ["description"] = marker, ["nullable"] = null };
        var first = CreateCase("a/b", 31, groups: 4, conditions: source);
        source["description"] = "changed association";
        var second = CreateCase("a\\b", 17, groups: 3, conditions: new Dictionary<string, object?> { ["size"] = 17 });
        await ExperimentRunner.RunAsync(new ExperimentDefinition([first, second]), directory.Options(concurrency: 4), Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(1, marker.Calls);
        var caseDirectories = Directory.GetDirectories(directory.BatchPath);
        Xunit.Assert.Equal(2, caseDirectories.Length);
        foreach (var caseDirectory in caseDirectories)
        {
            var rows = CsvTestData.Read(System.IO.Path.Combine(caseDirectory, "runs.csv"));
            var summary = Xunit.Assert.Single(CsvTestData.Read(System.IO.Path.Combine(caseDirectory, "summary.csv")));
            var count = summary["case_id"] == "a/b" ? 31 : 17;
            Xunit.Assert.Equal(count, rows.Count);
            Xunit.Assert.Equal(Enumerable.Range(0, count), rows.Select(row => int.Parse(row["repetition_index"], CultureInfo.InvariantCulture)).Order());
            Xunit.Assert.Equal(count.ToString(CultureInfo.InvariantCulture), summary["succeeded_count"]);
            var groupSizes = rows.GroupBy(static row => row["group_index"])
                .OrderBy(static group => int.Parse(group.Key, CultureInfo.InvariantCulture))
                .Select(static group => group.Count());
            int[] expectedGroupSizes = count == 31 ? [8, 8, 8, 7] : [6, 6, 5];
            Xunit.Assert.Equal(expectedGroupSizes, groupSizes);
            Xunit.Assert.All(rows, row =>
            {
                Xunit.Assert.Equal(summary["batch_id"], row["batch_id"]);
                Xunit.Assert.Equal(summary["case_id"], row["case_id"]);
                Xunit.Assert.Equal((71UL + ulong.Parse(row["repetition_index"], CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture), row["seed"]);
            });
            if (summary["case_id"] == "a/b")
            {
                Xunit.Assert.Equal(marker.Text, summary["description"]);
                Xunit.Assert.All(rows, row => Xunit.Assert.Equal(marker.Text, row["description"]));
            }
        }

        foreach (var file in Directory.EnumerateFiles(directory.BatchPath, "*.csv", SearchOption.AllDirectories))
        {
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    [Xunit.Fact]
    public async Task PreparationFailuresDoNotStartFactories()
    {
        using var directory = new CsvTestDirectory();
        var calls = 0;
        var experimentCase = new ExperimentCase<object>("bad", new object(), 1, (_, _) =>
        {
            calls++;
            return Setup();
        }, conditions: new Dictionary<string, object?> { ["position"] = 123 });
        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => ExperimentRunner.RunAsync(
            new ExperimentDefinition([experimentCase]), directory.Options(savePosition: false), Xunit.TestContext.Current.CancellationToken));
        Xunit.Assert.Equal(0, calls);

        var targetFile = System.IO.Path.Combine(directory.Path, "file");
        File.WriteAllText(targetFile, "occupied");
        var valid = new ExperimentCase<object>("valid", new object(), 1, (_, _) =>
        {
            calls++;
            return Setup();
        });
        await Xunit.Assert.ThrowsAnyAsync<IOException>(() => ExperimentRunner.RunAsync(new ExperimentDefinition([valid]),
            new ExperimentExecutionOptions(new ExperimentOutputOption(ExperimentOutputType.Csv, targetFile)), Xunit.TestContext.Current.CancellationToken));
        Xunit.Assert.Equal(0, calls);
    }

    [Xunit.Fact]
    public void ExecutionApiRequiresOutputAndDoesNotExposeResultTypes()
    {
        var method = Xunit.Assert.Single(typeof(ExperimentRunner).GetMethods(), static method => method.Name == "RunAsync");
        Xunit.Assert.Equal(typeof(Task), method.ReturnType);
        Xunit.Assert.False(method.GetParameters()[1].IsOptional);
        Xunit.Assert.Throws<ArgumentNullException>(() => new ExperimentExecutionOptions(null!));
        var exported = typeof(ExperimentRunner).Assembly.GetExportedTypes();
        foreach (var name in new[] { "ExperimentResult", "ExperimentCaseResult", "ExperimentRunResult", "BestPositionMatrix",
            "NumericStatistics", "DurationStatistics", "ExperimentRunCounts", "ExperimentStatistics", "ExperimentExecutionStatus" })
        {
            Xunit.Assert.DoesNotContain(exported, type => type.Name == name);
        }
    }
    private static ExperimentCase<object> CreateCase(string id, int repetitions, int groups = 1,
        Action<OptimizationRunContext>? onReset = null, bool collectTrace = false, IReadOnlyDictionary<string, object?>? conditions = null)
        => new(id, new object(), repetitions, (_, _) => Setup(onReset, collectTrace), groups, conditions);

    private static ExperimentGroupSetup Setup(Action<OptimizationRunContext>? onReset = null, bool collectTrace = false)
        => new(new ContinuousProblem(1, new CoordinateObjective(), CandidateRepairs.DoNothing), new SeedOptimizer(onReset),
            new OptimizationRunOptions(StoppingConditions.MaxIterations(0))
            {
                Trace = collectTrace ? new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration) : OptimizationTraceOptions.None,
            });

    private sealed class CoordinateObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class SeedOptimizer(Action<OptimizationRunContext>? onReset) : IOptimizer
    {
        private readonly double[] _position = new double[1];
        public ReadOnlySpan<double> BestPosition => _position;
        public Evaluation BestEvaluation { get; private set; }
        public void ResetForRun(OptimizationRunContext context)
        {
            onReset?.Invoke(context);
            _position[0] = context.Seed;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance() { }
    }

    private sealed class CountingText(string text)
    {
        public string Text => text;
        public int Calls { get; private set; }
        public override string ToString()
        {
            Calls++;
            return Text;
        }
    }

}
