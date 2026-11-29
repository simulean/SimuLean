using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Unity.Editor.Warehousing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Warehousing pack's goods-to-person presets (<see cref="WarehousingPresets"/>): each is in the pack with its own
    /// description, folded under the element it is a variant of, places its element with the settings it promises, is
    /// reachable through the commands, and every key it sets is decided for the optimiser.
    /// </summary>
    public class WarehousingPresetsTests
    {
        private static readonly (string name, System.Type variantOf)[] Presets =
        {
            ("Shelf Pods", typeof(UnitySource)), ("Pod Storage Field", typeof(UnityStorageSystem)),
            ("Goods-to-Person Picking Station", typeof(UnityPickingStation)), ("Pod Replenishment Station", typeof(UnityMultiServer)),
            ("Mobile Robot Fleet", typeof(UnityResourceTeam)), ("Robot Charger", typeof(UnityTransportNode)),
            ("Tugger Train", typeof(UnityMilkRun)), ("Pod Approach Cell", typeof(UnityQueue)),
        };

        private Scene scene;
        private bool temporary;

        [SetUp]
        public void SetUp()
        {
            var active = SceneManager.GetActiveScene();
            temporary = !string.IsNullOrEmpty(active.path);
            scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
        }

        [TearDown]
        public void TearDown()
        {
            if (temporary) EditorSceneManager.CloseScene(scene, true);
            else foreach (var go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);
        }

        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name) ?? throw new AssertionException($"No Library entry '{name}'.");

        private static GameObject Place(string name)
        {
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        [Test]
        public void EveryPresetIsInTheWarehousingPackWithItsOwnDescription()
        {
            foreach (var (name, variantOf) in Presets)
            {
                var e = Entry(name);
                Assert.AreEqual("Presets", e.Group, name);
                Assert.AreEqual(SimuLeanPacks.Warehousing, e.Pack, name);
                Assert.AreEqual(SimuLeanPacks.Warehousing, e.Section, $"{name}: drawn in the pack's block");
                Assert.AreEqual(variantOf, e.VariantOf, $"{name}: folded under its element");
                Assert.IsFalse(e.Visual, $"{name}: it simulates");
                StringAssert.DoesNotStartWith("Creates a ready", e.Description, $"{name}: its own one-line description");
                Assert.Less(e.Description.Length, 240, $"{name}: one line");
            }
            var types = JObject.FromObject(SimuLeanCommands.Types(pack: SimuLeanPacks.Warehousing))["types"];
            foreach (var (name, _) in Presets)
                Assert.IsTrue(types.Any(t => (string)t["name"] == name), $"simulean_types pack=Warehousing lists {name}");
        }

        [Test]
        public void ShelfPodsAreASourceOfPodsCarryingTheirStock()
        {
            var src = Place("Shelf Pods").GetComponent<UnitySource>();
            Assert.IsNotNull(src);
            Assert.AreEqual("ShelfPod", src.itemPrefab.name);
            Assert.IsNotNull(src.itemPrefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "CarrySocket"),
                             "the pod rests its frame on the robot");
            Assert.AreEqual(SourceMode.Schedule, src.mode);
            Assert.IsTrue(src.ReadsDataTable, "the pods of the start in its own table");
            var rows = src.dataTable.Rows;
            CollectionAssert.AreEqual(new[] { "0" }, rows["Time"]);
            Assert.AreEqual(24, int.Parse(rows["Q"][0]));
            foreach (string sku in WarehousingPresets.Skus)
                CollectionAssert.Contains(src.createLabels, $"stock_{sku} = {WarehousingPresets.UnitsPerSku}");
            CollectionAssert.Contains(src.createLabels, "face = 1");
            var second = Place("Shelf Pods").GetComponent<UnitySource>();
            Assert.AreNotEqual(src.dataTable.TableName, second.dataTable.TableName, "tables are found by name");
        }

        [Test]
        public void ThePodFieldIsSingleLoadCellsOnTheirOwnNodes()
        {
            var go = Place("Pod Storage Field");
            var s = go.GetComponent<UnityStorageSystem>();
            Assert.AreEqual(WarehousingPresets.FieldRows * WarehousingPresets.FieldColumns, s.lanes.Count);
            foreach (var lane in s.lanes)
            {
                Assert.AreEqual(1, lane.capacity, lane.laneId);
                Assert.IsNotNull(lane.node, $"{lane.laneId}: a cell is a node");
                Assert.IsTrue(lane.node.transform.IsChildOf(go.transform), "the cells move with the field");
                Assert.AreEqual(lane.node.NodeId, lane.laneId);
            }
            var a = s.lanes[0].node.transform.position;
            var b = s.lanes[1].node.transform.position;
            Assert.AreEqual(WarehousingPresets.CellPitch, Vector3.Distance(a, b), 1e-4f, "one pod per 1.5 m cell");
            Assert.IsTrue(s.deliverToLane);
            Assert.IsFalse(s.putAwayByTransport, "the pods of the start go in at once");
            Assert.AreEqual(StoragePolicyKind.Score, s.locationPolicy);
            Assert.AreEqual(WarehousingPresets.DefaultPlacementScore, s.placementScore);
            Assert.AreEqual(WarehousingPresets.DefaultRetrievalScore, s.retrievalScore);
            Assert.AreEqual(SimuLean.Resources.TransportRelease.WhenItemLeaves, s.transportBy.release, "a pulled pod keeps its robot");
            Assert.IsTrue(s.scorePulls, "a pull takes the pod nearest the puller");
            var other = Place("Pod Storage Field").GetComponent<UnityStorageSystem>();
            Assert.IsEmpty(s.lanes.Select(l => l.node.NodeId).Intersect(other.lanes.Select(l => l.node.NodeId)), "node ids unique");
        }

        [Test]
        public void TheGoodsToPersonStationPicksFromSourceContainers()
        {
            var go = Place("Goods-to-Person Picking Station");
            var p = go.GetComponent<UnityPickingStation>();
            Assert.IsTrue(p.sourceContainers);
            Assert.AreEqual(4, p.faces);
            Assert.Greater(p.faceTurnTime, 0f);
            Assert.Greater(p.faceTurnBaseTime, 0f);
            Assert.Greater(p.lineTime.constantValue, 0.0);
            Assert.AreEqual(1, p.stockCapacity, "one pod at the bay");
            Assert.IsFalse(p.transportOrders, "the robots carry the pods only");
            Assert.AreEqual(WarehousingPresets.DefaultCallAhead, p.callAhead, "it calls the pods its lines need");
            Assert.AreEqual(WarehousingPresets.DefaultOpenOrders, p.openOrders, "a put wall of order totes");
            Assert.LessOrEqual(p.openOrders, p.Bins().Count, "one model bin per put-wall cell");
            Assert.AreEqual(SimuLean.Resources.TransportRelease.AtDelivery, p.transportBy.release, "the robot is released back in a cell");
            Assert.IsNotNull(go.GetComponent<StationModel>().Instance, "its model in the scene");
            Assert.IsNotNull(go.GetComponent<MachineStateView>());
        }

        [Test]
        public void TheReplenishmentStationRefillsEveryStockLabel()
        {
            var m = Place("Pod Replenishment Station").GetComponent<UnityMultiServer>();
            Assert.AreEqual(1, m.capacity);
            foreach (string sku in WarehousingPresets.Skus)
                CollectionAssert.Contains(m.exitLabels, $"stock_{sku} = {WarehousingPresets.UnitsPerSku}");
        }

        [Test]
        public void TheFleetDrivesOnTheNetworkWithTrafficBatteriesAndParking()
        {
            var t = Place("Mobile Robot Fleet").GetComponent<UnityResourceTeam>();
            Assert.AreEqual("AGV", t.memberPrefab.name);
            Assert.AreEqual(TeamTravel.Network, t.travel);
            Assert.IsTrue(t.traffic);
            Assert.AreEqual(SimuLean.Resources.TrafficDeadlocks.Avoid, t.trafficDeadlocks);
            Assert.AreEqual(SimuLean.Serialization.ResourceUnits.Physical, t.units);
            Assert.AreEqual(1.5f, t.speed, 1e-6f);
            Assert.AreEqual(1.2f, t.speedLoaded, 1e-6f);
            Assert.AreEqual(1.5f, t.turnTime, 1e-6f);
            Assert.IsTrue(t.useEnergy);
            Assert.AreEqual(0.25f, t.energy.chargeBelow, 1e-6f);
            Assert.AreEqual(0.85f, t.energy.chargeTo, 1e-6f);
            Assert.AreEqual(0.6f, t.energy.opportunityBelow, 1e-6f);
            Assert.AreEqual(0.35f, t.energy.releaseAbove, 1e-6f);
            Assert.IsTrue(t.parkWhenIdle && t.loadKeepsHeading && t.showBatteries);
            Assert.AreEqual(1, t.members.Count);
            Assert.AreEqual(4f, t.members[0].loadTime, 1e-6f, "lifting the pod");
            Assert.AreEqual("agv", LibraryPresets.TryKindOf("Mobile Robots").Name, "a team named after them looks like them");
        }

        [Test]
        public void TheChargerStandsSoItsDockIsOnTheNode()
        {
            var go = Place("Robot Charger");
            Assert.IsNotNull(go.GetComponent<UnityTransportNode>(), "the dock is a transport node");
            var parts = go.GetComponentsInChildren<Transform>(true);
            var dock = parts.FirstOrDefault(t => t.name == "DockSocket");
            Assert.IsNotNull(dock, "the charger model with its dock");
            Vector3 d = dock.position - go.transform.position;
            Assert.AreEqual(0f, new Vector2(d.x, d.z).magnitude, 1e-3f, "the robot stops on the node");
            // the model's Lamp node holds a renderer per LOD: the battery view tints them all
            var lamp = parts.FirstOrDefault(t => t.name == "Lamp");
            Assert.IsNotNull(lamp, "a lamp the battery view lights");
            Assert.Greater(lamp.GetComponentsInChildren<Renderer>(true).Length, 0, "the lamp has renderers to tint");
            Vector3 l = lamp.position - go.transform.position;
            Assert.Less(new Vector2(l.x, l.z).magnitude, ResourceBatteryView.LampReach, "found from the node");
            Assert.Greater(l.z, 0f, "the charger behind the dock: its front (−Z) towards the robot");

            // a fleet charging there finds that lamp: every renderer under the Lamp node, none of the cabinet's
            var node = go.GetComponent<UnityTransportNode>();
            var fleet = Place("Mobile Robot Fleet").GetComponent<UnityResourceTeam>();
            fleet.useEnergy = true;
            fleet.energy.chargers = new System.Collections.Generic.List<UnityTransportNode> { node };
            var lamps = fleet.ChargerLamps();
            Assert.IsTrue(lamps.ContainsKey(node.NodeId), "the charger's lamp is found from its node");
            CollectionAssert.AreEquivalent(lamp.GetComponentsInChildren<Renderer>(true), lamps[node.NodeId], "every LOD of the lamp is tinted");
        }

        [Test]
        public void ThePresetsArePlacedByTheCommands()
        {
            foreach (var (name, _) in Presets)
            {
                // a command that fails throws; what it logged comes back as errors
                var answer = (JObject)SimuLeanCommands.AddElement(name);
                Assert.IsFalse(answer["errors"] is JArray errors && errors.Count > 0, $"{name}: {answer}");
            }
            var team = (JObject)SimuLeanCommands.AddTeam("Robots", 2, "Network", kind: "mobile robot");
            Assert.AreEqual("agv", (string)team["kind"]);
        }

        // A goods-to-person loop built only from the presets and the recipe's wiring: a one-way aisle loop (A0…A5 east, B5…B0
        // west) with the pod field's cells as spurs, a side branch A5 → Q1 → Q2 → Bay → B5 past the station, 8 pods (stock_A
        // 20), 24 orders of 5 A waiting in front of the station, 4 robots parking off the west row.
        [Test]
        public void AGoodsToPersonChainFromThePresetsRunsOneRequestPerPodVisit()
        {
            var root = new GameObject("Model");
            var net = new GameObject("Net").AddComponent<UnityTransportNetwork>();
            net.transform.SetParent(root.transform);
            net.nodeCapacity = 1;
            UnityTransportNode Node(string name, float x, float z)
            {
                var go = new GameObject(name);
                go.transform.SetParent(net.transform, false);
                go.transform.position = new Vector3(x, 0f, z);
                var n = go.AddComponent<UnityTransportNode>();
                n.nodeId = name;
                return n;
            }
            void Track(UnityTransportNode a, UnityTransportNode b, bool both = false)
                => net.edges.Add(new UnityTransportNetwork.EdgeDefinition { nodeA = a, nodeB = b, bidirectional = both });
            var row = new UnityTransportNode[6];
            var back = new UnityTransportNode[6];
            for (int k = 0; k < 6; k++) { row[k] = Node("A" + k, 3 * k, 0); back[k] = Node("B" + k, 3 * k, 6); }
            for (int k = 0; k + 1 < 6; k++) { Track(row[k], row[k + 1]); Track(back[k + 1], back[k]); }
            Track(row[5], back[5]); Track(back[0], row[0]);
            var q1Node = Node("Q1", 18, 0); var q2Node = Node("Q2", 18, 3); var bay = Node("Bay", 18, 6);
            Track(row[5], q1Node); Track(q1Node, q2Node); Track(q2Node, bay); Track(bay, back[5]);
            var parking = new System.Collections.Generic.List<UnityTransportNode>();
            for (int k = 0; k < 4; k++) { var p = Node("P" + k, 3 * k, 9); Track(back[k], p, true); parking.Add(p); }

            // the pieces, as the presets place them
            var fleet = WarehousingPresets.MobileRobotFleet(null, "Fleet").GetComponent<UnityResourceTeam>();
            fleet.transform.SetParent(root.transform);
            fleet.AddMembers(3);
            fleet.network = net;
            fleet.parkingNodes = parking;
            fleet.useEnergy = false;   // no chargers in this loop

            var field = WarehousingPresets.PodStorageField(null, "Field", 2, 6).GetComponent<UnityStorageSystem>();
            field.transform.SetParent(net.transform, false);
            field.transform.position = new Vector3(7.5f, 0f, 3f);
            foreach (var lane in field.lanes)
            {
                var at = lane.node.transform.position;
                var aisle = (at.z < 3f ? row : back).OrderBy(n => Mathf.Abs(n.transform.position.x - at.x)).First();
                Track(lane.node, aisle, true);
            }
            field.location = row[0];
            field.transportBy.team = fleet;

            var pods = WarehousingPresets.ShelfPods(null, "Pods", 8).GetComponent<UnitySource>();
            pods.transform.SetParent(root.transform);
            pods.nextElements.Add(field);

            var stock = new GameObject("Stock").AddComponent<UnitySimList>();
            stock.transform.SetParent(root.transform);
            field.sendTo = SElement.SendMode.List;
            field.pushToList = stock;

            UnityQueue Cell(string name, UnityTransportNode node)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform);
                var q = LibraryPresets.AddElement<UnityQueue>(go);
                WarehousingPresets.ApproachCell(q);
                q.location = node;
                q.transportBy.team = fleet;
                return q;
            }
            var q1 = Cell("Q1 cell", q1Node);
            var q2 = Cell("Q2 cell", q2Node);
            q1.receiveFrom = SElement.ReceiveMode.List;
            q1.pullFromList = stock;
            q1.nextElements.Add(q2);

            var station = WarehousingPresets.GoodsToPersonStation(null, "Station").GetComponent<UnityPickingStation>();
            station.transform.SetParent(root.transform);
            station.location = bay;
            station.transportBy.team = fleet;
            station.stockSources.Add(q2);
            station.returnsDestination = field;
            station.callFrom = stock;
            station.callTo = q1;

            var orders = new GameObject("Orders").AddComponent<UnitySource>();
            orders.transform.SetParent(root.transform);
            var ordersTable = new GameObject("Orders fill").AddComponent<UnityDataTable>();
            ordersTable.transform.SetParent(orders.transform);
            ordersTable.source = SimuLean.Serialization.DataSourceKind.Inline;
            ordersTable.Rows = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>
            {
                ["Time"] = new System.Collections.Generic.List<string> { "0" }, ["Name"] = new System.Collections.Generic.List<string> { "ORDER" },
                ["Q"] = new System.Collections.Generic.List<string> { "24" },
            };
            orders.mode = SourceMode.Schedule;
            orders.dataTable = ordersTable;
            orders.createLabels = new System.Collections.Generic.List<string> { "pick_A = 5" };   // a pod's A lasts four orders
            var waiting = new GameObject("Waiting").AddComponent<UnityQueue>();
            waiting.transform.SetParent(root.transform);
            orders.nextElements.Add(waiting);
            waiting.nextElements.Add(station);
            station.waitingOrders = waiting;
            var done = new GameObject("Done").AddComponent<UnitySink>();
            done.transform.SetParent(root.transform);
            station.nextElements.Add(done);

            var cfg = SceneExtractor.Extract(root).Config;
            cfg.MaxSimulationTime = 4000;
            cfg.UseFixedSeed = true;
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(cfg);
            f.StartModel();
            var ps = f.GetAllElements().Values.OfType<PickingStation>().Single();
            var team = f.Teams[SceneExtractor.TeamId(fleet)];   // a team's id is its name and its object id
            int heldAtBay = 0;
            ps.GetStockPort().ItemEntered += (e, pod) => { if (team.Holds.Of(pod) != null) heldAtBay++; };
            clock.AdvanceClock(4000);

            Assert.GreaterOrEqual(ps.SourcesPresented, 5, "the pods go round: each lasts four orders of 5 A");
            Assert.AreEqual(24 * 1, ps.PickLines, "every order's line picked");
            Assert.AreEqual(ps.Calls, team.Served, "one transport request per call (the robot that takes the pod out brings it back)");
            Assert.AreEqual(ps.SourcesPresented, ps.Calls, "every pod presented was called");
            Assert.AreEqual(ps.SourcesPresented, heldAtBay, "each pod arrives at the bay on the robot that took it out of its cell");
        }

        [Test]
        public void EveryKeyThePresetsSetIsDecided()
        {
            var root = new GameObject("Model");
            var network = new GameObject("Net").AddComponent<UnityTransportNetwork>();
            network.transform.SetParent(root.transform);
            foreach (var (name, _) in Presets)
            {
                var go = Place(name);
                bool onNetwork = go.GetComponent<UnityTransportNode>() != null || go.GetComponent<UnityStorageSystem>() != null;
                go.transform.SetParent(onNetwork ? network.transform : root.transform, true);
            }
            var cfg = SceneExtractor.Extract(root).Config;
            var undecided = ModelParameterCatalog.Undecided(cfg);
            Assert.IsEmpty(undecided, "keys no schema decides: " + string.Join(", ", undecided));
            Assert.IsTrue(cfg.ResourceTeams.Any(t => t.Name == "Mobile Robot Fleet"));
        }
    }
}
