// Standalone tests of rail zones and lane points: members of one team on one rail never pass or come closer than the
// rail's gap (two stacking cranes, six quay cranes over one ship), a move waits for the stretch it sweeps, a free member
// in the way drives aside, an older waiting move goes first, members serve their zones, heavy crossing work never stalls;
// a storage's lanes laid out as grids and given points of their own, so an axes crane goes to each lane.
// Run: dotnet run  (from StandaloneTests/railtests)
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
using SimuLean.Transport;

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
        Run("Two cranes on one rail never pass or come closer than the gap (random work over the whole rail)", TestTwoCranesNeverPass);
        Run("Six quay cranes serving one ship storage never overlap; each load goes to its crane's zone and back", TestSixQuayCranesOnOneShip);
        Run("Heavy crossing work on a bounded rail never stalls: every move ends, no member is left waiting, same run twice", TestNoStallUnderCrossingWork);
        Run("A free member in the way drives aside (not a task); the move waits for it in ZONE_WAIT", TestFreeMemberGivesWay);
        Run("A member at work is waited for; the older waiting move goes before new work of the member in the way", TestOlderMoveGoesFirst);
        Run("A waiting member whose own move clears the stretch goes on it; one that does not is sent aside first", TestWaitingMemberSentAside);
        Run("Members serve their zone: a request outside a member's zone waits for the member whose zone holds it", TestMembersServeTheirZone);
        Run("Start in zone: each member starts at a point of its zone, the gap apart, from its own stream; off draws nothing", TestStartInZone);
        Run("A stop while waiting for the rail: the move goes on after the stop", TestStopWhileWaiting);
        Run("Errors: a target with no room within the rail's ends, members closer than the gap, a rail on network travel", TestErrors);
        Run("Team keys: rail.* and members[i].zoneFrom / zoneTo by path; give-way points; a team without a rail is unchanged", TestTeamKeys);
        Run("Lanes: two members on different levels pass each other on one rail (no wait, no give-way)", TestMembersOnDifferentLanesPass);
        Run("Lanes: two members on the same level keep their order and the gap; a member of another level is not pushed", TestMembersOnOneLaneKeepOrder);
        Run("Lanes off (no rail.laneKey): members on different levels still keep one order, as before", TestNoLaneKeyKeepsOneTrack);
        Run("Lanes: random work on two levels of two members each never breaks a lane's gap nor stalls; a member without the lane property fails", TestLanesUnderRandomWork);
        Run("Lane grids: ids from the pattern, positions along the turned axes, errors naming the grid", TestLaneGrids);
        Run("Lane points: an axes crane goes to each lane's own point; without them the moves use the storage's location", TestLanePoints);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── harness ──────────────────────────────────────────────────────────

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }
    static void Schedule(SimClock c, double t, Action a) => c.ScheduleEvent(new At(a), t - c.GetSimulationTime());

    // Samples the members every dt until `until`: positions along the rail (inside the stretch each holds) and the held
    // intervals, in rail order; counts every pair closer than the gap.
    sealed class Watch : IEvent
    {
        readonly SimClock clock; readonly RailZone rail; readonly TransportNetwork net; readonly double dt, until;
        readonly List<TaskExecutor> members;
        public int Violations, Samples;
        public double MinClearance = double.PositiveInfinity;
        /// <summary>Sampling ends once this is true (all the work done).</summary>
        public Func<bool> Done;
        public Watch(SimClock clock, RailZone rail, TransportNetwork net, IEnumerable<TaskExecutor> members, double dt, double until)
        { this.clock = clock; this.rail = rail; this.net = net; this.members = members.ToList(); this.dt = dt; this.until = until; }

        public double Pos(TaskExecutor m)
        {
            double now = clock.GetSimulationTime();
            var leg = m.CurrentLeg;
            if (leg != null && !leg.IsOpenEnded && leg.From != null && leg.To != null)
            {
                double a = rail.Coordinate(leg.From), b = rail.Coordinate(leg.To);
                return a + (b - a) * leg.Fraction(now);
            }
            return rail.Coordinate(m.Location);
        }

        public void Execute()
        {
            Samples++;
            var order = rail.Order;
            for (int i = 1; i < order.Count; i++)
            {
                double clear = Pos(order[i]) - Pos(order[i - 1]);
                MinClearance = Math.Min(MinClearance, clear);
                var (_, hiPrev) = rail.HoldOf(order[i - 1]);
                var (lo, _) = rail.HoldOf(order[i]);
                if (clear < rail.Gap - 1e-6 || hiPrev + rail.Gap > lo + 1e-6) Violations++;
            }
            if (Done != null && Done()) return;
            if (clock.GetSimulationTime() + dt <= until) clock.ScheduleEvent(this, dt);
        }
    }

    // A team of cranes on a rail along X: homes at the given x, points every 5 m from `lo` to `hi` ("x<metres>"); axes at
    // speed 1 (x), instant y / z; started.
    static (SimClock clock, ResourceDispatcher team, TransportNetwork net) Rail(double[] homes, double gap, Action<ResourceTeamConfig> set = null,
                                                                                double lo = -200, double hi = 600)
    {
        var net = new TransportNetwork();
        for (int i = 0; i < homes.Length; i++) net.AddNode("h" + (i + 1), homes[i], 0, 0);
        for (double x = lo; x <= hi; x += 5) net.AddNode(P(x), x, 0, 0);
        var tc = new ResourceTeamConfig { Id = "Cranes", Name = "Cranes", Travel = TravelKind.Axes, AxisSpeed = new double[] { 1, 0, 0 } };
        for (int i = 0; i < homes.Length; i++) tc.Members.Add(new ResourceMemberConfig { Name = "C" + (i + 1), HomeNode = "h" + (i + 1) });
        tc.Set("rail.gap", gap);
        set?.Invoke(tc);
        var clock = new SimClock(1);
        var team = ResourceBuild.BuildTeam(tc, clock, new List<TaskExecutor>(), new ModelSpace { Network = net });
        foreach (var m in team.Members) m.Start();
        team.Start();
        return (clock, team, net);
    }

    static string P(double x) => "x" + x.ToString(CultureInfo.InvariantCulture);

    // A job: go to `pick`, work `work`, go to `drop`, work `work`; counted in `done` when it ends.
    static ResourceRequest Job(ResourceDispatcher team, string pick, string drop, double work, List<(TaskExecutor m, double end)> done,
                               ListQuery who = null)
    {
        var r = new ResourceRequest(null, TaskType.Transport, (req, got) =>
        {
            var task = new TaskSequence(TaskType.Transport, null, "job " + pick + "→" + drop)
                .Travel(pick).Delay(work).Travel(drop).Delay(work);
            var m = got[0];
            task.Completed += t => done.Add((m, m.GetSimClock().GetSimulationTime()));
            m.Execute(task);
        }, new ResourceRequirement(1, who)) { Location = pick, DropLocation = drop };
        team.Request(r);
        return r;
    }

    // ── rails ────────────────────────────────────────────────────────────

    // Two cranes on 0–400 m, 30 m apart at least; 300 jobs between random points every 4 s (more than they can do: their
    // queues cross all the time). Sampled every 0.5 s.
    static void TestTwoCranesNeverPass()
    {
        var (clock, team, net) = Rail(new double[] { 20, 300 }, 30);
        var rail = team.Rail;
        var rnd = new Random(11);
        var done = new List<(TaskExecutor m, double end)>();
        for (int i = 0; i < 300; i++)
        {
            string a = P(5 * rnd.Next(0, 81)), b = P(5 * rnd.Next(0, 81));
            Schedule(clock, 4 * i, () => Job(team, a, b, 3, done));
        }
        var watch = new Watch(clock, rail, net, team.Members, 0.5, 200000) { Done = () => done.Count == 300 };
        clock.ScheduleEvent(watch, 0);
        clock.AdvanceClock(200000);
        Check(done.Count == 300, $"every job done ({done.Count} of 300)");
        Check(watch.Violations == 0, $"never closer than the gap nor holding overlapping stretches ({watch.Violations} of {watch.Samples} samples)");
        Check(watch.MinClearance >= 30 - 1e-6, $"smallest clearance {watch.MinClearance:0.###} ≥ 30");
        Check(rail.Order[0].Name == "C1" && rail.Order[1].Name == "C2", "the rail order stays C1, C2");
        Check(rail.Waits > 0 && rail.Yields > 0, $"moves waited ({rail.Waits}) and members gave way ({rail.Yields})");
        Check(team.Members.All(m => m.CurrentState != ResourceStates.ZONE_WAIT && m.CurrentTask == null), "no member left waiting");
        Check(team.Members.All(m => m.GetTimeInState(ResourceStates.ZONE_WAIT) > 0), "both waited for the rail at some point");
        Check(team.Members.Sum(m => m.TasksDone) == 300, "give-way moves are not tasks");
    }

    // A ship of 23 bays (12.5 m from z 60) × 6 rows (2.5 m from x −40), Lifo stacks of 3, lanes from a grid with their own
    // points; six quay cranes on a rail along z (gap 30 m: the portal and a margin), each over 4 bays (zones overlapping one
    // bay each side), a platform (I/O node) at each crane's zone centre on the quay (x 20). Loads come for each crane with a
    // target bay of its zone; the cranes put them away (platform → lane), then everything is retrieved (lane → platform).
    static void TestSixQuayCranesOnOneShip()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 1e6 };
        c.Network = new NetworkConfig();
        double Bay(int b) => 60 + 12.5 * (b - 1);
        int[] first = { 1, 5, 9, 13, 17, 21 }, last = { 4, 8, 12, 16, 20, 23 };
        var centres = new double[6];
        for (int k = 0; k < 6; k++)
        {
            centres[k] = (Bay(first[k]) + Bay(last[k])) / 2;
            c.Network.Nodes.Add(NetworkNodeConfig.Of("io" + (k + 1), 20, 0, centres[k]));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("home" + (k + 1), 20, 0, centres[k] - 2));
        }
        var sts = new ResourceTeamConfig { Id = "STS", Name = "STS", Travel = TravelKind.Axes, AxisSpeed = new double[] { 3.67, 2.25, 0.75 } };
        for (int k = 0; k < 6; k++)
            sts.Members.Add(new ResourceMemberConfig
            {
                Name = "STS" + (k + 1), HomeNode = "home" + (k + 1), LoadTime = 20, UnloadTime = 20,
                ZoneFrom = Bay(Math.Max(1, first[k] - 1)) - 6.25, ZoneTo = Bay(Math.Min(23, last[k] + 1)) + 6.25,
            });
        sts.Set("rail.axis", "Z");
        sts.Set("rail.gap", 30);
        c.ResourceTeams.Add(sts);

        var ship = new ElementConfig("ship", "StorageSystem", "ship");
        var ss = ship.SettingsAs<StorageSystemSettings>();
        ss.LaneGrids = new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings { Pattern = "B{z:2}R{x:2}", X = -40, Z = 60, CountX = 6, CountZ = 23, PitchX = 2.5, PitchZ = 12.5,
                                          Capacity = 3, Access = AccessDiscipline.Lifo },
        };
        ss.IoNodes = Enumerable.Range(1, 6).Select(k => StorageIoNodeSettings.Of("io" + k, k.ToString(CultureInfo.InvariantCulture))).ToList();
        ship.Set("lanePoints", true);
        ship.Set("ioSideLabel", "crane");
        ship.Set("location", "io1");
        ship.Set("transportBy.team", "STS");
        ship.Set("putAwayByTransport", true);
        ship.Set("inboundCapacity", 6);
        ship.Set("locationPolicy", "Score");
        ship.Set("placementScore", "-abs(lane.z - bayz) - lane.count");
        c.Elements.Add(ship);

        // 90 loads, 15 per crane, each for a bay of its crane's own zone
        var rnd = new Random(5);
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(),
                                                           ["crane"] = new List<string>(), ["bayz"] = new List<string>() };
        for (int i = 0; i < 90; i++)
        {
            int k = i % 6;
            int bay = rnd.Next(first[k], last[k] + 1);
            table["Time"].Add((i * 15).ToString(CultureInfo.InvariantCulture));
            table["Name"].Add("box");
            table["Q"].Add("1");
            table["crane"].Add((k + 1).ToString(CultureInfo.InvariantCulture));
            table["bayz"].Add(Bay(bay).ToString(CultureInfo.InvariantCulture));
        }
        var src = new ElementConfig("in", "Source", "in");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", table);
        c.Elements.Add(src);
        c.Connections.Add(new ConnectionConfig("in", "ship", "General"));

        var clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var storage = (StorageSystem)f.GetElement("ship");
        var team = f.Teams["STS"];
        var rail = team.Rail;
        f.StartModel();
        var net = f.Space.Network;
        int retrieved = 0;
        var watch = new Watch(clock, rail, net, team.Members, 1, 1e6) { Done = () => retrieved == 90 };
        clock.ScheduleEvent(watch, 0);
        Check(storage.Lanes.Count == 138 && storage.Lanes.All(l => l.NodeId == "lane:ship:" + l.LaneId), "138 lanes, each on its own point");
        Check(rail.Order.Select(m => m.Name).SequenceEqual(new[] { "STS1", "STS2", "STS3", "STS4", "STS5", "STS6" }), "rail order by position");

        clock.AdvanceClock(40000);
        Check(storage.TotalPutaways == 90, $"every load put away ({storage.TotalPutaways} of 90)");
        bool inZone = true;
        foreach (var rec in storage.StoredItems)
        {
            int k = int.Parse(rec.Item.GetLabelText("crane"), CultureInfo.InvariantCulture) - 1;
            double z = storage.GetLane(rec.LaneId).Coordinate.Z;
            if (z < Bay(first[k]) - 1e-6 || z > Bay(last[k]) + 1e-6) inZone = false;
        }
        Check(inZone, "each load in a bay of its own crane's zone");

        // each crane empties its zone, the load at a lane's face first, one retrieval after the other (a retrieval that
        // cannot start yet is asked again a little later)
        var left = new int[6];
        foreach (var rec in storage.StoredItems) left[int.Parse(rec.Item.GetLabelText("crane"), CultureInfo.InvariantCulture) - 1]++;
        void Next(int k)
        {
            if (left[k] == 0) return;
            var q = ListQuery.All.Where("crane", ListOp.Equal, (double)(k + 1)).OrderBy("depth");
            if (storage.RequestRetrieval(q, it => { retrieved++; left[k]--; Next(k); })) return;
            Schedule(clock, clock.GetSimulationTime() + 30, () => Next(k));
        }
        for (int k = 0; k < 6; k++) Next(k);
        clock.AdvanceClock(200000);
        Check(retrieved == 90, $"every load retrieved to its crane's platform ({retrieved} of 90)");
        Check(watch.Violations == 0, $"never overlapping ({watch.Violations} of {watch.Samples} samples)");
        Check(watch.MinClearance >= 30 - 1e-6, $"smallest clearance {watch.MinClearance:0.###} ≥ 30");
        Check(rail.Waits > 0, $"neighbours at their zones' edges waited for each other ({rail.Waits} waits, {rail.Yields} give-ways)");
        Check(team.Members.All(m => m.CurrentTask == null), "every crane free at the end");
    }

    // Six cranes on a rail 0–600 m (gap 25) with every job in the middle third: each move crosses others' stretches.
    static (int done, double last, int waits, int yields, int violations) CrossingRun(int seed)
    {
        var (clock, team, net) = Rail(new double[] { 20, 60, 100, 500, 540, 580 }, 25, t => { t.Set("rail.from", 0); t.Set("rail.to", 600); }, 0, 600);
        var rnd = new Random(seed);
        var done = new List<(TaskExecutor m, double end)>();
        for (int i = 0; i < 400; i++)
        {
            string a = P(5 * rnd.Next(26, 95)), b = P(5 * rnd.Next(26, 95));   // 130–470 m: room for every member at any target
            Schedule(clock, 2 * i, () => Job(team, a, b, 2, done));
        }
        var watch = new Watch(clock, team.Rail, net, team.Members, 0.5, 1e6) { Done = () => done.Count == 400 };
        clock.ScheduleEvent(watch, 0);
        clock.AdvanceClock(1e6);
        if (done.Count < 400) Console.WriteLine($"   stalled: {team.Rail.Describe()}");
        Check(team.Members.All(m => m.CurrentTask == null && m.CurrentState != ResourceStates.ZONE_WAIT), "no member left on a task or waiting");
        return (done.Count, done.Count > 0 ? done.Max(d => d.end) : 0, team.Rail.Waits, team.Rail.Yields, watch.Violations);
    }

    static void TestNoStallUnderCrossingWork()
    {
        for (int seed = 1; seed <= 30; seed++)
        {
            var r = CrossingRun(seed);
            Check(r.done == 400, $"seed {seed}: every job done ({r.done} of 400)");
            Check(r.violations == 0, $"seed {seed}: never closer than the gap ({r.violations})");
            Check(r.waits > 0 && r.yields > 0, $"seed {seed}: waits {r.waits}, give-ways {r.yields}");
        }
        var a = CrossingRun(23);
        var b = CrossingRun(23);
        Check(a.Equals(b), $"same run twice ({a} / {b})");
    }

    // A at 0, B at 50 (free), gap 20; A's job to 80: B drives aside to 100 (50 s, not a task), then A goes (80 s).
    static void TestFreeMemberGivesWay()
    {
        var (clock, team, _) = Rail(new double[] { 0, 50 }, 20);
        var A = team.Members[0]; var B = team.Members[1];
        var done = new List<(TaskExecutor m, double end)>();
        Job(team, P(80), P(80), 0, done, ListQuery.All.Where("name", ListOp.Equal, "C1"));
        Check(A.CurrentState == ResourceStates.ZONE_WAIT, $"A waits for its stretch ({A.CurrentState})");
        Check(B.CurrentState == ResourceStates.TRAVELING_EMPTY && !B.IsAvailable, "B drives aside, not free meanwhile");
        clock.AdvanceClock(400);
        Check(done.Count == 1 && done[0].m == A, "A's job done");
        if (done.Count == 1) Near(done[0].end, 130, "A arrives after B cleared the stretch (50 + 80)");
        Near(team.Rail.Coordinate(B.Location), 100, "B stands aside at 80 + the gap");
        Check(B.Location.StartsWith("rail:Cranes:C2:", StringComparison.Ordinal), $"on one of its give-way points ({B.Location})");
        Near(A.GetTimeInState(ResourceStates.ZONE_WAIT), 50, "A's ZONE_WAIT");
        Check(B.TasksDone == 0 && B.IsAvailable, "the drive aside is not a task; B is free again");
        Check(team.Rail.Yields == 1 && team.Rail.Waits == 1, $"one give-way, one wait ({team.Rail.Yields}, {team.Rail.Waits})");
    }

    // B works at 50 until 100; A's job to 80 (t 0) waits for it. A job for B arrives at 50. When B is free (100) it first
    // drives aside for A (to 100, at 150), A goes (arrives 230); B's new job (to 60) waits until A is out of its way.
    static void TestOlderMoveGoesFirst()
    {
        var (clock, team, _) = Rail(new double[] { 0, 50 }, 20);
        var A = team.Members[0]; var B = team.Members[1];
        var done = new List<(TaskExecutor m, double end)>();
        var byB = ListQuery.All.Where("name", ListOp.Equal, "C2");
        Job(team, P(50), P(50), 100, done, byB);   // B: work at its place 0–100 (both Delays: 100 + 100 → free at 200)
        Job(team, P(80), P(80), 0, done, ListQuery.All.Where("name", ListOp.Equal, "C1"));
        double bNewStart = double.NaN;
        Schedule(clock, 50, () =>
        {
            var r = new ResourceRequest(null, TaskType.Transport, (req, got) =>
            {
                var task = new TaskSequence(TaskType.Transport, null, "B again").Travel(P(60));
                got[0].TaskStarted += (m, t) => { };
                task.Completed += t => done.Add((got[0], clock.GetSimulationTime()));
                bNewStart = clock.GetSimulationTime();
                got[0].Execute(task);
            }, new ResourceRequirement(1, byB)) { Location = P(60) };
            team.Request(r);
        });
        Schedule(clock, 150, () => Check(A.CurrentState == ResourceStates.ZONE_WAIT, $"A still waits while B works ({A.CurrentState})"));
        clock.AdvanceClock(1000);
        var aEnd = done.Where(d => d.m == A).Select(d => d.end).FirstOrDefault();
        Near(aEnd, 200 + 50 + 80, "A goes once B, free at 200, drove aside to 100 (250) — arrives 330");
        Check(bNewStart >= 250 - 1e-9, $"B's new job is given only after it gave way ({bNewStart})");
        var bLast = done.Where(d => d.m == B).Select(d => d.end).LastOrDefault();
        Check(bLast > aEnd, $"B reaches 60 only after A's move ended ({bLast} > {aEnd})");
    }

    // A at 0 waiting on a younger move of its own? — B at 100 waits for its job to 30 (blocked by A at work at 0–40);
    // C (older) needs B's place: B's own move does not clear it, B is sent aside first, then goes on its own move.
    static void TestWaitingMemberSentAside()
    {
        // A at 0 works until 40, B at 60; gap 20. B's job to 10 (t 1) waits for A. At 40 A asks for 0 → 50, which crosses
        // B's older waiting move: A waits, and B — older — sends it aside first, to 10 − 20 = −10; then B goes to 10.
        var (clock, team, _) = Rail(new double[] { 0, 60 }, 20);
        var A = team.Members[0]; var B = team.Members[1];
        var done = new List<(TaskExecutor m, double end)>();
        var task = new TaskSequence(TaskType.Transport, null, "A").Delay(40).Travel(P(50));
        double aEnd = double.NaN;
        task.Completed += t => aEnd = clock.GetSimulationTime();
        A.Execute(task);
        Schedule(clock, 1, () => Job(team, P(10), P(10), 0, done, ListQuery.All.Where("name", ListOp.Equal, "C2")));
        Schedule(clock, 30, () => Check(B.CurrentState == ResourceStates.ZONE_WAIT, $"B waits for A at work ({B.CurrentState})"));
        clock.AdvanceClock(1000);
        var bEnd = done.Where(d => d.m == B).Select(d => d.end).FirstOrDefault();
        // A at 40 asks 0→50, younger than B's wait: A is sent aside to −10 (10 s), B goes 60→10 (50 s): 100.
        Near(bEnd, 40 + 10 + 50, "B, the older move, goes once A was sent aside");
        // A then goes −10 → 50 once B is clear of it — B holds 10 until its job ends at 100: A needs B ≥ 70; B is free at
        // 100 and drives aside to 70 (60 s): A goes at 160, arrives 220.
        Near(aEnd, 100 + 60 + 60, "A's own move after it was sent aside and B gave way");
        Check(team.Rail.Yields >= 2, $"A sent aside while waiting, B gave way when free ({team.Rail.Yields})");

        // the waiting member's own move clears the stretch: it goes on it. A at 0 works until 40; B at 60 waits (t 1) for
        // a move to 10; at 40 A asks for 0 → −30, which already clears B's stretch: A just goes (30 s, at 70), then B.
        var (clock2, team2, _) = Rail(new double[] { 0, 60 }, 20);
        var A2 = team2.Members[0]; var B2 = team2.Members[1];
        var done2 = new List<(TaskExecutor m, double end)>();
        var task2 = new TaskSequence(TaskType.Transport, null, "A").Delay(40).Travel(P(-30));
        double a2End = double.NaN;
        task2.Completed += t => a2End = clock2.GetSimulationTime();
        A2.Execute(task2);
        Schedule(clock2, 1, () => Job(team2, P(10), P(10), 0, done2, ListQuery.All.Where("name", ListOp.Equal, "C2")));
        clock2.AdvanceClock(1000);
        Near(a2End, 70, "A goes on its own move, not aside first");
        Near(done2.Where(d => d.m == B2).Select(d => d.end).FirstOrDefault(), 70 + 50, "B goes once A is clear");
        Check(A2.Location == P(-30), $"A ends at its own target ({A2.Location})");
    }

    // A zone 0–100, B zone 100–200; A at 0 busy until 50, B at 150 free. A job at 60 → 80 (A's zone) waits for A.
    static void TestMembersServeTheirZone()
    {
        void Zones(ResourceTeamConfig t)
        {
            t.Members[0].ZoneFrom = 0; t.Members[0].ZoneTo = 100;
            t.Members[1].ZoneFrom = 100; t.Members[1].ZoneTo = 200;
        }
        foreach (bool byZone in new[] { true, false })
        {
            var (clock, team, _) = Rail(new double[] { 0, 150 }, 20, t => { Zones(t); t.Set("rail.assignByZone", byZone); });
            var A = team.Members[0]; var B = team.Members[1];
            var done = new List<(TaskExecutor m, double end)>();
            A.Execute(new TaskSequence(TaskType.Process, null, "busy").Delay(50));
            Job(team, P(60), P(80), 0, done);
            clock.AdvanceClock(1000);
            Check(done.Count == 1, "the job is done");
            if (byZone) Check(done.Count == 1 && done[0].m == A, "assignByZone: the job in A's zone waits for A (B is free but outside)");
            else Check(done.Count == 1 && done[0].m == B, "assignByZone off: the free B takes it");
            Check(team.Rail.ZoneOf(A) == (0, 100), "A's zone");
        }
        // a zone shift while the run goes on
        var (clock2, team2, _) = Rail(new double[] { 0, 150 }, 20, Zones);
        team2.Rail.SetZone(team2.Members[0], 0, 50);
        var done2 = new List<(TaskExecutor m, double end)>();
        Job(team2, P(60), P(80), 0, done2);
        clock2.AdvanceClock(1000);
        Check(done2.Count == 0, "after the shift no member's zone holds 60–80: the job waits");
        team2.Rail.SetZone(team2.Members[1], 50, 200);
        team2.Retry();
        clock2.AdvanceClock(2000);
        Check(done2.Count == 1 && done2[0].m == team2.Members[1], "B's widened zone takes it");
    }

    // Three members with zones 0–100, 100–200, 200–300 (homes 0, 150, 300), gap 40, rail 0–300. On: each starts inside its
    // zone, the gap apart in rail order, at a point that changes with the seed and repeats with it; its first move leaves from
    // there. Off: at its home, nothing drawn (the other streams of the model are not shifted).
    static void TestStartInZone()
    {
        void Zones(ResourceTeamConfig t)
        {
            for (int i = 0; i < 3; i++) { t.Members[i].ZoneFrom = 100 * i; t.Members[i].ZoneTo = 100 * (i + 1); }
            t.Set("rail.from", 0.0);
            t.Set("rail.to", 300.0);
        }
        double[] Starts(int seed, bool on)
        {
            var net = new TransportNetwork();
            for (int i = 0; i < 3; i++) net.AddNode("h" + (i + 1), new[] { 0.0, 150, 300 }[i], 0, 0);
            for (double x = 0; x <= 300; x += 5) net.AddNode(P(x), x, 0, 0);
            var tc = new ResourceTeamConfig { Id = "Cranes", Name = "Cranes", Travel = TravelKind.Axes, AxisSpeed = new double[] { 1, 0, 0 } };
            for (int i = 0; i < 3; i++) tc.Members.Add(new ResourceMemberConfig { Name = "C" + (i + 1), HomeNode = "h" + (i + 1) });
            tc.Set("rail.gap", 40.0);
            Zones(tc);
            tc.Set("rail.startInZone", on);
            var clock = new SimClock(seed);
            var team = ResourceBuild.BuildTeam(tc, clock, new List<TaskExecutor>(), new ModelSpace { Network = net });
            foreach (var m in team.Members) m.Start();
            team.Start();
            return team.Members.Select(m => team.Rail.Coordinate(m.Location)).ToArray();
        }
        bool spreadSeen = false;
        for (int seed = 1; seed <= 20; seed++)
        {
            var p = Starts(seed, true);
            for (int i = 0; i < 3; i++)
                Check(p[i] >= 100 * i - 1e-9 && p[i] <= 100 * (i + 1) + 1e-9, $"seed {seed}: C{i + 1} starts in its zone ({p[i]:0.###})");
            Check(p[1] - p[0] >= 40 - 1e-9 && p[2] - p[1] >= 40 - 1e-9, $"seed {seed}: the gap kept ({p[0]:0.#}, {p[1]:0.#}, {p[2]:0.#})");
            Check(Starts(seed, true).SequenceEqual(p), $"seed {seed}: the same start again");
            if (Math.Abs(p[1] - 150) > 1) spreadSeen = true;
        }
        Check(spreadSeen, "the middle member does not always start at its home");
        Check(!Starts(1, true).SequenceEqual(Starts(2, true)), "another seed, other start points");
        Check(Starts(1, false).SequenceEqual(new[] { 0.0, 150, 300 }), "off: every member at its home");
        // its first move leaves from the drawn point
        var (clock2, team2, _) = Rail(new double[] { 0, 150, 300 }, 40, t => { Zones(t); t.Set("rail.startInZone", true); }, 0, 300);
        var A = team2.Members[0];
        double start = team2.Rail.Coordinate(A.Location);
        var done = new List<(TaskExecutor m, double end)>();
        Job(team2, P(50), P(50), 0, done);
        clock2.AdvanceClock(1000);
        Check(done.Count == 1, "the job is done");
        Check(done.Count == 1 && Math.Abs(done[0].end - Math.Abs(50 - start)) < 1e-6, $"its travel from the start point ({start:0.###}) took {(done.Count == 1 ? done[0].end : -1):0.###}");
        // an open rail: a member without a zone keeps its home, and its zoned neighbour is drawn the gap clear of it
        for (int seed = 1; seed <= 20; seed++)
        {
            var net3 = new TransportNetwork();
            net3.AddNode("h1", 0, 0, 0); net3.AddNode("h2", 105, 0, 0);
            var tc3 = new ResourceTeamConfig { Id = "Cranes", Name = "Cranes", Travel = TravelKind.Axes, AxisSpeed = new double[] { 1, 0, 0 } };
            tc3.Members.Add(new ResourceMemberConfig { Name = "C1", HomeNode = "h1", ZoneFrom = 0, ZoneTo = 100 });
            tc3.Members.Add(new ResourceMemberConfig { Name = "C2", HomeNode = "h2" });
            tc3.Set("rail.gap", 20.0);
            tc3.Set("rail.startInZone", true);
            var team3 = ResourceBuild.BuildTeam(tc3, new SimClock(seed), new List<TaskExecutor>(), new ModelSpace { Network = net3 });
            foreach (var m in team3.Members) m.Start();
            string error = null;
            try { team3.Start(); } catch (InvalidOperationException ex) { error = ex.Message; }
            double c1 = error == null ? team3.Rail.Coordinate(team3.Members[0].Location) : double.NaN;
            Check(error == null && c1 <= 85 + 1e-9 && team3.Members[1].Location == "h2",
                  $"seed {seed}: C2 at its home, C1 the gap clear of it ({c1:0.###}{(error != null ? ", " + error : "")})");
        }
        // a zone that leaves no room after its left neighbour and the gap fails
        bool threw = false;
        try { Rail(new double[] { 0, 150, 300 }, 40, t => { Zones(t); t.Members[1].ZoneFrom = 10; t.Members[1].ZoneTo = 20; t.Set("rail.startInZone", true); }, 0, 300); }
        catch (InvalidOperationException ex) { threw = ex.Message.Contains("no room to start"); }
        Check(threw, "zones that leave a member no room with the gap fail, naming it");
    }

    // B waits for A (at work until 30); B is stopped 10–60: at 30 its move is not let go while stopped; it goes at 60.
    static void TestStopWhileWaiting()
    {
        var (clock, team, _) = Rail(new double[] { 0, 60 }, 20);
        var A = team.Members[0]; var B = team.Members[1];
        A.Execute(new TaskSequence(TaskType.Process, null, "busy").Delay(30));
        var done = new List<(TaskExecutor m, double end)>();
        Job(team, P(10), P(10), 0, done, ListQuery.All.Where("name", ListOp.Equal, "C2"));
        Check(B.CurrentState == ResourceStates.ZONE_WAIT, "B waits");
        StopToken token = null;
        Schedule(clock, 10, () => token = B.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 60, () => B.Resume(token));
        clock.AdvanceClock(1000);
        Check(done.Count == 1, "B's job done after the stop");
        // a stopped member's waiting move asks nothing of the others: at 60 A (free since 30) drives aside to −10 (10 s),
        // then B goes 60 → 10 (50 s): 120
        if (done.Count == 1) Near(done[0].end, 120, "B moves after its stop ends");
    }

    static void TestErrors()
    {
        string Error(Action a) { try { a(); return null; } catch (Exception e) { return e.Message; } }
        // a target that leaves no room for A on the left within the rail's ends
        var (clock, team, _) = Rail(new double[] { 0, 60 }, 30, t => { t.Set("rail.from", 0); t.Set("rail.to", 100); }, 0, 100);
        string err = Error(() => Job(team, P(10), P(10), 0, new List<(TaskExecutor, double)>(), ListQuery.All.Where("name", ListOp.Equal, "C2")));
        Check(err != null && err.Contains("cannot reach") && err.Contains("C2") && err.Contains("zone"), $"unreachable target fails naming it: {err}");
        err = Error(() => Rail(new double[] { 0, 10 }, 30));
        Check(err != null && err.Contains("closer than the rail's gap"), $"members starting closer than the gap fail: {err}");
        err = Error(() =>
        {
            var net = new TransportNetwork();
            net.AddNode("a", 0, 0, 0); net.AddNode("b", 50, 0, 0); net.AddTrack("a", "b");
            var tc = new ResourceTeamConfig { Id = "T", Travel = TravelKind.Network, HomeNode = "a" };
            tc.Members.Add(new ResourceMemberConfig());
            tc.Set("rail.gap", 5);
            ResourceBuild.BuildTeam(tc, new SimClock(1), new List<TaskExecutor>(), new ModelSpace { Network = net });
        });
        Check(err != null && err.Contains("rail") && err.Contains("Axes or Straight"), $"a rail on network travel fails: {err}");
        err = Error(() => Rail(new double[] { 0, 60 }, -1));
        Check(err != null && err.Contains("rail.gap"), $"a negative gap fails: {err}");
    }

    static void TestTeamKeys()
    {
        var (_, team, net) = Rail(new double[] { 0, 60 }, 20, t =>
        {
            t.Set("rail.axis", "X"); t.Set("rail.from", -10); t.Set("rail.to", 300); t.Set("rail.assignByZone", false);
            t.Set("members[1].zoneFrom", 50); t.Set("members[1].zoneTo", 250);
        });
        var rail = team.Rail;
        Check(rail != null && rail.Axis == RailAxis.X && rail.Gap == 20 && rail.From == -10 && rail.To == 300 && !rail.AssignByZone, "rail keys by path");
        Check(rail.ZoneOf(team.Members[1]) == (50, 250) && double.IsNaN(rail.ZoneOf(team.Members[0]).from), "zones: member 2's; member 1 the whole rail");
        Check(team.Members.All(m => m.Rail == rail), "every member on it");
        Check(net.GetNode("rail:Cranes:C1:a") != null && net.GetNode("rail:Cranes:C2:b") != null, "two give-way points per member");
        var tc = new ResourceTeamConfig { Id = "Cranes", Travel = TravelKind.Axes };
        Check(tc.Rail == null && !tc.Has("rail.gap"), "no rail by default");
        var plain = ResourceBuild.BuildTeam(new ResourceTeamConfig { Id = "P", Travel = TravelKind.Axes, HomeNode = "x0", Members = { new ResourceMemberConfig() } },
                                            new SimClock(1), new List<TaskExecutor>(), new ModelSpace { Network = net });
        Check(plain.Rail == null && plain.Members[0].Rail == null, "a team without a rail has none");
    }

    // ── lanes: level shuttles of one aisle on one rail ───────────────────

    // Members (x, y, level) on a rail along X; points every 5 m from −200 to 600 on each member's height ("x<m>y<m>"); axes
    // at speed 1 (x), instant y / z. With `lanes` the rail's laneKey is the members' `level` property.
    static (SimClock clock, ResourceDispatcher team) LevelRail((double x, double y, string level)[] at, double gap, bool lanes, int seed = 1)
    {
        var net = new TransportNetwork();
        for (int i = 0; i < at.Length; i++) net.AddNode("h" + (i + 1), at[i].x, at[i].y, 0);
        foreach (double y in at.Select(a => a.y).Distinct())
            for (double x = -200; x <= 600; x += 5) net.AddNode(Q(x, y), x, y, 0);
        var tc = new ResourceTeamConfig { Id = "Shuttles", Name = "Shuttles", Travel = TravelKind.Axes, AxisSpeed = new double[] { 1, 0, 0 } };
        for (int i = 0; i < at.Length; i++)
        {
            var mc = new ResourceMemberConfig { Name = "S" + (i + 1), HomeNode = "h" + (i + 1) };
            if (at[i].level != null) mc.Properties.Add("level = " + at[i].level);
            tc.Members.Add(mc);
        }
        tc.Set("rail.gap", gap);
        if (lanes) tc.Set("rail.laneKey", "level");
        var clock = new SimClock(seed);
        var team = ResourceBuild.BuildTeam(tc, clock, new List<TaskExecutor>(), new ModelSpace { Network = net });
        foreach (var m in team.Members) m.Start();
        team.Start();
        return (clock, team);
    }

    static string Q(double x, double y) => "x" + x.ToString(CultureInfo.InvariantCulture) + "y" + y.ToString(CultureInfo.InvariantCulture);

    static ListQuery Named(string name) => ListQuery.All.Where("name", ListOp.Equal, name);

    // S1 at 0 on level 1, S2 at 50 on level 2, gap 20: S1 drives to 100 and S2 to −50 at once; they cross without waiting.
    static void TestMembersOnDifferentLanesPass()
    {
        var (clock, team) = LevelRail(new[] { (0.0, 0.0, "1"), (50.0, 2.0, "2") }, 20, true);
        var S1 = team.Members[0]; var S2 = team.Members[1];
        var done = new List<(TaskExecutor m, double end)>();
        Job(team, Q(100, 0), Q(100, 0), 0, done, Named("S1"));
        Job(team, Q(-50, 2), Q(-50, 2), 0, done, Named("S2"));
        Check(S1.CurrentState != ResourceStates.ZONE_WAIT && S2.CurrentState != ResourceStates.ZONE_WAIT, "neither waits for the rail");
        clock.AdvanceClock(400);
        Check(done.Count == 2, $"both jobs done ({done.Count})");
        foreach (var d in done) Near(d.end, 100, $"{d.m.Name} drives its 100 m straight through");
        Near(team.Rail.Coordinate(S1.Location), 100, "S1 at 100");
        Near(team.Rail.Coordinate(S2.Location), -50, "S2 at −50: they passed each other");
        Check(team.Rail.Waits == 0 && team.Rail.Yields == 0, $"no wait, no give-way ({team.Rail.Waits}, {team.Rail.Yields})");
        Check(team.Rail.LaneOf(S1) == "1" && team.Rail.LaneOf(S2) == "2", "each member's lane is its level");
        Check(S1.GetTimeInState(ResourceStates.ZONE_WAIT) == 0 && S2.GetTimeInState(ResourceStates.ZONE_WAIT) == 0, "no ZONE_WAIT");
    }

    // S1 at 0 and S2 at 50 on level 1, S3 at 60 on level 2 (closer than the gap to S2, on another lane: allowed), gap 20.
    // S1's job to 100: S2 (free) drives aside to 120 (70 s), then S1 goes (100 s); S3 stays where it is.
    static void TestMembersOnOneLaneKeepOrder()
    {
        var (clock, team) = LevelRail(new[] { (0.0, 0.0, "1"), (50.0, 0.0, "1"), (60.0, 2.0, "2") }, 20, true);
        var S1 = team.Members[0]; var S2 = team.Members[1]; var S3 = team.Members[2];
        var done = new List<(TaskExecutor m, double end)>();
        Job(team, Q(100, 0), Q(100, 0), 0, done, Named("S1"));
        Check(S1.CurrentState == ResourceStates.ZONE_WAIT, $"S1 waits for its stretch ({S1.CurrentState})");
        clock.AdvanceClock(400);
        Check(done.Count == 1 && done[0].m == S1, "S1's job done");
        if (done.Count == 1) Near(done[0].end, 170, "S1 arrives after S2 cleared the stretch (70 + 100)");
        Near(team.Rail.Coordinate(S2.Location), 120, "S2 aside at 100 + the gap: still after S1");
        Check(S3.Location == "h3", $"S3, on another level, is not pushed ({S3.Location})");
        Check(team.Rail.Yields == 1 && team.Rail.Waits == 1, $"one give-way, one wait ({team.Rail.Yields}, {team.Rail.Waits})");
    }

    // The same two members as in the passing test without rail.laneKey: one track, S2 gives way to S1 as before.
    static void TestNoLaneKeyKeepsOneTrack()
    {
        var (clock, team) = LevelRail(new[] { (0.0, 0.0, "1"), (50.0, 2.0, "2") }, 20, false);
        var S1 = team.Members[0]; var S2 = team.Members[1];
        var done = new List<(TaskExecutor m, double end)>();
        Job(team, Q(100, 0), Q(100, 0), 0, done, Named("S1"));
        clock.AdvanceClock(400);
        Check(done.Count == 1, "S1's job done");
        if (done.Count == 1) Near(done[0].end, 170, "S1 waits for S2 to drive aside (70 + 100)");
        Near(team.Rail.Coordinate(S2.Location), 120, "S2 pushed ahead of S1");
        Check(team.Rail.Yields == 1 && team.Rail.LaneOf(S1) == null, $"one give-way, no lanes ({team.Rail.Yields})");
        Check(new ResourceTeamConfig().Get<string>("rail.laneKey") == null, "laneKey empty by default");
    }

    // Two levels of two shuttles each on 0–400 m, gap 30; 200 random jobs a level, one every 4 s. Sampled every 0.5 s:
    // within a lane the members keep their order and the gap, held stretches never overlap; across lanes anything goes.
    static void TestLanesUnderRandomWork()
    {
        var (clock, team) = LevelRail(new[] { (20.0, 0.0, "1"), (300.0, 0.0, "1"), (40.0, 2.0, "2"), (280.0, 2.0, "2") }, 30, true);
        var rail = team.Rail;
        var rnd = new Random(7);
        var done = new List<(TaskExecutor m, double end)>();
        int jobs = 0;
        for (int i = 0; i < 200; i++)
            foreach (double y in new[] { 0.0, 2.0 })
            {
                string a = Q(5 * rnd.Next(0, 81), y), b = Q(5 * rnd.Next(0, 81), y);
                var level = ListQuery.All.Where("level", ListOp.Equal, y == 0 ? 1.0 : 2.0);
                Schedule(clock, 4 * i, () => Job(team, a, b, 3, done, level));
                jobs++;
            }
        int violations = 0, samples = 0;
        bool crossed = false;
        var pairs = new[] { (team.Members[0], team.Members[1]), (team.Members[2], team.Members[3]) };
        void Sample()
        {
            samples++;
            foreach (var (lo, hi) in pairs)
            {
                var (_, hiPrev) = rail.HoldOf(lo);
                var (loNext, _) = rail.HoldOf(hi);
                if (hiPrev + rail.Gap > loNext + 1e-6) violations++;
            }
            if (rail.HoldOf(team.Members[0]).hi > rail.HoldOf(team.Members[3]).lo) crossed = true;
            if (done.Count < jobs && clock.GetSimulationTime() + 0.5 <= 200000) Schedule(clock, clock.GetSimulationTime() + 0.5, Sample);
        }
        Schedule(clock, 0, Sample);
        clock.AdvanceClock(200000);
        Check(done.Count == jobs, $"every job done ({done.Count} of {jobs})");
        Check(violations == 0, $"within each lane never closer than the gap nor overlapping ({violations} of {samples} samples)");
        Check(crossed, "a level-1 shuttle went past a level-2 shuttle at some point");
        Check(rail.Waits > 0 && rail.Yields > 0, $"members of one lane waited ({rail.Waits}) and gave way ({rail.Yields})");
        Check(team.Members.All(m => m.CurrentState != ResourceStates.ZONE_WAIT && m.CurrentTask == null), "no member left waiting");

        string err = null;
        try { LevelRail(new[] { (0.0, 0.0, "1"), (50.0, 2.0, (string)null) }, 20, true); }
        catch (Exception e) { err = e.Message; }
        Check(err != null && err.Contains("rail.laneKey") && err.Contains("S2"), $"a member without the lane property fails naming it: {err}");
    }

    // ── lane grids and lane points ───────────────────────────────────────

    static void TestLaneGrids()
    {
        var lanes = LaneGrid.Expand(new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings { Pattern = "B{z:2}R{x}", X = 10, Y = 2, Z = 100, CountX = 3, CountZ = 2, PitchX = 2.5, PitchZ = 12.5,
                                          Capacity = 4, Access = AccessDiscipline.Lifo },
        }, "S");
        Check(lanes.Select(l => l.LaneId).SequenceEqual(new[] { "B01R1", "B01R2", "B01R3", "B02R1", "B02R2", "B02R3" }), "ids row by row, padded");
        Check(lanes[5].Coordinate.X == 15 && lanes[5].Coordinate.Z == 112.5 && lanes[5].Coordinate.Y == 2, "position of the last lane");
        Check(lanes.All(l => l.Capacity == 4 && l.AccessDiscipline == AccessDiscipline.Lifo && l.NodeId == null), "capacity and access");
        var turned = LaneGrid.Expand(new List<StorageLaneGridSettings>
        {
            new StorageLaneGridSettings { X = 0, Z = 0, CountX = 2, CountZ = 1, PitchX = 10, Yaw = 90 },
        }, "S");
        Check(turned[1].LaneId == "2_1", "default pattern {x}_{z}");
        Near(turned[1].Coordinate.X, 0, "yaw 90: the grid's x runs along the model's −Z (x)", 1e-9);
        Near(turned[1].Coordinate.Z, -10, "yaw 90: (z)", 1e-9);
        string Error(StorageLaneGridSettings g, StorageLaneGridSettings g2 = null)
        {
            try { LaneGrid.Expand(g2 == null ? new List<StorageLaneGridSettings> { g } : new List<StorageLaneGridSettings> { g, g2 }, "S"); return null; }
            catch (FormatException e) { return e.Message; }
        }
        string err = Error(new StorageLaneGridSettings { Pattern = "R{x}", CountX = 2, CountZ = 3 });
        Check(err != null && err.Contains("laneGrids[0]") && err.Contains("{z}"), $"a pattern without {{z}} for several rows fails: {err}");
        err = Error(new StorageLaneGridSettings { CountX = 0 });
        Check(err != null && err.Contains("countX"), $"a count under 1 fails: {err}");
        err = Error(new StorageLaneGridSettings { Pattern = "A{x}", CountX = 2 }, new StorageLaneGridSettings { Pattern = "A{x}", CountX = 1 });
        Check(err != null && err.Contains("'A1'") && err.Contains("laneGrids[1]"), $"an id given twice fails: {err}");
        err = Error(new StorageLaneGridSettings { Pattern = "A{x:w}", CountX = 2 });
        Check(err != null && err.Contains("{x:w}"), $"a bad width fails: {err}");
    }

    // A storage at io (0, 0, 0) with a grid of 2 lanes at x 10 / 20, z 30; an axes crane (x 1 m/s, z 1 m/s, together) at io
    // puts away the load that arrives at 0: with lane points it travels to the lane (load 1 + 20 s to (10, 0, 30) or so…).
    static (StorageSystem storage, HeadlessModelFactory f, double placed) LanePointModel(bool points)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000 };
        c.Network = new NetworkConfig();
        c.Network.Nodes.Add(NetworkNodeConfig.Of("io", 0, 0, 0));
        var crane = new ResourceTeamConfig { Id = "Crane", Name = "Crane", Travel = TravelKind.Axes, HomeNode = "io", AxisSpeed = new double[] { 1, 1, 1 } };
        crane.Members.Add(new ResourceMemberConfig { LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(crane);
        var s = new ElementConfig("wh", "StorageSystem", "wh");
        s.SettingsAs<StorageSystemSettings>().LaneGrids = new List<StorageLaneGridSettings>
            { new StorageLaneGridSettings { Pattern = "L{x}", X = 10, Z = 30, CountX = 2, PitchX = 10, Capacity = 1 } };
        s.Set("lanePoints", points);
        s.Set("location", "io");
        s.Set("transportBy.team", "Crane");
        s.Set("putAwayByTransport", true);
        s.Set("locationPolicy", "FirstAvailable");
        c.Elements.Add(s);
        var src = new ElementConfig("in", "Source", "in");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "A" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(src);
        c.Connections.Add(new ConnectionConfig("in", "wh", "General"));
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        f.StartModel();
        clock.AdvanceClock(1000);
        var storage = (StorageSystem)f.GetElement("wh");
        double placed = storage.StoredItems.Select(r => r.StoredTime).FirstOrDefault();
        return (storage, f, placed);
    }

    static void TestLanePoints()
    {
        var (storage, f, placed) = LanePointModel(true);
        var lane = storage.GetLane("L1");
        Check(lane.NodeId == "lane:wh:L1", $"the lane's own point ({lane.NodeId})");
        var node = f.Space.Network.GetNode("lane:wh:L1");
        Check(node != null && node.X == 10 && node.Z == 30, "at the lane's position");
        Check(storage.TotalPutaways == 1, "put away");
        // load 1, travel io → (10, 0, 30): max(10, 30) = 30 s, unload 1 → placed at 32
        Near(placed, 32, "the crane went to the lane");
        var (plain, f2, placed2) = LanePointModel(false);
        Check(plain.GetLane("L1").NodeId == null && f2.Space.Network.GetNode("lane:wh:L1") == null, "without lane points: no node");
        Near(placed2, 2, "without lane points the move stays at the storage's location (load + unload)");
    }
}
