using System;
using System.Collections.Generic;
using SimuLean.Stochastics.Streams;

namespace SimuLean.Planning
{
    /// <summary>
    /// Decides the work of a team as a whole: it is given the state of the team and the work that waits, and answers with a
    /// plan (<see cref="FleetPlan"/>). Used by a team in batches (<see cref="SimuLean.Resources.ResourceDispatcher.Planning"/>):
    /// at each tick (or, without a period, at each change) with a free member and waiting work it is asked once, and only the first task of each free member is
    /// given; the rest of a sequence says what the planner keeps for whom, and is asked again at the next tick.
    /// <para>It proposes; the engine disposes: a planner moves no item, schedules no event and touches no member. It sees
    /// expected times, never the ones a sampler is about to give. It may remember things within a run and forgets them at
    /// <see cref="StartRun"/>. Anything random comes from <see cref="PlannerRun.Random"/>.</para>
    /// </summary>
    public interface IFleetPlanner
    {
        /// <summary>A run starts: what was remembered from the run before is forgotten.</summary>
        void StartRun(PlannerRun run);

        /// <summary>The plan for <paramref name="snapshot"/> (never null; <see cref="PlanStatus.NoPlan"/> when it has none).</summary>
        FleetPlan Plan(FleetSnapshot snapshot);
    }

    /// <summary>What a planner may be told beyond the work that waits. It says what it reads (<see cref="IPlannerReads"/>), so
    /// that a planner written before one of these existed goes on seeing what it always did.</summary>
    [Flags]
    public enum PlannerReads
    {
        None = 0,
        /// <summary>Work that is not ready yet (<see cref="FleetSnapshot.Announced"/>).</summary>
        Announced = 1,
        /// <summary>The next planned stop of each member (<see cref="PlanMember.AbsentFrom"/>): a shift, a timetable, a periodic
        /// stop; never a failure.</summary>
        Absences = 2,
        /// <summary>The battery of each member (<see cref="PlanMember.Charge"/>).</summary>
        Charge = 4,
        /// <summary>Loads that are ready and cannot be asked for: where they go is full (<see cref="FleetSnapshot.Blocked"/>).</summary>
        Blocked = 8,
        /// <summary>The network the team drives on and the vehicles on it (<see cref="FleetSnapshot.Traffic"/>).</summary>
        Traffic = 16,
        /// <summary>How much each member carries (<see cref="PlanMember.Capacity"/>) and each load takes
        /// (<see cref="PlanTask.Size"/>): it may answer with rounds (<see cref="FleetPlan.Round"/>).</summary>
        Rounds = 32,
    }

    /// <summary>A planner that reads more than the work that waits.</summary>
    public interface IPlannerReads
    {
        /// <summary>Asked once the run has started (<see cref="IFleetPlanner.StartRun"/>), and the same for the whole run.</summary>
        PlannerReads Reads { get; }
    }

    /// <summary>A planner that holds something for its run (another program) gives it back here: when the run is over, failed or
    /// was given up. It may be asked again after another <see cref="IFleetPlanner.StartRun"/>.</summary>
    public interface IRunEnd
    {
        void EndRun();
    }

    /// <summary>What a planner is told when a run starts.</summary>
    public sealed class PlannerRun
    {
        /// <summary>The team it plans for.</summary>
        public string Team { get; internal set; }
        /// <summary>A seed of its own, derived from the model's: the same model seed gives the same one.</summary>
        public int Seed { get; internal set; }
        /// <summary>The seconds of one unit of the model's time (every time of a snapshot is in the model's units).</summary>
        public double SecondsPerUnit { get; internal set; } = 1;
        /// <summary>The run, shared by the planners of its teams.</summary>
        internal SimContext Context { get; set; }
        /// <summary>Its own random stream (a planner in this process; one outside uses <see cref="Seed"/>).</summary>
        public IRandomEngine Random { get; internal set; }
    }

    /// <summary>What a planner found.</summary>
    public enum PlanStatus
    {
        /// <summary>A plan, not proven the best by its own measure.</summary>
        Feasible,
        /// <summary>The best plan by its own measure.</summary>
        Optimal,
        /// <summary>None: the team's own batch assigns the work this time.</summary>
        NoPlan,
    }

    /// <summary>One stop of a round: where a load is picked up, or where it is dropped.</summary>
    public readonly struct PlanStop
    {
        private PlanStop(string task, bool isPickup) { Task = task ?? throw new ArgumentNullException(nameof(task)); IsPickup = isPickup; }
        public string Task { get; }
        public bool IsPickup { get; }
        public static PlanStop Pickup(string task) => new PlanStop(task, true);
        public static PlanStop Drop(string task) => new PlanStop(task, false);
    }

    /// <summary>One trip of a member with several loads: its stops, in order.</summary>
    public sealed class PlanRound
    {
        private readonly List<PlanStop> stops;
        private readonly List<string> tasks = new List<string>();

        public PlanRound(IEnumerable<PlanStop> stops)
        {
            this.stops = new List<PlanStop>(stops ?? throw new ArgumentNullException(nameof(stops)));
            if (this.stops.Count == 0) throw new ArgumentException("a round has no stops", nameof(stops));
            foreach (var s in this.stops) if (!tasks.Contains(s.Task)) tasks.Add(s.Task);
        }

        public IReadOnlyList<PlanStop> Stops => stops;
        /// <summary>Its tasks, as they are first named.</summary>
        public IReadOnlyList<string> Tasks => tasks;

        /// <summary>The round with the tasks that <paramref name="stay"/> only: itself when all do, null when none does.</summary>
        internal PlanRound With(Func<string, bool> stay)
        {
            var left = stops.FindAll(s => stay(s.Task));
            return left.Count == stops.Count ? this : left.Count == 0 ? null : new PlanRound(left);
        }
    }

    /// <summary>A plan: for each member the tasks it should do, in order. Members not named get nothing for now. A free member
    /// whose first task is not ready yet (<see cref="FleetSnapshot.Announced"/>) goes where it starts and waits there; when the
    /// wait ends (<see cref="WaitUntil"/>) it takes the next ready task of its sequence.</summary>
    public sealed class FleetPlan
    {
        private readonly List<string> members = new List<string>();
        private readonly Dictionary<string, List<string>> tasks = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <summary>The answer of a planner that has none.</summary>
        public static FleetPlan None => new FleetPlan { Status = PlanStatus.NoPlan };

        public PlanStatus Status { get; set; } = PlanStatus.Feasible;
        /// <summary>When it wants to be asked again if nothing happens before (NaN: only when something does): a time after the
        /// snapshot's, for work it left out because it is too early for it.</summary>
        public double AskAgainAt { get; set; } = double.NaN;
        /// <summary>The value of the plan by the planner's own measure, and the bound it proved (information; NaN = not given).</summary>
        public double Objective { get; set; } = double.NaN;
        public double Bound { get; set; } = double.NaN;

        /// <summary>The members named, in the order they were.</summary>
        public IReadOnlyList<string> Members => members;

        /// <summary>The tasks of <paramref name="member"/> in order (empty: none); those of a round (<see cref="RoundOf"/>) as it
        /// first names them.</summary>
        public IReadOnlyList<string> TasksOf(string member)
            => member != null && tasks.TryGetValue(member, out var t) ? t : (IReadOnlyList<string>)Array.Empty<string>();

        /// <summary>Tasks left out on purpose (information: a task named nowhere is left out too).</summary>
        public List<string> LeftOut { get; } = new List<string>();

        private Dictionary<string, double> waits;

        /// <summary>Adds announced work at the end of <paramref name="member"/>'s sequence, saying until when the member may
        /// wait for it if it comes first (<see cref="WaitUntil"/>); returns itself.</summary>
        public FleetPlan Wait(string member, string task, double until)
        {
            Give(member, task);
            (waits ?? (waits = new Dictionary<string, double>(StringComparer.Ordinal)))[task] = until;
            return this;
        }

        private Dictionary<string, PlanRound> rounds;

        /// <summary>Adds a round at the end of <paramref name="member"/>'s sequence: several loads in one trip, by its
        /// <paramref name="stops"/>. For a planner that reads the rounds (<see cref="PlannerReads.Rounds"/>); returns itself.</summary>
        public FleetPlan Round(string member, IEnumerable<PlanStop> stops) => Round(member, new PlanRound(stops));

        internal FleetPlan Round(string member, PlanRound round)
        {
            foreach (string task in round.Tasks)
            {
                Give(member, task);
                (rounds ?? (rounds = new Dictionary<string, PlanRound>(StringComparer.Ordinal)))[task] = round;
            }
            return this;
        }

        /// <summary>The round <paramref name="task"/> goes in (null: it goes alone).</summary>
        public PlanRound RoundOf(string task) => rounds != null && task != null && rounds.TryGetValue(task, out var r) ? r : null;

        /// <summary>The sequence of <paramref name="member"/> as a text: <c>T1 + T4, T9</c>, the loads of a round joined.</summary>
        public string Told(string member)
        {
            var trips = new List<string>();
            foreach (string trip in TripsOf(member)) trips.Add(RoundOf(trip) is PlanRound r ? string.Join(" + ", r.Tasks) : trip);
            return string.Join(", ", trips);
        }

        /// <summary>What <paramref name="member"/> does one after another: the tasks that go alone, and the first of each round.</summary>
        internal IEnumerable<string> TripsOf(string member)
        {
            foreach (string task in TasksOf(member))
                if (RoundOf(task) is var r && (r == null || r.Tasks[0] == task)) yield return task;
        }

        private Dictionary<string, List<string>> emptyWays, loadedWays;

        /// <summary>Says the ways of a task's moves, as nodes from the first to the last: <paramref name="emptyWay"/>, from where its
        /// member is then to its start, and <paramref name="loadedWay"/>, from there to its end (null: the shortest). For a
        /// planner that reads the traffic (<see cref="PlannerReads.Traffic"/>); returns itself.</summary>
        public FleetPlan Through(string task, IEnumerable<string> emptyWay, IEnumerable<string> loadedWay = null)
        {
            if (task == null) throw new ArgumentNullException(nameof(task));
            if (emptyWay != null) (emptyWays ?? (emptyWays = new Dictionary<string, List<string>>(StringComparer.Ordinal)))[task] = new List<string>(emptyWay);
            if (loadedWay != null) (loadedWays ?? (loadedWays = new Dictionary<string, List<string>>(StringComparer.Ordinal)))[task] = new List<string>(loadedWay);
            return this;
        }

        /// <summary>The way to the start of <paramref name="task"/>, and the one from there to its end (null: not said, the
        /// shortest).</summary>
        public IReadOnlyList<string> EmptyWay(string task) => emptyWays != null && task != null && emptyWays.TryGetValue(task, out var w) ? w : null;
        public IReadOnlyList<string> LoadedWay(string task) => loadedWays != null && task != null && loadedWays.TryGetValue(task, out var w) ? w : null;

        private Dictionary<string, List<string>> changes;

        /// <summary>Changes the way of a member that is on the move: <paramref name="way"/>, the nodes from the next one it gets to
        /// (<see cref="PlanVehicle.Next"/>; the one it is at when it waits) to where it goes (the last of <see cref="PlanVehicle.Way"/>).
        /// It takes it at the first of them where it can go on at once, and keeps its own until then. For a planner that
        /// reads the traffic; returns itself.</summary>
        public FleetPlan Reroute(string member, IEnumerable<string> way)
        {
            if (member == null) throw new ArgumentNullException(nameof(member));
            (changes ?? (changes = new Dictionary<string, List<string>>(StringComparer.Ordinal)))[member] = new List<string>(way ?? throw new ArgumentNullException(nameof(way)));
            return this;
        }

        /// <summary>The members on the move whose way it changes, and to which.</summary>
        public IReadOnlyDictionary<string, List<string>> Reroutes => changes ?? NoChanges;
        private static readonly Dictionary<string, List<string>> NoChanges = new Dictionary<string, List<string>>();

        /// <summary>The tasks some way of which is said.</summary>
        internal IEnumerable<string> TasksWithWays
        {
            get
            {
                if (emptyWays != null) foreach (string t in emptyWays.Keys) yield return t;
                if (loadedWays != null) foreach (string t in loadedWays.Keys) if (emptyWays == null || !emptyWays.ContainsKey(t)) yield return t;
            }
        }

        /// <summary>Until when a member may wait for <paramref name="task"/>, not ready yet (NaN = the plan does not say: as long
        /// as the team allows).</summary>
        public double WaitUntil(string task) => waits != null && task != null && waits.TryGetValue(task, out double t) ? t : double.NaN;

        /// <summary>Adds <paramref name="taskIds"/> at the end of <paramref name="member"/>'s sequence; returns itself.</summary>
        public FleetPlan Give(string member, params string[] taskIds)
        {
            if (member == null) throw new ArgumentNullException(nameof(member));
            if (!tasks.TryGetValue(member, out var t)) { tasks[member] = t = new List<string>(); members.Add(member); }
            if (taskIds != null) t.AddRange(taskIds);
            return this;
        }
    }

    /// <summary>What a member is doing, as a planner sees it.</summary>
    public enum PlanMemberState { Free, Busy, Stopped }

    /// <summary>A member of the team in a snapshot.</summary>
    public sealed class PlanMember
    {
        public string Id { get; set; }
        /// <summary>Its class: members of one class take the same times (<see cref="FleetSnapshot.Classes"/>).</summary>
        public string Class { get; set; }
        public PlanMemberState State { get; set; }
        /// <summary>When it is expected to be free (now when it is, or when it gets to the next node if it is driving to park or
        /// ahead of its work; NaN = unknown).</summary>
        public double FreeAt { get; set; } = double.NaN;
        /// <summary>Where it will be then (null = nowhere in particular, or unknown).</summary>
        public string FreePlace { get; set; }
        /// <summary>Where a free member goes by itself while it is given nothing: its parking node (null: it stays where it is, or not
        /// read: <see cref="PlannerReads.Rounds"/>). A planner that leaves work until later counts from there.</summary>
        public string IdlePlace { get; set; }
        /// <summary>The tasks it has in hand (one given outside the plan may never have been listed as waiting).</summary>
        public List<string> InHand { get; set; } = new List<string>();
        /// <summary>Its next planned stop, or the one it is in: from when, and until when (NaN: none known, or not read:
        /// <see cref="PlannerReads.Absences"/>). It takes no work meanwhile; one that finishes its task first may start late.</summary>
        public double AbsentFrom { get; set; } = double.NaN;
        public double AbsentUntil { get; set; } = double.NaN;
        /// <summary>That stop begins when it ends the task it has by then, and lasts as long all the same; if not, the task stands meanwhile.</summary>
        public bool FinishesFirst { get; set; }
        /// <summary>Its battery (0 to 1), the charge under which it goes to charge when it ends a task, and the time a charge from
        /// now would take (NaN: no battery, or not read: <see cref="PlannerReads.Charge"/>).</summary>
        public double Charge { get; set; } = double.NaN;
        public double ChargeBelow { get; set; } = double.NaN;
        public double ChargeTime { get; set; } = double.NaN;
        /// <summary>How much it carries at once, in the unit of the sizes (<see cref="PlanTask.Size"/>); NaN: one load per trip, or
        /// not read (<see cref="PlannerReads.Rounds"/>).</summary>
        public double Capacity { get; set; } = double.NaN;
    }

    /// <summary>A piece of work for one member, that waits or is announced.</summary>
    public sealed class PlanTask
    {
        /// <summary>Its id, kept when the same work asks again (a member lost, a wait given up).</summary>
        public string Id { get; set; }
        /// <summary>The kind of work (<c>Transport</c>, <c>Process</c>, <c>Setup</c>, …).</summary>
        public string Kind { get; set; }
        /// <summary>Where it starts: the pick-up of a transport, the place of other work (null = nowhere in particular).</summary>
        public string Pickup { get; set; }
        /// <summary>Where it leaves the member (null = not known, or nowhere in particular).</summary>
        public string Drop { get; set; }
        /// <summary>The elements it comes from and goes to (their names; null = none).</summary>
        public string From { get; set; }
        public string To { get; set; }
        /// <summary>When it was asked for (NaN: not yet).</summary>
        public double AskedAt { get; set; }
        /// <summary>Announced work: when it is expected to be ready, not before now (NaN: it waits already).</summary>
        public double ReadyAt { get; set; } = double.NaN;
        /// <summary>When it should have ended (NaN: it has no due time). Of announced work, as it would be if it were asked for now.</summary>
        public double Due { get; set; } = double.NaN;
        /// <summary>Where it goes takes it from then on (NaN: at any time): a member that comes before waits there.</summary>
        public double NotBefore { get; set; } = double.NaN;
        /// <summary>How much of its member's capacity its load takes; NaN: it cannot go in a round, or not read
        /// (<see cref="PlannerReads.Rounds"/>).</summary>
        public double Size { get; set; } = double.NaN;
        /// <summary>Higher first.</summary>
        public double Priority { get; set; }
        /// <summary>The ids of the members that may do it.</summary>
        public List<string> Eligible { get; set; } = new List<string>();
        /// <summary>Expected times of its own: to load, to unload, of the loaded move. Null = the member's class gives it; NaN =
        /// unknown.</summary>
        public double? Load { get; set; }
        public double? Unload { get; set; }
        public double? Travel { get; set; }
        /// <summary>The expected time of work that is not a transport (null = it is one; NaN = unknown).</summary>
        public double? Work { get; set; }
    }

    /// <summary>A task over since the last snapshot.</summary>
    public sealed class ClosedTask
    {
        public string Id { get; set; }
        /// <summary><c>done</c>, <c>cancelled</c>, or <c>withdrawn</c> (announced and never asked for).</summary>
        public string How { get; set; }
        /// <summary>It was given outside the plan (left out too long, or no plan at that tick).</summary>
        public bool OutsidePlan { get; set; }
    }

    /// <summary>The times of the members of one class: between places (NaN = unknown, +∞ = no way), to load and to unload.</summary>
    public sealed class PlanClass
    {
        private readonly Func<string, string, double> distance;
        private readonly Func<string, string, bool, double> time;

        public PlanClass(string name, Func<string, string, double> distance, Func<string, string, bool, double> time)
        {
            Name = name;
            this.distance = distance ?? throw new ArgumentNullException(nameof(distance));
            this.time = time ?? throw new ArgumentNullException(nameof(time));
        }

        public string Name { get; }
        public double Load { get; set; }
        public double Unload { get; set; }

        /// <summary>The distance between two places (0 when either is null: nowhere in particular).</summary>
        public double Distance(string from, string to) => from == null || to == null || from == to ? 0 : distance(from, to);
        /// <summary>The expected time of an empty move, without other traffic.</summary>
        public double EmptyTime(string from, string to) => from == null || to == null || from == to ? 0 : time(from, to, false);
        /// <summary>The expected time of a loaded move, without other traffic.</summary>
        public double LoadedTime(string from, string to) => from == null || to == null || from == to ? 0 : time(from, to, true);
    }

    /// <summary>
    /// The state of a team when its planner is asked: its members (the free ones first, in member order), the work that waits
    /// for one member (in request order), and the times between the places in play. Expected values only.
    /// </summary>
    public sealed class FleetSnapshot
    {
        private Dictionary<string, PlanMember> memberById;
        private Dictionary<string, PlanTask> taskById;
        private Dictionary<string, PlanClass> classByName;

        public int Number { get; set; }
        public double Now { get; set; }
        /// <summary>When the plan takes effect: now, or later in a team whose plans take time. The members are told as they will
        /// be then: what they will have started by the plan before counts as in hand.</summary>
        public double AppliesAt { get; set; } = double.NaN;
        /// <summary>The time between two ticks of the team (0 = it is asked at every change).</summary>
        public double Period { get; set; }
        /// <summary>The last plan, whole (null: none yet): where to start from.</summary>
        public FleetPlan Last { get; set; }
        public List<ClosedTask> Closed { get; } = new List<ClosedTask>();
        public List<PlanMember> Members { get; } = new List<PlanMember>();
        public List<PlanTask> Tasks { get; } = new List<PlanTask>();
        /// <summary>Work that is not ready yet, in the order it was announced (empty unless the planner says it reads it:
        /// <see cref="PlannerReads.Announced"/>). It keeps its id when it is asked for and passes to <see cref="Tasks"/>.</summary>
        public List<PlanTask> Announced { get; } = new List<PlanTask>();
        /// <summary>Loads that are ready and wait for room where they go, in the order they got ready (empty unless it reads
        /// <see cref="PlannerReads.Blocked"/>). To know, not to give: nobody knows when they will be asked for.</summary>
        public List<PlanTask> Blocked { get; } = new List<PlanTask>();
        public List<PlanClass> Classes { get; } = new List<PlanClass>();
        /// <summary>The network and its traffic as they are now, also in a team whose plans take time (null: not read,
        /// <see cref="PlannerReads.Traffic"/>, or the team does not drive under traffic control).</summary>
        public PlanTraffic Traffic { get; set; }

        public PlanMember Member(string id)
        {
            if (memberById == null || memberById.Count != Members.Count)
            {
                memberById = new Dictionary<string, PlanMember>(StringComparer.Ordinal);
                foreach (var m in Members) memberById[m.Id] = m;
            }
            return id != null && memberById.TryGetValue(id, out var found) ? found : null;
        }

        /// <summary>The task <paramref name="id"/>, waiting or announced (null: none).</summary>
        public PlanTask Task(string id)
        {
            if (taskById == null || taskById.Count != Tasks.Count + Announced.Count)
            {
                taskById = new Dictionary<string, PlanTask>(StringComparer.Ordinal);
                foreach (var t in Tasks) taskById[t.Id] = t;
                foreach (var t in Announced) taskById[t.Id] = t;
            }
            return id != null && taskById.TryGetValue(id, out var found) ? found : null;
        }

        public PlanClass ClassOf(PlanMember member)
        {
            if (classByName == null || classByName.Count != Classes.Count)
            {
                classByName = new Dictionary<string, PlanClass>(StringComparer.Ordinal);
                foreach (var c in Classes) classByName[c.Name] = c;
            }
            return classByName[member.Class];
        }

        /// <summary>The expected time <paramref name="member"/> takes for <paramref name="task"/> once it is at its start: load,
        /// loaded move and unload, or the work (NaN = unknown). Without the wait for <see cref="PlanTask.NotBefore"/>.</summary>
        public double DurationOf(PlanMember member, PlanTask task)
        {
            if (task.Work.HasValue) return task.Work.Value;
            var c = ClassOf(member);
            return (task.Load ?? c.Load) + (task.Travel ?? c.LoadedTime(task.Pickup, task.Drop)) + (task.Unload ?? c.Unload);
        }
    }

    /// <summary>A planner failed or its plan cannot be carried out: it stops the run, naming the time, the team and the
    /// planner. A silent way out would hide a wrong policy.</summary>
    public sealed class PlannerException : InvalidOperationException
    {
        public double Time { get; }
        public string Team { get; }
        public string Planner { get; }
        /// <summary>The snapshot it was given, as JSON, to run the planner on it again (null: not taken).</summary>
        public string Snapshot { get; }

        public PlannerException(string message, double time, string team, string planner, string snapshot, Exception inner = null)
            : base($"t = {time.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}, team '{team}', planner '{planner}': {message}", inner)
        { Time = time; Team = team; Planner = planner; Snapshot = snapshot; }

        /// <summary>This machine does not have the planner, or cannot start it: no run begins.</summary>
        public PlannerException(string message, string planner) : base(message) { Time = double.NaN; Planner = planner; }
    }
}
