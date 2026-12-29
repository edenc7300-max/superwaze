using SuperWaze.Api.Dtos;

namespace SuperWaze.Api.Services;

/// <summary>
/// LaneSelector — בוחר lane יחיד לשימוש בחישוב NetCost ב-RecommendationService.
///
/// כללים (לפי סדר עדיפות):
///   1. יש לmשתמש lane מועדף מהיסטוריה → השתמש בו אם קיים ב-estimates
///   2. אחרת → Regular אם קיים
///   3. אחרת → כל lane שיש (הראשון ברשימה)
///   4. אחרת → EWMA גלובלי כ-fallback
///
/// מה שלא מחושב כאן (במכוון):
///   - גודל סל → לא אמין (משתמש מוסיף פריטים בסניף)
///   - חיזוי "יעדיף Self" → אין מספיק נתונים בפיילוט
/// </summary>
public static class LaneSelector
{
    public static LaneQueueEstimate Select(
        StoreQueueEstimates estimates,
        string? userPreferredLane)
    {
        var lanes = estimates.Lanes;

        // 1. lane מועדף מהיסטוריה
        if (userPreferredLane is not null)
        {
            var preferred = lanes.FirstOrDefault(l =>
                l.LaneType.Equals(userPreferredLane, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null) return preferred;
        }

        // 2. Regular
        var regular = lanes.FirstOrDefault(l =>
            l.LaneType.Equals("regular", StringComparison.OrdinalIgnoreCase));
        if (regular is not null) return regular;

        // 3. כל lane שיש
        if (lanes.Count > 0) return lanes[0];

        // 4. fallback — EWMA גלובלי
        return new LaneQueueEstimate("regular", estimates.GlobalEwmaMinutes, "ewma", "low");
    }
}
