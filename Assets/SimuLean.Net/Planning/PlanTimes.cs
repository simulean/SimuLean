using System;
using System.Collections.Generic;

namespace SimuLean.Planning
{
    /// <summary>The expected times of a plan's tasks, by the ways it chose.</summary>
    internal static class PlanTimes
    {
        /// <summary>From where a member is to the start of a task.</summary>
        public static double To(FleetSnapshot s, FleetPlan plan, PlanMember m, PlanTask t)
            => Along(s, m, plan.EmptyWay(t.Id), m.FreePlace, false) ?? s.ClassOf(m).EmptyTime(m.FreePlace, t.Pickup);

        /// <summary>Of the task from there.</summary>
        public static double Of(FleetSnapshot s, FleetPlan plan, PlanMember m, PlanTask t)
            => t.Travel == null && Along(s, m, plan.LoadedWay(t.Id), t.Pickup, true) is double along
                ? s.DurationOf(m, t) - s.ClassOf(m).LoadedTime(t.Pickup, t.Drop) + along : s.DurationOf(m, t);

        /// <summary>When a member that starts for a task at <paramref name="start"/> ends it: also after it waited, at the start
        /// (<paramref name="ready"/>, NaN: it does not) or for the time its place opens.</summary>
        public static double End(FleetSnapshot s, FleetPlan plan, PlanMember m, PlanTask t, double start, double ready = double.NaN)
        {
            double there = start + To(s, plan, m, t), end = (double.IsNaN(ready) ? there : Math.Max(there, ready)) + Of(s, plan, m, t);
            if (double.IsNaN(t.NotBefore) || t.Work.HasValue) return end;
            double unload = t.Unload ?? s.ClassOf(m).Unload;
            return Math.Max(end - unload, t.NotBefore) + unload;
        }

        /// <summary>When a member that starts a round at <paramref name="start"/> ends each of its tasks, in the order of their
        /// drops.</summary>
        public static List<KeyValuePair<string, double>> Ends(FleetSnapshot s, PlanMember m, PlanRound round, double start)
        {
            var ends = new List<KeyValuePair<string, double>>();
            var c = s.ClassOf(m);
            string at = m.FreePlace;
            double time = start;
            int on = 0;
            foreach (var stop in round.Stops)
            {
                var t = s.Task(stop.Task);
                string to = stop.IsPickup ? t.Pickup : t.Drop;
                time += on > 0 ? c.LoadedTime(at, to) : c.EmptyTime(at, to);
                at = to;
                if (stop.IsPickup) { time += t.Load ?? c.Load; on++; continue; }
                if (!double.IsNaN(t.NotBefore)) time = Math.Max(time, t.NotBefore);
                time += t.Unload ?? c.Unload;
                on--;
                ends.Add(new KeyValuePair<string, double>(t.Id, time));
            }
            return ends;
        }

        private static double? Along(FleetSnapshot s, PlanMember m, IReadOnlyList<string> way, string from, bool loaded)
        {
            int at = way == null ? -1 : new List<string>(way).IndexOf(from);   // (made when it was further back on it: from where it is)
            var v = at >= 0 ? s.Traffic?.Vehicle(m.Id) : null;
            return v == null ? (double?)null : s.Traffic.TimeOf(new List<string>(way).GetRange(at, way.Count - at), loaded ? v.SpeedLoaded : v.Speed);
        }
    }
}
