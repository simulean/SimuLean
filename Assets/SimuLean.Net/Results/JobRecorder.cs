using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Headless;

namespace SimuLean.Results
{
    /// <summary>One stay of an item in an element (the job Gantt): <c>[Start, End)</c>.</summary>
    public sealed class JobEntry
    {
        /// <summary>The item: its type and its number in arrival order (<c>Part 12</c>), or the name an element of the model has
        /// for it (<see cref="INamesItems"/>; a second item of the same name is <c>Block 7 (2)</c>).</summary>
        public string Item { get; }
        public string Element { get; }
        public double Start { get; }
        public double End { get; }
        /// <summary>The members who did process work for the item there, by name, separated by ';' (sorted; empty = none,
        /// or the element held several items at once, so who worked for which is not told apart).</summary>
        public string Crew { get; }

        public JobEntry(string item, string element, double start, double end, string crew = "")
        {
            Item = item; Element = element; Start = start; End = end; Crew = crew ?? "";
        }
    }

    /// <summary>
    /// Records where every item was and when: it listens to the link layer's <c>ItemEntered</c> /
    /// <c>ItemExited</c> of every element (item flow has one source: the links) and keeps each stay. Read-only; attached
    /// before the model starts when a run records its timeline (<see cref="Attach"/>). A stay in a sink (the item is done)
    /// is not a job step and is left out. It also notes who worked on each stay: a member's process task for the element
    /// while the item is its only one there (<see cref="JobEntry.Crew"/>) — the task events of the members, read-only.
    /// </summary>
    public sealed class JobRecorder
    {
        private readonly HeadlessModelFactory model;
        private readonly Dictionary<(Item, Element), double> open = new Dictionary<(Item, Element), double>(new ByReference());
        private readonly List<JobEntry> closed = new List<JobEntry>();
        // items are numbered in the order they first enter an element (their ids are not unique across sources)
        private readonly Dictionary<Item, string> labels = new Dictionary<Item, string>(new ByReference());
        private readonly List<Item> arrivals = new List<Item>();
        private readonly List<INamesItems> namers = new List<INamesItems>();
        private bool cut;
        // an item that passes through without waiting is reported leaving before entering (the same instant, as the
        // link layer's statistics handle it): that stay lasts 0 and is not recorded
        private readonly HashSet<(Item, Element)> passed = new HashSet<(Item, Element)>(new ByReference());
        private double passedAt = double.NaN;
        // the members who did process work during a stay still open
        private readonly Dictionary<(Item, Element), SortedSet<string>> crews = new Dictionary<(Item, Element), SortedSet<string>>(new ByReference());
        // a task that starts as the item arrives is told before the item's entry: kept for the item that enters at that instant
        private readonly Dictionary<Element, (double time, List<string> members)> early = new Dictionary<Element, (double, List<string>)>();

        private JobRecorder(HeadlessModelFactory model)
        {
            this.model = model;
            foreach (var kv in model.GetAllElements())
            {
                kv.Value.ItemEntered += OnEntered;
                kv.Value.ItemExited += OnExited;
                if (kv.Value is INamesItems names) namers.Add(names);
                if (kv.Value is AssemblyStation station) { networks.Add(station); station.TaskStarted += OnWorkStarted; station.TaskEnded += OnTaskEnded; }
            }
            foreach (var member in model.Executors)
            {
                member.TaskStarted += OnTaskStarted;
                if (networks.Count > 0) { member.TaskFinished += OnFreed; member.TaskInterrupted += OnFreed; }
            }
        }

        // a member's process (or setup) task for an element: its work for the element's one item, if it has only one
        private void OnTaskStarted(SimuLean.Resources.TaskExecutor member, SimuLean.Resources.TaskSequence task)
        {
            if (task?.Requester == null || (task.Type != SimuLean.Resources.TaskType.Process && task.Type != SimuLean.Resources.TaskType.Setup)) return;
            (Item, Element)? only = null;
            foreach (var key in open.Keys)
            {
                if (!ReferenceEquals(key.Item2, task.Requester)) continue;
                if (only != null) return;   // several items at the element: whose work it is is not told
                only = key;
            }
            if (only == null)
            {
                if (!early.TryGetValue(task.Requester, out var e) || e.time != Now) early[task.Requester] = e = (Now, new List<string>());
                e.members.Add(member.Name);
                return;
            }
            Note(only.Value, member.Name);
        }

        // the tasks of the jobs over, kept as each job ends: the station's records are of one job
        private readonly List<AssemblyStation> networks = new List<AssemblyStation>();
        private readonly List<(Item item, List<TaskEntry> tasks)> jobsOver = new List<(Item, List<TaskEntry>)>();
        private readonly Dictionary<(Item, Element), int> visits = new Dictionary<(Item, Element), int>(new ByReference());
        private int taskRows;
        // the last task of a network each member began, and the last thing each did for somebody: until when, and whether it was that task
        private readonly Dictionary<SimuLean.Resources.TaskExecutor, AssemblyTaskRecord> lastTask = new Dictionary<SimuLean.Resources.TaskExecutor, AssemblyTaskRecord>();
        private readonly Dictionary<SimuLean.Resources.TaskExecutor, (double at, AssemblyTaskRecord had)> freed = new Dictionary<SimuLean.Resources.TaskExecutor, (double, AssemblyTaskRecord)>();
        private readonly Dictionary<AssemblyTaskRecord, List<TaskTrace.Holder>> holders = new Dictionary<AssemblyTaskRecord, List<TaskTrace.Holder>>();

        private void OnFreed(SimuLean.Resources.TaskExecutor member, SimuLean.Resources.TaskSequence task)
        {
            if (task?.Requester == null) return;   // on its way home: it is nobody's
            if (!lastTask.TryGetValue(member, out var had) && task.Requester is AssemblyStation station && !IsLoad(station, task))
                foreach (var r in station.TaskRecords)   // one that took a task up after a preemption: it did not begin it
                    if (!double.IsNaN(r.Started) && !(r.Worked < Now) && r.Crew.Contains(member)) { had = r; break; }
            freed[member] = (Now, task.Type == SimuLean.Resources.TaskType.Process ? had : null);
            lastTask.Remove(member);
        }

        // a load is no work of the task that it is for, nor of one whose crew the member is in
        private static bool IsLoad(AssemblyStation station, SimuLean.Resources.TaskSequence task)
        {
            foreach (var t in station.Tasks)
                if (t.Loads != null) foreach (var l in t.Loads) if (l.Resources != null && l.Resources.AskedFor(task)) return true;
            return false;
        }

        private void OnWorkStarted(AssemblyStation station, AssemblyTaskRecord task)
        {
            foreach (var m in task.Crew)
            {
                if (freed.TryGetValue(m, out var f) && f.had != null && f.at > task.Called)
                {
                    if (!holders.TryGetValue(task, out var l)) holders[task] = l = new List<TaskTrace.Holder>();
                    l.Add(new TaskTrace.Holder { Member = m, Had = f.had, Freed = f.at });
                }
                lastTask[m] = task;
            }
        }

        private void OnTaskEnded(AssemblyStation station, AssemblyTaskRecord last)
        {
            if (station.CompletedTaskCount < station.TotalTaskCount) return;
            if (taskRows + station.TotalTaskCount > RunResults.MaxTimelineRows)
            {
                if (taskRows <= RunResults.MaxTimelineRows) SimLog.Warning($"[SimuLean] Table of tasks cut at {taskRows} rows.");
                taskRows = RunResults.MaxTimelineRows + 1;
                foreach (var r in station.TaskRecords) holders.Remove(r);
                return;
            }
            taskRows += station.TotalTaskCount;
            jobsOver.Add((station.CurrentJob, TasksOf(station, ended: true)));
            foreach (var r in station.TaskRecords) holders.Remove(r);
            visits[(station.CurrentJob, station)] = VisitOf(station);
        }

        // the visit under way: those over, and this one
        private int VisitOf(AssemblyStation station) => (visits.TryGetValue((station.CurrentJob, station), out int over) ? over : 0) + 1;

        private List<TaskEntry> TasksOf(AssemblyStation station, bool ended)
        {
            var tasks = TaskTrace.Of(station.Name, new List<AssemblyTaskRecord>(station.TaskRecords), holders, station.JobArrived, station.TasksFrom, ended, Now);
            int visit = VisitOf(station);
            foreach (var t in tasks) t.Visit = visit;
            return tasks;
        }

        private void AddTasks(RunResults results, Func<string, string> named, TimelinePart part)
        {
            void Add(Item item, List<TaskEntry> tasks)
            {
                string name = named(Label(item));
                foreach (var t in tasks) if (!(t.Ended <= part.From) && !(t.Ready >= part.To)) results.Tasks.Add(t.Of(name));   // (a copy: another capture may know the item by another name)
            }
            foreach (var (item, tasks) in jobsOver) Add(item, tasks);
            foreach (var s in networks)
                if (s.CurrentJob != null && s.CompletedTaskCount < s.TotalTaskCount) Add(s.CurrentJob, TasksOf(s, ended: false));
        }

        private void Note((Item, Element) key, string member)
        {
            if (!crews.TryGetValue(key, out var set)) crews[key] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(member);
        }

        private string CrewOf((Item, Element) key) => crews.TryGetValue(key, out var set) ? string.Join(";", set) : "";

        /// <summary>Starts recording the jobs of <paramref name="model"/> (call after building it, before it starts).</summary>
        public static JobRecorder Attach(HeadlessModelFactory model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            return model.Jobs ?? (model.Jobs = new JobRecorder(model));
        }

        private double Now => model.Clock.GetSimulationTime();

        private void OnEntered(Element e, Item item)
        {
            if (item == null || e is Sink) return;
            if (!labels.ContainsKey(item)) { labels[item] = $"{item.Name} {labels.Count + 1}"; arrivals.Add(item); }
            if (passedAt == Now && passed.Remove((item, e))) return;
            open[(item, e)] = Now;
            if (early.TryGetValue(e, out var started))
            {
                early.Remove(e);
                if (started.time == Now) foreach (string m in started.members) Note((item, e), m);
            }
        }

        private void OnExited(Element e, Item item)
        {
            if (item == null) return;
            if (!open.TryGetValue((item, e), out double start))
            {
                if (passedAt != Now) { passed.Clear(); passedAt = Now; }
                passed.Add((item, e));
                return;
            }
            open.Remove((item, e));
            string crew = CrewOf((item, e));
            crews.Remove((item, e));
            if (closed.Count >= RunResults.MaxTimelineRows)
            {
                if (!cut) SimLog.Warning($"[SimuLean] Job timeline cut at {RunResults.MaxTimelineRows} rows.");
                cut = true;
                return;
            }
            if (Now > start) closed.Add(new JobEntry(Label(item), e.Name, start, Now, crew));
        }

        /// <summary>Adds the jobs so far, and the tasks of those of an assembly station, to <paramref name="results"/> (stays still going end now). Read-only.</summary>
        public void AddTo(RunResults results, TimelinePart part = null)
        {
            part = part ?? TimelinePart.All;
            if (!part.Jobs && !part.Tasks) return;
            var own = OwnNames();
            string Named(string label) => own != null && own.TryGetValue(label, out string n) ? n : label;
            if (part.Tasks) AddTasks(results, Named, part);
            if (!part.Jobs) return;
            int first = 0;   // kept as they end: those over before the window come first
            for (int hi = closed.Count; first < hi;) { int mid = (first + hi) / 2; if (closed[mid].End <= part.From) first = mid + 1; else hi = mid; }
            for (int i = first; i < closed.Count; i++)
            {
                var j = closed[i];
                if (j.Start < part.To) results.Jobs.Add(own == null ? j : new JobEntry(Named(j.Item), j.Element, j.Start, j.End, j.Crew));
            }
            double now = Now;
            foreach (var kv in open)
                if (now > kv.Value && now > part.From && kv.Value < part.To) results.Jobs.Add(new JobEntry(Named(Label(kv.Key.Item1)), kv.Key.Item2.Name, kv.Value, now, CrewOf(kv.Key)));
        }

        // numbered name -> the name an element knows the item by; read here, not at its arrival (an assembly gets its labels later).
        // Names stay unique: a row of the Gantt is one item.
        private Dictionary<string, string> OwnNames()
        {
            if (namers.Count == 0) return null;
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var times = new Dictionary<string, int>(StringComparer.Ordinal);
            var taken = new HashSet<string>(labels.Values, StringComparer.Ordinal);   // the numbered names, never given twice
            foreach (var item in arrivals)
            {
                string name = null;
                foreach (var n in namers) if ((name = n.NameOf(item)) != null) break;
                if (name == null) continue;
                names[labels[item]] = name;
                taken.Remove(labels[item]);
            }
            foreach (var item in arrivals)
            {
                if (!names.TryGetValue(labels[item], out string name)) continue;
                times.TryGetValue(name, out int k);
                string unique = name;
                while (!taken.Add(unique = ++k == 1 ? name : $"{name} ({k})")) { }
                times[name] = k;
                names[labels[item]] = unique;
            }
            return names;
        }

        private string Label(Item item) => labels.TryGetValue(item, out string l) ? l : item.Name;

        // items compare by identity here (an item's equality may follow its id, which is not unique)
        private sealed class ByReference : IEqualityComparer<Item>, IEqualityComparer<(Item, Element)>
        {
            public bool Equals(Item a, Item b) => ReferenceEquals(a, b);
            public int GetHashCode(Item i) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(i);
            public bool Equals((Item, Element) a, (Item, Element) b) => ReferenceEquals(a.Item1, b.Item1) && ReferenceEquals(a.Item2, b.Item2);
            public int GetHashCode((Item, Element) k)
                => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Item1) * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Item2);
        }
    }
}
