using Anastasya.Metaheuristics.Core.Randomness;
using BenchmarkDotNet.Attributes;

namespace Anastasya.Metaheuristics.Benchmarks.Core;

[BenchmarkCategory("Core")]
public class RandomScalarBenchmarks
{
    private RandomSource _random = null!;

    [GlobalSetup(Targets = [nameof(NextULong), nameof(NextUnitDouble), nameof(NextBoundedDouble)])]
    public void SetupUniform()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        VerifyReplay(NextULong, SamplingWorkloads.UniformSeed, 1, static _ => true);
        VerifyReplay(NextUnitDouble, SamplingWorkloads.UniformSeed, 1, SamplingWorkloads.InUnitInterval);
        VerifyReplay(NextBoundedDouble, SamplingWorkloads.UniformSeed, 1, SamplingWorkloads.InSamplingInterval);
        _random = new RandomSource(SamplingWorkloads.UniformSeed);
    }

    [GlobalSetup(Target = nameof(SampleStandardNormal))]
    public void SetupNormal()
    {
        BenchmarkEnvironment.LogVectorCapabilities();
        VerifyReplay(SampleStandardNormal, SamplingWorkloads.NormalSeed, 2, double.IsFinite);
        _random = new RandomSource(SamplingWorkloads.NormalSeed);
    }

    [Benchmark]
    public ulong NextULong() => _random.NextULong();

    [Benchmark]
    public double NextUnitDouble() => _random.NextDouble();

    [Benchmark]
    public double NextBoundedDouble() => _random.NextDouble(SamplingWorkloads.Lower, SamplingWorkloads.Upper);

    [Benchmark]
    public double SampleStandardNormal() => StandardNormal.Sample(_random);

    private void VerifyReplay<T>(Func<T> sample, ulong seed, int samplesPerCall, Func<T, bool> isValid)
        where T : IEquatable<T>
    {
        var name = sample.Method.Name;
        _random = new RandomSource(seed);
        var samples = new T[SamplingWorkloads.ReplayCalls];
        for (var index = 0; index < samples.Length; index++)
        {
            samples[index] = sample();
        }

        _random = new RandomSource(seed);
        foreach (var expected in samples)
        {
            var actual = sample();
            if (!actual.Equals(expected) || !isValid(actual))
            {
                throw new InvalidOperationException($"{name} produced an invalid or nonreproducible sample.");
            }
        }

        var reference = new RandomSource(seed);
        for (var index = 0; index < samples.Length * samplesPerCall; index++)
        {
            reference.NextULong();
        }

        var next = _random.NextULong();
        if (next != reference.NextULong() || _random.NextULongVector() != reference.NextULongVector())
        {
            throw new InvalidOperationException($"{name} consumed an unexpected amount of random state.");
        }

        Console.WriteLine(FormattableString.Invariant(
            $"// Core replay: {name}, seed=0x{seed:X16}, calls={samples.Length}, first={samples[0]}, last={samples[^1]}, next=0x{next:X16}"));
    }
}
