using System;
using System.Collections.Generic;

namespace SimuLean.Continuous
{
    /// <summary>
    /// The make-up of a quantity of material by grade (product type, campaign, origin): the share of each grade, summing to 1.
    /// Immutable; grades sorted by ordinal name so equal blends compare and print alike. The empty grade is material with no
    /// grade; <see cref="OffSpec"/> is the name an off-spec item carries.
    /// </summary>
    public sealed class Blend
    {
        /// <summary>The grade written on an item (and read from one) whose material is off-spec.</summary>
        public const string OffSpec = "off-spec";

        internal readonly string[] Grades;
        internal readonly double[] Shares;

        private Blend(string[] grades, double[] shares) { Grades = grades; Shares = shares; }

        /// <summary>Material of one grade.</summary>
        public static Blend Pure(string grade) => new Blend(new[] { grade ?? "" }, new[] { 1.0 });

        /// <summary>The material with no grade.</summary>
        public static readonly Blend None = Pure("");

        /// <summary>The share of <paramref name="grade"/> (0 when absent).</summary>
        public double ShareOf(string grade)
        {
            int i = Array.BinarySearch(Grades, grade ?? "", StringComparer.Ordinal);
            return i >= 0 ? Shares[i] : 0;
        }

        /// <summary>The grade with the largest share (the first by name on a tie).</summary>
        public string Leading
        {
            get
            {
                int best = 0;
                for (int i = 1; i < Shares.Length; i++) if (Shares[i] > Shares[best]) best = i;
                return Grades[best];
            }
        }

        /// <summary>Every grade present, by name.</summary>
        public IReadOnlyList<string> GradeNames => Grades;

        /// <summary>A blend from weights per grade (any scale; non-positive ones dropped). Null when nothing weighs.</summary>
        internal static Blend Of(Dictionary<string, double> weights)
        {
            double sum = 0;
            foreach (var kv in weights) if (kv.Value > 0) sum += kv.Value;
            if (!(sum > 0)) return null;
            var keys = new List<string>();
            foreach (var kv in weights) if (kv.Value > 0) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            var shares = new double[keys.Count];
            for (int i = 0; i < shares.Length; i++) shares[i] = weights[keys[i]] / sum;
            return new Blend(keys.ToArray(), shares);
        }

        /// <summary>Adds <paramref name="quantity"/> of this blend to <paramref name="weights"/>.</summary>
        internal void AddTo(Dictionary<string, double> weights, double quantity)
        {
            for (int i = 0; i < Grades.Length; i++)
            {
                weights.TryGetValue(Grades[i], out double w);
                weights[Grades[i]] = w + Shares[i] * quantity;
            }
        }

        /// <summary><paramref name="qa"/> of <paramref name="a"/> with <paramref name="qb"/> of <paramref name="b"/>.</summary>
        internal static Blend Mix(Blend a, double qa, Blend b, double qb)
        {
            if (a == null || !(qa > 0)) return b ?? a;
            if (b == null || !(qb > 0)) return a;
            if (ReferenceEquals(a, b) || a.SameAs(b)) return a;
            var w = new Dictionary<string, double>(StringComparer.Ordinal);
            a.AddTo(w, qa);
            b.AddTo(w, qb);
            return Of(w) ?? a;
        }

        /// <summary>The mixed holder's closed form: <c>u + (c0 − u)·φ</c> grade by grade (φ from 1 at the start to 0).</summary>
        internal static Blend Toward(Blend c0, Blend u, double phi)
        {
            if (c0 == null) return u;
            if (u == null || c0.SameAs(u)) return c0;
            if (phi <= 0) return u;
            if (phi >= 1) return c0;
            var w = new Dictionary<string, double>(StringComparer.Ordinal);
            u.AddTo(w, 1 - phi);
            c0.AddTo(w, phi);
            return Of(w) ?? u;
        }

        internal bool SameAs(Blend o)
        {
            if (o == null || o.Grades.Length != Grades.Length) return false;
            for (int i = 0; i < Grades.Length; i++)
                if (!string.Equals(Grades[i], o.Grades[i], StringComparison.Ordinal) || Math.Abs(Shares[i] - o.Shares[i]) > 1e-12) return false;
            return true;
        }

        /// <summary>The grade this blend is on spec for with tolerance <paramref name="tolerance"/> (its leading grade, when
        /// its share is at least 1 − tolerance), else null: off-spec.</summary>
        internal string Judge(double tolerance)
        {
            string g = Leading;
            if (g == OffSpec) return null;
            return ShareOf(g) >= 1 - tolerance - SpecSlack ? g : null;
        }

        /// <summary>The slack of a spec judgement: a share this close below the limit is at it (the crossing lands there).</summary>
        internal const double SpecSlack = 1e-12;

        public override string ToString()
        {
            var parts = new string[Grades.Length];
            for (int i = 0; i < parts.Length; i++) parts[i] = (Grades[i].Length == 0 ? "(none)" : Grades[i]) + " " + Shares[i].ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(", ", parts);
        }
    }

    /// <summary>A quantity of material in a holder kept first in, first out: its blend and the grade it is on spec for
    /// (null = off-spec), as the stream that brought it was judged.</summary>
    internal sealed class Lot
    {
        public double Quantity;
        public Blend Blend;
        public string Grade;
        /// <summary>Initial content with no grade given: it takes the grade of the first material that comes in.</summary>
        public bool Adopts;
        public Lot(double quantity, Blend blend, string grade, bool adopts = false) { Quantity = quantity; Blend = blend; Grade = grade; Adopts = adopts; }
    }

    /// <summary>The lots of a first-in-first-out holder (a tank in plug flow, a unit's hold-up).</summary>
    internal sealed class LotQueue
    {
        private readonly List<Lot> lots = new List<Lot>();
        public int Count => lots.Count;
        public Lot Head => lots.Count > 0 ? lots[0] : null;
        public void Clear() => lots.Clear();

        /// <summary>Material in at the tail: joins the last lot when it has the same grade, else a new lot. Initial content
        /// that adopts takes the grade of what comes in first.</summary>
        public void Add(double quantity, Blend blend, string grade)
        {
            if (!(quantity > 0)) return;
            foreach (var l in lots) if (l.Adopts) { l.Blend = blend; l.Grade = grade; l.Adopts = false; }
            var last = lots.Count > 0 ? lots[lots.Count - 1] : null;
            if (last != null && last.Grade == grade)
            {
                last.Blend = Blend.Mix(last.Blend, last.Quantity, blend, quantity);
                last.Quantity += quantity;
            }
            else lots.Add(new Lot(quantity, blend, grade));
        }

        /// <summary>The initial content.</summary>
        public void Initial(double quantity, Blend blend, string grade, bool adopts)
        {
            lots.Clear();
            if (quantity > 0) lots.Add(new Lot(quantity, blend, grade, adopts));
        }

        /// <summary>Takes <paramref name="quantity"/> from the head; the blend of what it took (null when nothing).</summary>
        public Blend Take(double quantity)
        {
            if (!(quantity > 0) || lots.Count == 0) return null;
            var h0 = lots[0];
            if (h0.Quantity >= quantity)
            {
                h0.Quantity -= quantity;
                if (h0.Quantity <= 0) lots.RemoveAt(0);
                return h0.Blend;
            }
            var w = new Dictionary<string, double>(StringComparer.Ordinal);
            while (quantity > 0 && lots.Count > 0)
            {
                var h = lots[0];
                double q = Math.Min(quantity, h.Quantity);
                (h.Blend ?? Blend.None).AddTo(w, q);
                h.Quantity -= q;
                quantity -= q;
                if (h.Quantity <= 0) lots.RemoveAt(0);
            }
            return Blend.Of(w);
        }

        /// <summary>Takes <paramref name="quantity"/> from the head, lot by lot (each with its blend and grade): a transfer at
        /// once keeps the grades of what it moves.</summary>
        public List<Lot> TakeLots(double quantity)
        {
            var taken = new List<Lot>();
            while (quantity > 0 && lots.Count > 0)
            {
                var h = lots[0];
                double q = Math.Min(quantity, h.Quantity);
                if (q > 0) taken.Add(new Lot(q, h.Blend ?? Blend.None, h.Grade));
                h.Quantity -= q;
                quantity -= q;
                if (h.Quantity <= 0) lots.RemoveAt(0);
            }
            if (quantity > 0 && taken.Count > 0) taken[taken.Count - 1].Quantity += quantity;   // the rounding past the lots
            else if (quantity > 0) taken.Add(new Lot(quantity, Blend.None, ""));   // no lots at all: nothing to say of it
            return taken;
        }

        /// <summary>The lots' total set to <paramref name="total"/> (the holder's own content, which the lots follow): the
        /// tail lot takes the rounding; lots of nothing are dropped.</summary>
        public void Match(double total, double eps)
        {
            if (total <= eps) { lots.Clear(); return; }
            lots.RemoveAll(l => l.Quantity <= eps);
            if (lots.Count == 0) return;
            double sum = 0;
            foreach (var l in lots) sum += l.Quantity;
            var last = lots[lots.Count - 1];
            last.Quantity = Math.Max(0, last.Quantity + total - sum);
        }

        /// <summary>Drops the head lot (its end reached the outlet at a crossing below the clock's resolution).</summary>
        public void DropHead() { if (lots.Count > 0) lots.RemoveAt(0); }
    }

    /// <summary>How a <see cref="Tank"/> keeps its grades.</summary>
    public enum Holding
    {
        /// <summary>Agitated: the outlet carries the content's blend, which moves toward the inlet's by the closed form of a
        /// perfectly mixed vessel (exponential at a constant level, a power of the volume ratio otherwise).</summary>
        Mixed,
        /// <summary>Plug flow (a tower, a pipeline): the outlet takes the oldest lot first; a lot's end reaching it is an
        /// event.</summary>
        Fifo,
    }

    /// <summary>The closed forms of a perfectly mixed holder fed at a constant rate and blend.</summary>
    internal static class MixedVessel
    {
        /// <summary>φ after <paramref name="dt"/>: the share of the initial content's make-up still there
        /// (<c>c = u + (c0 − u)·φ</c>) — <c>exp(−qi·dt / V)</c> at a constant volume, <c>(V / V0)^(−qi / (qi − qo))</c> (V at the end)
        /// otherwise; 0 when the holder started empty, 1 when nothing came in.</summary>
        public static double Phi(double v0, double qi, double qo, double dt, double rateEps, double eps)
        {
            if (!(qi * dt > 0)) return 1;
            if (v0 <= eps) return 0;
            double a = qi - qo;
            if (Math.Abs(a) <= rateEps) return Math.Exp(-qi * dt / v0);
            double v1 = v0 + a * dt;
            if (v1 <= eps) return 0;
            return Math.Pow(v1 / v0, -qi / a);
        }

        /// <summary>The time for φ to fall to <paramref name="phi"/> (0 &lt; φ &lt; 1); infinite when it never does.</summary>
        public static double TimeTo(double phi, double v0, double qi, double qo, double rateEps)
        {
            if (!(qi > rateEps) || !(phi > 0 && phi < 1) || !(v0 > 0)) return double.PositiveInfinity;
            double a = qi - qo;
            if (Math.Abs(a) <= rateEps) return -v0 / qi * Math.Log(phi);
            double v = v0 * Math.Pow(phi, -a / qi);   // the volume at which φ is reached
            double t = (v - v0) / a;
            return t > 0 && !double.IsNaN(t) ? t : double.PositiveInfinity;
        }
    }

    /// <summary>A consumable a <see cref="FlowStation"/> uses per unit of what it takes in (steam, a chemical, energy):
    /// reported as <c>consumed:&lt;name&gt;</c>.</summary>
    public sealed class Consumable
    {
        public string Name;
        public double PerUnit;
        public Consumable(string name, double perUnit) { Name = name; PerUnit = perUnit; }
    }
}
