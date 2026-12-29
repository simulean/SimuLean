// The loads of a task: equipment that several tasks share, asked for load by load (by hand, and against a calculation of its own).
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    static AssemblyTaskSettings Loads(this AssemblyTaskSettings t, string team, int count, double time)
    {
        (t.Loads = t.Loads ?? new List<TaskLoadSettings>()).Add(new TaskLoadSettings { Team = team, Count = count, Time = SamplerSettings.Constant(time) });
        return t;
    }
    static SimulationConfig WithCrane(int cranes, params AssemblyTaskSettings[] tasks)
    {
        var c = Model(tasks);
        Team(c, "crane", cranes);
        Team(c, "crew", 1);
        return c;
    }

    static void LoadsByHand()
    {
        // the crane is free: the first load delays the work, the others are there before it needs them
        var r = Play(WithCrane(1, Task("a", 10).Loads("crane", 5, 0.5)))["a"];
        Is(r, 0, 10.5, "the crane is free");
        Near(r.WaitedForLoadsAt(100), 0.5, "it waited for the first load only");
        Check(r.Loads.Count == 1 && r.Loads[0].Team == "crane" && r.Loads[0].Brought == 5 && r.Loads[0].Count == 5, "its loads in the record");
        Near(r.Loads[0].Began, 6.5, "the last one was asked for when the work used the one before"); Near(r.Loads[0].Ends, 7, "and was there");
        // slower than the work: a load each 3, asked for as the one before comes; then the last fifth of the work
        r = Play(WithCrane(1, Task("a", 10).Loads("crane", 5, 3)))["a"];
        Is(r, 0, 5 * 3 + 2, "the pace of the crane");
        Near(r.WaitedForLoadsAt(100), 7, "it waited 3, and 1 for each of the others");
        Is(Play(WithCrane(1, Task("a", 0).Loads("crane", 3, 2)))["a"], 0, 6, "a task that is nothing but its loads");
        Is(Play(WithCrane(1, Task("a", 4).Loads("crane", 500, 0)))["a"], 0, 4, "loads that take no time");
        Is(Play(WithCrane(1, Task("a", 0).Loads("crane", 5000, 0)))["a"], 0, 0, "nor the work");
    }

    static void OneCraneForTwoTasks()
    {
        // a: 0-2, 4-6; b: 2-4, 6-8. Held for the whole of each task, b would end at 20
        var r = Play(WithCrane(1, Task("a", 10).Loads("crane", 2, 2), Task("b", 10).Loads("crane", 2, 2)));
        Is(r["a"], 0, 12, "a"); Is(r["b"], 0, 14, "b, while a works");
        Near(r["a"].Loads[0].Began, 4, "the crane went to b between the loads of a"); Near(r["b"].Loads[0].Began, 6, "and back");
        AssemblyTaskSettings Lifts(string id, string priority) { var t = Task(id, 0).Loads("crane", 3, 2); t.Loads[0].Priority = priority; return t; }
        r = Play(WithCrane(1, Lifts("a", "1"), Lifts("b", "1")));
        Near(r["a"].Ended, 10, "in turns: a"); Near(r["b"].Ended, 12, "in turns: b");
        SimulationConfig First(SimulationConfig m) { m.ResourceTeams.Find(x => x.Id == "crane").RequestOrder = "|-priority"; return m; }
        r = Play(First(WithCrane(1, Lifts("a", "1"), Lifts("b", "5"))));
        Near(r["b"].Ended, 8, "its next load goes before the one of a that waits"); Near(r["a"].Ended, 12, "a after it");
        // the priority of the task's own requests, when its loads have none
        var own = Task("b", 0).Loads("crane", 3, 2); own.ProcessBy = new TaskUseSettings { Priority = "5" }; own.By("crew").ProcessBy.Priority = "5";
        Near(Play(First(WithCrane(1, Lifts("a", "1"), own)))["b"].Ended, 8, "that of the task");
    }

    static void SeveralKinds()
    {
        var c = Model(new[] { Task("a", 10).Loads("crane", 2, 1).Loads("hoist", 5, 3) });
        Team(c, "crane", 1); Team(c, "hoist", 1);
        var r = Play(c)["a"];
        Is(r, 0, 17, "the pace of the slower one");
        Check(string.Join(" ", r.Loads.Select(l => l.Team + l.Brought)) == "crane2 hoist5", "each kind");
        c = Model(new[] { Task("a", 10).Loads("crane", 1, 1).Loads("crane", 1, 4) });
        Team(c, "crane", 1);
        Is(Play(c)["a"], 0, 15, "two kinds of one team");
        c = Model(new[] { Task("a", 10).Loads("crane", 1, 1), Task("b", 10).Loads("crane", 1, 1) });
        c.Elements.Find(e => e.Id == "site").SettingsAs<AssemblyStationSettings>().Tasks[0].Loads[0].Members = 2;
        Team(c, "crane", 2);
        var both = Play(c);
        Near(both["a"].Loads[0].By.Count, 2, "a load of two members"); Near(both["b"].Loads[0].Began, 1, "the other waits for them");
    }

    static void LoadsAndStops()
    {
        // the crane stops from 3 to 20 with half of the second load done
        var c = WithCrane(1, Task("a", 10).Loads("crane", 2, 2));
        var site = Build(c, out var clock, out var factory);
        factory.StartModel();
        clock.AdvanceClock(2.5);
        var record = site.TaskRecords.Single();
        Near(record.Loads[0].Began, 2, "the second load"); Near(record.Loads[0].Ends, 4, "when it is due");
        clock.AdvanceClock(3);
        var crane = factory.Teams["crane"].Members[0];
        var token = crane.Stop(new StopRequest(ElementState.STOPPED));
        clock.AdvanceClock(10);
        Check(double.IsNaN(record.Loads[0].Ends) && record.WaitsForLoad, "nobody knows when it comes");
        Near(record.ProgressAt(10), 0.5, "the work stands at the half"); Near(record.WaitedForLoadsAt(10), 5, "2 for the first load, and since 7");
        Check(site.CurrentState == ElementState.WAITING_FOR_RESOURCE, "the station waits: " + site.CurrentState.Name);
        clock.AdvanceClock(20);
        crane.Resume(token);
        clock.AdvanceClock(100);
        Is(record, 0, 26, "half a load and half of the work after the stop");

        // the station stops from 3 to 10: the load on its way comes, the one of b waits for the station
        var r = Play(WithCrane(1, Task("a", 10).Loads("crane", 2, 2), Task("b", 1).Loads("crane", 1, 2)), (s, k) =>
        {
            k.AdvanceClock(1);
            var stop = s.Stop(new StopRequest(ElementState.STOPPED));
            k.AdvanceClock(10);
            s.Resume(stop);
        });
        Near(r["b"].Loads[0].Began, 10, "asked for by a station that stands"); Is(r["b"], 0, 13, "b");
        Is(r["a"], 0, 20, "a: all its work after the stop");

        // a stop that lets the work in hand end lets its loads come too: it would never take effect
        StopToken shift = null;
        r = Play(WithCrane(1, Task("a", 10).Loads("crane", 5, 3), Task("b", 1, ("a", FS, 0)).Loads("crane", 1, 1)), (s, k) =>
        {
            k.AdvanceClock(4);
            shift = s.Stop(new StopRequest(ElementState.OFF_SHIFT, StopMode.AfterCurrent));
            k.AdvanceClock(50);
            s.Resume(shift);
        });
        Is(r["a"], 0, 17, "the work in hand");
    }

    static void LoadsAndACrewTakenAway()
    {
        Dictionary<string, AssemblyTaskRecord> Taken(double load, double at, double time, PreemptMode mode, out double lifted)
        {
            var urgent = Task("urgent", time).By("crew"); urgent.NotBefore = at; urgent.ProcessBy.Priority = "9"; urgent.ProcessBy.Preemption = mode;
            var a = Task("a", 10).By("crew").Loads("crane", 2, load); a.ProcessBy.Preemption = mode;
            var c = WithCrane(1, a, urgent, Task("b", 1, ("a", FS, -1)));
            var site = Build(c, out var clock, out var factory);
            factory.StartModel();
            clock.AdvanceClock(1000);
            lifted = factory.Teams["crane"].Members[0].GetTimeInState(ElementState.PROCESSING);
            return site.TaskRecords.ToDictionary(x => x.Id);
        }
        var r = Taken(2, 4, 6, PreemptMode.Resume, out double hours);
        Is(r["a"], 0, 18, "2 of its work before, 8 after"); Near(hours, 4, "the load came meanwhile"); Near(r["b"].Started, 17, "the overlap with it");
        r = Taken(6, 11.5, 3, PreemptMode.Resume, out _);
        Is(r["a"], 0, 19.5, "taken while it waits for a load"); Near(r["a"].WaitedForLoadsAt(100), 7, "6 for the first and 1 for the second");
        r = Taken(6, 11.5, 0.25, PreemptMode.Resume, out _);
        Is(r["a"], 0, 17, "its crew is back before the load");
        r = Taken(2, 4, 6, PreemptMode.Restart, out hours);
        Is(r["a"], 0, 20, "the work starts again"); Near(hours, 4, "and not its loads");
        // the crew comes late: the first load is there
        var late = Play(WithCrane(1, Task("x", 5).By("crew"), Task("a", 10).By("crew").Loads("crane", 2, 2)));
        Is(late["a"], 5, 15, "asked for with the crew"); Near(late["a"].WaitedForLoadsAt(100), 0, "no wait"); Near(late["a"].Loads[0].Began, 5, "one ahead, not two");
        // the crane taken from a load by work of a higher priority: that load goes on after it
        var press = Task("press", 5).By("crane"); press.NotBefore = 1; press.ProcessBy.Priority = "9"; press.ProcessBy.Preemption = PreemptMode.Resume;
        Is(Play(WithCrane(1, Task("a", 10).Loads("crane", 1, 2), press))["a"], 0, 17, "a crane taken away");
    }

    static void LoadsAndOverlaps()
    {
        // a ends at 17. Until its last wait is over its end is thought earlier: 4 before it, b goes when the end was thought 16
        var r = Play(WithCrane(1, Task("a", 10).Loads("crane", 5, 3), Task("b", 1, ("a", FS, -1)), Task("c", 1, ("a", FS, -4)), Task("d", 1, ("a", FF, -1)), Task("e", 1, ("a", SS, 1))));
        Is(r["a"], 0, 17, "a"); Is(r["b"], 16, 17, "after the last wait"); Is(r["c"], 12, 13, "before it: as the end stood then");
        Is(r["d"], 0, 16, "an end that overlaps"); Is(r["e"], 1, 2, "a starts when its crew does");
    }

    static void LoadsOfATaskHalfDone()
    {
        AssemblyTaskSettings Rest(double done, double left) { var t = Task("a", left).Loads("crane", 5, 0.5); t.DoneBefore = done; return t; }
        var r = Play(WithCrane(1, Rest(0.4, 6)))["a"];
        Is(r, 0, 6.5, "it waits for the third load only"); Near(r.Loads[0].Began, 2.5, "the last of five, once the work passes the fourth"); Check(r.Loads[0].Brought == 5, "all there");
        Is(Play(WithCrane(1, Rest(0.5, 5)))["a"], 0, 5, "half way to the next one: it comes in time");
        Is(Play(WithCrane(1, Rest(1, 0)))["a"], 0, 0, "nothing left");
        Build(WithCrane(1, Rest(0.5, 5)), out var clock, out var factory);
        Near(Play(WithCrane(1, Rest(0.5, 5)), (s, k) => { k.AdvanceClock(1); Near(s.TaskRecords.Single().ProgressAt(1), 0.6, "of the whole task"); })["a"].Ended, 5, "and it ends");
        Throws(() => Play(WithCrane(1, Rest(1.5, 5))), "more than all", "'a'", "1.5");
    }

    static void LoadsGoToThePlace()
    {
        var a = Task("a", 10).Loads("crane", 2, 1); a.At = "F1";
        var c = Model(new[] { a });
        c.TravelMatrices.Add(new TravelMatrixConfig { Id = "m", Entries = { TravelMatrixEntryConfig.Of("yard", "F1", 4) } });
        var team = new ResourceTeamConfig { Id = "t7", Name = "crane", Travel = TravelKind.Matrix, Matrix = "m", Speed = 1, HomeNode = "yard" };
        team.Members.Add(new ResourceMemberConfig { Name = "crane1", HomeNode = "yard" });
        c.ResourceTeams.Add(team);
        var r = Play(c)["a"];
        Is(r, 0, 15, "4 of way and 1 of load"); Near(r.Loads[0].Began, 5, "the second from where it is");
    }

    static void LoadsAreDrawnOneByOne()
    {
        SimulationConfig Random(bool loads)
        {
            var a = Task("a", 0); a.Duration = SamplerSettings.Uniform(5, 10);
            var b = Task("b", 0);
            if (loads) b.Loads = new List<TaskLoadSettings> { new TaskLoadSettings { Team = "crane", Count = 200, Time = SamplerSettings.Uniform(1, 3) } };
            return WithCrane(1, a, b);
        }
        var with = Play(Random(true));
        Near(with["b"].Ended / 200, 2, "the mean of a load", 0.15);
        Near(Play(Random(true))["b"].Ended, with["b"].Ended, "the same seed, the same loads");
        Near(Play(Random(false))["a"].Ended, with["a"].Ended, "nobody else draws other numbers");
        var site = Build(Random(true), out var clock, out var factory);
        factory.StartModel(); clock.AdvanceClock(20);
        factory.StartModel(); clock.AdvanceClock(5000);
        Check(site.TaskRecords.All(t => !double.IsNaN(t.Ended)) && site.TaskRecords.Last().Loads[0].Brought == 200, "a run begun again on the same clock");
    }

    // With equipment to spare, the instants of a task follow from its work and its loads alone: P(s) = when the work passes share s.
    static void LoadsAsCalculated()
    {
        for (int seed = 1; seed <= 1500; seed++)
        {
            var draw = new Random(seed);
            double work = draw.Next(8) == 0 ? 0 : Math.Round(1 + 20 * draw.NextDouble(), 3);
            var kinds = Enumerable.Range(0, draw.Next(1, 4)).Select(_ => (n: draw.Next(1, 9), time: draw.Next(6) == 0 ? 0 : Math.Round(4 * draw.NextDouble(), 3))).ToList();
            var t = Task("a", work);
            foreach (var (n, time) in kinds) t.Loads("crane", n, time);
            var passed = new Dictionary<double, double>();
            double at = 0, share = 0;
            foreach (double s in kinds.SelectMany(k => Enumerable.Range(0, k.n).Select(i => (double)i / k.n)).Distinct().OrderBy(s => s))
            {
                double comes = kinds.Where(k => Enumerable.Range(0, k.n).Any(i => (double)i / k.n == s))
                                    .Max(k => (s == 0 ? 0 : passed[(double)((int)Math.Round(s * k.n) - 1) / k.n]) + k.time);
                at = passed[s] = Math.Max(at + (s - share) * work, comes);
                share = s;
            }
            var r = Play(WithCrane(kinds.Count, t))["a"];
            Near(r.Ended, at + (1 - share) * work, $"seed {seed}: end", 1e-6);
            Near(r.WaitedForLoadsAt(r.Ended), r.Ended - work, $"seed {seed}: what is not work is a wait", 1e-6);
        }
    }

    // Shared equipment, crews taken away and stops, all at once: every task ends, each with all its loads, and no work is lost.
    static void LoadsWithEverythingElse()
    {
        for (int seed = 1; seed <= 600; seed++)
        {
            var draw = new Random(seed);
            var tasks = Drawn(draw, 12, new[] { "A", "B" });
            double lifts = 0;
            foreach (var t in tasks)
            {
                if (t.ProcessBy != null && draw.Next(3) == 0) { t.ProcessBy.Priority = "5"; t.ProcessBy.Preemption = PreemptMode.Resume; }
                for (int k = draw.Next(3); k > 0; k--)
                {
                    int n = draw.Next(1, 7); double time = Math.Round(2 * draw.NextDouble(), 3);
                    t.Loads("crane", n, time);
                    lifts += n * time;
                }
            }
            var c = Model(tasks, draw.Next(1, 6));
            Team(c, "A", draw.Next(1, 3)); Team(c, "B", 1); Team(c, "crane", draw.Next(1, 3));
            var site = Build(c, out var clock, out var factory);
            factory.StartModel();
            for (int i = 0; i < 4; i++)
            {
                clock.AdvanceClock(clock.GetSimulationTime() + 6 * draw.NextDouble());
                Element who = i % 2 == 0 ? site : (Element)factory.Teams["crane"].Members[0];
                var stop = who.Stop(new StopRequest(ElementState.STOPPED, draw.Next(2) == 0 ? StopMode.Immediate : StopMode.AfterCurrent));
                clock.AdvanceClock(clock.GetSimulationTime() + 4 * draw.NextDouble());
                who.Resume(stop);
            }
            clock.AdvanceClock(5000);
            var records = site.TaskRecords.ToDictionary(x => x.Id);
            Check(records.Values.All(x => !double.IsNaN(x.Ended) && x.Loads.All(l => l.Brought == l.Count)), $"seed {seed}: every task ends with its loads");
            foreach (var t in tasks)
            {
                var o = records[t.Id];
                Check(o.WaitedForLoadsAt(5000) <= o.Worked - o.Started - t.Duration.ConstantValue.Value + 1e-6, $"seed {seed}, {t.Id}: its whole work, and its waits apart");
            }
            Near(factory.Teams["crane"].Members.Sum(m => m.GetTimeInState(ElementState.PROCESSING)), lifts, $"seed {seed}: the crane works the time of the loads", 1e-6);
        }
    }

    static void OverlapAtTheShareOfALoad()
    {
        // the crane stands from 4.6 to 20 with the load that a needs at 6 of its work; a is thought to end at 10.5 until 6.5
        foreach (var (lag, start) in new[] { (-4.0, 20.4), (-3.999, 20.401), (-4.5, 6.0) })
        {
            var site = Build(WithCrane(1, Task("a", 10).Loads("crane", 5, 0.5), Task("b", 1, ("a", FS, lag))), out var clock, out var factory);
            factory.StartModel();
            clock.AdvanceClock(4.6);
            var crane = factory.Teams["crane"].Members[0];
            var stop = crane.Stop(new StopRequest(ElementState.STOPPED));
            clock.AdvanceClock(20);
            crane.Resume(stop);
            clock.AdvanceClock(100);
            var r = site.TaskRecords.ToDictionary(x => x.Id);
            Near(r["a"].Ended, 24.4, "a"); Near(r["b"].Started, start, $"lag {lag}");
        }
    }

    static void LoadsUnderAStopByTask()
    {
        // the crew is on its way until 4 and the stop comes at 2, with no work in hand: the work begins all the same, and ends
        var a = Task("a", 10).By("crew").Loads("crane", 2, 1); a.At = "F1";
        var c = Model(new[] { a });
        Team(c, "crane", 1);
        c.TravelMatrices.Add(new TravelMatrixConfig { Id = "m", Entries = { TravelMatrixEntryConfig.Of("yard", "F1", 4) } });
        var crew = new ResourceTeamConfig { Id = "crew", Name = "crew", Travel = TravelKind.Matrix, Matrix = "m", Speed = 1, HomeNode = "yard" };
        crew.Members.Add(new ResourceMemberConfig { Name = "crew1", HomeNode = "yard" });
        c.ResourceTeams.Add(crew);
        void Shift(AssemblyStation s, SimClock k, double at)
        {
            k.AdvanceClock(at);
            var stop = s.Stop(new StopRequest(ElementState.OFF_SHIFT, StopMode.AfterCurrent));
            k.AdvanceClock(60);
            s.Resume(stop);
        }
        Is(Play(c, (s, k) => Shift(s, k, 2))["a"], 4, 14, "work begun after the stop took effect");

        // b has not begun: its load, though it goes first, does not keep the crane from the work in hand
        var b = Task("b", 10).By("crew").Loads("crane", 1, 6); b.Loads[0].Priority = "9";
        c = WithCrane(1, Task("a", 10).By("crew").Loads("crane", 5, 1.5), b);
        c.ResourceTeams.Find(t => t.Id == "crane").RequestOrder = "|-priority";
        var r = Play(c, (s, k) => Shift(s, k, 0.5));
        Is(r["a"], 0, 11.5, "the work in hand"); Near(r["b"].Loads[0].Began, 60, "the other waits for the station");

        // a crew taken from the work in hand and back during the stop: its load was not served meanwhile, and is then
        var urgent = Task("urgent", 3).By("crew"); urgent.NotBefore = 1; urgent.ProcessBy.Priority = "9"; urgent.ProcessBy.Preemption = PreemptMode.Resume;
        var low = Task("a", 10).By("crew").Loads("crane", 5, 3); low.ProcessBy.Preemption = PreemptMode.Resume;
        r = Play(WithCrane(1, low, urgent), (s, k) => Shift(s, k, 2));
        Check(!double.IsNaN(r["a"].Ended) && r["a"].Loads[0].Brought == 5, "it ends");
    }

    static void LoadTakenOverWhileStopped()
    {
        var a = Task("a", 10).By("crew").Loads("crane", 1, 4); a.ProcessBy.Preemption = PreemptMode.Resume;
        var site = Build(WithCrane(2, a), out var clock, out var factory);
        factory.StartModel();
        clock.AdvanceClock(1);
        var stop = site.Stop(new StopRequest(ElementState.STOPPED));
        factory.Teams["crane"].Members.First(m => m.CurrentTask != null).Stop(new StopRequest(ElementState.STOPPED));
        clock.AdvanceClock(30);
        var load = site.TaskRecords.Single().Loads[0];
        Check(load.Brought == 1, "brought while the station stands"); Near(load.Ends, 4, "with what was left of it");
        site.Resume(stop);
        clock.AdvanceClock(100);
        Is(site.TaskRecords.Single(), 0, 40, "its work after the stop");
    }

    static void CrewsThatHoldTheCrane()
    {
        List<string> Warned(SimulationConfig c) { Build(c, out var clock, out _); return clock.Context.ModelWarnings.Where(w => w.Contains("'crane'")).ToList(); }
        // enough members for each task, and each keeps the one that the other waits for
        var each = WithCrane(2, Task("a", 10).By("crane").Loads("crane", 2, 1), Task("b", 10).By("crane").Loads("crane", 2, 1));
        Check(Warned(each).Any(w => w.Contains("'a', 'b'") && w.Contains("for ever")), "crews of the tasks");
        // the crew of the station, for a task without one of its own
        var station = WithCrane(1, Task("a", 10).Loads("crane", 2, 1));
        station.Elements.Find(e => e.Id == "site").Set("processBy.team", "crane");
        var told = Warned(station);
        Check(told.Any(w => w.Contains("2 members")) && told.Any(w => w.Contains("for ever")), "the crew of the station: " + string.Join(" | ", told));
        Check(Warned(WithCrane(1, Task("a", 10).By("crew").Loads("crane", 2, 1))).Count == 0, "a team of their own");
    }

    static void LoadsInTheLogic()
    {
        var first = Task("a", 4).By("crew").Loads("crane", 1, 1); first.ProcessBy.Priority = "5"; first.ProcessBy.Preemption = PreemptMode.Resume;
        var own = Task("c", 4).Loads("crane", 1, 1); own.Loads[0].Priority = "7";
        var c = WithCrane(1, first, Task("b", 10).Loads("crane", 1, 3), own);
        c.ResourceTeams.Find(t => t.Id == "crane").RequestOrder = "|-priority";
        c.Elements.Find(e => e.Id == "site").Set("processBy.priority", "3");
        var logic = SimuLean.Logic.ModelLogic.Of(c).Find("Site", "element");
        string Priority(int task) => logic.Sites.Single(s => s.Key == $"tasks[{task}].loads[0].priority").Value;
        Check(Priority(0) == "5" && Priority(1) == "3" && Priority(2) == "7", $"the task's, the station's, its own: {Priority(0)} {Priority(1)} {Priority(2)}");
        string told = string.Join(" | ", logic.Decisions.Select(d => d.Text));
        Check(told.Contains("preemptable by Site (tasks[0].loads[0])"), "the preemption is the task's: " + told);
    }

    static void LoadsWrittenInCode()
    {
        AssemblyStation Written(AssemblyLoadSpec load, SimClock clock)
        {
            var station = new AssemblyStation("Site", clock, new List<AssemblyTaskSpec> { new AssemblyTaskSpec { Id = "a", Duration = new ConstantRandomProcess(10), Loads = new List<AssemblyLoadSpec> { load } } }, 1);
            GeneralLink.CreateLink(new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "in", clock), new List<Element> { station });
            GeneralLink.CreateLink(station, new List<Element> { new Sink("out", clock) });
            return station;
        }
        StationResources Crane(SimClock clock)
        {
            var d = new ResourceDispatcher("crane", clock);
            d.Add(new TaskExecutor("crane1", clock));
            return new StationResources(d);
        }
        var k = new SimClock(1);
        Throws(() => Written(new AssemblyLoadSpec { Count = 2, Resources = Crane(k) }, k), "no time", "task 'a'", "without a time");
        Throws(() => Written(new AssemblyLoadSpec { Count = 2, Time = new ConstantRandomProcess(1) }, k).Start(), "nobody", "task 'a'", "without who brings them");
        // who brings them needs no more than the time
        var crane = Crane(k);
        var site = Written(new AssemblyLoadSpec { Count = 5, Time = new ConstantRandomProcess(3), Resources = crane }, k);
        site.Start(); crane.Dispatcher.Members[0].Start(); crane.Dispatcher.Start();
        site.Receive(new Item(0));
        k.AdvanceClock(100);
        Is(site.TaskRecords.Single(), 0, 17, "a station written in code");
    }

    static void LoadsFromATable()
    {
        var t = AssemblyTaskTable.Read(Table("task,duration,resources,loads,priority\na,10,crew:2,crane:40:0.1; site hoist:3:Triangular~1~2~3,4\nb,5,,,\nc,5,,tower:A:2:1,3"));
        Check(t[0].Loads.Count == 2 && t[0].Loads[0].Team == "crane" && t[0].Loads[0].Count == 40 && t[0].Loads[0].Time.ConstantValue == 0.1 && t[0].Loads[0].Members == 1, "a number");
        Check(t[0].Loads[1].Team == "site hoist" && t[0].Loads[1].Time.StrategyType == "Triangular" && t[0].Loads[1].Time.TriangularMax == 3, "a distribution");
        Check(t[0].Loads[0].Priority == "4" && t[2].Loads[0].Priority == "3" && t[2].ProcessBy == null, "the task's turn, though it has no crew");
        Check(t[1].Loads == null && t[2].Loads[0].Team == "tower:A", "none, and a team with ':' of its own");

        var c = Model(null);
        c.Tables.Add(new DataTableConfig { Name = "plan", Columns = Table("task,duration,after,loads\na,10,,crane:5:3\nb,5,a,").ToColumns() });
        c.Elements.Find(e => e.Id == "site").Set("tasksTable", "plan");
        Team(c, "crane", 1);
        Is(Play(c)["b"], 17, 22, "a model whose tasks are a table");

        // each value of a load is a parameter of the model, and a copy has its own
        var typed = WithCrane(1, Task("a", 10).Loads("crane", 2, 3));
        var copy = typed.Clone();
        copy.Elements.Find(e => e.Id == "site").Set("tasks[0].loads[0].count", 5);
        Is(Play(copy)["a"], 0, 17, "set by its path"); Is(Play(typed)["a"], 0, 13, "the first one stays");

        foreach (string wrong in new[] { "crane", "crane:4", "crane:0:1", "crane:-2:1", "crane:2.5:1", "crane:x:1", ":4:1", "crane:4:-1", "crane:4:", "crane:4:soon" })
            Throws(() => AssemblyTaskTable.Read(Table("task,duration,loads\na,1,\nb,1," + wrong)), wrong, "row 2", "'loads'", wrong);
        Throws(() => AssemblyTaskTable.Read(Table("task,duration,loads\na,1,\n,,crane:1:1")), "loads of no task", "row 2", "'loads'");

        Throws(() => Play(Model(new[] { Task("a", 1).Loads("crane", 1, 1) })), "a team that does not exist", "task 'a'", "'crane'", "does not exist");
        Throws(() => Play(WithCrane(1, Task("a", 1).Loads(" ", 1, 1))), "no team", "task 'a'", "without a team");
        Throws(() => Play(WithCrane(1, Task("a", 1).Loads("crane", 0, 1))), "no loads", "task 'a'", "at least 1");
        var none = Task("a", 1).Loads("crane", 1, 1); none.Loads[0].Members = 0;
        Throws(() => Play(WithCrane(1, none)), "no members", "task 'a'", "at least 1");
        Build(WithCrane(1, Task("a", 1).By("crane").Loads("crane", 1, 1)), out var clock, out _);
        Check(clock.Context.ModelWarnings.Any(w => w.Contains("'crane'") && w.Contains("task 'a'") && w.Contains("2 members")), "its crew holds the only crane");
    }
}
