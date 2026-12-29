using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>
    /// The battery of a team member (<see cref="TaskExecutor.Battery"/>): its charge falls with the distance it drives
    /// (empty or loaded, drawn when a move ends) and with the time it spends idle or busy (integrated at each change of the
    /// member's state), and rises while it is <see cref="ResourceStates.CHARGING"/>. Between state changes the charge is
    /// linear, so its time-weighted mean is exact; a move's distance use is taken when the move ends (the charge shown
    /// during a move does not fall by its distance until then). It never goes below zero or above the capacity: a member
    /// that runs flat goes on working (one warning) — give the team a higher <c>chargeBelow</c> or a larger capacity.
    /// Its statistics (mean and minimum charge, charges, energy used) are its own, reset at the warm-up; the time it
    /// charges is the member's <c>state:CHARGING</c> share, from its state tracker.
    /// </summary>
    public sealed class Battery
    {
        private readonly SimClock clock;
        private double level, last, rate, area, statsFrom, min;
        private bool warned;

        public Battery(SimClock clock, double capacity, string owner = null)
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            if (!(capacity > 0)) throw new ArgumentException("A battery needs a capacity above 0.", nameof(capacity));
            Capacity = capacity;
            Owner = owner;
            level = capacity;
        }

        /// <summary>Its capacity (energy units: kWh, %, …; the uses and the charge rate are in the same unit).</summary>
        public double Capacity { get; }

        /// <summary>Who it belongs to (the warning names it).</summary>
        public string Owner { get; set; }

        /// <summary>Its charge at the start of a run, as a fraction of <see cref="Capacity"/> (default full).</summary>
        public double Initial { get; set; } = 1;

        /// <summary>Energy per distance unit driven empty / with a load.</summary>
        public double UsePerDistanceEmpty { get; set; }
        public double UsePerDistanceLoaded { get; set; }

        /// <summary>Energy per model time unit while not busy (idle, stopped, waiting, charging excluded) / while busy
        /// (<see cref="ResourceStates.Busy"/>), and gained per model time unit while charging.</summary>
        public double UsePerTimeIdle { get; set; }
        public double UsePerTimeBusy { get; set; }
        public double ChargePerTime { get; set; }

        /// <summary>Its charge now (energy units).</summary>
        public double Level => LevelAt(clock.GetSimulationTime());

        /// <summary>Its charge now as a fraction of the capacity (0–1) — what the thresholds and a view's battery bar read.</summary>
        public double Fraction => Level / Capacity;

        /// <summary>Charges begun since the start or the warm-up.</summary>
        public int Charges { get; internal set; }

        /// <summary>Energy taken from it since the start or the warm-up (driving, idle and busy use; charging excluded).</summary>
        public double EnergyUsed
        {
            get
            {
                double l = level, a = 0;
                Integrate(ref l, ref a, clock.GetSimulationTime() - last, out _);
                return used + Math.Max(0, level - l);
            }
        }
        private double used;

        /// <summary>The time-weighted mean of its charge since the start or the warm-up, as a fraction of the capacity.</summary>
        public double AverageFraction
        {
            get
            {
                double now = clock.GetSimulationTime();
                double span = now - statsFrom;
                if (!(span > 0)) return Fraction;
                double l0 = level, a = area;
                Integrate(ref l0, ref a, now - last, out _);
                return a / span / Capacity;
            }
        }

        /// <summary>The lowest charge since the start or the warm-up, as a fraction of the capacity.</summary>
        public double MinFraction => Math.Min(min, Level) / Capacity;

        /// <summary>The time it takes to charge from now to <paramref name="fraction"/> of the capacity (0 when it is there
        /// already, +∞ without a charge rate).</summary>
        public double TimeToCharge(double fraction)
        {
            double need = Math.Min(1, fraction) * Capacity - Level;
            if (!(need > 1e-12)) return 0;
            return ChargePerTime > 0 ? need / ChargePerTime : double.PositiveInfinity;
        }

        // ── kept by its member ───────────────────────────────────────────────

        // A new run: full to its initial charge, statistics from now, the rate of the member's state.
        internal void Reset(ElementState state)
        {
            double now = clock.GetSimulationTime();
            level = Math.Max(0, Math.Min(1, Initial)) * Capacity;
            last = statsFrom = now;
            area = 0;
            min = level;
            Charges = 0;
            used = 0;
            warned = false;
            rate = RateOf(state);
        }

        // The warm-up: the statistics start again from the charge it has now.
        internal void ResetStatistics()
        {
            Advance();
            area = 0;
            statsFrom = last;
            min = level;
            Charges = 0;
            used = 0;
        }

        // The member's state changed: the charge so far at the old rate, the new rate from now.
        internal void StateChanged(ElementState state)
        {
            Advance();
            rate = RateOf(state);
        }

        // A move ended: its distance's energy.
        internal void Drive(double distance, bool loaded)
        {
            double use = distance * (loaded ? UsePerDistanceLoaded : UsePerDistanceEmpty);
            if (!(use > 0) || double.IsInfinity(use)) return;
            Advance();
            double take = Math.Min(level, use);
            level -= take;
            used += take;
            if (level < min) min = level;
            if (use > take + 1e-12) Flat();
        }

        private double RateOf(ElementState state)
        {
            if (state == ResourceStates.CHARGING) return ChargePerTime;
            foreach (var s in ResourceStates.Busy) if (s == state) return -UsePerTimeBusy;
            return -UsePerTimeIdle;
        }

        private void Advance()
        {
            double now = clock.GetSimulationTime();
            double dt = now - last;
            last = now;
            if (!(dt > 0)) return;
            double before = level;
            Integrate(ref level, ref area, dt, out bool flat);
            if (level < before) used += before - level;
            if (level < min) min = level;
            if (flat) Flat();
        }

        // The charge after dt at the current rate, bounded by 0 and the capacity, and its area over dt.
        private void Integrate(ref double l, ref double a, double dt, out bool flat)
        {
            flat = false;
            if (!(dt > 0)) return;
            double end = l + rate * dt;
            if (end < 0)
            {
                double t0 = rate < 0 ? l / -rate : 0;
                a += l * t0 / 2;
                l = 0;
                flat = true;
            }
            else if (end > Capacity)
            {
                double tf = rate > 0 ? (Capacity - l) / rate : 0;
                a += (l + Capacity) / 2 * tf + Capacity * (dt - tf);
                l = Capacity;
            }
            else
            {
                a += (l + end) / 2 * dt;
                l = end;
            }
        }

        private void Flat()
        {
            if (warned) return;
            warned = true;
            clock.Context.Warn($"Resource '{Owner}': its battery ran flat at t = {clock.GetSimulationTime():0.###}; it went on " +
                               "working at 0. Raise the team's energy.chargeBelow or its capacity, or add chargers.");
        }

        private double LevelAt(double t)
        {
            double l = level, a = 0;
            Integrate(ref l, ref a, t - last, out _);
            return l;
        }
    }

    /// <summary>
    /// A team's charging policy (<c>energy</c> settings), shared by its members: thresholds as fractions of a battery's
    /// capacity and the chargers. A member whose charge is under <see cref="ChargeBelow"/> when it finishes a task drives to
    /// the nearest free charger — waiting where it is (IDLE, not available) while none is free, first come first served —
    /// and charges to <see cref="ChargeTo"/>, not available meanwhile. A free member under <see cref="OpportunityBelow"/>
    /// drives to a free charger and charges to <see cref="ChargeTo"/> too, but gives way to any request once its charge is
    /// at least <see cref="ReleaseAbove"/> (an opportunity charge). The thresholds are checked when a task or a charge
    /// ends and when a charger frees; a free member's own idle use does not wake it.
    /// </summary>
    public sealed class EnergyPolicy
    {
        private readonly List<TaskExecutor> waiting = new List<TaskExecutor>();
        private readonly List<TaskExecutor> members = new List<TaskExecutor>();

        /// <param name="chargers">The charger nodes, one member each (null or empty: a member charges where it stands, with
        /// no limit).</param>
        public EnergyPolicy(IEnumerable<string> chargers = null)
        {
            var pool = new ParkingPool(chargers);
            Chargers = pool.Nodes.Count > 0 ? pool : null;
        }

        /// <summary>A member under it (a fraction of its capacity) at the end of a task goes to charge, not available.</summary>
        public double ChargeBelow { get; set; } = 0.2;

        /// <summary>A charge ends here (a fraction of the capacity).</summary>
        public double ChargeTo { get; set; } = 0.9;

        /// <summary>A free member under it goes to a free charger while staying available (0 = no opportunity charging).</summary>
        public double OpportunityBelow { get; set; }

        /// <summary>An opportunity charge gives way to any request once the charge is at least this (0 = from the start).</summary>
        public double ReleaseAbove { get; set; }

        /// <summary>The chargers (one member per node; null: a member charges where it stands).</summary>
        public ParkingPool Chargers { get; }

        /// <summary>Members waiting for a free charger now.</summary>
        public int Waiting => waiting.Count;

        /// <summary>A charger is free now (always, without chargers).</summary>
        public bool HasFreeCharger
        {
            get
            {
                if (Chargers == null) return true;
                foreach (var n in Chargers.Nodes) if (Chargers.HolderOf(n) == null) return true;
                return false;
            }
        }

        internal void Add(TaskExecutor member) { if (!members.Contains(member)) members.Add(member); }

        // A new run of the member: no charger, not in the line (nothing offered: the others start too).
        internal void Forget(TaskExecutor member)
        {
            waiting.Remove(member);
            Chargers?.Release(member);
            saidOutOfReach = false;
        }

        // The member is done with chargers (a charge ended or given up): its charger and its place in the line. The freed
        // charger goes to the line; to a free member's opportunity charge only when `offerFree` — not while a dispatcher
        // serves a request (the member it chose next must still be free when it gets its task).
        internal void Leave(TaskExecutor member, bool offerFree)
        {
            waiting.Remove(member);
            if (Chargers == null || Chargers.NodeOf(member) == null) return;
            Chargers.Release(member);
            Offer(offerFree);
        }

        // The nearest free charger it can reach, now held by it (true; always without chargers); else false.
        internal bool TryClaim(TaskExecutor member) => Chargers == null || Chargers.Claim(member) != null;

        // The nearest free charger for the member, now held by it; else it joins the line (false).
        internal bool ClaimOrWait(TaskExecutor member)
        {
            if (TryClaim(member)) return true;
            if (!waiting.Contains(member)) waiting.Add(member);
            SayOutOfReach(member);
            return false;
        }

        // A member with no way to any charger, free or taken, waits for one for ever: said once.
        private void SayOutOfReach(TaskExecutor member)
        {
            if (saidOutOfReach) return;
            foreach (var n in Chargers.Nodes) if (!double.IsInfinity(member.DistanceTo(n))) return;
            saidOutOfReach = true;
            var clock = member.GetSimClock();
            clock.Context.Warn($"Resource '{member.Name}': it has to charge and has no way from '{member.Location}' to a charger ({string.Join(", ", Chargers.Nodes)}): " +
                               $"it waits, from t = {clock.GetSimulationTime():0.###}. Check the tracks: a missing one, or a one-way one.");
        }

        private bool saidOutOfReach;

        // A charger freed: the first member in the line that can reach a free one takes the nearest; with nobody able to,
        // the first free member (in the team's order) that wants an opportunity charge.
        private void Offer(bool offerFree)
        {
            if (!HasFreeCharger) return;
            for (int i = 0; i < waiting.Count; i++)
            {
                var m = waiting[i];
                if (Chargers.Claim(m) == null) continue;   // none it can reach: it keeps its place
                waiting.RemoveAt(i);
                m.ChargerGranted();
                return;
            }
            if (!offerFree) return;
            foreach (var m in members)
                if (m.TryOpportunityCharge()) return;
        }
    }

    /// <summary>The owner of a task that, while <see cref="YieldsNow"/>, leaves its executor free for any request: the
    /// request takes the executor and the task ends where it is (a move first reaches the next node of its route).</summary>
    internal interface IYieldingTask : ITaskInterruption
    {
        bool YieldsNow(TaskSequence task);
    }

    /// <summary>What an executor does between tasks on its own: a charge, an opportunity charge, a drive to parking, a move
    /// aside on its rail, its turnaround after a task (<see cref="MemberTurnaround"/>).</summary>
    internal enum OwnWorkKind { Charge, OpportunityCharge, Park, GiveWay, Turnaround, Ahead }

    /// <summary>An executor's own work between tasks (<see cref="OwnWorkKind"/>): never taken by priority, paused (not
    /// interrupted) by the executor's stop; an opportunity charge, a drive to parking and one ahead of its work give way to any request.</summary>
    internal sealed class OwnWork : IYieldingTask
    {
        public readonly OwnWorkKind Kind;
        public bool Yielding;   // gives way to any request now
        public bool Counted;    // its charge was counted

        public OwnWork(OwnWorkKind kind, bool yielding) { Kind = kind; Yielding = yielding; }

        public bool YieldsNow(TaskSequence task) => Yielding;
        public bool CanInterrupt(TaskSequence task, TaskStep step, PreemptMode mode) => false;
        public bool InterruptsOnStop(TaskSequence task, TaskStep step) => false;
        public void Interrupted(TaskSequence task, TaskExecutor executor, PreemptMode mode, bool byStop) => executor.OwnWorkEnded(this, byStop);
        public void Paused(TaskSequence task, TaskExecutor executor, bool paused) { }
    }
}
