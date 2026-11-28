using Anastasya.Metaheuristics.Algorithms.Bat;
using Anastasya.Metaheuristics.Algorithms.Cuckoo;
using Anastasya.Metaheuristics.Algorithms.Firefly;
using Anastasya.Metaheuristics.Algorithms.Pso;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;

namespace Anastasya.Metaheuristics.Benchmarks.Algorithms;

public enum AlgorithmId
{
    Bat,
    Cuckoo,
    Pso,
    Firefly,
}

internal static class AlgorithmWorkloads
{
    public const int PopulationSize = 64;
    public const int Iterations = 30;
    public const ulong WorkspacePrimingSeed = ulong.MaxValue;

    private const int CuckooLevyCandidateCount = 2;
    private const double CuckooAbandonmentRate = 0.25;

    private static readonly Dictionary<AlgorithmId, OptimizerWorkload> Workloads = new()
    {
        [AlgorithmId.Bat] = Register<BatOptimizer, BatOptimizerOptions>(
            new BatOptimizerOptions { PopulationSize = PopulationSize },
            static (initializer, options) => new BatOptimizer(initializer, options),
            PopulationSize),
        [AlgorithmId.Cuckoo] = Register<CuckooOptimizer, CuckooOptimizerOptions>(
            new CuckooOptimizerOptions
            {
                PopulationSize = PopulationSize,
                LevyCandidateCount = CuckooLevyCandidateCount,
                AbandonmentRate = CuckooAbandonmentRate,
            },
            static (initializer, options) => new CuckooOptimizer(initializer, options),
            CuckooLevyCandidateCount + (int)(CuckooAbandonmentRate * PopulationSize)),
        [AlgorithmId.Pso] = Register<PsoOptimizer, PsoOptimizerOptions>(
            new PsoOptimizerOptions { PopulationSize = PopulationSize },
            static (initializer, options) => new PsoOptimizer(initializer, options),
            PopulationSize),
        [AlgorithmId.Firefly] = Register<FireflyOptimizer, FireflyOptimizerOptions>(
            new FireflyOptimizerOptions { PopulationSize = PopulationSize },
            static (initializer, options) => new FireflyOptimizer(initializer, options),
            PopulationSize),
    };

    public static IEnumerable<AlgorithmId> GetRegisteredIds()
    {
        var productionTypes = typeof(BatOptimizer).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(IOptimizer).IsAssignableFrom(type))
            .ToHashSet();
        var registeredTypes = Workloads.Values.Select(workload => workload.OptimizerType).ToHashSet();
        if (registeredTypes.Count != Workloads.Count || !productionTypes.SetEquals(registeredTypes))
        {
            throw new InvalidOperationException(
                $"Optimizer benchmark registration mismatch. Missing: {string.Join(", ", productionTypes.Except(registeredTypes))}. "
                + $"Unexpected: {string.Join(", ", registeredTypes.Except(productionTypes))}. "
                + $"Registered type count: {registeredTypes.Count}, catalog entry count: {Workloads.Count}.");
        }

        return Workloads.Keys;
    }

    public static OptimizerWorkload Get(AlgorithmId algorithm) => Workloads[algorithm];

    private static OptimizerWorkload Register<TOptimizer, TOptions>(
        TOptions options,
        Func<ICandidateInitializer, TOptions, TOptimizer> create,
        int evaluationsPerIteration)
        where TOptimizer : class, IOptimizer
        where TOptions : class =>
        new(typeof(TOptimizer), options, initializer => create(initializer, options), evaluationsPerIteration);
}

internal sealed record OptimizerWorkload(
    Type OptimizerType,
    object Options,
    Func<ICandidateInitializer, IOptimizer> CreateOptimizer,
    int EvaluationsPerIteration);
