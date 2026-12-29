using System;
using System.Collections.Generic;
using SimuLean.Stochastics.Streams;

namespace SimuLean.Stochastics.Distributions
{
    /// <summary>
    /// A discrete empirical distribution: given values, each with its weight (an observed frequency, a share) — a lot size
    /// of 1, 2 or 5 pieces, a process time of 1.5, 2 or 4 h. One uniform draw per sample, mapped through the cumulative
    /// weights (so a value with weight 0 is never drawn). The values are numbers in any order; the weights need not add
    /// up to 1.
    /// </summary>
    public sealed class EmpiricalDiscreteDistribution : IRandomSampler, IRandomStreamUser, IExpectedValue
    {
        private readonly double[] values;
        private readonly double[] cumulative;   // normalised, last = 1
        private IRandomEngine engine;

        public EmpiricalDiscreteDistribution(IReadOnlyList<double> values, IReadOnlyList<double> weights, IRandomEngine engine = null)
        {
            if (values == null || values.Count == 0)
                throw new ArgumentException("A discrete distribution needs at least one value.");
            if (weights != null && weights.Count != values.Count)
                throw new ArgumentException($"A discrete distribution needs one weight per value ({values.Count} values, {weights.Count} weights).");
            this.values = new double[values.Count];
            cumulative = new double[values.Count];
            double total = 0;
            for (int i = 0; i < values.Count; i++)
            {
                double v = values[i], w = weights != null ? weights[i] : 1.0;
                if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArgumentException($"Discrete distribution: value {i + 1} is not a number.");
                if (double.IsNaN(w) || w < 0 || double.IsInfinity(w))
                    throw new ArgumentException($"Discrete distribution: the weight of {v} must be a non-negative number.");
                this.values[i] = v;
                total += w;
                cumulative[i] = total;
            }
            if (!(total > 0)) throw new ArgumentException("Discrete distribution: the weights add up to 0.");
            for (int i = 0; i < cumulative.Length; i++) cumulative[i] /= total;
            cumulative[cumulative.Length - 1] = 1.0;
            this.engine = engine ?? new UnassignedStreamEngine(nameof(EmpiricalDiscreteDistribution));
        }

        public void SetRandomEngine(IRandomEngine engine) => this.engine = engine ?? throw new ArgumentNullException(nameof(engine));

        /// <summary>The values, in the order given.</summary>
        public IReadOnlyList<double> Values => values;

        /// <summary>The mean (the weighted mean of the values).</summary>
        public double Mean
        {
            get
            {
                double m = 0, prev = 0;
                for (int i = 0; i < values.Length; i++) { m += values[i] * (cumulative[i] - prev); prev = cumulative[i]; }
                return m;
            }
        }

        public double NextValue()
        {
            double u = engine.NextDouble();
            // the first value whose cumulative weight passes u (skips a value of weight 0)
            int lo = 0, hi = cumulative.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (u < cumulative[mid]) hi = mid; else lo = mid + 1;
            }
            return values[lo];
        }
    }
}
