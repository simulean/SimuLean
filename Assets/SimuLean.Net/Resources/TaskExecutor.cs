using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>
    /// A <see cref="Resource"/> that runs <see cref="TaskSequence"/>s, one at a time, step by step. Every concrete
    /// kind (operator, AGV, crane, AS/RS, robot) is a task executor with its own defaults. Timed steps go through
    /// <see cref="Element.ScheduleWork"/>, so an <c>Immediate</c> stop pauses them; an <c>AfterCurrent</c> stop
    /// lets the task finish and then takes effect. Abstract executors travel instantly; spatial ones travel with
    /// their <see cref="TravelModel"/> (asynchronous: a planned duration, or open-ended until <see cref="Arrive"/>),
    /// exposing the move as <see cref="CurrentLeg"/> for views.
    /// </summary>
    public partial class TaskExecutor : Resource
    {
        /// <summary>A task in progress is work an AfterCurrent stop (shift end, break) waits for, also while it holds the
        /// resource in a process or walks open-ended (no timed work then).</summary>
        protected override bool HasWorkInProgress => CurrentTask != null || base.HasWorkInProgress;

        private readonly List<Item> carried = new List<Item>();
        private WorkHandle pending;
        private TaskSequence homeTrip;   // the walk back to the home node (ReturnHome): not a task of the statistics

        public TaskExecutor(string name, SimClock clock, ResourceMode mode = ResourceMode.Abstract, IVElement vElement = null)
            : base(name, clock, mode, vElement) { }

        /// <summary>How a spatial executor travels between locations (network, matrix, …). Required for spatial
        /// executors that travel to a location.</summary>
        public ITravelModel TravelModel { get; set; }

        /// <summary>The parking places its team shares (null: none): with <see cref="Resource.ReturnHome"/> it goes after
        /// each task to the nearest free one instead of its home, and gives it up when it starts its next task.</summary>
        public ParkingPool Parking { get; set; }

        /// <summary>Its battery (null: it uses no energy) — a view's battery bar reads <see cref="Battery.Fraction"/>.</summary>
        public Battery Battery
        {
            get => battery;
            set
            {
                if (battery == null && value != null) StateChanged += (e, old, s) => battery?.StateChanged(s);
                battery = value;
            }
        }
        private Battery battery;

        /// <summary>Its team's charging policy and chargers (null: it never charges; with a <see cref="Battery"/> the charge
        /// only falls).</summary>
        public EnergyPolicy Energy { get; set; }

        /// <summary>A free member drives to the nearest free place of its team's <see cref="Parking"/>, staying available
        /// on the way (any request takes it); off by default.</summary>
        public bool ParkWhenIdle { get; set; }

        /// <summary>A task already given to it that must wait before it starts (a <see cref="TaskSequence.HoldUntil"/> before
        /// the task's first travel) is waited for at the node of that first travel: the member travels there empty at once,
        /// then waits in the hold's state. Off by default: it waits where it is. Its own work (charging, parking, giving
        /// way) is not concerned; a hold with its own <see cref="TaskStep.Approach"/> goes there whether this is on or not.</summary>
        public bool ApproachBeforeStart { get; set; }

        // Where the member goes before it waits in a hold of `task` (null: it waits where it is): the hold's own approach
        // node, else — approaching before a start — the node of the task's first travel, when the hold comes before it.
        private string ApproachOf(TaskSequence task, TaskStep step)
        {
            if (Mode != ResourceMode.Spatial) return null;
            string node = step.Approach;
            if (node == null && ApproachBeforeStart && step.Ready != null && task != ownTask && task != homeTrip)
            {
                for (int i = 0; i < task.CurrentStep; i++) if (task.Steps[i].Kind == StepKind.Travel) return null;   // under way already
                for (int i = task.CurrentStep + 1; i < task.Steps.Count; i++)
                {
                    var s = task.Steps[i];
                    if (s.Kind == StepKind.Travel) { node = s.Duration == null ? s.Node : null; break; }
                    if (s.Expansion != null || s.Kind == StepKind.Hold) break;   // not known yet
                }
            }
            return string.IsNullOrEmpty(node) || node == Location ? null : node;
        }

        /// <summary>True while it charges or goes to charge (its own work between tasks, not a task).</summary>
        public bool IsCharging => ownWork != null && ownWork.Kind != OwnWorkKind.Park && ownWork.Kind != OwnWorkKind.Turnaround;

        /// <summary>True while it drives home or to parking: no work waits for it.</summary>
        internal bool GoesToPark => CurrentTask != null && (CurrentTask == homeTrip || (CurrentTask == ownTask && ownWork?.Kind == OwnWorkKind.Park));

        /// <summary>Its turnaround after each task it completes (null: free at once): its team's <c>turnaround.*</c>.</summary>
        public MemberTurnaround Turnaround { get; set; }

        // its own work between tasks (a charge, a drive to parking): not a task of the statistics
        private TaskSequence ownTask;
        private OwnWork ownWork;

        /// <summary>The rail it shares with its team (null: none): its moves along the rail ask for the stretch they sweep
        /// and wait (<see cref="ResourceStates.ZONE_WAIT"/>) while a neighbour holds it.</summary>
        public RailZone Rail { get; internal set; }

        // The team that gives it its work (null: none).
        internal ResourceDispatcher Team { get; set; }

        // its travel step waits for its stretch of rail (the rail tells it when it may go: RailGo)
        private bool railWaiting;

        /// <summary>The move it is making (null when not travelling) — the animation contract.</summary>
        public TravelLeg CurrentLeg { get; private set; }

        /// <summary>The step it is on (null when free) — for views: what it is loading / unloading, and when.</summary>
        public TaskStep CurrentStep
            => CurrentTask != null && CurrentTask.CurrentStep >= 0 && !CurrentTask.IsDone ? CurrentTask.Steps[CurrentTask.CurrentStep] : null;

        internal double WaitsUntil => CurrentStep?.Until ?? double.NaN;   // the time its wait ends by itself (NaN: it is not in one)

        /// <summary>Start / end (simulation time) of the current timed step (travel, load, unload, process…); NaN
        /// for instant or holding steps. Shifted by a stop like <see cref="CurrentLeg"/>.</summary>
        public double StepStartTime { get; private set; } = double.NaN;
        public double StepEndTime { get; private set; } = double.NaN;
        private double stepPausedAt = double.NaN;

        /// <summary>Record every move in <see cref="Moves"/> (calibration). Off by default.</summary>
        public bool RecordMoves { get; set; }

        /// <summary>The moves made since <see cref="Element.Start"/> (when <see cref="RecordMoves"/>).</summary>
        public IReadOnlyList<MoveRecord> Moves => moves;
        private readonly List<MoveRecord> moves = new List<MoveRecord>();

        /// <summary>Raised when a move starts (views animate it).</summary>
        public event Action<TaskExecutor, TravelLeg> TravelStarted;

        /// <summary>Distance travelled in the moves ended since start or warm-up (a move counts when it ends, all of it; an
        /// interrupted move up to the node where it stopped), loaded and empty (the walks back home or to parking included),
        /// and the empty moves among them (<see cref="EmptyTrips"/>, moves of a positive distance).</summary>
        public double DistanceTravelled => DistanceLoaded + DistanceEmpty;
        public double DistanceLoaded { get; private set; }
        public double DistanceEmpty { get; private set; }
        public int EmptyTrips { get; private set; }

        /// <summary>Times it took another way round a closed level crossing (a team that re-routes:
        /// <see cref="TrafficNetworkTravel.Reroute"/>), since start or warm-up.</summary>
        public int Reroutes { get; internal set; }

        public override double DistanceTo(string location)
        {
            if (Mode == ResourceMode.Abstract || location == null || Location == null) return 0;
            return TravelModel != null ? TravelModel.Distance(Location, location) : 0;
        }

        /// <summary>Ends an open-ended move (planned duration NaN): it is at its destination now. False if it is
        /// not making one.</summary>
        public bool Arrive()
        {
            if (CurrentLeg == null || !CurrentLeg.IsOpenEnded || pending != null) return false;
            if (draining) { Drained(CurrentLeg.To); return true; }   // an interrupted open-ended move reached its end
            var to = CurrentLeg.To;
            Log(CurrentLeg);
            CurrentLeg = null;
            if (to != null) Location = to;
            Rail?.Arrived(this);
            Next();
            return true;
        }

        /// <summary>Default load / unload times when a step does not give its own.</summary>
        public double LoadTime { get; set; }
        public double UnloadTime { get; set; }

        /// <summary>Items it carries now.</summary>
        public IReadOnlyList<Item> Carried => carried;

        /// <summary>Raised when a task starts and when it completes (after <see cref="TaskSequence.Completed"/>).</summary>
        public event Action<TaskExecutor, TaskSequence> TaskStarted, TaskFinished;

        /// <summary>A load / unload step starts: the member, the item and the step's time (the signals <c>Loading</c> /
        /// <c>Unloading</c> of reactions). Raised before the step's state, nothing scheduled.</summary>
        public event Action<Element, Item, double> LoadStarted, UnloadStarted;

        /// <summary>Starts <paramref name="task"/> now. Throws if the executor is not available.</summary>
        public void Execute(TaskSequence task)
        {
            if (task == null) throw new ArgumentNullException(nameof(task));
            if (!IsAvailable) throw new InvalidOperationException($"Resource '{Name}' is not available (busy or stopped).");
            if (task.CurrentStep >= 0) throw new InvalidOperationException($"Task '{task.Name}' already ran.");
            if (CurrentTask != null) YieldOwnWork();   // its own work gives way (available: it yields now)
            if (task != homeTrip && task != ownTask) { Parking?.Release(this); KeptFor = null; }   // leaves its parking place for the task
            Begin(task);
        }

        // Starts a task without the availability check: Execute's, and the turnaround, which holds the member (it is not
        // available) from before its last task's Completed handlers run.
        private void Begin(TaskSequence task)
        {
            CurrentTask = task;
            task.Executor = this;
            task.StartTime = simClock.GetSimulationTime();
            task.CurrentStep = -1;
            TaskStarted?.Invoke(this, task);
            if (draining) return;   // still on its way to the next node of an interrupted move: the task starts there
            Next();
        }

        /// <summary>Lets a task waiting in a <c>Hold</c> step go on. Returns false if it is not holding.</summary>
        public bool Continue()
        {
            var task = CurrentTask;
            if (task == null || task.IsDone || task.CurrentStep < 0 || task.Steps[task.CurrentStep].Kind != StepKind.Hold)
                return false;
            Next();
            return true;
        }

        // Runs steps until one takes time (or holds), then waits for it.
        private void Next()
        {
            var task = CurrentTask;
            while (true)
            {
                task.CurrentStep++;
                ForgetHoldEnd();
                if (task.IsDone) { Finish(task); return; }
                var step = task.Steps[task.CurrentStep];
                switch (step.Kind)
                {
                    case StepKind.Callback:
                        if (step.Expansion != null) task.ExpandCurrent(step.Expansion);
                        step.Action?.Invoke();
                        if (CurrentTask != task) return;   // the callback re-dispatched / reset: stop here
                        continue;
                    case StepKind.Hold:
                        if (step.Ready != null && step.Ready()) continue;   // already done: no hold
                        if (step.Until <= simClock.GetSimulationTime()) continue;
                        string approach = ApproachOf(task, step);
                        if (approach != null)
                        {
                            // it waits where its work starts: there first, empty (the travel step runs next)
                            task.InsertTravelBefore(task.CurrentStep, approach);
                            task.CurrentStep--;
                            continue;
                        }
                        SetState(step.HoldState ?? ResourceStates.HELD);
                        if (!double.IsNaN(step.Until)) EndHoldAt(task, step);
                        return;
                    case StepKind.Travel:
                    {
                        if (step.Target != null) step.Node = step.Target() ?? step.Node;   // where it is now
                        TravelPlan plan = PlanTravel(step);
                        string to = Mode == ResourceMode.Spatial ? step.Node : null;
                        if (plan.Duration <= 0) { if (to != null) Location = to; continue; }
                        bool detour = false;
                        if (Rail != null && step.Duration == null && to != null)
                        {
                            // its stretch of rail first: it waits while a neighbour holds it, or is sent aside first
                            string go = Rail.Enter(this, to);
                            if (go == null) { railWaiting = true; SetState(Rail.WaitStateOf(this)); return; }
                            if (go != to) { detour = true; to = go; plan = TravelModel.Plan(this, Location, go); }
                        }
                        SetState(carried.Count > 0 ? ResourceStates.TRAVELING_LOADED : ResourceStates.TRAVELING_EMPTY);
                        double now = simClock.GetSimulationTime();
                        CurrentLeg = new TravelLeg
                        {
                            From = Location, To = to, Route = plan.Route, Path = plan.Path, Distance = plan.Distance, NodeTimes = plan.NodeTimes,
                            StartTime = now, EndTime = now + plan.Duration, Carried = CarriedSnapshot(),
                            PausedAt = Frozen ? now : double.NaN,   // begun while stopped: it stands until it runs
                        };
                        TravelStarted?.Invoke(this, CurrentLeg);
                        if (double.IsNaN(plan.Duration))
                        {
                            // open-ended: Arrive() goes on — from the model itself (traffic) or from outside (physics)
                            if (step.Duration == null && TravelModel is IDrivenTravel driven) driven.Begin(this, CurrentLeg);
                            return;
                        }
                        Wait(plan.Duration, step, to, detour);
                        return;
                    }
                    case StepKind.Load:
                    {
                        double t = step.Duration != null ? step.Duration() : LoadTime;
                        LoadStarted?.Invoke(this, step.Item, Math.Max(0, t));
                        if (t <= 0) { Loaded(step); if (CurrentTask != task) return; continue; }
                        SetState(ResourceStates.LOADING);
                        Wait(t, step, null);
                        return;
                    }
                    case StepKind.Unload:
                    {
                        double t = step.Duration != null ? step.Duration() : UnloadTime;
                        UnloadStarted?.Invoke(this, step.Item, Math.Max(0, t));
                        if (t <= 0) { Unloaded(step); if (CurrentTask != task) return; continue; }
                        SetState(ResourceStates.UNLOADING);
                        Wait(t, step, null);
                        return;
                    }
                    default:
                    {
                        double t = step.Duration != null ? step.Duration() : 0;
                        if (double.IsNaN(t) || t < 0) t = 0;
                        if (t == 0) continue;
                        SetState(step.HoldState.HasValue ? step.HoldState.Value   // a step in its own state (charging)
                               : step.Kind == StepKind.Process ? ElementState.PROCESSING
                               : step.Kind == StepKind.Setup ? ElementState.SETUP
                               : ResourceStates.WAITING);
                        Wait(t, step, null);
                        return;
                    }
                }
            }
        }

        // The time comes whether it works or is stopped: not a work of its own.
        private void EndHoldAt(TaskSequence task, TaskStep step)
            => holdEnd = simClock.Schedule(() =>
            {
                if (CurrentTask != task || task.IsDone || task.Steps[task.CurrentStep] != step) return;
                if (Frozen) endedHold = step;   // what comes next, however short, is done when it runs
                else Continue();
            }, step.Until - simClock.GetSimulationTime());

        // The time its wait ends: one that is over before leaves none behind, which would do nothing but keep a run that ends
        // when nothing is left going.
        private EventHandle holdEnd;

        private void ForgetHoldEnd()
        {
            holdEnd?.Cancel();
            holdEnd = null;
        }

        private TaskStep endedHold;   // a wait whose time came while it was stopped

        private void AfterEndedHold()
        {
            if (endedHold == null || Frozen) return;
            var step = endedHold;
            endedHold = null;
            if (CurrentTask != null && !CurrentTask.IsDone && CurrentTask.CurrentStep >= 0 && CurrentTask.Steps[CurrentTask.CurrentStep] == step) Continue();
        }

        // A defined time (abstract transport) wins; else the travel model to the step's location.
        private TravelPlan PlanTravel(TaskStep step)
        {
            if (step.Duration != null)
                return new TravelPlan { Duration = Math.Max(0, step.Duration()) };
            string node = step.Node;
            if (Mode == ResourceMode.Abstract || string.IsNullOrEmpty(node) || node == Location) return new TravelPlan();
            if (TravelModel == null)
                throw new InvalidOperationException($"Spatial resource '{Name}' has no travel model.");
            if (Location == null)
                throw new InvalidOperationException($"Spatial resource '{Name}' has no location (set its home node).");
            return PlanAlongWay(node) ?? TravelModel.Plan(this, Location, node);
        }

        // The step takes `time`: its end is a StepEnd holding the task, the step and (a travel) its destination node.
        private void Wait(double time, TaskStep step, string to, bool detour = false)
        {
            StepStartTime = simClock.GetSimulationTime();
            StepEndTime = StepStartTime + time;
            stepPausedAt = Frozen ? StepStartTime : double.NaN;
            pending = ScheduleWork(new StepEnd(this, CurrentTask, step, to) { Detour = detour }, time);
        }

        // A timed step ended: its effect (a travel arrives, a load / unload takes effect), then the task's next step — only
        // if the executor still works on that task (one reset or re-dispatched meanwhile is not moved on).
        private void StepEnded(StepEnd end)
        {
            pending = null;
            StepStartTime = StepEndTime = double.NaN;
            switch (end.Step.Kind)
            {
                case StepKind.Travel:
                    Log(CurrentLeg); CurrentLeg = null; if (end.To != null) Location = end.To;
                    Rail?.Arrived(this);
                    // sent aside on its rail: the same travel step again, from here
                    if (end.Detour && CurrentTask == end.Task) { end.Task.CurrentStep--; Next(); return; }
                    break;
                case StepKind.Load: Loaded(end.Step); break;
                case StepKind.Unload: Unloaded(end.Step); break;
            }
            if (CurrentTask == end.Task) Next();
        }

        /// <summary>Its rail let its waiting move go: the travel step runs again (the stretch is its own now).</summary>
        internal void RailGo()
        {
            var task = CurrentTask;
            if (!railWaiting || task == null || task.IsDone || task.CurrentStep < 0 || task.Steps[task.CurrentStep].Kind != StepKind.Travel) return;
            railWaiting = false;
            task.CurrentStep--;
            Next();
        }

        /// <summary>Its rail's reason for its waiting move changed (a neighbour, or a level crossing): the state follows.</summary>
        internal void RailWaitState(ElementState state)
        {
            if (railWaiting && UnderlyingState != state) SetState(state);
        }

        /// <summary>Its rail sends it aside (free, no task): its own work, a drive to <paramref name="node"/> — busy, not a
        /// task of the statistics; free again there.</summary>
        internal void RailGiveWay(string node)
        {
            if (CurrentTask != null || !IsAvailable) return;
            ownWork = new OwnWork(OwnWorkKind.GiveWay, false);
            ownTask = new TaskSequence(TaskType.Other, null, "Give way") { Interruption = ownWork, Preemptable = false }.Travel(node);
            Execute(ownTask);
        }

        // free now: a move waiting on its rail for it to give way goes first (before its team offers it new work)
        protected override void BeforeAvailable() => Rail?.Freed(this);

        // its task is taken away: a move waiting for its rail (or for after a move aside) gives its claim up; a move under
        // way keeps its stretch until it ends
        private void LeaveRailWait()
        {
            railWaiting = false;
            Rail?.Cancel(this);
        }

        private void Loaded(TaskStep step)
        {
            carried.Add(step.Item);
            carriedSnapshot = null;
            step.ItemAction?.Invoke(step.Item);
        }

        private void Unloaded(TaskStep step)
        {
            carried.Remove(step.Item);
            carriedSnapshot = null;
            step.ItemAction?.Invoke(step.Item);
        }

        // The load as a travel leg records it: one copy shared by the legs while the load does not change.
        private Item[] carriedSnapshot;
        private Item[] CarriedSnapshot() => carriedSnapshot ?? (carriedSnapshot = carried.ToArray());

        /// <summary>Traffic: waiting at a node for the next segment (state <see cref="ResourceStates.TRAFFIC_WAIT"/>; for a
        /// closed level crossing <see cref="ResourceStates.CROSSING_WAIT"/>) or moving again.</summary>
        internal void TrafficWaiting(bool waiting, bool crossing = false, bool zone = false)
            => SetState(waiting ? (crossing ? ResourceStates.CROSSING_WAIT : zone ? ResourceStates.TRAFFIC_ZONE_WAIT : ResourceStates.TRAFFIC_WAIT)
                       : carried.Count > 0 ? ResourceStates.TRAVELING_LOADED : ResourceStates.TRAVELING_EMPTY);

        // A stop mid-way freezes the move's position (its timed work is paused by Element.Stop); the resume shifts it.
        protected override void OnStopped(StopToken token)
        {
            bool busy = CurrentTask != null;
            // its own work that gives way gives way to a stop too (a break is not delayed by a drive to parking or an
            // opportunity charge): a move ends at its next node, a charge stops where it is
            if (CurrentTask != null && CurrentTask == ownTask && CurrentTask.YieldsNow)
            {
                YieldOwnWork(byStop: true);
                if (!draining) AfterWorkCompleted();
            }
            base.OnStopped(token);
            if (token.Mode == StopMode.Immediate) InterruptByStop();
            if (busy && CurrentTask == null && !draining && !IsAvailable) RestStopped();   // the stop took its work: it stands here
            if (IsWorkPaused) Freeze();
        }

        // The move's position and the step's progress stand still (a stop, or the group of a joint move held).
        private void Freeze()
        {
            var leg = CurrentLeg;
            if (leg != null && double.IsNaN(leg.PausedAt))
                leg.PausedAt = simClock.GetSimulationTime();
            if (pending != null && double.IsNaN(stepPausedAt))
                stepPausedAt = simClock.GetSimulationTime();
        }

        // Its work runs again: the leg and the step times shift by the pause.
        private void Unfreeze()
        {
            if (Frozen) return;
            var leg = CurrentLeg;
            if (leg != null && !double.IsNaN(leg.PausedAt))
            {
                double now = simClock.GetSimulationTime(), shift = now - leg.PausedAt;
                leg.StartTime += shift;
                leg.EndTime += shift;
                if (leg.SegmentEndTime > leg.PausedAt)
                {
                    // the track it is on, which it may have been given while it was stopped
                    double still = now - Math.Max(leg.PausedAt, leg.SegmentStartTime - leg.SegmentTurnTime);
                    leg.SegmentStartTime += still; leg.SegmentEndTime += still;
                }
                leg.PausedAt = double.NaN;
            }
            if (!double.IsNaN(stepPausedAt))
            {
                double shift = simClock.GetSimulationTime() - stepPausedAt;
                StepStartTime += shift; StepEndTime += shift;
                stepPausedAt = double.NaN;
            }
        }

        // Stopped (Immediate) or held for its group: its timed work stands still.
        private bool Frozen => IsWorkPaused || groupHolds > 0;

        private int groupHolds;

        /// <summary>True while its work is held because another carrier of its joint move is stopped (several carriers
        /// moving one load: the whole group pauses while loaded); views halt it as for a stop.</summary>
        public bool IsGroupHeld => groupHolds > 0;

        /// <summary>A carrier of its joint move stopped while they are loaded: its timed work stands still — the whole
        /// group pauses — until as many <see cref="ReleaseForGroup"/>.</summary>
        internal void HoldForGroup()
        {
            if (groupHolds++ > 0) return;
            HoldAllWork();
            Freeze();
        }

        internal void ReleaseForGroup()
        {
            if (groupHolds == 0 || --groupHolds > 0) return;
            ReleaseAllWork();
            Unfreeze();
            AfterEndedHold();
        }

        protected override void OnResumed(StopToken token)
        {
            Unfreeze();
            Rail?.Resumed(this);   // a move waiting for its rail may go now
            if (waitingForMe != null && !IsWorkPaused)
            {
                // wait for the same member: back, its job goes on
                var task = waitingForMe;
                waitingForMe = null;
                if (CurrentTask == task) task.Interruption.Paused(task, this, false);
            }
            AfterEndedHold();
            // back from a stop under its team's threshold: it charges before it is free (nothing without a battery)
            if (CurrentTask == null && !draining && !IsDown && !IsInputBlocked && NeedsCharge()) StartCharge(OwnWorkKind.Charge);
            base.OnResumed(token);
            chargedTo = double.NaN; usedToPark = 0;   // a stop is long: it may top up again
            if (!IsDown && !IsInputBlocked && !(Team?.GivesWorkLater ?? false) && GoHomeOwed()) return;
            StartIdleWork();
        }

        // The stop began when its work ended: home now, if there is no work for it (a team that gives it out at its times, or
        // asks a planner, has looked first).
        internal bool GoHomeOwed()
        {
            if (!homeOwed) return false;
            homeOwed = false;
            return CurrentTask == null && !draining && KeptFor == null && IsAvailable && GoHome();
        }

        // An interrupted open-ended move: the distance along its route up to the node it now ends at (NaN = not draining).
        private double drainedDistance = double.NaN;

        // One step of a route: on a network, the length of the track it takes, as it is now (empty or loaded).
        private double StepLength(string from, string to)
            => TravelModel is TrafficNetworkTravel t ? t.Network.StepLength(from, to, Carried.Count > 0)
             : TravelModel is NetworkTravel n ? n.StepLength(from, to, Carried.Count > 0) : TravelModel.Distance(from, to);

        /// <summary>How far it has come on the move it is making, which its distances do not count yet: a move counts when it ends.
        /// 0 when it makes none, or one that something outside the model drives.</summary>
        internal double DistanceUnderWay()
        {
            var leg = CurrentLeg;
            if (leg == null || Mode != ResourceMode.Spatial || TravelModel == null) return 0;
            double now = double.IsNaN(leg.PausedAt) ? simClock.GetSimulationTime() : leg.PausedAt;
            var r = leg.Route;
            int at = leg.SegmentIndex;
            double part;
            if (leg.IsOpenEnded)
            {
                double step = leg.SegmentEndTime - leg.SegmentStartTime;
                part = step > 0 ? Math.Max(0, Math.Min(1, (now - leg.SegmentStartTime) / step)) : 1;   // (before it: it turns)
            }
            else if (r == null || !leg.StepAt(now, out at, out part)) return leg.Distance * leg.Fraction(now);   // at an even pace
            if (r == null || at < 0) return 0;
            double far = 0;
            for (int i = 0; i < at && i + 1 < r.Count; i++) far += StepLength(r[i], r[i + 1]);
            return at + 1 < r.Count ? far + part * StepLength(r[at], r[at + 1]) : far;
        }

        private double DistanceAlong(TravelLeg leg)
        {
            var r = leg.Route;
            if (r == null || r.Count < 2 || TravelModel == null || leg.To == null) return double.NaN;
            if (leg.SegmentIndex <= 0 && r[0] == leg.To) return 0;   // it waited where it stood: it never left
            double cum = 0;
            for (int i = 1; i < r.Count; i++)
            {
                cum += StepLength(r[i - 1], r[i]);
                if (r[i] == leg.To && i > leg.SegmentIndex) return cum;
            }
            return double.NaN;
        }

        // A move ended (arrived, or stopped at a node after an interruption): its distance counts, loaded or empty.
        private void Log(TravelLeg leg)
        {
            double distance = double.IsNaN(drainedDistance) ? leg?.Distance ?? 0 : drainedDistance;
            drainedDistance = double.NaN;
            if (leg == null) return;
            if (distance > 0 && !double.IsInfinity(distance))
            {
                if (leg.Carried != null && leg.Carried.Count > 0) DistanceLoaded += distance;
                else { DistanceEmpty += distance; EmptyTrips++; }
                battery?.Drive(distance, leg.Carried != null && leg.Carried.Count > 0);
            }
            // a walk on a grid: its footfall (a statistic only: nothing here reads it)
            if (leg.Path != null && TravelModel is GridTravel walk) walk.Walked(leg.Path, simClock.GetSimulationTime() - leg.StartTime);
            if (!RecordMoves) return;
            moves.Add(new MoveRecord
            {
                From = leg.From, To = leg.To, Loaded = leg.Carried != null && leg.Carried.Count > 0,
                Start = leg.StartTime, End = simClock.GetSimulationTime(), Distance = distance,
            });
        }

        private void Finish(TaskSequence task)
        {
            double now = simClock.GetSimulationTime();
            task.EndTime = now;
            CurrentTask = null;
            if (task == homeTrip)
            {
                homeTrip = null;   // back home: free now (the walk was busy time, not a task)
                SetState(ElementState.IDLE);
                AfterWorkCompleted();
                if (NeedsCharge() && !IsDown && !IsInputBlocked) { StartCharge(OwnWorkKind.Charge); return; }   // the walk used it
                BecomeAvailable();
                StartIdleWork();   // an opportunity charge (nothing without a battery)
                return;
            }
            if (task == ownTask)
            {
                // its own work done (charged, parked): free now; after a charge it may drive to parking
                var work = ownWork;
                ownTask = null;
                ownWork = null;
                SetState(ElementState.IDLE);
                AfterWorkCompleted();
                if (work.Kind == OwnWorkKind.Turnaround) { AfterTask(); return; }   // turned round: on as after any task
                aheadTo = null;
                bool charge = work.Kind == OwnWorkKind.Charge || work.Kind == OwnWorkKind.OpportunityCharge;
                if (charge) { chargedTo = battery.Fraction; Energy?.Leave(this, true); }
                if (work.Kind == OwnWorkKind.Park && !double.IsNaN(chargedTo)) usedToPark = chargedTo - battery.Fraction;
                BecomeAvailable();
                if (work.Kind == OwnWorkKind.Ahead) { if (KeptFor == null && CurrentTask == null) OnItsOwn(); return; }   // there: it waits, unless it is kept no longer
                if (work.Kind != OwnWorkKind.Park) StartIdleWork();   // after a charge or a drive aside on its rail
                return;
            }
            ways = null;
            chargedTo = double.NaN; usedToPark = 0;
            RecordUsage(task.Requester?.Name, now - Math.Max(task.StartTime, StatsFrom));   // clipped at the warm-up
            if (!task.Withdrawn) TasksDone++;   // a job that gave up its wait did not complete its task
            SetState(ElementState.IDLE);
            // its turnaround holds it before the Completed handlers run (they release it, and its team would hand it a new
            // task); an AfterCurrent stop waits for the turnaround as for a task
            var turn = Turnaround != null && !task.Withdrawn ? TurnaroundTask() : null;
            if (turn != null) CurrentTask = turn;
            AfterWorkCompleted();   // an AfterCurrent stop waiting for this task shows now
            task.RaiseCompleted();
            TaskFinished?.Invoke(this, task);
            if (turn != null)
            {
                if (CurrentTask == turn && turn.CurrentStep < 0) Begin(turn);
                return;
            }
            if (CurrentTask != null) return;   // a Completed handler already gave it a new task
            AfterTask();
        }

        // After a task (and its turnaround): a charge under its team's threshold, the walk home or to parking, else free.
        private void AfterTask()
        {
            if (NeedsCharge() && !IsDown && !IsInputBlocked)
            {
                StartCharge(OwnWorkKind.Charge);   // under its team's threshold: it charges before its next task
                return;
            }
            homeOwed = IsDown || IsInputBlocked;
            if (IsAvailable && GoHome()) return;
            BecomeAvailable();
            StartIdleWork();
        }

        private bool homeOwed;   // it was stopped when it would have gone home

        // To the nearest free parking place (its team's), else home; false: it stays where it is. It is free only once there.
        private bool GoHome()
        {
            if (!ReturnHome || Mode != ResourceMode.Spatial || ParkWhenIdle) return false;
            string back = Parking == null ? HomeNode : Parking.Claim(this) ?? Parking.Fallback(this);
            if (back == null || Location == back) return false;
            homeTrip = new TaskSequence(TaskType.Other, null, Parking?.NodeOf(this) != null ? "Park" : "Return home").Travel(back);
            Execute(homeTrip);
            return true;
        }

        // Its turnaround as its own work: the crew asked (the member waits for it, not busy), the time (SETUP), the crew
        // released. Never taken by a request or by priority; its stop pauses it.
        private TaskSequence TurnaroundTask()
        {
            var t = Turnaround;
            ownWork = new OwnWork(OwnWorkKind.Turnaround, false);
            ownTask = new TaskSequence(TaskType.Other, null, "Turnaround") { Interruption = ownWork, Preemptable = false }
                .Callback(() => t.AskCrew(this))
                .HoldUntil(t.CrewThere, ElementState.WAITING_FOR_RESOURCE)
                .Setup(t.Draw)
                .Callback(t.ReleaseCrew);
            return ownTask;
        }

        // ── energy and parking: its own work between tasks ──────────────────

        private bool NeedsCharge() => battery != null && Energy != null && battery.Fraction < Energy.ChargeBelow;

        // A free member with nothing given: an opportunity charge when its charge is low and a charger is free, else a
        // drive to the nearest free parking place — both give way to any request.
        private void StartIdleWork()
        {
            if (CurrentTask != null || !IsAvailable) return;
            if (TryOpportunityCharge()) return;
            if (!ParkWhenIdle || Parking == null || Mode != ResourceMode.Spatial) return;
            string node = Parking.NodeOf(this) ?? Parking.Claim(this);
            if (node == null || node == Location) return;   // none free, or there already
            ownWork = new OwnWork(OwnWorkKind.Park, true);
            ownTask = new TaskSequence(TaskType.Other, null, "Park") { Interruption = ownWork, Preemptable = false }.Travel(node);
            Execute(ownTask);
        }

        // Charged, and given no work since (NaN: not so): what its drive to parking used does not count for another opportunity
        // charge. Members taking turns at a charger would drive between it and their places for ever.
        private double chargedTo = double.NaN, usedToPark;

        /// <summary>A free member, under its team's opportunity threshold, starts an opportunity charge when a charger is
        /// free (false otherwise). What it used to park after its last charge does not count.</summary>
        internal bool TryOpportunityCharge()
        {
            if (battery == null || Energy == null || CurrentTask != null || !IsAvailable) return false;
            // something to charge (a charge of no time would end at once and start again)
            if (!(battery.Fraction + usedToPark < Energy.OpportunityBelow) || !(battery.TimeToCharge(Energy.ChargeTo) > 0)) return false;
            if (!Energy.TryClaim(this)) return false;   // no free charger it can reach: it does not queue for one
            StartCharge(OwnWorkKind.OpportunityCharge, true);
            return true;
        }

        // To the nearest free charger (or wait where it is for one), then charge to the team's ChargeTo as timed work in
        // CHARGING. An opportunity charge gives way to any request once its charge reaches ReleaseAbove.
        private void StartCharge(OwnWorkKind kind, bool claimed = false)
        {
            bool opportunity = kind == OwnWorkKind.OpportunityCharge;
            Parking?.Release(this);   // a parked member leaves its place for the charger
            var work = new OwnWork(kind, opportunity && battery.Fraction >= Energy.ReleaseAbove);
            var task = new TaskSequence(TaskType.Other, null, opportunity ? "Opportunity charge" : "Charge") { Interruption = work, Preemptable = false };
            claimed = claimed || Energy.ClaimOrWait(this);
            if (!claimed) task.HoldUntil(() => Energy.Chargers == null || Energy.Chargers.NodeOf(this) != null, ElementState.IDLE);
            task.Expand(t => { string at = Energy.Chargers?.NodeOf(this); if (at != null) t.Travel(at); });
            if (opportunity)
            {
                ChargeTo(task, work, () => Energy.ReleaseAbove);
                task.Callback(() => { if (work.Yielding) return; work.Yielding = true; BecomeAvailable(); });
            }
            ChargeTo(task, work, () => Energy.ChargeTo);
            ownWork = work;
            ownTask = task;
            Execute(task);
            if (work.Yielding) BecomeAvailable();
        }

        // Charging until it has it: a stop meanwhile, when it goes on using some, leaves it short of what the first time gave.
        private void ChargeTo(TaskSequence t, OwnWork work, Func<double> fraction)
            => t.Work(() => ChargeTime(work, fraction()), ResourceStates.CHARGING)
                .Expand(x => { if (battery.TimeToCharge(fraction()) > 1e-9 * (1 + simClock.GetSimulationTime())) ChargeTo(x, work, fraction); });

        // The time to charge to `fraction`; the first charging step with time counts the charge.
        private double ChargeTime(OwnWork work, double fraction)
        {
            double t = battery.TimeToCharge(fraction);
            if (t > 0 && !work.Counted) { work.Counted = true; battery.Charges++; }
            return t;
        }

        /// <summary>A charger was given to it while it waited (its team's line): it drives there and charges.</summary>
        internal void ChargerGranted()
        {
            var step = CurrentStep;
            if (ownTask != null && CurrentTask == ownTask && step != null && step.Kind == StepKind.Hold) Continue();
        }

        // A request takes it while its own work gives way: the work ends where it is — a move goes on to the next node of
        // its route (or stops where it starts, if it has not left), a charge stops at the charge reached.
        private void YieldOwnWork(bool byStop = false)
        {
            var task = CurrentTask;
            if (task == null || task != ownTask) return;
            LeaveRailWait();
            double now = simClock.GetSimulationTime();
            var step = task.CurrentStep >= 0 && !task.IsDone ? task.Steps[task.CurrentStep] : null;
            var leg = CurrentLeg;
            if (draining) { }   // it has not begun: the move cut short before it goes on to its node
            else if (step != null && step.Kind == StepKind.Travel && leg != null && pending != null && now > leg.StartTime) DrainToNextNode(now);
            else if (step != null && step.Kind == StepKind.Travel && leg != null && pending == null && leg.IsOpenEnded && !TakenBack(now)) DrainOpenEnded();
            else
            {
                pending?.Cancel();
                pending = null;
                StepStartTime = StepEndTime = stepPausedAt = double.NaN;
                CurrentLeg = null;
                SetState(ElementState.IDLE);
            }
            task.WasInterrupted = true;
            task.EndTime = now;
            // still on it while its charger goes to another member: nothing starts its own work again meanwhile
            task.Interruption.Interrupted(task, this, PreemptMode.None, byStop);
            CurrentTask = null;
        }

        // Its own work ended before its end (a request took it): it leaves its charger and its place in the line.
        internal void OwnWorkEnded(OwnWork work, bool byStop)
        {
            if (work != ownWork) return;
            ownTask = null;
            ownWork = null;
            aheadTo = null;
            if (work.Kind == OwnWorkKind.Charge || work.Kind == OwnWorkKind.OpportunityCharge) Energy?.Leave(this, byStop);   // else a request is being served: the line only
        }

        /// <summary>A dispatcher serves a request with it while its own work gives way: the work ends now, before the
        /// requester plans the task from where it is (a move ends at the next node of its route, its location now).</summary>
        internal void YieldForTask()
        {
            if (CurrentTask != null && CurrentTask == ownTask && CurrentTask.YieldsNow) YieldOwnWork();
        }

        public override void Start()
        {
            pending?.Cancel();
            pending = null;
            CurrentLeg = null;
            StepStartTime = StepEndTime = stepPausedAt = double.NaN;
            moves.Clear();
            carried.Clear();
            carriedSnapshot = null;
            homeTrip = null;
            ownTask = null;
            ownWork = null;
            chargedTo = double.NaN; usedToPark = 0;
            aheadTo = null;
            KeptFor = null;
            ways = null;
            Turnaround?.Reset();
            Energy?.Forget(this);
            draining = false;
            railWaiting = false;
            drainedDistance = double.NaN;
            endedHold = null;
            ForgetHoldEnd();
            homeOwed = false;
            waitingForMe = null;
            groupHolds = 0;
            InterruptedRemaining = InterruptedDuration = double.NaN;
            Preemptions = Interruptions = 0;
            DistanceLoaded = DistanceEmpty = 0;
            EmptyTrips = 0;
            Reroutes = Retargets = 0;
            base.Start();
            Parking?.TakeStartingPlace(this);   // after base.Start: it stands at its home now
            Energy?.Add(this);
            battery?.Reset(CurrentState);
        }

        public override void ResetStatistics()
        {
            base.ResetStatistics();
            battery?.ResetStatistics();
            Preemptions = Interruptions = 0;
            DistanceLoaded = DistanceEmpty = 0;
            EmptyTrips = 0;
            Reroutes = 0;
            Retargets = 0;
        }

        /// <summary>It travels under traffic control with re-routing around closed crossings (its counter is a result).</summary>
        public bool ReroutesAtCrossings => TravelModel is TrafficNetworkTravel t && t.Reroute;

        /// <summary>Its team's carriers follow a riding element (a crane's platform) they carry to or fetch from: they go to
        /// its place when they set off for it, and under traffic control a carrier on its way re-plans to the new place when
        /// the member it rides on moves (<see cref="Retargets"/>). Off by default: it goes to the place it had when the
        /// move was given, and on from there.</summary>
        public bool FollowRiders { get; set; }

        /// <summary>Times a move of its was sent on its way to another place (the riding element it carried to or from moved),
        /// since start or warm-up.</summary>
        public int Retargets { get; internal set; }

        /// <summary>Its move on the way is now bound for <paramref name="node"/> (a riding element moved): a travel model that
        /// drives its moves (traffic) re-plans at its next node; others go on and drive on from where they arrive.</summary>
        internal void Retarget(string node)
        {
            var leg = CurrentLeg;
            if (leg == null || node == null || !leg.IsOpenEnded) return;
            (TravelModel as TrafficNetworkTravel)?.Retarget(this, leg, node);
        }

        // ── preemption ──────────────────────────────────────────────────

        /// <summary>What a station's job does when an Immediate stop of this member interrupts it (a team option):
        /// hand over to any member (default) or wait for this one. Only jobs whose request has a preemption mode.</summary>
        public ResourceStopPolicy OnStop { get; set; } = ResourceStopPolicy.HandOver;

        /// <summary>Tasks taken from it by requests of higher priority (since start or warm-up).</summary>
        public int Preemptions { get; private set; }

        /// <summary>Tasks interrupted, by a request of higher priority or by its own Immediate stop (since start or
        /// warm-up).</summary>
        public int Interruptions { get; private set; }

        /// <summary>Raised when its task is interrupted (before the owner of the task puts the work back).</summary>
        public event Action<TaskExecutor, TaskSequence> TaskInterrupted;

        private bool draining;               // finishing an interrupted move to the next node of its route
        private TaskSequence waitingForMe;   // a job paused by its stop, waiting for it (ResourceStopPolicy.WaitForSame)

        /// <summary>Its current task can be taken now by a request of <paramref name="priority"/> with
        /// <paramref name="mode"/>: a task of strictly lower priority, preemptable, at a step that can stop (holding at a
        /// station, a timed step, an empty move that is not open-ended) and whose owner agrees; a task without an owner
        /// only for <see cref="PreemptMode.Abort"/>, and only without an item. Never while it is stopped or draining.</summary>
        internal bool CanBePreemptedFor(double priority, PreemptMode mode)
        {
            var task = CurrentTask;
            if (mode == PreemptMode.None || task == null || task == homeTrip || draining || waitingForMe != null || IsDown || IsInputBlocked
                || groupHolds > 0) return false;
            if (!task.Preemptable || !(task.Priority < priority) || task.CurrentStep < 0 || task.IsDone) return false;
            var step = task.Steps[task.CurrentStep];
            switch (step.Kind)
            {
                case StepKind.Hold: break;
                case StepKind.Travel:
                    // loaded: it delivers; empty: a timed move, or an open-ended one (it drains to its next node)
                    if (carried.Count > 0 || CurrentLeg == null || (pending == null && !CurrentLeg.IsOpenEnded)) return false;
                    break;
                case StepKind.Process: case StepKind.Setup: case StepKind.Delay:
                    if (pending == null) return false;
                    break;
                default: return false;   // loading / unloading
            }
            if (task.Interruption != null) return task.Interruption.CanInterrupt(task, step, mode);
            return mode == PreemptMode.Abort && task.Type != TaskType.Transport && carried.Count == 0 && !HasItem(task);
        }

        private static bool HasItem(TaskSequence task)
        {
            var steps = task.Steps;
            for (int i = 0; i < steps.Count; i++) if (steps[i].Item != null) return true;
            return false;
        }

        /// <summary>Takes its current task away (a request of higher priority): the task stops where it is (an empty
        /// move goes on to the next node of its route first, the network has no positions mid-track; the next task
        /// starts there), and its owner puts the work back (a station's job asks for a resource again) or, without an
        /// owner, the task is aborted. The executor is then free for the request that took it (not listed as free).</summary>
        internal void Preempt(PreemptMode mode)
        {
            Preemptions++;
            Interrupt(mode, false);
        }

        private void InterruptByStop()
        {
            var task = CurrentTask;
            if (task == null || task.Interruption == null || draining || waitingForMe != null || task.CurrentStep < 0 || task.IsDone) return;
            var step = task.Steps[task.CurrentStep];
            if (!task.Interruption.InterruptsOnStop(task, step)) return;
            Interruptions++;
            if (OnStop == ResourceStopPolicy.WaitForSame)
            {
                waitingForMe = task;
                task.Interruption.Paused(task, this, true);
                return;
            }
            Interrupt(PreemptMode.None, true);   // hand over: the job's own mode decides how it goes on
        }

        private void Interrupt(PreemptMode mode, bool byStop)
        {
            var task = CurrentTask;
            double now = simClock.GetSimulationTime();
            if (!byStop) Interruptions++;
            LeaveRailWait();
            var step = task.Steps[task.CurrentStep];
            // what was left of a timed step, and its whole time (a resource's own time at a station goes on with another)
            InterruptedRemaining = pending != null ? pending.GetRemaining(now) : double.NaN;
            InterruptedDuration = pending != null && !double.IsNaN(StepStartTime) ? StepEndTime - StepStartTime : double.NaN;
            if (step.Kind == StepKind.Travel && CurrentLeg != null && pending != null && now > CurrentLeg.StartTime) DrainToNextNode(now);
            else if (step.Kind == StepKind.Travel && CurrentLeg != null && pending == null && CurrentLeg.IsOpenEnded && !TakenBack(now)) DrainOpenEnded();
            else
            {
                pending?.Cancel();
                pending = null;
                StepStartTime = StepEndTime = stepPausedAt = double.NaN;
                CurrentLeg = null;
                SetState(ElementState.IDLE);
            }
            ForgetHoldEnd();
            CurrentTask = null;
            ways = null;
            task.WasInterrupted = true;
            task.EndTime = now;
            RecordUsage(task.Requester?.Name, now - Math.Max(task.StartTime, StatsFrom));
            AfterWorkCompleted();
            TaskInterrupted?.Invoke(this, task);
            if (task.Interruption != null) task.Interruption.Interrupted(task, this, mode, byStop);
            else task.RaiseAborted();
        }

        /// <summary>When its last task was interrupted: the time left of the timed step it was on, and that step's whole
        /// time (NaN when it was not on a timed step).</summary>
        internal double InterruptedRemaining { get; private set; } = double.NaN;
        internal double InterruptedDuration { get; private set; } = double.NaN;

        /// <summary>The timed step it is on starts again with its whole time (a resource's own time at a station whose use
        /// is <see cref="PreemptMode.Restart"/>, back from a stop the station waited through for it).</summary>
        internal void RestartStep()
        {
            if (pending == null || draining || !(pending.Work is StepEnd end) || double.IsNaN(StepStartTime)) return;
            double duration = StepEndTime - StepStartTime;
            pending.Cancel();
            pending = null;
            Wait(duration, end.Step, end.To);
        }

        // An open-ended move (traffic, physics) interrupted: under traffic it ends at the next node of its route (the end
        // of the segment it is on, or at once where it waits for one); a move driven from outside (physics) ends where it
        // was going. Arrive() then ends it (Drained).
        // An open-ended move of this very instant is not made: it has not left.
        private bool TakenBack(double now)
            => !(now > CurrentLeg.StartTime) && TravelModel is IDrivenTravel driven && driven.TakeBack(this, CurrentLeg);

        private void DrainOpenEnded()
        {
            draining = true;
            StepEndTime = double.NaN;
            bool there = TravelModel is IDrivenTravel driven && driven.EndAtNextNode(this, CurrentLeg);
            drainedDistance = DistanceAlong(CurrentLeg);   // the move counts up to the node it ends at, not its planned end
            if (CurrentLeg.To != null) Location = CurrentLeg.To;   // where its next task starts (planned from there)
            if (there) pending = ScheduleWork(new LegEnd(this, CurrentLeg.To), 0);   // waiting at a node: it is there now
        }

        // An empty move interrupted: it goes on to the next node of its route (the whole move when the route has no node
        // in between: a straight line, a matrix, an abstract travel time), and stays there for its next task.
        private void DrainToNextNode(double now)
        {
            var leg = CurrentLeg;
            pending.Cancel();
            pending = null;
            if (NextNode(leg, now, out string node, out double at, out int last, out double distance))
            {
                var route = new List<string>(last + 1);
                for (int k = 0; k <= last; k++) route.Add(leg.Route[k]);
                CurrentLeg = new TravelLeg
                {
                    From = leg.From, To = node, Route = route, Distance = distance, NodeTimes = Until(leg.NodeTimes, last),
                    StartTime = leg.StartTime, EndTime = at, Carried = leg.Carried,
                };
                TravelStarted?.Invoke(this, CurrentLeg);
            }
            if (node != null) Location = node;   // where its next task starts (planned from there)
            StepEndTime = at;
            draining = true;
            pending = ScheduleWork(new LegEnd(this, node), Math.Max(0, at - now));
        }

        private static double[] Until(IReadOnlyList<double> times, int last)
        {
            if (times == null) return null;
            var kept = new double[last + 1];
            for (int i = 0; i <= last; i++) kept[i] = times[i];
            return kept;
        }

        // The next node on the way of a timed move, and when it gets there: false = the end of the move (no node in between).
        private bool NextNode(TravelLeg leg, double now, out string node, out double at, out int index, out double distance)
        {
            double duration = leg.EndTime - leg.StartTime;
            double done = duration > 0 ? Math.Max(0, Math.Min(1, (now - leg.StartTime) / duration)) * leg.Distance : 0;
            node = leg.To;
            at = leg.EndTime;
            index = -1;
            distance = leg.Distance;
            var r = leg.Route;
            if (r == null || r.Count <= 2 || !(leg.Distance > 0) || TravelModel == null) return false;
            double cum = 0;
            var times = leg.NodeTimes;   // (at an even pace unless a limit holds it back on some track)
            for (int i = 1; i < r.Count - 1; i++)
            {
                cum += StepLength(r[i - 1], r[i]);
                if (times != null ? leg.StartTime + times[i] < now - 1e-12 : cum < done - 1e-12) continue;
                node = r[i];
                at = times != null ? leg.StartTime + times[i] : leg.StartTime + duration * cum / leg.Distance;
                index = i;
                distance = cum;
                return true;
            }
            return false;
        }

        // The interrupted move reached its node: the task given meanwhile starts here, or the executor is free.
        private void Drained(string node)
        {
            pending = null;
            draining = false;
            StepStartTime = StepEndTime = double.NaN;
            Log(CurrentLeg);
            CurrentLeg = null;
            if (node != null) Location = node;
            Rail?.Arrived(this);
            if (CurrentTask != null)
            {
                Next();
                MoveCutShort?.Invoke(this);
                return;
            }
            SetState(ElementState.IDLE);
            AfterWorkCompleted();
            BecomeAvailable();
        }

        /// <summary>The move it was taken from ended at its node, and the work it was taken for begins (its dispatcher looks
        /// whether more urgent work came meanwhile).</summary>
        internal event Action<TaskExecutor> MoveCutShort;

        private sealed class LegEnd : IEvent
        {
            private readonly TaskExecutor executor; private readonly string node;
            public LegEnd(TaskExecutor executor, string node) { this.executor = executor; this.node = node; }
            public void Execute() => executor.Drained(node);
        }

        // The end of a timed step, with its state explicit (no closure): which executor, task and step, and where a travel
        // arrives — what an interruption of the step (pre-emption) will need to read.
        private sealed class StepEnd : IEvent
        {
            public readonly TaskExecutor Executor;
            public readonly TaskSequence Task;
            public readonly TaskStep Step;
            public readonly string To;
            /// <summary>A travel to a point aside on its rail (<see cref="RailZone"/>): the step runs again from there.</summary>
            public bool Detour;
            public StepEnd(TaskExecutor executor, TaskSequence task, TaskStep step, string to)
            { Executor = executor; Task = task; Step = step; To = to; }
            public void Execute() => Executor.StepEnded(this);
        }
    }
}
