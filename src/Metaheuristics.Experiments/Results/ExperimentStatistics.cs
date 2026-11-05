namespace Anastasya.Metaheuristics.Experiments.Results;

// 单样本标准差和含 Infinity 的标准差未定义；相反 Infinity 也可能使均值或中位数未定义。
internal sealed record NumericStatistics(
    int SampleCount,
    double? Mean,
    double? Median,
    double Minimum,
    double Maximum,
    double? StandardDeviation);

// 以完整 tick 样本计算，单样本标准差保持 null，CSV 格式化不改变内部精度。
internal sealed record DurationStatistics(
    int SampleCount,
    TimeSpan Mean,
    TimeSpan Median,
    TimeSpan Minimum,
    TimeSpan Maximum,
    TimeSpan? StandardDeviation);

internal sealed record ExperimentRunCounts(int Succeeded, int Failed, int Canceled, int NotStarted)
{
    public int Total => checked(Succeeded + Failed + Canceled + NotStarted);
}

internal sealed record ExperimentStatistics(
    ExperimentRunCounts Counts,
    int FeasibleCount,
    NumericStatistics? BestObjective,
    NumericStatistics? Iterations,
    NumericStatistics? Evaluations,
    DurationStatistics? Duration)
{
    public int InfeasibleCount => Counts.Succeeded - FeasibleCount;

    public double? FeasibleRate => Counts.Succeeded == 0 ? null : (double)FeasibleCount / Counts.Succeeded;
}

internal readonly record struct RunMetrics(int Iterations, long Evaluations, long DurationTicks);

internal static class ExperimentStatisticsCalculator
{
    internal static ExperimentStatistics Create(
        ExperimentRunCounts counts,
        int feasibleCount,
        IReadOnlyList<RunMetrics> samples,
        IReadOnlyList<double> objectives)
    {
        return new ExperimentStatistics(
            counts,
            feasibleCount,
            objectives.Count == 0 ? null : CreateNumeric(objectives),
            samples.Count == 0 ? null : CreateNumeric(samples.Select(static sample => (double)sample.Iterations)),
            samples.Count == 0 ? null : CreateNumeric(samples.Select(static sample => (double)sample.Evaluations)),
            samples.Count == 0 ? null : CreateDuration(samples.Select(static sample => sample.DurationTicks)));
    }

    // The Case accumulator calls these entries only for nonempty scalar sample sets.
    internal static NumericStatistics CreateNumeric(IEnumerable<double> source)
    {
        var values = source.ToArray();
        Array.Sort(values);
        var minimum = values[0];
        var maximum = values[^1];
        var mean = Mean(values, minimum, maximum);
        var median = Median(values);
        var standardDeviation = StandardDeviation(values, minimum, maximum, mean);
        return new NumericStatistics(values.Length, mean, median, minimum, maximum, standardDeviation);
    }

    internal static DurationStatistics CreateDuration(IEnumerable<long> source)
    {
        var statistics = CreateNumeric(source.Select(static ticks => (double)ticks));
        return new DurationStatistics(
            statistics.SampleCount,
            FromTicks(RequireDefined(statistics.Mean)),
            FromTicks(RequireDefined(statistics.Median)),
            FromTicks(statistics.Minimum),
            FromTicks(statistics.Maximum),
            statistics.StandardDeviation is { } standardDeviation ? FromTicks(standardDeviation) : null);
    }

    private static double? Mean(double[] sortedValues, double minimum, double maximum)
    {
        if (double.IsNegativeInfinity(minimum))
        {
            return double.IsPositiveInfinity(maximum) ? null : double.NegativeInfinity;
        }

        if (double.IsPositiveInfinity(maximum))
        {
            return double.PositiveInfinity;
        }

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

        var normalizedMean = Math.Clamp(sum / sortedValues.Length, -1, 1);
        return normalizedMean * scale;
    }

    private static double? Median(double[] sortedValues)
    {
        var middle = sortedValues.Length / 2;
        if (sortedValues.Length % 2 != 0)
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

        return Math.Sign(lower) == Math.Sign(upper)
            ? lower + ((upper - lower) / 2)
            : (lower / 2) + (upper / 2);
    }

    private static double? StandardDeviation(
        double[] sortedValues,
        double minimum,
        double maximum,
        double? mean)
    {
        if (sortedValues.Length == 1)
        {
            return null;
        }

        if (double.IsInfinity(minimum) || double.IsInfinity(maximum))
        {
            return null;
        }

        var scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
        if (scale == 0)
        {
            return 0;
        }

        var normalizedMean = mean!.Value / scale;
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

        var normalizedDeviation = Math.Sqrt(squaredDeviationSum / (sortedValues.Length - 1));
        return normalizedDeviation * scale;
    }

    private static double RequireDefined(double? value)
    {
        return value ?? throw new InvalidOperationException("Finite duration samples must produce defined statistics.");
    }

    private static TimeSpan FromTicks(double ticks)
    {
        return TimeSpan.FromTicks(checked((long)Math.Round(ticks, MidpointRounding.AwayFromZero)));
    }
}
