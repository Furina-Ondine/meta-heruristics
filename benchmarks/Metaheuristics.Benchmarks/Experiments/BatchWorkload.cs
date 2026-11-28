using Anastasya.Metaheuristics.Algorithms.Pso;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Experiments.Configuration;

namespace Anastasya.Metaheuristics.Benchmarks.Experiments;

public enum BatchScenario
{
    ShortGrid10,
    LongPso30,
    MixedPso,
    ShortGrid100,
}

internal sealed record PsoCase(int Dimension, int Population, int Iterations)
{
    internal string Id => FormattableString.Invariant($"D{Dimension}-P{Population}-I{Iterations}");

    internal ExperimentGroupSetup CreateGroup() => new(
        new ContinuousProblem(Dimension, SphereObjective.Instance, CandidateRepairs.Clamp(-5, 5)),
        new PsoOptimizer(new UniformInitializer(-5, 5), new PsoOptimizerOptions { PopulationSize = Population }),
        new OptimizationRunOptions(StoppingConditions.MaxIterations(Iterations)) { Trace = OptimizationTraceOptions.None });
}

internal sealed class BatchWorkload
{
    internal static readonly PsoCase ShortPso = new(30, 50, 10);
    internal static readonly PsoCase LongPso = new(30, 50, 500);
    internal const string BatchId = "batch";

    private BatchWorkload(IEnumerable<PsoCase> cases, int repetitions, int caseConcurrency, int globalConcurrency, ulong baseSeed)
    {
        Definition = new ExperimentDefinition(cases.Select(config => new ExperimentCase<PsoCase>(
            config.Id, config, repetitions, static (item, _) => item.CreateGroup(), caseConcurrency)));
        GlobalConcurrency = globalConcurrency;
        BaseSeed = baseSeed;
    }

    internal ExperimentDefinition Definition { get; }
    internal int GlobalConcurrency { get; }
    internal ulong BaseSeed { get; }

    internal static BatchWorkload Create(BatchScenario scenario) => scenario switch
    {
        BatchScenario.ShortGrid10 => ShortGrid(10),
        BatchScenario.ShortGrid100 => ShortGrid(100),
        BatchScenario.LongPso30 => new([LongPso], 30, 4, 8, 330001),
        BatchScenario.MixedPso => new([ShortPso, LongPso], 4, 2, 2, 440001),
        _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
    };

    private static BatchWorkload ShortGrid(int repetitions)
    {
        var cases = from dimension in Enumerable.Range(2, 10)
                    from populationIndex in Enumerable.Range(0, 10)
                    from iterations in Enumerable.Range(4, 10)
                    select new PsoCase(dimension, 16 + (4 * populationIndex), iterations);
        return new(cases, repetitions, 1, 8, 220001);
    }

    internal ExperimentExecutionOptions PrepareOptions(int? globalConcurrency = null)
    {
        var root = Directory.CreateTempSubdirectory("metaheuristics-batch-");
        var output = new ExperimentOutputOption(ExperimentOutputType.Csv, root.FullName)
        {
            BatchId = BatchId,
            SavePosition = true,
            SaveTrace = false,
            SummaryMetrics = ExperimentSummaryMetrics.Default,
        };
        return new(output) { BaseSeed = BaseSeed, GlobalMaxConcurrency = globalConcurrency ?? GlobalConcurrency };
    }
}
