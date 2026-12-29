// The turns of the tasks: which goes first where several wait for the same crew or crane (by hand, and against a calculation of its own).
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    static SimulationConfig Turns(this SimulationConfig c, TaskRule rule, string order = null, string station = "site")
    {
        var e = c.Elements.Find(x => x.Id == station);
        e.Set("taskRule", rule);
        if (order != null) e.Set("taskOrder", order);
        return c;
    }
    // a: 4; b: 2, then c: 9; d: 3, then e: 1 and f: 1
    static SimulationConfig SixTasks(int crews = 1)
    {
        var c = Model(new[] { Task("a", 4).By("crew"), Task("b", 2).By("crew"), Task("c", 9, ("b", FS, 0)).By("crew"),
                              Task("d", 3).By("crew"), Task("e", 1, ("d", FS, 0)).By("crew"), Task("f", 1, ("d", FS, 0)).By("crew") });
        Team(c, "crew", crews);
        return c;
    }
    static string InTurn(SimulationConfig c) => string.Join(" ", Build(c, out _, out _).Tasks.OrderBy(t => t.Turn).Select(t => t.Id));
    static string AsPlayed(SimulationConfig c) => string.Join(" ", Play(c).Values.OrderBy(r => r.Started).Select(r => r.Id));

    static void TurnsByRule()
    {
        Check(!Build(SixTasks(), out _, out _).HasTurns, "as written: no turns");
        Check(AsPlayed(SixTasks()) == "a b d c e f", "first come, first served: " + AsPlayed(SixTasks()));
        void Rule(TaskRule rule, string turns, string played)
        {
            string t = InTurn(SixTasks().Turns(rule)), p = AsPlayed(SixTasks().Turns(rule));
            Check(t == turns, $"{rule}: the turns are {t}"); Check(p == played, $"{rule}: played as {p}");
        }
        Rule(TaskRule.LongestPath, "b c a d e f", "b c a d e f");   // 11, 9, 4, 3 + 1
        Rule(TaskRule.MostWork, "b c d a e f", "b c d a e f");      // 11, 9, 3 + 1 + 1, 4
        Rule(TaskRule.MostTasks, "d b a c e f", "d b a c e f");     // 2, 1, none
        Rule(TaskRule.Shortest, "e f b d a c", "b d e f a c");
        Rule(TaskRule.Longest, "c a d b e f", "a d b c e f");

        // the times between tasks and the overlaps are part of the path; a tie is as written
        string Path(params AssemblyTaskSettings[] tasks) => InTurn(Model(tasks).Turns(TaskRule.LongestPath));
        Check(Path(Task("z", 14), Task("x", 2), Task("y", 10, ("x", SS, 5))) == "x z y", "5 after the start: 15");
        Check(Path(Task("z", 14), Task("x", 10), Task("y", 1, ("x", FF, 5))) == "x z y", "ends 5 after the end: 15");
        Check(Path(Task("z", 14), Task("x", 10), Task("y", 7, ("x", FS, -4))) == "z x y", "an overlap: 13");
        Check(Path(Task("z", 15), Task("x", 2), Task("y", 10, ("x", SF, 15))) == "z x y", "ends 15 after the start: a tie");
        // the mean of a distribution, and its factor
        var c = Model(new[] { Task("z", 5), Task("x", 0) });
        c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[1].Duration = SamplerSettings.Parse("Uniform~0~12");
        Check(InTurn(c.Turns(TaskRule.LongestPath)) == "x z", "a drawn time counts as its mean, 6");
        // a time that only the run tells
        c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[1].Duration = new SamplerSettings { StrategyType = "Expression", Expression = "uniform(1, 30)" };
        Build(c, out var clock, out _);
        Check(clock.Context.ModelWarnings.Count(w => w.Contains("LongestPath") && w.Contains(": x.")) == 1, "a time that is not known counts as 0, and it is told");
    }

    static void TurnsByList()
    {
        Check(InTurn(SixTasks().Turns(TaskRule.Declared, "d > f > e > b > c > a")) == "d f e b c a", "as the list");
        Check(AsPlayed(SixTasks().Turns(TaskRule.Declared, "f > d > e > b > c > a")) == "d f e b c a", "a task before what it follows waits for it all the same");
        Check(InTurn(SixTasks().Turns(TaskRule.Declared, " e >\n d ")) == "e d a b c f", "the others as they are written");
        Check(InTurn(SixTasks().Turns(TaskRule.LongestPath, "e > d")) == "e d b c a f", "or by the rule");
        Throws(() => Build(SixTasks().Turns(TaskRule.Declared, "d > bb"), out _, out _), "a task that is not there", "'bb'", "Site");
        Throws(() => Build(SixTasks().Turns(TaskRule.Declared, "d > b > d"), out _, out _), "a task twice", "'d'", "twice");
        // the station's own workers take them too, not only its teams
        var c = Model(new[] { Task("a", 4), Task("b", 2), Task("c", 9, ("b", FS, 0)) }, workers: 1);
        Check(AsPlayed(c.Turns(TaskRule.Declared, "b > c > a")) == "b c a", "one worker: the one whose turn it is, not the first that was ready");
    }

    static void TurnsAndPriorities()
    {
        var c = SixTasks().Turns(TaskRule.LongestPath);
        c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[3].ProcessBy.Priority = "2";
        // (b asked first and the crew was free; from then on, d)
        Check(AsPlayed(c) == "b d c a e f", "a priority in its request goes before the turn: " + AsPlayed(c));
        c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[3].Priority = 1;
        Check(AsPlayed(c) == "d b c a e f", "and that of the task, at the same instant: " + AsPlayed(c));

        // works elsewhere, without turns, are not left for the end: at equal priority they go first
        c = SixTasks().Turns(TaskRule.LongestPath);
        c.Elements.Add(ConfigCloner.DeepClone(c.Elements[0])); c.Elements.Last().Id = c.Elements.Last().Name = "start2";
        var other = new ElementConfig("other", "AssemblyStation", "Other");
        other.Set("workerCount", 10);
        other.Set("tasks", new List<AssemblyTaskSettings> { Task("o", 5).By("crew") });
        c.Elements.Add(other);
        c.Connections.Add(new ConnectionConfig("start2", "other", "General"));
        c.Connections.Add(new ConnectionConfig("other", "out", "General"));
        var r = Play(c);
        Is(r["b"], 0, 2, "b"); Is(r["c"], 7, 16, "c, after the work of the other");
    }

    static void TurnsOfLoadsAndTeams()
    {
        SimulationConfig Two() => WithCrane(1, Task("a", 0).Loads("crane", 3, 2), Task("b", 0).Loads("crane", 3, 2));
        var r = Play(Two().Turns(TaskRule.Declared, "b > a"));
        Is(r["b"], 0, 6, "all the loads of b"); Is(r["a"], 0, 12, "and then those of a");

        List<string> Told(string order)
        {
            var c = SixTasks().Turns(TaskRule.LongestPath);
            c.ResourceTeams[0].RequestOrder = order;
            Build(c, out var clock, out _);
            return clock.Context.ModelWarnings.Where(w => w.Contains("turns")).ToList();
        }
        Check(Told("").Count == 0, "a team without an order takes the turns");
        Check(Told("|priority desc").Count == 1, "one that has its own does not, and it is told");
        Check(Told("|priority desc, turn").Count == 0 && Told("|priority * 100 - turn desc").Count == 0, "one that reads them");
    }

    // a task that needs two teams at once has its turn in both, and nobody goes before through the list of the other
    static void TurnsOverTwoTeams()
    {
        SimulationConfig Yard(string order)
        {
            var c = Model(new[] { Task("first", 5).By("crew", "crane"), Task("lift", 4).By("crane"), Task("wall", 3).By("crew"), Task("floor", 6).By("crew", "crane"), Task("beam", 2).By("crane", "crew") });
            Team(c, "crew", 1); Team(c, "crane", 1);
            return c.Turns(TaskRule.Declared, order);
        }
        var r = Play(Yard("first > floor > beam > wall > lift"));
        Is(r["floor"], 5, 11, "the floor, with both"); Is(r["beam"], 11, 13, "the beam"); Is(r["lift"], 13, 17, "and then each its own"); Is(r["wall"], 13, 16, "at once");
        // both are free at once: the lift, before the floor that asks first for the crew
        r = Play(Yard("first > lift > floor > beam > wall"));
        Is(r["lift"], 5, 9, "the lift has the crane first"); Is(r["wall"], 5, 8, "the crew goes on with what it can do alone"); Is(r["floor"], 9, 15, "the floor");
    }

    static void TurnsOfOtherWaysToServe()
    {
        // the second team is asked for when the first is there: with its turn, before a later one that waits only in the second
        var c = Model(new[] { Task("first", 5).By("crew", "crane"), Task("both", 4).By("crew", "crane"), Task("long", 30).By("crane") });
        Team(c, "crew", 1); Team(c, "crane", 1);
        c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[1].ProcessBy.Acquire = AcquireOrder.InOrder;
        var r = Play(c.Turns(TaskRule.Declared, "first > both > long"));
        Is(r["both"], 5, 9, "one after the other"); Is(r["long"], 9, 39, "and then the later one");

        // a team that gives out its work every 10 goes on doing so
        c = Model(new[] { Task("first", 3).By("crew"), Task("a", 4).By("crew"), Task("b", 4).By("crew"), Task("x", 2).By("crane") });
        Team(c, "crew", 1); Team(c, "crane", 1);
        c.ResourceTeams[0].Assignment = AssignmentMode.Batch; c.ResourceTeams[0].BatchPeriod = 10;
        var plain = Play(c);
        r = Play(c.Turns(TaskRule.Declared, "first > a > b > x"));
        Check(plain.Values.All(t => t.Started == r[t.Id].Started) && r["a"].Started == 10 && r["b"].Started == 20, "in batches, as without turns");
    }

    static void TurnsThatCannotBe()
    {
        var c = Model(new[] { Task("L1 > walls", 3).By("crew"), Task("b", 4).By("crew") });
        Team(c, "crew", 1);
        Check(Play(c.Turns(TaskRule.Shortest, "")).Count == 2, "a rule needs no names");
        bool Refused(Action a, string why) { try { a(); return false; } catch (Exception e) { return e.Message.Contains(why); } }
        Check(Refused(() => Play(c.Turns(TaskRule.Declared, "b")), "'L1 > walls' has '>'"), "a name that an order cannot say");
        Check(Refused(() => new SimuLean.Optimization.TaskOrderParameter(c, "Site"), "'L1 > walls' has '>'"), "told before the search");
        c = Model(new[] { Task("s", 1).By("crew"), Task("a", 1, ("s", FS, 0), ("b", FS, 0)).By("crew"), Task("b", 1, ("a", FS, 0)).By("crew") });
        Check(Refused(() => new SimuLean.Optimization.TaskOrderParameter(c, "Site"), "cycle"), "a cycle too");
    }

    // the starts of any plan in which nobody waits for nothing, given as the order, give that plan again
    static void AnyPlanHasItsOrder()
    {
        int moved = 0;
        for (int seed = 1; seed <= 150; seed++)
        {
            var draw = new Random(seed);
            var tasks = new List<AssemblyTaskSettings>();
            for (int i = 0, n = draw.Next(5, 40); i < n; i++)
            {
                var after = Enumerable.Range(Math.Max(0, i - 8), Math.Min(i, 8)).Where(_ => draw.NextDouble() < 0.15).Select(k => ("t" + k, FS, 0.0)).ToArray();
                tasks.Add(Task("t" + i, 1 + 100 * draw.NextDouble(), after).By(draw.Next(3) == 0 ? new[] { "A", "B" } : new[] { draw.Next(2) == 0 ? "A" : "B" }));
            }
            SimulationConfig Of(string order)
            {
                var c = Model(tasks.Select(ConfigCloner.DeepClone)).Turns(TaskRule.Declared, order);
                Team(c, "A", 1 + seed % 2); Team(c, "B", 1);
                return c;
            }
            var plan = Play(Of(string.Join(" > ", tasks.Select(t => t.Id).OrderBy(_ => draw.Next()))));
            var again = Play(Of(string.Join(" > ", plan.Values.OrderBy(x => x.Started).Select(x => x.Id))));
            if (plan.Values.Any(x => Math.Abs(x.Started - again[x.Id].Started) > 1e-6)) { Check(false, $"plan {seed}"); return; }
            if (Math.Abs(plan.Values.Max(x => x.Ended) - Play(Of("")).Values.Max(x => x.Ended)) > 1e-6) moved++;
        }
        Check(moved > 60, $"and they are not one: {moved} of 150 end at another time than as written");
    }

    static void TurnsOfWhoAsksAgain()
    {
        // c takes the crew of a, which asks for it again: with its turn, after b
        var c = Model(new[] { Task("a", 10).By("crew"), Task("b", 4).By("crew"), Task("late", 3).By("crew") });
        var tasks = c.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks;
        tasks[0].NotBefore = 0; tasks[1].NotBefore = 1; tasks[2].NotBefore = 2;
        tasks[2].ProcessBy.Priority = "5"; tasks[2].ProcessBy.Preemption = PreemptMode.Resume;
        Team(c, "crew", 1);
        var r = Play(c.Turns(TaskRule.Declared, "late > b > a"));
        Is(r["late"], 2, 5, "it takes the crew"); Is(r["b"], 5, 9, "b"); Is(r["a"], 0, 17, "a goes on after b, though it had begun");
        Is(Play(c.Turns(TaskRule.Declared, "late > a > b"))["a"], 0, 13, "or before");
    }

    static void TurnsAsCalculated()
    {
        for (int seed = 1; seed <= 300; seed++)
        {
            var draw = new Random(seed);
            var tasks = new List<AssemblyTaskSettings>();
            for (int i = 0, n = draw.Next(2, 80); i < n; i++)
            {
                var after = Enumerable.Range(Math.Max(0, i - 12), Math.Min(i, 12)).Where(_ => draw.NextDouble() < 0.2).Select(k => ("t" + k, FS, 0.0)).ToArray();
                tasks.Add(Task("t" + i, draw.Next(1, 1000) / 8.0, after).By("crew"));
            }
            double Time(int i) => tasks[i].Duration.ConstantValue.Value;
            IEnumerable<int> Next(int i) => Enumerable.Range(0, tasks.Count).Where(k => tasks[k].Relations.Any(x => x.Task == "t" + i));
            var all = new Dictionary<int, HashSet<int>>(); var path = new Dictionary<int, double>();
            for (int i = tasks.Count - 1; i >= 0; i--)
            {
                all[i] = new HashSet<int>(Next(i).SelectMany(k => all[k].Append(k)));
                path[i] = Time(i) + Next(i).Select(k => path[k]).DefaultIfEmpty(0).Max();
            }
            foreach (TaskRule rule in Enum.GetValues(typeof(TaskRule)))
            {
                if (rule == TaskRule.Declared) continue;
                double Weight(int i) => rule == TaskRule.LongestPath ? path[i] : rule == TaskRule.MostWork ? Time(i) + all[i].Sum(Time)
                                      : rule == TaskRule.MostTasks ? all[i].Count : rule == TaskRule.Longest ? Time(i) : -Time(i);
                var c = Model(tasks.Select(ConfigCloner.DeepClone)).Turns(rule);
                Team(c, "crew", 1);
                string expected = string.Join(" ", Enumerable.Range(0, tasks.Count).OrderByDescending(Weight).Select(i => "t" + i)), turns = InTurn(c);
                if (turns != expected) { Check(false, $"network {seed}, {rule}"); return; }
                var r = Play(c);
                if (Math.Abs(r.Values.Max(x => x.Ended) - Enumerable.Range(0, tasks.Count).Sum(Time)) > 1e-6) { Check(false, $"network {seed}, {rule}: the crew stood idle"); return; }
            }
        }
        Check(true, "");
    }
}
