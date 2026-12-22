using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Stochastics.Streams;

namespace SimuLean.Optimization
{
    /// <summary>
    /// How a study picks its scenarios from its factors when the full factorial multiplies too much
    /// (<see cref="Study.Design"/>; none = every combination):
    /// <list type="bullet">
    /// <item><b>fractional</b> (<c>fractional</c>, <c>fractional:III</c> / <c>IV</c> / <c>V</c>; default IV) — a regular
    /// two-level fractional factorial 2^(k−p) for screening: every factor has exactly two levels; the smallest design of
    /// at least that resolution (III: main effects clear of each other; IV: also clear of two-factor interactions; V:
    /// two-factor interactions clear of each other). Its generators are chosen by search: the highest resolution, then the
    /// fewest shortest words (minimum aberration among the candidates searched; a large k searches greedily).</item>
    /// <item><b>Latin hypercube</b> (<c>lhs:n</c>) — n scenarios over numeric ranges: every factor has two levels, its
    /// minimum and maximum; each factor's range is cut into n equal strata and every stratum is used once (its midpoint),
    /// the strata paired at random from the study's seed. A factor whose bounds are both integers takes integer values.</item>
    /// </list>
    /// The size is known before anything is enumerated (<see cref="Count"/>), so the study limits refuse a design as they
    /// refuse a factorial.
    /// </summary>
    public sealed class StudyDesign
    {
        public enum DesignKind { Fractional, LatinHypercube }

        public DesignKind Kind { get; private set; }
        /// <summary>A fractional design's minimum resolution (3, 4 or 5).</summary>
        public int Resolution { get; private set; }
        /// <summary>A Latin hypercube's scenarios.</summary>
        public int Samples { get; private set; }

        /// <summary>Most factors a fractional design takes (its words are bit masks; the search is bounded).</summary>
        public const int MaxFractionalFactors = 30;
        /// <summary>Generator combinations searched exhaustively; above, generators are chosen one at a time.</summary>
        private const long ExhaustiveLimit = 200000;

        public static StudyDesign Fractional(int resolution = 4)
        {
            if (resolution < 3 || resolution > 5) throw new ArgumentException($"design: resolution {resolution} — III, IV or V.");
            return new StudyDesign { Kind = DesignKind.Fractional, Resolution = resolution };
        }

        public static StudyDesign LatinHypercube(int samples)
        {
            if (samples < 2) throw new ArgumentException($"design: lhs:{samples} — a Latin hypercube has 2 scenarios or more.");
            return new StudyDesign { Kind = DesignKind.LatinHypercube, Samples = samples };
        }

        /// <summary>The design a study argument names: empty or <c>full</c> = none (the full factorial), <c>fractional</c>,
        /// <c>fractional:III|IV|V</c> (or 3 / 4 / 5), <c>lhs:n</c>.</summary>
        public static StudyDesign Parse(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0 || t.Equals("full", StringComparison.OrdinalIgnoreCase)) return null;
            string kind = t, arg = "";
            int colon = t.IndexOf(':');
            if (colon >= 0) { kind = t.Substring(0, colon).Trim(); arg = t.Substring(colon + 1).Trim(); }
            if (kind.Equals("fractional", StringComparison.OrdinalIgnoreCase))
            {
                if (arg.Length == 0) return Fractional();
                switch (arg.ToUpperInvariant())
                {
                    case "III": case "3": return Fractional(3);
                    case "IV": case "4": return Fractional(4);
                    case "V": case "5": return Fractional(5);
                }
                throw new ArgumentException($"design: '{t}' — a fractional design's resolution is III, IV or V.");
            }
            if (kind.Equals("lhs", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return LatinHypercube(n);
                throw new ArgumentException($"design: '{t}' — a Latin hypercube gives its scenarios, lhs:20.");
            }
            throw new ArgumentException($"design: '{t}' — full (the default), fractional[:III|IV|V] or lhs:n.");
        }

        /// <summary>The design as an argument names it.</summary>
        public override string ToString()
            => Kind == DesignKind.LatinHypercube ? $"lhs:{Samples}" : "fractional:" + Roman(Resolution);

        private static string Roman(int r) => r == 3 ? "III" : r == 4 ? "IV" : r == 5 ? "V" : r.ToString(CultureInfo.InvariantCulture);

        // ── fractional factorial ─────────────────────────────────────────────

        /// <summary>A two-level fractional factorial: <see cref="BaseFactors"/> m run a full factorial, each other factor j
        /// is the product of the base factors in <see cref="Generators"/>[j − m].</summary>
        public sealed class FractionalPlan
        {
            public int Factors, BaseFactors;
            public List<int> Generators = new List<int>();
            /// <summary>The shortest word of the defining relation (int.MaxValue for a full factorial).</summary>
            public int Resolution;
            public int Runs => 1 << BaseFactors;

            /// <summary>Run <paramref name="run"/>'s level of each factor: 0 = its first level, 1 = its second.</summary>
            public int[] Levels(int run)
            {
                var levels = new int[Factors];
                for (int i = 0; i < BaseFactors; i++) levels[i] = (run >> (BaseFactors - 1 - i)) & 1;   // first factor slowest
                for (int j = 0; j < Generators.Count; j++)
                {
                    // the product of ±1 levels: + when the generator's base factors have an even number at their low level
                    int low = 0;
                    for (int i = 0; i < BaseFactors; i++) if ((Generators[j] >> i & 1) == 1 && levels[i] == 0) low++;
                    levels[BaseFactors + j] = low % 2 == 0 ? 1 : 0;
                }
                return levels;
            }

            /// <summary>The generators as letters (A, B, … for the factors in order): E = ABCD.</summary>
            public List<string> GeneratorText()
            {
                var text = new List<string>();
                for (int j = 0; j < Generators.Count; j++)
                {
                    string word = string.Concat(Enumerable.Range(0, BaseFactors).Where(i => (Generators[j] >> i & 1) == 1).Select(Letter));
                    text.Add($"{Letter(BaseFactors + j)} = {word}");
                }
                return text;
            }

            private static string Letter(int i) => i < 26 ? ((char)('A' + i)).ToString() : "X" + (i + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The smallest fractional factorial of <paramref name="factors"/> two-level factors with at least
        /// <paramref name="resolution"/> (the full factorial when no fraction reaches it).</summary>
        public static FractionalPlan FractionalPlanOf(int factors, int resolution)
        {
            if (factors < 1) throw new ArgumentException("design: a fractional design needs factors.");
            if (factors > MaxFractionalFactors) throw new ArgumentException($"design: {factors} factors — a fractional design takes at most {MaxFractionalFactors}.");
            int m = 1;
            while ((1 << m) < factors + 1) m++;   // a resolution III design needs at least k + 1 runs
            for (; m < factors; m++)
            {
                var plan = BestGenerators(factors, m);
                if (plan != null && plan.Resolution >= resolution) return plan;
            }
            return new FractionalPlan { Factors = factors, BaseFactors = factors, Resolution = int.MaxValue };
        }

        // the generators of k − m added factors over m base factors: the highest resolution, then the fewest shortest words
        private static FractionalPlan BestGenerators(int k, int m)
        {
            int p = k - m;
            var candidates = Enumerable.Range(1, (1 << m) - 1).Where(s => PopCount(s) >= 2)
                                       .OrderByDescending(PopCount).ThenBy(s => s).ToList();
            if (candidates.Count < p) return null;   // not enough distinct interactions: no design of this size
            (int resolution, int shortest) Score(List<int> gens)
            {
                int res = int.MaxValue, count = 0;
                for (int combo = 1; combo < 1 << gens.Count; combo++)
                {
                    int word = 0;
                    for (int j = 0; j < gens.Count; j++)
                        if ((combo >> j & 1) == 1) word ^= gens[j] | (1 << (m + j));
                    int len = PopCount(word);
                    if (len < res) { res = len; count = 1; }
                    else if (len == res) count++;
                }
                return (res, count);
            }
            bool Better((int r, int c) a, (int r, int c) b) => a.r > b.r || (a.r == b.r && a.c < b.c);

            List<int> best = null; (int r, int c) bestScore = (0, int.MaxValue);
            if (Choose(candidates.Count, p) <= ExhaustiveLimit)
            {
                var pick = new int[p];
                void Walk(int from, int depth)
                {
                    if (depth == p)
                    {
                        var gens = pick.Select(i => candidates[i]).ToList();
                        var score = Score(gens);
                        if (best == null || Better(score, bestScore)) { best = gens; bestScore = score; }
                        return;
                    }
                    for (int i = from; i <= candidates.Count - (p - depth); i++) { pick[depth] = i; Walk(i + 1, depth + 1); }
                }
                Walk(0, 0);
            }
            else
            {
                best = new List<int>();
                for (int j = 0; j < p; j++)
                {
                    int chosen = -1; (int r, int c) chosenScore = (0, int.MaxValue);
                    foreach (int s in candidates)
                    {
                        if (best.Contains(s)) continue;
                        var trial = new List<int>(best) { s };
                        var score = Score(trial);
                        if (chosen < 0 || Better(score, chosenScore)) { chosen = s; chosenScore = score; }
                    }
                    best.Add(chosen);
                    bestScore = chosenScore;
                }
            }
            return new FractionalPlan { Factors = k, BaseFactors = m, Generators = best, Resolution = bestScore.r };
        }

        private static long Choose(int n, int r)
        {
            long c = 1;
            for (int i = 1; i <= r; i++) { c = c * (n - r + i) / i; if (c > ExhaustiveLimit) return c; }
            return c;
        }

        private static int PopCount(int x) { int n = 0; while (x != 0) { x &= x - 1; n++; } return n; }

        // ── the scenarios ────────────────────────────────────────────────────

        /// <summary>Scenarios the design gives for <paramref name="factors"/> factors (counted, not enumerated).</summary>
        public long Count(int factors)
            => Kind == DesignKind.LatinHypercube ? Samples : factors == 0 ? 1 : FractionalPlanOf(factors, Resolution).Runs;

        /// <summary>Why the factors cannot take this design, or null: a fractional design needs two levels per factor, a
        /// Latin hypercube two numbers (its range) per factor.</summary>
        public string Problem(IReadOnlyList<(string label, List<string> levels)> factors)
        {
            if (factors.Count == 0) return $"design {this}: the study has no factors.";
            foreach (var (label, levels) in factors)
            {
                if (levels.Count != 2)
                    return Kind == DesignKind.LatinHypercube
                        ? $"design {this}: factor '{label}' has {levels.Count} levels — a Latin hypercube factor gives its range, min|max."
                        : $"design {this}: factor '{label}' has {levels.Count} levels — a fractional factorial needs two levels per factor.";
                if (Kind == DesignKind.LatinHypercube && levels.Any(v => !TryNumber(v, out _)))
                    return $"design {this}: factor '{label}' range '{string.Join("|", levels)}' is not numeric.";
            }
            return null;
        }

        /// <summary>The design's scenarios as one level value per factor, in factor order.</summary>
        public IEnumerable<string[]> Rows(IReadOnlyList<(string label, List<string> levels)> factors, int seed)
        {
            string problem = Problem(factors);
            if (problem != null) throw new ArgumentException(problem);
            if (Kind == DesignKind.Fractional)
            {
                var plan = FractionalPlanOf(factors.Count, Resolution);
                for (int run = 0; run < plan.Runs; run++)
                {
                    var at = plan.Levels(run);
                    yield return Enumerable.Range(0, factors.Count).Select(i => factors[i].levels[at[i]]).ToArray();
                }
                yield break;
            }
            int n = Samples;
            var random = new DefaultRandomEngine(seed);
            var columns = new List<string[]>();
            foreach (var (_, levels) in factors)
            {
                TryNumber(levels[0], out double a); TryNumber(levels[1], out double b);
                double lo = Math.Min(a, b), hi = Math.Max(a, b);
                bool integer = IsInteger(levels[0]) && IsInteger(levels[1]);
                var strata = Enumerable.Range(0, n).ToArray();
                for (int i = n - 1; i > 0; i--) { int j = random.NextInt(0, i + 1); (strata[i], strata[j]) = (strata[j], strata[i]); }
                columns.Add(strata.Select(s =>
                {
                    double v = lo + (s + 0.5) / n * (hi - lo);
                    return integer ? Math.Round(v, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)
                                   : v.ToString("R", CultureInfo.InvariantCulture);
                }).ToArray());
            }
            for (int r = 0; r < n; r++) yield return columns.Select(c => c[r]).ToArray();
        }

        /// <summary>What the answer's settings say of the design.</summary>
        public Dictionary<string, object> Describe(int factors)
        {
            var d = new Dictionary<string, object> { ["design"] = ToString() };
            if (Kind == DesignKind.Fractional && factors > 0)
            {
                var plan = FractionalPlanOf(factors, Resolution);
                d["runs"] = plan.Runs;
                d["resolution"] = plan.Resolution == int.MaxValue ? "full factorial" : Roman(plan.Resolution);
                if (plan.Generators.Count > 0) d["generators"] = plan.GeneratorText();
            }
            else d["runs"] = Samples;
            return d;
        }

        private static bool TryNumber(string s, out double v)
            => double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        private static bool IsInteger(string s)
            => long.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
    }
}
