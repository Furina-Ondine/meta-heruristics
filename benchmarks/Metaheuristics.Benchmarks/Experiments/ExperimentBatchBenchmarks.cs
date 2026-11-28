using Anastasya.Metaheuristics.Experiments.Configuration;
using Anastasya.Metaheuristics.Experiments.Execution;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Experiments;

[BenchmarkCategory("Experiments")]
[InvocationCount(1)]
public class ExperimentBatchBenchmarks
{
    private BatchWorkload _workload = null!;
    private ExperimentExecutionOptions _options = null!;
    private int _validatedRuns;

    [Params(BatchScenario.ShortGrid10, BatchScenario.LongPso30, BatchScenario.MixedPso)]
    public BatchScenario Scenario { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        _workload = BatchWorkload.Create(Scenario);
        if (Scenario == BatchScenario.MixedPso)
        {
            // Serial execution exposes the production plan's supply order in the closed CSV.
            var serial = _workload.PrepareOptions(globalConcurrency: 1);
            ExperimentRunner.RunAsync(_workload.Definition, serial).GetAwaiter().GetResult();
            BatchValidation.ValidateAndClean(_workload, serial, checkMixedOrder: true);
        }
    }

    [IterationSetup]
    public void PrepareBatch() => _options = _workload.PrepareOptions();

    [Benchmark]
    public Task RunBatch() => ExperimentRunner.RunAsync(_workload.Definition, _options);

    [IterationCleanup]
    public void ValidateBatch() => _validatedRuns = BatchValidation.ValidateAndClean(_workload, _options);

    [GlobalCleanup]
    public void Report() => Console.WriteLine($"scenario={Scenario} validatedRuns={_validatedRuns}");
}
