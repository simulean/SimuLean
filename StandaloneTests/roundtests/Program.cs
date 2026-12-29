// Standalone tests of rounds: a member of a team with a capacity that carries several loads and visits several places in
// one trip (rounds = SamePickUp / AnyPickUp), against times worked out by hand; what goes together, waiting to fill up,
// deliveries that open later, rounds taken away before they load, and random shops where nothing is lost or overloaded.
// Run: dotnet run  (from StandaloneTests/roundtests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Transport;

static partial class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static string only;   // --only <text>: the tests whose name has it, while working on them

    static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--only") only = args[1];
        Run("The loads that wait at a place go together, in request order while they fit; the nearest drop first", TestTogether);
        Run("A load that got ready while the member was on its way goes too", TestReadyOnTheWay);
        Run("Sizes: what does not fit stays, and a smaller one behind it goes", TestSizes);
        Run("The diagnosis tells a load whose carrier is on its way", TestDiagnosedOnItsWay);
        Run("One drop: only loads for the same place", TestOneDrop);
        Run("Drop order: the nearest, as loaded, the last loaded first", TestDropOrder);
        Run("Waiting to fill up at each pick-up", TestWaitAtEachPickUp);
        Run("Collecting on the way: what lengthens the round by no more than it may", TestOnTheWay);
        Run("Collecting on the way: places that are full, not open yet or chosen on the way, and a stop at a stop", TestOnTheWayWaits);
        Run("Collecting on the way: the room, the order of the drops and the earliest times", TestOnTheWayKeeps);
        Run("A vehicle that fails by its hours of work: driving, loading and waiting for its load count, standing free does not", TestFailsByWork);
        Run("A formula reads of a member and of its team what the results say", TestFormulaOfMember);
        Run("Collecting on the way for a lane that gives each load its slot: the order of the drops holds", TestOnTheWayToSlots);
        Run("Collecting on the way: a load whose slot turns out where the round cannot take it asks for another member", TestSlotOutOfTheWay);
        Run("A lane whose free slots are all kept for loads on their way: what waits elsewhere comes when they have passed", TestSlotsKept);
        Run("Waiting to fill up: until it is full or the wait is over, and new work goes to the one that waits", TestFillWait);
        Run("Waiting to fill up: new work goes first to one that waits beside it", TestFillsBeside);
        Run("Stopped while it waits: it takes nothing until it runs and then looks again; one that is to stop sets off", TestStoppedFilling);
        Run("A member taken for an urgent load: its load goes to the one that waits, and the urgent one to a single member", TestUrgent);
        Run("Several members with one load: a round of one, also when one of them is replaced", TestPair);
        Run("A move that begins while its member is stopped stands until it runs", TestMoveBegunStopped);
        Run("Several pick-ups: it goes on to the others before it delivers", TestAnyPickUp);
        Run("Several pick-ups: where to go next is chosen at the first one, from there", TestNextChosenThere);
        Run("Taken from another place than where it is brought", TestPickupLocation);
        Run("Not before: a member that comes early waits, also when it is stopped meanwhile; one that comes late delivers late", TestNotBefore);
        Run("Taken away before it loads: every load of the round asks again", TestTakenAway);
        Run("A plan that takes time: a member is told to park near where its last work ends", TestParksWhereItsWorkEnds);
        Run("A capacity without rounds, and rounds of a capacity of one, give the trips of today", TestSameAsOneByOne);
        Run("What a team with rounds needs is said at the build, and a load too big when it is asked for", TestRefused);
        Run("Random shops with stops, full shops and vehicles that avoid each other: nothing lost, never overloaded, repeatable", TestRandomShops);
        PlannedTests();
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        if (only != null && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) return;
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception e) { failed++; Console.WriteLine("  EXCEPTION: " + e); }
    }

    // ── the line: a depot P at 0 m and three shops, A 10, B 20 and C 40; 1 m/s, 1 s to load, 2 s to unload ──

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);
    static ElementConfig Find(SimulationConfig c, string id) => c.Elements.Find(e => e.Id == id);
    static void Connect(SimulationConfig c, string a, string b) => c.Connections.Add(new ConnectionConfig(a, b, "General"));
    static readonly string[] Shops = { "A", "B", "C" };

    // orders: (time, shop, size) from the depot
    static SimulationConfig Depot(double capacity, RoundRule rounds, string home, params (double t, string shop, double size)[] orders)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 2000, Network = new NetworkConfig() };
        foreach (var (id, x) in new[] { ("P", 0), ("A", 10), ("B", 20), ("C", 40) }) c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
        foreach (var (a, b) in new[] { ("P", "A"), ("A", "B"), ("B", "C") }) c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, true, TrackType.TravelPath));
        AddRack(c, "rack", "P", orders);
        foreach (string s in Shops) { var e = El("shop" + s, "Queue"); e.Set("capacity", 1000); e.Set("location", s); c.Elements.Add(e); Connect(c, "rack", "shop" + s); }
        var team = new ResourceTeamConfig { Id = "vans", Name = "vans", Travel = TravelKind.Network, Speed = 1, Capacity = capacity, Rounds = rounds };
        team.Members.Add(new ResourceMemberConfig { Name = "V1", HomeNode = home, LoadTime = 1, UnloadTime = 2 });
        c.ResourceTeams.Add(team);
        return c;
    }

    static void AddRack(SimulationConfig c, string id, string node, (double t, string shop, double size)[] orders)
    {
        string T(double v) => v.ToString(CultureInfo.InvariantCulture);
        var s = El("in" + id, "Source");
        s.Set("mode", "Schedule");
        s.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = orders.Select(o => T(o.t)).ToList(), ["Name"] = orders.Select(o => "order").ToList(), ["Q"] = orders.Select(o => "1").ToList(),
            ["shop"] = orders.Select(o => T(Array.IndexOf(Shops, o.shop))).ToList(), ["size"] = orders.Select(o => T(o.size)).ToList(),
        });
        c.Elements.Add(s);
        var q = El(id, "Queue");
        q.Set("capacity", 1000);
        q.Set("location", node);
        q.Set("outputStrategy.strategyType", "Expression");
        q.Set("outputStrategy.routingExpression", "item.shop");
        q.Set("transportBy.team", "vans");
        q.Set("transportBy.loadSize", "size");
        c.Elements.Add(q);
        Connect(c, "in" + id, id);
    }

    static ResourceTeamConfig Vans(SimulationConfig c) => c.ResourceTeams[0];

    sealed class Trip
    {
        public HeadlessModelFactory Model; public SimClock Clock; public ResourceDispatcher Team; public string Delivered = "";
        public double MostCarried;
    }

    static Trip Make(SimulationConfig c, Action<Trip> before = null)
    {
        c = ConfigJson.Deserialize(ConfigJson.Serialize(c));   // the settings go through the file
        var t = new Trip { Clock = new SimClock(c.Seed) };
        t.Model = new HeadlessModelFactory(t.Clock, enableLogging: false);
        t.Model.BuildModel(c);
        t.Team = t.Model.Teams.Values.First();
        foreach (var kv in t.Model.GetAllElements().Where(k => k.Key.StartsWith("shop")))
            kv.Value.ItemEntered += (e, i) => t.Delivered += (t.Delivered == "" ? "" : " ") + kv.Key.Substring(4) + "@" + t.Clock.GetSimulationTime().ToString("0.###", CultureInfo.InvariantCulture);
        before?.Invoke(t);
        t.Model.StartModel();
        t.Clock.AdvanceClock(c.MaxSimulationTime);
        return t;
    }

    static void Says(SimulationConfig c, string expected, string what, Action<Trip> before = null)
    {
        string got = Make(c, before).Delivered;
        Check(got == expected, $"{what}: expected {expected}, got {got}");
    }

    static T Fails<T>(Action a, string what) where T : Exception
    {
        try { a(); }
        catch (T e) { passed++; return e; }
        catch (Exception e) { Check(false, what + ": " + e.GetType().Name + " " + e.Message); return null; }
        Check(false, what + ": nothing was thrown");
        return null;
    }

    // ── the tests ────────────────────────────────────────────────────────────

    static void TestTogether()
    {
        // five orders at 10: C, A and B go (13), the drops at 23, 35 and 57; back at 99 for A and B
        var c = Depot(3, RoundRule.SamePickUp, "P", (10, "C", 1), (10, "A", 1), (10, "B", 1), (10, "A", 1), (10, "B", 1));
        var t = Make(c);
        Check(t.Delivered == "A@25 B@37 C@59 A@113 B@125", t.Delivered);
        var r = t.Team.RoundsMade;
        Check(r.Done == 2 && r.LoadsAverage == 2.5, $"two rounds ({r.Done}, {r.LoadsAverage})");
        Near(r.FillAverage, (1 + 2 / 3.0) / 2, "how full");
        Near(r.TimeAverage, (49 + 66) / 2.0, "from the assignment to the last delivery");
        Near(((TaskExecutor)t.Team.Members[0]).DistanceTravelled, 40 + 40 + 20, "metres");
        Says(Depot(0, RoundRule.None, "P", (10, "C", 1), (10, "A", 1)), "C@53 A@106", "one by one");
    }

    static void TestReadyOnTheWay()
        => Says(Depot(5, RoundRule.SamePickUp, "C", (0, "A", 1), (20, "B", 1)), "A@54 B@66", "both at 40");

    static void TestSizes()
    {
        var c = Depot(10, RoundRule.SamePickUp, "C", (0, "A", 6), (0, "B", 5), (0, "C", 4));
        var t = Make(c);
        Check(t.Delivered == "A@54 C@86 B@149", t.Delivered);
        Near(t.Team.RoundsMade.FillAverage, (1 + 0.5) / 2, "a full one and a half");
        // a missing label takes 1
        Find(c, "rack").Set("transportBy.loadSize", "nothing");
        Check(Make(c).Team.RoundsMade.Done == 1, "all together");
    }

    static void TestDropOrder()
    {
        // loaded C, A, B at 10 to 13: C 40, A 10 and B 20 from P
        SimulationConfig Three() => Depot(3, RoundRule.SamePickUp, "P", (10, "C", 1), (10, "A", 1), (10, "B", 1));
        var c = Three();
        Says(c, "A@25 B@37 C@59", "the nearest first");
        Vans(c).DropOrder = DropOrder.AsLoaded;
        Says(c, "C@55 A@87 B@99", "as they were loaded");
        Vans(c).DropOrder = DropOrder.LastLoadedFirst;
        Says(c, "B@35 A@47 C@79", "the last one first");
        // two for A with one for C between them
        var two = Depot(3, RoundRule.SamePickUp, "P", (10, "A", 1), (10, "C", 1), (10, "A", 1));
        Vans(two).DropOrder = DropOrder.AsLoaded;
        Says(two, "A@25 A@27 C@59", "with a load, the others for that place");
        Vans(two).DropOrder = DropOrder.LastLoadedFirst;
        Says(two, "A@25 C@57 A@89", "what is behind waits for what is at the door");
    }

    static void TestWaitAtEachPickUp()
    {
        // P: C at 0 and A at 20; B: A at 0
        SimulationConfig TwoPlaces(double capacity)
        {
            var c = Depot(capacity, RoundRule.AnyPickUp, "P", (0, "C", 1), (20, "A", 1));
            AddRack(c, "rack2", "B", new[] { (0.0, "A", 1.0) });
            foreach (string s in Shops) Connect(c, "rack2", "shop" + s);
            Vans(c).FillWait = 30;
            Vans(c).WaitAtEachPickUp = true;
            return c;
        }
        // at P from 1 to 31, with the A of 20; at B at 51, loaded at 52 and there until 82
        Says(TwoPlaces(5), "A@94 A@96 C@128", "a wait at each place");
        Says(TwoPlaces(2), "A@33 C@65 A@128", "full at 21, it leaves at once");
        Says(TwoPlaces(3), "A@64 A@66 C@98", "full at the second place, at 52");
        // the load at B is not kept for it while it waits at P: the free member takes it
        var idle = TwoPlaces(5);
        Vans(idle).Members.Add(Second("B"));
        Vans(idle).Members[1].LoadTime = 1;
        string shared = Make(idle).Delivered;
        Check(shared.StartsWith("A@43 "), $"the other member, there already: at 31 it leaves ({shared})");
        // back at P for the load of 60 it does not wait there again
        var back = Depot(5, RoundRule.AnyPickUp, "P", (0, "C", 1), (60, "A", 1));
        AddRack(back, "rack2", "B", new[] { (0.0, "A", 1.0) });
        foreach (string s in Shops) Connect(back, "rack2", "shop" + s);
        Vans(back).FillWait = 30;
        Vans(back).WaitAtEachPickUp = true;
        Says(back, "A@115 A@117 C@149", "each place once");
        Vans(back).FillWait = 0;
        Check(Make(back).Delivered.Split(' ').Length == 3, "no wait at all");
        var once = TwoPlaces(5);
        Vans(once).WaitAtEachPickUp = false;
        Check(Make(once).Delivered != "A@94 A@96 C@128", "one wait in the round");
        // the load of 28 is on at 38, after the wait of 10 to 30: the one of 29 is at hand and goes too, before B at 68
        var athand = Depot(5, RoundRule.AnyPickUp, "P", (0, "A", 1), (28, "A", 1), (29, "A", 1));
        AddRack(athand, "rack2", "B", new[] { (5.0, "A", 1.0) });
        foreach (string s in Shops) Connect(athand, "rack2", "shop" + s);
        Vans(athand).Members[0].LoadTime = 10;
        Vans(athand).FillWait = 20;
        Vans(athand).WaitAtEachPickUp = true;
        Says(athand, "A@110 A@112 A@114 A@116", "what got ready beside it while it loaded");
        // without a wait the setting says nothing: the nearest pick-up first, A before C
        var none = Depot(5, RoundRule.AnyPickUp, "P", (0, "B", 1), (0, "B", 1));
        foreach (string at in new[] { "C", "A" })
        {
            AddRack(none, "at" + at, at, new[] { (at == "C" ? 1.0 : 1.5, "B", 1.0) });
            foreach (string s in Shops) Connect(none, "at" + at, "shop" + s);
        }
        string plain = Make(none).Delivered;
        Vans(none).WaitAtEachPickUp = true;
        Says(none, plain, "no wait, no difference");
    }

    // the orders of the depot, and one waiting from 0 at `at` for `shop`
    static SimulationConfig WithAnother(SimulationConfig c, string at, string shop, double detour, double ready = 0)
    {
        AddRack(c, "at" + at, at, new[] { (ready, shop, 1.0) });
        foreach (string s in Shops) Connect(c, "at" + at, "shop" + s);
        Vans(c).MaxDetour = detour;
        return c;
    }

    static void TestOnTheWay()
    {
        SimulationConfig ToC() => Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1));
        Says(WithAnother(ToC(), "A", "B", -1), "C@43 B@86", "nothing once it delivers");
        Says(WithAnother(ToC(), "A", "B", 0), "B@24 C@46", "on its way");
        Says(WithAnother(ToC(), "A", "B", 0, 5), "C@43 B@86", "not ready when it sets off, and no stop before C");
        SimulationConfig ToA() => Depot(3, RoundRule.AnyPickUp, "P", (0, "A", 1));
        SimulationConfig Back(double detour)
        {
            var c = ToA();
            Vans(c).Rounds = RoundRule.SamePickUp;
            return WithAnother(c, "B", "A", detour);
        }
        Says(Back(19), "A@13 A@36", "20 m longer: too much");
        Says(Back(20), "A@34 A@36", "20 m longer");
        // from C it is 60 m in all, B on the way: one allowance for the round
        Says(WithAnother(Back(20), "C", "A", 59), "A@34 A@36 A@99", "the second one does not fit in what is left");
        Says(WithAnother(Back(20), "C", "A", 60), "A@75 A@77 A@79", "both");
        // at a stop it looks again: at B there is room, and a load that got ready meanwhile
        var full = WithAnother(Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1), (0, "B", 1)), "B", "C", 0, 10);
        var t = Make(full);
        Check(t.Delivered == "B@24 C@47 C@49", "the room of what it put down: " + t.Delivered);
        Check(t.Team.RoundsMade.Done == 1 && t.Team.RoundsMade.LoadsAverage == 3, "a round of three");
        Near(t.Team.RoundsMade.FillAverage, 1, "the most at once, not all that went");
        // first all that is for the place where it stands, however long the detour may be
        foreach (var order in new[] { DropOrder.Nearest, DropOrder.AsLoaded, DropOrder.LastLoadedFirst })
        {
            var here = Depot(3, RoundRule.SamePickUp, "P", (0, "A", 1), (0, "A", 1));
            Vans(here).DropOrder = order;
            Says(WithAnother(here, "B", "A", 1000, 5), "A@14 A@16 A@39", $"what is for A is put down before it goes for more ({order})");
        }
        // nothing to collect: the same trips
        foreach (var order in new[] { DropOrder.Nearest, DropOrder.AsLoaded, DropOrder.LastLoadedFirst })
        {
            string With(double detour)
            {
                var c = Depot(3, RoundRule.SamePickUp, "P", (0, "C", 1), (0, "A", 1), (5, "B", 2), (30, "A", 1), (31, "C", 1), (200, "B", 1));
                Vans(c).DropOrder = order;
                Vans(c).MaxDetour = detour;
                return Make(c).Delivered;
            }
            Check(With(-1) == With(0), $"{order}: {With(-1)} and {With(0)}");
        }
    }

    static void TestFailsByWork()
    {
        // each order to C: 1 s to load, 40 to drive, 2 to unload; the way back is part of the next one. 50 s of work: 7 s into
        // the second order, which sets off at 200 from C (40 s back, 1 to load, 40, 2: at 283 without stops)
        var c = Depot(1, RoundRule.None, "P", (0, "C", 1), (200, "C", 1));
        var d = new DowntimeConfig("wear", "MtbfMttr", "vans");
        d.Set("timeToFailure", "Constant~50");
        d.Set("timeToRepair", "Constant~10");
        d.Set("basis", "BusyTime");
        c.Downtimes.Add(d);
        Says(c, "C@43 C@303", "stopped for 10 s at 207, on its way back, and at 267, after 50 more");
    }

    static void TestFormulaOfMember()
    {
        var c = Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1), (0, "B", 1), (300, "A", 1));
        c.Kpis.Add("use = stat('V1', 'utilization')");
        c.Kpis.Add("driving = team('vans', 'state:TRAVELING_LOADED')");
        var r = RunResults.Capture(Make(c).Model, "vans");
        var model = r.Objects.First(o => o.Scope == ResultScope.Model);
        double use = r.Find(ResultScope.Resource, "V1")[ResultMetrics.Utilization];
        Check(use > 0.02, $"it worked ({use})");
        Near(model[ResultMetrics.Kpi("use")], use, "its utilisation, driving and loading included");
        Near(model[ResultMetrics.Kpi("driving")], r.Find(ResultScope.Team, "vans")[ResultMetrics.State("TRAVELING_LOADED")], "the team's time in a state");
    }

    // a lane that gives each load the first free slot, at one of `nodes`
    static void AddSlots(SimulationConfig c, string id, params string[] nodes)
    {
        var e = El(id, "LengthLimitedQueue");
        e.Set("location", nodes[0]);
        e.Set("laneLengths", new List<float> { nodes.Length });
        e.Set("defaultItemLength", 1);
        e.Set("gap", 0);
        e.Set("speed", 0);
        e.Set("slotLane", true);
        e.Set("slotNodes", nodes.ToList());
        c.Elements.Add(e);
    }

    static void TestOnTheWayToSlots()
    {
        // from B: one load for A and a big one for C; two for the lane at B get ready before it leaves. The second one's slot
        // is at C: with the big one aboard there is no room to take it there, and it may not be put down before it
        var c = Depot(7, RoundRule.SamePickUp, "B", (0, "A", 1));
        Find(c, "rack").Set("location", "B");
        AddRack(c, "far", "B", new[] { (0.0, "C", 4.0) });
        AddRack(c, "late", "B", new[] { (5.0, "A", 2.0), (6.0, "A", 2.0) });
        AddSlots(c, "lane", "B", "C");
        foreach (string s in Shops) Connect(c, "far", "shop" + s);
        Find(c, "late").Set("outputStrategy.routingExpression", "0");
        Connect(c, "late", "lane");
        Vans(c).DropOrder = DropOrder.AsLoaded;
        Vans(c).MaxDetour = 10;
        var order = new List<string>();
        var loads = new List<Item>();
        string No(Item i) { if (!loads.Contains(i)) loads.Add(i); return loads.IndexOf(i).ToString(); }
        var t = Make(c, x =>
        {
            var m = x.Team.Members[0];
            m.LoadStarted += (e, i, q) => order.Add("+" + m.Location + No(i));
            m.UnloadStarted += (e, i, q) => order.Add("-" + m.Location + No(i));
        });
        Check(t.Model.GetAllElements()["lane"].GetQueueLength() == 2, "all delivered");
        // a load is put down after those that came aboard before it, but for one for that very place
        var aboard = new List<string>();
        string at = null;
        foreach (string o in order)
        {
            string id = o.Substring(2);
            if (o[0] == '+') { aboard.Add(id); at = o.Substring(1, 1); continue; }
            Check(aboard.IndexOf(id) == 0 || o.Substring(1, 1) == at, "in the order they were loaded: " + string.Join(" ", order));
            aboard.Remove(id);
            at = o.Substring(1, 1);
        }
        Check(aboard.Count == 0 && order.Count == 8, "four loads: " + string.Join(" ", order));
    }

    // X goes to shop B, which has one place and holds Z, that leaves with the same team for a lane with slots at B (taken) and C.
    // With W aboard there is no room to take Z to C before X is put down, and X waits for Z to leave: another member takes it
    static void TestSlotOutOfTheWay()
    {
        var c = Depot(6, RoundRule.SamePickUp, "P", (0, "B", 2));
        AddRack(c, "w", "B", new[] { (0.3, "C", 4.0) });
        foreach (string s in Shops) Connect(c, "w", "shop" + s);
        Find(c, "shopB").Set("capacity", 1);
        Find(c, "shopB").Set("transportBy.team", "vans");
        AddSlots(c, "lane", "B", "C");
        Connect(c, "shopB", "lane");
        FedDirectly(c, 0.5);
        var first = El("inL", "Source");
        first.Set("mode", "Schedule");
        first.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "y" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(first);
        Connect(c, "inL", "lane");
        Vans(c).Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "C", LoadTime = 1, UnloadTime = 2 });
        AddRack(c, "far", "C", new[] { (0.0, "A", 1.0) });
        foreach (string s in Shops) Connect(c, "far", "shop" + s);
        Vans(c).DropOrder = DropOrder.AsLoaded;
        Vans(c).MaxDetour = 1000;
        var t = Make(c);
        Check(t.Delivered.Split(' ').Length == 4, "every order for a shop: " + t.Delivered);
        Check(t.Model.GetAllElements()["lane"].GetQueueLength() == 2, "and both of the lane");
        foreach (TaskExecutor m in t.Team.Members) Check(m.CurrentTask == null && m.Carried.Count == 0, m.Name + " is free at the end");
    }

    static void TestSlotsKept()
    {
        foreach (string by in new[] { "team", "walk", "direct" })
            for (int ready = 0; ready < 60; ready++) SlotsKept(ready, by);
    }

    static void SlotsKept(double ready, string by)
    {
        var c = Depot(1, RoundRule.None, "P");
        AddRack(c, "near", "A", new[] { (0.0, "A", 1.0), (2.0, "A", 1.0) });
        AddRack(c, "late", "P", new[] { (ready, "A", 1.0) });
        AddSlots(c, "lane", "B", "C");
        foreach (string s in new[] { "near", "late" }) { Find(c, s).Set("outputStrategy.routingExpression", "0"); Connect(c, s, "lane"); }
        var more = new ResourceTeamConfig { Id = "others", Name = "others", Travel = TravelKind.Network, Speed = 1 };
        foreach (string at in new[] { "A", "B" }) more.Members.Add(new ResourceMemberConfig { Name = "O" + at, HomeNode = at, LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(more);
        Find(c, "near").Set("transportBy.team", "others");
        if (by != "team") Find(c, "late").Set("transportBy.team", "");
        if (by == "walk") Find(c, "late").Set("walkBy.speed", 1.0);
        var work = El("work", "MultiServer");
        work.Set("delayStrategy", "Constant~5");
        c.Elements.Add(work);
        c.Elements.Add(El("out", "Sink"));
        Connect(c, "lane", "work");
        Connect(c, "work", "out");
        var t = Make(c);
        Check(t.Model.GetAllElements()["out"].StatsCollector.VarInput.Value == 3, $"{by}, {ready}: every load came through ({t.Model.GetAllElements()["out"].StatsCollector.VarInput.Value})");
    }

    static void TestOnTheWayKeeps()
    {
        Says(WithAnother(Depot(1, RoundRule.SamePickUp, "P", (0, "C", 1)), "A", "B", 1000), "C@43 B@86", "no room before the last drop");
        SimulationConfig Two(DropOrder order, string shop, double detour)
        {
            var c = WithAnother(Depot(3, RoundRule.SamePickUp, "P", (0, "C", 1), (0, "B", 1)), "A", shop, detour);
            Vans(c).DropOrder = order;
            return c;
        }
        Says(Two(DropOrder.Nearest, "C", 0), "B@25 C@47 C@49", "picked up at A");
        Says(Two(DropOrder.LastLoadedFirst, "C", 0), "B@24 C@46 C@109", "behind it, B's could not come out");
        Says(Two(DropOrder.LastLoadedFirst, "C", 20), "B@24 C@67 C@69", "after B's, 20 m longer");
        Says(Two(DropOrder.AsLoaded, "B", 0), "C@45 B@67 B@69", "after those loaded before");
        Says(Two(DropOrder.AsLoaded, "C", 0), "C@45 C@47 B@69", "with the other for that place");
        // B takes it from 100: it is put down last, or not taken along
        SimulationConfig Opens(double detour)
        {
            var c = WithAnother(Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1)), "A", "B", detour);
            Find(c, "atA").Set("transportBy.notBefore", "100");
            return c;
        }
        Says(Opens(0), "C@43 B@102", "C does not wait for B to open");
        Says(Opens(20), "C@44 B@102", "on the way back");
        // only for the same place
        var one = WithAnother(Depot(3, RoundRule.SamePickUp, "P", (0, "C", 1)), "A", "B", 0);
        Vans(one).OneDrop = true;
        Says(one, "C@43 B@86", "one drop per round");
        // to stop after this task: it takes nothing more
        Says(WithAnother(Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1), (0, "B", 1)), "B", "C", 0, 10), "B@24 C@46",
             "it is to stop", t => Stop(t, "V1", 5, -1, StopMode.AfterCurrent));
    }

    // shop B has one place, and an order comes to it directly at `at`
    static void FedDirectly(SimulationConfig c, double at)
    {
        var s = El("inX", "Source");
        s.Set("mode", "Schedule");
        s.Set("arrivalsTable", new Dictionary<string, List<string>>
            { ["Time"] = new List<string> { at.ToString(CultureInfo.InvariantCulture) }, ["Name"] = new List<string> { "x" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(s);
        Connect(c, "inX", "shopB");
    }

    static void BusyShop(SimulationConfig c, double at, double time)
    {
        var b = El("shopB", "MultiServer");
        b.Set("capacity", 1); b.Set("location", "B"); b.Set("delayStrategy", "Constant~" + time.ToString(CultureInfo.InvariantCulture));
        c.Elements[c.Elements.FindIndex(e => e.Id == "shopB")] = b;
        c.Elements.Add(El("out", "Sink"));
        Connect(c, "shopB", "out");
        FedDirectly(c, at);
    }

    // a load whose carrier is driving to it does not wait for room where it goes
    static void TestDiagnosedOnItsWay()
    {
        var c = Depot(1, RoundRule.None, "C", (0, "A", 1));
        c.MaxSimulationTime = 20;
        var t = Make(c);
        var rack = ((System.Collections.IEnumerable)ModelDiagnosis.Of(t.Model, t.Clock)["elements"]).Cast<Dictionary<string, object>>().First(e => (string)e["name"] == "rack");
        Check((rack["waitsFor"] as string)?.Contains("its carrier is on its way") == true, $"{rack["waitsFor"]}");
    }

    static void TestOnTheWayWaits()
    {
        void SecondVan(SimulationConfig c)   // it brings an order from C to A first
        {
            AddRack(c, "far", "C", new[] { (0.0, "A", 1.0) });
            foreach (string s in Shops) Connect(c, "far", "shop" + s);
            Vans(c).Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "C", LoadTime = 1, UnloadTime = 2 });
        }
        // B is full of a load that has to leave by the same team: it is not kept for the van that waits there with another
        foreach (double detour in new[] { -1.0, 0, 1000 })
        {
            var c = Depot(2, RoundRule.SamePickUp, "P", (0, "B", 1), (0, "C", 1));
            Find(c, "shopB").Set("capacity", 1); Find(c, "shopB").Set("transportBy.team", "vans");
            Connect(c, "shopB", "shopC");
            FedDirectly(c, 1);
            SecondVan(c);
            Vans(c).MaxDetour = detour;
            var t = Make(c);
            Check(t.Delivered.Split(' ').Count(d => d.StartsWith("C")) == 3, $"detour {detour}: all three arrive at C: {t.Delivered}");
        }
        // B opens at 1000: what is collected for C does not go behind it
        foreach (double detour in new[] { -1.0, 20, 1000 })
        {
            var c = WithAnother(Depot(2, RoundRule.SamePickUp, "P", (0, "A", 1), (0, "B", 1)), "A", "C", detour, 5);
            Find(c, "rack").Set("transportBy.notBefore", "item.shop == 1 ? 1000 : 0");
            SecondVan(c);
            string got = Make(c).Delivered;
            double atC = double.Parse(got.Split(' ').First(d => d.StartsWith("C")).Substring(2), CultureInfo.InvariantCulture);
            Check(atC < 150, $"detour {detour}: C does not wait for B to open: {got}");
        }
        // stopped when B takes its load at 101: it looks when it runs at 110, and the order for C there goes too
        var held = Depot(2, RoundRule.SamePickUp, "P", (0, "B", 1), (0, "C", 1));
        BusyShop(held, 1, 100);
        Says(WithAnother(held, "B", "C", 0, 95), "B@1 B@101 C@133 C@135", "it looks when it runs", t => Stop(t, "V1", 90, 110));
        // slots 30 m beside B: taken by the location of B, and the round goes by its real place
        var slots = Depot(2, RoundRule.SamePickUp, "P", (0, "C", 1));
        foreach (var (id, z) in new[] { ("S0", 30), ("S1", 31) }) slots.Network.Nodes.Add(NetworkNodeConfig.Of(id, 20, 0, z));
        foreach (var (a, b) in new[] { ("B", "S0"), ("S0", "S1") }) slots.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, true, TrackType.TravelPath));
        var lane = El("shopB", "LengthLimitedQueue");
        lane.Set("laneLengths", new List<float> { 2 }); lane.Set("defaultItemLength", 1); lane.Set("gap", 0); lane.Set("speed", 0);
        lane.Set("slotLane", true); lane.Set("slotNodes", new List<string> { "S0", "S1" }); lane.Set("location", "B");
        slots.Elements[slots.Elements.FindIndex(e => e.Id == "shopB")] = lane;
        Says(WithAnother(slots, "A", "B", 0), "C@44 B@96", "C first: the slot is 50 m from it");
    }

    static void TestOneDrop()
    {
        var c = Depot(5, RoundRule.SamePickUp, "C", (0, "A", 1), (0, "B", 1), (0, "A", 1));
        Vans(c).OneDrop = true;
        // both of A at 40; then from A to P 10, load 1, to B 20, unload 2
        Says(c, "A@54 A@56 B@89", "A's, then B's");
    }

    static void TestFillWait()
    {
        var c = Depot(2, RoundRule.SamePickUp, "P", (0, "A", 1), (20, "B", 1));
        Vans(c).FillWait = 30;
        Says(c, "A@33 B@45", "full at 21, it leaves");
        Vans(c).Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "P", LoadTime = 1, UnloadTime = 2 });
        Says(c, "A@33 B@45", "not to the free one");
        var alone = Depot(2, RoundRule.SamePickUp, "P", (0, "A", 1));
        Vans(alone).FillWait = 30;
        Says(alone, "A@43", "nobody comes: at 31");
        Vans(alone).Units = ResourceUnits.Physical;
        alone.TimeUnitSeconds = 10;
        Says(alone, "A@4.3", "in seconds, a unit of 10 s");
        // the wait is one in a round: a load at 20 does not start it again
        var one = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (20, "B", 1));
        Vans(one).FillWait = 30;
        Says(one, "A@43 B@55", "at 31 with two");
        // full at 21: what was left of the wait is not waited for by a run that ends when nothing is left
        double End(double wait)
        {
            var full = Depot(2, RoundRule.SamePickUp, "P", (0, "A", 1), (20, "B", 1));
            Vans(full).FillWait = wait;
            full.StopWhenEmpty = true;
            return Make(full).Clock.GetSimulationTime();
        }
        Check(End(400) == End(30) && End(30) < 100, $"the run ends with its last delivery, whatever the wait ({End(400)}, {End(30)})");
    }

    // Stops element id (a member or an element) from..to (to < 0: for good).
    static void Stop(Trip t, string id, double from, double to, StopMode mode = StopMode.Immediate)
    {
        Element e = t.Team.Members.FirstOrDefault(m => m.Name == id) ?? (Element)t.Model.GetAllElements()[id];
        StopToken token = null;
        t.Clock.Schedule(() => token = e.Stop(new StopRequest(ElementState.STOPPED) { Mode = mode }), from);
        if (to >= 0) t.Clock.Schedule(() => e.Resume(token), to);
    }

    static ResourceMemberConfig Second(string home) => new ResourceMemberConfig { Name = "V2", HomeNode = home, LoadTime = 1, UnloadTime = 2 };

    static void TestFillsBeside()
    {
        // V1 has waited longer, but V2 stands where the first of the new loads waits
        var c = Depot(3, RoundRule.AnyPickUp, "P", (0, "C", 1), (10.5, "C", 1));
        AddRack(c, "atC", "C", new[] { (0.5, "A", 1.0), (10.0, "A", 1.0) });
        foreach (string s in Shops) Connect(c, "atC", "shop" + s);
        Vans(c).FillWait = 30;
        Vans(c).Members.Add(Second("C"));
        var t = Make(c);
        Check(t.Team.Members.Sum(m => m.DistanceEmpty) == 0, "each takes the load beside it: " + t.Delivered);
    }

    static void TestStoppedFilling()
    {
        // B, asked for at 25, waits for the member that runs first (V2, at 40; it waits to fill up too, until 71)
        var two = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (25, "B", 1));
        Vans(two).FillWait = 30;
        Vans(two).Members.Add(Second("P"));
        Says(two, "B@93 A@512", "the wait ends in a breakdown", t => { Stop(t, "V1", 20, 500); Stop(t, "V2", 1, 40); });
        // B at 15, the member back at 20: full
        var back = Depot(2, RoundRule.SamePickUp, "P", (0, "A", 1), (15, "B", 1));
        Vans(back).FillWait = 300;
        Says(back, "A@33 B@45", "back from a stop, it looks again", t => Stop(t, "V1", 10, 20));
        // its shift ends at 20
        var end = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (25, "B", 1));
        Vans(end).FillWait = 600;
        Says(end, "A@32", "to stop after this task: it leaves", t => Stop(t, "V1", 20, -1, StopMode.AfterCurrent));
        Vans(end).FillWait = 30;
        Says(end, "A@32", "and takes nothing else", t => Stop(t, "V1", 20, -1, StopMode.AfterCurrent));
    }

    static void TestUrgent()
    {
        // V1 waits at P with a load of 1; the load of 6 goes to V2, on its way from C; the urgent one does not fit in V1 and takes V2
        var c = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (6, "A", 1));
        AddRack(c, "rack2", "P", new[] { (10.0, "B", 5.0) });
        foreach (string s in Shops) Connect(c, "rack2", "shop" + s);
        Find(c, "rack2").Set("transportBy.priority", "5");
        Find(c, "rack2").Set("transportBy.preemption", "Restart");
        Vans(c).FillWait = 100;
        Vans(c).Members.Add(Second("C"));
        Says(c, "B@69 A@113 A@115", "each load once", t => Stop(t, "V1", 5, 8));
        // asked for while the only one is stopped, empty, on its way to a load: it goes to the urgent one when it runs
        var alone = Depot(5, RoundRule.None, "C", (0, "A", 1));
        AddRack(alone, "rack2", "C", new[] { (10.0, "B", 5.0) });
        foreach (string s in Shops) Connect(alone, "rack2", "shop" + s);
        Find(alone, "rack2").Set("transportBy.priority", "5");
        Find(alone, "rack2").Set("transportBy.preemption", "Restart");
        string got = Make(alone, t => Stop(t, "V1", 5, 12)).Delivered;
        Check(got.StartsWith("B@") && double.Parse(got.Split(' ')[0].Substring(2), CultureInfo.InvariantCulture) < 80, "the urgent one first: " + got);
        // both stopped when it comes, and another load waits: whoever takes it, one does
        foreach (var rule in new[] { RoundRule.SamePickUp, RoundRule.AnyPickUp })
        {
            var both = Depot(5, rule, "P", (0, "A", 1), (6, "A", 1), (25, "B", 5));
            AddRack(both, "rack2", "P", new[] { (10.0, "B", 1.0) });
            foreach (string s in Shops) Connect(both, "rack2", "shop" + s);
            Find(both, "rack2").Set("transportBy.priority", "5");
            Find(both, "rack2").Set("transportBy.preemption", "Restart");
            Vans(both).FillWait = 100;
            Vans(both).Members.Add(Second("C"));
            var trip = Make(both, t => { Stop(t, "V1", 5, 20); Stop(t, "V2", 7, 20); });
            Check(trip.Delivered.Split(' ').Length == 4, $"{rule}: four loads, once each ({trip.Delivered})");
        }
    }

    static void TestPair()
    {
        var c = Depot(0.5, RoundRule.None, "P", (0, "A", 0.9));
        Find(c, "rack").Set("transportBy.requirements[0].count", 2);
        Find(c, "rack").Set("transportBy.preemption", "Restart");
        Vans(c).Members.Add(Second("A"));
        Vans(c).Members.Add(new ResourceMemberConfig { Name = "V3", HomeNode = "C", LoadTime = 1, UnloadTime = 2 });
        // V1 and V2 (at P at 10) gather; V2 fails at 5: V3 comes from C, at P at 45; at A at 56
        var t = Make(c, x => Stop(x, "V2", 5, -1));
        Check(t.Delivered == "A@58", $"one of the two is replaced: {t.Delivered}");
        Check(t.Team.RoundsMade.Done == 1 && t.Team.RoundsMade.LoadsAverage == 1 && Math.Abs(t.Team.RoundsMade.FillAverage - 0.9) < 1e-9,
              $"one round, 0.9 of what two carry ({t.Team.RoundsMade.Done}, {t.Team.RoundsMade.FillAverage})");
    }

    static void TestMoveBegunStopped()
    {
        // loaded at 1, the rack stopped until 30: the member, itself stopped 20 to 60, gets its load then and sets off at 60
        double at45 = double.NaN, at65 = double.NaN;
        Says(Depot(5, RoundRule.None, "P", (0, "A", 1)), "A@72", "stopped at the pick-up", t =>
        {
            Stop(t, "rack", 0.5, 30);
            Stop(t, "V1", 20, 60);
            var v = (TaskExecutor)t.Team.Members[0];
            t.Clock.Schedule(() => at45 = v.CurrentLeg?.Fraction(45) ?? -1, 45);
            t.Clock.Schedule(() => at65 = v.CurrentLeg?.Fraction(65) ?? -1, 65);
        });
        Check(at45 == 0 && Math.Abs(at65 - 0.5) < 1e-9, $"it stands until 60 ({at45}, {at65})");
    }

    static void TestAnyPickUp()
    {
        SimulationConfig Two(RoundRule rule)
        {
            var c = Depot(5, rule, "C", (0, "B", 1));
            AddRack(c, "rack2", "A", new[] { (0.0, "C", 1.0) });
            foreach (string s in Shops) Connect(c, "rack2", "shop" + s);
            return c;
        }
        // P at 40, A at 51, then B at 62 and C at 84
        Says(Two(RoundRule.AnyPickUp), "B@64 C@86", "one round");
        Says(Two(RoundRule.SamePickUp), "B@63 C@106", "two");
    }

    // It leaves A for the load at P, with room for two: one waits at B already and another gets ready at A on the way.
    static void TestNextChosenThere()
    {
        var c = Depot(2, RoundRule.AnyPickUp, "A", (0, "C", 1));
        AddRack(c, "rackB", "B", new[] { (0.0, "C", 1.0) });
        AddRack(c, "rackA", "A", new[] { (0.5, "C", 1.0) });
        foreach (string rack in new[] { "rackA", "rackB" }) foreach (string s in Shops) Connect(c, rack, "shop" + s);
        Vans(c).Assignment = AssignmentMode.ResourceFirst;
        Vans(c).RequestOrder = "|distance";
        // at P (10, loaded at 11) the one at A is the nearest: 21, 22, C at 52; then back for the one at B: 76, 77, C at 97
        Says(c, "C@54 C@56 C@99", "the one at A goes with it");
    }

    // A roller table: loads are put on it at A and taken off at B.
    static void TestPickupLocation()
    {
        var c = Depot(0, RoundRule.None, "P", (0, "A", 1));
        var table = Find(c, "shopA");
        table.Set("pickupLocation", "B");
        table.Set("transportBy.team", "vans");
        c.Elements.Add(El("end", "Sink"));
        Find(c, "end").Set("location", "C");
        Connect(c, "shopA", "end");
        var t = Make(c);
        // P 1, A 11-13, on to B 23, 24, C 44, 46
        Check(t.Delivered == "A@13", "brought to its location: " + t.Delivered);
        Near(t.Model.GetAllElements()["end"].StatsCollector.LastEntryTime, 46, "and taken from the other place");
        table.Set("pickupLocation", "nowhere");
        Check(Fails<ArgumentException>(() => Make(c), "an unknown place")?.Message.Contains("pickupLocation") == true, "said");
        table.Set("pickupLocation", "B");
        table.Set("location", null);
        Check(Fails<ArgumentException>(() => Make(c), "no place where it is brought")?.Message.Contains("location") == true, "said");
    }

    static void TestNotBefore()
    {
        var c = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (0, "B", 1));
        Find(c, "rack").Set("transportBy.notBefore", "100 - 60 * item.shop");
        Find(c, "rack").Set("transportBy.dueTime", "50");
        // A at 12 waits until 100 (B is behind it: the order of the drops is by distance)
        var t = Make(c);
        Check(t.Delivered == "A@102 B@114", t.Delivered);
        Check(t.Team.Lateness.Done == 2 && t.Team.Lateness.Late == 2, "late, both");
        Near(t.Team.Lateness.TardinessMax, 64, "by how much");
        void StopAt(Trip x, double from, double to)
        {
            var v = x.Team.Members[0];
            StopToken token = null;
            x.Clock.Schedule(() => token = v.Stop(new StopRequest(ElementState.STOPPED)), from);
            x.Clock.Schedule(() => v.Resume(token), to);
        }
        Says(c, "A@102 B@114", "a break inside the wait does not lengthen it", x => StopAt(x, 30, 60));
        Says(c, "A@122 B@134", "a break over its end does", x => StopAt(x, 90, 120));
        Says(Depot(0, RoundRule.None, "P", (0, "A", 1)), "A@13", "none");
        var one = Depot(0, RoundRule.None, "P", (0, "A", 1));
        Find(one, "rack").Set("transportBy.notBefore", "100");
        Says(one, "A@102", "without rounds, too");
        // loaded in request order, whatever opens first (A 41, B 42, C 43): the last one on, C, is the first off
        var last = Depot(5, RoundRule.SamePickUp, "C", (0, "A", 1), (0, "B", 1), (0, "C", 1));
        Find(last, "rack").Set("transportBy.notBefore", "100 - 60 * item.shop");
        Vans(last).DropOrder = DropOrder.LastLoadedFirst;
        Says(last, "C@85 B@107 A@119", "the opening times do not change the order of loading");
    }

    static void TestTakenAway()
    {
        // on its way from C to P for A and B, taken at 5 by an urgent order of the rack at C: it goes on to B, comes back to C
        var c = Depot(5, RoundRule.SamePickUp, "C", (1, "A", 1), (1, "B", 1));
        Vans(c).Assignment = AssignmentMode.Batch;   // given at every even time: both are there
        Vans(c).BatchPeriod = 2;
        AddRack(c, "urgent", "C", new[] { (5.0, "B", 1.0) });
        foreach (string s in Shops) Connect(c, "urgent", "shop" + s);
        Find(c, "urgent").Set("transportBy.priority", "5");
        Find(c, "urgent").Set("transportBy.preemption", "Restart");
        // set off at 2: at B at 22, at C at 42, load 43, at B 63, unload 65; from 66 to P 86, two loads 88, A at 98, B at 110
        var t = Make(c);
        Check(t.Delivered == "B@65 A@100 B@112", t.Delivered);
        Check(t.Team.RoundsMade.Done == 2 && t.Team.Served == 5, $"the two asked twice ({t.Team.Served})");
        Check(t.Team.Requests.Count == 0, "nothing waits");
        // with a load on board it goes on
        Find(c, "inurgent").Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "45" }, ["Name"] = new List<string> { "order" }, ["Q"] = new List<string> { "1" }, ["shop"] = new List<string> { "1" }, ["size"] = new List<string> { "1" } });
        Says(c, "A@56 B@68 B@111", "it delivers first");
    }

    static void TestSameAsOneByOne()
    {
        var orders = Enumerable.Range(0, 40).Select(i => ((double)(i * 17 % 230), Shops[i * 7 % 3], 1.0)).OrderBy(o => o.Item1).ToArray();
        string Of(double capacity, RoundRule rule) => Make(Depot(capacity, rule, "B", orders)).Delivered;
        string today = Of(0, RoundRule.None);
        Check(today.Split(' ').Length == 40, "all");
        Check(Of(8, RoundRule.None) == today, "a capacity alone");
        Check(Of(1, RoundRule.SamePickUp) == today, "one at a time");
        Check(Of(1, RoundRule.AnyPickUp) == today, "one at a time, from any place");
        Check(Of(8, RoundRule.SamePickUp) != today, "with room, not");
        Check(Make(Depot(0, RoundRule.None, "B", orders)).Team.RoundsMade == null, "no rounds are told of a team without a capacity");
    }

    static void TestRefused()
    {
        SimulationConfig With(Action<ResourceTeamConfig> change) { var c = Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1)); change(Vans(c)); return c; }
        Check(Fails<ArgumentException>(() => Make(With(t => t.Capacity = 0)), "no capacity")?.Message.Contains("capacity above 0") == true, "said");
        Check(Fails<ArgumentException>(() => Make(With(t => t.Capacity = -1)), "below 0")?.Message.Contains("capacity") == true, "said");
        Check(Fails<ArgumentException>(() => Make(With(t => t.FillWait = -1)), "a wait below 0")?.Message.Contains("fillWait") == true, "said");
        Check(Fails<ArgumentException>(() => Make(With(t => t.Travel = TravelKind.Abstract)), "no places")?.Message.Contains("travel") == true, "said");
        Check(Fails<InvalidOperationException>(() => Make(Depot(5, RoundRule.None, "P", (0, "A", 6))), "too big")?.Message.Contains("capacity 5") == true, "said");
        Check(Fails<InvalidOperationException>(() => Make(Depot(5, RoundRule.None, "P", (0, "A", -1))), "a size below 0")?.Message.Contains("loadSize") == true, "said");
        Check(Fails<InvalidOperationException>(() => Make(Depot(5, RoundRule.None, "P", (0, "A", 0))), "a size of 0")?.Message.Contains("loadSize") == true, "said");
        var random = Depot(5, RoundRule.None, "P", (0, "A", 1));
        Find(random, "rack").Set("transportBy.loadSize", "uniform(1, 3)");
        Fails<Exception>(() => Make(random), "a random size");

        // accepted, but not used: said
        string[] Warned(SimulationConfig c) => Make(c).Clock.Context.ModelWarnings.Where(w => w.Contains("not used")).ToArray();
        Check(Warned(With(t => { })).Length == 0, "rounds as they are: no warning");
        var noCapacity = Warned(With(t => { t.Capacity = 0; t.Rounds = RoundRule.None; }));
        Check(noCapacity.Length == 1 && noCapacity[0].Contains("'rack'") && noCapacity[0].Contains("loadSize"), $"a size without a capacity ({string.Join(" / ", noCapacity)})");
        var planned = Warned(With(t => { t.Assignment = AssignmentMode.Batch; t.Planner = nameof(SimuLean.Planning.OptimalAssignment); t.LongestWait = 100; }));
        Check(planned.Length == 1 && planned[0].Contains("rounds = SamePickUp"), $"rounds with a planner ({string.Join(" / ", planned)})");
        var order = Warned(With(t => { t.Rounds = RoundRule.None; t.DropOrder = DropOrder.LastLoadedFirst; t.MaxDetour = 50; t.Assignment = AssignmentMode.Batch; t.Planner = nameof(SimuLean.Planning.SavingsRounds); t.LongestWait = 100; }));
        Check(order.Length == 1 && order[0].Contains("maxDetour") && !order[0].Contains("dropOrder"), $"the order of its stops with a planner ({string.Join(" / ", order)})");
    }

    // Two depots and four shops on a ring of two-way streets; the shops hold little and work slowly, everything stops now and then.
    static void TestRandomShops()
    {
        int rounds = 0;
        for (int seed = 1; seed <= 24; seed++)
        {
            var rule = seed % 2 == 0 ? RoundRule.AnyPickUp : RoundRule.SamePickUp;
            string First(out Trip trip)
            {
                trip = RunTown(RandomTown(seed, rule), seed);
                return trip.Delivered;
            }
            string a = First(out var one), b = First(out _);
            Check(a == b, $"seed {seed}: the same twice");
            CheckTown(one, seed);
            rounds += one.Team.RoundsMade.Done;
        }
        Console.WriteLine($"  {rounds} rounds");
    }

    // A town with stops of its shops, depots and vans; the orders end at 3000: everything arrives.
    static Trip RunTown(SimulationConfig c, int seed, Action<Trip> before = null)
    {
        double capacity = Vans(c).Capacity;
        return Make(c, t =>
        {
            before?.Invoke(t);
            foreach (var m in t.Team.Members)
                ((TaskExecutor)m).LoadStarted += (e, i, d) =>
                {
                    double on = ((TaskExecutor)m).Carried.Sum(Size) + Size(i);
                    t.MostCarried = Math.Max(t.MostCarried, on / capacity);
                };
            var random = new Random(seed);
            var stops = t.Model.GetAllElements().Where(k => !k.Key.StartsWith("out")).Select(k => k.Value).Concat(t.Team.Members).ToList();
            for (int i = 0; i < 60; i++)
            {
                var e = stops[random.Next(stops.Count)];
                double from = random.Next(3000), time = 5 + random.Next(90);
                var mode = random.Next(2) == 0 ? StopMode.Immediate : StopMode.AfterCurrent;
                StopToken token = null;
                t.Clock.Schedule(() => token = e.Stop(new StopRequest(ElementState.STOPPED) { Mode = mode }), from);
                t.Clock.Schedule(() => e.Resume(token), from + time);
            }
            foreach (string id in new[] { "in0", "in1" }) t.Clock.Schedule(() => t.Model.GetAllElements()[id].Stop(new StopRequest(ElementState.STOPPED)), 3100);
        });
    }

    static void CheckTown(Trip one, int seed)
    {
        Check(one.MostCarried <= 1 + 1e-9, $"seed {seed}: never overloaded ({one.MostCarried})");
        var all = one.Model.GetAllElements();
        int made = all.Where(k => k.Key.StartsWith("in")).Sum(k => k.Value.StatsCollector.TotalOutput);
        int here = all.Where(k => k.Key.StartsWith("rack")).Sum(k => (int)k.Value.StatsCollector.ContentCurrent);
        int riding = one.Team.Members.Sum(m => ((TaskExecutor)m).Carried.Count), given = one.Delivered.Split(' ').Length;
        Check(made == here + riding + given, $"seed {seed}: {made} orders = {here} at the depots + {riding} on the way + {given} delivered");
        Check(here == 0 && riding == 0, $"seed {seed}: everything arrives");
        Check(given > 100, $"seed {seed}: it works ({given})");
        Check(one.Team.RoundsMade.LoadsAverage > 1.2, $"seed {seed}: several at a time ({one.Team.RoundsMade.LoadsAverage})");
    }

    static double Size(Item i) => i.GetLabelOrDefault("size");

    static SimulationConfig RandomTown(int seed, RoundRule rule)
    {
        var random = new Random(seed);
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = 10000, Network = new NetworkConfig() };
        const int n = 8;
        for (int i = 0; i < n; i++) c.Network.Nodes.Add(NetworkNodeConfig.Of("n" + i, 30 * Math.Cos(2 * Math.PI * i / n), 0, 30 * Math.Sin(2 * Math.PI * i / n)));
        for (int i = 0; i < n; i++) c.Network.Tracks.Add(NetworkTrackConfig.Of("n" + i, "n" + (i + 1) % n, -1, false, TrackType.TravelPath));
        for (int d = 0; d < 2; d++)
        {
            var s = El("in" + d, "Source");
            s.Set("mode", "InterArrival");
            s.Set("interArrivalDistribution.strategyType", "Exponential");
            s.Set("interArrivalDistribution.exponentialRate", 1 / 22.0);
            s.Set("exitLabels", new List<string> { "size = floor(uniform(1, 5))", "shop = floor(uniform(0, 4))" });
            c.Elements.Add(s);
            var q = El("rack" + d, "Queue");
            q.Set("capacity", 1000); q.Set("location", "n" + 4 * d);
            q.Set("outputStrategy.strategyType", "Expression"); q.Set("outputStrategy.routingExpression", "item.shop");
            q.Set("transportBy.team", "vans"); q.Set("transportBy.loadSize", "size"); q.Set("transportBy.dueTime", "now() + 300");
            if (seed % 3 == 0) q.Set("transportBy.notBefore", "now() + 100");
            c.Elements.Add(q);
            Connect(c, "in" + d, "rack" + d);
        }
        for (int i = 0; i < 4; i++)
        {
            var e = El("shop" + i, "MultiServer");
            e.Set("capacity", 3); e.Set("location", "n" + new[] { 1, 3, 5, 7 }[i]); e.Set("delayStrategy", "Exponential~20");
            c.Elements.Add(e);
            c.Elements.Add(El("out" + i, "Sink"));
            Connect(c, "shop" + i, "out" + i);
            Connect(c, "rack0", "shop" + i); Connect(c, "rack1", "shop" + i);
        }
        var team = new ResourceTeamConfig
        {
            Id = "vans", Name = "vans", Travel = TravelKind.Network, Speed = 2, Capacity = 4 + random.Next(5), Rounds = rule, Traffic = true,
            FillWait = seed % 4 == 1 ? 40 : 0, OneDrop = seed % 5 == 0, WaitAtEachPickUp = seed % 8 == 1, DropOrder = (DropOrder)(seed / 2 % 3), MaxDetour = seed % 4 == 2 ? 40 : seed % 4 == 3 ? 0 : -1, Assignment = (AssignmentMode)(seed % 3),
        };
        for (int i = 0; i < 3; i++) team.Members.Add(new ResourceMemberConfig { Name = "V" + i, HomeNode = "n" + 2 * i, LoadTime = 1, UnloadTime = 2 });
        c.ResourceTeams.Add(team);
        return c;
    }
}
