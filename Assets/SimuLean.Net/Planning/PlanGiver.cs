using System;
using System.Collections.Generic;
using SimuLean.Resources;

namespace SimuLean.Planning
{
    /// <summary>Turns a plan into what the team does now: the first task of each free member, the members kept for work that is not
    /// ready, the work left out on purpose, and the ways chosen for the moves.</summary>
    internal sealed class PlanGiver
    {
        private readonly WorkBook work;
        private readonly PlanCounts counts;
        private readonly double longestWait;
        private readonly Dictionary<object, List<TaskExecutor>> leftOut = new Dictionary<object, List<TaskExecutor>>();   // the work, and who could do it
        private readonly List<KeptMember> kept = new List<KeptMember>();
        // the ways of the tasks given by the plan now, by their work
        private readonly Dictionary<object, PlannedWays> waysOf = new Dictionary<object, PlannedWays>();
        // the rounds given by the plan now, by the work of their first stop
        private readonly Dictionary<object, List<RoundStop>> roundOf = new Dictionary<object, List<RoundStop>>();
        // the ways the plan that takes effect now changes, told once its tasks are given
        private readonly List<KeyValuePair<TaskExecutor, List<string>>> wayChanges = new List<KeyValuePair<TaskExecutor, List<string>>>();

        public PlanGiver(WorkBook work, PlanCounts counts, double longestWait)
        {
            this.work = work;
            this.counts = counts;
            this.longestWait = longestWait;
        }

        public void Start()
        {
            GiveNothing();
            waysOf.Clear();
            roundOf.Clear();
            wayChanges.Clear();
        }

        public void GiveNothing()
        {
            leftOut.Clear();
            kept.Clear();
        }

        // ── what is left out, and who is kept ────────────────────────────────

        public void NotLeftOut(object work) => leftOut.Remove(work);

        public bool LeftOut(ResourceRequest request)
            => leftOut.TryGetValue(request.Work, out var could) && could.Exists(m => m.IsAvailable) && !ResourceDispatcher.WaitsForRequester(request);

        public IReadOnlyList<KeptMember> Kept
        {
            get
            {
                kept.RemoveAll(x => !work.TryWork(x.Work, out var k) || !k.IsAnnounced);
                return kept;
            }
        }

        // ── the ways ─────────────────────────────────────────────────────────

        public PlannedWays WaysOf(ResourceRequest request) => waysOf.TryGetValue(request.Work, out var w) ? w : null;
        public IReadOnlyList<RoundStop> RoundOf(ResourceRequest request) => roundOf.TryGetValue(request.Work, out var r) ? r : null;

        /// <summary>Notes the ways the plan changes. <paramref name="moveOf"/>: the move each was chosen for (none said: the one
        /// under way): a member that is on another by now keeps its own.</summary>
        public void KeepChanges(FleetPlan plan, TakenSnapshot at, Dictionary<string, TravelLeg> moveOf)
        {
            wayChanges.Clear();
            foreach (var c in plan.Reroutes)
                if (moveOf.TryGetValue(c.Key, out var move) && at.MemberOf[c.Key].CurrentLeg != move) counts.CountWay(false);
                else wayChanges.Add(new KeyValuePair<TaskExecutor, List<string>>(at.MemberOf[c.Key], c.Value));
        }

        public void ChangeWays()
        {
            if (wayChanges.Count == 0) return;
            var now = wayChanges.ToArray();
            wayChanges.Clear();
            foreach (var c in now) c.Key.ChangeWay(c.Value, counts.CountWay);
        }

        // ── the tasks ────────────────────────────────────────────────────────

        /// <summary>The first task of each free member that can start, in request order; the members kept for work that is not
        /// ready.</summary>
        public List<KeyValuePair<ResourceRequest, TaskExecutor>> FirstOfEach(TakenSnapshot at, FleetPlan plan)
        {
            GiveNothing();
            waysOf.Clear();
            roundOf.Clear();
            var snapshot = at.State;
            var firstOf = new Dictionary<string, TaskExecutor>(StringComparer.Ordinal);
            var idle = new List<string>();
            foreach (var m in snapshot.Members)
            {
                if (m.State != PlanMemberState.Free) continue;
                string first = First(snapshot, plan, m, at.MemberOf[m.Id], out var round);
                if (round != null)
                {
                    firstOf[first] = at.MemberOf[m.Id];
                    foreach (var end in PlanTimes.Ends(snapshot, m, round, m.FreeAt)) work[end.Key].ExpectedEnd = end.Value;
                    var stops = roundOf[at.RequestOf[first].Work] = new List<RoundStop>(round.Stops.Count);
                    foreach (var stop in round.Stops) stops.Add(new RoundStop(at.RequestOf[stop.Task], stop.IsPickup));
                }
                else if (first != null)
                {
                    firstOf[first] = at.MemberOf[m.Id];
                    work[first].ExpectedEnd = PlanTimes.End(snapshot, plan, m, snapshot.Task(first), m.FreeAt);
                    if (plan.EmptyWay(first) != null || plan.LoadedWay(first) != null)
                        waysOf[at.RequestOf[first].Work] = new PlannedWays(plan.EmptyWay(first), plan.LoadedWay(first))
                            { Taken = counts.CountWay };
                }
                else idle.Add(m.Id);
            }
            // in request order, as a batch serves: the order the planner wrote its members in changes nothing
            var give = new List<KeyValuePair<ResourceRequest, TaskExecutor>>(firstOf.Count);
            foreach (var t in snapshot.Tasks)
                if (firstOf.TryGetValue(t.Id, out var m)) give.Add(new KeyValuePair<ResourceRequest, TaskExecutor>(at.RequestOf[t.Id], m));
                else if (idle.Exists(t.Eligible.Contains)) leftOut[at.RequestOf[t.Id].Work] = idle.FindAll(t.Eligible.Contains).ConvertAll(id => at.MemberOf[id]);
            return give;
        }

        /// <summary>What is left of a round, of a plan made before: without what is over, or not possible now (null: nothing).</summary>
        public static PlanRound PossibleNow(FleetSnapshot s, PlanRound round, PlanMember member)
            => round.With(id => s.Task(id) is PlanTask t && double.IsNaN(t.ReadyAt) && t.Eligible.Contains(member.Id));

        // The task a free member starts now (null: none), or the round and its first task. When the first of its sequence is not ready it is kept for it, as long
        // as it may; after that, the next that is ready.
        private string First(FleetSnapshot s, FleetPlan plan, PlanMember member, TaskExecutor m, out PlanRound round)
        {
            bool first = true;
            round = null;
            foreach (string id in plan.TripsOf(member.Id))
            {
                if (plan.RoundOf(id) != null)
                {
                    round = PossibleNow(s, plan.RoundOf(id), member);
                    if (round != null) return round.Tasks[0];
                    continue;
                }
                var t = s.Task(id);
                if (t == null || !t.Eligible.Contains(member.Id)) continue;   // of a plan made before: over, or not possible now
                if (double.IsNaN(t.ReadyAt)) return t.Id;
                if (!first) continue;
                first = false;
                var k = work[id];
                if (double.IsNaN(k.LastWait)) k.LastWait = t.ReadyAt + longestWait;
                double end = plan.WaitUntil(t.Id);
                end = double.IsNaN(end) ? k.LastWait : Math.Min(end, k.LastWait);
                // what it was once told holds: a wait may end sooner, never later
                if (k.WaitEnds == null) k.WaitEnds = new Dictionary<TaskExecutor, double>();
                if (k.WaitEnds.TryGetValue(m, out double before)) end = Math.Min(end, before);
                k.WaitEnds[m] = end;
                if (!(end > s.Now + 1e-9 * Math.Max(1, s.Now))) continue;
                kept.Add(new KeptMember(m, k.Announced.Request.Work, t.Pickup, end, plan.EmptyWay(t.Id)));
                return null;
            }
            return null;
        }
    }
}
