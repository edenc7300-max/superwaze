namespace SuperWaze.Api.Services;

/// <summary>
/// GmmClusterer — מזהה קופות מנקודות checkout_events.
///
/// אלגוריתם: K-Means מפושט עם BIC לבחירת K אוטומטית.
///
/// Input:  רשימת נקודות (normX, normY) — מיקומים נרמלים 0-1
/// Output: רשימת Cluster — כל אחד = קופה פוטנציאלית
///
/// למה K-Means ולא GMM מלא?
///   GMM מלא דורש חישוב Covariance matrix ו-EM iterations.
///   עם 50-300 נקודות ו-6-12 קופות, K-Means מספיק —
///   הנתונים כבר מקובצים פיזית (קופות נפרדות).
/// </summary>
public sealed class GmmClusterer
{
    // ── Public API ────────────────────────────────────────────

    /// <summary>
    /// מזהה קופות. מנסה K=2 עד K=maxK ובוחר K אופטימלי ע"י BIC.
    /// </summary>
    public static IReadOnlyList<LaneCluster> DetectLanes(
        IReadOnlyList<CheckoutPoint> points,
        int maxK = 12,
        int minPointsPerCluster = 5)
    {
        if (points.Count < minPointsPerCluster * 2)
            return [];

        double bestBic = double.MaxValue;
        IReadOnlyList<LaneCluster>? bestClusters = null;

        // נסה K=1 עד maxK — בחר לפי BIC
        for (int k = 1; k <= Math.Min(maxK, points.Count / minPointsPerCluster); k++)
        {
            var clusters = RunKMeans(points, k);

            // סנן clusters קטנים מדי
            var valid = clusters.Where(c => c.Count >= minPointsPerCluster).ToList();
            if (valid.Count == 0) continue;

            double bic = ComputeBic(points, valid);
            if (bic < bestBic)
            {
                bestBic      = bic;
                bestClusters = valid;
            }
        }

        return bestClusters ?? [];
    }

    // ── K-Means ───────────────────────────────────────────────

    private static List<LaneCluster> RunKMeans(
        IReadOnlyList<CheckoutPoint> points,
        int k,
        int maxIter = 100)
    {
        // אתחול: K++ (בחר נקודות רחוקות זו מזו)
        var centroids = InitKMeansPlusPlus(points, k);

        List<List<CheckoutPoint>> assignments = [];
        bool changed = true;
        int iter = 0;

        while (changed && iter++ < maxIter)
        {
            changed = false;
            assignments = Enumerable.Range(0, k).Select(_ => new List<CheckoutPoint>()).ToList();

            // שייך כל נקודה לcentroid הקרוב
            foreach (var p in points)
            {
                int nearest = 0;
                double minDist = double.MaxValue;
                for (int i = 0; i < k; i++)
                {
                    double d = Dist2(p, centroids[i]);
                    if (d < minDist) { minDist = d; nearest = i; }
                }
                assignments[nearest].Add(p);
            }

            // עדכן centroids
            for (int i = 0; i < k; i++)
            {
                if (assignments[i].Count == 0) continue;
                double newX = assignments[i].Average(p => p.NormX);
                double newY = assignments[i].Average(p => p.NormY);
                if (Math.Abs(newX - centroids[i].NormX) > 1e-6 ||
                    Math.Abs(newY - centroids[i].NormY) > 1e-6)
                {
                    centroids[i] = centroids[i] with { NormX = newX, NormY = newY };
                    changed = true;
                }
            }
        }

        // בנה LaneCluster מכל group
        return assignments
            .Where(a => a.Count > 0)
            .Select(a => BuildCluster(a))
            .ToList();
    }

    // ── K-Means++ initialization ─────────────────────────────

    private static List<CheckoutPoint> InitKMeansPlusPlus(
        IReadOnlyList<CheckoutPoint> points, int k)
    {
        var rng       = new Random(42);
        var centroids = new List<CheckoutPoint> { points[rng.Next(points.Count)] };

        while (centroids.Count < k)
        {
            // הסתברות פרופורציונלית למרחק מהcentroid הקרוב
            double[] dists = points
                .Select(p => centroids.Min(c => Dist2(p, c)))
                .ToArray();
            double sum = dists.Sum();
            double r   = rng.NextDouble() * sum;
            double acc = 0;
            for (int i = 0; i < points.Count; i++)
            {
                acc += dists[i];
                if (acc >= r) { centroids.Add(points[i]); break; }
            }
        }
        return centroids;
    }

    // ── BIC (Bayesian Information Criterion) ──────────────────
    // BIC נמוך = מודל טוב יותר (עונש על K גדול)

    private static double ComputeBic(
        IReadOnlyList<CheckoutPoint> points,
        IReadOnlyList<LaneCluster> clusters)
    {
        int n = points.Count;
        int k = clusters.Count;
        int d = 2;  // ממדים (X, Y)

        // חשב log-likelihood: סכום log(P(x|cluster_i)) לכל נקודה
        double logLik = 0;
        foreach (var p in points)
        {
            double maxP = double.NegativeInfinity;
            foreach (var c in clusters)
            {
                double variance = Math.Max(c.StdX * c.StdX + c.StdY * c.StdY, 1e-10);
                double dist2    = Dist2(p, new CheckoutPoint(c.CentroidX, c.CentroidY));
                double logP     = -dist2 / (2 * variance) - Math.Log(2 * Math.PI * variance);
                if (logP > maxP) maxP = logP;
            }
            logLik += maxP;
        }

        // BIC = -2 * logLik + k * d * ln(n)
        int numParams = k * d;  // centroids
        return -2 * logLik + numParams * Math.Log(n);
    }

    // ── Cluster builder ───────────────────────────────────────

    private static LaneCluster BuildCluster(List<CheckoutPoint> points)
    {
        double cx = points.Average(p => p.NormX);
        double cy = points.Average(p => p.NormY);

        double varX = points.Average(p => Math.Pow(p.NormX - cx, 2));
        double varY = points.Average(p => Math.Pow(p.NormY - cy, 2));

        double stdX = Math.Sqrt(Math.Max(varX, 1e-10));
        double stdY = Math.Sqrt(Math.Max(varY, 1e-10));

        // קבע סוג קופה לפי רוב קולות
        string? laneType = points
            .Where(p => p.CheckoutType != null)
            .GroupBy(p => p.CheckoutType)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.Key;

        double avgWait = points
            .Where(p => p.ActualWaitMin.HasValue)
            .Select(p => p.ActualWaitMin!.Value)
            .DefaultIfEmpty(4.0)
            .Average();

        return new LaneCluster(cx, cy, stdX, stdY, points.Count, laneType, avgWait);
    }

    private static double Dist2(CheckoutPoint a, CheckoutPoint b)
    {
        double dx = a.NormX - b.NormX;
        double dy = a.NormY - b.NormY;
        return dx * dx + dy * dy;
    }
}

// ── DTOs ──────────────────────────────────────────────────────

public sealed record CheckoutPoint(
    double NormX,
    double NormY,
    string? CheckoutType = null,
    double? ActualWaitMin = null);

public sealed record LaneCluster(
    double CentroidX,
    double CentroidY,
    double StdX,
    double StdY,
    int    Count,
    string? LaneType,
    double  AvgWaitMin);
