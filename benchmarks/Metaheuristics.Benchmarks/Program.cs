using Anastasya.Metaheuristics.Benchmarks.Experiments;
using BenchmarkDotNet.Running;

if (args.Length > 0 && args[0] == "--peak-memory")
{
    return await PeakMemoryCommand.RunAsync(args).ConfigureAwait(false);
}

var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
return summaries.Any(summary => summary.HasCriticalValidationErrors ||
    summary.Reports.Any(report => !report.Success)) ? 1 : 0;
