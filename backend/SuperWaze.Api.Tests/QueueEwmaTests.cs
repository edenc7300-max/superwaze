using SuperWaze.Api.Services.QueueModel;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class QueueEwmaTests
{
    [Fact]
    public void Ewma_Alpha025_ComputesExpected()
    {
        double v = QueueMath.Ewma(10, 20, 0.25);
        Assert.Equal(12.5, v, 3);
    }

    [Fact]
    public void Ewma_Alpha1_EqualsLatest()
    {
        double v = QueueMath.Ewma(10, 20, 1.0);
        Assert.Equal(20.0, v, 6);
    }
}
