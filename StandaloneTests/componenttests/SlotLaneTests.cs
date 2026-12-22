// Slot lanes (LengthLimitedQueue.SlotLane): fixed slots where items stay where set, the deepest free slot from the tail or
// sideways, the lane heads leaving, a carrier dropping and collecting at each slot's node.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    // a pallet lane of 6.4 m: 1.2 m pallets + 0.1 m gap = 5 slots; `next` holds one pallet (a full successor refuses)
    static LengthLimitedQueue SlotLaneOf(SimClock clock, SlotLaneAccess access, double[] lanes, out LengthLimitedQueue next)
    {
        var lane = new LengthLimitedQueue("Stage", clock, lanes)
        { DefaultItemLength = 1.2, Gap = 0.1, LengthLabel = "", SlotLane = true, SlotAccess = access };
        next = new LengthLimitedQueue("Next", clock, 1.2) { DefaultItemLength = 1.2, Gap = 0.1, LengthLabel = "", AcceptOversizeOnEmptyLane = false };
        GeneralLink.CreateLink(lane, new List<Element> { next });
        lane.Start(); next.Start();
        return lane;
    }

    static void TestSlotLaneItemsStayWhereSetAndTheTailFillsBehindTheRearmost()
    {
        var clock = new SimClock(1);
        var lane = SlotLaneOf(clock, SlotLaneAccess.Tail, new[] { 6.4, 6.4 }, out var next);
        Check(lane.Slotted && lane.SlotCount(0) == 5 && Math.Abs(lane.SlotPitch - 1.3) < 1e-12, "6.4 m of 1.2 + 0.1: five slots");
        next.Receive(new Item(0));                                     // the successor is full: everything stays
        var p = Enumerable.Range(0, 3).Select(_ => new Item(0)).ToArray();
        foreach (var it in p) Check(lane.Receive(it), "a pallet is set down");
        Check(p.Select(lane.SlotOf).SequenceEqual(new[] { 0, 1, 2 }), "from the head back: slots 0, 1, 2");
        Near(lane.OffsetFromExit(p[1]), 1.3, "the second pallet is one pitch from the exit");
        Near(lane.DistanceToExit(p[2], 99), 2.6, "the view draws it at its slot, whatever offset it summed");

        next.Start();                                                  // the successor takes one
        Check(lane.Unblock() && !lane.Items.Contains(p[0]) && next.Items.Contains(p[0]), "the head leaves");
        Check(lane.SlotOf(p[1]) == 1 && lane.SlotOf(p[2]) == 2 && Math.Abs(lane.OffsetFromExit(p[1]) - 1.3) < 1e-12,
              "the others stay where they were set: nothing moves up");

        var d = new Item(0); var e = new Item(0); var f = new Item(0);
        Check(lane.Receive(d) && lane.LaneOf(d) == 0 && lane.SlotOf(d) == 3, "from the tail: behind the rearmost (slot 3), not in the freed head slot");
        Check(lane.Receive(e) && lane.SlotOf(e) == 4, "then the last slot");
        Check(lane.Receive(f) && lane.LaneOf(f) == 1 && lane.SlotOf(f) == 0, "the first lane has no slot reachable from its tail: the next lane");
        Check(lane.GetFreeCapacity() == 4 && lane.ItemInSlot(0, 0) == null && lane.ItemInSlot(0, 3) == d, "four free slots, all in the second lane");

        next.Start();
        Check(lane.Unblock() && next.Items.Contains(p[1]), "the oldest lane head leaves next (lane 0's slot 1 before lane 1's slot 0)");
        lane.Start();
        Check(lane.GetQueueLength() == 0 && lane.GetFreeCapacity() == 10 && lane.SlotOf(d) == -1, "Start empties the slots");
    }

    static void TestSlotLaneSidewaysTakesTheFreeSlotNearestTheHead()
    {
        var clock = new SimClock(1);
        var lane = SlotLaneOf(clock, SlotLaneAccess.Side, new[] { 6.4 }, out var next);
        next.Receive(new Item(0));
        var a = new Item(0); var b = new Item(0); var c = new Item(0);
        lane.Receive(a); lane.Receive(b); lane.Receive(c);
        next.Start();
        lane.Unblock();                                                // a leaves slot 0
        var d = new Item(0);
        Check(lane.Receive(d) && lane.SlotOf(d) == 0, "sideways: the freed head slot");
        Check(lane.GetFreeCapacity() == 2, "slots 3 and 4 free");
        next.Start();
        Check(lane.Unblock() && next.Items.Contains(b), "sideways every slot is reached: the oldest leaves first (slot 1), not the newer head");
        Check(lane.SlotOf(d) == 0 && lane.SlotOf(c) == 2, "the others stay where they are");
    }

    static void TestSlotLaneTailFillsFromTheHeadWhateverOrderTheCarriersCome()
    {
        var clock = new SimClock(1);
        var lane = new LengthLimitedQueue("Stage", clock, 6.4)
        {
            DefaultItemLength = 1.2, Gap = 0.1, LengthLabel = "", SlotLane = true, Location = "tail",
            SlotNodes = new[] { "n0", "n1", "n2", "n3", "n4" },
        };
        var sink = new Sink("Out", clock);
        var gate = new ItemsQueue(10, "Gate", clock) { Gated = true };
        GeneralLink.CreateLink(lane, new List<Element> { gate });
        GeneralLink.CreateLink(gate, new List<Element> { sink });
        lane.Start(); gate.Start(); sink.Start();
        gate.SetCapacity(0);                                           // closed: the lane keeps its pallets
        var a = new Item(0); var b = new Item(0); var c = new Item(0);
        lane.Receive(a); lane.Receive(b); lane.Receive(c);

        var x = new Item(0); var y = new Item(0); var z = new Item(0);
        Check(lane.ArrivalNodeFor(z) == "tail" && lane.GetFreeCapacity() == 2, "a load with no room promised keeps no slot (an observer asking changes nothing)");
        lane.PromiseRoom(x); lane.PromiseRoom(y);                      // two carriers set off
        Check(lane.ArrivalNodeFor(x) == "n3" && lane.ArrivalNodeFor(y) == "n4" && lane.ArrivalNodeFor(x) == "n3",
              "each carrier is sent behind the rearmost pallet, its slot kept (the same answer when asked again)");
        Check(lane.GetFreeCapacity() == 2 && lane.FreeCapacityBeyondPromises() == 0, "the kept slots are the promised room");

        gate.SetCapacity(10); gate.ReleaseItems(10);
        lane.Unblock();                                                // the lane empties before the carriers come
        Check(lane.GetQueueLength() == 0 && sink.GetStatsInputCount() == 3, "a, b and c collected");
        gate.SetCapacity(0);                                           // closed again: the new pallets stay
        Check(lane.Receive(y) && lane.SlotOf(y) == 0, "the first carrier to come sets its pallet at the head of the emptied lane");
        Check(lane.ArrivalNodeFor(x) == "n3", "the late one keeps its route");
        Check(lane.Receive(x) && lane.SlotOf(x) == 1, "and its pallet goes right behind: no gap");
        lane.ReleaseRoom(x, null); lane.ReleaseRoom(y, null);
    }

    static void TestSlotLaneDefaultsAndBuild()
    {
        var clock = new SimClock(1);
        var plain = new LengthLimitedQueue("Plain", clock, 6.4) { DefaultItemLength = 1.2, Gap = 0.1, LengthLabel = "" };
        var x = new Item(0);
        Check(!plain.Slotted && plain.Receive(x) && plain.SlotOf(x) == -1, "off by default: no slots");
        var conveyor = new LengthLimitedQueue("Conv", clock, 6.4) { SlotLane = true, Speed = 1 };
        Check(!conveyor.Slotted, "a lane with a speed is never a slot lane");
        var typed = new LengthLimitedQueue("Typed", clock, (double)3.8f) { DefaultItemLength = 1.2f, Gap = 0.1f, SlotLane = true };
        Check(typed.SlotCount(0) == 3, $"lengths typed as single-precision numbers (an inspector's): 3.8 m holds 3 slots of 1.3 ({typed.SlotCount(0)})");

        var cfg = new ElementConfig("q", "LengthLimitedQueue", "q");
        cfg.Set("laneLengths", new[] { 3.8 }); cfg.Set("defaultItemLength", 1.2); cfg.Set("gap", 0.1);
        cfg.Set("slotLane", true);
        cfg.Set("slotAccess", "Side");
        cfg.Set("slotNodes", new List<string> { "a", "", "c" });
        var built = LengthLimitedQueueBuilder.Build(cfg, new SimClock(1), null);
        Check(built.SlotLane && built.SlotAccess == SlotLaneAccess.Side && built.SlotNodes.SequenceEqual(new[] { "a", "", "c" }),
              "the builder reads slotLane, slotAccess and slotNodes");
        Check(built.SlotNode(0, 2) == "c" && built.SlotNode(0, 1) == null, "a slot with an empty node has none (the element's location)");
        bool Fails(Action build) { try { build(); return false; } catch (FormatException) { return true; } }
        cfg.Set("slotNodes", new List<string> { "a", "b" });
        Check(Fails(() => LengthLimitedQueueBuilder.Build(cfg, new SimClock(1), null)), "slot nodes not one per slot fail the build");
        cfg.Remove("slotNodes");
        cfg.Set("speed", 1.0);
        Check(Fails(() => LengthLimitedQueueBuilder.Build(cfg, new SimClock(1), null)), "a slot lane with a speed fails the build");
    }

    // dock → (pallet trucks) → a slot lane of five slots, a node each → (pallet trucks) → a station of 1000 → sink. Nodes on a
    // line: dock 0, the lane's tail t 2, slots s4..s0 at 3..7, out 10. Five pallets at 0, the trucks at the dock.
    static SimulationConfig SlotLaneYard(string access, int trucks)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 6000 };
        c.Network = new NetworkConfig();
        var xs = new[] { ("dock", 0.0), ("t", 2.0), ("s4", 3.0), ("s3", 4.0), ("s2", 5.0), ("s1", 6.0), ("s0", 7.0), ("out", 10.0) };
        for (int i = 0; i < xs.Length; i++)
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of(xs[i].Item1, xs[i].Item2, 0, 0));
            if (i > 0) c.Network.Tracks.Add(NetworkTrackConfig.Of(xs[i - 1].Item1, xs[i].Item1, xs[i].Item2 - xs[i - 1].Item2, true, SimuLean.Transport.TrackType.TravelPath));
        }
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        for (int i = 0; i < 5; i++) { table["Time"].Add("0"); table["Name"].Add("Pallet"); table["Q"].Add("1"); }
        var src = new ElementConfig("src", "Source", "src"); src.Set("mode", "Schedule"); src.Set("arrivalsTable", table);
        var dock = new ElementConfig("dock", "Queue", "dock"); dock.Set("capacity", 100); dock.Set("location", "dock");
        var lane = new ElementConfig("lane", "LengthLimitedQueue", "lane");
        lane.Set("laneLengths", new[] { 6.4 }); lane.Set("defaultItemLength", 1.2); lane.Set("gap", 0.1); lane.Set("lengthLabel", "");
        lane.Set("slotLane", true); lane.Set("slotAccess", access); lane.Set("location", "t");
        lane.Set("slotNodes", new List<string> { "s0", "s1", "s2", "s3", "s4" });
        var st = new ElementConfig("st", "MultiServer", "st");
        st.Set("capacity", 1); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 1000.0); st.Set("location", "out");
        foreach (var e in new[] { dock, lane })
        {
            e.Set("transportBy.team", "trucks");
            e.Set("transportBy.loadTime", "Constant~1");
            e.Set("transportBy.unloadTime", "Constant~1");
        }
        foreach (var e in new[] { src, dock, lane, st, new ElementConfig("sink", "Sink", "sink") }) c.Elements.Add(e);
        foreach (var (a, b) in new[] { ("src", "dock"), ("dock", "lane"), ("lane", "st"), ("st", "sink") })
            c.Connections.Add(new ConnectionConfig(a, b, "General"));
        var team = new ResourceTeamConfig { Id = "trucks", Name = "trucks", Travel = TravelKind.Network, Speed = 1, HomeNode = "dock" };
        for (int i = 1; i <= trucks; i++) team.Members.Add(new ResourceMemberConfig { Name = "truck" + i });
        c.ResourceTeams.Add(team);
        return c;
    }

    static void TestSlotLaneCarriersDropAndCollectAtTheSlotNodes()
    {
        // one truck: every pallet set down and collected exactly at its slot's node; two trucks setting off together (the
        // one sent deeper arrives late): from the tail the lane still fills from the head back with no gap
        foreach (var (access, n) in new[] { ("Tail", 1), ("Side", 1), ("Tail", 2), ("Side", 2) })
        {
            var c = SlotLaneYard(access, n);
            string run = $"{access}, {n} truck(s)";
            var clock = new SimClock(c.Seed);
            var f = new HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(c);
            f.StartModel();
            var lane = (LengthLimitedQueue)f.GetElement("lane");
            var trucks = f.Teams["trucks"].Members;
            var link = (ResourceTransportLink)lane.GetOutput();
            var slotAt = new Dictionary<Item, int>();
            var entered = new List<int>();
            string dropped = "", collected = "", order = "", requested = "";
            lane.ItemEntered += (e, it) =>
            {
                int s = lane.SlotOf(it);
                slotAt[it] = s;
                entered.Add(s);
                string node = lane.SlotNode(0, s);
                if (n == 1 && !trucks.Any(m => m.Location == node)) dropped += $" {it.GetId()}@{node}";
                // the deepest free slot when it was chosen: from the tail, behind every other item
                if (access == "Tail" && lane.Items.Any(o => o != it && lane.SlotOf(o) > s)) order += $" in:{it.GetId()}@{s}";
            };
            lane.ItemExited += (e, it) =>
            {
                int s = slotAt[it];
                string node = lane.SlotNode(0, s);
                if (!trucks.Any(m => m.Location == node)) collected += $" {it.GetId()}@{node}";
                if (access == "Tail" && lane.Items.Any(o => o != it && lane.SlotOf(o) >= 0 && lane.SlotOf(o) < s)) order += $" out:{it.GetId()}@{s}";
                int asked = lane.Items.Count(o => o != it && link.IsRequested(o));
                if (asked > 0) requested += $" {asked}@{clock.GetSimulationTime()}";
            };
            clock.AdvanceClock(c.MaxSimulationTime);
            Check(entered.Count == 5, $"{run}: the five pallets are set in the lane ({entered.Count})");
            if (access == "Tail") Check(entered.SequenceEqual(new[] { 0, 1, 2, 3, 4 }), $"{run}: from the head back, slot by slot: {string.Join(",", entered)}");
            Check(dropped.Length == 0, $"{run}: each truck set its pallet down at the slot's node:{dropped}");
            Check(collected.Length == 0, $"{run}: each pallet was collected at its slot's node:{collected}");
            Check(order.Length == 0, $"{run}: set in the deepest free slot, collected from the head:{order}");
            Check(requested.Length == 0, $"{run}: one truck asked at a time, for the lane's head:{requested}");
            Check(f.GetElement("sink").GetStatsInputCount() == 5, $"{run}: all five reach the sink ({f.GetElement("sink").GetStatsInputCount()})");
        }
    }
}
