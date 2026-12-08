namespace Lorekeeper.Evals;

/// <summary>Small, dependency-free statistics for eval reports.</summary>
public static class Stats
{
    /// <summary>
    /// Wilson score interval for a pass rate. Unlike the normal approximation it stays inside [0, 1]
    /// and behaves at small n and at 0% / 100%, which is exactly where eval suites live.
    /// </summary>
    public static (double Low, double High) WilsonInterval(int passed, int total, double z = 1.96)
    {
        if (total == 0)
        {
            return (0, 1);
        }

        var p = (double)passed / total;
        var z2 = z * z;
        var denominator = 1 + (z2 / total);
        var center = (p + (z2 / (2 * total))) / denominator;
        var half = z * Math.Sqrt((p * (1 - p) / total) + (z2 / (4.0 * total * total))) / denominator;
        return (Math.Max(0, center - half), Math.Min(1, center + half));
    }

    /// <summary>
    /// Exact McNemar test for two models scored on the same trials. Only discordant pairs carry
    /// information: b = A passed and B failed, c = the reverse. Under H0 they split 50/50,
    /// so the two-sided p-value is a binomial tail. Paired testing needs far fewer cases than
    /// comparing two independent pass rates.
    /// </summary>
    public static double McNemarExactP(int onlyAPassed, int onlyBPassed)
    {
        var n = onlyAPassed + onlyBPassed;
        if (n == 0)
        {
            return 1.0;
        }

        var k = Math.Min(onlyAPassed, onlyBPassed);
        double tail = 0;
        for (var i = 0; i <= k; i++)
        {
            tail += BinomialPmfHalf(n, i);
        }

        return Math.Min(1.0, 2 * tail);
    }

    /// <summary>Linear-interpolation percentile, q in [0, 1].</summary>
    public static double Percentile(IReadOnlyList<double> values, double q)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var position = q * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    // C(n, i) / 2^n computed in log space so n in the hundreds does not overflow.
    private static double BinomialPmfHalf(int n, int i) =>
        Math.Exp(LogFactorial(n) - LogFactorial(i) - LogFactorial(n - i) - (n * Math.Log(2)));

    private static double LogFactorial(int n)
    {
        double sum = 0;
        for (var i = 2; i <= n; i++)
        {
            sum += Math.Log(i);
        }

        return sum;
    }
}
