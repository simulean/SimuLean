using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The service rule with a <c>slotLabel</c>: an item whose label names a work node takes the place of the bay model
    /// standing there — its carrier on the bay's carrier place (head end towards the place's +Z), an item without a carrier
    /// on a lying place, or on the node when no model stands there; items beyond the places stand in front of the element;
    /// the bay's own trolley is hidden only in the bay its patient is drawn in.
    /// </summary>
    public class BaySlotViewTests
    {
        private const string Bed = "HospitalBed/HospitalBed.fbx";
        private const string Bay = "EdTreatmentBay/EdTreatmentBay.fbx";
        private static readonly Vector3 Far = new Vector3(-400f, 0f, 400f);   // away from anything else in the scene

        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private GameObject Keep(GameObject go) { made.Add(go); return go; }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }

        private static float Flat(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

        // a bay model at x along the row, yaw 0 (curtain to −Z), and its work node on the corridor in front of it
        private (Transform bay, UnityTransportNode node) BayAt(string id, float x)
        {
            var bay = Keep(Object.Instantiate(LibraryModels.Load(Bay)));
            bay.name = "Bay " + id;
            bay.transform.position = Far + new Vector3(x, 0f, 0f);
            var node = Keep(new GameObject(id)).AddComponent<UnityTransportNode>();
            node.transform.position = Far + new Vector3(x, 0f, -1.6f);
            return (bay.transform, node);
        }

        private GameObject Patient(string name, bool onBed)
        {
            var p = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            p.name = name;
            Object.DestroyImmediate(p.GetComponent<Collider>());
            p.transform.localScale = new Vector3(0.5f, 0.25f, 1.7f);
            p.transform.position = Far + new Vector3(0f, 0f, -20f);
            if (onBed) ItemCarrier.Mount(p, LibraryModels.Load(Bed));
            return p;
        }

        private static Item Labelled(GameObject visual, string bay)
        {
            var item = new Item(0) { vItem = visual };
            if (bay != null) item.SetLabelValue("bay", bay);
            return item;
        }

        // the element with the component as its view, bound as a scene run binds it; its slot label and work nodes set on
        // the built element (the build checks them against a network, which this test has none of)
        private static T Built<T>(SElement component, params UnityTransportNode[] nodes) where T : Element
        {
            component.workNodes.AddRange(nodes);
            var model = new HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => component as IVElement);
            var config = SceneExtractor.ExtractElement(component);
            config.Remove("workNodes");
            config.Remove("slotLabel");
            model.BuildModel(new SimulationConfig { Elements = { config } });
            var built = (T)model.Find(component.name);
            built.SlotLabel = "bay";
            foreach (var n in nodes) built.WorkLocations.Add(n.NodeId);
            component.Bind(built);
            built.Start();
            return built;
        }

        private UnityMultiServer Server(int capacity)
        {
            var go = Keep(new GameObject("Bay Care"));
            go.transform.position = Far + new Vector3(0f, 0f, -10f);
            var m = go.AddComponent<UnityMultiServer>();
            m.capacity = capacity;
            m.delayStrategy.strategyType = RandomProcessType.Constant;
            m.delayStrategy.constantValue = 100.0;
            return m;
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AMultiServerDrawsAnItemOnItsBaysCarrierPlaceHeadTowardsItsZ()
        {
            var (bay1, b1) = BayAt("B1", 0f);
            var (bay2, b2) = BayAt("B2", 3f);
            var m = Server(3);
            var server = Built<MultiServer>(m, b1, b2);
            var a = Patient("A", onBed: true);
            var c = Patient("C", onBed: true);
            var loose = Patient("Loose", onBed: true);
            Assert.IsTrue(server.Receive(Labelled(a, "B2")));
            Assert.IsTrue(server.Receive(Labelled(c, "B1")));
            var looseItem = Labelled(loose, null);
            Assert.IsTrue(server.Receive(looseItem));
            m.PlaceItems();

            var socket2 = Find(bay2, "Place_Carrier_0");
            var bed = ItemCarrier.Of(a);
            Assert.AreEqual(0f, Flat(bed.position, socket2.position), 0.01f, "A's bed on its own bay's trolley socket (B2)");
            Assert.AreEqual(socket2.position.y, bed.position.y, 0.01f, "standing on the floor of the bay");
            Vector3 head = -bed.forward; head.y = 0f;
            Vector3 z = socket2.forward; z.y = 0f;
            Assert.Greater(Vector3.Dot(head.normalized, z.normalized), 0.999f, "its head end towards the head-wall (the socket's +Z)");
            Assert.AreEqual(0f, Flat(ItemCarrier.Of(c).position, Find(bay1, "Place_Carrier_0").position), 0.01f, "C in B1, though it came in second");

            Assert.IsTrue(m.SlotOf(looseItem, out Vector3 slot));
            Assert.Greater(Flat(loose.transform.position, socket2.position), 2f, "no bay left: in front of the element, not in a bay");
            Assert.Less(Flat(loose.transform.position, m.transform.position), 5f, "in front of the element, spaced by the bed size");

            var view = new ViewState();
            m.DescribeView(view);
            Assert.IsTrue(view.Places.Exists(p => Flat(p.at, socket2.position) < 0.01f), "its bays' places are places of its view");
        }

        [Test]
        public void AnItemWithoutACarrierLiesOnTheCouchAtItsNode()
        {
            var room = Keep(new GameObject("Couch Room"));
            room.transform.SetPositionAndRotation(Far + new Vector3(10f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));
            var couch = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
            couch.SetParent(room.transform, false);
            couch.localPosition = new Vector3(0f, 0.7f, 0.5f);
            var node = Keep(new GameObject("C1")).AddComponent<UnityTransportNode>();
            node.transform.position = room.transform.position;
            var m = Server(1);
            var server = Built<MultiServer>(m, node);
            var p = Patient("P", onBed: false);
            var person = p.AddComponent<PersonAnimator>();
            Assert.IsTrue(server.Receive(Labelled(p, "C1")));
            m.PlaceItems();

            Assert.AreEqual(0f, Flat(p.transform.position, couch.position), 0.01f, "on the couch");
            Assert.AreEqual(couch.position.y + ItemVisuals.PivotHeight(p), p.transform.position.y, 0.01f, "its bottom on the couch");
            Assert.AreEqual(PersonAnimator.Pose.Lie, person.pose, "lying");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AnItemWhoseNodeHasNoModelStandsOnTheNode()
        {
            var node = Keep(new GameObject("Spot")).AddComponent<UnityTransportNode>();
            node.transform.position = Far + new Vector3(20f, 0f, 5f);
            var m = Server(2);
            var server = Built<MultiServer>(m, node);
            var p = Patient("P", onBed: true);
            Assert.IsTrue(server.Receive(Labelled(p, "Spot")));
            m.PlaceItems();
            Assert.AreEqual(0f, Flat(ItemCarrier.Of(p).position, node.transform.position), 0.01f, "its carrier on the node");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AQueueDrawsAnItemWithASlotInItsBayAndTheOthersInItsLayout()
        {
            var (bay1, b1) = BayAt("B1", 0f);
            var go = Keep(new GameObject("Awaiting Doctor"));
            go.transform.position = Far + new Vector3(0f, 0f, -12f);
            var q = go.AddComponent<UnityQueue>();
            q.capacity = 5;
            q.layoutMode = QueueLayoutMode.Grid;
            var queue = Built<ItemsQueue>(q, b1);
            var a = Patient("A", onBed: true);
            var loose = Patient("Loose", onBed: false);
            queue.Receive(Labelled(a, "B1"));
            queue.Receive(Labelled(loose, null));

            Assert.AreEqual(0f, Flat(ItemCarrier.Of(a).position, Find(bay1, "Place_Carrier_0").position), 0.01f, "A's bed in its bay");
            Assert.Less(Flat(loose.transform.position, go.transform.position), 5f, "the other in front of the queue");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ACombinerDrawsAMainItemWaitingForItsComponentInItsBay()
        {
            var (_, b1) = BayAt("B1", 0f);
            var (bay2, b2) = BayAt("B2", 3f);
            var go = Keep(new GameObject("Ward Bed Match"));
            go.transform.position = Far + new Vector3(0f, 0f, -12f);
            var m = go.AddComponent<UnityCombiner>();
            m.requirements = new[] { 1 };
            m.capacity = 30;
            m.slotLabel = "bay";
            // the combiner stands alone here: nothing feeds its two inputs
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("input\\(s\\) are fed"));
            var combiner = Built<Combiner>(m, b1, b2);
            var a = Patient("A", onBed: true);
            Assert.IsTrue(combiner.GetInputPort(0).Receive(Labelled(a, "B2")));
            ((IStagePlaces)m).PlaceItems(null);

            Assert.AreEqual(0f, Flat(ItemCarrier.Of(a).position, Find(bay2, "Place_Carrier_0").position), 0.01f,
                            "waiting for a ward bed it lies in its bay, not in a row beside the combiner");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ABaysOwnTrolleyIsHiddenOnlyInTheBayItsPatientIsDrawnIn()
        {
            var (bay1, b1) = BayAt("B1", 0f);
            var (bay2, b2) = BayAt("B2", 3f);
            var m = Server(2);
            var carrierView = m.gameObject.AddComponent<ItemCarrier>();
            var server = Built<MultiServer>(m, b1, b2);
            carrierView.OnRunStarted(server);
            var a = Patient("A", onBed: true);
            var item = Labelled(a, "B2");
            Assert.IsTrue(server.Receive(item));
            server.StatsCollector.OnEntry(item);   // inside the element, as its link records an entry
            m.PlaceItems();
            carrierView.UpdateView(0f);

            Assert.IsFalse(Find(bay2, ItemCarrier.OwnCarrierPart).gameObject.activeSelf, "B2's trolley hidden: its patient's bed stands there");
            Assert.IsTrue(Find(bay1, ItemCarrier.OwnCarrierPart).gameObject.activeSelf, "B1's trolley shown: its slot is empty");
        }
        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AFinishedItemWaitingForRoomDownstreamKeepsItsBay()
        {
            // two bays under the element (no slot label), no output: a finished item is blocked where it was served
            var m = Server(2);
            m.delayStrategy.constantValue = 1.0;
            var bays = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                bays[i] = Object.Instantiate(LibraryModels.Load(Bay), m.transform).transform;
                bays[i].localPosition = new Vector3(i * 4f, 0f, 0f);
                bays[i].name = "Bay " + (i + 1);
            }
            var clock = new SimClock(1);
            var model = new HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => m as IVElement);
            model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(m) } });
            var server = (MultiServer)model.Find(m.name);
            m.Bind(server);
            server.Start();

            var a = Patient("A", onBed: true);
            Assert.IsTrue(server.Receive(Labelled(a, null)));
            m.PlaceItems();
            clock.AdvanceClock(2.0);
            Assert.AreEqual(1, server.Blocked.Count, "A finished and waits for room downstream");
            var b = Patient("B", onBed: true);
            Assert.IsTrue(server.Receive(Labelled(b, null)));
            m.PlaceItems();

            var place1 = Find(bays[0], "Place_Carrier_0");
            var place2 = Find(bays[1], "Place_Carrier_0");
            Assert.AreEqual(0f, Flat(ItemCarrier.Of(a).position, place1.position), 0.01f, "A keeps its bay while blocked");
            Assert.AreEqual(0f, Flat(ItemCarrier.Of(b).position, place2.position), 0.01f, "B takes the other bay, not A's");
        }
    }
}
