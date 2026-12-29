using System.Collections.Generic;

namespace SimuLean.Planning
{
    /// <summary>Checks a plan against the snapshot it was made from.</summary>
    public static class PlanCheck
    {
        /// <summary>What is wrong with <paramref name="plan"/> (null: nothing): a member or a task that does not exist, a task
        /// given twice, a member that may not do it, a task both given and left out, a way that cannot be driven, a round
        /// that cannot be made.</summary>
        public static string Problem(FleetSnapshot snapshot, FleetPlan plan)
        {
            if (plan == null) return "it returned no answer (a planner without a plan answers NoPlan)";
            if (plan.Status == PlanStatus.NoPlan) return null;
            if (plan.AskAgainAt <= snapshot.Now) return $"the plan wants to be asked again at {Told(plan.AskAgainAt)}, and it is {Told(snapshot.Now)} already";
            var givenTo = new Dictionary<string, string>(System.StringComparer.Ordinal);
            foreach (string id in plan.Members)
            {
                if (snapshot.Member(id) == null) return $"the plan names the member '{id}', which the team does not have";
                foreach (string task in plan.TasksOf(id))
                {
                    var t = snapshot.Task(task);
                    if (t == null) return $"the plan gives '{id}' the task '{task}', which is neither waiting nor announced";
                    if (givenTo.TryGetValue(task, out string other))
                        return other == id ? $"the plan gives '{id}' the task '{task}' twice" : $"the plan gives the task '{task}' to both '{other}' and '{id}'";
                    if (!t.Eligible.Contains(id)) return $"the plan gives '{id}' the task '{task}', which it may not do";
                    givenTo[task] = id;
                }
            }
            // each task is one member's: a way and a round are that member's too
            foreach (string id in plan.Members)
            {
                foreach (string task in plan.TasksOf(id))
                {
                    var t = snapshot.Task(task);
                    if (WayProblem(snapshot, plan, snapshot.Member(id), t, first: task == plan.TasksOf(id)[0]) is string wrong) return $"the plan gives '{id}' the task '{task}' {wrong}";
                }
                foreach (string trip in plan.TripsOf(id))
                    if (plan.RoundOf(trip) is PlanRound r && RoundProblem(snapshot, plan, snapshot.Member(id), r) is string wrong) return $"the plan gives '{id}' a round {wrong}";
            }
            foreach (string task in plan.LeftOut)
            {
                if (snapshot.Task(task) == null) return $"the plan leaves out the task '{task}', which is neither waiting nor announced";
                if (givenTo.TryGetValue(task, out string to)) return $"the plan both leaves out the task '{task}' and gives it to '{to}'";
            }
            foreach (string task in plan.TasksWithWays)
                if (!givenTo.ContainsKey(task)) return $"the plan says the way of the task '{task}', which it gives to nobody";
            foreach (var change in plan.Reroutes)
            {
                string id = change.Key, says = $"the plan changes the way of '{id}'";
                if (snapshot.Member(id) == null) return says + ", which is not a member of the team";
                if (snapshot.Traffic == null) return says + ", and it was not told of the traffic (it has to say that it reads it, in a team under traffic control)";
                var v = snapshot.Traffic.Vehicle(id);
                if (v == null || v.Way.Count == 0) return says + ", which is not on the move";
                if (Drivable(snapshot.Traffic, change.Value, "new", v.Next ?? v.At, v.Way[v.Way.Count - 1]) is string wrong) return $"{says} {wrong}";
            }
            return null;
        }

        private static string Told(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // What is wrong with a round (null: nothing); its tasks exist, are given once and its member may do them.
        private static string RoundProblem(FleetSnapshot s, FleetPlan plan, PlanMember member, PlanRound round)
        {
            if (double.IsNaN(member.Capacity)) return "and it carries one load per trip (its team has no capacity, or the planner does not say that it reads the rounds)";
            var aboard = new HashSet<string>(System.StringComparer.Ordinal);
            var picked = new HashSet<string>(System.StringComparer.Ordinal);
            double on = 0;
            string at = null;
            foreach (var stop in round.Stops)
            {
                var t = s.Task(stop.Task);
                if (stop.IsPickup)
                {
                    if (!picked.Add(t.Id)) return $"that picks up the task '{t.Id}' twice";
                    if (!double.IsNaN(t.ReadyAt)) return $"with the task '{t.Id}', which is not ready yet";
                    if (double.IsNaN(t.Size)) return $"with the task '{t.Id}', which goes alone (its size is not told)";
                    if (plan.EmptyWay(t.Id) != null || plan.LoadedWay(t.Id) != null) return $"with a way of its own for the task '{t.Id}': a round goes by the shortest ways";
                    aboard.Add(t.Id);
                    on += t.Size;
                    if (on > member.Capacity * (1 + 1e-9)) return $"that carries {Told(on)} after it picks up the task '{t.Id}', and its capacity is {Told(member.Capacity)}";
                }
                else
                {
                    if (!aboard.Remove(t.Id)) return picked.Contains(t.Id) ? $"that drops the task '{t.Id}' twice" : $"that drops the task '{t.Id}' before it picks it up";
                    on -= t.Size;
                }
                string to = stop.IsPickup ? t.Pickup : t.Drop;
                if (double.IsInfinity(s.ClassOf(member).Distance(at, to))) return $"that goes from '{at}' to '{to}', and there is no way";
                at = to;
            }
            foreach (string task in round.Tasks) if (aboard.Contains(task)) return $"that never drops the task '{task}'";
            return null;
        }

        // What is wrong with the ways of a task (null: nothing). Where the empty way of a later task starts depends on what
        // is done before: it is looked at when it is driven.
        private static string WayProblem(FleetSnapshot s, FleetPlan plan, PlanMember member, PlanTask t, bool first)
        {
            IReadOnlyList<string> empty = plan.EmptyWay(t.Id), loaded = plan.LoadedWay(t.Id);
            if (empty == null && loaded == null) return null;
            if (s.Traffic == null) return "by a way of its own, and it was not told of the traffic (it has to say that it reads it, in a team under traffic control)";
            return Drivable(s.Traffic, empty, "empty", first ? member.FreePlace : null, t.Pickup)
                ?? (loaded != null && t.Work.HasValue ? "with a loaded way, and it is not a transport" : Drivable(s.Traffic, loaded, "loaded", t.Pickup, t.Drop));
        }

        private static string Drivable(PlanTraffic traffic, IReadOnlyList<string> way, string which, string from, string to)
        {
            if (way == null) return null;
            if (way.Count == 0) return $"by its {which} way without nodes";
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            for (int i = 0; i < way.Count; i++)
            {
                if (!seen.Add(way[i])) return $"by its {which} way that passes '{way[i]}' twice";
                if (i > 0 && traffic.Track(way[i - 1], way[i]) == null) return $"by its {which} way with no track from '{way[i - 1]}' to '{way[i]}'";
            }
            if (from != null && way[0] != from) return $"by its {which} way that starts at '{way[0]}', and it starts from '{from}'";
            if (to != null && way[way.Count - 1] != to) return $"by its {which} way that ends at '{way[way.Count - 1]}', and it goes to '{to}'";
            return null;
        }
    }
}
