using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

/// <summary>
/// CheckoutLaneService — שני תפקידים:
///
/// 1. רענון checkout_lanes מ-checkout_events (GMM clustering)
///    נקרא אחרי כל 50 אירועים חדשים.
///
/// 2. תחזית זמן המתנה בקופה ע"י M/M/c Queueing Theory:
///    M/M/c מניח:
///      λ = קצב הגעת לקוחות (events/שעה מ-checkout_events)
///      μ = קצב שירות ליחידה (1/avg_wait_min)
///      c = מספר קופות פעילות (מ-checkout_lanes)
///    תוחלת המתנה: Wq = Cq(ρ) / (c * μ * (1-ρ/c)) כאשר ρ = λ/(cμ)
/// </summary>
public sealed class CheckoutLaneService
{
    private readonly AppDbContext _db;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<CheckoutLaneService>();

    public CheckoutLaneService(AppDbContext db) => _db = db;

    // ── 1. Refresh lanes from clustering ─────────────────────

    public async Task RefreshLanesAsync(int storeId, CancellationToken ct = default)
    {
        var events = await _db.CheckoutEvents
            .AsNoTracking()
            .Where(e => e.StoreId == storeId
                     && e.ConfirmedByUser
                     && e.NormX.HasValue
                     && e.NormY.HasValue)
            .Select(e => new { e.NormX, e.NormY, e.CheckoutType, e.ActualWaitMin })
            .ToListAsync(ct);

        if (events.Count < 20)
        {
            Log.Information("CheckoutLanes: not enough data for storeId={StoreId} ({Count} events)",
                storeId, events.Count);
            return;
        }

        var points = events
            .Select(e => new CheckoutPoint(e.NormX!.Value, e.NormY!.Value,
                                           e.CheckoutType, e.ActualWaitMin))
            .ToList();

        var clusters = GmmClusterer.DetectLanes(points);

        // מחק lanes ישנים ושמור חדשים
        var existing = await _db.CheckoutLanes
            .Where(l => l.StoreId == storeId)
            .ToListAsync(ct);
        _db.CheckoutLanes.RemoveRange(existing);

        foreach (var c in clusters)
        {
            _db.CheckoutLanes.Add(new CheckoutLane
            {
                StoreId     = storeId,
                LaneType    = c.LaneType,
                CentroidX   = c.CentroidX,
                CentroidY   = c.CentroidY,
                StdX        = c.StdX,
                StdY        = c.StdY,
                AvgWaitMin  = c.AvgWaitMin,
                SampleCount = c.Count,
                IsActive    = true,
                LastUpdated = DateTimeOffset.UtcNow
            });
        }

        await _db.SaveChangesAsync(ct);

        Log.Information(
            "CheckoutLanes refreshed storeId={StoreId} lanes={Count} from {Events} events",
            storeId, clusters.Count, events.Count);
    }

    // ── 2. M/M/c queue prediction ────────────────────────────

    /// <summary>
    /// תחזית זמן המתנה בקופה לסניף + שעה נתונה.
    /// מחזיר: זמן ממוצע בדקות, רמת ביטחון.
    /// </summary>
    public async Task<QueueForecast> PredictCheckoutWaitAsync(
        int storeId,
        DateTimeOffset atTime,
        string? preferredLaneType = null,
        CancellationToken ct = default)
    {
        int dayOfWeek = (int)atTime.DayOfWeek;
        int hour      = atTime.Hour;

        // ── λ: קצב הגעה (events/שעה) ─────────────────────────
        // ממוצע events בחלון ±1 שעה מנתונים היסטוריים
        var recentEvents = await _db.CheckoutEvents
            .AsNoTracking()
            .Where(e => e.StoreId    == storeId
                     && e.DayOfWeek  == dayOfWeek
                     && e.HourOfDay  >= hour - 1
                     && e.HourOfDay  <= hour + 1)
            .CountAsync(ct);

        // נרמל ל-events/שעה (חלון 3 שעות, מחולק לשבועות)
        var distinctWeeks = await _db.CheckoutEvents
            .AsNoTracking()
            .Where(e => e.StoreId == storeId)
            .Select(e => e.ReportedAt.Date)
            .Distinct()
            .CountAsync(ct);

        int weeks          = Math.Max(distinctWeeks / 7, 1);
        double lambdaPerHour = recentEvents / (double)(weeks * 3);  // events/שעה
        double lambda        = lambdaPerHour / 60.0;                 // המר לper-minute (יחידות כמו mu)

        // ── c: מספר קופות פעילות ─────────────────────────────
        var lanes = await _db.CheckoutLanes
            .AsNoTracking()
            .Where(l => l.StoreId == storeId && l.IsActive)
            .ToListAsync(ct);

        // סנן לפי סוג קופה מועדף
        var targetLanes = (preferredLaneType != null
            ? lanes.Where(l => l.LaneType == preferredLaneType).ToList()
            : lanes);

        if (!targetLanes.Any())
            targetLanes = lanes;  // fallback לכל הקופות

        int c = Math.Max(targetLanes.Count(), 1);

        // ── μ: קצב שירות ─────────────────────────────────────
        double avgWait  = targetLanes.Any()
            ? targetLanes.Average(l => l.AvgWaitMin)
            : 4.0;
        double mu = avgWait > 0 ? 1.0 / avgWait : 0.25;  // לקוחות/דקה

        // ── M/M/c: חשב תוחלת המתנה ──────────────────────────
        double waitMin  = ComputeMMcWait(lambda, mu, c);

        string confidence = (recentEvents >= 30 && lanes.Count >= 2) ? "high"
                          : (recentEvents >= 10) ? "medium"
                          : "low";

        Log.Debug(
            "MMc storeId={StoreId} λ={Lambda:F2}/hr μ={Mu:F2}/min c={C} → {Wait:F1}min",
            storeId, lambdaPerHour, mu, c, waitMin);

        return new QueueForecast(waitMin, c, lambdaPerHour, confidence, avgWait);
    }

    // ── M/M/c Erlang-C formula ────────────────────────────────

    private static double ComputeMMcWait(double lambdaPerMin, double muPerMin, int c)
    {
        if (lambdaPerMin <= 0) return 0;

        double rho = lambdaPerMin / muPerMin;  // עומס כולל
        double rhoC = rho / c;                  // עומס ליחידת שרת

        // אם עומס >= 1 → תור אינסופי תיאורטי — החזר ערך maximal
        if (rhoC >= 0.95) return 20.0;

        // Erlang-C: P(wait > 0) = C(c, ρ)
        double erlangC = ComputeErlangC(c, rho);

        // W_q = Erlang-C / (c * μ * (1 - ρ/c))
        double wq = erlangC / (c * muPerMin * (1.0 - rhoC));

        return Math.Min(Math.Max(wq, 0), 20.0);
    }

    private static double ComputeErlangC(int c, double rho)
    {
        // P0: הסתברות שאין לקוחות במערכת
        double sum = 0;
        double term = 1;
        for (int n = 1; n <= c; n++)
            term *= rho / n;

        for (int n = 0; n < c; n++)
        {
            double t = 1;
            for (int i = 1; i <= n; i++) t *= rho / i;
            sum += t;
        }

        double lastTerm = term;
        double p0Inv = sum + lastTerm * c / (c - rho);
        double p0 = p0Inv > 0 ? 1.0 / p0Inv : 0;

        // Erlang-C = (ρ^c / c!) * (c/(c-ρ)) * P0
        return lastTerm * (c / (c - rho)) * p0;
    }

    // ── Bayesian prior update ─────────────────────────────────

    /// <summary>
    /// מחשב prior matrix [7][24] עבור StandingDetector.
    /// P(ביקור בקופה | day, hour) לפי נתונים היסטוריים.
    /// </summary>
    public async Task<double[][]> ComputeActivityPriorAsync(
        int storeId, CancellationToken ct = default)
    {
        var prior = Enumerable.Range(0, 7)
            .Select(_ => Enumerable.Repeat(0.15, 24).ToArray())
            .ToArray();

        var counts = await _db.CheckoutEvents
            .AsNoTracking()
            .Where(e => e.StoreId == storeId && e.ConfirmedByUser)
            .GroupBy(e => new { e.DayOfWeek, e.HourOfDay })
            .Select(g => new { g.Key.DayOfWeek, g.Key.HourOfDay, Count = g.Count() })
            .ToListAsync(ct);

        if (counts.Count == 0) return prior;

        int maxCount = counts.Max(x => x.Count);

        foreach (var row in counts)
        {
            // נרמל: max = 0.40, min = 0.05
            double normalized = 0.05 + 0.35 * (row.Count / (double)maxCount);
            prior[row.DayOfWeek][row.HourOfDay] = normalized;
        }

        return prior;
    }
}

// ── Result type ────────────────────────────────────────────────
public sealed record QueueForecast(
    double WaitMinutes,
    int    ActiveLanes,
    double ArrivalRatePerHour,
    string Confidence,
    double AvgServiceMinutes);
