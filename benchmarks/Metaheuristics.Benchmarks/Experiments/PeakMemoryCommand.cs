using System.Diagnostics;
using Anastasya.Metaheuristics.Experiments.Execution;

namespace Anastasya.Metaheuristics.Benchmarks.Experiments;

internal static class PeakMemoryCommand
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not ["--peak-memory", nameof(BatchScenario.ShortGrid10) or nameof(BatchScenario.ShortGrid100)])
        {
            Console.Error.WriteLine("Usage: --peak-memory ShortGrid10 | ShortGrid100");
            return 1;
        }

        try
        {
            var scenario = Enum.Parse<BatchScenario>(args[1]);
            var workload = BatchWorkload.Create(scenario);
            var options = workload.PrepareOptions();
            await ExperimentRunner.RunAsync(workload.Definition, options).ConfigureAwait(false);
            using var process = Process.GetCurrentProcess();
            var peak = process.PeakWorkingSet64;
            if (peak <= 0)
            {
                throw new InvalidOperationException("The operating system did not return a positive peak working set.");
            }

            var runs = BatchValidation.ValidateAndClean(workload, options);
            Console.WriteLine(FormattableString.Invariant($"scenario={scenario} validatedRuns={runs} peakWorkingSetBytes={peak}"));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
