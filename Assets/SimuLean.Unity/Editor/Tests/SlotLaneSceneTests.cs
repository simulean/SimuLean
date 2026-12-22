using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using SimuLean.Headless;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A slot lane in a scene (a Length-Limited Queue with <c>slotLane</c>): its access and slot nodes are extracted, and a
    /// truck fleet run headless sets each pallet down and collects it at its slot's node.
    /// </summary>
    public class SlotLaneSceneTests
    {
        [Test]
        public void SlotLaneExtractsItsNodesAndTrucksDropAtTheSlots()
        {
            using (var test = new TestScene("Model"))
            {
                var root = test.Root;
                T Make<T>(string n, Vector3 at = default) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(root.transform);
                    go.transform.position = at;
                    return go.AddComponent<T>();
                }

                // dock, the lane's tail, three slots (1.2 m pallets + 0.1 m gap in 3.8 m), the exit side
                var net = Make<UnityTransportNetwork>("Network");
                var dock = Make<UnityTransportNode>("dock", new Vector3(-6, 0, 0));
                var tail = Make<UnityTransportNode>("tail", new Vector3(-4, 0, 0));
                var s2 = Make<UnityTransportNode>("s2", new Vector3(-3.2f, 0, 0));
                var s1 = Make<UnityTransportNode>("s1", new Vector3(-1.9f, 0, 0));
                var s0 = Make<UnityTransportNode>("s0", new Vector3(-0.6f, 0, 0));
                var exit = Make<UnityTransportNode>("exit", new Vector3(3, 0, 0));
                net.nodes = new List<UnityTransportNode> { dock, tail, s2, s1, s0, exit };
                net.edges = new List<UnityTransportNetwork.EdgeDefinition>();
                for (int i = 1; i < net.nodes.Count; i++)
                    net.edges.Add(new UnityTransportNetwork.EdgeDefinition { nodeA = net.nodes[i - 1], nodeB = net.nodes[i] });

                var trucks = Make<UnityResourceTeam>("Pallet trucks");
                trucks.AddMembers(1);
                trucks.members[0].loadTime = 1; trucks.members[0].unloadTime = 1;
                trucks.travel = TeamTravel.Network;
                trucks.homeNode = dock;
                trucks.speed = 1;

                var src = Make<UnitySource>("Src");
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 40f };
                var inbound = Make<UnityQueue>("Inbound"); inbound.capacity = 10; inbound.location = dock;
                var lane = Make<UnityLengthLimitedQueue>("Staging");
                lane.laneLengths = new List<float> { 3.8f };
                lane.defaultItemLength = 1.2f; lane.gap = 0.1f; lane.lengthLabel = "";
                lane.slotLane = true;
                lane.slotAccess = SlotLaneAccess.Tail;
                lane.slotNodes = new List<UnityTransportNode> { s0, s1, s2 };
                lane.location = tail;
                var sink = Make<UnitySink>("Out"); sink.location = exit;
                src.nextElements = new List<SElement> { inbound };
                inbound.nextElements = new List<SElement> { lane };
                lane.nextElements = new List<SElement> { sink };
                inbound.transportBy = new TransportResourceUse { team = trucks };
                lane.transportBy = new TransportResourceUse { team = trucks };

                SimulationConfig cfg = SceneExtractor.Extract(root).Config;
                var ls = cfg.Elements.Single(e => e.Name == "Staging").SettingsAs<LengthLimitedQueueSettings>();
                Assert.IsTrue(ls.SlotLane, "slotLane extracted");
                Assert.AreEqual(SlotLaneAccess.Tail, ls.SlotAccess, "slotAccess extracted");
                CollectionAssert.AreEqual(new[] { "s0", "s1", "s2" }, ls.SlotNodes, "a node per slot, head first");

                cfg.MaxSimulationTime = 400;
                var clock = new SimClock(1);
                var factory = new HeadlessModelFactory(clock);
                var elements = factory.BuildModel(cfg);
                factory.StartModel();
                var built = (LengthLimitedQueue)elements.Values.Single(e => e is LengthLimitedQueue);
                Assert.IsTrue(built.Slotted && built.SlotCount(0) == 3, "three slots of 1.3 in 3.8 m");
                var truck = factory.Executors.Single();
                int atSlot = 0, entered = 0;
                built.ItemEntered += (e, it) => { entered++; if (truck.Location == built.SlotNode(0, built.SlotOf(it))) atSlot++; };
                clock.AdvanceClock(400);
                Assert.Greater(entered, 5, "pallets staged");
                Assert.AreEqual(entered, atSlot, "each set down by the truck standing at its slot's node");
                Assert.Greater(elements.Values.Single(e => e is Sink).GetStatsInputCount(), 5, "and collected from the lane");
            }
        }
    }
}
