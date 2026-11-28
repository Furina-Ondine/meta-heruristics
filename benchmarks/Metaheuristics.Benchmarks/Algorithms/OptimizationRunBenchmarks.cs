using System.Text.Json;
using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Algorithms;

[BenchmarkCategory("Algorithms")]
public class OptimizationRunBenchmarks
{
    private ContinuousProblem _problem = null!;
    private ICandidateInitializer _initializer = null!;
    private OptimizerWorkload _workload = null!;
    private IOptimizer _reusedOptimizer = null!;
    private OptimizationRunOptions _runOptions = null!;

    public static IEnumerable<AlgorithmId> AlgorithmValues => AlgorithmWorkloads.GetRegisteredIds();

    public static IEnumerable<ProblemId> ProblemValues => ProblemWorkloads.Ids;

    public static IEnumerable<int> DimensionValues => BenchmarkDimensions.Values;

    [ParamsSource(nameof(AlgorithmValues))]
    public AlgorithmId Algorithm { get; set; }

    [ParamsSource(nameof(ProblemValues))]
    public ProblemId Problem { get; set; }

    [ParamsSource(nameof(DimensionValues))]
    public int Dimension { get; set; }

    [Params(20260905UL, 20261128UL)]
    public ulong Seed { get; set; }

    [GlobalSetup(Target = nameof(FirstRun))]
    public void SetupFirstRun()
    {
        Prepare();
        ValidateAndLog(FirstRun(), nameof(FirstRun), () => _workload.CreateOptimizer(_initializer));
    }

    [GlobalSetup(Target = nameof(ReusedRun))]
    public void SetupReusedRun()
    {
        Prepare();
        _reusedOptimizer = CreateWarmedOptimizer();
        ValidateAndLog(ReusedRun(), nameof(ReusedRun), () => _reusedOptimizer);

        // The measured instance starts with only the dedicated priming run.
        _reusedOptimizer = CreateWarmedOptimizer();
    }

    [Benchmark]
    public OptimizationRunSummary FirstRun() =>
        OptimizationRunner.Execute(_problem, _workload.CreateOptimizer(_initializer), _runOptions, Seed);

    [Benchmark]
    public OptimizationRunSummary ReusedRun() =>
        OptimizationRunner.Execute(_problem, _reusedOptimizer, _runOptions, Seed);

    private void Prepare()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        _workload = AlgorithmWorkloads.Get(Algorithm);
        var problemWorkload = ProblemWorkloads.Get(Problem);
        _initializer = problemWorkload.CreateInitializer();
        _problem = problemWorkload.CreateProblem(Dimension);
        _runOptions = new OptimizationRunOptions(StoppingConditions.MaxIterations(AlgorithmWorkloads.Iterations));
        Console.WriteLine($"AlgorithmOptions Algorithm={Algorithm} {JsonSerializer.Serialize(_workload.Options)}");
    }

    private IOptimizer CreateWarmedOptimizer()
    {
        var optimizer = _workload.CreateOptimizer(_initializer);
        var summary = OptimizationRunner.Execute(_problem, optimizer, _runOptions, AlgorithmWorkloads.WorkspacePrimingSeed);
        OptimizationRunValidation.VerifySummary(summary, _workload, AlgorithmWorkloads.Iterations, AlgorithmWorkloads.WorkspacePrimingSeed);
        return optimizer;
    }

    private void ValidateAndLog(
        OptimizationRunSummary summary,
        string workspace,
        Func<IOptimizer> getValidationOptimizer)
    {
        OptimizationRunValidation.VerifySummary(summary, _workload, AlgorithmWorkloads.Iterations, Seed);
        var repairEvidence = Algorithm == AlgorithmId.Firefly
            ? OptimizationRunValidation.CheckFireflyRepairs(_problem, getValidationOptimizer(), _runOptions, summary)
            : string.Empty;
        var constraintEvidence = Problem == ProblemId.ConstrainedSphere
            ? OptimizationRunValidation.CheckInitialConstraints(_problem, getValidationOptimizer(), _workload, Seed)
            : string.Empty;

        var identity = FormattableString.Invariant($"Algorithm={Algorithm} Problem={Problem} Dimension={Dimension} Seed={Seed} Workspace={workspace}");
        var counts = FormattableString.Invariant($"Iterations={summary.Iterations} Evaluations={summary.Evaluations} TerminationReason={summary.TerminationReason} TracePoints={summary.Trace.Count}");
        var result = FormattableString.Invariant($"BestObjective={summary.BestEvaluation.Objective:G17} TotalViolation={summary.BestEvaluation.Constraints.TotalViolation:G17}");
        Console.WriteLine($"AlgorithmWorkload {identity} {counts} {result}{repairEvidence}{constraintEvidence}");
    }
}
