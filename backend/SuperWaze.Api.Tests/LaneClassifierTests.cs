using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class LaneClassifierTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"lane_{Guid.NewGuid()}")
            .Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }

    private static CheckoutLane MakeLane(
        int storeId, string type, double cx, double cy,
        double stdX = 0.05, double stdY = 0.05, int samples = 50)
        => new()
        {
            StoreId = storeId, LaneType = type,
            CentroidX = cx, CentroidY = cy,
            StdX = stdX, StdY = stdY,
            SampleCount = samples, IsActive = true,
            LastUpdated = DateTimeOffset.UtcNow,
        };

    // ── בדיקות ─────────────────────────────────────────────────

    [Fact]
    public async Task PointAtCentroid_HighConfidence()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.Add(MakeLane(1, "self", 0.9, 0.5));
        await db.SaveChangesAsync();

        var result = await new LaneClassifier(db)
            .TryClassifyAsync(1, 0.9, 0.5);

        Assert.NotNull(result);
        Assert.Equal("self", result!.LaneType);
        Assert.True(result.Confidence > 0.9);
        Assert.True(result.SigmaDistance < 0.1);
    }

    [Fact]
    public async Task PointHalfStd_StillClassified()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.Add(MakeLane(1, "regular", 0.85, 0.5, stdX: 0.06, stdY: 0.06));
        await db.SaveChangesAsync();

        // בדיוק חצי סטיית תקן = על גבול ה-threshold
        var result = await new LaneClassifier(db)
            .TryClassifyAsync(1, 0.85 + 0.06 * 0.49, 0.5);

        Assert.NotNull(result);
        Assert.Equal("regular", result!.LaneType);
    }

    [Fact]
    public async Task PointBeyondHalfStd_NotClassified()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.Add(MakeLane(1, "regular", 0.85, 0.5, stdX: 0.06, stdY: 0.06));
        await db.SaveChangesAsync();

        // מעבר לחצי סטיית תקן
        var result = await new LaneClassifier(db)
            .TryClassifyAsync(1, 0.85 + 0.06 * 0.8, 0.5);

        Assert.Null(result);
    }

    [Fact]
    public async Task NotEnoughSamples_NotClassified()
    {
        await using var db = CreateDb();
        // רק 10 נקודות — מתחת ל-MIN_CLUSTER_SAMPLES (30)
        db.CheckoutLanes.Add(MakeLane(1, "self", 0.9, 0.5, samples: 10));
        await db.SaveChangesAsync();

        var result = await new LaneClassifier(db)
            .TryClassifyAsync(1, 0.9, 0.5);

        Assert.Null(result);
    }

    [Fact]
    public async Task TwoClusters_NearestWins()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.AddRange(
            MakeLane(1, "self",    0.9, 0.2),  // קופות עצמאיות בצד אחד
            MakeLane(1, "regular", 0.9, 0.8)   // קופות רגילות בצד שני
        );
        await db.SaveChangesAsync();

        var result = await new LaneClassifier(db)
            .TryClassifyAsync(1, 0.9, 0.22);  // קרוב ל-self

        Assert.NotNull(result);
        Assert.Equal("self", result!.LaneType);
    }

    [Fact]
    public async Task NoLanesForStore_ReturnsNull()
    {
        await using var db = CreateDb();
        // אין lanes בכלל
        var result = await new LaneClassifier(db)
            .TryClassifyAsync(99, 0.9, 0.5);
        Assert.Null(result);
    }

    [Fact]
    public async Task BackfillUnclassified_ClassifiesEligible()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.Add(MakeLane(1, "self", 0.9, 0.5));

        // אירוע ללא תיוג, קרוב לcluster
        db.CheckoutEvents.Add(new CheckoutEvent
        {
            VisitId = 1, StoreId = 1,
            NormX = 0.9, NormY = 0.5,
            StandingSeconds = 120,
            CheckoutType = null,
            ConfirmedByUser = false,
            DayOfWeek = 1, HourOfDay = 11,
            ReportedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        int classified = await new LaneClassifier(db)
            .BackfillUnclassifiedAsync(1);

        Assert.Equal(1, classified);
        var ev = await db.CheckoutEvents.FirstAsync();
        Assert.Equal("self", ev.CheckoutType);
    }

    [Fact]
    public async Task BackfillUnclassified_SkipsManuallyConfirmed()
    {
        await using var db = CreateDb();
        db.CheckoutLanes.Add(MakeLane(1, "self", 0.9, 0.5));

        // אירוע עם תיוג ידני — אסור לדרוס
        db.CheckoutEvents.Add(new CheckoutEvent
        {
            VisitId = 1, StoreId = 1,
            NormX = 0.9, NormY = 0.5,
            StandingSeconds = 120,
            CheckoutType = "regular",
            ConfirmedByUser = true,  // ידני!
            DayOfWeek = 1, HourOfDay = 11,
            ReportedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        int classified = await new LaneClassifier(db)
            .BackfillUnclassifiedAsync(1);

        Assert.Equal(0, classified);
        var ev = await db.CheckoutEvents.FirstAsync();
        Assert.Equal("regular", ev.CheckoutType);  // לא שונה
    }
}
