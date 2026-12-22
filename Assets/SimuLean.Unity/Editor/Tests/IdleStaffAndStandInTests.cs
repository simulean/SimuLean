using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// People views beyond the service rule: idle members wait at the free staff places near their node (a staff base), the
    /// rest spaced, never on one spot, and give a place up to a member who works there; an element's generic stand-in steps
    /// aside for its own model; a person walking between two raised places goes down to the floor and up again.
    /// </summary>
    public class IdleStaffAndStandInTests
    {
        private static readonly Vector3 Far = new Vector3(-400f, 0f, 400f);   // away from anything else in the scene
        private readonly List<GameObject> made = new List<GameObject>();
        private readonly List<object> members = new List<object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var m in members) ServiceRule.ReleaseStaff(m);
            members.Clear();
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private GameObject Keep(GameObject go) { made.Add(go); return go; }

        private object Member() { var m = new object(); members.Add(m); return m; }

        private static float Flat(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

        // a staff base: two standing staff places 1.5 m apart, beside the node
        private (Transform root, Transform[] places) StaffBase()
        {
            var root = Keep(new GameObject("Staff Base")).transform;
            root.position = Far;
            var places = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                places[i] = new GameObject(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Stand, i)).transform;
                places[i].SetParent(root, false);
                places[i].localPosition = new Vector3(1f + 1.5f * i, 0f, 1f);
            }
            return (root, places);
        }

        [Test]
        public void IdleMembersTakeTheFreeStaffPlacesNearTheirNodeAndTheRestStandSpaced()
        {
            var (_, places) = StaffBase();
            var spots = new List<Vector3>();
            for (int i = 0; i < 5; i++) spots.Add(ServiceRule.RestPosition(Member(), "N Home", Far, null, out _));
            Assert.Less(Flat(spots[0], places[0].position), 0.01f, "the first waits at the nearest staff place");
            Assert.Less(Flat(spots[1], places[1].position), 0.01f, "the second at the next one");
            for (int i = 0; i < spots.Count; i++)
                for (int j = i + 1; j < spots.Count; j++)
                    Assert.Greater(Flat(spots[i], spots[j]), 0.45f, $"members {i} and {j} do not stand on each other");
            for (int i = 2; i < spots.Count; i++)
                foreach (var p in places) Assert.Greater(Flat(spots[i], p.position), 0.45f, "the block keeps the staff places clear");
        }

        [Test]
        public void TheWaitingBlockKeepsClearOfAPatientsPlace()
        {
            // a bay at a plain node: the patient's lying place on the node and a seat beside it, no staff place near
            var bay = Keep(new GameObject("Bay")).transform;
            bay.position = Far + new Vector3(0f, 0f, 40f);
            var lie = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
            lie.SetParent(bay, false);
            var seat = new GameObject(ServicePlaces.NameOf(PlaceRole.Companion, PlacePose.Sit, 0)).transform;
            seat.SetParent(bay, false);
            seat.localPosition = new Vector3(-0.7f, 0f, -0.7f);
            for (int i = 0; i < 3; i++)
            {
                Vector3 at = ServiceRule.RestPosition(Member(), "N Bay", bay.position, null, out _);
                Assert.Greater(Flat(at, lie.position), 0.45f, "an idle member does not wait on the patient");
                Assert.Greater(Flat(at, seat.position), 0.45f, "nor on the companion's seat");
            }
        }

        [Test]
        public void AnIdleMemberKeepsItsSpotWhileItWaits()
        {
            StaffBase();
            object a = Member(), b = Member(), c = Member();
            ServiceRule.RestPosition(a, "N Home", Far, null, out _);
            ServiceRule.RestPosition(b, "N Home", Far, null, out _);
            Vector3 cAt = ServiceRule.RestPosition(c, "N Home", Far, null, out _);
            Assert.AreEqual(cAt, ServiceRule.RestPosition(c, "N Home", Far, null, out _), "asked again, the same spot");
        }

        [Test]
        public void AMemberWhoWorksAtAPlaceTakesItFromAnIdleOne()
        {
            var (root, places) = StaffBase();
            object idle = Member(), worker = Member();
            Vector3 waiting = ServiceRule.RestPosition(idle, "N Home", Far, null, out _);
            Assert.Less(Flat(waiting, places[0].position), 0.01f);
            Vector3 working = ServiceRule.StaffPosition(root, worker, out _);
            Assert.Less(Flat(working, places[0].position), 0.01f, "the worker takes the first staff place");
            Vector3 moved = ServiceRule.RestPosition(idle, "N Home", Far, null, out _);
            Assert.Greater(Flat(moved, places[0].position), 0.45f, "the idle member steps aside");
        }

        [Test]
        public void TheStandInStepsAsideForTheElementsOwnModel()
        {
            var go = Keep(new GameObject("Station"));
            var body = new GameObject(StationModel.StandInChild);
            body.transform.SetParent(go.transform, false);
            var sm = go.AddComponent<StationModel>();
            sm.ApplyLook();
            Assert.IsTrue(body.activeSelf, "no model chosen: the stand-in shows");
            sm.custom = Keep(new GameObject("Own Model"));
            sm.ApplyLook();
            Assert.IsFalse(body.activeSelf, "an own model hides the stand-in");
            sm.custom = null;
            sm.look = StationModel.Look.None;
            sm.ApplyLook();
            Assert.IsFalse(body.activeSelf, "nothing drawn: no stand-in either");
            sm.look = StationModel.Look.Model;
            sm.ApplyLook();
            Assert.IsTrue(body.activeSelf, "back to no model: the stand-in shows again");
        }

        [Test]
        public void WithAnimatedPlaceMovesAWalkBetweenTwoRaisedPlacesGoesDownToTheFloorAndUp()
        {
            var go = Keep(new GameObject("Patient"));
            var person = go.AddComponent<PersonAnimator>();
            person.animatePlaceMoves = true;
            var walkTo = typeof(PersonAnimator).GetMethod("WalkToPlace", BindingFlags.NonPublic | BindingFlags.Instance);
            var pathField = typeof(PersonAnimator).GetField("path", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(walkTo); Assert.IsNotNull(pathField);

            // lying on a bed 0.8 m above the floor, then put on a table 0.9 m high 6 m away
            go.transform.position = Far + new Vector3(0f, 0.8f, 0f);
            person.NoteFloor(Far.y);
            walkTo.Invoke(person, new object[] { 0f });
            go.transform.position = Far + new Vector3(6f, 0.9f, 0f);
            person.NoteFloor(Far.y);
            walkTo.Invoke(person, new object[] { 0f });

            var path = (List<Vector3>)pathField.GetValue(person);
            Assert.GreaterOrEqual(path.Count, 3, "down, along, up");
            Assert.AreEqual(Far.y, path[0].y, 1e-4f, "it first goes down to the floor");
            Assert.Less(Flat(path[0], Far), 0.01f, "straight down from the bed");
            for (int i = 0; i < path.Count - 1; i++) Assert.AreEqual(Far.y, path[i].y, 1e-4f, $"point {i} on the floor");
            Assert.AreEqual(Far.y + 0.9f, path[path.Count - 1].y, 1e-4f, "and up onto the table at the end");
        }
    }
}
