using System;
using SimuLean.Resources;

namespace SimuLean
{
    /// <summary>When a station sets itself up (a changeover) before processing an item (<see cref="StationSetup"/>).</summary>
    public enum SetupWhen
    {
        /// <summary>Never (the default: the station processes at once, as without a setup).</summary>
        None,
        /// <summary>Before every item's process.</summary>
        EachItem,
        /// <summary>Only when the item's value of <see cref="StationSetup.Label"/> differs from the previous item set up or
        /// processed at the same slot (a Multi-Server's server, a Combiner's assembly); the first item of a slot pays one
        /// when <see cref="StationSetup.First"/>.</summary>
        LabelChange,
    }

    /// <summary>A station that can set itself up before its process (<see cref="MultiServer"/>, <see cref="Combiner"/>,
    /// <see cref="SingleJobStation"/> / <see cref="PickingStation"/>, <see cref="AssemblyStation"/>, <see cref="Stacker"/>,
    /// <c>Naval.ErectionDock</c>).</summary>
    public interface ISetupStation
    {
        /// <summary>Its setup; null = none (the default).</summary>
        StationSetup Setup { get; set; }

        /// <summary>True when the station could take <paramref name="item"/> now without a setup because it is already set
        /// up for it: a <see cref="SetupWhen.LabelChange"/> rule and the slot that takes it next last set up / processed the
        /// item's value (an upstream queue grouping by setup prefers such items, <see cref="ItemsQueue.GroupBySetup"/>).
        /// Read-only: nothing is recorded.</summary>
        bool IsSetUpFor(Item item);
    }

    /// <summary>What a station tells its setup: the slot's state, and what follows the setup.</summary>
    internal interface ISetupHost
    {
        /// <summary>The slot (and the element, derived from its slots) changes state: WAITING_FOR_RESOURCE while the setup
        /// crew is coming, SETUP while it sets up.</summary>
        void SetupState(ServerProcess slot, ElementState state);

        /// <summary>The setup of <paramref name="slot"/> is over. <paramref name="keptResources"/>: its process resources
        /// are already there (they did the setup, <see cref="StationSetup.KeepForProcess"/>) — process at once; else ask the
        /// process resources (if any), then process.</summary>
        void SetupEnded(ServerProcess slot, bool keptResources);
    }

    /// <summary>A station whose setup can run after the item leaves (<see cref="StationSetup.After"/>): the slot turns
    /// over while it holds no item, and is told when it may take its next item and when the turn is over.</summary>
    internal interface ITurnHost : ISetupHost
    {
        /// <summary>No more than <see cref="StationSetup.ReadyAhead"/> of the turn is left: the slot counts as a free place
        /// for an item with a place reserved here (an upstream <see cref="Element.ReserveExit"/>).</summary>
        void TurnReady(ServerProcess slot);

        /// <summary>The turn of <paramref name="slot"/> is over: it is idle, or starts the job of the item that came in
        /// during its last <see cref="StationSetup.ReadyAhead"/>.</summary>
        void TurnEnded(ServerProcess slot);
    }

    /// <summary>
    /// A station's setup (changeover) before its process: when (<see cref="When"/>), how long (any sampler, as
    /// the process time, its own random stream: purpose <c>setup</c>) and who does it — the machine alone (no
    /// <see cref="Resources"/>), a crew of its own (<see cref="Resources"/>, requests and tasks of type
    /// <see cref="TaskType.Setup"/>: its members hold in SETUP; released when the setup ends) or the process's own resources
    /// (<see cref="KeepForProcess"/>: one request with the process use, before the setup; its members set up, then process —
    /// no new request). The station keeps the setup time (<see cref="Element.ScheduleWork"/>: its stops pause it); the slot
    /// is SETUP meanwhile. A setup crew can be preempted as a process crew (its setup work is the job's work).
    /// Statistics (two-source rule: its own counters): <see cref="Count"/> setups completed and their sampled
    /// <see cref="TotalTime"/>; the time in SETUP is the state tracker's.
    /// </summary>
    public sealed class StationSetup
    {
        /// <summary>When a setup is needed (None = never).</summary>
        public SetupWhen When { get; set; }
        /// <summary><see cref="SetupWhen.LabelChange"/>: the item label whose change needs a setup (e.g. <c>type</c>, <c>ref</c>).</summary>
        public string Label { get; set; } = "type";
        /// <summary><see cref="SetupWhen.LabelChange"/>: the first item of a slot needs a setup too (default true: the station
        /// does not know how it was left).</summary>
        public bool First { get; set; } = true;
        /// <summary>The setup duration (any sampler; expressions read the item and the station). Null = 0. A pair of the
        /// <see cref="Matrix"/> takes precedence.</summary>
        public IRandomSampler Time { get; set; }
        /// <summary>The setup times per from → to pair of <see cref="Label"/>'s values (null = <see cref="Time"/> for every
        /// setup); a pair it does not list uses <see cref="Time"/>.</summary>
        public SetupMatrix Matrix { get; set; }
        /// <summary>The setup crew (null = the machine sets up alone, even when its process needs an operator).</summary>
        public StationResources Resources { get; set; }
        /// <summary>The process's resources do the setup and stay for the process (one request, the process use's, made
        /// before the setup). Only with a process team that is the setup's (the build checks it).</summary>
        public bool KeepForProcess { get; set; }
        /// <summary>The setup runs after the item leaves its slot (a turnover: cleaning, resetting) instead of before the
        /// next item's process; the slot holds no item and takes none until it ends, also after the last item of a day.
        /// Only with <see cref="SetupWhen.EachItem"/>, no <see cref="Matrix"/> and no <see cref="KeepForProcess"/> (the next
        /// item is unknown when the turn starts); the time's expressions read the item that left. Multi-Server and
        /// Combiner (the build checks it).</summary>
        public bool After { get; set; }
        /// <summary>With <see cref="After"/>: the slot takes an item with a place reserved here (an upstream
        /// <see cref="Element.ReserveExit"/>) once no more than this time of its turn is left, so the upstream job (a
        /// preparation) overlaps the end of the turn; the item that comes in early waits in its slot until the turn ends.
        /// 0 = only once the turn is over.</summary>
        public double ReadyAhead { get; set; }

        /// <summary>Setups completed (since start or warm-up).</summary>
        public int Count { get; private set; }
        /// <summary>Their sampled durations summed (stop pauses not included; the time in SETUP is the state tracker's).</summary>
        public double TotalTime { get; private set; }
        /// <summary>The mean setup duration (0 without setups).</summary>
        public double MeanTime => Count > 0 ? TotalTime / Count : 0.0;

        /// <summary>True when it can need setups.</summary>
        public bool IsActive => When != SetupWhen.None;

        /// <summary>Warm-up / start: forget the setups counted so far.</summary>
        public void ResetStatistics() { Count = 0; TotalTime = 0; }

        /// <summary>The stations whose process resources can do the setup and stay for the process
        /// (<see cref="KeepForProcess"/>: one request per job). Not the assembly station (one request per task) nor the
        /// stacker (one per cycle): there the setup crew is its own.</summary>
        public static bool CanKeepForProcess(Element station)
            => station is MultiServer || station is SingleJobStation || station is SimuLean.Naval.ErectionDock;

        /// <summary>Does <paramref name="item"/> need a setup at <paramref name="slot"/>? Records the item's label value as the
        /// slot's last one, and the one before as the setup's <i>from</i> value (the <see cref="Matrix"/>'s pair).</summary>
        internal bool Needed(ServerProcess slot, Item item)
        {
            if (When == SetupWhen.None || After) return false;   // a turn runs when the item leaves (BeginAfter)
            string key = item?.GetLabelText(Label);   // a number as invariant text; null = the item has no such label
            bool had = slot.hasSetupKey;
            bool needed = When == SetupWhen.EachItem || (had ? !string.Equals(key, slot.setupKey, StringComparison.Ordinal) : First);
            slot.setupFrom = had ? slot.setupKey : null;
            slot.hasSetupFrom = had;
            slot.setupKey = key;
            slot.hasSetupKey = true;
            return needed;
        }

        /// <summary>The slot is set up for <paramref name="item"/>: a <see cref="SetupWhen.LabelChange"/> rule and the slot's
        /// last value is the item's (nothing recorded; <see cref="ISetupStation.IsSetUpFor"/>).</summary>
        internal bool Matches(ServerProcess slot, Item item)
            => When == SetupWhen.LabelChange && slot != null && slot.hasSetupKey
               && string.Equals(item?.GetLabelText(Label), slot.setupKey, StringComparison.Ordinal);

        // the sampler of the setup decided last at the slot: its matrix pair, else the setup time
        private IRandomSampler TimeFor(ServerProcess slot)
            => Matrix?.Find(slot.hasSetupFrom ? slot.setupFrom : null, slot.hasSetupFrom, slot.setupKey) ?? Time;

        /// <summary>Starts the setup of <paramref name="slot"/>'s job: the crew first (if any), then the setup time; the host
        /// is told when it is over. <paramref name="process"/> = the station's process resources (null = none).</summary>
        internal void Begin(Element station, ServerProcess slot, StationResources process, ISetupHost host)
        {
            var run = new SetupRun(this, station, slot, host, KeepForProcess && process != null ? process : null);
            slot.setup = run;
            if (run.Kept != null && slot.job != null && slot.job.BeforeEntry) run.Start();   // secured before the part: there
            else if (run.Kept != null)
            {
                host.SetupState(slot, ElementState.WAITING_FOR_RESOURCE);
                slot.job = run.Kept.AcquireWithSetup(station, slot.GetItem(), run.Start);
            }
            else if (Resources != null)
            {
                host.SetupState(slot, ElementState.WAITING_FOR_RESOURCE);
                run.Job = Resources.Acquire(station, slot.GetItem(), run.Start);
            }
            else run.Start();
        }

        /// <summary>Starts the turn of <paramref name="slot"/> after <paramref name="left"/> left it (<see cref="After"/>):
        /// its time drawn now with the item that left, then the crew (if any), then the time; the host is told when the slot is
        /// ready ahead and when the turn is over.</summary>
        internal void BeginAfter(Element station, ServerProcess slot, Item left, ITurnHost host)
        {
            var run = new SetupRun(this, station, slot, host, null) { Left = left, Turn = host };
            run.Draw();   // as the item leaves: labels changed downstream while the crew comes do not count
            slot.setup = run;
            slot.Turning = true;
            slot.TurnReady = false;
            if (Resources != null)
            {
                host.SetupState(slot, ElementState.WAITING_FOR_RESOURCE);
                run.Job = Resources.Acquire(station, left, run.Start);
            }
            else run.Start();
        }

        private void Completed(double duration) { Count++; TotalTime += duration; }

        /// <summary>One setup in progress at a slot: its timing event (<see cref="Element.ScheduleWork"/>).</summary>
        internal sealed class SetupRun : IEvent
        {
            private readonly StationSetup owner;
            private readonly Element station;
            private readonly ServerProcess slot;
            private readonly ISetupHost host;
            /// <summary>The process resources that set up and stay (<see cref="KeepForProcess"/>), or null.</summary>
            internal readonly StationResources Kept;
            /// <summary>The setup crew's job (its own crew), or null.</summary>
            internal ResourceJob Job;
            /// <summary>A turn (<see cref="After"/>): the item that left (the setup time reads it) and the station told.</summary>
            internal Item Left;
            internal ITurnHost Turn;
            private double duration;
            private bool drawn;
            // a turn with a ready-ahead window: its first part is running (the second starts when it ends)
            private bool firstPart;

            internal SetupRun(StationSetup owner, Element station, ServerProcess slot, ISetupHost host, StationResources kept)
            {
                this.owner = owner; this.station = station; this.slot = slot; this.host = host; Kept = kept;
            }

            // the crew is there (or none is needed): set up for the sampled time
            // the setup time, drawn once (a turn's when its item leaves, any other when its crew is there)
            internal void Draw()
            {
                if (drawn) return;
                drawn = true;
                var time = owner.TimeFor(slot);
                duration = time != null ? Math.Max(0, SimuLean.Expressions.Samplers.Sample(time, Turn != null ? Left : slot.GetItem(), station)) : 0;
            }

            internal void Start()
            {
                Draw();
                slot.SetupStart = station.GetSimClock().GetSimulationTime();
                slot.SetupDuration = duration;
                host.SetupState(slot, ElementState.SETUP);
                double first = duration;
                if (Turn != null && owner.ReadyAhead > 0)
                {
                    // the turn in two timed parts, so a stop shifts the ready-ahead moment as it shifts the end
                    double untilReady = duration - owner.ReadyAhead;
                    if (untilReady > 0) { firstPart = true; first = untilReady; }
                    else Ready();   // the whole turn is within the window
                }
                var work = station.ScheduleWork(this, first);
                // its crew may be taken while it works (the setup is the work of the crew's own job — never the slot's
                // process job secured before the part)
                (Kept ?? owner.Resources)?.SetupStarted(Kept != null ? slot.job : Job, slot, work);
            }

            private void Ready()
            {
                slot.TurnReady = true;
                Turn.TurnReady(slot);
            }

            void IEvent.Execute()
            {
                if (firstPart)
                {
                    firstPart = false;
                    var rest = station.ScheduleWork(this, Math.Min(duration, owner.ReadyAhead));
                    owner.Resources?.SetupStarted(Job, slot, rest);   // the crew's work is now the second part
                    Ready();
                    return;
                }
                slot.setup = null;
                owner.Completed(duration);
                if (Turn != null)
                {
                    var crew = Job;
                    Job = null;
                    owner.Resources?.ProcessEnded(crew);   // the crew is free
                    slot.Turning = false;
                    slot.TurnReady = false;
                    Turn.TurnEnded(slot);
                    return;
                }
                if (Kept != null)
                {
                    Kept.SetupEnded(slot.job);   // they go on to the process
                    host.SetupEnded(slot, true);
                    return;
                }
                var job = Job;
                Job = null;
                owner.Resources?.ProcessEnded(job);   // the crew is free
                host.SetupEnded(slot, false);
            }
        }
    }
}
