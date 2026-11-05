using System.Globalization;
using System.Runtime.ExceptionServices;
using Anastasya.Metaheuristics.Experiments.Configuration;

namespace Anastasya.Metaheuristics.Experiments.Output;

internal sealed class CsvExperimentOutput : IDisposable
{
    internal const int DefaultBufferCapacity = 64 * 1024;

    private CsvExperimentOutput(string outputTarget, CsvCaseOutput[] cases)
    {
        OutputTarget = outputTarget;
        Cases = cases;
    }

    internal string OutputTarget { get; }

    internal IReadOnlyList<CsvCaseOutput> Cases { get; }

    internal static CsvExperimentOutput Prepare(
        IReadOnlyList<ExperimentCase> cases,
        ExperimentOutputOption option,
        int globalMaxConcurrency,
        int bufferCapacity = DefaultBufferCapacity,
        Func<string, FileMode, Stream>? openStream = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferCapacity);
        var reserved = new HashSet<string>(CsvFormat.RunColumns.Concat(CsvFormat.SummaryColumns), StringComparer.Ordinal)
        {
            "position",
        };
        var snapshots = cases.Select(experimentCase => SnapshotConditions(experimentCase, reserved)).ToArray();
        var root = Path.GetFullPath(option.OutputTarget);
        var originalId = DateTime.Now.ToString("yyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var batchId = originalId;
        Directory.CreateDirectory(root);
        string outputTarget;
        for (var suffix = 0; ; suffix++)
        {
            batchId = suffix == 0 ? originalId : $"{originalId}-{suffix:D2}";
            outputTarget = Path.Combine(root, $"batch-{batchId}");
            if (Path.Exists(outputTarget))
            {
                continue;
            }

            // CreateNew arbitrates across processes; the temporary claim disappears on close.
            var claimPath = outputTarget + ".claim";
            FileStream claim;
            try
            {
                claim = new FileStream(claimPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (File.Exists(claimPath) || Path.Exists(outputTarget))
            {
                continue;
            }

            using (claim)
            {
                if (Path.Exists(outputTarget))
                {
                    continue;
                }

                Directory.CreateDirectory(outputTarget);
                break;
            }
        }

        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var writers = new CsvCaseOutput[cases.Count];
        for (var index = 0; index < cases.Count; index++)
        {
            var experimentCase = cases[index];
            var originalName = SanitizeCaseDirectory(experimentCase.Id);
            var directoryName = originalName;
            var suffix = index + 1;
            while (!directories.Add(directoryName))
            {
                directoryName = $"{originalName}-{suffix++:D2}";
            }

            var directory = Path.Combine(outputTarget, directoryName);
            Directory.CreateDirectory(directory);
            if (option.SaveTrace)
            {
                Directory.CreateDirectory(Path.Combine(directory, "traces"));
            }

            writers[index] = new CsvCaseOutput(
                experimentCase,
                batchId,
                directory,
                snapshots[index].Keys,
                snapshots[index].Values,
                option,
                globalMaxConcurrency,
                bufferCapacity,
                openStream);
        }

        return new CsvExperimentOutput(outputTarget, writers);
    }

    public void Dispose()
    {
        Exception? firstFailure = null;
        foreach (var writer in Cases)
        {
            try
            {
                writer.Dispose();
            }
            catch (Exception exception)
            {
                firstFailure ??= exception;
            }
        }

        if (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }
    }

    private static (string[] Keys, string[] Values) SnapshotConditions(ExperimentCase experimentCase, HashSet<string> reserved)
    {
        var conditions = experimentCase.Conditions.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray();
        foreach (var pair in conditions)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || reserved.Contains(pair.Key))
            {
                throw new ArgumentException($"The condition key '{pair.Key}' is empty or reserved.", nameof(experimentCase));
            }
        }

        return (
            conditions.Select(static pair => pair.Key).ToArray(),
            conditions.Select(static pair => pair.Value?.ToString() ?? string.Empty).ToArray());
    }

    private static string SanitizeCaseDirectory(string caseId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var characters = caseId.Select(character => character is '/' or '\\' || invalid.Contains(character) ? '_' : character).ToArray();
        return $"case-{new string(characters).TrimEnd('.', ' ')}";
    }
}
