using Microsoft.AspNetCore.Authorization;
using Serilog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/checkout")]
[Authorize]
public sealed class CheckoutController : ControllerBase
{
    private readonly AppDbContext      _db;
    private readonly LaneClassifier    _classifier;
    private readonly CheckoutLaneService _laneService;

    public CheckoutController(
        AppDbContext db,
        LaneClassifier classifier,
        CheckoutLaneService laneService)
    {
        _db          = db;
        _classifier  = classifier;
        _laneService = laneService;
    }

    // ── POST /api/checkout/event ─────────────────────────────
    // נשלח כשמשתמש בוחר סוג קופה (או שהDetector זיהה אוטומטי)
    [HttpPost("event")]
    public async Task<IActionResult> RecordEvent(
        [FromBody] CheckoutEventRequest req,
        CancellationToken ct)
    {
        string? checkoutType = req.CheckoutType;
        bool    confirmed    = req.ConfirmedByUser;

        // אם המשתמש לא בחר — נסה LaneClassifier
        if (checkoutType is null && req.NormX.HasValue && req.NormY.HasValue)
        {
            var classification = await _classifier.TryClassifyAsync(
                req.StoreId, req.NormX.Value, req.NormY.Value, ct);

            if (classification is not null)
            {
                checkoutType = classification.LaneType;
                confirmed    = false;  // auto — לא ידני
            }
        }

        // Use server-side Israel-local time for binning — never trust client-supplied values
        var nowIL = IsraelTimeHelper.ToIsrael(DateTimeOffset.UtcNow);
        var ev = new CheckoutEvent
        {
            VisitId         = req.VisitId,
            StoreId         = req.StoreId,
            Lat             = req.Lat,
            Lon             = req.Lon,
            NormX           = req.NormX,
            NormY           = req.NormY,
            StandingSeconds = req.StandingSeconds,
            CheckoutType    = checkoutType,
            DayOfWeek       = (int)nowIL.DayOfWeek,
            HourOfDay       = nowIL.Hour,
            ConfirmedByUser = confirmed,
            ReportedAt      = DateTimeOffset.UtcNow,
        };

        _db.CheckoutEvents.Add(ev);
        await _db.SaveChangesAsync(ct);

        // אחרי כל 50 אירועים חדשים — רענן lanes אסינכרונית
        var count = await _db.CheckoutEvents.CountAsync(
            e => e.StoreId == req.StoreId, ct);

        if (count % 50 == 0)
        {
            // fire-and-forget — חריגות נלכדות בפנים, לא מחכים
            _ = Task.Run(async () =>
            {
                try   { await _laneService.RefreshLanesAsync(req.StoreId); }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex,
                        "RefreshLanesAsync failed for storeId={StoreId}", req.StoreId);
                }
            });
        }

        return Ok(new { ev.EventId, checkoutType, confirmed });
    }

    // ── GET /api/checkout/forecast ────────────────────────────
    // תחזית M/M/c לסניף
    [HttpGet("forecast")]
    public async Task<IActionResult> GetForecast(
        [FromQuery] int     storeId,
        [FromQuery] string? laneType,
        CancellationToken ct)
    {
        var forecast = await _laneService.PredictCheckoutWaitAsync(
            storeId, IsraelTimeHelper.ToIsrael(DateTimeOffset.UtcNow), laneType, ct);

        return Ok(forecast);
    }

    // ── GET /api/checkout/lanes ────────────────────────────────
    // קופות מזוהות לסניף — לתצוגת מפה עתידית
    [HttpGet("lanes")]
    public async Task<IActionResult> GetLanes(
        [FromQuery] int storeId,
        CancellationToken ct)
    {
        var lanes = await _db.CheckoutLanes
            .AsNoTracking()
            .Where(l => l.StoreId == storeId && l.IsActive)
            .Select(l => new {
                l.LaneId, l.LaneType,
                l.CentroidX, l.CentroidY,
                l.StdX, l.StdY,
                l.AvgWaitMin, l.SampleCount,
            })
            .ToListAsync(ct);

        return Ok(lanes);
    }
}

// ── Request DTOs ──────────────────────────────────────────────

public sealed record CheckoutEventRequest(
    long    VisitId,
    int     StoreId,
    double? Lat,
    double? Lon,
    double? NormX,
    double? NormY,
    int     StandingSeconds,
    string? CheckoutType,    // null = לא בחר → LaneClassifier ינסה
    bool    ConfirmedByUser,
    int     DayOfWeek,
    int     HourOfDay);
