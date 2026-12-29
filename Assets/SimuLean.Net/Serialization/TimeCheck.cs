using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Expressions;
using SimuLean.Stochastics;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The times a model gives that cannot be, or that it reads as another: every sampler of a model is a time (a process, a
    /// gap between arrivals, a repair…), and one below 0 counts as 0. A time typed below 0 fails the build; a distribution
    /// that gives some below 0 warns with their share. A formula is judged when it is evaluated
    /// (<see cref="ExpressionSampler"/>).
    /// </summary>
    internal static class TimeCheck
    {
        /// <summary>The share of a Normal's draws below 0 from which it is told: a tail smaller than this moves its mean by
        /// well under a hundredth of its deviation.</summary>
        public const double ToldShare = 0.01;

        public static void Check(SamplerSettings s, IRandomSampler sampler, string owner, string field, SimClock clock)
        {
            if (s == null) return;
            double share = 0;   // of its draws, below 0
            switch (s.StrategyType)
            {
                case null: case "": case "Constant":
                    if (s.ConstantValue < 0) share = 1;
                    break;
                case "Expression":
                    if ((sampler as ExpressionSampler)?.Expression.ConstantNumber < 0) share = 1;
                    break;
                case "ExponentialMean":
                    if (s.ExponentialMean < 0) share = 1;
                    break;
                case "Normal":
                {
                    double mean = s.NormalMean ?? 5.0, sd = s.NormalStdDev ?? 1.0;
                    if (mean < 0) share = 1;   // whatever its deviation: no time has a mean below 0
                    else if (sd > 0) share = SimuLean.Stochastics.Probability.NormalCdf(0, mean, sd);
                    if (share <= ToldShare) return;
                    break;
                }
                case "Uniform":
                    share = Below(s.UniformMin ?? 3.0, s.UniformMax ?? 7.0);
                    break;
                case "DiscreteUniform":
                {
                    int lo = s.DiscreteUniformMin ?? 3, hi = s.DiscreteUniformMax ?? 7;
                    share = lo >= 0 ? 0 : hi < 0 ? 1 : -(double)lo / ((double)hi - lo + 1);
                    break;
                }
                case "Triangular":
                {
                    double a = s.TriangularMin ?? 3.0, m = s.TriangularMode ?? 5.0, b = s.TriangularMax ?? 8.0;
                    share = a >= 0 ? 0 : b <= 0 ? 1 : m >= 0 ? a * a / ((b - a) * (m - a)) : 1 - b * b / ((b - a) * (b - m));
                    break;
                }
                case "Discrete":
                    foreach (double v in s.DiscreteValues ?? Array.Empty<double>()) if (v < 0) share = 1;   // a value typed below 0
                    break;
            }
            if (share <= 0) return;
            string what = $"'{owner}': its {field} ({SamplerSpec.Format(s)})";
            if (share >= 1) throw new FormatException($"{what} gives a time below 0. Give 0 or more.");
            Tell(clock, $"[SimuLean] {what} is below 0 in {Percent(share)} of its draws, which count as 0, so its mean is higher than " +
                        "the one given. Use a distribution that starts at 0 (LogNormal, Gamma), or say it as a formula: max(0, …).");
        }

        private static double Below(double lo, double hi) => lo >= 0 ? 0 : hi <= 0 ? 1 : -lo / (hi - lo);

        private static string Percent(double share) => (100 * share).ToString(share < 0.1 ? "0.0" : "0", CultureInfo.InvariantCulture) + " %";

        // several servers share one setting: told once
        private static void Tell(SimClock clock, string message)
        {
            if (clock == null) return;
            foreach (string told in clock.Context.ModelWarnings) if (told == message) return;
            clock.Context.Warn(message);
        }
    }
}
