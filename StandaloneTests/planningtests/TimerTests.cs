using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;

// A time armed for work goes with it: what is over keeps nothing pending, and what still waits is not forgotten.
static partial class Program
{
    static void TimerTests()
    {
        Run("The longest wait goes with its work: given or withdrawn, nothing is left to happen", TestWaitGoesWithItsWork);
        Run("The longest wait of what still waits rings on time, whatever else was given or withdrawn", TestWaitOfTheRestStays);
        Run("The time to be asked again goes with the last work there was to ask for", TestAskAgainGoesWithItsWork);
        Run("The wait for announced work goes with it", TestKeptWaitGoesWithItsWork);
        Run("A run that ends when nothing is left ends at the last delivery, however long the longest wait", TestEndDoesNotDependOnLongestWait);
    }

    // It leaves a task alone until there are two, then gives both.
    static FleetPlan InPairs(FleetSnapshot s) => s.Tasks.Count < 2 ? new FleetPlan() : new OptimalAssignment().Plan(s);

    // It gives nothing until all that waits has waited 20.
    static FleetPlan AfterAWhile(FleetSnapshot s)
    {
        double ready = s.Tasks.Count == 0 ? double.NaN : s.Tasks.Max(t => t.AskedAt) + 20;
        return ready > s.Now + 1e-6 ? new FleetPlan { AskAgainAt = ready } : new OptimalAssignment().Plan(s);
    }

    static void TestWaitGoesWithItsWork()
    {
        foreach (double period in new[] { 0.0, 2.0 })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C");
            var d = Team(clock, new Ask(InPairs), period, 1000, Robot(clock, "V", "A", net), Robot(clock, "W", "C", net));
            int given = 0;
            Schedule(clock, 1, () => d.Request(Move(clock, "A", "B", m => given++)));
            Schedule(clock, 5, () => d.Request(Move(clock, "C", "B", m => given++)));
            clock.AdvanceClock(100);
            Check(given == 2 && d.Planning.ServedOutside == 0, $"period {period}: both given by the plan ({given})");
            Check(clock.PendingEventCount == 0, $"period {period}: nothing pending once both are delivered ({clock.PendingEventCount})");

            clock = new SimClock(1);
            d = Team(clock, new Ask(InPairs), period, 1000, Robot(clock, "V", "A", net));
            var gone = Move(clock, "B", "C");
            Schedule(clock, 1, () => d.Request(gone));
            Schedule(clock, 5, () => d.Cancel(gone));
            clock.AdvanceClock(100);
            Check(clock.PendingEventCount == 0, $"period {period}: nor once it is withdrawn ({clock.PendingEventCount})");
        }
    }

    static void TestWaitOfTheRestStays()
    {
        foreach (double period in new[] { 0.0, 2.0 })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C");
            var d = Team(clock, new Ask(s => new FleetPlan()), period, 50, Robot(clock, "V", "A", net));
            var at = new List<double>();
            var first = Move(clock, "A", "B", m => at.Add(-1));
            Schedule(clock, 2, () => d.Request(first));
            Schedule(clock, 10, () => d.Request(Move(clock, "B", "C", m => at.Add(clock.GetSimulationTime()))));
            Schedule(clock, 20, () => d.Cancel(first));
            clock.AdvanceClock(400);
            Check(string.Join(",", at) == "60", $"period {period}: the second is given 50 after it was asked for ({string.Join(",", at)})");
            Check(clock.PendingEventCount == 0, "nothing left");

            // withdrawn, and other work after it: its own wait counts, not the one before
            clock = new SimClock(1);
            d = Team(clock, new Ask(s => new FleetPlan()), period, 50, Robot(clock, "V", "A", net));
            at.Clear();
            first = Move(clock, "A", "B", m => at.Add(-1));
            Schedule(clock, 2, () => d.Request(first));
            Schedule(clock, 4, () => d.Cancel(first));
            Schedule(clock, 30, () => d.Request(Move(clock, "B", "C", m => at.Add(clock.GetSimulationTime()))));
            clock.AdvanceClock(400);
            Check(string.Join(",", at) == "80", $"period {period}: what comes later waits its own ({string.Join(",", at)})");
        }
    }

    static void TestAskAgainGoesWithItsWork()
    {
        var clock = new SimClock(1);
        var later = new Ask(s => new FleetPlan { AskAgainAt = 500 });
        var d = Team(clock, later, 0, 1000, Robot(clock, "V", "A", Line("A", "B")));
        var gone = Move(clock, "A", "B");
        Schedule(clock, 1, () => d.Request(gone));
        Schedule(clock, 5, () => d.Cancel(gone));
        clock.AdvanceClock(100);
        Check(clock.PendingEventCount == 0, $"withdrawn: nobody is asked at 500 ({clock.PendingEventCount})");

        clock = new SimClock(1);
        later = new Ask(s => new FleetPlan { AskAgainAt = s.Now < 40 ? 40 : double.NaN });
        d = Team(clock, later, 0, 1000, Robot(clock, "V", "A", Line("A", "B")));
        Schedule(clock, 1, () => d.Request(Move(clock, "A", "B")));
        clock.AdvanceClock(100);
        Check(later.Seen.Count == 2 && later.Seen[1].Now == 40, "while it waits, it is asked when it said");
    }

    static void TestKeptWaitGoesWithItsWork()
    {
        var planner = new AskAhead(s => StationFirst(s, 900));
        var run = RunExample(Example("Constant~25"), planner, 600, 100000);
        Check(run.AtStation < 200 && run.AtRack < 400, $"both collected ({run.AtStation}, {run.AtRack})");
        Check(run.Clock.PendingEventCount == 0, $"nothing pending once the work it was kept for is done ({run.Clock.PendingEventCount})");
    }

    static void TestEndDoesNotDependOnLongestWait()
    {
        double End(double longestWait)
        {
            var c = Shop(3, true);
            c.StopWhenEmpty = true;
            c.MaxSimulationTime = 1e6;
            var f = Build(c, out var clock, g => { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(AfterAWhile), null, longestWait); });
            clock.AdvanceClock(c.MaxSimulationTime);
            Check(clock.IsStopped, "it ends by itself");
            var sink = f.GetAllElements()["sink"];
            return clock.StopTime - sink.StatsCollector.LastEntryTime;
        }
        foreach (double wait in new[] { 3000.0, 30000.0 }) Check(End(wait) < 60, $"longest wait {wait}: the run ends with its last delivery ({End(wait)} after it)");
    }
}
