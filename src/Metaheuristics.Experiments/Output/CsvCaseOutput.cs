using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Experiments.Output;

internal sealed class CsvCaseOutput : IDisposable
{
    private readonly ExperimentCase _case;
    private readonly string _batchId;
    private readonly string _directory;
    private readonly string[] _conditionKeys;
    private readonly string[] _conditionValues;
    private readonly ExperimentOutputOption _option;
    private readonly int _globalMaxConcurrency;
    private readonly int _bufferCapacity;
    private readonly Func<string, FileMode, Stream> _openStream;
    private CsvBufferedWriter? _runs;

    internal CsvCaseOutput(
        ExperimentCase experimentCase,
        string batchId,
        string directory,
        string[] conditionKeys,
        string[] conditionValues,
        ExperimentOutputOption option,
        int globalMaxConcurrency,
        int bufferCapacity,
        Func<string, FileMode, Stream>? openStream = null)
    {
        _case = experimentCase;
        _batchId = batchId;
        _directory = directory;
        _conditionKeys = conditionKeys;
        _conditionValues = conditionValues;
        _option = option;
        _globalMaxConcurrency = globalMaxConcurrency;
        _bufferCapacity = bufferCapacity;
        _openStream = openStream ?? (static (path, mode) => new FileStream(path, mode, FileAccess.Write, FileShare.Read));
        var columns = option.SavePosition ? CsvFormat.RunColumns.Append("position") : CsvFormat.RunColumns;
        WriteFile(Path.Combine(directory, "runs.csv"), stream => stream.Write(CsvFormat.Record(columns.Concat(conditionKeys))));
    }

    // The owning Case accumulator serializes every operation, including completion and disposal.
    internal void WriteRun(
        int groupIndex,
        int repetitionIndex,
        ulong seed,
        ExperimentExecutionStatus status,
        OptimizationRunSummary? summary,
        ReadOnlySpan<double> position,
        Exception? exception)
    {
        var traceFile = WriteTrace(repetitionIndex, seed, summary);
        var fields = new List<string?>
        {
            _batchId, _case.Id, CsvFormat.Number(repetitionIndex), CsvFormat.Number(groupIndex),
            CsvFormat.Number(seed), status.ToString(), summary?.TerminationReason.ToString(),
        };
        AddEvaluation(fields, summary?.BestEvaluation);
        fields.Add(summary is null ? null : CsvFormat.Number(summary.Iterations));
        fields.Add(summary is null ? null : CsvFormat.Number(summary.Evaluations));
        fields.Add(CsvFormat.Milliseconds(summary?.Duration));
        fields.Add(CsvFormat.Number(_case.Repetitions));
        fields.Add(CsvFormat.Number(_case.RunGroupCount));
        fields.Add(CsvFormat.Number(_globalMaxConcurrency));
        fields.Add(exception?.GetType().FullName);
        fields.Add(exception?.Message);
        fields.Add(traceFile);
        if (_option.SavePosition)
        {
            fields.Add(position.IsEmpty ? null : CsvFormat.Position(position));
        }

        fields.AddRange(_conditionValues);
        var record = CsvFormat.Record(fields);
        _runs ??= new CsvBufferedWriter(
            _openStream(Path.Combine(_directory, "runs.csv"), FileMode.Append),
            _bufferCapacity);
        _runs.Write(record);
    }

    internal void Complete(ExperimentExecutionStatus status, ExperimentStatistics statistics)
    {
        if (_runs is not null)
        {
            _runs.Flush();
            var runs = _runs;
            _runs = null;
            runs.Dispose();
        }

        var counts = statistics.Counts;
        var fields = new List<string?>
        {
            _batchId, _case.Id, status.ToString(), CsvFormat.Number(_case.Repetitions),
            CsvFormat.Number(_case.RunGroupCount), CsvFormat.Number(_globalMaxConcurrency),
            CsvFormat.Number(counts.Succeeded), CsvFormat.Number(counts.Failed), CsvFormat.Number(counts.Canceled),
            CsvFormat.Number(counts.NotStarted), CsvFormat.Number(statistics.FeasibleCount),
            CsvFormat.Number(statistics.InfeasibleCount), CsvFormat.Floating(statistics.FeasibleRate),
        };
        AddNumericStatistics(fields, statistics.BestObjective);
        AddNumericStatistics(fields, statistics.Iterations);
        AddNumericStatistics(fields, statistics.Evaluations);
        var duration = statistics.Duration;
        fields.Add(CsvFormat.Number(duration?.SampleCount ?? 0));
        fields.Add(CsvFormat.Milliseconds(duration?.Minimum));
        fields.Add(CsvFormat.Milliseconds(duration?.Maximum));
        fields.Add(CsvFormat.Milliseconds(duration?.Mean));
        fields.Add(CsvFormat.Milliseconds(duration?.Median));
        fields.Add(CsvFormat.Milliseconds(duration?.StandardDeviation));
        fields.AddRange(_conditionValues);
        WriteFile(Path.Combine(_directory, "summary.csv"), stream =>
        {
            stream.Write(CsvFormat.Record(CsvFormat.SummaryColumns.Concat(_conditionKeys)));
            stream.Write(CsvFormat.Record(fields));
        });
    }

    public void Dispose()
    {
        var runs = _runs;
        _runs = null;
        runs?.Dispose();
    }

    private static void AddEvaluation(List<string?> fields, Evaluation? evaluation)
    {
        fields.Add(CsvFormat.Floating(evaluation?.Objective));
        fields.Add(evaluation is null ? null : evaluation.Value.Constraints.IsFeasible ? "true" : "false");
        fields.Add(CsvFormat.Floating(evaluation?.Constraints.TotalViolation));
        fields.Add(CsvFormat.Floating(evaluation?.Constraints.MaxViolation));
        fields.Add(evaluation is null ? null : CsvFormat.Number(evaluation.Value.Constraints.ViolatedCount));
    }

    private static void AddNumericStatistics(List<string?> fields, NumericStatistics? statistics)
    {
        fields.Add(CsvFormat.Number(statistics?.SampleCount ?? 0));
        fields.Add(CsvFormat.Floating(statistics?.Minimum));
        fields.Add(CsvFormat.Floating(statistics?.Maximum));
        fields.Add(CsvFormat.Floating(statistics?.Mean));
        fields.Add(CsvFormat.Floating(statistics?.Median));
        fields.Add(CsvFormat.Floating(statistics?.StandardDeviation));
    }

    private void WriteFile(string path, Action<Stream> write)
        => WriteFile(_openStream(path, FileMode.CreateNew), write);

    internal static void WriteFile(Stream stream, Action<Stream> write)
    {
        try
        {
            write(stream);
            stream.Flush();
        }
        catch
        {
            try
            {
                stream.Dispose();
            }
            catch
            {
                // A close failure must not replace the write/flush failure.
            }

            throw;
        }

        stream.Dispose();
    }

    private string? WriteTrace(int repetitionIndex, ulong seed, OptimizationRunSummary? summary)
    {
        if (!_option.SaveTrace || summary is not { Trace.Count: > 0 })
        {
            return null;
        }

        var relativePath = $"traces/run-{repetitionIndex:D6}.csv";
        WriteFile(Path.Combine(_directory, "traces", $"run-{repetitionIndex:D6}.csv"), stream =>
        {
            stream.Write(CsvFormat.Record(CsvFormat.TraceColumns));
            foreach (var point in summary.Trace)
            {
                var fields = new List<string?>
                {
                    _batchId, _case.Id, CsvFormat.Number(repetitionIndex), CsvFormat.Number(seed),
                    CsvFormat.Number(point.Iteration), CsvFormat.Number(point.Evaluations), CsvFormat.Milliseconds(point.Elapsed),
                };
                AddEvaluation(fields, point.BestEvaluation);
                stream.Write(CsvFormat.Record(fields));
            }
        });
        return relativePath;
    }
}
