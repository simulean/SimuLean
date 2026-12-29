using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SimuLean.Results.Live
{
    /// <summary>Which way a KPI is better: higher (throughput, OEE), lower (lead time, WIP) or neither (no status).</summary>
    public enum KpiBetter { Higher, Lower, None }

    /// <summary>How a KPI tile shows its history: not at all, an arrow, or an arrow and a sparkline.</summary>
    public enum KpiTrend { None, Arrow, Sparkline }

    /// <summary>Where a KPI tile shows: the runtime interface, video takes, both or neither.</summary>
    public enum KpiShow { Both, Hud, Video, None }

    /// <summary>A value against its target: no target (or no value), on target, in the warning band, off target.</summary>
    public enum KpiStatus { None, Good, Warn, Bad }

    /// <summary>
    /// How one KPI is presented (<see cref="SimuLean.Serialization.SimulationConfig.KpiDisplay"/>): a record
    /// <c>name: label="Jobs per hour" unit=/h format=N1 target=55 warn=50 better=higher trend=sparkline show=both</c>.
    /// <c>name</c> is a model KPI (<c>oee</c>) or any metric path (<c>Exit.output</c>, <c>team:Ops.utilization</c>,
    /// <c>list:Orders.content</c>, <c>model.makespan</c>, <c>traffic.deadlocks_resolved</c>), so a tile needs no KPI. Presentation only: it reads the value
    /// the results hold (<see cref="MetricPath"/>) and computes nothing new.
    /// </summary>
    public sealed class KpiDisplay
    {
        public string Name { get; private set; } = "";
        /// <summary>The tile's label (default: the name).</summary>
        public string Label { get; private set; } = "";
        /// <summary>Unit shown after the value (dimmed); <c>%</c> by default with a percent format.</summary>
        public string Unit { get; private set; } = "";
        /// <summary>Number format: <c>N0</c>…<c>N3</c> (fixed decimals), <c>P0</c>…<c>P3</c> (a fraction shown ×100), empty =
        /// decimals by magnitude.</summary>
        public string Format { get; private set; } = "";
        public double Target { get; private set; } = double.NaN;
        /// <summary>The warning threshold: between it and the target the status is Warn, past it Bad.</summary>
        public double Warn { get; private set; } = double.NaN;
        public KpiBetter Better { get; private set; } = KpiBetter.Higher;
        public KpiTrend Trend { get; private set; } = KpiTrend.Sparkline;
        public KpiShow Show { get; private set; } = KpiShow.Both;
        /// <summary>A fixed accent colour (0xRRGGBB) in place of the status colour; -1 = the status colour.</summary>
        public int Colour { get; private set; } = -1;

        /// <summary>The record's keys, in the order the reference lists them.</summary>
        public static readonly IReadOnlyList<string> Keys = new[] { "label", "unit", "format", "target", "warn", "better", "trend", "show", "colour" };

        public bool ShowsOn(KpiShow surface)
            => Show != KpiShow.None && (Show == KpiShow.Both || surface == KpiShow.Both || Show == surface);

        /// <summary>A display with only a name (the defaults).</summary>
        public static KpiDisplay Of(string name, string label = null, string unit = null, string format = null)
            => new KpiDisplay { Name = name, Label = label ?? name, Unit = unit ?? "", Format = format ?? "" };

        /// <summary>Parses one record; a malformed record fails, naming it.</summary>
        public static KpiDisplay Parse(string record)
        {
            if (string.IsNullOrWhiteSpace(record)) throw new FormatException("KPI display record is empty.");
            string text = record.Trim();
            // the name ends at the first ':' followed by a blank or the end (a metric path has 'team:Ops' inside it)
            int colon = -1;
            for (int i = 0; i < text.Length; i++)
                if (text[i] == ':' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]))) { colon = i; break; }
            string name = (colon < 0 ? text : text.Substring(0, colon)).Trim();
            if (name.Length == 0)
                throw new FormatException($"KPI display '{record}': start with the KPI or metric path, then ':' (oee: label=OEE unit=% format=P1).");
            var d = new KpiDisplay { Name = name, Label = name };
            bool unitSet = false;
            foreach (var (key, value) in Pairs(colon < 0 ? "" : text.Substring(colon + 1), record))
            {
                switch (key)
                {
                    case "label": d.Label = value; break;
                    case "unit": d.Unit = value; unitSet = true; break;
                    case "format":
                        if (!IsFormat(value)) throw new FormatException($"KPI display '{name}': format '{value}' is not N0–N3 or P0–P3.");
                        d.Format = value.ToUpperInvariant(); break;
                    case "target": d.Target = Number(name, key, value); break;
                    case "warn": d.Warn = Number(name, key, value); break;
                    case "better": d.Better = Enum<KpiBetter>(name, key, value); break;
                    case "trend": d.Trend = Enum<KpiTrend>(name, key, value); break;
                    case "show": d.Show = Enum<KpiShow>(name, key, value); break;
                    case "colour": case "color": d.Colour = ParseColour(name, value); break;
                    default:
                        throw new FormatException($"KPI display '{name}': unknown key '{key}' (one of {string.Join(", ", Keys)}).");
                }
            }
            if (!unitSet && d.Format.StartsWith("P", StringComparison.Ordinal)) d.Unit = "%";
            if (!double.IsNaN(d.Warn) && double.IsNaN(d.Target))
                throw new FormatException($"KPI display '{name}': warn needs a target.");
            if (!double.IsNaN(d.Warn) && d.Better != KpiBetter.None
                && (d.Better == KpiBetter.Higher ? d.Warn > d.Target : d.Warn < d.Target))
                throw new FormatException($"KPI display '{name}': warn {Fmt(d.Warn)} is on the good side of target {Fmt(d.Target)} " +
                                          $"(better={d.Better.ToString().ToLowerInvariant()}).");
            return d;
        }

        /// <summary>Parses every record (null when there is none); a name shown twice fails.</summary>
        public static List<KpiDisplay> ParseAll(IEnumerable<string> records)
        {
            if (records == null) return null;
            var list = new List<KpiDisplay>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string r in records)
            {
                if (string.IsNullOrWhiteSpace(r)) continue;
                var d = Parse(r);
                if (!seen.Add(d.Name)) throw new FormatException($"KPI display '{d.Name}' is given twice.");
                list.Add(d);
            }
            return list.Count == 0 ? null : list;
        }

        /// <summary>The value's status against the target and warning threshold.</summary>
        public KpiStatus StatusOf(double value)
        {
            if (double.IsNaN(value) || double.IsNaN(Target) || Better == KpiBetter.None) return KpiStatus.None;
            bool higher = Better == KpiBetter.Higher;
            if (higher ? value >= Target : value <= Target) return KpiStatus.Good;
            if (!double.IsNaN(Warn) && (higher ? value >= Warn : value <= Warn)) return KpiStatus.Warn;
            return KpiStatus.Bad;
        }

        /// <summary>The value as text in the record's format (invariant culture, thin-space thousands; "–" for NaN).</summary>
        public string FormatValue(double value) => FormatNumber(value, Format);

        /// <summary>A number in a format of <see cref="Format"/>'s kind.</summary>
        public static string FormatNumber(double value, string format)
        {
            if (double.IsNaN(value)) return "–";
            if (double.IsInfinity(value)) return value > 0 ? "∞" : "−∞";
            int decimals;
            if (!string.IsNullOrEmpty(format) && format[0] == 'P') { value *= 100; decimals = format[1] - '0'; }
            else if (!string.IsNullOrEmpty(format)) decimals = format[1] - '0';
            else { double a = Math.Abs(value); decimals = a >= 100 || a == Math.Floor(a) ? 0 : a >= 10 ? 1 : 2; }
            string s = value.ToString("N" + decimals, CultureInfo.InvariantCulture);
            return s.Replace(",", " ").Replace("-", "−");
        }

        private static bool IsFormat(string f)
            => f != null && f.Length == 2 && (f[0] == 'N' || f[0] == 'P' || f[0] == 'n' || f[0] == 'p') && f[1] >= '0' && f[1] <= '3';

        private static double Number(string name, string key, string value)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
            throw new FormatException($"KPI display '{name}': {key} '{value}' is not a number.");
        }

        private static T Enum<T>(string name, string key, string value) where T : struct
        {
            if (System.Enum.TryParse(value, true, out T v) && System.Enum.IsDefined(typeof(T), v)) return v;
            throw new FormatException($"KPI display '{name}': {key} '{value}' is not one of " +
                                      string.Join(", ", System.Enum.GetNames(typeof(T))).ToLowerInvariant() + ".");
        }

        private static int ParseColour(string name, string value)
        {
            string h = value.StartsWith("#", StringComparison.Ordinal) ? value.Substring(1) : value;
            if (h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int c)) return c;
            throw new FormatException($"KPI display '{name}': colour '{value}' is not #RRGGBB.");
        }

        private static string Fmt(double v) => v.ToString("G", CultureInfo.InvariantCulture);

        // key=value pairs, a value in double quotes may hold blanks
        private static IEnumerable<(string, string)> Pairs(string text, string record)
        {
            int i = 0;
            while (true)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length) yield break;
                int eq = text.IndexOf('=', i);
                if (eq < 0) throw new FormatException($"KPI display '{record}': '{text.Substring(i)}' is not key=value.");
                string key = text.Substring(i, eq - i).Trim().ToLowerInvariant();
                if (key.Length == 0 || key.IndexOf(' ') >= 0) throw new FormatException($"KPI display '{record}': '{text.Substring(i, eq - i)}' is not a key.");
                i = eq + 1;
                var value = new StringBuilder();
                if (i < text.Length && text[i] == '"')
                {
                    int end = text.IndexOf('"', i + 1);
                    if (end < 0) throw new FormatException($"KPI display '{record}': a quote of '{key}' is not closed.");
                    value.Append(text, i + 1, end - i - 1);
                    i = end + 1;
                }
                else
                {
                    while (i < text.Length && !char.IsWhiteSpace(text[i])) value.Append(text[i++]);
                }
                yield return (key, value.ToString());
            }
        }
    }

    /// <summary>
    /// A metric path of a KPI display or a HUD pin, read from a run's results: a model KPI's name (<c>oee</c>), or
    /// <c>[scope:]Target.metric</c> — element by default (<c>Exit.output</c>), <c>team:</c>, <c>list:</c>,
    /// <c>downtime:</c>, <c>resource:</c>, <c>reaction:</c>, or <c>model.metric</c> / <c>traffic.metric</c>. The target is split at the last '.';
    /// an element's named port is <c>Owner.Port</c> (<c>line.seats.input</c>, <see cref="RunResults.FindPort"/>).
    /// </summary>
    public readonly struct MetricPath
    {
        public readonly ResultScope Scope;
        public readonly string Target;
        public readonly string Metric;

        public MetricPath(ResultScope scope, string target, string metric) { Scope = scope; Target = target; Metric = metric; }

        public override string ToString() => Scope == ResultScope.Model && Target == "model" ? "model." + Metric
                                           : Scope == ResultScope.Traffic ? TrafficPrefix + Metric : $"{Scope}:{Target}.{Metric}";

        /// <summary>The path prefix of the traffic's statistics (<c>traffic.waits</c>…).</summary>
        public const string TrafficPrefix = "traffic.";

        /// <summary>A team's statistics a path can name (<c>state:NAME</c> on top): its own, the preemption counts, its
        /// members' fleet distances, its energy and its planner's counts — the study metrics' <c>MetricCatalog.TeamMetricStatistics</c>, which
        /// this namespace cannot reference (<c>livetests</c> keeps the two equal).</summary>
        public static readonly IReadOnlyList<string> TeamStatistics = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Distinct(
            System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(ResultMetrics.Team,
                new[] { ResultMetrics.Preemptions, ResultMetrics.Interruptions }), ResultMetrics.Fleet), ResultMetrics.TeamEnergy), System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(ResultMetrics.Rerouting, ResultMetrics.Following), System.Linq.Enumerable.Concat(ResultMetrics.Planning, System.Linq.Enumerable.Concat(ResultMetrics.Lateness, ResultMetrics.RoundStatistics))))));

        /// <summary>The path of <paramref name="name"/>: a KPI of <paramref name="kpiNames"/> is <c>model.kpi:name</c>.</summary>
        public static bool TryParse(string name, ICollection<string> kpiNames, out MetricPath path)
        {
            path = default;
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (kpiNames != null && kpiNames.Contains(name)) { path = new MetricPath(ResultScope.Model, "model", ResultMetrics.Kpi(name)); return true; }
            string rest = name;
            var scope = ResultScope.Element;
            bool scoped = false;   // an explicit scope: no model. / traffic. shortcut (element:traffic.output is an element)
            int colon = name.IndexOf(':');
            int dot0 = name.IndexOf('.');
            if (colon > 0 && (dot0 < 0 || colon < dot0))
            {
                switch (name.Substring(0, colon))
                {
                    case "team": scope = ResultScope.Team; break;
                    case "list": scope = ResultScope.List; break;
                    case "downtime": scope = ResultScope.Downtime; break;
                    case "resource": scope = ResultScope.Resource; break;
                    case "reaction": scope = ResultScope.Reaction; break;
                    case "element": scope = ResultScope.Element; break;
                    default: return false;
                }
                rest = name.Substring(colon + 1);
                scoped = true;
            }
            if (rest.StartsWith("model.", StringComparison.Ordinal) && !scoped)
            {
                path = new MetricPath(ResultScope.Model, "model", rest.Substring(6));
                return path.Metric.Length > 0;
            }
            // the network's traffic, one object for the model: traffic.deadlocks_resolved
            if (rest.StartsWith(TrafficPrefix, StringComparison.Ordinal) && !scoped)
            {
                path = new MetricPath(ResultScope.Traffic, "traffic", rest.Substring(TrafficPrefix.Length));
                return path.Metric.Length > 0;
            }
            int dot = rest.LastIndexOf('.');
            if (dot <= 0 || dot == rest.Length - 1) return false;
            path = new MetricPath(scope, rest.Substring(0, dot), rest.Substring(dot + 1));
            return true;
        }

        /// <summary>The value in <paramref name="results"/> (NaN when the object or the statistic is not there yet).</summary>
        public double Read(RunResults results)
        {
            if (results == null) return double.NaN;
            ResultObject o;
            try { o = results.FindUnique(Scope, Target); }
            catch (ArgumentException) { return double.NaN; }
            if (o == null && Scope == ResultScope.Downtime) return DowntimeOverTargets(results);
            // a named port by its path name (Owner.Port: line.seats.input), whatever the port element calls itself
            if (o == null && Scope == ResultScope.Element) o = results.FindPort(Target);
            if (o == null) return double.NaN;
            if (o.TryGet(Metric, out double v)) return v;
            // traffic on a network that does not reserve its nodes drove past no idle vehicle
            if (Scope == ResultScope.Traffic && (Metric == ResultMetrics.IdlePasses || Metric == ResultMetrics.UncertifiedEntries)) return 0;
            // a team that does not move, preempt, charge or have a planner: its distances, preemptions, charges and plans are 0, as a study
            // metric reads them (its mean charge stays NaN: 0 would read as a flat battery)
            if (Scope == ResultScope.Team && Metric != ResultMetrics.ChargeAvg && !System.Linq.Enumerable.Contains(ResultMetrics.Team, Metric)
                && System.Linq.Enumerable.Contains(TeamStatistics, Metric)) return 0;
            // a state never entered is 0 (the results list only the states entered), as the study metrics read it
            return ResultMetrics.IsState(Metric) && Scope != ResultScope.Model && Scope != ResultScope.Downtime ? 0 : double.NaN;
        }

        // a downtime on several targets (one result object per target, Id@target): counts and totals summed, the repair
        // means weighted by their own counts
        private double DowntimeOverTargets(RunResults results)
        {
            double sum = 0, weight = 0; int found = 0;
            string weightMetric = Metric == ResultMetrics.RepairWaitAvg ? ResultMetrics.RepairWaits
                                : Metric == ResultMetrics.RepairTimeAvg ? ResultMetrics.Repairs : null;
            foreach (var o in results.Of(ResultScope.Downtime))
            {
                // the downtime by its id (objects Id@target) or by its generators' name (objects Name@target)
                bool mine = (o.Id != null && o.Id.StartsWith(Target + "@", StringComparison.Ordinal))
                            || (o.Name != null && o.Name.StartsWith(Target + "@", StringComparison.Ordinal));
                if (!mine || !o.TryGet(Metric, out double v)) continue;
                found++;
                if (weightMetric == null) { sum += v; continue; }
                double w = o.TryGet(weightMetric, out double x) ? x : 0;
                sum += v * w; weight += w;
            }
            if (found == 0) return double.NaN;
            return weightMetric == null ? sum : weight > 0 ? sum / weight : double.NaN;
        }

        /// <summary>The recorded series of this path in <paramref name="results"/> (null when none).</summary>
        public TimeSeries SeriesIn(RunResults results)
        {
            if (results == null) return null;
            string name = Target;
            if (Scope != ResultScope.Model)
            {
                var o = results.Find(Scope, Target);
                // series name a resource by its results id ("team/member" for a shared name), the others by name
                if (o != null) name = Scope == ResultScope.Resource ? o.Id : o.Name;
            }
            foreach (var ts in results.Series)
                if (ts.Scope == Scope && ts.Metric == Metric && (ts.Name == name || (Scope == ResultScope.Model)))
                    return ts;
            return null;
        }
    }
}
