using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A person riding a bed or a stretcher lies on it, hips on its <c>RiderSocket</c> and head to its head end, whatever
    /// pose its place sets; a wheelchair is not lain on. A person on a room's lying place lies head towards the
    /// socket's −Z, or +Z where the element says so (an operating table), and the table's drape is shown only while a
    /// patient lies there during a run.
    /// </summary>
    public class LyingPatientViewTests
    {
        private const string Bed = "HospitalBed/HospitalBed.fbx";
        private const string Wheelchair = "Wheelchair/Wheelchair.fbx";
        private const string Theatre = "Theatre/Theatre.fbx";
        private static readonly Vector3 Far = new Vector3(-400f, 0f, -400f);   // away from anything else in the scene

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

        private static Vector3 FlatDir(Vector3 v) { v.y = 0f; return v.normalized; }

        private GameObject Person(string name, Vector3 at, float yaw)
        {
            // a person's origin is at its feet: the body above it
            var p = Keep(new GameObject(name));
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(p.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.45f, 0.9f, 0.3f);
            p.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            p.AddComponent<PersonAnimator>();
            return p;
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void APersonOnABedLiesOnItsRiderSocketHeadToItsHeadEnd()
        {
            var p = Person("Patient", Far, 35f);
            var person = p.GetComponent<PersonAnimator>();
            person.pose = PersonAnimator.Pose.Stand;   // what a queue's grid sets
            ItemCarrier.Mount(p, LibraryModels.Load(Bed));
            var bed = ItemCarrier.Of(p);
            var socket = ItemCarrier.LyingSocket(bed);

            Assert.IsNotNull(socket, "a bed is lain on");
            Assert.IsTrue(person.Rides);
            Assert.AreEqual(PersonAnimator.Pose.Lie, person.DrawnPose, "drawn lying whatever pose its place set");
            Assert.Less((socket.position - p.transform.position).magnitude, 0.01f, "its origin on the bed's patient socket");
            Assert.Greater(Vector3.Dot(FlatDir(-bed.forward), FlatDir(-p.transform.forward)), 0.999f,
                           "its head (the lying clip's −Z) to the bed's head end (−Z)");
        }

        [Test]
        public void APersonOnABedWaitingInAQueueHasItsBedOnTheFloor()
        {
            var go = Keep(new GameObject("Waiting"));
            go.transform.position = Far + new Vector3(10f, 0f, 0f);
            var q = go.AddComponent<UnityQueue>();
            q.capacity = 4;
            q.layoutMode = QueueLayoutMode.Grid;
            var factory = new HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => q as IVElement);
            factory.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(q) } });
            var queue = (ItemsQueue)factory.Find(q.name);
            q.Bind(queue);
            queue.Start();
            var p = Person("Patient", Far, 0f);
            ItemCarrier.Mount(p, LibraryModels.Load(Bed));
            queue.Receive(new Item(0) { vItem = p });

            ItemVisuals.Footprint(q, out _, out Vector3 top);
            float bottom = float.MaxValue;
            foreach (var r in p.GetComponentsInChildren<Renderer>()) bottom = Mathf.Min(bottom, r.bounds.min.y);
            Assert.AreEqual(top.y, bottom, 0.02f, "the bed's wheels on the queue, not sunk below it");
        }

        [Test]
        public void AWheelchairIsNotLainOn()
        {
            var p = Person("Patient", Far + new Vector3(3f, 0f, 0f), 0f);
            ItemCarrier.Mount(p, LibraryModels.Load(Wheelchair));
            Assert.IsNull(ItemCarrier.LyingSocket(ItemCarrier.Of(p)), "shorter than a person: not a bed");
            Assert.IsFalse(p.GetComponent<PersonAnimator>().Rides);
        }

        [Test]
        public void APersonOnALyingPlaceLiesAlongItsZHeadToItsPlusZ()
        {
            var room = Keep(new GameObject("Room"));
            room.transform.SetPositionAndRotation(Far, Quaternion.Euler(0f, 70f, 0f));
            var socket = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
            socket.SetParent(room.transform, false);

            Vector3 head = ServiceRule.LyingRotation(socket) * Vector3.back;
            Assert.Greater(Vector3.Dot(FlatDir(head), FlatDir(room.transform.forward)), 0.999f, "unturned: head to the model's back (+Z)");
            socket.localRotation = Quaternion.Euler(0f, 90f, 0f);
            head = ServiceRule.LyingRotation(socket) * Vector3.back;
            Assert.Greater(Vector3.Dot(FlatDir(head), FlatDir(socket.forward)), 0.999f, "turned: head to the place's own +Z");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ATheatresDrapeShowsOnlyWhileAPatientLiesOnItsTable()
        {
            var go = Keep(new GameObject("Theatre 1"));
            go.transform.SetPositionAndRotation(Far + new Vector3(20f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
            var model = Object.Instantiate(LibraryModels.Load(Theatre), go.transform, false);
            var table = Find(model.transform, ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0));
            var drape = Find(model.transform, UnityMultiServer.DrapePart);
            Assert.IsNotNull(table); Assert.IsNotNull(drape, "the theatre model has a drape");
            var m = go.AddComponent<UnityMultiServer>();
            m.capacity = 1;
            m.inItemPosition = table;
            m.delayStrategy.strategyType = RandomProcessType.Constant;
            m.delayStrategy.constantValue = 100.0;
            go.AddComponent<ItemCarrier>();

            var factory = new HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => m as IVElement);
            factory.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(m) } });
            var server = (MultiServer)factory.Find(m.name);
            m.Bind(server);
            server.Start();
            m.PlaceItems();
            Assert.IsFalse(drape.gameObject.activeSelf, "no patient on the table: no drape");

            var p = Person("Patient", Far, 0f);
            Assert.IsTrue(server.Receive(new Item(0) { vItem = p }));
            m.PlaceItems();
            Assert.AreEqual(PersonAnimator.Pose.Lie, p.GetComponent<PersonAnimator>().pose, "lying on the table");
            Assert.Less(Flat(p.transform.position, table.position), 0.01f, "on the table");
            Assert.Greater(Vector3.Dot(FlatDir(-p.transform.forward), FlatDir(table.forward)), 0.999f, "head to the table's +Z");
            Assert.IsTrue(drape.gameObject.activeSelf, "draped while it lies there");

            m.ClearViews();
            Assert.IsTrue(drape.gameObject.activeSelf, "the run over: the model as it was made");
        }
    }
}
