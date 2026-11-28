using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Core.Randomness;

namespace Anastasya.Metaheuristics.Benchmarks;

internal sealed class SphereObjective : IObjectiveFunction
{
    public static SphereObjective Instance { get; } = new();

    private SphereObjective()
    {
    }

    public double Evaluate(ReadOnlySpan<double> position)
    {
        var result = 0.0;
        foreach (var value in position)
        {
            result += value * value;
        }

        return result;
    }
}

internal sealed class UniformInitializer(double lower, double upper) : ICandidateInitializer
{
    public void Initialize(Span<double> position, RandomSource random)
    {
        for (var index = 0; index < position.Length; index++)
        {
            position[index] = random.NextDouble(lower, upper);
        }
    }
}
