using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>What a task waits for in another one: which end of the other lets which end of this one be.</summary>
    public enum TaskRelationType
    {
        /// <summary>It starts once the other has ended (the default).</summary>
        FinishToStart,
        /// <summary>It starts once the other has started.</summary>
        StartToStart,
        /// <summary>It ends once the other has ended.</summary>
        FinishToFinish,
        /// <summary>It ends once the other has started.</summary>
        StartToFinish,
    }

    /// <summary>A relation of a task with one it follows, and the time between them.</summary>
    public sealed class TaskRelation
    {
        /// <summary>The id of the task it follows.</summary>
        public string Task;
        public TaskRelationType Type;
        /// <summary>The time after that end (model time, it runs through the station's stops: concrete cures at night). Below
        /// zero, an overlap: so long before the other's work is over — known once that work has started, so never before.</summary>
        public double Lag;
    }

    /// <summary>What happened to a task of the current job (NaN = not yet).</summary>
    public sealed class AssemblyTaskRecord
    {
        public string Id { get; internal set; }
        /// <summary>Where it is done (<see cref="AssemblyTaskSpec.At"/>).</summary>
        public string At { get; internal set; }
        /// <summary>When its relations and its date let it start, and the relation that came last (null = none: the job's
        /// arrival or its date).</summary>
        public double Ready { get; internal set; } = double.NaN;
        public TaskRelation ReadyBy { get; internal set; }
        public string ReadyAfter => ReadyBy?.Task;
        /// <summary>When its materials were there too; when it got one of the station's workers; when its work started, with
        /// its resources; when the work was over; and when it ended, once its relations and date let it.</summary>
        public double Supplied { get; internal set; } = double.NaN;
        public double Called { get; internal set; } = double.NaN;
        public double Started { get; internal set; } = double.NaN;
        public double Worked { get; internal set; } = double.NaN;
        public double Ended { get; internal set; } = double.NaN;
        /// <summary>The relation that let it end when its work was over before (null = none: it ended with its work, or at its date).</summary>
        public TaskRelation EndedBy { get; internal set; }
        /// <summary>Who worked on it, in the order asked for (after a preemption, those who took it up).</summary>
        public IReadOnlyList<SimuLean.Resources.TaskExecutor> Crew { get; internal set; } = Array.Empty<SimuLean.Resources.TaskExecutor>();

        /// <summary>What shared equipment brings it load by load, a record for each kind (<see cref="AssemblyTaskSpec.Loads"/>).</summary>
        public IReadOnlyList<AssemblyLoadRecord> Loads { get; internal set; } = Array.Empty<AssemblyLoadRecord>();
        /// <summary>The time its work has stood for a load that was not there, up to <paramref name="now"/> (with what else kept it
        /// from going on meanwhile: a stop, its crew taken away).</summary>
        public double WaitedForLoadsAt(double now)
        {
            double t = WaitsForLoad ? now - LoadWaitFrom : 0;
            foreach (var (from, to) in LoadWaits) t += to - from;
            return t;
        }
        /// <summary>Its work stands now for a load that is not there.</summary>
        public bool WaitsForLoad => !double.IsNaN(LoadWaitFrom);

        internal double LoadWaitFrom = double.NaN;
        internal readonly List<(double From, double To)> LoadWaits = new List<(double, double)>();   // its work, without a load
        internal double DoneBefore;                                        // the share of its work done before the run
        internal WorkHandle Work;
        internal AssemblyTaskRecord WorkerOf;                              // the task that let the worker it got go (null = one was free)
        internal readonly List<(double From, double To)> Pauses = new List<(double, double)>();   // its work, without its team (preemption)

        /// <summary>The share of its work done at <paramref name="now"/>, 0 to 1 (for views).</summary>
        public double ProgressAt(double now)
        {
            if (!double.IsNaN(Worked)) return 1;
            if (Work == null || double.IsNaN(Started)) return DoneBefore;
            if (Work.Duration > 0) return Math.Min(1, Math.Max(0, 1 - (1 - DoneBefore) * Work.GetRemaining(now) / Work.Duration));
            double brought = 1;   // no work but its loads: it goes on with them
            foreach (var l in Loads) brought = Math.Min(brought, (double)l.Brought / l.Count);
            return brought;
        }
    }

    /// <summary>The loads of one kind of a task: how many are there, and the last one asked for that has begun.</summary>
    public sealed class AssemblyLoadRecord
    {
        /// <summary>The team that brings them.</summary>
        public string Team { get; internal set; }
        /// <summary>How many the task needs, and how many are there (those of the share done before the run too).</summary>
        public int Count { get; internal set; }
        public int Brought { get; internal set; }
        /// <summary>When the current load, or the last one, began: its equipment was at the place (NaN = none yet).</summary>
        public double Began { get; internal set; } = double.NaN;
        /// <summary>When it was there, or is due if nothing stops its equipment (NaN = not known: none yet, or its equipment is
        /// stopped or was taken away).</summary>
        public double Ends
        {
            get
            {
                if (Job == null || !double.IsNaN(ended)) return ended;
                double last = double.NegativeInfinity;
                for (int i = 0; i < Job.Tasks.Count; i++)
                {
                    var by = Job.Tasks[i]?.Executor;
                    if (Job.Tasks[i].IsDone) continue;   // one of several, whose time is over
                    if (by == null || by.CurrentTask != Job.Tasks[i] || by.IsWorkPaused || double.IsNaN(by.StepEndTime)) return double.NaN;
                    last = Math.Max(last, by.StepEndTime);
                }
                return last;
            }
        }
        /// <summary>Who brings it, or brought the last one.</summary>
        public IReadOnlyList<SimuLean.Resources.TaskExecutor> By => Job?.Executors ?? Array.Empty<SimuLean.Resources.TaskExecutor>();

        internal SimuLean.Resources.ResourceJob Job;
        private double ended = double.NaN;

        internal void Begin(SimuLean.Resources.ResourceJob job, double now)
        {
            if (Job == job) return;   // a load that takes no time is over before all are told to be there
            Job = job;
            Began = now;
            ended = double.NaN;
        }

        internal void End(double now) { ended = now; Brought++; }
    }

    /// <summary>
    /// Loads of a task (<see cref="AssemblyTaskSpec.Loads"/>): equipment that several tasks share (a crane, a hoist) brings them
    /// one by one and is free between two.
    /// </summary>
    public sealed class AssemblyLoadSpec
    {
        /// <summary>How many loads (≥ 1), spread evenly over the work: it cannot go past the share k / Count before load k, from 0.</summary>
        public int Count = 1;
        /// <summary>The time of each, drawn for each one. Needed: it is also the <see cref="SimuLean.Resources.StationResources.HoldFor"/>
        /// of <see cref="Resources"/>, which the station sets.</summary>
        public IRandomSampler Time;
        /// <summary>Who brings one: the team, how many of it, where to and with what priority. Needed when the run starts.</summary>
        public SimuLean.Resources.StationResources Resources;
    }

    /// <summary>
    /// One assembly operation of an <see cref="AssemblyStation"/> job:
    /// identifier, precedence constraints, material needs and duration.
    /// </summary>
    public class AssemblyTaskSpec
    {
        /// <summary>Unique task id within the station.</summary>
        public string Id;

        /// <summary>Ids of tasks that must complete before this one may start.</summary>
        public List<string> Predecessors = new List<string>();

        /// <summary>Its other relations: with a time between, an overlap, or on the other's start or its own end.</summary>
        public List<TaskRelation> Relations = new List<TaskRelation>();

        /// <summary>The model time before which it does not start / does not end (0 = no such date).</summary>
        public double NotBefore, EndNotBefore;

        /// <summary>Where its resources work: a location of the model (null = at the station).</summary>
        public string At;

        /// <summary>Material needs: SKU (item type string) → quantity.</summary>
        public Dictionary<string, int> Materials = new Dictionary<string, int>();

        /// <summary>Duration sampler for this task.</summary>
        public IRandomSampler Duration;

        /// <summary>Multiplies each duration (null = 1).</summary>
        public IRandomSampler TimeFactor;

        /// <summary>Tie-break weight: among equally-ready tasks, higher runs first.</summary>
        public int Priority = 0;

        /// <summary>Its turn among the tasks of equal priority (1 = the first, 0 = none; <see cref="AssemblyStation.SetTurns"/>).</summary>
        public int Turn { get; internal set; }

        /// <summary>The task's own resources: its requirements — of any team, all at once or in order —
        /// with the station's priority, preemption and release (<see cref="AssemblyStation.Resources"/>); null = the
        /// station's use.</summary>
        public SimuLean.Resources.StationResources Resources;

        /// <summary>What shared equipment brings it load by load while its own resources work (null = nothing).</summary>
        public List<AssemblyLoadSpec> Loads;

        /// <summary>The share of its work done before the run, 0 to 1: <see cref="Duration"/> is the time of the rest, and the
        /// loads of that share are there.</summary>
        public double DoneBefore;
    }

    /// <summary>
    /// Assembly workstation executing a precedence network (a small CPM graph)
    /// of tasks per job. A job item arrives on the main input; materials arrive
    /// in a shared <see cref="SkuStockPort"/> and are matched by SKU. Up to
    /// <c>workerCount</c> tasks run concurrently. A task becomes READY at the
    /// first instant its relations and date let it start AND its materials are in
    /// stock; dispatch order is first-ready-first, tie-broken by descending
    /// <see cref="AssemblyTaskSpec.Priority"/> then declaration order.
    /// Consumed materials are attached to the job as sub-items; when every task
    /// has completed the job is sent onward.
    /// <para><b>Relations</b> (<see cref="TaskRelation"/>): a task whose work is over before its relations let it end stays
    /// open, but its worker and its resources go: kept, they could be what the other task waits for.</para>
    /// <para><b>Loads</b> (<see cref="AssemblyTaskSpec.Loads"/>): each is asked for one ahead of the work, and the work stands
    /// (<see cref="WorkHandle.Hold"/>), with its resources, at the share whose load is not there.</para>
    /// <para><b>Setup</b> (optional, <see cref="Setup"/>): the station changes over <b>per job</b> (an order),
    /// before its first task — on every job (EachItem) or when the job's label differs from the previous job's
    /// (LabelChange) —, by the machine alone or a crew of its own (its process resources are asked per task, so they cannot
    /// stay from the setup: <see cref="StationSetup.KeepForProcess"/> is not offered). A setup of one task is a task of the
    /// network already.</para>
    /// </summary>
    public class AssemblyStation : Element, SimuLean.Resources.IResourceUser, SimuLean.Resources.IInterruptibleStation,
                                   ISetupStation, ISetupHost
    {
        // ── task run = one scheduled Eventcs per executing task ─────────────
        private class TaskRun : IEvent
        {
            private readonly AssemblyStation station;
            internal readonly AssemblyTaskSpec Spec;
            internal double ReadyTime;
            internal long   ReadySeq;
            internal int    DeclIndex;
            internal SimuLean.Resources.ResourceJob ResJob;
            internal bool Paused;   // lost its resource (preemption): its work waits, paused
            internal readonly AssemblyTaskRecord Record;
            internal EventHandle Wake;   // the instant a relation or a date lets it go on
            internal readonly LoadRun[] Loads;   // null = none
            internal EventHandle LoadWake;       // the instant its work comes to a share with a load
            internal bool Has(double time) => !double.IsNaN(time);
            internal bool IsHeld => Has(Record.Worked) && !Has(Record.Ended);   // its work is over, its end is not allowed yet

            internal TaskRun(AssemblyStation station, AssemblyTaskSpec spec, int declIndex)
            {
                this.station = station;
                Spec         = spec;
                DeclIndex    = declIndex;
                Record       = new AssemblyTaskRecord { Id = spec.Id, At = spec.At, DoneBefore = spec.DoneBefore };
                if (spec.Loads == null || spec.Loads.Count == 0) return;
                Loads = new LoadRun[spec.Loads.Count];
                for (int i = 0; i < Loads.Length; i++) Loads[i] = new LoadRun(spec.Loads[i], spec.DoneBefore);
                Record.Loads = Array.ConvertAll(Loads, l => l.Record);
            }

            void IEvent.Execute() => station.WorkOver(this);
        }

        // The loads of one kind of a task.
        private sealed class LoadRun
        {
            internal readonly AssemblyLoadSpec Spec;
            internal readonly AssemblyLoadRecord Record;
            internal readonly int First;   // the first that this run brings
            internal bool Asked;           // the next one is asked for, or on its way
            internal int Brought => Record.Brought;
            internal bool AllBrought => Record.Brought >= Spec.Count;
            /// <summary>The share of the work that needs load <paramref name="k"/>.</summary>
            internal double ShareOf(int k) => (double)k / Spec.Count;

            internal LoadRun(AssemblyLoadSpec spec, double doneBefore)
            {
                Spec = spec;
                First = Math.Min(spec.Count, (int)Math.Ceiling(doneBefore * spec.Count - 1e-9));
                Record = new AssemblyLoadRecord { Team = spec.Resources?.Dispatcher.Name, Count = spec.Count, Brought = First };
            }
        }

        private sealed class LoadLook : IEvent
        {
            private readonly AssemblyStation station;
            private readonly TaskRun task;
            internal LoadLook(AssemblyStation station, TaskRun task) { this.station = station; this.task = task; }
            void IEvent.Execute() { task.LoadWake = null; station.LookAtLoads(task); }
        }

        private sealed class WakeUp : IEvent
        {
            private readonly AssemblyStation station;
            private readonly TaskRun task;
            internal WakeUp(AssemblyStation station, TaskRun task) { this.station = station; this.task = task; }
            void IEvent.Execute() => station.WokenUp(task);
        }

        private sealed class Dispatch : IEvent
        {
            private readonly AssemblyStation station;
            internal Dispatch(AssemblyStation station) { this.station = station; }
            void IEvent.Execute()
            {
                station.dispatchDue = false;
                if (!station.InSetup) station.PromoteAndDispatch();
            }
        }
        private bool dispatchDue;

        // The network, once for all jobs: what each task follows and which tasks follow it, by declaration order.
        private struct Follows { public int Task; public TaskRelationType Type; public double Lag; }
        private readonly Follows[][] follows;
        private readonly int[][] followers;
        private readonly bool hasLoads;   // of any task

        private readonly string name;
        private readonly List<AssemblyTaskSpec> specs;
        private readonly int workerCount;
        private readonly SkuStockPort stockPort;

        // per-job state
        private Item job;
        private bool jobBlocked;   // finished job waiting for the output (independent of stop masking)
        private int completed;
        private TaskRun[] runs = new TaskRun[0];                            // the tasks of the current (or last) job
        private readonly List<TaskRun> waiting       = new List<TaskRun>(); // may start, materials missing
        private readonly List<TaskRun> ready         = new List<TaskRun>(); // dispatchable
        private int running;              // tasks started or waiting for their operator
        private long readySeqCounter;
        private readonly List<TaskRun> working = new List<TaskRun>();   // tasks whose work runs (or is paused, preemption)

        /// <summary>Resources each task needs (one request per task); null = none. With
        /// <see cref="SimuLean.Resources.ProcessRelease.ItemLeaves"/> the last task's resources are kept until the job leaves.</summary>
        public SimuLean.Resources.StationResources Resources { get; set; }
        private SimuLean.Resources.ResourceJob lastTaskJob;   // the last task's resources (ItemLeaves), released in FinishJob
        private SimuLean.Resources.StationResources lastTaskUse;

        // A task's resources: its own, else the station's.
        private SimuLean.Resources.StationResources UseOf(TaskRun task) => task.Spec.Resources ?? Resources;

        /// <summary>Its changeover before each job's first task (null = none); the previous job is the station's.</summary>
        public StationSetup Setup { get; set; }
        // the job's setup slot: what the setup tracks (the last job's value, the running setup)
        private ServerProcess setupSlot;

        /// <summary>The station is free and set up for <paramref name="job"/> (the last job had its value).</summary>
        public bool IsSetUpFor(Item job) => Setup != null && this.job == null && Setup.Matches(setupSlot, job);

        /// <summary>The job's setup is running (or waits for its crew): no task starts.</summary>
        public bool InSetup => setupSlot != null && setupSlot.InSetup;

        void ISetupHost.SetupState(ServerProcess slot, ElementState state) => SetState(state);

        void ISetupHost.SetupEnded(ServerProcess slot, bool keptResources)
        {
            TasksFrom = simClock.GetSimulationTime();
            SetState(ElementState.RECEIVING);
            PromoteAndDispatch();
        }

        /// <param name="specs">Task definitions; validated (unknown predecessors / cycles throw).</param>
        /// <param name="workerCount">Max concurrently running tasks (≥1).</param>
        /// <param name="stockCapacity">Material buffer size; negative = unbounded.</param>
        public AssemblyStation(
            string name,
            SimClock simClock,
            List<AssemblyTaskSpec> specs,
            int workerCount = 1,
            int stockCapacity = -1,
            InputStrategy stockStrategy = null,
            IVElement vElement = null)
            : base(name, simClock, vElement)
        {
            this.name        = name;
            this.specs       = specs ?? new List<AssemblyTaskSpec>();
            this.workerCount = Math.Max(1, workerCount);

            follows   = Network(this.specs);
            followers = Followers(follows);
            hasLoads  = this.specs.Exists(s => s.Loads != null && s.Loads.Count > 0);

            stockPort = new SkuStockPort(name + ".Materials", simClock, stockCapacity,
                                         OnMaterialArrived, stockStrategy, vElement);
        }

        /// <summary>Multiplies the time of all the tasks of a job that somebody works on, and that of their loads, by one value drawn when
        /// the job comes (null = 1): the delays that a whole work has in common, which independent times would cancel out. Where
        /// some tasks have resources, those that have none keep their time (concrete cures as fast in a work that goes badly).</summary>
        public IRandomSampler WorksTimeFactor;

        /// <summary>That value for the current job.</summary>
        public double WorksFactor { get; private set; } = 1;

        private double FactorOf(TaskRun task)
            => WorksTimeFactor == null || (UseOf(task) == null && specs.Exists(s => (s.Resources ?? Resources) != null)) ? 1 : WorksFactor;

        /// <summary>Material input port — wire upstream SKU flows into this element.</summary>
        public SkuStockPort GetStockPort() => stockPort;

        /// <summary>What each task follows; throws when a predecessor id is unknown or the precedence graph has a cycle.</summary>
        private static Follows[][] Network(List<AssemblyTaskSpec> specs)
        {
            var ids = new Dictionary<string, int>();
            for (int i = 0; i < specs.Count; i++)
            {
                if (ids.ContainsKey(specs[i].Id))
                    throw new ArgumentException($"AssemblyStation: duplicate task id '{specs[i].Id}'.");
                ids[specs[i].Id] = i;
            }

            var network = new Follows[specs.Count][];
            for (int i = 0; i < specs.Count; i++)
            {
                var s = specs[i];
                var own = new List<Follows>();
                void Add(string p, TaskRelationType type, double lag)
                {
                    if (p == null || !ids.TryGetValue(p, out int k))
                        throw new ArgumentException($"AssemblyStation: task '{s.Id}' references unknown predecessor '{p}'.");
                    if (k == i) throw new ArgumentException($"AssemblyStation: task '{s.Id}' follows itself: the precedence graph contains a cycle.");
                    if (double.IsNaN(lag) || double.IsInfinity(lag)) throw new ArgumentException($"AssemblyStation: task '{s.Id}': the lag after '{p}' is not a time.");
                    if (lag < 0 && (type == TaskRelationType.StartToStart || type == TaskRelationType.StartToFinish))
                        throw new ArgumentException($"AssemblyStation: task '{s.Id}': a time before the start of '{p}' cannot be known (lag {lag}); " +
                                                    "turn the relation round, or give the task a date.");
                    own.Add(new Follows { Task = k, Type = type, Lag = lag });
                }
                bool IsDate(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
                if (!IsDate(s.NotBefore) || !IsDate(s.EndNotBefore))
                    throw new ArgumentException($"AssemblyStation: task '{s.Id}': the time before which it does not {(IsDate(s.NotBefore) ? "end" : "start")} is not a time.");
                if (!(s.DoneBefore >= 0 && s.DoneBefore <= 1)) throw new ArgumentException($"AssemblyStation: task '{s.Id}': the share of its work done before the run is {s.DoneBefore.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, not from 0 to 1.");
                foreach (var l in s.Loads ?? new List<AssemblyLoadSpec>())
                {
                    if (l.Count < 1) throw new ArgumentException($"AssemblyStation: task '{s.Id}': {l.Count} loads: at least 1.");
                    if (l.Time == null) throw new ArgumentException($"AssemblyStation: task '{s.Id}': loads without a time (Time).");
                }
                foreach (string p in s.Predecessors) Add(p, TaskRelationType.FinishToStart, 0);
                foreach (var r in s.Relations) Add(r.Task, r.Type, r.Lag);
                network[i] = own.ToArray();
            }
            CheckCycles(specs, network);
            return network;
        }

        // Kahn's check over the starts (2k) and the ends (2k + 1): two tasks may be tied at both, one after the other.
        private static void CheckCycles(List<AssemblyTaskSpec> specs, Follows[][] network)
        {
            var next = new List<int>[2 * specs.Count];
            var before = new int[next.Length];
            for (int n = 0; n < next.Length; n++) next[n] = new List<int>();
            void Edge(int from, int to) { next[from].Add(to); before[to]++; }
            for (int i = 0; i < specs.Count; i++)
            {
                Edge(2 * i, 2 * i + 1);
                foreach (var f in network[i])
                {
                    bool ofEnd = f.Type == TaskRelationType.FinishToStart || f.Type == TaskRelationType.FinishToFinish;
                    Edge(2 * f.Task + (ofEnd && f.Lag >= 0 ? 1 : 0), 2 * i + (OnStart(f.Type) ? 0 : 1));
                }
            }
            var queue = new Queue<int>();
            for (int n = 0; n < next.Length; n++) if (before[n] == 0) queue.Enqueue(n);
            int visited = 0;
            while (queue.Count > 0)
            {
                visited++;
                foreach (int to in next[queue.Dequeue()]) if (--before[to] == 0) queue.Enqueue(to);
            }
            if (visited == next.Length) return;
            var caught = new List<string>();
            for (int i = 0; i < specs.Count && caught.Count < 10; i++) if (before[2 * i] > 0 || before[2 * i + 1] > 0) caught.Add(specs[i].Id);
            throw new ArgumentException("AssemblyStation: precedence graph contains a cycle (in it or after it: " + string.Join(", ", caught) + ").");
        }

        private static bool OnStart(TaskRelationType type) => type == TaskRelationType.FinishToStart || type == TaskRelationType.StartToStart;

        private static int[][] Followers(Follows[][] network)
        {
            var lists = new List<int>[network.Length];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<int>();
            for (int i = 0; i < network.Length; i++)
                foreach (var f in network[i])
                    if (lists[f.Task].Count == 0 || lists[f.Task][lists[f.Task].Count - 1] != i) lists[f.Task].Add(i);
            return Array.ConvertAll(lists, l => l.ToArray());
        }

        public override void Start()
        {
            base.Start();
            foreach (var s in specs)
                foreach (var l in s.Loads ?? new List<AssemblyLoadSpec>())
                {
                    // (not when it is built: the teams may come after the station)
                    if (l.Resources == null) throw new InvalidOperationException($"AssemblyStation '{name}': task '{s.Id}': loads without who brings them (Resources).");
                    l.Resources.HoldFor = l.Time;   // else its members would wait for the end of a process that is not theirs
                }
            job = null;
            jobBlocked = false;
            lastTaskJob = null;
            completed = 0;
            foreach (var t in runs) { t.Wake?.Cancel(); t.LoadWake?.Cancel(); }   // a run before this one, on the same clock
            runs = new TaskRun[0];
            dispatchDue = false;
            overlapsTold.Clear();
            waiting.Clear();
            ready.Clear();
            running = 0;
            readySeqCounter = 0;
            working.Clear();
            setupSlot = new ServerProcess(null, null, simClock);
            Setup?.ResetStatistics();
            stockPort.Start();
        }

        public override void ResetStatistics()
        {
            base.ResetStatistics();
            Setup?.ResetStatistics();
        }

        // ── main input (jobs) ────────────────────────────────────────────────

        public override bool CheckAvailability(Item theItem)
            => job == null;

        public override bool Receive(Item theItem)
        {
            if (job != null)
                return false;

            job = theItem;
            WorksFactor = WorksTimeFactor == null ? 1 : Math.Max(0, SimuLean.Expressions.Samplers.Sample(WorksTimeFactor, job, this));
            JobArrived = simClock.GetSimulationTime();
            TasksFrom = double.NaN;
            lastWorked = null;
            completed = 0;
            waiting.Clear();
            ready.Clear();
            running = 0;

            SetState(ElementState.RECEIVING);
            vElement.LoadItem(theItem);

            runs = new TaskRun[specs.Count];
            for (int i = 0; i < specs.Count; i++) runs[i] = new TaskRun(this, specs[i], i);
            foreach (var t in runs) LookAtStart(t);

            stockPort.NotifyUpstream();

            // Degenerate configuration (no tasks): pass the job straight through
            // instead of deadlocking.
            if (specs.Count == 0)
            {
                CompleteJob();
                return true;
            }

            setupSlot.SetItem(theItem);
            if (Setup != null && Setup.Needed(setupSlot, theItem))
            {
                Setup.Begin(this, setupSlot, null, this);   // its own crew or the machine; the tasks wait for its end
                return true;
            }
            TasksFrom = JobArrived;
            PromoteAndDispatch();
            return true;
        }

        // ── readiness / dispatch ─────────────────────────────────────────────

        private void OnMaterialArrived(Item theItem)
        {
            if (job != null && !InSetup)
                PromoteAndDispatch();
        }

        // ── relations and dates ──────────────────────────────────────────────

        private readonly HashSet<(int, int)> overlapsTold = new HashSet<(int, int)>();

        private bool HasCome(double time)
        {
            double now = simClock.GetSimulationTime();
            return time <= now + 1e-9 * Math.Max(1, Math.Abs(now));
        }

        // When the relations and the date of a task let it start (or end): +∞ while it is not known; and whose relation it is.
        private double AllowedAt(TaskRun t, bool start, out Follows? by)
        {
            double at = start ? t.Spec.NotBefore : t.Spec.EndNotBefore;
            by = null;
            foreach (var f in follows[t.DeclIndex])
            {
                if (OnStart(f.Type) != start) continue;
                // at an instant that is also a share of the other's work, its load says first whether its end still holds
                if (f.Lag < 0 && runs[f.Task].Record.Work != null) LookAtLoads(runs[f.Task]);
                double time = InstantOf(runs[f.Task], f);
                TellOverlap(t, runs[f.Task], f);
                if (time < at || (time == at && by != null)) continue;
                at = time;
                by = f;
            }
            return at;
        }

        private TaskRelation Relation(Follows? by)
            => by is Follows f ? new TaskRelation { Task = specs[f.Task].Id, Type = f.Type, Lag = f.Lag } : null;

        private static double InstantOf(TaskRun other, Follows f)
        {
            var r = other.Record;
            if (double.IsNaN(r.Started)) return double.PositiveInfinity;
            if (f.Type == TaskRelationType.StartToStart || f.Type == TaskRelationType.StartToFinish) return r.Started + f.Lag;
            if (f.Lag >= 0) return double.IsNaN(r.Ended) ? double.PositiveInfinity : r.Ended + f.Lag;
            // an overlap: from the end of the other's work, as it stands while that work goes on
            if (double.IsNaN(r.Worked) && (r.Work == null || r.Work.IsPaused)) return double.PositiveInfinity;
            return Math.Max(r.Started, (double.IsNaN(r.Worked) ? r.Work.DueTime : r.Worked) + f.Lag);
        }

        // An overlap longer than the other's work asks for a start before the other's: it starts with it, and that is told once.
        private void TellOverlap(TaskRun t, TaskRun other, Follows f)
        {
            var r = other.Record;
            if (f.Lag >= 0 || double.IsNaN(r.Started) || (double.IsNaN(r.Worked) && (r.Work == null || r.Work.IsPaused))) return;
            double due = double.IsNaN(r.Worked) ? r.Work.DueTime : r.Worked;
            if (due + f.Lag >= r.Started - 1e-9 * Math.Max(1, Math.Abs(due)) || !overlapsTold.Add((t.DeclIndex, other.DeclIndex))) return;
            simClock.Context.Warn($"[SimuLean] '{name}': task '{t.Spec.Id}' overlaps '{other.Spec.Id}' by more than the work of '{other.Spec.Id}' takes: " +
                                  "it goes with it, not before it. If it should go first, it does not follow that task.");
        }

        // A task not begun: its materials count from when it may start.
        private void LookAtStart(TaskRun t)
        {
            if (!double.IsNaN(t.Record.Ready)) return;
            double at = AllowedAt(t, true, out var by);
            if (!HasCome(at)) { WakeAt(t, at); return; }
            t.Wake?.Cancel();
            t.Wake = null;
            t.Record.Ready = simClock.GetSimulationTime();
            t.Record.ReadyBy = Relation(by);
            waiting.Add(t);
        }

        private void WakeAt(TaskRun t, double at)
        {
            t.Wake?.Cancel();
            t.Wake = double.IsInfinity(at) ? null
                   : simClock.ScheduleEvent(new WakeUp(this, t), Math.Max(0, at - simClock.GetSimulationTime()));   // a date, not the station's work: no stop holds it
        }

        private void WokenUp(TaskRun t)
        {
            t.Wake = null;
            if (t.IsHeld)
            {
                double at = AllowedAt(t, false, out var by);
                if (!HasCome(at)) { WakeAt(t, at); return; }
                t.Record.EndedBy = Relation(by);
                End(t);
                return;
            }
            LookAtStart(t);
            // once every task of this instant has been looked at, so that their priority decides and not the order of the events
            if (dispatchDue) return;
            dispatchDue = true;
            simClock.ScheduleEvent(new Dispatch(this), 0);
        }

        // The tasks that may go on because the work of another one started or goes on again. An event of this instant and not
        // here: a resource team may be giving out its members now, and these tasks would ask it for more.
        private void WakeFollowers(TaskRun other, bool overlapsOnly)
        {
            foreach (int i in followers[other.DeclIndex])
            {
                var t = runs[i];
                if (!double.IsNaN(t.Record.Ready) && !t.IsHeld) continue;
                foreach (var f in follows[i])
                {
                    if (f.Task != other.DeclIndex || (overlapsOnly && f.Lag >= 0) || OnStart(f.Type) == t.IsHeld) continue;
                    double at = AllowedAt(t, !t.IsHeld, out _);
                    if (!double.IsInfinity(at)) WakeAt(t, at);
                    break;
                }
            }
        }

        /// <summary>The work goes on after a stop: the ends it was expected to have moved, and the overlaps with them.</summary>
        protected override void OnResumed(StopToken token)
        {
            if (!ResumedWork(token)) return;
            foreach (var t in runs)
                if (!double.IsNaN(t.Record.Started) && double.IsNaN(t.Record.Worked)) { LookAtLoads(t); WakeFollowers(t, overlapsOnly: true); }
        }

        // ── loads ────────────────────────────────────────────────────────────

        // What the loads of a task ask of it now: the next one of each kind is asked for once the work has used the one before
        // it, the work stands or goes on, and it is looked at again when it comes to the next share. It may be called at any
        // time, so every pause of the work (a stop, its crew) only has to call it when it is over.
        private void LookAtLoads(TaskRun t)
        {
            if (t.Loads == null || t.Record.Work?.IsDone == true) return;
            var work = t.Record.Work;   // null = it waits for its crew
            double limit = 1;           // the first share whose loads are not all there: the work does not pass it
            foreach (var l in t.Loads) if (!l.AllBrought) limit = Math.Min(limit, l.ShareOf(l.Brought));
            bool Passed(double share) => work != null && share < limit - 1e-12 && WorkUntil(t, share) == 0;
            foreach (var l in t.Loads)
                if (!l.Asked && !l.AllBrought && (l.Brought == l.First || Passed(l.ShareOf(l.Brought - 1)))) AskForLoad(t, l);
            if (work == null) return;

            t.LoadWake?.Cancel();
            t.LoadWake = null;
            bool stands = false;
            double next = double.PositiveInfinity;
            foreach (var l in t.Loads)
            {
                if (l.AllBrought) continue;
                double until = WorkUntil(t, l.ShareOf(l.Asked ? l.Brought : l.Brought - 1));
                if (until == 0) stands = true;
                else next = Math.Min(next, until);
            }
            double now = simClock.GetSimulationTime();
            bool stood = t.Record.WaitsForLoad;
            if (stands && !stood)
            {
                t.Record.LoadWaitFrom = now;
                work.Hold(simClock);
            }
            else if (!stands && stood)
            {
                t.Record.LoadWaits.Add((t.Record.LoadWaitFrom, now));
                t.Record.LoadWaitFrom = double.NaN;
                work.Release(simClock);
            }
            if (!work.IsPaused && !double.IsInfinity(next)) t.LoadWake = simClock.ScheduleEvent(new LoadLook(this, t), next);
            if (stands == stood) return;
            ShowWork();
            if (stood) WakeFollowers(t, overlapsOnly: true);
        }

        // The work left until a share of the whole task (0 = it is there). The margin is above what the clock rounds, so that
        // the instant of a share is never that of the end of the work, which comes at least a load later.
        private double WorkUntil(TaskRun t, double share)
        {
            double now = simClock.GetSimulationTime(), done = t.Spec.DoneBefore;
            var work = t.Record.Work;
            double left = work.GetRemaining(now) - (done < 1 ? (1 - share) / (1 - done) * work.Duration : 0);
            return left <= 1e-9 * work.Duration + 1e-12 * Math.Abs(now) ? 0 : left;
        }

        private void AskForLoad(TaskRun t, LoadRun l)
        {
            l.Asked = true;   // first: it may be there before the request returns
            double time = Math.Max(0, SimuLean.Expressions.Samplers.Sample(l.Spec.Time, job, this)) * FactorOf(t);
            // served though the station is stopped, if the stop lets its work go on
            bool InHand() => t.Record.Work != null && !t.Record.Work.IsDone && !t.Paused && !IsWorkPaused;
            l.Spec.Resources.AcquireFor(this, job, time, InHand,
                by => l.Record.Begin(by, simClock.GetSimulationTime()),
                by =>
                {
                    l.Record.Begin(by, simClock.GetSimulationTime());
                    l.Record.End(simClock.GetSimulationTime());
                    l.Asked = false;
                    LookAtLoads(t);
                });
        }

        // The work of a task begins, or its crew is back, while a stop that waits for the work in hand is on: its loads waited.
        private void ServeLoads(TaskRun t)
        {
            if (t.Loads == null || !IsDown) return;
            foreach (var l in t.Loads) if (l.Asked) l.Spec.Resources.Retry();
        }

        // The station works while the work of any of its tasks goes on.
        private void ShowWork()
        {
            foreach (var t in working) if (!t.Paused && !t.Record.WaitsForLoad) { SetState(ElementState.PROCESSING); return; }
            SetState(ElementState.WAITING_FOR_RESOURCE);
        }

        /// <summary>
        /// Moves the tasks that may start and whose materials are in stock
        /// into the ready list (stamping first-ready time), then dispatches
        /// while workers are free.
        /// </summary>
        private void PromoteAndDispatch()
        {
            double now = simClock.GetSimulationTime();

            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                TaskRun t = waiting[i];
                if (stockPort.Has(t.Spec.Materials))
                {
                    t.ReadyTime = t.Record.Supplied = now;
                    t.ReadySeq  = readySeqCounter++;
                    ready.Add(t);
                    waiting.RemoveAt(i);
                }
            }

            while (running < workerCount && ready.Count > 0)
            {
                TaskRun next = PopBestReady();

                // Materials may have been consumed by a task dispatched above.
                if (!stockPort.Has(next.Spec.Materials))
                {
                    waiting.Add(next);   // back to waiting; re-promoted on next arrival
                    continue;
                }

                foreach (var kv in next.Spec.Materials)
                    foreach (var item in stockPort.Draw(kv.Key, kv.Value))
                        job.AddItem(item);

                running++;
                next.Record.Called = now;
                next.Record.WorkerOf = lastWorked;
                var use = UseOf(next);
                if (use != null)
                {
                    TaskRun task = next;
                    if (running == 1) SetState(ElementState.WAITING_FOR_RESOURCE);
                    task.ResJob = use.Acquire(this, job, () => StartTask(task));
                }
                else
                    StartTask(next);
                LookAtLoads(next);   // the first ones are asked for with its crew, not after it has come
            }
        }

        private void StartTask(TaskRun task)
        {
            SetState(ElementState.PROCESSING);
            IRandomSampler d = task.Spec.Duration;
            double duration = SimuLean.Expressions.Samplers.Sample(d, job, this);   // expressions: per job
            if (task.Spec.TimeFactor != null) duration *= Math.Max(0, SimuLean.Expressions.Samplers.Sample(task.Spec.TimeFactor, job, this));
            duration *= FactorOf(task);
            var work = ScheduleWork(task, duration);
            task.Record.Work = work;
            task.Record.Started = simClock.GetSimulationTime();
            var use = UseOf(task);
            if (use != null)
            {
                // the task's resources may be taken while it works (preemption): only this task waits then
                task.ResJob = use.ProcessStarted(task.ResJob, work);
                task.Record.Crew = CrewOf(task);
                task.Paused = false;
            }
            if (use != null || hasLoads) working.Add(task);
            LookAtLoads(task);
            ServeLoads(task);
            RaiseProcessStarted(job, duration);
            TaskStarted?.Invoke(this, task.Record);
            WakeFollowers(task, overlapsOnly: false);
        }

        // (a copy: the request lets them go when the work is over)
        private static SimuLean.Resources.TaskExecutor[] CrewOf(TaskRun task)
        {
            var who = task.ResJob?.Executors;
            var crew = new SimuLean.Resources.TaskExecutor[who?.Count ?? 0];
            for (int i = 0; i < crew.Length; i++) crew[i] = who[i];
            return crew;
        }

        /// <summary>A task lost its resource (preemption): that task's work waits, paused, and asks for a member again
        /// (its own request); the other tasks go on. The station waits for resources while no task works.</summary>
        void SimuLean.Resources.IInterruptibleStation.JobPaused(SimuLean.Resources.ResourceJob resJob, bool paused, bool restart)
        {
            if (resJob.Slot != null && resJob.Slot == setupSlot)
            {
                // the setup crew lost a member: the setup waits, paused, then goes on
                if (!paused) { if (restart) setupSlot.SetupStart = simClock.GetSimulationTime(); else setupSlot.SetupStart += resJob.LastPause; }
                SetState(paused ? ElementState.WAITING_FOR_RESOURCE : ElementState.SETUP);
                return;
            }
            TaskRun task = null;
            foreach (var t in working) if (t.ResJob == resJob) { task = t; break; }
            if (task == null) return;
            task.Paused = paused;
            if (!paused)
            {
                task.Record.Crew = CrewOf(task);
                double now = simClock.GetSimulationTime();
                task.Record.Pauses.Add((now - resJob.LastPause, now));
                LookAtLoads(task);
                ServeLoads(task);
                ShowWork();
                WakeFollowers(task, overlapsOnly: true);
                return;
            }
            foreach (var t in working) if (!t.Paused && !t.Record.WaitsForLoad) return;   // another task works on
            SetState(ElementState.WAITING_FOR_RESOURCE);
        }

        /// <summary>The tasks take turns (<see cref="SetTurns"/>).</summary>
        public bool HasTurns { get; private set; }

        /// <summary>Gives the tasks their turns for the station's workers and, through their requests, for its resources
        /// (<see cref="TaskTurns"/>): <paramref name="order"/> names them, the first one first, and <paramref name="rule"/> orders those it
        /// leaves out. The priority goes before the turn. Throws when the order names something else.</summary>
        /// <returns>The tasks whose time a rule by times needed and is not known before the run: counted as 0.</returns>
        public IReadOnlyList<string> SetTurns(TaskRule rule, string order = null)
        {
            var unknown = new List<string>();
            var turns = TaskTurns.Of(specs, rule, order, unknown);
            HasTurns = turns != null;
            for (int i = 0; i < specs.Count; i++) specs[i].Turn = turns?[i] ?? 0;
            return unknown;
        }

        /// <summary>First-ready-first; ties: higher Priority, then declaration order. With turns, the priority and the turn go before.</summary>
        private TaskRun PopBestReady()
        {
            int best = 0;
            for (int i = 1; i < ready.Count; i++)
            {
                TaskRun a = ready[i], b = ready[best];
                bool better = HasTurns
                    ? a.Spec.Priority > b.Spec.Priority || (a.Spec.Priority == b.Spec.Priority && a.Spec.Turn < b.Spec.Turn)
                    : a.ReadyTime < b.ReadyTime ||
                      (a.ReadyTime == b.ReadyTime &&
                        (a.Spec.Priority > b.Spec.Priority ||
                        (a.Spec.Priority == b.Spec.Priority &&
                            (a.DeclIndex < b.DeclIndex ||
                            (a.DeclIndex == b.DeclIndex && a.ReadySeq < b.ReadySeq)))));
                if (better) best = i;
            }
            TaskRun chosen = ready[best];
            ready.RemoveAt(best);
            return chosen;
        }

        private AssemblyTaskRecord lastWorked;   // the task of this job whose work was over last: it let a worker go

        private void WorkOver(TaskRun t)
        {
            running--;
            if (working.Count > 0) working.Remove(t);
            if (hasLoads && working.Count > 0) ShowWork();   // the others may all stand for a load
            t.Record.Worked = simClock.GetSimulationTime();
            lastWorked = t.Record;
            double at = AllowedAt(t, false, out _);
            if (HasCome(at)) { End(t); return; }

            WakeAt(t, at);   // first: what its resources go to may be what lets it end
            LetGo(t, UseOf(t));
        }

        // The resources of a task go, and the tasks that may start ask for theirs. Where they take turns, the teams give nobody out
        // until all have asked: those that waited already would go before one that follows this task and whose turn it is.
        private void LetGo(TaskRun t, SimuLean.Resources.StationResources use)
        {
            var held = new List<SimuLean.Resources.ResourceDispatcher>();
            foreach (var d in TurnTeams) if (d.Suspend()) held.Add(d);
            try
            {
                use?.ProcessEnded(t.ResJob);   // EndOfProcess: released now
                use?.ItemLeft(t.ResJob);       // tasks before the last one never keep their resources
                t.ResJob = null;
                if (!InSetup) PromoteAndDispatch();
                if (held.Count > 1) SimuLean.Resources.ResourceDispatcher.ServeInTurn(held);
            }
            finally { foreach (var d in held) d.ResumeDispatch(); }
        }

        /// <summary>The teams that serve its tasks in their turns, by the priority and the turn and nothing else.</summary>
        internal IReadOnlyCollection<SimuLean.Resources.ResourceDispatcher> TurnTeams = Array.Empty<SimuLean.Resources.ResourceDispatcher>();

        private void End(TaskRun t)
        {
            completed++;
            double now = simClock.GetSimulationTime();
            t.Record.Ended = now;
            TaskEnded?.Invoke(this, t.Record);
            foreach (int i in followers[t.DeclIndex])
            {
                var next = runs[i];
                if (!next.IsHeld) { LookAtStart(next); continue; }
                double at = AllowedAt(next, false, out _);
                if (!double.IsInfinity(at)) WakeAt(next, at);
            }

            bool released = t.ResJob == null;   // it was held: its resources went when its work was over
            var use = released ? null : UseOf(t);
            if (completed == specs.Count && running == 0)
            {
                use?.ProcessEnded(t.ResJob);
                lastTaskJob = t.ResJob;                    // ItemLeaves: kept until the job leaves
                lastTaskUse = use;
                t.ResJob = null;
                CompleteJob();
                return;
            }

            LetGo(t, use);
        }

        // ── job completion ───────────────────────────────────────────────────

        private void CompleteJob()
        {
            RaiseProcessEnded(job);
            vElement.UnloadItem(job);

            if (SendOut(job))
                FinishJob();
            else
            {
                jobBlocked = true;
                SetState(ElementState.BLOCKED);
                RaiseItemBlocked(job);
            }
        }

        private void FinishJob()
        {
            job = null;
            jobBlocked = false;
            lastTaskUse?.ItemLeft(lastTaskJob);
            lastTaskJob = null;
            lastTaskUse = null;
            SetState(ElementState.IDLE);
            vElement.ReportState("Exit");

            NotifyInput();
            stockPort.NotifyUpstream();
        }

        public override bool Unblock()
        {
            // Own flag, not CurrentState: during a stop the visible state is the stop's,
            // even when the finished job is waiting for the output.
            if (job == null || !jobBlocked)
                return false;

            if (SendOut(job))
            {
                FinishJob();
                return true;
            }
            return false;
        }

        // ── Element contract ─────────────────────────────────────────────────

        public override int GetQueueLength()
            => stockPort.GetQueueLength() + (job != null ? 1 : 0);

        public override int GetFreeCapacity() => job == null ? 1 : 0;

        /// <summary>Completed / total task counts for dashboards.</summary>
        public int CompletedTaskCount => completed;
        public int TotalTaskCount     => specs.Count;
        /// <summary>The tasks of each job (their specs, in declaration order).</summary>
        public IReadOnlyList<AssemblyTaskSpec> Tasks => specs;
        public int RunningTaskCount   => running;
        /// <summary>The job in the station (null = none), when it came in, and since when its tasks may start: that instant, or the
        /// end of its setup (NaN = still in setup).</summary>
        public Item CurrentJob        => job;
        public double JobArrived { get; private set; } = double.NaN;
        public double TasksFrom  { get; private set; } = double.NaN;

        /// <summary>What happened so far to each task of the current job, or of the last one until another comes (declaration
        /// order).</summary>
        public IEnumerable<AssemblyTaskRecord> TaskRecords { get { foreach (var t in runs) yield return t.Record; } }

        /// <summary>The work of a task started, with its resources / a task ended. Read-only observers.</summary>
        public event Action<AssemblyStation, AssemblyTaskRecord> TaskStarted, TaskEnded;
    }
}
