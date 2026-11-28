using System.Text;
using Anastasya.Metaheuristics.Experiments.Output;
using Anastasya.Metaheuristics.Experiments.Results;

namespace Anastasya.Metaheuristics.Tests.Experiments;

public sealed class ExperimentStatisticsTests
{
    [Xunit.Theory]
    [Xunit.InlineData(3.0)]
    [Xunit.InlineData(double.PositiveInfinity)]
    [Xunit.InlineData(double.NegativeInfinity)]
    public void SingleSampleRetainsDefinedStatistics(double sample)
    {
        var statistics = ExperimentStatisticsCalculator.CreateNumeric([sample], MetricSelection.All);

        Xunit.Assert.Equal(sample, statistics.Minimum);
        Xunit.Assert.Equal(sample, statistics.Maximum);
        Xunit.Assert.Equal(sample, statistics.Mean);
        Xunit.Assert.Equal(sample, statistics.Median);
        Xunit.Assert.Null(statistics.StandardDeviation);
    }

    [Xunit.Fact]
    public void EmptySampleHasNoDefinedStatistics()
    {
        var statistics = ExperimentStatisticsCalculator.CreateNumeric([], MetricSelection.All);

        Xunit.Assert.Null(statistics.Minimum);
        Xunit.Assert.Null(statistics.Maximum);
        Xunit.Assert.Null(statistics.Mean);
        Xunit.Assert.Null(statistics.Median);
        Xunit.Assert.Null(statistics.StandardDeviation);
    }

    [Xunit.Fact]
    public void SelectedSampleDeviationUsesSampleDenominatorWithoutReportingMean()
    {
        var statistics = ExperimentStatisticsCalculator.CreateNumeric(
            [4, 2],
            MetricSelection.StandardDeviation);

        Xunit.Assert.Equal(Math.Sqrt(2), statistics.StandardDeviation!.Value, 12);
        Xunit.Assert.Null(statistics.Mean);
        Xunit.Assert.Null(statistics.Median);
        Xunit.Assert.Null(statistics.Minimum);
        Xunit.Assert.Null(statistics.Maximum);
    }

    [Xunit.Fact]
    public void ExtremeFiniteValuesAvoidOverflowInIntermediateSums()
    {
        var same = ExperimentStatisticsCalculator.CreateNumeric(
            [double.MaxValue, double.MaxValue],
            MetricSelection.All);
        var spread = ExperimentStatisticsCalculator.CreateNumeric(
            [double.MaxValue, 0, -double.MaxValue],
            MetricSelection.All);

        Xunit.Assert.Equal(double.MaxValue, same.Mean);
        Xunit.Assert.Equal(double.MaxValue, same.Median);
        Xunit.Assert.Equal(0, same.StandardDeviation);
        Xunit.Assert.Equal(0, spread.Mean);
        Xunit.Assert.Equal(0, spread.Median);
        Xunit.Assert.Equal(double.MaxValue, spread.StandardDeviation);
    }

    [Xunit.Fact]
    public void InfinityInMultipleSamplesLeavesDeviationUndefined()
    {
        var singleSign = ExperimentStatisticsCalculator.CreateNumeric(
            [double.PositiveInfinity, 1],
            MetricSelection.All);
        var oppositeSigns = ExperimentStatisticsCalculator.CreateNumeric(
            [double.PositiveInfinity, double.NegativeInfinity],
            MetricSelection.All);

        Xunit.Assert.Equal(double.PositiveInfinity, singleSign.Mean);
        Xunit.Assert.Equal(double.PositiveInfinity, singleSign.Median);
        Xunit.Assert.Null(singleSign.StandardDeviation);
        Xunit.Assert.Equal(double.NegativeInfinity, oppositeSigns.Minimum);
        Xunit.Assert.Equal(double.PositiveInfinity, oppositeSigns.Maximum);
        Xunit.Assert.Null(oppositeSigns.Mean);
        Xunit.Assert.Null(oppositeSigns.Median);
        Xunit.Assert.Null(oppositeSigns.StandardDeviation);
    }

    [Xunit.Fact]
    public void DurationDeviationDistinguishesMissingZeroAndDefinedValues()
    {
        var single = ExperimentStatisticsCalculator.CreateDuration([10000], MetricSelection.All);
        var same = ExperimentStatisticsCalculator.CreateDuration([10000, 10000], MetricSelection.All);
        var varied = ExperimentStatisticsCalculator.CreateDuration([10000, 30000], MetricSelection.All);
        var midpoint = ExperimentStatisticsCalculator.CreateDuration([10000, 10001], MetricSelection.All);

        Xunit.Assert.Null(single.StandardDeviation);
        Xunit.Assert.Equal(TimeSpan.Zero, same.StandardDeviation);
        Xunit.Assert.Equal(TimeSpan.FromTicks(14142), varied.StandardDeviation);
        Xunit.Assert.Equal(TimeSpan.FromTicks(20000), varied.Median);
        Xunit.Assert.Equal(TimeSpan.FromTicks(10001), midpoint.Median);

        Xunit.Assert.Equal(",", FormatMilliseconds(single.StandardDeviation));
        Xunit.Assert.Equal(",0.000", FormatMilliseconds(same.StandardDeviation));
        Xunit.Assert.Equal(",1.414", FormatMilliseconds(varied.StandardDeviation));

        static string FormatMilliseconds(TimeSpan? duration)
        {
            var row = new StringBuilder();
            CsvFormat.AppendMilliseconds(row, duration);
            return row.ToString();
        }
    }
}
