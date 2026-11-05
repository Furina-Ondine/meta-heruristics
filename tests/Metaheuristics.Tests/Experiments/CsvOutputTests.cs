using System.Globalization;
using System.Text;
using System.Text.Json;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;
using Microsoft.VisualBasic.FileIO;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>验证 CSV 编码、文件生命周期、条件快照和字节缓冲。</summary>
public sealed class CsvOutputTests
{
    /// <summary>所有字段带引号，原始换行与 Unicode 保留，记录仅追加 LF 且没有 BOM。</summary>
    [Xunit.Fact]
    public void CsvEncodingPreservesTextAndQuotesEveryField()
    {
        var bytes = CsvFormat.Record([null, "", "中文,\"a\"\r\nb"]);

        Xunit.Assert.Equal("\"\",\"\",\"中文,\"\"a\"\"\r\nb\"\n", Encoding.UTF8.GetString(bytes));
        Xunit.Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
    }

    /// <summary>位置使用 JSON 数字和命名非有限字符串，生成的数值格式不受区域设置影响。</summary>
    [Xunit.Fact]
    public void PositionAndNumericFormatsAreCultureIndependent()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            using var json = JsonDocument.Parse(CsvFormat.Position([1.25, double.NaN, double.PositiveInfinity, double.NegativeInfinity]));
            var values = json.RootElement;
            Xunit.Assert.Equal(1.25, values[0].GetDouble());
            Xunit.Assert.Equal("NaN", values[1].GetString());
            Xunit.Assert.Equal("Infinity", values[2].GetString());
            Xunit.Assert.Equal("-Infinity", values[3].GetString());
            Xunit.Assert.Equal("0.000", CsvFormat.Milliseconds(TimeSpan.Zero));
            Xunit.Assert.Equal("1.235", CsvFormat.Milliseconds(TimeSpan.FromTicks(12346)));
            Xunit.Assert.Equal("1.25", CsvFormat.Floating(1.25));
            Xunit.Assert.Equal("Infinity", CsvFormat.Floating(double.PositiveInfinity));
            Xunit.Assert.Null(CsvFormat.Milliseconds(null));
            Xunit.Assert.Null(CsvFormat.Floating(null));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>输出配置验证公开入口的格式与目标。</summary>
    [Xunit.Fact]
    public void OutputOptionsRejectUndefinedTypesAndBlankTargets()
    {
        Xunit.Assert.Throws<ArgumentOutOfRangeException>(() => new ExperimentOutputOption((ExperimentOutputType)123, "results"));
        Xunit.Assert.Throws<ArgumentException>(() => new ExperimentOutputOption(ExperimentOutputType.Csv, " \t"));
        var option = new ExperimentOutputOption(ExperimentOutputType.Csv, "results");
        Xunit.Assert.True(option.SavePosition);
        Xunit.Assert.True(option.SaveTrace);
        Xunit.Assert.Throws<ArgumentNullException>(() => new ExperimentExecutionOptions(null!));
        Xunit.Assert.Same(option, new ExperimentExecutionOptions(option).Output);
    }

    /// <summary>条件关联在构造时复制，默认文本在准备时只转换一次，并供两个文件复用。</summary>
    [Xunit.Fact]
    public void ConditionsAreCopiedSortedAndConvertedOnce()
    {
        using var directory = new TemporaryDirectory();
        var value = new CountingText("中文,\"quoted\"");
        var conditions = new Dictionary<string, object?> { ["z"] = null, ["a"] = value };
        var experimentCase = CreateCase("conditions", 1, conditions);
        conditions["a"] = "changed";
        conditions["new"] = "not copied";
        Xunit.Assert.Equal(0, value.Calls);
        using var output = CsvExperimentOutput.Prepare([experimentCase], CsvOption(directory.Path), 3);
        var run = NotStarted(0);
        WriteRun(output.Cases[0], run);
        output.Cases[0].Complete(run.Status, Statistics([run]));

        var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
        var rows = ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv"));
        var summary = ReadCsv(System.IO.Path.Combine(caseDirectory, "summary.csv"));
        Xunit.Assert.Equal(["a", "z"], rows[0][^2..]);
        Xunit.Assert.Equal("中文,\"quoted\"", rows[1][^2]);
        Xunit.Assert.Equal(string.Empty, rows[1][^1]);
        Xunit.Assert.Equal(rows[1][^2..], summary[1][^2..]);
        Xunit.Assert.Equal(1, value.Calls);
        Xunit.Assert.Equal("3", Row(rows, 1)["global_max_concurrency"]);
    }

    [Xunit.Fact]
    public void ConditionValuesUseDefaultCultureAndKeepNullTextEmpty()
    {
        using var directory = new TemporaryDirectory();
        var previousCulture = CultureInfo.CurrentCulture;
        var nullText = new CountingText(null);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var experimentCase = CreateCase("default-text", conditions: new Dictionary<string, object?>
            {
                ["number"] = 1.25,
                ["empty"] = nullText,
            });
            using var output = CsvExperimentOutput.Prepare([experimentCase], CsvOption(directory.Path), 1);
            var run = NotStarted(0);
            WriteRun(output.Cases[0], run);
            output.Cases[0].Complete(run.Status, Statistics([run]));
            var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
            foreach (var file in new[] { "runs.csv", "summary.csv" })
            {
                var row = Row(ReadCsv(System.IO.Path.Combine(caseDirectory, file)), 1);
                Xunit.Assert.Equal("1,25", row["number"]);
                Xunit.Assert.Empty(row["empty"]);
            }

            Xunit.Assert.Equal(1, nullText.Calls);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>无效条件表头在创建任何输出路径前被拒绝，可选位置列也保留名称。</summary>
    [Xunit.Theory]
    [Xunit.InlineData(" ")]
    [Xunit.InlineData("position")]
    [Xunit.InlineData("objective")]
    [Xunit.InlineData("duration_mean_ms")]
    public void InvalidConditionsFailBeforeCreatingDirectories(string key)
    {
        using var directory = new TemporaryDirectory();
        var target = System.IO.Path.Combine(directory.Path, "not-created");
        var experimentCase = CreateCase("invalid", 1, new Dictionary<string, object?> { [key] = 1 });

        Xunit.Assert.Throws<ArgumentException>(() => CsvExperimentOutput.Prepare(
            [experimentCase],
            new ExperimentOutputOption(ExperimentOutputType.Csv, target) { SavePosition = false },
            1));
        Xunit.Assert.False(Directory.Exists(target));
    }

    /// <summary>条件转换异常直接传播且不会创建批次目录。</summary>
    [Xunit.Fact]
    public void ConditionConversionFailurePropagatesBeforePreparingFiles()
    {
        using var directory = new TemporaryDirectory();
        var error = new InvalidOperationException("condition conversion failed");
        var experimentCase = CreateCase("invalid", 1, new Dictionary<string, object?> { ["value"] = new ThrowingText(error) });

        var actual = Xunit.Assert.Throws<InvalidOperationException>(() => CsvExperimentOutput.Prepare([experimentCase], CsvOption(directory.Path), 1));

        Xunit.Assert.Same(error, actual);
        Xunit.Assert.Empty(Directory.GetFileSystemEntries(directory.Path));
    }

    /// <summary>目录保留可用标记，转换或大小写重名不会覆盖，原始标记仍写入 CSV。</summary>
    [Xunit.Fact]
    public void BatchAndCaseDirectoryNamesAreDistinctAndContained()
    {
        using var directory = new TemporaryDirectory();
        var ids = new[] { "pso-sphere", "../相对\\路径. ", "a/b", "a\\b", "A_B" };
        var cases = ids.Select(id => CreateCase(id)).ToArray();
        using var first = CsvExperimentOutput.Prepare(cases, CsvOption(directory.Path), 1);
        using var second = CsvExperimentOutput.Prepare(cases, CsvOption(directory.Path), 1);
        Xunit.Assert.NotEqual(first.OutputTarget, second.OutputTarget);
        Xunit.Assert.Matches("^batch-[0-9]{6}-[0-9]{6}(-[0-9]{2,})?$", System.IO.Path.GetFileName(first.OutputTarget));
        var childDirectories = Directory.GetDirectories(first.OutputTarget);
        Xunit.Assert.Equal(ids.Length, childDirectories.Length);
        Xunit.Assert.Contains(childDirectories, path => System.IO.Path.GetFileName(path) == "case-pso-sphere");
        Xunit.Assert.Equal(ids.Length, childDirectories.Select(System.IO.Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (var index = 0; index < ids.Length; index++)
        {
            var run = NotStarted(0);
            WriteRun(first.Cases[index], run);
            first.Cases[index].Complete(run.Status, Statistics([run]));
        }

        foreach (var caseDirectory in childDirectories)
        {
            Xunit.Assert.Equal(first.OutputTarget, Directory.GetParent(caseDirectory)!.FullName);
            var rows = ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv"));
            Xunit.Assert.Contains(Row(rows, 1)["case_id"], ids);
            Xunit.Assert.Equal(System.IO.Path.GetFileName(first.OutputTarget)["batch-".Length..], Row(rows, 1)["batch_id"]);
        }
    }

    /// <summary>非成功结果保留身份和异常，不输出残留数值，正常收尾排空不足一批的记录。</summary>
    [Xunit.Fact]
    public void NonSuccessfulRowsKeepMissingValuesAndAllPlannedCounts()
    {
        using var directory = new TemporaryDirectory();
        var experimentCase = CreateCase("states", 3);
        using var output = CsvExperimentOutput.Prepare([experimentCase], CsvOption(directory.Path), 2);
        RunData[] runs =
        [
            new(0, 0, ulong.MaxValue, ExperimentExecutionStatus.Failed, null, new InvalidOperationException("failed,\"detail\"")),
            new(0, 1, 42, ExperimentExecutionStatus.Canceled, null, new OperationCanceledException("canceled")),
            NotStarted(2),
        ];
        foreach (var run in runs)
        {
            WriteRun(output.Cases[0], run);
        }

        var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
        Xunit.Assert.Single(ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv")));
        output.Cases[0].Complete(ExperimentExecutionStatus.Canceled, Statistics(runs));
        var rows = ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv"));
        Xunit.Assert.Equal(4, rows.Count);
        for (var index = 1; index < rows.Count; index++)
        {
            var row = Row(rows, index);
            foreach (var column in new[] { "objective", "is_feasible", "total_violation", "max_violation", "violated_count", "iterations", "evaluations", "duration_ms", "termination_reason", "position", "trace_file" })
            {
                Xunit.Assert.Equal(string.Empty, row[column]);
            }
        }

        Xunit.Assert.Equal("18446744073709551615", Row(rows, 1)["seed"]);
        Xunit.Assert.Equal(typeof(InvalidOperationException).FullName, Row(rows, 1)["error_type"]);
        Xunit.Assert.Equal("failed,\"detail\"", Row(rows, 1)["error_message"]);
        Xunit.Assert.Equal(string.Empty, Row(rows, 3)["error_type"]);
        var summary = Row(ReadCsv(System.IO.Path.Combine(caseDirectory, "summary.csv")), 1);
        Xunit.Assert.Equal("0", summary["succeeded_count"]);
        Xunit.Assert.Equal("1", summary["failed_count"]);
        Xunit.Assert.Equal("1", summary["canceled_count"]);
        Xunit.Assert.Equal("1", summary["not_started_count"]);
        Xunit.Assert.Equal("0", summary["objective_sample_count"]);
        Xunit.Assert.Equal(string.Empty, summary["objective_mean"]);
        Xunit.Assert.Equal(string.Empty, summary["feasible_rate"]);
        using var exclusive = File.Open(System.IO.Path.Combine(caseDirectory, "runs.csv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>成功结果、JSON 位置、轨迹和统计均与当前 Core 汇总对应；轨迹引用出现前文件已写完。</summary>
    [Xunit.Fact]
    public void SuccessfulRunAndTraceMatchTheCoreSummary()
    {
        using var directory = new TemporaryDirectory();
        var experimentCase = CreateCase("success");
        using var output = CsvExperimentOutput.Prepare([experimentCase], CsvOption(directory.Path), 1);
        var run = SuccessfulRun(collectTrace: true);
        WriteRun(output.Cases[0], run);
        var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
        var tracePath = System.IO.Path.Combine(caseDirectory, "traces", "run-000000.csv");
        var traceRows = ReadCsv(tracePath);
        Xunit.Assert.Equal(run.Summary!.Trace.Count + 1, traceRows.Count);
        Xunit.Assert.Single(ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv")));
        using (File.Open(tracePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        output.Cases[0].Complete(run.Status, Statistics([run]));
        var row = Row(ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv")), 1);
        Xunit.Assert.Equal("traces/run-000000.csv", row["trace_file"]);
        Xunit.Assert.Equal("-Infinity", row["objective"]);
        Xunit.Assert.Equal("true", row["is_feasible"]);
        Xunit.Assert.Equal("0", row["total_violation"]);
        Xunit.Assert.Equal("0", row["max_violation"]);
        Xunit.Assert.Equal("0", row["violated_count"]);
        Xunit.Assert.Equal(CsvFormat.Milliseconds(run.Summary.Duration), row["duration_ms"]);
        using var position = JsonDocument.Parse(row["position"]);
        Xunit.Assert.Equal(1.25, position.RootElement[0].GetDouble());
        Xunit.Assert.Equal("NaN", position.RootElement[1].GetString());
        Xunit.Assert.Equal("Infinity", position.RootElement[2].GetString());
        Xunit.Assert.Equal("-Infinity", position.RootElement[3].GetString());
        for (var index = 0; index < run.Summary.Trace.Count; index++)
        {
            var point = run.Summary.Trace[index];
            var trace = Row(traceRows, index + 1);
            Xunit.Assert.Equal(CsvFormat.Number(point.Iteration), trace["iterations"]);
            Xunit.Assert.Equal(CsvFormat.Number(point.Evaluations), trace["evaluations"]);
            Xunit.Assert.Equal(CsvFormat.Milliseconds(point.Elapsed), trace["elapsed_ms"]);
            Xunit.Assert.Equal(row["objective"], trace["objective"]);
            Xunit.Assert.Equal(row["seed"], trace["seed"]);
        }

        var summary = Row(ReadCsv(System.IO.Path.Combine(caseDirectory, "summary.csv")), 1);
        Xunit.Assert.Equal("1", summary["feasible_count"]);
        Xunit.Assert.Equal("0", summary["infeasible_count"]);
        Xunit.Assert.Equal("1", summary["feasible_rate"]);
        Xunit.Assert.Equal("1", summary["objective_sample_count"]);
        Xunit.Assert.Equal("-Infinity", summary["objective_mean"]);
        Xunit.Assert.Equal(string.Empty, summary["objective_standard_deviation"]);
        Xunit.Assert.Equal(string.Empty, summary["duration_standard_deviation_ms"]);
    }

    /// <summary>轨迹采集和文件保存独立，位置关闭时完全省去列。</summary>
    [Xunit.Theory]
    [Xunit.InlineData(false, false)]
    [Xunit.InlineData(false, true)]
    [Xunit.InlineData(true, false)]
    [Xunit.InlineData(true, true)]
    public void TraceCollectionAndSavingAreIndependent(bool collectTrace, bool saveTrace)
    {
        using var directory = new TemporaryDirectory();
        var option = new ExperimentOutputOption(ExperimentOutputType.Csv, directory.Path) { SavePosition = false, SaveTrace = saveTrace };
        using var output = CsvExperimentOutput.Prepare([CreateCase("switches")], option, 1);
        var run = SuccessfulRun(collectTrace);
        WriteRun(output.Cases[0], run);
        output.Cases[0].Complete(run.Status, Statistics([run]));
        var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
        var rows = ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv"));
        Xunit.Assert.DoesNotContain("position", rows[0]);
        Xunit.Assert.Equal(collectTrace && saveTrace, !string.IsNullOrEmpty(Row(rows, 1)["trace_file"]));
        Xunit.Assert.Equal(collectTrace && saveTrace, File.Exists(System.IO.Path.Combine(caseDirectory, "traces", "run-000000.csv")));
        Xunit.Assert.Equal(collectTrace, run.Summary!.Trace.Count > 0);
    }

    /// <summary>轨迹创建失败直接抛出，不提交引用且不覆盖已有产物。</summary>
    [Xunit.Fact]
    public void TraceFailureDoesNotSubmitTheRunReference()
    {
        using var directory = new TemporaryDirectory();
        using var output = CsvExperimentOutput.Prepare([CreateCase("failure")], CsvOption(directory.Path), 1, bufferCapacity: 1);
        var caseDirectory = Xunit.Assert.Single(Directory.GetDirectories(output.OutputTarget));
        var tracePath = System.IO.Path.Combine(caseDirectory, "traces", "run-000000.csv");
        File.WriteAllText(tracePath, "existing");

        Xunit.Assert.Throws<IOException>(() => WriteRun(output.Cases[0], SuccessfulRun(collectTrace: true)));

        Xunit.Assert.Single(ReadCsv(System.IO.Path.Combine(caseDirectory, "runs.csv")));
        Xunit.Assert.Equal("existing", File.ReadAllText(tracePath));
    }

    private static ExperimentCase<object> CreateCase(string id, int repetitions = 1, IReadOnlyDictionary<string, object?>? conditions = null)
    {
        return new ExperimentCase<object>(id, new object(), repetitions, static (_, _) => throw new InvalidOperationException("Unused factory."), conditions: conditions);
    }

    private static ExperimentOutputOption CsvOption(string path) => new(ExperimentOutputType.Csv, path);

    private static RunData NotStarted(int repetition) => new(0, repetition, 0, ExperimentExecutionStatus.NotStarted, null, null);

    private static void WriteRun(CsvCaseOutput output, RunData run)
        => output.WriteRun(run.GroupIndex, run.RepetitionIndex, run.Seed, run.Status, run.Summary, run.Position, run.Exception);

    private static ExperimentStatistics Statistics(RunData[] runs)
    {
        var succeeded = runs.Where(static run => run.Status == ExperimentExecutionStatus.Succeeded).ToArray();
        var objectives = succeeded.Where(static run => run.Summary!.BestEvaluation.Constraints.IsFeasible)
            .Select(static run => run.Summary!.BestEvaluation.Objective).ToArray();
        var counts = new ExperimentRunCounts(succeeded.Length,
            runs.Count(static run => run.Status == ExperimentExecutionStatus.Failed),
            runs.Count(static run => run.Status == ExperimentExecutionStatus.Canceled),
            runs.Count(static run => run.Status == ExperimentExecutionStatus.NotStarted));
        return ExperimentStatisticsCalculator.Create(counts, objectives.Length,
            succeeded.Select(static run => new RunMetrics(run.Summary!.Iterations, run.Summary.Evaluations, run.Summary.Duration.Ticks)).ToArray(),
            objectives);
    }

    private sealed record RunData(int GroupIndex, int RepetitionIndex, ulong Seed,
        ExperimentExecutionStatus Status, OptimizationRunSummary? Summary, Exception? Exception, double[]? BestPosition = null)
    {
        internal ReadOnlySpan<double> Position => BestPosition ?? [];
    }
    private static RunData SuccessfulRun(bool collectTrace)
    {
        double[] position = [1.25, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        var optimizer = new ConstantOptimizer(position);
        var summary = OptimizationRunner.Execute(
            new ContinuousProblem(position.Length, new ConstantObjective(), CandidateRepairs.DoNothing),
            optimizer,
            new OptimizationRunOptions(StoppingConditions.MaxIterations(1))
            {
                Trace = new OptimizationTraceOptions(collectTrace ? OptimizationTraceMode.EveryIteration : OptimizationTraceMode.None),
            },
            ulong.MaxValue);
        return new RunData(0, 0, summary.Seed, ExperimentExecutionStatus.Succeeded, summary, null, position);
    }

    private static List<string[]> ReadCsv(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var parser = new TextFieldParser(stream, Encoding.UTF8)
        {
            Delimiters = [","],
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false,
        };
        var rows = new List<string[]>();
        while (!parser.EndOfData)
        {
            rows.Add(parser.ReadFields()!);
        }

        return rows;
    }

    private static Dictionary<string, string> Row(List<string[]> rows, int index)
    {
        Xunit.Assert.Equal(rows[0].Length, rows[index].Length);
        return rows[0].Zip(rows[index]).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"metaheuristics-csv-{Guid.NewGuid():N}");

        internal TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class CountingText(string? value)
    {
        internal int Calls { get; private set; }

        public override string? ToString()
        {
            Calls++;
            return value;
        }
    }

    private sealed class ThrowingText(Exception error)
    {
        public override string ToString() => throw error;
    }

    private sealed class ConstantObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position) => double.NegativeInfinity;
    }

    private sealed class ConstantOptimizer(double[] position) : IOptimizer
    {
        private OptimizationRunContext? _context;

        public ReadOnlySpan<double> BestPosition => position;

        public Evaluation BestEvaluation { get; private set; }

        public void ResetForRun(OptimizationRunContext context)
        {
            _context = context;
            BestEvaluation = context.Evaluate(position);
        }

        public void Advance() => BestEvaluation = _context!.Evaluate(position);
    }
}
