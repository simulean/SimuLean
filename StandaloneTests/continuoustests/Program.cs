// The Continuous module's engine (Assets/SimuLean.Continuous/Engine) against answers worked out by hand: fill and drain
// times, a tank between a source and a sink, two tanks in series with a stop, the split and merge modes, a unit's
// yield and second output, an AfterCurrent stop that drains first, a loop with no way out refused naming it, the run monitor with
// material flowing and no event pending, the conservation of every element over the reference models; the hybrid
// elements (items poured into a tank at a rate or at once and held back for room, batches made from flow, containers
// filled), the flow signals (thresholds with their band, full, empty, rate changes) and the reactions that control flow
// (SetRate, SetFractions, Bypass) with their build errors; grades — the transition time and off-spec quantity of a mixed
// tank against its closed forms (constant level, filling, draining), plug flow in a tank and a unit's hold-up, the grade
// handed over between items and flow, a recipe's own grade, the consumables of a unit, a network without grades unchanged;
// solver version 2 (the linear programme) — every acyclic test again with it forced (version 1 is its oracle), recycles
// (rates, a mixed tank on its own loop against the closed form, signals, SetRate / SetFractions / Bypass), priorities and
// shared capacities (on loops too, and with a use per unit), the errors of a loop that cannot be solved.
// Run: dotnet run  (from StandaloneTests/continuoustests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Continuous;
using SimuLean.Headless;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Signals;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-6)
        => Check(Math.Abs(actual - expected) <= tol * Math.Max(1, Math.Abs(expected)), $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("Discovery: the module and its nine element types are registered", TestDiscovery);
        Run("Fill: a tank fills at the exact instant, then holds its source back", TestFill);
        Run("Drain: a tank empties at the exact instant; its level statistics are exact", TestDrain);
        Run("A tank between a source and a slower sink fills, then passes the sink's rate", TestBetween);
        Run("Two tanks in series with a stop of the unit between them", TestSeriesWithStop);
        Run("Split: fixed fractions are held back by the scarcest branch; priority fills in order", TestSplit);
        Run("Merge: ratio, free (in proportion) and priority", TestMerge);
        Run("A unit's yield and second output", TestStation);
        Run("AfterCurrent drains a unit's hold-up before the stop takes effect (a holder with no output stops at once); after it, the hold-up fills first", TestDrainFirst);
        Run("Shape: a loop with no way out is refused naming it; too many inputs or outputs are refused", TestShape);
        Run("A tank with no max outflow feeding a tank with no max inflow is warned about, naming both; the results do not change", TestUnlimitedTankToTank);
        Run("Conservation: a tank with no max outflow into a tank with no max inflow moves what it holds, no more", TestTankToTankConserves);
        Run("Run monitor: material flowing with no event pending is activity; the run ends empty when all is drained", TestRunMonitor);
        Run("Reference models: every element conserves its material; built from JSON they give the same results", TestReferenceModels);
        Run("Discharge at a rate: one item at a time, admitted only when the tank has room for all of it", TestDischargeAtRate);
        Run("Discharge at once: a level jump; the next item waits for the room", TestDischargeAtOnce);
        Run("Discharge: a stop pauses the pour; AfterCurrent lets it finish the item in hand", TestDischargeStops);
        Run("FlowBatcher: a batch every batch size; blocked while its item cannot leave, holding its inflow back", TestBatcher);
        Run("FlowFiller: fills each container to its capacity (what it held counts); a stop pauses; AfterCurrent finishes the item", TestFiller);
        Run("Signals: a threshold's band, full and empty, rate changes; nothing raised by the initial level", TestSignals);
        Run("Reactions: level-band control with SetRate", TestSetRateBand);
        Run("A reaction that names a threshold its tank does not have is warned about, with the names there are", TestUnknownThresholdWarned);
        Run("A yield above 1 is told by the build; one up to 1 is not", TestYieldAboveOne);
        Run("Reactions: SetFractions and Bypass", TestFractionsAndBypass);
        Run("Reactions and thresholds: build errors name the reaction, the element and why", TestControlBuildErrors);
        Run("The batch line: batches into a continuous line, level-band control, blow held for room", TestBatchLine);
        Run("Grades: a mixed tank at a constant level — transition time and off-spec quantity of the closed form", TestMixedConstantLevel);
        Run("Grades: a mixed tank filling and draining — the power law of the volume ratio", TestMixedVaryingLevel);
        Run("Grades: plug flow in a tank and in a unit's hold-up — the grade changes at the exact instant", TestFifo);
        Run("Grades: a source's campaign, a recipe's own grade, a merge judged by its tolerance", TestCampaignAndMerge);
        Run("Grades: handed over from items to flow (Discharge) and from flow to items (FlowBatcher, FlowFiller)", TestGradeHandOver);
        Run("Consumables: a unit's consumption per unit in; a network without grades reports no grade statistics", TestConsumablesAndUngraded);
        Run("Grades: build errors name the element and why", TestGradeBuildErrors);
        Run("Version 2: the reference models give version 1's results with the linear programme", TestOracleReferenceModels);
        Run("Recycles: rates round a loop, a tank on it, the network uses the linear programme", TestRecycleRates);
        Run("Recycles: a mixed tank on its own loop follows the closed form with the external feed; a loop without holders passes its blend", TestRecycleGrades);
        Run("Recycles: signals and SetRate / SetFractions / Bypass on a loop", TestRecycleControl);
        Run("Priorities and shared capacities: the higher first; without priorities in proportion", TestPriorityAndSharedCapacity);
        Run("Priorities and shared capacities on loops: nothing circulates for a priority or a share", TestLoopPriorityAndGroups);
        Run("Shared capacities with a use per unit: the weighted sum within the max rate", TestGroupUse);
        Run("Version 2 errors: unlimited flow round a loop, a shared capacity without one max rate", TestLoopErrors);
        Run("The recycle reference model: screening loop, level band, shared steam with a priority", TestRecycleModel);

        // the oracle: every acyclic test again, solved by the linear programme — the answers are version 1's
        FlowNetwork.DefaultSolver = FlowSolver.LinearProgramme;
        try
        {
            Console.WriteLine("\n== the same tests with the linear programme (version 2)");
            Run("[v2] Fill", TestFill);
            Run("[v2] Drain", TestDrain);
            Run("[v2] Between", TestBetween);
            Run("[v2] Two tanks in series with a stop", TestSeriesWithStop);
            Run("[v2] Split", TestSplit);
            Run("[v2] Merge", TestMerge);
            Run("[v2] Station", TestStation);
            Run("[v2] AfterCurrent drains first", TestDrainFirst);
            Run("[v2] Conservation, tank to tank", TestTankToTankConserves);
            Run("[v2] Run monitor", TestRunMonitor);
            Run("[v2] Reference models", TestReferenceModels);
            Run("[v2] Discharge at a rate", TestDischargeAtRate);
            Run("[v2] Discharge at once", TestDischargeAtOnce);
            Run("[v2] Discharge stops", TestDischargeStops);
            Run("[v2] FlowBatcher", TestBatcher);
            Run("[v2] FlowFiller", TestFiller);
            Run("[v2] Signals", TestSignals);
            Run("[v2] SetRate band", TestSetRateBand);
            Run("[v2] SetFractions and Bypass", TestFractionsAndBypass);
            Run("[v2] The batch line", TestBatchLine);
            Run("[v2] Mixed, constant level", TestMixedConstantLevel);
            Run("[v2] Mixed, varying level", TestMixedVaryingLevel);
            Run("[v2] Plug flow", TestFifo);
            Run("[v2] Campaign and merge", TestCampaignAndMerge);
            Run("[v2] Grade hand-over", TestGradeHandOver);
            Run("[v2] Consumables", TestConsumablesAndUngraded);
        }
        finally { FlowNetwork.DefaultSolver = FlowSolver.Auto; }
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    static Dictionary<string, double> Metrics(FlowElement e)
    {
        var d = new Dictionary<string, double>();
        e.ReportMetrics((n, v) => d[n] = v);
        return d;
    }

    static void StartAll(params Element[] elements) { foreach (var e in elements) e.Start(); }

    static void TestDiscovery()
    {
        Check(EngineModules.All.Any(m => m is ContinuousModule), "the module is found");
        foreach (string t in new[] { "FlowSource", "FlowSink", "Tank", "FlowStation", "FlowSplit", "FlowMerge", "Discharge", "FlowBatcher", "FlowFiller" })
            Check(ElementHandlerRegistry.CreateDefault().TryGetHandler(t, out _) && ElementSettings.TypeFor(t) != null, t + " registered");
    }

    static void TestFill()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var tank = new Tank("tank", clock) { Capacity = 100 };
        FlowNetwork.Of(clock).Connect(src, tank);
        StartAll(src, tank);
        clock.AdvanceClock(10);
        Near(tank.Content, 100, "full at t = 10");
        Check(tank.CurrentState == FlowStates.FULL, "FULL at 10 (" + tank.CurrentState + ")");
        clock.AdvanceClock(20);
        Near(tank.Content, 100, "still 100 at 20");
        Check(src.CurrentState == ElementState.BLOCKED && src.OutRate == 0, "the source is held back");
        var m = Metrics(tank);
        Near(m[FlowMetrics.TimeFull], 10, "time full");
        Near(m[FlowMetrics.FlowIn], 100, "flow in");
        Near(m[FlowMetrics.LevelAvg], (50 * 10 + 100 * 10) / 20.0, "mean level (trapezoid)");
        Near(Metrics(src)[FlowMetrics.RateUtilisation], 5.0 / 10, "source utilisation");
    }

    static void TestDrain()
    {
        var clock = new SimClock(1);
        var tank = new Tank("tank", clock) { Capacity = 100, InitialLevel = 100 };
        var sink = new FlowSink("sink", clock) { MaxRate = 20 };
        FlowNetwork.Of(clock).Connect(tank, sink);
        StartAll(tank, sink);
        clock.AdvanceClock(5);
        Near(tank.Content, 0, "empty at t = 5");
        clock.AdvanceClock(20);
        Check(tank.CurrentState == FlowStates.EMPTY && sink.CurrentState == ElementState.STARVED, "EMPTY, sink STARVED");
        var m = Metrics(tank);
        Near(m[FlowMetrics.TimeEmpty], 15, "time empty");
        Near(m[FlowMetrics.LevelAvg], 100 * 5 / 2.0 / 20, "mean level");
        Near(m[FlowMetrics.LevelMax], 100, "max level");
        Near(m[FlowMetrics.LevelMin], 0, "min level");
        Near(Metrics(sink)[FlowMetrics.FlowIn], 100, "the sink took 100");
    }

    static void TestBetween()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var tank = new Tank("tank", clock) { Capacity = 100 };
        var sink = new FlowSink("sink", clock) { MaxRate = 4 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, tank); net.Connect(tank, sink);
        StartAll(src, tank, sink);
        clock.AdvanceClock(100 / 6.0);
        Near(tank.Content, 100, "full at 100 / 6");
        clock.AdvanceClock(30);
        Near(src.OutRate, 4, "the source passes the sink's rate once full");
        Near(Metrics(src)[FlowMetrics.FlowOut], 10 * 100 / 6.0 + 4 * (30 - 100 / 6.0), "the source's output");
    }

    static void TestSeriesWithStop()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var t1 = new Tank("t1", clock) { Capacity = 50 };
        var unit = new FlowStation("unit", clock) { MaxRate = 8 };
        var t2 = new Tank("t2", clock) { Capacity = 1000 };
        var sink = new FlowSink("sink", clock) { MaxRate = 5 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, t1); net.Connect(t1, unit); net.Connect(unit, t2); net.Connect(t2, sink);
        StartAll(src, t1, unit, t2, sink);
        StopToken token = null;
        clock.Schedule(() => token = unit.Stop(new StopRequest(ElementState.STOPPED)), 2);
        clock.Schedule(() => unit.Resume(token), 5);
        clock.AdvanceClock(4);
        // t1: +2/time for 2, then +10/time from 2 to 4 → 4 + 20 = 24
        Near(t1.Content, 24, "t1 at 4 (unit stopped)");
        Check(unit.CurrentState == ElementState.STOPPED, "the unit shows STOPPED");
        // t2: +3/time for 2, then −5/time: 6 − 10 → empties at 3.2
        Near(t2.Content, 0, "t2 ran empty during the stop");
        clock.AdvanceClock(10);
        // t1 from 5: 34 + 2/time → 44 at 10; t2 from 5: +3/time → 15 at 10
        Near(t1.Content, 44, "t1 at 10");
        Near(t2.Content, 15, "t2 at 10");
        Near(Metrics(src)[FlowMetrics.FlowOut], 100, "the source never held back");
        double total = t1.Content + t2.Content + Metrics(sink)[FlowMetrics.FlowIn];
        Near(total, 100, "conservation: the tanks and the sink hold all the source sent");
    }

    static void TestSplit()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var split = new FlowSplit("split", clock) { Fractions = new[] { 0.25, 0.75 } };
        var a = new FlowSink("a", clock) { MaxRate = 100 };
        var b = new FlowSink("b", clock) { MaxRate = 3 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, split); net.Connect(split, a); net.Connect(split, b);
        StartAll(src, split, a, b);
        clock.AdvanceClock(1);
        Near(b.InRate, 3, "the scarce branch at its limit");
        Near(a.InRate, 1, "the other held to its fraction");
        Near(src.OutRate, 4, "the source held back to 3 / 0.75");

        var c2 = new SimClock(1);
        var s2 = new FlowSource("src", c2) { MaxRate = 10 };
        var p = new FlowSplit("p", c2) { Mode = SplitMode.Priority };
        var first = new FlowSink("first", c2) { MaxRate = 4 };
        var over = new FlowSink("over", c2) { MaxRate = 100 };
        var n2 = FlowNetwork.Of(c2);
        n2.Connect(s2, p); n2.Connect(p, first); n2.Connect(p, over);
        StartAll(s2, p, first, over);
        c2.AdvanceClock(1);
        Near(first.InRate, 4, "priority: the first output takes what it can");
        Near(over.InRate, 6, "priority: the rest overflows");
    }

    static (FlowMerge merge, FlowSource a, FlowSource b, FlowSink sink) MergeOf(MergeMode mode, double ra, double rb, double sinkRate, double[] ratios = null)
    {
        var clock = new SimClock(1);
        var a = new FlowSource("a", clock) { MaxRate = ra };
        var b = new FlowSource("b", clock) { MaxRate = rb };
        var m = new FlowMerge("m", clock) { Mode = mode, Ratios = ratios };
        var sink = new FlowSink("sink", clock) { MaxRate = sinkRate };
        var net = FlowNetwork.Of(clock);
        net.Connect(a, m); net.Connect(b, m); net.Connect(m, sink);
        StartAll(a, b, m, sink);
        clock.AdvanceClock(1);
        return (m, a, b, sink);
    }

    static void TestMerge()
    {
        var r = MergeOf(MergeMode.Ratio, 2, 10, 100, new[] { 1.0, 3.0 });
        Near(r.a.OutRate, 2, "ratio: the scarce input at its rate");
        Near(r.b.OutRate, 6, "ratio: the other held to 3 : 1");
        Near(r.sink.InRate, 8, "ratio: the total");
        var f = MergeOf(MergeMode.Free, 4, 8, 6);
        // in proportion to what each brings, each counted up to what the outlet takes (4 and min(8, 6)): 6 × 4/10, 6 × 6/10
        Near(f.a.OutRate, 2.4, "free: held back in proportion (a)");
        Near(f.b.OutRate, 3.6, "free: held back in proportion (b)");
        var p = MergeOf(MergeMode.Priority, 4, 8, 6);
        Near(p.a.OutRate, 4, "priority: the first input whole");
        Near(p.b.OutRate, 2, "priority: the second takes the room left");
    }

    static void TestStation()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var unit = new FlowStation("unit", clock) { MaxRate = 20, Yield = 0.8, SecondFraction = 0.25 };
        var main = new FlowSink("main", clock) { MaxRate = 100 };
        var rej = new FlowSink("rej", clock) { MaxRate = 100 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, unit); net.Connect(unit, main); net.Connect(unit, rej);
        StartAll(src, unit, main, rej);
        clock.AdvanceClock(1);
        Near(main.InRate, 6, "main output = 10 × 0.8 × 0.75");
        Near(rej.InRate, 2, "second output = 10 × 0.8 × 0.25");
        // the second output limited: the whole unit is held back
        var c2 = new SimClock(1);
        var s2 = new FlowSource("src", c2) { MaxRate = 10 };
        var u2 = new FlowStation("unit", c2) { MaxRate = 20, Yield = 0.8, SecondFraction = 0.25 };
        var m2 = new FlowSink("main", c2) { MaxRate = 100 };
        var r2 = new FlowSink("rej", c2) { MaxRate = 1 };
        var n2 = FlowNetwork.Of(c2);
        n2.Connect(s2, u2); n2.Connect(u2, m2); n2.Connect(u2, r2);
        StartAll(s2, u2, m2, r2);
        c2.AdvanceClock(1);
        Near(s2.OutRate, 5, "held back to 1 / (0.8 × 0.25)");
    }

    static void TestDrainFirst()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var unit = new FlowStation("unit", clock) { MaxRate = 10, HoldUp = 5 };
        var sink = new FlowSink("sink", clock) { MaxRate = 100 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, unit); net.Connect(unit, sink);
        StartAll(src, unit, sink);
        StopToken token = null;
        clock.Schedule(() => token = unit.Stop(new StopRequest(ElementState.STOPPED, StopMode.AfterCurrent)), 1);
        clock.AdvanceClock(1.2);
        Near(src.OutRate, 0, "the inlet closed while draining");
        Near(sink.InRate, 10, "the outlet runs while draining");
        Check(!token.IsEffective, "the stop waits for the drain");
        clock.AdvanceClock(2);
        Check(token.IsEffective && Math.Abs(token.EffectiveStart - 1.5) < 1e-9, $"effective when drained, at 1.5 ({token.EffectiveStart})");
        Near(unit.Content, 0, "drained");
        clock.Schedule(() => unit.Resume(token), 1);   // at 3
        clock.AdvanceClock(3.25);
        Near(unit.Content, 2.5, "filling its hold-up again");
        Near(sink.InRate, 0, "nothing leaves while the hold-up fills");
        clock.AdvanceClock(4);
        Near(sink.InRate, 10, "displacement again once filled (at 3.5)");
        Near(Metrics(sink)[FlowMetrics.FlowIn], 10 * 1 + 5 + 10 * 0.5, "the sink's total");

        // a holder with no output has nothing to drain to: it keeps its content and the stop takes effect at once
        var c2 = new SimClock(1);
        var feed = new FlowSource("feed", c2) { MaxRate = 2 };
        var store = new Tank("store", c2) { Capacity = 100 };
        FlowNetwork.Of(c2).Connect(feed, store);
        StartAll(feed, store);
        StopToken t2 = null;
        c2.Schedule(() => t2 = store.Stop(new StopRequest(ElementState.STOPPED, StopMode.AfterCurrent)), 1);
        c2.AdvanceClock(2);
        Check(t2.IsEffective && Math.Abs(t2.EffectiveStart - 1) < 1e-9, $"a terminal tank stops at once ({t2.EffectiveStart})");
        Near(store.Content, 2, "it keeps what it holds");
        Near(feed.OutRate, 0, "its inlet is closed");
    }

    static void TestShape()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 1 };
        var m = new FlowMerge("m", clock);
        var a = new FlowStation("a", clock) { MaxRate = 1 };
        var s = new FlowSplit("s", clock);
        var sink = new FlowSink("sink", clock) { MaxRate = 1 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, m); net.Connect(m, a); net.Connect(a, s); net.Connect(s, m);
        string msg = null;
        try { src.Start(); } catch (FormatException e) { msg = e.Message; }
        Check(msg != null && msg.Contains("no way out") && msg.Contains("'m'") && msg.Contains("'a'") && msg.Contains("'s'") && !msg.Contains("'src'"),
              "a loop with no way out is named: " + msg);
        net.Connect(s, sink);
        msg = null;
        try { StartAll(src, m, a, s, sink); } catch (FormatException e) { msg = e.Message; }
        Check(msg == null && net.HasLoops && net.UsesLinearProgramme, "with a way out the loop is legal and solved by the linear programme: " + msg);

        var c2 = new SimClock(1);
        var x = new FlowSource("x", c2) { MaxRate = 1 };
        var y = new FlowSource("y", c2) { MaxRate = 1 };
        var t = new Tank("t", c2) { Capacity = 1 };
        FlowNetwork.Of(c2).Connect(x, t); FlowNetwork.Of(c2).Connect(y, t);
        msg = null;
        try { t.Start(); } catch (FormatException e) { msg = e.Message; }
        Check(msg != null && msg.Contains("'t'") && msg.Contains("FlowMerge"), "two inputs to a tank refused: " + msg);
    }

    static void TestUnlimitedTankToTank()
    {
        // (a's max out, b's max in) → warned?
        foreach (var (maxOut, maxIn, warned) in new[] { (0.0, 0.0, true), (2.0, 0.0, false), (0.0, 2.0, false) })
        {
            var clock = new SimClock(1);
            var src = new FlowSource("src", clock) { MaxRate = 1 };
            var a = new Tank("a", clock) { Capacity = 10, InitialLevel = 4, MaxOut = maxOut };
            var b = new Tank("b", clock) { Capacity = 10, MaxIn = maxIn };
            var sink = new FlowSink("sink", clock) { MaxRate = 1 };
            var net = FlowNetwork.Of(clock);
            net.Connect(src, a); net.Connect(a, b); net.Connect(b, sink);
            var logged = new List<string>();
            var old = SimLog.WarningSink;
            SimLog.WarningSink = w => logged.Add(w);
            try { StartAll(src, a, b, sink); clock.AdvanceClock(1); }
            finally { SimLog.WarningSink = old; }
            var mine = clock.Context.ModelWarnings.Where(w => w.Contains("no max outflow")).ToList();
            Check(warned ? mine.Count == 1 && mine[0].Contains("'a'") && mine[0].Contains("'b'") : mine.Count == 0,
                  $"max out {maxOut}, max in {maxIn}: {(warned ? "one warning naming both tanks" : "no warning")} ({string.Join(" | ", mine)})");
            Check(logged.Count == mine.Count, "the model warning is also logged (SimLog)");
            if (warned) Near(a.Content, 0, "the warning changes nothing: a emptied into b at once");
        }

        // a tank into a sink or a unit is not a tank-to-tank transfer
        var c2 = new SimClock(1);
        var t = new Tank("t", c2) { Capacity = 10, InitialLevel = 1 };
        var s2 = new FlowSink("s2", c2) { MaxRate = 1 };
        FlowNetwork.Of(c2).Connect(t, s2);
        var old2 = SimLog.WarningSink;
        SimLog.WarningSink = _ => { };
        try { StartAll(t, s2); } finally { SimLog.WarningSink = old2; }
        Check(c2.Context.ModelWarnings.Count == 0, "a tank into a sink is not warned about");
    }

    // ── conservation: what came in = what went out + what is held ───

    // Watches a network: after every solve and when asked, each element's balance (in − out / yield − Δcontent, a source's
    // output created, a sink's input removed), every connection's two ends (Σ flow_out of the elements with flow outputs =
    // Σ flow_in of those with flow inputs) and, in a graded network, each element's throughput split by grade (Σ grade:g +
    // off-spec + what carries no grade = the throughput).
    sealed class Conservation
    {
        readonly List<FlowElement> elements;
        readonly Dictionary<FlowElement, double> content0;
        readonly string what;
        readonly double scale;
        public int Solves, Failures;
        public string First;

        public Conservation(IEnumerable<FlowElement> elements, string what, double scale = 1)
        {
            this.elements = elements.ToList();
            this.what = what;
            this.scale = scale;
            content0 = this.elements.ToDictionary(e => e, e => e.Content);
            this.elements[0].Network.Solved += () => { Solves++; Verify(); };
        }

        void Fail(string msg) { Failures++; First ??= msg; }

        public void Verify()
        {
            double tol = 1e-7 * Math.Max(1, scale);
            double edgeOut = 0, edgeIn = 0;
            foreach (var e in elements)
            {
                var m = Metrics(e);
                double yield = e is FlowStation s ? s.Yield : 1;
                double created = e is FlowSource ? m[FlowMetrics.FlowOut] : 0;
                double removed = e is FlowSink ? m[FlowMetrics.FlowIn] : 0;
                double balance = m[FlowMetrics.FlowIn] + created - m[FlowMetrics.FlowOut] / yield - removed - (e.Content - content0[e]);
                if (Math.Abs(balance) > tol)
                    Fail($"{what}: '{e.Name}' in − out − Δcontent = {balance:G6} (in {m[FlowMetrics.FlowIn]:G6}, out {m[FlowMetrics.FlowOut]:G6}, content {content0[e]:G6} → {e.Content:G6}) after solve {Solves}");
                if (e.Outputs.Count > 0) edgeOut += m[FlowMetrics.FlowOut];
                if (e.Inputs.Count > 0) edgeIn += m[FlowMetrics.FlowIn];
                if (!e.Network.Graded) continue;
                double throughput = e is FlowSink || e is FlowBatcher || e is FlowFiller ? m[FlowMetrics.FlowIn] : m[FlowMetrics.FlowOut];
                double byGrade = m.Where(kv => kv.Key.StartsWith(FlowMetrics.GradePrefix)).Sum(kv => kv.Value) + m[FlowMetrics.OffSpecQuantity]
                               + e.UngradedThroughputNow;
                if (Math.Abs(byGrade - throughput) > tol)
                    Fail($"{what}: '{e.Name}' Σ grades + off-spec + no grade = {byGrade:G6}, throughput {throughput:G6} after solve {Solves}");
            }
            if (Math.Abs(edgeOut - edgeIn) > tol)
                Fail($"{what}: Σ flow_out into connections {edgeOut:G6} ≠ Σ flow_in from them {edgeIn:G6} after solve {Solves}");
        }

        public void Report() { Verify(); Check(Failures == 0, $"{what} conserves material at every solve ({Solves}) and at the end" + (First != null ? $" — {Failures} failure(s), first: {First}" : "")); }
    }

    static void TestTankToTankConserves()
    {
        // the case found: source → a (capacity 4) → b → sink, nothing limiting the flow between the tanks
        {
            var clock = new SimClock(1);
            var src = new FlowSource("src", clock) { MaxRate = 1 };
            var a = new Tank("a", clock) { Capacity = 4, InitialLevel = 4 };
            var b = new Tank("b", clock) { Capacity = 10 };
            var sink = new FlowSink("sink", clock) { MaxRate = 1 };
            var net = FlowNetwork.Of(clock);
            net.Connect(src, a); net.Connect(a, b); net.Connect(b, sink);
            var old = SimLog.WarningSink; SimLog.WarningSink = _ => { };
            try
            {
                StartAll(src, a, b, sink);
                var c = new Conservation(new FlowElement[] { src, a, b, sink }, "a → b", scale: 10);
                clock.AdvanceClock(1);
                Near(a.Content + b.Content, 4, "the tanks hold the 4 they started with (1 in, 1 out)");
                Near(b.Content, 4, "b holds what a held: a emptied into it at once");
                Near(a.Content, 0, "a passes on what it is fed");
                Near(Metrics(a)[FlowMetrics.FlowOut], 5, "a sent its 4 and the 1 it was fed");
                Near(Metrics(b)[FlowMetrics.FlowIn], 5, "b took a's 4 and the 1 after");
                clock.AdvanceClock(10);
                Near(b.Content, 4, "b steady at 4 (1 in, 1 out)");
                c.Report();
            }
            finally { SimLog.WarningSink = old; }
        }

        // a longer chain: a (4) → b (3, capacity 10) → c (capacity 5): c fills, b keeps the rest, a empties
        Quiet(() =>
        {
            var clock = new SimClock(1);
            var src = new FlowSource("src", clock) { MaxRate = 1 };
            var a = new Tank("a", clock) { Capacity = 4, InitialLevel = 4 };
            var b = new Tank("b", clock) { Capacity = 10, InitialLevel = 3 };
            var t = new Tank("c", clock) { Capacity = 5 };
            var sink = new FlowSink("sink", clock) { MaxRate = 1 };
            var net = FlowNetwork.Of(clock);
            net.Connect(src, a); net.Connect(a, b); net.Connect(b, t); net.Connect(t, sink);
            StartAll(src, a, b, t, sink);
            var c = new Conservation(new FlowElement[] { src, a, b, t, sink }, "a → b → c", scale: 10);
            clock.AdvanceClock(2);
            Near(t.Content, 5, "c full");
            Near(a.Content + b.Content, 2, "a and b keep the 2 that did not fit");
            Near(a.Content, 0, "a emptied (each tank gives what it can)");
            Check(t.CurrentState == FlowStates.FULL, "c FULL, passing the sink's rate (" + t.CurrentState + ")");
            c.Report();
        });

        // through a unit: with its max rate it sets the transfer's rate; bypassed, it passes the transfer at once
        foreach (bool bypass in new[] { false, true })
            Quiet(() =>
            {
                var clock = new SimClock(1);
                var a = new Tank("a", clock) { Capacity = 10, InitialLevel = 6 };
                var unit = new FlowStation("unit", clock) { MaxRate = 2, Bypass = bypass };
                var b = new Tank("b", clock) { Capacity = 4 };
                var sink = new FlowSink("sink", clock) { MaxRate = 1 };
                var net = FlowNetwork.Of(clock);
                net.Connect(a, unit); net.Connect(unit, b); net.Connect(b, sink);
                StartAll(a, unit, b, sink);
                var c = new Conservation(new FlowElement[] { a, unit, b, sink }, bypass ? "a → bypassed unit → b" : "a → unit → b", scale: 10);
                clock.AdvanceClock(1);
                if (bypass)
                {
                    // 4 at once fill b, then b passes the sink's 1
                    Near(b.Content, 4, "bypassed: b filled at once");
                    Near(a.Content, 1, "bypassed: a gave 4 at once and 1 since");
                }
                else
                {
                    Near(b.Content, 1, "at the unit's rate: b gains 2 − 1");
                    Near(a.Content, 4, "at the unit's rate: a gave 2");
                }
                clock.AdvanceClock(20);
                Near(a.Content + b.Content, 0, "all of a's 6 reached the sink by 20");
                Near(Metrics(sink)[FlowMetrics.FlowIn], 6, "the sink took the 6");
                c.Report();
            });

        // a bypass switched on during the run transfers at once then; a stopped tank, when it resumes
        Quiet(() =>
        {
            var clock = new SimClock(1);
            var src = new FlowSource("src", clock) { MaxRate = 2 };
            var a = new Tank("a", clock) { Capacity = 10 };
            var b = new Tank("b", clock) { Capacity = 3 };
            var sink = new FlowSink("sink", clock) { MaxRate = 1 };
            var net = FlowNetwork.Of(clock);
            net.Connect(src, a); net.Connect(a, b); net.Connect(b, sink);
            StartAll(src, a, b, sink);
            var c = new Conservation(new FlowElement[] { src, a, b, sink }, "a → b, b stopped then resumed", scale: 10);
            StopToken token = null;
            clock.Schedule(() => token = b.Stop(new StopRequest(ElementState.STOPPED)), 1);
            clock.Schedule(() => b.Resume(token), 3);
            clock.AdvanceClock(3 - 1e-9);
            // to 1: a passes 2, b gains 1; stopped 1–3: a holds the source's 4
            Near(a.Content, 4, "a held the source while b was stopped", 1e-6);
            clock.AdvanceClock(3);
            Near(b.Content, 3, "b resumed: a poured into it at once up to its room");
            Near(a.Content, 2, "a keeps what did not fit");
            c.Report();
        });

        // grades: a mixed tank takes the blend of what came at once; a FIFO tank keeps it as a lot behind its own
        foreach (var holding in new[] { Holding.Mixed, Holding.Fifo })
            Quiet(() =>
            {
                var clock = new SimClock(1);
                var a = new Tank("a", clock) { Capacity = 10, InitialLevel = 4, InitialGrade = "X" };
                var b = new Tank("b", clock) { Capacity = 10, InitialLevel = 2, InitialGrade = "Y", Holding = holding };
                var sink = new FlowSink("sink", clock) { MaxRate = 1 };
                var net = FlowNetwork.Of(clock);
                net.Connect(a, b); net.Connect(b, sink);
                StartAll(a, b, sink);
                var c = new Conservation(new FlowElement[] { a, b, sink }, $"graded a → b ({holding})", scale: 10);
                clock.AdvanceClock(10);
                var m = Metrics(sink);
                var ma = Metrics(a);
                Near(ma[FlowMetrics.GradeOf("X")], 4, $"{holding}: a's 4 of X counted as its throughput");
                Near(m[FlowMetrics.FlowIn], 6, $"{holding}: the sink took the 6");
                if (holding == Holding.Fifo)
                {
                    Near(m[FlowMetrics.GradeOf("Y")], 2, "FIFO: b's own 2 of Y first");
                    Near(m[FlowMetrics.GradeOf("X")], 4, "FIFO: then a's 4 of X");
                }
                else
                {
                    Near(m[FlowMetrics.OffSpecQuantity], 6, "mixed: 4 X with 2 Y is off spec (a third Y)");
                    Near(b.ContentBlend.ShareOf("X"), 4 / 6.0, "mixed: b's blend is 4 X to 2 Y");
                }
                c.Report();
            });

        // on a loop (version 2): the transfer at once inside it, then the unit's rate round it
        Quiet(() =>
        {
            var clock = new SimClock(1);
            var src = new FlowSource("src", clock) { MaxRate = 1, Grade = "X" };
            var m = new FlowMerge("m", clock);
            var a = new Tank("a", clock) { Capacity = 10, InitialLevel = 4, InitialGrade = "X" };
            var b = new Tank("b", clock) { Capacity = 10 };
            var unit = new FlowStation("unit", clock) { MaxRate = 2 };
            var sp = new FlowSplit("sp", clock) { Fractions = new[] { 0.5, 0.5 } };
            var sink = new FlowSink("sink", clock) { MaxRate = 10 };
            var net = FlowNetwork.Of(clock);
            net.Connect(src, m); net.Connect(m, a); net.Connect(a, b); net.Connect(b, unit); net.Connect(unit, sp);
            net.Connect(sp, m); net.Connect(sp, sink);
            StartAll(src, m, a, b, unit, sp, sink);
            var all = new FlowElement[] { src, m, a, b, unit, sp, sink };
            var c = new Conservation(all, "a → b on a loop", scale: 10);
            clock.AdvanceClock(0.5);
            Check(net.UsesLinearProgramme && net.HasLoops, "a loop: version 2");
            Near(a.Content, 0, "a emptied into b at once");
            Near(b.Content + a.Content, 4 + 0.5 * 1 - 0.5 * 1, "b holds the 4; the unit takes 2, half comes back, the source brings 1");
            clock.AdvanceClock(30);
            c.Report();
        });

        // a loop that nothing limits fails as before, naming it — a transfer at once does not hide it
        Quiet(() =>
        {
            var clock = new SimClock(1);
            var m = new FlowMerge("m", clock);
            var a = new Tank("a", clock) { Capacity = 10, InitialLevel = 4 };
            var b = new Tank("b", clock) { Capacity = 10 };
            var sp = new FlowSplit("sp", clock) { Mode = SplitMode.Priority };
            var sink = new FlowSink("sink", clock) { MaxRate = 1 };
            var net = FlowNetwork.Of(clock);
            net.Connect(m, a); net.Connect(a, b); net.Connect(b, sp); net.Connect(sp, m); net.Connect(sp, sink);
            StartAll(m, a, b, sp, sink);
            string msg = null;
            try { clock.AdvanceClock(1); } catch (InvalidOperationException ex) { msg = ex.Message; }
            Check(msg != null && msg.Contains("without limit") && msg.Contains("'a'") && msg.Contains("'sp'"), "an unlimited loop is refused naming it: " + msg);
        });
    }

    static void Quiet(Action a)
    {
        var old = SimLog.WarningSink; SimLog.WarningSink = _ => { };
        try { a(); } finally { SimLog.WarningSink = old; }
    }

    static void TestRunMonitor()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000, StopWhenEmpty = true };
        Add(c, "src", "FlowSource", ("maxRate", 50.0), ("quantity", 100.0)).Set("outputs", new List<string> { "tank" });
        Add(c, "tank", "Tank", ("capacity", 200.0)).Set("outputs", new List<string> { "sink" });
        Add(c, "sink", "FlowSink", ("maxRate", 10.0));
        var clock = new SimClock(1);
        var factory = new HeadlessModelFactory(clock, enableLogging: false);
        factory.BuildModel(c);
        factory.StartModel();
        clock.AdvanceClock(c.MaxSimulationTime);
        var run = clock.Context.Run;
        Check(run.EndReason == RunEndReason.Empty, "ended empty (" + run.EndReason + ")");
        Near(run.EndTime, 10, "when the tank ran dry: 100 / 10");
        Near(run.EmptyTime, 10, "the empty time");
    }

    static void TestReferenceModels()
    {
        foreach (var kv in new ContinuousModule().ReferenceModels())
        {
            var clock = new SimClock(kv.Value.Seed);
            var factory = new HeadlessModelFactory(clock, enableLogging: false);
            var built = factory.BuildModel(kv.Value);
            factory.StartModel();
            var flows = built.Values.OfType<FlowElement>().ToList();
            double scale = Math.Max(1, flows.OfType<Tank>().Select(t => t.CapacityQuantity).DefaultIfEmpty(1).Max());
            var watch = new Conservation(flows, kv.Key, scale: scale);
            clock.AdvanceClock(kv.Value.MaxSimulationTime);
            watch.Report();
            foreach (var e in built.Values.OfType<FlowElement>())
            {
                var m = Metrics(e);
                double content0 = e is Tank t ? t.InitialLevel * t.UnitFactor : e is FlowStation st ? st.HoldUp : 0;
                double yield = e is FlowStation s2 ? s2.Yield : 1;
                double source = e is FlowSource ? m[FlowMetrics.FlowOut] : 0;   // a source creates what it sends
                double sink = e is FlowSink ? m[FlowMetrics.FlowIn] : 0;        // a sink removes what it takes
                double balance = m[FlowMetrics.FlowIn] + source - m[FlowMetrics.FlowOut] / yield - sink - (e.Content - content0);
                Near(balance, 0, $"{kv.Key}: {e.Name} conserves (in − out − Δcontent)", 1e-6);
            }
            var a = RunResults.Capture(factory, kv.Key);
            var json = ConfigJson.Deserialize(ConfigJson.Serialize(kv.Value));
            var c2 = new SimClock(json.Seed);
            var f2 = new HeadlessModelFactory(c2, enableLogging: false);
            f2.BuildModel(json);
            f2.StartModel();
            c2.AdvanceClock(json.MaxSimulationTime);
            var b = RunResults.Capture(f2, kv.Key);
            foreach (var o in a.Of(ResultScope.Element))
            {
                var ob = b.Find(ResultScope.Element, o.Id);
                Check(ob != null && o.Metrics.All(x => ob.TryGet(x.Key, out double v) && Math.Abs(v - x.Value) <= 1e-9 * Math.Max(1, Math.Abs(x.Value))),
                      $"{kv.Key}: {o.Name} the same from JSON");
            }
        }
        // the dairy: the silo fills and holds the supply back; the fillers are the bottleneck
        var dairy = ReferenceModelRunner.Run("continuous_dairy", ContinuousReferenceModels.Dairy());
        Check(dairy.Stats["raw_silo"][FlowMetrics.TimeFull] > 0, "the raw-milk silo is full some of the time");
        Check(dairy.Stats["milk_supply"]["state:BLOCKED"] > 0, "the supply is held back some of the time");
        Check(dairy.Stats["pasteuriser"]["state:SCHEDULED_DOWN"] > 0, "the pasteuriser is cleaned in place");
    }

    // ── C2: hybrid elements, signals, reactions ─────────────────────

    static (SimClock clock, HeadlessModelFactory factory, Dictionary<string, Element> built) Build(SimulationConfig c)
    {
        var clock = new SimClock(c.Seed);
        var factory = new HeadlessModelFactory(clock, enableLogging: false);
        var built = factory.BuildModel(c);
        factory.StartModel();
        return (clock, factory, built);
    }

    static ElementConfig Items(SimulationConfig c, string id, int count, params (string label, string value)[] labels)
    {
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        foreach (var l in labels) table[l.label] = new List<string>();
        for (int i = 0; i < count; i++)
        {
            table["Time"].Add("0"); table["Name"].Add("Load"); table["Q"].Add("1");
            foreach (var l in labels) table[l.label].Add(l.value.Split('|')[Math.Min(i, l.value.Split('|').Length - 1)]);
        }
        var e = Plain(c, id, "Source");
        e.Set("mode", "Schedule");
        e.Set("arrivalsTable", table);
        return e;
    }

    static ElementConfig Plain(SimulationConfig c, string id, string type)
    {
        var e = new ElementConfig(id, type, id);
        c.Elements.Add(e);
        return e;
    }

    static void Link(SimulationConfig c, params string[] chain)
    {
        for (int i = 0; i + 1 < chain.Length; i++) c.Connections.Add(new ConnectionConfig(chain[i], chain[i + 1], "General"));
    }

    // three loads of 40 at time 0 → a queue → a discharge → a tank of 80 drained at 20
    static SimulationConfig PourModel(string mode, double horizon)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = horizon };
        Items(c, "loads", 3, ("quantity", "40"));
        Plain(c, "wait", "Queue").Set("capacity", 10);
        var d = Add(c, "pour", "Discharge", ("dischargeRate", 80.0));
        d.Set("mode", mode);
        d.Set("outputs", new List<string> { "tank" });
        Plain(c, "empties", "Sink").Set("keepItems", true);
        Add(c, "tank", "Tank", ("capacity", 80.0)).Set("outputs", new List<string> { "draw" });
        Add(c, "draw", "FlowSink", ("maxRate", 20.0));
        Link(c, "loads", "wait", "pour", "empties");
        return c;
    }

    static void TestDischargeAtRate()
    {
        var (clock, _, b) = Build(PourModel("AtRate", 100));
        var pour = (Discharge)b["pour"]; var tank = (Tank)b["tank"]; var empties = (Sink)b["empties"];
        // 0–0.5 the first load (tank +60/h → 30), 0.5–1 the second (→ 60); the third needs 40 of room: the tank drains to 40
        // at 2.0, then 2–2.5 the third (→ 70), then empty at 6.0
        clock.AdvanceClock(0.25);
        Near(tank.Content, 15, "pouring the first at 80 less 20 drawn");
        Check(pour.CurrentState == ElementState.PROCESSING, "pouring: PROCESSING (" + pour.CurrentState + ")");
        clock.AdvanceClock(1.5);
        Near(tank.Content, 50, "the third load waits for room: the tank only drains");
        Check(pour.Held == null && pour.CurrentState == ElementState.BLOCKED, "nothing held, BLOCKED for room (" + pour.CurrentState + ")");
        Check(b["wait"].GetQueueLength() == 1, "the third load waits upstream");
        Check(empties.GetNumberItems() == 2, "two emptied loads left");
        clock.AdvanceClock(2.25);
        Near(tank.Content, 40 + 60 * 0.25, "the third admitted at 2.0 exactly");
        clock.AdvanceClock(10);
        Near(tank.Content, 0, "all drawn");
        var m = Metrics(pour);
        Near(m[FlowMetrics.FlowIn], 120, "the loads brought 120");
        Near(m[FlowMetrics.FlowOut], 120, "it poured 120");
        var mt = Metrics(tank);
        Near(mt[FlowMetrics.LevelMax], 70, "the tank's highest level");
        Near(mt[FlowMetrics.TimeEmpty], 4, "empty from 6 to 10");
        Check(empties.GetNumberItems() == 3, "every load left emptied");
    }

    static void TestDischargeAtOnce()
    {
        var (clock, _, b) = Build(PourModel("AtOnce", 100));
        var tank = (Tank)b["tank"];
        clock.AdvanceClock(1e-9);
        Near(tank.Content, 80, "two loads at once: full", 1e-6);
        clock.AdvanceClock(1.5);
        Near(tank.Content, 50, "the third waits: 40 of room at 2.0");
        clock.AdvanceClock(2.0 + 1e-9);
        Near(tank.Content, 80, "the third jumped in at 2.0", 1e-6);
        clock.AdvanceClock(10);
        var mt = Metrics(tank);
        Near(mt[FlowMetrics.FlowIn], 120, "the tank took 120");
        Near(mt[FlowMetrics.FlowOut], 120, "and sent 120");
        Near(mt[FlowMetrics.LevelMax], 80, "highest level");
        Near(mt[FlowMetrics.LevelAvg], (80 * 2 - 20 * 2 * 2 / 2.0 + 80 * 4 / 2.0) / 10, "mean level: 80→40 over 2, 80→0 over 4");
    }

    static void TestDischargeStops()
    {
        var (clock, _, b) = Build(PourModel("AtRate", 100));
        var pour = (Discharge)b["pour"]; var tank = (Tank)b["tank"];
        StopToken t = null;
        clock.Schedule(() => t = pour.Stop(new StopRequest(ElementState.STOPPED)), 0.25);
        clock.Schedule(() => pour.Resume(t), 0.75);
        clock.AdvanceClock(0.5);
        Near(tank.Content, 15 - 20 * 0.25, "the pour paused at 0.25");
        clock.AdvanceClock(0.8);
        Near(pour.Content, 20 - 80 * 0.05, "the first load resumes at 0.75 with 20 left", 1e-6);
        // AfterCurrent: the pour in hand finishes, then the stop takes effect and no load enters
        var (c2, _, b2) = Build(PourModel("AtRate", 100));
        var p2 = (Discharge)b2["pour"];
        StopToken t2 = null;
        c2.Schedule(() => t2 = p2.Stop(new StopRequest(ElementState.STOPPED, StopMode.AfterCurrent)), 0.25);
        c2.AdvanceClock(1);
        Check(t2.IsEffective && Math.Abs(t2.EffectiveStart - 0.5) < 1e-9, $"effective when the first load is poured ({t2.EffectiveStart})");
        Near(((Tank)b2["tank"]).Content, 30 - 20 * 0.5, "nothing more poured");
        Check(((Sink)b2["empties"]).GetNumberItems() == 1, "the poured load left");
    }

    static SimulationConfig BatchModel(bool blocked)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
        Add(c, "src", "FlowSource", ("maxRate", 3.0)).Set("outputs", new List<string> { "baler" });
        Add(c, "baler", "FlowBatcher", ("batchSize", 6.0), ("maxRate", 10.0)).Set("itemName", "Bale");
        if (blocked) { Plain(c, "bales", "Queue").Set("capacity", 2); }
        else Plain(c, "bales", "Sink").Set("keepItems", true);
        Link(c, "baler", "bales");
        return c;
    }

    static void TestBatcher()
    {
        var (clock, _, b) = Build(BatchModel(false));
        var baler = (FlowBatcher)b["baler"]; var bales = (Sink)b["bales"];
        clock.AdvanceClock(11);
        Check(bales.GetNumberItems() == 5, $"a bale every 2 (5 by 11, got {bales.GetNumberItems()})");
        Check(bales.Kept.All(i => i.GetLabelValue("quantity") == 6 && i.Name == "Bale"), "each a Bale with quantity 6");
        Near(baler.Content, 3, "half a bale held");
        var m = Metrics(baler);
        Near(m[FlowMetrics.FlowIn], 33, "took 33"); Near(m[FlowMetrics.FlowOut], 30, "30 left in bales");
        Check(baler.Made == 5, "made 5");

        var (c2, _, b2) = Build(BatchModel(true));
        var bal2 = (FlowBatcher)b2["baler"]; var src2 = (FlowSource)b2["src"];
        c2.AdvanceClock(8);
        Check(bal2.Made == 3 && bal2.CurrentState == ElementState.BLOCKED, $"the third bale cannot leave: BLOCKED ({bal2.Made}, {bal2.CurrentState})");
        Near(Metrics(src2)[FlowMetrics.FlowOut], 18, "the source held back from 6 on");
        Check(src2.CurrentState == ElementState.BLOCKED, "the source shows BLOCKED");
    }

    static SimulationConfig FillModel()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
        Add(c, "store", "Tank", ("capacity", 200.0), ("initialLevel", 100.0)).Set("outputs", new List<string> { "filler" });
        Items(c, "labelled", 2, ("capacity", "30"), ("quantity", "0|10"));
        Items(c, "plain", 1);
        Plain(c, "dock", "Queue").Set("capacity", 10);
        Add(c, "filler", "FlowFiller", ("fillRate", 20.0), ("fillQuantity", 25.0));
        Plain(c, "out", "Sink").Set("keepItems", true);
        Link(c, "labelled", "dock"); Link(c, "plain", "dock"); Link(c, "dock", "filler", "out");
        return c;
    }

    static void TestFiller()
    {
        var (clock, _, b) = Build(FillModel());
        var filler = (FlowFiller)b["filler"]; var store = (Tank)b["store"]; var outSink = (Sink)b["out"];
        clock.AdvanceClock(10);
        // 30 at 20/h, 20 (it held 10), 25 (no label: the default): 1.5 + 1 + 1.25
        var q = outSink.Kept.Select(i => i.GetLabelValue("quantity") ?? -1).OrderBy(x => x).ToList();
        Check(q.SequenceEqual(new[] { 25.0, 30, 30 }), "filled to 25, 30, 30: " + string.Join(", ", q));
        Near(store.Content, 25, "the store gave 75");
        Near(Metrics(filler)[FlowMetrics.FlowIn], 75, "took 75");
        Near(Metrics(filler)[FlowMetrics.FlowOut], 75, "75 left in containers");
        Near(outSink.LastKeptTime, 3.75, "the last container full at 3.75");

        // an Immediate stop pauses the fill; AfterCurrent finishes the container in hand
        var (c2, _, b2) = Build(FillModel());
        var f2 = (FlowFiller)b2["filler"];
        StopToken t = null;
        c2.Schedule(() => t = f2.Stop(new StopRequest(ElementState.STOPPED)), 0.5);
        c2.Schedule(() => f2.Resume(t), 1.0);
        c2.AdvanceClock(10);
        Near(((Sink)b2["out"]).LastKeptTime, 4.25, "half an hour later");
        var (c3, _, b3) = Build(FillModel());
        var f3 = (FlowFiller)b3["filler"];
        StopToken t3 = null;
        c3.Schedule(() => t3 = f3.Stop(new StopRequest(ElementState.STOPPED, StopMode.AfterCurrent)), 0.5);
        c3.AdvanceClock(3);
        double first = ((Sink)b3["out"]).Kept.Count == 1 ? ((Sink)b3["out"]).LastKeptTime : double.NaN;
        Check(t3.IsEffective && first > 0 && Math.Abs(t3.EffectiveStart - first) < 1e-9,
              $"effective when the container in hand is full ({t3.EffectiveStart}, the first left at {first})");
        Check(f3.Held == null && b3["dock"].GetQueueLength() == 2, "no container taken in while stopped");
    }

    sealed class Counter : ISignalSink
    {
        public readonly List<(SignalKind kind, double time, string threshold, int rising, double level, double rate)> Got = new List<(SignalKind, double, string, int, double, double)>();
        public void OnSignal(in SignalArgs s) => Got.Add((s.Kind, s.Time, s.Threshold, s.Rising, s.Level, s.Rate));
    }

    static void TestSignals()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var tank = new Tank("tank", clock) { Capacity = 100, InitialLevel = 30 };
        tank.Thresholds.Add(new LevelThreshold("mid", 50, 40));
        var sink = new FlowSink("sink", clock) { MaxRate = 5 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, tank); net.Connect(tank, sink);
        var counter = new Counter();
        foreach (var k in new[] { SignalKind.LevelReached, SignalKind.Full, SignalKind.Empty })
            clock.Context.Signals.Subscribe(tank, k, counter, SignalDelivery.Immediate);
        var rates = new Counter();
        clock.Context.Signals.Subscribe(src, SignalKind.RateChanged, rates, SignalDelivery.Immediate);
        StartAll(src, tank, sink);
        StopToken stop = null;
        // +5/h: mid at 4 (50), full at 14; then the source stops at 20 (−5/h): mid falls at 32 (40), empty at 40
        clock.Schedule(() => stop = src.Stop(new StopRequest(ElementState.STOPPED)), 20);
        clock.AdvanceClock(50);
        var g = counter.Got;
        Check(g.Count == 4, "four tank signals: " + string.Join("; ", g.Select(x => $"{x.kind}@{x.time}")));
        if (g.Count == 4)
        {
            Check(g[0].kind == SignalKind.LevelReached && Math.Abs(g[0].time - 4) < 1e-9 && g[0].threshold == "mid" && g[0].rising == 1 && Math.Abs(g[0].level - 50) < 1e-6, "mid rising at 4, level 50");
            Check(g[1].kind == SignalKind.Full && Math.Abs(g[1].time - 14) < 1e-9, "full at 14");
            Check(g[2].kind == SignalKind.LevelReached && Math.Abs(g[2].time - 32) < 1e-9 && g[2].rising == 0 && Math.Abs(g[2].level - 40) < 1e-6, "mid falling at 32, level 40 (the band)");
            Check(g[3].kind == SignalKind.Empty && Math.Abs(g[3].time - 40) < 1e-9, "empty at 40");
        }
        // the source: at its limit from 0; held to the sink's 5 when full; 0 when stopped
        var r = rates.Got;
        Check(r.Count == 3 && Math.Abs(r[0].rate - 10) < 1e-9 && Math.Abs(r[1].time - 14) < 1e-9 && Math.Abs(r[1].rate - 5) < 1e-9
              && Math.Abs(r[2].time - 20) < 1e-9 && r[2].rate == 0,
              "rate changes 10 at 0, 5 at 14, 0 at 20: " + string.Join("; ", r.Select(x => $"{x.rate}@{x.time}")));
        Check(!new FlowSink("x", new SimClock(1)).RaisesFlowSignal(SignalKind.Full), "a sink raises no Full");
    }

    static SimulationConfig BandModel()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 40 };
        Add(c, "src", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "tank" });
        var tank = Add(c, "tank", "Tank", ("capacity", 100.0));
        tank.Set("outputs", new List<string> { "draw" });
        tank.Set("thresholds", new List<LevelThresholdSettings> { LevelThresholdSettings.Of("high", 80, 50) });
        Add(c, "draw", "FlowSink", ("maxRate", 5.0));
        var fast = new ReactionConfig("fast", "tank");
        fast.Set("signal", "LevelReached");
        fast.Set("condition", "signal.threshold == 'high' && signal.rising == 1");
        fast.AddAction("SetRate", target: "draw", value: 20.0);
        c.Reactions.Add(fast);
        var slow = new ReactionConfig("slow", "tank");
        slow.Set("signal", "LevelReached");
        slow.Set("condition", "signal.rising == 0");
        slow.AddAction("SetRate", target: "draw", value: 5.0);
        c.Reactions.Add(slow);
        return c;
    }

    static void TestSetRateBand()
    {
        var (clock, factory, b) = Build(BandModel());
        clock.AdvanceClock(40);
        // +5/h to 80 at 16, −10/h to 50 at 19, +5/h to 80 at 25 … a cycle of 9: rising at 16, 25, 34; falling at 19, 28, 37
        var reactions = clock.Context.Signals.Reactions.ToDictionary(r => r.Name);
        Check(reactions["fast"].Fired == 3 && reactions["slow"].Fired == 3, $"three rises and three falls ({reactions["fast"].Fired}, {reactions["slow"].Fired})");
        Near(((Tank)b["tank"]).Content, 65, "50 at 37, +5/h");
        Near(Metrics((FlowSink)b["draw"])[FlowMetrics.FlowIn], 5 * 16 + 3 * (20 * 3 + 5 * 6) - 5 * 6 + 5 * 3, "the draw's total");
        // a new run forgets the rate the reactions set
        var (c2, _, b2) = Build(BandModel());
        c2.AdvanceClock(1);
        Near(((FlowSink)b2["draw"]).InRate, 5, "the configured rate at the next run's start");
        // the same from JSON
        var json = ConfigJson.Deserialize(ConfigJson.Serialize(BandModel()));
        var (c3, _, b3) = Build(json);
        c3.AdvanceClock(40);
        Near(((Tank)b3["tank"]).Content, 65, "from JSON: the same level");
    }

    static void TestYieldAboveOne()
    {
        List<string> Warned(double yield)
        {
            var c = BandModel();
            Add(c, "unit", "FlowStation", ("maxRate", 5.0), ("yield", yield)).Set("outputs", new List<string> { "draw" });
            c.Elements.Find(e => e.Id == "tank").Set("outputs", new List<string> { "unit" });
            return Build(c).clock.Context.ModelWarnings.Where(w => w.Contains("yield")).ToList();
        }
        var w = Warned(1.5);
        Check(w.Count == 1 && w[0].Contains("'unit'") && w[0].Contains("1.5"), "it is said: " + string.Join(" | ", w));
        Check(Warned(1).Count == 0 && Warned(0.9).Count == 0, "a loss, or none: in silence");
    }

    static void TestUnknownThresholdWarned()
    {
        List<string> Warned(string condition)
        {
            var c = BandModel();
            c.Reactions[0].Set("condition", condition);
            return Build(c).clock.Context.ModelWarnings.Where(w => w.Contains("signal.threshold")).ToList();
        }
        var w = Warned("signal.threshold == 'hihg' && signal.rising == 1");
        Check(w.Count == 1 && w[0].Contains("'fast'") && w[0].Contains("'hihg'") && w[0].Contains("(thresholds: high)"), "the misspelt name is said: " + string.Join(" | ", w));
        Check(Warned("signal.rising == 1 && ('hihg' == signal.threshold || signal.level > 90)").Count == 1, "written the other way round, inside a longer condition, too");
        Check(Warned("signal.threshold == 'high' && signal.rising == 1").Count == 0 && Warned("signal.rising == 1").Count == 0, "a name the tank has, or none: no warning");
    }

    static void TestFractionsAndBypass()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(c, "src", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "split" });
        Add(c, "split", "FlowSplit").Set("outputs", new List<string> { "a", "unit" });
        Add(c, "a", "FlowSink", ("maxRate", 100.0));
        Add(c, "unit", "FlowStation", ("maxRate", 4.0), ("yield", 0.5)).Set("outputs", new List<string> { "b" });
        Add(c, "b", "FlowSink", ("maxRate", 100.0));
        var r = new ReactionConfig("shift");
        r.Set("signal", "AtTime"); r.Set("atTime", 4.0);
        r.AddAction("SetFractions", target: "split");
        r.Set("actions[0].fractions", new[] { 1.0, 4.0 });
        r.AddAction("Bypass", target: "unit");
        c.Reactions.Add(r);
        var off = new ReactionConfig("back");
        off.Set("signal", "AtTime"); off.Set("atTime", 8.0);
        off.AddAction("Bypass", target: "unit", value: 0.0);
        c.Reactions.Add(off);
        var (clock, _, b) = Build(c);
        // 0–4: equal halves, the unit takes 4 of its 5 (the split holds back to 8: a 4, unit 4 → b 2)
        clock.AdvanceClock(2);
        Near(((FlowSink)b["a"]).InRate, 4, "a: held to the unit's share");
        Near(((FlowSink)b["b"]).InRate, 2, "b: 4 × 0.5");
        // 4–8: 1 : 4 and the unit bypassed (unchanged, unlimited): a 2, b 8
        clock.AdvanceClock(6);
        Near(((FlowSink)b["a"]).InRate, 2, "a after SetFractions");
        Near(((FlowSink)b["b"]).InRate, 8, "b: the unit bypassed");
        // 8–10: the unit works again: it takes 4 → the split holds back to 5 (a 1)
        clock.AdvanceClock(10);
        Near(((FlowSink)b["b"]).InRate, 2, "the unit at its rate again");
        Near(((FlowSink)b["a"]).InRate, 1, "a: held to the unit's share at 1 : 4");
        Near(Metrics((FlowSink)b["b"])[FlowMetrics.FlowIn], 2 * 4 + 8 * 4 + 2 * 2, "b's total");
        var logic = SimuLean.Logic.ModelLogic.Of(c);
        string text = string.Join("\n", logic.Owners.SelectMany(o => o.Sites).Select(x => x.Value));
        Check(text.Contains("set the fractions of split to [1, 4]") && text.Contains("bypass unit on") && text.Contains("bypass unit off"),
              "the logic report says what they do: " + text);
    }

    static string BuildError(SimulationConfig c)
    {
        try { Build(c); return null; }
        catch (Exception e) { return e.Message; }
    }

    static void TestControlBuildErrors()
    {
        SimulationConfig Small(Action<SimulationConfig> extra)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
            Add(c, "src", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "split" });
            Add(c, "split", "FlowSplit").Set("outputs", new List<string> { "tank", "b" });
            Add(c, "tank", "Tank", ("capacity", 10.0));
            Add(c, "b", "FlowSink", ("maxRate", 1.0));
            extra(c);
            return c;
        }
        ReactionConfig At(SimulationConfig c, string id)
        {
            var r = new ReactionConfig(id);
            r.Set("signal", "AtTime"); r.Set("atTime", 1.0);
            c.Reactions.Add(r);
            return r;
        }
        string e1 = BuildError(Small(c => { var r = At(c, "r"); r.AddAction("SetFractions", target: "split"); r.Set("actions[0].fractions", new[] { 1.0, 2.0, 3.0 }); }));
        Check(e1 != null && e1.Contains("'r'") && e1.Contains("split") && e1.Contains("2 outputs"), "fractions for 3 outputs refused: " + e1);
        string e2 = BuildError(Small(c => At(c, "r").AddAction("SetRate", target: "tank", value: 3.0)));
        Check(e2 != null && e2.Contains("tank") && e2.Contains("SetRate"), "SetRate on a tank refused: " + e2);
        string e3 = BuildError(Small(c => At(c, "r").AddAction("SetRate", target: "b")));
        Check(e3 != null && e3.Contains("value"), "SetRate without a value refused: " + e3);
        string e4 = BuildError(Small(c => { var r = new ReactionConfig("r", "b"); r.Set("signal", "Full"); r.AddAction("SetRate", target: "src", value: 0.0); c.Reactions.Add(r); }));
        Check(e4 != null && e4.Contains("'b'") && e4.Contains("Full"), "Full of a sink refused: " + e4);
        string e5 = BuildError(Small(c => { var r = new ReactionConfig("r", "tank"); r.Set("signal", "LevelReached"); r.AddAction("SetRate", target: "src", value: 0.0); c.Reactions.Add(r); }));
        Check(e5 != null && e5.Contains("LevelReached"), "LevelReached of a tank without thresholds refused: " + e5);
        string e6 = BuildError(Small(c => c.Elements.Find(x => x.Name == "tank").Set("thresholds", new List<LevelThresholdSettings> { LevelThresholdSettings.Of("t", 5, 5) })));
        Check(e6 != null && e6.Contains("'t'") && e6.Contains("falling"), "a threshold without a band refused: " + e6);
        string e7 = BuildError(Small(c => At(c, "r").AddAction("Bypass", target: "b")));
        Check(e7 != null && e7.Contains("Bypass") && e7.Contains("'b'"), "Bypass of a sink refused: " + e7);
        // a text is no rate (it held the element at 0): a constant one at build, any other in the run; '1' is one
        string typed = BuildError(Small(c => At(c, "r").AddAction("SetRate", target: "src", value: "'fast'")));
        Check(typed != null && typed.Contains("'r'") && typed.Contains("the text 'fast'"), "a rate that is a text refused: " + typed);
        (string error, double flow) Rate(string value)
        {
            var (clock, _, b) = Build(Small(c => At(c, "r").AddAction("SetRate", target: "src", value: value)));
            string error = null;
            try { clock.AdvanceClock(1.5); } catch (Exception e) { error = e.Message; }
            return (error, Metrics((FlowSource)b["src"])[FlowMetrics.FlowOut]);
        }
        var word = Rate("now() > 0 ? 'fast' : 1");
        Check(word.error != null && word.error.Contains("'r'") && word.error.Contains("the rate") && word.error.Contains("the text 'fast'"), "a text worked out in the run stops it: " + word.error);
        var one = Rate("now() > 0 ? '1' : 5");
        Check(one.error == null, "the text '1' is the rate 1: " + one.error);
        Near(one.flow, 2 * 1 + 1 * 0.5, "2/h for 1 h (the split's branch of 1/h limits it), then 1/h");
        // the batcher writes its quantity in a label: a source that gives its own items a text there refuses nothing
        SimulationConfig Batches(string label)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
            Add(c, "flow", "FlowSource", ("maxRate", 1.0)).Set("outputs", new List<string> { "batcher" });
            Add(c, "batcher", "FlowBatcher", ("batchSize", 1.0), ("maxRate", 1.0));
            var q = Add(c, "q", "Queue");
            q.Set("outputStrategy.strategyType", "Expression"); q.Set("outputStrategy.routingExpression", $"item.{label}");
            Add(c, "a", "Sink"); Add(c, "b", "Sink");
            var s = Add(c, "s", "Source"); s.Set("mode", "Schedule");
            s.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "5" }, ["Name"] = new List<string> { "p" }, ["Q"] = new List<string> { "10" } });
            s.Set("createLabels", new List<string> { label + " = 'big'" });
            Add(c, "k", "Sink");
            foreach (var (from, to) in new[] { ("batcher", "q"), ("q", "a"), ("q", "b"), ("s", "k") }) c.Connections.Add(new ConnectionConfig(from, to, "General"));
            return c;
        }
        var (bc, _, bb) = Build(Batches("quantity"));
        bc.AdvanceClock(10.5);
        Check(((Element)bb["a"]).GetStatsInputCount() == 0 && ((Element)bb["b"]).GetStatsInputCount() == 10, "routed by the quantity of the batcher, 1");
        Check(BuildError(Batches("size"))?.Contains("'big'") == true, "a label only the source writes is refused");
        // a split by priority takes no fractions
        string e8 = BuildError(Small(c => { c.Elements.Find(x => x.Name == "split").Set("mode", "Priority"); var r = At(c, "r"); r.AddAction("SetFractions", target: "split"); r.Set("actions[0].fractions", new[] { 1.0, 2.0 }); }));
        Check(e8 != null && e8.Contains("priority"), "fractions of a priority split refused: " + e8);
        // a discharge without an item output, a pour at once into a non-tank
        var c9 = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(c9, "d", "Discharge", ("dischargeRate", 1.0)).Set("outputs", new List<string> { "s" });
        Add(c9, "s", "FlowSink", ("maxRate", 1.0));
        string e9 = BuildError(c9);
        Check(e9 != null && e9.Contains("'d'") && e9.Contains("item output"), "a discharge without an item output refused: " + e9);
    }

    static void TestBatchLine()
    {
        var run = ReferenceModelRunner.Run("continuous_batch_line", ContinuousReferenceModels.BatchLine());
        var st = run.Stats;
        Check(st["blow_tank"][FlowMetrics.LevelMax] > 160, "the blow tank rises past its high threshold");
        Check(st["blow_tank"][FlowMetrics.LevelMax] <= 200 - 40 + 40 && st["blow_tank"][FlowMetrics.TimeFull] == 0,
              "a batch is blown only into room for all of it: never above the capacity, never held full");
        Check(st["blow"]["state:BLOCKED"] > 0, "the blow waits for room");
        Check(st["slot:digesters/slot0"]["state:BLOCKED"] > 0, "the digesters wait to blow");
        Check(st["bale_store"]["input"] > 0 && st["baler"][FlowMetrics.FlowOut] == 2 * st["bale_store"]["input"], "bales of 2 are made and stored");
        Check(st["paper_machine"]["state:SCHEDULED_DOWN"] > 0, "the machine stops");
        Near(st["blow"][FlowMetrics.FlowIn], 40 * st["blow"]["input"], "the blow takes in 40 per batch");
        var (clock, _, _) = Build(ContinuousReferenceModels.BatchLine());
        clock.AdvanceClock(240);
        var reactions = clock.Context.Signals.Reactions.ToDictionary(r => r.Name);
        Check(reactions["washer_fast"].Fired > 0 && reactions["washer_normal"].Fired > 0, $"the level band switches the washer ({reactions["washer_fast"].Fired}, {reactions["washer_normal"].Fired})");
    }

    // ── C4: grades and consumption ──────────────────────────────────

    // a mixed tank of v starting full of 'A' (or at level0), fed 'B' at qi, drained at qo
    static (SimClock clock, FlowSource src, Tank tank, FlowSink sink) MixedOf(double v, double level0, double qi, double qo, double tol = 0.01)
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = qi, Grade = "B" };
        var tank = new Tank("tank", clock) { Capacity = v, InitialLevel = level0, InitialGrade = "A", GradeTolerance = tol };
        var sink = new FlowSink("sink", clock) { MaxRate = qo };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, tank); net.Connect(tank, sink);
        StartAll(src, tank, sink);
        return (clock, src, tank, sink);
    }

    static void TestMixedConstantLevel()
    {
        // full tank, inflow = outflow = q: c_A = exp(−q t / V); off-spec from c_A < 1 − tol to c_B ≥ 1 − tol
        double v = 1000, q = 100, tol = 0.01;
        double t1 = v / q * Math.Log(1 / (1 - tol)), t2 = v / q * Math.Log(1 / tol);
        var (clock, _, tank, sink) = MixedOf(v, v, q, q, tol);
        clock.AdvanceClock(t1 * 0.5);
        Check(tank.OutletGrade == "A", "on spec 'A' at first (" + tank.OutletGrade + ")");
        clock.AdvanceClock((t1 + t2) / 2);
        Check(tank.OutletGrade == null, "off-spec in the transition");
        Near(tank.ContentBlend.ShareOf("A"), Math.Exp(-q * (t1 + t2) / 2 / v), "the share of 'A' follows the exponential", 1e-9);
        clock.AdvanceClock(100);
        Check(tank.OutletGrade == "B", "on spec 'B' after");
        var m = Metrics(tank);
        Near(m[FlowMetrics.OffSpecTime], v / q * Math.Log((1 - tol) / tol), "transition time (V / q)·ln((1 − tol) / tol)", 1e-7);
        Near(m[FlowMetrics.OffSpecQuantity], v * Math.Log((1 - tol) / tol), "off-spec quantity V·ln((1 − tol) / tol)", 1e-7);
        Near(m[FlowMetrics.GradeOf("A")], q * t1, "on-spec 'A' until the transition starts", 1e-7);
        Near(m[FlowMetrics.GradeOf("B")], q * (100 - t2), "on-spec 'B' after it", 1e-7);
        Check(m[FlowMetrics.GradeChanges] == 1, "one change-over");
        var s = Metrics(sink);
        Near(s[FlowMetrics.OffSpecQuantity], m[FlowMetrics.OffSpecQuantity], "the sink takes the same off-spec quantity", 1e-9);
        Near(s[FlowMetrics.OffSpecTime], m[FlowMetrics.OffSpecTime], "and for the same time", 1e-9);
        // every quantity the sink took is on spec for one grade or off-spec
        Near(s[FlowMetrics.GradeOf("A")] + s[FlowMetrics.GradeOf("B")] + s[FlowMetrics.OffSpecQuantity], s[FlowMetrics.FlowIn], "grades + off-spec = all it took", 1e-9);
    }

    static void TestMixedVaryingLevel()
    {
        // filling: V0 = 100 of 'A', qi = 100 'B', qo = 50: c_A = (V / V0)^(−qi / (qi − qo)) = (V / 100)^−2
        {
            var (clock, _, tank, _) = MixedOf(10000, 100, 100, 50);
            double vOff = 100 * Math.Pow(0.99, -0.5), vOn = 100 * Math.Pow(0.01, -0.5);
            double t1 = (vOff - 100) / 50, t2 = (vOn - 100) / 50;
            clock.AdvanceClock(10);
            Near(tank.ContentBlend.ShareOf("A"), Math.Pow((100 + 50 * 10) / 100.0, -2), "filling: the power law", 1e-9);
            clock.AdvanceClock(40);
            var m = Metrics(tank);
            Near(m[FlowMetrics.OffSpecTime], t2 - t1, "filling: transition time", 1e-7);
            Near(m[FlowMetrics.OffSpecQuantity], 50 * (t2 - t1), "filling: off-spec quantity", 1e-7);
            Near(t2, 18, "(on spec 'B' at V = 1000: t = 18)", 1e-9);
        }
        // draining: V0 = 1000, qi = 50, qo = 100: c_A = V / V0; off-spec at V = 990 (t = 0.2), 'B' at V = 10 (t = 19.8)
        {
            var (clock, _, tank, sink) = MixedOf(1000, 1000, 50, 100);
            clock.AdvanceClock(30);
            var m = Metrics(tank);
            Near(m[FlowMetrics.OffSpecTime], 19.6, "draining: transition time", 1e-7);
            Near(m[FlowMetrics.OffSpecQuantity], 100 * 19.6, "draining: off-spec quantity", 1e-7);
            Near(m[FlowMetrics.GradeOf("A")], 100 * 0.2, "draining: 'A' before", 1e-7);
            // empty from 20 on, it passes its feed: 'B' at 50 for 10, plus 0.2 h at 100 before empty
            Near(m[FlowMetrics.GradeOf("B")], 100 * 0.2 + 50 * 10, "draining: 'B' after, then passed through once empty", 1e-7);
        }
    }

    static void TestFifo()
    {
        // a plug-flow tank with 500 of 'A' fed 'B' at 100 and drained at 100: 'B' reaches the outlet at t = 5 exactly
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 100, Grade = "B" };
        var tank = new Tank("tank", clock) { Capacity = 1000, InitialLevel = 500, InitialGrade = "A", Holding = Holding.Fifo };
        var sink = new FlowSink("sink", clock) { MaxRate = 100 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, tank); net.Connect(tank, sink);
        StartAll(src, tank, sink);
        clock.AdvanceClock(4.99);
        Check(tank.OutletGrade == "A", $"'A' at 4.99 ({tank.OutletGrade})");
        clock.AdvanceClock(5.01);
        Check(tank.OutletGrade == "B" && tank.LotCount == 1, $"'B' at 5.01, one lot ({tank.OutletGrade}, {tank.LotCount})");
        clock.AdvanceClock(10);
        var m = Metrics(sink);
        Near(m[FlowMetrics.GradeOf("A")], 500, "the sink took 500 of 'A'");
        Near(m[FlowMetrics.GradeOf("B")], 500, "then 500 of 'B'");
        Check(m[FlowMetrics.OffSpecQuantity] == 0 && m[FlowMetrics.GradeChanges] == 1, "no off-spec, one change");

        // a unit's hold-up of 200 (its first fill takes the first grade in) after a campaign of 300 'A' then 'B': 'B' out at 3 + 2
        var c2 = new SimClock(1);
        var s2 = new FlowSource("src", c2) { MaxRate = 100 };
        s2.Campaign.Add(new GradeLot("A", 300)); s2.Campaign.Add(new GradeLot("B", 1e6));
        var unit = new FlowStation("unit", c2) { MaxRate = 100, HoldUp = 200, Yield = 0.5 };
        var k2 = new FlowSink("sink", c2) { MaxRate = 1000 };
        var n2 = FlowNetwork.Of(c2);
        n2.Connect(s2, unit); n2.Connect(unit, k2);
        StartAll(s2, unit, k2);
        c2.AdvanceClock(4.99);
        Check(unit.OutletGrade == "A", "the unit still sends 'A' at 4.99 (" + unit.OutletGrade + ")");
        c2.AdvanceClock(5.01);
        Check(unit.OutletGrade == "B", "'B' from 5 (" + unit.OutletGrade + ")");
        c2.AdvanceClock(10);
        var mk = Metrics(k2);
        Near(mk[FlowMetrics.GradeOf("A")], 500 * 0.5, "250 of 'A' out (the yield)");
        Near(mk[FlowMetrics.GradeOf("B")], 500 * 0.5, "250 of 'B'");
    }

    static void TestCampaignAndMerge()
    {
        // a campaign 'X' 50, 'Y' 30 at 10/h over and over: the sink sees 'X' for 5, 'Y' for 3, 'X' for 5 …
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        src.Campaign.Add(new GradeLot("X", 50)); src.Campaign.Add(new GradeLot("Y", 30));
        var sink = new FlowSink("sink", clock) { MaxRate = 20 };
        FlowNetwork.Of(clock).Connect(src, sink);
        StartAll(src, sink);
        clock.AdvanceClock(20);
        var m = Metrics(sink);
        Near(m[FlowMetrics.GradeOf("X")], 50 + 50 + 40, "'X': 5 + 5 + 4 h of 10 by 20");
        Near(m[FlowMetrics.GradeOf("Y")], 30 + 30 - 0, "'Y': 3 + 3 h");
        Check(m[FlowMetrics.GradeChanges] == 4, "four change-overs by 20 (" + m[FlowMetrics.GradeChanges] + ")");
        Check(src.GradeNow == "X", "the source is on 'X' again");

        // a ratio merge with a grade of its own makes that grade; without one, 'P' 1 : 'Q' 99 is 'Q' at tol 0.02, off-spec at 0.005
        foreach (var (grade, tol, expected) in new[] { ("mix", 0.01, "mix"), ("", 0.02, "Q"), ("", 0.005, (string)null) })
        {
            var c = new SimClock(1);
            var p = new FlowSource("p", c) { MaxRate = 1, Grade = "P" };
            var qs = new FlowSource("q", c) { MaxRate = 99, Grade = "Q" };
            var merge = new FlowMerge("merge", c) { Mode = MergeMode.Free, Grade = grade, GradeTolerance = tol };
            var k = new FlowSink("k", c) { MaxRate = 1000 };
            var n = FlowNetwork.Of(c);
            n.Connect(p, merge); n.Connect(qs, merge); n.Connect(merge, k);
            StartAll(p, qs, merge, k);
            c.AdvanceClock(1);
            Check(merge.OutletGrade == expected, $"merge (grade '{grade}', tol {tol}): {expected ?? "off-spec"} (got {merge.OutletGrade ?? "off-spec"})");
            if (grade.Length == 0) Near(merge.OutletBlend.ShareOf("P"), 0.01, "the blend by the rates");
        }
    }

    static SimulationConfig HandOverModel()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
        Items(c, "loads", 3, ("quantity", "40"), ("grade", "A|B|off-spec"));
        Plain(c, "wait", "Queue").Set("capacity", 10);
        var d = Add(c, "pour", "Discharge", ("dischargeRate", 40.0));
        d.Set("gradeLabel", "grade");
        d.Set("outputs", new List<string> { "tank" });
        Plain(c, "empties", "Sink");
        var tank = Add(c, "tank", "Tank", ("capacity", 200.0));
        tank.Set("holding", "Fifo");
        tank.Set("outputs", new List<string> { "baler" });
        Add(c, "baler", "FlowBatcher", ("batchSize", 20.0), ("maxRate", 40.0)).Set("itemName", "Bag");
        Plain(c, "bags", "Sink").Set("keepItems", true);
        Link(c, "loads", "wait", "pour", "empties");
        Link(c, "baler", "bags");
        return c;
    }

    static void TestGradeHandOver()
    {
        // items 'A', 'B', off-spec poured at 40 into a plug-flow tank, bagged by 20: two bags of each, in order
        var (clock, _, b) = Build(HandOverModel());
        clock.AdvanceClock(10);
        var bags = ((Sink)b["bags"]).Kept.Select(i => i.GetLabelText("grade")).ToList();
        Check(bags.SequenceEqual(new[] { "A", "A", "B", "B", Blend.OffSpec, Blend.OffSpec }), "bags A A B B off-spec off-spec: " + string.Join(" ", bags));
        var m = Metrics((FlowBatcher)b["baler"]);
        Near(m[FlowMetrics.GradeOf("A")], 40, "the baler took 40 of 'A'");
        Near(m[FlowMetrics.OffSpecQuantity], 40, "and 40 off-spec");
        // a bag across a change-over is off-spec: bags of 30 → A(30), A10+B20 off-spec, B(20)+off10 off-spec, off(30)
        var c2 = HandOverModel();
        c2.Elements.First(e => e.Name == "baler").Set("batchSize", 30.0);
        var (k2, _, b2) = Build(c2);
        k2.AdvanceClock(10);
        var bags2 = ((Sink)b2["bags"]).Kept.Select(i => i.GetLabelText("grade")).ToList();
        Check(bags2.SequenceEqual(new[] { "A", Blend.OffSpec, Blend.OffSpec, Blend.OffSpec }), "bags across change-overs are off-spec: " + string.Join(" ", bags2));

        // a filler writes the grade; what a container held counts with its own grade
        var c3 = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
        var store = Add(c3, "store", "Tank", ("capacity", 200.0), ("initialLevel", 100.0));
        store.Set("initialGrade", "A");
        store.Set("outputs", new List<string> { "filler" });
        Items(c3, "cans", 3, ("capacity", "30"), ("quantity", "0|10|10"), ("grade", "A|A|B"));
        Plain(c3, "dock", "Queue").Set("capacity", 10);
        Add(c3, "filler", "FlowFiller", ("fillRate", 20.0));
        Plain(c3, "out", "Sink").Set("keepItems", true);
        Link(c3, "cans", "dock", "filler", "out");
        var (k3, _, b3) = Build(c3);
        k3.AdvanceClock(10);
        var cans = ((Sink)b3["out"]).Kept.Select(i => i.GetLabelText("grade")).ToList();
        Check(cans.SequenceEqual(new[] { "A", "A", Blend.OffSpec }), "cans A, A (held A), off-spec (held B): " + string.Join(" ", cans));
    }

    static void TestConsumablesAndUngraded()
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = 10 };
        var unit = new FlowStation("unit", clock) { MaxRate = 8, Yield = 0.9 };
        unit.Consumption.Add(new Consumable("steam", 0.25)); unit.Consumption.Add(new Consumable("water", 2));
        var sink = new FlowSink("sink", clock) { MaxRate = 100 };
        var n = FlowNetwork.Of(clock);
        n.Connect(src, unit); n.Connect(unit, sink);
        StartAll(src, unit, sink);
        clock.AdvanceClock(10);
        var m = Metrics(unit);
        Near(m[FlowMetrics.Consumed("steam")], 0.25 * 80, "steam per unit in");
        Near(m[FlowMetrics.Consumed("water")], 2 * 80, "water per unit in");
        unit.SetBypass(true);
        clock.AdvanceClock(20);
        Near(Metrics(unit)[FlowMetrics.Consumed("steam")], 0.25 * 80, "nothing consumed while bypassed");
        Check(!n.Graded && !m.ContainsKey(FlowMetrics.OffSpecQuantity) && !Metrics(sink).Keys.Any(k => k.StartsWith(FlowMetrics.GradePrefix)),
              "no grade statistics without grades");
        // the reference models without grades report none either (their baselines unchanged)
        foreach (var kv in new ContinuousModule().ReferenceModels().Where(x => x.Key != "continuous_grades" && x.Key != "continuous_recycle"))
        {
            var r = ReferenceModelRunner.Run(kv.Key, kv.Value);
            Check(r.Stats.Values.All(d => !d.ContainsKey(FlowMetrics.OffSpecQuantity)), kv.Key + ": no grade statistics");
        }
        // the grades reference model: change-overs off-spec at the mixing tank; the plug-flow buffer passes them on
        var g = ReferenceModelRunner.Run("continuous_grades", ContinuousReferenceModels.Grades());
        Check(g.Stats["mix_tank"][FlowMetrics.OffSpecQuantity] > 0 && g.Stats["mix_tank"][FlowMetrics.GradeChanges] > 0, "the mixing tank makes off-spec at its change-overs");
        Check(g.Stats["buffer"][FlowMetrics.OffSpecQuantity] > 0 && g.Stats["buffer"][FlowMetrics.OffSpecQuantity] <= g.Stats["mix_tank"][FlowMetrics.OffSpecQuantity] + 1e-6,
              "the plug-flow buffer passes on (some of) the off-spec milk, no more");
        Near(g.Stats["filler"][FlowMetrics.OffSpecQuantity], g.Stats["buffer"][FlowMetrics.OffSpecQuantity], "the filler takes what the buffer sends", 1e-9);
        Check(g.Stats["pasteuriser"].ContainsKey(FlowMetrics.Consumed("steam")), "the pasteuriser reports its steam");
        Check(g.Stats["drummer"].ContainsKey(FlowMetrics.GradeOf("standardised")), "the recombined drums are 'standardised'");
    }

    static void TestGradeBuildErrors()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        var s = Add(c, "src", "FlowSource", ("maxRate", 1.0));
        s.Set("campaign", new List<GradeLotSettings> { GradeLotSettings.Of("A", 0) });
        Check(BuildError(c)?.Contains("'src'") == true, "a campaign lot of 0 is refused: " + BuildError(c));
        var c2 = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(c2, "t", "Tank", ("capacity", 1.0), ("gradeTolerance", 0.6));
        var ok = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(ok, "t", "Tank", ("capacity", 1.0), ("gradeTolerance", 0.5));
        Check(BuildError(ok) == null, "the declared upper bound 0.5 builds: " + BuildError(ok));
        Check(BuildError(c2)?.Contains("grade tolerance") == true, "a tolerance of 0.6 is refused: " + BuildError(c2));
        var c3 = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(c3, "u", "FlowStation", ("maxRate", 1.0)).Set("consumption", new List<ConsumableSettings> { ConsumableSettings.Of("steam", 1), ConsumableSettings.Of("steam", 2) });
        Check(BuildError(c3)?.Contains("'steam'") == true, "two consumables of one name are refused: " + BuildError(c3));
    }

    // ── C5: solver version 2 (the linear programme) ─────────────────

    static void TestOracleReferenceModels()
    {
        foreach (var kv in new ContinuousModule().ReferenceModels().Where(x => x.Key != "continuous_recycle"))
        {
            var v1 = ReferenceModelRunner.Run(kv.Key, kv.Value);
            ReferenceModelRunner.Result v2;
            FlowNetwork.DefaultSolver = FlowSolver.LinearProgramme;
            try { v2 = ReferenceModelRunner.Run(kv.Key, kv.Value); }
            finally { FlowNetwork.DefaultSolver = FlowSolver.Auto; }
            int compared = 0, differ = 0;
            string first = null;
            foreach (var el in v1.Stats)
                foreach (var st in el.Value)
                {
                    compared++;
                    double b = double.NaN;
                    if (v2.Stats.TryGetValue(el.Key, out var d2)) d2.TryGetValue(st.Key, out b);
                    if (double.IsNaN(b) || Math.Abs(b - st.Value) > 1e-6 * Math.Max(1, Math.Abs(st.Value)))
                    {
                        differ++;
                        if (first == null) first = $"{el.Key}.{st.Key}: v1 {st.Value}, v2 {b}";
                    }
                }
            Check(differ == 0 && compared > 0, $"{kv.Key}: {compared} statistics, {differ} differ ({first})");
        }
    }

    // src → merge → unit (second output back to the merge) → sink
    static (SimClock clock, FlowSource src, FlowMerge merge, FlowStation unit, FlowSink sink) Loop(double rate, double unitRate, double back, string grade = "")
    {
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = rate, Grade = grade };
        var merge = new FlowMerge("merge", clock);
        var unit = new FlowStation("unit", clock) { MaxRate = unitRate, SecondFraction = back };
        var sink = new FlowSink("sink", clock) { MaxRate = 1000 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, merge); net.Connect(merge, unit); net.Connect(unit, sink); net.Connect(unit, merge);
        StartAll(src, merge, unit, sink);
        return (clock, src, merge, unit, sink);
    }

    static void TestRecycleRates()
    {
        // M = 10 + 0.2·M → 12.5 through the unit, 2.5 back, 10 out
        var a = Loop(10, 100, 0.2);
        a.clock.AdvanceClock(1);
        Near(a.unit.InRate, 12.5, "the loop carries 10 / (1 − 0.2)");
        Near(a.merge.Inputs[1].Rate, 2.5, "2.5 comes back");
        Near(a.sink.InRate, 10, "all the source sends leaves");
        Check(FlowNetwork.Of(a.clock).HasLoops && FlowNetwork.Of(a.clock).UsesLinearProgramme, "a loop: the linear programme");
        // the unit limits the loop: M ≤ 10 → the source held to 8
        var b = Loop(10, 10, 0.2);
        b.clock.AdvanceClock(1);
        Near(b.unit.InRate, 10, "the unit at its rate");
        Near(b.src.OutRate, 8, "the source held back to 10 × (1 − 0.2)");
        Check(b.src.CurrentState == ElementState.BLOCKED || b.src.CurrentState == ElementState.PROCESSING, "the source shows a state (" + b.src.CurrentState + ")");

        // a tank on the loop (empty at first): src 10 → merge → tank (max out 30) → split ½ back, ½ out (sink 12)
        var clock = new SimClock(1);
        var s = new FlowSource("s", clock) { MaxRate = 10 };
        var m = new FlowMerge("m", clock);
        var t = new Tank("t", clock) { Capacity = 100, MaxOut = 30 };
        var sp = new FlowSplit("sp", clock) { Fractions = new[] { 1.0, 1.0 } };
        var k = new FlowSink("k", clock) { MaxRate = 12 };
        var net = FlowNetwork.Of(clock);
        net.Connect(s, m); net.Connect(m, t); net.Connect(t, sp); net.Connect(sp, m); net.Connect(sp, k);
        StartAll(s, m, t, sp, k);
        clock.AdvanceClock(1);
        // empty, it passes all it gets: out = 10 + out / 2 → 20; out 10 to the sink
        Near(t.OutRate, 20, "the empty tank passes on what it gets, the recycle included");
        Near(t.Content, 0, "and stays empty");
        k.SetRate(4);   // the sink slows: the tank's out is held by the split's fractions to 8, in 10 + 4
        clock.AdvanceClock(2);
        Near(t.OutRate, 8, "out held to 2 × the sink's 4");
        Near(t.InRate, 14, "in: 10 + 4 back");
        clock.AdvanceClock(1 + 100 / 6.0);
        Near(t.Content, 100, "it fills at +6 / time: full at 1 + 100 / 6");
        clock.AdvanceClock(30);
        Near(s.OutRate, 4, "full: the source passes what leaves");
        Near(Metrics(s)[FlowMetrics.FlowOut], Metrics(k)[FlowMetrics.FlowIn] + t.Content, "conservation round the loop");
    }

    static void TestRecycleGrades()
    {
        // a mixed tank of 500 'A' at a constant level fed 'B' at 10 with 10 of its own outflow back through a unit:
        // the closed form sees only the external 10 → transition (V / 10)·ln((1 − tol) / tol), off-spec out of the line V·ln(…)
        double v = 500, q = 10, tol = 0.01;
        var clock = new SimClock(1);
        var src = new FlowSource("src", clock) { MaxRate = q, Grade = "B" };
        var merge = new FlowMerge("merge", clock);
        var tank = new Tank("tank", clock) { Capacity = 1000, InitialLevel = v, InitialGrade = "A", GradeTolerance = tol };
        var unit = new FlowStation("unit", clock) { MaxRate = 2 * q, SecondFraction = 0.5 };
        var sink = new FlowSink("sink", clock) { MaxRate = 1000 };
        var net = FlowNetwork.Of(clock);
        net.Connect(src, merge); net.Connect(merge, tank); net.Connect(tank, unit); net.Connect(unit, sink); net.Connect(unit, merge);
        StartAll(src, merge, tank, unit, sink);
        double t1 = v / q * Math.Log(1 / (1 - tol)), t2 = v / q * Math.Log(1 / tol);
        clock.AdvanceClock(t1 / 2);
        Near(tank.InRate, 2 * q, "the tank takes 10 fresh + 10 back");
        Near(tank.Content, v, "at a constant level");
        Check(tank.OutletGrade == "A", "on spec 'A' at first");
        clock.AdvanceClock((t1 + t2) / 2);
        Check(tank.OutletGrade == null && sink.InGradeNow == null, "off-spec in the transition, and so is what leaves");
        Near(tank.ContentBlend.ShareOf("A"), Math.Exp(-q * (t1 + t2) / 2 / v), "the share of 'A': exp(−q_fresh·t / V)", 1e-9);
        clock.AdvanceClock(t2 + 50);
        Check(tank.OutletGrade == "B", "on spec 'B' after");
        var ms = Metrics(sink);
        Near(ms[FlowMetrics.OffSpecTime], v / q * Math.Log((1 - tol) / tol), "transition time (V / q)·ln((1 − tol) / tol)", 1e-7);
        Near(ms[FlowMetrics.OffSpecQuantity], v * Math.Log((1 - tol) / tol), "off-spec out of the line V·ln((1 − tol) / tol)", 1e-7);
        Near(Metrics(tank)[FlowMetrics.OffSpecQuantity], 2 * v * Math.Log((1 - tol) / tol), "the tank's outlet carries twice that (half comes back)", 1e-7);
        Near(ms[FlowMetrics.GradeOf("A")] + ms[FlowMetrics.GradeOf("B")] + ms[FlowMetrics.OffSpecQuantity], ms[FlowMetrics.FlowIn], "grades + off-spec = all that left", 1e-9);

        // a loop with no holder passes its blend unchanged: 'P' 1 + 'Q' 9 in, 20 % back
        var c2 = new SimClock(1);
        var p = new FlowSource("p", c2) { MaxRate = 1, Grade = "P" };
        var qs = new FlowSource("q", c2) { MaxRate = 9, Grade = "Q" };
        var m2 = new FlowMerge("m2", c2) { GradeTolerance = 0.15 };
        var u2 = new FlowStation("u2", c2) { MaxRate = 100, SecondFraction = 0.2 };
        var k2 = new FlowSink("k2", c2) { MaxRate = 100 };
        var n2 = FlowNetwork.Of(c2);
        n2.Connect(p, m2); n2.Connect(qs, m2); n2.Connect(m2, u2); n2.Connect(u2, k2); n2.Connect(u2, m2);
        StartAll(p, qs, m2, u2, k2);
        c2.AdvanceClock(2);
        Near(m2.OutletBlend.ShareOf("P"), 0.1, "the loop's blend is the feed's", 1e-12);
        Check(m2.OutletGrade == "Q" && u2.OutletGrade == "Q" && k2.InGradeNow == "Q", "on spec 'Q' at tolerance 0.15 round the loop");
        var mk = Metrics(k2);
        Near(mk[FlowMetrics.GradeOf("Q")], 20, "all 10 / time on spec");

        // a loop through two mixed tanks (the other's blend taken at each interval's start: an approximation of the shape):
        // the quantities balance, and what leaves is on spec for a grade or off-spec, all of it
        var c3 = new SimClock(1);
        var s3 = new FlowSource("s3", c3) { MaxRate = 10 };
        s3.Campaign.Add(new GradeLot("A", 1000)); s3.Campaign.Add(new GradeLot("B", 1000));
        var m3 = new FlowMerge("m3", c3);
        var ta = new Tank("ta", c3) { Capacity = 100, InitialLevel = 50, InitialGrade = "A", MaxOut = 16 };
        var tb = new Tank("tb", c3) { Capacity = 100, InitialLevel = 50, InitialGrade = "A", MaxOut = 16 };
        var sp3 = new FlowSplit("sp3", c3) { Fractions = new[] { 3.0, 5.0 } };
        var k3 = new FlowSink("k3", c3) { MaxRate = 100 };
        var n3 = FlowNetwork.Of(c3);
        n3.Connect(s3, m3); n3.Connect(m3, ta); n3.Connect(ta, tb); n3.Connect(tb, sp3); n3.Connect(sp3, m3); n3.Connect(sp3, k3);
        StartAll(s3, m3, ta, tb, sp3, k3);
        c3.AdvanceClock(400);
        var m3k = Metrics(k3);
        Near(Metrics(s3)[FlowMetrics.FlowOut], m3k[FlowMetrics.FlowIn] + ta.Content + tb.Content - 100, "two holders on a loop: the quantities balance", 1e-9);
        Near(m3k[FlowMetrics.GradeOf("A")] + m3k[FlowMetrics.GradeOf("B")] + m3k[FlowMetrics.OffSpecQuantity], m3k[FlowMetrics.FlowIn], "all that left is on spec or off-spec", 1e-9);
        Check(m3k[FlowMetrics.GradeChanges] >= 1 && m3k[FlowMetrics.OffSpecQuantity] > 0, $"the change-overs show at the outlet ({m3k[FlowMetrics.GradeChanges]} changes, {m3k[FlowMetrics.OffSpecQuantity]} off-spec)");
    }

    static void TestRecycleControl()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 30 };
        Add(c, "src", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "merge" });
        Add(c, "merge", "FlowMerge").Set("outputs", new List<string> { "tank" });
        var tank = Add(c, "tank", "Tank", ("capacity", 100.0), ("maxOut", 8.0));
        tank.Set("thresholds", new List<LevelThresholdSettings> { LevelThresholdSettings.Of("high", 60, 40) });
        tank.Set("outputs", new List<string> { "unit" });
        Add(c, "unit", "FlowStation", ("maxRate", 50.0), ("yield", 0.5)).Set("outputs", new List<string> { "split" });
        var split = Add(c, "split", "FlowSplit");
        split.Set("fractions", new[] { 1.0, 1.0 });
        split.Set("outputs", new List<string> { "merge", "out" });
        Add(c, "out", "FlowSink", ("maxRate", 100.0));
        var slow = new ReactionConfig("slow", "tank");
        slow.Set("signal", "LevelReached");
        slow.Set("condition", "signal.threshold == 'high' && signal.rising == 1");
        slow.AddAction("SetRate", target: "src", value: 2.0);
        c.Reactions.Add(slow);
        var shift = new ReactionConfig("shift");
        shift.Set("signal", "AtTime"); shift.Set("atTime", 20.0);
        shift.AddAction("SetFractions", target: "split");
        shift.Set("actions[0].fractions", new[] { 3.0, 1.0 });
        shift.AddAction("Bypass", target: "unit");
        c.Reactions.Add(shift);
        var (clock, _, b) = Build(c);
        var t = (Tank)b["tank"]; var o = (FlowSink)b["out"]; var m = (FlowMerge)b["merge"];
        // tank out 8 → unit 4 → 2 back, 2 out; in 10 + 2: +4 / time → 'high' (60) at 15, then the source at 2: in 4, out 8, −4 / time
        clock.AdvanceClock(15.5);
        var r = clock.Context.Signals.Reactions.ToDictionary(x => x.Name);
        Check(r["slow"].Fired == 1, "the level band fired once (" + r["slow"].Fired + ")");
        Near(t.Content, 60 - 4 * 0.5, "rising to 60 at 15, then −4 / time");
        Near(o.InRate, 2, "2 leaves");
        // at 20 (level 40): bypassed (yield 1, no limit) and 3 : 1 back: tank out 8 → 6 back, 2 out; in 2 + 6 = 8: level holds
        clock.AdvanceClock(25);
        Near(m.Inputs[1].Rate, 6, "SetFractions: three quarters back");
        Near(o.InRate, 2, "a quarter out");
        Near(t.Content, 40, "the level holds at 40");
        var mu = Metrics((FlowStation)b["unit"]);
        Near(Metrics((FlowSource)b["src"])[FlowMetrics.FlowOut], Metrics(o)[FlowMetrics.FlowIn] + t.Content + mu[FlowMetrics.FlowIn] - mu[FlowMetrics.FlowOut],
             "conservation: what left + what the tank holds + the unit's loss");
    }

    static void TestPriorityAndSharedCapacity()
    {
        // two sources of 10 into a free merge before a sink of 12: in proportion 6 / 6; with a priority, the first 10
        foreach (var (pa, pb, ea, eb) in new[] { (0, 0, 6.0, 6.0), (0, 1, 2.0, 10.0), (2, 1, 10.0, 2.0) })
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 10, Priority = pa };
            var bb = new FlowSource("b", clock) { MaxRate = 10, Priority = pb };
            var m = new FlowMerge("m", clock);
            var k = new FlowSink("k", clock) { MaxRate = 12 };
            var net = FlowNetwork.Of(clock);
            net.Connect(a, m); net.Connect(bb, m); net.Connect(m, k);
            StartAll(a, bb, m, k);
            clock.AdvanceClock(1);
            Near(a.OutRate, ea, $"priorities {pa} / {pb}: a");
            Near(bb.OutRate, eb, $"priorities {pa} / {pb}: b");
            Check(net.UsesLinearProgramme == (pa != pb), "priorities make the network use the linear programme");
        }
        // two saturated free merges in one network: each shares in proportion on its own
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 4 }; var b = new FlowSource("b", clock) { MaxRate = 8 };
            var c = new FlowSource("c", clock) { MaxRate = 2 }; var d = new FlowSource("d", clock) { MaxRate = 6 };
            var m1 = new FlowMerge("m1", clock); var m2 = new FlowMerge("m2", clock);
            var k1 = new FlowSink("k1", clock) { MaxRate = 6 }; var k2 = new FlowSink("k2", clock) { MaxRate = 4 };
            var net = FlowNetwork.Of(clock);
            net.Solver = FlowSolver.LinearProgramme;
            net.Connect(a, m1); net.Connect(b, m1); net.Connect(m1, k1); net.Connect(c, m2); net.Connect(d, m2); net.Connect(m2, k2);
            StartAll(a, b, c, d, m1, m2, k1, k2);
            clock.AdvanceClock(1);
            Near(a.OutRate, 2.4, "first merge: a"); Near(b.OutRate, 3.6, "first merge: b");
            Near(c.OutRate, 4 * 2 / 6.0, "second merge: c (offers 2 and 4)"); Near(d.OutRate, 4 * 4 / 6.0, "second merge: d");
        }
        // a priority elsewhere does not push material round a loop: the priority split sends all out first, nothing back
        {
            var clock = new SimClock(1);
            var s0 = new FlowSource("s0", clock) { MaxRate = 10, Priority = 1 };
            var m = new FlowMerge("m", clock);
            var u = new FlowStation("u", clock) { MaxRate = 100 };
            var sp = new FlowSplit("sp", clock) { Mode = SplitMode.Priority };
            var k = new FlowSink("k", clock) { MaxRate = 100 };
            var net = FlowNetwork.Of(clock);
            net.Connect(s0, m); net.Connect(m, u); net.Connect(u, sp); net.Connect(sp, k); net.Connect(sp, m);
            StartAll(s0, m, u, sp, k);
            clock.AdvanceClock(1);
            Near(u.InRate, 10, "the unit carries the feed only");
            Near(m.Inputs[1].Rate, 0, "nothing goes back");
        }
        // two units of 10 sharing 15 (fed 10 each): in proportion 7.5 / 7.5; the one with priority 10, the other 5
        foreach (var (pa, ea) in new[] { (0, 7.5), (1, 10.0) })
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
            Add(c, "sa", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "ua" });
            Add(c, "sb", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "ub" });
            var ua = Add(c, "ua", "FlowStation", ("maxRate", 10.0), ("priority", pa), ("groupCapacity", 15.0));
            ua.Set("capacityGroup", "steam");
            ua.Set("outputs", new List<string> { "ka" });
            var ub = Add(c, "ub", "FlowStation", ("maxRate", 10.0), ("groupCapacity", 15.0));
            ub.Set("capacityGroup", "steam");
            ub.Set("outputs", new List<string> { "kb" });
            Add(c, "ka", "FlowSink", ("maxRate", 100.0));
            Add(c, "kb", "FlowSink", ("maxRate", 100.0));
            var stop = new DowntimeConfig("ua_down", "Periodic", "ua");
            stop.Set("periodicFirst", 5.0); stop.Set("periodicPeriod", 100.0); stop.Set("periodicDuration", 2.0);
            c.Downtimes.Add(stop);
            var (clock, _, b) = Build(c);
            clock.AdvanceClock(1);
            Near(((FlowStation)b["ua"]).InRate, ea, $"priority {pa}: ua");
            Near(((FlowStation)b["ub"]).InRate, 15 - ea, $"priority {pa}: ub takes the rest");
            clock.AdvanceClock(6);
            Near(((FlowStation)b["ub"]).InRate, 10, "ua stopped: ub at its own rate");
            clock.AdvanceClock(8);
            Near(((FlowStation)b["ub"]).InRate, 15 - ea, "and back");
            Near(((FlowSource)b["sb"]).OutRate, 15 - ea, "the source behind it is held back to what the unit takes");
        }
    }

    static void TestLoopPriorityAndGroups()
    {
        // a unit with a priority on a loop that a priority split closes (out first): it carries the feed, nothing goes round;
        // also when its priority is a middle one (another element higher, the rest lower)
        foreach (int top in new[] { 1, 2 })
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 10 };
            var m = new FlowMerge("m", clock);
            var u = new FlowStation("u", clock) { MaxRate = 100, Priority = 1 };
            var sp = new FlowSplit("sp", clock) { Mode = SplitMode.Priority };
            var k = new FlowSink("k", clock) { MaxRate = 100 };
            var x = new FlowSource("x", clock) { MaxRate = 3, Priority = top };
            var xk = new FlowSink("xk", clock) { MaxRate = 5 };
            var net = FlowNetwork.Of(clock);
            net.Connect(a, m); net.Connect(m, u); net.Connect(u, sp); net.Connect(sp, k); net.Connect(sp, m); net.Connect(x, xk);
            StartAll(a, m, u, sp, k, x, xk);
            clock.AdvanceClock(1);
            Near(u.InRate, 10, $"levels up to {top}: the unit carries the feed only");
            Near(m.Inputs[1].Rate, 0, $"levels up to {top}: nothing goes back");
            Near(k.InRate, 10, $"levels up to {top}: all of it leaves");
        }
        // a shared capacity of 15: a unit on such a loop (feed 10) and a unit fed 3 outside it — each its feed, the loop
        // is not offered the room left to circulate in it
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 10 };
            var m = new FlowMerge("m", clock);
            var ua = new FlowStation("ua", clock) { MaxRate = 20, CapacityGroup = "steam", GroupCapacity = 15 };
            var sp = new FlowSplit("sp", clock) { Mode = SplitMode.Priority };
            var k = new FlowSink("k", clock) { MaxRate = 100 };
            var b = new FlowSource("b", clock) { MaxRate = 3 };
            var ub = new FlowStation("ub", clock) { MaxRate = 20, CapacityGroup = "steam" };
            var kb = new FlowSink("kb", clock) { MaxRate = 100 };
            var net = FlowNetwork.Of(clock);
            net.Connect(a, m); net.Connect(m, ua); net.Connect(ua, sp); net.Connect(sp, k); net.Connect(sp, m);
            net.Connect(b, ub); net.Connect(ub, kb);
            StartAll(a, m, ua, sp, k, b, ub, kb);
            clock.AdvanceClock(1);
            Near(ua.InRate, 10, "the unit on the loop takes its feed, no more");
            Near(m.Inputs[1].Rate, 0, "nothing circulates in the room left");
            Near(ub.InRate, 3, "the other unit its feed");
        }
        // the same loop with a forced recycle (a split by fractions sends half back): the unit on it uses two of the steam
        // per unit of feed, the other one — the throughput first: the other all of its feed (10), the loop the 5 left
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 10 };
            var m = new FlowMerge("m", clock);
            var ua = new FlowStation("ua", clock) { MaxRate = 10, CapacityGroup = "steam", GroupCapacity = 15 };
            var sp = new FlowSplit("sp", clock) { Fractions = new[] { 0.5, 0.5 } };
            var k = new FlowSink("k", clock) { MaxRate = 100 };
            var b = new FlowSource("b", clock) { MaxRate = 10 };
            var ub = new FlowStation("ub", clock) { MaxRate = 20, CapacityGroup = "steam" };
            var kb = new FlowSink("kb", clock) { MaxRate = 100 };
            var net = FlowNetwork.Of(clock);
            net.Connect(a, m); net.Connect(m, ua); net.Connect(ua, sp); net.Connect(sp, k); net.Connect(sp, m);
            net.Connect(b, ub); net.Connect(ub, kb);
            StartAll(a, m, ua, sp, k, b, ub, kb);
            clock.AdvanceClock(1);
            Near(ua.InRate, 5, "the unit on the loop: the steam left, the recycle included");
            Near(ub.InRate, 10, "the other: all of its feed (more throughput per unit of steam)");
            Near(k.InRate, 2.5, "half of it leaves the loop");
            Near(a.OutRate, 2.5, "the feed held back to it");
            Near(m.Inputs[1].Rate, 2.5, "the forced recycle");
        }
    }

    static void TestGroupUse()
    {
        // steam of 30: unit a uses 2 per unit, b 1 — fed 10 each: a 10 would take 20 and b 10, 30 in all: both whole
        {
            var (ua, ub) = GroupPair(10, 10, 2, 1, 30);
            Near(ua, 10, "a whole (20 of the steam)"); Near(ub, 10, "b whole (10)");
        }
        // steam of 24: the feeds cannot all be served — the throughput first: b (1 per unit) all of its feed, a the 14 left
        // at 2 per unit
        {
            var (ua, ub) = GroupPair(10, 10, 2, 1, 24);
            Near(ub, 10, "b whole"); Near(ua, 7, "a the steam left, at 2 per unit");
        }
        // both at 2 per unit (the throughput the same however the steam is shared): in proportion, 6 each; with a priority on
        // a, a all of its feed (20 of the steam) and b the 2 left; a priority never lowers the throughput (a at 2, b at 1:
        // still b whole, a 7)
        {
            var (ua, ub) = GroupPair(10, 10, 2, 2, 24);
            Near(ua, 6, "alike: a 6"); Near(ub, 6, "alike: b 6");
            (ua, ub) = GroupPair(10, 10, 2, 2, 24, pa: 1);
            Near(ua, 10, "a first"); Near(ub, 2, "b the steam left");
            (ua, ub) = GroupPair(10, 10, 2, 1, 24, pa: 1);
            Near(ua, 7, "the throughput before the priority: a 7"); Near(ub, 10, "b 10");
        }
        // both fed half of one source: 2·q + q ≤ 24, q = 8 each, the source held back to 16
        {
            var clock = new SimClock(1);
            var s0 = new FlowSource("s0", clock) { MaxRate = 30 };
            var sp = new FlowSplit("sp", clock) { Fractions = new[] { 0.5, 0.5 } };
            var ua = new FlowStation("ua", clock) { MaxRate = 100, CapacityGroup = "steam", GroupCapacity = 24, GroupUse = 2 };
            var ub = new FlowStation("ub", clock) { MaxRate = 100, CapacityGroup = "steam" };
            var ka = new FlowSink("ka", clock) { MaxRate = 100 }; var kb = new FlowSink("kb", clock) { MaxRate = 100 };
            var net = FlowNetwork.Of(clock);
            net.Connect(s0, sp); net.Connect(sp, ua); net.Connect(sp, ub); net.Connect(ua, ka); net.Connect(ub, kb);
            StartAll(s0, sp, ua, ub, ka, kb);
            clock.AdvanceClock(1);
            Near(ua.InRate, 8, "a half of the source"); Near(ub.InRate, 8, "b half"); Near(s0.OutRate, 16, "the source held back");
        }
        // the use must be > 0
        foreach (double bad in new[] { 0.0, -1.0 })
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
            var a = Add(c, "a", "FlowSource", ("maxRate", 1.0), ("groupCapacity", 1.0), ("groupUse", bad));
            a.Set("capacityGroup", "pump"); a.Set("outputs", new List<string> { "k" });
            Add(c, "k", "FlowSink", ("maxRate", 1.0));
            string e = BuildError(c);
            Check(e != null && e.Contains("'a'") && e.Contains("> 0"), $"a use of {bad} is refused: " + e);
        }
        // also on a network built in code
        {
            var clock = new SimClock(1);
            var a = new FlowSource("a", clock) { MaxRate = 1, CapacityGroup = "pump", GroupCapacity = 1, GroupUse = -1 };
            var k = new FlowSink("k", clock) { MaxRate = 1 };
            FlowNetwork.Of(clock).Connect(a, k);
            string msg = null;
            try { StartAll(a, k); clock.AdvanceClock(1); } catch (FormatException ex) { msg = ex.Message; }
            Check(msg != null && msg.Contains("'a'") && msg.Contains("'pump'"), "a negative use in code is refused at the start: " + msg);
        }
    }

    static (double ua, double ub) GroupPair(double fa, double fb, double usea, double useb, double cap, int pa = 0)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
        Add(c, "sa", "FlowSource", ("maxRate", fa)).Set("outputs", new List<string> { "ua" });
        Add(c, "sb", "FlowSource", ("maxRate", fb)).Set("outputs", new List<string> { "ub" });
        var ua = Add(c, "ua", "FlowStation", ("maxRate", 100.0), ("groupCapacity", cap), ("groupUse", usea), ("priority", pa));
        ua.Set("capacityGroup", "steam"); ua.Set("outputs", new List<string> { "ka" });
        var ub = Add(c, "ub", "FlowStation", ("maxRate", 100.0), ("groupUse", useb));
        ub.Set("capacityGroup", "steam"); ub.Set("outputs", new List<string> { "kb" });
        Add(c, "ka", "FlowSink", ("maxRate", 100.0));
        Add(c, "kb", "FlowSink", ("maxRate", 100.0));
        var (clock, _, b) = Build(c);
        clock.AdvanceClock(1);
        return (((FlowStation)b["ua"]).InRate, ((FlowStation)b["ub"]).InRate);
    }

    static void TestLoopErrors()
    {
        // a tank with no max outflow on a loop that a priority split sends back first: nothing limits the loop
        var clock = new SimClock(1);
        var s = new FlowSource("s", clock) { MaxRate = 1 };
        var m = new FlowMerge("m", clock);
        var t = new Tank("t", clock) { Capacity = 10, InitialLevel = 5 };
        var sp = new FlowSplit("sp", clock) { Mode = SplitMode.Priority };
        var k = new FlowSink("k", clock) { MaxRate = 1 };
        var net = FlowNetwork.Of(clock);
        net.Connect(s, m); net.Connect(m, t); net.Connect(t, sp); net.Connect(sp, m); net.Connect(sp, k);
        string msg = null;
        try { StartAll(s, m, t, sp, k); clock.AdvanceClock(1); } catch (InvalidOperationException e) { msg = e.Message; }
        Check(msg != null && msg.Contains("without limit") && msg.Contains("'t'") && msg.Contains("'sp'") && msg.Contains("'m'"),
              "unlimited flow round the loop stops the run naming it: " + msg);
        // a shared capacity without a max rate, or with two
        SimulationConfig Shared(double ga, double gb)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 10 };
            var a = Add(c, "a", "FlowSource", ("maxRate", 1.0), ("groupCapacity", ga));
            a.Set("capacityGroup", "pump"); a.Set("outputs", new List<string> { "k" });
            var b = Add(c, "b", "FlowSource", ("maxRate", 1.0), ("groupCapacity", gb));
            b.Set("capacityGroup", "pump"); b.Set("outputs", new List<string> { "k2" });
            Add(c, "k", "FlowSink", ("maxRate", 1.0));
            Add(c, "k2", "FlowSink", ("maxRate", 1.0));
            return c;
        }
        string e1 = BuildError(Shared(0, 0));
        Check(e1 != null && e1.Contains("'pump'") && e1.Contains("'a'") && e1.Contains("'b'") && e1.Contains("no max rate"), "a shared capacity without a max rate: " + e1);
        string e2 = BuildError(Shared(1, 2));
        Check(e2 != null && e2.Contains("'pump'") && e2.Contains("different"), "two max rates for one shared capacity: " + e2);
        Check(BuildError(Shared(1.5, 0)) == null && BuildError(Shared(1.5, 1.5)) == null, "one max rate, given once or alike: builds");
    }

    static void TestRecycleModel()
    {
        var run = ReferenceModelRunner.Run("continuous_recycle", ContinuousReferenceModels.Recycle());
        var st = run.Stats;
        Check(st["secondary_screen"][FlowMetrics.FlowOut] > 0 && st["rejects"][FlowMetrics.FlowIn] > 0, "the secondary screen returns accepts and rejects the rest");
        Near(st["secondary_screen"][FlowMetrics.FlowOut] - st["rejects"][FlowMetrics.FlowIn],
             0.6 * st["secondary_screen"][FlowMetrics.FlowOut], "60 % of its output comes back", 1e-9);
        Check(st["feed_tank"][FlowMetrics.LevelMax] >= 100 - 1e-6, "the feed tank reaches its high level");
        Check(st["machine"]["state:SCHEDULED_DOWN"] > 0 || st["machine"].Keys.Any(x => x.StartsWith("state:") && x != "state:PROCESSING" && st["machine"][x] > 0), "the machine stops");
        Check(st["feed_tank"][FlowMetrics.OffSpecQuantity] > 0 && st["machine"][FlowMetrics.GradeOf("B")] > 0, "the campaign's change-overs run through the loop");
        Check(st["whey_b"][FlowMetrics.RateUtilisation] < 1 - 1e-6, "the second whey stream is held back by the shared steam");
        double a = st["evaporator_a"][FlowMetrics.FlowIn], b = st["evaporator_b"][FlowMetrics.FlowIn];
        // evaporator a: 18 / h but 4 h down every 16 h (from 16 and 32: 8 h down in 48); b: 12 / h, 18 while a is down
        Near(a, 18 * 40, "evaporator a at its feed when it runs");
        Near(b, 12 * 40 + 18 * 8, "evaporator b takes the steam left, all of its feed while a is cleaned");
        var (clock, _, _) = Build(ContinuousReferenceModels.Recycle());
        clock.AdvanceClock(48);
        var r = clock.Context.Signals.Reactions.ToDictionary(x => x.Name);
        Check(r["feed_cut"].Fired > 0 && r["feed_full"].Fired > 0, $"the level band switches the feed ({r["feed_cut"].Fired}, {r["feed_full"].Fired})");
    }

    static ElementConfig Add(SimulationConfig c, string id, string type, params (string key, double value)[] values)
    {
        var e = new ElementConfig(id, type, id);
        foreach (var (key, value) in values) e.Set(key, value);
        c.Elements.Add(e);
        return e;
    }
}
