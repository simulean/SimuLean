using System;
using System.Collections.Generic;
using SimuLean.Resources;

namespace SimuLean.Planning
{
    /// <summary>
    /// The plans of a team whose plans take time (<see cref="FleetPlanning.Latency"/>): the one followed now, the one asked for
    /// until it takes effect, and what the members will have started by then. Without a latency it holds nothing.
    /// </summary>
    internal sealed class PlanToCome
    {
        private readonly WorkBook work;
        private readonly PlanCounts counts;
        private FleetPlan coming;
        // by member: what it will have started by then, a task or a round (with only what it could have loaded)
        private readonly Dictionary<string, List<KeyValuePair<string, PlanRound>>> frozen = new Dictionary<string, List<KeyValuePair<string, PlanRound>>>(StringComparer.Ordinal);
        private readonly List<ClosedTask> closedSince = new List<ClosedTask>();   // to be told with the next question
        private string askedFor;   // the state of the last question: the same is not asked twice

        public PlanToCome(WorkBook work, PlanCounts counts) { this.work = work; this.counts = counts; }

        public void Start()
        {
            InForce = coming = null;
            DueAt = double.PositiveInfinity;
            frozen.Clear();
            closedSince.Clear();
            askedFor = null;
            MoveOf.Clear();
        }

        /// <summary>The plan followed now (null: none yet, or the planner had none).</summary>
        public FleetPlan InForce { get; private set; }
        /// <summary>When the plan asked for takes effect (+∞: none is awaited).</summary>
        public double DueAt { get; private set; } = double.PositiveInfinity;
        public bool IsAwaited => coming != null;
        /// <summary>The plan asked for, as the planner gave it (null: none is awaited).</summary>
        public FleetPlan Awaited => coming;
        /// <summary>The move each way it changes was for: by the time the plan takes effect the member may be on another.</summary>
        public Dictionary<string, TravelLeg> MoveOf { get; } = new Dictionary<string, TravelLeg>(StringComparer.Ordinal);

        /// <summary>What is over is told once, with the next question.</summary>
        public void Remember(List<ClosedTask> closed) => closedSince.AddRange(closed);

        /// <summary>The plan asked for takes effect if its time has come.</summary>
        public bool TakesEffect(double now)
        {
            if (coming == null || now < DueAt - 1e-9 * Math.Max(1, now)) return false;
            InForce = Merged(coming);
            coming = null;
            DueAt = double.PositiveInfinity;
            return true;
        }

        /// <summary>False: nothing changed since the last question. True: the snapshot is as the members will be when the plan
        /// takes effect, at <paramref name="due"/>.</summary>
        /// <param name="members">The snapshot's members, by id.</param>
        /// <param name="idlePlaces">the planner is told where the members park</param>
        public bool Prepare(FleetSnapshot s, double due, IReadOnlyDictionary<string, TaskExecutor> members, bool idlePlaces)
        {
            string state = StateOf(s);
            if (state == askedFor) return false;
            askedFor = state;
            DueAt = due;
            Freeze(s, members, idlePlaces);
            return true;
        }

        /// <summary>The next question is asked even if nothing changed.</summary>
        public void AskAnyway() => askedFor = null;

        /// <summary>The snapshot is told all that is over since the last question.</summary>
        public void TellClosed(FleetSnapshot s)
        {
            s.Closed.Clear();
            s.Closed.AddRange(closedSince);
            closedSince.Clear();
        }

        public void Await(FleetPlan plan) => coming = plan;

        // The plan that takes effect: first what each member would have started by then and has not, then what the planner said
        // of what is still to be done (null: it had none).
        private FleetPlan Merged(FleetPlan plan)
        {
            if (plan.Status == PlanStatus.NoPlan) return null;
            var merged = new FleetPlan { Status = plan.Status, Objective = plan.Objective, Bound = plan.Bound };
            bool Open(string id) => work.TryId(id, out var k) && k.IsOpen;
            foreach (var f in frozen)
                foreach (var trip in f.Value)
                    if (trip.Value != null) { if (trip.Value.With(Open) is PlanRound open) merged.Round(f.Key, open); }
                    else if (trip.Key is string id && Open(id)) merged.Give(f.Key, id).Through(id, InForce?.EmptyWay(id), InForce?.LoadedWay(id));
            foreach (string m in plan.Members)
                foreach (string id in plan.TripsOf(m))
                    if (plan.RoundOf(id) is PlanRound round)
                    {
                        var open = round.With(Open);
                        counts.Dropped += round.Tasks.Count - (open?.Tasks.Count ?? 0);
                        if (open != null) merged.Round(m, open);
                    }
                    else if (!Open(id)) counts.Dropped++;
                    else (double.IsNaN(plan.WaitUntil(id)) ? merged.Give(m, id) : merged.Wait(m, id, plan.WaitUntil(id))).Through(id, plan.EmptyWay(id), plan.LoadedWay(id));
            foreach (var c in plan.Reroutes) merged.Reroute(c.Key, c.Value);
            return merged;
        }

        // What a member will have started, by the plan followed now, before the new one takes effect is not the planner's any
        // more: it is told as in the member's hands, and when and where the member is free counts from its end.
        private void Freeze(FleetSnapshot s, IReadOnlyDictionary<string, TaskExecutor> members, bool idlePlaces)
        {
            frozen.Clear();
            s.AppliesAt = DueAt;
            foreach (var m in s.Members)
            {
                if (InForce != null)
                    foreach (string id in InForce.TripsOf(m.Id))
                    {
                        if (double.IsNaN(m.FreeAt)) break;
                        if (InForce.RoundOf(id) is PlanRound planned)
                        {
                            var round = PlanGiver.PossibleNow(s, planned, m);
                            if (round == null) continue;
                            if (!(m.FreeAt < DueAt)) break;
                            var ends = PlanTimes.Ends(s, m, round, m.FreeAt);
                            Take(m, id, round, round.Tasks);
                            m.FreeAt = ends[ends.Count - 1].Value;
                            m.FreePlace = s.Task(ends[ends.Count - 1].Key).Drop;
                            foreach (string of in round.Tasks) s.Tasks.Remove(s.Task(of));
                            continue;
                        }
                        var t = s.Task(id);
                        if (t == null) continue;
                        double from = double.IsNaN(t.ReadyAt) ? m.FreeAt : Math.Max(m.FreeAt, t.ReadyAt);
                        if (!(from < DueAt) || !t.Eligible.Contains(m.Id)) break;
                        Take(m, id, null, new[] { id });
                        m.FreeAt = PlanTimes.End(s, InForce, m, t, m.FreeAt, t.ReadyAt);
                        m.FreePlace = t.Drop ?? m.FreePlace;
                        s.Tasks.Remove(t);
                        s.Announced.Remove(t);
                    }
                string parks = members[m.Id].IdlePlaceFrom(m.FreePlace, frozen.ContainsKey(m.Id));
                if (idlePlaces) m.IdlePlace = parks;
                if (!(m.FreeAt < DueAt)) continue;
                m.FreePlace = members[m.Id].PlaceIfIdle(m.FreePlace, parks, m.FreeAt, DueAt, out double at);   // what it does by itself until then
                m.FreeAt = at;
            }
        }

        private void Take(PlanMember m, string id, PlanRound round, IEnumerable<string> tasks)
        {
            if (!frozen.TryGetValue(m.Id, out var list)) { frozen[m.Id] = list = new List<KeyValuePair<string, PlanRound>>(); m.InHand = new List<string>(m.InHand); }
            list.Add(new KeyValuePair<string, PlanRound>(id, round));
            m.InHand.AddRange(tasks);
        }

        // What there is to decide.
        private string StateOf(FleetSnapshot s)
        {
            var b = new System.Text.StringBuilder();
            foreach (var t in s.Tasks) b.Append(t.Id).Append(' ');
            b.Append('|');
            foreach (var t in s.Announced)
            {
                b.Append(t.Id);
                if (work[t.Id].WaitEnds != null)
                    foreach (var w in work[t.Id].WaitEnds) if (w.Value <= s.Now) b.Append('x');   // a wait for it is over
                b.Append(' ');
            }
            b.Append('|');
            foreach (var m in s.Members) b.Append(m.Id).Append((int)m.State).Append(string.Join(",", m.InHand)).Append(' ');
            return b.ToString();
        }
    }
}
