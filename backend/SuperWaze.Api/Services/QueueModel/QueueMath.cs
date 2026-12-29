using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services.QueueModel;

public static class QueueMath
{
    public static double WaitLevelToMinutes(WaitLevel l) => l switch
    {
        WaitLevel.None => 0.0,
        WaitLevel.Short => 2.0,
        WaitLevel.Medium => 7.0,
        WaitLevel.Long => 15.0,
        _ => 4.0
    };

    public static double Ewma(double oldValue, double newValue, double alpha)
        => alpha * newValue + (1.0 - alpha) * oldValue;

    public static double WeightedMean(IReadOnlyList<double> values, IReadOnlyList<double> weights)
    {
        if (values.Count == 0) return 0;
        double sumW = 0, sum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            double w = i < weights.Count ? weights[i] : 1.0;
            sumW += w;
            sum += values[i] * w;
        }
        return sumW <= 0 ? values.Average() : (sum / sumW);
    }

    public static (double p50, double p80) Percentiles(IReadOnlyList<double> values, IReadOnlyList<double> weights)
    {
        if (values.Count == 0) return (0, 0);
        var expanded = new List<double>(values.Count * 2);
        for (int i = 0; i < values.Count; i++)
        {
            double w = i < weights.Count ? weights[i] : 1.0;
            int reps = (int)Math.Round(Math.Clamp(w, 0.05, 1.0) * 10);
            reps = Math.Clamp(reps, 1, 10);
            for (int r = 0; r < reps; r++) expanded.Add(values[i]);
        }
        expanded.Sort();
        return (Percentile(expanded, 0.50), Percentile(expanded, 0.80));
    }

    private static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 1) return sorted[0];
        double idx = p * (sorted.Count - 1);
        int lo = (int)Math.Floor(idx);
        int hi = Math.Min(lo + 1, sorted.Count - 1);
        double frac = idx - lo;
        return sorted[lo] + frac * (sorted[hi] - sorted[lo]);
    }

    public static string ConfidenceLabel(int reportCount, QueueModelOptions opt)
    {
        if (reportCount >= opt.ConfidenceHighReports) return "high";
        if (reportCount >= opt.ConfidenceMediumReports) return "medium";
        return "low";
    }
}
