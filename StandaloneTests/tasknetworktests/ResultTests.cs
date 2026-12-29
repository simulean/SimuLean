// The tasks in the results of a run: what each waited for, the path that fixes the end of the job, and the tables and files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean;
using SimuLean.Data;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Results.Charts;
using SimuLean.Serialization;

static partial class Program
{
    static List<TaskEntry> Trace(SimulationConfig c, double until = -1)
    {
        Build(c, out var clock, out var factory);
        JobRecorder.Attach(factory);
        factory.StartModel();
        clock.AdvanceClock(until < 0 ? c.MaxSimulationTime : until);
        return RunResults.Capture(factory, "site", timeline: true).Tasks;
    }
    static TaskEntry Of(this List<TaskEntry> tasks, string id) => tasks.Single(t => t.Task == id);
    static string Path(IEnumerable<TaskEntry> tasks) => string.Join(" ", tasks.Where(t => t.Critical).OrderBy(t => t.Started).ThenBy(t => t.Ended).Select(t => t.Task));
    static double OnPath(IEnumerable<TaskEntry> tasks) => tasks.Sum(t => t.CriticalWork + t.CriticalWait);

    static void WhatEachWaitedFor()
    {
        // one crew: a and c ask for it at 0, a goes first; b may start at 13 and gets it at 15, when c lets it go
        var c = Model(new[] { Task("a", 10).By("crew"), Task("c", 5).By("crew"), Task("b", 5, ("a", FS, 3)).By("crew"), Task("d", 1, ("a", FS, 0)) }, 1000, 2);
        Team(c, "crew", 1);
        var t = Trace(c);
        Check(t.Of("a").Cause == TaskCause.Start && t.Of("a").Crew == "crew1", "a started as the job came in");
        Check(t.Of("c").Cause == TaskCause.Resources && t.Of("c").After == "a" && t.Of("c").Held == "crew1", "c waited for the crew that a had");
        Near(t.Of("c").WaitResources, 10, "for 10");
        Check(t.Of("b").Cause == TaskCause.Resources && t.Of("b").After == "c", "b too, after its curing");
        Near(t.Of("b").WaitResources, 2, "for 2");
        Check(t.Of("d").Cause == TaskCause.Task && t.Of("d").After == "a" && t.Of("d").Crew == "", "d followed a");
        Check(Path(t) == "a c b", "the end is fixed through the crew: " + Path(t));
        Near(OnPath(t), 20, "the whole job");

        // the curing fixes the end when it is longer than the other's work
        c = Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, 30)), Task("e", 1, ("b", FF, 4)) });
        t = Trace(c);
        Check(Path(t) == "a b", "through the end that waits: " + Path(t));
        Near(t.Of("b").CriticalWait, 30, "the curing before b"); Check(t.Of("b").CriticalCause == TaskCause.Task, "told as such");
        Near(t.Of("e").CriticalWait, 4, "and the time before the end of e");

        // a worker of the station; a date; an overlap
        t = Trace(Model(new[] { Task("a", 10), Task("b", 5) }, 1));
        Check(t.Of("b").Cause == TaskCause.Worker && t.Of("b").After == "a" && Path(t) == "a b", "the station's only worker");
        var dated = Task("b", 5); dated.NotBefore = 40;
        t = Trace(Model(new[] { Task("a", 10), dated }));
        Check(t.Of("b").Cause == TaskCause.Date && Path(t) == "b" && t.Of("b").CriticalCause == TaskCause.Date, "a date fixes the end, and a does not matter");
        Near(t.Of("b").CriticalWait, 40, "for all the time before it");
        t = Trace(Model(new[] { Task("a", 10), Task("b", 9, ("a", FS, -4)) }));
        Near(t.Of("a").CriticalWork, 6, "an overlap: only what a had done until then"); Near(t.Of("b").CriticalWork, 9, "and all of b");

        // a setup and a delivery
        var brick = Task("b", 5, ("a", FS, 0));
        brick.Materials = new List<MaterialSettings> { new MaterialSettings { Sku = "brick", Qty = 1 } };
        c = Model(new[] { Task("a", 10), brick });
        var lorry = new ElementConfig("lorry", "Source", "lorry");
        lorry.Set("mode", "Schedule");
        lorry.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "25" }, ["Name"] = new List<string> { "brick" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(lorry); c.Connections.Add(new ConnectionConfig("lorry", "site", "StockInput"));
        t = Trace(c);
        Check(t.Of("b").Cause == TaskCause.Materials && Path(t) == "b" && t.Of("b").CriticalCause == TaskCause.Materials, "a late delivery fixes the end");
        Near(t.Of("b").WaitMaterials, 15, "b waited 15 for it"); Near(OnPath(t), 30, "the whole job");
        // two pallets by lorry at 2, set down by the crane, 1 each, that lifts one a load to the work: the crane is free at 4, a load is there at 5 and
        // half the work is done at 6, as the second load comes
        brick = Task("b", 2).Loads("crane", 2, 1);
        brick.Materials = new List<MaterialSettings> { new MaterialSettings { Sku = "brick", Qty = 2 } };
        c = Model(new[] { brick });
        Team(c, "crane", 1);
        lorry = new ElementConfig("lorry", "Source", "lorry");
        lorry.Set("mode", "Schedule");
        lorry.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "2" }, ["Name"] = new List<string> { "brick" }, ["Q"] = new List<string> { "2" } });
        var unloading = new ElementConfig("unloading", "MultiServer", "unloading");
        unloading.Set("capacity", 1); unloading.Set("delayStrategy", "Constant~1"); unloading.Set("processBy.team", "crane");
        c.Elements.Add(lorry); c.Elements.Add(unloading);
        c.Connections.Add(new ConnectionConfig("lorry", "unloading")); c.Connections.Add(new ConnectionConfig("unloading", "site", "StockInput"));
        t = Trace(c);
        Near(t.Of("b").Supplied, 4, "both on site"); Near(t.Of("b").Started, 4, "then it starts"); Near(t.Of("b").WaitLoads, 1, "for the first load alone"); Near(t.Of("b").Ended, 7, "with the crane that unloaded");
        c = Model(new[] { Task("a", 10) });
        c.Elements.Find(e => e.Id == "site").Set("setup.when", "EachItem");
        c.Elements.Find(e => e.Id == "site").Set("setup.time.strategyType", "Constant");
        c.Elements.Find(e => e.Id == "site").Set("setup.time.constantValue", 7.0);
        t = Trace(c);
        Check(t.Of("a").Cause == TaskCause.Setup && t.Of("a").CriticalCause == TaskCause.Setup, "a setup: " + t.Of("a").Cause);
        Near(t.Of("a").CriticalWait, 7, "for its time");

        // a job under way: what is known so far, and no path yet
        t = Trace(Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, 0)) }), 4);
        Check(t.Count == 2 && t.Of("a").Started == 0 && double.IsNaN(t.Of("a").Ended) && t.Of("b").Cause == TaskCause.None && !t.Any(x => x.Critical), "a job under way");
    }

    static SimulationConfig Crew(SimulationConfig c, int members) { Team(c, "crew", members); return c; }
    static ElementConfig Site(SimulationConfig c) => c.Elements.Find(e => e.Id == "site");
    static void Follows(List<TaskEntry> t, string id, TaskCause cause, string after)
        => Check(t.Of(id).Cause == cause && t.Of(id).After == after, $"{id} waited for {after}: {t.Of(id).Cause} {t.Of(id).After}");

    /// <summary>Another site that asks for the same crew, for one task from <paramref name="at"/> on.</summary>
    static void Elsewhere(SimulationConfig c, double at, AssemblyTaskSettings task)
    {
        var from = new ElementConfig("start2", "Source", "start2");
        from.Set("mode", "Schedule");
        from.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { at.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ["Name"] = new List<string> { "House" }, ["Q"] = new List<string> { "1" } });
        var site = new ElementConfig("site2", "AssemblyStation", "Site 2");
        site.Set("tasks", new List<AssemblyTaskSettings> { task });
        c.Elements.Add(from); c.Elements.Add(site);
        c.Connections.Add(new ConnectionConfig("start2", "site2", "General")); c.Connections.Add(new ConnectionConfig("site2", "out", "General"));
    }

    static void ThePathGoesOnThroughOddCases()
    {
        // the end of b waits for a, which began after b and with its crew: b is met twice, at its end and at its work
        var t = Trace(Crew(Model(new[] { Task("b", 2, ("a", FF, 1)).By("crew"), Task("a", 10, ("b", SS, 1)).By("crew") }), 1));
        Near(t.Of("b").CriticalWork, 2, "the work of b, which kept a waiting"); Near(t.Of("b").CriticalWait, 1, "and the time before its end");
        Check(t.Of("b").Critical && t.Of("b").CriticalCause == TaskCause.Task, "told as such");
        t = Trace(Model(new[] { Task("a", 10, ("c", FF, 1)), Task("c", 20, ("a", FS, -4)) }));
        Near(t.Of("a").CriticalWork, 6, "a until c could begin"); Near(t.Of("a").CriticalWait, 1, "and the time before its end");

        // milestones: each after the one that let the worker, or the crew, go
        foreach (bool crew in new[] { false, true })
        {
            var tasks = new[] { Task("a", 10), Task("m1", 0), Task("m2", 0), Task("b", 5) };
            if (crew) foreach (var x in tasks) x.By("crew");
            t = Trace(crew ? Crew(Model(tasks), 1) : Model(tasks, 1));
            var cause = crew ? TaskCause.Resources : TaskCause.Worker;
            Follows(t, "m1", cause, "a"); Follows(t, "m2", cause, "m1");
            Check(t.Of("a").Critical && t.Of("b").Critical, "the path goes past them: " + Path(t));
            Near(t.Of("a").CriticalWork, 10, "to the work of a");
        }

        // a crew let go before the work is over
        var c = Crew(Model(new[] { Task("x", 4), Task("a", 20), Task("c", 50) }), 1);
        Site(c).Set("processBy.team", "crew");
        Site(c).Set("processBy.holdFor.strategyType", "Constant"); Site(c).Set("processBy.holdFor.constantValue", 6.0);
        t = Trace(c);
        Follows(t, "a", TaskCause.Resources, "x"); Follows(t, "c", TaskCause.Resources, "a");
        Near(t.Of("a").CriticalWork, 6, "a, while it had the crew");

        // a crew that went to another site in between: nothing of this job had it last
        c = Crew(Model(new[] { Task("x", 5).By("crew"), Task("p", 3), Task("c", 5, ("p", FS, 0)).By("crew") }), 1);
        Elsewhere(c, 1, Task("y", 30).By("crew"));
        t = Trace(c).Where(x => x.Element == "Site").ToList();
        Near(t.Of("c").Started, 35, "c after y"); Follows(t, "c", TaskCause.Resources, "");
        Near(OnPath(t), t.Max(x => x.Ended), "the whole job");

        // a crew taken away in the middle: the time without it is a wait, not work
        c = Crew(Model(new[] { Task("a", 10).By("crew") }), 1);
        Site(c).Set("processBy.preemptable", true);
        var urgent = Task("y", 30).By("crew");
        Elsewhere(c, 3, urgent);
        c.Elements.Find(e => e.Id == "site2").Set("processBy.priority", "9"); c.Elements.Find(e => e.Id == "site2").Set("processBy.preemption", "Resume");
        t = Trace(c).Where(x => x.Element == "Site").ToList();
        Near(t.Of("a").Worked, 40, "a was stopped for 30"); Near(t.Of("a").CriticalWork, 10, "its work"); Near(t.Of("a").CriticalWait, 30, "and the time without its crew");
    }

    static void TheWaitsForLoadsAreTold()
    {
        // a load each 3 for a work of 2: 3 for the first one and 1 for each of the others
        var t = Trace(WithCrane(1, Task("a", 10).Loads("crane", 5, 3), Task("b", 4, ("a", FS, 0)).By("crew")));
        Near(t.Of("a").WaitLoads, 7, "the work stood for its loads"); Check(t.Of("a").Loads == "crane:5/5" && t.Of("b").Loads == "", "which, and how many: " + t.Of("a").Loads);
        Check(Path(t) == "a b" && t.Of("a").CriticalCause == TaskCause.Loads, "the crane fixes the end: " + t.Of("a").CriticalCause);
        Near(t.Of("a").CriticalWork, 10, "its work"); Near(t.Of("a").CriticalWait, 7, "and the loads"); Near(t.Of("b").WaitLoads, 0, "none of its own");
        t = Trace(WithCrane(1, Task("a", 10).Loads("crane", 5, 3), Task("b", 4, ("a", FS, 0))), 8);
        Check(t.Of("a").Loads == "crane:2/5" && double.IsNaN(t.Of("b").WaitLoads), "under way: " + t.Of("a").Loads); Near(t.Of("a").WaitLoads, 4, "so far");
        // its crew is taken away while it stands for a load: that time is counted once
        var c = WithCrane(1, Task("a", 10).By("crew").Loads("crane", 2, 6));
        Elsewhere(c, 1, Task("urgent", 3).By("crew"));
        c.Elements.Find(e => e.Id == "site2").Set("processBy.priority", "9"); c.Elements.Find(e => e.Id == "site2").Set("processBy.preemption", "Resume");
        t = Trace(c).Where(x => x.Element == "Site").ToList();
        Near(t.Of("a").CriticalWork, 10, "its work alone"); Near(OnPath(t), t.Of("a").Ended, "the path is the whole job");
        // 7 of curing, 5 for its load and 3 without its crew: most of it is the curing
        var b = Task("b", 10, ("a", FS, 7)).By("crew").Loads("crane", 1, 5); b.ProcessBy.Preemption = PreemptMode.Resume; b.ProcessBy.Priority = "1";
        var u = Task("u", 3).By("crew"); u.NotBefore = 15; u.ProcessBy.Priority = "9"; u.ProcessBy.Preemption = PreemptMode.Resume;
        t = Trace(WithCrane(1, Task("a", 1), b, u));
        Near(t.Of("b").CriticalWait, 15, "all that it waited"); Check(t.Of("b").CriticalCause == TaskCause.Task, "what most of it was: " + t.Of("b").CriticalCause);
        // the crane leaves the crew of a at 2 and brings a load to b until 6: c, that wants it from 3 on, does not wait for a
        c = Model(new[] { Task("a", 10).By("crane"), Task("b", 1).Loads("crane", 1, 4), Task("s", 3), Task("c", 20, ("s", FS, 0)).By("crane") });
        Team(c, "crane", 1); Team(c, "free", 5);
        var site = c.Elements.Find(e => e.Id == "site"); site.Set("processBy.team", "free"); site.Set("processBy.holdFor", SamplerSettings.Constant(2));
        t = Trace(c);
        Near(t.Of("c").Started, 6, "after the load"); Check(!t.Of("a").Critical && t.Of("c").After == "" && t.Of("c").Held == "", "nobody of this network had it: " + t.Of("c").After);
        Near(OnPath(t), t.Max(x => x.Ended), "the path is the whole job");
    }

    static void ThePathWithLoads()
    {
        int stood = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            var draw = new Random(seed);
            var tasks = Drawn(draw, 12, new[] { "crew" });
            foreach (var task in tasks) if (draw.Next(2) == 0) task.Loads("crane", draw.Next(1, 6), draw.Next(1, 5));
            var c = Model(tasks, draw.Next(1, 6));
            Team(c, "crew", draw.Next(1, 3)); Team(c, "crane", draw.Next(1, 3));
            var t = Trace(c);
            Near(OnPath(t), t.Max(x => x.Ended), $"seed {seed}: the path is the whole job", 1e-6);
            foreach (var x in t)
            {
                Near(x.Worked - x.Started - x.WaitLoads, tasks.Single(y => y.Id == x.Task).Duration.ConstantValue.Value, $"seed {seed}, {x.Task}: its work and its waits are its time", 1e-6);
                if (x.CriticalCause == TaskCause.Loads) stood++;
            }
        }
        Check(stood > 200, "paths that a load holds: " + stood);
    }

    /// <summary>With no crews to share, a task fixes the end if and only if the end moves when it takes a little longer.</summary>
    static void ThePathIsWhatMovesTheEnd()
    {
        const double more = 1e-4;
        int on = 0, off = 0, wrong = 0;
        for (int seed = 1; seed <= 400; seed++)
        {
            var tasks = Drawn(new Random(seed), 12, null);
            var t = Trace(Model(tasks));
            double end = t.Max(x => x.Ended);
            Near(OnPath(t), end, $"seed {seed}: the path is the whole job", 1e-6);
            foreach (var task in tasks)
            {
                var was = task.Duration;
                task.Duration = SamplerSettings.Constant(was.ConstantValue.Value + more);
                bool moves = Play(tasks.ToArray()).Values.Max(x => x.Ended) > end + more / 2;
                task.Duration = was;
                bool critical = t.Of(task.Id).Critical;
                if (critical) on++; else off++;
                if (critical != moves && ++wrong < 6) Console.WriteLine($"    seed {seed}, {task.Id}: critical {critical}, moves {moves}");
            }
        }
        Check(on > 400 && off > 2000, $"both kinds: {on} on the path, {off} off");
        Near(wrong, 0, "tasks told wrongly");
    }

    static void ThePathWithCrews()
    {
        int through = 0;
        for (int seed = 1; seed <= 1000; seed++)
        {
            var draw = new Random(seed);
            var tasks = Drawn(draw, 14, new[] { "A", "B" });
            var c = Model(tasks, draw.Next(1, 6), 0, 7);   // two jobs, one after the other
            Team(c, "A", draw.Next(1, 3)); Team(c, "B", 1);
            var all = Trace(c);
            Check(all.Count == 2 * tasks.Count && all.Select(x => x.Item).Distinct().Count() == 2, $"seed {seed}: the tasks of the two jobs");
            double from = 0;
            foreach (var job in all.GroupBy(x => x.Item))
            {
                double end = job.Max(x => x.Ended);
                Near(OnPath(job), end - from, $"seed {seed}, {job.Key}: the path is the whole job", 1e-6);
                Check(job.Any(x => x.Critical || x.CriticalWait > 0), $"seed {seed}: somebody fixes the end");
                foreach (var x in job)
                {
                    Check(x.CriticalWait < 1e-9 || x.CriticalCause != TaskCause.None, $"seed {seed}, {x.Task}: a wait on the path with no cause");
                    Check(x.Cause != TaskCause.None && (x.After == "" || job.Any(y => y.Task == x.After)), $"seed {seed}, {x.Task}: its cause");
                    if (x.Cause == TaskCause.Resources)
                    {
                        Check(x.After != "" && x.Held != "", $"seed {seed}, {x.Task}: who had its crew");
                        var had = job.Single(y => y.Task == x.After);
                        Near(had.Worked, x.Started, $"seed {seed}, {x.Task}: the crew came from {x.After}", 1e-6);
                        if (x.Critical) through++;
                    }
                }
                from = Math.Max(end, 7);
            }
        }
        Check(through > 500, "paths that go through a crew: " + through);
    }

    static ResultSet Cut(double at)
        => new Study(Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, 0)) })) { Threads = 1, RecordTimeline = true }.WithReplications(1).WithSeed(3).WithRunTime(at).Run();

    /// <summary>The tables, and that no file of results loses a column.</summary>
    static void InTheResults()
    {
        var tasks = new[] { Task("a", 10).By("crew"), Task("c", 5).By("crew"), Task("b", 5, ("a", FS, 3)).By("crew") };
        tasks[0].Duration = SamplerSettings.Triangular(2, 10, 14);
        tasks[2].NotBefore = 1; tasks[1].Priority = 1;
        var c = Model(tasks);
        Team(c, "crew", 1);
        c.MaxSimulationTime = 100;
        var set = new Study(c) { Name = "site", Threads = 1, RecordTimeline = true }.WithReplications(5).WithSeed(3).WithRunTime(100).Run();
        var table = set.TasksTable();
        Check(table.RowCount == 15 && set.TaskSummaryTable().RowCount == 3, $"a row for each task and run, and one for each task: {table.RowCount}, {set.TaskSummaryTable().RowCount}");
        var sum = set.TaskSummaryTable();
        int runs = sum.Columns.ToList().IndexOf("runs"), started = sum.Columns.ToList().IndexOf("started_avg"), low = sum.Columns.ToList().IndexOf("started_p10"), high = sum.Columns.ToList().IndexOf("started_p90");
        Check(sum.Rows.All(r => Convert.ToInt32(r[runs]) == 5 && Convert.ToDouble(r[low]) <= Convert.ToDouble(r[started]) + 1e-9 && Convert.ToDouble(r[started]) <= Convert.ToDouble(r[high]) + 1e-9), "over the runs");
        bool Equal(ResultTable x, ResultTable y) => x.RowCount == y.RowCount && x.Rows.Zip(y.Rows, (a, b) => a.Zip(b, (p, q) => Equals(p, q) || (p is double u && q is double v && Math.Abs(u - v) < 1e-12)).All(z => z)).All(z => z);
        Check(Equal(ResultSetJson.Deserialize(ResultSetJson.Serialize(set)).TasksTable(), table), "the runner's file keeps every column");
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean_tasks_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ResultStore(new ProjectDatabase(System.IO.Path.Combine(dir, "p.db")));
            int id = store.Save(set);
            Check(Equal(store.Load(id).TasksTable(), table), "the results store too");
        }
        finally { if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch (IOException) { } }

        try   // a database from before a task had its loads
        {
            var old = new ProjectDatabase(System.IO.Path.Combine(dir, "old.db"));
            var before = new ResultStore(old);
            int earlier = before.Save(set);
            old.Execute("ALTER TABLE rs_tasks DROP COLUMN loads"); old.Execute("ALTER TABLE rs_tasks DROP COLUMN wait_loads");
            var store = new ResultStore(old);
            Check(Equal(store.Load(store.Save(set)).TasksTable(), table), "one that it had not is added");
            Check(store.Load(earlier).Runs[0].Results.Tasks.All(x => x.Loads == "" && double.IsNaN(x.WaitLoads) && !double.IsNaN(x.Ended)), "and what was there stays");
        }
        finally { if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch (IOException) { } }

        var gantt = ChartBuilder.Build(new ChartQuery { Kind = ChartKind.TaskGantt }, set);
        Check(gantt.Categories.Count == 3 && gantt.Series.Count == 3 && gantt.Segments.Count >= 3 && gantt.Subtitle.Contains("3 tasks"), "the Gantt: " + gantt.Message);
        Check(gantt.Segments.Any(s => s.Series == 2) && gantt.Segments.Any(s => s.Series == 0), "with the waits and what fixes the end");
        double open = ((IEnumerable<GanttSegment>)ChartBuilder.Build(new ChartQuery { Kind = ChartKind.TaskGantt }, Cut(12)).Segments).Max(s => s.End);
        Near(open, 12, "a task under way is drawn to the end of the run");
        Check(ChartBuilder.Build(new ChartQuery { Kind = ChartKind.TaskGantt }, Cut(4)).Segments.Count == 1, "the first one too");

        // with too many tasks for the drawing, a row per place: work covers the waits, and the work that fixes the end covers the other
        TaskEntry Entry(string task, string at, double ready, double start, double worked, bool critical, TaskCause cause = TaskCause.None, string after = "", string held = "")
            => new TaskEntry { Element = "Site", Item = "Building", Task = task, At = at, Ready = ready, Supplied = ready, Called = ready, Started = start, Worked = worked, Ended = worked, Critical = critical, Cause = cause, After = after, Held = held };
        var results = new RunResults();
        results.Info.EndTime = 40;
        results.Tasks.AddRange(new[]
        {
            Entry("a", "Ground", 0, 0, 10, true), Entry("b", "Ground", 0, 6, 12, false, TaskCause.Resources, "a", "crew1;crew2"), Entry("c", "First", 10, 12, 20, true, TaskCause.Materials),
            Entry("d", "First", 10, 14, 22, false, TaskCause.Worker), Entry("e", "", 30, 31, 35, false, TaskCause.Resources),
        });
        var floors = new ResultSet { Name = "floors", Source = "run" };
        floors.Scenarios.Add(new ResultScenario { Name = "run" });
        floors.Runs.Add(new ResultRun { Scenario = "run", Replication = 1, Results = results });
        string Bars(List<string> rows, List<GanttSegment> bars) => string.Join(" ", bars.Select(s => $"{rows[s.Row]}:{s.Series}:{s.Start}-{s.End}"));
        const string byPlace = "Ground:2:0-10 Ground:1:10-12 First:0:10-12 First:2:12-20 First:1:20-22 Site:0:30-31 Site:1:31-35";
        ChartData Plan(ChartQuery q) { q.Kind = ChartKind.TaskGantt; return ChartBuilder.Build(q, floors); }
        var auto = Plan(new ChartQuery());
        Check(auto.Categories.Count == 5 && auto.Levels.Count == 1 && Bars(auto.Levels[0].Rows, auto.Levels[0].Segments) == byPlace, "a row per task, and per place when they do not fit: " + Bars(auto.Levels[0].Rows, auto.Levels[0].Segments));
        var places = Plan(new ChartQuery { Rows = TaskRows.Places });
        Check(Bars(places.Categories, places.Segments) == byPlace && places.Levels.Count == 0, "or always per place");
        Check(Plan(new ChartQuery { Rows = TaskRows.Tasks }).Levels.Count == 0, "or always per task");
        Check(string.Join("|", auto.Segments.Where(s => s.Series == 0).Select(s => s.Label)) == "for crew1, crew2 (with a)|for materials|for a worker|for its team", "the bars say what was waited for: " + string.Join("|", auto.Segments.Select(s => s.Label)));
        results.Tasks[0].At = "Ground, masons"; results.Tasks[1].At = "Ground, steel";
        auto = Plan(new ChartQuery());
        Check(string.Join("|", auto.Levels.Select(l => string.Join("+", l.Rows))) == "Ground, masons+Ground, steel+First+Site|Ground+First+Site" && Bars(auto.Levels[1].Rows, auto.Levels[1].Segments) == byPlace,
              "then what the places are of: " + string.Join("|", auto.Levels.Select(l => string.Join("+", l.Rows))));
        var late = Plan(new ChartQuery { Last = 12 });
        Check(Bars(late.Categories, late.Segments) == "e:0:30-31 e:1:31-35" && late.TimeFrom == 28 && late.TimeTo == 40, "the last times of the run: " + Bars(late.Categories, late.Segments));

        // two jobs, one after the other: the times of the second alone read the same from the whole run and from the part kept live
        ResultSet Kept(params TaskEntry[] tasks)
        {
            var r = new RunResults();
            r.Info.EndTime = 40;
            r.Tasks.AddRange(tasks);
            var one = new ResultSet { Name = "jobs", Source = "run" };
            one.Scenarios.Add(new ResultScenario { Name = "run" });
            one.Runs.Add(new ResultRun { Scenario = "run", Replication = 1, Results = r });
            return one;
        }
        var first = Entry("a", "Ground, left", 0, 0, 10, true); first.Item = "Panel, left 1";
        var second = Entry("b", "Ground, left", 20, 20, 30, true); second.Item = "Panel, left 2";
        ChartData Of(ResultSet from, ChartQuery q) { q.Kind = ChartKind.TaskGantt; return ChartBuilder.Build(q, from); }
        string Told(ChartData d) => string.Join("|", d.Categories) + " / " + string.Join("|", d.Levels.Select(l => string.Join("+", l.Rows))) + " / " + d.Subtitle;
        string whole = Told(Of(Kept(first, second), new ChartQuery { Last = 25 })), kept = Told(Of(Kept(second), new ChartQuery { Last = 25 }));
        Check(whole == kept && whole == "b /  / run · replication 1 · Panel, left 2 · 1 tasks", $"named alike: '{whole}' and '{kept}'");
        var twice = new List<TaskEntry>();
        foreach (var at in new[] { "Ground, left", "Ground, right" })
            foreach (var e in new[] { first, second })
                for (int i = 0; i < 2; i++) { var copy = Entry($"{e.Task}{i}", at, e.Ready, e.Started, e.Worked, true); copy.Item = e.Item; twice.Add(copy); }
        var both = Of(Kept(twice.ToArray()), new ChartQuery());
        Check(both.Levels.Count == 2 && string.Join("|", both.Levels[1].Rows) == "Panel, left 1 · Ground|Panel, left 2 · Ground", "a comma in the name of a job does not join it with another: " + Told(both));

        // times without anything are told as such, also when nothing was kept of them
        string gap = Of(Kept(first, second), new ChartQuery { From = 12, To = 18 }).Message, none = Of(Kept(), new ChartQuery { Last = 5 }).Message;
        Check(gap == "Nothing to draw between 12 and 18.", gap);
        Check(none != null && none.StartsWith("Nothing in the times of this chart"), none);

        // a chart followed live asks for the tasks of its times: those over before them are not kept
        Build(Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, 0)), Task("c", 9, ("b", FS, 0)), Task("z", 9, ("c", FS, 0)) }), out var clock, out var factory);
        JobRecorder.Attach(factory);
        factory.StartModel();
        clock.AdvanceClock(20);
        var part = RunResults.Capture(factory, "site", ChartBuilder.Needs(new[] { new ChartQuery { Kind = ChartKind.TaskGantt, Last = 8 } }, 20));
        Check(string.Join(",", part.Tasks.Select(t => t.Task)) == "b,c,z" && part.Timeline.Count == 0 && part.Jobs.Count == 0, "only what it draws: " + string.Join(",", part.Tasks.Select(t => t.Task)));

        // runs cut before some of their jobs end: how often a task fixes the end is asked of the others
        var cut = Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, 0)) });
        Site(cut).Set("taskTimeFactor.strategyType", "Triangular");
        Site(cut).Set("taskTimeFactor.triangularMin", 0.5); Site(cut).Set("taskTimeFactor.triangularMode", 1.0); Site(cut).Set("taskTimeFactor.triangularMax", 3.0);
        sum = new Study(cut) { Threads = 1, RecordTimeline = true }.WithReplications(20).WithSeed(3).WithRunTime(22).Run().TaskSummaryTable();
        object Cell(string task, string column) => sum.Rows.Single(r => (string)r[sum.Columns.ToList().IndexOf("task")] == task)[sum.Columns.ToList().IndexOf(column)];
        int ended = Convert.ToInt32(Cell("b", "runs"));
        Check(ended > 0 && ended < 20 && Convert.ToInt32(Cell("a", "runs")) > ended && Convert.ToInt32(Cell("a", "jobs")) == ended, $"some ended: {ended}");
        Near(Convert.ToDouble(Cell("a", "critical")), 1, "a fixes the end of each");

        // a plan of the user's called as our table stays as it was
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean_tasks_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDatabase(System.IO.Path.Combine(folder, "p.db"));
            db.Execute("CREATE TABLE tasks (task TEXT NOT NULL, duration REAL NOT NULL)");
            db.Execute("INSERT INTO tasks VALUES ('slab', 3)");
            foreach (int _ in new[] { 1, 2 }) ResultExport.WriteSqlite(set, db);
            Check(db.Query("SELECT * FROM tasks").Count == 1 && db.Query("SELECT * FROM pragma_table_info('tasks')").Count == 2, "the user's table");
            Check(db.Query("SELECT * FROM results_tasks").Count == 15, "ours goes beside it, once");
        }
        finally { if (Directory.Exists(folder)) try { Directory.Delete(folder, true); } catch (IOException) { } }

        var plain = new Study(c) { Threads = 1 }.WithReplications(1).WithSeed(3).WithRunTime(100).Run();
        Check(plain.TasksTable().RowCount == 0 && ChartBuilder.Build(new ChartQuery { Kind = ChartKind.TaskGantt }, plain).Message.Contains("Record timeline"), "only when asked for");
    }
}
