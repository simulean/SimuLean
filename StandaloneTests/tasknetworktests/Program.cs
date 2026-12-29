// Standalone tests of the task network of an assembly station: relations with a time between, overlaps, dates, tasks with a
// place of their own, the record of each task and the tasks read from a data table.
// Run: dotnet run  (from StandaloneTests/tasknetworktests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Data;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    const TaskRelationType FS = TaskRelationType.FinishToStart, SS = TaskRelationType.StartToStart, FF = TaskRelationType.FinishToFinish, SF = TaskRelationType.StartToFinish;
    static int passed, failed;

    static void Check(bool cond, string what) { if (cond) passed++; else { failed++; Console.WriteLine("  FAIL: " + what); } }
    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");
    static void Throws(Action a, string what, params string[] said)
    {
        try { a(); Check(false, what + ": nothing was thrown"); }
        catch (Exception e) { foreach (string s in said) Check(e.Message.Contains(s), $"{what}: '{s}' in \"{e.Message}\""); }
    }
    static void Run(string name, Action test)
    {
        int before = failed;
        try { test(); } catch (Exception e) { failed++; Console.WriteLine("  EXCEPTION: " + e); }
        Console.WriteLine((failed == before ? "ok   " : "FAIL ") + name);
    }

    // ── models ──────────────────────────────────────────────────────────────

    static AssemblyTaskSettings Task(string id, double time, params (string Task, TaskRelationType Type, double Lag)[] after)
    {
        var t = AssemblyTaskSettings.Of(id, SamplerSettings.Constant(time));
        t.Relations = after.Select(r => new TaskRelationSettings { Task = r.Task, Type = r.Type, Lag = r.Lag }).ToList();
        return t;
    }
    static AssemblyTaskSettings By(this AssemblyTaskSettings t, params string[] teams)
    {
        t.ProcessBy = new TaskUseSettings { Requirements = teams.Select(x => RequirementSettings.Of(1, team: x)).ToList() };
        return t;
    }
    static SimulationConfig Model(IEnumerable<AssemblyTaskSettings> tasks, int workers = 1000, params double[] jobs)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100000 };
        if (jobs.Length == 0) jobs = new[] { 0.0 };
        var s = new ElementConfig("start", "Source", "start");
        s.Set("mode", "Schedule");
        s.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = jobs.Select(j => j.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList(),
            ["Name"] = jobs.Select(_ => "Building").ToList(), ["Q"] = jobs.Select(_ => "1").ToList(),
        });
        c.Elements.Add(s);
        var a = new ElementConfig("site", "AssemblyStation", "Site");
        a.Set("workerCount", workers);
        if (tasks != null) a.Set("tasks", tasks.ToList());
        c.Elements.Add(a);
        c.Elements.Add(new ElementConfig("out", "Sink", "out"));
        c.Connections.Add(new ConnectionConfig("start", "site", "General"));
        c.Connections.Add(new ConnectionConfig("site", "out", "General"));
        return c;
    }
    static void Team(SimulationConfig c, string id, int members)
    {
        var t = new ResourceTeamConfig { Id = id, Name = id };
        for (int i = 1; i <= members; i++) t.Members.Add(new ResourceMemberConfig { Name = id + i });
        c.ResourceTeams.Add(t);
    }

    static AssemblyStation Build(SimulationConfig c, out SimClock clock, out HeadlessModelFactory factory)
    {
        clock = new SimClock(c.Seed);
        factory = new HeadlessModelFactory(clock);
        return (AssemblyStation)factory.BuildModel(c)["site"];
    }
    static Dictionary<string, AssemblyTaskRecord> Play(SimulationConfig c, Action<AssemblyStation, SimClock> meanwhile = null)
    {
        var site = Build(c, out var clock, out var factory);
        factory.StartModel();
        meanwhile?.Invoke(site, clock);
        clock.AdvanceClock(c.MaxSimulationTime);
        return site.TaskRecords.ToDictionary(r => r.Id);
    }
    static Dictionary<string, AssemblyTaskRecord> Play(params AssemblyTaskSettings[] tasks) => Play(Model(tasks));

    static void Is(AssemblyTaskRecord r, double start, double end, string what) { Near(r.Started, start, what + ": start"); Near(r.Ended, end, what + ": end"); }

    // ── relations by hand ───────────────────────────────────────────────────

    static void Relations()
    {
        var r = Play(Task("a", 10), Task("b", 5, ("a", FS, 3)), Task("c", 5, ("a", SS, 4)), Task("d", 5, ("a", FS, -2)), Task("e", 2, ("a", FF, 6)), Task("f", 2, ("a", SF, 9)));
        Is(r["a"], 0, 10, "a");
        Is(r["b"], 13, 18, "3 after the end");
        Is(r["c"], 4, 9, "4 after the start");
        Is(r["d"], 8, 13, "2 before the end");
        Is(r["e"], 0, 16, "ends 6 after the end");
        Near(r["e"].Worked, 2, "its work was over long before");
        Is(r["f"], 0, 9, "ends 9 after the start");
        Check(r["b"].ReadyAfter == "a" && r["a"].ReadyAfter == null, "whose relation let it start");
        // longer than the other's whole time: with it, not before
        Is(Play(Task("x", 7), Task("a", 3, ("x", FS, 0)), Task("b", 5, ("a", FS, -8)))["b"], 7, 12, "an overlap longer than the other task");
        int Told(double lag)
        {
            var c = Model(new[] { Task("a", 3), Task("b", 5, ("a", FS, lag)) }, 1000, 0, 50);
            Build(c, out var clock, out var factory);
            factory.StartModel();
            clock.AdvanceClock(100);
            return clock.Context.ModelWarnings.Count(w => w.Contains("'b' overlaps 'a'"));
        }
        Check(Told(-8) == 1 && Told(-3) == 0, "and told, once");
    }

    static void EndsHoldWhatFollows()
    {
        // b's work is over at 2, but it ends with a: c, after b, waits for that
        var r = Play(Task("a", 10), Task("b", 2, ("a", FF, 0)), Task("c", 4, ("b", FS, 0)), Task("d", 1, ("b", FF, 1)));
        Is(r["b"], 0, 10, "b"); Is(r["c"], 10, 14, "c"); Is(r["d"], 0, 11, "one end after another");
    }

    static void PeopleLeaveWhenTheirWorkIsOver()
    {
        // one crew: kept until b may end, a could never start
        var c = Model(new[] { Task("b", 2, ("a", FF, 1)).By("crew"), Task("a", 10, ("b", SS, 1)).By("crew") }, workers: 1);
        Team(c, "crew", 1);
        var r = Play(c);
        Is(r["a"], 2, 12, "a"); Is(r["b"], 0, 13, "b");
        Near(r["a"].Ready, 1, "it could start at 1"); Near(r["a"].Called, 2, "a worker at 2");
    }

    static void PriorityDecidesAtOneInstant()
    {
        // c and b may start with a and with x, at the same instant; one worker is left for both
        var low = Task("b", 3, ("a", SS, 1)); var high = Task("c", 4, ("x", SS, 1)); high.Priority = 5;
        var r = Play(Model(new[] { Task("a", 10), Task("x", 10), low, high }, workers: 3));
        Is(r["c"], 1, 5, "the priority"); Is(r["b"], 5, 8, "the other");
    }

    static void LetGoByItsOwnCrew()
    {
        // b gives its crew back at 5, which is what a needs to start, and b ends 2 after that start
        var c = Model(new[] { Task("b", 5, ("a", SF, 2)).By("crew"), Task("a", 9).By("crew") });
        Team(c, "crew", 1);
        var r = Play(c);
        Is(r["a"], 5, 14, "a"); Is(r["b"], 0, 7, "b");
    }

    static void Dates()
    {
        var a = Task("a", 10); a.NotBefore = 5;
        var b = Task("b", 2, ("a", FS, 0)); b.EndNotBefore = 30;
        var r = Play(a, b, Task("c", 1, ("b", FS, 0)));
        Is(r["a"], 5, 15, "not before 5"); Is(r["b"], 15, 30, "does not end before 30"); Is(r["c"], 30, 31, "c");
        Check(r["a"].ReadyAfter == null, "a date is no task");
        r = Play(Model(new[] { a, b }, 1000, 8));
        Is(r["a"], 8, 18, "the job comes after the date");
    }

    static void Mistakes()
    {
        Throws(() => Play(Task("a", 1, ("b", FS, 0)), Task("b", 1, ("a", SS, 0))), "each after the other", "cycle", "a", "b");
        Throws(() => Play(Task("a", 1, ("a", FF, 0))), "after itself", "'a'", "itself");
        Throws(() => Play(Task("a", 1, ("z", SS, 0))), "after no task", "'a'", "'z'");
        Throws(() => Play(Task("a", 1), Task("b", 1, ("a", SS, -1))), "before a start", "'b'", "before the start of 'a'");
        // tied at both ends, one after the other: no cycle
        Is(Play(Task("a", 10), Task("b", 8, ("a", SS, 2), ("a", FF, 2)))["b"], 2, 12, "a ladder");
        Is(Play(Task("a", 10, ("b", SF, 0)), Task("b", 3, ("a", SS, 1)))["a"], 0, 10, "the end of one after the start of the other, that follows its start");
    }

    // ── against a calculation of its own ────────────────────────────────────

    static List<AssemblyTaskSettings> Drawn(Random draw, int most, string[] teams)
    {
        var tasks = new List<AssemblyTaskSettings>();
        for (int i = 0, n = draw.Next(3, most); i < n; i++)
        {
            var after = new List<(string, TaskRelationType, double)>();
            for (int k = 0; k < i; k++)
                if (draw.NextDouble() < 0.3)
                {
                    var type = (TaskRelationType)draw.Next(4);
                    double lag = draw.Next(3) == 0 ? 0 : Math.Round(6 * draw.NextDouble(), 3);
                    if ((type == FS || type == FF) && draw.Next(3) == 0) lag = -lag;
                    after.Add(("t" + k, type, lag));
                }
            var t = Task("t" + i, draw.Next(12) == 0 ? 0 : Math.Round(1 + 9 * draw.NextDouble(), 3), after.ToArray());
            if (draw.Next(5) == 0) t.NotBefore = Math.Round(20 * draw.NextDouble(), 3);
            if (draw.Next(8) == 0) t.EndNotBefore = Math.Round(40 * draw.NextDouble(), 3);
            t.Priority = draw.Next(3);
            if (teams != null && draw.NextDouble() < 0.7) t.By(teams.Where(_ => draw.Next(2) == 0).DefaultIfEmpty(teams[0]).ToArray());
            tasks.Add(t);
        }
        return tasks;
    }

    static double Start(AssemblyTaskSettings t, Func<string, (double S, double W, double E)> of)
        => t.Relations.Where(r => r.Type == FS || r.Type == SS).Select(r => r.Type == SS ? of(r.Task).S + r.Lag
            : r.Lag >= 0 ? of(r.Task).E + r.Lag : Overlap(of(r.Task), r.Lag)).DefaultIfEmpty(0).Max();
    static double End(AssemblyTaskSettings t, Func<string, (double S, double W, double E)> of)
        => t.Relations.Where(r => r.Type == FF || r.Type == SF).Select(r => r.Type == SF ? of(r.Task).S + r.Lag
            : r.Lag >= 0 ? of(r.Task).E + r.Lag : Overlap(of(r.Task), r.Lag)).DefaultIfEmpty(0).Max();
    static double Overlap((double S, double W, double E) o, double lag) => Math.Max(o.S, o.W + lag);

    static void AsCalculated()
    {
        int tasksSeen = 0;
        for (int seed = 1; seed <= 1500; seed++)
        {
            var tasks = Drawn(new Random(seed), 14, null);
            var r = Play(tasks.ToArray());
            var x = new Dictionary<string, (double S, double W, double E)>();
            foreach (var t in tasks)   // each follows only those before it
            {
                double s = Math.Max(t.NotBefore, Start(t, k => x[k])), w = s + t.Duration.ConstantValue.Value;
                x[t.Id] = (s, w, Math.Max(Math.Max(w, t.EndNotBefore), End(t, k => x[k])));
            }
            foreach (var t in tasks)
            {
                tasksSeen++;
                Near(r[t.Id].Started, x[t.Id].S, $"seed {seed}, {t.Id}: start", 1e-6);
                Near(r[t.Id].Ended, x[t.Id].E, $"seed {seed}, {t.Id}: end", 1e-6);
            }
        }
        Check(tasksSeen > 8000, "many tasks: " + tasksSeen);
    }

    static void NothingBeforeItsTimeNorBeyondTheTeams()
    {
        for (int seed = 1; seed <= 1500; seed++)
        {
            var draw = new Random(seed);
            var tasks = Drawn(draw, 14, new[] { "A", "B" });
            var c = Model(tasks, draw.Next(1, 6));
            int a = draw.Next(1, 3);
            Team(c, "A", a); Team(c, "B", 1);
            var r = Play(c);
            Check(r.Values.All(x => !double.IsNaN(x.Ended)), $"seed {seed}: every task ends");
            foreach (var t in tasks)
            {
                var o = r[t.Id];
                (double, double, double) Of(string k) => (r[k].Started, r[k].Worked, r[k].Ended);
                Near(o.Ready, Math.Max(t.NotBefore, Start(t, Of)), $"seed {seed}, {t.Id}: when it may start", 1e-6);
                Near(o.Ended, Math.Max(Math.Max(o.Worked, t.EndNotBefore), End(t, Of)), $"seed {seed}, {t.Id}: when it ends", 1e-6);
                Check(o.Ready <= o.Supplied && o.Supplied <= o.Called && o.Called <= o.Started && o.Started <= o.Worked && o.Worked <= o.Ended, $"seed {seed}, {t.Id}: its record in order");
                foreach (var (team, members) in new[] { ("A", a), ("B", 1) })
                    Check(tasks.Count(u => u.ProcessBy != null && u.ProcessBy.Requirements.Exists(q => q.Team == team)
                                           && r[u.Id].Started <= o.Started && r[u.Id].Worked > o.Started) <= members, $"seed {seed}: more of {team} at work than there are");
            }
        }
    }

    // ── stops, preemption, several jobs ─────────────────────────────────────

    static void Stops()
    {
        // the work stops from 4 to 10: a ends at 16. The overlap follows it; the curing does not stop
        var r = Play(Model(new[] { Task("a", 10), Task("b", 5, ("a", FS, -3)), Task("q", 2), Task("c", 1, ("q", FS, 5)), Task("d", 1, ("a", FF, -1)) }), (site, clock) =>
        {
            clock.AdvanceClock(4);
            var token = site.Stop(new StopRequest(ElementState.STOPPED));
            clock.AdvanceClock(10);
            site.Resume(token);
        });
        Is(r["a"], 0, 16, "a"); Is(r["b"], 13, 18, "the overlap, from the end it has now");
        Is(r["d"], 0, 15, "an end that overlaps");
        Near(r["c"].Ready, 7, "cured during the stop"); Is(r["c"], 7, 11, "its work waits for the end of the stop");
    }

    static void TakenAway()
    {
        var a = Task("a", 10).By("crew"); a.ProcessBy.Preemptable = true;
        var urgent = Task("urgent", 6).By("crew"); urgent.NotBefore = 2; urgent.ProcessBy.Priority = "9"; urgent.ProcessBy.Preemption = PreemptMode.Resume;
        var c = Model(new[] { a, urgent, Task("b", 1, ("a", FS, -4)) });
        Team(c, "crew", 1);
        var r = Play(c);
        Is(r["urgent"], 2, 8, "it takes the crew"); Is(r["a"], 0, 16, "a goes on"); Is(r["b"], 12, 13, "the overlap with it");
    }

    static void OneJobAfterAnother()
    {
        var tasks = new[] { Task("a", 10), Task("b", 5, ("a", FS, 3)), Task("c", 1, ("b", FF, 2)) };
        var c = Model(tasks, 1000, 0, 1);
        var site = Build(c, out var clock, out var factory);
        var ends = new List<string>();
        site.TaskEnded += (s, r) => ends.Add(r.Id + "@" + r.Ended);
        factory.StartModel();
        clock.AdvanceClock(1000);
        Check(string.Join(" ", ends) == "a@10 b@18 c@20 a@30 b@38 c@40", "both jobs: " + string.Join(" ", ends));
        ends.Clear();
        factory.StartModel();
        Check(!site.TaskRecords.Any() || site.CompletedTaskCount == 0, "a new run starts afresh");
    }

    // ── places and time factor ──────────────────────────────────────────────

    static void Places()
    {
        SimulationConfig Site(string at)
        {
            var a = Task("a", 10); a.At = "F1";
            var b = Task("b", 10, ("a", FS, 0)); b.At = at;
            var c = Model(new[] { a, b });
            c.TravelMatrices.Add(new TravelMatrixConfig { Id = "m", Entries = { TravelMatrixEntryConfig.Of("yard", "F1", 4), TravelMatrixEntryConfig.Of("F1", "F2", 6), TravelMatrixEntryConfig.Of("yard", "F2", 9) } });
            var team = new ResourceTeamConfig { Id = "crew", Name = "crew", Travel = TravelKind.Matrix, Matrix = "m", Speed = 1, HomeNode = "yard" };
            team.Members.Add(new ResourceMemberConfig { Name = "crew1", HomeNode = "yard" });
            c.ResourceTeams.Add(team);
            var site = c.Elements.Find(e => e.Id == "site");
            site.Set("location", "yard");
            site.Set("processBy.team", "crew");
            return c;
        }
        var r = Play(Site("F2"));
        Is(r["a"], 4, 14, "from the yard to F1"); Is(r["b"], 20, 30, "from F1 to F2");
        Check(r["b"].At == "F2", "the record says where");
        Is(Play(Site("F1"))["b"], 14, 24, "in the same place");
        Throws(() => Play(Site("F7")), "a place of no matrix", "'b'", "'F7'");
    }

    static void TimeFactor()
    {
        var tasks = Enumerable.Range(0, 400).Select(i => Task("t" + i, 10)).ToList();
        var c = Model(tasks);
        c.Elements.Find(e => e.Id == "site").SettingsAs<AssemblyStationSettings>().TaskTimeFactor = SamplerSettings.Uniform(1, 1.5);
        var times = Play(c).Values.Select(r => r.Worked - r.Started).ToList();
        Check(times.All(t => t >= 10 && t <= 15) && times.Distinct().Count() > 390, "each task its own factor");
        Near(times.Average(), 12.5, "the mean", 0.3);
        Check(times.SequenceEqual(Play(c).Values.Select(r => r.Worked - r.Started)), "the same seed, the same times");
    }

    static void WorksTimeFactor()
    {
        var c = WithCrane(1, Task("walls", 10).By("crane"), Task("cure", 20, ("walls", TaskRelationType.FinishToStart, 0)), Task("roof", 5, ("cure", TaskRelationType.FinishToStart, 0)).By("crane"));
        c.Elements.Find(e => e.Id == "site").SettingsAs<AssemblyStationSettings>().WorksTimeFactor = SamplerSettings.Uniform(1, 2);
        double Time(AssemblyTaskRecord r) => r.Worked - r.Started;
        var seen = new HashSet<double>();
        for (int seed = 1; seed <= 20; seed++)
        {
            c.Seed = seed;
            var r = Play(c);
            double f = Time(r["walls"]) / 10;
            Check(f >= 1 && f <= 2 && seen.Add(f), "each run its own");
            Near(Time(r["roof"]), 5 * f, "the same for all the tasks"); Near(Time(r["cure"]), 20, "but for what nobody works on");
        }
        c = Model(new[] { Task("a", 10), Task("b", 20, ("a", TaskRelationType.FinishToStart, 0)) });
        c.Elements.Find(e => e.Id == "site").SettingsAs<AssemblyStationSettings>().WorksTimeFactor = SamplerSettings.Constant(1.5);
        Is(Play(c)["b"], 15, 45, "without any crew, all of them");

        // the loads go as the works do: the first is there at 1 and the work ends 20 after
        c = WithCrane(1, Task("a", 10).By("crew").Loads("crane", 5, 0.5));
        Team(c, "crew", 1);
        c.Elements.Find(e => e.Id == "site").SettingsAs<AssemblyStationSettings>().WorksTimeFactor = SamplerSettings.Constant(2);
        Is(Play(c)["a"], 0, 21, "twice the time of its work and of its loads");
    }

    // ── from a table ────────────────────────────────────────────────────────

    static ModelTable Table(string text)
    {
        var lines = text.Trim().Split('\n').Select(l => l.Trim().Split(',')).ToList();
        return ModelTable.From("plan", lines[0].Select((h, i) => (h, i)).ToDictionary(x => x.h, x => lines.Skip(1).Select(l => l[x.i]).ToList()));
    }

    static void FromATable()
    {
        const string plan = @"task,duration,after,resources,at,not_before,priority,materials,trade
            A:1,10,,crew:2,,,,,walls
            b,Triangular~5~5~5,A:1;,crew,,,7,,walls
            c,4,A:1:SS:2;b:FF:-1,,,3.5,,brick:2;door,doors
            d,0,A:1:FS:-3,,,,2,,none";
        var t = AssemblyTaskTable.Read(Table(plan));
        Check(t.Count == 4 && t[0].Id == "A:1" && t[0].ProcessBy.Requirements[0].Count == 2 && t[0].ProcessBy.Requirements[0].Team == "crew", "a team and how many");
        Check(string.Join(",", t[1].Predecessors) == "A:1" && t[1].Relations == null && t[1].Priority == 7 && t[1].ProcessBy.Priority == "7", "a plain one, and its turn");
        Check(t[2].Relations.Count == 2 && t[2].Relations[0].Type == SS && t[2].Relations[0].Lag == 2 && t[2].Relations[1].Type == FF && t[2].Relations[1].Lag == -1, "relations");
        Check(t[2].NotBefore == 3.5 && t[2].Materials[0].Qty == 2 && t[2].Materials[1].Sku == "door" && t[2].Materials[1].Qty == 1, "date and materials");
        Check(t[3].ProcessBy == null && t[3].Priority == 2, "a turn asks for no team");

        var c = Model(null);
        c.Tables.Add(new DataTableConfig { Name = "plan", Columns = Table("task,duration,after\na,10,\nb,5,a:FS:3").ToColumns() });
        c.Elements.Find(e => e.Id == "site").Set("tasksTable", "plan");
        Is(Play(c)["b"], 13, 18, "a model whose tasks are a table");

        void Wrong(string row, params string[] said) => Throws(() => AssemblyTaskTable.Read(Table("task,duration,after,resources\na,1,,\n" + row)), row, said.Concat(new[] { "row 2" }).ToArray());
        Wrong("b,x,,", "duration", "'x'"); Wrong("b,,,", "duration"); Wrong("b,-1,,", "duration"); Wrong(",4,,", "no 'task'");
        Wrong("b,1,a:XX:1,", "after", "a:XX:1"); Wrong("b,1,a:SS:two,", "after"); Wrong("b,1,,crew:none", "resources", "crew:none");
        Throws(() => AssemblyTaskTable.Read(Table("id,duration\na,1")), "a column missing", "'task'");
        foreach (string date in new[] { "nan", "NaN", "Infinity", "1e400" })
            foreach (string column in new[] { "not_before", "end_not_before" })
                Throws(() => AssemblyTaskTable.Read(Table($"task,duration,{column}\na,1,{date}")), date, "row 1", column);
        Throws(() => AssemblyTaskTable.Read(Table("task,duration,after\na,1,\n,,a")), "a row without its task", "row 2", "'after'");
        Check(AssemblyTaskTable.Read(Table("task,duration,note\na,1,\n,,the end")).Count == 1, "an empty line, whatever the plan notes on it");
        Check(AssemblyTaskTable.Read(Table("task,duration,materials\na,1,brick:2;door;brick:3"))[0].Materials.Single(m => m.Sku == "brick").Qty == 5, "a material named twice");
        c.Elements.Find(e => e.Id == "site").Set("tasks", new List<AssemblyTaskSettings> { Task("z", 1) });
        Throws(() => Play(c), "both", "'Site'", "one of the two");
    }

    /// <summary>A task that takes the station's team, with a place or a turn of its own, keeps the crew the station names.</summary>
    static void TheStationsCrew()
    {
        List<string> Workers(Action<AssemblyTaskSettings> change)
        {
            var t = Task("a", 10);
            change(t);
            var c = Model(new[] { t });
            c.TravelMatrices.Add(new TravelMatrixConfig { Id = "m", Entries = { TravelMatrixEntryConfig.Of("yard", "F1", 4) } });   // (names the place)
            Team(c, "crew", 3);
            var s = c.Elements.Find(e => e.Id == "site");
            s.Set("processBy.team", "crew");
            s.Set("processBy.crew", "'crew2;crew3'");
            Build(c, out var clock, out var factory);
            factory.StartModel();
            clock.AdvanceClock(5);
            return factory.Teams["crew"].Members.Where(m => m.CurrentStep != null).Select(m => m.Name).ToList();
        }
        Check(string.Join(",", Workers(t => { })) == "crew2,crew3", "a plain task");
        Check(string.Join(",", Workers(t => t.ProcessBy = new TaskUseSettings { Priority = "1" })) == "crew2,crew3", "a task with its own priority");
        Check(string.Join(",", Workers(t => t.At = "F1")) == "crew2,crew3", "a task with its own place");
    }

    static void AnotherRunOnTheSameClock()
    {
        var site = Build(Model(new[] { Task("a", 1), Task("b", 1, ("a", FS, 10)), Task("c", 1, ("b", FS, 1)) }), out var clock, out var factory);
        factory.StartModel();
        clock.AdvanceClock(5);
        int ended = 0;
        site.TaskEnded += (s, r) => ended++;
        factory.StartModel();
        clock.AdvanceClock(100);
        Check(ended == 3, "each task ends once, not " + ended);
    }

    /// <summary>Four floors of three zones, a table of 60 tasks: structure, then (72 h later, cured) façade, partitions and
    /// services, then finishes; the structure of a zone waits for the one below to cure. The hours were first obtained with the
    /// curing written as a task of its own; with crews to spare they are the critical path by hand.</summary>
    static void ABuildingFromATable()
    {
        double Ends(int crews, bool zones, bool crane, double late = -1)
        {
            var rows = new List<string> { "task,duration,after,resources,materials" };
            var loads = new List<(double At, string Name)>();
            for (int f = 1; f <= 4; f++)
                for (int z = 1; z <= 3; z++)
                {
                    string at = $"F{f}Z{z}", zone = zones ? $";{at}:1" : "", lift = crane ? ";crane:1" : "", cured = $"structure_{at}:FS:72";
                    rows.Add($"structure_{at},24,{(f > 1 ? $"structure_F{f - 1}Z{z}:FS:72" : "")},structure:1{zone}{lift},");
                    rows.Add($"facade_{at},16,{cured},facade:1{zone}{lift},");
                    rows.Add($"partitions_{at},20,{cured},dry:1{zone},");
                    rows.Add($"services_{at},28,{cured},services:1{zone},{(late >= 0 ? $"pod_{at}:1" : "")}");
                    rows.Add($"finishes_{at},24,facade_{at};partitions_{at};services_{at},finish:1{zone},");
                    if (late >= 0) loads.Add((late + (f - 1) * 100 + (z - 1) * 30, "pod_" + at));
                }
            var c = Model(null);
            c.Tables.Add(new DataTableConfig { Name = "plan", Columns = Table(string.Join("\n", rows)).ToColumns() });
            c.Elements.Find(e => e.Id == "site").Set("tasksTable", "plan");
            foreach (string t in new[] { "structure", "facade", "dry", "services", "finish" }) Team(c, t, crews);
            if (crane) Team(c, "crane", 1);
            if (zones) for (int f = 1; f <= 4; f++) for (int z = 1; z <= 3; z++) Team(c, $"F{f}Z{z}", 1);
            if (late >= 0)
            {
                var lorries = new ElementConfig("lorries", "Source", "lorries");
                lorries.Set("mode", "Schedule");
                lorries.Set("arrivalsTable", new Dictionary<string, List<string>>
                {
                    ["Time"] = loads.Select(l => l.At.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList(),
                    ["Name"] = loads.Select(l => l.Name).ToList(), ["Q"] = loads.Select(_ => "1").ToList(),
                });
                c.Elements.Add(lorries);
                c.Connections.Add(new ConnectionConfig("lorries", "site", "StockInput"));
            }
            var trace = Trace(c);
            double end = trace.Max(r => r.Ended);
            Near(OnPath(trace), end, "the path of the building is the whole job", 1e-6);
            if (Environment.GetEnvironmentVariable("SHOW") != null)
                Console.WriteLine($"    {end}: work {trace.Sum(x => x.CriticalWork)}; " + string.Join("; ", trace.Where(x => x.CriticalWait > 0).GroupBy(x => x.CriticalCause).Select(g => $"{g.Key} {g.Sum(x => x.CriticalWait)}")) + " | " + Path(trace));
            return end;
        }
        Near(Ends(50, false, false), 4 * (24 + 72) + 28 + 24, "crews to spare");
        Near(Ends(1, false, false), 492, "one crew for each trade");
        Near(Ends(1, true, false), 528, "one trade at a time in a zone");
        Near(Ends(1, true, true), 604, "and a crane for structure and facade");
        Near(Ends(1, true, true, 300), 712, "and the services' modules late");
    }

    static int Main()
    {
        SimLog.WarningSink = null;   // the networks drawn at random have long overlaps: told on purpose, in their hundreds
        Run("relations: each kind, with a time between and with an overlap", Relations);
        Run("a task that may not end yet holds what follows its end", EndsHoldWhatFollows);
        Run("its people leave when the work is over, though the task is open", PeopleLeaveWhenTheirWorkIsOver);
        Run("the crew a task lets go may start what lets it end", LetGoByItsOwnCrew);
        Run("of the tasks that may start at one instant, the priority decides", PriorityDecidesAtOneInstant);
        Run("dates before which a task does not start or end", Dates);
        Run("cycles, unknown tasks and times that cannot be known are refused", Mistakes);
        Run("networks drawn at random are as calculated apart", AsCalculated);
        Run("with teams nothing starts before its time and nobody works twice", NothingBeforeItsTimeNorBeyondTheTeams);
        Run("a stop moves an overlap, not a time between tasks", Stops);
        Run("a crew taken away moves the overlap too", TakenAway);
        Run("one job after another, and a second run", OneJobAfterAnother);
        Run("a crew goes to the place of each task", Places);
        Run("the time factor is drawn for each task", TimeFactor);
        Run("the works' time factor is one for all that somebody works on, drawn for each job", WorksTimeFactor);
        Run("tasks from a data table", FromATable);
        Run("a task that uses the station's team keeps the crew it names", TheStationsCrew);
        Run("a run begun again on the same clock", AnotherRunOnTheSameClock);
        Run("a building of four floors, from a table", ABuildingFromATable);
        Run("loads: by hand, with the crane free and slower than the work", LoadsByHand);
        Run("loads: one crane goes between two tasks, by priority", OneCraneForTwoTasks);
        Run("loads: several kinds, each at its own pace", SeveralKinds);
        Run("loads: a stop of the crane, of the station, and one that waits for the work in hand", LoadsAndStops);
        Run("loads: a crew, or the crane, taken away", LoadsAndACrewTakenAway);
        Run("loads: the overlaps with the end of the work follow its waits", LoadsAndOverlaps);
        Run("loads: a task half done asks only for the rest", LoadsOfATaskHalfDone);
        Run("loads: the crane goes to the place of the task", LoadsGoToThePlace);
        Run("loads: each has its own time, and nobody else's draws change", LoadsAreDrawnOneByOne);
        Run("loads: random ones are as calculated apart", LoadsAsCalculated);
        Run("loads: with crews taken away and stops, every task ends with its loads", LoadsWithEverythingElse);
        Run("loads: an overlap at the instant in which the work stands waits for it", OverlapAtTheShareOfALoad);
        Run("loads: under a stop that waits for the work in hand, those of the work in hand come and no others", LoadsUnderAStopByTask);
        Run("loads: another crane takes over the load of one that fails, though the station is stopped", LoadTakenOverWhileStopped);
        Run("loads: a crew that may hold the crane of others is told", CrewsThatHoldTheCrane);
        Run("loads: their priority and preemption in the logic are those they have", LoadsInTheLogic);
        Run("loads: those written in code that could not work are refused", LoadsWrittenInCode);
        Run("loads: from a data table, and mistakes", LoadsFromATable);
        Run("turns: each rule, by hand", TurnsByRule);
        Run("turns: a list of the tasks, and those it leaves out", TurnsByList);
        Run("turns: the priority goes before, and other works too", TurnsAndPriorities);
        Run("turns: loads, and teams with an order of their own", TurnsOfLoadsAndTeams);
        Run("turns: a task over two teams", TurnsOverTwoTeams);
        Run("turns: teams asked one after another, and in batches", TurnsOfOtherWaysToServe);
        Run("turns: names and networks without an order", TurnsThatCannotBe);
        Run("turns: the starts of any plan are an order that gives it", AnyPlanHasItsOrder);
        Run("turns: a task whose crew is taken away", TurnsOfWhoAsksAgain);
        Run("turns: the rules are as calculated apart, and lose no work", TurnsAsCalculated);
        Run("results: what each task waited for", WhatEachWaitedFor);
        Run("results: the path through overlaps, milestones, crews let go early or taken away", ThePathGoesOnThroughOddCases);
        Run("results: the path that fixes the end is what moves it", ThePathIsWhatMovesTheEnd);
        Run("results: with crews the path goes through them", ThePathWithCrews);
        Run("results: the waits for loads", TheWaitsForLoadsAreTold);
        Run("results: the path of works with loads", ThePathWithLoads);
        Run("results: tables, files and Gantt", InTheResults);
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
