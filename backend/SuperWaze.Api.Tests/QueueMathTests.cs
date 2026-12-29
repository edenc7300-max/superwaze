using SuperWaze.Api.Domain;
using SuperWaze.Api.Services.QueueModel;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class QueueMathTests
{
    [Theory]
    [InlineData(WaitLevel.None, 0.0)]
    [InlineData(WaitLevel.Short, 2.0)]
    [InlineData(WaitLevel.Medium, 7.0)]
    [InlineData(WaitLevel.Long, 15.0)]
    public void WaitLevelToMinutes_MapsCorrectly(WaitLevel level, double expected)
        => Assert.Equal(expected, QueueMath.WaitLevelToMinutes(level));

    [Fact]
    public void WeightedMean_EqualWeights_ReturnsSimpleMean()
    {
        var values = new double[] { 2, 4, 6 };
        var weights = new double[] { 1, 1, 1 };
        Assert.Equal(4.0, QueueMath.WeightedMean(values, weights), 6);
    }

    [Fact]
    public void Percentiles_SmallSorted_ReturnsCorrect()
    {
        var values = new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        var weights = values.Select(_ => 1.0).ToArray();
        var (p50, p80) = QueueMath.Percentiles(values, weights);
        Assert.True(p50 >= 5 && p50 <= 6);
        Assert.True(p80 >= 8 && p80 <= 9);
    }

    [Fact]
    public void ConfidenceLabel_ReturnsCorrectBuckets()
    {
        var opt = new QueueModelOptions { ConfidenceMediumReports = 3, ConfidenceHighReports = 10 };
        Assert.Equal("low", QueueMath.ConfidenceLabel(1, opt));
        Assert.Equal("medium", QueueMath.ConfidenceLabel(5, opt));
        Assert.Equal("high", QueueMath.ConfidenceLabel(10, opt));
    }
}
