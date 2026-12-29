using Microsoft.Extensions.Options;

namespace SuperWaze.Api.Services.QueueModel;

public sealed class WeightedDoubleMadOutlierFilter : IQueueOutlierFilter
{
    private readonly QueueModelOptions _opt;
    public WeightedDoubleMadOutlierFilter(IOptions<QueueModelOptions> opt) => _opt = opt.Value;

    public OutlierResult Score(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0)
            return new OutlierResult(0, 0, 0, Array.Empty<double>());

        var sorted = samples.OrderBy(x => x).ToArray();
        double median = Percentile(sorted, 0.50);

        var lowerDev = new List<double>();
        var upperDev = new List<double>();
        foreach (var x in sorted)
        {
            if (x < median) lowerDev.Add(median - x);
            else if (x > median) upperDev.Add(x - median);
        }

        double madLower = lowerDev.Count == 0 ? 0 : Percentile(lowerDev.OrderBy(x => x).ToArray(), 0.50);
        double madUpper = upperDev.Count == 0 ? 0 : Percentile(upperDev.OrderBy(x => x).ToArray(), 0.50);

        const double eps = 1e-6;
        if (madLower < eps) madLower = eps;
        if (madUpper < eps) madUpper = eps;

        bool enable = samples.Count >= _opt.MinReportsForOutlier;

        var weights = new double[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            double x = samples[i];
            if (!enable) { weights[i] = 1.0; continue; }
            bool upper = x >= median;
            double z = upper ? (x - median) / madUpper : (median - x) / madLower;
            double k = upper ? _opt.OutlierKUpper : _opt.OutlierKLower;
            if (z <= k) { weights[i] = 1.0; }
            else
            {
                double excess = z - k;
                double w = 1.0 / (1.0 + excess * excess);
                weights[i] = Math.Clamp(w, 0.05, 1.0);
            }
        }
        return new OutlierResult(median, madLower, madUpper, weights);
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0.0;
        if (sorted.Length == 1) return sorted[0];
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        double frac = idx - lo;
        return sorted[lo] + frac * (sorted[hi] - sorted[lo]);
    }
}
