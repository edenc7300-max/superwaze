using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services.QueueModel;

public sealed class QueueStateUpdater : IQueueStateUpdater
{
    private readonly AppDbContext _db;
    private readonly IQueueOutlierFilter _outliers;
    private readonly QueueModelOptions _opt;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<QueueStateUpdater>();

    public QueueStateUpdater(AppDbContext db, IQueueOutlierFilter outliers, IOptions<QueueModelOptions> opt)
    { _db = db; _outliers = outliers; _opt = opt.Value; }

    public async Task<StoreQueueStat> UpdateOnReportAsync(
        int storeId, DateTimeOffset effectiveAtUtc,
        int userId, double waitMinutes,
        QueueReportSource source, CancellationToken ct)
    {
        // Bin by Israel local time (UTC+2/+3, DST-aware) — not UTC
        var effectiveIL = IsraelTimeHelper.ToIsrael(effectiveAtUtc);
        int dow  = (int)effectiveIL.DayOfWeek;
        int hour = effectiveIL.Hour;
        var windowStart = DateTimeOffset.UtcNow.AddMinutes(-_opt.RecentWindowMinutes);

        // Pull recent reports in the live window — inline CASE so EF can translate to SQL
        var recent = await _db.QueueReports.AsNoTracking()
            .Where(r => r.StoreId == storeId && r.EffectiveAtUtc >= windowStart)
            .OrderByDescending(r => r.EffectiveAtUtc)
            .Take(_opt.LiveReportCap)
            .Select(r => r.ActualWaitMin != null ? r.ActualWaitMin.Value
                       : r.WaitLevel == 0 ? 0.0
                       : r.WaitLevel == 1 ? 2.0
                       : r.WaitLevel == 2 ? 7.0
                       : r.WaitLevel == 3 ? 15.0
                       : 4.0)
            .ToListAsync(ct);

        recent.Insert(0, waitMinutes);

        var scored  = _outliers.Score(recent);
        double wMean = QueueMath.WeightedMean(recent, scored.Weights);
        (double p50, double p80) = QueueMath.Percentiles(recent, scored.Weights);

        using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Single merged table — one upsert instead of two
        var stat = await _db.StoreQueueStats
            .FirstOrDefaultAsync(s => s.StoreId == storeId
                                   && s.DayOfWeek == dow
                                   && s.HourOfDay == hour, ct);

        if (stat is null)
        {
            stat = new StoreQueueStat
            {
                StoreId    = storeId,
                DayOfWeek  = dow,
                HourOfDay  = hour,
                // Long-term EWMA (historical)
                AvgWaitMinutes = waitMinutes,
                ReportCount    = 1,
                // Short-term EWMA (live)
                MeanMinutes        = wMean,
                MedianMinutes      = p50,
                MadLower           = scored.MadLower,
                MadUpper           = scored.MadUpper,
                RecentReportCount  = Math.Min(recent.Count, _opt.LiveReportCap),
                LastUpdatedUtc     = DateTimeOffset.UtcNow,
            };
            _db.StoreQueueStats.Add(stat);
        }
        else
        {
            // Long-term EWMA uses HourlyEwmaAlpha (slow decay — keeps historical signal)
            stat.AvgWaitMinutes = QueueMath.Ewma(stat.AvgWaitMinutes, waitMinutes, _opt.HourlyEwmaAlpha);
            stat.ReportCount   += 1;
            // Short-term EWMA uses EwmaAlpha (faster decay — reflects recent reports)
            stat.MeanMinutes        = QueueMath.Ewma(stat.MeanMinutes, wMean, _opt.EwmaAlpha);
            stat.MedianMinutes      = p50;
            stat.MadLower           = scored.MadLower;
            stat.MadUpper           = scored.MadUpper;
            stat.RecentReportCount  = Math.Min(recent.Count, _opt.LiveReportCap);
            stat.LastUpdatedUtc     = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        Log.Information(
            "Queue stat updated storeId={StoreId} slot={Dow}/{Hour} avg={Avg} mean={Mean} p50={P50} source={Source}",
            storeId, dow, hour,
            Math.Round(stat.AvgWaitMinutes, 1),
            Math.Round(stat.MeanMinutes, 1),
            Math.Round(p50, 1), source);

        return stat;
    }
}
