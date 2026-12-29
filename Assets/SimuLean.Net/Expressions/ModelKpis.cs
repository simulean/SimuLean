using System;
using System.Collections.Generic;
namespace SimuLean.Expressions
{
    /// <summary>
    /// A model's own KPIs (<see cref="SimuLean.Serialization.SimulationConfig.Kpis"/>): <c>name = expression</c> records
    /// over the run's statistics — <c>stat('Line', 'state:BREAKDOWN')</c>, <c>team('Ops', 'utilization')</c>, <c>list(…)</c>,
    /// <c>table(…)</c>, <c>now()</c>, <c>observed()</c> (the time those statistics cover: since the warm-up) — and the KPIs defined before them by name (<c>oee = availability * performance *
    /// quality</c>). They read the statistics the run keeps (the link layer's and the trackers'); they compute nothing new.
    /// Evaluated whenever the results are captured (<see cref="SimuLean.Results.RunResults.Capture"/>: at the end, and by a live dashboard)
    /// and stored in the model's results as <c>kpi:name</c>, so a study, a chart or an export reads them as any statistic.
    /// The names they read are checked when the model is built.
    /// </summary>
    public sealed class ModelKpis : SimuLean.Results.IModelKpis
    {
        private readonly string[] names;
        private readonly Expression[] expressions;
        private readonly Func<double> warmup;

        private ModelKpis(string[] names, Expression[] expressions, Func<double> warmup)
        { this.names = names; this.expressions = expressions; this.warmup = warmup; }

        /// <summary>The KPI names, in order.</summary>
        public IReadOnlyList<string> Names => names;

        /// <summary>The KPIs of the records (null when there is none); a record that is not <c>name = expression</c>, a
        /// name used twice or an expression that does not parse fails, naming it. <paramref name="warmup"/>: the run's warm-up
        /// time, which <c>observed()</c> leaves out (none = 0).</summary>
        public static ModelKpis Parse(IEnumerable<string> records, Func<double> warmup = null)
        {
            if (records == null) return null;
            var n = new List<string>();
            var e = new List<Expression>();
            foreach (string raw in records)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                int eq = raw.IndexOf('=');
                if (eq <= 0 || (eq + 1 < raw.Length && raw[eq + 1] == '='))
                    throw new FormatException($"Model KPI '{raw}' is not 'name = expression' (e.g. oee = availability * performance).");
                string name = raw.Substring(0, eq).Trim();
                string text = raw.Substring(eq + 1).Trim();
                if (name.Length == 0 || text.Length == 0)
                    throw new FormatException($"Model KPI '{raw}' is not 'name = expression'.");
                if (n.Contains(name)) throw new FormatException($"Model KPI '{name}' is defined twice.");
                Expression parsed;
                try { parsed = Expression.Parse(text, ExpressionContext.Kpi, "model KPIs", "kpi:" + name); }
                catch (FormatException x) { throw new FormatException($"Model KPI '{name}': {x.Message}", x); }
                foreach (string r in parsed.References)
                    if (!n.Contains(r))
                        throw new FormatException($"Model KPI '{name}' reads '{r}', which is no KPI defined before it" +
                                                  (n.Count > 0 ? $" ({string.Join(", ", n)})" : "") + ".");
                n.Add(name);
                e.Add(parsed);
            }
            return n.Count == 0 ? null : new ModelKpis(n.ToArray(), e.ToArray(), warmup);
        }

        /// <summary>Evaluates every KPI in order on <paramref name="model"/> now and reports each one (<c>set(name,
        /// value)</c>); a KPI that cannot be computed now (a division by zero, a statistic not there yet) is NaN.</summary>
        public void Evaluate(SimContext model, Action<string, double> set)
        {
            var scope = new Scope(model, warmup?.Invoke() ?? 0);
            for (int i = 0; i < names.Length; i++)
            {
                double v;
                try { v = expressions[i].Number(scope); }
                catch (InvalidOperationException) { v = double.NaN; }
                scope.Values[names[i]] = v;
                set(names[i], v);
            }
        }

        // the run's model and the KPIs computed so far (a bare name)
        private sealed class Scope : IExpressionScope, IModelScope, IDataScope, IObservedScope
        {
            public readonly Dictionary<string, double> Values = new Dictionary<string, double>(StringComparer.Ordinal);
            private readonly double warmup;
            public Scope(SimContext model, double warmup) { Model = model; this.warmup = warmup; }
            public SimContext Model { get; }
            public Item ReadItem => null;
            public SimuLean.Data.ModelData Data => Model?.Data;
            public double Now => Model?.Clock?.GetSimulationTime() ?? 0;
            // as the results' observed time: a warm-up not over yet has reset nothing
            public double Observed => warmup > 0 && warmup <= Now ? Now - warmup : Now;
            public ExprValue Get(string root, string name)
                => root == null && Values.TryGetValue(name, out double v) ? ExprValue.Of(v) : ExprValue.None;
        }
    }
}
