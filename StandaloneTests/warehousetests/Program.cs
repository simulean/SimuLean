// Standalone tests of the warehouse supply: a storage publishing its stock as a
// model list (a pull retrieves the item and the storage's transport delivers it to the puller), waiting pulls, the
// storage's own move times and programmatic retrievals of a published stock; the Intralogistics pack's PickFace (single
// pieces, kanban replenishment, empties port, list output) and BaseStockReplenisher (truckloads of the consumed mix, lead
// time, unloading windows, forklift unloading, initial stock). Expected times are hand-computed (see each test).
// Run: dotnet run  (from StandaloneTests/warehousetests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Results;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Testing;
using SimuLean.Intralogistics;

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

    static void Times(List<double> actual, double[] expected, string what)
    {
        Check(actual.Count == expected.Length, $"{what}: {expected.Length} times expected, got {actual.Count} ({string.Join(", ", actual)})");
        for (int i = 0; i < Math.Min(actual.Count, expected.Length); i++) Near(actual[i], expected[i], $"{what} #{i + 1}");
    }

    static int Main()
    {
        Run("Published stock: a list pull digs (blocker re-homed) and the forklift delivers to the puller", TestStockListPull);
        Run("A pull with no room to re-home its blocker waits; it starts when a retrieval frees the lane", TestWaitingPull);
        Run("Storage keys (physical dimensions, put-away by the team) and a lane's room through the config", TestStorageKeysRoundTrip);
        Run("Storage moves use the element's transport load / unload times when set", TestStorageMoveTimes);
        Run("Programmatic retrieval of a published stock withdraws the entry; the Retrieved event", TestProgrammaticRetrieval);
        Run("Pick face: kanban of one load, single pieces, empties port, truckload of the consumed mix", TestPickFaceKanban);
        Run("Replenisher: lead time, unloading window, forklift unloading, consumed mix per truck", TestBaseStockTruck);
        Run("Pick face pieces published to a list: pulled by query sku == X; reserve load and reorder point", TestPiecesList);
        Run("Replenisher observing a storage: programmatic retrievals are consumption; unknown SKUs ignored", TestReplenisherObserves);
        Run("Replenisher: a reorder point on the inventory position (stock units), base stock counted in units, the pipeline at time 0", TestReorderPointAndPipeline);
        Run("Codec round trip, SKU table, config errors", TestCodec);
        Run("Size from the model: the replenisher's and the face's loads, the face's pieces; labels win", TestModelSizes);
        Run("User example warehouse_to_line: a warehouse supplies an assembly line through pick faces and a tugger train", TestWarehouseToLine);
        Run("Cross-belt sorter: items to their chute, a full chute's items go round and the reject chute takes them after 3 rounds", TestCrossBeltSorterRecirculation);
        Run("Cross-belt sorter: every item rides one carrier (entries at the lanes' carrier times), the ring never waits for the induction", TestCrossBeltSorterCarriers);
        Run("Cross-belt sorter: the composition's lanes, chutes and connections; a spec that cannot be built fails naming it", TestCrossBeltSorterLayout);
        Run("Cross-belt sorter element: the loop from its size, a whole number of carriers, every part on one set of settings", TestSorterElementParts);
        Run("Cross-belt sorter element: items ride one carrier round after round and a chute holds what fits in its length", TestSorterElementRun);
        Run("Cross-belt sorter element: a study varies it as one element; param() reads it; a stop stops the whole ring", TestSorterElementAsOne);
        Run("Cross-belt sorter element: an outlet without a chute hands its items to the next element, or they go round again", TestSorterElementWithoutChutes);
        Run("Cross-belt sorter element: what follows its chutes names the sorter as its feeder", TestSorterElementFeeds);
        Run("Cross-belt sorter element: what cannot be built or connected fails naming the sorter", TestSorterElementErrors);
        Run("Cross-belt sorter element: a reaction that listens to it or acts on it is refused by its name", TestSorterElementReactions);
        Run("Cross-belt sorter element: an item without a destination goes to the reject chute, whatever its route", TestSorterElementNoDestination);
        Run("Cross-belt sorter element: a metric of the sorter names its parts", TestSorterElementMetricHint);
        Run("Cross-belt sorter element: an item for a chute there is not is told once after five rounds; one the reject chute takes, or that gets its route late, is not", TestSorterElementLostItems);
        Run("A storage whose next element never gets a load is warned about; a dwell, a list or no next element is not", TestStorageThatKeepsAll);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // Builds and starts a config; records the entry times of the given elements.
    static (HeadlessModelFactory f, SimClock clock, Dictionary<string, List<double>> times) Build(SimulationConfig c, params string[] watch)
    {
        var clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var times = new Dictionary<string, List<double>>();
        foreach (string w in watch)
        {
            var list = new List<double>(); times[w] = list;
            f.GetElement(w).ItemEntered += (e, it) => list.Add(clock.GetSimulationTime());
        }
        f.StartModel();
        return (f, clock, times);
    }

    // A 57.4 m ring (82 carriers at 0.7 m, 1.5 m/s, one lap 38.27 s), chutes 1–4 at 10, 20, 30, 40 m, the reject chute at
    // 55 m. 20 parcels inducted from 0, one every 0.5 s, routes 1, 2, 3, 4 in turn (5 each), then one with no destination
    // at 10. Chutes 1–3 feed a sink each; chute 4 feeds nothing, so it holds its first 3 parcels (0.6 m each on 2 m) and is full
    // for good: route 4's last 2 parcels circle the loop three times and the reject chute takes them, with the one without a
    // destination after its first round. Deterministic (no draw): one run.
    static (SimulationConfig config, CrossBeltSorterLayout layout) SorterModel(int parcels = 20)
    {
        var c = new SimulationConfig { Seed = 1 };
        var spec = new CrossBeltSorterSpec
        {
            Name = "XB", RingLength = 57.4, CarrierPitch = 0.7, Speed = 1.5, Phase = 0, RejectPosition = 55, ChuteLength = 2,
            Chutes = { new SorterOutlet(10), new SorterOutlet(20), new SorterOutlet(30), new SorterOutlet(40) },
        };
        var src = new ElementConfig("Parcels", "Source", "Parcels");
        var table = new Dictionary<string, List<string>>
        { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(), ["route"] = new List<string>(), ["nodest"] = new List<string>() };
        for (int i = 0; i < parcels; i++)
        {
            table["Time"].Add((0.5 * i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            table["Name"].Add("P"); table["Q"].Add("1"); table["route"].Add((i % 4 + 1).ToString()); table["nodest"].Add("0");
        }
        table["Time"].Add("10"); table["Name"].Add("N"); table["Q"].Add("1"); table["route"].Add("0"); table["nodest"].Add("1");
        ((SourceSettings)src.Settings).ArrivalsTable = table;
        c.Elements.Add(src);
        var layout = CrossBeltSorter.AddTo(c, spec);
        c.Connections.Add(new ConnectionConfig("Parcels", layout.Induction));
        for (int k = 1; k <= 3; k++)
        {
            c.Elements.Add(new ElementConfig("Out" + k, "Sink", "Out" + k));
            layout.Connect(c, layout.Exits[k - 1], "Out" + k);
        }
        c.Elements.Add(new ElementConfig("Rejected", "Sink", "Rejected"));
        layout.Connect(c, layout.Reject, "Rejected");
        return (c, layout);
    }

    static void TestCrossBeltSorterRecirculation()
    {
        var (c, layout) = SorterModel();
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var routes = new Dictionary<string, List<string>>();
        foreach (string s in new[] { "Out1", "Out2", "Out3", "Rejected" })
        {
            var list = new List<string>(); routes[s] = list;
            f.GetElement(s).ItemEntered += (e, it) => list.Add(it.GetLabelOrDefault("route") + "/" + it.GetLabelOrDefault("rounds"));
        }
        f.StartModel();
        clock.AdvanceClock(400);
        for (int k = 1; k <= 3; k++)
            Check(routes["Out" + k].Count == 5 && routes["Out" + k].TrueForAll(r => r == k + "/1"),
                  $"chute {k}: its 5 parcels, on their first round: {string.Join(" ", routes["Out" + k])}");
        Check(f.GetElement(layout.Exits[3].Chute).GetQueueLength() == 3, "chute 4 holds its first 3 parcels: " + f.GetElement(layout.Exits[3].Chute).GetQueueLength());
        var rejected = routes["Rejected"];
        Check(rejected.Count == 3 && rejected.FindAll(r => r == "4/3").Count == 2 && rejected.Contains("0/1"),
              "rejected: route 4's last 2 after 3 rounds, the one without a destination after 1: " + string.Join(" ", rejected));
        int onRing = 0;
        foreach (string lane in layout.Ring) onRing += f.GetElement(lane).GetQueueLength();
        Check(onRing == 0, "nothing left on the ring: " + onRing);
    }

    static void TestCrossBeltSorterCarriers()
    {
        var (c, layout) = SorterModel();
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        int offCarrier = 0, entries = 0, late = 0;
        for (int i = 0; i < layout.Ring.Count; i++)
        {
            var lane = (LengthLimitedQueue)f.GetElement(layout.Ring[i]);
            double interval = lane.CarrierInterval, phase = lane.EntryPhase;
            lane.ItemEntered += (e, it) =>
            {
                entries++;
                double k = (clock.GetSimulationTime() - phase) / interval;
                if (Math.Abs(k - Math.Round(k)) * interval > 1e-6) offCarrier++;
            };
        }
        // the time between an item's entries into two consecutive lanes is the first lane's travel (it never waits)
        var entered = new Dictionary<Item, (int lane, double t)>();
        for (int i = 0; i < layout.Ring.Count; i++)
        {
            int idx = i;
            var lane = (LengthLimitedQueue)f.GetElement(layout.Ring[i]);
            int prev = (i - 1 + layout.Ring.Count) % layout.Ring.Count;
            var prevLane = (LengthLimitedQueue)f.GetElement(layout.Ring[prev]);
            double prevTravel = prevLane.LaneLengths[0] / prevLane.Speed;
            lane.ItemEntered += (e, it) =>
            {
                double t = clock.GetSimulationTime();
                if (entered.TryGetValue(it, out var was) && was.lane == prev && Math.Abs(t - was.t - prevTravel) > 1e-6) late++;
                entered[it] = (idx, t);
            };
        }
        f.StartModel();
        clock.AdvanceClock(400);
        Check(entries > 21 * 2, "items entered the ring's lanes: " + entries);
        Check(offCarrier == 0, "every entry at a carrier of its lane: " + offCarrier + " off");
        Check(late == 0, "no item waits between two lanes of the ring: " + late + " late");
    }

    static void TestCrossBeltSorterLayout()
    {
        var (c, layout) = SorterModel(4);
        Check(layout.Ring.Count == 6 && layout.Induction == "XB_Ring00" && layout.Exits.Count == 5 && layout.Reject.Chute == "XB_Reject",
              "6 lanes (induction, 4 chutes, reject), chutes XB_Chute01–04, XB_Reject: " + string.Join(",", layout.Ring));
        var ring0 = c.Elements.Find(e => e.Name == "XB_Ring00");
        var lls = (LengthLimitedQueueSettings)ring0.Settings;
        Check(lls.LaneLengths[0] == 10 && lls.EntryPitch == 0.7 && lls.Speed == 1.5 && lls.EntryPhase == 0,
              "the induction lane: 10 m to chute 1, pitch 0.7, 1.5 m/s, phase 0");
        Check(lls.InputStrategy.Priority != null && lls.InputStrategy.Priority[0] == "XB_Ring05", "the ring first at the induction");
        var ring2 = (LengthLimitedQueueSettings)c.Elements.Find(e => e.Name == "XB_Ring02").Settings;
        Check(Math.Abs(ring2.EntryPhase - 20 / 1.5) < 1e-12 && ring2.LaneLengths[0] == 10, "a lane's phase is the first's plus its travel");
        var ring5 = (LengthLimitedQueueSettings)c.Elements.Find(e => e.Name == "XB_Ring05").Settings;
        Check(Math.Abs(ring5.LaneLengths[0] - 2.4) < 1e-9, "the last lane closes the loop (55 → 57.4)");
        var outs = c.Connections.FindAll(k => k.SourceId == "XB_Ring01").ConvertAll(k => k.TargetId);
        Check(string.Join(",", outs) == "XB_Chute02,XB_Ring02", "a lane offers its chute first, then the next lane: " + string.Join(",", outs));
        foreach (var (spec, what) in new (CrossBeltSorterSpec, string)[]
        {
            (new CrossBeltSorterSpec { Name = "Bad", RingLength = 20, RejectPosition = 19, Chutes = { new SorterOutlet(25) } }, "chute 1 at 25"),
            (new CrossBeltSorterSpec { Name = "Bad", RingLength = 20, RejectPosition = 19, Speed = 0, Chutes = { new SorterOutlet(5) } }, "speed"),
            (new CrossBeltSorterSpec { Name = "Bad", RingLength = 20, RejectPosition = 19 }, "at least one chute"),
            (new CrossBeltSorterSpec { Name = "Bad", RingLength = 20, RejectPosition = 19, Chutes = { new SorterOutlet(5, "Bad_Reject") } }, "both named"),
            (new CrossBeltSorterSpec { Name = "Bad", RingLength = 20, RejectPosition = 19, RouteLabel = "dest-id", Chutes = { new SorterOutlet(5) } }, "label name"),
        })
        {
            try { CrossBeltSorter.AddTo(new SimulationConfig(), spec); Check(false, "must fail: " + what); }
            catch (FormatException e) { Check(e.Message.Contains("'Bad'") && e.Message.Contains(what), "fails naming the sorter and the cause: " + e.Message); }
        }
    }

    // Straights of 10 m and a radius of 5 / π m (half-turns of 5 m): a loop of 30 m, on it 43 carriers at 0.7 m wanted
    // (30 ÷ 0.7 = 42.86). Induction at 1 m; chutes at 3, 5, 7 m of each straight; 12 parcels at once for chutes 1 and 6.
    static SimulationConfig SorterElement()
    {
        var c = new SimulationConfig { Seed = 1 };
        var src = new ElementConfig("Parcels", "Source", "Parcels");
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(), ["route"] = new List<string>() };
        for (int i = 0; i < 12; i++) { table["Time"].Add("0"); table["Name"].Add("P"); table["Q"].Add("1"); table["route"].Add(i % 2 == 0 ? "1" : "6"); }
        ((SourceSettings)src.Settings).ArrivalsTable = table;
        c.Elements.Add(src);
        var e = new ElementConfig("id-7", "CrossBeltSorter", "S");
        var s = e.SettingsAs<CrossBeltSorterSettings>();
        s.StraightLength = 10; s.CurveRadius = 5 / Math.PI; s.InductionPosition = 1; s.ChutesPerStraight = 3; s.FirstChute = 3; s.ChuteSpacing = 2;
        s.ChuteLength = 2; s.DefaultItemLength = 0.6; s.ChuteGap = 0.1; s.MaxRounds = 3;
        c.Elements.Add(e);
        c.Elements.Add(new ElementConfig("Out", "Sink", "Out"));
        c.Elements.Add(new ElementConfig("Rejected", "Sink", "Rejected"));
        c.Connections.Add(new ConnectionConfig("Parcels", "id-7"));
        c.Connections.Add(new ConnectionConfig("id-7", "Out", "PortOutput") { Port = "1" });
        c.Connections.Add(new ConnectionConfig("id-7", "Rejected", "PortOutput") { Port = "reject" });
        return c;
    }

    static void TestSorterElementLostItems()
    {
        List<string> Said(string lost, int maxRounds, bool corrected = false, string noDestination = null)
        {
            var c = SorterElement();
            var table = ((SourceSettings)c.Elements[0].Settings).ArrivalsTable;
            table["route"][3] = table["route"][5] = lost;
            c.Elements[1].SettingsAs<CrossBeltSorterSettings>().MaxRounds = maxRounds;
            var labels = new List<string>();
            if (noDestination != null) labels.Add("nodest = " + noDestination);
            if (labels.Count > 0) c.Elements[0].Set("createLabels", labels);
            var (f, clock, t) = Build(c, "Out", "Rejected");
            clock.AdvanceClock(40);
            if (corrected)
                foreach (var e in f.GetAllElements().Values)
                    if (e.Name.StartsWith("S_Ring")) foreach (Item item in e.StatsCollector.ItemsInside) if (item.GetLabelText("route") == lost) item.SetLabelValue("route", 1.0);
            clock.AdvanceClock(1000);
            return clock.Context.CountedWarnings.Where(w => w.Text.Contains("Sorter 'S'")).Select(w => w.Times + " x " + w.Text).ToList();
        }
        var w = Said("9", 1000000);
        // chute 6 has nowhere to go in this model: only the value without a chute is told
        Check(w.Count == 1 && w[0].StartsWith("2 x ") && w[0].Contains("'route' is '9'") && w[0].Contains("1, 2, 3, 4, 5, 6"), "told once for two items of one value: " + string.Join(" | ", w));
        Check(Said("9", 3).Count == 0, "the reject chute takes them after 3 rounds: in silence");
        Check(Said("1.0", 1000000).Count == 0, "the same number written otherwise is the chute's");
        Check(Said("9", 1000000, corrected: true).Count == 0, "one that gets its route as it circles: in silence");
        Check(Said("9", 1000000, noDestination: "1").Count == 0, "one without a destination leaves by the reject chute: in silence");
    }

    static void TestSorterElementParts()
    {
        var given = SorterElement();
        var c = CompositeExpansion.Expand(given);
        Check(given.Elements.Count == 4 && given.Connections.Count == 3 && given.Elements[1].Type == "CrossBeltSorter", "the given config is left as it was");
        Check(c.Elements.TrueForAll(e => e.Type != "CrossBeltSorter"), "no sorter element in what is built");
        var lanes = c.Elements.FindAll(e => e.Name.StartsWith("S_Ring"));
        Check(lanes.Count == 8, "8 ring lanes: the induction, 6 chutes and the reject chute: " + lanes.Count);
        double total = 0, at = 0;
        var starts = new List<double>();
        foreach (var l in lanes)
        {
            var q = l.SettingsAs<LengthLimitedQueueSettings>();
            starts.Add(at + 1); at += q.LaneLengths[0]; total += q.LaneLengths[0];
            Near(q.EntryPitch, 30.0 / 43, l.Name + ": the pitch that closes the loop with 43 carriers", 1e-12);
        }
        Near(total, 30, "the lanes make the loop", 1e-9);
        Times(starts, new[] { 1.0, 3, 5, 7, 18, 20, 22, 24 }, "a lane starts at the induction and at each outlet (second straight from 15; reject 1 m before its end)");
        var chute = c.Elements.Find(e => e.Name == "S_Chute06");
        Check(chute.Type == "LengthLimitedQueue" && chute.SettingsAs<LengthLimitedQueueSettings>().LaneLengths[0] == 2, "a chute is a lane of its length");
        Check(c.Connections.Exists(k => k.SourceId == "Parcels" && k.TargetId == "S_Ring00") && c.Connections.Exists(k => k.SourceId == "S_Chute01" && k.TargetId == "Out")
              && c.Connections.Exists(k => k.SourceId == "S_Reject" && k.TargetId == "Rejected"), "its connections go to its parts");
        var plain = ReferenceModels.StorageStockListPull();
        Check(ReferenceEquals(CompositeExpansion.Expand(plain), plain), "a model with no composite element is built from the config itself");

        // given positions, names, routes and conditions; two chutes at one place (both sides of the loop)
        var s = given.Elements[1].SettingsAs<CrossBeltSorterSettings>();
        s.ChutePositions = new[] { 4.0, 4, 0.5 };
        s.ChuteNames = new List<string> { "North", "South" };
        s.ChuteRoutes = new List<string> { "N", "" };
        s.ChuteConditions = new List<string> { "item.age < 100 || item.rounds > 1" };
        c = CompositeExpansion.Expand(given);
        string Cond(string n) => c.Elements.Find(e => e.Name == n).Get<string>("inputStrategy.condition");
        Check(Cond("North") == "item.route == 'N' && (item.nodest ?? 0) != 1 && (item.age < 100 || item.rounds > 1)" && Cond("South").StartsWith("item.route == 2 && (item.nodest ?? 0) != 1 && (")
              && Cond("S_Chute03").StartsWith("item.route == 3 && (item.nodest ?? 0) != 1 && ("), "each chute's route and the common condition: " + Cond("North"));
        Check(c.Elements.FindAll(e => e.Name.StartsWith("S_Ring")).Count == 4, "two chutes at one place share the lane before them; one before the induction is reached at the end of the round");
        Check(c.Connections.Exists(k => k.SourceId == "North" && k.TargetId == "Out"), "port 1 is the first chute, whatever its name");
    }

    static void TestSorterElementRun()
    {
        var (f, clock, t) = Build(SorterElement(), "Out", "Rejected");
        int offCarrier = 0, late = 0;
        var entered = new Dictionary<Item, (int lane, double t)>();
        for (int i = 0; i < 8; i++)
        {
            int idx = i;
            var lane = (LengthLimitedQueue)f.GetElement($"S_Ring{i:00}");
            var before = (LengthLimitedQueue)f.GetElement($"S_Ring{(i + 7) % 8:00}");
            lane.ItemEntered += (e, it) =>
            {
                double now = clock.GetSimulationTime(), k = (now - lane.EntryPhase) / lane.CarrierInterval;
                if (Math.Abs(k - Math.Round(k)) * lane.CarrierInterval > 1e-6) offCarrier++;
                if (entered.TryGetValue(it, out var was) && Math.Abs(now - was.t - before.LaneLengths[0] / before.Speed) > 1e-6) late++;
                entered[it] = (idx, now);
            };
        }
        clock.AdvanceClock(300);
        Check(offCarrier == 0 && late == 0, $"round after round on one carrier: {offCarrier} off it, {late} late");
        // the first parcel: 2 m of ring and 2 m of chute, 1.5 and 1.2 m/s
        Near(t["Out"][0], 2 / 1.5 + 2 / 1.2, "the first parcel out");
        Check(t["Out"].Count == 6, "route 1: all 6 out: " + t["Out"].Count);
        Check(f.GetElement("S_Chute06").GetQueueLength() == 3, "a 2 m chute that feeds nothing holds 3 parcels of 0.6 m at 0.1 m: " + f.GetElement("S_Chute06").GetQueueLength());
        Check(t["Rejected"].Count == 3, "the 3 that never found room are rejected after their rounds: " + t["Rejected"].Count);
    }

    static void TestSorterElementWithoutChutes()
    {
        // outlet 1 into a sink and outlet 6 into a place for one item that nothing empties; the reject outlet has no chute either
        var c = SorterElement();
        var s = c.Elements[1].SettingsAs<CrossBeltSorterSettings>();
        s.ChuteLengths = new double[] { 0, 2, 2, 2, 2, 0 };
        s.RejectLength = 0;
        var place = new ElementConfig("Place", "Queue", "Place");
        place.Set("capacity", 1);
        c.Elements.Add(place);
        c.Connections.Add(new ConnectionConfig("id-7", "Place", "PortOutput") { Port = "6" });
        var x = CompositeExpansion.Expand(c);
        Check(!x.Elements.Exists(e => e.Name == "S_Chute01" || e.Name == "S_Chute06" || e.Name == "S_Reject") && x.Elements.Exists(e => e.Name == "S_Chute02"),
              "no element for an outlet without a chute");
        string To(string from, SimulationConfig m) => string.Join(",", m.Connections.FindAll(k => k.SourceId == from).ConvertAll(k => k.TargetId));
        Check(To("S_Ring00", x) == "Out,S_Ring01" && To("S_Ring01", x) == "S_Chute02,S_Ring02", "the ring lane is connected to what follows, before the next lane: " + To("S_Ring00", x));

        var (f, clock, t) = Build(c, "Out", "Place", "Rejected");
        var wrong = new List<string>();
        f.GetElement("Out").ItemEntered += (e, it) => { if ((string)it.GetLabelOrDefault("route").ToString() != "1") wrong.Add("Out"); };
        f.GetElement("Rejected").ItemEntered += (e, it) => { if (it.GetLabelOrDefault("rounds").ToString() != "3") wrong.Add("Rejected"); };
        clock.AdvanceClock(300);
        Near(t["Out"][0], 2 / 1.5, "straight off its carrier: no chute time");
        Check(t["Out"].Count == 6 && t["Place"].Count == 1, $"route 1 out, one item in the place for one: {t["Out"].Count}, {t["Place"].Count}");
        Check(t["Rejected"].Count == 5 && wrong.Count == 0, $"the other 5 of route 6 go round three times and are rejected: {t["Rejected"].Count}; {string.Join(",", wrong)}");

        // the place empties: the next one round takes it
        place.Set("capacity", 1);
        c.Elements.Add(new ElementConfig("After", "MultiServer", "After"));
        c.Elements[c.Elements.Count - 1].Set("delayStrategy", SamplerSettings.Constant(5));
        c.Elements.Add(new ElementConfig("Done", "Sink", "Done"));
        c.Connections.Add(new ConnectionConfig("Place", "After"));
        c.Connections.Add(new ConnectionConfig("After", "Done"));
        s.MaxRounds = 1000;
        (f, clock, t) = Build(c, "Out", "Done", "Rejected");
        clock.AdvanceClock(300);
        Check(t["Done"].Count == 6 && t["Rejected"].Count == 0, $"all 6 get in as there is room: {t["Done"].Count} done, {t["Rejected"].Count} rejected");

        // an outlet that leads nowhere lets its items go on; the ring stopped, no item leaves by an outlet that is not its own
        var nowhere = SorterElement();
        nowhere.Elements[1].SettingsAs<CrossBeltSorterSettings>().ChuteLength = 0;
        var stop = new DowntimeConfig("stop", "Timetable", "id-7");
        stop.Set("rows", new List<DowntimeIntervalSettings> { DowntimeIntervalSettings.Of("id-7", 2, 10) });
        nowhere.Downtimes.Add(stop);
        (f, clock, t) = Build(nowhere, "Out", "Rejected");
        wrong.Clear();
        f.GetElement("Out").ItemEntered += (e, it) => { if (it.GetLabelOrDefault("route").ToString() != "1") wrong.Add("Out"); };
        clock.AdvanceClock(300);
        Check(t["Out"].Count == 6 && t["Rejected"].Count == 6 && wrong.Count == 0, $"6 out, the 6 with nowhere to go rejected: {t["Out"].Count}, {t["Rejected"].Count}; {string.Join(",", wrong)}");

        // two outlets at one position, one with a chute: in their order; both into one element: one connection, either route
        var both = SorterElement();
        s = both.Elements[1].SettingsAs<CrossBeltSorterSettings>();
        s.ChutePositions = new[] { 4.0, 4 };
        s.ChuteLengths = new[] { 0.0, 2 };
        both.Connections.Add(new ConnectionConfig("id-7", "Rejected", "PortOutput") { Port = "2" });
        Check(To("S_Ring00", CompositeExpansion.Expand(both)) == "Out,S_Chute02,S_Ring01", "the first outlet's element, the second's chute, the next lane");
        s.ChuteLengths = new[] { 2.0, 0 };
        Check(To("S_Ring00", CompositeExpansion.Expand(both)) == "S_Chute01,Rejected,S_Ring01", "the first outlet's chute, the second's element, the next lane");
        s.ChuteLength = 0; s.ChuteLengths = null;
        both.Connections[both.Connections.Count - 1].TargetId = "Out";
        x = CompositeExpansion.Expand(both);
        var ring = x.Elements.Find(e => e.Name == "S_Ring00");
        string label = ring.Get<List<string>>("entryLabels").Find(r => r.StartsWith("sorterOutlet"));
        Check(To("S_Ring00", x) == "Out,S_Ring01" && label == "sorterOutlet = (item.route == 1 && (item.nodest ?? 0) != 1) ? 'Out' : (item.route == 2 && (item.nodest ?? 0) != 1) ? 'Out' : ''",
              "both into one element: " + To("S_Ring00", x) + " " + label);

        // the reject outlet where an outlet is that is always full: its items are rejected all the same
        var shared = SorterElement();
        s = shared.Elements[1].SettingsAs<CrossBeltSorterSettings>();
        s.ChuteLength = 0; s.RejectLength = 0;
        s.ChutePositions = new[] { 4.0, 12 };
        s.RejectPosition = 12;
        s.ChuteRoutes = new List<string> { "1", "6" };
        shared.Elements.Add(place);
        shared.Connections.Add(new ConnectionConfig("id-7", "Place", "PortOutput") { Port = "2" });
        (f, clock, t) = Build(shared, "Out", "Place", "Rejected");
        clock.AdvanceClock(300);
        Check(t["Out"].Count == 6 && t["Place"].Count == 1 && t["Rejected"].Count == 5, $"one place for both: {t["Out"].Count} out, {t["Place"].Count} in the place, {t["Rejected"].Count} rejected");

        // straight into another sorter whose carriers come by at the same times (else none is there to take the item): the
        // destination is its induction lane, whichever of the two is built first
        foreach (bool first in new[] { true, false })
        {
            var two = SorterElement();
            two.Elements[1].SettingsAs<CrossBeltSorterSettings>().ChuteLength = 0;
            var second = new ElementConfig("id-8", "CrossBeltSorter", "S2") { Settings = two.Clone().Elements[1].Settings };
            second.SettingsAs<CrossBeltSorterSettings>().Phase = two.Elements[1].SettingsAs<CrossBeltSorterSettings>().ToSpec("S").Chutes[5].Position / 1.5;
            two.Elements.Insert(first ? 1 : 2, second);
            two.Elements.Add(new ElementConfig("Out2", "Sink", "Out2"));
            two.Connections.Add(new ConnectionConfig("id-7", "id-8", "PortOutput") { Port = "6" });
            two.Connections.Add(new ConnectionConfig("id-8", "Out2", "PortOutput") { Port = "6" });
            (f, clock, t) = Build(two, "Out", "Out2", "Rejected");
            clock.AdvanceClock(600);
            Check(t["Out"].Count == 6 && t["Out2"].Count == 6 && t["Rejected"].Count == 0, $"two sorters in a row: {t["Out"].Count}, {t["Out2"].Count}, {t["Rejected"].Count}");
        }
    }

    static void TestSorterElementAsOne()
    {
        var c = SorterElement();
        // one factor moves every part
        var faster = c.Clone();
        faster.Elements[1].Set("speed", 3.0);
        var parts = CompositeExpansion.Expand(faster).Elements.FindAll(e => e.Name.StartsWith("S_Ring"));
        Check(parts.TrueForAll(e => e.SettingsAs<LengthLimitedQueueSettings>().Speed == 3), "its speed is every lane's");
        string problem = new SimuLean.Optimization.Study(c).Factor("S.speed", "1.5", "2").Factor("S.chuteLength", "2", "4").Metric("out", "Out.input").Validate();
        Check(problem == null, "its settings are study factors: " + problem);
        problem = new SimuLean.Optimization.Study(c).Factor("S.speed", "1.5", "2").Metric("held", "S_Chute06.content").Validate();
        Check(problem == null, "a part's statistic is a metric: " + problem);
        var back = ConfigJson.Deserialize(ConfigJson.Serialize(c));
        Check(back.Elements[1].SettingsAs<CrossBeltSorterSettings>().ChutesPerStraight == 3, "it is saved and read as one element");
        Check(SimuLean.Logic.ModelLogic.UnsetLabelReads(c).TrueForAll(w => !w.Contains("rounds")), "the label it counts the rounds in is known: " + string.Join("; ", SimuLean.Logic.ModelLogic.UnsetLabelReads(c)));

        // an expression reads its settings
        c.Elements[2].Set("tallies", new List<string> { "v = param('S', 'speed')" });
        // stopped from 2 to 12: nothing gets out in between, and everything arrives in the end
        var stop = new DowntimeConfig("stop", "Timetable", "id-7");
        stop.Set("rows", new List<DowntimeIntervalSettings> { DowntimeIntervalSettings.Of("id-7", 2, 10) });
        c.Downtimes.Add(stop);
        var (f, clock, t) = Build(c, "Out", "Rejected");
        clock.AdvanceClock(400);
        var stopped = f.DowntimesById["stop"];
        Check(stopped.Count == 8, "a stop of the sorter stops its 8 ring lanes: " + stopped.Count);
        int during = t["Out"].FindAll(x => x > 2 + 2 / 1.2 + 1e-6 && x < 12).Count;
        Check(during == 0, "no parcel leaves the ring while it is stopped: " + during);
        Check(t["Out"].Count == 6 && t["Rejected"].Count == 3, $"all arrive afterwards: {t["Out"].Count} out, {t["Rejected"].Count} rejected");
    }

    static void TestSorterElementFeeds()
    {
        // what stands after its chutes names the sorter: its first feeder, its main input, the legs of a transfer
        var c = SorterElement();
        c.Elements.Add(new ElementConfig("By hand", "Source", "By hand"));
        var line = new ElementConfig("Line", "Queue", "Line");
        line.Set("inputStrategy.priority", new List<string> { "S" });
        var pack = new ElementConfig("Pack", "Combiner", "Pack");
        pack.Set("inputOrder", new List<string> { "id-7", "By hand" });
        var turn = new ElementConfig("Turn", "Transfer", "Turn");
        turn.Set("inputs", new List<string> { "By hand", "id-7" });
        turn.Set("inputLegs", new[] { 1.0, 2.0 });
        turn.Set("inputHeadings", new[] { 0.0, 90.0 });
        c.Elements.AddRange(new[] { line, pack, turn });
        void Port(string port, string to) => c.Connections.Add(new ConnectionConfig("id-7", to, "PortOutput") { Port = port });
        Port("2", "Line"); Port("3", "Pack"); Port("4", "Turn"); Port("5", "Turn");
        var owners = new Dictionary<string, string>();
        var x = CompositeExpansion.Expand(c, null, owners);
        string Join<T>(IEnumerable<T> list) => string.Join(",", list);
        ElementConfig Named(string n) => x.Elements.Find(e => e.Name == n);
        Check(Join(Named("Line").Get<List<string>>("inputStrategy.priority", null)) == "S_Chute02", "the priority is its chute's");
        Check(Join(Named("Pack").SettingsAs<CombinerSettings>().InputOrder) == "S_Chute03,By hand", "the main input is its chute");
        var t = Named("Turn").SettingsAs<TransferSettings>();
        Check(Join(t.Inputs) == "By hand,S_Chute04,S_Chute05" && Join(t.InputLegs) == "1,2,2" && Join(t.InputHeadings) == "0,90,90", "each chute comes in where the sorter did: " + Join(t.Inputs));
        Check(owners["S_Chute04"] == "id-7" && owners["S_Ring00"] == "id-7" && !owners.ContainsKey("Line"), "each part's owner is known");
        Check(Math.Abs(c.Elements[1].SettingsAs<CrossBeltSorterSettings>().ToSpec("S").RingLength - 30) < 1e-9, "its size is known without building it");
    }

    static void TestSorterElementErrors()
    {
        void Fails(string what, Action<SimulationConfig, CrossBeltSorterSettings> change)
        {
            var c = SorterElement();
            change(c, c.Elements[1].SettingsAs<CrossBeltSorterSettings>());
            try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); Check(false, "must fail: " + what); }
            catch (FormatException e) { Check(e.Message.Contains("'S'") && e.Message.Contains(what), $"fails naming the sorter and '{what}': {e.Message}"); }
        }
        Fails("chuteLengths has 7 entries", (c, s) => s.ChuteLengths = new double[7]);
        Fails("reads element.content", (c, s) => { s.ChuteLength = 0; s.ChuteConditions = new List<string> { "element.content < 2" }; });
        Fails("reads origin.name", (c, s) => { s.ChuteLengths = new double[] { 0 }; s.ChuteConditions = new List<string> { "origin.name == 'x'", "" }; });
        Fails("would never take one", (c, s) =>
        {
            s.ChuteLength = 0;
            var pack = new ElementConfig("Pack", "MultiServer", "Pack");
            pack.Set("processBy.team", "Packers");
            pack.Set("processBy.acquireBeforeEntry", true);
            c.Elements.Add(pack);
            c.Connections[1].TargetId = "Pack";
        });
        Fails("several elements have", (c, s) =>
        {
            s.ChuteLength = 0;
            c.Elements.Add(new ElementConfig("Other", "Sink", "Out"));
        });
        Fails("leads on to the other", (c, s) =>
        {
            s.ChuteLength = 0;
            s.ChutePositions = new[] { 4.0, 4 };
            c.Elements.Add(new ElementConfig("Before", "Queue", "Before"));
            c.Connections.Add(new ConnectionConfig("Before", "Out"));
            c.Connections.Add(new ConnectionConfig("id-7", "Before", "PortOutput") { Port = "2" });
        });
        Fails("must be ≥ 0", (c, s) => s.ChuteLengths = new[] { -1.0 });
        Fails("curveRadius", (c, s) => s.CurveRadius = 0);
        Fails("less than 2 carriers", (c, s) => s.CarrierPitch = 40);
        Fails("off a straight of 10 m", (c, s) => s.ChutesPerStraight = 5);
        Fails("chute 2 at 31", (c, s) => s.ChutePositions = new[] { 5.0, 31 });
        Fails("chute 1 is at the induction", (c, s) => s.ChutePositions = new[] { 1.0 });
        Fails("chuteRoutes has 7 entries", (c, s) => s.ChuteRoutes = new List<string>(new string[7]));
        Fails("the speed 0", (c, s) => s.Speed = 0);
        Fails("it has no location", (c, s) => s.Location = "n1");
        Fails("names no port", (c, s) => c.Connections[1].ConnectionType = "General");
        Fails("names the port '7'", (c, s) => c.Connections[1].Port = "7");
        Fails("stop together only at given times", (c, s) => c.Downtimes.Add(new DowntimeConfig("d", "MtbfMttr", "id-7")));
        Fails("stop together only at given times", (c, s) =>
        {
            var d = new DowntimeConfig("d", "Timetable", "id-7");
            d.Set("rows", new List<DowntimeIntervalSettings> { DowntimeIntervalSettings.Of(null, 2, 10) });
            d.Set("repairBy.requirements[0].team", "Mechanics");
            c.Downtimes.Add(d);
        });
        Fails("which is the port of", (c, s) => s.ChuteNames = new List<string> { "6" });
        Fails("which is the port of", (c, s) => s.ChuteNames = new List<string> { "reject" });
        Fails("is at the induction", (c, s) => { s.FirstChute = 2.45; s.ChuteSpacing = 1.2; s.InductionPosition = 3.65; });

        // the last chute at the very end of the straight, by a sum that rounds up
        var edge = SorterElement();
        var size = edge.Elements[1].SettingsAs<CrossBeltSorterSettings>();
        size.StraightLength = 3.3; size.FirstChute = 1.1; size.ChuteSpacing = 1.1;
        size.RejectPosition = 0.5;
        Check(CompositeExpansion.Expand(edge).Elements.Exists(e => e.Name == "S_Chute06"), "chutes up to the end of the straight are accepted");

        // the label check: by the sorter's name, and on a sorter that cannot be built
        var unset = SorterElement();
        unset.Elements[1].SettingsAs<CrossBeltSorterSettings>().ChuteConditions = new List<string> { "item.ready == 1" };
        Check(SimuLean.Logic.ModelLogic.UnsetLabelReads(unset, null, "S").Exists(w => w.Contains("'ready'")), "a sorter's unset label is found by the sorter's name");
        Check(SimuLean.Logic.ModelLogic.UnsetLabelReads(unset, null, "Out").Count == 0, "and not under another element");
        Check(string.Join("|", SimuLean.Logic.ModelLogic.UnsetLabelReadsOf(unset, null, new[] { "Out", "S" })) == string.Join("|", SimuLean.Logic.ModelLogic.UnsetLabelReads(unset, null, "S")), "several owners asked at once: what each one alone gives");
        unset.Elements[1].SettingsAs<CrossBeltSorterSettings>().CurveRadius = 0;
        SimuLean.Logic.ModelLogic.UnsetLabelReads(unset);
        Check(true, "a sorter that cannot be built does not break the label check");
        Fails("has the name of another element", (c, s) => c.Elements[2].Name = "S_Ring03");
    }

    // Network dock(0) — n1(10) — n2(20) — face(30), forklift 1 m/s, load / unload 1, home dock; the queue at face (1)
    // feeds a station of 100 per item and pulls sku == A.
    //   A@0 into L1 (n1), pulled at once: dock→n1 10, load 11, n1→face 31, unload 32 (station 32–132).
    //   A@40 into L1 (free again), pulled: face→n1 60, load 61, →face 81, unload 82 (waits in the queue).
    //   A@50, B@60: L1 is being emptied → L2 (n2), B in front (LIFO).
    //   132: the station takes A, the queue pulls A@50: B re-homed face→n2 142, load 143, n2→n1 153, unload 154;
    //   A: n1→n2 164, load 165, n2→face 175, unload 176. Station: 132–232, 232–332.
    static void TestStockListPull()
    {
        var (f, clock, t) = Build(ReferenceModels.StorageStockListPull(), "q", "sink");
        var wh = (StorageSystem)f.GetElement("wh");
        int retrieved = 0;
        wh.Retrieved += (s, it) => retrieved++;
        clock.AdvanceClock(400);
        Times(t["q"], new[] { 32.0, 82, 176 }, "A delivered to the queue");
        Times(t["sink"], new[] { 132.0, 232, 332 }, "station output");
        Check(wh.TotalRelocations == 1, $"one blocker re-homed (got {wh.TotalRelocations})");
        Check(wh.TotalRetrievals == 3 && retrieved == 3, $"three retrievals (got {wh.TotalRetrievals} / event {retrieved})");
        Check(wh.GetLane("L1").Count == 1 && wh.GetLane("L1").Contents[0].Item.Name == "B", "B now in L1");
        Check(wh.WaitingPullCount == 0, "no pull waiting");
        var stock = f.Lists["stock"];
        Check(stock.Pushed == 4 && stock.Pulled == 3 && stock.Count == 1, $"list pushed 4 / pulled 3 / content 1 (got {stock.Pushed}/{stock.Pulled}/{stock.Count})");
        var r = RunResults.Capture(f);
        var whRes = r.Find(ResultScope.Element, "wh");
        Near(whRes[ResultMetrics.Input], 4, "storage input (link-driven)");
        Near(whRes[ResultMetrics.Output], 3, "storage output (link-driven)");
        Near(r.Find(ResultScope.List, "stock")[ResultMetrics.Pulled], 3, "list metric pulled");
    }

    // The same model with one lane L1 (n1, capacity 3) and arrivals A@0, A@40, A@90, B@95: the first two as above (32,
    // 82); A@90 and B@95 into L1, B in front. 132: the queue pulls A@90 — B has nowhere to go: the pull waits.
    // 200: B retrieved by program: face→n1 220, load 221, n1→dock 231, unload 232; the waiting pull starts:
    // dock→n1 242, load 243, n1→face 263, unload 264.
    // The storage keys and a lane's room survive the config.
    static void TestStorageKeysRoundTrip()
    {
        var c = ReferenceModels.StorageStockListPull();
        var wh = c.Elements.Find(e => e.Id == "wh");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings>
            { StorageLaneSettings.Of("L1", 10, 0, 0, 3, AccessDiscipline.Lifo, SkuConstraint.Mixed, "n1", 0.9, 1.38, 1.2) };
        wh.Set("physicalDimensions", true);
        wh.Set("heightLabel", "h");
        wh.Set("putAwayByTransport", true);
        wh.Set("inboundCapacity", 3.0);
        wh.Set("releaseAfterDwell", true);
        wh.Set("minimumDwellTime", 7.5);
        var (f, clock, t) = Build(c, "q");
        var storage = (StorageSystem)f.GetElement("wh");
        var lane = storage.Lanes[0];
        Check(storage.PhysicalDimensions && storage.HeightLabel == "h" && storage.LengthLabel == "length" && storage.PutAwayByTransport
              && storage.InboundCapacity == 3 && storage.ReleaseAfterDwell && storage.MinimumDwellTime == 7.5, "keys built");
        Check(Math.Abs(lane.SlotWidth - 0.9) < 1e-12 && Math.Abs(lane.SlotHeight - 1.38) < 1e-12 && Math.Abs(lane.SlotLength - 1.2) < 1e-12, "the lane's room");
        clock.AdvanceClock(400);
        Check(storage.TotalRetrievals > 0, "the model runs with put-away by the team (a published stock: the dwell release does not apply)");
        bool refused = false;
        try { wh.Set("lanes[0].access", "Sideways"); } catch (FormatException) { refused = true; }
        Check(refused && wh.Get<int>("lanes[0].capacity", 0) == 3, "typed lane records (lanes[i].capacity); an unknown access fails");
    }

    static void TestWaitingPull()
    {
        var c = ReferenceModels.StorageStockListPull();
        var wh = c.Elements.Find(e => e.Id == "wh");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings>
            { StorageLaneSettings.Of("L1", 10, 0, 0, 3, AccessDiscipline.Lifo, SkuConstraint.Mixed, "n1") };
        var src = c.Elements.Find(e => e.Id == "in");
        var table = src.Get<Dictionary<string, List<string>>>("arrivalsTable");
        table["Time"] = new List<string> { "0", "40", "90", "95" };
        var (f, clock, t) = Build(c, "q");
        var storage = (StorageSystem)f.GetElement("wh");
        clock.AdvanceClock(200);
        Check(storage.WaitingPullCount == 1, $"the pull of A@90 waits (got {storage.WaitingPullCount})");
        Times(t["q"], new[] { 32.0, 82 }, "first two deliveries");
        Item got = null;
        Check(storage.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "B"), it => got = it), "programmatic retrieval of B");
        clock.AdvanceClock(400);
        Check(got != null && got.Name == "B", "B handed to its callback");
        Check(storage.WaitingPullCount == 0, "the waiting pull started");
        Times(t["q"], new[] { 32.0, 82, 264 }, "A delivered once B is out");
        Check(storage.TotalRelocations == 0, "nothing re-homed");
    }

    // Same model with the storage's transport load 3 / unload 2 (the member's 1 / 1): dock→n1 10, load 13, n1→face 33,
    // unload 35.
    static void TestStorageMoveTimes()
    {
        var c = ReferenceModels.StorageStockListPull();
        var wh = c.Elements.Find(e => e.Id == "wh");
        wh.Set("transportBy.loadTime", "Constant~3");
        wh.Set("transportBy.unloadTime", "Constant~2");
        var (f, clock, t) = Build(c, "q");
        clock.AdvanceClock(100);
        Check(t["q"].Count > 0, "A delivered");
        if (t["q"].Count > 0) Near(t["q"][0], 35, "first delivery with the storage's own move times");
    }

    // An instant storage (no transport) publishing to a list with no puller: a programmatic retrieval takes the item out
    // of the list and hands it to the callback only (the list is not a destination).
    static void TestSorterElementReactions()
    {
        string Refusal(Action<ReactionConfig> set)
        {
            var c = SorterElement();
            var r = new ReactionConfig("Watch");
            r.Set("signal", "ItemEntered");
            set(r);
            c.Reactions.Add(r);
            try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); return ""; }
            catch (FormatException e) { return e.Message; }
        }
        string listens = Refusal(r => { r.Sources.Add("id-7"); r.AddAction("SetItemLabel", name: "seen", value: 1); });
        Check(listens.Contains("'Watch'") && listens.Contains("'S'") && listens.Contains("before it or after it") && !listens.Contains("id-7"), "listening: " + listens);
        string acts = Refusal(r => { r.Sources.Add("Out"); r.AddAction("Stop", target: "id-7"); });
        Check(acts.Contains("'Watch'") && acts.Contains("'S'") && acts.Contains("Timetable") && !acts.Contains("id-7"), "acting: " + acts);
        Check(Refusal(r => { r.Sources.Add("Out"); r.AddAction("SetItemLabel", name: "seen", value: 1); }) == "", "the element after it can be listened to");
    }

    static void TestSorterElementNoDestination()
    {
        foreach (double chute in new[] { 2.0, 0 })
        {
            var c = SorterElement();
            c.Elements[1].SettingsAs<CrossBeltSorterSettings>().ChuteLength = chute;
            var table = ((SourceSettings)c.Elements[0].Settings).ArrivalsTable;
            table["nodest"] = new List<string>();
            for (int i = 0; i < 12; i++) { table["route"][i] = "1"; table["nodest"].Add(i % 3 == 0 ? "1" : "0"); }
            var clock = new SimClock(1);
            var f = new HeadlessModelFactory(clock);
            f.BuildModel(c);
            var wrong = new List<string>();
            int rejected = 0;
            f.GetElement("Out").ItemEntered += (e, it) => { if (it.GetLabelOrDefault("nodest") == 1) wrong.Add("out"); };
            f.GetElement("Rejected").ItemEntered += (e, it) => { if (it.GetLabelOrDefault("nodest") == 1) rejected++; };
            f.StartModel();
            clock.AdvanceClock(300);
            Check(rejected == 4 && wrong.Count == 0, $"chute length {chute}: the 4 of route 1 without a destination are rejected ({rejected}; {wrong.Count} went out)");
        }
    }

    static void TestSorterElementMetricHint()
    {
        string Error(string path)
        {
            try { return string.Join(" ", new Study(SorterElement()) { Threads = 1 }.WithRunTime(50).Metric("m", path).Check().Errors); }
            catch (ArgumentException e) { return e.Message; }
        }
        string hint = Error("S.input");
        Check(hint.Contains("'S_Ring00.input'") && hint.Contains("S_Chute01") && hint.Contains("S_Reject"), "its parts are named: " + hint);
        Check(Error("S_Ring00.input") == "", "and the path it gives is read");
        Check(Error("S_Chute02.last_entry") == "", "the last entry of a chute nothing entered is no misspelling");
    }

    static void TestStorageThatKeepsAll()
    {
        List<string> Warnings(Action<ElementConfig, SimulationConfig> set)
        {
            var c = new SimulationConfig { Seed = 1 };
            var src = new ElementConfig("Src", "Source", "Src");
            src.Set("mode", "InterArrival");
            var store = new ElementConfig("Rack", "StorageSystem", "Rack");
            store.SettingsAs<StorageSystemSettings>().LaneGrids = new List<StorageLaneGridSettings>
                { new StorageLaneGridSettings { Pattern = "L{x}", CountX = 50, PitchX = 1, Capacity = 1, Access = AccessDiscipline.Direct } };
            c.Elements.Add(src); c.Elements.Add(store); c.Elements.Add(new ElementConfig("Out", "Sink", "Out"));
            c.Connections.Add(new ConnectionConfig("Src", "Rack")); c.Connections.Add(new ConnectionConfig("Rack", "Out"));
            set(store, c);
            var check = new Study(c) { Threads = 1 }.WithRunTime(10).Metric("in", "Rack.input").Check();
            Check(check.Ok, "it builds: " + string.Join(" ", check.Errors));
            return check.Warnings.FindAll(w => w.Contains("releaseAfterDwell"));
        }
        var kept = Warnings((s, c) => { });
        Check(kept.Count == 1 && kept[0].Contains("'Rack'") && kept[0].Contains("minimumDwellTime"), "told: " + string.Join(" ", kept));
        Check(Warnings((s, c) => s.Set("releaseAfterDwell", true)).Count == 0, "released after its dwell: nothing to tell");
        Check(Warnings((s, c) => c.Connections.RemoveAt(1)).Count == 0, "a store with no next element is a store");
        Check(Warnings((s, c) => { c.Lists.Add(new ListConfig { Id = "stock", Name = "stock" }); s.Set("publishTo", "stock"); }).Count == 0, "its stock is pulled from a list");
    }

    static void TestProgrammaticRetrieval()
    {
        var clock = new SimClock(1);
        var wh = new StorageSystem("wh", clock);
        wh.AddLane(new StorageLane("L", new Coordinate(0, 0, 0), 5, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var link = new ListLink(new SimList("stock", clock));
        link.AddOrigin(wh);
        var events = new List<string>();
        wh.Retrieved += (s, it) => events.Add(it.Name);
        wh.Start(); link.Start();
        foreach (string s in new[] { "A", "B", "A" })
        {
            var it = new Item(0); it.SetId(s, 0, 0); it.SetLabelText("sku", s);
            Check(wh.Receive(it), "stored " + s);
        }
        Check(wh.PublishedList == link, "the list output is its published list");
        Check(link.List.Count == 3, "three entries published");
        Item got = null;
        Check(wh.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "B"), it => got = it), "programmatic retrieval");
        Check(got != null && got.Name == "B", "B retrieved (instant)");
        Check(link.List.Count == 2, "its entry withdrawn from the published list");
        Check(wh.RequestRetrieval(null, null), "oldest retrieved");
        Check(link.List.Count == 1 && wh.GetLane("L").Count == 1, "one left, still listed");
        Check(string.Join(",", events) == "B,A", $"Retrieved raised per retrieval (got {string.Join(",", events)})");
    }

    // Face P (1 load of 3 pieces, kanban of one), instant storage with 3 loads, station 2 per piece.
    //   load 1 at 0: pieces done 2, 4, 6; empty at 4 (third piece taken) → load 2 at 4: done 8, 10, 12; empty 10 →
    //   load 3: done 14, 16, 18; empty 16 → no stock (3 consumed at 0, 4, 10 → truck ordered at 10, lead 20 → 30).
    //   At 30: load 4 → pieces taken 30, 32, 34 (done 32, 34, 36); empty 34 → load 5 → done 38, 40, 42; empty 40 →
    //   load 6 → done 44, 46, 48; empty 46. Second truck ordered at 40 (arrives 60 > 50).
    static void TestPickFaceKanban()
    {
        var (f, clock, t) = Build(ReferenceModels.PickFaceKanban(), "sink", "empties");
        clock.AdvanceClock(50);
        Times(t["sink"], new[] { 2.0, 4, 6, 8, 10, 12, 14, 16, 18, 32, 34, 36, 38, 40, 42, 44, 46, 48 }, "pieces done");
        Times(t["empties"], new[] { 4.0, 10, 16, 34, 40, 46 }, "empty loads");
        var face = (PickFace)f.GetElement("face");
        Check(face.PiecesTaken == 18 && face.LoadsReceived == 6 && face.LoadsEmptied == 6, "face counters");
        Check(face.StockOuts == 2, $"two stock-outs (16–30 and open at the end) (got {face.StockOuts})");
        Near(face.GetStateRatio(ElementState.STARVED), (14.0 + 4.0) / 50.0, "STARVED share (16–30, 46–50)");
        var r = RunResults.Capture(f);
        var fr = r.Find(ResultScope.Element, "face");
        Near(fr[ResultMetrics.Input], 6 + 18, "face input = loads + pieces");
        Near(fr[ResultMetrics.Output], 18 + 6, "face output = pieces + empties");
        Near(fr[ResultMetrics.Content], 0, "face content at the end");
        Near(fr[ResultMetrics.StockOuts], 2, "stockouts metric");
        Check(r.Find(ResultScope.Element, "face/empties") != null, "empties port reported");
        var repl = r.Find(ResultScope.Element, "repl");
        Near(repl[ResultMetrics.TrucksOrdered], 2, "trucks ordered");
        Near(repl[ResultMetrics.TrucksReceived], 1, "trucks received");
        Near(repl[ResultMetrics.LoadsReleased], 3, "loads released (initial stock not counted)");
        Check(((Sink)f.GetElement("sink")).GetNumberItems() == 18, "sink count");
    }

    // Minutes; calendar starts Monday 00:00, window Mon–Fri 06:00–14:00 (360–840). Line 60 per load, pulls everything.
    //   A1 0→60, A2 60→120, B1 120→180; consumed A, A → truck 1 at 60 (lead 120) arrives 180, waits for 360;
    //   forklift (load 2.5 + unload 2.5): stored 365 and 370 → line A3 365→425, A4 425→485.
    //   Consumed B (120), A3 (365) → truck 2 at 365, arrives 485 (in the window): B stored 490, A 495; line B 490→550,
    //   A 550→610 (> 600). Consumed A4 (425), B (490) → truck 3 at 490, arrives 610 (> 600).
    static void TestBaseStockTruck()
    {
        var (f, clock, t) = Build(ReferenceModels.BaseStockTruck(), "sink", "wh");
        clock.AdvanceClock(600);
        Times(t["sink"], new[] { 60.0, 120, 180, 425, 485, 550 }, "line output");
        Times(t["wh"], new[] { 0.0, 0, 0, 365, 370, 490, 495 }, "stored");
        var repl = (BaseStockReplenisher)f.GetElement("repl");
        Check(repl.TrucksOrdered == 3 && repl.TrucksReceived == 2 && repl.TrucksUnloaded == 2, $"trucks 3/2/2 (got {repl.TrucksOrdered}/{repl.TrucksReceived}/{repl.TrucksUnloaded})");
        Near(repl.LeadTimes.Average, 120, "lead time");
        Near(repl.Trucks[0].ArrivalTime, 180, "truck 1 arrival");
        Near(repl.Trucks[0].UnloadedTime, 367.5, "truck 1 handed over (end of the second load)");
        Near(repl.Trucks[1].UnloadedTime, 492.5, "truck 2 handed over");
        Check(string.Join(",", repl.Trucks[1].Skus) == "B,A", "truck 2 = the consumed mix, in order (B, A)");
        Near(repl.UnloadTimes.Average, (187.5 + 7.5) / 2, "unloading time");
        Check(repl.GetTimeInState(ElementState.OFF_SHIFT) > 0, "off shift outside the window");
        var r = RunResults.Capture(f);
        var rr = r.Find(ResultScope.Element, "repl");
        Near(rr[ResultMetrics.Backlog], 1, "backlog (A retrieved at 550, not yet ordered)");
        Near(rr[ResultMetrics.Consumed], 7, "consumed (0, 60, 120, 365, 425, 490, 550)");
        Near(rr[ResultMetrics.Output], 4, "loads released through the link");
        Near(rr[ResultMetrics.LeadTimeAvg], 120, "lead_time_avg metric");
        Check(r.Find(ResultScope.List, "stock")[ResultMetrics.PendingPullsAvg] > 0, "the line waited for stock (pending pulls)");
    }

    // Face P: 2 positions (open + reserve), reorder point 1, starts full with 2 loads of 2 pieces, pushes its pieces to
    // the list "pieces"; face Q: 1 load of 2 pieces, no input. Station sp pulls sku == P (1 per piece), sq sku == Q.
    //   P: pieces done 1, 2 (load 1 empty at 1: reserve opens, order 1 → stock load arrives at 1), 3, 4 (load 2 empty at
    //   3 → load 3 opens; order → no stock), 5, 6 (empty at 5).  Q: done 1, 2.
    static void TestPiecesList()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 20 };
        var repl = new ElementConfig("repl", "BaseStockReplenisher", "repl");
        var rs = new ReplenisherSettings();
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "P", PiecesPerLoad = 2, InitialLoads = 1 });
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "Q", PiecesPerLoad = 2, InitialLoads = 0 });
        rs.TruckloadSize = 99;
        repl.Settings = rs;
        c.Elements.Add(repl);
        var wh = new ElementConfig("wh", "StorageSystem", "wh");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings> { StorageLaneSettings.Of("L", 0, 0, 0, 10) };
        c.Elements.Add(wh);
        var fp = new ElementConfig("fp", "PickFace", "fp");
        fp.Settings = new PickFaceSettings { Sku = "P", Positions = 2, ReorderPoint = 1, StartFull = true, PiecesPerLoad = 2 };
        var fq = new ElementConfig("fq", "PickFace", "fq");
        fq.Settings = new PickFaceSettings { Sku = "Q", StartFull = true, PiecesPerLoad = 2 };
        c.Elements.Add(fp); c.Elements.Add(fq);
        foreach (string s in new[] { "sp", "sq" })
        {
            var e = new ElementConfig(s, "MultiServer", s);
            e.Set("capacity", 1); e.Set("delayStrategy.strategyType", "Constant"); e.Set("delayStrategy.constantValue", 1.0);
            c.Elements.Add(e);
            c.Elements.Add(new ElementConfig(s + "Sink", "Sink", s + "Sink"));
            c.Connections.Add(new ConnectionConfig(s, s + "Sink", "General"));
        }
        c.Connections.Add(new ConnectionConfig("repl", "wh", "General"));
        c.Lists.Add(new ListConfig { Id = "stock", Name = "stock" });
        c.Lists.Add(new ListConfig { Id = "pieces", Name = "pieces" });
        c.Connections.Add(new ConnectionConfig("wh", "stock", "PushToList"));
        var pull = new ConnectionConfig("stock", "fp", "PullFromList"); pull.Query = "sku == P"; c.Connections.Add(pull);
        c.Connections.Add(new ConnectionConfig("fp", "pieces", "PushToList"));
        c.Connections.Add(new ConnectionConfig("fq", "pieces", "PushToList"));
        var pp = new ConnectionConfig("pieces", "sp", "PullFromList"); pp.Query = "sku == P"; c.Connections.Add(pp);
        var pq = new ConnectionConfig("pieces", "sq", "PullFromList"); pq.Query = "sku == Q"; c.Connections.Add(pq);

        var (f, clock, t) = Build(c, "spSink", "sqSink", "sp");
        var got = new List<string>();
        f.GetElement("sp").ItemEntered += (e, it) => got.Add(it.Name + ":" + it.GetLabelText(PickFace.SkuLabel));
        clock.AdvanceClock(20);
        Times(t["spSink"], new[] { 1.0, 2, 3, 4, 5, 6 }, "P pieces done");
        Times(t["sqSink"], new[] { 1.0, 2 }, "Q pieces done");
        Check(got.TrueForAll(s => s == "P:P"), "pieces of type P with label sku = P");
        var face = (PickFace)f.GetElement("fp");
        Check(face.LoadsOrdered == 3 && face.LoadsReceived == 3, $"P ordered 3 (at 1, 3, 5: position <= 1), received 3 (2 initial + 1) (got {face.LoadsOrdered}/{face.LoadsReceived})");
        Check(face.OnOrder == 2, "two loads still on order (no stock)");
        Near(f.Lists["pieces"].Pulled, 8, "pieces pulled from the list");
        Near(f.Lists["stock"].PendingPullCount, 1, "the face's pull waits (back-order)");
    }

    static void TestReplenisherObserves()
    {
        var clock = new SimClock(1);
        var wh = new StorageSystem("wh", clock);
        wh.AddLane(new StorageLane("L", new Coordinate(0, 0, 0), 5, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var link = new ListLink(new SimList("stock", clock));
        link.AddOrigin(wh);
        var repl = new BaseStockReplenisher("repl", clock) { TruckloadSize = 2 };
        repl.AddSku("A", 1); repl.AddSku("B", 1);
        repl.Observe(wh);
        wh.Start(); repl.Start(); link.Start();
        foreach (string s in new[] { "A", "B", "A" })
        {
            var it = new Item(0); it.SetId(s, 0, 0); it.SetLabelText(PickFace.SkuLabel, s);
            Check(wh.Receive(it), "stored " + s);
        }
        Check(wh.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "B"), null), "programmatic retrieval");
        Check(repl.ConsumedCount == 1 && repl.TrucksOrdered == 0, "consumption observed, no truck yet");
        Check(wh.RequestRetrieval(null, null), "oldest retrieved");
        Check(repl.TrucksOrdered == 1 && repl.Trucks[0].Skus.Count == 2, "truck of 2 ordered");
        repl.NotifyConsumed("Z");   // not in the table: ignored with a warning
        Check(repl.ConsumedCount == 2, "unknown SKU ignored");
    }

    // Trucks of 3, lead time 50, no output (arrived loads wait at the dock, as do the initial ones: no target).
    //   A: 4 pieces × 6 units = 24 per load, 2 initial loads (position 48), reorder point 30.
    //   B: 10 pieces (no units label: 10 per load), 3 loads on order, base stock (position 30).
    //   C: 1 piece, nothing in stock, reorder point 0 (position 0).
    //   Time 0: the pipeline's truck [B, B, B]; C at its reorder point → C requested (position 1).
    //   1: 20 units of A → 28 ≤ 30 → A requested (52); 25 units of B → two loads' worth → B, B requested (25, 5 units
    //   carried over) → truck [C, A, B] at 1, B waits. Trucks arrive at 50 and 51.
    //   60: one load of A retrieved (24 units) → 28 → A requested → backlog [B, A].
    static void TestReorderPointAndPipeline()
    {
        var cfg = new ElementConfig("repl", "BaseStockReplenisher", "repl");
        var rs = new ReplenisherSettings { TruckloadSize = 3, LeadTime = SamplerSettings.Constant(50) };
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "A", PiecesPerLoad = 4, UnitsPerPiece = 6, InitialLoads = 2, ReorderPoint = 30 });
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "B", PiecesPerLoad = 10, InitialOnOrder = 3 });
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "C", PiecesPerLoad = 1, ReorderPoint = 0 });
        cfg.Settings = rs;
        var clock = new SimClock(1);
        var repl = ReplenishmentBuilders.BuildReplenisher(cfg, clock, null);
        repl.Start();
        clock.AdvanceClock(1);
        Check(repl.TrucksOrdered == 1 && string.Join(",", repl.Trucks[0].Skus) == "B,B,B" && repl.Trucks[0].OrderTime == 0,
              "the pipeline's truck ordered at time 0");
        Check(repl.Backlog == 1 && repl.PositionOf("C") == 1, "C at its reorder point at time 0: one load requested");
        repl.NotifyConsumedUnits("A", 20);
        repl.NotifyConsumedUnits("B", 25);
        Check(repl.TrucksOrdered == 2 && string.Join(",", repl.Trucks[1].Skus) == "C,A,B", "truck [C, A, B] in request order");
        Check(repl.Backlog == 1, "one B waiting for the next truck");
        Check(repl.PositionOf("A") == 52 && repl.PositionOf("B") == 25, $"positions A 52, B 25 (got {repl.PositionOf("A")}, {repl.PositionOf("B")})");
        Near(repl.ConsumedCount, 20 / 24.0 + 2.5, "loads' worth consumed");
        clock.AdvanceClock(60);
        Check(repl.TrucksReceived == 2 && repl.AtDock == 8, $"both trucks at the dock, with the 2 initial loads that had nowhere to go (got {repl.TrucksReceived}, {repl.AtDock})");
        Item loadA = null;
        foreach (var l in repl.DockLoads) if (PickFace.SkuOf(l) == "A") loadA = l;
        Check(loadA != null && loadA.subItems.Count == 4 && loadA.subItems.TrueForAll(p => p.GetLabelOrDefault(BaseStockReplenisher.UnitsLabel) == 6),
              "a load of A carries its 4 pieces, each labelled units = 6");
        Item loadB = null;
        foreach (var l in repl.DockLoads) if (PickFace.SkuOf(l) == "B") loadB = l;
        Check(loadB != null && !loadB.subItems[0].HasLabel(BaseStockReplenisher.UnitsLabel), "no units label without units per piece");
        repl.NotifyConsumed("A");
        Check(repl.Backlog == 2 && repl.PositionOf("A") == 52, "a retrieved load of A is a load's worth of units: A requested again");
    }

    static void TestCodec()
    {
        var c = new ElementConfig("f", "PickFace", "f");
        c.Settings = new PickFaceSettings { Sku = "1001", Positions = 3, ReorderPoint = 2, ReorderQuantity = 2, PiecesPerLoad = 40, StartFull = true };
        var face = ReplenishmentBuilders.BuildPickFace(c, new SimClock(1), null);
        Check(face.Sku == "1001" && face.Positions == 3 && face.ReorderPoint == 2 && face.ReorderQuantity == 2 && face.PiecesPerLoad == 40 && face.StartFull, "pick face round trip");

        var r = new ElementConfig("r", "BaseStockReplenisher", "r");
        var rs = new ReplenisherSettings { TruckloadSize = 26, LeadTime = SamplerSettings.Constant(48), UnloadingWindows = "Mon-Fri 06:00-22:00" };
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "X", PiecesPerLoad = 12, InitialLoads = 4 });
        r.Settings = rs;
        var rep = ReplenishmentBuilders.BuildReplenisher(r, new SimClock(1), null);
        Check(rep.TruckloadSize == 26 && rep.LeadTime != null && rep.UnloadingWindows != null && rep.Skus.Count == 1
              && rep.Skus[0].PiecesPerLoad == 12 && rep.Skus[0].InitialLoads == 4, "replenisher round trip");

        var table = new Dictionary<string, List<string>>
        {
            ["SKU"] = new List<string> { "A", "B", "" }, ["PiecesPerLoad"] = new List<string> { "10", "", "" }, ["initialLoads"] = new List<string> { "2", "1", "" },
        };
        var rows = ReplenishmentBuilders.SkusFromTable(table, "r");
        Check(rows.Count == 2 && rows[0].PiecesPerLoad == 10 && rows[0].InitialLoads == 2 && rows[1].PiecesPerLoad == 1, "SKU table (case-insensitive, defaults, blank rows skipped)");
        Check(rows[0].ReorderPoint == -1 && rows[0].UnitsPerPiece == 0 && rows[0].InitialOnOrder == 0, "no policy columns: base stock, no units, no pipeline");
        table["reorderPoint"] = new List<string> { "40", "" };
        table["UnitsPerPiece"] = new List<string> { "12", "" };
        table["initialOnOrder"] = new List<string> { "3", "" };
        rows = ReplenishmentBuilders.SkusFromTable(table, "r");
        Check(rows[0].ReorderPoint == 40 && rows[0].UnitsPerPiece == 12 && rows[0].InitialOnOrder == 3 && rows[1].ReorderPoint == -1,
              "policy columns (reorderPoint, unitsPerPiece, initialOnOrder; blank = default)");
        r.Set("skus[0].reorderPoint", 30);
        r.Set("skus[0].unitsPerPiece", 6);
        r.Set("skus[0].initialOnOrder", 2);
        ReplenishmentBuilders.EncodeModelSize(r, ReplenishmentBuilders.PieceSizePrefix, new[] { 0.3, 0.25, 0.4 });
        var rep2 = ReplenishmentBuilders.BuildReplenisher(r, new SimClock(1), null);
        Check(rep2.Skus[0].ReorderPoint == 30 && rep2.Skus[0].UnitsPerPiece == 6 && rep2.Skus[0].InitialOnOrder == 2 && rep2.Skus[0].UnitsPerLoad == 72,
              "typed SKU policy keys (skus[i].reorderPoint, unitsPerPiece, initialOnOrder) reach the element");
        Check(rep.Skus[0].ReorderPoint == -1, "a SKU without a reorder point is base stock");
        var piece = rep2.CreateLoad(rep2.Skus[0]).subItems[0];
        Near(piece.GetLabelOrDefault("height"), 0.25, "the pieces get the piece model's size");

        bool threw = false;
        try { ReplenishmentBuilders.SkusFromTable(new Dictionary<string, List<string>> { ["sku"] = new List<string> { "A" }, ["piecesPerLoad"] = new List<string> { "x" } }, "r"); }
        catch (FormatException ex) { threw = ex.Message.Contains("'x'"); }
        Check(threw, "a SKU count that is not an integer fails loudly");
        r.Set("skus[0].initialLoads", 6);
        Check(r.Get<int>("skus[0].initialLoads", 0) == 6 && r.Get<string>("skus[0].sku") == "X", "typed SKU records (skus[i].initialLoads)");
        threw = false;
        try { ReplenishmentBuilders.BuildPickFace(new ElementConfig("g", "PickFace", "g"), new SimClock(1), null); } catch (FormatException) { threw = true; }
        Check(threw, "pick face without sku fails loudly");
    }

    // The size of the load / piece prefab (written by the scene's extractor) reaches the items where their labels set none
    // the replenisher's loads, the face's own loads and the pieces of every load the face opens, received ones
    // included. The kanban model: the replenisher's 3 loads of 3 pieces go through the storage to the face.
    static void TestModelSizes()
    {
        // codec: keys only when a size is known
        var c = new ElementConfig("f", "PickFace", "f");
        c.Settings = new PickFaceSettings { Sku = "P" };
        ReplenishmentBuilders.EncodeModelSize(c, "", new[] { 1.2, 0.144, 0.8 });
        ReplenishmentBuilders.EncodeModelSize(c, ReplenishmentBuilders.PieceSizePrefix, new[] { 0.3, 0.2, 0.2 });
        Near(c.Get<double>("modelHeight", 0), 0.144, "load height key");
        Near(c.Get<double>("pieceModelWidth", 0), 0.3, "piece width key");
        var bare = new ElementConfig("g", "PickFace", "g");
        bare.Settings = new PickFaceSettings { Sku = "P" };
        ReplenishmentBuilders.EncodeModelSize(bare, ReplenishmentBuilders.PieceSizePrefix, new double[3]);
        Check(!bare.Has("modelWidth") && !bare.Has("pieceModelWidth"), "no size, no keys");
        Check(ReplenishmentBuilders.DecodeModelSize(bare, ReplenishmentBuilders.PieceSizePrefix) == null, "no size decodes to null");
        var own = ReplenishmentBuilders.BuildPickFace(c, new SimClock(1), null).CreateLoad();
        Near(own.GetLabelOrDefault("height"), 0.144, "the face's own load gets the load model's height");
        Check(!own.subItems[0].HasLabel("width"), "its pieces get their size when the load is opened");

        // a run: the replenisher's loads and the pieces the face hands out
        var cfg = ReferenceModels.PickFaceKanban();
        ElementConfig El(string id) => cfg.Elements.Find(e => e.Id == id);
        ReplenishmentBuilders.EncodeModelSize(El("repl"), "", new[] { 1.2, 0.9, 0.8 });
        ReplenishmentBuilders.EncodeModelSize(El("face"), "", new[] { 1.0, 0.1, 1.0 });   // only its own loads
        ReplenishmentBuilders.EncodeModelSize(El("face"), ReplenishmentBuilders.PieceSizePrefix, new[] { 0.4, 0.25, 0.3 });
        var (f, clock, t) = Build(cfg);
        var pieces = new List<Item>(); var empties = new List<Item>();
        f.GetElement("sink").ItemEntered += (e, it) => pieces.Add(it);
        f.GetElement("empties").ItemEntered += (e, it) => empties.Add(it);
        clock.AdvanceClock(50);
        Check(pieces.Count == 18 && empties.Count == 6, $"18 pieces and 6 loads out (got {pieces.Count}, {empties.Count})");
        Check(empties.TrueForAll(l => Math.Abs(l.GetLabelOrDefault("height") - 0.9) < 1e-9 && Math.Abs(l.GetLabelOrDefault("width") - 1.2) < 1e-9),
              "the replenisher's loads have its load model's size (the face's own size not applied to received loads)");
        Check(pieces.TrueForAll(p => Math.Abs(p.GetLabelOrDefault("width") - 0.4) < 1e-9 && Math.Abs(p.GetLabelOrDefault("height") - 0.25) < 1e-9
                                     && Math.Abs(p.GetLabelOrDefault("length") - 0.3) < 1e-9),
              "every piece handed out has the piece model's size");

        // a label wins: a load that already has a height keeps it, its pieces keep theirs
        var labelled = new ElementConfig("h", "PickFace", "h");
        labelled.Settings = new PickFaceSettings { Sku = "P", PiecesPerLoad = 1 };
        ReplenishmentBuilders.EncodeModelSize(labelled, "", new[] { 1.2, 0.144, 0.8 });
        var face = ReplenishmentBuilders.BuildPickFace(labelled, new SimClock(1), null);
        var load = new Item(0); load.SetLabelValue("height", 1.5);
        load.SetSizeWhereMissing(face.LoadModelSize);
        Near(load.GetLabelOrDefault("height"), 1.5, "a labelled height is kept");
        Near(load.GetLabelOrDefault("width"), 1.2, "the missing sides from the model");
    }

    static double Val(ResultObject o, string metric) => o != null && o.TryGet(metric, out double v) ? v : double.NaN;

    // Bodies every 60 s from 60 to 28800: 480 arrive; the assembly takes 50 s, so if the supply never stops the line, every
    // body but the last (arrived at 28800, in assembly at the end) leaves: 479 cars. Each pick face has one stock-out: at the
    // start, before the forklift brings its first pallet. Pallets of 40 pieces: 496 pieces taken = 12 pallets emptied per
    // face (+ 2 open / in reserve); 24 empty pallets in all. A combiner per SKU packs 4 pieces into an empty tote (20 s; the
    // face hands out no piece while a tote is packed, so one piece fewer than the stacker it replaced). The train
    // brings 2 totes per part per tour; the unpackers empty them and the train takes the empty totes back.
    static void TestWarehouseToLine()
    {
        var c = ReferenceModels.WarehouseToLine();
        var (f, clock, t) = Build(c, "Cars");
        clock.AdvanceClock(c.MaxSimulationTime);
        var r = RunResults.Capture(f);
        Check(!r.Info.Deadlocked, "no deadlock");
        Near(Val(r.Find(ResultScope.Element, "Cars"), ResultMetrics.Input), 479, "every body assembled but the last (the line never starves)");
        Near(Val(r.Find(ResultScope.Element, "Assembly"), ResultMetrics.Content), 1, "the last body in assembly at the end");
        foreach (var sku in new[] { "A", "B" })
        {
            var face = r.Find(ResultScope.Element, "Face" + sku);
            Near(Val(face, ResultMetrics.StockOuts), 1, $"Face{sku}: one stock-out, at the start");
            Near(Val(face, ResultMetrics.Pieces), 496, $"Face{sku}: pieces taken (packed into totes)");
            Near(Val(r.Find(ResultScope.Element, "Face" + sku + "/empties"), ResultMetrics.Output), 12, $"Face{sku}: 12 pallets emptied");
            double toLine = Val(r.Find(ResultScope.Element, "Line" + sku), ResultMetrics.Input);
            Check(toLine > 0, $"Line{sku} received totes and pieces");
            var line = r.Find(ResultScope.Element, "Line" + sku);
            double emptied = Val(line, ResultMetrics.CarriersEmptied), released = Val(line, ResultMetrics.Released);
            Check(emptied > 100 && released >= 4 * emptied && released < 4 * (emptied + 1),
                  $"Line{sku}: each tote brings 4 pieces and is emptied (totes {emptied}, pieces {released})");
        }
        Near(Val(r.Find(ResultScope.Element, "EmptyPallets"), ResultMetrics.Input), 24, "24 empty pallets");
        var train = r.Find(ResultScope.Element, "TuggerTrain");
        double tours = Val(train, ResultMetrics.Tours), delivered = Val(train, ResultMetrics.Delivered), back = Val(train, ResultMetrics.EmptiesReturned);
        Check(tours > 100 && delivered == 2 * tours, $"two totes per tour (tours {tours}, delivered {delivered})");
        Check(back >= delivered - 4 && back <= delivered, $"the empty totes come back (delivered {delivered}, returned {back})");
        Near(Val(r.Find(ResultScope.Element, "TotesBack"), ResultMetrics.Input), back, "the returned totes reach TotesBack");
        var trucks = r.Find(ResultScope.Element, "Trucks");
        Check(Val(trucks, ResultMetrics.TrucksReceived) >= 5 && Val(trucks, ResultMetrics.Consumed) == 4 * Val(trucks, ResultMetrics.TrucksOrdered),
              "trucks of 4 pallets of the consumed mix");
        var stock = f.Lists["Stock"];
        Check(stock.Pushed > 0 && stock.Pulled == Val(trucks, ResultMetrics.Consumed), "every pallet consumed was pulled from the published stock");
    }
}
