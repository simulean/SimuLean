using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>Which loads a member of a team with a capacity takes together, when no planner decides it.</summary>
    public enum RoundRule
    {
        /// <summary>One load per trip.</summary>
        None,
        /// <summary>With the load it is given, others that wait at the same place, in the team's request order, while they fit;
        /// put down in the team's <see cref="DropOrder"/>.</summary>
        SamePickUp,
        /// <summary>As <see cref="SamePickUp"/> over every place: it goes on to other pick-ups until it is full or nothing else
        /// waits, then delivers.</summary>
        AnyPickUp,
    }

    /// <summary>In which order a round of the team's own rule puts its loads down.</summary>
    public enum DropOrder
    {
        /// <summary>The nearest place first, then the nearest to that one.</summary>
        Nearest,
        /// <summary>In the order they were loaded; with a load, the others for the same place, and first of all what is for the
        /// place it stands at.</summary>
        AsLoaded,
        /// <summary>The last one loaded first (only what is at the door comes out: a lorry unloaded from behind).</summary>
        LastLoadedFirst,
    }

    /// <summary>The rounds of a team with a capacity: a trip with one load is a round of one.</summary>
    public sealed class RoundStatistics
    {
        /// <summary>Rounds that ended.</summary>
        public int Done { get; private set; }
        public double LoadsAverage => Done > 0 ? loads / Done : 0;
        /// <summary>The most a member carried in the round, as a fraction of its capacity.</summary>
        public double FillAverage => Done > 0 ? fill / Done : 0;
        /// <summary>From when it was given the round until its last delivery.</summary>
        public double TimeAverage => Done > 0 ? time / Done : 0;
        private double loads, fill, time;

        internal void Count(int loadsOfIt, double fillOfIt, double timeOfIt)
        {
            Done++;
            loads += loadsOfIt; fill += fillOfIt; time += timeOfIt;
        }

        internal void Reset() { Done = 0; loads = fill = time = 0; }
    }

    /// <summary>A load that can travel with others: a carrier's move, as a round sees it.</summary>
    internal interface IRoundLoad
    {
        /// <summary>It may share the vehicle (its travel is by the network, and it is put down where it goes).</summary>
        bool CanShare { get; }
        /// <summary>Where it would be put down, asked before it is taken: it reserves nothing.</summary>
        string ExpectedDrop { get; }
        /// <summary>The member takes it: its places are chosen now.</summary>
        void Join(TaskExecutor carrier);
        string PickUp { get; }
        string Drop { get; }
        double NotBefore { get; }
        double Priority { get; }
        bool Preemptable { get; }
        double ExpectedOf(TaskStep step);
        void AppendLoad(TaskSequence task);
        void AppendDelivery(TaskSequence task);
        /// <summary>Everything is on board: its destination may be told.</summary>
        void SetOff();
        /// <summary>The member was taken away before it loaded anything.</summary>
        void AskAgain();
    }

    /// <summary>One stop of a round that a planner made (<see cref="IBatchPlanning.RoundOf"/>).</summary>
    public readonly struct RoundStop
    {
        public RoundStop(ResourceRequest request, bool isPickup) { Request = request; IsPickup = isPickup; }
        public ResourceRequest Request { get; }
        public bool IsPickup { get; }
    }

    /// <summary>
    /// One trip of a member with several loads: one task of its own. Before anything is on board it can be taken away as any
    /// empty trip: every load asks again. Which loads and in what order: <see cref="GatheredRound"/> (the team's rule) and
    /// <see cref="PlannedRound"/> (a planner).
    /// </summary>
    internal abstract class Round : ITaskInterruption, IStepEstimate
    {
        protected readonly ResourceDispatcher team;
        protected readonly List<IRoundLoad> toLoad = new List<IRoundLoad>(), taken = new List<IRoundLoad>();
        protected TaskSequence task;

        protected Round(ResourceDispatcher team, TaskExecutor carrier) { this.team = team; Carrier = carrier; }

        public TaskExecutor Carrier { get; }

        protected static IRoundLoad LoadOf(ResourceRequest r) => r.Work as IRoundLoad;

        public static bool CanBeMade(ResourceRequest r) => LoadOf(r)?.CanShare == true;

        protected void Begin(Element requester)
            => task = new TaskSequence(TaskType.Transport, requester, "Round") { Interruption = this, Priority = double.NegativeInfinity };

        /// <summary>The load of <paramref name="r"/>, granted to its member, is in the round.</summary>
        public virtual void Add(ResourceRequest r)
        {
            var load = LoadOf(r);
            load.Join(Carrier);
            toLoad.Add(load);
            task.Priority = Math.Max(task.Priority, load.Priority);
            task.Preemptable &= load.Preemptable;
        }

        // It is loaded next: from now on the round is not taken away.
        protected void Take(IRoundLoad load)
        {
            toLoad.Remove(load);
            taken.Add(load);
        }

        // ── its task ─────────────────────────────────────────────────────────

        double IStepEstimate.ExpectedOf(TaskStep step)
        {
            double t = ExpectedOf(taken, step);
            return double.IsNaN(t) ? ExpectedOf(toLoad, step) : t;
        }

        private static double ExpectedOf(List<IRoundLoad> loads, TaskStep step)
        {
            foreach (var l in loads)
            {
                double t = l.ExpectedOf(step);
                if (!double.IsNaN(t)) return t;
            }
            return double.NaN;
        }

        bool ITaskInterruption.CanInterrupt(TaskSequence t, TaskStep step, PreemptMode mode)
            => mode != PreemptMode.Abort && taken.Count == 0 && step.Kind == StepKind.Travel;
        bool ITaskInterruption.InterruptsOnStop(TaskSequence t, TaskStep step) => false;   // a stop pauses its travel
        void ITaskInterruption.Interrupted(TaskSequence t, TaskExecutor executor, PreemptMode mode, bool byStop)
        {
            foreach (var l in toLoad) l.AskAgain();
        }
        void ITaskInterruption.Paused(TaskSequence t, TaskExecutor executor, bool paused) { }
    }

    /// <summary>A round as its planner made it: its loads are its own from the start, and its stops are laid out.</summary>
    internal sealed class PlannedRound : Round
    {
        public PlannedRound(ResourceDispatcher team, TaskExecutor carrier) : base(team, carrier) { }

        /// <summary>Sets off by <paramref name="stops"/>, whose requests have been granted to its member.</summary>
        public void Start(IReadOnlyList<RoundStop> stops)
        {
            Begin(stops[0].Request.Requester);
            foreach (var s in stops) if (s.IsPickup) Add(s.Request);
            double on = 0, most = 0;
            string at = null;
            foreach (var s in stops)
            {
                var load = LoadOf(s.Request);
                string place = s.IsPickup ? load.PickUp : load.Drop;
                if (place != at) task.Travel(place);
                at = place;
                if (s.IsPickup)
                {
                    task.Callback(() => Take(load));
                    load.AppendLoad(task);
                    most = Math.Max(most, on += s.Request.Size);
                }
                else
                {
                    load.AppendDelivery(task);
                    on -= s.Request.Size;
                }
            }
            task.Callback(() => team.RoundEnded(taken.Count, most, task));
            var loads = toLoad.ToArray();   // it may have begun when Execute returns
            Carrier.Execute(task);
            foreach (var l in loads) l.SetOff();
        }
    }

    /// <summary>
    /// A round by the team's own rule (<see cref="ResourceDispatcher.Rounds"/>): it decides its next stop when it gets to
    /// each. It takes what waits when it is given its first load and again at every pick-up, so a load that got ready on the
    /// way goes too; once nothing else fits or waits, the order of the drops is fixed. With a
    /// <see cref="ResourceDispatcher.MaxDetour"/> it goes on looking at every stop, and puts what it collects between those
    /// drops (Round.OnTheWay). Beside a planner it takes only what waits at the place now and is laid out at once: the planner
    /// is told when its member is free, and the rest is the planner's.
    /// </summary>
    internal sealed partial class GatheredRound : Round
    {
        private double used, waitsUntil = double.NaN;
        // waiting at every pick-up, one place at a time: what waits elsewhere is left to the others until it goes for it
        private readonly HashSet<string> waitedAt = new HashSet<string>();
        private bool staysHere;
        private bool WaitsAtEach => team.WaitAtEachPickUp && team.FillWait > 0;   // without a wait it takes what there is, as any round
        private string onlyDrop;

        /// <summary>What it took along with its first load when it was given.</summary>
        public List<ResourceRequest> Along { get; } = new List<ResourceRequest>();
        private bool AtOnce => team.Planning != null;
        private bool arrived;   // at its first pick-up: what waits at other places is chosen from there, not before it leaves

        public GatheredRound(ResourceDispatcher team, TaskExecutor carrier) : base(team, carrier) { }

        /// <summary>Sets off for <paramref name="first"/>, with what else it can take now.</summary>
        public void Start(ResourceRequest first)
        {
            Begin(first.Requester);
            if (team.OneDrop) onlyDrop = LoadOf(first).ExpectedDrop;
            Add(first);
            team.GatherFor(this);
            if (!AtOnce)
            {
                task.Travel(toLoad[0].PickUp).Expand(AtPickUp);
                Carrier.Execute(task);
                return;
            }
            var loads = toLoad.ToArray();
            string place = loads[0].PickUp;
            task.Travel(place);
            foreach (var l in loads)
            {
                task.Callback(() => Take(l));
                l.AppendLoad(task);
            }
            Deliver(task, loads, place);
            Carrier.Execute(task);
            foreach (var l in loads) l.SetOff();
        }

        /// <summary>It has room and its member takes new work: not one that is stopped, nor one that stops after this task.</summary>
        public bool TakesMore => !Carrier.IsDown && !Carrier.IsInputBlocked && (delivering || !(used >= team.Capacity - Tolerance));
        private double Tolerance => 1e-9 * team.Capacity;

        /// <summary>It can take the load of <paramref name="r"/> along now.</summary>
        public bool Wants(ResourceRequest r)
        {
            if (delivering) return IsOnTheWay(r);
            if (!CanBeMade(r) || used + r.Size > team.Capacity + Tolerance) return false;
            bool onePlace = AtOnce || !arrived || team.Rounds == RoundRule.SamePickUp || staysHere || (WaitsAtEach && toLoad.Count > 0);
            if (onePlace && r.Location != (toLoad.Count > 0 ? toLoad[0].PickUp : Carrier.Location)) return false;
            string drop = LoadOf(r).ExpectedDrop;
            if (onlyDrop != null && drop != onlyDrop) return false;
            return drop != null && Reaches(Carrier.Location, r.Location) && Reaches(r.Location, drop);
        }

        private bool Reaches(string from, string to) => !double.IsInfinity(DistanceOf(from, to));

        private double DistanceOf(string from, string to)
            => from == null || to == null ? double.PositiveInfinity : from == to ? 0 : Carrier.TravelModel.Distance(from, to);

        public override void Add(ResourceRequest r)
        {
            var load = LoadOf(r);
            double priority = task.Priority;
            bool preemptable = task.Preemptable;
            if (toLoad.Count + taken.Count > 0) Along.Add(r);
            base.Add(r);
            sizes[load] = r.Size;
            if (!delivering) { used += r.Size; return; }
            if (PutOnTheWay(load)) return;
            // not for this round: it asks again, by the place it has now, when the requests under way have been dealt with
            Along.Remove(r);
            toLoad.Remove(load);
            sizes.Remove(load);
            task.Priority = priority;
            task.Preemptable = preemptable;
            team.Clock.Schedule(load.AskAgain, 0);
        }

        // At a pick-up: the next thing to do there, one at a time (what it waits for may change meanwhile).
        private void AtPickUp(TaskSequence t)
        {
            arrived = true;
            team.EndFilling(this);
            if (Carrier.IsWorkPaused)   // what it waited for came while it is stopped: it looks again when it runs
            {
                team.Filling(this);
                t.HoldUntil(() => !Carrier.IsWorkPaused, ResourceStates.WAITING).Expand(AtPickUp);
                return;
            }
            staysHere = WaitsAtEach;
            team.GatherFor(this);
            // its wait here is over and nothing more is ready here: now what waits elsewhere
            if (staysHere && toLoad.Count == 0 && waitedAt.Contains(Carrier.Location) && !(team.Clock.GetSimulationTime() < waitsUntil))
            {
                staysHere = false;
                team.GatherFor(this);
            }
            var next = toLoad.Find(l => l.PickUp == Carrier.Location) ?? Nearest(toLoad, Carrier.Location, l => l.PickUp, false);
            if (next != null && next.PickUp == Carrier.Location)
            {
                Take(next);
                next.AppendLoad(t);
                t.Expand(AtPickUp);
                return;
            }
            if (next == null && WaitsHere())
            {
                team.Filling(this);
                t.WaitUntil(waitsUntil, ResourceStates.WAITING).Expand(AtPickUp);
                return;
            }
            if (next != null) { t.Travel(next.PickUp).Expand(AtPickUp); return; }
            if (team.CollectsOnTheWay) StartDelivering(t);
            else Deliver(t, taken, Carrier.Location);
            foreach (var l in taken) l.SetOff();
        }

        // It has room and its wait is not over: one for the round, or one at each place it loads at.
        private bool WaitsHere()
        {
            double now = team.Clock.GetSimulationTime();
            bool first = waitedAt.Add(Carrier.Location);
            if (double.IsNaN(waitsUntil) || (WaitsAtEach && first)) waitsUntil = now + team.FillWait;
            return TakesMore && now < waitsUntil;
        }

        // While it waits at a pick-up: it looks again when it runs after a stop (work came meanwhile), and sets off at once
        // when it is to stop after this task.
        public void Watch(bool on)
        {
            if (on) { Carrier.Stopped += Stopped; Carrier.Resumed += Resumed; }
            else { Carrier.Stopped -= Stopped; Carrier.Resumed -= Resumed; }
        }
        private void Stopped(Element e, StopToken token) { if (token.Mode != StopMode.Immediate && !Carrier.IsWorkPaused) Carrier.Continue(); }
        private void Resumed(Element e, StopToken token) { if (!Carrier.IsWorkPaused) Carrier.Continue(); }

        private void Deliver(TaskSequence t, IEnumerable<IRoundLoad> loads, string place)
        {
            var rest = new List<IRoundLoad>(loads);
            while (rest.Count > 0)
            {
                var next = NextDrop(rest, place);
                rest.Remove(next);
                if (next.Drop != place) t.Travel(next.Drop);
                place = next.Drop;
                next.AppendDelivery(t);
            }
            t.Callback(() => team.RoundEnded(taken.Count, used, task));
        }

        // `rest`: in the order they were loaded
        private IRoundLoad NextDrop(List<IRoundLoad> rest, string place)
        {
            switch (team.DropOrder)
            {
                case DropOrder.AsLoaded: return rest.Find(l => l.Drop == place) ?? rest[0];
                case DropOrder.LastLoadedFirst: return rest[rest.Count - 1];
                default: return Nearest(rest, place, l => l.Drop, true);
            }
        }

        // The nearest first; at the same distance in the order taken — `opensFirst` (drops): before that, what can be put down first.
        private IRoundLoad Nearest(List<IRoundLoad> loads, string from, Func<IRoundLoad, string> placeOf, bool opensFirst)
        {
            IRoundLoad best = null;
            double bestDistance = 0, bestOpens = 0;
            foreach (var l in loads)
            {
                double d = DistanceOf(from, placeOf(l)), opens = !opensFirst || double.IsNaN(l.NotBefore) ? double.NegativeInfinity : l.NotBefore;
                if (best != null && !(d < bestDistance || (d == bestDistance && opens < bestOpens))) continue;
                best = l; bestDistance = d; bestOpens = opens;
            }
            return best;
        }
    }
}
