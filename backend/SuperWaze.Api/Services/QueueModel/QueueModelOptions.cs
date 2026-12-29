using Microsoft.Extensions.Options;

namespace SuperWaze.Api.Services.QueueModel;

public sealed class QueueModelOptions
{
    public const string SectionName = "QueueModel";
    public int RecentWindowMinutes { get; set; } = 45;
    public int LiveReportCap { get; set; } = 200;
    public int HistoryBinMinutes { get; set; } = 10;
    public int StatusCacheSeconds { get; set; } = 10;
    public double EwmaAlpha { get; set; } = 0.25;
    public double HourlyEwmaAlpha { get; set; } = 0.10;
    public int MinReportsForOutlier { get; set; } = 5;
    public double OutlierKUpper { get; set; } = 3.0;
    public double OutlierKLower { get; set; } = 6.0;
    public int ConfidenceHighReports { get; set; } = 10;
    public int ConfidenceMediumReports { get; set; } = 3;
    public bool QueueTheoryEnabled { get; set; } = false;
}

public sealed class QueueModelOptionsValidator : IValidateOptions<QueueModelOptions>
{
    public ValidateOptionsResult Validate(string? name, QueueModelOptions o)
    {
        if (o.RecentWindowMinutes < 5 || o.RecentWindowMinutes > 180)
            return ValidateOptionsResult.Fail("QueueModel:RecentWindowMinutes must be between 5 and 180.");
        if (o.LiveReportCap < 20 || o.LiveReportCap > 2000)
            return ValidateOptionsResult.Fail("QueueModel:LiveReportCap must be between 20 and 2000.");
        if (o.HistoryBinMinutes < 5 || o.HistoryBinMinutes > 60)
            return ValidateOptionsResult.Fail("QueueModel:HistoryBinMinutes must be between 5 and 60.");
        if (o.StatusCacheSeconds < 1 || o.StatusCacheSeconds > 60)
            return ValidateOptionsResult.Fail("QueueModel:StatusCacheSeconds must be between 1 and 60.");
        if (o.EwmaAlpha <= 0 || o.EwmaAlpha > 1)
            return ValidateOptionsResult.Fail("QueueModel:EwmaAlpha must be >0 and <=1.");
        if (o.HourlyEwmaAlpha <= 0 || o.HourlyEwmaAlpha > 1)
            return ValidateOptionsResult.Fail("QueueModel:HourlyEwmaAlpha must be >0 and <=1.");
        if (o.MinReportsForOutlier < 3 || o.MinReportsForOutlier > 50)
            return ValidateOptionsResult.Fail("QueueModel:MinReportsForOutlier must be between 3 and 50.");
        if (o.OutlierKUpper <= 0 || o.OutlierKLower <= 0)
            return ValidateOptionsResult.Fail("QueueModel:OutlierKUpper/Lower must be > 0.");
        if (o.ConfidenceMediumReports < 1 || o.ConfidenceHighReports < o.ConfidenceMediumReports)
            return ValidateOptionsResult.Fail("QueueModel:Confidence thresholds are invalid.");
        return ValidateOptionsResult.Success;
    }
}
