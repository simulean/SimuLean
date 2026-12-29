// Moves that end before their end: work that comes in the very instant a vehicle sets off, more urgent work while it still
// drives to the node where its last move was cut, and what such a move counts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

static partial class Program
{
    static ElementConfig Add(SimulationConfig c, string name, string type, string location = null)
    {
        var e = new ElementConfig(name, type, name);
        if (type == "Queue") e.Set("capacity", 1000);
        if (location != null) e.Set("location", location);
        c.Elements.Add(e);
        return e;
    }

    // tracks both ways; the vehicles start at `home`; each load (its queue, place, time, priority) goes to the queue "end" at D
    static SimulationConfig Yard(bool traffic, string home, (string id, double x, double z)[] nodes, string tracks, params (string name, string at, double when, double priority)[] loads)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 9000, Network = new NetworkConfig() };
        foreach (var (id, x, z) in nodes) c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        foreach (string t in tracks.Split(' ')) c.Network.Tracks.Add(NetworkTrackConfig.Of(t.Split('-')[0], t.Split('-')[1], -1, true, TrackType.TravelPath));
        foreach (var (name, at, when, priority) in loads)
        {
            Arrival(c, "in " + name, when);
            var q = Add(c, name, "Queue", at);
            q.Set("transportBy.team", "Vans");
            q.Set("transportBy.priority", priority.ToString(CultureInfo.InvariantCulture));
            q.Set("transportBy.preemption", "Resume");
            c.Connections.Add(new ConnectionConfig("in " + name, name, "General"));
        }
        Add(c, "end", "Queue", "D");
        foreach (var l in loads) c.Connections.Add(new ConnectionConfig(l.name, "end", "General"));
        var team = new ResourceTeamConfig { Id = "Vans", Name = "Vans", Travel = TravelKind.Network, Speed = 1, Traffic = traffic, HomeNode = home };
        team.Members.Add(new ResourceMemberConfig { Name = "V" });
        c.ResourceTeams.Add(team);
        return c;
    }

    static void Arrival(SimulationConfig c, string name, params double[] when)
    {
        var s = Add(c, name, "Source");
        s.Set("mode", "Schedule");
        s.Set("arrivalsTable", new Dictionary<string, List<string>>
        { ["Time"] = when.Select(t => t.ToString(CultureInfo.InvariantCulture)).ToList(), ["Name"] = when.Select(t => "A").ToList(), ["Q"] = when.Select(t => "1").ToList() });
    }

    // when each load leaves its queue, and the model at the end
    static Dictionary<string, double> Leaves(SimulationConfig c, out HeadlessModelFactory model, double until = double.NaN)
    {
        var at = new Dictionary<string, double>();
        var clock = new SimClock(c.Seed);
        model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        foreach (var e in model.GetAllElements().Values) if (e is ItemsQueue) { var q = e; q.ItemExited += (x, i) => at[q.Name] = clock.GetSimulationTime(); q.ItemEntered += (x, i) => at["to " + q.Name] = clock.GetSimulationTime(); }
        model.StartModel();
        clock.AdvanceClock(double.IsNaN(until) ? c.MaxSimulationTime : until);
        return at;
    }

    // V delivers at B, where the next load comes out in the same instant, after V has set off to park a kilometre away
    static void TestWorkInTheInstantItParks()
    {
        foreach (int kind in new[] { 0, 1, 2, 3 })   // no traffic; traffic; reserved nodes; those with a time to turn and a body
        {
            var c = Yard(kind > 0, "P", new[] { ("A", 0.0, 0.0), ("B", 100, 0), ("P", 100, 1000), ("D", 200, 0) }, "A-B B-P B-D");
            if (kind >= 2) c.Network.NodeCapacity = 1;
            var team = c.ResourceTeams[0];
            team.ParkingNodes = new List<string> { "P" };
            team.ParkWhenIdle = true;
            if (kind == 3) { team.TurnTime = 4; team.VehicleLength = 3; team.VehicleGap = 1; }
            Arrival(c, "in", 0);
            Add(c, "a", "Queue", "A").Set("transportBy.team", "Vans");
            var b = Add(c, "b", "MultiServer", "B");
            b.Set("capacity", 1); b.Set("delayStrategy.strategyType", "Constant"); b.Set("delayStrategy.constantValue", 0.0);
            b.Set("transportBy.team", "Vans");
            foreach (var (x, y) in new[] { ("in", "a"), ("a", "b"), ("b", "end") }) c.Connections.Add(new ConnectionConfig(x, y, "General"));
            var at = Leaves(c, out var model, 1400);
            var v = model.Teams["Vans"].Members[0];
            double turns = kind == 3 ? 12 : 0;   // at B on the way to A, at A, and none from A to D
            Check(at.TryGetValue("to end", out double end) && end >= 1300 && end <= 1300 + turns, $"kind {kind}: P, A, B and straight on to D: {string.Join(" ", at.Select(p => p.Key + "=" + p.Value))}");
            Check(v.DistanceLoaded == 200 && v.DistanceEmpty == 1100, $"kind {kind}: {v.DistanceLoaded} m loaded, {v.DistanceEmpty} empty");
        }
    }

    // V goes to L; at 1 M takes it, so it drives on to N (100); at 50 the load at U, 10 m from N, is the most urgent
    static void TestMoreUrgentWhileItsMoveIsCut()
    {
        foreach (bool traffic in new[] { false, true })
        {
            var c = Yard(traffic, "H", new[] { ("H", 0.0, 0.0), ("N", 100, 0), ("L", 1100, 0), ("M", 100, 2000), ("U", 100, 10), ("D", 0, 10) }, "H-N N-L N-M N-U H-D",
                ("low", "L", 0, 1), ("mid", "M", 1, 2), ("high", "U", 50, 3));
            var at = Leaves(c, out var model);
            Check(at["high"] == 110 && at["mid"] > at["high"] && at["low"] > at["mid"], $"traffic {traffic}: high, mid, low: {at["high"]} {at["mid"]} {at["low"]}");
            Check(at.ContainsKey("to end"), "all delivered");
        }
    }

    // two loads at L; V2 waits at H for the track that V1 is on, and is taken for a load at H: it has driven nothing
    static void TestTakenBeforeItLeft()
    {
        var c = Yard(true, "H", new[] { ("H", 0.0, 0.0), ("N", 100, 0), ("L", 1100, 0), ("D", 0, 10) }, "H-N N-L H-D", ("low", "L", 0, 1), ("low2", "L", 1, 1), ("high", "H", 10, 2));
        var team = c.ResourceTeams[0];
        team.Members.Clear();
        foreach (string n in new[] { "V1", "V2" }) team.Members.Add(new ResourceMemberConfig { Name = n });
        var at = Leaves(c, out var model, 20);
        var v2 = model.Teams["Vans"].Members[1];
        Check(at["high"] == 10 && v2.DistanceEmpty == 0 && v2.EmptyTrips == 0, $"taken at {at["high"]}, {v2.DistanceEmpty} m empty in {v2.EmptyTrips} trips");
    }

    // a batch every 600: urgent work takes a busy vehicle at once, also when the only other one is off duty
    static void TestStoppedMemberIsNobodyFree()
    {
        foreach (bool other in new[] { false, true })
        {
            var c = Yard(false, "H", new[] { ("H", 0.0, 0.0), ("N", 100, 0), ("L", 1000, 0), ("D", 0, 10) }, "H-N N-L H-D", ("low", "L", 1, 1), ("high", "H", 610, 2));
            var team = c.ResourceTeams[0];
            team.Assignment = AssignmentMode.Batch;
            team.BatchPeriod = 600;
            if (other)
            {
                team.Members.Add(new ResourceMemberConfig { Name = "W", Properties = new List<string> { "off = 1" } });
                var off = new DowntimeConfig("off", "Timetable", "Vans[off == 1]");
                off.Settings.Rows = new List<DowntimeIntervalSettings> { new DowntimeIntervalSettings { Start = "0", Duration = 100000 } };
                c.Downtimes.Add(off);
            }
            var at = Leaves(c, out _);
            Check(at["high"] == 800, $"another off duty: {other}: taken at 610, back from N at 800: {at["high"]}");
        }
    }

    // much work in short tracks, parking, reserved nodes, a batch at every change and urgent loads: nothing stays held behind
    static void TestCutShortAtRandom()
    {
        int taken = 0;
        for (int seed = 1; seed <= 60; seed++)
        {
            var random = new Random(seed);
            var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = 6000, Network = new NetworkConfig { NodeCapacity = seed % 3 == 0 ? 0 : 1 } };
            const int n = 10;
            for (int i = 0; i < n; i++)
            {
                c.Network.Nodes.Add(NetworkNodeConfig.Of("n" + i, 40 * Math.Cos(2 * Math.PI * i / n), 0, 40 * Math.Sin(2 * Math.PI * i / n)));
                c.Network.Nodes.Add(NetworkNodeConfig.Of("s" + i, 55 * Math.Cos(2 * Math.PI * i / n), 0, 55 * Math.Sin(2 * Math.PI * i / n)));
                c.Network.Tracks.Add(NetworkTrackConfig.Of("n" + i, "n" + (i + 1) % n, -1, false, TrackType.TravelPath));
                c.Network.Tracks.Add(NetworkTrackConfig.Of("n" + i, "s" + i, -1, true, TrackType.TravelPath));
            }
            var at = new[] { "s0", "s3", "s5", "s8" };
            for (int i = 0; i < 4; i++)
            {
                Arrival(c, "in" + i, Enumerable.Range(0, 8).Select(k => (double)random.Next(3000)).OrderBy(t => t).ToArray());
                var q = Add(c, "q" + i, "Queue", at[i]);
                var m = Add(c, "m" + i, "MultiServer", at[(i + 1) % 4]);
                m.Set("capacity", 50); m.Set("delayStrategy.strategyType", "Constant"); m.Set("delayStrategy.constantValue", 0.0);
                Add(c, "out" + i, "Queue", at[(i + 2) % 4]);
                foreach (var e in new[] { q, m })
                {
                    e.Set("transportBy.team", "Vans");
                    e.Set("transportBy.priority", random.Next(3).ToString(CultureInfo.InvariantCulture));
                    e.Set("transportBy.preemption", "Resume");
                }
                foreach (var (x, y) in new[] { ("in", "q"), ("q", "m"), ("m", "out") }) c.Connections.Add(new ConnectionConfig(x + i, y + i, "General"));
            }
            var team = new ResourceTeamConfig
            {
                Id = "Vans", Name = "Vans", Travel = TravelKind.Network, Speed = 1, Traffic = true, ParkWhenIdle = true, ParkingNodes = new List<string> { "s1", "s2", "s4" },
                Assignment = seed % 2 == 0 ? AssignmentMode.Batch : AssignmentMode.TaskFirst, TurnTime = seed % 5 == 0 ? 2 : 0, VehicleLength = seed % 4 == 1 ? 4 : 0,
            };
            for (int i = 0; i < 3; i++) team.Members.Add(new ResourceMemberConfig { Name = "V" + i, HomeNode = team.ParkingNodes[i] });
            c.ResourceTeams.Add(team);
            Leaves(c, out var model);
            var vans = model.Teams["Vans"];
            double came = 0, went = 0;
            for (int i = 0; i < 4; i++) { came += model.GetElement("in" + i).StatsCollector.TotalOutput; went += model.GetElement("out" + i).StatsCollector.TotalInput; }
            Check(came == went && came > 0, $"seed {seed}: {went} of {came} delivered");
            var traffic = model.Space.Traffic;
            if (c.Network.NodeCapacity == 1)
                foreach (var v in vans.Members)
                    Check(traffic.NodesHeldBy(v).Contains(v.Location) && (team.VehicleLength > 0 || traffic.NodesHeldBy(v).Count == 1), $"seed {seed}: {v.Name} at {v.Location} holds {string.Join(",", traffic.NodesHeldBy(v))}");
            Check(vans.Members.All(v => v.CurrentTask == null), $"seed {seed}: all free at the end");
            taken += vans.Members.Sum(v => v.Preemptions);
        }
        Check(taken > 50, $"work was taken away often enough to matter ({taken})");
    }

    static void TestWorkBeforeTheWalkHome()
    {
        foreach (string mode in new[] { "TaskFirst", "Batch", "Batch 10", "Planner" })
        {
            var c = Yard(false, "H", new[] { ("H", 0.0, 0.0), ("L", 1000, 0), ("D", 1010, 0) }, "H-L L-D", ("one", "L", 0, 1), ("two", "L", 1500, 1));
            foreach (var n in new[] { "one", "two" }) c.Elements.Find(e => e.Name == n).Set("transportBy.preemption", "None");
            var t = c.ResourceTeams[0];
            t.ReturnHome = true;
            if (mode != "TaskFirst") t.Assignment = AssignmentMode.Batch;
            if (mode == "Batch 10") t.BatchPeriod = 10;
            if (mode == "Planner") { t.Capacity = 1; t.Planner = "SavingsRounds"; t.LongestWait = 5000; }
            var off = new DowntimeConfig("off", "Timetable", "Vans");
            off.Settings.Mode = StopMode.AfterCurrent;
            off.Settings.Rows = new List<DowntimeIntervalSettings> { new DowntimeIntervalSettings { Start = "500", Duration = 1500 } };
            c.Downtimes.Add(off);
            var at = Leaves(c, out var model);
            Check(at["two"] == 2520, $"{mode}: the second load is taken at {at["two"]}");
            var v = model.Teams["Vans"].Members[0];
            Check(v.Location == "H" && v.CurrentTask == null, $"{mode}: with no more work it is home ({v.Location})");
        }
    }

    static void TestLoadsInTheModel()
    {
        foreach (string release in new[] { "AtDelivery", "WhenItemLeaves" })
            foreach (string stopped in new[] { null, "m", "a" })
            {
                var c = Yard(false, "H", new[] { ("H", 0.0, 0.0), ("L", 100, 0), ("D", 200, 0) }, "H-L L-D", ("a", "L", 0, 1));
                var m = Add(c, "m", "MultiServer", "D");
                m.Set("capacity", 1); m.Set("delayStrategy.strategyType", "Constant"); m.Set("delayStrategy.constantValue", 1000.0);
                c.Connections.Clear();
                foreach (var (x, y) in new[] { ("in a", "a"), ("a", "m"), ("m", "end") }) c.Connections.Add(new ConnectionConfig(x, y, "General"));
                foreach (var e in new[] { "a", "m" }) { var x = c.Elements.Find(q => q.Name == e); x.Set("transportBy.team", "Vans"); x.Set("transportBy.release", release); }
                if (stopped != null)
                {
                    var off = new DowntimeConfig("off", "Timetable", stopped);
                    off.Settings.Rows = new List<DowntimeIntervalSettings> { new DowntimeIntervalSettings { Start = "50", Duration = 5000 } };
                    c.Downtimes.Add(off);
                }
                Leaves(c, out var model, 400);
                object n = ((Dictionary<string, object>)ModelDiagnosis.Of(model, model.Teams["Vans"].Clock)["progress"])["itemsInModel"];
                Check(n.Equals(1), $"{release}, stopped: {stopped ?? "nothing"}: {n} load in the model");
            }
    }
}
