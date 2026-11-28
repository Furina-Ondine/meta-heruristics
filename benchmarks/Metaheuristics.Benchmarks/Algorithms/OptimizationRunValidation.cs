using Anastasya.Metaheuristics.Core.Execution;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Core.Randomness;

namespace Anastasya.Metaheuristics.Benchmarks.Algorithms;

internal static class OptimizationRunValidation
{
    public static void VerifySummary(
        OptimizationRunSummary summary,
        OptimizerWorkload workload,
        int iterations,
        ulong seed)
    {
        var evaluations = AlgorithmWorkloads.PopulationSize + (iterations * workload.EvaluationsPerIteration);
        if (summary.Iterations != iterations || summary.Evaluations != evaluations)
        {
            throw new InvalidOperationException(
                $"Expected {iterations} iterations and {evaluations} evaluations. "
                + $"Observed {summary.Iterations} iterations and {summary.Evaluations} evaluations.");
        }

        if (summary.Seed != seed || summary.TerminationReason != TerminationReason.MaxIterations || summary.Trace.Count != 0)
        {
            throw new InvalidOperationException(
                $"Unexpected optimization result: Seed={summary.Seed}, TerminationReason={summary.TerminationReason}, TraceCount={summary.Trace.Count}.");
        }
    }

    public static string CheckFireflyRepairs(
        ContinuousProblem problem,
        IOptimizer optimizer,
        OptimizationRunOptions options,
        OptimizationRunSummary original)
    {
        var repair = new CountingRepair(problem.Repair);
        var probeProblem = new ContinuousProblem(problem.Dimension, problem.Objective, repair, problem.Direction, problem.Constraints);
        var replay = OptimizationRunner.Execute(probeProblem, optimizer, options, original.Seed);
        if (replay.Iterations != original.Iterations || replay.Evaluations != original.Evaluations || replay.BestEvaluation != original.BestEvaluation)
        {
            throw new InvalidOperationException("The Firefly Repair probe changed the run result.");
        }

        // Firefly repairs each initial position and once after every attraction move.
        var population = AlgorithmWorkloads.PopulationSize;
        var moves = repair.Calls - population;
        var maximumMoves = original.Iterations * population * (population - 1) / 2;
        if (moves <= 0 || moves > maximumMoves)
        {
            throw new InvalidOperationException($"Expected 1–{maximumMoves} Firefly moves. Observed {moves}.");
        }

        return FormattableString.Invariant($" RepairCalls={repair.Calls} Moves={moves}");
    }

    public static string CheckInitialConstraints(ContinuousProblem problem, IOptimizer optimizer, OptimizerWorkload workload, ulong seed)
    {
        var constraint = new CountingConstraint(problem.Constraints.Single());
        var probeProblem = new ContinuousProblem(problem.Dimension, problem.Objective, problem.Repair, problem.Direction, [constraint]);
        var initialOptions = new OptimizationRunOptions(StoppingConditions.MaxIterations(0));
        var summary = OptimizationRunner.Execute(probeProblem, optimizer, initialOptions, seed);
        VerifySummary(summary, workload, iterations: 0, seed);

        if (constraint.Feasible == 0 || constraint.Infeasible == 0 || constraint.Feasible + constraint.Infeasible != summary.Evaluations)
        {
            throw new InvalidOperationException(
                $"The initial population did not exercise both constraint outcomes. Feasible={constraint.Feasible}, Infeasible={constraint.Infeasible}.");
        }

        if (!summary.BestEvaluation.Constraints.IsFeasible)
        {
            throw new InvalidOperationException("The optimizer selected an infeasible initial solution despite having feasible solutions.");
        }

        return FormattableString.Invariant($" InitialFeasible={constraint.Feasible} InitialInfeasible={constraint.Infeasible}");
    }

    private sealed class CountingRepair(ICandidateRepair repair) : ICandidateRepair
    {
        public int Calls { get; private set; }

        public void Repair(Span<double> position, RandomSource random)
        {
            Calls++;
            repair.Repair(position, random);
        }
    }

    private sealed class CountingConstraint(IConstraint constraint) : IConstraint
    {
        public int Feasible { get; private set; }

        public int Infeasible { get; private set; }

        public double EvaluateViolation(ReadOnlySpan<double> position)
        {
            var violation = constraint.EvaluateViolation(position);
            if (violation == 0)
            {
                Feasible++;
            }
            else
            {
                Infeasible++;
            }

            return violation;
        }
    }
}
