using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimuLean.Results
{
    /// <summary>A job of a recorded history: what happened to an item at a station.</summary>
    public sealed class ObservedJob
    {
        /// <summary>The item: its name in the run's job trace (<c>Part 12</c>), or that name without the trailing number when
        /// the items have names of their own (<c>Block B12</c>).</summary>
        public string Item = "";
        /// <summary>The element's name, or a group of parallel elements by their common name (<c>Lathe</c> = <c>Lathe 1</c>, <c>Lathe 2</c>…).</summary>
        public string Station = "";
        /// <summary>When it really started and ended (NaN = not yet).</summary>
        public double Start = double.NaN, End = double.NaN;
        /// <summary>Who did it (member names; empty = not recorded).</summary>
        public List<string> Crew = new List<string>();
        /// <summary>Its weight in the progress (e.g. its planned hours; default 1).</summary>
        public double Weight = 1;
    }

    /// <summary>One observed job against the run.</summary>
    public sealed class JobComparison
    {
        public ObservedJob Observed;
        /// <summary>The element where the run did it (null = the item never stayed at that station).</summary>
        public string ModelStation;
        /// <summary>The run's start and end of its processing there (NaN = it did not start / did not end in the run).</summary>
        public double ModelStart = double.NaN, ModelEnd = double.NaN;
        /// <summary>The members the run gave it.</summary>
        public List<string> ModelCrew = new List<string>();
        /// <summary>Shared members / all members of the two crews (NaN when the history has no crew for it).</summary>
        public double CrewOverlap = double.NaN;
    }

    /// <summary>
    /// A run compared with a recorded history (the history-replay mode: docs/agents/topics/history.md). Each observed job
    /// is matched with the item's first stay at an element of its station (the element itself, or the parallel elements
    /// named after it); the run's start and end are the station's PROCESSING stretch while the item is there (the state
    /// timeline: exact for a station of capacity 1, where the stretch is the item's), its crew the members who did process
    /// work for the item there (<see cref="JobEntry.Crew"/>), else the resources PROCESSING over that stretch.
    /// Engine-pure: it reads <see cref="RunResults.Jobs"/> and <see cref="RunResults.Timeline"/>, so the run must record
    /// its timeline.
    /// </summary>
    public sealed class HistoryComparison
    {
        /// <summary>Per observed job.</summary>
        public List<JobComparison> Jobs { get; } = new List<JobComparison>();
        /// <summary>The summary (see <see cref="Compare"/>), by name.</summary>
        public Dictionary<string, double> Summary { get; } = new Dictionary<string, double>(StringComparer.Ordinal);

        // a crew member's work and a job's processing stretch are matched within this much time
        private const double CrewTolerance = 0.5;
        private const double Eps = 1e-6;

        /// <summary>
        /// The observed jobs of a table (columns, any case: <c>item</c>, <c>station</c>, <c>start</c>, <c>end</c>; optional
        /// <c>crew</c> — member names separated by <c>;</c> — and <c>weight</c>). Empty start / end = not yet.
        /// </summary>
        public static List<ObservedJob> Read(Dictionary<string, List<string>> columns)
        {
            if (columns == null) throw new ArgumentNullException(nameof(columns));
            List<string> Col(string name, bool required)
            {
                foreach (var kv in columns) if (string.Equals(kv.Key.Trim(), name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                if (required) throw new FormatException($"The history needs a column '{name}' (columns: {string.Join(", ", columns.Keys)}).");
                return null;
            }
            var item = Col("item", true); var station = Col("station", true);
            var start = Col("start", true); var end = Col("end", true);
            var crew = Col("crew", false); var weight = Col("weight", false);
            var jobs = new List<ObservedJob>();
            for (int i = 0; i < item.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(item[i])) continue;
                var j = new ObservedJob
                {
                    Item = item[i].Trim(), Station = (station[i] ?? "").Trim(),
                    Start = Number(start, i, "start"), End = Number(end, i, "end"),
                };
                if (crew != null && i < crew.Count && !string.IsNullOrWhiteSpace(crew[i]))
                    j.Crew = crew[i].Split(';').Select(n => n.Trim()).Where(n => n.Length > 0).Distinct().ToList();
                if (weight != null && i < weight.Count && !string.IsNullOrWhiteSpace(weight[i])) j.Weight = Number(weight, i, "weight");
                jobs.Add(j);
            }
            return jobs;

            double Number(List<string> col, int i, string name)
            {
                if (i >= col.Count || string.IsNullOrWhiteSpace(col[i])) return double.NaN;
                if (double.TryParse(col[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
                throw new FormatException($"The history's row {i + 2}: {name} '{col[i]}' is not a number.");
            }
        }

        /// <summary>
        /// Compares <paramref name="run"/> with <paramref name="observed"/> up to <paramref name="at"/> (NaN = the run's end).
        /// Summary: <c>observed</c> (jobs started by <c>at</c>), <c>matched</c> (of those, found in the run at their station or
        /// at a parallel one of its group — <c>Weld 2</c> for <c>Weld 1</c>, which <c>same_station</c> counts as another station),
        /// <c>untimed</c> (of the matched, those with no processing at the station: through in no time, out of the errors),
        /// <c>start_error_avg</c> / <c>_p90</c> / <c>_max</c> (absolute, model − real) and <c>start_bias</c> (signed mean),
        /// the same for <c>end_error_*</c> over the jobs ended by <c>at</c> in both, <c>finished</c> / <c>finished_model</c>
        /// (jobs ended by <c>at</c> in the history / of those, in the run), <c>same_station</c> (share at the very element
        /// recorded, over the jobs recorded at an element), <c>crew_overlap</c> (mean), <c>order</c> (Kendall's tau of the
        /// starts per station, mean; 1 = the same sequence) and <c>progress</c> / <c>progress_model</c> (weight ended by
        /// <c>at</c> / total weight, as a share).
        /// </summary>
        public static HistoryComparison Compare(RunResults run, IReadOnlyList<ObservedJob> observed, double at = double.NaN)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (observed == null) throw new ArgumentNullException(nameof(observed));
            double end = run.Info.EndTime > 0 ? run.Info.EndTime : run.Jobs.Select(j => j.End).DefaultIfEmpty(0).Max();
            if (double.IsNaN(at)) at = end;

            // by the trace's name (Part 12) and by the name without its number (Block B12), the first wins
            var stays = new Dictionary<string, List<JobEntry>>(StringComparer.Ordinal);
            var byBase = new Dictionary<string, List<JobEntry>>(StringComparer.Ordinal);
            foreach (var j in run.Jobs)
            {
                if (!stays.TryGetValue(j.Item, out var l)) stays[j.Item] = l = new List<JobEntry>();
                l.Add(j);
                string name = BaseName(j.Item);
                if (!byBase.TryGetValue(name, out var b)) byBase[name] = b = new List<JobEntry>();
                b.Add(j);
            }
            foreach (var l in byBase.Values) l.Sort((a, b) => a.Start.CompareTo(b.Start));
            foreach (var l in stays.Values) l.Sort((a, b) => a.Start.CompareTo(b.Start));
            var processing = new Dictionary<string, List<TimelineEntry>>(StringComparer.Ordinal);
            var memberWork = new List<TimelineEntry>();
            foreach (var t in run.Timeline)
            {
                if (t.State != "PROCESSING") continue;
                if (t.Scope == ResultScope.Element)
                {
                    if (!processing.TryGetValue(t.Name, out var l)) processing[t.Name] = l = new List<TimelineEntry>();
                    l.Add(t);
                }
                else if (t.Scope == ResultScope.Resource) memberWork.Add(t);
            }

            // a run whose job recorder noted who worked on each stay: a stay with no one had no crew (the stations
            // without a team); only a run without those notes (an older result) falls back on the members' timeline
            bool crewsRecorded = run.Jobs.Any(j => j.Crew.Length > 0);
            var c = new HistoryComparison();
            foreach (var o in observed)
            {
                var r = new JobComparison { Observed = o };
                c.Jobs.Add(r);
                if (!stays.TryGetValue(o.Item, out var list) && !byBase.TryGetValue(o.Item, out list)) continue;
                // at its station, else at a parallel one of the same group (Weld 2 for Weld 1: matched, not the same station)
                var stay = list.FirstOrDefault(s => AtStation(s.Element, o.Station)) ?? list.FirstOrDefault(s => Parallel(s.Element, o.Station));
                if (stay == null) continue;
                r.ModelStation = stay.Element;
                double first = double.NaN, last = double.NaN;
                if (processing.TryGetValue(stay.Element, out var work))
                    foreach (var w in work)
                    {
                        double a = Math.Max(w.Start, stay.Start), b = Math.Min(w.End, stay.End);
                        if (b - a <= Eps) continue;
                        if (double.IsNaN(first) || a < first) first = a;
                        if (double.IsNaN(last) || b > last) last = b;
                    }
                r.ModelStart = first;
                // still processing when the run ended: not ended in the run
                r.ModelEnd = !double.IsNaN(last) && !(last >= end - Eps && stay.End >= end - Eps) ? last : double.NaN;
                if (!double.IsNaN(first))
                {
                    double until = double.IsNaN(r.ModelEnd) ? end : r.ModelEnd;
                    // who worked on the stay (the job recorder's note); else the members whose work spans the stretch
                    r.ModelCrew = stay.Crew.Length > 0 || crewsRecorded
                        ? stay.Crew.Split(';').Where(n => n.Length > 0).ToList()
                        : memberWork.Where(m => Math.Abs(m.Start - first) < CrewTolerance && Math.Abs(m.End - until) < CrewTolerance)
                                    .Select(m => Member(m.Name)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
                    if (o.Crew.Count > 0)
                    {
                        var both = new HashSet<string>(o.Crew, StringComparer.Ordinal);
                        int shared = r.ModelCrew.Count(both.Contains);
                        both.UnionWith(r.ModelCrew);
                        r.CrewOverlap = both.Count == 0 ? double.NaN : (double)shared / both.Count;
                    }
                }
            }
            c.Summarise(at);
            return c;
        }

        private void Summarise(double at)
        {
            var started = Jobs.Where(j => !double.IsNaN(j.Observed.Start) && j.Observed.Start <= at + Eps).ToList();
            Summary["observed"] = started.Count;
            Summary["matched"] = started.Count(j => j.ModelStation != null);
            // found at the station but never processing there: the job went through in no time (a replay whose anchor or
            // hold was already past), left out of the errors
            Summary["untimed"] = started.Count(j => j.ModelStation != null && double.IsNaN(j.ModelStart));
            Errors("start", started.Where(j => !double.IsNaN(j.ModelStart)).Select(j => j.ModelStart - j.Observed.Start).ToList());
            var ended = started.Where(j => !double.IsNaN(j.Observed.End) && j.Observed.End <= at + Eps).ToList();
            Summary["finished"] = ended.Count;
            Summary["finished_model"] = ended.Count(j => !double.IsNaN(j.ModelEnd) && j.ModelEnd <= at + Eps);
            Errors("end", ended.Where(j => !double.IsNaN(j.ModelEnd) && j.ModelEnd <= at + Eps).Select(j => j.ModelEnd - j.Observed.End).ToList());
            // the very element recorded: only where the history names an element the run went to, not a group
            var exact = started.Where(j => j.ModelStation != null && !IsGroupOf(j.Observed.Station, j.ModelStation)).ToList();
            Summary["same_station"] = exact.Count == 0 ? double.NaN : (double)exact.Count(j => j.ModelStation == j.Observed.Station) / exact.Count;
            var overlaps = started.Select(j => j.CrewOverlap).Where(v => !double.IsNaN(v)).ToList();
            Summary["crew_overlap"] = overlaps.Count == 0 ? double.NaN : overlaps.Average();
            var taus = new List<double>();
            foreach (var g in started.Where(j => !double.IsNaN(j.ModelStart)).GroupBy(j => StationKey(j.Observed.Station)))
            {
                double tau = Kendall(g.Select(j => (j.Observed.Start, j.ModelStart)).ToList());
                if (!double.IsNaN(tau)) taus.Add(tau);
            }
            Summary["order"] = taus.Count == 0 ? double.NaN : taus.Average();
            double total = Jobs.Sum(j => j.Observed.Weight);
            Summary["progress"] = total <= 0 ? double.NaN : ended.Sum(j => j.Observed.Weight) / total;
            Summary["progress_model"] = total <= 0 ? double.NaN
                : Jobs.Where(j => !double.IsNaN(j.ModelEnd) && j.ModelEnd <= at + Eps).Sum(j => j.Observed.Weight) / total;
        }

        private void Errors(string what, List<double> errors)
        {
            var abs = errors.Select(Math.Abs).OrderBy(v => v).ToList();
            Summary[what + "_error_avg"] = abs.Count == 0 ? double.NaN : abs.Average();
            Summary[what + "_error_p90"] = abs.Count == 0 ? double.NaN : abs[Math.Min(abs.Count - 1, (int)(0.9 * abs.Count))];
            Summary[what + "_error_max"] = abs.Count == 0 ? double.NaN : abs[abs.Count - 1];
            Summary[what + "_bias"] = errors.Count == 0 ? double.NaN : errors.Average();
        }

        /// <summary>The comparison per job as a table (one row per observed job).</summary>
        public SimuLean.Data.ResultTable JobsTable()
        {
            var t = new SimuLean.Data.ResultTable("history_comparison", "item", "station", "model_station", "start", "model_start", "start_error",
                                                  "end", "model_end", "end_error", "crew", "model_crew", "crew_overlap", "weight");
            foreach (var j in Jobs)
            {
                var o = j.Observed;
                t.Add(o.Item, o.Station, j.ModelStation ?? "", Cell(o.Start), Cell(j.ModelStart), Cell(j.ModelStart - o.Start),
                         Cell(o.End), Cell(j.ModelEnd), Cell(j.ModelEnd - o.End), string.Join(";", o.Crew), string.Join(";", j.ModelCrew),
                         Cell(j.CrewOverlap), o.Weight);
            }
            return t;
        }

        private static object Cell(double v) => double.IsNaN(v) ? (object)"" : v;

        // "Block 12" → "Block" (the job trace numbers items by arrival)
        internal static string BaseName(string item)
        {
            string s = (item ?? "").Trim();
            int sp = s.LastIndexOf(' ');
            return sp > 0 && s.Substring(sp + 1).All(char.IsDigit) ? s.Substring(0, sp) : s;
        }

        private static string Member(string name) => name.Contains("/") ? name.Substring(name.LastIndexOf('/') + 1) : name;

        // an element of the station: the element itself, or a parallel one named "<station> <n>"
        private static bool AtStation(string element, string station)
            => string.Equals(element, station, StringComparison.Ordinal) || IsGroupOf(station, element);

        // two numbered elements of one group: "Weld 1" and "Weld 2"
        private static bool Parallel(string element, string station)
        {
            string group = BaseName(station);
            return group != station && element != station && BaseName(element) == group;
        }

        private static bool IsGroupOf(string station, string element)
            => element.Length > station.Length + 1 && element.StartsWith(station + " ", StringComparison.Ordinal)
               && element.Substring(station.Length + 1).All(char.IsDigit);

        // the stations of one group compare their order together ("Lathe 1", "Lathe 2" → "Lathe")
        private static string StationKey(string station) => BaseName(station);

        private static double Kendall(List<(double real, double model)> pairs)
        {
            int concordant = 0, discordant = 0;
            for (int i = 0; i < pairs.Count; i++)
                for (int k = i + 1; k < pairs.Count; k++)
                {
                    double a = pairs[i].real - pairs[k].real, b = pairs[i].model - pairs[k].model;
                    if (a * b > 0) concordant++;
                    else if (a * b < 0) discordant++;
                }
            return concordant + discordant == 0 ? double.NaN : (double)(concordant - discordant) / (concordant + discordant);
        }
    }
}
