using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Results.Charts;

namespace SimuLean.Results.Live
{
    /// <summary>What a live summary should hold: how many rows, which areas, what is pinned, for which surface.</summary>
    public sealed class HudQuery
    {
        /// <summary>Stations shown in the flow / bottlenecks panel (the likely bottleneck and pinned ones always are).</summary>
        public int TopStations { get; set; } = 8;
        public int TopQueues { get; set; } = 5;
        /// <summary>Tiles in the KPI strip; the others go to its "more" menu (<see cref="LiveSummary.MoreTiles"/>).</summary>
        public int MaxTiles { get; set; } = 6;
        /// <summary>Points of a tile's trend (the last ones of its series).</summary>
        public int TrendPoints { get; set; } = 60;
        /// <summary>A station is marked the likely bottleneck only when its active share reaches this.</summary>
        public double BottleneckMinActive { get; set; } = 0.5;
        /// <summary>The surface the tiles are for (a display's <c>show</c>): the HUD or a video take.</summary>
        public KpiShow Surface { get; set; } = KpiShow.Hud;
        /// <summary>Area of an element, by element name (zones / hierarchy groups); none = one area.</summary>
        public IDictionary<string, string> Areas { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Capacity of an element, by element name (from the config, <c>HudQueries.FromConfig</c>: no statistic
        /// carries it).</summary>
        public IDictionary<string, double> Capacities { get; set; } = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>KPI names or metric paths pinned to the strip, in order (before the others).</summary>
        public IList<string> PinnedKpis { get; set; } = new List<string>();
        /// <summary>Elements always listed in the flow / queue panels.</summary>
        public ICollection<string> PinnedElements { get; set; } = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>One tile of the KPI strip.</summary>
    public sealed class KpiTile
    {
        /// <summary>The KPI or metric path (empty for a default tile).</summary>
        public string Name { get; internal set; } = "";
        public string Label { get; internal set; } = "";
        public double Value { get; internal set; } = double.NaN;
        /// <summary>The value as shown (a name for the bottleneck tile).</summary>
        public string Text { get; internal set; } = "";
        public string Unit { get; internal set; } = "";
        public KpiStatus Status { get; internal set; }
        public double Target { get; internal set; } = double.NaN;
        /// <summary>The target as shown, in the value's format (empty: none).</summary>
        public string TargetText { get; internal set; } = "";
        public KpiTrend TrendKind { get; internal set; } = KpiTrend.None;
        /// <summary>The last points of the tile's series (empty: no series recorded).</summary>
        public IReadOnlyList<double> Trend { get; internal set; } = Array.Empty<double>();
        /// <summary>+1 rising, −1 falling, 0 flat or unknown (over <see cref="Trend"/>).</summary>
        public int Direction { get; internal set; }
        /// <summary>A fixed colour (0xRRGGBB) or −1 for the status colour.</summary>
        public int Colour { get; internal set; } = -1;
        /// <summary>True while the run is before its warm-up's end: no value (<see cref="Value"/> NaN, <see cref="Text"/>
        /// <see cref="LiveSummary.WarmingUpText"/>, no status, no trend), the statistics are not reset yet.</summary>
        public bool WarmingUp { get; internal set; }
    }

    /// <summary>A share of time in one state.</summary>
    public readonly struct StateShare
    {
        public readonly string State;
        public readonly double Share;
        public StateShare(string state, double share) { State = state; Share = share; }
    }

    /// <summary>A station of the flow / bottlenecks panel.</summary>
    public sealed class StationRow
    {
        public string Name { get; internal set; } = "";
        public string Type { get; internal set; } = "";
        public string Area { get; internal set; } = "";
        public double Utilization { get; internal set; }
        public double Content { get; internal set; }
        /// <summary>Shares of time per state, in the palette's display order, states never entered left out.</summary>
        public IReadOnlyList<StateShare> States { get; internal set; } = Array.Empty<StateShare>();
        /// <summary>The share of time it was not waiting for work nor for room (not idle, blocked, off shift…): the
        /// ranking key and the bottleneck reading.</summary>
        public double Active { get; internal set; }
        /// <summary>Its state at the capture (empty without <see cref="RunResults.Now"/>).</summary>
        public string StateNow { get; internal set; } = "";
        public bool IsBottleneck { get; internal set; }
        public bool IsPinned { get; internal set; }
    }

    /// <summary>An area of the flow panel: its rows shown and a roll-up over all its stations.</summary>
    public sealed class AreaGroup
    {
        public string Name { get; internal set; } = "";
        public IReadOnlyList<StationRow> Rows { get; internal set; } = Array.Empty<StationRow>();
        public int Stations { get; internal set; }
        public double Utilization { get; internal set; }
        public double Blocked { get; internal set; }
        /// <summary>Stations of the area down at the capture.</summary>
        public int DownNow { get; internal set; }
    }

    /// <summary>A buffer or list of the queues / WIP panel.</summary>
    public sealed class QueueRow
    {
        public string Name { get; internal set; } = "";
        /// <summary>The element type, or <c>List</c>.</summary>
        public string Type { get; internal set; } = "";
        public double Content { get; internal set; }
        public double ContentMax { get; internal set; }
        /// <summary>NaN when unknown or unlimited.</summary>
        public double Capacity { get; internal set; } = double.NaN;
        /// <summary>Content over capacity (or over the peak without one), 0–1.</summary>
        public double Fill { get; internal set; }
        /// <summary>Mean wait (a buffer's stay, a list's wait) in model time units.</summary>
        public double WaitAvg { get; internal set; } = double.NaN;
        public bool IsPinned { get; internal set; }
    }

    /// <summary>A team of the teams panel.</summary>
    public sealed class TeamRow
    {
        public string Name { get; internal set; } = "";
        public int Members { get; internal set; }
        public double Utilization { get; internal set; }
        public IReadOnlyList<StateShare> States { get; internal set; } = Array.Empty<StateShare>();
        /// <summary>Each member's state at the capture (empty without <see cref="RunResults.Now"/>).</summary>
        public IReadOnlyList<string> MemberStates { get; internal set; } = Array.Empty<string>();
        /// <summary>Requests waiting at the capture (−1 without <see cref="RunResults.Now"/>).</summary>
        public int Waiting { get; internal set; } = -1;
        public double RequestWaitAvg { get; internal set; } = double.NaN;
    }

    /// <summary>A downtime generator's figures.</summary>
    public sealed class DowntimeRow
    {
        public string Name { get; internal set; } = "";
        public string Kind { get; internal set; } = "";
        public string Target { get; internal set; } = "";
        public double Stops { get; internal set; }
        public double DowntimeTotal { get; internal set; }
    }

    /// <summary>An element down at the capture and since when.</summary>
    public sealed class ActiveStop
    {
        public string Element { get; internal set; } = "";
        public string State { get; internal set; } = "";
        public double Since { get; internal set; }
    }

    /// <summary>The run's clock as the top bar shows it.</summary>
    public sealed class ClockInfo
    {
        public double Time { get; internal set; }
        /// <summary>When the statistics were reset (0: no warm-up, or not reached yet).</summary>
        public double WarmupTime { get; internal set; }
        public string EndReason { get; internal set; } = "";
        public int Seed { get; internal set; }
        public double TimeUnitSeconds { get; internal set; } = 1;
        public double ObservedTime { get; internal set; }
        /// <summary>The model's warm-up while the run is before it (0: no warm-up, or reached).</summary>
        public double WarmupPending { get; internal set; }
        /// <summary>True while the run is before its warm-up's end: the tiles show no values.</summary>
        public bool WarmingUp => WarmupPending > Time;
    }

    /// <summary>
    /// The live interface's view model, built from one capture of a run (<see cref="RunResults"/>, with
    /// <see cref="RunResults.Now"/> when the model's current states are wanted) and the KPI display records: the KPI
    /// tiles with status and trend, the stations ranked by how much they constrain the flow with the likely bottleneck
    /// marked, the queues fullest first, the teams, the downtimes and stops in progress, the states the legend needs.
    /// Pure and immutable — no engine object is read, so a worker thread may build it from a snapshot. Every number is a
    /// <see cref="ResultMetrics"/> value of the capture or a reading of those (ranking, sums, shares); nothing is
    /// measured again.
    /// </summary>
    public sealed class LiveSummary
    {
        public ClockInfo Clock { get; private set; } = new ClockInfo();
        public IReadOnlyList<KpiTile> Tiles { get; private set; } = Array.Empty<KpiTile>();
        /// <summary>Tiles past <see cref="HudQuery.MaxTiles"/>.</summary>
        public IReadOnlyList<KpiTile> MoreTiles { get; private set; } = Array.Empty<KpiTile>();
        /// <summary>The flow panel: areas in order of their most constrained station.</summary>
        public IReadOnlyList<AreaGroup> Areas { get; private set; } = Array.Empty<AreaGroup>();
        /// <summary>Every station, most constrained first.</summary>
        public IReadOnlyList<StationRow> Stations { get; private set; } = Array.Empty<StationRow>();
        public int StationCount => Stations.Count;
        /// <summary>The likely bottleneck (null when none reaches <see cref="HudQuery.BottleneckMinActive"/>).</summary>
        public StationRow Bottleneck { get; private set; }
        /// <summary>Why it is marked, in one line (empty without one).</summary>
        public string BottleneckReason { get; private set; } = "";
        public IReadOnlyList<QueueRow> Queues { get; private set; } = Array.Empty<QueueRow>();
        public int QueueCount { get; private set; }
        public IReadOnlyList<TeamRow> Teams { get; private set; } = Array.Empty<TeamRow>();
        public IReadOnlyList<DowntimeRow> Downtimes { get; private set; } = Array.Empty<DowntimeRow>();
        public IReadOnlyList<ActiveStop> ActiveStops { get; private set; } = Array.Empty<ActiveStop>();
        /// <summary>States present in the panels, in display order.</summary>
        public IReadOnlyList<string> LegendStates { get; private set; } = Array.Empty<string>();

        /// <summary>States in which a station waits for work or room or is not scheduled: everything else is active.</summary>
        public static readonly IReadOnlyList<string> WaitingStates = new[] { "IDLE", "STARVED", "BLOCKED", "OFF_SHIFT", "SCHEDULED_DOWN", "WAITING_DEPARTURE", "STARVED_VEHICLE" };
        /// <summary>States in which an element counts as stopped (the active stops).</summary>
        public static readonly IReadOnlyList<string> DownStates = new[] { "STOPPED", "BREAKDOWN", "WAITING_FOR_REPAIR", "SCHEDULED_DOWN" };

        // elements that hold items for the flow rather than work on them: queues, not stations (a resequencing bank or a
        // stacker reads BLOCKED or PROCESSING while it holds, which would rank it as a constraint)
        private static readonly HashSet<string> QueueTypes = new HashSet<string>(StringComparer.Ordinal)
            { "ItemsQueue", "LengthLimitedQueue", "StorageSystem", "Delay", "ResequencingBuffer", "Stacker" };

        /// <summary>
        /// The summary of <paramref name="results"/>. <paramref name="displays"/> are the model's KPI display records (null
        /// = none: the model's KPIs as plain tiles, else a default set from metrics every model has); <paramref name="query"/>
        /// sizes the panels (null = defaults).
        /// </summary>
        public static LiveSummary From(RunResults results, IReadOnlyList<KpiDisplay> displays = null, HudQuery query = null)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            query = query ?? new HudQuery();
            var s = new LiveSummary();
            var info = results.Info;
            s.Clock = new ClockInfo
            {
                Time = info.EndTime, WarmupTime = info.WarmupTime, EndReason = info.EndReason, Seed = info.Seed,
                TimeUnitSeconds = info.TimeUnitSeconds, ObservedTime = info.ObservedTime, WarmupPending = info.WarmupPending,
            };
            s.BuildStations(results, query);
            s.BuildQueues(results, query);
            s.BuildTeams(results);
            s.BuildDowntimes(results);
            s.BuildTiles(results, displays, query);
            s.BuildLegend();
            return s;
        }

        // ── stations ─────────────────────────────────────────────────────────

        private void BuildStations(RunResults r, HudQuery q)
        {
            var now = r.Now;
            var rows = new List<StationRow>();
            foreach (var o in r.Of(ResultScope.Element))
            {
                if (o.Group.Length > 0 || ResultMetrics.IsFlowOnly(o.Type) || QueueTypes.Contains(o.Type)) continue;   // ports, sources, buffers, sinks
                var row = new StationRow
                {
                    Name = o.Name, Type = o.Type,
                    Area = q.Areas != null && q.Areas.TryGetValue(o.Name, out string a) ? a ?? "" : "",
                    Utilization = Get(o, ResultMetrics.Utilization, 0), Content = Get(o, ResultMetrics.Content, 0),
                    States = Shares(o), IsPinned = q.PinnedElements != null && q.PinnedElements.Contains(o.Name),
                };
                row.Active = ActiveShare(row.States);
                if (now != null && now.Elements.TryGetValue(o.Name, out var st)) row.StateNow = st.State;
                rows.Add(row);
            }
            rows.Sort((x, y) => y.Active != x.Active ? y.Active.CompareTo(x.Active) : string.CompareOrdinal(x.Name, y.Name));
            Stations = rows;
            if (rows.Count > 0 && rows[0].Active >= q.BottleneckMinActive && rows[0].Active > 0)
            {
                Bottleneck = rows[0];
                Bottleneck.IsBottleneck = true;
                BottleneckReason = Reason(Bottleneck);
            }

            // the rows shown: the top N, plus the bottleneck and the pinned ones
            var shown = new List<StationRow>();
            foreach (var row in rows)
                if (shown.Count < Math.Max(0, q.TopStations) || row.IsBottleneck || row.IsPinned) shown.Add(row);
            var groups = new List<AreaGroup>();
            foreach (var areaRows in shown.GroupBy(x => x.Area))   // GroupBy keeps the order of first appearance
            {
                var all = rows.Where(x => x.Area == areaRows.Key).ToList();
                groups.Add(new AreaGroup
                {
                    Name = areaRows.Key, Rows = areaRows.ToList(), Stations = all.Count,
                    Utilization = all.Average(x => x.Utilization),
                    Blocked = all.Average(x => Share(x.States, "BLOCKED")),
                    DownNow = all.Count(x => DownStates.Contains(x.StateNow)),
                });
            }
            Areas = groups;
        }

        private static string Reason(StationRow b)
        {
            string P(double v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
            var parts = new List<string> { "active " + P(b.Active) };
            foreach (var st in b.States)
                if (!WaitingStates.Contains(st.State) && st.Share >= 0.005) parts.Add(Lower(st.State) + " " + P(st.Share));
            parts.Add("idle " + P(Share(b.States, "IDLE")));
            parts.Add("blocked " + P(Share(b.States, "BLOCKED")));
            return string.Join(" · ", parts);
        }

        private static string Lower(string state) => state.ToLowerInvariant().Replace('_', ' ');

        private static double ActiveShare(IReadOnlyList<StateShare> states)
        {
            double a = 0;
            foreach (var st in states) if (!WaitingStates.Contains(st.State)) a += st.Share;
            return Math.Max(0, Math.Min(1, a));
        }

        private static double Share(IReadOnlyList<StateShare> states, string state)
        {
            foreach (var st in states) if (st.State == state) return st.Share;
            return 0;
        }

        private static IReadOnlyList<StateShare> Shares(ResultObject o)
        {
            var list = new List<StateShare>();
            foreach (var m in o.Metrics)
                if (ResultMetrics.IsState(m.Key) && m.Value > 0)
                    list.Add(new StateShare(m.Key.Substring(ResultMetrics.StatePrefix.Length), m.Value));
            list.Sort((x, y) =>
            {
                int a = ChartPalette.StateRank(x.State), b = ChartPalette.StateRank(y.State);
                return a != b ? a.CompareTo(b) : string.CompareOrdinal(x.State, y.State);
            });
            return list;
        }

        private static double Get(ResultObject o, string metric, double fallback) => o.TryGet(metric, out double v) ? v : fallback;

        // ── queues ───────────────────────────────────────────────────────────

        private void BuildQueues(RunResults r, HudQuery q)
        {
            var rows = new List<QueueRow>();
            foreach (var o in r.Of(ResultScope.Element))
            {
                if (o.Group.Length > 0 || !QueueTypes.Contains(o.Type)) continue;
                double cap = q.Capacities != null && q.Capacities.TryGetValue(o.Name, out double c) && c > 0 ? c : double.NaN;
                rows.Add(Queue(o.Name, o.Type, Get(o, ResultMetrics.Content, 0), Get(o, ResultMetrics.ContentMax, 0), cap,
                               Get(o, ResultMetrics.StayAvg, double.NaN), q));
            }
            foreach (var o in r.Of(ResultScope.List))
                rows.Add(Queue(o.Name, "List", Get(o, ResultMetrics.Content, 0), Get(o, ResultMetrics.ContentMax, 0), double.NaN,
                               Get(o, ResultMetrics.WaitAvg, double.NaN), q));
            rows.Sort((x, y) => y.Fill != x.Fill ? y.Fill.CompareTo(x.Fill)
                              : y.Content != x.Content ? y.Content.CompareTo(x.Content) : string.CompareOrdinal(x.Name, y.Name));
            QueueCount = rows.Count;
            var shown = new List<QueueRow>();
            foreach (var row in rows) if (shown.Count < Math.Max(0, q.TopQueues) || row.IsPinned) shown.Add(row);
            Queues = shown;
        }

        private static QueueRow Queue(string name, string type, double content, double max, double cap, double wait, HudQuery q)
        {
            double denom = !double.IsNaN(cap) ? cap : max;
            return new QueueRow
            {
                Name = name, Type = type, Content = content, ContentMax = max, Capacity = cap, WaitAvg = wait,
                Fill = denom > 0 ? Math.Max(0, Math.Min(1, content / denom)) : 0,
                IsPinned = q.PinnedElements != null && q.PinnedElements.Contains(name),
            };
        }

        // ── teams, downtimes ─────────────────────────────────────────────────

        private void BuildTeams(RunResults r)
        {
            var now = r.Now;
            var rows = new List<TeamRow>();
            foreach (var o in r.Of(ResultScope.Team))
            {
                var row = new TeamRow
                {
                    Name = o.Name, Members = (int)Get(o, ResultMetrics.Members, 0), Utilization = Get(o, ResultMetrics.Utilization, 0),
                    States = Shares(o), RequestWaitAvg = Get(o, ResultMetrics.RequestWaitAvg, double.NaN),
                };
                if (now != null)
                {
                    if (now.Teams.TryGetValue(o.Name, out var t)) row.Waiting = t.Waiting;
                    var members = new List<string>();
                    foreach (var res in r.Of(ResultScope.Resource))
                        if (res.Group == o.Name && now.Resources.TryGetValue(res.Id, out var st)) members.Add(st.State);
                    row.MemberStates = members;
                }
                rows.Add(row);
            }
            Teams = rows;
        }

        private void BuildDowntimes(RunResults r)
        {
            var rows = new List<DowntimeRow>();
            foreach (var o in r.Of(ResultScope.Downtime))
                rows.Add(new DowntimeRow
                {
                    Name = o.Name, Kind = o.Type, Target = o.Group,
                    Stops = Get(o, ResultMetrics.Stops, 0), DowntimeTotal = Get(o, ResultMetrics.DowntimeTotal, 0),
                });
            Downtimes = rows;
            var stops = new List<ActiveStop>();
            if (r.Now != null)
                foreach (var kv in r.Now.Elements)
                    if (DownStates.Contains(kv.Value.State))
                        stops.Add(new ActiveStop { Element = kv.Key, State = kv.Value.State, Since = kv.Value.Since });
            stops.Sort((x, y) => x.Since != y.Since ? x.Since.CompareTo(y.Since) : string.CompareOrdinal(x.Element, y.Element));
            ActiveStops = stops;
        }

        private void BuildLegend()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var st in Stations) { foreach (var x in st.States) seen.Add(x.State); if (st.StateNow.Length > 0) seen.Add(st.StateNow); }
            foreach (var t in Teams) { foreach (var x in t.States) seen.Add(x.State); foreach (string m in t.MemberStates) if (m.Length > 0) seen.Add(m); }
            var list = seen.ToList();
            list.Sort((x, y) =>
            {
                int a = ChartPalette.StateRank(x), b = ChartPalette.StateRank(y);
                return a != b ? a.CompareTo(b) : string.CompareOrdinal(x, y);
            });
            LegendStates = list;
        }

        // ── tiles ────────────────────────────────────────────────────────────

        private void BuildTiles(RunResults r, IReadOnlyList<KpiDisplay> displays, HudQuery q)
        {
            var model = r.Find(ResultScope.Model, "model");
            var kpiNames = new List<string>();
            if (model != null)
                foreach (var m in model.Metrics)
                    if (m.Key.StartsWith(ResultMetrics.KpiPrefix, StringComparison.Ordinal)) kpiNames.Add(m.Key.Substring(ResultMetrics.KpiPrefix.Length));
            var kpiSet = new HashSet<string>(kpiNames, StringComparer.Ordinal);

            var chosen = new List<KpiDisplay>();
            if (displays != null && displays.Count > 0)
                foreach (var d in displays) { if (d.ShowsOn(q.Surface)) chosen.Add(d); }
            else
                foreach (string k in kpiNames) if (!k.StartsWith("_", StringComparison.Ordinal)) chosen.Add(KpiDisplay.Of(k, Readable(k)));
            // pinned names first, in their order (a pin with no record shows with the defaults)
            if (q.PinnedKpis != null && q.PinnedKpis.Count > 0)
            {
                var pinned = new List<KpiDisplay>();
                foreach (string p in q.PinnedKpis)
                {
                    var d = chosen.FirstOrDefault(x => x.Name == p)
                         ?? displays?.FirstOrDefault(x => x.Name == p) ?? KpiDisplay.Of(p);
                    if (!pinned.Contains(d)) pinned.Add(d);
                }
                foreach (var d in chosen) if (!pinned.Contains(d)) pinned.Add(d);
                chosen = pinned;
            }

            var tiles = new List<KpiTile>();
            foreach (var d in chosen)
            {
                if (!MetricPath.TryParse(d.Name, kpiSet, out var path)) continue;
                double v = path.Read(r);
                var tile = new KpiTile
                {
                    Name = d.Name, Label = d.Label, Value = v, Text = d.FormatValue(v), Unit = d.Unit, Status = d.StatusOf(v),
                    Target = d.Target, TargetText = double.IsNaN(d.Target) ? "" : d.FormatValue(d.Target), TrendKind = d.Trend,
                    Colour = d.Colour,
                };
                if (d.Trend != KpiTrend.None) SetTrend(tile, path.SeriesIn(r), q.TrendPoints);
                tiles.Add(tile);
            }
            if (tiles.Count == 0) tiles = DefaultTiles(r, q);
            // before the warm-up's end the statistics still count the start-up (a KPI over the observed time is even
            // negative): no value until they are reset
            if (Clock.WarmingUp)
                foreach (var t in tiles)
                    if (t.Name.Length > 0 || !double.IsNaN(t.Value)) WarmUp(t);
            int max = Math.Max(0, q.MaxTiles);
            Tiles = tiles.Take(max).ToList();
            MoreTiles = tiles.Skip(max).ToList();
        }

        /// <summary>What a tile shows in place of its value before the warm-up's end.</summary>
        public const string WarmingUpText = "warming up";

        private static void WarmUp(KpiTile t)
        {
            t.WarmingUp = true;
            t.Value = double.NaN;
            t.Text = WarmingUpText;
            t.Unit = "";
            t.Status = KpiStatus.None;
            t.Trend = Array.Empty<double>();
            t.Direction = 0;
        }

        /// <summary>A KPI name as a label: <c>jobs_per_hour</c> → "Jobs per hour" (a display record's label wins).</summary>
        public static string Readable(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = name.Replace('_', ' ').Trim();
            return s.Length == 0 ? name : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static void SetTrend(KpiTile tile, TimeSeries ts, int points)
        {
            if (ts == null || ts.Values.Count == 0) return;
            int n = Math.Min(Math.Max(2, points), ts.Values.Count);
            var vals = ts.Values.Skip(ts.Values.Count - n).Where(x => !double.IsNaN(x)).ToList();
            tile.Trend = vals;
            if (vals.Count >= 2)
            {
                double first = vals[0], last = vals[vals.Count - 1];
                double tol = 1e-3 * Math.Max(1e-9, vals.Max(Math.Abs));
                tile.Direction = last > first + tol ? 1 : last < first - tol ? -1 : 0;
            }
        }

        /// <summary>
        /// The tiles of a model without KPIs: the items its sinks received and per hour, the WIP now, the mean time in
        /// system, the likely bottleneck — from statistics every model has.
        /// </summary>
        private List<KpiTile> DefaultTiles(RunResults r, HudQuery q)
        {
            var tiles = new List<KpiTile>();
            var sinks = r.Of(ResultScope.Element).Where(o => o.Type == "Sink" && o.Group.Length == 0).ToList();
            if (sinks.Count > 0)
            {
                double output = sinks.Sum(o => Get(o, ResultMetrics.Input, 0));
                tiles.Add(Plain("Output", output, "", "N0"));
                double hours = r.Info.ObservedTime * r.Info.TimeUnitSeconds / 3600.0;
                if (hours > 0) tiles.Add(Plain("Output per hour", output / hours, "/h", ""));
                double weighted = 0, count = 0;
                foreach (var o in sinks)
                    if (o.TryGet(ResultMetrics.TisAvg, out double tis))
                    {
                        double n = Get(o, ResultMetrics.Input, 0);
                        weighted += tis * n; count += n;
                    }
                if (count > 0) tiles.Add(Plain("Time in system", weighted / count, ResultMetrics.TimeUnitName(r.Info.TimeUnitSeconds), ""));
            }
            double wip = r.Now?.LoadsUnderWay ?? 0;   // what no element's content has, known only where the model is read live
            foreach (var o in r.Of(ResultScope.Element))
                if (o.Group.Length == 0 && o.Type != "Sink" && !o.Type.EndsWith("Source", StringComparison.Ordinal))
                    wip += Get(o, ResultMetrics.Content, 0);
            tiles.Insert(Math.Min(2, tiles.Count), Plain("WIP", wip, "", "N0"));
            if (Bottleneck != null)
                tiles.Add(new KpiTile
                {
                    Label = "Likely bottleneck", Text = Bottleneck.Name,
                    Unit = (Bottleneck.Active * 100).ToString("0", CultureInfo.InvariantCulture) + " % active",
                });
            return tiles;
        }

        private static KpiTile Plain(string label, double value, string unit, string format)
            => new KpiTile { Label = label, Value = value, Text = KpiDisplay.FormatNumber(value, format), Unit = unit };
    }
}
