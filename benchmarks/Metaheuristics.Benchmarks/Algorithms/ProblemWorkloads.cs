using Anastasya.Metaheuristics.Core.Problems;

namespace Anastasya.Metaheuristics.Benchmarks.Algorithms;

public enum ProblemId
{
    Sphere,
    ConstrainedSphere,
    Rastrigin,
}

internal static class ProblemWorkloads
{
    private static readonly Dictionary<ProblemId, ProblemWorkload> Workloads = new()
    {
        [ProblemId.Sphere] = new(SphereObjective.Instance, 10, 5),
        [ProblemId.ConstrainedSphere] = new(SphereObjective.Instance, 10, 5, new FirstCoordinateConstraint()),
        [ProblemId.Rastrigin] = new(new RastriginObjective(), 5.12, 5.12),
    };

    public static IEnumerable<ProblemId> Ids => Workloads.Keys;

    public static ProblemWorkload Get(ProblemId problem) => Workloads[problem];

    private sealed class FirstCoordinateConstraint : IConstraint
    {
        public double EvaluateViolation(ReadOnlySpan<double> position) => Math.Max(0, -position[0]);
    }

    private sealed class RastriginObjective : IObjectiveFunction
    {
        public double Evaluate(ReadOnlySpan<double> position)
        {
            var sum = 0.0;
            foreach (var value in position)
            {
                sum += (value * value) - (10 * Math.Cos(2 * Math.PI * value));
            }

            return (10 * position.Length) + sum;
        }
    }
}

internal sealed record ProblemWorkload(
    IObjectiveFunction Objective,
    double InitialBound,
    double RepairBound,
    IConstraint? Constraint = null)
{
    public ICandidateInitializer CreateInitializer() => new UniformInitializer(-InitialBound, InitialBound);

    public ContinuousProblem CreateProblem(int dimension) =>
        new(dimension, Objective, CandidateRepairs.Clamp(-RepairBound, RepairBound),
            OptimizationDirection.Minimize, Constraint is null ? null : [Constraint]);
}
