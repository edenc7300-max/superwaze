using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;
using SuperWaze.Api.Services.QueueModel;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class QueueServiceBulkTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"qbulk_{Guid.NewGuid()}")
            .Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }

    private static QueueService CreateService(AppDbContext db)
    {
        var opt = Options.Create(new QueueModelOptions());
        var outliers = new WeightedDoubleMadOutlierFilter(opt);
        var predictor = new QueuePredictor(db, outliers, opt);
        var updater = new QueueStateUpdater(db, outliers, opt);
        var cache = new MemoryCache(Options.Create(new MemoryCacheOptions()));
        return new QueueService(db, cache, updater, predictor, opt);
    }

    [Fact]
    public async Task BulkWithNoData_ReturnsDefaultForAllStores()
    {
        await using var db = CreateDb();
        var svc = CreateService(db);

        var storeIds = new[] { 1, 2, 3 };
        var arrival = DateTimeOffset.UtcNow.AddHours(2);
        var result = await svc.GetBulkQueueMinutesAsync(storeIds, arrival, CancellationToken.None);

        Assert.Equal(3, result.Count);
        Assert.All(result.Values, v => Assert.Equal(4.0, v));
    }

    [Fact]
    public async Task BulkWithHourlyData_ReturnsCorrectValues()
    {
        await using var db = CreateDb();
        var arrival = DateTimeOffset.UtcNow.AddHours(3);
        int dow  = (int)arrival.DayOfWeek;
        int hour = arrival.Hour;

        // Updated to use merged StoreQueueStat (replaces StoreHourlyStat)
        db.StoreQueueStats.AddRange(
            new StoreQueueStat { StoreId=10, DayOfWeek=dow, HourOfDay=hour, AvgWaitMinutes=5.0,  ReportCount=50, MeanMinutes=5.0,  MedianMinutes=5.0,  MadLower=0, MadUpper=10, RecentReportCount=0, LastUpdatedUtc=DateTimeOffset.UtcNow },
            new StoreQueueStat { StoreId=11, DayOfWeek=dow, HourOfDay=hour, AvgWaitMinutes=12.0, ReportCount=50, MeanMinutes=12.0, MedianMinutes=12.0, MadLower=0, MadUpper=24, RecentReportCount=0, LastUpdatedUtc=DateTimeOffset.UtcNow }
        );
        await db.SaveChangesAsync();

        var svc = CreateService(db);
        var result = await svc.GetBulkQueueMinutesAsync(new[] { 10, 11, 12 }, arrival, CancellationToken.None);

        Assert.Equal(3, result.Count);
        Assert.Equal(5.0,  result[10]);
        Assert.Equal(12.0, result[11]);
        Assert.Equal(4.0,  result[12]); // no data → default
    }

    [Fact]
    public async Task EmptyStoreList_ReturnsEmptyDict()
    {
        await using var db = CreateDb();
        var svc = CreateService(db);
        var result = await svc.GetBulkQueueMinutesAsync(Array.Empty<int>(), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Empty(result);
    }
}
