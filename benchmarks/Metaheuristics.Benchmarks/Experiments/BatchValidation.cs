using System.Globalization;
using System.Text.Json;
using Anastasya.Metaheuristics.Experiments.Configuration;
using Microsoft.VisualBasic.FileIO;

namespace Anastasya.Metaheuristics.Benchmarks.Experiments;

internal static class BatchValidation
{
    internal static int ValidateAndClean(BatchWorkload workload, ExperimentExecutionOptions options, bool checkMixedOrder = false)
    {
        var root = options.Output.OutputTarget;
        var batch = Path.Combine(root, BatchWorkload.BatchId);
        var cases = workload.Definition.Cases.Cast<ExperimentCase<PsoCase>>().ToDictionary(item => item.Id, StringComparer.Ordinal);
        int runCount;
        try
        {
            var runFile = Path.Combine(batch, "runs.csv");
            runCount = ValidateRuns(runFile, cases, workload.BaseSeed);
            if (checkMixedOrder)
            {
                ValidateMixedOrder(runFile);
            }

            ValidateSummaries(batch, cases);
            Require(!Directory.Exists(Path.Combine(batch, "traces")), "Unexpected traces directory.");
        }
        catch (Exception error)
        {
            throw new InvalidDataException($"Batch output validation failed in '{batch}': {error.Message}", error);
        }

        Directory.Delete(root, recursive: true);
        return runCount;
    }

    private static int ValidateRuns(string path, Dictionary<string, ExperimentCase<PsoCase>> cases, ulong baseSeed)
    {
        var runs = new HashSet<(string CaseId, int Repetition)>();
        foreach (var row in ReadRows(path))
        {
            var item = ValidateIdentity(row, cases);
            var repetition = row.Number("repetition_index");
            Require(repetition >= 0 && repetition < item.Repetitions && runs.Add((item.Id, repetition)),
                $"Unexpected or duplicate repetition {item.Id}/{repetition}.");
            ValidateGroup(item, repetition, row.Number("group_index"));
            row.Expect("seed", baseSeed + (ulong)repetition);
            row.Expect("iterations", item.Configuration.Iterations);
            row.Expect("evaluations", item.Configuration.Population * (item.Configuration.Iterations + 1));
            row.Expect("trace_file", string.Empty);
            var position = JsonSerializer.Deserialize<double[]>(row["position"]);
            Require(position?.Length == item.Configuration.Dimension, $"Incorrect position dimension for {item.Id}/{repetition}.");
        }

        var expected = cases.Values.Sum(item => item.Repetitions);
        Require(runs.Count == expected, $"Expected {expected} run records, read {runs.Count}.");
        return runs.Count;
    }

    private static void ValidateMixedOrder(string path)
    {
        var shortId = BatchWorkload.ShortPso.Id;
        var longId = BatchWorkload.LongPso.Id;
        var actual = ReadRows(path).Select(row => (row["case_id"], row.Number("group_index"))).ToArray();
        Require(actual.SequenceEqual([(shortId, 0), (shortId, 0), (longId, 0), (longId, 0),
            (shortId, 1), (shortId, 1), (longId, 1), (longId, 1)]),
            $"Unexpected MixedPso group supply order: {string.Join(", ", actual)}.");
    }

    private static void ValidateGroup(ExperimentCase item, int repetition, int group)
    {
        Require(group >= 0 && group < item.CaseMaxConcurrency, $"Invalid group {group} in {item.Id}.");
        var size = item.Repetitions / item.CaseMaxConcurrency;
        var remainder = item.Repetitions % item.CaseMaxConcurrency;
        var first = (group * size) + Math.Min(group, remainder);
        var count = size + (group < remainder ? 1 : 0);
        Require(repetition >= first && repetition < first + count, $"Incorrect group {group} for {item.Id}/{repetition}.");
    }

    private static void ValidateSummaries(string batch, Dictionary<string, ExperimentCase<PsoCase>> cases)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in ReadRows(Path.Combine(batch, "summary.csv")))
        {
            var item = ValidateIdentity(row, cases);
            Require(seen.Add(item.Id), $"Duplicate summary for {item.Id}.");
            row.Expect("planned_runs", item.Repetitions);
            row.Expect("succeeded_count", item.Repetitions);
            row.Expect("failed_count", 0);
            row.Expect("canceled_count", 0);
            row.Expect("not_started_count", 0);
            row.Expect("objective_sample_count", item.Repetitions);
            row.Expect("duration_sample_count", item.Repetitions);
        }

        Require(seen.Count == cases.Count, $"Expected {cases.Count} Case summaries, read {seen.Count}.");
    }

    private static ExperimentCase<PsoCase> ValidateIdentity(CsvRow row, Dictionary<string, ExperimentCase<PsoCase>> cases)
    {
        row.Expect("batch_id", BatchWorkload.BatchId);
        row.Expect("status", "Succeeded");
        return cases[row["case_id"]];
    }

    private static IEnumerable<CsvRow> ReadRows(string path)
    {
        // An exclusive open also checks that RunAsync has closed the production writer.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        using var parser = new TextFieldParser(stream);
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw new InvalidDataException($"Missing CSV header in '{path}'.");
        var columns = header.Select((name, index) => (name, index)).ToDictionary(column => column.name, column => column.index);
        while (parser.ReadFields() is { } values)
        {
            Require(values.Length == columns.Count, $"Incorrect CSV field count in '{path}' at line {parser.LineNumber}.");
            yield return new CsvRow(columns, values);
        }
    }

    private sealed class CsvRow(Dictionary<string, int> columns, string[] fields)
    {
        public string this[string name] => fields[columns[name]];
        public int Number(string name) => int.Parse(this[name], CultureInfo.InvariantCulture);
        public void Expect<T>(string name, T expected) where T : IFormattable =>
            Expect(name, expected.ToString(null, CultureInfo.InvariantCulture));

        public void Expect(string name, string expected)
        {
            var value = this[name];
            if (value != expected)
            {
                throw new InvalidDataException($"Case '{this["case_id"]}', {name}: expected '{expected}', found '{value}'.");
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
