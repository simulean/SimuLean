// The generator under every stream (DefaultRandomEngine): its published values, and what a simulation needs of it —
// uniform draws, no relation between a draw and earlier ones, streams that do not follow each other, and queues at high
// load whose waits agree with their formula. The statistical checks have fixed seeds, so they pass or fail always.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Stochastics.Streams;

static class GeneratorTests
{
    public static void All(Action<string, Action> run, Action<bool, string> check)
    {
        run("the generator gives the published values", () => Published(check));
        run("draws are uniform, integers cover their range", () => Uniform(check));
        run("a draw does not depend on the hundred before it", () => Lags(check));
        run("streams are independent, across names and across seeds", () => Streams(check));
        run("queues at high load wait what their formulas say", () => Queues(check));
    }

    static void Published(Action<bool, string> check)
    {
        var x = new DefaultRandomEngine(1, 2, 3, 4);
        check(Enumerable.Range(0, 10).Select(_ => x.NextBits()).SequenceEqual(new ulong[] { 11520, 0, 1509978240, 1215971899390074240, 1216172134540287360,
            607988272756665600, 16172922978634559625, 8476171486693032832, 10595114339597558777, 2904607092377533576 }), "xoshiro256** from the state 1, 2, 3, 4");
        ulong s = 1234567;
        check(Enumerable.Range(0, 5).Select(_ => DefaultRandomEngine.SplitMix64(ref s)).SequenceEqual(new ulong[] { 6457827717110365317, 3203168211198807973,
            9817491932198370423, 4593380528125082431, 16408922859458223821 }), "SplitMix64 from 1234567");
        // seed to numbers, cross-checked with an independent Python implementation
        var e = new DefaultRandomEngine(42);
        check(Enumerable.Range(0, 3).Select(_ => e.NextBits()).SequenceEqual(new ulong[] { 1546998764402558742, 6990951692964543102, 12544586762248559009 }), "the first draws of the seed 42");
        e.NextStandardNormal();
        e.SetSeed(42);
        check(e.NextBits() == 1546998764402558742UL, "SetSeed starts the seed again");
        check(new DefaultRandomEngine(-7).NextBits() != new DefaultRandomEngine(7).NextBits(), "a seed and its negative differ");
    }

    // chi-square over equal classes, as standard deviations from its mean
    static double ChiSquareZ(long[] counts)
    {
        double expected = counts.Sum() / (double)counts.Length, chi = counts.Sum(c => (c - expected) * (c - expected) / expected);
        return (chi - (counts.Length - 1)) / Math.Sqrt(2.0 * (counts.Length - 1));
    }

    static void Uniform(Action<bool, string> check)
    {
        var e = new DefaultRandomEngine(1);
        var one = new long[1000]; var pairs = new long[10000];
        bool inside = true;
        for (int i = 0; i < 5000000; i++)
        {
            double a = e.NextDouble(), b = e.NextDouble();
            inside &= a >= 0 && a < 1 && b >= 0 && b < 1;
            one[(int)(a * 1000)]++; pairs[(int)(a * 100) * 100 + (int)(b * 100)]++;
        }
        check(inside, "every draw in [0, 1)");
        check(Math.Abs(ChiSquareZ(one)) < 5, $"uniform over 1000 classes (z = {ChiSquareZ(one):F2})");
        check(Math.Abs(ChiSquareZ(pairs)) < 5, $"successive pairs uniform over 100 x 100 (z = {ChiSquareZ(pairs):F2})");

        var die = new long[7];
        for (int i = 0; i < 700000; i++) die[e.NextInt(-3, 4) + 3]++;
        check(Math.Abs(ChiSquareZ(die)) < 5, $"integers from -3 to 3 equally likely (z = {ChiSquareZ(die):F2})");
        check(e.NextInt(5, 5) == 5 && e.NextInt(5, 6) == 5, "a range of one value");
        bool low = false, high = false;
        for (int i = 0; i < 100; i++) { int v = e.NextInt(int.MinValue, int.MaxValue); low |= v < 0; high |= v > 0; }
        check(low && high, "the whole range of integers");
        bool refused = false;
        try { e.NextInt(2, 1); } catch (ArgumentOutOfRangeException) { refused = true; }
        check(refused, "a range upside down is refused");
    }

    static double Correlation(Func<int, double> x, Func<int, double> y, int n)
    {
        double s = 0;
        for (int i = 0; i < n; i++) s += (x(i) - 0.5) * (y(i) - 0.5);
        return s / n * 12;
    }

    // the pairs of lags (i, j) up to 100 for which draw n is draw n-i minus draw n-j, whole turns apart: none in a sound
    // generator, and (55, 34) in System.Random with a seed, whose draws are uncorrelated two by two all the same
    static List<(int, int)> Differences(double[] x)
    {
        var found = new List<(int, int)>();
        for (int i = 1; i <= 100; i++)
            for (int j = 1; j <= 100; j++)
            {
                if (i == j) continue;
                int hits = 0;
                for (int n = 100; n < 400; n++)
                {
                    double d = x[n] - x[n - i] + x[n - j];
                    if (Math.Abs(d - Math.Round(d)) < 1e-6) hits++;
                }
                if (hits > 10) found.Add((i, j));
            }
        return found;
    }

    static void Lags(Action<bool, string> check)
    {
        const int n = 1000000;
        var e = new DefaultRandomEngine(2);
        var x = new double[n + 100];
        for (int i = 0; i < x.Length; i++) x[i] = e.NextDouble();
        double worst = 0; int at = 0;
        for (int lag = 1; lag <= 100; lag++)
        {
            double z = Math.Abs(Correlation(i => x[i], i => x[i + lag], n)) * Math.Sqrt(n);
            if (z > worst) { worst = z; at = lag; }
        }
        check(worst < 5, $"no correlation at any lag up to 100 (worst z = {worst:F2}, lag {at})");
        check(Differences(x).Count == 0, "no draw is the difference of two earlier ones");
        var net = new Random(2);
        var old = Differences(Enumerable.Range(0, 400).Select(_ => net.NextDouble()).ToArray());
        check(old.Count == 1 && old[0] == (55, 34), "the check does find that relation in System.Random");
    }

    static void Streams(Action<bool, string> check)
    {
        const int streams = 60, n = 20000;
        double Worst(Func<int, IRandomEngine> make)
        {
            var x = Enumerable.Range(0, streams).Select(k => { var e = make(k); return Enumerable.Range(0, n).Select(_ => e.NextDouble()).ToArray(); }).ToArray();
            double worst = 0;
            for (int a = 0; a < streams; a++)
                for (int b = a + 1; b < streams; b++)
                    worst = Math.Max(worst, Math.Abs(Correlation(i => x[a][i], i => x[b][i], n)) * Math.Sqrt(n));
            return worst;
        }
        var clock = new SimClock(1);
        double names = Worst(k => clock.Context.CreateRandomStream("Machine" + k, "delay"));
        double seeds = Worst(k => new SimClock(k + 1).Context.CreateRandomStream("Machine", "delay"));
        double plain = Worst(k => new DefaultRandomEngine(k));   // what the optimiser and the designs of a study use
        check(names < 5.5, $"streams of similar names (worst z = {names:F2})");
        check(seeds < 5.5, $"one stream under successive model seeds (worst z = {seeds:F2})");
        check(plain < 5.5, $"engines of successive seeds (worst z = {plain:F2})");

        var first = new long[100];
        for (int s = 0; s < 200000; s++) first[(int)(new DefaultRandomEngine(SimContext.DeriveStreamSeed(s, "Src/interArrival")).NextDouble() * 100)]++;
        check(Math.Abs(ChiSquareZ(first)) < 5, $"the first draw over the model seeds is uniform (z = {ChiSquareZ(first):F2})");

        var starts = new HashSet<ulong>();
        for (int s = 1; s <= 1000; s++) for (int k = 0; k < 500; k++) starts.Add(SimContext.DeriveStreamSeed(s, "Machine" + k + "/delay"));
        check(starts.Count == 500000, $"500 000 streams, {starts.Count} different starts");
    }

    // mean wait in queue of a single server with Poisson arrivals, by Lindley's recursion, on 16 pairs of streams
    static (double mean, double error) Wait(double load, bool randomService)
    {
        const int runs = 16, customers = 6000000;
        var means = new double[runs];
        Parallel.For(0, runs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, r =>
        {
            var arrivals = new DefaultRandomEngine(SimContext.DeriveStreamSeed(r + 1, "Src/interArrival"));
            var service = new DefaultRandomEngine(SimContext.DeriveStreamSeed(r + 1, "Lathe/delay"));
            double w = 0, sum = 0;
            for (int i = -100000; i < customers; i++)
            {
                if (i >= 0) sum += w;
                double s = randomService ? -Math.Log(1 - service.NextDouble()) : 1;
                w = Math.Max(0, w + s + Math.Log(1 - arrivals.NextDouble()) / load);
            }
            means[r] = sum / customers;
        });
        double mean = means.Average();
        return (mean, Math.Sqrt(means.Sum(m => (m - mean) * (m - mean)) / (runs - 1) / runs));
    }

    static void Queues(Action<bool, string> check)
    {
        foreach (var (load, random) in new[] { (0.8, false), (0.95, false), (0.9, true) })
        {
            double theory = load / (1 - load) * (random ? 1 : 0.5);
            var (mean, error) = Wait(load, random);
            string what = $"{(random ? "exponential" : "constant")} service at a load of {load}: wait {mean:F4}, formula {theory:F4} (standard error {error:F4})";
            check(Math.Abs(mean - theory) < 4 * error, what);
            check(error < 0.004 * theory, "precise enough to tell - " + what);
        }
    }
}
