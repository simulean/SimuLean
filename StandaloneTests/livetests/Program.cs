// The live interface's engine side (SimuLean.Results.Live): KPI display records (parse, check at build, status,
// format), metric paths, the KPI series of SeriesRecorder (the run unchanged), the opt-in capture of the model now
// (NowState: results and exports keep their shape), the view model LiveSummary (tiles, ranking, likely bottleneck,
// areas, queues, teams, stops, legend, default tiles) and the design tokens (UiTokens, the generated style sheet).
// Run: dotnet run  (from StandaloneTests/livetests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Results;
using SimuLean.Results.Charts;
using SimuLean.Results.Live;
using SimuLean.Serialization;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static bool Near(double a, double b, double tol = 1e-9) => Math.Abs(a - b) <= tol * Math.Max(1, Math.Abs(b));

    static string Fails(Action a)
    {
        try { a(); return null; }
        catch (FormatException e) { return e.Message; }
    }

    static readonly string[] AutomotiveDisplays =
    {
        "jobs_per_hour: label=\"Jobs per hour\" unit=/h format=N1 target=55 warn=50",
        "oee: label=OEE format=P1 target=0.85 warn=0.75",
        "wip: label=\"WIP · bodies\" format=N0 better=lower target=60",
        "shipping.input: label=Shipped format=N0 better=none show=video",
        "team:maintenance.utilization: label=Maintenance format=P0 trend=arrow",
    };

    static (HeadlessModelFactory model, SimClock clock) Build(SimulationConfig cfg, int seed = 4401)
    {
        var clock = new SimClock(seed);
        var model = new HeadlessModelFactory(clock);
        model.BuildModel(cfg);
        model.StartModel();
        return (model, clock);
    }

    static void TestDisplayRecords()
    {
        var d = KpiDisplay.Parse("jobs_per_hour: label=\"Jobs per hour\" unit=/h format=N1 target=55 warn=50 better=higher trend=sparkline show=both colour=#1D9E75");
        Check(d.Name == "jobs_per_hour" && d.Label == "Jobs per hour" && d.Unit == "/h" && d.Format == "N1" && d.Target == 55 && d.Warn == 50
              && d.Better == KpiBetter.Higher && d.Trend == KpiTrend.Sparkline && d.Show == KpiShow.Both && d.Colour == 0x1D9E75,
              "a full record: every key read, a quoted label with blanks");
        var bare = KpiDisplay.Parse("oee");
        Check(bare.Name == "oee" && bare.Label == "oee" && bare.Unit == "" && double.IsNaN(bare.Target) && bare.Better == KpiBetter.Higher
              && bare.Trend == KpiTrend.Sparkline && bare.Show == KpiShow.Both && bare.Colour == -1, "a bare name: the defaults");
        Check(KpiDisplay.Parse("oee: format=P1").Unit == "%" && KpiDisplay.Parse("oee: format=P1 unit=pct").Unit == "pct", "a percent format implies the unit % unless one is given");
        var path = KpiDisplay.Parse("team:Ops.utilization: format=P0");
        Check(path.Name == "team:Ops.utilization" && path.Format == "P0", "a metric path with ':' inside is the name (the record's ':' is followed by a blank)");
        Check(KpiDisplay.Parse("lead: better=LOWER trend=None show=Video").Better == KpiBetter.Lower, "enum values ignore case");
        Check(KpiDisplay.Parse("Paint Booth.utilization: format=P0").Name == "Paint Booth.utilization", "an element name with blanks");

        foreach (var (rec, needle) in new[]
        {
            ("oee: lable=OEE", "unknown key 'lable'"), ("oee: format=F2", "format 'F2'"), ("oee: warn=0.7", "warn needs a target"),
            ("oee: target=0.85 warn=0.9", "on the good side"), ("lead: better=lower target=8 warn=6", "on the good side"),
            ("oee: target=high", "target 'high' is not a number"), ("oee: better=more", "better 'more'"), ("oee: colour=green", "colour 'green'"),
            ("oee: label=\"OEE", "not closed"), (": label=x", "start with the KPI"), ("oee: label", "not key=value"),
        })
            Check(Fails(() => KpiDisplay.Parse(rec))?.Contains(needle) == true, $"'{rec}' fails naming the problem ({needle}): {Fails(() => KpiDisplay.Parse(rec))}");
        Check(Fails(() => KpiDisplay.ParseAll(new[] { "oee", "oee: format=P1" }))?.Contains("twice") == true, "a name given twice fails");
        Check(KpiDisplay.ParseAll(new[] { "", "  " }) == null && KpiDisplay.ParseAll(null) == null, "no records: null");
        Console.WriteLine("- KPI display records: keys, defaults, quoted values, errors that name the problem");

        var hi = KpiDisplay.Parse("x: target=55 warn=50");
        Check(hi.StatusOf(56) == KpiStatus.Good && hi.StatusOf(55) == KpiStatus.Good && hi.StatusOf(52) == KpiStatus.Warn
              && hi.StatusOf(50) == KpiStatus.Warn && hi.StatusOf(49.9) == KpiStatus.Bad && hi.StatusOf(double.NaN) == KpiStatus.None,
              "higher is better: on target, in the warning band, off target, no value");
        var lo = KpiDisplay.Parse("x: better=lower target=8 warn=9");
        Check(lo.StatusOf(7) == KpiStatus.Good && lo.StatusOf(8.5) == KpiStatus.Warn && lo.StatusOf(9.4) == KpiStatus.Bad, "lower is better");
        Check(KpiDisplay.Parse("x: target=8").StatusOf(7) == KpiStatus.Bad && KpiDisplay.Parse("x: better=lower target=8").StatusOf(9) == KpiStatus.Bad,
              "no warning threshold: off target is bad at once");
        Check(KpiDisplay.Parse("x").StatusOf(3) == KpiStatus.None && KpiDisplay.Parse("x: better=none target=3").StatusOf(1) == KpiStatus.None,
              "no target, or better=none: no status");

        Check(KpiDisplay.FormatNumber(52.44, "N1") == "52.4" && KpiDisplay.FormatNumber(0.7821, "P1") == "78.2" && KpiDisplay.FormatNumber(1203, "N0") == "1 203",
              "formats: fixed decimals, a fraction as percent, thin-space thousands");
        Check(KpiDisplay.FormatNumber(312, "") == "312" && KpiDisplay.FormatNumber(9.43, "") == "9.43" && KpiDisplay.FormatNumber(52.44, "") == "52.4"
              && KpiDisplay.FormatNumber(152.4, "") == "152", "no format: decimals by magnitude");
        Check(KpiDisplay.FormatNumber(double.NaN, "N1") == "–" && KpiDisplay.FormatNumber(-2.5, "N1") == "−2.5", "NaN as a dash, a true minus sign");
        Console.WriteLine("- KPI status against target and warning threshold; number formats");

        var kpis = new HashSet<string> { "oee" };
        Check(MetricPath.TryParse("oee", kpis, out var p1) && p1.Scope == ResultScope.Model && p1.Metric == "kpi:oee", "a KPI's name is model.kpi:name");
        Check(MetricPath.TryParse("Exit.output", kpis, out var p2) && p2.Scope == ResultScope.Element && p2.Target == "Exit" && p2.Metric == "output", "an element path");
        Check(MetricPath.TryParse("team:Ops.utilization", kpis, out var p3) && p3.Scope == ResultScope.Team && p3.Target == "Ops", "a team path");
        Check(MetricPath.TryParse("list:Orders.content", kpis, out var p4) && p4.Scope == ResultScope.List, "a list path");
        Check(MetricPath.TryParse("model.makespan", kpis, out var p5) && p5.Scope == ResultScope.Model && p5.Metric == "makespan", "a model statistic");
        Check(MetricPath.TryParse("Line 1.a.state:BLOCKED", kpis, out var p6) && p6.Target == "Line 1.a" && p6.Metric == "state:BLOCKED",
              "the target is split at the last '.' (a dotted element name, a state)");
        Check(!MetricPath.TryParse("nothing", kpis, out _) && !MetricPath.TryParse("Exit.", kpis, out _) && !MetricPath.TryParse("bogus:X.y", kpis, out _),
              "no KPI and no path: refused");
        Console.WriteLine("- Metric paths: KPIs, elements, teams, lists, the model");
    }

    static void TestBuildCheck()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        cfg.KpiDisplay.AddRange(AutomotiveDisplays);
        var (model, _) = Build(cfg);
        Check(model.KpiDisplays != null && model.KpiDisplays.Count == AutomotiveDisplays.Length && model.KpiDisplays[1].Label == "OEE",
              "the display records of a model are parsed at build, in order");
        Check(new HeadlessModelFactory(new SimClock(1)).BuildModel(ReferenceModels.BasicLine()) != null, "a model without records builds");
        foreach (var (rec, needle) in new[]
        {
            ("oeee: format=P1", "neither a model KPI"), ("shiping.input", "no element 'shiping'"), ("shipping.outputs", "no statistic 'outputs'"),
            ("team:maint.utilization", "no team 'maint'"), ("team:maintenance.busyness", "no statistic 'busyness'"),
            ("model.speed", "no statistic 'speed'"), ("team:maintenance.waiting", "no statistic 'waiting'"), ("downtime:nope.stops", "no downtime 'nope'"), ("oee: format=Q1", "format 'Q1'"),
        })
        {
            var bad = ReferenceModels.AutomotivePlant();
            bad.KpiDisplay.Add(rec);
            string msg = Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(bad));
            Check(msg != null && msg.Contains(needle), $"a display naming what the model does not have fails the build ({needle}): {msg}");
        }
        var two = ReferenceModels.AutomotivePlant();
        two.KpiDisplay.Add("nope1"); two.KpiDisplay.Add("nope2");
        string both = Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(two));
        Check(both != null && both.Contains("nope1") && both.Contains("nope2"), "every unresolved name is reported at once");
        var ok = ReferenceModels.AutomotivePlant();
        ok.KpiDisplay.AddRange(new[] { "downtime:line_failures.stops", "weld1.state:BREAKDOWN", "resource:" + ok.ResourceTeams[0].Members[0].Name + ".utilization", "model.makespan", "model.kpi:oee" });
        Check(Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(ok)) == null, "downtime, state, resource and model paths resolve");
        // what a study metric reads, a tile can show: a team's fleet distances, preemptions and energy; a downtime on several
        // targets by each target's result object, by id (Id@target) and by name (Name@target, the name holding ':')
        Check(MetricPath.TeamStatistics.OrderBy(s => s).SequenceEqual(SimuLean.Optimization.MetricCatalog.TeamMetricStatistics.OrderBy(s => s)),
              "the team statistics of a path are the study metrics' (" + string.Join(", ", MetricPath.TeamStatistics) + ")");
        var (built, _) = Build(ReferenceModels.AutomotivePlant());
        var weld = built.DowntimesById["weld_failures"][0];
        foreach (string p in new[] { "team:maintenance.distance", "team:maintenance.distance_empty", "team:maintenance.empty_trips",
                                     "team:maintenance.charge_avg", "team:maintenance.charging_avg", "team:maintenance.charges",
                                     $"downtime:weld_failures@{weld.Target.Name}.repairs", $"downtime:{weld.Name}@{weld.Target.Name}.repair_wait_avg" })
            Check(KpiDisplayCheck.Problem(p, built) == null, $"'{p}' is a display path: {KpiDisplayCheck.Problem(p, built)}");
        var single = ReferenceModels.AutomotivePlant();
        single.KpiDisplay.Add("downtime:line_failures@line.stops");
        Check(Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(single))?.Contains("no downtime") == true,
              "a downtime on one target has no Id@target object: that path fails the build");
        var still = new RunResults();
        still.Add(new ResultObject(ResultScope.Team, "maintenance", "maintenance", "team", null));
        MetricPath.TryParse("team:maintenance.distance", null, out var dist);
        MetricPath.TryParse("team:maintenance.charge_avg", null, out var charge);
        Check(dist.Read(still) == 0 && double.IsNaN(charge.Read(still)), "a team that does not move reads distance 0, and no mean charge without batteries (as a study metric)");
        var copy = ConfigCloner.DeepClone(cfg);
        Check(copy.KpiDisplay.SequenceEqual(cfg.KpiDisplay) && !ReferenceEquals(copy.KpiDisplay, cfg.KpiDisplay), "the config copy carries the records");
        string json = ConfigJson.Serialize(cfg);
        Check(ConfigJson.Deserialize(json).KpiDisplay.SequenceEqual(cfg.KpiDisplay), "the model exchange format round-trips the records");
        Console.WriteLine("- KPI display records checked at build against the model's KPIs and objects");
    }

    static void TestKpiSeries()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        var (plainModel, plainClock) = Build(cfg);
        plainClock.AdvanceClock(cfg.MaxSimulationTime);
        var plain = RunResults.Capture(plainModel, "auto");

        var (model, clock) = Build(ReferenceModels.AutomotivePlant());
        var rec = new SeriesRecorder(model, 900);
        rec.RunTo(cfg.MaxSimulationTime);
        var r = RunResults.Capture(model, "auto");
        rec.AddTo(r);
        bool same = plain.Objects.Count == r.Objects.Count;
        for (int i = 0; same && i < plain.Objects.Count; i++)
            same = plain.Objects[i].Metrics.SequenceEqual(r.Objects[i].Metrics);
        Check(same, "recording series with KPIs leaves every statistic of the run unchanged (KPIs draw no random number)");
        var oee = r.Series.FirstOrDefault(s => s.Scope == ResultScope.Model && s.Name == "model" && s.Metric == ResultMetrics.Kpi("oee"));
        var shipIn = r.Series.First(s => s.Name == "shipping" && s.Metric == ResultMetrics.Input);
        Check(oee != null && oee.Times.SequenceEqual(shipIn.Times), "a model KPI has a series, at the same interval ends as the elements'");
        Check(oee != null && Near(oee.Values.Last(), r.Find(ResultScope.Model, "model")[ResultMetrics.Kpi("oee")], 1e-12),
              "the KPI series' last point is the KPI the capture at the end gives");
        Check(r.Series.Any(s => s.Metric == ResultMetrics.Kpi("_observed")) && r.Series.Count(s => s.Scope == ResultScope.Model) == 8,
              "every KPI is recorded, helpers included (the interface hides '_' names)");
        var (m0, _) = Build(ReferenceModels.BasicLine(), 7);
        var r0 = new SeriesRecorder(m0, 50); r0.RunTo(300);
        Check(r0.Series.All(s => s.Scope != ResultScope.Model), "a model without KPIs records no model series");
        Console.WriteLine("- KPI series: one per model KPI, the run unchanged");
    }

    static void TestNowState()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        var (model, clock) = Build(cfg);
        clock.AdvanceClock(5 * 3600);
        var r = RunResults.Capture(model, "auto");
        Check(r.Now == null, "a capture holds no current states unless asked");
        var table = r.ToLongTable();
        var now = NowState.Capture(model, r);
        Check(r.Now == now && now.Time == clock.GetSimulationTime(), "NowState.Capture sets RunResults.Now at the clock's time");
        Check(r.ToLongTable().Rows.Count == table.Rows.Count, "the long table (exports, baselines) is unchanged by it");
        bool states = true;
        foreach (var e in model.GetAllElements().Values)
            states &= now.Elements.TryGetValue(e.Name, out var st) && st.State == e.CurrentState.Name && st.Since <= now.Time && st.Since == e.CurrentStateSince;
        Check(states, "every element's state now and since when, as its state tracker has them");
        var maint = model.Teams.Values.First(t => t.Name == "maintenance" || t.Name == null);
        var tn = now.Teams[maint.Name];
        Check(tn.Free + tn.Busy <= maint.Members.Count && tn.Waiting == maint.Requests.Count, "a team's free / busy members and requests waiting now");
        Check(now.Resources.Count == model.Executors.Count, "every resource's state now, by its results id");
        Console.WriteLine("- The model now: opt-in, beside the statistics, exports unchanged");
    }

    static void TestWipAboard()
    {
        double Wip(RunResults r) => LiveSummary.From(r).Tiles.First(x => x.Label == "WIP").Value;
        var models = ReferenceModels.All().ToDictionary(x => x.Key, x => x.Value);
        // models that neither join nor split items: what the sources gave less what the sinks took is in the model
        foreach (var (name, travels) in new[]
        {
            ("operator_pool", false), ("storage_stock_list_pull", false),                        // nobody carries, a crane carries what its storage holds
            ("transport", true), ("resource_transport", true), ("resource_walk_matrix", true),   // one load each
            ("resource_agv_traffic", true), ("riding_follow", true), ("reaction_handover", true),
            ("road_deliveries", true), ("store_rounds", true), ("shuttle_line", true),           // several loads per trip
            ("milk_run_two_tours", true),
            ("walking_patients", true),                                                          // on foot, or at a door
        })
        {
            var cfg = models[name];
            cfg.Kpis.Clear(); cfg.KpiDisplay.Clear(); cfg.WarmupTime = 0;
            var (model, clock) = Build(cfg);
            int aboard = 0; string wrong = null;
            for (double t = 7.3; t <= Math.Min(2000, cfg.MaxSimulationTime); t += 7.3)
            {
                clock.AdvanceClock(t);
                var r = RunResults.Capture(model, name);
                double Sum(string metric, Func<ResultObject, bool> of) => r.Of(ResultScope.Element).Where(o => o.Group.Length == 0 && of(o)).Sum(o => o.TryGet(metric, out double v) ? v : 0);
                double there = Sum(ResultMetrics.Output, o => o.Type.EndsWith("Source", StringComparison.Ordinal)) - Sum(ResultMetrics.Input, o => o.Type == "Sink");
                if (Wip(r) != there) aboard++;   // without the model at hand: the elements' content alone
                NowState.Capture(model, r);
                if (Wip(r) != there) wrong ??= $"t = {t}: {Wip(r)}, and {there} in the model";
            }
            Check(wrong == null && aboard > 0 == travels, $"{name}: the WIP has the loads on their way, each once ({aboard} looks with some; {wrong})");
        }
        // one at a door that does not open yet is counted once, by diagnose too
        var door = ReferenceModels.All().First(x => x.Key == "walking_patients").Value;
        door.Elements.Find(e => e.Id == "src").Set("walkBy.waitAtDoor", true);
        door.Elements.Find(e => e.Id == "wait").Set("capacity", 1);
        door.Elements.Find(e => e.Id == "room").Set("delayStrategy.uniformMin", 200.0); door.Elements.Find(e => e.Id == "room").Set("delayStrategy.uniformMax", 300.0);
        var (ward, wardClock) = Build(door);
        wardClock.AdvanceClock(1500);
        var seen = RunResults.Capture(ward, "ward");
        NowState.Capture(ward, seen);
        double inside = seen.Find(ResultScope.Element, "src")[ResultMetrics.Output] - seen.Find(ResultScope.Element, "exit")[ResultMetrics.Input];
        object told = ((Dictionary<string, object>)ModelDiagnosis.Of(ward, wardClock)["progress"])["itemsInModel"];
        Check(ward.WalkLinks.Any(l => l.Walks.Any(w => w.Waiting)) && Wip(seen) == inside && told.Equals((int)inside), $"at the door: WIP {Wip(seen)}, diagnose {told}, inside {inside}");
        // a gantry's load is in its stacker's content
        var (gantry, gantryClock) = Build(models["resource_gantry_stacker"]);
        bool same = true, carried = false;
        for (double t = 7.3; t <= 600; t += 7.3)
        {
            gantryClock.AdvanceClock(t);
            var r = RunResults.Capture(gantry, "gantry");
            double before = Wip(r);
            carried |= gantry.Executors.Any(e => e.Carried.Count > 0);
            NowState.Capture(gantry, r);
            same &= Wip(r) == before;
        }
        Check(same && carried, "what a stacker's gantry carries is counted once");
        Console.WriteLine("- The WIP of the default tiles counts what is aboard vehicles and trains, once");
    }

    static RunResults Synthetic()
    {
        var r = new RunResults();
        r.Info.EndTime = 7200; r.Info.TimeUnitSeconds = 1;
        r.Add(new ResultObject(ResultScope.Model, "model", "model", "Model")).Set(ResultMetrics.EndTime, 7200);
        ResultObject St(string name, params (string state, double share)[] shares)
        {
            var o = r.Add(new ResultObject(ResultScope.Element, name, name, "Server"));
            o.Set(ResultMetrics.Utilization, shares.Where(x => x.state == "PROCESSING").Sum(x => x.share));
            o.Set(ResultMetrics.Content, 1);
            foreach (var (s, v) in shares) o.Set(ResultMetrics.State(s), v);
            return o;
        }
        St("cut", ("PROCESSING", 0.55), ("BLOCKED", 0.40), ("IDLE", 0.05));
        St("paint", ("PROCESSING", 0.80), ("SETUP", 0.08), ("BREAKDOWN", 0.05), ("IDLE", 0.07));
        St("pack", ("PROCESSING", 0.45), ("IDLE", 0.55));
        St("weld", ("PROCESSING", 0.60), ("BLOCKED", 0.30), ("WAITING_FOR_REPAIR", 0.10));
        St("feed", ("PROCESSING", 0.20), ("STARVED", 0.80));
        var q1 = r.Add(new ResultObject(ResultScope.Element, "buf", "buf", "ItemsQueue")); q1.Set(ResultMetrics.Content, 9); q1.Set(ResultMetrics.ContentMax, 10); q1.Set(ResultMetrics.StayAvg, 30);
        var q2 = r.Add(new ResultObject(ResultScope.Element, "wide", "wide", "ItemsQueue")); q2.Set(ResultMetrics.Content, 20); q2.Set(ResultMetrics.ContentMax, 40);
        var l = r.Add(new ResultObject(ResultScope.List, "orders", "orders", "List")); l.Set(ResultMetrics.Content, 3); l.Set(ResultMetrics.ContentMax, 4); l.Set(ResultMetrics.WaitAvg, 12);
        r.Add(new ResultObject(ResultScope.Element, "src", "src", "InterArrivalSource")).Set(ResultMetrics.Content, 0);
        return r;
    }

    static void TestSummaryRanking()
    {
        var r = Synthetic();
        var s = LiveSummary.From(r);
        Check(s.Stations.Select(x => x.Name).SequenceEqual(new[] { "paint", "weld", "cut", "pack", "feed" }),
              $"stations ranked by their active share — busy, setup, down, waiting for repair; starved is waiting — not by utilisation ({string.Join(", ", s.Stations.Select(x => x.Name + ":" + x.Active.ToString("0.00")))})");
        Check(s.Bottleneck?.Name == "paint" && s.Stations[0].IsBottleneck && s.Stations.Count(x => x.IsBottleneck) == 1, "the most active station is the likely bottleneck, only it");
        Check(Near(s.Bottleneck.Active, 0.93) && s.BottleneckReason.StartsWith("active 93 %") && s.BottleneckReason.Contains("setup 8 %")
              && s.BottleneckReason.Contains("breakdown 5 %") && s.BottleneckReason.Contains("idle 7 %"), "the reason reads its shares: " + s.BottleneckReason);
        Check(s.Stations[0].States.Select(x => x.State).SequenceEqual(new[] { "PROCESSING", "SETUP", "BREAKDOWN", "IDLE" }), "state shares in the palette's order");
        Check(s.Stations.All(x => x.Name != "buf" && x.Name != "src"), "buffers and sources are not stations");
        var high = LiveSummary.From(r, null, new HudQuery { BottleneckMinActive = 0.95 });
        Check(high.Bottleneck == null && high.BottleneckReason == "" && high.Stations.All(x => !x.IsBottleneck), "below the threshold no station is marked");

        var q = new HudQuery { TopStations = 2, Areas = new Dictionary<string, string> { ["cut"] = "Body", ["weld"] = "Body", ["paint"] = "Paint", ["pack"] = "Final" } };
        q.PinnedElements.Add("cut");
        var g = LiveSummary.From(r, null, q);
        Check(g.Areas.Select(a => a.Name).SequenceEqual(new[] { "Paint", "Body" }), "areas in the order of their most constrained shown station; an area with no row shown is left out");
        Check(g.Areas.Sum(a => a.Rows.Count) == 3 && g.Areas.Last().Rows.Select(x => x.Name).SequenceEqual(new[] { "weld", "cut" }) && g.Areas.Last().Rows[1].IsPinned,
              "the top N rows plus the pinned one");
        var body = g.Areas.Last();
        Check(body.Stations == 2 && Near(body.Utilization, (0.55 + 0.60) / 2) && Near(body.Blocked, (0.40 + 0.30) / 2),
              "an area's roll-up covers all its stations, shown or not");
        Check(LiveSummary.From(r).Areas.Count == 1 && LiveSummary.From(r).Areas[0].Name == "", "no areas: one group");

        q.Capacities["buf"] = 12;
        var qs = LiveSummary.From(r, null, q);
        Check(qs.Queues.Select(x => x.Name).SequenceEqual(new[] { "buf", "orders", "wide" }) && qs.QueueCount == 3,
              $"queues fullest first: against the capacity when known, else the peak ({string.Join(", ", qs.Queues.Select(x => x.Name + ":" + x.Fill.ToString("0.00")))})");
        Check(Near(qs.Queues[0].Fill, 0.75) && qs.Queues[0].Capacity == 12 && qs.Queues[0].WaitAvg == 30 && double.IsNaN(qs.Queues[2].Capacity)
              && qs.Queues[1].Type == "List" && qs.Queues[1].WaitAvg == 12, "fill, capacity, wait of a buffer and a list");
        Check(LiveSummary.From(r, null, new HudQuery { TopQueues = 1 }).Queues.Count == 1, "top N queues");

        Check(s.LegendStates.SequenceEqual(new[] { "PROCESSING", "SETUP", "STARVED", "BLOCKED", "WAITING_FOR_REPAIR", "BREAKDOWN", "IDLE" }),
              "the legend lists the states present, in display order: " + string.Join(", ", s.LegendStates));
        Check(s.ActiveStops.Count == 0 && s.Stations.All(x => x.StateNow == "") && s.Teams.Count == 0, "without the model now: no current states");

        var now = new NowState(7200);
        now.SetElement("weld", "WAITING_FOR_REPAIR", 7000);
        now.SetElement("paint", "BREAKDOWN", 7100);
        now.SetElement("cut", "OFF_SHIFT", 6000);
        r.Now = now;
        var withNow = LiveSummary.From(r, null, q);
        Check(withNow.ActiveStops.Select(x => x.Element).SequenceEqual(new[] { "weld", "paint" }) && withNow.ActiveStops[0].Since == 7000,
              "stops in progress, oldest first; off shift is not a stop");
        Check(withNow.Areas.First(a => a.Name == "Body").DownNow == 1 && withNow.Stations.First(x => x.Name == "paint").StateNow == "BREAKDOWN",
              "a station's state now, an area's stations down now");
        Check(withNow.LegendStates.Contains("OFF_SHIFT"), "a state seen only now joins the legend");
        Console.WriteLine("- Live summary: ranking, likely bottleneck, areas, queues, legend, stops in progress");
    }

    static void TestTilesShowWarmingUpBeforeTheWarmupEnds()
    {
        var cfg = ReferenceModels.AutomotivePlant();   // warm-up 3600 s; its KPIs divide by observed()
        cfg.KpiDisplay.AddRange(AutomotiveDisplays);
        var (model, clock) = Build(cfg);
        clock.AdvanceClock(1800);
        var early = RunResults.Capture(model, "auto");
        Check(early.Info.WarmingUp && early.Info.WarmupPending == 3600 && early.Info.WarmupTime == 0, "a capture before the warm-up's end says the run is warming up");
        var s = LiveSummary.From(early, model.KpiDisplays);
        Check(s.Clock.WarmingUp && s.Tiles.Count > 0 && s.Tiles.All(t => t.WarmingUp && double.IsNaN(t.Value) && t.Text == LiveSummary.WarmingUpText
                                                               && t.Status == KpiStatus.None && t.Unit == "" && t.Trend.Count == 0),
              "before the warm-up's end every tile shows 'warming up', no value, status or trend: " + string.Join(", ", s.Tiles.Select(t => t.Name + "=" + t.Text)));
        Check(early.Find(ResultScope.Model, "model")[ResultMetrics.Kpi("jobs_per_hour")] >= 0, "a KPI over the observed time counts from the start until then, never over a negative time");
        var noRecords = LiveSummary.From(early);
        Check(noRecords.Tiles.All(t => t.WarmingUp), "tiles of the model's KPIs (no records) warm up too");
        Check(new[] { "Output", "WIP" }.All(l => LiveSummary.From(Bare(600, 900)).Tiles.Any(t => t.Label == l && t.WarmingUp)),
              "a model without KPIs: its default tiles warm up too");
        Check(!LiveSummary.From(Bare(1800, 0)).Clock.WarmingUp, "no warm-up: values from the start");

        clock.AdvanceClock(4200);
        var atEnd = LiveSummary.From(RunResults.Capture(model, "auto"), model.KpiDisplays);
        Check(!atEnd.Clock.WarmingUp && atEnd.Tiles.All(t => !t.WarmingUp) && atEnd.Tiles.All(t => t.Text != LiveSummary.WarmingUpText && !double.IsNaN(t.Value)),
              $"from the warm-up's end on: values ({atEnd.Tiles[0].Text})");

        // the captures change nothing: the run's final results equal those of a run never captured before
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var captured = RunResults.Capture(model, "auto");
        var (plain, plainClock) = Build(cfg);
        plainClock.AdvanceClock(cfg.MaxSimulationTime);
        var straight = RunResults.Capture(plain, "auto");
        var a = captured.Find(ResultScope.Model, "model");
        var b = straight.Find(ResultScope.Model, "model");
        Check(!captured.Info.WarmingUp && captured.Info.WarmupPending == 0 && captured.Info.WarmupTime == 3600
              && a.Metrics.Count == b.Metrics.Count && a.Metrics.All(kv => b.TryGet(kv.Key, out double v) && (v == kv.Value || (double.IsNaN(v) && double.IsNaN(kv.Value)))),
              "the final results are those of a run captured only at its end");
        Console.WriteLine("- KPI tiles: 'warming up' before the warm-up's end, values from it on, final results unchanged");
    }

    // a source → server → sink model with no KPI (the default tiles), captured at `at`
    static RunResults Bare(double at, double warmup)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 7200, WarmupTime = warmup };
        var src = new ElementConfig("src", "Source", "src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 10.0);
        var m = new ElementConfig("m", "MultiServer", "m");
        m.Set("capacity", 1); m.Set("delayStrategy.strategyType", "Constant"); m.Set("delayStrategy.constantValue", 8.0);
        c.Elements.Add(src); c.Elements.Add(m); c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src", "m", "General"));
        c.Connections.Add(new ConnectionConfig("m", "sink", "General"));
        var (model, clock) = Build(c, 1);
        clock.AdvanceClock(at);
        return RunResults.Capture(model, "bare");
    }

    static void TestSummaryTiles()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        cfg.KpiDisplay.AddRange(AutomotiveDisplays);
        var (model, clock) = Build(cfg);
        var rec = new SeriesRecorder(model, 600);
        rec.RunTo(cfg.MaxSimulationTime);
        var r = RunResults.Capture(model, "auto");
        rec.AddTo(r);
        NowState.Capture(model, r);
        var q = HudQueries.FromConfig(cfg);
        var s = LiveSummary.From(r, model.KpiDisplays, q);
        var mo = r.Find(ResultScope.Model, "model");
        Check(s.Tiles.Select(t => t.Name).SequenceEqual(new[] { "jobs_per_hour", "oee", "wip", "team:maintenance.utilization" }),
              "the HUD's tiles: the records shown on it, in order (a video-only record left out): " + string.Join(", ", s.Tiles.Select(t => t.Name)));
        var jph = s.Tiles[0];
        double v = mo[ResultMetrics.Kpi("jobs_per_hour")];
        var d0 = model.KpiDisplays[0];
        Check(jph.Label == "Jobs per hour" && jph.Value == v && jph.Text == d0.FormatValue(v) && jph.Unit == "/h" && jph.Status == d0.StatusOf(v)
              && jph.TargetText == "55.0", $"a tile: label, the capture's value, its text, unit, status and target ({jph.Text} {jph.Unit}, {jph.Status})");
        var oee = s.Tiles[1];
        Check(oee.Unit == "%" && oee.Text == KpiDisplay.FormatNumber(mo[ResultMetrics.Kpi("oee")], "P1"), "a percent tile");
        Check(jph.Trend.Count == 48 && Near(jph.Trend.Last(), v, 1e-12) && jph.TrendKind == KpiTrend.Sparkline,
              $"the trend: the KPI series' points ({jph.Trend.Count}), the last one the value now");
        var maint = s.Tiles[3];
        Check(maint.TrendKind == KpiTrend.Arrow && maint.Trend.Count > 0 && Near(maint.Value, r.Find(ResultScope.Team, "maintenance")[ResultMetrics.Utilization]),
              "a metric path tile reads the team's statistic and its series");
        var video = LiveSummary.From(r, model.KpiDisplays, new HudQuery { Surface = KpiShow.Video, MaxTiles = 2 });
        Check(video.Tiles.Count == 2 && video.MoreTiles.Any(t => t.Name == "shipping.input"), "a video's tiles include the video-only record; the rest go to 'more'");
        var pinned = LiveSummary.From(r, model.KpiDisplays, new HudQuery { PinnedKpis = new List<string> { "wip", "line.output" } });
        Check(pinned.Tiles[0].Name == "wip" && pinned.Tiles[1].Name == "line.output" && pinned.Tiles[1].Label == "line.output", "pinned tiles first; a pin without a record shows with the defaults");

        var noDisplays = LiveSummary.From(r);
        Check(noDisplays.Tiles.Select(t => t.Name).SequenceEqual(new[] { "jobs_per_hour", "availability", "performance", "quality", "oee", "sequence_adherence" })
              && noDisplays.MoreTiles.Single().Name == "wip", "no records: the model's KPIs, '_' helpers hidden, six in the strip");
        Check(noDisplays.Tiles[0].Label == "Jobs per hour" && noDisplays.Tiles[4].Label == "Oee", "a KPI without a record is labelled from its name");

        Check(s.Bottleneck != null && s.Stations.Count > 10 && s.Stations.All(x => !ResultMetrics.IsFlowOnly(x.Type)), "stations of the plant, a likely bottleneck");
        Check(s.Queues.Count == 5 && s.Queues.All(x => !double.IsNaN(x.Capacity) || x.Type == "Delay" || x.Type == "List" || x.Type == "StorageSystem" || x.Type == "LengthLimitedQueue" || x.Type == "ResequencingBuffer"), "queues with the capacities of the config (a list, a storage, a lane or a bank has no capacity key): " + string.Join(", ", s.Queues.Select(x => x.Name + "/" + x.Type + "/" + x.Capacity)));
        var team = s.Teams.First(t => t.Name == "maintenance");
        Check(team.MemberStates.Count == team.Members && team.Waiting >= 0, "a team's members by their state now, requests waiting");
        Check(s.Downtimes.Any(x => x.Name.StartsWith("weld_failures")) && s.Downtimes.Sum(x => x.Stops) > 0, "downtimes with their stops");
        Check(s.Clock.Time == cfg.MaxSimulationTime && s.Clock.WarmupTime == 3600 && s.Clock.Seed == r.Info.Seed, "the clock as captured");
        var weldStops = new MetricPath(ResultScope.Downtime, "weld_failures", ResultMetrics.Stops).Read(r);
        var perTarget = r.Of(ResultScope.Downtime).Where(o => o.Id.StartsWith("weld_failures@")).ToList();
        Check(perTarget.Count == 8 && weldStops == perTarget.Sum(o => o[ResultMetrics.Stops]), $"a downtime on several targets reads the sum of its targets ({weldStops})");
        double waits = perTarget.Sum(o => o.TryGet(ResultMetrics.RepairWaits, out double w) ? w : 0);
        double wavg = perTarget.Sum(o => (o.TryGet(ResultMetrics.RepairWaitAvg, out double a) ? a : 0) * (o.TryGet(ResultMetrics.RepairWaits, out double w) ? w : 0)) / waits;
        Check(Near(new MetricPath(ResultScope.Downtime, "weld_failures", ResultMetrics.RepairWaitAvg).Read(r), wavg), "its repair wait: the mean weighted by the crews arrived");
        var neverState = new MetricPath(ResultScope.Element, "shipping", ResultMetrics.State("BREAKDOWN"));
        Check(neverState.Read(r) == 0 && double.IsNaN(new MetricPath(ResultScope.Element, "nobody", ResultMetrics.Output).Read(r)),
              "a state never entered reads 0; an unknown object NaN");
        Check(s.Queues.Concat(LiveSummary.From(r, null, new HudQuery { TopQueues = 50 }).Queues).Any(x => x.Name == "bank" && x.Type == "ResequencingBuffer")
              && s.Stations.All(x => x.Name != "bank"), "a resequencing bank is a queue, not a station");
        Check(s.Bottleneck.Name == "line", "the paced line, processing most of the time, is the plant's likely bottleneck");
        Console.WriteLine("- Live summary: tiles from the display records, status, trend, surface, pins, the model's KPIs by default");

        // a model without KPIs: output, per hour, WIP, time in system, the likely bottleneck
        var (bl, blClock) = Build(ReferenceModels.BasicLine(), 7);
        blClock.AdvanceClock(1000);
        var br = RunResults.Capture(bl, "basic");
        var bs = LiveSummary.From(br);
        var sink = br.Find(ResultScope.Element, "sink");
        Check(bs.Tiles.Select(t => t.Label).SequenceEqual(new[] { "Output", "Output per hour", "WIP", "Time in system", "Likely bottleneck" }),
              "default tiles: " + string.Join(", ", bs.Tiles.Select(t => t.Label)));
        Check(bs.Tiles[0].Value == sink[ResultMetrics.Input] && Near(bs.Tiles[1].Value, sink[ResultMetrics.Input] / (1000 / 3600.0))
              && Near(bs.Tiles[3].Value, sink[ResultMetrics.TisAvg]) && bs.Tiles[3].Unit == "s",
              "output, per hour of the observed time, time in system in the model's unit");
        Check(bs.Tiles[2].Value == br.Find(ResultScope.Element, "q")[ResultMetrics.Content] + br.Find(ResultScope.Element, "srv")[ResultMetrics.Content],
              "WIP: the content now of everything but sources and sinks");
        Check(bs.Tiles[4].Text == "srv" && bs.Bottleneck?.Name == "srv", "the bottleneck tile names it");
        Console.WriteLine("- Default tiles of a model without KPIs");
    }

    static void TestTokens()
    {
        string dark = UiTokens.ToUss(UiTokens.Dark), light = UiTokens.ToUss(UiTokens.Light);
        var names = UiTokens.Dark.Colours.Select(c => c.Key).ToList();
        Check(names.SequenceEqual(UiTokens.Light.Colours.Select(c => c.Key)), "both themes name the same colours, in the same order");
        Check(names.All(n => dark.Contains("--sl-" + n + ":") && light.Contains("--sl-" + n + ":")), "every colour is a style-sheet variable");
        Check(ChartPalette.StateOrder.All(st => dark.Contains($"--sl-state-{st.ToLowerInvariant().Replace('_', '-')}: {UiTokens.State(st).Css};")),
              "the state colours are the charts' (ChartPalette)");
        var unknown = typeof(ElementState).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                                         | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(f => f.IsInitOnly && f.FieldType == typeof(ElementState)).Select(f => ((ElementState)f.GetValue(null)).Name)
            .Where(n => n != null && ChartPalette.StateSymbol(n) == "").Distinct().ToList();
        Check(unknown.Count == 0, "every state of the engine has a colour and a symbol of its own table: " + string.Join(", ", unknown));
        var memberStates = typeof(SimuLean.Resources.ResourceStates).GetFields().Where(f => f.IsStatic && f.FieldType == typeof(ElementState)).Select(f => ((ElementState)f.GetValue(null)).Name).ToList();
        var alike = memberStates.GroupBy(ChartPalette.StateColor).Where(g => g.Count() > 1).Select(g => string.Join(" = ", g)).ToList();
        Check(memberStates.Count > 10 && alike.Count == 0, "the states of a team's member can be told apart in one chart: " + string.Join("; ", alike));
        Check(dark.Contains("--sl-s1: 4px;") && dark.Contains("--sl-s6: 24px;") && dark.Contains("--sl-r-lg: 12px;") && dark.Contains("--sl-font-body: 13px;"),
              "spacing, radii and type scale");
        Check(UiTokens.Dark.Accent.Hex == "#5DCAA5" && UiTokens.Light.Accent.Hex == "#1D9E75" && UiTokens.Light.Text.Hex == "#04342C",
              "the accent and text come from the brand colours");
        Check(UiTokens.Dark.Wordmark == UiTokens.WordmarkDark && UiTokens.Light.Wordmark == UiTokens.WordmarkLight && UiTokens.WordmarkDark.MinHeight == 24,
              "the wordmark for each background, its minimum height");
        Check(UiColor.Rgb(0x0D1614, 0.86).Css == "rgba(13, 22, 20, 0.859)" && UiColor.Rgb(0x5DCAA5).Css == "rgb(93, 202, 165)"
              && UiColor.Rgb(0x5DCAA5, 0.16).Hex == "#5DCAA529", "colour forms: rgba / rgb / hex with alpha");
        Check(UiTokens.Dark.Status(KpiStatus.Good).Hex == UiTokens.Dark["good"].Hex && UiTokens.Dark.Status(KpiStatus.None).Hex == UiTokens.Dark["text-2"].Hex,
              "a status colour");
        // the Unity style sheets are UiTokens.ToUss written out (dotnet run -- --update-uss rewrites them)
        foreach (var theme in new[] { UiTokens.Dark, UiTokens.Light })
        {
            string path = TokenSheet(theme);
            string onDisk = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Replace("\r\n", "\n") : null;
            Check(onDisk == UiTokens.ToUss(theme), $"{System.IO.Path.GetFileName(path)} is UiTokens.ToUss({theme.Name}) (dotnet run -- --update-uss)");
        }
        Console.WriteLine("- Design tokens: themes, state colours, scales, brand, the generated style sheet");
    }

    static string TokenSheet(UiTheme theme)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Assets"))) dir = System.IO.Path.GetDirectoryName(dir);
        return System.IO.Path.Combine(dir ?? ".", "Assets", "SimuLean.Unity", "Resources", "SimuLean", "Hud",
                                      theme == UiTokens.Light ? "Tokens-Light.uss" : "Tokens-Dark.uss");
    }

    static void TestDataSources()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        cfg.Kpis.Add("colour_rows = rows('colour_changes')");
        cfg.Tables.Add(new DataTableConfig { Name = "orders", Source = DataSourceKind.File, File = "data/orders.xlsx", Sheet = "Week 47" });
        cfg.Tables.Add(new DataTableConfig { Name = "mix", Source = DataSourceKind.Sql, Sql = "SELECT * FROM mix" });
        var report = DataSourceReport.Describe(cfg);
        Check(report.Select(t => t.Name).SequenceEqual(new[] { "colour_changes", "orders", "mix" }), "every table, in the config's order");
        var colours = report[0];
        Check(colours.Kind == DataSourceKind.Inline && colours.Origin == "in the model" && colours.Rows == 3
              && colours.ColumnNames.SequenceEqual(new[] { "from", "to", "time" }), "an inline table: origin, rows, columns");
        Check(colours.Readers.Any(r => r.Kind == "Element" && r.Owner == "paint_booth" && r.Setting == "setup.matrix"),
              "a setting naming the table reads it: " + string.Join(", ", colours.Readers));
        Check(colours.Readers.Any(r => r.Kind == "Model" && r.Owner == "KPI colour_rows"), "a KPI calling rows('…') reads it");
        Check(report[1].Origin == "data/orders.xlsx › sheet Week 47" && report[1].Rows == -1 && report[1].File == "data/orders.xlsx"
              && report[1].Readers.Count == 0, "a file table not read yet, no reader");
        Check(report[2].Origin == "SELECT * FROM mix", "an SQL table's origin is its query");
        var mixed = ReferenceModels.AutomotivePlant();
        mixed.Tables.Add(new DataTableConfig { Name = "red", Columns = new Dictionary<string, List<string>> { ["x"] = new List<string> { "1" } } });
        mixed.Lists.Add(new ListConfig { Id = "orders", Name = "orders" });
        mixed.Lists.Find(l => l.Id == "orders").Fields.Add(new SimuLean.Collections.ListFieldSpec("due", SimuLean.Collections.ListFieldKind.Expression, "cell('red', 0, 'x')"));
        var red = DataSourceReport.Describe(mixed).First(t => t.Name == "red");
        Check(red.Readers.Any(r => r.Kind == "List" && r.Owner == "orders"), "a list's calculated field reads the table: " + string.Join(", ", red.Readers));
        Check(!red.Readers.Any(r => r.Kind == "Element"), "a label value 'red' (the source's colour pick) is not a reader: only table settings and data calls count");
        var preview = DataSourceReport.Preview(cfg.Tables[0], 2);
        Check(preview != null && preview.Rows.Count == 2 && preview.Columns.SequenceEqual(new[] { "from", "to", "time" })
              && (string)preview.Rows[1][2] == "12", "a preview: the first rows of the snapshot");
        Check(DataSourceReport.Preview(cfg.Tables[1]) == null && DataSourceReport.AsRead(cfg.Tables[0]).Rows.Count == 3,
              "no snapshot, no preview; as read: every row");
        var booth = colours.Readers.First(r => r.Owner == "paint_booth");
        Check(booth.Required.SequenceEqual(new[] { "from", "to", "time" }) && booth.Missing.Count == 0 && colours.ColumnsOk,
              "a setup matrix needs from / to / time, and has them");
        var broken = ReferenceModels.AutomotivePlant();
        broken.Tables[0].Columns.Remove("time");
        var brokenInfo = DataSourceReport.Describe(broken)[0];
        broken.Tables[0].Columns["Time"] = new List<string> { "1", "2", "3" };
        brokenInfo = DataSourceReport.Describe(broken)[0];
        Check(!brokenInfo.ColumnsOk && brokenInfo.Readers.First(r => r.Owner == "paint_booth").Missing.SequenceEqual(new[] { "time" }),
              "a missing column is named for its reader (names compared exactly, as the engine reads them: Time is not time)");
        var dt = ReferenceModels.AutomotivePlant();
        dt.Tables.Add(new DataTableConfig { Name = "stops", Columns = new Dictionary<string, List<string>> { ["start"] = new List<string> { "0" }, ["end"] = new List<string> { "60" } } });
        var stopsCfg = new DowntimeConfig("planned", "Timetable", "line");
        stopsCfg.Set("dataTable", "stops");
        stopsCfg.Set("endColumn", "end");
        dt.Downtimes.Add(stopsCfg);
        var stops = DataSourceReport.Describe(dt).First(t => t.Name == "stops").Readers.Single();
        Check(stops.Kind == "Downtime" && stops.Required.SequenceEqual(new[] { "start", "end" }) && stops.Missing.Count == 0,
              "a downtime timetable needs its start and its end (or duration) column, by the names it gives: " + string.Join(",", stops.Required));
        Check(DataSourceReport.Describe(ReferenceModels.BasicLine()).Count == 0, "a model without tables");
        Console.WriteLine("- Data sources: tables, origins, sizes, readers (settings and KPIs), previews");
    }

    // A named port is Owner.Port in every path (paced line station inputs and call-off ports): the study metric, the KPI
    // display path and stat() read the same value, the port object's in the results; a misspelt port names the ports.
    static void TestPortPaths()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        cfg.Kpis.Add("seats_in = stat('line.seats', 'input')");
        cfg.Kpis.Add("seat_orders = stat('line.seats.callOff', 'output')");
        var (model, clock) = Build(cfg);
        model.Clock.AdvanceClock(3 * 3600);
        var r = RunResults.Capture(model, "automotive_plant");
        var seats = r.FindPort("line.seats");
        var orders = r.FindPort("line.seats.callOff");
        Check(seats != null && seats.Group == "line" && orders != null, "the results find a port by its path name Owner.Port");
        double expected = seats != null && seats.TryGet(ResultMetrics.Input, out double v) ? v : double.NaN;
        Check(expected > 0, "the seats port received parts by now: " + expected);

        var metric = SimuLean.Optimization.Study.MetricOf("seats", "line.seats.input");
        Check(SimuLean.Optimization.MetricCatalog.Problem(metric, r, model) == null, "a port's statistic is a study metric: line.seats.input");
        Check(SimuLean.Optimization.MetricCatalog.Read(metric, r, model) == expected, "the study metric reads the port object's value");
        var callOff = SimuLean.Optimization.Study.MetricOf("orders", "line.seats.callOff.output");
        Check(SimuLean.Optimization.MetricCatalog.Problem(callOff, r, model) == null
              && orders != null && orders.TryGet(ResultMetrics.Output, out double ov)
              && SimuLean.Optimization.MetricCatalog.Read(callOff, r, model) == ov, "a port name with a dot (seats.callOff): the longest port first");
        Check(KpiDisplayCheck.Problem("line.seats.input", model) == null, "a port path is a KPI display path");
        Check(MetricPath.TryParse("line.seats.input", null, out var path) && path.Read(r) == expected, "the KPI display reads the port's value");
        Check(r.Find(ResultScope.Model, "model").TryGet(ResultMetrics.Kpi("seats_in"), out double kpi) && kpi == expected,
              "stat('line.seats', 'input') in a model KPI reads the same value");
        Check(r.Find(ResultScope.Model, "model").TryGet(ResultMetrics.Kpi("seat_orders"), out double kpiOrders) && orders != null
              && orders.TryGet(ResultMetrics.Output, out double ov2) && kpiOrders == ov2, "stat() on a port name with a dot");

        string typo = SimuLean.Optimization.MetricCatalog.Problem(SimuLean.Optimization.Study.MetricOf("x", "line.seat.input"), r, model);
        Check(typo != null && typo.Contains("named ports") && typo.Contains("line.seats"), "a misspelt port lists the owner's ports: " + typo);
        Check(SimuLean.Optimization.MetricCatalog.Problem(SimuLean.Optimization.Study.MetricOf("x", "line.index_count"), r, model) == null,
              "the owner's own statistics are unchanged");
        var chartPort = ChartValue.Parse("line.seats.input", null);
        var chartTally = ChartValue.Parse("Srv.tally:wait[1.5]:mean", null);
        Check(chartPort.Objects == "line.seats" && chartPort.Name == "input", "a chart path names a port (the statistic after the last dot)");
        Check(chartTally.Objects == "Srv" && chartTally.Name == "tally:wait[1.5]:mean", "a dot inside a split value stays in the statistic");
        Console.WriteLine("- Port paths: Owner.Port.statistic in study metrics, KPI displays and stat()");
    }

    // param('Element', 'key') reads a parameter as the model was built — the catalog key a study varies —, checked at build
    static void TestParamFunction()
    {
        var cfg = ReferenceModels.AutomotivePlant();
        cfg.Kpis.Add("takt = param('line', 'takt.constantValue')");
        cfg.Kpis.Add("lanes = param('bank', 'lanes')");
        var (model, _) = Build(cfg);
        model.Clock.AdvanceClock(600);
        var m = RunResults.Capture(model).Find(ResultScope.Model, "model");
        Check(m.TryGet(ResultMetrics.Kpi("takt"), out double takt) && takt == 60, "param reads the line's takt: " + takt);
        Check(m.TryGet(ResultMetrics.Kpi("lanes"), out double lanes) && lanes == 6, "param reads an integer key");

        var typo = ReferenceModels.AutomotivePlant();
        typo.Kpis.Add("t = param('line', 'takt.constantValu')");
        string e1 = Fails(() => Build(typo));
        Check(e1 != null && e1.Contains("no parameter 'takt.constantValu'") && e1.Contains("takt.constantValue"),
              "an unknown key fails the build, with the closest key: " + e1);
        var noElement = ReferenceModels.AutomotivePlant();
        noElement.Kpis.Add("t = param('lin', 'takt.constantValue')");
        string e2 = Fails(() => Build(noElement));
        Check(e2 != null && e2.Contains("no element 'lin'"), "an unknown element fails the build: " + e2);

        var otherType = ReferenceModels.AutomotivePlant();
        var lineCfg = otherType.Elements.Find(x => x.Id == "line");
        ((PacedLineSettings)lineCfg.Settings).Takt = SamplerSettings.Triangular(55, 60, 70);
        ((PacedLineSettings)lineCfg.Settings).Takt.ConstantValue = 60;   // left behind by an earlier Constant
        string e3 = Fails(() => Build(otherType));
        Check(e3 != null && e3.Contains("belongs to another distribution") && e3.Contains("Triangular"),
              "a field of a distribution the element does not use is refused (its value is not what the run draws): " + e3);
        var port = ReferenceModels.AutomotivePlant();
        port.Kpis.Add("t = param('line.seats', 'portCapacity')");
        string e4 = Fails(() => Build(port));
        Check(e4 != null && e4.Contains("a part of 'line'"), "a port has no parameters of its own: read its owner's: " + e4);

        // a study's scenario is built from its own config: the parameter read follows the level
        var study = new SimuLean.Optimization.Study(cfg) { Threads = 1 }
            .Factor("line.takt.constantValue", 55.0, 65.0).Metric("takt", "model.kpi:takt").WithRunTime(600);
        var set = study.Run();
        var values = set.Runs.Where(x => x.Error == null).Select(x => x.Metrics["takt"]).OrderBy(x => x).ToList();
        Check(values.SequenceEqual(new[] { 55.0, 65.0 }), "the KPI follows the study's level: " + string.Join(", ", values));
        Console.WriteLine("- param(): an element's parameter in an expression, checked at build, following a study's levels");
    }

    static int Main(string[] args)
    {
        if (args.Contains("--update-uss"))
        {
            foreach (var theme in new[] { UiTokens.Dark, UiTokens.Light })
            {
                System.IO.File.WriteAllText(TokenSheet(theme), UiTokens.ToUss(theme));
                Console.WriteLine("wrote " + TokenSheet(theme));
            }
            return 0;
        }
        TestDisplayRecords();
        TestBuildCheck();
        TestKpiSeries();
        TestNowState();
        TestWipAboard();
        TestSummaryRanking();
        TestSummaryTiles();
        TestTilesShowWarmingUpBeforeTheWarmupEnds();
        TestTokens();
        TestDataSources();
        TestPortPaths();
        TestParamFunction();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
