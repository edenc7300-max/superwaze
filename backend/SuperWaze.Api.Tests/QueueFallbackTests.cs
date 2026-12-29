using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Services.QueueModel;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class QueueFallbackTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"db_{Guid.NewGuid()}").Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task NoData_ReturnsDefault()
    {
        await using var db = CreateDb();
        var opt = Options.Create(new QueueModelOptions());
        var pred = new QueuePredictor(db, new WeightedDoubleMadOutlierFilter(opt), opt);
        var p = await pred.PredictNowAsync(1, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal("default", p.SourceUsed);
        Assert.Equal(4.0, p.MeanMinutes);
    }

    [Fact]
    public async Task HourlyExists_ReturnsHourly()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        // Updated to use merged StoreQueueStat (replaces StoreHourlyStat)
        db.StoreQueueStats.Add(new StoreQueueStat
        {
            StoreId = 2, DayOfWeek = (int)now.DayOfWeek, HourOfDay = now.Hour,
            AvgWaitMinutes = 9.0, ReportCount = 50,
            MeanMinutes = 9.0, MedianMinutes = 9.0,
            MadLower = 0, MadUpper = 18, RecentReportCount = 0,  // RecentReportCount=0 forces Level 3 fallback
            LastUpdatedUtc = now
        });
        await db.SaveChangesAsync();
        var opt = Options.Create(new QueueModelOptions());
        var pred = new QueuePredictor(db, new WeightedDoubleMadOutlierFilter(opt), opt);
        var p = await pred.PredictNowAsync(2, now, CancellationToken.None);
        Assert.Equal("hourly", p.SourceUsed);
        Assert.Equal(9.0, p.MeanMinutes);
    }
}
