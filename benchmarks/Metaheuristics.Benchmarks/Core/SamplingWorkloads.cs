namespace Anastasya.Metaheuristics.Benchmarks.Core;

internal static class SamplingWorkloads
{
    internal const ulong UniformSeed = 0x0123_4567_89AB_CDEFUL;
    internal const ulong NormalSeed = 0x0BAD_F00D_CAFE_BEEFUL;
    internal const double Lower = -5;
    internal const double Upper = 5;
    internal const int ReplayCalls = 4;

    internal static bool InUnitInterval(double value) => value >= 0 && value < 1;

    internal static bool InSamplingInterval(double value) => value >= Lower && value < Upper;
}
