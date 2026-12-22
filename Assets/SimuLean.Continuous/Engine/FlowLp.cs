using System;
using System.Collections.Generic;

namespace SimuLean.Continuous
{
    /// <summary>The sense of a row of a <see cref="FlowLp"/>.</summary>
    internal enum LpSense { AtMost, Equal, AtLeast }

    /// <summary>A linear constraint Σ a_j·x_j (sense) b over the variables of a <see cref="FlowLp"/>.</summary>
    internal sealed class LpRow
    {
        public readonly Dictionary<int, double> A = new Dictionary<int, double>();
        public LpSense Sense;
        public double B;

        public LpRow(LpSense sense, double b) { Sense = sense; B = b; }

        /// <summary>Adds <paramref name="k"/> to the coefficient of variable <paramref name="j"/>.</summary>
        public LpRow Add(int j, double k)
        {
            A.TryGetValue(j, out double had);
            A[j] = had + k;
            return this;
        }
    }

    /// <summary>What a <see cref="FlowLp.Maximise"/> found.</summary>
    internal enum LpStatus { Optimal, Unbounded, Infeasible }

    /// <summary>
    /// A small dense linear programme of non-negative variables, solved by the two-phase simplex method on a full tableau
    /// with Bland's rule (no cycling on the degenerate rows a flow network is full of). Written for the flow solver's few
    /// dozen variables (no numerics library in the engine). A <b>lexicographic</b> sequence of objectives is solved by
    /// <see cref="RestrictToOptimalFace"/>: after an optimum, every column whose reduced cost is negative is fixed at 0 —
    /// exactly the set of solutions that keep that optimum — and the next objective starts from the same basis, so no
    /// tolerance is put on an earlier objective. <see cref="FaceRows"/> writes that face as rows, for a programme that
    /// needs rows of its own on top of it.
    /// </summary>
    internal sealed class FlowLp
    {
        private const double PivotEps = 1e-11;
        private const double CostEps = 1e-10;
        private const int MaxPivots = 100000;

        private readonly int n;               // structural variables
        private readonly int cols;            // every column (structural, slack / surplus, artificial)
        private readonly double[][] t;        // rows of the tableau; the last entry is the right-hand side
        private readonly int[] basis;
        private readonly bool[] deleted;      // columns fixed at 0 (artificials after phase 1, the optimal faces)
        private readonly bool[] artificial;
        private readonly List<LpRow> rows;    // as given (normalised to b ≥ 0)
        private readonly int[] slackOf;       // each row's slack / surplus column (−1: an equality)

        /// <summary>How many structural variables it has.</summary>
        public int Variables => n;

        /// <summary>The column of the last unbounded direction and its ray over the structural variables.</summary>
        public double[] Ray { get; private set; }

        /// <summary>Builds the programme of <paramref name="variables"/> non-negative variables under <paramref name="constraints"/>
        /// and finds a feasible basis (phase 1).</summary>
        public FlowLp(int variables, IEnumerable<LpRow> constraints)
        {
            n = variables;
            rows = new List<LpRow>();
            foreach (var r in constraints)
            {
                if (r.B >= 0) { rows.Add(r); continue; }
                var neg = new LpRow(r.Sense == LpSense.AtMost ? LpSense.AtLeast : r.Sense == LpSense.AtLeast ? LpSense.AtMost : LpSense.Equal, -r.B);
                foreach (var kv in r.A) neg.A[kv.Key] = -kv.Value;
                rows.Add(neg);
            }
            int m = rows.Count;
            int extra = 0, arts = 0;
            foreach (var r in rows)
            {
                if (r.Sense != LpSense.Equal) extra++;
                if (r.Sense != LpSense.AtMost) arts++;
            }
            cols = n + extra + arts;
            t = new double[m][];
            basis = new int[m];
            deleted = new bool[cols];
            artificial = new bool[cols];
            slackOf = new int[m];
            int s = n, a = n + extra;
            for (int i = 0; i < m; i++)
            {
                var r = rows[i];
                var row = new double[cols + 1];
                foreach (var kv in r.A) row[kv.Key] += kv.Value;
                row[cols] = r.B;
                slackOf[i] = -1;
                if (r.Sense == LpSense.AtMost) { row[s] = 1; slackOf[i] = s; basis[i] = s++; }
                else
                {
                    if (r.Sense == LpSense.AtLeast) { row[s] = -1; slackOf[i] = s++; }
                    row[a] = 1; artificial[a] = true; basis[i] = a++;
                }
                t[i] = row;
            }
            if (arts == 0) return;
            // phase 1: drive the artificials to 0
            var c1 = new double[cols];
            for (int j = 0; j < cols; j++) if (artificial[j]) c1[j] = -1;
            if (Optimise(c1) != LpStatus.Optimal || Objective(c1) < -1e-9 * Math.Max(1, MaxRhs()))
                throw new InvalidOperationException("the flow network's constraints have no solution.");
            for (int i = 0; i < m; i++)
            {
                if (!artificial[basis[i]]) continue;
                for (int j = 0; j < cols; j++)
                    if (!artificial[j] && !deleted[j] && Math.Abs(t[i][j]) > PivotEps) { Pivot(i, j); break; }
                // a row left with its artificial basic is redundant: the artificial stays at 0
            }
            for (int j = 0; j < cols; j++) if (artificial[j]) deleted[j] = true;
        }

        private double MaxRhs()
        {
            double best = 0;
            foreach (var row in t) best = Math.Max(best, Math.Abs(row[cols]));
            return best;
        }

        /// <summary>Maximises Σ c_j·x_j over the structural variables (from the current basis).</summary>
        public LpStatus Maximise(IReadOnlyDictionary<int, double> objective)
        {
            var c = new double[cols];
            foreach (var kv in objective) c[kv.Key] += kv.Value;
            lastObjective = c;
            return Optimise(c);
        }

        private double[] lastObjective;

        /// <summary>The value of the last objective at the current basis.</summary>
        public double Value() => Objective(lastObjective);

        /// <summary>Fixes at 0 every column whose reduced cost for the last objective is negative: what is left are the
        /// solutions with the same optimum (the next objective is maximised among them).</summary>
        public void RestrictToOptimalFace()
        {
            var c = lastObjective;
            var isBasic = new bool[cols];
            foreach (int b in basis) isBasic[b] = true;
            for (int j = 0; j < cols; j++)
                if (!deleted[j] && !isBasic[j] && Reduced(c, j) < -CostEps) deleted[j] = true;
        }

        /// <summary>The value of structural variable <paramref name="j"/> at the current basis.</summary>
        public double X(int j)
        {
            for (int i = 0; i < basis.Length; i++) if (basis[i] == j) return Math.Max(0, t[i][cols]);
            return 0;
        }

        /// <summary>The rows as given with the current face on them: a row whose slack is fixed at 0 is an equality, and a
        /// structural variable fixed at 0 a row of its own.</summary>
        public List<LpRow> FaceRows()
        {
            var result = new List<LpRow>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var copy = new LpRow(slackOf[i] >= 0 && deleted[slackOf[i]] ? LpSense.Equal : r.Sense, r.B);
                foreach (var kv in r.A) copy.A[kv.Key] = kv.Value;
                result.Add(copy);
            }
            for (int j = 0; j < n; j++) if (deleted[j]) result.Add(new LpRow(LpSense.AtMost, 0).Add(j, 1));
            return result;
        }

        private double Objective(double[] c)
        {
            double z = 0;
            for (int i = 0; i < basis.Length; i++) z += c[basis[i]] * t[i][cols];
            return z;
        }

        private double Reduced(double[] c, int j)
        {
            double d = c[j];
            for (int i = 0; i < basis.Length; i++) { double cb = c[basis[i]]; if (cb != 0) d -= cb * t[i][j]; }
            return d;
        }

        private LpStatus Optimise(double[] c)
        {
            Ray = null;
            for (int pivots = 0; ; pivots++)
            {
                if (pivots > MaxPivots) throw new InvalidOperationException("the flow solver's linear programme did not converge.");
                // Bland: the first column that improves, the first row of the smallest ratio
                int enter = -1;
                var isBasic = new bool[cols];
                foreach (int b in basis) isBasic[b] = true;
                for (int j = 0; j < cols; j++)
                    if (!deleted[j] && !isBasic[j] && Reduced(c, j) > CostEps) { enter = j; break; }
                if (enter < 0) return LpStatus.Optimal;
                int leave = -1;
                double best = double.PositiveInfinity;
                for (int i = 0; i < basis.Length; i++)
                {
                    double a = t[i][enter];
                    if (a <= PivotEps) continue;
                    double ratio = Math.Max(0, t[i][cols]) / a;
                    if (leave < 0 || ratio < best - 1e-15 * Math.Max(1, best) || (ratio <= best + 1e-15 * Math.Max(1, best) && basis[i] < basis[leave]))
                    { best = ratio; leave = i; }
                }
                if (leave < 0)
                {
                    var ray = new double[n];
                    if (enter < n) ray[enter] = 1;
                    for (int i = 0; i < basis.Length; i++) if (basis[i] < n) ray[basis[i]] = -t[i][enter];
                    Ray = ray;
                    return LpStatus.Unbounded;
                }
                Pivot(leave, enter);
            }
        }

        private void Pivot(int r, int j)
        {
            var pr = t[r];
            double p = pr[j];
            for (int k = 0; k <= cols; k++) pr[k] /= p;
            pr[j] = 1;
            for (int i = 0; i < t.Length; i++)
            {
                if (i == r) continue;
                var row = t[i];
                double f = row[j];
                if (f == 0) continue;
                for (int k = 0; k <= cols; k++) row[k] -= f * pr[k];
                row[j] = 0;
            }
            basis[r] = j;
        }
    }
}
