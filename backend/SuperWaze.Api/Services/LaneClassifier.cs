using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

/// <summary>
/// LaneClassifier — משייך checkout_type אוטומטית לפי קרבה לcluster.
///
/// כלל הפעלה:
///   נקודה (normX, normY) מוקצית אוטומטית לcluster הקרוב אם:
///   1. מרחק מה-centroid < 0.5 × std (חצי סטיית תקן — שמרני)
///   2. לcluster יש ≥ MIN_CLUSTER_SAMPLES נקודות מתויגות ידנית
///
/// למה 0.5 ולא 1.0?
///   בשלב ראשון עדיפה שמרנות. false positive אחד זורם לכל המודל.
///   עדיף לאבד 30% מהתיוגים האוטומטיים ולשמור על איכות הנתונים.
///   בעתיד — אחרי validation על נתונים אמיתיים — אפשר להעלות.
/// </summary>
public sealed class LaneClassifier
{
    private const double STD_THRESHOLD        = 0.5;  // חצי סטיית תקן
    private const int    MIN_CLUSTER_SAMPLES  = 30;   // מינימום ground truth לפני שיוך אוטומטי

    private readonly AppDbContext _db;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<LaneClassifier>();

    public LaneClassifier(AppDbContext db) => _db = db;

    // ── Public API ────────────────────────────────────────────

    /// <summary>
    /// נסה לשייך checkout_type לנקודה נתונה.
    /// מחזיר null אם הנקודה לא קרובה מספיק לאף cluster בטוח.
    /// </summary>
    public async Task<ClassificationResult?> TryClassifyAsync(
        int storeId,
        double normX,
        double normY,
        CancellationToken ct = default)
    {
        var lanes = await _db.CheckoutLanes
            .AsNoTracking()
            .Where(l => l.StoreId == storeId
                     && l.IsActive
                     && l.SampleCount >= MIN_CLUSTER_SAMPLES
                     && l.LaneType != null)
            .ToListAsync(ct);

        if (lanes.Count == 0) return null;

        CheckoutLane? bestLane    = null;
        double        bestScore   = double.MaxValue;
        double        bestSigmas  = double.MaxValue;

        foreach (var lane in lanes)
        {
            // מרחק מהנקודה ל-centroid — נרמל לפי סטיית תקן (Mahalanobis פשוט)
            double dx     = normX - lane.CentroidX;
            double dy     = normY - lane.CentroidY;
            double stdX   = Math.Max(lane.StdX, 0.01);
            double stdY   = Math.Max(lane.StdY, 0.01);
            double sigmas = Math.Sqrt((dx / stdX) * (dx / stdX) + (dy / stdY) * (dy / stdY));

            if (sigmas < bestSigmas)
            {
                bestSigmas = sigmas;
                bestScore  = sigmas;
                bestLane   = lane;
            }
        }

        // threshold: חצי סטיית תקן
        if (bestLane is null || bestSigmas > STD_THRESHOLD)
        {
            Log.Debug(
                "LaneClassifier: no confident match storeId={StoreId} ({X:F3},{Y:F3}) bestSigmas={S:F2}",
                storeId, normX, normY, bestSigmas);
            return null;
        }

        double confidence = Math.Max(0, 1.0 - bestSigmas / STD_THRESHOLD);

        Log.Information(
            "LaneClassifier: auto-assigned {Type} storeId={StoreId} sigmas={S:F2} confidence={C:P0}",
            bestLane.LaneType, storeId, bestSigmas, confidence);

        return new ClassificationResult(
            bestLane.LaneType!,
            bestLane.LaneId,
            confidence,
            bestSigmas);
    }

    /// <summary>
    /// עדכן checkout_event קיים עם תיוג אוטומטי.
    /// נקרא לאחר TryClassifyAsync החוזר non-null.
    /// </summary>
    public async Task ApplyAutoClassificationAsync(
        long eventId,
        ClassificationResult classification,
        CancellationToken ct = default)
    {
        var ev = await _db.CheckoutEvents.FindAsync([eventId], ct);
        if (ev is null) return;

        // אל תדרוס תיוג ידני
        if (ev.ConfirmedByUser) return;

        ev.CheckoutType    = classification.LaneType;
        ev.ConfirmedByUser = false;  // מסומן מפורשות כ-auto

        await _db.SaveChangesAsync(ct);
    }

    // ── Batch: עבד אירועים לא מתויגים ───────────────────────

    /// <summary>
    /// מעבד checkout_events ללא checkout_type (משתמשים שסגרו את הפופ-אפ).
    /// נקרא מ-background job אחרי RefreshLanesAsync.
    /// </summary>
    public async Task<int> BackfillUnclassifiedAsync(
        int storeId,
        CancellationToken ct = default)
    {
        var unclassified = await _db.CheckoutEvents
            .Where(e => e.StoreId        == storeId
                     && e.CheckoutType   == null
                     && !e.ConfirmedByUser
                     && e.NormX.HasValue
                     && e.NormY.HasValue)
            .ToListAsync(ct);

        int classified = 0;
        foreach (var ev in unclassified)
        {
            var result = await TryClassifyAsync(
                storeId, ev.NormX!.Value, ev.NormY!.Value, ct);

            if (result is null) continue;

            ev.CheckoutType = result.LaneType;
            classified++;
        }

        if (classified > 0)
            await _db.SaveChangesAsync(ct);

        Log.Information(
            "LaneClassifier backfill storeId={StoreId} classified={C}/{Total}",
            storeId, classified, unclassified.Count);

        return classified;
    }
}

// ── Result ────────────────────────────────────────────────────

public sealed record ClassificationResult(
    string LaneType,
    int    LaneId,
    double Confidence,   // 0-1: 1=מרכז הcluster, 0=על גבול ה-threshold
    double SigmaDistance // מרחק בסטיות תקן — לtransparency/debugging
);
