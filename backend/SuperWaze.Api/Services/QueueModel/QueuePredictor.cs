using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SuperWaze.Api.Data;
using SuperWaze.Api.Dtos;

namespace SuperWaze.Api.Services.QueueModel;

public sealed class QueuePredictor : IQueuePredictor
{
    private readonly AppDbContext _db;
    private readonly IQueueOutlierFilter _outliers;
    private readonly QueueModelOptions _opt;

    public QueuePredictor(AppDbContext db, IQueueOutlierFilter outliers, IOptions<QueueModelOptions> opt)
    { _db = db; _outliers = outliers; _opt = opt.Value; }

    public async Task<QueuePrediction> PredictNowAsync(int storeId, DateTimeOffset nowUtc, CancellationToken ct)
    {
        var windowStart = nowUtc.AddMinutes(-_opt.RecentWindowMinutes);

        // Level 1: use live reports from the recent window
        var live = await _db.QueueReports.AsNoTracking()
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

        if (live.Count > 0)
        {
            var scored = _outliers.Score(live);
            double mean = QueueMath.WeightedMean(live, scored.Weights);
            (double p50, double p80) = QueueMath.Percentiles(live, scored.Weights);
            return new QueuePrediction(storeId, nowUtc,
                Math.Round(mean, 1), Math.Round(p50, 1), Math.Round(p80, 1),
                QueueMath.ConfidenceLabel(live.Count, _opt), live.Count, "live");
        }

        // Bin by Israel local time (UTC+2/+3, DST-aware) — not UTC
        var nowIL = IsraelTimeHelper.ToIsrael(nowUtc);
        int dow  = (int)nowIL.DayOfWeek;
        int hour = nowIL.Hour;

        // Level 2 & 3: use merged store_queue_stats (was two separate tables)
        var stat = await _db.StoreQueueStats.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StoreId == storeId
                                   && s.DayOfWeek == dow
                                   && s.HourOfDay == hour, ct);

        if (stat is not null && stat.RecentReportCount > 0)
        {
            // Level 2: short-term EWMA with outlier bounds
            return new QueuePrediction(storeId, nowUtc,
                Math.Round(stat.MeanMinutes, 1),
                Math.Round(stat.MedianMinutes, 1),
                Math.Round(Math.Max(stat.MedianMinutes, stat.MeanMinutes) * 1.45, 1),
                "low", stat.RecentReportCount, "state");
        }

        if (stat is not null && stat.ReportCount > 0)
        {
            // Level 3: long-term historical EWMA fallback
            double mean = stat.AvgWaitMinutes;
            return new QueuePrediction(storeId, nowUtc,
                Math.Round(mean, 1), Math.Round(mean, 1), Math.Round(mean * 1.45, 1),
                stat.ReportCount >= 20 ? "medium" : "low",
                stat.ReportCount, "hourly");
        }

        // Level 4: global default
        return new QueuePrediction(storeId, nowUtc, 4.0, 4.0, 7.0, "low", 0, "default");
    }

    public async Task<double> PredictForArrivalAsync(int storeId, DateTimeOffset arrivalUtc, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if ((arrivalUtc - now).TotalMinutes <= _opt.RecentWindowMinutes)
        {
            var p = await PredictNowAsync(storeId, now, ct);
            return p.MeanMinutes;
        }

        // Bin by Israel local time — not UTC
        var arrivalIL = IsraelTimeHelper.ToIsrael(arrivalUtc);
        int dow  = (int)arrivalIL.DayOfWeek;
        int hour = arrivalIL.Hour;
        var stat = await _db.StoreQueueStats.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StoreId == storeId
                                   && s.DayOfWeek == dow
                                   && s.HourOfDay == hour, ct);
        return stat?.AvgWaitMinutes ?? 4.0;
    }
}
