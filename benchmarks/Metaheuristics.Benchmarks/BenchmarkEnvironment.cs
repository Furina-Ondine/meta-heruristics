using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Anastasya.Metaheuristics.Benchmarks;

internal static class BenchmarkEnvironment
{
    public static void LogVectorCapabilities()
    {
        Console.WriteLine(
            $"VectorCapabilities Runtime={Environment.Version} Vector<ulong>.Count={Vector<ulong>.Count} " +
            $"Vector<double>.Count={Vector<double>.Count} Vector.IsHardwareAccelerated={Vector.IsHardwareAccelerated} " +
            $"Vector128={Vector128.IsHardwareAccelerated} Vector256={Vector256.IsHardwareAccelerated} " +
            $"Vector512={Vector512.IsHardwareAccelerated} SSE2={Sse2.IsSupported} AVX={Avx.IsSupported} " +
            $"AVX2={Avx2.IsSupported} AVX512F={Avx512F.IsSupported} AVX512F.VL={Avx512F.VL.IsSupported} " +
            $"AVX10v1={Avx10v1.IsSupported} FMA={Fma.IsSupported} AdvSimd={AdvSimd.IsSupported} " +
            $"DOTNET_MaxVectorTBitWidth={Environment.GetEnvironmentVariable("DOTNET_MaxVectorTBitWidth")}");
    }
}
