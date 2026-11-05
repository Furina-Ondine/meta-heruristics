using Anastasya.Metaheuristics.Experiments.Configuration;
using Microsoft.VisualBasic.FileIO;

namespace Anastasya.Metaheuristics.Tests.Experiments;

internal static class CsvTestData
{
    internal static List<Dictionary<string, string>> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var parser = new TextFieldParser(stream)
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false,
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields()!;
        var rows = new List<Dictionary<string, string>>();
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields()!;
            Xunit.Assert.Equal(header.Length, fields.Length);
            rows.Add(header.Zip(fields).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal));
        }

        return rows;
    }
}

internal sealed class CsvTestDirectory : IDisposable
{
    internal CsvTestDirectory() => Directory.CreateDirectory(Path);

    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"meta-experiments-{Guid.NewGuid():N}");

    internal string BatchPath => Xunit.Assert.Single(Directory.GetDirectories(Path));

    internal ExperimentExecutionOptions Options(
        int concurrency = 1,
        ulong baseSeed = 71,
        IReadOnlyList<ulong>? seeds = null,
        bool saveTrace = true,
        bool savePosition = true) => new(
            new ExperimentOutputOption(ExperimentOutputType.Csv, Path) { SaveTrace = saveTrace, SavePosition = savePosition })
        {
            BaseSeed = baseSeed,
            GlobalMaxConcurrency = concurrency,
            Seeds = seeds,
        };

    internal List<Dictionary<string, string>> Runs(string caseId) => CsvTestData.Read(
        System.IO.Path.Combine(BatchPath, $"case-{caseId}", "runs.csv"))
        .OrderBy(static row => int.Parse(row["repetition_index"], System.Globalization.CultureInfo.InvariantCulture))
        .ToList();

    internal Dictionary<string, string> Summary(string caseId) => Xunit.Assert.Single(CsvTestData.Read(
        System.IO.Path.Combine(BatchPath, $"case-{caseId}", "summary.csv")));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
