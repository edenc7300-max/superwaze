using SuperWaze.Api.Dtos;

namespace SuperWaze.Api.Services;

public interface IQueueService
{
    Task SaveQueueReportAsync(int userId, QueueReportRequest req, CancellationToken ct);
    Task<QueuePrediction> GetQueueStatusAsync(int storeId, CancellationToken ct);
    Task<List<QueueHistoryBucket>> GetQueueHistoryAsync(int storeId, int hours, CancellationToken ct);
    Task<double> GetQueueMinutesForArrivalAsync(int storeId, DateTimeOffset arrivalUtc, CancellationToken ct);
    /// <summary>
    /// Batch version — fetches queue estimates for multiple stores in 1-2 DB queries instead of N.
    /// </summary>
    Task<Dictionary<int, double>> GetBulkQueueMinutesAsync(IReadOnlyList<int> storeIds, DateTimeOffset arrivalUtc, CancellationToken ct);

    /// <summary>
    /// v14: מחזיר תמונת מצב מלאה per-lane לכל סניף.
    /// Fallback chain: M/M/c (אם confidence >= medium) → EWMA גלובלי כ-Regular.
    /// Self/Express יהיו null אם אין מספיק נתונים — לא משכפלים EWMA.
    /// </summary>
    Task<Dictionary<int, StoreQueueEstimates>> GetBulkQueueEstimatesAsync(
        IReadOnlyList<int> storeIds,
        DateTimeOffset arrivalUtc,
        CancellationToken ct);
}
