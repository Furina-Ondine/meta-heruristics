using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Experiments.Output;

internal sealed class ExperimentCsvOutput : IAsyncDisposable
{
    private const string PositionColumn = "position";
    private const string TraceHeader = "iterations,evaluations,elapsed_ms,objective,is_feasible,total_violation,max_violation,violated_count";

    // 在平台文件名长度限制内为固定文字、重复编号、冲突后缀及扩展名留余量。
    private const int TraceCaseNameLimit = 220;
    private static readonly char[] InvalidFileNameCharacters = Path.GetInvalidFileNameChars();
    private static readonly string[] RunColumns =
    [
        "batch_id", "case_id", "repetition_index", "group_index", "seed", "status", "termination_reason",
        "objective", "is_feasible", "total_violation", "max_violation", "violated_count", "iterations",
        "evaluations", "duration_ms", "error_type", "error_message", "trace_file",
    ];
    private static readonly string[] SummaryColumns =
    [
        "batch_id", "case_id", "status", "planned_runs", "peak_concurrent_runs", "succeeded_count", "failed_count",
        "canceled_count", "not_started_count", "feasible_count", "infeasible_count", "feasible_rate",
    ];
    // 列下标与公开枚举的位编号一一对应，数据行按相同顺序追加。
    private static readonly string[] MetricColumns =
    [
        "objective_sample_count", "objective_minimum", "objective_maximum", "objective_mean", "objective_median", "objective_standard_deviation",
        "iterations_sample_count", "iterations_minimum", "iterations_maximum", "iterations_mean", "iterations_median", "iterations_standard_deviation",
        "evaluations_sample_count", "evaluations_minimum", "evaluations_maximum", "evaluations_mean", "evaluations_median", "evaluations_standard_deviation",
        "duration_sample_count", "duration_minimum_ms", "duration_maximum_ms", "duration_mean_ms", "duration_median_ms", "duration_standard_deviation_ms",
    ];
    private static readonly FrozenSet<string> ReservedColumns = RunColumns.Concat(SummaryColumns)
        .Concat(MetricColumns).Append(PositionColumn).ToFrozenSet(StringComparer.Ordinal);

    private readonly ExperimentOutputOption _options;
    private readonly string _batchField;
    private readonly string[] _conditionNames;
    private readonly CaseFields[] _cases;
    private readonly StreamWriter _runs;
    private readonly StreamWriter _summary;
    private readonly Lazy<string>? _traceDirectory;
    private readonly SemaphoreSlim _runsGate = new(1, 1);
    private readonly SemaphoreSlim _summaryGate = new(1, 1);

    private ExperimentCsvOutput(
        ExperimentOutputOption options,
        string batchId,
        string directory,
        string[] conditionNames,
        CaseFields[] cases,
        StreamWriter runs,
        StreamWriter summary)
    {
        _options = options;
        _batchField = CsvFormat.Escape(batchId);
        _conditionNames = conditionNames;
        _cases = cases;
        _runs = runs;
        _summary = summary;
        _traceDirectory = options.SaveTrace
            ? new(() => Directory.CreateDirectory(Path.Combine(directory, "traces")).FullName)
            : null;
    }

    internal static async Task<ExperimentCsvOutput> CreateAsync(IReadOnlyList<ExperimentCase> cases, ExperimentOutputOption options)
    {
        ValidateOptions(options);
        var (conditionNames, caseFields) = PrepareCases(cases, options.SaveTrace);
        var runColumns = options.SavePosition ? RunColumns.Append(PositionColumn) : RunColumns;
        var summaryColumns = SummaryColumns.Concat(MetricColumns.Where((_, index) =>
            ((ulong)options.SummaryMetrics & (1UL << index)) != 0));
        var runHeader = FormatHeader(runColumns.Concat(conditionNames));
        var summaryHeader = FormatHeader(summaryColumns.Concat(conditionNames));

        var (batchId, directory, runs) = ClaimBatch(options);
        StreamWriter? summary = null;
        try
        {
            summary = OpenWriter(Path.Combine(directory, "summary.csv"));
            await runs.WriteLineAsync(runHeader).ConfigureAwait(false);
            await summary.WriteLineAsync(summaryHeader).ConfigureAwait(false);
            return new ExperimentCsvOutput(options, batchId, directory, conditionNames, caseFields, runs, summary);
        }
        catch
        {
            await using (runs.ConfigureAwait(false))
            {
                if (summary is not null)
                {
                    await summary.DisposeAsync().ConfigureAwait(false);
                }
            }

            throw;
        }
    }

    // 同步消费 Optimizer 借出的位置。调用方在写入任务结束后才可复用行缓冲。
    internal Task WriteRunAsync(
        StringBuilder row,
        ExperimentGroupContext group,
        int offset,
        ExperimentStatus status,
        OptimizationRunSummary? summary = null,
        Exception? error = null,
        ReadOnlySpan<double> position = default)
    {
        var caseFields = _cases[group.CaseIndex];
        var repetition = group.FirstRepetition + offset;
        string? relativeTracePath = null;
        (string Path, IReadOnlyList<OptimizationTracePoint> Points)? trace = null;
        if (_traceDirectory is not null && summary?.Trace is { Count: > 0 } points)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"case-{caseFields.TraceCaseName}-run-{repetition:D4}.csv");
            relativeTracePath = $"traces/{name}";
            trace = (Path.Combine(_traceDirectory.Value, name), points);
        }

        StartRecord(row, caseFields);
        row.Append(CultureInfo.InvariantCulture, $",{repetition},{group.GroupIndex},{group.Seeds[offset]},{status},{summary?.TerminationReason}");
        CsvFormat.AppendEvaluation(row, summary?.BestEvaluation);
        row.Append(CultureInfo.InvariantCulture, $",{summary?.Iterations},{summary?.Evaluations}");
        CsvFormat.AppendMilliseconds(row, summary?.Duration);
        CsvFormat.AppendField(row, error?.GetType().FullName);
        CsvFormat.AppendField(row, error?.Message);
        CsvFormat.AppendField(row, relativeTracePath);
        if (_options.SavePosition)
        {
            CsvFormat.AppendPosition(row, position, hasPosition: summary is not null);
        }

        AppendConditions(row, caseFields.Conditions);
        return trace is { } captured
            ? WriteTracedRunAsync(row, captured.Path, captured.Points)
            : WriteRecordAsync(_runs, _runsGate, row);
    }

    internal Task WriteSummaryAsync(StringBuilder row, int caseIndex, CaseState state, CaseStatistics statistics)
    {
        var caseFields = _cases[caseIndex];
        StartRecord(row, caseFields);
        row.Append(CultureInfo.InvariantCulture,
            $",{state.Status},{state.PlannedRuns},{state.PeakConcurrentRuns},{state.SucceededCount},{state.FailedCount},{state.CanceledCount},{state.NotStartedCount},{state.FeasibleCount},{state.InfeasibleCount},{state.FeasibleRate:R}");

        var metrics = _options.SummaryMetrics;
        AppendMetricStatistics(row, metrics.ForMetricGroup(ExperimentSummaryMetrics.ObjectiveSampleCount), state.FeasibleCount, statistics.Objective);
        AppendMetricStatistics(row, metrics.ForMetricGroup(ExperimentSummaryMetrics.IterationsSampleCount), state.SucceededCount, statistics.Iterations);
        AppendMetricStatistics(row, metrics.ForMetricGroup(ExperimentSummaryMetrics.EvaluationsSampleCount), state.SucceededCount, statistics.Evaluations);
        AppendMetricStatistics(row, metrics.ForMetricGroup(ExperimentSummaryMetrics.DurationSampleCount), state.SucceededCount, statistics.Duration);
        AppendConditions(row, caseFields.Conditions);
        return WriteRecordAsync(_summary, _summaryGate, row);
    }

    public async ValueTask DisposeAsync()
    {
        _runsGate.Dispose();
        _summaryGate.Dispose();
        try
        {
            await _runs.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _summary.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void ValidateOptions(ExperimentOutputOption options)
    {
        if ((options.SummaryMetrics & ~ExperimentSummaryMetrics.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.SummaryMetrics, "The summary metrics include an undefined flag.");
        }

        if (options.BatchId is { } id && !IsBatchDirectoryName(id))
        {
            throw new ArgumentException("A batch ID must be a single directory name.", nameof(options));
        }
    }

    private static bool IsBatchDirectoryName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name is not "." and not ".." && name.IndexOfAny(InvalidFileNameCharacters) < 0
        && (!OperatingSystem.IsWindows() || name[^1] is not '.' and not ' ');

    private static (string[] ConditionNames, CaseFields[] Cases) PrepareCases(IReadOnlyList<ExperimentCase> cases, bool saveTrace)
    {
        var conditionNames = new SortedSet<string>(StringComparer.Ordinal);
        var traceCaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fields = new CaseFields[cases.Count];
        for (var index = 0; index < cases.Count; index++)
        {
            var experimentCase = cases[index];
            var conditions = PrepareConditions(experimentCase, conditionNames);
            var traceCaseName = saveTrace ? ReserveTraceCaseName(experimentCase.Id, traceCaseNames) : null;
            fields[index] = new CaseFields(CsvFormat.Escape(experimentCase.Id), conditions, traceCaseName);
        }

        return ([.. conditionNames], fields);
    }

    private static FrozenDictionary<string, string> PrepareConditions(ExperimentCase experimentCase, SortedSet<string> conditionNames)
    {
        // 只保存该 Case 实际提供的字段，避免为稀疏条件表分配 Case×列的矩阵。
        var conditions = new Dictionary<string, string>(experimentCase.Conditions.Count, StringComparer.Ordinal);
        foreach (var (name, value) in experimentCase.Conditions)
        {
            if (ReservedColumns.Contains(name))
            {
                throw new ArgumentException($"The condition name '{name}' is reserved for an output column.", nameof(experimentCase));
            }

            conditionNames.Add(name);
            conditions.Add(name, CsvFormat.Escape(value?.ToString()));
        }

        return conditions.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static string ReserveTraceCaseName(string caseId, HashSet<string> reservedNames)
    {
        var original = SanitizeTraceCaseName(caseId);
        var name = original;
        for (var suffix = 1; !reservedNames.Add(name); suffix++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{original}-{suffix:D2}");
        }

        return name;
    }

    private static string SanitizeTraceCaseName(string caseId)
    {
        var name = new StringBuilder(Math.Min(caseId.Length, TraceCaseNameLimit));
        var remaining = TraceCaseNameLimit;
        var isWindows = OperatingSystem.IsWindows();
        Span<char> characters = stackalloc char[2];
        foreach (var rune in caseId.EnumerateRunes())
        {
            var character = rune.IsBmp ? (char)rune.Value : default;
            var safe = rune.IsBmp && (character is '/' or '\\' || InvalidFileNameCharacters.Contains(character))
                ? new Rune('_')
                : rune;
            remaining -= isWindows ? safe.Utf16SequenceLength : safe.Utf8SequenceLength;
            if (remaining < 0)
            {
                break;
            }

            var length = safe.EncodeToUtf16(characters);
            name.Append(characters[..length]);
        }

        return name.ToString();
    }

    private static string FormatHeader(IEnumerable<string> columns) => string.Join(',', columns.Select(CsvFormat.Escape));

    private static (string Id, string Directory, StreamWriter Runs) ClaimBatch(ExperimentOutputOption options)
    {
        var root = Directory.CreateDirectory(options.OutputTarget).FullName;
        var original = options.BatchId ?? DateTime.Now.ToString("'batch-'yyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var suffix = 0; ; suffix++)
        {
            var id = suffix == 0 ? original : string.Create(CultureInfo.InvariantCulture, $"{original}-{suffix:D2}");
            var directory = Path.Combine(root, id);
            if (!Path.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                var runsPath = Path.Combine(directory, "runs.csv");
                try
                {
                    // 同名竞争由 runs.csv 的独占创建决定，目录创建本身不授予所有权。
                    return (id, directory, OpenWriter(runsPath));
                }
                catch (IOException) when (File.Exists(runsPath))
                {
                    // 另一个批次已认领该目录，按显式或自动命名规则处理冲突。
                }
            }

            if (options.BatchId is not null)
            {
                throw new IOException($"The experiment batch path '{directory}' is already occupied.");
            }
        }
    }

    private static StreamWriter OpenWriter(string path) => new(new FileStream(path, new FileStreamOptions
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.Read,
        Options = FileOptions.Asynchronous,
    }))
    {
        NewLine = "\n",
    };

    private void StartRecord(StringBuilder row, CaseFields fields) => row.Clear().Append(_batchField).Append(',').Append(fields.Id);

    private void AppendConditions(StringBuilder row, FrozenDictionary<string, string> conditions)
    {
        foreach (var name in _conditionNames)
        {
            row.Append(',');
            if (conditions.TryGetValue(name, out var field))
            {
                row.Append(field);
            }
        }
    }

    private static void AppendMetricStatistics<T>(StringBuilder row, MetricSelection selection, int count, MetricStatistics<T> statistics)
        where T : struct, ISpanFormattable
    {
        if (selection.HasFlag(MetricSelection.SampleCount))
        {
            row.Append(CultureInfo.InvariantCulture, $",{count}");
        }

        if (selection.HasFlag(MetricSelection.Minimum))
        {
            AppendMetricValue(row, statistics.Minimum);
        }

        if (selection.HasFlag(MetricSelection.Maximum))
        {
            AppendMetricValue(row, statistics.Maximum);
        }

        if (selection.HasFlag(MetricSelection.Mean))
        {
            AppendMetricValue(row, statistics.Mean);
        }

        if (selection.HasFlag(MetricSelection.Median))
        {
            AppendMetricValue(row, statistics.Median);
        }

        if (selection.HasFlag(MetricSelection.StandardDeviation))
        {
            AppendMetricValue(row, statistics.StandardDeviation);
        }
    }

    private static void AppendMetricValue<T>(StringBuilder row, T? value) where T : struct, ISpanFormattable
    {
        if (value is TimeSpan duration)
        {
            CsvFormat.AppendMilliseconds(row, duration);
        }
        else
        {
            row.Append(CultureInfo.InvariantCulture, $",{value}");
        }
    }

    private async Task WriteTracedRunAsync(StringBuilder row, string tracePath, IReadOnlyList<OptimizationTracePoint> trace)
    {
        var writer = OpenWriter(tracePath);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteLineAsync(TraceHeader).ConfigureAwait(false);
            var traceRow = new StringBuilder();
            foreach (var point in trace)
            {
                traceRow.Clear().Append(CultureInfo.InvariantCulture, $"{point.Iteration},{point.Evaluations}");
                CsvFormat.AppendMilliseconds(traceRow, point.Elapsed);
                CsvFormat.AppendEvaluation(traceRow, point.BestEvaluation);
                await writer.WriteLineAsync(traceRow).ConfigureAwait(false);
            }
        }

        // 轨迹关闭后才提交引用它的明细行。
        await WriteRecordAsync(_runs, _runsGate, row).ConfigureAwait(false);
    }

    private static async Task WriteRecordAsync(StreamWriter writer, SemaphoreSlim gate, StringBuilder row)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await writer.WriteLineAsync(row).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed record CaseFields(string Id, FrozenDictionary<string, string> Conditions, string? TraceCaseName);
}
