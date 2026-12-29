using System;
using System.Collections.Generic;
using SimuLean;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>One SKU→qty material need of an assembly task.</summary>
    [Serializable]
    public class MaterialRow
    {
        [Tooltip("Material SKU (item type).")]
        public string sku;
        [Tooltip("Quantity of the material the task consumes.")]
        public int qty = 1;
    }

    /// <summary>A relation of a task with one it follows (inspector).</summary>
    [Serializable]
    public class TaskRelationRow
    {
        [Tooltip("Id of the task it follows.")]
        public string task;
        [Tooltip("Finish To Start: it starts once the other has ended. Start To Start: once it has started. Finish To Finish: it " +
                 "ends once the other has ended. Start To Finish: it ends once the other has started.")]
        public TaskRelationType type;
        [Tooltip("Time after that (it runs while the station is stopped, as concrete cures). Below zero, an overlap: so long before the " +
                 "work of the other is over.")]
        public double lag;
    }

    /// <summary>Loads of a task (inspector): what shared equipment brings one by one.</summary>
    [Serializable]
    public class TaskLoadRow
    {
        [Tooltip("The team that brings them (a crane, a hoist): it is asked for load by load and is free between two.")]
        public UnityResourceTeam team;
        [Tooltip("Members of the team that one load takes.")]
        [Min(1)] public int members = 1;
        [Tooltip("How many loads, spread evenly over the work: with 4, the work waits at the start and at each quarter until the next load is there.")]
        [Min(1)] public int count = 1;
        [Tooltip("The time of each load, once the equipment is at the place; drawn for each one.")]
        public RandomProcessConfig time = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 0 };
        [Tooltip("Priority of these requests: an expression over the item and the station (empty = that of the task's requests).")]
        [SimuLean.Unity.SimuLeanExpression("priority")]
        public string priority = "";
    }

    /// <summary>Inspector definition of one assembly operation.</summary>
    [Serializable]
    public class AssemblyTaskConfig
    {
        [Tooltip("Unique task id (referenced by other tasks' predecessors).")]
        public string id;

        [Tooltip("Comma-separated ids of tasks that must finish before this one starts.")]
        public string predecessors = "";

        [Tooltip("Other relations with the tasks it follows: with a time between, an overlap, or on the other's start or its own end.")]
        public List<TaskRelationRow> relations = new List<TaskRelationRow>();

        [Tooltip("Model time before which it does not start (0 = none).")]
        [Min(0)] public double notBefore;

        [Tooltip("Model time before which it does not end (0 = none).")]
        [Min(0)] public double endNotBefore;

        [Tooltip("Node where its people work (empty = at the station).")]
        public UnityTransportNode at;

        [Tooltip("Material needs (SKU → qty) drawn from the shared stock buffer.")]
        public List<MaterialRow> materials = new List<MaterialRow>();

        [Tooltip("Duration sampler for this task.")]
        public RandomProcessConfig duration = new RandomProcessConfig();

        [Tooltip("Tie-break among equally-ready tasks: higher runs first.")]
        public int priority = 0;

        [Tooltip("Resources of this task (empty = the station's Process requirements): e.g. a crane of another team and a " +
                 "fitter. The station's Process block gives the rest (default team, priority, preemption, release, order).")]
        public List<ResourceRequirementSpec> requirements = new List<ResourceRequirementSpec>();

        [Tooltip("This task's own request settings (off = the station's Process block): its priority, preemption, " +
                 "acquisition order and max wait.")]
        public TaskResourceSettings resourceSettings = new TaskResourceSettings();

        [Tooltip("What shared equipment (a crane, a hoist) brings to the task load by load. Its own resources stay for the whole work; the " +
                 "equipment is free between two loads, and the work waits for the load it needs.")]
        public List<TaskLoadRow> loads = new List<TaskLoadRow>();
    }

    /// <summary>An assembly task's own request settings (per task instead of one per station); off =
    /// the station's Process block. Exported as <c>tasks[i].processBy.*</c>.</summary>
    [Serializable]
    public class TaskResourceSettings
    {
        [Tooltip("Use these settings for this task instead of the station's Process block.")]
        public bool own;
        [Tooltip("Priority of the task's requests: an expression over the item and the station (empty = the station's).")]
        [SimuLean.Unity.SimuLeanExpression("priority")]
        public string priority = "";
        [Tooltip("When no member is free (None / Resume / Restart / Abort), as the station's Process block.")]
        public SimuLean.Resources.PreemptMode preemption = SimuLean.Resources.PreemptMode.None;
        [Tooltip("Requests of higher priority with a preemption mode may take this task's members.")]
        public bool preemptable = true;
        [Tooltip("With several requirements: All At Once or In Order.")]
        public SimuLean.Resources.AcquireOrder acquire = SimuLean.Resources.AcquireOrder.AllAtOnce;
        [Tooltip("The longest the task waits for its resources (a time or an expression; empty or 0 = no limit).")]
        [SimuLean.Unity.SimuLeanExpression("maxWait")]
        public string maxWait = "";
        [Tooltip("When the max wait is over: Keep Waiting or Give Up (a task cannot Reroute).")]
        public SimuLean.TimeoutAction onTimeout = SimuLean.TimeoutAction.KeepWaiting;
    }

    /// <summary>
    /// Unity Component for the <see cref="AssemblyStation"/> element: a
    /// workstation executing a precedence network of tasks per job, with up to
    /// <see cref="workerCount"/> tasks running concurrently and materials
    /// drawn by SKU from a shared stock buffer. Dispatch order is
    /// first-ready-first, tie-broken by priority then declaration order.
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Assembly, "Assembly Station", Description = "Precedence network of tasks consuming materials by SKU", Prefab = "AssemblyStation.prefab", Order = 10)]
    public class UnityAssemblyStation : SElement, IVElement, IProcessResourceUser, ISetupUser, IStagePlaces
    {
        [Tooltip("Setup (changeover) per job, before its first task: when, how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;


        [Header("Execution")]
        [Tooltip("Max tasks running concurrently (1 = strictly sequential).")]
        public int workerCount = 1;

        [Header("Materials")]
        [Tooltip("Upstream elements feeding material items into the stock port. " +
                 "Leave their own nextElements empty — this station wires them.")]
        public List<SElement> materialSources = new List<SElement>();

        [Tooltip("Max items held in the material buffer; -1 = unbounded.")]
        public int stockCapacity = -1;

        [Header("Tasks (precedence network)")]
        [Tooltip("The tasks of each job: id, predecessors, materials, duration, priority.")]
        public List<AssemblyTaskConfig> tasks = new List<AssemblyTaskConfig>();

        [Tooltip("Instead of the list above, a data table with a task per row: task, duration (a number or a distribution), after " +
                 "(A; A:SS:2; A:FS:-3), resources (team:count; ...), loads (team:how many:time of each; ...), at (a node), priority, materials (sku:quantity; ...), not_before, end_not_before.")]
        public UnityDataTable tasksTable;

        [Tooltip("Which task goes first where several wait for the same people or equipment, at equal priority. Declared: the first that asked. " +
                 "LongestPath: the one with the longest way to the end after it. MostWork, MostTasks: by all that follows it. Shortest, Longest: by its own time.")]
        public TaskRule taskRule = TaskRule.Declared;
        [Tooltip("The tasks in the order of their turns, by id: first > second > third, or one per line. Those it leaves out go after, by the rule. " +
                 "The Optimizer can look for the best order (parameter taskOrder).")]
        [TextArea(1, 6)] public string taskOrder = "";

        [Tooltip("Multiply the time of every task by a factor drawn for each one (how far from the plan the works go).")]
        public bool useTaskTimeFactor;
        [Tooltip("The factor: 1 = the task's own time.")]
        public RandomProcessConfig taskTimeFactor = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
        [Tooltip("Multiply the time of all the tasks of a job that somebody works on by one factor, drawn once for each job: the delays that the works have in common. " +
                 "Without it, tasks with random times cancel each other out and the range of the end is too narrow.")]
        public bool useWorksTimeFactor;
        [Tooltip("The factor: 1 = as planned. For building works, LogNormal with mu 0 and sigma 0.45.")]
        public RandomProcessConfig worksTimeFactor = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };

        private AssemblyStation station;

        /// <summary>The station of the current run (null = no run): what a view of its tasks reads.</summary>
        public AssemblyStation Station => station;

        /// <summary>No station process team, but tasks whose requirements or loads name their own teams: those tasks'
        /// uses take the Process block's priority, preemption, preemptable, acquisition order and max wait, so the
        /// inspector shows these settings and the extractor exports them.</summary>
        public bool TasksUseOwnTeams
        {
            get
            {
                if (processBy != null && processBy.IsUsed) return false;
                if (tasksTable != null) return true;   // a table names its teams
                if (tasks == null) return false;
                foreach (var t in tasks)
                {
                    if (t?.requirements != null)
                        foreach (var r in t.requirements) if (r?.team != null) return true;
                    if (t?.loads != null)
                        foreach (var l in t.loads) if (l?.team != null) return true;
                }
                return false;
            }
        }



        protected override void OnBound(Element built)
        {
            station = (AssemblyStation)built;
            ServiceRule.Reset(this);
        }

        // where its jobs pile: on its models' first occupant place (ServiceRule), else above its origin
        private Vector3 PilePoint(int n)
        {
            var place = ServiceRule.FirstOccupant(this);
            return place != null ? place.position + Vector3.up * (0.25f * n) : transform.position + Vector3.up * (0.5f + 0.25f * n);
        }

        // The item views this station positioned (its jobs / containers and stock): destroyed when the run is cleared,
        // as every element's (they stayed in the scene after Restart / Stop).
        private readonly List<GameObject> itemViews = new List<GameObject>();

        public override void ClearViews()
        {
            station = null;
            foreach (var go in itemViews) if (go != null) UnityCompat.DestroyObject(go);
            itemViews.Clear();
        }
        // ── VElement (minimal visuals) ────────────────────────────────────────

        // the visual stage lets an item go: on the pile, as an item that comes in now
        void IStagePlaces.PlaceItems(Item item)
        {
            if (!(item?.vItem is GameObject go) || go == null || VisualStage.Drives(item, this)) return;
            int n = station != null ? station.GetQueueLength() : 0;
            go.transform.position = PilePoint(n);
        }

        void IVElement.ReportState(string msg) { }

        object IVElement.GenerateItem(int type) => null;

        void IVElement.LoadItem(Item theItem)
        {
            var go = theItem.vItem as GameObject;
            if (go == null) return;
            if (itemViews.Count > 256) itemViews.RemoveAll(v => v == null);   // views destroyed downstream (sinks)
            itemViews.Add(go);
            if (VisualStage.Drives(theItem, this)) return;   // a visual reaction draws it (the visual stage): not placed here
            int n = station != null ? station.GetQueueLength() : 0;
            go.transform.position = PilePoint(n);
        }

        void IVElement.UnloadItem(Item theItem)
        {
            // Consumed materials live on as sub-items of the job; hide their visuals.
            if (theItem.GetSubItems() == null) return;
            foreach (var sub in theItem.GetSubItems())
            {
                var go = sub.vItem as GameObject;
                if (go != null)
                    go.SetActive(false);
            }
        }
    }
}
