using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;
using Microsoft.VisualBasic.FileIO;
using SearchOption = System.IO.SearchOption;

namespace Anastasya.Metaheuristics.OutputHarness;

// Private verification executable: the reference driver is intentionally not a library API.
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        WriteIndented = true,
    };

    private static async Task Main(string[] args)
    {
        if (args.Length < 2)
        {
            throw new ArgumentException("Usage: OutputHarness <measure|interop|verify-crashes|verify-truncation|verify-concurrent-batches> <output-directory> [samples]");
        }

        var directory = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(directory);
        switch (args[0])
        {
            case "measure":
                await Measure(directory, args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3).ConfigureAwait(false);
                break;
            case "interop":
                await Interop(directory).ConfigureAwait(false);
                break;
            case "verify-crashes":
                await VerifyCrashes(directory).ConfigureAwait(false);
                VerifyTruncation();
                break;
            case "verify-truncation":
                VerifyTruncation();
                break;
            case "verify-concurrent-batches":
                await VerifyConcurrentBatches(directory).ConfigureAwait(false);
                break;
            case "concurrent-batch-child":
                await ConcurrentBatchChild(directory, args[2], args[3]).ConfigureAwait(false);
                break;
            case "crash-run":
                await CrashDuringRun(directory).ConfigureAwait(false);
                break;
            case "crash-write":
                CrashDuringWrite(directory);
                break;
            default:
                throw new ArgumentException($"Unknown mode: {args[0]}");
        }
    }

    private static async Task Measure(string directory, int samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
        File.WriteAllText(Path.Combine(directory, "environment.json"), JsonSerializer.Serialize(new
        {
            Runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            OS = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.ProcessorCount,
            Stopwatch.Frequency,
            Samples = samples,
            Cases = 2,
            GroupsPerCase = 2,
            Concurrency = 2,
            Dimension = 32,
            Iterations = 8,
            SeedPolicy = "ulong.MaxValue - repetitionIndex",
            Notes = "Wall time includes output preparation and final drain, and excludes result readback. Allocations use GC.GetTotalAllocatedBytes(true), including the process resource sampler. Formal wall/allocations use the default FileStream factory. process_handle_peak samples all process handle types every 10ms as auxiliary evidence. output_file_handle_peak comes from a separate identical-configuration diagnostic, counting each real output CSV/trace FileStream open and Dispose under a private harness lock. The one short-lived preparation .claim handle is excluded from this CSV-stream metric. The diagnostic asserts zero retained streams and a structural peak upper bound of four (two Case runs streams plus two trace/summary streams). Output run_mean_ms averages F3 CSV values; reference uses Summary.Duration ticks. Reference uses the same explicit seeds, group splits, workers and objective; it releases each Summary immediately and writes no files, so its output file peak is zero.",
        }, JsonOptions));
        using var csv = new StreamWriter(Path.Combine(directory, "measurements.csv"), append: false, new UTF8Encoding(false));
        csv.WriteLine("workload,content,capacity_bytes,sample,runs,inner_work,wall_ms,allocated_bytes,run_mean_ms,process_handle_peak,output_file_handle_peak,writer_ns_per_record");
        foreach (var workload in new[] { "micro", "milli" })
        {
            var configuration = new Workload(32, 8, workload == "micro" ? 1 : 256);
            var repetitions = workload == "micro" ? 200 : 24;
            foreach (var content in new[] { "scalar", "position", "trace" })
            {
                // Warm the real optimizer/Core/formatting paths before collecting any sample.
                await RunReference(configuration, content, 4).ConfigureAwait(false);
                await RunMeasuredExperiment(Path.Combine(directory, "warmup"), configuration, content, 4, 4096).ConfigureAwait(false);
                for (var sample = 0; sample < samples; sample++)
                {
                    // Rotate capacities to avoid assigning every large buffer to the same time position.
                    int[] capacities = [0, 1, 4096, 16384, 65536, 262144];
                    foreach (var capacity in capacities.Skip(sample % capacities.Length).Concat(capacities.Take(sample % capacities.Length)))
                    {
                        var sampleDirectory = Path.Combine(directory, $"{workload}-{content}-{capacity}-{sample}-{Guid.NewGuid():N}");
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
                        using var resources = new ResourceSampler();
                        var stopwatch = Stopwatch.StartNew();
                        var meanRun = 0.0;
                        if (capacity == 0)
                        {
                            meanRun = await RunReference(configuration, content, repetitions).ConfigureAwait(false);
                        }
                        else
                        {
                            await RunMeasuredExperiment(sampleDirectory, configuration, content, repetitions, capacity).ConfigureAwait(false);
                        }

                        stopwatch.Stop();
                        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
                        resources.Stop();
                        if (capacity != 0)
                        {
                            meanRun = Directory.GetFiles(sampleDirectory, "runs.csv", SearchOption.AllDirectories)
                                .SelectMany(ReadRows)
                                .Average(static row => double.Parse(row["duration_ms"], CultureInfo.InvariantCulture));
                        }

                        var writerCost = capacity == 0 ? 0 : MeasureWriter(Path.Combine(sampleDirectory, "writer"), configuration, content, capacity);
                        var outputFilePeak = 0;
                        if (capacity != 0)
                        {
                            var handles = new OutputFileHandles();
                            await RunMeasuredExperiment(Path.Combine(sampleDirectory, "resource-diagnostic"), configuration, content, repetitions, capacity, handles.Open).ConfigureAwait(false);
                            if (handles.Current != 0 || handles.Peak is < 1 or > 4)
                            {
                                throw new InvalidOperationException("Output file handle lifetime or concurrency exceeded the diagnostic bounds.");
                            }

                            outputFilePeak = handles.Peak;
                        }

                        var fields = new object[]
                        {
                            workload, content, capacity, sample, repetitions * 2, configuration.InnerWork,
                            stopwatch.Elapsed.TotalMilliseconds, allocated, meanRun, resources.HandlePeak, outputFilePeak, writerCost,
                        };
                        csv.WriteLine(string.Join(',', fields.Select(static value => Convert.ToString(value, CultureInfo.InvariantCulture))));
                        csv.Flush();
                        Console.WriteLine($"measured {workload} {content} capacity={capacity} sample={sample} wall_ms={stopwatch.Elapsed.TotalMilliseconds:F3}");
                    }
                }
            }
        }
    }

    private static async Task RunMeasuredExperiment(string directory, Workload configuration, string content, int repetitions, int capacity, Func<string, FileMode, Stream>? openStream = null)
    {
        var experiment = CreateExperiment(configuration, content, repetitions);
        await ExperimentRunner.RunAsync(experiment, Options(directory, content, repetitions), capacity, CancellationToken.None, openStream).ConfigureAwait(false);
    }

    private static async Task<double> RunReference(Workload configuration, string content, int repetitions)
    {
        var experiment = CreateExperiment(configuration, content, repetitions);
        var seeds = Seeds(repetitions);
        var plans = Enumerable.Range(0, 2).SelectMany(group => experiment.Cases.Select(experimentCase =>
        {
            var size = experimentCase.Repetitions / experimentCase.RunGroupCount;
            var remainder = experimentCase.Repetitions % experimentCase.RunGroupCount;
            return (Case: experimentCase, Group: group, Start: (group * size) + Math.Min(group, remainder), Count: size + (group < remainder ? 1 : 0));
        })).ToArray();
        var next = -1;
        long totalTicks = 0;
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            while (Interlocked.Increment(ref next) is var index && index < plans.Length)
            {
                var plan = plans[index];
                var indices = Enumerable.Range(plan.Start, plan.Count).ToArray();
                var context = new ExperimentGroupContext(plan.Case.Id, plan.Group, indices, indices.Select(item => seeds[item]).ToArray(), CancellationToken.None);
                var setup = plan.Case.CreateGroup(context);
                foreach (var repetition in indices)
                {
                    var summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, seeds[repetition]);
                    Interlocked.Add(ref totalTicks, summary.Duration.Ticks);
                }
            }
        }))).ConfigureAwait(false);
        return TimeSpan.FromTicks(totalTicks).TotalMilliseconds / (repetitions * 2);
    }

    private static double MeasureWriter(string directory, Workload configuration, string content, int capacity)
    {
        const int count = 64;
        var experiment = CreateExperiment(configuration, content, count);
        var setup = CreateSetup(configuration, content == "trace");
        var summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, ulong.MaxValue);
        var statistics = ExperimentStatisticsCalculator.Create(
            new ExperimentRunCounts(count, 0, 0, 0), count,
            Enumerable.Repeat(new RunMetrics(summary.Iterations, summary.Evaluations, summary.Duration.Ticks), count).ToArray(),
            Enumerable.Repeat(summary.BestEvaluation.Objective, count).ToArray());
        using var output = CsvExperimentOutput.Prepare([experiment.Cases[0]], Options(directory, content, count).Output, 2, capacity);
        var stopwatch = Stopwatch.StartNew();
        for (var repetition = 0; repetition < count; repetition++)
        {
            output.Cases[0].WriteRun(0, repetition, ulong.MaxValue - (ulong)repetition, ExperimentExecutionStatus.Succeeded, summary, setup.Optimizer.BestPosition, null);
        }

        output.Cases[0].Complete(ExperimentExecutionStatus.Succeeded, statistics);
        stopwatch.Stop();
        return stopwatch.Elapsed.TotalNanoseconds / count;
    }

    private static ExperimentDefinition CreateExperiment(Workload workload, string content, int repetitions) => new(
        Enumerable.Range(0, 2).Select(index => new ExperimentCase<Workload>(
            $"measure-{index}", workload, repetitions,
            (_, _) => CreateSetup(workload, content == "trace"), runGroupCount: 2,
            conditions: new Dictionary<string, object?> { ["workload"] = workload.InnerWork, ["content"] = content })));

    private static ExperimentExecutionOptions Options(string directory, string content, int repetitions) => new(
        new ExperimentOutputOption(ExperimentOutputType.Csv, directory)
        {
            SavePosition = content != "scalar",
            SaveTrace = content == "trace",
        })
    {
        GlobalMaxConcurrency = 2,
        Seeds = Seeds(repetitions),
    };

    private static ulong[] Seeds(int count) => Enumerable.Range(0, count).Select(static index => ulong.MaxValue - (ulong)index).ToArray();

    private static ExperimentGroupSetup CreateSetup(Workload workload, bool trace) => new(
        new ContinuousProblem(workload.Dimension, new WorkObjective(workload.InnerWork), CandidateRepairs.DoNothing),
        new WorkOptimizer(workload.Dimension),
        new OptimizationRunOptions(StoppingConditions.MaxIterations(workload.Iterations))
        {
            Trace = new OptimizationTraceOptions(trace ? OptimizationTraceMode.EveryIteration : OptimizationTraceMode.None),
        });

    private static async Task Interop(string directory)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var expected = new List<object>();
            foreach (var count in new[] { 30, 70 })
            {
                var experimentCase = new ExperimentCase<int>("interop", count, count,
                    static (_, _) => InteropSetup(), runGroupCount: 2,
                    conditions: new Dictionary<string, object?>
                    {
                        ["study"] = "NA",
                        ["text"] = "中文,\"quoted\"\r\n第二行",
                        ["nullable"] = null,
                        ["default_format"] = 1.25,
                    });
                await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), Options(directory, "trace", count)).ConfigureAwait(false);
                foreach (var (seed, index) in Seeds(count).Select(static (seed, index) => (seed, index)))
                {
                    var setup = InteropSetup();
                    var summary = OptimizationRunner.Execute(setup.Problem, setup.Optimizer, setup.RunOptions, seed);
                    expected.Add(new
                    {
                        BatchRuns = count,
                        RepetitionIndex = index,
                        Seed = seed.ToString(CultureInfo.InvariantCulture),
                        summary.Iterations,
                        summary.Evaluations,
                        Objective = summary.BestEvaluation.Objective,
                        summary.BestEvaluation.Constraints.IsFeasible,
                        summary.BestEvaluation.Constraints.TotalViolation,
                        summary.BestEvaluation.Constraints.MaxViolation,
                        summary.BestEvaluation.Constraints.ViolatedCount,
                        Position = setup.Optimizer.BestPosition.ToArray(),
                        TracePoints = summary.Trace.Count,
                    });
                }
            }

            File.WriteAllText(Path.Combine(directory, "expected.json"), JsonSerializer.Serialize(expected, JsonOptions));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        Console.WriteLine("interop fixture complete: 30 + 70 runs, named floating positions, multiline text, full ulong seeds, Core reference expected.json");
    }

    private static ExperimentGroupSetup InteropSetup() => new(
        new ContinuousProblem(4, new FirstComponentObjective(), CandidateRepairs.DoNothing), new InteropOptimizer(),
        new OptimizationRunOptions(StoppingConditions.MaxIterations(2))
        {
            Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
        });

    private static async Task CrashDuringRun(string directory)
    {
        var starts = 0;
        var experimentCase = new ExperimentCase<int>("crash", 0, 1000,
            (_, _) => new ExperimentGroupSetup(
                new ContinuousProblem(1, new FirstComponentObjective(), CandidateRepairs.DoNothing),
                new BlockingOptimizer(() =>
                {
                    if (Interlocked.Increment(ref starts) == 41)
                    {
                        SignalAndBlock(new Signal(Directory.GetFiles(directory, "runs.csv", SearchOption.AllDirectories).Single(), 1, "crash-run"));
                    }
                }),
                new OptimizationRunOptions(StoppingConditions.MaxIterations(1))
                {
                    Trace = new OptimizationTraceOptions(OptimizationTraceMode.EveryIteration),
                }),
            conditions: new Dictionary<string, object?> { ["text"] = "中文,\"quoted\"\nnext" });
        await ExperimentRunner.RunAsync(new ExperimentDefinition([experimentCase]), Options(directory, "trace", 1000), 4096, CancellationToken.None).ConfigureAwait(false);
    }

    private static void CrashDuringWrite(string directory)
    {
        var path = Path.Combine(directory, "runs.csv");
        var stream = new PrefixBlockingStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), path);
        using var writer = new CsvBufferedWriter(stream, 64);
        writer.Write(CsvFormat.Record(["id", "text"]));
        writer.Write(CsvFormat.Record(["saved", "中文,\"quoted\"\r\nline"]));
        writer.Flush();
        stream.Armed = true;
        // The next write stops inside a multi-byte character after flushing its real prefix.
        writer.Write(CsvFormat.Record(["partial", new string('x', 80) + "中文\n\"tail\""]));
    }

    private static void SignalAndBlock(Signal signal)
    {
        Console.WriteLine(JsonSerializer.Serialize(signal));
        Console.Out.Flush();
        using var blocked = new ManualResetEvent(false);
        blocked.WaitOne();
    }

    private static async Task VerifyCrashes(string directory)
    {
        var results = new List<object>();
        foreach (var mode in new[] { "crash-run", "crash-write" })
        {
            var childDirectory = Path.Combine(directory, $"{mode}-{Guid.NewGuid():N}");
            using var process = new Process { StartInfo = ChildStart(mode, childDirectory) };
            process.Start();
            try
            {
                var signalText = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Child exited before signaling: {await process.StandardError.ReadToEndAsync().ConfigureAwait(false)}");
                var signal = JsonSerializer.Deserialize<Signal>(signalText)!;
                var before = CompletePrefix(ReadSharedBytes(signal.Path));
                var beforeRows = ParseRows(before);
                if (beforeRows.Count < signal.MinimumRecords + 1 || File.Exists(Path.Combine(Path.GetDirectoryName(signal.Path)!, "summary.csv")))
                {
                    throw new InvalidOperationException("Expected saved complete run records and no completed summary.");
                }

                if (mode == "crash-run")
                {
                    if (beforeRows.Count - 1 >= 40)
                    {
                        throw new InvalidOperationException("Expected some submitted recent rows to remain in the finite buffer.");
                    }

                    var traceColumn = Array.IndexOf(beforeRows[0], "trace_file");
                    foreach (var row in beforeRows.Skip(1))
                    {
                        var trace = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(signal.Path)!, row[traceColumn]));
                        if (!trace.AsSpan().SequenceEqual(CompletePrefix(trace)) || ParseRows(trace).Count != 3)
                        {
                            throw new InvalidOperationException("A saved run must reference a complete closed trace.");
                        }
                    }
                }

                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
                var allBytes = File.ReadAllBytes(signal.Path);
                var after = CompletePrefix(allBytes);
                if (!before.AsSpan().SequenceEqual(after) || ParseRows(after).Count != beforeRows.Count)
                {
                    throw new InvalidOperationException("Terminating a later run/write changed the previously saved complete records.");
                }

                if (mode == "crash-write" && (after.Length == allBytes.Length || beforeRows[1][1] != "中文,\"quoted\"\r\nline"))
                {
                    throw new InvalidOperationException("Write interruption must leave a rejected UTF-8/record tail and preserve saved multiline text.");
                }

                results.Add(new { Mode = mode, CompleteRecords = beforeRows.Count - 1, FileBytes = allBytes.Length, AcceptedBytes = after.Length, SummaryPresent = false });
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
        }

        File.WriteAllText(Path.Combine(directory, "crashes.json"), JsonSerializer.Serialize(results, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(results));
    }

    private static async Task VerifyConcurrentBatches(string directory)
    {
        const int processCount = 4;
        var token = Guid.NewGuid().ToString("N");
        var barrier = Path.Combine(directory, $".barrier-{token}");
        Directory.CreateDirectory(barrier);
        var children = new List<(string Id, Process Child, Task<string> Error)>();
        try
        {
            for (var index = 0; index < processCount; index++)
            {
                var id = $"concurrent-{token}-{index}";
                var start = ChildStart("concurrent-batch-child", directory);
                start.ArgumentList.Add(id);
                start.ArgumentList.Add(barrier);
                var child = new Process { StartInfo = start };
                child.Start();
                children.Add((id, child, child.StandardError.ReadToEndAsync()));
            }

            await WaitForFiles(children.Select(item => Path.Combine(barrier, item.Id + ".ready")).ToArray()).ConfigureAwait(false);
            File.WriteAllBytes(Path.Combine(barrier, "release"), []);
            await Task.WhenAll(children.Select(static item => item.Child.WaitForExitAsync())).WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            var batchIds = new HashSet<string>(StringComparer.Ordinal);
            var reports = new List<object>();
            foreach (var (id, child, error) in children)
            {
                if (child.ExitCode != 0)
                {
                    throw new InvalidOperationException($"Concurrent child {id} failed: {await error.ConfigureAwait(false)}");
                }

                var batch = Directory.GetDirectories(directory, "batch-*")
                    .Single(path => Directory.Exists(Path.Combine(path, "case-" + id)));
                var caseDirectory = Path.Combine(batch, "case-" + id);
                var rows = ReadRows(Path.Combine(caseDirectory, "runs.csv")).ToArray();
                var summary = ReadRows(Path.Combine(caseDirectory, "summary.csv")).Single();
                var batchId = summary["batch_id"];
                if (!batchIds.Add(batchId) || Path.GetFileName(batch) != "batch-" + batchId
                    || Directory.GetDirectories(batch).Length != 1 || rows.Length != 4
                    || summary["case_id"] != id || summary["status"] != "Succeeded" || summary["succeeded_count"] != "4"
                    || !rows.Select(static row => int.Parse(row["repetition_index"], CultureInfo.InvariantCulture)).Order().SequenceEqual(Enumerable.Range(0, 4))
                    || rows.Any(row => row["batch_id"] != batchId || row["case_id"] != id || row["process"] != id || row["status"] != "Succeeded"))
                {
                    throw new InvalidOperationException("Concurrent processes mixed batch identities, directories, or Case contents.");
                }

                reports.Add(new { CaseId = id, BatchId = batchId, Directory = batch, Runs = rows.Length });
            }

            if (Directory.EnumerateFiles(directory, "*.claim").Any())
            {
                throw new InvalidOperationException("Batch directory claims remained after all children completed.");
            }

            File.WriteAllText(Path.Combine(directory, "concurrent-batches.json"), JsonSerializer.Serialize(reports, JsonOptions));
            Console.WriteLine($"concurrent batches verified: {processCount} processes, {batchIds.Count} distinct batches, 16 runs, no mixed content or residual claims");
        }
        finally
        {
            foreach (var (_, child, _) in children)
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync().ConfigureAwait(false);
                }

                child.Dispose();
            }

            Directory.Delete(barrier, recursive: true);
        }
    }

    private static async Task ConcurrentBatchChild(string directory, string id, string barrier)
    {
        var item = new ExperimentCase<int>(id, 0, 4,
            static (_, _) => CreateSetup(new Workload(2, 1, 1), trace: false),
            conditions: new Dictionary<string, object?> { ["process"] = id });
        var options = Options(directory, "scalar", 4);
        File.WriteAllBytes(Path.Combine(barrier, id + ".ready"), []);
        await WaitForFiles([Path.Combine(barrier, "release")]).ConfigureAwait(false);
        await ExperimentRunner.RunAsync(new ExperimentDefinition([item]), options).ConfigureAwait(false);
    }

    private static async Task WaitForFiles(string[] paths)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (paths.Any(static path => !File.Exists(path)))
        {
            await Task.Delay(5, timeout.Token).ConfigureAwait(false);
        }
    }

    private static ProcessStartInfo ChildStart(string mode, string directory)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        }

        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(directory);
        return start;
    }

    private static void VerifyTruncation()
    {
        var records = new[]
        {
            CsvFormat.Record(["id", "text"]), CsvFormat.Record(["one", "中文,\"quoted\"\r\nnext"]),
            CsvFormat.Record(["two", "é🙂\nlast"]),
        };
        var bytes = records.SelectMany(static record => record).ToArray();
        for (var length = 0; length <= bytes.Length; length++)
        {
            var accepted = CompletePrefix(bytes.AsSpan(0, length));
            var expectedLength = 0;
            foreach (var record in records)
            {
                if (expectedLength + record.Length > length)
                {
                    break;
                }

                expectedLength += record.Length;
            }

            if (accepted.Length != expectedLength || !accepted.AsSpan().SequenceEqual(bytes.AsSpan(0, expectedLength)))
            {
                throw new InvalidOperationException($"Incorrect complete-record boundary at byte {length}.");
            }

            _ = new UTF8Encoding(false, true).GetString(accepted);
            _ = ParseRows(accepted);
        }

        Console.WriteLine($"truncation verified at all {bytes.Length + 1} byte boundaries");
    }

    // UTF-8 is decoded only after the last quote-aware LF. Doubled quotes toggle twice.
    private static byte[] CompletePrefix(ReadOnlySpan<byte> bytes)
    {
        var quoted = false;
        var boundary = 0;
        for (var index = 0; index < bytes.Length; index++)
        {
            if (bytes[index] == (byte)'"')
            {
                quoted = !quoted;
            }
            else if (bytes[index] == (byte)'\n' && !quoted)
            {
                boundary = index + 1;
            }
        }

        return bytes[..boundary].ToArray();
    }

    private static List<string[]> ParseRows(byte[] bytes)
    {
        using var reader = new StringReader(new UTF8Encoding(false, true).GetString(bytes));
        using var parser = new TextFieldParser(reader) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        var rows = new List<string[]>();
        while (!parser.EndOfData)
        {
            rows.Add(parser.ReadFields()!);
        }

        return rows;
    }

    private static byte[] ReadSharedBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static IEnumerable<Dictionary<string, string>> ReadRows(string path)
    {
        var rows = ParseRows(File.ReadAllBytes(path));
        return rows.Skip(1).Select(row => rows[0].Zip(row).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal));
    }

    private sealed record Workload(int Dimension, int Iterations, int InnerWork);

    private sealed record Signal(string Path, int MinimumRecords, string Mode);

    private sealed class WorkObjective(int innerWork) : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position)
        {
            var sum = 0.0;
            foreach (var component in position)
            {
                var value = component;
                for (var iteration = 0; iteration < innerWork; iteration++)
                {
                    value = Math.Sin(value) + 0.125;
                }

                sum += value * value;
            }

            return sum;
        }
    }

    private sealed class WorkOptimizer(int dimension) : IOptimizer
    {
        private readonly double[] _position = new double[dimension];
        private OptimizationRunContext? _context;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _context = context;
            for (var index = 0; index < _position.Length; index++)
            {
                _position[index] = context.Random.NextDouble();
            }

            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance()
        {
            for (var index = 0; index < _position.Length; index++)
            {
                _position[index] *= 0.9;
            }

            BestEvaluation = _context!.Evaluate(_position);
        }
    }

    private sealed class FirstComponentObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => position[0];
    }

    private sealed class InteropOptimizer : IOptimizer
    {
        private readonly double[] _position = [0, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        private OptimizationRunContext? _context;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _context = context;
            _position[0] = context.Random.NextDouble();
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance() => BestEvaluation = _context!.Evaluate(_position);
    }

    private sealed class BlockingOptimizer(Action beforeReset) : IOptimizer
    {
        private readonly double[] _position = [1.25];
        private OptimizationRunContext? _context;

        public ReadOnlySpan<double> BestPosition => _position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            beforeReset();
            _context = context;
            BestEvaluation = context.Evaluate(_position);
        }

        public void Advance() => BestEvaluation = _context!.Evaluate(_position);
    }

    private sealed class PrefixBlockingStream(FileStream stream, string path) : Stream
    {
        internal bool Armed { get; set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => stream.Length;

        public override long Position { get => stream.Position; set => throw new NotSupportedException(); }

        public override void Flush() => stream.Flush(flushToDisk: false);

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!Armed)
            {
                stream.Write(buffer);
                return;
            }

            var prefixLength = buffer.IndexOf((byte)0xE4) + 1;
            if (prefixLength <= 0)
            {
                throw new InvalidOperationException("Expected a multi-byte Chinese character in the interrupted write.");
            }

            stream.Write(buffer[..prefixLength]);
            stream.Flush(flushToDisk: false);
            SignalAndBlock(new Signal(path, 1, "crash-write"));
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                stream.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    // The lock makes real file opens/closes and counter updates one diagnostic operation.
    // It is used only in the separate resource run, outside formal cost measurements.
    private sealed class OutputFileHandles
    {
        private readonly object _gate = new();

        internal int Current { get; private set; }

        internal int Peak { get; private set; }

        internal CountingStream Open(string path, FileMode mode)
        {
            lock (_gate)
            {
                var stream = new FileStream(path, mode, FileAccess.Write, FileShare.Read);
                Current++;
                Peak = Math.Max(Peak, Current);
                return new CountingStream(stream, this);
            }
        }

        internal void Close(FileStream stream)
        {
            lock (_gate)
            {
                try
                {
                    stream.Dispose();
                }
                finally
                {
                    Current--;
                }
            }
        }
    }

    private sealed class CountingStream(FileStream stream, OutputFileHandles handles) : Stream
    {
        private int _disposed;

        public override bool CanRead => stream.CanRead;

        public override bool CanSeek => stream.CanSeek;

        public override bool CanWrite => stream.CanWrite;

        public override long Length => stream.Length;

        public override long Position { get => stream.Position; set => stream.Position = value; }

        public override void Flush() => stream.Flush(flushToDisk: false);

        public override void Write(byte[] buffer, int offset, int count) => stream.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => stream.Write(buffer);

        public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => stream.Seek(offset, origin);

        public override void SetLength(long value) => stream.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                handles.Close(stream);
            }

            base.Dispose(disposing);
        }
    }

    private sealed class ResourceSampler : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _sampling;

        internal ResourceSampler()
        {
            using (var process = Process.GetCurrentProcess())
            {
                HandlePeak = process.HandleCount;
            }

            _sampling = Task.Run(async () =>
            {
                using var process = Process.GetCurrentProcess();
                while (!_stop.IsCancellationRequested)
                {
                    process.Refresh();
                    HandlePeak = Math.Max(HandlePeak, process.HandleCount);
                    await Task.Delay(10, _stop.Token).ConfigureAwait(false);
                }
            });
        }

        internal int HandlePeak { get; private set; }

        internal void Stop()
        {
            _stop.Cancel();
            try
            {
                _sampling.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                // End only the measurement sampler; calculation and output use their own tokens.
            }
        }

        public void Dispose()
        {
            Stop();
            _stop.Dispose();
        }
    }
}
