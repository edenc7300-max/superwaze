namespace SuperWaze.Api.Services;

/// <summary>
/// Converts UTC instants to Israel local time (Asia/Jerusalem, DST-aware).
/// All queue-prediction and traffic-factor logic MUST use this helper for
/// day-of-week / hour-of-day extraction to avoid UTC vs. local time binning errors.
/// </summary>
public static class IsraelTimeHelper
{
    // "Asia/Jerusalem" on Linux/macOS (IANA, needs tzdata package in Docker)
    // "Israel Standard Time" on Windows
    // DST is handled automatically by both — UTC+2 in winter, UTC+3 in summer.
    private static readonly TimeZoneInfo _tz = GetIsraelTimeZone();

    /// <summary>
    /// Converts a UTC DateTimeOffset to Israel local time.
    /// Use .DayOfWeek and .Hour on the result for time-bin lookups.
    /// </summary>
    public static DateTimeOffset ToIsrael(DateTimeOffset utc)
        => TimeZoneInfo.ConvertTime(utc, _tz);

    private static TimeZoneInfo GetIsraelTimeZone()
    {
        // Try IANA id (Linux Docker), then Windows id, then fixed UTC+2 fallback.
        foreach (var id in new[] { "Asia/Jerusalem", "Israel Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { /* try next */ }
        }
        // Fallback: fixed UTC+2 (non-DST-aware — acceptable for queue heuristics)
        return TimeZoneInfo.CreateCustomTimeZone(
            "IL-fallback", TimeSpan.FromHours(2), "Israel (fallback)", "Israel (fallback)");
    }
}
