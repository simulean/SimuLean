using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// One processing slot of a workstation (a <see cref="MultiServer"/> slot, the single assembly
    /// process of a <see cref="Combiner"/> or <see cref="PickingStation"/>): the item it holds, its
    /// delay sampler and its own state. Each slot keeps an <see cref="ElementStateTracker"/>, so time
    /// per state is known per slot (per-slot utilisation) — the same <see cref="ElementState"/>
    /// vocabulary the element statistics use (the former separate <c>State</c> enum was removed).
    /// Scheduled through <see cref="Element.ScheduleWork"/>; on completion it calls
    /// <see cref="IWorkStation.CompleteServerProcess"/>.
    /// </summary>
    public class ServerProcess : IEvent
    {
        private readonly IWorkStation myServer;
        private readonly SimClock clock;
        private readonly IRandomSampler delay;
        private readonly ElementStateTracker tracker;

        public Item theItem;

        /// <summary>Resources assigned to the current job (stations with <c>StationResources</c>); null otherwise.</summary>
        public SimuLean.Resources.ResourceJob job;

        /// <summary>Time the current job started (progress views: (now − loadTime) / lastDelay).</summary>
        public double loadTime = 0.0;

        /// <summary>Sampled duration of the current / last job.</summary>
        public double lastDelay = 0.0;

        /// <summary>The current job's process work (its remaining time is the item's known stay); null before it starts.</summary>
        public WorkHandle Work { get; internal set; }

        // ── setup (StationSetup) ─────────────────────────────────
        /// <summary>True while the slot sets up (or waits for its setup crew) before its job's process.</summary>
        public bool InSetup => setup != null;
        /// <summary>When the current / last setup started, and its sampled duration (progress views; shifted by pauses).</summary>
        public double SetupStart { get; internal set; }
        public double SetupDuration { get; internal set; }
        internal StationSetup.SetupRun setup;
        /// <summary>True while the slot turns over after its item left (<see cref="StationSetup.After"/>): SETUP (or
        /// WAITING_FOR_RESOURCE while its crew comes), no item of its own until an item reserved here comes in.</summary>
        public bool Turning { get; internal set; }
        /// <summary>True while a turning slot is within its <see cref="StationSetup.ReadyAhead"/>: a free place for an item
        /// with a place reserved here.</summary>
        public bool TurnReady { get; internal set; }
        // the last label value set up here (SetupWhen.LabelChange)
        internal string setupKey;
        internal bool hasSetupKey;
        // the value before it, for the setup being decided (the setup matrix's from; none for the slot's first)
        internal string setupFrom;
        internal bool hasSetupFrom;

        /// <param name="index">Position of the slot in its station (0-based), for reports.</param>
        public ServerProcess(IWorkStation myServer, IRandomSampler randomDelay, SimClock clock, int index = 0)
        {
            this.myServer = myServer;
            this.clock = clock;
            delay = randomDelay;
            Index = index;
            tracker = new ElementStateTracker(ElementState.IDLE, clock.GetSimulationTime(), keepLog: false);   // totals only
        }

        /// <summary>Position of the slot in its station.</summary>
        public int Index { get; }

        public Item GetItem() => theItem;
        public void SetItem(Item item) => theItem = item;

        public double GetDelay()
        {
            // Expressions read the item being processed and the station.
            return SimuLean.Expressions.Samplers.Sample(delay, theItem, myServer as Element);
        }

        /// <summary>The time its job is expected to take, or what is left of it once it has started (counted from when it
        /// started, not from the time drawn); NaN = unknown, or paused. Draws nothing.</summary>
        internal double ExpectedLeft()
        {
            double mean = SimuLean.Expressions.Samplers.Expected(delay, theItem, myServer as Element);
            if (Work == null || Work.IsDone || Work.IsCancelled) return mean;
            return Work.IsPaused ? double.NaN : System.Math.Max(0, loadTime + mean - clock.GetSimulationTime());
        }

        void IEvent.Execute() => myServer.CompleteServerProcess(this);

        // ── state (per slot) ─────────────────────────────────────────────────

        /// <summary>Current state of the slot.</summary>
        /// <summary>Its index in the owner's work-in-progress list (MultiServer, −1 = not in it).</summary>
        internal int WorkIndex = -1;
        /// <summary>Its index in the owner's list of loaded slots waiting for a resource (MultiServer, −1 = not in it).</summary>
        internal int WaitIndex = -1;

        // The slot's own state (what the station's logic reads), and the stop state its station shows, if any: while the
        // station's stop is effective the slot accounts the stop state, like the element.
        private ElementState state = ElementState.IDLE;
        private ElementState? stopShown;

        /// <summary>The slot's own state (regardless of a stop of its station; the statistics account the stop state).</summary>
        public ElementState GetState() => state;

        /// <summary>Changes the slot state, accumulating the time spent in the previous one.</summary>
        public void SetState(ElementState newState)
        {
            state = newState;
            if (stopShown == null) tracker.Transition(newState, clock.GetSimulationTime());
        }

        /// <summary>The station's effective stop state (null = running): accounted instead of the slot's own state while
        /// set, so a slot paused by an Immediate stop is not counted PROCESSING (<see cref="Element.OnStopShown"/>).</summary>
        public void ShowStop(ElementState? stop)
        {
            stopShown = stop;
            tracker.Transition(stop ?? state, clock.GetSimulationTime());
        }

        /// <summary>Time this slot spent in <paramref name="state"/> since its last reset.</summary>
        public double GetTimeInState(ElementState state) => tracker.GetTimeInState(state, clock.GetSimulationTime());

        /// <summary>Fraction of the observed time this slot spent in <paramref name="state"/>.</summary>
        public double GetStateRatio(ElementState state) => tracker.GetStateRatio(state, clock.GetSimulationTime());

        /// <summary>State name → accumulated time for this slot.</summary>
        public Dictionary<string, double> GetStateSnapshot() => tracker.GetAllAccumulated(clock.GetSimulationTime());

        /// <summary>Warm-up: forget the time accounted so far, keeping the current state.</summary>
        public void ResetStatistics() => tracker.Reset(tracker.CurrentState, clock.GetSimulationTime());
    }
}
