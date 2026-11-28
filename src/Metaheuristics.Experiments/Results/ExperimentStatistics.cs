using System.Numerics;
using Anastasya.Metaheuristics.Experiments.Configuration;

namespace Anastasya.Metaheuristics.Experiments.Results;

// 取出公开枚举的一组六位后，按组内列序使用同一套选择规则。
[Flags]
internal enum MetricSelection
{
    None = 0,
    SampleCount = 1 << 0,
    Minimum = 1 << 1,
    Maximum = 1 << 2,
    Mean = 1 << 3,
    Median = 1 << 4,
    StandardDeviation = 1 << 5,
    Numeric = Minimum | Maximum | Mean | Median | StandardDeviation,
    All = SampleCount | Numeric,
}

internal static class MetricSelectionExtensions
{
    public static MetricSelection ForMetricGroup(
        this ExperimentSummaryMetrics metrics,
        ExperimentSummaryMetrics groupStart)
    {
        var shift = BitOperations.TrailingZeroCount((ulong)groupStart);
        return (MetricSelection)((ulong)metrics >> shift) & MetricSelection.All;
    }
}

internal readonly record struct MetricStatistics<T>(
    T? Minimum,
    T? Maximum,
    T? Mean,
    T? Median,
    T? StandardDeviation)
    where T : struct;

internal sealed record CaseStatistics(
    MetricStatistics<double> Objective,
    MetricStatistics<double> Iterations,
    MetricStatistics<double> Evaluations,
    MetricStatistics<TimeSpan> Duration);

internal static class ExperimentStatisticsCalculator
{
    public static MetricStatistics<double> CreateNumeric(List<double>? samples, MetricSelection selection)
    {
        if (samples is not { Count: > 0 })
        {
            return default;
        }

        // 复用 Case 已移交的列表，按既定排序顺序计算极值、中位数与补偿求和。
        samples.Sort();
        var minimum = samples[0];
        var maximum = samples[^1];
        var (mean, deviation) = MeanAndDeviation(samples, minimum, maximum, selection);
        return new MetricStatistics<double>(
            selection.HasFlag(MetricSelection.Minimum) ? minimum : null,
            selection.HasFlag(MetricSelection.Maximum) ? maximum : null,
            mean,
            selection.HasFlag(MetricSelection.Median) ? Median(samples) : null,
            deviation);
    }

    public static MetricStatistics<TimeSpan> CreateDuration(List<double>? ticks, MetricSelection selection)
    {
        // 先以 ticks 计算，再舍入到可表示的 TimeSpan，毫秒输出精度留给 CSV 层。
        var statistics = CreateNumeric(ticks, selection);
        return new MetricStatistics<TimeSpan>(
            FromTicks(statistics.Minimum),
            FromTicks(statistics.Maximum),
            FromTicks(statistics.Mean),
            FromTicks(statistics.Median),
            FromTicks(statistics.StandardDeviation));
    }

    private static (double? Mean, double? Deviation) MeanAndDeviation(
        List<double> sortedValues,
        double minimum,
        double maximum,
        MetricSelection selection)
    {
        var needsMean = selection.HasFlag(MetricSelection.Mean);
        var needsDeviation = selection.HasFlag(MetricSelection.StandardDeviation)
            && sortedValues.Count > 1
            && double.IsFinite(minimum)
            && double.IsFinite(maximum);
        // 有定义的标准差需要有限均值，即使调用方省略均值列。
        var mean = needsMean || needsDeviation ? Mean(sortedValues, minimum, maximum) : null;
        return (
            needsMean ? mean : null,
            needsDeviation ? StandardDeviation(sortedValues, minimum, maximum, mean!.Value) : null);
    }

    private static double? Mean(List<double> sortedValues, double minimum, double maximum)
    {
        if (double.IsNegativeInfinity(minimum))
        {
            return double.IsPositiveInfinity(maximum) ? null : double.NegativeInfinity;
        }

        if (double.IsPositiveInfinity(maximum))
        {
            return double.PositiveInfinity;
        }

        // 在缩放后的数值域补偿求和，避免有限样本的中间和溢出。
        var scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
        if (scale == 0)
        {
            return 0;
        }

        var sum = 0.0;
        var compensation = 0.0;
        foreach (var value in sortedValues)
        {
            var corrected = (value / scale) - compensation;
            var next = sum + corrected;
            compensation = (next - sum) - corrected;
            sum = next;
        }

        var normalizedMean = Math.Clamp(sum / sortedValues.Count, -1, 1);
        return normalizedMean * scale;
    }

    private static double? Median(List<double> sortedValues)
    {
        var middle = sortedValues.Count / 2;
        if (sortedValues.Count % 2 != 0)
        {
            return sortedValues[middle];
        }

        var lower = sortedValues[middle - 1];
        var upper = sortedValues[middle];
        if (double.IsNegativeInfinity(lower))
        {
            return double.IsPositiveInfinity(upper) ? null : double.NegativeInfinity;
        }

        if (double.IsPositiveInfinity(upper))
        {
            return double.PositiveInfinity;
        }

        // 同号用差值求中点，异号分别减半，避免相加或相减的中间结果溢出。
        return Math.Sign(lower) == Math.Sign(upper)
            ? lower + ((upper - lower) / 2)
            : (lower / 2) + (upper / 2);
    }

    private static double StandardDeviation(
        List<double> sortedValues,
        double minimum,
        double maximum,
        double mean)
    {
        var scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
        if (scale == 0)
        {
            return 0;
        }

        var normalizedMean = mean / scale;
        var squaredDeviationSum = 0.0;
        var compensation = 0.0;
        foreach (var value in sortedValues)
        {
            var deviation = (value / scale) - normalizedMean;
            var squaredDeviation = deviation * deviation;
            var corrected = squaredDeviation - compensation;
            var next = squaredDeviationSum + corrected;
            compensation = (next - squaredDeviationSum) - corrected;
            squaredDeviationSum = next;
        }

        var normalizedDeviation = Math.Sqrt(squaredDeviationSum / (sortedValues.Count - 1));
        return normalizedDeviation * scale;
    }

    private static TimeSpan? FromTicks(double? ticks)
    {
        return ticks is double value
            ? TimeSpan.FromTicks(checked((long)Math.Round(value, MidpointRounding.AwayFromZero)))
            : null;
    }
}
