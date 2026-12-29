using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Results.Charts;
using SimuLean.Storage;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Builds the generic inspector content of any <see cref="Element"/> from what the engine already records:
    /// the Link-layer <see cref="Statistics.ElementStatsCollector"/> (content, input / output, stay times), the
    /// state tracker and log (state split, utilisation), the downtime API (active stops) and the
    /// <see cref="ElementLiveHistory"/>; then lets the <see cref="IElementInspectorContributor"/>s add their rows.
    /// <b>Read-only</b>: it never changes the simulation.
    /// </summary>
    public static class ElementInspectorReport
    {
        public static InspectorView Build(Element e, ElementInspectorContext c, bool withCharts,
                                          IEnumerable<IElementInspectorContributor> contributors = null,
                                          Dictionary<Element, ElementLiveHistory.PeriodStates> stateCache = null)
        {
            string state = e.CurrentState.Name;
            c.Observed = c.ObservedOf(e);
            bool part = IsPart(e, c.Owner);   // a sorter's lane or chute: made by the build, known to nobody by its name
            string owner = c.Owner != null ? SceneName(c.Owner) : null;
            var v = new InspectorView
            {
                Title = part ? owner : e.Name,
                Subtitle = TypeName(e, c) + (part ? " · its part " + e.Name : owner != null && owner != e.Name ? " · " + owner : ""),
                StateText = HasState(e) ? InspectorPalette.StateText(state) : null,
                StateColor = InspectorPalette.StateColor(state),
            };
            Kpis(e, c, v.Kpis);
            Reactions(e, c, v.Kpis);
            Detail(e, c, v.Detail);
            if (withCharts) Charts(e, c, v.Charts, stateCache);

            if (contributors != null)
                foreach (var ctb in contributors)
                {
                    if (ctb == null || !ctb.Supports(e)) continue;
                    ctb.AddKpis(e, c, v.Kpis);
                    ctb.AddDetail(e, c, v.Detail);
                    if (withCharts) ctb.AddCharts(e, c, v.Charts);
                }
            return v;
        }

        // ── words ────────────────────────────────────────────────────────────

        // a sink is "processing" from its first item to the end of the run: only a stop is a state to show
        private static bool HasState(Element e) => !(e is Sink) || e.IsDown;

        private static bool IsPart(Element e, GameObject owner)
        {
            var composite = owner != null ? owner.GetComponent<ICompositeElement>() : null;
            return composite != null && composite.HasPart(e);
        }

        /// <summary>The name the user knows <paramref name="e"/> by: of a sorter's part, the sorter's.</summary>
        public static string NameOf(Element e)
        {
            if (e.vElement is SElement) return e.Name;
            foreach (var se in UnityCompat.FindAll<SElement>())
                if (se is ICompositeElement composite && composite.HasPart(e)) return SceneName(se.gameObject);
            return e.Name;
        }

        /// <summary>An object's name without the "(Clone)" Unity adds to a copy of a prefab.</summary>
        public static string SceneName(GameObject go)
        {
            const string clone = "(Clone)";
            string name = go.name;
            while (name.EndsWith(clone, StringComparison.Ordinal)) name = name.Substring(0, name.Length - clone.Length).TrimEnd();
            return name;
        }

        /// <summary>What an element is, in the words the user placed it with: its type's name in the Library, or the team a
        /// member is of; the engine's type for one with neither (built by code).</summary>
        public static string TypeName(Element e, ElementInspectorContext c)
        {
            if (e is SimuLean.Resources.TaskExecutor member)
            {
                string team = TeamOf(member, c);
                return team != null ? "Member of " + team : "Team member";
            }
            var view = c.Owner != null ? c.Owner.GetComponent<SElement>() : null;
            if (view == null) view = e.vElement as SElement;
            var library = view != null ? (SimuLeanElementAttribute)Attribute.GetCustomAttribute(view.GetType(), typeof(SimuLeanElementAttribute), false) : null;
            return library != null ? library.DisplayName : ((object)e).GetType().Name;
        }

        /// <summary>The name of the team <paramref name="member"/> is of, or null.</summary>
        public static string TeamOf(SimuLean.Resources.TaskExecutor member, ElementInspectorContext c)
        {
            var context = c.Clock?.Context;
            if (context == null) return null;
            foreach (string name in context.TeamNames)
            {
                var team = context.FindTeam(name);
                if (team != null && team.Members.Contains(member)) return team.Name;
            }
            return null;
        }

        // the loads by name, a few of them
        private static string Loads(IReadOnlyList<Item> carried)
        {
            const int named = 3;
            if (carried.Count == 0) return null;
            string text = string.Join(", ", carried.Take(named).Select(ItemInspectorReport.Title));
            return carried.Count > named ? text + " and " + ElementInspectorContext.N(carried.Count - named) + " more" : text;
        }

        // ── KPIs ─────────────────────────────────────────────────────────────

        private static void Kpis(Element e, ElementInspectorContext c, List<InspectorRow> k)
        {
            double now = c.Now;
            var st = e.StatsCollector;
            string state = e.CurrentState.Name;

            bool sink = e is Sink;   // it holds nothing: no state, content or utilisation of its own, but its items' time in system
            if (HasState(e))
            {
                k.Add(InspectorRow.H("Now"));
                k.Add(new InspectorRow("State", InspectorPalette.StateText(state), null, InspectorPalette.StateColor(state)));
            }
            if (e.IsDown)
                foreach (var stop in e.ActiveStops)
                {
                    string what = string.Join(" · ", new[] { stop.Request.Code, stop.Request.Reason }.Where(x => !string.IsNullOrEmpty(x)));
                    k.Add(new InspectorRow("Active stop", InspectorPalette.StateText(stop.State.Name) + (what.Length > 0 ? " · " + what : ""),
                                           "since " + c.Instant(stop.StartTime) + " (" + c.Duration(now - stop.StartTime) + ")", InspectorPalette.Down));
                }
            // a member of a team holds no items as an element does: it carries loads
            var member = e as SimuLean.Resources.TaskExecutor;
            if (member != null) k.Add(new InspectorRow("Carrying", ElementInspectorContext.N(member.Carried.Count) + (member.Carried.Count == 1 ? " load" : " loads"),
                                                         Loads(member.Carried)));
            else if (!sink) k.Add(new InspectorRow("Content", ElementInspectorContext.N(e.GetQueueLength()) + " items"));
            if (e is LengthLimitedQueue lane)
            {
                k.Add(new InspectorRow("Occupied length", ElementInspectorContext.N(lane.TotalUsedLength, "N1") + " of " + ElementInspectorContext.N(lane.TotalLength, "N1"),
                                       ElementInspectorContext.Pct(lane.TotalUsedLength, lane.TotalLength)));
                if (lane.LaneCount > 1)
                    for (int i = 0; i < lane.LaneCount; i++)
                        k.Add(new InspectorRow($"   lane {i + 1}", ElementInspectorContext.N(lane.CountOnLane(i)) + " items",
                                               ElementInspectorContext.N(lane.UsedLength(i), "N1") + " / " + ElementInspectorContext.N(lane.LaneLengths[i], "N1")));
            }
            else if (e is StorageSystem store) StorageRows(store, k);
            else if (!sink && member == null)
            {
                int free = e.GetFreeCapacity();
                if (free >= 0 && free < int.MaxValue / 2) k.Add(new InspectorRow("Free capacity", ElementInspectorContext.N(free)));
            }

            if (st != null && member == null)
            {
                k.Add(InspectorRow.H("Totals"));
                k.Add(new InspectorRow("Input", ElementInspectorContext.N(st.TotalInput), c.Rate(st.TotalInput)));
                k.Add(new InspectorRow("Output", ElementInspectorContext.N(st.TotalOutput), c.Rate(st.TotalOutput)));
                if (sink)
                {
                    if (st.TotalInput > 0 && SimuLean.Results.ElementMetrics.TryRead(e, SimuLean.Results.ResultMetrics.TisAvg, out double tis))
                        k.Add(new InspectorRow("Time in system avg", c.Duration(tis)));
                }
                else k.Add(new InspectorRow("Content avg (time-weighted)", ElementInspectorContext.N(st.ContentAvgTimeWeighted, "N2"),
                                            "max " + ElementInspectorContext.N(st.ContentMax)));
                if (st.TotalOutput > 0)
                    k.Add(new InspectorRow("Stay time avg", c.Duration(st.AvgStayTime), "min " + c.Duration(st.MinStayTime) + " · max " + c.Duration(st.MaxStayTime)));
            }

            var snap = e.GetStateSnapshot();
            // the results' definition (an Erection Dock was shown as its PROCESSING share)
            double util = SimuLean.Results.ResultMetrics.UtilizationOf(e);
            if (sink)
            {
                if (e.StopCount > 0) k.Add(new InspectorRow("Stops", ElementInspectorContext.N(e.StopCount)));
                // how long it was stopped, by kind of stop: the time it was not says nothing of a sink
                TimePerState(snap, c, k, "Time stopped", s => s != ElementState.IDLE.Name && s != ElementState.PROCESSING.Name);
            }
            else if (now > 0 && snap.Count > 0)
            {
                k.Add(new InspectorRow("Utilisation", ElementInspectorContext.N(100 * util, "N1") + " %", "processing"));
                if (e.StopCount > 0) k.Add(new InspectorRow("Stops", ElementInspectorContext.N(e.StopCount)));
                TimePerState(snap, c, k, "Time per state");
            }
        }

        private static void TimePerState(Dictionary<string, double> snap, ElementInspectorContext c, List<InspectorRow> k, string header, Func<string, bool> of = null)
        {
            var shown = Ordered(snap.Keys).Where(s => (of == null || of(s)) && snap.TryGetValue(s, out double x) && x > 0).ToList();
            if (shown.Count == 0) return;
            k.Add(InspectorRow.H(header));
            foreach (string s in shown)
                k.Add(new InspectorRow(InspectorPalette.StateText(s), ElementInspectorContext.Pct(snap[s], c.Observed), c.Duration(snap[s]), InspectorPalette.StateColor(s)));
        }

        /// <summary>A storage's occupancy (positions used of all its lanes', lanes full / empty), its moves since the warm-up
        /// (put-aways, retrievals, relocations) and the work in progress.</summary>
        public static void StorageRows(StorageSystem s, List<InspectorRow> k)
        {
            int used = 0, capacity = 0, full = 0, empty = 0;
            foreach (var lane in s.Lanes)
            {
                used += lane.Count; capacity += lane.Capacity;
                if (lane.Count == 0) empty++;
                else if (lane.Count >= lane.Capacity) full++;
            }
            k.Add(new InspectorRow("Occupancy", ElementInspectorContext.N(used) + " of " + ElementInspectorContext.N(capacity) + " positions",
                                   ElementInspectorContext.Pct(used, capacity)));
            k.Add(new InspectorRow("Lanes", ElementInspectorContext.N(s.Lanes.Count),
                                   ElementInspectorContext.N(full) + " full · " + ElementInspectorContext.N(empty) + " empty"));
            k.Add(new InspectorRow("Put-aways", ElementInspectorContext.N(s.TotalPutaways), s.PutAwaysInProgress > 0 ? s.PutAwaysInProgress + " in progress" : null));
            k.Add(new InspectorRow("Retrievals", ElementInspectorContext.N(s.TotalRetrievals), s.WaitingPullCount > 0 ? s.WaitingPullCount + " pulls waiting" : null));
            if (s.TotalRelocations > 0) k.Add(new InspectorRow("Relocations", ElementInspectorContext.N(s.TotalRelocations)));
        }

        // The reactions that listen to the element or act on it: how many times each fired, when last, with which
        // item. Read from the model's signal table (none = nothing shown).
        private static void Reactions(Element e, ElementInspectorContext c, List<InspectorRow> k)
        {
            var hub = c.Clock?.Context.SignalsIfAny;
            if (hub == null || hub.Reactions.Count == 0) return;
            bool header = false;
            foreach (var r in hub.Reactions)
            {
                if (!r.Involves(e)) continue;
                if (!header) { k.Add(InspectorRow.H("Reactions")); header = true; }
                bool listens = false;
                foreach (var s in r.Sources) if (s == e) { listens = true; break; }
                string fired = r.Enabled ? "fired " + ElementInspectorContext.N(r.Fired) : "off";
                if (r.Skipped > 0) fired += " · " + ElementInspectorContext.N(r.Skipped) + " not met";
                string last = double.IsNaN(r.LastFired) ? (listens ? "listens: " : "acts on it: ") + Signal(r.Signal)
                            : "last " + c.Instant(r.LastFired) + (r.LastItem != null ? " · " + r.LastItem : "")
                              + (r.LastSource != null && r.LastSource != e ? " · at " + r.LastSource.Name : "");
                k.Add(new InspectorRow(r.Name, fired, last));
            }
        }

        private static string Signal(SimuLean.Signals.SignalKind kind)
        {
            switch (kind)
            {
                case SimuLean.Signals.SignalKind.ItemEntered: return "an item enters";
                case SimuLean.Signals.SignalKind.ItemExited: return "an item leaves";
                case SimuLean.Signals.SignalKind.StateChanged: return "the state changes";
                case SimuLean.Signals.SignalKind.Stopped: return "a stop starts";
                case SimuLean.Signals.SignalKind.ProcessEnded: return "a process ends";
                case SimuLean.Signals.SignalKind.WaitTimedOut: return "a wait reaches its max wait";
                case SimuLean.Signals.SignalKind.ProcessStarted: return "a process starts";
                case SimuLean.Signals.SignalKind.ItemReady: return "an item is ready";
                case SimuLean.Signals.SignalKind.ItemBlocked: return "an item is blocked";
                case SimuLean.Signals.SignalKind.Indexed: return "the line indexes";
                case SimuLean.Signals.SignalKind.Loading: return "a member starts to load an item";
                case SimuLean.Signals.SignalKind.Unloading: return "a member starts to set an item down";
                case SimuLean.Signals.SignalKind.Message: return "a message arrives";
                case SimuLean.Signals.SignalKind.RunStarted: return "the run starts";
                case SimuLean.Signals.SignalKind.Every: return "every period";
                case SimuLean.Signals.SignalKind.AtTime: return "at a time";
                case SimuLean.Signals.SignalKind.AtTimes: return "at its times";
                default: return "a stop ends";
            }
        }

        private static IEnumerable<string> Ordered(IEnumerable<string> names)
        {
            var list = names.ToList();
            foreach (string s in InspectorPalette.StateOrder) if (list.Contains(s)) yield return s;
            foreach (string s in list) if (Array.IndexOf(InspectorPalette.StateOrder, s) < 0) yield return s;
        }

        // ── detail (static parameters) ───────────────────────────────────────

        private static void Detail(Element e, ElementInspectorContext c, List<InspectorRow> d)
        {
            d.Add(InspectorRow.H("Element"));
            d.Add(new InspectorRow("Name", e.Name));
            d.Add(new InspectorRow("Engine type", ((object)e).GetType().Name));
            if (c.Owner != null)
            {
                var se = c.Owner.GetComponent<SElement>();
                d.Add(new InspectorRow("Scene object", SceneName(c.Owner), se != null ? se.GetType().Name : null));
            }
            if (e is LengthLimitedQueue lane)
            {
                d.Add(new InspectorRow("Lanes", ElementInspectorContext.N(lane.LaneCount),
                                       string.Join(" · ", lane.LaneLengths.Select(x => ElementInspectorContext.N(x, "N1")))));
                d.Add(new InspectorRow("Gap between items", ElementInspectorContext.N(lane.Gap, "N2")));
                d.Add(new InspectorRow("Item length", string.IsNullOrEmpty(lane.LengthLabel) ? "default" : "label '" + lane.LengthLabel + "'",
                                       "default " + ElementInspectorContext.N(lane.DefaultItemLength, "N2")));
                if (lane.MaxItems < int.MaxValue) d.Add(new InspectorRow("Max items", ElementInspectorContext.N(lane.MaxItems)));
            }
            else if (!(e is Sink) && !(e is StorageSystem))
            {
                int cap = e.GetQueueLength() + e.GetFreeCapacity();
                if (cap >= 0 && cap < int.MaxValue / 2) d.Add(new InspectorRow("Capacity", ElementInspectorContext.N(cap)));
            }
            var input = e.GetInputStrategy();
            if (input != null) d.Add(new InspectorRow("Input strategy", ((object)input).GetType().Name));
            var output = e.GetOutputStrategy();
            if (output != null) d.Add(new InspectorRow("Output strategy", ((object)output).GetType().Name));
            if (c.HasCalendar)
            {
                d.Add(InspectorRow.H("Calendar"));
                d.Add(new InspectorRow("Simulation start", c.Calendar.Format(0, "yyyy-MM-dd HH:mm")));
                d.Add(new InspectorRow("Seconds per time unit", ElementInspectorContext.N(c.Calendar.SecondsPerUnit, "G4")));
            }
        }

        // ── charts ───────────────────────────────────────────────────────────

        private static void Charts(Element e, ElementInspectorContext c, List<ChartData> charts,
                                   Dictionary<Element, ElementLiveHistory.PeriodStates> cache)
        {
            if (e is Sink) return;   // always "processing", and its content only counts what arrived
            StateCharts(e, c, charts, cache);
            ContentCharts(e, c, charts);
        }

        private static void StateCharts(Element e, ElementInspectorContext c, List<ChartData> charts,
                                        Dictionary<Element, ElementLiveHistory.PeriodStates> cache)
        {
            if (c.Period <= 0 || e.GetStateLog().Count == 0) return;
            double origin = c.HasCalendar ? c.Calendar.StartOfDay(0) : 0;
            ElementLiveHistory.PeriodStates ps = null;
            cache?.TryGetValue(e, out ps);
            ps = ElementLiveHistory.StateSplit(e, c.Now, origin, c.Period, ps);
            if (cache != null) cache[e] = ps;
            var byPeriod = ElementLiveHistory.WithOpen(ps, c.Now);

            var spec = new ChartData { Kind = ChartKind.Stacked, Normalize = true, Title = $"State split per {c.PeriodLabel} (%)", Unit = "%" };
            var bars = new ChartData { Kind = ChartKind.Bar, Title = "Cumulative state split" };
            var snap = e.GetStateSnapshot();
            foreach (string s in Ordered(byPeriod.Keys))
            {
                int color = ChartPalette.StateColor(s);
                spec.Series.Add(new ChartSeries { Name = InspectorPalette.StateText(s), Color = color, Values = byPeriod[s].ToArray() });
                double tot = snap.TryGetValue(s, out double x2) ? x2 : 0;
                bars.Series.Add(new ChartSeries { Name = InspectorPalette.StateText(s), Color = color, Values = new[] { c.Observed > 0 ? tot / c.Observed : 0 },
                                                  Note = ElementInspectorContext.Pct(tot, c.Observed) + "  ·  " + c.Duration(tot) });
            }
            int n = spec.Series.Count == 0 ? 0 : spec.Series[0].Values.Length;
            if (n > 0)
            {
                spec.XStart = c.HasCalendar ? c.Calendar.Format(origin, "dd/MM") : ElementInspectorContext.N(origin);
                spec.XEnd = c.HasCalendar ? c.Calendar.Format(origin + (n - 1) * c.Period, "dd/MM") : ElementInspectorContext.N(origin + n * c.Period);
                spec.XCenter = n + " " + c.PeriodLabel + (n == 1 ? "" : "s");
                charts.Add(spec);
            }
            if (bars.Series.Count > 0) charts.Add(bars);
        }

        private static void ContentCharts(Element e, ElementInspectorContext c, List<ChartData> charts)
        {
            var hs = c.History?.Of(e);
            if (hs == null || hs.Avg.Count == 0) return;
            double bucket = c.History.Bucket;

            ElementLiveHistory.Downsample(hs, 0, hs.Avg.Count, 120, out var avg, out var max, out int per);
            var all = ContentChart("Content over the run: mean and max", avg, max);
            all.XStart = c.Instant(0, "dd/MM HH:mm");
            all.XEnd = c.Instant(hs.Avg.Count * bucket, "dd/MM HH:mm");
            all.XCenter = "column = " + c.Duration(per * bucket);
            charts.Add(all);

            int recent = Math.Min(hs.Avg.Count, 48);
            if (hs.Avg.Count > recent)
            {
                int first = hs.Avg.Count - recent;
                ElementLiveHistory.Downsample(hs, first, recent, recent, out var ra, out var rm, out _);
                var last = ContentChart("Recent content (last " + recent + " buckets)", ra, rm);
                last.XStart = c.Instant(first * bucket, "dd/MM HH:mm");
                last.XEnd = c.Instant(hs.Avg.Count * bucket, "dd/MM HH:mm");
                last.XCenter = "bucket = " + c.Duration(bucket);
                charts.Add(last);
            }
        }

        // content per time column: the mean as an area, the max as a line
        private static ChartData ContentChart(string title, float[] avg, float[] max)
        {
            var d = new ChartData { Kind = ChartKind.Area, Title = title, Unit = "items" };
            d.Series.Add(new ChartSeries { Name = "mean", Color = InspectorPalette.Rgb(InspectorPalette.Content), Values = avg.Select(v => (double)v).ToArray() });
            d.Series.Add(new ChartSeries { Name = "max", Color = InspectorPalette.Rgb(InspectorPalette.Max), Values = max.Select(v => (double)v).ToArray() });
            return d;
        }
    }

    /// <summary>
    /// The inspector's view of a resource team (a click on its row in the HUD's Teams panel): its members now (busy, free,
    /// requests waiting), its totals read through <see cref="SimuLean.Results.TeamMetrics"/> (the reader the results and
    /// <c>team()</c> use), and each member's state and utilisation. <b>Read-only</b>.
    /// </summary>
    public static class TeamInspectorReport
    {
        public static InspectorView Build(SimuLean.Resources.ResourceDispatcher team, ElementInspectorContext c)
        {
            double Read(string metric) => SimuLean.Results.TeamMetrics.TryRead(team, metric, c.Now, out double v) ? v : double.NaN;
            double busy = Read(SimuLean.Results.TeamMetrics.Busy), members = team.Members.Count;
            if (members > 0) c.Observed = c.ObservedOf(team.Members[0]);
            var v = new InspectorView
            {
                Title = team.Name,
                Subtitle = "Resource team · " + ElementInspectorContext.N(members) + (members == 1 ? " member" : " members"),
                StateText = ElementInspectorContext.N(busy) + " of " + ElementInspectorContext.N(members) + " busy",
                StateColor = busy > 0 ? InspectorPalette.Busy : InspectorPalette.Idle,
            };
            var k = v.Kpis;
            k.Add(InspectorRow.H("Now"));
            k.Add(new InspectorRow("Busy", ElementInspectorContext.N(busy), null, InspectorPalette.Busy));
            k.Add(new InspectorRow("Free", ElementInspectorContext.N(Read(SimuLean.Results.TeamMetrics.Free)), null, InspectorPalette.Idle));
            k.Add(new InspectorRow("Requests waiting", ElementInspectorContext.N(Read(SimuLean.Results.TeamMetrics.Waiting))));
            // before the totals and a long list of members: what each does next is looked at while it runs
            if (team.Planning != null) PlanRows(team, c, k);
            k.Add(InspectorRow.H("Totals"));
            k.Add(new InspectorRow("Utilisation", ElementInspectorContext.N(100 * Read(SimuLean.Results.ResultMetrics.Utilization), "N1") + " %", "mean of the members"));
            k.Add(new InspectorRow("Requests served", ElementInspectorContext.N(Read(SimuLean.Results.ResultMetrics.Served)), c.Rate(Read(SimuLean.Results.ResultMetrics.Served))));
            k.Add(new InspectorRow("Tasks done", ElementInspectorContext.N(Read(SimuLean.Results.ResultMetrics.Tasks))));
            k.Add(new InspectorRow("Request wait avg", c.Duration(Read(SimuLean.Results.ResultMetrics.RequestWaitAvg)),
                                   "requests waiting avg " + ElementInspectorContext.N(Read(SimuLean.Results.ResultMetrics.RequestsWaitingAvg), "N2")));
            double distance = Read(SimuLean.Results.ResultMetrics.Distance);
            if (!double.IsNaN(distance))
                k.Add(new InspectorRow("Distance travelled", ElementInspectorContext.N(distance, "N0"),
                                       "loaded " + ElementInspectorContext.N(Read(SimuLean.Results.ResultMetrics.DistanceLoaded), "N0")));
            k.Add(InspectorRow.H("Members"));
            foreach (var m in team.Members)
            {
                string state = m.CurrentState.Name;
                k.Add(new InspectorRow(m.Name, InspectorPalette.StateText(state), ElementInspectorContext.N(100 * m.Utilization, "N0") + " % busy",
                                       InspectorPalette.StateColor(state)));
            }

            var d = v.Detail;
            d.Add(InspectorRow.H("Team"));
            d.Add(new InspectorRow("Members", ElementInspectorContext.N(members)));
            d.Add(new InspectorRow("Pre-emptive", team.Preemptive ? "yes" : "no"));
            foreach (var m in team.Members) d.Add(new InspectorRow(m.Name, m.Mode.ToString()));
            return v;
        }

        // the planner, and what is left of its last plan: each member's next step, and those after it under it
        private static void PlanRows(SimuLean.Resources.ResourceDispatcher team, ElementInspectorContext c, List<InspectorRow> k)
        {
            var planning = team.Planning;
            k.Add(InspectorRow.H("Plan"));
            k.Add(new InspectorRow("Planner", planning.Name, ElementInspectorContext.N(planning.Plans) + (planning.Plans == 1 ? " plan" : " plans")));
            var plan = planning.Told();
            if (plan != null && !double.IsNaN(plan.NoPlanAt)) k.Add(new InspectorRow("Last answer", "no plan", "at " + c.Instant(plan.NoPlanAt)));
            if (plan == null || double.IsNaN(plan.MadeAt)) { k.Add(new InspectorRow("Last plan", "none yet")); return; }
            k.Add(new InspectorRow("Last plan", c.Instant(plan.MadeAt), double.IsNaN(plan.TakesEffectAt) ? null : "takes effect at " + c.Instant(plan.TakesEffectAt)));
            int kept = SimuLean.Resources.RequestWait.Kept(team);
            if (kept > 0) k.Add(new InspectorRow("Kept for later", ElementInspectorContext.N(kept), "waiting requests that it gives to nobody"));
            foreach (var m in plan.Members)
                k.Add(new InspectorRow(m.Name, m.Next.Count > 0 ? m.Next[0] : "nothing left of it",
                                       m.Next.Count > 1 || m.More > 0 ? "then " + m.Text(1) : null));
        }

        /// <summary>That the planner of <paramref name="team"/> keeps <paramref name="request"/> for later, as a row (null: it does not):
        /// what <c>simulean_diagnose</c> gives as <c>heldBy</c>.</summary>
        internal static InspectorRow KeptRow(SimuLean.Resources.ResourceDispatcher team, SimuLean.Resources.ResourceRequest request)
            => SimuLean.Resources.RequestWait.KeptBy(team, request) is string planner ? new InspectorRow("Kept for later", "by the planner " + planner + " of " + team.Name) : null;

        /// <summary>When the destination of <paramref name="request"/> starts to take its load, as a row (null: it does already): a fact
        /// (<c>opensAt</c> in <c>simulean_diagnose</c>), not why the load waits.</summary>
        internal static InspectorRow OpensRow(SimuLean.Resources.ResourceRequest request, ElementInspectorContext c)
        {
            double opens = SimuLean.Resources.RequestWait.OpensAt(request, c.Now);
            return double.IsNaN(opens) ? null : new InspectorRow("Destination opens", c.Instant(opens), request.Destination != null ? NameOf(request.Destination) : null);
        }

        private static string NameOf(Element e) => ElementInspectorReport.NameOf(e);
    }
}
