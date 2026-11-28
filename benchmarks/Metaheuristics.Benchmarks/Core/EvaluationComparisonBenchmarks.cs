using Anastasya.Metaheuristics.Core.Comparison;
using Anastasya.Metaheuristics.Core.Problems;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Core;

[BenchmarkCategory("Core")]
public class EvaluationComparisonBenchmarks
{
    private Evaluation _feasibleOne;
    private Evaluation _feasibleTwo;
    private Evaluation _infeasibleOne;

    [GlobalSetup]
    public void Setup()
    {
        _feasibleOne = new Evaluation(1, ConstraintEvaluation.Feasible);
        _feasibleTwo = new Evaluation(2, ConstraintEvaluation.Feasible);
        _infeasibleOne = new Evaluation(1, new ConstraintEvaluation(1, 1, 1));

        if (!FeasibleObjectives() || !FeasibleAgainstInfeasible() || InfeasibleAgainstFeasible())
        {
            throw new InvalidOperationException("Evaluation comparison did not match the expected minimization and feasibility ordering.");
        }
    }

    [Benchmark]
    public bool FeasibleObjectives() => EvaluationComparer.IsBetter(_feasibleOne, _feasibleTwo, OptimizationDirection.Minimize);

    [Benchmark]
    public bool FeasibleAgainstInfeasible() => EvaluationComparer.IsBetter(_feasibleTwo, _infeasibleOne, OptimizationDirection.Minimize);

    [Benchmark]
    public bool InfeasibleAgainstFeasible() => EvaluationComparer.IsBetter(_infeasibleOne, _feasibleTwo, OptimizationDirection.Minimize);
}
