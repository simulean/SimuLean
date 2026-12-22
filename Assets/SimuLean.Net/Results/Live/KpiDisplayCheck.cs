using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Headless;

namespace SimuLean.Results.Live
{
    /// <summary>
    /// The build check of the KPI display records (<see cref="SimuLean.Serialization.SimulationConfig.KpiDisplay"/>):
    /// each record parses and names a KPI of the model or a metric path whose object and statistic the built model has —
    /// as the KPIs' own names are checked — so a tile never shows a name that will not resolve.
    /// </summary>
    public static class KpiDisplayCheck
    {
        /// <summary>The parsed records of a built model (null when there is none); every problem fails at once.</summary>
        public static List<KpiDisplay> Build(IEnumerable<string> records, HeadlessModelFactory model)
        {
            List<KpiDisplay> displays;
            try { displays = KpiDisplay.ParseAll(records); }
            catch (FormatException e) { throw new FormatException("KPI display: " + e.Message, e); }
            if (displays == null) return null;
            var problems = new List<string>();
            foreach (var d in displays)
            {
                string p = Problem(d.Name, model);
                if (p != null) problems.Add(p);
            }
            if (problems.Count > 0) throw new FormatException("KPI display names the model does not have:\n- " + string.Join("\n- ", problems));
            return displays;
        }

        /// <summary>Why <paramref name="name"/> does not resolve in <paramref name="model"/> (null: it does).</summary>
        public static string Problem(string name, HeadlessModelFactory model)
        {
            var kpis = model.Kpis?.Names ?? (IReadOnlyList<string>)Array.Empty<string>();
            var kpiSet = new HashSet<string>(kpis, StringComparer.Ordinal);
            if (!MetricPath.TryParse(name, kpiSet, out var path))
                return $"'{name}' is neither a model KPI ({(kpis.Count > 0 ? string.Join(", ", kpis) : "none")}) nor a metric path " +
                       "(Exit.output, team:Ops.utilization, list:Orders.content, model.makespan, traffic.deadlocks_resolved).";
            string m = path.Metric;
            switch (path.Scope)
            {
                case ResultScope.Model:
                    if (ResultMetrics.Model.Contains(m)) return null;
                    if (m.StartsWith(ResultMetrics.KpiPrefix, StringComparison.Ordinal) && kpiSet.Contains(m.Substring(ResultMetrics.KpiPrefix.Length))) return null;
                    return $"'{name}': the model has no statistic '{m}' (one of {string.Join(", ", ResultMetrics.Model)}, or a KPI).";
                case ResultScope.Element:
                {
                    Element e;
                    try { e = model.Find(path.Target) ?? model.FindPort(path.Target); }   // a named port: Owner.Port
                    catch (InvalidOperationException x) { return $"'{name}': {x.Message}"; }
                    if (e == null) return $"'{name}': no element '{path.Target}'.";
                    return ElementMetrics.IsKnown(e, m) ? null : $"'{name}': element '{path.Target}' has no statistic '{m}'.";
                }
                case ResultScope.Team:
                {
                    var team = model.Teams.FirstOrDefault(t => t.Key == path.Target || t.Value.Name == path.Target).Value;
                    if (team == null) return $"'{name}': no team '{path.Target}'.";
                    // what a team metric reads (the live counts free / busy / waiting are not statistics): its own, the
                    // preemption counts, its members' fleet distances and its energy — the study metrics' list, so a path a
                    // study accepts is one a tile can show
                    var statistics = MetricPath.TeamStatistics;
                    return statistics.Contains(m) || ResultMetrics.IsState(m)
                        ? null : $"'{name}': a team has no statistic '{m}' (one of {string.Join(", ", statistics)}, state:NAME).";
                }
                case ResultScope.List:
                {
                    var list = model.Lists.FirstOrDefault(l => l.Key == path.Target || l.Value.Name == path.Target).Value;
                    if (list == null) return $"'{name}': no list '{path.Target}'.";
                    return ListMetrics.IsKnown(list, m) && m != ListMetrics.Pending ? null : $"'{name}': list '{path.Target}' has no statistic '{m}'.";
                }
                case ResultScope.Downtime:
                {
                    // by id or name, and a downtime on several targets by each target's result object: its id or its name
                    // (Id@target, Name@target — RunResults' names, only with several targets; a generator's name may hold ':')
                    bool found = model.DowntimesById.Any(kv => kv.Key == path.Target || kv.Value.Any(g => g.Name == path.Target
                                                              || (kv.Value.Count > 1 && ($"{kv.Key}@{g.Target?.Name}" == path.Target
                                                                                         || $"{g.Name ?? kv.Key}@{g.Target?.Name}" == path.Target))));
                    if (!found) return $"'{name}': no downtime '{path.Target}'.";
                    return ResultMetrics.Downtime.Contains(m) || ResultMetrics.Repair.Contains(m)
                        ? null : $"'{name}': a downtime has no statistic '{m}' (one of {string.Join(", ", ResultMetrics.Downtime)}).";
                }
                case ResultScope.Traffic:
                    if (model.Space?.Traffic == null) return $"'{name}': the model has no traffic control (a team with traffic on a network).";
                    if (ResultMetrics.IsZone(m))
                    {
                        // a traffic zone's statistic: zone:<id>:<statistic>
                        string rest = m.Substring(ResultMetrics.ZonePrefix.Length);
                        int colon = rest.LastIndexOf(':');
                        string zone = colon > 0 ? rest.Substring(0, colon) : rest, stat = colon > 0 ? rest.Substring(colon + 1) : "";
                        if (!model.Space.Traffic.ZoneIds.Contains(zone))
                            return $"'{name}': the network has no traffic zone '{zone}' (zones: {string.Join(", ", model.Space.Traffic.ZoneIds)}).";
                        return ResultMetrics.ZoneStatistics.Contains(stat) ? null
                            : $"'{name}': a traffic zone has no statistic '{stat}' (one of {string.Join(", ", ResultMetrics.ZoneStatistics)}).";
                    }
                    return ResultMetrics.Traffic.Contains(m) || m == ResultMetrics.IdlePasses || m == ResultMetrics.UncertifiedEntries || m == ResultMetrics.WaitMax
                        ? null : $"'{name}': the traffic has no statistic '{m}' (one of {string.Join(", ", ResultMetrics.Traffic)}, {ResultMetrics.IdlePasses}, {ResultMetrics.UncertifiedEntries}, {ResultMetrics.WaitMax}).";
                case ResultScope.Reaction:
                {
                    // as a study metric names it (reaction:Id.fired): by its id or its name
                    var reaction = model.ReactionsById.FirstOrDefault(kv => kv.Key == path.Target || kv.Value.Name == path.Target).Value;
                    if (reaction == null) return $"'{name}': no reaction '{path.Target}'.";
                    if ((m == ResultMetrics.Waiting || m == ResultMetrics.TimedOut) && !reaction.Waits)
                        return $"'{name}': reaction '{path.Target}' has no Wait For Signal action, so no '{m}'.";
                    return ResultMetrics.Reaction.Contains(m)
                        ? null : $"'{name}': a reaction has no statistic '{m}' (one of {string.Join(", ", ResultMetrics.Reaction)}).";
                }
                case ResultScope.Resource:
                {
                    if (!model.Executors.Any(x => x.Name == path.Target)) return $"'{name}': no resource '{path.Target}'.";
                    return ResultMetrics.Resource.Contains(m) || ResultMetrics.IsState(m)
                        ? null : $"'{name}': a resource has no statistic '{m}' (one of {string.Join(", ", ResultMetrics.Resource)}).";
                }
            }
            return $"'{name}': {path.Scope} metrics cannot be shown.";
        }
    }
}
