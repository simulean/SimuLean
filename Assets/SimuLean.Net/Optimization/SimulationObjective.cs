using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Expressions;
using SimuLean.Headless;
using SimuLean.Results;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>Where an observed value comes from.</summary>
    public enum MetricScope { Element, Team, List, Model, Reaction, Downtime, Traffic }

    /// <summary>
    /// An observed value of a run: a statistic of an element, a resource team or a list, by name (see
    /// <see cref="MetricCatalog"/>). <see cref="Name"/> is any text (<c>Pick 1</c>); a formula reads it by its word
    /// (<see cref="StudyOptions.NameOf"/>: <c>Pick_1</c>).
    /// </summary>
    public sealed class ModelMetric
    {
        public string Name { get; set; }
        public MetricScope Scope { get; set; }
        public string Target { get; set; }
        public string Statistic { get; set; }

        public ModelMetric() { }
        public ModelMetric(string name, MetricScope scope, string target, string statistic)
        {
            Name = name; Scope = scope; Target = target; Statistic = statistic;
        }
    }

    /// <summary>The statistics a run offers (<see cref="ResultMetrics"/>), and how a metric is read from a run's results.</summary>
    public static class MetricCatalog
    {
        /// <summary>Element statistics (plus <c>state:NAME</c>, the share of time in a state).</summary>
        public static IReadOnlyList<string> ElementStatistics => ResultMetrics.Element;
        public static IReadOnlyList<string> TeamStatistics => ResultMetrics.Team;
        /// <summary>List statistics (plus <c>field:F:push_avg</c> / <c>pull_avg</c> / <c>pull_max</c>).</summary>
        public static IReadOnlyList<string> ListStatistics => ResultMetrics.List;
        /// <summary>The model's statistics: end time, makespan, deadlocked, … — no target.</summary>
        public static IReadOnlyList<string> ModelStatistics => ResultMetrics.Model;
        /// <summary>A reaction's statistics: fired, not_met.</summary>
        public static IReadOnlyList<string> ReactionStatistics => ResultMetrics.Reaction;
        /// <summary>The traffic's statistics (<c>traffic.deadlocks_resolved</c>; no target): waits, wait_total,
        /// deadlocks_resolved, wait_max, idle_passes and uncertified_entries (the last two 0 on a network that does not reserve its nodes).</summary>
        public static readonly IReadOnlyList<string> TrafficStatistics = new[]
            { ResultMetrics.Waits, ResultMetrics.WaitTotal, ResultMetrics.DeadlocksResolved, ResultMetrics.IdlePasses, ResultMetrics.UncertifiedEntries, ResultMetrics.WaitMax };
        /// <summary>A downtime's statistics (<c>downtime:Id.stops</c>): stops, downtime_total (time stopped),
        /// downtime_scheduled (stop time as scheduled); with a repair crew also repairs, repair_waits, repair_wait_avg,
        /// repair_time_avg.</summary>
        public static readonly IReadOnlyList<string> DowntimeStatistics = new[]
            { ResultMetrics.Stops, ResultMetrics.DowntimeTotal, ResultMetrics.DowntimeScheduled, ResultMetrics.Repairs, ResultMetrics.RepairWaits, ResultMetrics.RepairWaitAvg, ResultMetrics.RepairTimeAvg };

        // Preemption statistics appear only where some use of the team has a preemption mode; elsewhere nothing was
        // ever interrupted, and they read 0 (a study may switch the mode on and off between its scenarios).
        // Fleet distances likewise: only a team that moves has them; a study may switch its travel between scenarios.
        // Energy likewise: only a team with an energy group has it (its mean charge reads NaN without one). Re-routes
        // likewise: only a team that re-routes round closed crossings counts them; re-targets only a team that follows riding
        // elements. A planner's counts likewise: a study compares a team with one and without; the lateness of a team without
        // due times is 0, and so are the rounds of one without a capacity.
        private static readonly string[] TeamPreemption =
            { ResultMetrics.Preemptions, ResultMetrics.Interruptions, ResultMetrics.Distance, ResultMetrics.DistanceLoaded, ResultMetrics.DistanceEmpty, ResultMetrics.EmptyTrips,
              ResultMetrics.ChargeAvg, ResultMetrics.ChargingAvg, ResultMetrics.Charges, ResultMetrics.Reroutes, ResultMetrics.Retargets,
              ResultMetrics.Plans, ResultMetrics.ServedOutsidePlan, ResultMetrics.PlanChanges, ResultMetrics.PlanDropped, ResultMetrics.PredictionErrorAvg,
              ResultMetrics.DueDone, ResultMetrics.LateDone, ResultMetrics.TardinessAvg, ResultMetrics.TardinessMax, ResultMetrics.LateOpen,
              ResultMetrics.Rounds, ResultMetrics.RoundLoadsAvg, ResultMetrics.RoundFillAvg, ResultMetrics.RoundTimeAvg };

        /// <summary>Every statistic a team metric (<c>team:T.statistic</c>) reads: <see cref="ResultMetrics.Team"/> and the
        /// preemption counts (0 without a preemption mode), the fleet distances (0 for a team that does not move) and the
        /// energy (charges and charging 0, the mean charge NaN without an energy group) and the planner's counts (0 without one); <c>state:NAME</c> comes on top.</summary>
        public static IReadOnlyList<string> TeamMetricStatistics => System.Linq.Enumerable.ToList(System.Linq.Enumerable.Concat(ResultMetrics.Team, TeamPreemption));
        private static readonly string[] ElementPreemption = { ResultMetrics.Interruptions, ResultMetrics.InterruptedTime, ResultMetrics.InterruptedTimeAvg,
                                                               // setups: a station without a setup rule set up 0 times
                                                               // (a study may switch setup.when between its scenarios)
                                                               ResultMetrics.Setups, ResultMetrics.SetupTime, ResultMetrics.SetupTimeAvg,
                                                               // a source that does not lose its arrivals lost none (arrivalsOnStop may vary too)
                                                               ResultMetrics.LostArrivals,
                                                               // a wait without a max wait timed out 0 times (a study may vary maxWait
                                                               // to 0 = none)
                                                               ResultMetrics.Timeouts, ResultMetrics.TimeoutsOf(WaitKind.Resource),
                                                               ResultMetrics.TimeoutsOf(WaitKind.Queue), ResultMetrics.TimeoutsOf(WaitKind.ListPull) };
        private static readonly string[] Repair = { ResultMetrics.Repairs, ResultMetrics.RepairWaits, ResultMetrics.RepairWaitAvg, ResultMetrics.RepairTimeAvg };

        /// <summary>Reads a metric of a finished run; <paramref name="model"/> is only needed for <c>member:</c> metrics.</summary>
        public static double Read(ModelMetric m, RunResults results, HeadlessModelFactory model = null)
        {
            m = AtPort(m, results);
            var scope = ScopeOf(m);
            string kind = KindOf(m);
            ResultObject o;
            try { o = results.FindUnique(scope, scope == ResultScope.Model ? "model" : scope == ResultScope.Traffic ? "traffic" : m.Target); }
            catch (ArgumentException e) { throw new ArgumentException($"Metric '{m.Name}': {e.Message}", e); }
            // a run without traffic control (a scenario switched it off): not reached, as a model time never reached
            if (o == null && scope == ResultScope.Traffic) return double.NaN;
            if (o == null && scope == ResultScope.Downtime && TargetsOf(m.Target, results).Count > 0) return Aggregate(m, TargetsOf(m.Target, results));
            if (o == null) throw new ArgumentException($"Metric '{m.Name}': no {kind} '{m.Target}'.");
            string statistic = m.Statistic ?? "";
            if (scope == ResultScope.Element && statistic.StartsWith("member:", StringComparison.Ordinal))
            {
                Element e = ElementOf(o, model) ?? throw new ArgumentException($"Metric '{m.Name}': '{statistic}' needs the run model.");
                return Member(e, statistic.Substring(7), m.Name);
            }
            if (scope == ResultScope.Element && ResultMetrics.IsProperty(statistic))
            {
                Element e = ElementOf(o, model) ?? throw new ArgumentException($"Metric '{m.Name}': '{statistic}' needs the run model.");
                return PropertyValue(e, statistic.Substring(ResultMetrics.PropertyPrefix.Length).Trim(), m.Name);
            }
            if (o.TryGet(statistic, out double v)) return v;
            // a network that does not reserve its nodes drives past no idle vehicle (a study may switch node capacity)
            if (scope == ResultScope.Traffic && (statistic == ResultMetrics.IdlePasses || statistic == ResultMetrics.UncertifiedEntries)) return 0;
            // on-shift utilisation of an element never off shift (no shift, or a run that ends before one): its utilisation
            if (scope == ResultScope.Element && statistic == ResultMetrics.UtilizationOnShift && ElementOf(o, model) is Element ue
                && !(ue.GetStateRatio(ElementState.OFF_SHIFT) >= 1))
                return o.TryGet(ResultMetrics.Utilization, out double u) ? u : double.NaN;
            // a tally the element defines that got no value in this run (no item, a label never set): count 0, the
            // others NaN — not an unknown statistic, which failed the whole replication and lost its other metrics
            if (scope == ResultScope.Element && ResultMetrics.IsTally(statistic) && ElementOf(o, model) is Element te
                && TryParseTally(statistic, out string tally, out string tallyStat) && TallyNames(te).Contains(tally)
                && System.Linq.Enumerable.Contains(ResultMetrics.TallyStatistics, tallyStat))
                return tallyStat == ResultMetrics.TallyCount ? 0 : double.NaN;
            // a model time not reached (no makespan: nothing reached a sink; no deadlock / empty time) is NaN
            if (scope == ResultScope.Model && System.Linq.Enumerable.Contains(ResultMetrics.Model, statistic)) return double.NaN;
            // the time of the last entry or exit of an element nothing entered or left: not reached, as a model time
            if (scope == ResultScope.Element && (statistic == ResultMetrics.LastEntry || statistic == ResultMetrics.LastExit)) return double.NaN;
            // A state never entered or a field never recorded is 0; anything else is not a statistic of the scope.
            if ((ResultMetrics.IsState(statistic) && (scope == ResultScope.Element || scope == ResultScope.Team)) || (ResultMetrics.IsField(statistic) && scope == ResultScope.List)) return 0;
            // a team without batteries has no mean charge (0 would read as always flat); its charges and charging are 0
            if (scope == ResultScope.Team && statistic == ResultMetrics.ChargeAvg) return double.NaN;
            if ((scope == ResultScope.Team && Array.IndexOf(TeamPreemption, statistic) >= 0)
                || (scope == ResultScope.Element && Array.IndexOf(ElementPreemption, statistic) >= 0)) return 0;
            if (scope == ResultScope.Downtime && Array.IndexOf(Repair, statistic) >= 0)
                throw new ArgumentException($"Metric '{m.Name}': '{statistic}' is a statistic of a downtime repaired by a crew, and " +
                                            $"downtime '{m.Target}' has none (Repair by: a team).");
            throw new ArgumentException($"Metric '{m.Name}': unknown statistic '{statistic}' for a {kind}." + OwnerHint(scope, statistic));
        }

        // a statistic only some element types keep: which, and what to use elsewhere
        private static string OwnerHint(ResultScope scope, string statistic)
        {
            // the network's traffic is one object for the model, whichever team drives on it
            if (scope == ResultScope.Team && statistic.StartsWith(Results.Live.MetricPath.TrafficPrefix, StringComparison.Ordinal))
                return $" The traffic is the model's, not a team's: write '{statistic}'.";
            if (scope != ResultScope.Element) return "";
            if (System.Linq.Enumerable.Contains(ResultMetrics.QueueStay, statistic))
                return $" '{statistic}' is a Queue's (the only element that keeps its stays); elsewhere label the entry (entryLabels = tin = now()) and tally on the next element (tallies = stay = now() - item.tin), read as tally:stay:p90.";
            if (System.Linq.Enumerable.Contains(ResultMetrics.TimeInSystem, statistic))
                return $" '{statistic}' is a Sink's (the time in system of the items it receives); elsewhere a tally tis = age, read as tally:tis:mean.";
            return "";
        }

        /// <summary>The objects of a downtime that runs on several targets (one generator each: <c>Id@target</c>).</summary>
        private static List<ResultObject> TargetsOf(string downtime, RunResults results)
        {
            var each = new List<ResultObject>();
            if (string.IsNullOrEmpty(downtime) || downtime.Contains("@")) return each;
            foreach (var x in results.Of(ResultScope.Downtime))
                if (x.Id != null && x.Id.StartsWith(downtime + "@", StringComparison.Ordinal)) each.Add(x);
            return each;
        }

        /// <summary>
        /// A downtime's statistic over all its targets (<c>downtime:Id.stat</c> without <c>@target</c>): stops,
        /// downtime_total, downtime_scheduled, repairs and repair_waits summed; repair_wait_avg the mean over every crew arrived (each target's
        /// mean weighted by its repair_waits) and repair_time_avg over every repair completed (weighted by its repairs) —
        /// each mean by its own count, so a repair still open at the end counts in the wait and not in the time; NaN when
        /// that count is 0 on every target.
        /// </summary>
        private static double Aggregate(ModelMetric m, List<ResultObject> each)
        {
            string statistic = m.Statistic ?? "";
            bool average = statistic == ResultMetrics.RepairWaitAvg || statistic == ResultMetrics.RepairTimeAvg;
            if (!System.Linq.Enumerable.Contains(DowntimeStatistics, statistic))
                throw new ArgumentException($"Metric '{m.Name}': unknown statistic '{statistic}' for a downtime.");
            double sum = 0, weight = 0;
            foreach (var o in each)
            {
                if (!o.TryGet(statistic, out double v))
                {
                    if (Array.IndexOf(Repair, statistic) >= 0)
                        throw new ArgumentException($"Metric '{m.Name}': '{statistic}' is a statistic of a downtime repaired by a crew, and " +
                                                    $"downtime '{m.Target}' has none (Repair by: a team).");
                    continue;
                }
                if (!average) { sum += v; continue; }
                double n = o.TryGet(statistic == ResultMetrics.RepairWaitAvg ? ResultMetrics.RepairWaits : ResultMetrics.Repairs, out double r) ? r : 0;
                if (n > 0 && !double.IsNaN(v)) { sum += v * n; weight += n; }
            }
            return average ? (weight > 0 ? sum / weight : double.NaN) : sum;
        }

        private static ResultScope ScopeOf(ModelMetric m)
            => m.Scope == MetricScope.Team ? ResultScope.Team : m.Scope == MetricScope.List ? ResultScope.List
             : m.Scope == MetricScope.Model ? ResultScope.Model : m.Scope == MetricScope.Reaction ? ResultScope.Reaction
             : m.Scope == MetricScope.Downtime ? ResultScope.Downtime : m.Scope == MetricScope.Traffic ? ResultScope.Traffic
             : ResultScope.Element;

        /// <summary>The results scope a metric scope reads.</summary>
        public static ResultScope ResultScopeOf(MetricScope scope) => ScopeOf(new ModelMetric { Scope = scope });

        private static string KindOf(ModelMetric m) => m.Scope == MetricScope.Team ? "resource team" : m.Scope.ToString().ToLowerInvariant();

        /// <summary>
        /// Why a metric cannot be read from a model's results (null = it can), checked on a built model before the runs
        /// an unknown or ambiguous target, an unknown statistic, or a state no element has — which a run reads
        /// as 0, indistinguishable from a state never entered. Each problem names the closest options ("did you mean").
        /// </summary>
        public static string Problem(ModelMetric m, RunResults results, HeadlessModelFactory model = null)
        {
            m = AtPort(m, results);
            var scope = ScopeOf(m);
            string kind = KindOf(m), statistic = m.Statistic ?? "";
            ResultObject o;
            try { o = results.FindUnique(scope, scope == ResultScope.Model ? "model" : scope == ResultScope.Traffic ? "traffic" : m.Target); }
            catch (ArgumentException e) { return $"Metric '{m.Name}': {e.Message}"; }
            if (o == null && scope == ResultScope.Traffic)
                return $"Metric '{m.Name}': the model has no traffic control (a team with traffic on a network).";
            if (o == null)
            {
                var names = new List<string>();
                // downtimes by their config id (a downtime's name is "id:target"), the other scopes by name
                foreach (var x in results.Of(scope)) names.Add(scope == ResultScope.Downtime ? x.Id : x.Name);
                // a downtime on several targets (elements, a team's members): one object each, read together (Aggregate)
                if (scope == ResultScope.Downtime && TargetsOf(m.Target, results).Count > 0)
                {
                    try { Read(m, results, model); return null; }
                    catch (ArgumentException e) { return e.Message + $" Statistics of a downtime: {string.Join(", ", DowntimeStatistics)}." + NameSuggestions.DidYouMean(statistic, DowntimeStatistics); }
                }
                return $"Metric '{m.Name}': no {kind} '{m.Target}' in the model ({kind}s: " +
                       (names.Count == 0 ? "none" : string.Join(", ", names)) + ")." + MemberHint(m, results) + ScopeHint(m, results) + PartsHint(m, results, model) +
                       NameSuggestions.DidYouMean(m.Target, names);
            }
            if ((scope == ResultScope.Element || scope == ResultScope.Team || scope == ResultScope.Resource) && ResultMetrics.IsState(statistic))
            {
                // a team's / member's states too (a misspelt one read 0); the resource states are registered
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SimuLean.Resources.ResourceStates).TypeHandle);
                string state = statistic.Substring(ResultMetrics.StatePrefix.Length);
                return ElementState.IsKnown(state) ? null
                     : $"Metric '{m.Name}': no state '{state}' (states: {string.Join(", ", Sorted(ElementState.KnownNames))})." +
                       NameSuggestions.DidYouMean(state, ElementState.KnownNames);
            }
            // an element's property: it exists when the model is built, or a reaction writes it
            if (scope == ResultScope.Element && ResultMetrics.IsProperty(statistic))
                return PropertyProblem(m, o, model);
            // an element's tally: its name is known once the model is built (its values only after the run)
            if (scope == ResultScope.Element && ResultMetrics.IsTally(statistic) && ElementOf(o, model) is Element te)
                return TallyProblem(m, te, statistic);
            // tallies without the model and list fields appear with the first value recorded: not checkable before the run
            if ((scope == ResultScope.Element && ResultMetrics.IsTally(statistic)) || (scope == ResultScope.List && ResultMetrics.IsField(statistic)))
                return null;
            try { Read(m, results, model); return null; }
            catch (ArgumentException e)
            {
                var known = new List<string>(scope == ResultScope.Downtime ? DowntimeStatistics : scope == ResultScope.Traffic ? TrafficStatistics : ResultMetrics.Of(scope));
                if (scope == ResultScope.Team) known.AddRange(TeamPreemption);
                if (scope == ResultScope.Element) known.AddRange(ElementPreemption);
                foreach (var kv in o.Metrics) if (!known.Contains(kv.Key)) known.Add(kv.Key);
                return e.Message + $" Statistics of a {kind}: {string.Join(", ", known)}." + NameSuggestions.DidYouMean(statistic, known) +
                       (scope == ResultScope.Element ? PortHint(o, results, statistic) : "");
            }
        }

        /// <summary>
        /// A named port's statistic, <c>Owner.Port.statistic</c> (<c>line.seats.input</c>): the path splits at the owner — the
        /// longest name of the model — so the statistic reads <c>Port.statistic</c>; this aims the metric at the port's object
        /// instead (<see cref="RunResults.FindPort"/>; the longest port name first: <c>line.seats.callOff.output</c>). Any other
        /// metric is returned as it is. The value is still the results' (statistics have one reader).
        /// </summary>
        internal static ModelMetric AtPort(ModelMetric m, RunResults results)
        {
            string s = m?.Statistic;
            if (m == null || results == null || m.Scope != MetricScope.Element || string.IsNullOrEmpty(s) || s.IndexOf('.') <= 0) return m;
            for (int dot = s.LastIndexOf('.'); dot > 0; dot = s.LastIndexOf('.', dot - 1))
            {
                if (dot == s.Length - 1) continue;
                var port = results.FindPort(m.Target + "." + s.Substring(0, dot));
                if (port != null) return new ModelMetric(m.Name, MetricScope.Element, port.Id, s.Substring(dot + 1));
            }
            return m;
        }

        // " 'line' has named ports (line.seats, …): a port's statistic is line.seats.input." when the statistic looks like one
        private static string PortHint(ResultObject owner, RunResults results, string statistic)
        {
            var ports = results.PortNames(owner);
            if (ports.Count == 0) return "";
            return $" '{owner.Name}' has named ports ({string.Join(", ", ports.Take(8))}{(ports.Count > 8 ? ", …" : "")}): a port's statistic is " +
                   $"'{ports[0]}.{ResultMetrics.Input}'." +
                   (statistic.IndexOf('.') > 0 ? NameSuggestions.DidYouMean(owner.Name + "." + statistic.Substring(0, statistic.LastIndexOf('.')), ports) : "");
        }

        // tally:NAME[split]:STAT → NAME, STAT
        private static bool TryParseTally(string statistic, out string name, out string stat)
        {
            name = stat = null;
            string rest = statistic.Substring(ResultMetrics.TallyPrefix.Length);
            int colon = rest.LastIndexOf(':');
            if (colon <= 0) return false;
            stat = rest.Substring(colon + 1).Trim();
            name = rest.Substring(0, colon);
            int bracket = name.IndexOf('[');
            if (bracket >= 0) name = name.Substring(0, bracket);
            name = name.Trim();
            return name.Length > 0;
        }

        private static List<string> TallyNames(Element e)
            => e.StatsCollector?.Tallies?.Names is IReadOnlyList<string> names ? new List<string>(names) : new List<string>();

        // validate: a tally the element does not define, or a statistic tallies do not have, failed only at run time
        private static string TallyProblem(ModelMetric m, Element e, string statistic)
        {
            if (!TryParseTally(statistic, out string name, out string stat))
                return $"Metric '{m.Name}': '{statistic}' is not tally:NAME:STATISTIC (e.g. tally:time_in_system:mean).";
            var names = TallyNames(e);
            if (!names.Contains(name))
                return $"Metric '{m.Name}': '{e.Name}' has no tally '{name}' (tallies: {(names.Count == 0 ? "none" : string.Join(", ", names))}). " +
                       $"Define it: simulean_set object={e.Name} key=tallies value=\"{name} = age\"." + NameSuggestions.DidYouMean(name, names);
            if (!System.Linq.Enumerable.Contains(ResultMetrics.TallyStatistics, stat))
                return $"Metric '{m.Name}': unknown statistic '{stat}' of a tally. Statistics of a tally: {string.Join(", ", ResultMetrics.TallyStatistics)}." +
                       NameSuggestions.DidYouMean(stat, ResultMetrics.TallyStatistics);
            return null;
        }

        /// <summary>" 'X' is a member of team 'T': …" when the target is a resource (a team member), not a team or an element:
        /// metrics read teams (<c>team:T.utilization</c>), not single members.</summary>
        private static string MemberHint(ModelMetric m, RunResults results)
        {
            foreach (var r in results.Of(ResultScope.Resource))
                if (string.Equals(r.Name, m.Target, StringComparison.OrdinalIgnoreCase))
                    return MemberHint(r.Name, r.Group, m.Statistic);
            return "";
        }

        /// <summary>" 'X' is a resource team: …" when an element metric names a team, downtime, list or reaction: those
        /// are read through their scope prefix (<c>team:X.utilization</c>), and a bare name only finds elements.</summary>
        private static string ScopeHint(ModelMetric m, RunResults results)
        {
            if (m.Scope != MetricScope.Element) return "";
            foreach (var (scope, kind, prefix) in new[] { (ResultScope.Team, "a resource team", "team"), (ResultScope.Downtime, "a downtime", "downtime"),
                                                          (ResultScope.List, "a list", "list"), (ResultScope.Reaction, "a reaction", "reaction") })
                foreach (var x in results.Of(scope))
                    if (string.Equals(scope == ResultScope.Downtime ? x.Id : x.Name, m.Target, StringComparison.OrdinalIgnoreCase))
                        return $" '{m.Target}' is {kind}: write '{prefix}:{(scope == ResultScope.Downtime ? x.Id : x.Name)}." +
                               $"{(string.IsNullOrEmpty(m.Statistic) ? "<statistic>" : m.Statistic)}'.";
            return "";
        }

        // an element that is several in the model (a cross-belt sorter): its results are its parts'
        private static string PartsHint(ModelMetric m, RunResults results, HeadlessModelFactory model)
        {
            if (m.Scope != MetricScope.Element || model == null || string.IsNullOrEmpty(m.Target)) return "";
            // a part is named after its element: <element>_<part>
            string owner = null;
            foreach (var x in results.Of(ResultScope.Element))
                if (x.Name.StartsWith(m.Target + "_", StringComparison.Ordinal) && x.Name.LastIndexOf('_') == m.Target.Length
                    && model.CompositeOf.TryGetValue(x.Id ?? "", out owner)) break;
            var parts = new List<string>();
            foreach (var x in results.Of(ResultScope.Element))
                if (owner != null && model.CompositeOf.TryGetValue(x.Id ?? "", out string of) && of == owner) parts.Add(x.Name);
            return parts.Count == 0 ? "" : $" '{m.Target}' is several elements in the results, its first the one items enter by: {string.Join(", ", parts)}. " +
                                           $"Write e.g. '{parts[0]}.{(string.IsNullOrEmpty(m.Statistic) ? ResultMetrics.Input : m.Statistic)}'.";
        }

        /// <summary>The sentence of <see cref="MemberHint(ModelMetric, RunResults)"/> for a member of <paramref name="team"/>.</summary>
        public static string MemberHint(string member, string team, string statistic)
            => $" '{member}' is a member of team '{team}': a metric reads the team, e.g. " +
               $"'team:{team}.{(string.IsNullOrEmpty(statistic) ? ResultMetrics.Utilization : statistic)}' " +
               $"(team statistics: {string.Join(", ", ResultMetrics.Team)}).";

        private static List<string> Sorted(IEnumerable<string> names)
        {
            var l = new List<string>(names);
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        private static Element ElementOf(ResultObject o, HeadlessModelFactory model)
        {
            if (model == null) return null;
            foreach (var kv in model.GetAllElements()) if (kv.Key == o.Id) return kv.Value;
            // a named port's object (id ownerId/port): the owner's port
            int slash = o.Id?.LastIndexOf('/') ?? -1;
            if (slash > 0 && model.GetAllElements().TryGetValue(o.Id.Substring(0, slash), out var owner) && owner is IPortedElement ported)
                return ported.GetPort(o.Id.Substring(slash + 1));
            return null;
        }

        /// <summary>
        /// <c>property:NAME</c> — the element's user property at the end of the run (a number; a text property
        /// fails, naming it). The value as the run left it: what reactions set, or the build value.
        /// </summary>
        private static double PropertyValue(Element e, string name, string metric)
        {
            if (e.HasProperties && e.Properties.TryGetDouble(name, out double v)) return v;
            if (e.HasProperties && e.Properties.Has(name))
                throw new ArgumentException($"Metric '{metric}': property '{name}' of '{e.Name}' is not a number ({e.Properties.GetText(name)}).");
            throw new ArgumentException($"Metric '{metric}': '{e.Name}' has no property '{name}'" + PropertyNames(e) +
                                        NameSuggestions.DidYouMean(name, e.HasProperties ? e.Properties.Names : new List<string>()));
        }

        private static string PropertyNames(Element e)
            => " (properties: " + (e.HasProperties && e.Properties.Count > 0 ? string.Join(", ", e.Properties.Names) : "none") + ").";

        // validate (Study.Check): an unknown property — none at the build and no reaction writes it — fails with a did-you-mean
        private static string PropertyProblem(ModelMetric m, ResultObject o, HeadlessModelFactory model)
        {
            string name = (m.Statistic ?? "").Substring(ResultMetrics.PropertyPrefix.Length).Trim();
            var e = ElementOf(o, model);
            if (e == null) return null;   // no model to look at: read after the run
            if (name.Length == 0) return $"Metric '{m.Name}': 'property:' needs a property name (property:late).";
            if (e.HasProperties && e.Properties.Has(name))
                return e.Properties.TryGetDouble(name, out _) ? null
                     : $"Metric '{m.Name}': property '{name}' of '{e.Name}' is not a number ({e.Properties.GetText(name)}).";
            if (model.ReactionsById != null)
                foreach (var r in model.ReactionsById.Values)
                    foreach (var a in r.Actions)
                        if (a.Kind == SimuLean.Signals.ReactionActionKind.SetElementProperty && a.Name == name) return null;
            return $"Metric '{m.Name}': '{e.Name}' has no property '{name}'" + PropertyNames(e) +
                   " Give it the property (simulean_set key=properties." + name + ") or have a reaction set it." +
                   NameSuggestions.DidYouMean(name, e.HasProperties ? e.Properties.Names : new List<string>());
        }

        /// <summary>
        /// <c>member:Name</c> — a public number of the element's engine class that the catalog does not list (a property or
        /// a method without parameters, e.g. <c>member:GetMeanServiceTime</c>, <c>member:CompletedTaskCount</c>).
        /// </summary>
        private static double Member(Element e, string name, string metric)
        {
            var type = e.GetType();
            var property = type.GetProperty(name);
            if (property != null && property.GetIndexParameters().Length == 0) return Convert.ToDouble(property.GetValue(e));
            var method = type.GetMethod(name, Type.EmptyTypes);
            if (method != null && method.ReturnType != typeof(void)) return Convert.ToDouble(method.Invoke(e, null));
            throw new ArgumentException($"Metric '{metric}': {type.Name} has no public number '{name}'.");
        }
    }

    /// <summary>
    /// The objective of a simulation optimisation: each candidate is applied to a copy of the model config
    /// (<see cref="ModelParameter"/>s), the model is built and run headless — <see cref="Replications"/> times, with the
    /// seeds <see cref="BaseSeed"/>, +1, … (the same for every candidate: common random numbers) — the
    /// <see cref="Metrics"/> are averaged and the <see cref="Fitness"/> expression (the common syntax; metric names as
    /// variables, and the numeric parameters by name, both as <see cref="StudyOptions.NameOf"/> writes them — e.g. <c>throughput - 50 * operators</c> with a team-size parameter
    /// <c>operators</c>) is maximised. <c>&lt;metric&gt;_p80</c> is the value that 80 of each 100 replications do not go over (any whole
    /// number from 0 to 100): a plan by the end it can promise, not by the mean one. Thread-safe.
    /// </summary>
    public sealed class SimulationObjective : IObjective
    {
        private readonly SimulationConfig template;
        private readonly Expression fitness;

        public IReadOnlyList<ModelParameter> Parameters { get; }
        public IReadOnlyList<ModelMetric> Metrics { get; }
        public int Replications { get; set; } = 1;
        public int BaseSeed { get; set; }
        /// <summary>Simulated time of each run (0 = the config's MaxSimulationTime).</summary>
        public double RunTime { get; set; }
        /// <summary>What is wrong when the runs end before the model's warm-up does; null when they do not
        /// (<see cref="Study.WarmupNotReached(out bool)"/>).</summary>
        public string WarmupNotReached(out bool never) => Study.WarmupNotReached(template, TimeOf(template), false, out never);

        /// <summary>Writes in <paramref name="set"/> that its runs ended before the model's warm-up did, and which one it was
        /// (<see cref="Study.WarmupNotReachedKey"/>, <see cref="Study.ModelWarmupKey"/>), so that whoever reads the figures later is
        /// told as the one who asked for them was. Nothing when they got past it.</summary>
        /// <returns>Whether it was written.</returns>
        public bool NoteWarmup(ResultSet set)
        {
            if (!(WarmupNotReached(out _) is string told)) return false;
            set.Metadata.Add(new KeyValuePair<string, string>(Study.WarmupNotReachedKey, told));
            set.Metadata.Add(new KeyValuePair<string, string>(Study.ModelWarmupKey, template.WarmupTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            return true;
        }
        /// <summary>The works that its runs go on with from their progress (<see cref="SimulationConfig.StartedFrom"/>).</summary>
        public IReadOnlyList<WorksStarted> StartedFrom => template.StartedFrom;
        private double TimeOf(SimulationConfig config) => RunTime > 0 ? RunTime : config.MaxSimulationTime > 0 ? config.MaxSimulationTime : 100.0;
        /// <summary>Interval of the time series recorded in the runs handed to an inspector (<see cref="Run"/>,
        /// <see cref="Replicate"/>; <see cref="SeriesRecorder"/>); 0 = none. Plain evaluations never record them.</summary>
        public double SeriesInterval { get; set; }
        /// <summary>The inspected runs also keep their detail: their state intervals (<see cref="RunResults.Timeline"/>, the
        /// Gantt), their jobs and the walk grids' footfall (<see cref="RunResults.Footfall"/>).</summary>
        public bool RecordTimeline { get; set; }

        /// <summary>The same problem (model, parameters, metrics and run settings) with another fitness expression.</summary>
        public SimulationObjective WithFitness(string fitnessExpression)
            => new SimulationObjective(template, Parameters, Metrics, fitnessExpression)
            {
                Replications = Replications, BaseSeed = BaseSeed, RunTime = RunTime,
                SeriesInterval = SeriesInterval, RecordTimeline = RecordTimeline,
            };

        public SimulationObjective(SimulationConfig model, IEnumerable<ModelParameter> parameters,
                                   IEnumerable<ModelMetric> metrics, string fitnessExpression)
            : this(model, parameters, metrics, fitnessExpression, copy: true) { }

        /// <param name="copy">False: the problem holds <paramref name="model"/> itself (a caller that only reads the problem's
        /// space and changes neither).</param>
        internal SimulationObjective(SimulationConfig model, IEnumerable<ModelParameter> parameters,
                                     IEnumerable<ModelMetric> metrics, string fitnessExpression, bool copy)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            template = copy ? model.Clone() : model;
            Parameters = new List<ModelParameter>(parameters ?? throw new ArgumentNullException(nameof(parameters)));
            Metrics = new List<ModelMetric>(metrics ?? throw new ArgumentNullException(nameof(metrics)));
            var names = new HashSet<string>();
            var metricOf = new Dictionary<string, string>();   // the word of a formula → the metric's name
            foreach (var m in Metrics)
            {
                if (MetricNameProblem(m.Name) is string problem) throw new ArgumentException(problem);
                string word = StudyOptions.NameOf(m.Name);
                if (metricOf.TryGetValue(word, out string other)) throw new ArgumentException(StudyOptions.Alike(other, m.Name));
                metricOf[word] = m.Name;
                names.Add(word);
            }
            foreach (var p in Parameters)
            {
                var v = p.Variable;
                if (!v.IsNumber || names.Add(StudyOptions.NameOf(v.Name))) continue;
                string word = StudyOptions.NameOf(v.Name);
                throw new ArgumentException(metricOf.TryGetValue(word, out string metric)
                    ? $"'{word}' names both a metric and a parameter in a formula: give the metric '{metric}' another name."
                    : $"'{word}' names two parameters in a formula: '{v.Name}' and another one.");
            }
            try { fitness = Expression.Parse(string.IsNullOrWhiteSpace(fitnessExpression) ? "0" : fitnessExpression, ExpressionContext.Fitness); }
            catch (FormatException e) when (StudyOptions.WordHint(fitnessExpression, metricOf.Values).Length > 0)
            { throw new FormatException(e.Message + StudyOptions.WordHint(fitnessExpression, metricOf.Values), e); }
            foreach (string r in fitness.References)
                if (!names.Contains(r) && PercentileOf(r) is (string metric, double share)) percentiles.Add((r, metric, share));
                else if (!names.Contains(r)) throw new ArgumentException($"Fitness: '{r}' is not a metric or a numeric parameter (a parameter's path is written with _: B1_capacity)." + StudyOptions.WordHint(fitnessExpression, metricOf.Values));
            foreach (var p in Parameters.OfType<ParameterOfAType>())
                if (p.Variable.IsNumber && fitness.References.Contains(StudyOptions.NameOf(p.Variable.Name)) && Parameters[p.TypeIndex].Variable.Options.Any(o => !DistributionKeys.Uses(o, p.Key)))
                    throw new ArgumentException($"Fitness: '{StudyOptions.NameOf(p.Variable.Name)}' has no value in the candidates whose distribution does not use it: leave it out of the fitness, or its type out of the search.");
            BaseSeed = template.UseFixedSeed ? template.Seed : 1;
        }

        // the percentiles of the replications that the fitness reads: their name in it, the metric and the share
        private readonly List<(string name, string metric, double share)> percentiles = new List<(string, string, double)>();

        private (string metric, double share)? PercentileOf(string name)
        {
            int at = name.LastIndexOf("_p", StringComparison.Ordinal);
            return at > 0 && Metrics.FirstOrDefault(m => StudyOptions.NameOf(m.Name) == name.Substring(0, at)) is ModelMetric metric
                   && int.TryParse(name.Substring(at + 2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int p) && p <= 100
                 ? (metric.Name, p / 100.0) : ((string, double)?)null;
        }

        /// <summary>What is wrong with a fitness that reads a percentile and too few replications to have one; null when nothing is.</summary>
        public string TooFewReplications()
        {
            if (percentiles.Count == 0) return null;
            var (name, _, share) = percentiles.OrderByDescending(p => Math.Abs(p.share - 0.5)).First();
            int needed = (int)Math.Ceiling(1 / Math.Max(0.01, Math.Min(share, 1 - share)) - 1e-9);   // one of them, at least, beyond it
            return Replications >= needed ? null
                 : $"The fitness reads {name} with {Replications} replication{(Replications == 1 ? "" : "s")}: too few to tell that percentile from {(Replications == 1 ? "the only value" : "an extreme one")}. " +
                   $"Give it at least {needed}; more, for a steady one.";
        }

        /// <summary>The decision variables, in parameter order (the candidate's variable i is parameter i).</summary>
        public SearchSpace BuildSpace()
        {
            var space = new SearchSpace();
            foreach (var p in Parameters) space.Add(p.Variable);
            for (int i = 0; i < Parameters.Count; i++)
            {
                if (Parameters[i] is ParameterOfAType typed) space.UseOnlyWhen(i, typed.Used);
                foreach (var value in Parameters[i].Starts) space.StartFrom(i, value);
            }
            return space;
        }

        /// <summary>The model config of a candidate (what the evaluation runs).</summary>
        public SimulationConfig ConfigFor(Candidate candidate)
        {
            var config = template.Clone();
            for (int i = 0; i < Parameters.Count; i++) Parameters[i].Apply(config, candidate, i);
            return config;
        }

        public Evaluation Evaluate(Candidate candidate)
        {
            var seeds = new int[Math.Max(1, Replications)];
            for (int r = 0; r < seeds.Length; r++) seeds[r] = BaseSeed + r;
            return Measure(candidate, seeds, null);
        }

        /// <summary>
        /// One run of a candidate with the given model seed (a replication of an experiment): its metrics and fitness;
        /// <paramref name="inspect"/> gets the run's statistics (<see cref="RunResults"/>).
        /// </summary>
        public Evaluation Run(Candidate candidate, int seed, Action<RunResults> inspect = null)
            => Measure(candidate, new[] { seed }, inspect);

        /// <summary>The evaluation of a candidate (every replication, as <see cref="Evaluate"/>) with the statistics of each
        /// replication, in seed order — e.g. to summarise the best solution (<see cref="ResultSummary"/>).</summary>
        public Evaluation Replicate(Candidate candidate, List<RunResults> runs)
        {
            var seeds = new int[Math.Max(1, Replications)];
            for (int r = 0; r < seeds.Length; r++) seeds[r] = BaseSeed + r;
            return Measure(candidate, seeds, runs != null ? runs.Add : (Action<RunResults>)null);
        }

        private Evaluation Measure(Candidate candidate, int[] seeds, Action<RunResults> inspect)
        {
            var config = ConfigFor(candidate);
            double time = TimeOf(config);
            var values = new List<double>[Metrics.Count];
            for (int k = 0; k < values.Length; k++) values[k] = new List<double>(seeds.Length);
            for (int r = 0; r < seeds.Length; r++)
            {
                var clock = new SimClock(seeds[r]);
                using var model = new HeadlessModelFactory(clock) { KeepStateLogs = inspect != null && RecordTimeline };
                model.BuildModel(r == seeds.Length - 1 ? config : config.Clone());   // building may keep references into the config
                if (inspect != null && RecordTimeline) JobRecorder.Attach(model);   // the job Gantt
                model.StartModel();
                var recorder = inspect != null && SeriesInterval > 0 ? new SeriesRecorder(model, SeriesInterval) : null;
                if (recorder != null) recorder.RunTo(time);
                else clock.AdvanceClock(time);
                // (a run shorter than the warm-up is the study's to tell: Study.WarmupNotReached)
                if (model.WarmupTime < time && clock.GetSimulationTime() < model.WarmupTime)
                    clock.Context.Warn(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[SimuLean] The run ended at t = {0:G6}, before its warm-up ({1:G6}) did: " +
                                                     "its statistics are of the whole run. Give it a shorter warm-up, or another end.", clock.GetSimulationTime(), model.WarmupTime));
                if (Metrics.Count == 0 && inspect == null) continue;
                var results = RunResults.Capture(model, null, inspect != null && RecordTimeline, footfall: inspect != null && RecordTimeline);
                recorder?.AddTo(results);
                for (int k = 0; k < Metrics.Count; k++) values[k].Add(MetricCatalog.Read(Metrics[k], results, model));
                inspect?.Invoke(results);
            }
            return Combine(candidate, values, seeds.Length);
        }

        // the replications' metric values (in seed order) → the means and the fitness
        private Evaluation Combine(Candidate candidate, List<double>[] values, int replications)
        {
            var e = new Evaluation();
            for (int k = 0; k < Metrics.Count; k++)
            {
                double sum = 0;
                foreach (double v in values[k]) sum += v;
                e.Metrics[Metrics[k].Name] = sum / replications;
                e.MetricValues[Metrics[k].Name] = values[k];
            }
            foreach (var (name, metric, share) in percentiles) e.Metrics[name] = StudySpec.PercentileOf(e.MetricValues[metric], share);
            var variables = new Dictionary<string, double>();
            foreach (var kv in e.Metrics) variables[StudyOptions.NameOf(kv.Key)] = kv.Value;
            for (int i = 0; i < Parameters.Count; i++)
                if (Parameters[i].Variable.IsNumber) variables[StudyOptions.NameOf(Parameters[i].Variable.Name)] = candidate.Number(i);
            e.Fitness = fitness.Number(new MetricScope(variables));
            return e;
        }

        /// <summary>
        /// The candidates as a batch (a generation sent to the out-of-editor runner): one scenario per
        /// candidate — its model (<see cref="ConfigFor"/>) and <see cref="Replications"/> runs with seeds
        /// <see cref="BaseSeed"/>, +1, … (those of <see cref="Evaluate"/>) —, the metrics, no statistics kept.
        /// <see cref="EvaluationFrom"/> gives each candidate's evaluation from its runs.
        /// </summary>
        public StudyBatch BatchFor(IReadOnlyList<Candidate> candidates)
        {
            var batch = new StudyBatch
            {
                Name = "candidates", Replications = Math.Max(1, Replications), BaseSeed = BaseSeed, RunTime = RunTime,
                RecordStatistics = false, Metrics = new List<ModelMetric>(Metrics),
            };
            for (int i = 0; i < candidates.Count; i++)
            {
                var sc = new StudyBatch.Scenario { Name = "c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Replications = batch.Replications };
                try { sc.Model = ConfigFor(candidates[i]); }
                catch (Exception ex) { sc.Error = ex.GetType().Name + ": " + ex.Message; }
                batch.Scenarios.Add(sc);
            }
            return batch;
        }

        /// <summary>The evaluation of <paramref name="candidate"/> from its runs (<see cref="BatchFor"/>, in replication
        /// order): the same means and fitness as <see cref="Evaluate"/>; a failed run fails the candidate with its error;
        /// null when its runs did not all run (a cancelled batch).</summary>
        public Evaluation EvaluationFrom(Candidate candidate, IReadOnlyList<Results.ResultRun> runs)
        {
            int n = Math.Max(1, Replications);
            var failed = runs.FirstOrDefault(r => r.Error != null);
            if (failed != null) return Evaluation.Failed(failed.Error);
            if (runs.Count < n) return null;
            var values = new List<double>[Metrics.Count];
            for (int k = 0; k < values.Length; k++)
            {
                values[k] = new List<double>(n);
                foreach (var r in runs.OrderBy(r => r.Replication))
                    values[k].Add(r.Metrics.TryGetValue(Metrics[k].Name, out double v) ? v : double.NaN);
            }
            return Combine(candidate, values, n);
        }

        /// <summary>The word by which the fitness reads a parameter: <see cref="StudyOptions.NameOf"/>, which took its place. Published in 1.6.0.</summary>
        public static string FitnessName(string name) => StudyOptions.NameOf(name);

        /// <summary>What is wrong with a metric's name by itself, null when nothing is: it may be any text with a letter or a
        /// digit; a space at either end would not be seen in a table.</summary>
        private static string MetricNameProblem(string name)
            => string.IsNullOrWhiteSpace(name) ? "A metric has no name: give it one (Pick 1, Mean wait)."
             : name != name.Trim() ? $"Metric '{name}' has a space before or after its name: take it out."
             : !name.Any(c => char.IsLetterOrDigit(c) || c == '_') ? $"Metric '{name}': its name needs a letter or a digit (Pick 1, Mean wait)."
             : null;

        private readonly struct MetricScope : IExpressionScope
        {
            private readonly Dictionary<string, double> values;
            public MetricScope(Dictionary<string, double> values) { this.values = values; }
            public double Now => 0;
            public ExprValue Get(string root, string name)
                => root == null && values.TryGetValue(name, out double v) ? ExprValue.Of(v) : ExprValue.None;
        }
    }
}
