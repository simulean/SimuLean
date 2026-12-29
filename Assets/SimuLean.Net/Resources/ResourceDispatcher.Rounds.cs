using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean.Resources
{
    // Members that carry several loads: which ones go together (Round is the trip).
    public sealed partial class ResourceDispatcher
    {
        /// <summary>How much each member carries, in the unit of the loads' sizes (<see cref="StationResources.LoadSize"/>);
        /// 0 = not said: one load per trip.</summary>
        public double Capacity { get; set; }

        /// <summary>Which loads go together. Not used with a planner: it makes the rounds, if it reads them
        /// (<c>PlannerReads.Rounds</c>), and what the team then gives by itself takes along what waits at the same place; one load
        /// per trip if it does not.</summary>
        public RoundRule Rounds { get; set; }

        /// <summary>How long a member that is not full waits at its last pick-up for more loads, once in a round (0 = it leaves
        /// with what there is).</summary>
        public double FillWait { get; set; }

        /// <summary>The wait to fill up is one at each place it picks up at, not one in a round at the last. It
        /// deals with one place at a time: what waits at others is not kept for it, and the next is that of the first request in
        /// the team's order.</summary>
        public bool WaitAtEachPickUp { get; set; }

        /// <summary>In which order the loads of a round are put down.</summary>
        public DropOrder DropOrder { get; set; }

        /// <summary>The most a round may be lengthened, in all, to collect more loads once it delivers (distance; -1 = it collects
        /// nothing then). Not used with a planner.</summary>
        public double MaxDetour { get; set; } = -1;
        internal bool CollectsOnTheWay => MaxDetour >= 0 && Planning == null;

        /// <summary>Only loads for one place in a round.</summary>
        public bool OneDrop { get; set; }

        /// <summary>The rounds made (null: the team has no capacity).</summary>
        public RoundStatistics RoundsMade => Capacity > 0 ? roundsMade : null;
        private readonly RoundStatistics roundsMade = new RoundStatistics();

        private readonly List<GatheredRound> filling = new List<GatheredRound>();   // at a pick-up, waiting for more loads

        private void StartRounds()
        {
            while (filling.Count > 0) EndFilling(filling[0]);
            roundsMade.Reset();
        }

        /// <summary>Refuses a load that no member could carry.</summary>
        internal void CheckSize(ResourceRequest r)
        {
            if (!(Capacity > 0) || !(r.Size > Capacity * r.TotalCount * (1 + 1e-9))) return;
            throw new InvalidOperationException($"Team '{Name}': the load '{r.Item?.GetId()}' of '{r.Requester?.Name}' has the size {r.Size}, more than a member " +
                                                $"carries (capacity {Capacity}): it would never leave. Raise the capacity or see the element's transportBy.loadSize.");
        }

        /// <summary><paramref name="member"/> can carry several loads at once.</summary>
        internal bool CanCarrySeveral(TaskExecutor member) => Capacity > 0 && Rail == null && member.TravelModel != null;

        /// <summary>Another load that waits could have gone with that of <paramref name="given"/>, which leaves alone with
        /// <paramref name="member"/>: a single request, of a load that shares, that the member takes and has room for.</summary>
        internal bool AnotherWouldFit(ResourceRequest given, TaskExecutor member)
        {
            if (Requests.Count == 0 || !CanCarrySeveral(member) || !Round.CanBeMade(given)) return false;
            double room = Capacity * (1 + 1e-9) - given.Size;
            if (!(room > 0)) return false;
            foreach (var e in Requests.Entries)
                if (e.Value is ResourceRequest r && r != given && r.State == RequestState.Pending && IsSingle(r) && r.Size <= room && Round.CanBeMade(r)
                    && !WaitsForRequester(r) && Accepts(r, ProbeOf(member))) return true;
            return false;
        }

        /// <summary>Starts a round of <paramref name="carrier"/> with the load of <paramref name="request"/>; false when the
        /// team makes none or this load goes alone.</summary>
        internal bool StartRound(ResourceRequest request, TaskExecutor carrier)
        {
            if (byPlan) return StartPlannedRound(request, carrier);
            // what a planner that makes rounds left out for too long goes in rounds too: alone, each trip would make more work late
            bool makes = Planning != null ? Planning.MakesRounds : Rounds != RoundRule.None;
            if (!makes || !CanCarrySeveral(carrier) || !IsSingle(request) || !Round.CanBeMade(request)) return false;
            var round = new GatheredRound(this, carrier);
            round.Start(request);
            if (Planning != null) foreach (var r in round.Along) Planning.Served(r, r.Assigned, false);
            return true;
        }

        // The round its planner made: `request` has been granted to the member, the others are now. One withdrawn since the
        // plan was made (by work begun at the same tick) is left out.
        private bool StartPlannedRound(ResourceRequest request, TaskExecutor carrier)
        {
            if (!(Planning.RoundOf(request) is IReadOnlyList<RoundStop> planned)) return false;
            var stops = new List<RoundStop>(planned.Count);
            foreach (var s in planned) if (s.Request == request || (s.Request.State == RequestState.Pending && s.Request.Entry != null)) stops.Add(s);
            var others = new List<ResourceRequest>();
            foreach (var s in stops) if (s.IsPickup && s.Request != request) others.Add(s.Request);
            foreach (var r in others) Grant(r, r.Entry, new List<TaskExecutor>(1) { carrier });
            new PlannedRound(this, carrier).Start(stops);
            foreach (var r in others) Planning.Served(r, r.Assigned, true);
            return true;
        }

        /// <summary>Gives <paramref name="round"/> the waiting loads it can take, in request order; false = none.</summary>
        internal bool GatherFor(GatheredRound round)
        {
            if (Requests.Count == 0 || !round.TakesMore) return false;
            var pending = Requests.Ordered(null);
            List<ListEntry> ordered;
            foreach (var e in pending) ((ResourceRequest)e.Value).MatchMember = round.Carrier;   // the field "distance" is measured from it
            try { ordered = OrderedRequests(); }
            finally { Clear(pending); }
            bool any = false;
            foreach (var e in ordered) any |= TakeAlong(round, e);
            return any;
        }

        private bool TakeAlong(GatheredRound round, ListEntry e)
        {
            var r = (ResourceRequest)e.Value;
            if (r.State != RequestState.Pending || r.Entry != e || r == preempting || !IsSingle(r) || WaitsForRequester(r) || !round.Wants(r) || !Accepts(r, ProbeOf(round.Carrier))) return false;
            Grant(r, e, new List<TaskExecutor>(1) { round.Carrier });
            round.Add(r);
            return true;
        }

        internal void Filling(GatheredRound round) { filling.Add(round); round.Watch(true); }
        internal void EndFilling(GatheredRound round) { if (filling.Remove(round)) round.Watch(false); }

        // the request that members are being taken for: it is theirs
        private ResourceRequest preempting;

        // What was asked for while the requests were being given (work taken from a member asks again) is offered too.
        private void OfferToRounds()
        {
            if (filling.Count == 0 || Requests.Count == 0) return;
            foreach (var round in filling.ToArray())
                if (filling.Contains(round) && GatherFor(round)) round.Carrier.Continue();
        }

        // A new request goes first to a member that waits for more loads: one that stands beside it, else the one that waits longest.
        private bool TakenByARound(ResourceRequest request)
        {
            bool TakenBy(bool beside)
            {
                for (int i = 0; i < filling.Count; i++)
                {
                    var round = filling[i];
                    if ((round.Carrier.Location == request.Location) != beside || !round.TakesMore || !TakeAlong(round, request.Entry)) continue;
                    round.Carrier.Continue();
                    return true;
                }
                return false;
            }
            return TakenBy(true) || TakenBy(false);
        }

        internal void RoundEnded(int loads, double size, TaskSequence task)
            => roundsMade.Count(loads, size / Capacity, Clock.GetSimulationTime() - task.StartTime);
    }
}
