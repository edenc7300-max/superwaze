using Microsoft.Extensions.Options;
using SuperWaze.Api.Services.QueueModel;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class QueueOutlierFilterTests
{
    [Fact]
    public void SingleExtremeUpperOutlier_GetsLowWeight()
    {
        var opt = Options.Create(new QueueModelOptions { MinReportsForOutlier = 5, OutlierKUpper = 3.0, OutlierKLower = 6.0 });
        var f = new WeightedDoubleMadOutlierFilter(opt);
        var data = new double[] { 5, 6, 5, 6, 5, 120 };
        var res = f.Score(data);
        Assert.Equal(6, res.Weights.Count);
        Assert.True(res.Weights[^1] < 0.2);
        Assert.True(res.Weights.Take(5).All(w => w > 0.8));
    }

    [Fact]
    public void FewerThanMinReports_NoDownWeighting()
    {
        var opt = Options.Create(new QueueModelOptions { MinReportsForOutlier = 10 });
        var f = new WeightedDoubleMadOutlierFilter(opt);
        var data = new double[] { 5, 6, 120 };
        var res = f.Score(data);
        Assert.True(res.Weights.All(w => w == 1.0));
    }
}
