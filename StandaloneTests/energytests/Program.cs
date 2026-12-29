// Standalone tests of energy on team members: the battery (use by distance and by time, charging), the charging policy
// (charge under a threshold after a task, at a free charger, one member each), opportunity charging and parking while
// staying available, the team keys and their errors, the results, and that a team without an energy group runs as before.
// Run: dotnet run  (from StandaloneTests/energytests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Transport;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("Battery: idle and busy use by time, distance use at a move's end, exact time-weighted mean, warm-up", TestBatteryIntegration);
        Run("Charging: under chargeBelow after a task it drives to the charger and charges to chargeTo; no task starts under it", TestChargesWhenItShould);
        Run("Charging: a battery never goes below zero (a member that runs flat works on, warned once)", TestNeverBelowZero);
        Run("Opportunity charge: a free member charges and yields to a request at once, on the way or at the charger", TestOpportunityChargeYields);
        Run("Opportunity charge: under releaseAbove it is not free until its charge reaches it", TestOpportunityChargeYieldsOnlyAboveRelease);
        Run("Chargers: one member per charger; the others wait in line, then charge one after the other", TestChargersExclusive);
        Run("Chargers: a member with no way to any is said, once", TestChargerOutOfReach);
        Run("Park when idle: a free member drives to the nearest free parking node and stays available on the way", TestParkWhenIdle);
        Run("Yielding: a member taken on its way is where its move ends when the requester plans the task", TestTakenMemberIsWhereItsMoveEnds);
        Run("Yielding: a request for two members takes one off its charge and the other free one, the freed charger goes to neither", TestTwoMembersOneYielding);
        Run("Yielding: a stop ends an opportunity charge at once; back from it, under chargeBelow, it charges first", TestStopsAndOwnWork);
        Run("Stopped meanwhile: charged to its level all the same, home once it runs, the free charger to another, urgent work served", TestStoppedMeanwhile);
        Run("Under its threshold after the walk home, it charges before it is free", TestChargeAfterTheWalkHome);
        Run("Opportunity charge: after the walk home too; never a charge of no time (opportunityBelow = chargeTo)", TestOpportunityAfterHomeAndNoEmptyCharge);
        Run("Two free members and one charger away from their parking: once charged they stay parked", TestChargersAndParking);
        Run("A charged member that gets no work tops up again when standing has used its charge", TestStandingTopsUpAgain);
        Run("Traffic with node reservation: a charging member holds its charger node; an idle one is driven past", TestChargingMemberHoldsChargerNode);
        Run("Determinism: the same seed gives the same run with energy, charges and opportunity charges", TestDeterministic);
        Run("Defaults: a team without energy (or with an energy group that never charges) gives the results of before", TestDefaultsReproduceOldResults);
        Run("Results: a member's charge_avg, charge_min, charges, energy_used; its team's charge_avg, charging_avg, charges", TestResults);
        Run("Team keys: energy.* and parkWhenIdle by path, per-hour rates converted, catalog and logic declared, errors name the team", TestTeamKeys);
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

    // Nodes on a line at the given x, consecutive ones joined by two-way tracks.
    static TransportNetwork Line(params (string id, double x)[] nodes)
    {
        var net = new TransportNetwork();
        for (int i = 0; i < nodes.Length; i++)
        {
            net.AddNode(nodes[i].id, nodes[i].x, 0, 0);
            if (i > 0) net.AddTrack(nodes[i - 1].id, nodes[i].id, nodes[i].x - nodes[i - 1].x, true, TrackType.TravelPath);
        }
        return net;
    }

    static TaskExecutor Robot(SimClock clock, string name, string home, ITravelModel travel, EnergyPolicy policy, double initial,
                              double perMetre = 0.1, double chargePerSecond = 1)
        => new TaskExecutor(name, clock, ResourceMode.Spatial)
        {
            HomeNode = home, TravelModel = travel, Energy = policy,
            Battery = new Battery(clock, 100, name)
            {
                Initial = initial, UsePerDistanceEmpty = perMetre, UsePerDistanceLoaded = 2 * perMetre, ChargePerTime = chargePerSecond,
            },
        };

    // A pick-up at `pick` and a delivery at `drop`: empty to the pick-up, load, loaded to the drop, unload (1 each).
    static ResourceRequest Move(SimClock clock, string pick, string drop)
        => new ResourceRequest(null, TaskType.Transport, (q, g) =>
        {
            var item = new Item(clock.GetSimulationTime());
            g[0].Execute(new TaskSequence(TaskType.Transport).Travel(pick).Load(item, () => 1).Travel(drop).Unload(item, () => 1));
        }) { Location = pick };

    static ResourceDispatcher Team(SimClock clock, params TaskExecutor[] members)
    {
        var d = new ResourceDispatcher("T", clock);
        foreach (var m in members) { d.Add(m); m.Start(); }
        d.Start();
        return d;
    }

    static RunResults RunModel(SimulationConfig c, double until, out HeadlessModelFactory model, int seed = 7)
    {
        var clock = new SimClock(seed);
        model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.StartModel();
        clock.AdvanceClock(until);
        return RunResults.Capture(model, "energy");
    }

    // The traffic reference model's fleet with batteries that need charging during the run.
    static SimulationConfig FleetWithEnergy()
    {
        var c = SimuLean.Testing.ReferenceModels.ResourceAgvTraffic();
        var t = c.ResourceTeams[0];
        t.Set("energy.capacity", 100);
        t.Set("energy.usePerDistanceEmpty", 0.05);
        t.Set("energy.usePerDistanceLoaded", 0.1);
        t.Set("energy.usePerHourBusy", 20);
        t.Set("energy.usePerHourIdle", 5);
        t.Set("energy.chargeRate", 600);
        t.Set("energy.chargeBelow", 0.3);
        t.Set("energy.chargeTo", 0.85);
        t.Set("energy.opportunityBelow", 0.6);
        t.Set("energy.releaseAbove", 0.35);
        t.Energy.Chargers = new List<string> { "A", "B" };
        return c;
    }

    // the energy statistics of a member or a team, and the share of time charging
    static readonly string[] EnergyNames = { "charge_avg", "charge_min", "charges", "energy_used", "charging_avg", "state:CHARGING" };
    static bool IsEnergy(string metric) => EnergyNames.Contains(metric);

    // ── battery ──────────────────────────────────────────────────────────

    static void TestBatteryIntegration()
    {
        var clock = new SimClock(1);
        var r = new TaskExecutor("R", clock) { Battery = new Battery(clock, 100, "R") { UsePerTimeIdle = 0.5, UsePerTimeBusy = 1 } };
        r.Start();
        Near(r.Battery.Fraction, 1, "full at the start");
        Schedule(clock, 0, () => r.Execute(new TaskSequence(TaskType.Process).Process(10)));
        Schedule(clock, 5, () => Near(r.Battery.Level, 95, "busy: 1 per time unit, read between state changes"));
        clock.AdvanceClock(30);
        Near(r.Battery.Level, 80, "10 busy (−10) then 20 idle (−10)");
        Near(r.Battery.AverageFraction, (95 * 10 + 85 * 20) / 30.0 / 100, "time-weighted mean, linear between state changes");
        Near(r.Battery.MinFraction, 0.8, "the lowest charge");
        Near(r.Battery.EnergyUsed, 20, "energy used");
        r.ResetStatistics();   // a warm-up
        clock.AdvanceClock(40);
        Near(r.Battery.AverageFraction, 0.775, "after the warm-up: the mean from it (80 → 75)");
        Near(r.Battery.MinFraction, 0.75, "the lowest since the warm-up");
        Near(r.Battery.EnergyUsed, 5, "energy used since the warm-up");
        Check(r.Battery.Charges == 0 && r.GetStateRatio(ResourceStates.CHARGING) == 0, "no charge without a policy");

        // distance: drawn at the move's end, loaded at its own rate
        var c2 = new SimClock(1);
        var net = Line(("A", 0), ("B", 10));
        var v = Robot(c2, "V", "A", new NetworkTravel(net, 1), null, 1, perMetre: 0.5);
        v.Start();
        var item = new Item(0);
        Schedule(c2, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Load(item, () => 0).Travel("B").Unload(item, () => 0).Travel("A")));
        Schedule(c2, 5, () => Near(v.Battery.Level, 100, "the move's distance is taken when it ends"));
        c2.AdvanceClock(30);
        Near(v.Battery.Level, 100 - 10 * 1.0 - 10 * 0.5, "10 m loaded at 1 + 10 m empty at 0.5");
        Near(v.Battery.EnergyUsed, 15, "energy used by driving");
    }

    // ── charging ─────────────────────────────────────────────────────────

    static void TestChargesWhenItShould()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.3, ChargeTo = 0.9 };
        var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
        var d = Team(clock, r);
        var chargeStarts = new List<(double fraction, string at)>();
        var chargeEnds = new List<double>();
        var taskStarts = new List<double>();
        r.StateChanged += (e, old, s) =>
        {
            if (s == ResourceStates.CHARGING) chargeStarts.Add((r.Battery.Fraction, r.Location));
            if (old == ResourceStates.CHARGING) chargeEnds.Add(r.Battery.Fraction);
        };
        r.TaskStarted += (ex, t) => { if (t.Type == TaskType.Transport) taskStarts.Add(r.Battery.Fraction); };
        for (int k = 0; k < 20; k++) Schedule(clock, 30 * k, () => d.Request(Move(clock, "P", "D")));
        clock.AdvanceClock(3000);
        Check(chargeStarts.Count >= 2, $"it charged ({chargeStarts.Count} times)");
        Check(chargeStarts.All(c => c.at == "CH"), "always at the charger");
        Check(chargeStarts.All(c => c.fraction < 0.3 + 1e-9), "only under chargeBelow: " + string.Join(", ", chargeStarts.Select(c => c.fraction.ToString("0.###"))));
        Check(chargeEnds.Count == chargeStarts.Count && chargeEnds.All(f => Math.Abs(f - 0.9) < 1e-9), "each charge ends at chargeTo");
        Check(taskStarts.Count == 20 && taskStarts.All(f => f >= 0.3 - 1e-9), $"every task done ({taskStarts.Count}), none started under chargeBelow");
        Check(r.Battery.Charges == chargeStarts.Count, $"charges counted ({r.Battery.Charges})");
        Check(r.Battery.MinFraction > 0, $"never flat (min {r.Battery.MinFraction:0.###})");
        double charging = r.GetStateRatio(ResourceStates.CHARGING);
        Check(charging > 0 && r.Utilization <= 1 - charging + 1e-9, "charging is a state of its own, not utilisation");
        Check(r.TasksDone == 20, $"charges are not tasks ({r.TasksDone})");
    }

    static void TestNeverBelowZero()
    {
        var clock = new SimClock(1);
        var net = Line(("P", 0), ("D", 50));
        var policy = new EnergyPolicy() { ChargeBelow = 0, ChargeTo = 0.9 };   // it never charges
        var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.3, perMetre: 0.2);
        var d = Team(clock, r);
        for (int k = 0; k < 5; k++) Schedule(clock, 120 * k, () => d.Request(Move(clock, "P", "D")));
        clock.AdvanceClock(700);
        Check(r.TasksDone == 5, "it went on working");
        Near(r.Battery.Level, 0, "at zero, not below");
        Near(r.Battery.MinFraction, 0, "its lowest charge is zero");
        Near(r.Battery.EnergyUsed, 30, "only the energy it had was used");
        Check(clock.Context.ModelWarnings.Count(w => w.Contains("ran flat")) == 1, "one warning");
    }

    static void TestOpportunityChargeYields()
    {
        // at the charger: a request takes it at once; the charge stops, the charger is free again
        {
            var clock = new SimClock(1);
            var net = Line(("CH", 0), ("P", 10), ("D", 60));
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.3 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));   // ends at D at 52 with 0.40
            Schedule(clock, 120, () =>
            {
                Check(r.CurrentState == ResourceStates.CHARGING && r.Location == "CH", "charging at the charger (arrived at 112)");
                Check(r.IsAvailable && SimuLean.Results.TeamMetrics.TryRead(d, SimuLean.Results.TeamMetrics.Free, 120, out double free) && free == 1,
                      "free while it charges");
                Check(policy.Chargers.HolderOf("CH") == r, "it holds the charger");
            });
            ResourceRequest second = null;
            Schedule(clock, 130, () => second = d.Request(Move(clock, "P", "D")));
            Schedule(clock, 130, () =>
            {
                Check(second.State == RequestState.Assigned && second.AssignTime == 130, "the request takes it at once");
                Check(!r.IsCharging && policy.Chargers.HolderOf("CH") == null, "the charge ended, the charger is free");
                Near(r.Battery.Fraction, 0.34 + 0.18, "the charge reached so far (0.34 at 112, + 18)", 1e-9);
            });
            clock.AdvanceClock(400);
            Check(r.Battery.Charges == 2, $"the opportunity charge counted, then another after the second task ({r.Battery.Charges})");
            Check(r.TasksDone == 2, "both tasks done");
        }
        // on the way to the charger: the move ends at the next node of its route, the task starts there
        {
            var clock = new SimClock(1);
            var net = Line(("CH", 0), ("P", 10), ("D", 60));
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.3 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));
            ResourceRequest second = null;
            Schedule(clock, 80, () => second = d.Request(Move(clock, "P", "D")));
            double loadedAt = double.NaN;
            r.StateChanged += (e, old, s) => { if (s == ResourceStates.LOADING && double.IsNaN(loadedAt) && clock.GetSimulationTime() > 80) loadedAt = clock.GetSimulationTime(); };
            clock.AdvanceClock(400);
            Check(second != null && second.AssignTime == 80, "served at once, on its way to the charger");
            Near(loadedAt, 102, "it reached P (the next node of its route) at 102 and loads there");
            Check(r.Battery.Charges >= 0 && r.TasksDone == 2, "both tasks done");
        }
    }

    static void TestOpportunityChargeYieldsOnlyAboveRelease()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.15, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.3 };
        var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.35);
        var d = Team(clock, r);
        Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));   // 0.25 at D at 52; 0.19 at the charger at 112
        Schedule(clock, 60, () => Check(!r.IsAvailable && r.IsCharging, "on its way to charge, under releaseAbove: not free"));
        ResourceRequest second = null;
        Schedule(clock, 115, () => second = d.Request(Move(clock, "P", "D")));
        Schedule(clock, 116, () => Check(second.State == RequestState.Pending, "the request waits while the charge is under releaseAbove"));
        clock.AdvanceClock(400);
        Near(second.AssignTime, 112 + 11, "served when the charge reached 0.3 (0.19 + 11 at 1 per time unit)", 1e-6);
    }

    // a charger behind a one-way track that no member can come back over: the member waits for ever, and it is said, once
    static void TestChargerOutOfReach()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P1", 10), ("P2", 20));
        net.AddNode("P3", 30, 0, 0); net.AddNode("P4", 40, 0, 0);
        net.AddTrack("P2", "P3", 10, false); net.AddTrack("P3", "P4", 10, true);
        var travel = new NetworkTravel(net, 1);
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.3, ChargeTo = 0.9 };
        var rs = new[] { Robot(clock, "R1", "P3", travel, policy, 0.25), Robot(clock, "R2", "P4", travel, policy, 0.25), Robot(clock, "R3", "P2", travel, policy, 0.25) };
        Team(clock, rs);
        foreach (var r in rs) { var m = r; Schedule(clock, 0, () => m.Execute(new TaskSequence(TaskType.Other).Delay(1))); }
        clock.AdvanceClock(600);
        var said = clock.Context.ModelWarnings.Where(w => w.Contains("no way")).ToList();
        Check(said.Count == 1 && said[0].Contains("'R1'") && said[0].Contains("'P3'") && said[0].Contains("CH"), "said once: " + string.Join(" | ", said));
        Check(rs[2].Battery.Charges == 1 && rs[0].Battery.Charges == 0, "the one with a way charges");
        clock.Context.ClearWarnings();
        foreach (var r in rs) r.Start();
        foreach (var r in rs) { var m = r; Schedule(clock, 0, () => m.Execute(new TaskSequence(TaskType.Other).Delay(1))); }
        clock.AdvanceClock(1200);
        Check(clock.Context.ModelWarnings.Count(w => w.Contains("no way")) == 1, "and in the next run again: " + string.Join(" | ", clock.Context.ModelWarnings));
    }

    static void TestChargersExclusive()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P1", 10), ("P2", 20), ("P3", 30));
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.3, ChargeTo = 0.9 };
        var travel = new NetworkTravel(net, 1);
        var rs = new[] { Robot(clock, "R1", "P1", travel, policy, 0.25), Robot(clock, "R2", "P2", travel, policy, 0.25), Robot(clock, "R3", "P3", travel, policy, 0.25) };
        var d = Team(clock, rs);
        int charging = 0, most = 0;
        foreach (var r in rs)
            r.StateChanged += (e, old, s) =>
            {
                if (s == ResourceStates.CHARGING) most = Math.Max(most, ++charging);
                if (old == ResourceStates.CHARGING) charging--;
            };
        foreach (var r in rs) { var m = r; Schedule(clock, 0, () => m.Execute(new TaskSequence(TaskType.Other).Delay(1))); }
        Schedule(clock, 2, () =>
        {
            Check(policy.Waiting == 2 && rs.Count(r => r.IsCharging) == 3, $"one has the charger, two wait in line ({policy.Waiting})");
            Check(rs.All(r => !r.IsAvailable), "a member waiting to charge is not free");
            Check(policy.Chargers.HolderOf("CH") == rs[0], "the first in line takes it");
        });
        clock.AdvanceClock(600);
        Check(most == 1, $"never two on the charger ({most})");
        Check(rs.All(r => r.Battery.Charges == 1 && Math.Abs(r.Battery.Fraction - 0.9) < 1e-9), "all three charged to chargeTo");
        Check(policy.Waiting == 0 && policy.Chargers.HolderOf("CH") == null, "the line is empty and the charger free");
        Check(rs.All(r => r.IsAvailable), "all free again");
    }

    static void TestParkWhenIdle()
    {
        var net = Line(("K1", 0), ("A", 10), ("D", 50), ("K2", 70));
        // nothing asked: it parks at the nearest free node and stays there, free
        {
            var clock = new SimClock(1);
            var r = new TaskExecutor("R", clock, ResourceMode.Spatial)
            { HomeNode = "A", TravelModel = new NetworkTravel(net, 1), Parking = new ParkingPool(new[] { "K1", "K2" }), ParkWhenIdle = true };
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "A", "D")));   // at D at 42
            Schedule(clock, 50, () => Check(r.IsAvailable && r.CurrentTask != null && r.CurrentState == ResourceStates.TRAVELING_EMPTY,
                                            "driving to parking, free"));
            Schedule(clock, 70, () =>
            {
                Check(r.Location == "K2" && r.CurrentTask == null && r.IsAvailable, "parked at K2, the nearest free node");
                Check(r.Parking.NodeOf(r) == "K2", "it holds K2");
            });
            ResourceRequest second = null;
            Schedule(clock, 80, () => second = d.Request(Move(clock, "A", "D")));
            Schedule(clock, 80, () => Check(second.AssignTime == 80 && r.Parking.NodeOf(r) == null, "a task takes it from parking; the node is free"));
            clock.AdvanceClock(300);
            Check(r.TasksDone == 2 && r.Location == "K2", "both tasks done, parked again");
        }
        // a request on the way: taken at once (a straight leg with no node in between ends where it was going)
        {
            var clock = new SimClock(1);
            var r = new TaskExecutor("R", clock, ResourceMode.Spatial)
            { HomeNode = "A", TravelModel = new NetworkTravel(net, 1), Parking = new ParkingPool(new[] { "K1", "K2" }), ParkWhenIdle = true };
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "A", "D")));
            ResourceRequest second = null;
            Schedule(clock, 50, () => second = d.Request(Move(clock, "A", "D")));
            double loadedAt = double.NaN;
            r.StateChanged += (e, old, s) => { if (s == ResourceStates.LOADING && clock.GetSimulationTime() > 50 && double.IsNaN(loadedAt)) loadedAt = clock.GetSimulationTime(); };
            clock.AdvanceClock(300);
            Check(second.AssignTime == 50, "served at once on its way to parking");
            Near(loadedAt, 62 + 60, "it reached K2 at 62, then drove to A (60)");
            Check(r.Utilization < 1 && r.TasksDone == 2, "both tasks done");
        }
        // off by default: it waits where its task ended
        {
            var clock = new SimClock(1);
            var r = new TaskExecutor("R", clock, ResourceMode.Spatial)
            { HomeNode = "A", TravelModel = new NetworkTravel(net, 1), Parking = new ParkingPool(new[] { "K1", "K2" }) };
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "A", "D")));
            clock.AdvanceClock(200);
            Check(r.Location == "D", "without parkWhenIdle it stays where its task ended");
        }
    }

    // A request that records where its member is when it gets it (what a station's job reads to decide whether it walks).
    static ResourceRequest Where(Action<string> at)
        => new ResourceRequest(null, TaskType.Process, (q, g) => { at(g[0].Location); g[0].Execute(new TaskSequence(TaskType.Process).Process(1)); });

    static void TestTakenMemberIsWhereItsMoveEnds()
    {
        var net = Line(("K1", 0), ("A", 10), ("D", 50), ("K2", 70));
        // a leg with no node in between (D → K2): the move ends at its end
        {
            var clock = new SimClock(1);
            var r = new TaskExecutor("R", clock, ResourceMode.Spatial)
            { HomeNode = "A", TravelModel = new NetworkTravel(net, 1), Parking = new ParkingPool(new[] { "K1", "K2" }), ParkWhenIdle = true };
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "A", "D")));   // at D at 42, then to K2
            string at = null;
            Schedule(clock, 50, () => d.Request(Where(l => at = l)));
            clock.AdvanceClock(200);
            Check(at == "K2", $"planned from where its move ends, K2 ({at})");
        }
        // a route through A (D → A → K1): the move ends at A
        {
            var clock = new SimClock(1);
            var r = new TaskExecutor("R", clock, ResourceMode.Spatial)
            { HomeNode = "A", TravelModel = new NetworkTravel(net, 1), Parking = new ParkingPool(new[] { "K1" }), ParkWhenIdle = true };
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "A", "D")));   // at D at 42, then to K1 by A
            string at = null;
            double processAt = double.NaN;
            r.StateChanged += (e, old, s) => { if (s == ElementState.PROCESSING) processAt = clock.GetSimulationTime(); };
            Schedule(clock, 45, () => d.Request(Where(l => at = l)));
            clock.AdvanceClock(200);
            Check(at == "A", $"planned from the next node of its route, A ({at})");
            Near(processAt, 82, "the task starts once it is there (42 + 40)");
        }
    }

    static void TestTwoMembersOneYielding()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P1", 10), ("P2", 20));
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.1, ChargeTo = 0.9, OpportunityBelow = 0.5, ReleaseAbove = 0.3 };
        var travel = new NetworkTravel(net, 1);
        var a = Robot(clock, "A", "P1", travel, policy, 0.4);
        var b = Robot(clock, "B", "P2", travel, policy, 0.25);
        var d = Team(clock, a, b);
        Schedule(clock, 0, () => a.Execute(new TaskSequence(TaskType.Other).Delay(1)));   // then an opportunity charge (yields)
        Schedule(clock, 0, () => b.Execute(new TaskSequence(TaskType.Other).Delay(2)));   // free, low, the charger taken
        Schedule(clock, 5, () =>
        {
            Check(a.IsCharging && a.IsAvailable && !b.IsCharging && b.IsAvailable, "A charges and yields, B is free");
            d.Request(new ResourceRequest(null, TaskType.Process, (q, g) =>
            {
                foreach (var m in g) m.Execute(new TaskSequence(TaskType.Process).Process(10));
            }, new ResourceRequirement(2)));
        });
        Schedule(clock, 12, () =>
        {
            // A was on its way to the charger: its move ended there (11), then the work
            Check(a.CurrentState == ElementState.PROCESSING && b.CurrentState == ElementState.PROCESSING, "both work for the request");
            Check(policy.Chargers.HolderOf("CH") == null, "the charger is free (not given to B while it was being served)");
        });
        clock.AdvanceClock(400);
        Check(a.TasksDone == 2 && b.TasksDone == 2, "every task done");
    }

    static void TestStopsAndOwnWork()
    {
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        // an AfterCurrent stop (a break) ends an opportunity charge at once
        {
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.3 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));   // charging from 112
            StopToken brk = null;
            Schedule(clock, 120, () => brk = r.Stop(new StopRequest(ElementState.Of("BREAK"), StopMode.AfterCurrent)));
            Schedule(clock, 120, () =>
            {
                Check(r.CurrentState == ElementState.Of("BREAK") && !r.IsCharging, "the break shows at once, the charge ended");
                Check(policy.Chargers.HolderOf("CH") == null, "the charger is free during the break");
            });
            Schedule(clock, 150, () => r.Resume(brk));
            Schedule(clock, 150, () => Check(r.IsCharging && r.Location == "CH", "back from the break it charges again (still under opportunityBelow)"));
            clock.AdvanceClock(400);
            Check(Math.Abs(r.Battery.Fraction - 0.9) < 1e-9, "charged to chargeTo in the end");
        }
        // back from a stop under chargeBelow: it charges before it is free
        {
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.3, ChargeTo = 0.9 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.35);
            r.Battery.UsePerTimeIdle = 0.01;   // 0.1 over the 1000-unit stop: under chargeBelow when it is back
            var d = Team(clock, r);
            StopToken brk = null;
            Schedule(clock, 0, () => brk = r.Stop(new StopRequest(ElementState.Of("BREAK"), StopMode.Immediate)));
            Schedule(clock, 1000, () => r.Resume(brk));
            ResourceRequest req = null;
            Schedule(clock, 1000, () => req = d.Request(Move(clock, "P", "D")));
            Schedule(clock, 1001, () => Check(r.IsCharging && req.State == RequestState.Pending, "it went to charge; the request waits"));
            clock.AdvanceClock(1300);
            Check(req.State == RequestState.Assigned && r.Battery.Charges == 1, "served after the charge");
        }
    }

    static void TestOpportunityAfterHomeAndNoEmptyCharge()
    {
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        {
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.3 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            r.ReturnHome = true;
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));   // at D at 52, home at P at 102
            clock.AdvanceClock(400);
            Check(r.Battery.Charges == 1, $"an opportunity charge after the walk home ({r.Battery.Charges})");
        }
        {
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 1, OpportunityBelow = 1, ReleaseAbove = 0.3 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            var d = Team(clock, r);
            for (int k = 0; k < 4; k++) Schedule(clock, 200 * k, () => d.Request(Move(clock, "P", "D")));
            clock.AdvanceClock(1000);
            Check(r.TasksDone == 4 && Math.Abs(r.Battery.Fraction - 1) < 1e-9, "full, every task done, no endless charge of no time");
        }
    }

    // the drive from the charger to the parking takes more than what is over the threshold: with nothing to do they would
    // take turns at the charger for ever
    static void TestChargersAndParking()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P1", 40), ("P2", 50));
        var travel = new NetworkTravel(net, 1);
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.1, ChargeTo = 0.9, OpportunityBelow = 0.8 };
        var a = Robot(clock, "A", "P1", travel, policy, 0.85, 0.4);
        var b = Robot(clock, "B", "P2", travel, policy, 0.85, 0.4);
        var d = Team(clock, a, b);
        var parking = new ParkingPool(new[] { "P1", "P2" });
        foreach (var m in new[] { a, b }) { m.ParkWhenIdle = true; m.Parking = parking; }
        Schedule(clock, 0, () => { d.Request(Move(clock, "P1", "P2")); d.Request(Move(clock, "P2", "P1")); });
        clock.AdvanceClock(20000);
        Check(a.Battery.Charges == 1 && b.Battery.Charges == 1, $"each charged once ({a.Battery.Charges}, {b.Battery.Charges})");
        Check(clock.ForegroundEventCount == 0 && a.CurrentTask == null && b.CurrentTask == null, "and nothing goes on");
        d.Request(Move(clock, "P1", "P2"));
        clock.AdvanceClock(40000);
        Check(a.Battery.Charges + b.Battery.Charges == 3, "after a job it tops up again");
    }

    // charged and given no work: standing uses its charge too, and that it does recover when the charger is free
    static void TestStandingTopsUpAgain()
    {
        var clock = new SimClock(1);
        var net = Line(("CH", 0), ("P1", 5), ("P2", 6));
        var travel = new NetworkTravel(net, 1);
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.2, ChargeTo = 0.9, OpportunityBelow = 0.6 };
        var a = Robot(clock, "A", "P1", travel, policy, 0.5, 0.1);
        var b = Robot(clock, "B", "P2", travel, policy, 0.5, 0.1);
        a.Battery.UsePerTimeIdle = b.Battery.UsePerTimeIdle = 0.01;
        b.Battery.UsePerTimeBusy = 0.05;
        var parking = new ParkingPool(new[] { "P1", "P2" });
        foreach (var m in new[] { a, b }) { m.ParkWhenIdle = true; m.Parking = parking; }
        var d = Team(clock, a, b);
        void Work(TaskExecutor who, double time) => d.Request(new ResourceRequest(null, TaskType.Process,
            (q, g) => g[0].Execute(new TaskSequence(TaskType.Process).Travel("P2").Work(() => time, ElementState.PROCESSING)),
            new List<ResourceRequirement> { new ResourceRequirement(1, new SimuLean.Collections.ListQuery().Where(e => e.Value == who)) }));
        Work(a, 1);
        double least = 1;
        for (int k = 1; k <= 30; k++)
        {
            Work(b, 600);
            clock.AdvanceClock(k * 1000);
            least = Math.Min(least, a.Battery.Fraction);
        }
        Check(least > 0.4 && a.Battery.Charges > 5, $"A never runs down (least {least:0.00}, {a.Battery.Charges} charges)");
    }

    static void TestChargingMemberHoldsChargerNode()
    {
        var clock = new SimClock(1);
        var net = Line(("A", 0), ("CH", 10), ("B", 20));
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.3, ChargeTo = 0.9 };
        var r1 = Robot(clock, "R1", "A", model, policy, 0.2, perMetre: 0);
        var r2 = new TaskExecutor("R2", clock, ResourceMode.Spatial) { HomeNode = "B", TravelModel = model };
        traffic.AddMember(r1); traffic.AddMember(r2);
        traffic.Reset();
        r1.Start(); r2.Start();
        double arrived = double.NaN;
        Schedule(clock, 0, () => r1.Execute(new TaskSequence(TaskType.Other).Delay(1)));   // then charges: at CH at 11, to 0.9 at 81
        Schedule(clock, 5, () => r2.Execute(new TaskSequence(TaskType.Transport).Travel("A").Callback(() => arrived = clock.GetSimulationTime())));
        Schedule(clock, 40, () =>
        {
            Check(r1.CurrentState == ResourceStates.CHARGING && traffic.NodeOccupancy("CH") == 1, "charging, it holds its charger node");
            Check(r2.CurrentState == ResourceStates.TRAFFIC_WAIT, "the other waits: the charger node is taken by a member at work");
        });
        clock.AdvanceClock(200);
        Near(arrived, 81 + 20, "it went on once the charge ended (driven past the idle member)");
        Check(traffic.IdlePasses == 1, $"one idle pass ({traffic.IdlePasses})");
    }

    // ── runs ─────────────────────────────────────────────────────────────

    static void TestDeterministic()
    {
        var a = RunModel(FleetWithEnergy(), 3000, out var ma);
        var b = RunModel(FleetWithEnergy(), 3000, out _);
        string Dump(RunResults r) => string.Join("\n", r.Objects.Select(o => o.Scope + "/" + o.Id + ": " +
                                     string.Join(",", o.Metrics.Select(kv => kv.Key + "=" + kv.Value.ToString("R")))));
        Check(Dump(a) == Dump(b), "two runs with the same seed give the same results");
        int charges = ma.Executors.Sum(x => x.Battery.Charges);
        Check(charges > 0, $"the members charged ({charges})");
        Check(ma.Executors.All(x => x.Battery.MinFraction > 0), "none ran flat");
        var c = RunModel(FleetWithEnergy(), 3000, out _, seed: 8);
        Check(Dump(a) != Dump(c), "another seed, another run");
    }

    static void TestDefaultsReproduceOldResults()
    {
        var plain = RunModel(SimuLean.Testing.ReferenceModels.ResourceFleetNearest(), 3000, out var pm);
        var neutral = SimuLean.Testing.ReferenceModels.ResourceFleetNearest();
        var t = neutral.ResourceTeams[0];
        t.Set("energy.capacity", 100);   // no use, never under a threshold: the energy machinery must not change a thing
        t.Set("energy.chargeBelow", 0);
        t.Energy.Chargers = new List<string> { "D" };
        var withEnergy = RunModel(neutral, 3000, out var em);
        Check(pm.Executors.All(x => x.Battery == null), "no energy group, no battery");
        Check(plain.Objects.All(o => o.Metrics.All(kv => !IsEnergy(kv.Key))), "no energy statistics without an energy group");
        int compared = 0, differ = 0;
        foreach (var o in plain.Objects)
        {
            var e = withEnergy.Find(o.Scope, o.Id);
            if (e == null) { differ++; Console.WriteLine($"  missing {o.Scope} {o.Id}"); continue; }
            foreach (var kv in o.Metrics)
            {
                compared++;
                if (!e.TryGet(kv.Key, out double v) || v != kv.Value) { differ++; Console.WriteLine($"  {o.Scope} {o.Id} {kv.Key}: {kv.Value} vs {v}"); }
            }
            if (e.Metrics.Any(kv => !IsEnergy(kv.Key) && !o.TryGet(kv.Key, out _))) differ++;
        }
        Check(compared > 20 && differ == 0, $"every statistic the same ({compared} compared, {differ} differ)");
        Check(em.Executors.All(x => x.Battery != null && x.Battery.Charges == 0 && x.Battery.Fraction == 1), "the batteries stayed full");
    }

    static void TestResults()
    {
        Check(ResultMetrics.Energy.Concat(ResultMetrics.TeamEnergy).All(EnergyNames.Contains), "the names these tests know are the results' names");
        var r = RunModel(FleetWithEnergy(), 3000, out var model);
        var team = r.Find(ResultScope.Team, "fleet");
        double sumCharging = 0, sumAvg = 0, sumCharges = 0;
        foreach (var ex in model.Executors)
        {
            var o = r.Find(ResultScope.Resource, ex.Name);
            Near(o[ResultMetrics.ChargeAvg], ex.Battery.AverageFraction, ex.Name + " charge_avg = its battery's mean");
            Near(o[ResultMetrics.ChargeMin], ex.Battery.MinFraction, ex.Name + " charge_min");
            Near(o[ResultMetrics.Charges], ex.Battery.Charges, ex.Name + " charges");
            Near(o[ResultMetrics.EnergyUsed], ex.Battery.EnergyUsed, ex.Name + " energy_used");
            Check(o[ResultMetrics.ChargeAvg] > 0 && o[ResultMetrics.ChargeAvg] <= 1, ex.Name + " charge_avg is a fraction");
            Check(o.TryGet(ResultMetrics.State("CHARGING"), out double share) && share > 0, ex.Name + " state:CHARGING from its tracker");
            sumCharging += ex.GetStateRatio(ResourceStates.CHARGING);
            sumAvg += ex.Battery.AverageFraction;
            sumCharges += ex.Battery.Charges;
        }
        int n = model.Executors.Count;
        Near(team[ResultMetrics.ChargeAvg], sumAvg / n, "team charge_avg = the members' mean", 1e-12);
        Near(team[ResultMetrics.ChargingAvg], sumCharging, "team charging_avg = members charging at once on average", 1e-12);
        Near(team[ResultMetrics.Charges], sumCharges, "team charges = the members' sum");
        Check(TeamMetrics.TryRead(model.Teams["fleet"], ResultMetrics.ChargingAvg, 3000, out _), "team('fleet', 'charging_avg') reads it");
        Check(SimuLean.Optimization.MetricCatalog.TeamMetricStatistics.Contains(ResultMetrics.ChargingAvg), "a study metric of a team");
        // a team without energy has none
        var plain = RunModel(SimuLean.Testing.ReferenceModels.ResourceAgvTraffic(), 500, out var pm);
        Check(!TeamMetrics.TryRead(pm.Teams["fleet"], ResultMetrics.ChargeAvg, 500, out _)
              && plain.Find(ResultScope.Resource, pm.Executors[0].Name).Metrics.All(kv => !IsEnergy(kv.Key)), "without energy: no energy statistics");
    }

    static void TestTeamKeys()
    {
        var space = new ModelSpace { Network = Line(("A", 0), ("B", 10), ("C", 20)) };
        ResourceDispatcher Build(ResourceTeamConfig tc, double secondsPerUnit = 1)
        {
            var clock = new SimClock(1);
            clock.Context.Calendar = SimCalendar.Undated(secondsPerUnit);
            return SimuLean.Serialization.ResourceBuild.BuildTeam(tc, clock, new List<TaskExecutor>(), space);
        }
        ResourceTeamConfig Team(Action<ResourceTeamConfig> set)
        {
            var tc = new ResourceTeamConfig { Id = "Fleet", Travel = TravelKind.Network, HomeNode = "A" };
            tc.Members.Add(new ResourceMemberConfig());
            tc.Members.Add(new ResourceMemberConfig());
            set(tc);
            return tc;
        }
        var d = Build(Team(t => { }));
        Check(d.Members.All(m => m.Battery == null && m.Energy == null && !m.ParkWhenIdle), "no energy group: no battery, no policy");

        d = Build(Team(t =>
        {
            t.Set("energy.capacity", 1.4); t.Set("energy.usePerHourBusy", 36); t.Set("energy.usePerHourIdle", 3.6); t.Set("energy.chargeRate", 72);
            t.Set("energy.usePerDistanceEmpty", 0.01); t.Set("energy.usePerDistanceLoaded", 0.02); t.Set("energy.initial", 0.5);
            t.Set("energy.chargeBelow", 0.25); t.Set("energy.chargeTo", 0.85); t.Set("energy.opportunityBelow", 0.6); t.Set("energy.releaseAbove", 0.35);
            t.Energy.Chargers = new List<string> { "C", "B" };
        }), 60);
        var m0 = d.Members[0];
        Check(m0.Battery != null && m0.Battery.Capacity == 1.4 && m0.Battery.Initial == 0.5, "capacity and initial charge");
        Near(m0.Battery.UsePerTimeBusy, 36 * 60 / 3600.0, "per hour of model time: 60 s per time unit");
        Near(m0.Battery.UsePerTimeIdle, 3.6 * 60 / 3600.0, "idle use converted");
        Near(m0.Battery.ChargePerTime, 72 * 60 / 3600.0, "charge rate converted");
        Check(m0.Battery.UsePerDistanceEmpty == 0.01 && m0.Battery.UsePerDistanceLoaded == 0.02, "use per distance as given");
        Check(ReferenceEquals(m0.Energy, d.Members[1].Energy), "one policy for the team");
        Check(m0.Energy.ChargeBelow == 0.25 && m0.Energy.ChargeTo == 0.85 && m0.Energy.OpportunityBelow == 0.6 && m0.Energy.ReleaseAbove == 0.35, "thresholds");
        Check(string.Join(",", m0.Energy.Chargers.Nodes) == "C,B", "chargers in their order");

        d = Build(Team(t => { t.ParkingNodes = new List<string> { "B", "C" }; t.Set("parkWhenIdle", true); }));
        Check(d.Members.All(m => m.ParkWhenIdle && m.Parking != null), "parkWhenIdle by its path");

        string Error(Action<ResourceTeamConfig> set)
        {
            try { Build(Team(set)); return null; }
            catch (Exception e) { return e.Message; }
        }
        string err = Error(t => t.Set("energy.capacity", 0));
        Check(err != null && err.Contains("Fleet") && err.Contains("energy.capacity"), $"capacity 0 fails: {err}");
        err = Error(t => t.Set("energy.chargeRate", 0));
        Check(err != null && err.Contains("energy.chargeRate"), $"no charge rate fails: {err}");
        err = Error(t => { t.Set("energy.chargeBelow", 0.5); t.Set("energy.chargeTo", 0.4); });
        Check(err != null && err.Contains("chargeTo"), $"a charge ending under where it starts fails: {err}");
        err = Error(t => { t.Set("energy.opportunityBelow", 0.95); });
        Check(err != null && err.Contains("opportunityBelow"), $"an opportunity threshold above chargeTo fails: {err}");
        err = Error(t => { t.Set("energy.opportunityBelow", 0.5); t.Set("energy.releaseAbove", 0.95); });
        Check(err != null && err.Contains("releaseAbove"), $"an opportunity charge that never yields fails: {err}");
        err = Error(t => { t.Energy = new EnergySettings { Initial = 1.5 }; });
        Check(err != null && err.Contains("initial"), $"a fraction above 1 fails: {err}");
        err = Error(t => { t.Energy = new EnergySettings { Chargers = new List<string> { "Z" } }; });
        Check(err != null && err.Contains("'Z'") && err.Contains("energy.chargers"), $"a charger that is not a location fails: {err}");
        err = Error(t => t.ParkWhenIdle = true);
        Check(err != null && err.Contains("parkWhenIdle") && err.Contains("parkingNodes"), $"parkWhenIdle without parking nodes fails: {err}");
        err = Error(t => t.Set("energy.chargeBelw", 0.3));
        Check(err != null, "an unknown key fails when written");

        // the catalog and the logic viewer: every key decided; JSON keeps the group
        var schema = SimuLean.Optimization.ParameterSchema.Of(typeof(ResourceTeamConfig));
        Check(SimuLean.Optimization.ParameterSchema.Undecided(typeof(ResourceTeamConfig)).Count == 0, "no team key undecided");
        Check(schema.Find("energy.chargers") != null, "the chargers are structural");
        var keys = SimuLean.Optimization.ModelParameterCatalog.ForTeam(FleetWithEnergy().ResourceTeams[0]).Select(p => p.Key).ToList();
        Check(keys.Contains("energy.chargeBelow") && keys.Contains("energy.capacity") && keys.Contains("energy.usePerHourBusy") && keys.Contains("parkWhenIdle"),
              "the team's parameters offer the energy keys and parkWhenIdle: " + string.Join(", ", keys.Where(k => k.StartsWith("energy") || k.StartsWith("park"))));
        Check(SimuLean.Logic.ModelLogic.Undeclared(typeof(EnergySettings)).Count == 0 && SimuLean.Logic.ModelLogic.Undeclared(typeof(ResourceTeamConfig)).Count == 0,
              "every key that looks like a decision declares its site");
        var config = FleetWithEnergy();
        var back = ConfigJson.Deserialize(ConfigJson.Serialize(config));
        var tb = back.ResourceTeams[0];
        Check(tb.Energy != null && tb.Energy.ChargeBelow == 0.3 && tb.Energy.ChargeRate == 600 && string.Join(",", tb.Energy.Chargers) == "A,B",
              "the energy group survives JSON");
    }

    static void TestStoppedMeanwhile()
    {
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        void Pause(SimClock clock, TaskExecutor r, double from, double to, StopMode mode = StopMode.Immediate)
        {
            StopToken token = null;
            Schedule(clock, from, () => token = r.Stop(new StopRequest(ElementState.Of("BREAK"), mode)));
            Schedule(clock, to, () => r.Resume(token));
        }
        {
            // 0.5 at P: the job leaves 0.4 at D (t = 52), 0.34 at the charger (112); charging 0.01 a unit, stopped 120-220 using 0.001 a unit
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.45, ChargeTo = 0.9 };
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);
            r.Battery.UsePerTimeIdle = 0.1; r.Battery.UsePerTimeBusy = 0;
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));
            Pause(clock, r, 120, 220);
            double free = double.NaN, with = double.NaN;
            r.BecameAvailable += m => { if (double.IsNaN(free) && clock.GetSimulationTime() > 60) { free = clock.GetSimulationTime(); with = r.Battery.Fraction; } };
            clock.AdvanceClock(600);
            Near(with, 0.9, "charged to its level", 1e-9);
            Check(free > 268 && free < 280 && r.Battery.Charges == 1, $"what the stop took is charged too: free at {free}, {r.Battery.Charges} charge");
        }
        {
            // the break began when the job ended: home afterwards
            var clock = new SimClock(1);
            var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), null, 1);
            r.ReturnHome = true;
            var d = Team(clock, r);
            Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));
            Pause(clock, r, 20, 100, StopMode.AfterCurrent);
            Schedule(clock, 90, () => Check(r.Location == "D", "resting where it ended"));
            clock.AdvanceClock(151);
            Check(r.Location == "P" && r.CurrentState == ElementState.IDLE, $"home after the break: {r.Location}");
        }
        {
            // R1 charges at the only charger and is stopped: R2, free beside it, takes it
            var clock = new SimClock(1);
            var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.1, ChargeTo = 0.9, OpportunityBelow = 0.6, ReleaseAbove = 0.2 };
            var rs = new[] { Robot(clock, "R1", "P", new NetworkTravel(net, 1), policy, 0.5), Robot(clock, "R2", "P", new NetworkTravel(net, 1), policy, 0.5) };
            Team(clock, rs);
            foreach (var r in rs) { var m = r; Schedule(clock, 0, () => m.Execute(new TaskSequence(TaskType.Other).Delay(1))); }
            Pause(clock, rs[0], 15, 400, StopMode.AfterCurrent);
            Schedule(clock, 40, () => Check(rs[1].IsCharging, "the charger set free is offered at once"));
            clock.AdvanceClock(100);
        }
    }

    static void TestChargeAfterTheWalkHome()
    {
        var net = Line(("CH", 0), ("P", 10), ("D", 60));
        var clock = new SimClock(1);
        var policy = new EnergyPolicy(new[] { "CH" }) { ChargeBelow = 0.38, ChargeTo = 0.9 };
        var r = Robot(clock, "R", "P", new NetworkTravel(net, 1), policy, 0.5);   // 0.4 at D, 0.35 at home
        r.ReturnHome = true;
        var d = Team(clock, r);
        Schedule(clock, 0, () => d.Request(Move(clock, "P", "D")));
        ResourceRequest next = null;
        Schedule(clock, 90, () => next = d.Request(Move(clock, "P", "D")));
        Schedule(clock, 103, () => Check(r.Battery.Charges == 0 && next.State == RequestState.Pending, "on its way to the charger"));
        clock.AdvanceClock(400);
        Check(r.Battery.Charges >= 1 && next.State == RequestState.Assigned && next.AssignTime > 150, $"charged first: {next.AssignTime}");
    }
}
