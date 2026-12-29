using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services.QueueModel;

namespace SuperWaze.Api.Services;

public sealed class QueueService : IQueueService
{
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly IQueueStateUpdater _updater;
    private readonly IQueuePredictor _predictor;
    private readonly QueueModelOptions _opt;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<QueueService>();

    public QueueService(AppDbContext db, IMemoryCache cache, IQueueStateUpdater updater, IQueuePredictor predictor, IOptions<QueueModelOptions> opt)
    { _db=db; _cache=cache; _updater=updater; _predictor=predictor; _opt=opt.Value; }

    private string StatusCacheKey(int storeId) => $"q:status:{storeId}";

    public async Task SaveQueueReportAsync(int userId, QueueReportRequest req, CancellationToken ct)
    {
        double wait = req.ActualWaitMin ?? QueueMath.WaitLevelToMinutes(req.WaitLevel);
        var now = DateTimeOffset.UtcNow;
        var effectiveAt = now.AddMinutes(-Math.Clamp(wait, 0, 120));

        _db.QueueReports.Add(new QueueReport
        {
            StoreId = req.StoreId, UserId = userId, WaitLevel = (int)req.WaitLevel,
            ActualWaitMin = req.ActualWaitMin, ReportedAt = now, EffectiveAtUtc = effectiveAt,
            Source = (int)QueueReportSource.Manual
        });
        await _db.SaveChangesAsync(ct);

        await _updater.UpdateOnReportAsync(req.StoreId, effectiveAt, userId, wait, QueueReportSource.Manual, ct);
        _cache.Remove(StatusCacheKey(req.StoreId));
        Log.Information("Queue report saved storeId={StoreId} wait={Wait}", req.StoreId, wait);
    }

    public async Task<QueuePrediction> GetQueueStatusAsync(int storeId, CancellationToken ct)
    {
        if (_cache.TryGetValue(StatusCacheKey(storeId), out QueuePrediction? cached) && cached is not null)
            return cached;

        var prediction = await _predictor.PredictNowAsync(storeId, DateTimeOffset.UtcNow, ct);
        _cache.Set(StatusCacheKey(storeId), prediction, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(_opt.StatusCacheSeconds),
            Size = 1
        });
        return prediction;
    }

    public async Task<List<QueueHistoryBucket>> GetQueueHistoryAsync(int storeId, int hours, CancellationToken ct)
    {
        int clamped = Math.Clamp(hours, 1, 24);
        var since = DateTimeOffset.UtcNow.AddHours(-clamped);

        // FIX #4: QueueMath.WaitLevelToMinutes cannot be translated to SQL.
        // Pull raw columns and map in-memory with a CASE expression in SQL via ternary.
        var rows = await _db.QueueReports.AsNoTracking()
            .Where(r => r.StoreId == storeId && r.ReportedAt >= since)
            .OrderBy(r => r.ReportedAt)
            .Take(500)
            .Select(r => new
            {
                r.ReportedAt,
                // Translate WaitLevel → minutes purely in SQL-compatible expressions
                Wait = r.ActualWaitMin != null ? r.ActualWaitMin.Value
                     : r.WaitLevel == 0 ? 0.0
                     : r.WaitLevel == 1 ? 2.0
                     : r.WaitLevel == 2 ? 7.0
                     : r.WaitLevel == 3 ? 15.0
                     : 4.0
            })
            .ToListAsync(ct);

        if (rows.Count == 0) return new List<QueueHistoryBucket>();

        int bin = _opt.HistoryBinMinutes;
        var buckets = rows
            .GroupBy(r => new DateTimeOffset(r.ReportedAt.Year, r.ReportedAt.Month, r.ReportedAt.Day, r.ReportedAt.Hour,
                                             r.ReportedAt.Minute - (r.ReportedAt.Minute % bin), 0, TimeSpan.Zero))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var waits = g.Select(x => x.Wait).OrderBy(x => x).ToList();
                double mean = waits.Average();
                double p50 = waits[(int)Math.Floor(0.50 * (waits.Count - 1))];
                double p80 = waits[(int)Math.Floor(0.80 * (waits.Count - 1))];
                return new QueueHistoryBucket(g.Key, Math.Round(mean,1), Math.Round(p50,1), Math.Round(p80,1), waits.Count);
            })
            .ToList();

        return buckets;
    }

    public async Task<double> GetQueueMinutesForArrivalAsync(int storeId, DateTimeOffset arrivalUtc, CancellationToken ct)
        => await _predictor.PredictForArrivalAsync(storeId, arrivalUtc, ct);

    public async Task<Dictionary<int, double>> GetBulkQueueMinutesAsync(
        IReadOnlyList<int> storeIds, DateTimeOffset arrivalUtc, CancellationToken ct)
    {
        if (storeIds.Count == 0) return new Dictionary<int, double>();

        var now = DateTimeOffset.UtcNow;
        bool useLive = (arrivalUtc - now).TotalMinutes <= _opt.RecentWindowMinutes;

        if (useLive)
        {
            // Single query: fetch recent reports for all stores
            var windowStart = now.AddMinutes(-_opt.RecentWindowMinutes);
            var liveData = await _db.QueueReports.AsNoTracking()
                .Where(r => storeIds.Contains(r.StoreId) && r.EffectiveAtUtc >= windowStart)
                .Select(r => new
                {
                    r.StoreId,
                    Wait = r.ActualWaitMin != null ? r.ActualWaitMin.Value
                         : r.WaitLevel == 0 ? 0.0
                         : r.WaitLevel == 1 ? 2.0
                         : r.WaitLevel == 2 ? 7.0
                         : r.WaitLevel == 3 ? 15.0
                         : 4.0
                })
                .ToListAsync(ct);

            var byStore = liveData.GroupBy(r => r.StoreId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Wait).Average());

            return storeIds.ToDictionary(id => id, id =>
                byStore.TryGetValue(id, out var avg) ? avg : 4.0);
        }
        else
        {
            // Single query: fetch historical hourly stats for all stores at this dow/hour
            // Use Israel local time — bins were written in IL local time after the timezone fix
            var arrivalIL = IsraelTimeHelper.ToIsrael(arrivalUtc);
            int dow = (int)arrivalIL.DayOfWeek;
            int hour = arrivalIL.Hour;

            var stats = await _db.StoreQueueStats.AsNoTracking()
                .Where(h => storeIds.Contains(h.StoreId) && h.DayOfWeek == dow && h.HourOfDay == hour)
                .Select(h => new { h.StoreId, h.AvgWaitMinutes })
                .ToListAsync(ct);

            var statsMap = stats.ToDictionary(h => h.StoreId, h => h.AvgWaitMinutes);
            return storeIds.ToDictionary(id => id, id =>
                statsMap.TryGetValue(id, out var v) ? v : 4.0);
        }
    }

    // ── v14: GetBulkQueueEstimatesAsync ──────────────────────────────────────

    public async Task<Dictionary<int, StoreQueueEstimates>> GetBulkQueueEstimatesAsync(
        IReadOnlyList<int> storeIds,
        DateTimeOffset arrivalUtc,
        CancellationToken ct)
    {
        if (storeIds.Count == 0) return new Dictionary<int, StoreQueueEstimates>();

        // ── שלב א': EWMA גלובלי לכל הסניפים (batch) ────────────────
        // תמיד נחשב — משמש כ-fallback ו-reference
        var ewmaByStore = await GetBulkQueueMinutesAsync(storeIds, arrivalUtc, ct);

        // ── שלב ב': M/M/c per-lane מ-checkout_lanes ─────────────────
        // שליפה אחת לכל הסניפים
        var lanes = await _db.CheckoutLanes
            .AsNoTracking()
            .Where(l => storeIds.Contains(l.StoreId) && l.IsActive && l.LaneType != null)
            .Select(l => new {
                l.StoreId, l.LaneType,
                l.AvgWaitMin, l.SampleCount
            })
            .ToListAsync(ct);

        // קבץ לפי סניף
        var lanesByStore = lanes
            .GroupBy(l => l.StoreId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // ── שלב ג': בנה StoreQueueEstimates לכל סניף ────────────────
        var result = new Dictionary<int, StoreQueueEstimates>(storeIds.Count);

        foreach (var storeId in storeIds)
        {
            double globalEwma = ewmaByStore.TryGetValue(storeId, out var ewma) ? ewma : 4.0;
            var storeLanes    = new List<LaneQueueEstimate>();

            if (lanesByStore.TryGetValue(storeId, out var storeLaneData))
            {
                foreach (var lane in storeLaneData)
                {
                    // confidence לפי כמות דגימות
                    string confidence = lane.SampleCount >= 50 ? "high"
                                      : lane.SampleCount >= 20 ? "medium"
                                      : "low";

                    // רק medium ומעלה → M/M/c
                    // low → לא מוסיפים את ה-lane (אין מספיק נתונים)
                    if (confidence == "low") continue;

                    storeLanes.Add(new LaneQueueEstimate(
                        lane.LaneType!,
                        Math.Round(lane.AvgWaitMin, 1),
                        "mmC",
                        confidence));
                }
            }

            // אם אין שום lane בM/M/c → Regular מה-EWMA הגלובלי
            if (storeLanes.Count == 0)
            {
                storeLanes.Add(new LaneQueueEstimate(
                    "regular",
                    Math.Round(globalEwma, 1),
                    "ewma",
                    "low"));
            }

            result[storeId] = new StoreQueueEstimates(storeLanes, globalEwma);
        }

        return result;
    }
}
