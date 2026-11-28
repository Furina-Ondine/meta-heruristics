using System.Runtime.Intrinsics;
using Anastasya.Metaheuristics.Core.Problems;
using Anastasya.Metaheuristics.Core.Randomness;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Core;

public enum RepairKind
{
    Clamp,
    Reflect,
    RandomReset,
}

[BenchmarkCategory("Core")]
[InvocationCount(1)]
public class RepairBenchmarks
{
    private const int BlockCount = 1024;
    private const ulong Seed = SamplingWorkloads.UniformSeed;
    private const double Lower = SamplingWorkloads.Lower;
    private const double Upper = SamplingWorkloads.Upper;

    private double[] _template = null!;
    private double[][] _positions = null!;
    private ICandidateRepair _repair = null!;
    private RandomSource _random = null!;

    public static IEnumerable<int> Lengths => BenchmarkDimensions.Values;

    [ParamsSource(nameof(Lengths))]
    public int Length { get; set; }

    [ParamsAllValues]
    public RepairKind Kind { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _repair = Kind switch
        {
            RepairKind.Clamp => CandidateRepairs.Clamp(Lower, Upper),
            RepairKind.Reflect => CandidateRepairs.Reflect(Lower, Upper),
            RepairKind.RandomReset => CandidateRepairs.RandomReset(Lower, Upper),
            _ => throw new InvalidOperationException($"Unsupported Repair kind {Kind}."),
        };
        _template = CreateTemplate(Length);
        _positions = new double[BlockCount][];
        for (var block = 0; block < _positions.Length; block++)
        {
            _positions[block] = new double[Length];
        }

        ResetPositions();
        Apply();
        var outOfBounds = VerifyRepair();

        BenchmarkEnvironment.LogVectorCapabilities();
        var width = Kind == RepairKind.Clamp ? GetClampWidth() : 1;
        var (fullBlocks, remainder) = Math.DivRem(Length, width);
        var randomSamples = Kind == RepairKind.RandomReset ? outOfBounds * BlockCount : 0;
        Console.WriteLine(FormattableString.Invariant(
            $"// Core repair: {Kind}, length={Length}, repairsPerInvoke={BlockCount}, outOfBoundsPerRepair={outOfBounds}, scalarSamplesPerInvoke={randomSamples}, width={width}, full={fullBlocks}, remainder={remainder}"));
    }

    [IterationSetup]
    public void ResetPositions()
    {
        foreach (var position in _positions)
        {
            _template.CopyTo(position, 0);
        }

        _random = new RandomSource(Seed);
    }

    [Benchmark(OperationsPerInvoke = BlockCount)]
    public void Apply()
    {
        foreach (var position in _positions)
        {
            _repair.Repair(position, _random);
        }
    }

    private static double[] CreateTemplate(int length)
    {
        var template = new double[length];
        for (var index = 0; index < template.Length; index++)
        {
            template[index] = (index % 8) switch
            {
                0 => -7,
                4 => 7,
                _ => 1,
            };
        }

        return template;
    }

    private int VerifyRepair()
    {
        var outOfBounds = _template.Count(static value => value < Lower || value > Upper);
        var expectedCount = (Length + 3) / 4;
        if (outOfBounds != expectedCount)
        {
            throw new InvalidOperationException($"Repair template at length {Length} has {outOfBounds} out-of-range values, expected {expectedCount}.");
        }

        var reference = new RandomSource(Seed);
        for (var block = 0; block < _positions.Length; block++)
        {
            VerifyPosition(_positions[block], reference, block);
        }

        if (_random.NextULong() != reference.NextULong() || _random.NextULongVector() != reference.NextULongVector())
        {
            throw new InvalidOperationException($"{Kind} consumed an unexpected amount of random state at length {Length}.");
        }

        return outOfBounds;
    }

    private void VerifyPosition(double[] position, RandomSource reference, int block)
    {
        for (var index = 0; index < position.Length; index++)
        {
            var expected = _template[index];
            if (expected < Lower || expected > Upper)
            {
                expected = GetExpectedOutOfRangeValue(expected, reference);
            }

            if (position[index] != expected)
            {
                throw new InvalidOperationException($"{Kind} produced an unexpected result at length {Length}, block {block}, index {index}.");
            }
        }
    }

    private double GetExpectedOutOfRangeValue(double input, RandomSource reference) => Kind switch
    {
        RepairKind.Clamp => input < Lower ? Lower : Upper,
        RepairKind.Reflect => input < Lower ? -3 : 3,
        RepairKind.RandomReset => Lower + ((Upper - Lower) * reference.NextDouble()),
        _ => throw new InvalidOperationException($"Unsupported Repair kind {Kind}."),
    };

    // TensorPrimitives.Clamp chooses the widest accelerated vector that fits these input lengths.
    private static int GetClampWidth()
    {
        if (Vector512.IsHardwareAccelerated)
        {
            return Vector512<double>.Count;
        }

        if (Vector256.IsHardwareAccelerated)
        {
            return Vector256<double>.Count;
        }

        return Vector128.IsHardwareAccelerated ? Vector128<double>.Count : 1;
    }
}
