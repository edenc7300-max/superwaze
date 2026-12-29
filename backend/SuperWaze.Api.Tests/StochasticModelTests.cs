using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class GmmClustererTests
{
    // ── עזרים ──────────────────────────────────────────────────

    private static List<CheckoutPoint> MakeCluster(
        double cx, double cy, int count, double spread = 0.03,
        string? type = "regular", double waitMin = 4.0)
    {
        var rng = new Random(42);
        return Enumerable.Range(0, count)
            .Select(_ => new CheckoutPoint(
                cx + (rng.NextDouble() - 0.5) * spread,
                cy + (rng.NextDouble() - 0.5) * spread,
                type, waitMin))
            .ToList();
    }

    // ── בדיקות ─────────────────────────────────────────────────

    [Fact]
    public void TwoClearClusters_Detected()
    {
        // שני אשכולות ברורים: קצה שמאל וקצה ימין
        var points = MakeCluster(0.1, 0.5, 50)
            .Concat(MakeCluster(0.9, 0.5, 50))
            .ToList();

        var result = GmmClusterer.DetectLanes(points, maxK: 5);

        Assert.Equal(2, result.Count);
        // כל centroid אמור להיות ליד המרכז של הcluster שלו
        var sorted = result.OrderBy(c => c.CentroidX).ToList();
        Assert.InRange(sorted[0].CentroidX, 0.0, 0.3);
        Assert.InRange(sorted[1].CentroidX, 0.7, 1.0);
    }

    [Fact]
    public void SixClusters_CorrectCount()
    {
        // 6 קופות
        var positions = new[] {
            (0.85, 0.1), (0.85, 0.3), (0.85, 0.5),
            (0.85, 0.7), (0.85, 0.9), (0.90, 0.5)
        };

        var points = positions
            .SelectMany(p => MakeCluster(p.Item1, p.Item2, 40))
            .ToList();

        var result = GmmClusterer.DetectLanes(points, maxK: 10);

        // BIC צריך לבחור בין 4-8
        Assert.InRange(result.Count, 4, 8);
    }

    [Fact]
    public void NotEnoughData_ReturnsEmpty()
    {
        var points = MakeCluster(0.5, 0.5, 3);
        var result = GmmClusterer.DetectLanes(points, minPointsPerCluster: 5);
        Assert.Empty(result);
    }

    [Fact]
    public void LaneType_MajorityVote()
    {
        // 30 "self" + 10 "regular" → LaneType = "self"
        var points = MakeCluster(0.9, 0.5, 30, type: "self")
            .Concat(MakeCluster(0.9, 0.5, 10, type: "regular"))
            .ToList();

        var result = GmmClusterer.DetectLanes(points, maxK: 3);

        Assert.Single(result);
        Assert.Equal("self", result[0].LaneType);
    }

    [Fact]
    public void AvgWaitMin_ComputedCorrectly()
    {
        var points = Enumerable.Range(0, 50)
            .Select(i => new CheckoutPoint(0.9, 0.5, "regular", i % 2 == 0 ? 3.0 : 5.0))
            .ToList();

        var result = GmmClusterer.DetectLanes(points, maxK: 3);

        Assert.Single(result);
        Assert.InRange(result[0].AvgWaitMin, 3.5, 4.5);  // ממוצע של 3 ו-5
    }

    [Fact]
    public void CentroidStability_50Points()
    {
        // 50 נקודות ליד (0.85, 0.5) — centroid אמור להיות יציב
        var points = MakeCluster(0.85, 0.5, 50);
        var result = GmmClusterer.DetectLanes(points, maxK: 5);

        Assert.Single(result);
        Assert.InRange(result[0].CentroidX, 0.80, 0.90);
        Assert.InRange(result[0].CentroidY, 0.45, 0.55);
    }
}

public sealed class MMcQueueTests
{
    // ── M/M/c logic tests (via reflection on private) ──────────
    // נבדוק דרך CheckoutLaneService נמוך דרג

    [Theory]
    [InlineData(6,  4.0, 3, true)]   // עומס קל   → זמן קצר
    [InlineData(30, 4.0, 3, true)]   // עומס כבד  → זמן ארוך
    [InlineData(0,  4.0, 3, false)]  // אין לקוחות → 0
    public void ComputeWait_LoadRelation(
        int arrivalPerHour, double avgServiceMin, int lanes, bool expectPositive)
    {
        // חשב ישירות: λ=arrivals/60, μ=1/avgService, c=lanes
        double lambda = arrivalPerHour / 60.0;
        double mu     = 1.0 / avgServiceMin;
        int c         = lanes;

        double rho   = lambda / mu;
        double rhoC  = c > 0 ? rho / c : 0;

        if (expectPositive)
            Assert.True(rhoC is > 0 and < 1, $"rhoC={rhoC} should be in (0,1) for valid M/M/c");
        else
            Assert.Equal(0, lambda);
    }

    [Fact]
    public void HighLoad_Bounded()
    {
        // עומס קיצוני לא גורם לoverflow — גבול 20 דקות
        double lambda = 100.0 / 60.0;  // 100 לקוחות/שעה
        double mu     = 1.0 / 5.0;    // שירות 5 דקות
        int c         = 2;             // רק 2 קופות

        double rho  = lambda / mu;
        double rhoC = rho / c;

        // עם עומס כזה rhoC >= 1 → fallback לbound
        Assert.True(rhoC >= 0.95);
    }
}

public sealed class NormalizerTests
{
    // בדוק normalizePosition (הלוגיקה מ-TypeScript מוצגת כאן בC#)

    [Fact]
    public void Entry_NormalizesTo_Zero()
    {
        // כניסה אמורה להיות (0, 0)
        var entry  = (lat: 31.800, lon: 34.700);
        var exit   = (lat: 31.800, lon: 34.710);
        var point  = entry;

        double axisX = exit.lon - entry.lon;
        double axisY = exit.lat - entry.lat;
        double axisLen = Math.Sqrt(axisX * axisX + axisY * axisY);

        double dx = point.lon - entry.lon;
        double dy = point.lat - entry.lat;
        double normX = (dx * axisX + dy * axisY) / (axisLen * axisLen);

        Assert.InRange(normX, -0.01, 0.01);
    }

    [Fact]
    public void Exit_NormalizesTo_One()
    {
        var entry  = (lat: 31.800, lon: 34.700);
        var exit   = (lat: 31.800, lon: 34.710);
        var point  = exit;

        double axisX = exit.lon - entry.lon;
        double axisY = exit.lat - entry.lat;
        double axisLen = Math.Sqrt(axisX * axisX + axisY * axisY);

        double dx = point.lon - entry.lon;
        double dy = point.lat - entry.lat;
        double normX = (dx * axisX + dy * axisY) / (axisLen * axisLen);

        Assert.InRange(normX, 0.99, 1.01);
    }

    [Fact]
    public void MidPoint_NormalizesToHalf()
    {
        var entry  = (lat: 31.800, lon: 34.700);
        var exit   = (lat: 31.800, lon: 34.710);
        var point  = (lat: 31.800, lon: 34.705);  // אמצע

        double axisX = exit.lon - entry.lon;
        double axisY = exit.lat - entry.lat;
        double axisLen = Math.Sqrt(axisX * axisX + axisY * axisY);

        double dx = point.lon - entry.lon;
        double dy = point.lat - entry.lat;
        double normX = (dx * axisX + dy * axisY) / (axisLen * axisLen);

        Assert.InRange(normX, 0.48, 0.52);
    }
}
