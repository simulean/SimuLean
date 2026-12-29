// Run control: end conditions, finished versus deadlocked models, stalls and lack of progress, diagnosis at the end.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    static void TestDeadlockUnderStop()
    {
        // src (every 1) → q (3) → srv (0.5) → sink; srv stopped (Immediate) at t = 2.2, resumed at `resumeAt` (0 = never).
        SimuLean.Results.RunInfo Run(double resumeAt)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Constant");
            src.Set("interArrivalDistribution.constantValue", 1.0);
            var q = new SimuLean.Serialization.ElementConfig("q", "Queue", "q");
            q.Set("capacity", 3);
            var srv = new SimuLean.Serialization.ElementConfig("srv", "MultiServer", "srv");
            srv.Set("capacity", 1);
            srv.Set("delayStrategy.strategyType", "Constant");
            srv.Set("delayStrategy.constantValue", 0.5);
            c.Elements.Add(src); c.Elements.Add(q); c.Elements.Add(srv);
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "q", "General"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("q", "srv", "General"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("srv", "sink", "General"));
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(c);
            model.StartModel();
            var m = model.Find("srv");
            StopToken stop = null;
            Schedule(clock, 2.2, () => stop = m.Stop(new StopRequest(ElementState.BREAKDOWN)));
            if (resumeAt > 0) Schedule(clock, resumeAt, () => m.Resume(stop));
            var oldSink = SimLog.WarningSink;
            SimLog.WarningSink = w => { };
            try { clock.AdvanceClock(100); } finally { SimLog.WarningSink = oldSink; }
            return SimuLean.Results.RunResults.Capture(model).Info;
        }
        var never = Run(0);
        Check(never.Deadlocked, "a stop nothing will end, items waiting behind it: deadlock");
        Check(never.Waiting.Exists(w => w.StartsWith("srv: BREAKDOWN")),
              $"the stopped element is named with its stop state: {string.Join(" | ", never.Waiting)}");
        var resumed = Run(50);   // the source is blocked meanwhile, but the resume is a pending event: no Idle, no stall
        Check(!resumed.Deadlocked && resumed.Waiting.Count == 0, $"a stop with a pending end is not a stall ({string.Join(" | ", resumed.Waiting)})");
    }

    static SimuLean.Serialization.ElementConfig Part(string id, string type, params (string key, object value)[] set)
    {
        var e = new SimuLean.Serialization.ElementConfig(id, type, id);
        foreach (var (key, value) in set) e.Set(key, value);
        return e;
    }

    // src: rows of (time, quantity), then the elements in line, then a sink; it ends when nothing is left, or at 100000.
    static SimuLean.Serialization.SimulationConfig LineThatEnds((double at, int q)[] rows, params SimuLean.Serialization.ElementConfig[] line)
    {
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100000, StopWhenEmpty = true };
        string Num(double x) => x.ToString(System.Globalization.CultureInfo.InvariantCulture);
        c.Elements.Add(Part("src", "Source", ("mode", "Schedule"), ("arrivalsTable", new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>
        {
            ["Time"] = rows.Select(r => Num(r.at)).ToList(), ["Name"] = rows.Select(r => "a").ToList(), ["Q"] = rows.Select(r => Num(r.q)).ToList(),
        })));
        c.Elements.AddRange(line);
        c.Elements.Add(Part("sink", "Sink"));
        for (int i = 1; i < c.Elements.Count; i++)
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(c.Elements[i - 1].Id, c.Elements[i].Id, "General"));
        return c;
    }

    static SimuLean.Serialization.ElementConfig Machine(double time)
        => Part("m", "MultiServer", ("capacity", 1), ("delayStrategy.strategyType", "Constant"), ("delayStrategy.constantValue", time));

    static (SimuLean.Results.RunInfo info, double last, SimuLean.Headless.HeadlessModelFactory model) RunLine(SimuLean.Serialization.SimulationConfig c)
    {
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.StartModel();
        clock.AdvanceClock(c.MaxSimulationTime);
        return (SimuLean.Results.RunResults.Capture(model).Info, ((Sink)model.Find("sink")).StatsCollector.LastEntryTime, model);
    }

    static void TestFinishedRunWaitsForNothing()
    {
        var ten = new[] { (0.0, 10) };
        void EndsAtLastExit(string what, SimuLean.Serialization.SimulationConfig c)
        {
            var r = RunLine(c);
            Check(r.info.EndReason == "Empty" && r.info.EndTime == r.last && r.last < 2000, $"{what}: it ends with the last exit ({r.info.EndReason}, {r.info.EndTime}, last {r.last})");
        }

        // a photo-eye: the jam check goes when the beam clears
        EndsAtLastExit("a jam time of 5000", LineThatEnds(ten, Part("q", "Queue", ("capacity", 100)), Machine(60),
            Part("belt", "LengthLimitedQueue", ("speed", 1.0),
                 ("sensors", new System.Collections.Generic.List<SimuLean.Serialization.LaneSensorSettings> { SimuLean.Serialization.LaneSensorSettings.Of("eye", 5, 0, 5000) }))));

        // rows that bring nothing: neither typed ones nor those a demand factor rounds to nothing
        EndsAtLastExit("a last row of 0", LineThatEnds(new[] { (0.0, 10), (50000.0, 0) }, Part("q", "Queue", ("capacity", 100)), Machine(60)));
        var less = LineThatEnds(new[] { (0.0, 10), (40000.0, 1), (50000.0, 1) }, Part("q", "Queue", ("capacity", 100)), Machine(60));
        less.Elements[0].Set("demandFactor", 0.3);
        EndsAtLastExit("rows of 1 at a demand factor of 0.3", less);
        var later = RunLine(LineThatEnds(new[] { (0.0, 10), (3000.0, 0), (4000.0, 0), (5000.0, 1), (6000.0, 0) }, Part("q", "Queue", ("capacity", 100)), Machine(60)));
        Check(later.info.EndTime == 5060 && later.model.Find("sink").GetStatsInputCount() == 11, $"a row of 0 before one that brings an item: it waits for that one ({later.info.EndTime})");
        var carried = LineThatEnds(new[] { (0.0, 10), (4000.0, 1), (5000.0, 1) }, Part("q", "Queue", ("capacity", 100)), Machine(60));
        carried.Elements[0].Set("demandFactor", 0.5);
        var half = RunLine(carried);
        Check(half.info.EndTime == 5060 && half.model.Find("sink").GetStatsInputCount() == 6, $"two rows of a half bring one item, with the second ({half.info.EndTime})");

        // a resequencing bank: the wait of a front goes with it; one that a front still waits for does not
        SimuLean.Serialization.SimulationConfig Bank(double wait, params (double, int)[] rows) => LineThatEnds(rows,
            Part("bank", "ResequencingBuffer", ("lanes", 2), ("laneCapacity", 10), ("releaseRule", "GroupRuns"), ("maxWait", wait)), Machine(60));
        EndsAtLastExit("a bank's longest wait of 5000", Bank(5000, ten));
        var stock = Bank(3000, (0.0, 2));
        stock.Elements[1].Set("minStock", 5);
        var kept = RunLine(stock);
        Check(kept.model.Find("sink").GetStatsInputCount() == 2 && kept.info.EndTime == kept.last && kept.last > 3000, $"two items kept for a stock of 5 leave when their wait is over ({kept.info.EndTime})");

        // a paced line: empty, it goes on indexing, and the run does not wait for it; a vehicle that comes later is
        SimuLean.Serialization.SimulationConfig Paced(params (double, int)[] rows) => LineThatEnds(rows, Part("q", "Queue", ("capacity", 100)),
            Part("line", "PacedLine", ("positions", 3), ("takt.strategyType", "Constant"), ("takt.constantValue", 60.0)));
        EndsAtLastExit("a paced line", Paced(ten));
        var gap = RunLine(Paced((0.0, 1), (1000.0, 1)));
        Check(gap.model.Find("sink").GetStatsInputCount() == 2 && gap.info.EndTime == gap.last && gap.last > 1000, $"a vehicle at 1000 is waited for ({gap.info.EndTime})");
        var refused = Paced((0.0, 1), (0.0, 1));
        refused.Elements[2].Set("inputStrategy.strategyType", "Condition");
        refused.Elements[2].Set("inputStrategy.condition", "now() > 3000");
        var late = RunLine(refused);
        Check(late.model.Find("sink").GetStatsInputCount() == 2 && late.info.EndTime == late.last && late.last > 3000, $"vehicles that its entry takes from 3000 on are waited for ({late.info.EndTime}, {late.info.EndReason})");
        // a stop that lets the takt end, at 1010 with the line empty: the vehicle of 1050 waits for it, which is no stall
        var stopped = Paced((0.0, 1), (1050.0, 1));
        stopped.Elements[2].Set("takt.constantValue", 200.0);
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(stopped);
        model.StartModel();
        var line = model.Find("line");
        clock.Schedule(() => line.Stop(new StopRequest(ElementState.BREAKDOWN) { Mode = StopMode.AfterCurrent })
            .WhenEffective(t => clock.Schedule(() => line.Resume(t), 500)), 1010);
        clock.AdvanceClock(stopped.MaxSimulationTime);
        Check(model.Find("sink").GetStatsInputCount() == 2 && clock.Context.Run.EndReason == RunEndReason.Empty && !clock.Context.Run.Stalled,
              $"a stop that waits for the takt of the empty line is not a stall ({clock.Context.Run.EndReason}, {clock.GetSimulationTime()})");
        var on = Paced(ten);
        on.StopWhenEmpty = false; on.MaxSimulationTime = 6000;
        Check(((PacedLine)RunLine(on).model.Find("line")).IndexCount == 100, "a run to its horizon goes on indexing");

        // the longest wait of a pull: nothing comes any more, so nobody waits for its end, unless a reaction hears it
        SimuLean.Serialization.SimulationConfig Pull(double wait, params (double, int)[] rows)
        {
            var c = LineThatEnds(rows, Part("q", "Queue", ("capacity", 100)), Machine(60));
            c.Connections.RemoveAll(x => x.SourceId == "q");
            c.Lists.Add(new SimuLean.Serialization.ListConfig { Id = "L", Name = "L" });
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("q", "L", "PushToList"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("L", "m", "PullFromList") { Query = "" });
            c.Elements[2].Set("pullMaxWait", wait.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return c;
        }
        EndsAtLastExit("a pull's longest wait of 5000", Pull(5000, ten));
        var between = RunLine(Pull(300, (0.0, 1), (1000.0, 1)));
        Check(between.model.Find("m").Timeouts == 1 && between.info.EndTime == 1060, $"while something else is to come it is counted ({between.model.Find("m").Timeouts}, {between.info.EndTime})");
        var heard = Pull(5000, ten);
        var tell = new SimuLean.Serialization.ReactionConfig("tell", "m");
        tell.Set("signal", "WaitTimedOut");
        tell.AddAction("SetElementProperty", target: "sink", name: "n", value: 1);
        heard.Reactions.Add(tell);
        var told = RunLine(heard);
        Check(told.info.EndTime == 5600 && told.model.ReactionsById["tell"].Fired == 1, $"a reaction hears it: it is waited for ({told.info.EndTime})");
        // switched off it hears nothing; switched during the wait, what counts is whether it is on
        tell.Set("reactionEnabled", false);
        EndsAtLastExit("a pull's longest wait of 5000 with a reaction that is off", heard);
        var looks = Pull(5000, ten);
        var look = new SimuLean.Serialization.ReactionConfig("look", "m");
        look.Set("signal", "WaitTimedOut");
        look.AddAction("SetItemLook", color: "red");
        looks.Reactions.Add(look);
        EndsAtLastExit("a pull's longest wait of 5000 with a reaction that only draws", looks);
        foreach (bool on2 in new[] { false, true })
        {
            tell.Set("reactionEnabled", !on2);
            var c = new SimClock(1);
            var m = new SimuLean.Headless.HeadlessModelFactory(c, enableLogging: false);
            m.BuildModel(heard);
            m.StartModel();
            c.Schedule(() => { }, 2000);
            c.Schedule(() => m.ReactionsById["tell"].Enabled = on2, 1000);
            c.AdvanceClock(heard.MaxSimulationTime);
            Check(c.GetSimulationTime() == (on2 ? 5600 : 2000) && m.ReactionsById["tell"].Fired == (on2 ? 1 : 0),
                  $"switched {(on2 ? "on" : "off")} at 1000, during the wait ({c.GetSimulationTime()}, fired {m.ReactionsById["tell"].Fired})");
        }
    }

    static void TestStopDoesNotWaitForAFrontThatLeft()
    {
        // the bank is empty from 540 on; a stop at 560 that lets the work in hand finish has nothing to wait for
        (double end, double from, double exits) Stopped(double wait, int minStock)
        {
            var cfg = LineThatEnds(new[] { (0.0, 10), (700.0, 5) },
                Part("bank", "ResequencingBuffer", ("lanes", 2), ("laneCapacity", 10), ("releaseRule", "GroupRuns"), ("maxWait", wait), ("minStock", minStock)), Machine(60));
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            model.BuildModel(cfg);
            model.StartModel();
            double from = -1;
            clock.Schedule(() => model.Find("bank").Stop(new StopRequest(ElementState.BREAKDOWN) { Mode = StopMode.AfterCurrent })
                .WhenEffective(t => { from = clock.GetSimulationTime(); clock.Schedule(() => model.Find("bank").Resume(t), 400); }), 560);
            clock.AdvanceClock(cfg.MaxSimulationTime);
            return (clock.GetSimulationTime(), from, model.Find("sink").GetStatsInputCount());
        }
        foreach (double wait in new[] { 0.0, 300, 5000 })
        {
            var r = Stopped(wait, 0);
            Check(r.from == 560 && r.end == 1260 && r.exits == 15, $"longest wait {wait}: stopped from {r.from}, the end at {r.end}, {r.exits} out");
        }
        var held = Stopped(1000, 3);   // two items stay for the minimum stock: their wait is still work in hand
        Check(held.from > 1000 && held.exits == 15, $"it waits for a front that is still there ({held.from}, {held.exits})");
    }

    static void TestBackgroundKeepsTheOrder()
    {
        var clock = new SimClock(1);
        string log = "";
        double idle = -1;
        clock.Idle += () => { if (idle < 0) idle = clock.GetSimulationTime(); };
        clock.Schedule(() => log += "a", 5);
        var b = clock.Schedule(() => log += "b", 5);
        clock.Schedule(() => log += "c", 5);
        var d = clock.Schedule(() => log += "d", 9);
        b.SetBackground(true); d.SetBackground(true); d.SetBackground(true);
        Check(clock.ForegroundEventCount == 2 && clock.PendingEventCount == 4, "two of the four count");
        b.SetBackground(false); b.SetBackground(true);
        clock.AdvanceClock(6);
        Check(log == "abc" && idle == 5, $"the same turn among those of its time; idle after the last that counts ({log}, {idle})");
        d.Cancel(); d.SetBackground(false);
        b.SetBackground(false);
        Check(clock.ForegroundEventCount == 0 && clock.PendingEventCount == 0, "one that fired or was cancelled counts no more, whatever is said of it after");
    }

    static void TestEndCountAndRunningStop()
    {
        var cfg = SimuLean.Testing.ReferenceModels.EndAtSinkCount();   // stop when the sink has received 500
        cfg.WarmupTime = 100;
        var clock = new SimClock(cfg.Seed);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(cfg);
        model.StartModel();
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = SimuLean.Results.RunResults.Capture(model);
        double observed = r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input];
        Check(r.Info.EndReason == "StopAtCount" && observed == 500,
              $"500 items received after the warm-up when the run stops ({observed}, {r.Info.EndReason})");

        // the shift model: one week from Monday 00:00, 40 h on shift → 128 h off, the last stop still running at the end
        var sc = SimuLean.Testing.ReferenceModels.ShiftModel();
        var c2 = new SimClock(sc.Seed);
        var m2 = new SimuLean.Headless.HeadlessModelFactory(c2);
        m2.BuildModel(sc);
        m2.StartModel();
        c2.AdvanceClock(sc.MaxSimulationTime);
        var shift = SimuLean.Results.RunResults.Capture(m2).Find(SimuLean.Results.ResultScope.Downtime, "shift");
        Near(shift[SimuLean.Results.ResultMetrics.DowntimeScheduled], 128 * 60, "downtime_scheduled includes the stop running at the end (128 h off shift)", 0.01);
        // the time actually off shift: each stop from the end of the job in hand at the shift's end (AfterCurrent)
        double offShift = m2.Find("srv").GetStateRatio(ElementState.OFF_SHIFT) * c2.GetSimulationTime();
        Near(shift[SimuLean.Results.ResultMetrics.DowntimeTotal], offShift, $"downtime_total = the time OFF_SHIFT ({offShift:F2})", 1e-6);
        Check(shift[SimuLean.Results.ResultMetrics.DowntimeTotal] < 128 * 60, "and less than scheduled: the jobs in hand finished first");
    }

    static void TestShiftNightNoStall()
    {
        var cfg = SimuLean.Testing.ReferenceModels.ShiftNightModel();
        var clock = new SimClock(cfg.Seed);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(cfg);
        model.StartModel();
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = SimuLean.Results.RunResults.Capture(model);
        double done = r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input];
        var run = clock.Context.Run;
        Check(done == 20, $"all 20 jobs done over three shifts ({done})");
        Check(!run.Stalled && !run.Deadlocked && r.Info.EndReason == "Empty",
              $"no stall or deadlock reported at a shift end ({r.Info.EndReason}; {string.Join(" | ", run.Waiting)})");
        // 8 jobs a day from Monday 06:00: the 20th ends Wednesday 10:00 = 52 h after the start
        Near(clock.GetSimulationTime(), 52 * 60, "the run ends when the last job is done", 1e-6);
    }

    // Three loads and a team that goes off shift before they are done: vehicles carry them to the station, or operators
    // work on them.
    static SimuLean.Serialization.SimulationConfig OffShiftModel(bool vehicles, bool comesBack = true)
    {
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 20000, StopWhenEmpty = true, StartDateTime = "2027-01-04 15:58", TimeUnitSeconds = 60 };
        SimuLean.Serialization.ElementConfig El(string id, string type, params (string, object)[] kv)
        {
            var e = new SimuLean.Serialization.ElementConfig(id, type, id);
            foreach (var (k, v) in kv) e.Set(k, v);
            c.Elements.Add(e);
            return e;
        }
        El("src", "Source", ("mode", "Schedule"), ("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "20", "40", "60" }, ["Name"] = new List<string> { "P", "P", "P" }, ["Q"] = new List<string> { "1", "1", "1" } }));
        var rack = El("rack", "Queue", ("capacity", 100));
        var st = El("st", "MultiServer", ("capacity", 1), ("delayStrategy", "Constant~10"));
        El("buf", "Queue", ("capacity", 100));
        var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "team", Name = "team" };
        team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "member" });
        c.ResourceTeams.Add(team);
        if (vehicles) { rack.Set("transportBy.team", "team"); rack.Set("transportBy.loadTime", "Constant~2"); }
        else st.Set("processBy.team", "team");
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "rack", "General"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("rack", "st", "General"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("st", "buf", "General"));
        El("last", "MultiServer", ("capacity", 1), ("delayStrategy", "Constant~10"));
        El("sink", "Sink");
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("buf", "last", "General"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("last", "sink", "General"));
        if (comesBack)
        {
            var shift = new SimuLean.Serialization.DowntimeConfig("shift", "Shift", "team");
            shift.Set("shiftPattern", "Mon-Sun 08:00-16:00");
            shift.Set("mode", "Immediate");
            c.Downtimes.Add(shift);
        }
        return c;
    }

    static void TestWorkAskedForIsNotSurplus()
    {
        foreach (bool vehicles in new[] { true, false })
        {
            string who = vehicles ? "vehicles" : "operators";
            var (r, clock, _) = RunConfig(OffShiftModel(vehicles));
            double done = r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input];
            Check(done == 3 && r.Info.EndReason == "Empty" && !clock.Context.Run.Stalled,
                  $"{who} off shift: the loads that asked for them are done the next day ({done} of 3, {r.Info.EndReason} at {clock.GetSimulationTime()})");
            Check(clock.GetSimulationTime() > 962, $"{who}: the run waited for the shift that starts at 962 ({clock.GetSimulationTime()})");

            // stopped for good: nobody will come, and that is a stall, not a finished run
            var c = OffShiftModel(vehicles, comesBack: false);
            var clock2 = new SimClock(c.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock2);
            model.BuildModel(c);
            model.StartModel();
            foreach (var m in model.Teams["team"].Members) m.Stop(new SimuLean.StopRequest());
            var oldSink = SimLog.WarningSink;
            SimLog.WarningSink = w => { };
            try { clock2.AdvanceClock(c.MaxSimulationTime); } finally { SimLog.WarningSink = oldSink; }
            var run = clock2.Context.Run;
            Check(run.Stalled && run.EndReason != SimuLean.RunEndReason.Finished && run.Waiting.Exists(w => w.Contains(vehicles ? "rack" : "team")),
                  $"{who} stopped for good: the loads are told as waiting ({run.EndReason}: {string.Join(" | ", run.Waiting)})");
        }

        // a station that asks for its operator before it takes the load, and an unlimited receiver after it
        foreach (string what in new[] { "acquire before entry", "a Delay without limit after it" })
        {
            var c = OffShiftModel(vehicles: false);
            if (what[0] == 'a' && what[1] == 'c') c.Elements.Find(e => e.Id == "st").Set("processBy.acquireBeforeEntry", true);
            else
            {
                c.Elements.RemoveAll(e => e.Id == "buf");
                var delay = new SimuLean.Serialization.ElementConfig("buf", "Delay", "buf");
                delay.Set("delayStrategy", "Constant~10");
                c.Elements.Add(delay);
            }
            var (r, clock, _) = RunConfig(c);
            double done = r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input];
            Check(done == 3 && r.Info.EndReason == "Empty", $"operators off shift, {what}: all done the next day ({done} of 3, {r.Info.EndReason} at {clock.GetSimulationTime()})");
        }

        // the only load is aboard a vehicle when its shift ends (no element holds it), or its operator's job is paused
        foreach (bool vehicle in new[] { true, false })
        {
            var c = OffShiftModel(vehicle);
            var src = (SimuLean.Serialization.SourceSettings)c.Elements.Find(e => e.Id == "src").Settings;
            src.ArrivalsTable = new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0.5" }, ["Name"] = new List<string> { "P" }, ["Q"] = new List<string> { "1" } };
            var rack = c.Elements.Find(e => e.Id == "rack");
            if (vehicle) { rack.Set("transportBy.loadTime", "Constant~1"); rack.Set("transportBy.unloadTime", "Constant~5"); }
            else { c.Elements.Find(e => e.Id == "st").Set("processBy.preemption", "Resume"); c.ResourceTeams[0].JobOnMemberStop = ResourceStopPolicy.WaitForSame; }
            var (r, clock, _) = RunConfig(c);
            double done = r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input];
            Check(done == 1 && r.Info.EndReason == "Empty" && clock.GetSimulationTime() > 962,
                  $"{(vehicle ? "a load aboard at the end of the shift" : "a job paused by the end of the shift")}: done the next day ({done}, {r.Info.EndReason} at {clock.GetSimulationTime()})");
        }
        var alone = OffShiftModel(vehicles: true, comesBack: false);
        alone.Elements.Find(e => e.Id == "rack").Set("transportBy.unloadTime", "Constant~5");
        var one = (SimuLean.Serialization.SourceSettings)alone.Elements.Find(e => e.Id == "src").Settings;
        one.ArrivalsTable = new Dictionary<string, List<string>> { ["Time"] = new List<string> { "20" }, ["Name"] = new List<string> { "P" }, ["Q"] = new List<string> { "1" } };
        var k = new SimClock(alone.Seed);
        var f = new SimuLean.Headless.HeadlessModelFactory(k);
        f.BuildModel(alone);
        f.StartModel();
        k.Schedule(() => f.Teams["team"].Members[0].Stop(new SimuLean.StopRequest()), 24);
        k.AdvanceClock(alone.MaxSimulationTime);
        Check(k.Context.Run.Stalled && k.Context.Run.EndReason == SimuLean.RunEndReason.Stalled && k.Context.Run.Waiting.Exists(w => w.Contains("1 item(s) aboard")),
              $"a vehicle stopped for good with the only load aboard is told ({k.Context.Run.EndReason}: {string.Join(" | ", k.Context.Run.Waiting)})");
    }

    // The yard whose kits come from an unlimited source, with a cutter that needs an operator before the rack.
    static SimuLean.Serialization.SimulationConfig YardWithCutter(int rack, bool toTheCell = false)
    {
        var yard = SimuLean.Testing.ReferenceModels.FinishWithSurplus();
        yard.Elements.Find(e => e.Id == "rack").Set("capacity", rack);
        var cut = new SimuLean.Serialization.ElementConfig("cut", "MultiServer", "cut");
        cut.Set("capacity", 1);
        cut.Set("delayStrategy", "Constant~5");
        cut.Set("processBy.team", "team");
        yard.Elements.Add(cut);
        yard.Connections.Find(x => x.SourceId == "kits").TargetId = "cut";
        if (toTheCell)
        {
            yard.Elements.RemoveAll(e => e.Id == "rack");
            yard.Connections.Find(x => x.SourceId == "rack").SourceId = "cut";
            yard.Elements.Find(e => e.Id == "assembly").Set("inputOrder", new List<string> { "blocks", "cut" });
        }
        else yard.Connections.Add(new SimuLean.Serialization.ConnectionConfig("cut", "rack", "General"));
        var crew = new SimuLean.Serialization.ResourceTeamConfig { Id = "team", Name = "team" };
        crew.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "cutter" });
        yard.ResourceTeams.Add(crew);
        return yard;
    }

    static void TestKitsNobodyWantsStaySurplus()
    {
        // the 4 blocks are done and the operator leaves for good while the cutter asks for more kits
        foreach (var (rack, cell, leaves) in new[] { (3, false, 38.0), (100, false, 32.0), (100, false, 44.0), (3, true, 28.0) })
        {
            var yard = YardWithCutter(rack, cell);
            var clock = new SimClock(yard.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(yard);
            model.StartModel();
            clock.Schedule(() => model.Teams["team"].Members[0].Stop(new SimuLean.StopRequest()), leaves);
            clock.AdvanceClock(yard.MaxSimulationTime);
            bool asks = false;
            foreach (var q in model.Teams["team"].Requests.Entries) asks |= q.Value is ResourceRequest rq && rq.State == RequestState.Pending;
            var r = SimuLean.Results.RunResults.Capture(model);
            double hull = r.Find(SimuLean.Results.ResultScope.Element, "hull1")[SimuLean.Results.ResultMetrics.Input] + r.Find(SimuLean.Results.ResultScope.Element, "hull2")[SimuLean.Results.ResultMetrics.Input];
            var run = clock.Context.Run;
            Check(hull == 4 && run.EndReason == SimuLean.RunEndReason.Finished && !run.Stalled && (asks || cell),
                  $"{(cell ? "straight to the cell" : "rack of " + rack)}, operator gone at {leaves}: kits left over are a finished run (blocks {hull}, asks {asks}, {run.EndReason} at {clock.GetSimulationTime()})");
        }

        // the blocks come from a list: over when nobody who pushes to it has any
        var listed = YardWithCutter(100);
        listed.Lists.Add(new SimuLean.Serialization.ListConfig { Id = "L", Name = "L" });
        listed.Elements.Add(new SimuLean.Serialization.ElementConfig("stock", "Queue", "stock"));
        listed.Elements.Find(e => e.Id == "stock").Set("capacity", 10);
        listed.Elements.Find(e => e.Id == "assembly").Set("inputOrder", new List<string> { "", "rack" });
        listed.Connections.Find(x => x.SourceId == "blocks").TargetId = "stock";
        listed.Connections.Add(new SimuLean.Serialization.ConnectionConfig("stock", "L", "PushToList"));
        listed.Connections.Add(new SimuLean.Serialization.ConnectionConfig("L", "assembly", "PullFromList") { Input = 0 });
        var kl = new SimClock(listed.Seed);
        var fl = new SimuLean.Headless.HeadlessModelFactory(kl);
        fl.BuildModel(listed);
        fl.StartModel();
        kl.Schedule(() => fl.Teams["team"].Members[0].Stop(new SimuLean.StopRequest()), 44);
        kl.AdvanceClock(listed.MaxSimulationTime);
        Check(kl.Context.Run.EndReason == SimuLean.RunEndReason.Finished && !kl.Context.Run.Stalled,
              $"blocks from a list, all taken: kits left over are a finished run ({kl.Context.Run.EndReason} at {kl.GetSimulationTime()}; {string.Join(" | ", kl.Context.Run.Waiting)})");

        // and a night is not waited for, only to cut kits that nobody will take
        var shifted = YardWithCutter(100);
        shifted.StartDateTime = "2027-01-04 15:22";
        shifted.TimeUnitSeconds = 60;
        shifted.MaxSimulationTime = 20000;
        var s = new SimuLean.Serialization.DowntimeConfig("shift", "Shift", "team");
        s.Set("shiftPattern", "Mon-Sun 08:00-16:00");
        s.Set("mode", "Immediate");
        shifted.Downtimes.Add(s);
        var night = RunConfig(shifted);
        Check(night.results.Info.EndReason == "Finished" && night.clock.GetSimulationTime() < 100,
              $"the run does not go on the next day for them ({night.results.Info.EndReason} at {night.clock.GetSimulationTime()})");
    }

    // ── stalls beside generators that always have a next event ───────────

    static (SimuLean.Results.RunResults results, SimClock clock, SimuLean.Headless.HeadlessModelFactory model) RunConfig(SimuLean.Serialization.SimulationConfig c)
    {
        var clock = new SimClock(c.Seed);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(c);
        model.StartModel();
        var oldSink = SimLog.WarningSink;
        SimLog.WarningSink = w => { };
        try { clock.AdvanceClock(c.MaxSimulationTime); } finally { SimLog.WarningSink = oldSink; }
        return (SimuLean.Results.RunResults.Capture(model), clock, model);
    }

    static void TestDeadlockBesideBackgroundGenerators()
    {
        // 6 items through srv into a dead-end buffer of 2: a deadlock once the last arrival is in (t = 5)
        var plain = RunConfig(SimuLean.Testing.ReferenceModels.DeadlockDeadEnd());
        double at = plain.clock.Context.Run.DeadlockTime;
        Check(plain.clock.Context.Run.Deadlocked && at < 10, $"the plain model deadlocks early ({at})");

        void Beside(string what, SimuLean.Serialization.DowntimeConfig dt)
        {
            foreach (bool whenEmpty in new[] { false, true })
            {
                var c = SimuLean.Testing.ReferenceModels.DeadlockDeadEnd();
                c.Downtimes.Add(dt);
                c.StopWhenEmpty = whenEmpty;
                var r = RunConfig(c);
                var run = r.clock.Context.Run;
                Check(run.Deadlocked, $"{what}: the deadlock is reported");
                Near(run.DeadlockTime, at, $"{what}: reported at the Idle point, as without the generator", 1e-9);
                if (whenEmpty)
                {
                    Check(r.results.Info.EndReason == "Deadlock", $"{what}, stop when empty: the run ends on the deadlock ({r.results.Info.EndReason})");
                    Near(r.clock.GetSimulationTime(), at, $"{what}, stop when empty: it ends there", 1e-9);
                }
                else Near(r.clock.GetSimulationTime(), c.MaxSimulationTime, $"{what}: without an end condition the run goes on to its horizon", 1e-9);
            }
        }
        // a calendar MTBF on the blocked station: its next failure is a background event, the repair is not
        var mtbf = new SimuLean.Serialization.DowntimeConfig("fail", "MtbfMttr", "srv");
        mtbf.Set("timeToFailure", "Constant~3");   // the first failure at 3, before the deadlock; repaired at 4; then every 4
        mtbf.Set("timeToRepair", "Constant~1");
        Beside("calendar MTBF", mtbf);
        var periodic = new SimuLean.Serialization.DowntimeConfig("pm", "Periodic", "srv");
        periodic.Set("periodicPeriod", 7.0);
        periodic.Set("periodicDuration", 1.0);
        periodic.Set("periodicFirst", 20.0);    // the first stop after the deadlock
        Beside("periodic downtime", periodic);
        var early = new SimuLean.Serialization.DowntimeConfig("pm", "Periodic", "srv");
        early.Set("periodicPeriod", 10.0);
        early.Set("periodicDuration", 0.5);
        early.Set("periodicFirst", 3.2);        // a stop running from 3.2 to 3.7, before the deadlock
        Beside("periodic downtime stopping before", early);
    }

    static void TestNoProgressEndCondition()
    {
        // the dead-end deadlock beside a periodic clock signal: the signal's ticks are foreground (a reaction may release
        // items), so the Idle check never runs and the deadlock is not reported
        SimuLean.Serialization.SimulationConfig WithTicks(double noProgressFor)
        {
            var c = SimuLean.Testing.ReferenceModels.DeadlockDeadEnd();
            var tick = new SimuLean.Serialization.ReactionConfig("tick");
            tick.Set("signal", "Every");
            tick.Set("period", 7.0);
            c.Reactions.Add(tick);
            c.StopWhenNoProgressFor = noProgressFor;
            return c;
        }
        var off = RunConfig(WithTicks(0));
        Check(!off.clock.Context.Run.Deadlocked && off.results.Info.EndReason == "Horizon",
              $"off: the ticks hide the deadlock up to the horizon ({off.results.Info.EndReason})");
        double last = SimuLean.Headless.RunMonitor.LastMovement(off.model.GetAllElements().Values);
        Check(last > 0 && last < 10, $"the last movement is early ({last})");

        var on = RunConfig(WithTicks(50));
        var run = on.clock.Context.Run;
        Check(on.results.Info.EndReason == "NoProgress", $"on: the run ends for lack of progress ({on.results.Info.EndReason})");
        Near(on.clock.GetSimulationTime(), last + 50, "on: it ends T after the last movement", 1e-9);
        Near(run.NoProgressTime, last + 50, "on: the time is recorded", 1e-9);
        Check(run.NoProgress && !run.Stalled && !run.Deadlocked, "on: flagged as no progress (not the Idle rule's stall / deadlock)");
        Check(run.Waiting.Exists(w => w.StartsWith("srv: BLOCKED")), $"on: the waiting elements are named ({string.Join(" | ", run.Waiting)})");
        Near(on.results.Find(SimuLean.Results.ResultScope.Model, "model")[SimuLean.Results.ResultMetrics.NoProgressTime], last + 50, "on: model.no_progress_time");
        Check(!off.results.Find(SimuLean.Results.ResultScope.Model, "model").TryGet(SimuLean.Results.ResultMetrics.NoProgressTime, out _),
              "off: no no_progress_time in the results");
        var d = SimuLean.Headless.ModelDiagnosis.Of(on.model, on.clock);
        Check((string)d["endReason"] == "NoProgress" && d["noProgress"] is double, "the diagnosis gives the end reason");

        // a model that keeps moving: the option changes nothing (same statistics, same end)
        var basicOff = SimuLean.Testing.ReferenceModels.BasicLine();
        var basicOn = SimuLean.Testing.ReferenceModels.BasicLine();
        basicOn.StopWhenNoProgressFor = 30;
        var a = RunConfig(basicOff); var b = RunConfig(basicOn);
        Check(b.results.Info.EndReason == "Horizon", $"a moving model is not ended ({b.results.Info.EndReason})");
        bool same = true;
        foreach (var o in a.results.Of(SimuLean.Results.ResultScope.Element))
        {
            var ob = b.results.Find(SimuLean.Results.ResultScope.Element, o.Id);
            foreach (var kv in o.Metrics) if (ob == null || !ob.TryGet(kv.Key, out double v) || v != kv.Value) same = false;
        }
        Check(same, "a moving model: identical statistics with the option on");

        // a night off shift is no lack of progress (T = 2 h, nights of 16 h): every job is done and the run ends empty
        var night = SimuLean.Testing.ReferenceModels.ShiftNightModel();
        night.StopWhenNoProgressFor = 120;
        var n = RunConfig(night);
        Check(n.results.Info.EndReason == "Empty", $"shift: the run ends empty, not at the first night ({n.results.Info.EndReason})");
        Near(n.clock.GetSimulationTime(), 52 * 60, "shift: at the last job", 1e-6);
        // with a periodic signal too (no Idle at all): the jobs are all done, nothing waits, the run goes to its horizon
        var nightTicks = SimuLean.Testing.ReferenceModels.ShiftNightModel();
        nightTicks.StopWhenNoProgressFor = 120;
        var t2 = new SimuLean.Serialization.ReactionConfig("tick");
        t2.Set("signal", "Every");
        t2.Set("period", 30.0);
        nightTicks.Reactions.Add(t2);
        var nt = RunConfig(nightTicks);
        Check(nt.results.Info.EndReason == "Horizon" && nt.results.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input] == 20,
              $"shift + ticks: all 20 jobs done over the nights, no false end ({nt.results.Info.EndReason})");

        // invalid settings fail the build
        bool threw = false;
        try { RunConfig(WithTicks(-1)); } catch (ArgumentException) { threw = true; }
        Check(threw, "a negative time fails");
    }

    static void TestDeadlockThroughList()
    {
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(SimuLean.Testing.ReferenceModels.YardListDeadlock());
        model.StartModel();
        clock.AdvanceClock(200);
        var run = clock.Context.Run;
        string all = string.Join(" | ", run.Waiting);
        Check(run.Deadlocked, "deadlocked: " + all);
        Check(run.Waiting.Exists(w => w.StartsWith("bayA: RECEIVING") && w.Contains("waits for components from list yardList") && !w.Contains("erected")),
              "bayA waits for its component list, not downstream: " + all);
        Check(run.Waiting.Exists(w => w.StartsWith("yard:") && w.Contains("waits for list yardList (pulled by bayA, bayB)")), "the yard waits for the list's pullers: " + all);
    }

    static void TestCombinerStarved()
    {
        string warned = null, info = null;
        var oldSink = SimLog.WarningSink;
        var oldInfo = SimLog.InfoSink;
        SimLog.WarningSink = w => warned = w;
        SimLog.InfoSink = m => { if (m.Contains("Finished")) info = m; };
        try
        {
            var cfg = SimuLean.Testing.ReferenceModels.CombinerStarved();
            var clock = new SimClock(cfg.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            clock.AdvanceClock(cfg.MaxSimulationTime);
            var r = SimuLean.Results.RunResults.Capture(model);
            var m = r.Find(SimuLean.Results.ResultScope.Model, "model");
            Check(r.Find(SimuLean.Results.ResultScope.Element, "erected")[SimuLean.Results.ResultMetrics.Input] == 2
                  && model.Find("assembly").GetQueueLength() == 1 && model.Find("rack").GetQueueLength() == 1, $"both blocks out; a kit left in the Combiner and one in the rack (asm q={model.Find("assembly").GetQueueLength()} content={model.Find("assembly").GetStatsContentCurrent()} in={model.Find("assembly").GetStatsInputCount()} out={model.Find("assembly").GetStatsOutputCount()} state={model.Find("assembly").CurrentState.Name}; rack q={model.Find("rack").GetQueueLength()})");
            Check(m[SimuLean.Results.ResultMetrics.Deadlocked] == 0 && m[SimuLean.Results.ResultMetrics.Stalled] == 0 && warned == null,
                  "kits waiting for a block that will never come: not a deadlock, not a stall (no material)");
            Check(m.TryGet(SimuLean.Results.ResultMetrics.FinishTime, out double fin) && m[SimuLean.Results.ResultMetrics.Makespan] == fin,
                  $"finished when the last block is out ({fin})");
            Check(info != null && info.Contains("assembly: ") && info.Contains("waits for its main input prep") && !info.Contains("waits for erected"),
                  $"the Combiner holding kits only is reported waiting for its main input, upstream: {info}");

            // with a main item that will never be completed it is still a stall (material missing is the main's parts)
            var stall = SimuLean.Testing.ReferenceModels.StallCombiner();
            var clock2 = new SimClock(stall.Seed);
            var model2 = new SimuLean.Headless.HeadlessModelFactory(clock2);
            model2.BuildModel(stall);
            model2.StartModel();
            clock2.AdvanceClock(1000);
            Check(clock2.Context.Run.Stalled && clock2.Context.Run.Waiting.Count == 1 && clock2.Context.Run.Waiting[0].StartsWith("comb:")
                  && !clock2.Context.Run.Waiting[0].Contains("main input"), $"a main item waiting for parts stays a stall ({string.Join(" | ", clock2.Context.Run.Waiting)})");

        }
        finally { SimLog.WarningSink = oldSink; SimLog.InfoSink = oldInfo; }
    }

    static void TestFinishedWithSurplus()
    {
        SimuLean.Results.RunResults Run(SimuLean.Serialization.SimulationConfig cfg)
        {
            var clock = new SimClock(cfg.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            clock.AdvanceClock(cfg.MaxSimulationTime);
            return SimuLean.Results.RunResults.Capture(model);
        }
        string warned = null;
        var oldSink = SimLog.WarningSink;
        SimLog.WarningSink = w => { if (!w.Contains("no way out")) warned = w; };   // its hull is a stock: told at the build
        try
        {
            var done = Run(SimuLean.Testing.ReferenceModels.FinishWithSurplus());
            var m = done.Find(SimuLean.Results.ResultScope.Model, "model");
            double hull = done.Find(SimuLean.Results.ResultScope.Element, "hull1")[SimuLean.Results.ResultMetrics.Input]
                          + done.Find(SimuLean.Results.ResultScope.Element, "hull2")[SimuLean.Results.ResultMetrics.Input];
            Check(hull == 4, $"the 4 blocks reach the hull ({hull})");
            Check(!done.Info.Deadlocked && m[SimuLean.Results.ResultMetrics.Deadlocked] == 0 && m[SimuLean.Results.ResultMetrics.Stalled] == 0 && warned == null,
                  "kits left behind a full rack by an unlimited source: not a deadlock, not a stall, not warned (#26)");
            Check(done.Info.EndReason == "Finished" && m[SimuLean.Results.ResultMetrics.FinishTime] == done.Info.EndTime,
                  $"\"when empty\" ends the finished run ({done.Info.EndReason} at {done.Info.EndTime})");
            Check(m.TryGet(SimuLean.Results.ResultMetrics.Makespan, out double span) && span == done.Info.EndTime && span < 100,
                  $"makespan = the last entry into the hull, without a sink ({span}) (#27)");

            var byHull = Run(SimuLean.Testing.ReferenceModels.EndAtStorage());
            Check(byHull.Info.EndReason == "StopAtCount" && byHull.Info.EndTime == span,
                  $"end condition on the hull queues (any elements): stops at the 4th block ({byHull.Info.EndTime}) (#27)");
        }
        finally { SimLog.WarningSink = oldSink; }
    }

    static void TestRunControl()
    {
        SimuLean.Results.RunResults Run(SimuLean.Serialization.SimulationConfig cfg, double until)
        {
            var clock = new SimClock(cfg.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            clock.AdvanceClock(until);
            return SimuLean.Results.RunResults.Capture(model);
        }
        var stopped = Run(SimuLean.Testing.ReferenceModels.EndAtSinkCount(), 2000);
        double end = stopped.Info.EndTime;
        var sink = stopped.Find(SimuLean.Results.ResultScope.Element, "sink");
        Check(sink[SimuLean.Results.ResultMetrics.Input] == 500 && stopped.Info.EndReason == "StopAtCount" && end < 2000,
              $"stops at the 500th item (t = {end}, {stopped.Info.EndReason})");
        Check(stopped.Find(SimuLean.Results.ResultScope.Model, "model")[SimuLean.Results.ResultMetrics.Makespan] == end, "makespan = the stop time");
        // the same model run without the end condition up to that time gives the same statistics
        var plain = SimuLean.Testing.ReferenceModels.BasicLine();
        var upTo = Run(plain, end);
        bool same = true;
        foreach (var o in upTo.Objects)
        {
            if (o.Scope == SimuLean.Results.ResultScope.Model) continue;
            var other = stopped.Find(o.Scope, o.Id);
            foreach (var m in o.Metrics) same &= other != null && other.TryGet(m.Key, out double v) && Math.Abs(v - m.Value) < 1e-9;
        }
        Check(same, "every statistic equals a run to the stop time without the condition");

        var empty = Run(SimuLean.Testing.ReferenceModels.EndWhenEmpty(), 5000);
        Check(empty.Info.EndReason == "Empty" && empty.Info.EndTime < 400 && empty.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input] == 300,
              $"model empty: stops when the 300 items are out (t = {empty.Info.EndTime})");

        string warned = null;
        var oldSink = SimLog.WarningSink;
        SimLog.WarningSink = w => warned = w;
        try
        {
            var flagged = Run(SimuLean.Testing.ReferenceModels.DeadlockDeadEnd(), 1000);
            Check(flagged.Info.Deadlocked && flagged.Info.EndReason == "Horizon" && flagged.Info.EndTime == 1000, "deadlock flagged; without an end condition the run goes on");
            Check(flagged.Info.Waiting.Count == 2 && flagged.Info.Waiting[1] == "buffer: full (2/2), no outputs" && flagged.Info.Waiting[0].StartsWith("srv: BLOCKED") && flagged.Info.Waiting[0].Contains("waits for buffer"),
                  $"the waiting elements and what they wait for: {string.Join(" | ", flagged.Info.Waiting)}");
            Check(warned != null && warned.Contains("Deadlock at t = 5"), $"warned once: {warned}");
            var stopCfg = SimuLean.Testing.ReferenceModels.DeadlockDeadEnd();
            stopCfg.StopWhenEmpty = true;
            var stopAtDeadlock = Run(stopCfg, 1000);
            Check(stopAtDeadlock.Info.EndReason == "Deadlock" && stopAtDeadlock.Info.EndTime == 5, $"\"when empty\" also stops at a deadlock (t = {stopAtDeadlock.Info.EndTime})");

            warned = null;
            var stalled = Run(SimuLean.Testing.ReferenceModels.StallCombiner(), 1000);
            var model = stalled.Find(SimuLean.Results.ResultScope.Model, "model");
            Check(!stalled.Info.Deadlocked && model[SimuLean.Results.ResultMetrics.Stalled] == 1 && model[SimuLean.Results.ResultMetrics.StallTime] == 20 && warned == null,
                  "a starved kit stalls (nothing blocked): flagged, not a deadlock, not warned");
            var stopStall = SimuLean.Testing.ReferenceModels.StallCombiner();
            stopStall.StopWhenEmpty = true;
            var stopAtStall = Run(stopStall, 1000);
            Check(stopAtStall.Info.EndReason == "Stalled" && stopAtStall.Info.EndTime == 20, $"\"when empty\" stops when it stalls (t = {stopAtStall.Info.EndTime})");
        }
        finally { SimLog.WarningSink = oldSink; }

        bool threw = false;
        try { var bad = SimuLean.Testing.ReferenceModels.BasicLine(); bad.StopAt.Add("nope"); bad.StopAtCount = 1; Run(bad, 10); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "an end condition on a missing element fails the build");
    }

    static void TestDeadlockNamesFullBufferAtRest()
    {
        // srv blocked behind a dead-end buffer of 2: the buffer waits for nothing, but it is what holds srv up
        var r = RunConfig(SimuLean.Testing.ReferenceModels.DeadlockDeadEnd());
        var run = r.clock.Context.Run;
        Check(run.Deadlocked, "the dead end deadlocks");
        Check(run.Waiting.Exists(w => w.StartsWith("srv: BLOCKED")), $"the blocked feeder is named ({string.Join(" | ", run.Waiting)})");
        Check(run.Waiting.Contains("buffer: full (2/2), no outputs"), $"the full buffer at rest is named ({string.Join(" | ", run.Waiting)})");
        Check(r.results.Info.Waiting.Contains("buffer: full (2/2), no outputs"), "the results carry it");
    }
}
