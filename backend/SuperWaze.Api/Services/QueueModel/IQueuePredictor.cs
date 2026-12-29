using SuperWaze.Api.Dtos;

namespace SuperWaze.Api.Services.QueueModel;

public interface IQueuePredictor
{
    Task<QueuePrediction> PredictNowAsync(int storeId, DateTimeOffset nowUtc, CancellationToken ct);
    Task<double> PredictForArrivalAsync(int storeId, DateTimeOffset arrivalUtc, CancellationToken ct);
}
