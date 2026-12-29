using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Resources;

namespace SimuLean.Results
{
    /// <summary>What a task was waiting for: last, just before its work started, or on the path that fixes the end of its job.</summary>
    public enum TaskCause
    {
        /// <summary>Not started yet.</summary>
        None,
        /// <summary>Nothing: it started as the job came in.</summary>
        Start,
        /// <summary>The station's setup for the job.</summary>
        Setup,
        /// <summary>Its earliest date.</summary>
        Date,
        /// <summary>A task it follows, or the time after it.</summary>
        Task,
        /// <summary>Its materials.</summary>
        Materials,
        /// <summary>One of the station's workers (its tasks at a time).</summary>
        Worker,
        /// <summary>Its team: a member busy elsewhere, or on the way.</summary>
        Resources,
        /// <summary>A load that was not there while it was at work (only on the path: what comes before the start is one of the others).</summary>
        Loads,
    }

    /// <summary>A task of a job of a network of tasks (an assembly station's): when each thing happened (NaN = not yet), what it
    /// waited for, and its part in the path that fixes when the job ends.</summary>
    public sealed class TaskEntry
    {
        public string Element = "", Item = "", Task = "";
        /// <summary>The visit of the item to the element, from 1 (more for a job that comes back).</summary>
        public int Visit = 1;
        /// <summary>Where it is done (empty = at the element).</summary>
        public string At = "";
        /// <summary>The members who worked on it, by name, separated by ';'.</summary>
        public string Crew = "";
        /// <summary>The loads that shared equipment brought, by team: <c>crane:12/46;hoist:3/3</c>.</summary>
        public string Loads = "";
        /// <summary>The time that its work stood for a load that was not there, so far (NaN = not started).</summary>
        public double WaitLoads = double.NaN;
        /// <summary>When its relations and date let it start; its materials were there; it had a worker of the station; its work
        /// started, with its team; its work was over; it ended.</summary>
        public double Ready = double.NaN, Supplied = double.NaN, Called = double.NaN, Started = double.NaN, Worked = double.NaN, Ended = double.NaN;
        /// <summary>What came last before its start; the task behind it (the one it follows, or that had its worker or its
        /// member; empty = none, or not one of this job) and, for its team, the members that one had.</summary>
        public TaskCause Cause;
        public string After = "", Held = "";
        /// <summary>Its work is on the path that fixes the end of the job (only once the job has ended).</summary>
        public bool Critical;
        /// <summary>The time of that path in its work, and before its work, before its end or while it stood without its team or a load (curing, a
        /// delivery, a date, a way, a preemption, a crane that is busy): over the tasks of a job they add up to the job's time.</summary>
        public double CriticalWork, CriticalWait;
        /// <summary>What <see cref="CriticalWait"/> was, most of it: the time after a task it follows, its team on the way, a load, a delivery, a date, the setup.</summary>
        public TaskCause CriticalCause;

        public double WaitMaterials => Supplied - Ready;
        public double WaitWorker => Called - Supplied;
        public double WaitResources => Started - Called;

        internal TaskEntry Of(string item)
        {
            var copy = (TaskEntry)MemberwiseClone();
            copy.Item = item;
            return copy;
        }
    }

    /// <summary>The columns of a task in the tables and the files of results: one list, so that none of them loses one.</summary>
    internal static class TaskColumns
    {
        internal static readonly (string Name, Func<TaskEntry, string> Get, Action<TaskEntry, string> Set)[] Texts =
        {
            ("element", t => t.Element, (t, v) => t.Element = v), ("item", t => t.Item, (t, v) => t.Item = v), ("task", t => t.Task, (t, v) => t.Task = v),
            ("at", t => t.At, (t, v) => t.At = v), ("crew", t => t.Crew, (t, v) => t.Crew = v),
            ("cause", t => CauseName(t.Cause), (t, v) => t.Cause = CauseOf(v)), ("after", t => t.After, (t, v) => t.After = v), ("held", t => t.Held, (t, v) => t.Held = v),
            ("critical_cause", t => CauseName(t.CriticalCause), (t, v) => t.CriticalCause = CauseOf(v)), ("loads", t => t.Loads, (t, v) => t.Loads = v),
        };
        internal static readonly (string Name, Func<TaskEntry, double> Get, Action<TaskEntry, double> Set)[] Numbers =
        {
            ("visit", t => t.Visit, (t, v) => t.Visit = (int)v),
            ("ready", t => t.Ready, (t, v) => t.Ready = v), ("supplied", t => t.Supplied, (t, v) => t.Supplied = v), ("called", t => t.Called, (t, v) => t.Called = v),
            ("started", t => t.Started, (t, v) => t.Started = v), ("worked", t => t.Worked, (t, v) => t.Worked = v), ("ended", t => t.Ended, (t, v) => t.Ended = v),
            ("critical", t => t.Critical ? 1 : 0, (t, v) => t.Critical = v > 0),
            ("critical_work", t => t.CriticalWork, (t, v) => t.CriticalWork = v), ("critical_wait", t => t.CriticalWait, (t, v) => t.CriticalWait = v),
            ("wait_loads", t => t.WaitLoads, (t, v) => t.WaitLoads = v),
        };

        private static string CauseName(TaskCause c) => c == TaskCause.None ? "" : c.ToString().ToLowerInvariant();
        private static TaskCause CauseOf(string name) => Enum.TryParse(name, true, out TaskCause c) ? c : TaskCause.None;
    }

    /// <summary>
    /// The tasks of the jobs of an assembly station as entries of the results, from the station's own records
    /// (<see cref="AssemblyTaskRecord"/>), with what each waited for and the path that fixes the end of the job. The path is
    /// walked back from the last end: from a task to what let it start — a task it follows, or the one that had its worker or its
    /// crew —, so it goes through resources as well as relations; the other tasks could have taken a little longer. It stops at a
    /// delivery or a date: nothing before them moves the end. Who had what is told by those who saw it (the station its workers, the
    /// recorder the teams), not worked out from the instants: tasks of no time and members let go in the middle of a work would mislead.
    /// </summary>
    internal static class TaskTrace
    {
        /// <summary>A member of a task's team had been with another task of the station until <see cref="Freed"/>.</summary>
        public struct Holder
        {
            public TaskExecutor Member;
            public AssemblyTaskRecord Had;
            public double Freed;
        }

        private sealed class Node
        {
            public AssemblyTaskRecord Record;
            public TaskEntry Entry;
            public int Member = -1, Worker = -1;   // the task that had a member of its team / its worker until it got them
            public double Freed;                   // when that member was free of it
            private readonly double[] waits = new double[Enum.GetValues(typeof(TaskCause)).Length];   // on the path, by what it was

            public void Waited(TaskCause cause, double time)
            {
                if (!(time > 0)) return;
                Entry.CriticalWait += time;
                waits[(int)cause] += time;
                if (Entry.CriticalCause == TaskCause.None || waits[(int)cause] > waits[(int)Entry.CriticalCause]) Entry.CriticalCause = cause;
            }
        }

        /// <summary>The entries of a job, in the station's order. <paramref name="holders"/>: who had the members of a task's team
        /// before it, by task; <paramref name="ended"/>: every task has ended (else the job is under way at <paramref name="now"/>).</summary>
        public static List<TaskEntry> Of(string element, IReadOnlyList<AssemblyTaskRecord> records, IReadOnlyDictionary<AssemblyTaskRecord, List<Holder>> holders, double arrived, double tasksFrom, bool ended, double now)
        {
            var nodes = new Node[records.Count];
            var index = new Dictionary<string, int>(records.Count, StringComparer.Ordinal);
            for (int i = 0; i < nodes.Length; i++)
            {
                var r = records[i];
                index[r.Id] = i;
                nodes[i] = new Node
                {
                    Record = r,
                    Entry = new TaskEntry
                    {
                        Element = element, Task = r.Id, At = r.At ?? "", Crew = string.Join(";", r.Crew.Select(m => m.Name)),
                        Ready = r.Ready, Supplied = r.Supplied, Called = r.Called, Started = r.Started, Worked = r.Worked, Ended = r.Ended,
                        Loads = string.Join(";", r.Loads.Select(l => $"{l.Team}:{l.Brought}/{l.Count}")), WaitLoads = double.IsNaN(r.Started) ? double.NaN : r.WaitedForLoadsAt(now),
                    },
                };
            }
            for (int i = 0; i < nodes.Length; i++)
            {
                holders.TryGetValue(records[i], out var had);
                Explain(nodes, i, index, had, arrived, tasksFrom);
            }
            if (ended && nodes.Length > 0) Walk(nodes, index, arrived, tasksFrom);
            return nodes.Select(n => n.Entry).ToList();
        }

        private static bool Later(double a, double b) => a > b + 1e-9 * Math.Max(1, Math.Abs(b));
        private static bool Same(double a, double b) => !Later(a, b) && !Later(b, a);

        private static void Explain(Node[] nodes, int i, Dictionary<string, int> index, List<Holder> holders,
                                    double arrived, double tasksFrom)
        {
            var n = nodes[i];
            var r = n.Record;
            var e = n.Entry;
            if (double.IsNaN(r.Started)) return;
            int Of(AssemblyTaskRecord o) => o != null && index.TryGetValue(o.Id, out int k) && nodes[k].Record == o ? k : -1;   // (of this job)
            foreach (var h in holders ?? new List<Holder>())
            {
                int k = Of(h.Had);
                // one that was free already when it was asked for did not hold the task: it was on its way
                if (k >= 0 && Later(h.Freed, r.Called) && (n.Member < 0 || Later(h.Freed, n.Freed))) { n.Member = k; n.Freed = h.Freed; }
            }
            if (Later(r.Called, r.Supplied) && r.WorkerOf != null && Same(r.WorkerOf.Worked, r.Called)) n.Worker = Of(r.WorkerOf);

            if (Later(r.Started, r.Called))
            {
                e.Cause = TaskCause.Resources;
                if (n.Member < 0) return;
                e.After = nodes[n.Member].Entry.Task;
                e.Held = string.Join(";", holders.Where(h => h.Had == nodes[n.Member].Record).Select(h => h.Member.Name));
            }
            else if (Later(r.Called, r.Supplied)) { e.Cause = TaskCause.Worker; if (n.Worker >= 0) e.After = nodes[n.Worker].Entry.Task; }
            else if (Later(r.Supplied, r.Ready)) e.Cause = Supply(r, tasksFrom);
            else if (r.ReadyBy != null) { e.Cause = TaskCause.Task; e.After = r.ReadyBy.Task; }
            else e.Cause = Later(r.Ready, arrived) ? TaskCause.Date : TaskCause.Start;
        }

        private static TaskCause Supply(AssemblyTaskRecord r, double tasksFrom) => Later(r.Supplied, tasksFrom) ? TaskCause.Materials : TaskCause.Setup;

        // the time until an instant that some of these stretches cover
        private static double Covered(IEnumerable<(double From, double To)> stretches, double until)
        {
            double covered = 0, over = double.NegativeInfinity;
            foreach (var (from, to) in stretches.OrderBy(s => s.From))
            {
                double end = Math.Min(to, until);
                covered += Math.Max(0, end - Math.Max(from, over));
                over = Math.Max(over, end);
            }
            return covered;
        }

        private static void Walk(Node[] nodes, Dictionary<string, int> index, double arrived, double tasksFrom)
        {
            int at = 0;
            for (int i = 1; i < nodes.Length; i++)
            {
                var r = nodes[i].Record;
                var last = nodes[at].Record;
                if (Later(r.Ended, last.Ended) || (Same(r.Ended, last.Ended) && Later(r.Started, last.Started))) at = i;   // (a milestone after the last task counts)
            }
            double time = nodes[at].Record.Ended;
            bool atStart = false;   // the instant is the task's start, and not one of its work or its end

            void Wait(double since, TaskCause cause)
            {
                nodes[at].Waited(cause, time - since);
                time = Math.Min(time, since);
            }
            void To(int i, double since, bool start, TaskCause cause)
            {
                Wait(since, cause);
                at = i; atStart = start;
            }
            void Follow(TaskRelation by)
            {
                int k = index[by.Task];
                var o = nodes[k].Record;
                if (by.Type == TaskRelationType.StartToStart || by.Type == TaskRelationType.StartToFinish) To(k, o.Started, true, TaskCause.Task);
                else if (by.Lag < 0) To(k, time, !Later(time, o.Started), TaskCause.Task);   // an overlap: in the middle of its work, or with its start
                else To(k, o.Ended, false, TaskCause.Task);
            }

            // each step goes to what happened before; a task may come up again earlier (its end, its work, its start), never twice at the same
            var seen = new HashSet<(int, int)>();
            while (seen.Add((at, atStart ? 0 : Later(time, nodes[at].Record.Worked) ? 2 : 1)))
            {
                var n = nodes[at];
                var r = n.Record;
                if (!atStart && Later(time, r.Worked))
                {
                    if (r.EndedBy == null) { Wait(arrived, TaskCause.Date); return; }   // open until its date
                    Follow(r.EndedBy);
                    continue;
                }
                if (!atStart)
                {
                    n.Entry.Critical = true;
                    double noTeam = Covered(r.Pauses, time), stood = Covered(r.LoadWaits.Concat(r.Pauses), time);   // (without its team it may also be without a load)
                    n.Entry.CriticalWork += Math.Max(0, time - r.Started - stood);
                    n.Waited(TaskCause.Loads, stood - noTeam);
                    n.Waited(TaskCause.Resources, noTeam);
                    time = Math.Min(time, r.Started);
                }
                if (n.Member >= 0) { To(n.Member, Math.Min(n.Freed, nodes[n.Member].Record.Worked), false, TaskCause.Resources); continue; }
                Wait(r.Called, TaskCause.Resources);   // its team on the way, or with a job that is not of this station
                if (n.Worker >= 0) { To(n.Worker, nodes[n.Worker].Record.Worked, false, TaskCause.Worker); continue; }
                Wait(r.Supplied, TaskCause.Worker);
                if (Later(r.Supplied, r.Ready)) { Wait(arrived, Supply(r, tasksFrom)); return; }   // a delivery: nothing before it matters
                if (r.ReadyBy == null) { Wait(arrived, TaskCause.Date); return; }
                Follow(r.ReadyBy);
            }
            Wait(arrived, TaskCause.None);
        }
    }
}
