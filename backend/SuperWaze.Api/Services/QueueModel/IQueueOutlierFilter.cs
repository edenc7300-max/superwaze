namespace SuperWaze.Api.Services.QueueModel;

public interface IQueueOutlierFilter
{
    OutlierResult Score(IReadOnlyList<double> samples);
}

public sealed record OutlierResult(
    double Median,
    double MadLower,
    double MadUpper,
    IReadOnlyList<double> Weights
);
