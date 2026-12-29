// Standalone tests of multi-level storage (a shuttle AS/RS): lane grids with levels and lane properties, a team member bound
// to the lanes of its level by a requirement that reads the move's lane, loads kept on their level (put-away and relocated
// blockers), lane fields written on the loads, and the two-stage moves through a level's buffers: inbound capacity per I/O
// node and a retrieval carried to the out-buffer its routing reserved.
// Run: dotnet run  (from StandaloneTests/asrstests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Storage;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-6)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("A lane grid with levels: ids from {y}, heights PitchY apart, levels from the grid's level, its properties on every lane", TestLaneGridLevels);
        Run("A requirement condition that reads the request (level == lane.level) is taken out of the member query", TestRequestTermParsing);
        Run("Each move of a storage is served only by the member of its lane's level", TestMembersBoundToTheirLevel);
        Run("A blocker moved aside stays on its level under the placement filter; without it the first free lane takes it", TestRelocationStaysOnLevel);
        Run("Lane labels: a placed load carries its lane's level and properties", TestLaneLabels);
        Run("Inbound capacity per I/O node: a level's in-buffer does not wait for another level's shuttle", TestInboundPerIoNode);
        Run("Reserve exit: a retrieved load is carried by its level's shuttle to the out-buffer its routing reserved", TestRetrievalToReservedExit);
        Run("One aisle, two stages: in-lift (one level a trip) → in-buffer → shuttle → lane → shuttle → out-buffer → out-lift", TestTwoStageAisle);
        Run("Published stock delivered through the output: a pulled load leaves by its out-buffer with its caller's name, counted under way until it enters", TestPublishedThroughOutput);
        Run("A call through the output; a lane's pulls under way (pullsInTransit) wait for a place at the exit, never over-call", TestCallsThroughOutput);
        Run("A published load: an output straight to its puller is its promised place; a call matched while the storage is stopped starts when it resumes", TestPublishedEdgeCases);
        Run("A storage that publishes to a list without a team hands every load to the station that pulls it", TestPublishedWithoutATeam);
        Run("A load that comes back to the storage is released by its own dwell, not by its earlier one", TestDwellOfALoadThatComesBack);
        Run("A picking station calls its source tote: delivered through the storage's output and the spur to its approach cell, returned to the storage", TestStationCallThroughOutput);
        Run("Errors: a condition on a field no member has, a lane label that is no lane field, a level grid without {y}", TestErrors);
        Run("Start-up timing: the build and start of a model with an AS/RS's initial stock name every factory phase, the storages' starts by type", TestStartupTimingNamesEveryPhase);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // The fulfilment centre (four aisles with 13 800 totes at the start): the factory's breakdown has every one of its
    // phases, in order, sums to its total, and puts the storages' starts (their initial stock) in the breakdown by type.
    static void TestStartupTimingNamesEveryPhase()
    {
        var clock = new SimClock(1);
        var factory = new HeadlessModelFactory(clock);
        factory.BuildModel(SimuLean.Testing.ReferenceModels.FulfilmentCentre(600, warmup: 0));
        factory.StartModel();
        var t = factory.Timing;
        foreach (string phase in StartupTiming.FactoryPhases) Check(t.Has(phase), "the breakdown names " + phase);
        Check(!t.Has(StartupTiming.Extract) && !t.Has(StartupTiming.Views), "a headless build has no scene phase");
        var phases = t.Phases.Select(p => p.Phase).ToList();
        Check(phases.SequenceEqual(StartupTiming.Order.Where(phases.Contains)), "the phases in the order of a run: " + string.Join(", ", phases));
        Check(Math.Abs(t.Phases.Sum(p => p.Ms) - t.TotalMs) < 1e-9 && t.TotalMs > 0, "the phases sum to the total");
        var storage = t.SlowestElementTypes(100).FirstOrDefault(x => x.Type == nameof(StorageSystem));
        Check(storage.Count == 4, "the four aisles' storages started: " + storage.Count);
        Check(storage.Ms <= t.Of(StartupTiming.StartElements) + 1e-9, "the storages' starts are within start.elements");
        string line = t.Format();
        Check(line.StartsWith("[SimuLean] Start-up ") && StartupTiming.FactoryPhases.All(p => line.Contains(" " + p + " ")) &&
              line.Contains("StorageSystem x4"), "one line names every phase and the storages: " + line);
        Console.WriteLine("  " + line);
        // a scene run adds its phases around the factory's: reported in the run's order
        t.Add(StartupTiming.Views, 1); t.Add(StartupTiming.Extract, 2); t.Add("custom", 3);
        var all = t.Phases.Select(p => p.Phase).ToList();
        Check(all.First() == StartupTiming.Extract && all[all.Count - 2] == StartupTiming.Views && all.Last() == "custom",
              "scene phases in place, another phase last: " + string.Join(", ", all));
    }

    // ── harness ──────────────────────────────────────────────────────────

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }
    static void Schedule(SimClock c, double t, Action a) => c.ScheduleEvent(new At(a), t - c.GetSimulationTime());

    // A schedule source: one item per row at its time, with the row's labels.
    static ElementConfig Arrivals(string id, params (double time, string code, int level)[] rows)
    {
        var table = new Dictionary<string, List<string>>
        {
            ["Time"] = rows.Select(r => r.time.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["Name"] = rows.Select(r => "tote").ToList(),
            ["Q"] = rows.Select(r => "1").ToList(),
            ["code"] = rows.Select(r => r.code).ToList(),
        };
        if (rows.Any(r => r.level > 0)) table["level"] = rows.Select(r => r.level.ToString(CultureInfo.InvariantCulture)).ToList();
        var e = new ElementConfig(id, "Source", id);
        e.Set("mode", "Schedule");
        e.Set("arrivalsTable", table);
        return e;
    }

    // One aisle of `levels` levels × `slots` lanes (Lifo, `capacity` deep) served by one shuttle per level (members S1…,
    // property level = k) from the I/O point io; a retrieved load leaves at io (no output connected).
    sealed class Model
    {
        public SimClock Clock; public HeadlessModelFactory Factory; public StorageSystem Storage;
        public TaskExecutor Shuttle(int level) => (TaskExecutor)Factory.Teams["Shuttle"].Members.First(m => m.Name == "S" + level);
    }

    // set by a test for the next builds: more storage settings
    static Action<StorageSystemSettings> Tune;
    // set by a test for the next builds: more of the model (nodes, elements, connections)
    static Action<SimulationConfig> TuneModel;

    static Model Build(int levels, int slots, int capacity, string query, string filter, List<string> laneLabels,
                       params (double time, string code, int level)[] arrivals)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10000 };
        c.Network = new NetworkConfig();
        c.Network.Nodes.Add(NetworkNodeConfig.Of("io", 0, 0, 0));
        var team = new ResourceTeamConfig { Id = "Shuttle", Name = "Shuttle", Travel = TravelKind.Axes, HomeNode = "io", AxisSpeed = new double[] { 1, 1, 1 } };
        for (int k = 1; k <= levels; k++)
            team.Members.Add(new ResourceMemberConfig { Name = "S" + k, LoadTime = 1, UnloadTime = 1, Properties = new List<string> { "level = " + k } });
        c.ResourceTeams.Add(team);
        var s = new ElementConfig("wh", "StorageSystem", "wh");
        var ss = s.SettingsAs<StorageSystemSettings>();
        ss.LaneGrids = new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings
            {
                Pattern = "L{y}S{x}", X = 2, CountX = slots, PitchX = 1, CountY = levels, PitchY = 1, Level = 1,
                Capacity = capacity, Access = AccessDiscipline.Lifo, Properties = "aisle=3",
            },
        };
        ss.PlacementFilter = filter;
        ss.LaneLabels = laneLabels;
        Tune?.Invoke(ss);
        s.Set("lanePoints", true);
        s.Set("location", "io");
        s.Set("transportBy.team", "Shuttle");
        if (query != null) s.Set("transportBy.requirements", new List<RequirementSettings> { RequirementSettings.Of(1, query) });
        s.Set("putAwayByTransport", true);
        s.Set("locationPolicy", "FirstAvailable");
        c.Elements.Add(s);
        c.Elements.Add(Arrivals("in", arrivals));
        c.Connections.Add(new ConnectionConfig("in", "wh", "General"));
        TuneModel?.Invoke(c);
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        f.StartModel();
        return new Model { Clock = clock, Factory = f, Storage = (StorageSystem)f.GetElement("wh") };
    }

    static string LaneOf(StorageSystem storage, string code)
        => storage.StoredItems.FirstOrDefault(r => r.Item.GetLabelText("code") == code)?.LaneId;

    static ListQuery Code(string code) => ListQuery.All.Where("code", ListOp.Equal, code);

    // ── tests ────────────────────────────────────────────────────────────

    static void TestLaneGridLevels()
    {
        var lanes = LaneGrid.Expand(new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings { Pattern = "A1L{y:2}S{x}", X = 2, Y = 0.5, CountX = 3, PitchX = 1, CountY = 4, PitchY = 0.4, Level = 1, Properties = "aisle=1; side=L" },
        }, "wh");
        Check(lanes.Count == 12, $"3 × 4 lanes ({lanes.Count})");
        var l = lanes.First(x => x.LaneId == "A1L03S2");
        Check(l != null, "id from {y:2} and {x}");
        Near(l.Coordinate.Y, 0.5 + 2 * 0.4, "its height: two levels up");
        Near(l.Coordinate.X, 3, "its column");
        Check(l.Level == 3, $"level 3 ({l.Level})");
        Near(l.GetListNumber("level"), 3, "lane.level");
        Near(l.GetListNumber("aisle"), 1, "a numeric property reads as a number");
        Check(l.GetListText("side") == "L", "a text property reads as text");
        Check(double.IsNaN(l.GetListNumber("side")), "a text property is no number");
        Check(lanes.All(x => x.Properties.Count == 2), "every lane takes the grid's properties");
        var flat = LaneGrid.Expand(new List<StorageLaneGridSettings> { new StorageLaneGridSettings { Pattern = "{x}_{z}", CountX = 2 } }, "wh");
        Check(flat.All(x => x.Level == 1), "a grid of one level: level 1");
    }

    static void TestRequestTermParsing()
    {
        var r = ResourceBuild.DecodeRequirement("1#level == lane.level; skill == 'weld'#");
        Check(r.RequestTerms.Count == 1, $"one request condition ({r.RequestTerms.Count})");
        Check(r.RequestTerms[0].MemberField == "level" && r.RequestTerms[0].RequestField == "lane.level" && r.RequestTerms[0].Op == ListOp.Equal,
              $"member level == lane.level ({r.RequestTerms[0]})");
        Check(r.Query != null, "the member condition stays a query");
        var only = ResourceBuild.DecodeRequirement("1#aisle = lane.aisle; level >= item.level#");
        Check(only.RequestTerms.Count == 2 && only.Query == null, "only request conditions: no member query left");
        var plain = ResourceBuild.DecodeRequirement("1#level == 2#");
        Check(plain.RequestTerms.Count == 0 && plain.Query != null, "a constant stays a member condition");
        var again = ResourceRequirement.OneOf(ResourceBuild.DecodeRequirement("2#level == lane.level#"));
        Check(again.Count == 1 && again.RequestTerms.Count == 1, "a member asked for again keeps the request conditions");
        var quoted = ResourceBuild.DecodeRequirement("1#zone == 'lane.level'#");
        Check(quoted.RequestTerms.Count == 0, "a quoted value is a constant, not a field of the request");
        string err = null;
        try { ListFields.Check(ListQuerySpec.Decode("|lane.level, item.prio desc"), "x", ListFields.Request, ListFields.RequestRoots, false, "team"); }
        catch (FormatException e) { err = e.Message; }
        Check(err == null, "a team's request order may read the move's lane (lane.x): " + err);
    }

    static void TestMembersBoundToTheirLevel()
    {
        var arrivals = new[] { (0.0, "A", 2), (1.0, "B", 2), (2.0, "C", 1), (3.0, "D", 2), (4.0, "E", 1) };
        var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, arrivals);
        m.Clock.AdvanceClock(1000);
        Check(m.Storage.TotalPutaways == 5, $"all put away ({m.Storage.TotalPutaways})");
        foreach (var r in m.Storage.StoredItems)
            Check(m.Storage.GetLane(r.LaneId).Level == (int)r.Item.GetLabelOrDefault("level"), $"{r.Item.GetLabelText("code")} on its level ({r.LaneId})");
        Check(m.Shuttle(1).TasksDone == 2, $"the level-1 shuttle moved the two level-1 totes ({m.Shuttle(1).TasksDone})");
        Check(m.Shuttle(2).TasksDone == 3, $"the level-2 shuttle moved the three level-2 totes ({m.Shuttle(2).TasksDone})");

        // the same model without the condition: the first free shuttle takes any move
        var free = Build(2, 3, 2, null, "lane.level == item.level", null, arrivals);
        free.Clock.AdvanceClock(1000);
        Check(free.Shuttle(1).TasksDone != 2 || free.Shuttle(2).TasksDone != 3, "without the condition the shuttles are not bound to a level");
    }

    static void TestRelocationStaysOnLevel()
    {
        // level 2: L2S1 [A, B], L2S2 [C, D], L2S3 empty; level 1 empty. Fetching A moves B aside.
        var arrivals = new[] { (0.0, "A", 2), (1.0, "B", 2), (2.0, "C", 2), (3.0, "D", 2) };
        var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, arrivals);
        m.Clock.AdvanceClock(100);
        Check(LaneOf(m.Storage, "A") == "L2S1" && LaneOf(m.Storage, "B") == "L2S1" && LaneOf(m.Storage, "D") == "L2S2", "stacked on level 2");
        bool asked = false; Item got = null;
        Schedule(m.Clock, 100, () => asked = m.Storage.RequestRetrieval(Code("A"), i => got = i));
        m.Clock.AdvanceClock(1000);
        Check(asked && got != null && got.GetLabelText("code") == "A", "A retrieved");
        Check(m.Storage.TotalRelocations == 1, $"one blocker moved ({m.Storage.TotalRelocations})");
        Check(LaneOf(m.Storage, "B") == "L2S3", $"B moved aside on its level ({LaneOf(m.Storage, "B")})");
        Check(m.Shuttle(1).TasksDone == 0, $"the level-1 shuttle did nothing ({m.Shuttle(1).TasksDone})");

        // without the placement filter (and no level-bound members) the blocker goes to the first lane with room: level 1
        var open = Build(2, 3, 2, null, null, null, arrivals);
        open.Clock.AdvanceClock(100);
        string before = LaneOf(open.Storage, "A");
        Schedule(open.Clock, 100, () => open.Storage.RequestRetrieval(Code("A"), null));
        open.Clock.AdvanceClock(1000);
        Check(before == "L1S1" && LaneOf(open.Storage, "B") != null && open.Storage.GetLane(LaneOf(open.Storage, "B")).Level == 1,
              $"without the filter: loads on level 1 ({before}, B in {LaneOf(open.Storage, "B")})");
    }

    static void TestLaneLabels()
    {
        var m = Build(2, 2, 1, null, null, new List<string> { "level", "aisle" }, (0.0, "A", 0), (1.0, "B", 0), (2.0, "C", 0));
        m.Clock.AdvanceClock(500);
        Check(m.Storage.StoredItems.Count == 3, "stored");
        foreach (var r in m.Storage.StoredItems)
        {
            var lane = m.Storage.GetLane(r.LaneId);
            Check(r.Item.GetLabelValue("level") == lane.Level, $"{r.Item.GetLabelText("code")}: label level = its lane's ({lane.Level})");
            Check(r.Item.GetLabelValue("aisle") == 3, $"{r.Item.GetLabelText("code")}: label aisle from the lane property");
        }
        Check(m.Storage.StoredItems.Any(r => r.Item.GetLabelValue("level") == 2), "a load placed on level 2 says so");

        // moved into a lane without the property: the label of the lane it left goes
        Tune = ss => ss.LaneGrids.Add(new StorageLaneGridSettings { Pattern = "X", X = 10, Level = 0, Capacity = 1 });
        try
        {
            var r = Build(2, 2, 1, null, null, new List<string> { "level", "aisle" }, (0.0, "A", 0), (1.0, "B", 0), (2.0, "C", 0));
            r.Clock.AdvanceClock(500);
            Item b = r.Storage.StoredItems.First(x => x.Item.GetLabelText("code") == "B").Item;
            Check(b.GetLabelValue("aisle") == 3, "B carries its first lane's aisle");
            bool moved = false;
            Check(r.Storage.Relocate(b, "X", i => moved = true), "B relocated to the lane without properties");
            r.Clock.AdvanceClock(1000);
            Check(moved && LaneOf(r.Storage, "B") == "X", $"B in X ({LaneOf(r.Storage, "B")})");
            Check(!b.HasLabel("aisle"), "its aisle label is gone");
            Check(b.GetLabelValue("level") == 0, "its level is the new lane's");
        }
        finally { Tune = null; }

        // a grid of several levels without a pattern: the default tells the levels apart
        var lanes = LaneGrid.Expand(new List<StorageLaneGridSettings> { new StorageLaneGridSettings { CountX = 2, CountY = 2 } }, "wh");
        Check(lanes.Select(l => l.LaneId).SequenceEqual(new[] { "1_1_1", "2_1_1", "1_1_2", "2_1_2" }), "default ids {x}_{z}_{y}: " + string.Join(", ", lanes.Select(l => l.LaneId)));
    }

    static void TestInboundPerIoNode()
    {
        // level 1 comes in at io, level 2 at io2 (a level's in-buffer end); one load may wait at each inbound point
        TuneModel = c =>
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("io2", 0, 1, 0));
            c.Elements.Add(Arrivals("in2", (0.0, "C", 2)));
            c.Connections.Add(new ConnectionConfig("in2", "wh", "General"));
        };
        try
        {
            foreach (bool perNode in new[] { true, false })
            {
                Tune = ss =>
                {
                    ss.IoNodes = new List<StorageIoNodeSettings> { StorageIoNodeSettings.Of("io", "1"), StorageIoNodeSettings.Of("io2", "2") };
                    ss.IoSideLabel = "level";
                    ss.InboundCapacity = 1;
                    ss.InboundPerIoNode = perNode;
                };
                var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (0.0, "B", 1));
                m.Clock.AdvanceClock(0.5);
                double c = m.Factory.GetElement("in2").GetStatsOutputCount(), a = m.Factory.GetElement("in").GetStatsOutputCount();
                if (perNode) Check(a == 1 && c == 1, $"per I/O node: A and C taken in at once, B waits for A's shuttle (in {a}, in2 {c})");
                else Check(a + c == 1, $"one inbound point for the storage: one load taken in ({a} + {c})");
                m.Clock.AdvanceClock(1000);
                Check(m.Storage.TotalPutaways == 3, $"all put away ({m.Storage.TotalPutaways})");
                foreach (var r in m.Storage.StoredItems)
                    Check(m.Storage.GetLane(r.LaneId).Level == (int)r.Item.GetLabelOrDefault("level"), $"{r.Item.GetLabelText("code")} on its level");
            }
        }
        finally { Tune = null; TuneModel = null; }
    }

    static void TestRetrievalToReservedExit()
    {
        // out-buffers ob1 / ob2 (one place each) at the levels' ends; the storage's routing sends a load to its level's
        Action<SimulationConfig> buffers = c =>
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("ob1", 0, 0, -1));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("ob2", 0, 1, -1));
            foreach (string ob in new[] { "ob1", "ob2" })
            {
                var q = new ElementConfig(ob, "Queue", ob);
                q.Set("capacity", 1);
                q.Set("location", ob);
                c.Elements.Add(q);
                c.Connections.Add(new ConnectionConfig("wh", ob, "General"));
            }
            var wh = c.Elements.First(e => e.Id == "wh");
            wh.Set("reserveExit", true);
            wh.Set("outputStrategy.strategyType", "Expression");
            wh.Set("outputStrategy.routingExpression", "item.level - 1");
        };
        TuneModel = buffers;
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "B", 1), (1.0, "A", 1), (2.0, "C", 2));
            m.Clock.AdvanceClock(100);
            Check(m.Storage.TotalPutaways == 3, "stored");   // A on top of B (Lifo): fetched without a relocation
            int s1 = m.Shuttle(1).TasksDone, s2 = m.Shuttle(2).TasksDone;
            Element ob1 = m.Factory.GetElement("ob1"), ob2 = m.Factory.GetElement("ob2");
            bool a = false;
            Schedule(m.Clock, 100, () => a = m.Storage.RequestRetrieval(Code("A"), null));
            m.Clock.AdvanceClock(200);
            Check(a && ob1.GetStatsContentCurrent() == 1 && ob1.GetStatsInputCount() == 1, $"A in ob1 ({ob1.GetStatsContentCurrent()})");
            Check(m.Shuttle(1).TasksDone == s1 + 1 && m.Shuttle(2).TasksDone == s2, $"the level-1 shuttle carried it, one move (S1 {s1} → {m.Shuttle(1).TasksDone}, S2 {s2} → {m.Shuttle(2).TasksDone})");
            Check(m.Shuttle(1).Location == "ob1", $"... to the out-buffer ({m.Shuttle(1).Location})");
            Check(m.Storage.GetOutput() is GeneralLink, "the storage hands it over by a plain link (its team does not carry it again)");

            // ob1 full: B (level 1) cannot start; C (level 2) goes to ob2
            bool b = true, c = false;
            Schedule(m.Clock, 200, () => { b = m.Storage.RequestRetrieval(Code("B"), null); c = m.Storage.RequestRetrieval(Code("C"), null); });
            m.Clock.AdvanceClock(300);
            Check(!b, "B does not start: no place in its level's out-buffer");
            Check(LaneOf(m.Storage, "B") != null, "B stays in its lane");
            Check(c && ob2.GetStatsContentCurrent() == 1 && m.Shuttle(2).Location == "ob2", "C carried to ob2 by the level-2 shuttle");
            Check(ob1.RoomReserved == 0 && ob2.RoomReserved == 0, "no place left reserved once the loads entered");

            // a retrieval whose caller names the drop goes there, nothing reserved downstream
            bool named = false;
            Schedule(m.Clock, 300, () => named = m.Storage.RequestRetrieval(Code("B"), null, "io"));
            m.Clock.AdvanceClock(400);
            Check(named && m.Shuttle(1).Location == "io", $"B carried to the named drop ({m.Shuttle(1).Location})");
            Check(ob1.RoomReserved == 0, "no place reserved for it");
        }
        finally { TuneModel = null; }

        // pass-through (release after a dwell): ob1 feeds a slow station (50 per load); a level-1 load is released only when
        // ob1 has a place, the others wait in their lanes
        TuneModel = c =>
        {
            buffers(c);
            var st = new ElementConfig("m1", "MultiServer", "m1");
            st.Set("capacity", 1); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 50.0);
            c.Elements.Add(st);
            c.Connections.Add(new ConnectionConfig("ob1", "m1", "General"));
            c.Elements.Add(new ElementConfig("out", "Sink", "out"));
            c.Connections.Add(new ConnectionConfig("m1", "out", "General"));
        };
        Tune = ss => { ss.ReleaseAfterDwell = true; ss.MinimumDwellTime = 10; };
        try
        {
            var p = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (0.0, "B", 1), (0.0, "C", 1));
            Element ob1 = p.Factory.GetElement("ob1"), m1 = p.Factory.GetElement("m1");
            p.Clock.AdvanceClock(45);
            // the first released load is in m1 (50 long), the second waits in ob1, the third in its lane
            Check(m1.GetStatsInputCount() == 1 && ob1.GetStatsContentCurrent() == 1, $"one in m1, one in ob1 (m1 in {m1.GetStatsInputCount()}, ob1 {ob1.GetStatsContentCurrent()})");
            Check(p.Storage.StoredItems.Count == 1, $"the third stays in its lane ({p.Storage.StoredItems.Count})");
            p.Clock.AdvanceClock(1000);
            Check(p.Factory.GetElement("out").GetStatsInputCount() == 3, "all three through, one place at a time");
            Check(ob1.RoomReserved == 0, "nothing left reserved");

            // a load taken out before its dwell is over leaves nothing that a run that ends when nothing is left waits for
            var tune = Tune; var model = TuneModel;
            Tune = ss => { tune(ss); ss.MinimumDwellTime = 5000; };
            TuneModel = c => { model(c); c.StopWhenEmpty = true; };
            var early = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1));
            bool taken = false;
            Schedule(early.Clock, 100, () => taken = early.Storage.RequestRetrieval(Code("A"), null));
            early.Clock.AdvanceClock(10000);
            Check(taken && early.Storage.StoredItems.Count == 0 && early.Clock.GetSimulationTime() < 200, $"the run ends with it ({taken}, {early.Clock.GetSimulationTime()})");
            var dwells = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1));
            dwells.Clock.AdvanceClock(10000);
            Check(dwells.Factory.GetElement("out").GetStatsInputCount() == 1 && dwells.Clock.GetSimulationTime() > 5000, $"one left to its dwell is waited for ({dwells.Clock.GetSimulationTime()})");
            Tune = tune; TuneModel = model;

            // a level-1 and a level-2 load due together are released together: each level's shuttle works its own
            var q = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (0.0, "D", 2));
            var started = new Dictionary<string, double>();
            foreach (int k in new[] { 1, 2 })
            {
                var s = q.Shuttle(k);
                s.TaskStarted += (member, task) => { if (q.Clock.GetSimulationTime() > 5 && !started.ContainsKey(member.Name)) started[member.Name] = q.Clock.GetSimulationTime(); };
            }
            q.Clock.AdvanceClock(1000);
            Check(started.Count == 2 && Math.Abs(started["S1"] - started["S2"]) < 1.5,
                  "both retrievals start at their dwell's end: " + string.Join(", ", started.Select(kv => kv.Key + "@" + kv.Value)));
        }
        finally { TuneModel = null; Tune = null; }
    }

    // Out-buffers ob1 / ob2 (capacity `buffer`) at the levels' ends, reserved by the storage's routing (item.level - 1), both
    // feeding a spur (a queue) that carries on to `to`; the stock published to list "Stock" while the output stays these
    // connections. With `blocked` the out-buffers lead nowhere and `to` is reached by nothing.
    static Action<SimulationConfig> PublishedAisle(int buffer, string to, bool blocked = false)
        => c =>
        {
            c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" });
            c.Network.Nodes.Add(NetworkNodeConfig.Of("ob1", 0, 0, -1));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("ob2", 0, 1, -1));
            if (!blocked) c.Elements.Add(Buffer("spur", 10));
            foreach (string ob in new[] { "ob1", "ob2" })
            {
                c.Elements.Add(Buffer(ob, buffer, ob));
                c.Connections.Add(new ConnectionConfig("wh", ob, "General"));
                if (!blocked) c.Connections.Add(new ConnectionConfig(ob, "spur", "General"));
            }
            c.Elements.Add(Buffer(to, 10));
            if (!blocked) c.Connections.Add(new ConnectionConfig("spur", to, "General"));
            var wh = c.Elements.First(e => e.Id == "wh");
            wh.Set("reserveExit", true);
            wh.Set("outputStrategy.strategyType", "Expression");
            wh.Set("outputStrategy.routingExpression", "item.level - 1");
            wh.SettingsAs<StorageSystemSettings>().PublishTo = "Stock";
        };

    static void TestPublishedThroughOutput()
    {
        var tune = PublishedAisle(1, "station");
        TuneModel = c =>
        {
            tune(c);
            c.Connections.Add(new ConnectionConfig("Stock", "station", "PullFromList") { Query = "code == 'C'" });
        };
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (1.0, "B", 1), (2.0, "C", 2));
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element station = m.Factory.GetElement("station"), ob2 = m.Factory.GetElement("ob2"), spur = m.Factory.GetElement("spur");
            Item c = null;
            int underWay = -1; double promised = -1;
            ob2.ItemEntered += (e, it) => c = it;
            // the retrieval's move (after its put-away, which ends before t = 10)
            m.Shuttle(2).TaskStarted += (s, t) =>
            {
                if (m.Clock.GetSimulationTime() > 10 && underWay < 0) { underWay = stock.PullsUnderWay(station); promised = station.RoomPromised; }
            };
            m.Clock.AdvanceClock(500);
            Check(c != null && c.GetLabelText("code") == "C", "C, pulled by the station, left through its level's out-buffer");
            Check(c != null && c.GetLabelText("dest") == "station", $"its caller's name on it ({c?.GetLabelText("dest")})");
            Check(underWay == 1 && promised == 1, $"on its way it is the station's pull under way, its place promised ({underWay}, {promised})");
            Check(station.GetStatsInputCount() == 1 && spur.GetStatsOutputCount() == 1 && ob2.GetStatsOutputCount() == 1,
                  "it reached the station by the connections (link statistics)");
            Check(stock.PullsUnderWay(station) == 0 && station.RoomPromised == 0, "entered: no pull under way, no place promised");
            Check(m.Shuttle(2).Location == "ob2", "carried by the level-2 shuttle to its out-buffer");
            Check(m.Storage.StoredItems.Count == 2 && LaneOf(m.Storage, "C") == null, "A and B stay stored");
            Check(stock.List.Count == 2, $"A and B still listed ({stock.List.Count})");
        }
        finally { TuneModel = null; }
    }

    static void TestCallsThroughOutput()
    {
        // a call (as a station's callFrom makes) for an element reached only by connections
        TuneModel = PublishedAisle(1, "cell");
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (1.0, "B", 2));
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element cell = m.Factory.GetElement("cell");
            Item called = null;
            Schedule(m.Clock, 100, () => called = stock.Call(cell, e => e.Item.GetLabelText("code") == "B", null, null, beyondRoom: true));
            m.Clock.AdvanceClock(101);
            Check(called != null && stock.DispatchedTo(called) == cell, "B called for the cell and dispatched by the storage");
            Check(stock.PullsUnderWay(cell) == 1, "counted under way");
            m.Clock.AdvanceClock(500);
            Check(cell.GetStatsInputCount() == 1 && called.GetLabelText("dest") == "cell", "B reached the cell, its caller named on it");
            Check(stock.PullsUnderWay(cell) == 0 && cell.RoomPromised == 0, "arrived: nothing under way or promised");
        }
        finally { TuneModel = null; }

        // a lane pulling 'E' (empty totes) with two pulls under way; out-buffers of one place each leading nowhere: the
        // second E waits in its lane for a place at ob1, still reserved for the lane
        var tune = PublishedAisle(1, "leg", blocked: true);
        TuneModel = c =>
        {
            tune(c);
            c.Connections.Add(new ConnectionConfig("Stock", "leg", "PullFromList") { Query = "code == 'E'" });
            c.Elements.First(e => e.Id == "leg").Set("pullsInTransit", 2);
        };
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null,
                          (0.0, "E", 1), (1.0, "E", 1), (2.0, "E", 1), (3.0, "X", 1));
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element leg = m.Factory.GetElement("leg"), ob1 = m.Factory.GetElement("ob1");
            m.Clock.AdvanceClock(500);
            Check(stock.PullsUnderWay(leg) == 2, $"two pulls under way, no more ({stock.PullsUnderWay(leg)})");
            Check(ob1.GetStatsContentCurrent() == 1, "one E in ob1 (it leads nowhere)");
            Check(m.Storage.WaitingPullCount == 1, $"the second waits in its lane for a place at the exit ({m.Storage.WaitingPullCount})");
            Check(m.Storage.StoredItems.Count(r => r.Item.GetLabelText("code") == "E") == 2, "the third E is not called");
            Check(leg.RoomPromised == 2, $"two places promised at the lane ({leg.RoomPromised})");
        }
        finally { TuneModel = null; }
    }

    // a storage that publishes to a list, with no team: every move takes no time
    static void TestPublishedWithoutATeam()
    {
        try
        {
            foreach (int stations in new[] { 1, 3 })
            foreach (bool late in new[] { false, true })   // the stations wait for the loads, or the loads for the stations
            {
                TuneModel = c =>
                {
                    c.ResourceTeams.Clear();
                    var wh = c.Elements.First(e => e.Id == "wh");
                    wh.Set("transportBy.team", ""); wh.Set("putAwayByTransport", false); wh.Set("lanePoints", false); wh.Set("location", "");
                    wh.SettingsAs<StorageSystemSettings>().PublishTo = "Stock";
                    c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" });
                    c.Elements.Add(Buffer("hall", 100));
                    c.Connections.Add(new ConnectionConfig("wh", "hall", "General"));
                    for (int k = 1; k <= stations; k++)
                    {
                        var s = new ElementConfig("st" + k, "MultiServer", "st" + k);
                        s.Set("capacity", 1);
                        s.Set("delayStrategy.strategyType", "Constant"); s.Set("delayStrategy.constantValue", 10.0);
                        c.Elements.Add(s);
                        c.Elements.Add(new ElementConfig("out" + k, "Sink", "out" + k));
                        c.Connections.Add(new ConnectionConfig("hall", "st" + k, "General"));
                        c.Connections.Add(new ConnectionConfig("st" + k, "out" + k, "General"));
                        c.Connections.Add(new ConnectionConfig("Stock", "st" + k, "PullFromList") { Query = $"code == '{k}'" });
                    }
                    wh.Set("callerLabel", "dest");
                    var hall = c.Elements.First(e => e.Id == "hall");
                    hall.Set("outputStrategy.strategyType", "Expression"); hall.Set("outputStrategy.routingExpression", "item.code - 1");
                };
                var arrivals = new List<(double, string, int)>();
                for (int n = 0; n < 6; n++) arrivals.Add((0, (n % stations + 1).ToString(), 1));
                var m = Build(1, 6, 2, null, null, null, arrivals.ToArray());
                if (late)
                    for (int k = 1; k <= stations; k++)
                    {
                        var st = m.Factory.GetElement("st" + k);
                        var stop = st.Stop(new StopRequest(ElementState.BREAKDOWN));
                        Schedule(m.Clock, 100, () => st.Resume(stop));
                    }
                m.Clock.AdvanceClock(1000);
                for (int k = 1; k <= stations; k++)
                    Check(m.Factory.GetElement("out" + k).GetStatsInputCount() == 6 / stations, $"{stations} stations, {(late ? "stopped at first" : "waiting")}: {k} got the {6 / stations} loads it pulls ({m.Factory.GetElement("out" + k).GetStatsInputCount()})");
                Check(m.Storage.StoredItems.Count == 0 && m.Storage.WaitingPullCount == 0, "nothing left stored or waiting");
            }

            // routed by the caller's name as if it were a number: refused, whichever caller it is; the routing by name builds
            foreach (string how in new[] { "Expression", "TowardDestination" })
            {
                var tuned = TuneModel;
                TuneModel = c =>
                {
                    tuned(c);
                    var hall = c.Elements.First(e => e.Id == "hall");
                    hall.Set("outputStrategy.strategyType", how); hall.Set("outputStrategy.routingExpression", "item.dest");
                };
                string error = null;
                try { Build(1, 6, 2, null, null, null, (0, "1", 1), (0, "2", 1)); }
                catch (FormatException e) { error = e.Message; }
                Check(how == "Expression" ? error != null && error.Contains("'hall' (routing)") && error.Contains("'wh' (callerLabel)") && error.Contains("TowardDestination") : error == null,
                      $"{how} on the caller's label: {error ?? "builds"}");
                TuneModel = tuned;
            }

            // a load that comes straight back and is pulled again, all within the start of its first pull
            TuneModel = c =>
            {
                c.ResourceTeams.Clear();
                var wh = c.Elements.First(e => e.Id == "wh");
                wh.Set("transportBy.team", ""); wh.Set("putAwayByTransport", false); wh.Set("lanePoints", false); wh.Set("location", "");
                c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" });
                c.Connections.Add(new ConnectionConfig("wh", "Stock", "PushToList"));
                c.Elements.Add(Buffer("turn", 1));
                c.Elements.Add(Buffer("last", 10));
                c.Connections.Add(new ConnectionConfig("Stock", "turn", "PullFromList") { Query = "" });
                c.Connections.Add(new ConnectionConfig("turn", "wh", "General"));
                c.Connections.Add(new ConnectionConfig("Stock", "last", "PullFromList") { Query = "" });
            };
            var t = Build(1, 3, 1, null, null, null, (5.0, "A", 1));
            t.Clock.AdvanceClock(100);
            Check(t.Factory.GetElement("turn").GetStatsInputCount() == 1 && t.Factory.GetElement("last").GetStatsInputCount() == 1 && t.Storage.StoredItems.Count == 0,
                  $"the second pull gets it too ({t.Factory.GetElement("last").GetStatsInputCount()}; turn {t.Factory.GetElement("turn").GetStatsInputCount()} in, {t.Factory.GetElement("turn").GetStatsOutputCount()} out; stored {t.Storage.StoredItems.Count}, waiting {t.Storage.WaitingPullCount}, listed {t.Factory.ListLinks["Stock"].List.Count})");
        }
        finally { TuneModel = null; }
    }

    // a load that comes back starts a dwell of its own, whatever was left of the earlier one
    static void TestDwellOfALoadThatComesBack()
    {
        var tune = Tune;
        try
        {
            foreach (double dwell in new[] { 60.0, 130, 131, 132, 133, 1000 })   // over while it is away, as it is stored again, long after
            {
                Tune = ss => { ss.ReleaseAfterDwell = true; ss.MinimumDwellTime = dwell; };
                TuneModel = c =>
                {
                    // out before 50 it is worked for 100 and goes back; after that it leaves
                    var w = new ElementConfig("work", "MultiServer", "work");
                    w.Set("capacity", 1);
                    w.Set("delayStrategy.strategyType", "Constant"); w.Set("delayStrategy.constantValue", 100.0);
                    c.Elements.Add(w);
                    var end = new ElementConfig("out", "Sink", "out");
                    c.Elements.Add(end);
                    w.Set("location", "io"); end.Set("location", "io");
                    c.Connections.Add(new ConnectionConfig("wh", "work", "General"));
                    c.Connections.Add(new ConnectionConfig("wh", "out", "General"));
                    c.Connections.Add(new ConnectionConfig("work", "wh", "General"));
                    var wh = c.Elements.First(e => e.Id == "wh");
                    wh.Set("outputStrategy.strategyType", "Expression"); wh.Set("outputStrategy.routingExpression", "now() < 50 ? 0 : 1");
                };
                var m = Build(1, 3, 1, null, null, null, (0.0, "A", 1));
                double back = -1, left = -1;
                m.Factory.GetElement("work").ItemExited += (e, i) => back = m.Clock.GetSimulationTime();
                m.Factory.GetElement("out").ItemEntered += (e, i) => left = m.Clock.GetSimulationTime();
                Schedule(m.Clock, 25, () => m.Storage.RequestRetrieval(Code("A"), null));
                m.Clock.AdvanceClock(5000);
                Check(back > 120 && left - back >= dwell && left - back < dwell + 20, $"dwell {dwell}: back at {back}, out at {left}");
            }
        }
        finally { Tune = tune; TuneModel = null; }
    }

    static void TestPublishedEdgeCases()
    {
        // the storage's output leads straight to the puller (one place, reserve exit): the place the pull promised the load
        // is its own, the retrieval is not refused for it
        TuneModel = c =>
        {
            c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" });
            c.Elements.Add(Buffer("station", 1));
            c.Connections.Add(new ConnectionConfig("wh", "station", "General"));
            c.Connections.Add(new ConnectionConfig("Stock", "station", "PullFromList") { Query = "code == 'C'" });
            var wh = c.Elements.First(e => e.Id == "wh");
            wh.Set("reserveExit", true);
            wh.SettingsAs<StorageSystemSettings>().PublishTo = "Stock";
        };
        try
        {
            var m = Build(1, 3, 1, null, null, null, (0.0, "A", 1), (1.0, "C", 1));
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element station = m.Factory.GetElement("station");
            m.Clock.AdvanceClock(500);
            Check(station.GetStatsInputCount() == 1 && LaneOf(m.Storage, "C") == null, "C reached the station its output leads to");
            Check(station.RoomPromised == 0 && station.RoomReserved == 0 && stock.PullsUnderWay(station) == 0, "nothing left promised or reserved");
        }
        finally { TuneModel = null; }

        // the same with the storage's team carrying its output (no reserve exit: a transport link): the place promised to the
        // load at its caller is its own there too
        TuneModel = c =>
        {
            c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" });
            c.Network.Nodes.Add(NetworkNodeConfig.Of("st", 0, 0, -2));
            c.Elements.Add(Buffer("station", 1, "st"));
            c.Connections.Add(new ConnectionConfig("wh", "station", "General"));
            c.Connections.Add(new ConnectionConfig("Stock", "station", "PullFromList") { Query = "code == 'C'" });
            c.Elements.First(e => e.Id == "wh").SettingsAs<StorageSystemSettings>().PublishTo = "Stock";
        };
        try
        {
            var m = Build(1, 3, 1, null, null, null, (0.0, "A", 1), (1.0, "C", 1));
            Element station = m.Factory.GetElement("station");
            m.Clock.AdvanceClock(500);
            Check(m.Storage.GetOutput() is ResourceTransportLink, "the storage's output is carried by its team");
            Check(station.GetStatsInputCount() == 1 && station.RoomPromised == 0, $"C carried into its caller ({station.GetStatsInputCount()})");
        }
        finally { TuneModel = null; }

        // a load arriving with a label of the caller label's name written upstream keeps it when stored
        var aisle = PublishedAisle(1, "cell");
        TuneModel = c =>
        {
            aisle(c);
            c.Elements.First(e => e.Id == "in").Get<Dictionary<string, List<string>>>("arrivalsTable")["dest"] = new List<string> { "up" };
        };
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1));
            m.Clock.AdvanceClock(100);
            var a = m.Storage.StoredItems.Single().Item;
            Check(a.GetLabelText("dest") == "up", $"a dest written upstream is left as it is ({a.GetLabelText("dest")})");
        }
        finally { TuneModel = null; }

        // a call matched while the storage is stopped: its retrieval starts when the storage resumes
        TuneModel = PublishedAisle(1, "cell");
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (1.0, "B", 2));
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element cell = m.Factory.GetElement("cell");
            StopToken stop = null;
            Schedule(m.Clock, 100, () =>
            {
                stock.Call(cell, e => e.Item.GetLabelText("code") == "B", null, null, beyondRoom: true);
                stop = m.Storage.Stop(new StopRequest(ElementState.STOPPED));
            });
            m.Clock.AdvanceClock(150);
            Check(LaneOf(m.Storage, "B") != null && cell.GetStatsInputCount() == 0, "stopped: B stays in its lane");
            Schedule(m.Clock, 150, () => m.Storage.Resume(stop));
            m.Clock.AdvanceClock(500);
            Check(cell.GetStatsInputCount() == 1 && cell.RoomPromised == 0, $"resumed: B delivered to the cell ({cell.GetStatsInputCount()})");
        }
        finally { TuneModel = null; }
    }

    static void TestStationCallThroughOutput()
    {
        // totes A (level 1, 5 × S1) and B (level 2, 5 × S2; container labels stock_<sku>); one order at 50 for 1 × S2: the station calls B
        var tune = PublishedAisle(2, "q1");
        TuneModel = c =>
        {
            tune(c);
            var src = c.Elements.First(e => e.Id == "in");
            var table = src.Get<Dictionary<string, List<string>>>("arrivalsTable");
            table["stock_S1"] = new List<string> { "5", "" };
            table["stock_S2"] = new List<string> { "", "5" };
            c.Connections.Add(new ConnectionConfig("Stock", "q1", "PullFromList") { Query = "" });
            var ps = new ElementConfig("st", "PickingStation", "st");
            ps.Set("sourceContainers", true);
            ps.Set("useContainerLabels", true);
            ps.Set("labelPrefix", "pick_");
            ps.Set("stockCapacity", 1);
            ps.Set("lineTime.strategyType", "Constant"); ps.Set("lineTime.constantValue", 2.0);
            ps.Set("delayStrategy.strategyType", "Constant"); ps.Set("delayStrategy.constantValue", 1.0);
            ps.Set("transportOrders", false);
            ps.Set("callAhead", 2);
            ps.Set("callFrom", "Stock");
            ps.Set("callTo", "q1");
            ps.Set("waitingOrders", "orders");
            c.Elements.Add(ps);
            var orders = new ElementConfig("orderSrc", "Source", "orderSrc");
            orders.Set("mode", "Schedule");
            orders.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "50" }, ["Name"] = new List<string> { "Order" }, ["Q"] = new List<string> { "1" }, ["pick_S2"] = new List<string> { "1" } });
            c.Elements.Add(orders);
            c.Elements.Add(Buffer("orders", 10));
            c.Elements.Add(new ElementConfig("done", "Sink", "done"));
            c.Connections.Add(new ConnectionConfig("orderSrc", "orders", "General"));
            c.Connections.Add(new ConnectionConfig("orders", "st", "General"));
            c.Connections.Add(new ConnectionConfig("q1", "st", "StockInput"));
            c.Connections.Add(new ConnectionConfig("st", "done", "General"));
            c.Connections.Add(new ConnectionConfig("st", "wh", "ReturnsOutput"));
        };
        try
        {
            var m = Build(2, 3, 2, "level == lane.level", "lane.level == item.level", null, (0.0, "A", 1), (1.0, "B", 2));
            var st = (PickingStation)m.Factory.GetElement("st");
            ListLink stock = m.Factory.ListLinks["Stock"];
            Element q1 = m.Factory.GetElement("q1"), ob2 = m.Factory.GetElement("ob2");
            Item b = null;
            string dest = null;
            ob2.ItemEntered += (e, it) => { b = it; dest = it.GetLabelText("dest"); };
            m.Clock.AdvanceClock(1000);
            Check(b != null && b.GetLabelText("code") == "B", "the station called B; it left through its level's out-buffer");
            Check(dest == "q1", $"the approach cell it was called to is named on it ({dest})");
            Check(q1.GetStatsInputCount() == 1 && m.Factory.GetElement("spur").GetStatsOutputCount() == 1, "it reached the approach cell by the spur");
            Check(m.Factory.GetElement("done").GetStatsInputCount() == 1, "the order was picked");
            Check(st.CalledNotPresented.Count == 0 && stock.PullsUnderWay(q1) == 0 && q1.RoomPromised == 0, "nothing called left on its way");
            Check(LaneOf(m.Storage, "B") != null && b.GetLabelValue("stock_S2") == 4, $"B came back to the storage with 4 S2 ({b?.GetLabelValue("stock_S2")})");
            Check(!b.HasLabel("dest"), "stored again, its last caller's name is gone (a later release is not sent there)");
            Check(LaneOf(m.Storage, "A") != null && m.Factory.GetElement("ob1").GetStatsInputCount() == 0, "A was never called");
        }
        finally { TuneModel = null; }
    }

    // A lift: a team of one that moves only up and down (1 m/s) and carries two loads that wait at one place.
    static ResourceTeamConfig Lift(string id, bool oneDrop)
    {
        var t = new ResourceTeamConfig
        {
            Id = id, Name = id, Travel = TravelKind.Axes, HomeNode = "liftIO", AxisSpeed = new double[] { 0, 1, 0 },
            Capacity = 2, Rounds = RoundRule.SamePickUp, OneDrop = oneDrop,
        };
        t.Members.Add(new ResourceMemberConfig { Name = id + "1", LoadTime = 1, UnloadTime = 1 });
        return t;
    }

    static ElementConfig Buffer(string id, int capacity, string location = null)
    {
        var q = new ElementConfig(id, "Queue", id);
        q.Set("capacity", capacity);
        if (location != null) q.Set("location", location);
        return q;
    }

    /// <summary>One aisle of two levels: totes on the in-spur go up the in-lift to their level's in-buffer (ib1 / ib2, the
    /// level's I/O node), the level's shuttle puts them away and, after a dwell of 20, carries each to its level's out-buffer
    /// (ob1 / ob2, reserved by the storage's routing), and the out-lift brings them down to the out-spur and a sink.</summary>
    static (SimClock clock, HeadlessModelFactory f, List<string> inBuffers) BuildAisle(bool oneDrop, params (double time, string code, int level)[] arrivals)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 2000 };
        c.Network = new NetworkConfig();
        c.Network.Nodes.Add(NetworkNodeConfig.Of("io", 0, 0, 0));
        c.Network.Nodes.Add(NetworkNodeConfig.Of("liftIO", 0, -1, 2));
        for (int k = 1; k <= 2; k++)
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("lift" + k, 0, k - 1, 2));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("in" + k, 0, k - 1, 1));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("out" + k, 0, k - 1, -1));
        }
        var shuttles = new ResourceTeamConfig { Id = "Shuttle", Name = "Shuttle", Travel = TravelKind.Axes, HomeNode = "io", AxisSpeed = new double[] { 1, 1, 1 } };
        for (int k = 1; k <= 2; k++)
            shuttles.Members.Add(new ResourceMemberConfig { Name = "S" + k, LoadTime = 1, UnloadTime = 1, HomeNode = "in" + k, Properties = new List<string> { "level = " + k } });
        c.ResourceTeams.Add(shuttles);
        c.ResourceTeams.Add(Lift("InLift", oneDrop));
        c.ResourceTeams.Add(Lift("OutLift", oneDrop));

        c.Elements.Add(Arrivals("src", arrivals));
        var spur = Buffer("spurIn", 10, "liftIO");
        spur.Set("transportBy.team", "InLift");
        spur.Set("outputStrategy.strategyType", "Expression");
        spur.Set("outputStrategy.routingExpression", "item.level - 1");
        c.Elements.Add(spur);
        c.Connections.Add(new ConnectionConfig("src", "spurIn", "General"));
        for (int k = 1; k <= 2; k++)
        {
            // a buffer is short: the shuttle at one end of it, the lift at the other
            c.Elements.Add(Buffer("ib" + k, 2, "lift" + k));
            c.Connections.Add(new ConnectionConfig("spurIn", "ib" + k, "General"));
            c.Connections.Add(new ConnectionConfig("ib" + k, "wh", "General"));
            var ob = Buffer("ob" + k, 2, "out" + k);
            ob.Set("pickupLocation", "lift" + k);
            ob.Set("transportBy.team", "OutLift");
            c.Elements.Add(ob);
            c.Connections.Add(new ConnectionConfig("wh", "ob" + k, "General"));
            c.Connections.Add(new ConnectionConfig("ob" + k, "spurOut", "General"));
        }

        var s = new ElementConfig("wh", "StorageSystem", "wh");
        var ss = s.SettingsAs<StorageSystemSettings>();
        ss.LaneGrids = new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings { Pattern = "L{y}S{x}", X = 2, CountX = 3, PitchX = 1, CountY = 2, PitchY = 1, Level = 1, Capacity = 1, Access = AccessDiscipline.Lifo },
        };
        ss.PlacementFilter = "lane.level == item.level";
        ss.IoNodes = new List<StorageIoNodeSettings> { StorageIoNodeSettings.Of("in1", "1"), StorageIoNodeSettings.Of("in2", "2") };
        ss.IoSideLabel = "level";
        ss.InboundCapacity = 1;
        ss.InboundPerIoNode = true;
        ss.ReleaseAfterDwell = true;
        ss.MinimumDwellTime = 20;
        s.Set("lanePoints", true);
        s.Set("location", "io");
        s.Set("transportBy.team", "Shuttle");
        s.Set("transportBy.requirements", new List<RequirementSettings> { RequirementSettings.Of(1, "level == lane.level") });
        s.Set("putAwayByTransport", true);
        s.Set("locationPolicy", "FirstAvailable");
        s.Set("reserveExit", true);
        s.Set("outputStrategy.strategyType", "Expression");
        s.Set("outputStrategy.routingExpression", "item.level - 1");
        c.Elements.Add(s);

        c.Elements.Add(Buffer("spurOut", 10, "liftIO"));
        c.Elements.Add(new ElementConfig("done", "Sink", "done"));
        c.Connections.Add(new ConnectionConfig("spurOut", "done", "General"));

        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        var els = f.BuildModel(c);
        var log = new List<string>();
        foreach (string ib in new[] { "ib1", "ib2" })
        {
            string n = ib;
            els[ib].ItemEntered += (e, it) => log.Add(n + ":" + it.GetLabelText("code"));
        }
        f.StartModel();
        return (clock, f, log);
    }

    static void TestTwoStageAisle()
    {
        var arrivals = new[] { (0.0, "A", 1), (0.0, "B", 2), (0.0, "C", 1), (0.0, "D", 2) };
        var (clock, f, log) = BuildAisle(true, arrivals);
        clock.AdvanceClock(2000);
        var storage = (StorageSystem)f.GetElement("wh");
        Check(storage.TotalPutaways == 4, $"all put away ({storage.TotalPutaways})");
        Check(f.GetElement("done").GetStatsInputCount() == 4, $"all four reach the out-spur ({f.GetElement("done").GetStatsInputCount()})");
        Check(string.Join(" ", log.Take(2)) == "ib1:A ib1:C", "the in-lift's first trip serves level 1 only: " + string.Join(" ", log));
        Check(f.GetElement("ob1").GetStatsInputCount() == 2 && f.GetElement("ob2").GetStatsInputCount() == 2, "each load left through its level's out-buffer");
        foreach (var member in f.Teams["Shuttle"].Members)
            Check(member.TasksDone == 4, $"{member.Name} put away and retrieved its level's two loads ({member.TasksDone})");

        // without one drop per round the lift's first trip takes A and B, for two levels
        var (clock2, f2, log2) = BuildAisle(false, arrivals);
        clock2.AdvanceClock(2000);
        Check(f2.GetElement("done").GetStatsInputCount() == 4, "all through without it too");
        Check(string.Join(" ", log2.Take(2)) == "ib1:A ib2:B", "without it the first trip serves two levels: " + string.Join(" ", log2));
    }

    static void TestErrors()
    {
        string Error(Action a) { try { a(); return null; } catch (Exception e) { return e.Message; } }
        string noField = Error(() => Build(2, 1, 1, "levle == lane.level", null, null, (0.0, "A", 1)));
        Check(noField != null && noField.Contains("levle") && noField.Contains("Shuttle"), $"a condition on a field no member has ({noField})");
        string badLabel = Error(() => Build(2, 1, 1, null, null, new List<string> { "rack" }, (0.0, "A", 1)));
        Check(badLabel != null && badLabel.Contains("laneLabels") && badLabel.Contains("rack"), $"a lane label that is no lane field ({badLabel})");
        string idLabel = Error(() => Build(2, 1, 1, null, null, new List<string> { "id" }, (0.0, "A", 1)));
        Check(idLabel != null && idLabel.Contains("laneLabels") && idLabel.Contains("'id'"), $"a lane label that would hide the load's id ({idLabel})");
        string badProperty = Error(() => LaneGrid.Expand(new List<StorageLaneGridSettings> { new StorageLaneGridSettings { Properties = "level=3" } }, "wh"));
        Check(badProperty != null && badProperty.Contains("level"), $"a lane property named like a built-in field ({badProperty})");
        string colon = Error(() => LaneGrid.Expand(new List<StorageLaneGridSettings> { new StorageLaneGridSettings { Properties = "to:Dock=5" } }, "wh"));
        Check(colon != null && colon.Contains("to:Dock"), $"a lane property named like a distance read ({colon})");
        string joined = Error(() => ResourceBuild.DecodeRequirement("1#level == lane.level && aisle == lane.aisle#"));
        Check(joined != null && joined.Contains("';'"), $"a request condition not written as a whole condition fails ({joined})");
        Check(Error(() => ResourceBuild.DecodeRequirement("1#zone == 'lane.level'; skill == \"item.x\"#")) == null, "a quoted rooted name is a constant");
        string noLaneOnStation = Error(() =>
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10 };
            var team = new ResourceTeamConfig { Id = "Ops", Name = "Ops" };
            team.Members.Add(new ResourceMemberConfig { Name = "O1", Properties = new List<string> { "level = 1" } });
            c.ResourceTeams.Add(team);
            var st = new ElementConfig("m", "MultiServer", "m");
            st.Set("processBy.requirements", new List<RequirementSettings> { RequirementSettings.Of(1, "level == lane.level", "", "Ops") });
            c.Elements.Add(st);
            new HeadlessModelFactory(new SimClock(1)).BuildModel(c);
        });
        Check(noLaneOnStation != null && noLaneOnStation.Contains("lane"), $"a lane condition where no move has a lane ({noLaneOnStation})");
        string badLaneField = Error(() => Build(2, 1, 1, "level == lane.levle", null, null, (0.0, "A", 1)));
        Check(badLaneField != null && badLaneField.Contains("levle"), $"a lane field the lanes do not have ({badLaneField})");

        // a filter reading a label the load lacks: the lane is refused and the storage says so once
        var warnings = new List<string>();
        var old = SimLog.WarningSink; SimLog.WarningSink = w => warnings.Add(w);
        try
        {
            var m = Build(1, 2, 1, null, "lane.level == item.level", null, (0.0, "A", 0));
            m.Clock.AdvanceClock(100);
            Check(m.Storage.StoredItems.Count == 0, "the load without a level is not placed");
        }
        finally { SimLog.WarningSink = old; }
        Check(warnings.Count(w => w.Contains("placementFilter")) == 1, $"one warning names the filter ({string.Join(" | ", warnings)})");

        try
        {
            TuneModel = c => c.Elements.First(e => e.Id == "wh").SettingsAs<StorageSystemSettings>().PublishTo = "Nope";
            string noList = Error(() => Build(1, 1, 1, null, null, null, (0.0, "A", 1)));
            Check(noList != null && noList.Contains("publishTo") && noList.Contains("Nope"), $"publishTo naming no list ({noList})");
            TuneModel = c => { c.Lists.Add(new ListConfig { Id = "Stock", Name = "Stock" }); c.Elements.First(e => e.Id == "wh").SettingsAs<StorageSystemSettings>().PublishTo = "Stock"; };
            string noOutput = Error(() => Build(1, 1, 1, null, null, null, (0.0, "A", 1)));
            Check(noOutput != null && noOutput.Contains("no output connection"), $"publishTo without an output connection ({noOutput})");
            var withOutput = PublishedAisle(1, "to");
            TuneModel = c => { withOutput(c); c.Elements.First(e => e.Id == "wh").SettingsAs<StorageSystemSettings>().CallerLabel = "id"; };
            string idLabel2 = Error(() => Build(2, 1, 1, null, null, null, (0.0, "A", 1)));
            Check(idLabel2 != null && idLabel2.Contains("callerLabel"), $"a caller label that would overwrite the load's id ({idLabel2})");
            Tune = ss => { ss.LaneLabels = new List<string> { "level" }; ss.CallerLabel = "level"; };
            TuneModel = withOutput;
            string laneLabel = Error(() => Build(2, 1, 1, null, null, null, (0.0, "A", 1)));
            Check(laneLabel != null && laneLabel.Contains("callerLabel") && laneLabel.Contains("level"), $"a caller label that would overwrite a lane label ({laneLabel})");
            Tune = null;
            TuneModel = c => { withOutput(c); c.Connections.Add(new ConnectionConfig("wh", "Stock", "PushToList")); };
            string both = Error(() => Build(2, 1, 1, null, null, null, (0.0, "A", 1)));
            Check(both != null && both.Contains("publishTo"), $"publishTo and a push to a list ({both})");
        }
        finally { TuneModel = null; Tune = null; }

        string noY =Error(() => LaneGrid.Expand(new List<StorageLaneGridSettings> { new StorageLaneGridSettings { Pattern = "S{x}", CountX = 2, CountY = 3 } }, "wh"));
        Check(noY != null && noY.Contains("{y}"), $"levels need {{y}} in the pattern ({noY})");
    }
}
