using System.Numerics;
using Anastasya.Metaheuristics.Core.Randomness;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Core;

[BenchmarkCategory("Core")]
public class RandomFillBenchmarks
{
    private RandomSource _random = null!;
    private ulong[] _ulongs = null!;
    private double[] _doubles = null!;

    public static IEnumerable<int> Lengths => BenchmarkDimensions.Values;

    [ParamsSource(nameof(Lengths))]
    public int Length { get; set; }

    [GlobalSetup(Targets = [nameof(FillULong), nameof(FillUnitDouble), nameof(FillBoundedDouble)])]
    public void SetupUniform()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        _ulongs = new ulong[Length];
        _doubles = new double[Length];
        var width = Vector<ulong>.Count;
        VerifyReplay(FillULong, _ulongs, SamplingWorkloads.UniformSeed, width, 1, ulong.MaxValue, static value => value != ulong.MaxValue);
        VerifyReplay(FillUnitDouble, _doubles, SamplingWorkloads.UniformSeed, width, 1, double.NaN, SamplingWorkloads.InUnitInterval);
        VerifyReplay(FillBoundedDouble, _doubles, SamplingWorkloads.UniformSeed, width, 1, double.NaN, SamplingWorkloads.InSamplingInterval);
        _random = new RandomSource(SamplingWorkloads.UniformSeed);
    }

    [GlobalSetup(Target = nameof(FillStandardNormal))]
    public void SetupNormal()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        _doubles = new double[Length];
        VerifyReplay(FillStandardNormal, _doubles, SamplingWorkloads.NormalSeed, 2 * Vector<double>.Count, 2, double.NaN, double.IsFinite);
        _random = new RandomSource(SamplingWorkloads.NormalSeed);
    }

    [Benchmark]
    public ulong FillULong()
    {
        _random.Fill(_ulongs);
        return _ulongs[^1];
    }

    [Benchmark]
    public double FillUnitDouble()
    {
        _random.Fill(_doubles);
        return _doubles[^1];
    }

    [Benchmark]
    public double FillBoundedDouble()
    {
        _random.Fill(_doubles, SamplingWorkloads.Lower, SamplingWorkloads.Upper);
        return _doubles[^1];
    }

    [Benchmark]
    public double FillStandardNormal()
    {
        StandardNormal.Fill(_random, _doubles);
        return _doubles[^1];
    }

    private void VerifyReplay<T>(Func<T> fill, T[] buffer, ulong seed, int blockWidth, int roundsPerBlock, T marker, Func<T, bool> isValid)
        where T : IEquatable<T>
    {
        var name = fill.Method.Name;
        _random = new RandomSource(seed);
        var samples = new T[SamplingWorkloads.ReplayCalls][];
        for (var index = 0; index < samples.Length; index++)
        {
            Array.Fill(buffer, marker);
            fill();
            samples[index] = (T[])buffer.Clone();
        }

        _random = new RandomSource(seed);
        foreach (var expected in samples)
        {
            Array.Fill(buffer, marker);
            if (!fill().Equals(expected[^1]) || !buffer.AsSpan().SequenceEqual(expected) || !Array.TrueForAll(buffer, value => isValid(value)))
            {
                throw new InvalidOperationException($"{name} produced invalid or nonreproducible samples at length {Length}.");
            }
        }

        var (fullBlocks, tail) = Math.DivRem(Length, blockWidth);
        var rounds = (fullBlocks + (tail == 0 ? 0 : 1)) * roundsPerBlock;
        var next = VerifyState(name, seed, samples.Length * rounds);
        Console.WriteLine(FormattableString.Invariant(
            $"// Core replay: {name}, seed=0x{seed:X16}, calls={samples.Length}, length={Length}, block={blockWidth}, full={fullBlocks}, tail={tail}, roundsPerCall={rounds}, first={samples[0][0]}, last={samples[^1][^1]}, nextLane0=0x{next[0]:X16}"));
        LogUnrolledCoverage(name, blockWidth, fullBlocks);
    }

    private Vector<ulong> VerifyState(string name, ulong seed, int totalRounds)
    {
        var reference = new RandomSource(seed);
        for (var index = 0; index < totalRounds; index++)
        {
            reference.NextULongVector();
        }

        var next = _random.NextULongVector();
        if (next != reference.NextULongVector() || _random.NextULong() != reference.NextULong())
        {
            throw new InvalidOperationException($"{name} consumed an unexpected amount of random state at length {Length}.");
        }

        return next;
    }

    private static void LogUnrolledCoverage(string name, int blockWidth, int fullBlocks)
    {
        if (name is nameof(FillULong) or nameof(FillUnitDouble))
        {
            Console.WriteLine(FormattableString.Invariant(
                $"// Core fill coverage: {name}, group={4 * blockWidth}, fullGroups={fullBlocks / 4}, remainingVectors={fullBlocks % 4}"));
        }
    }
}
