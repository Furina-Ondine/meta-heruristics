using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>直接以确定的标量样本验证 Case 统计及未定义值，不依赖墙钟计时。</summary>
public sealed class ExperimentStatisticsTests
{
    [Xunit.Fact]
    public void EmptySamplesKeepCountsAndAllMetricStatisticsMissing()
    {
        var counts = new ExperimentRunCounts(0, 2, 1, 3);
        var statistics = ExperimentStatisticsCalculator.Create(counts, 0, [], []);

        Xunit.Assert.Same(counts, statistics.Counts);
        Xunit.Assert.Equal(6, statistics.Counts.Total);
        Xunit.Assert.Equal(0, statistics.FeasibleCount);
        Xunit.Assert.Equal(0, statistics.InfeasibleCount);
        Xunit.Assert.Null(statistics.FeasibleRate);
        Xunit.Assert.Null(statistics.BestObjective);
        Xunit.Assert.Null(statistics.Iterations);
        Xunit.Assert.Null(statistics.Evaluations);
        Xunit.Assert.Null(statistics.Duration);
    }

    [Xunit.Fact]
    public void SingleSamplePreservesEveryMetricExceptStandardDeviation()
    {
        var statistics = ExperimentStatisticsCalculator.Create(new ExperimentRunCounts(1, 0, 0, 0), 1,
            [new RunMetrics(7, 11, 12345)], [17]);

        AssertSingleNumeric(statistics.BestObjective!, 17);
        AssertSingleNumeric(statistics.Iterations!, 7);
        AssertSingleNumeric(statistics.Evaluations!, 11);
        var duration = statistics.Duration!;
        Xunit.Assert.Equal(1, duration.SampleCount);
        Xunit.Assert.Equal(TimeSpan.FromTicks(12345), duration.Mean);
        Xunit.Assert.Equal(duration.Mean, duration.Median);
        Xunit.Assert.Equal(duration.Mean, duration.Minimum);
        Xunit.Assert.Equal(duration.Mean, duration.Maximum);
        Xunit.Assert.Null(duration.StandardDeviation);
    }

    [Xunit.Fact]
    public void MultipleSamplesUseTheSampleDenominatorForEveryMetric()
    {
        var statistics = ExperimentStatisticsCalculator.Create(new ExperimentRunCounts(3, 0, 0, 0), 3,
            [new RunMetrics(1, 2, 10000), new RunMetrics(2, 3, 20000), new RunMetrics(3, 4, 30000)], [1, 2, 3]);

        AssertNumeric(statistics.BestObjective!, 3, 2, 2, 1, 3, 1);
        AssertNumeric(statistics.Iterations!, 3, 2, 2, 1, 3, 1);
        AssertNumeric(statistics.Evaluations!, 3, 3, 3, 2, 4, 1);
        Xunit.Assert.Equal(3, statistics.Duration!.SampleCount);
        Xunit.Assert.Equal(TimeSpan.FromTicks(20000), statistics.Duration.Mean);
        Xunit.Assert.Equal(TimeSpan.FromTicks(20000), statistics.Duration.Median);
        Xunit.Assert.Equal(TimeSpan.FromTicks(10000), statistics.Duration.Minimum);
        Xunit.Assert.Equal(TimeSpan.FromTicks(30000), statistics.Duration.Maximum);
        Xunit.Assert.Equal(TimeSpan.FromTicks(10000), statistics.Duration.StandardDeviation);
    }

    [Xunit.Fact]
    public void EachMetricUsesItsOwnActualSampleCount()
    {
        var statistics = ExperimentStatisticsCalculator.Create(new ExperimentRunCounts(2, 1, 0, 0), 1,
            [new RunMetrics(1, 2, 10000), new RunMetrics(3, 4, 30000)], [7]);

        Xunit.Assert.Equal(1, statistics.InfeasibleCount);
        Xunit.Assert.Equal(0.5, statistics.FeasibleRate);
        AssertSingleNumeric(statistics.BestObjective!, 7);
        Xunit.Assert.Equal(2, statistics.Iterations!.SampleCount);
        Xunit.Assert.Equal(Math.Sqrt(2), statistics.Iterations.StandardDeviation!.Value, precision: 12);
        Xunit.Assert.Equal(2, statistics.Evaluations!.SampleCount);
        Xunit.Assert.Equal(Math.Sqrt(2), statistics.Evaluations.StandardDeviation!.Value, precision: 12);
        Xunit.Assert.Equal(2, statistics.Duration!.SampleCount);
        Xunit.Assert.Equal(TimeSpan.FromTicks(14142), statistics.Duration.StandardDeviation);
    }

    [Xunit.Fact]
    public void SuccessfulInfeasibleSamplesKeepCostsAndZeroFeasibleRate()
    {
        var statistics = ExperimentStatisticsCalculator.Create(new ExperimentRunCounts(2, 0, 0, 0), 0,
            [new RunMetrics(1, 2, 10000), new RunMetrics(1, 2, 10000)], []);

        Xunit.Assert.Equal(2, statistics.InfeasibleCount);
        Xunit.Assert.Equal(0, statistics.FeasibleRate);
        Xunit.Assert.Null(statistics.BestObjective);
        Xunit.Assert.Equal(0, statistics.Iterations!.StandardDeviation);
        Xunit.Assert.Equal(0, statistics.Evaluations!.StandardDeviation);
        Xunit.Assert.Equal(TimeSpan.Zero, statistics.Duration!.StandardDeviation);
        Xunit.Assert.Equal("0.000", CsvFormat.Milliseconds(statistics.Duration.StandardDeviation));
    }

    [Xunit.Fact]
    public void DeterministicTicksKeepPrecisionUntilTheFinalConversion()
    {
        var duration = ExperimentStatisticsCalculator.CreateDuration([10000L, 30000L]);

        Xunit.Assert.Equal(TimeSpan.FromTicks(20000), duration.Mean);
        Xunit.Assert.Equal(TimeSpan.FromTicks(20000), duration.Median);
        Xunit.Assert.Equal(TimeSpan.FromTicks(14142), duration.StandardDeviation);
        Xunit.Assert.Equal("1.414", CsvFormat.Milliseconds(duration.StandardDeviation));
        var rounded = ExperimentStatisticsCalculator.CreateDuration([0L, 1L]);
        Xunit.Assert.Equal(TimeSpan.FromTicks(1), rounded.Mean);
        Xunit.Assert.Equal(TimeSpan.FromTicks(1), rounded.Median);
        Xunit.Assert.Equal(TimeSpan.FromTicks(1), rounded.StandardDeviation);
        Xunit.Assert.Null(ExperimentStatisticsCalculator.CreateDuration([12345L]).StandardDeviation);
    }

    [Xunit.Theory]
    [Xunit.InlineData(1.0)]
    [Xunit.InlineData(double.PositiveInfinity)]
    [Xunit.InlineData(double.NegativeInfinity)]
    public void SingleNumericSampleKeepsUndefinedStandardDeviation(double value)
        => AssertSingleNumeric(ExperimentStatisticsCalculator.CreateNumeric([value]), value);

    [Xunit.Fact]
    public void OppositeInfinitiesKeepUndefinedMeanMedianAndStandardDeviation()
    {
        var statistics = ExperimentStatisticsCalculator.CreateNumeric([double.NegativeInfinity, double.PositiveInfinity]);
        Xunit.Assert.Null(statistics.Mean);
        Xunit.Assert.Null(statistics.Median);
        Xunit.Assert.Equal(double.NegativeInfinity, statistics.Minimum);
        Xunit.Assert.Equal(double.PositiveInfinity, statistics.Maximum);
        Xunit.Assert.Null(statistics.StandardDeviation);
    }

    [Xunit.Theory]
    [Xunit.InlineData(1.0, double.PositiveInfinity, double.PositiveInfinity)]
    [Xunit.InlineData(double.NegativeInfinity, 1.0, double.NegativeInfinity)]
    public void OneSidedInfinityRemainsInMeanAndMedian(double first, double second, double expected)
    {
        var statistics = ExperimentStatisticsCalculator.CreateNumeric([first, second]);
        Xunit.Assert.Equal(expected, statistics.Mean);
        Xunit.Assert.Equal(expected, statistics.Median);
        Xunit.Assert.Null(statistics.StandardDeviation);
    }

    [Xunit.Fact]
    public void FiniteExtremesAvoidIntermediateOverflow()
    {
        var same = ExperimentStatisticsCalculator.CreateNumeric([double.MaxValue, double.MaxValue]);
        AssertNumeric(same, 2, double.MaxValue, double.MaxValue, double.MaxValue, double.MaxValue, 0);
        var opposite = ExperimentStatisticsCalculator.CreateNumeric([-double.MaxValue, double.MaxValue]);
        AssertNumeric(opposite, 2, 0, 0, -double.MaxValue, double.MaxValue, double.PositiveInfinity);
        AssertNumeric(ExperimentStatisticsCalculator.CreateNumeric([0, 0]), 2, 0, 0, 0, 0, 0);
    }

    private static void AssertSingleNumeric(NumericStatistics statistics, double value)
    {
        AssertNumeric(statistics, 1, value, value, value, value, null);
    }

    private static void AssertNumeric(NumericStatistics statistics, int count, double mean, double median,
        double minimum, double maximum, double? deviation)
    {
        Xunit.Assert.Equal(count, statistics.SampleCount);
        Xunit.Assert.Equal(mean, statistics.Mean);
        Xunit.Assert.Equal(median, statistics.Median);
        Xunit.Assert.Equal(minimum, statistics.Minimum);
        Xunit.Assert.Equal(maximum, statistics.Maximum);
        Xunit.Assert.Equal(deviation, statistics.StandardDeviation);
    }
}
