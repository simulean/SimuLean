using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A person whose model has a <c>PushSocket</c> (the cage pusher) pushes what it carries on the floor ahead of him —
    /// the load's bottom on the floor he walks on, turned by the socket's yaw — and walks with the push clip; a person
    /// without one keeps carrying at his hands (<c>CarrySocket</c>).
    /// </summary>
    public class PushSocketViewTests
    {
        private const string PusherModel = "Operator/CagePusher.fbx";
        private const string CagePrefab = "Assets/SimuLean.Unity/Prefabs/Items/RollCage.prefab";

        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private GameObject Make(string name)
        {
            var go = new GameObject(name);
            made.Add(go);
            return go;
        }

        private GameObject Instance(string path)
        {
            var asset = LibraryModels.Load(path);
            Assert.IsNotNull(asset, path);
            var go = Object.Instantiate(asset);
            made.Add(go);
            return go;
        }

        private static Bounds BoundsOf(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // One item carried by the member from its source into a queue: the model started, the clock at a time the member
        // travels loaded (returned)
        private static (SimClock clock, TaskExecutor member, double moving) CarryingMember()
        {
            var (clock, member) = PickUpModel();
            for (double t = 0; t <= 20; t += 0.1)
            {
                clock.AdvanceClock(t);
                if (member.Carried.Count > 0 && member.CurrentLeg != null) return (clock, member, t);
            }
            Assert.Fail("the member never travels loaded");
            return default;
        }

        // the model: a cage waiting in a queue, taken by a member of the 'pushers' team to the next queue; started
        private static (SimClock clock, TaskExecutor member) PickUpModel()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 40 };
            var src = new ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Cage" }, ["Q"] = new List<string> { "1" } });
            c.Elements.Add(src);
            var cell = new ElementConfig("cell", "Queue", "cell");
            cell.Set("capacity", 10);
            c.Elements.Add(cell);
            var q = new ElementConfig("q", "Queue", "q");
            q.Set("capacity", 1);
            q.Set("transportBy.team", "pushers");
            q.Set("transportBy.travelTime", "Constant~4");
            q.Set("transportBy.loadTime", "Constant~1");
            q.Set("transportBy.unloadTime", "Constant~1");
            c.Elements.Add(q);
            c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
            foreach (var (a, b) in new[] { ("src", "cell"), ("cell", "q"), ("q", "sink") })
                c.Connections.Add(new ConnectionConfig(a, b, "General"));
            var team = new ResourceTeamConfig { Id = "pushers", Name = "pushers" };
            team.Members.Add(new ResourceMemberConfig { Name = "p1" });
            c.ResourceTeams.Add(team);
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(c);
            f.StartModel();
            return (clock, f.Executors[0]);
        }

        // The same model, the clock in the member's load step at the queue (the start and end of that step returned)
        private static (TaskExecutor member, TaskStep step, double start, double end) PickingUpMember()
        {
            var (clock, member) = PickUpModel();
            for (double t = 0; t <= 20; t += 0.05)
            {
                clock.AdvanceClock(t);
                var step = member.CurrentStep;
                if (step != null && step.Kind == StepKind.Load && member.CurrentLeg == null)
                    return (member, step, member.StepStartTime, member.StepEndTime);
            }
            return default;
        }

        [Test]
        public void APushedLoadPickedUpFromAPlaceKeepsItsFloorPoseAtTheHandOver()
        {
            var (member, step, start, end) = PickingUpMember();
            Assert.IsNotNull(step, "the member picks the load up");
            var person = Instance(PusherModel);
            person.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));   // arrived facing +X
            var view = person.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            person.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            var cage = Instance(CagePrefab);
            // where its place drew it: behind him on the floor, turned its own way
            cage.transform.SetPositionAndRotation(new Vector3(-0.4f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));
            cage.transform.position += Vector3.up * -BoundsOf(cage).min.y;
            Vector3 place = cage.transform.position;
            step.Item.vItem = cage;
            double At(double u) => start + (end - start) * u;

            view.Animate(At(0.25), 1);
            Assert.AreEqual(0f, Vector3.Distance(place, cage.transform.position), 1e-4f, "its place still draws it");
            view.Animate(At(0.501), 1);
            Assert.Less(Vector3.Distance(place, cage.transform.position), 0.01f, "taken where it stands: no jump to the socket");
            Assert.AreEqual(0f, BoundsOf(cage).min.y, 0.01f, "on the floor");
            Assert.Greater(Vector3.Dot(person.transform.forward, Vector3.left), 0.99f, "the pusher has turned to face it");

            view.Animate(At(0.75), 1);
            Assert.AreEqual(0f, BoundsOf(cage).min.y, 0.01f, "it slides on the floor to his socket, never lifted");
            view.Animate(At(0.999), 1);
            Vector3 ahead = cage.transform.position - person.transform.position; ahead.y = 0f;
            Assert.AreEqual(1.065f, Vector3.Dot(ahead, person.transform.forward), 0.1f, "at the push socket in front of him");
            Assert.AreEqual(0f, BoundsOf(cage).min.y, 0.01f);
        }

        [Test]
        public void APersonWithAPushSocketHoldsItsLoadOnTheFloorInFrontFacingTheTravel()
        {
            var (_, member, moving) = CarryingMember();
            var person = Instance(PusherModel);
            person.transform.SetPositionAndRotation(new Vector3(2f, 0.5f, 3f), Quaternion.Euler(0f, 90f, 0f));   // on a 0.5 m deck
            var view = person.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            Assert.IsTrue(view.PushesLoad, "the cage pusher's model pushes its load");
            var cage = Instance(CagePrefab);
            cage.transform.position = new Vector3(-5f, 1.3f, 0f);   // where its place left it, raised
            member.Carried[0].vItem = cage;

            view.Animate(moving, 1);
            Bounds b = BoundsOf(cage);
            Assert.AreEqual(0.5f, b.min.y, 0.01f, "the cage's bottom on the floor the pusher walks on, not lifted");
            Vector3 ahead = b.center - person.transform.position; ahead.y = 0f;
            Vector3 forward = person.transform.forward;
            Assert.AreEqual(1.065f, Vector3.Dot(ahead, forward), 0.1f, "in front of him, at the push socket");
            Assert.AreEqual(0f, Vector3.Cross(forward, ahead).magnitude, 0.05f, "straight ahead");
            Assert.Greater(DepthBehind(b, person.transform), 0.3f, "its closed side clear of the pusher");
            Assert.AreEqual(1f, Vector3.Dot(-cage.transform.forward, forward), 1e-3f,
                            "turned by the socket's yaw: its open side (local -Z) leads in the direction of travel");

            // the push clip sways the bones: the cage stays where the prefab's pose put it
            var socket = FindDeep(person.transform, "PushSocket");
            Vector3 was = cage.transform.position;
            socket.parent.localPosition += new Vector3(0.03f, 0.05f, 0.04f);
            view.Animate(moving, 1);
            Assert.AreEqual(0f, Vector3.Distance(was, cage.transform.position), 1e-4f, "steady on the floor");

            // a turn of the pusher turns the cage round him
            person.transform.rotation = Quaternion.Euler(0f, 200f, 0f);
            view.Animate(moving, 1);
            Assert.AreEqual(1f, Vector3.Dot(-cage.transform.forward, person.transform.forward), 1e-3f, "still leading with its open side");
            Assert.AreEqual(0.5f, BoundsOf(cage).min.y, 0.01f, "still on the floor");
        }

        // the near face of a box ahead of a person: its distance along his forward
        private static float DepthBehind(Bounds b, Transform person)
        {
            float near = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                near = Mathf.Min(near, Vector3.Dot(corner - person.position, person.forward));
            }
            return near;
        }

        [Test]
        public void APersonWithAPushSocketPlaysThePushClipWhileMovingLoaded()
        {
            var (_, member, _) = CarryingMember();
            var person = Instance(PusherModel);
            var view = person.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            bool loaded = PersonAnimator.Pushing(false, true, view);
            Assert.IsTrue(loaded, "pushing while it has a load");
            Assert.AreEqual(PersonAnimator.PushWalk,
                            PersonAnimator.ClipFor(PersonAnimator.Pose.Stand, true, true, loaded, null, false, false), "the push walk");
            Assert.AreEqual(PersonAnimator.Idle,
                            PersonAnimator.ClipFor(PersonAnimator.Pose.Stand, false, true, loaded, null, false, false),
                            "standing with it: hands free, not holding it up");
            bool empty = PersonAnimator.Pushing(false, false, view);
            Assert.IsFalse(empty, "walking back empty");
            Assert.AreEqual(PersonAnimator.Walk, PersonAnimator.ClipFor(PersonAnimator.Pose.Stand, true, false, empty, null, false, false));
        }

        [Test]
        public void AModelWithoutAPushSocketKeepsCarryingAtItsHands()
        {
            var (_, member, moving) = CarryingMember();
            var person = Make("Operator");
            var root = new GameObject("Root").transform;
            root.SetParent(person.transform, false);
            var hands = new GameObject("CarrySocket").transform;
            hands.SetParent(root, false);
            hands.localPosition = new Vector3(0f, 1.05f, 0.4f);
            var view = person.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            Assert.IsFalse(view.PushesLoad);
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            made.Add(box);
            box.transform.localScale = new Vector3(0.4f, 0.3f, 0.3f);
            member.Carried[0].vItem = box;

            view.Animate(moving, 1);
            Assert.AreEqual(1.05f, BoundsOf(box).min.y, 1e-3f, "its bottom at the hands");
            Assert.AreEqual(0.4f, box.transform.position.z, 1e-3f);
            bool pushing = PersonAnimator.Pushing(false, true, view);
            Assert.IsFalse(pushing);
            Assert.AreEqual(PersonAnimator.CarryWalk, PersonAnimator.ClipFor(PersonAnimator.Pose.Stand, true, true, pushing, null, false, false));
            Assert.IsTrue(PersonAnimator.Pushing(true, false, view), "a porter pushes whatever it has");

            // a vehicle with a deck keeps it, even with a PushSocket somewhere in its model
            var truck = Make("Truck");
            var deck = new GameObject("LoadSocket").transform;
            deck.SetParent(truck.transform, false);
            deck.localPosition = new Vector3(0f, 0.3f, 0f);
            new GameObject("PushSocket").transform.SetParent(truck.transform, false);
            var truckView = truck.AddComponent<UnityVehicleAnimator>();
            truckView.Bind(member, null, Vector3.zero);
            Assert.IsFalse(truckView.PushesLoad, "its LoadSocket first");
        }

        private static Transform FindDeep(Transform root, string n)
        {
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n); if (r != null) return r; }
            return null;
        }
    }
}
