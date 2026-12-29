using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services.QueueModel;

public interface IQueueStateUpdater
{
    Task<StoreQueueStat> UpdateOnReportAsync(
        int storeId,
        DateTimeOffset effectiveAtUtc,
        int userId,
        double waitMinutes,
        QueueReportSource source,
        CancellationToken ct);
}
