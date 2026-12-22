using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The service rule: an item keeps the occupant place it took until it leaves and a newcomer takes the first free one;
    /// a person sits on a seat facing the element's front and walks in by the way in; the items beyond the places stand
    /// spaced in front, never on one spot; staff take one staff place each; an element without places keeps its layout.
    /// </summary>
    public class ServiceRuleTests
    {
        private static readonly Vector3 Far = new Vector3(300f, 0f, -300f);   // away from anything else in the scene
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private GameObject Keep(GameObject go) { made.Add(go); return go; }

        private static float Flat(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

        private static Transform Node(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        private Item Person(string name)
        {
            var p = Keep(new GameObject(name));
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(p.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.45f, 0.9f, 0.3f);
            p.transform.position = Far + new Vector3(0f, 0f, -30f);
            p.AddComponent<PersonAnimator>();
            return new Item(0) { vItem = p };
        }

        private static GameObject G(Item it) => (GameObject)it.vItem;

        // a waiting queue turned 90° with three seats along its +X, and a way in behind it
        private (UnityQueue q, Transform[] seats, Transform way) ChairQueue()
        {
            var go = Keep(new GameObject("Waiting"));
            go.transform.SetPositionAndRotation(Far, Quaternion.Euler(0f, 90f, 0f));
            var q = go.AddComponent<UnityQueue>();
            q.capacity = 10;
            var row = Node(go.transform, "Chairs", Vector3.zero);
            var seats = new Transform[3];
            for (int i = 0; i < 3; i++) seats[i] = Node(row, ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0), new Vector3(i * 0.6f, 0.46f, 0.3f));
            var way = Node(go.transform, ServicePlaces.WayInName, new Vector3(-2f, 0f, -1.5f));
            return (q, seats, way);
        }

        [Test]
        public void AnItemKeepsItsPlaceAndANewcomerTakesTheFirstFreeOne()
        {
            var (q, seats, _) = ChairQueue();
            Item a = Person("A"), b = Person("B"), c = Person("C"), d = Person("D");
            Assert.IsTrue(ServiceRule.Arrange(q, new[] { a, b, c }));
            for (int i = 0; i < 3; i++)
                Assert.Less(Flat(G(new[] { a, b, c }[i]).transform.position, seats[i].position), 0.2f, $"item {i} on seat {i}");
            Vector3 bAt = G(b).transform.position;
            ServiceRule.Arrange(q, new[] { b, c, d });   // the first one left
            Assert.AreEqual(bAt, G(b).transform.position, "the others do not move up");
            Assert.Less(Flat(G(d).transform.position, seats[0].position), 0.2f, "the newcomer takes the free seat");
            Assert.AreEqual(PersonAnimator.Pose.Sit, G(d).GetComponent<PersonAnimator>().pose, "a person sits on a seat");
            Vector3 front = -q.transform.forward;
            Assert.Greater(Vector3.Dot(G(d).transform.forward, front), 0.999f, "facing the element's front (−Z)");
        }

        [Test]
        public void TheItemsBeyondThePlacesStandSpacedInFront()
        {
            var (q, seats, _) = ChairQueue();
            var items = new List<Item>();
            for (int i = 0; i < 9; i++) items.Add(Person("P" + i));
            ServiceRule.Arrange(q, items);
            var over = items.GetRange(3, 6);
            for (int i = 0; i < over.Count; i++)
            {
                var p = G(over[i]);
                Assert.AreEqual(PersonAnimator.Pose.Stand, p.GetComponent<PersonAnimator>().pose);
                Vector3 rel = q.transform.InverseTransformPoint(p.transform.position);
                Assert.Less(rel.z, 0f, "in front of the element (its −Z)");
                foreach (var s in seats) Assert.Greater(Flat(p.transform.position, s.position), 0.5f, "not on a seat");
                for (int j = 0; j < i; j++)
                    Assert.GreaterOrEqual(Flat(p.transform.position, G(over[j]).transform.position), ServiceRule.OverflowSpacing - 1e-3f, "spaced, never on one spot");
                Assert.AreEqual(Far.y, p.transform.position.y, 1e-3f, "on the floor, never stacked");
            }
        }

        [Test]
        public void ByDefaultAPersonLeavingIsNotWalkedOut()
        {
            var (q, _, _) = ChairQueue();
            var a = Person("A");
            ServiceRule.Arrange(q, new[] { a });
            ServiceRule.Arrange(q, new Item[0]);   // it leaves
            Assert.IsNull(G(a).GetComponent<PersonAnimator>().TakeExitVia(), "no walk out: the move takes no model time");
        }

        [Test]
        public void WithAnimatedPlaceMovesANewcomerWalksInByTheWayInAndLeavesByIt()
        {
            var (q, _, way) = ChairQueue();
            var a = Person("A");
            G(a).GetComponent<PersonAnimator>().animatePlaceMoves = true;
            ServiceRule.Arrange(q, new[] { a });
            ServiceRule.Arrange(q, new Item[0]);   // it leaves
            Assert.AreEqual(way.position, G(a).GetComponent<PersonAnimator>().TakeExitVia(), "out by the way in (no way out)");
            Assert.AreEqual(PersonAnimator.Pose.Stand, G(a).GetComponent<PersonAnimator>().pose, "standing up");
        }

        [Test]
        public void AnElementWithoutPlacesKeepsItsOwnLayout()
        {
            var go = Keep(new GameObject("Plain"));
            go.transform.position = Far + new Vector3(10f, 0f, 0f);
            var q = go.AddComponent<UnityQueue>();
            Assert.IsFalse(ServiceRule.Applies(q));
            Assert.IsFalse(ServiceRule.Arrange(q, new[] { Person("A") }));
        }

        [Test]
        public void ABoxOnABenchStandsOnItsPlaceAndTheStaffAtTheirs()
        {
            var go = Keep(new GameObject("Bench"));
            go.transform.position = Far + new Vector3(20f, 0f, 0f);
            var m = go.AddComponent<UnityMultiServer>();
            var model = Node(go.transform, "BenchModel", Vector3.zero);
            var work = Node(model, ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Stand, 0), new Vector3(0f, 0.9f, 0f));
            var s0 = Node(model, ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0), new Vector3(-0.5f, 0f, -0.75f));
            var s1 = Node(model, ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 1), new Vector3(0.5f, 0f, -0.75f));
            s0.localRotation = s1.localRotation = Quaternion.Euler(0f, 180f, 0f);   // in front of the bench, looking into it
            var box = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            box.transform.localScale = Vector3.one * 0.4f;
            var item = new Item(0) { vItem = box };
            Assert.IsTrue(ServiceRule.Arrange(m, new[] { item }));
            Assert.Less(Vector3.Distance(box.transform.position, work.position + Vector3.up * 0.2f), 0.01f, "its bottom on the bench's place");

            object first = new object(), second = new object(), third = new object(), fourth = new object();
            Assert.AreEqual(s0.position, ServiceRule.StaffPosition(m, first, out Vector3 face));
            Assert.Greater(Vector3.Dot((face - s0.position).normalized, model.forward), 0.999f,
                           "facing its place's −Z: into the bench");
            Assert.AreEqual(s1.position, ServiceRule.StaffPosition(m, second, out _), "the next member takes the next place");
            Assert.AreEqual(s0.position, ServiceRule.StaffPosition(m, first, out _), "a member keeps its place");
            Vector3 extra = ServiceRule.StaffPosition(m, third, out _);
            Assert.Greater(Flat(extra, s0.position), 0.3f); Assert.Greater(Flat(extra, s1.position), 0.3f);
            Vector3 extra2 = ServiceRule.StaffPosition(m, fourth, out _);
            Assert.Greater(Flat(extra, extra2), 0.5f, "members beyond the places stand side by side, not on one spot");
            Assert.AreEqual(extra, ServiceRule.StaffPosition(m, third, out _), "a member beyond the places keeps its spot");
            ServiceRule.ReleaseStaff(fourth);
            ServiceRule.ReleaseStaff(first);
            Assert.AreEqual(s0.position, ServiceRule.StaffPosition(m, third, out _), "a place left is free for another");
            ServiceRule.ReleaseStaff(second); ServiceRule.ReleaseStaff(third);
        }

        [Test]
        public void AQueueOverChairsListedAsPlaceModelsSeatsItsPeople()
        {
            var row = Keep(new GameObject("Seat row"));
            row.transform.position = Far + new Vector3(30f, 0f, 2f);
            var seat = Node(row.transform, ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0), new Vector3(0f, 0.46f, 0f));
            var go = Keep(new GameObject("Waiting B"));
            go.transform.position = Far + new Vector3(30f, 0f, 0f);
            var q = go.AddComponent<UnityQueue>();
            q.placeModels.Add(row.transform);
            var a = Person("A");
            Assert.IsTrue(ServiceRule.Arrange(q, new[] { a }));
            Assert.Less(Flat(G(a).transform.position, seat.position), 0.2f);
            CollectionAssert.AreEqual(new[] { seat }, q.Seats());
        }
    }

    internal static class VectorTestExtensions
    {
        public static Vector3 WithY0(this Vector3 v) { v.y = 0f; return v; }
    }
}
