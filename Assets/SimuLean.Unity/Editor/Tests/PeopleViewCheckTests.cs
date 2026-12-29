using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The people figures of a view check (<see cref="PeopleViewCheck"/>) on a small scene of their own: a waiting queue
    /// over a row of chairs (seat places) with people drawn piled on one seat, standing off the seats and beyond them,
    /// a patient on a couch drawn standing, a wall in someone's way, and a person drawn far from where it stood a frame
    /// before.
    /// </summary>
    public class PeopleViewCheckTests
    {
        // a person: a PersonAnimator (no clips: it draws standing) with a body to show, feet at its origin
        private static GameObject Person(TestScene test, string name, Vector3 feet)
        {
            var go = new GameObject(name);
            go.transform.SetParent(test.Root.transform);
            go.transform.position = feet;
            go.AddComponent<PersonAnimator>();
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.transform.SetParent(go.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.4f, 0.9f, 0.4f);
            return go;
        }

        private static ViewStateCheck.ItemView Drawn(GameObject person, string holder)
            => new ViewStateCheck.ItemView
            {
                Name = person.name, Visual = person, Shown = true, Holder = holder,
                Box = new Bounds(person.transform.position + Vector3.up * 0.9f, new Vector3(0.4f, 1.8f, 0.4f)),
            };

        // a waiting area: a queue whose model is a row of three chairs 1 m apart along +X
        private static ViewStateCheck.ElementView Chairs(TestScene test, out List<Transform> seats)
        {
            var queue = test.Make<UnityQueue>("Waiting");
            seats = new List<Transform>();
            for (int k = 0; k < 3; k++)
            {
                var seat = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0)).transform;
                seat.SetParent(queue.transform, false);
                seat.localPosition = new Vector3(k, 0.45f, 0f);
                seats.Add(seat);
            }
            return new ViewStateCheck.ElementView { Object = queue.gameObject, Name = "Waiting", Type = "Queue" };
        }

        private static int Of(PeopleViewCheck.Tally t, string obj, int figure)
            => t.ByObject.TryGetValue(obj, out var row) ? row[figure] : 0;

        [Test]
        public void PeoplePiledOnASeatOffTheSeatsAndBeyondThemAreCountedForTheirQueue()
        {
            using (var test = new TestScene("Model"))
            {
                var waiting = Chairs(test, out var seats);
                Vector3 seat0 = new Vector3(seats[0].position.x, 0f, seats[0].position.z);
                var a = Person(test, "Patient#1", seat0);
                var b = Person(test, "Patient#2", seat0 + new Vector3(0.1f, 0f, 0f));   // on the same seat: a pile
                var c = Person(test, "Patient#3", seats[1].position - Vector3.up * 0.45f + new Vector3(0f, 0f, -0.12f));   // seated on the second
                var d = Person(test, "Patient#4", new Vector3(0f, 0f, -3f));            // 3 m in front of the chairs
                foreach (var p in new[] { a, b, c, d }) waiting.Items.Add(Drawn(p, "Waiting"));
                var snap = new ViewStateCheck.Snapshot();
                snap.Elements.Add(waiting);

                var tally = new PeopleViewCheck.Tally();
                tally.Take(snap, null);

                Assert.AreEqual(4, tally.MostPeople, "the four people drawn");
                Assert.AreEqual(2, Of(tally, "Waiting", PeopleViewCheck.Piles), "the two on one seat, closer than 0.4 m");
                Assert.AreEqual(0, Of(tally, "Waiting", PeopleViewCheck.OffPlace), "the one 3 m from every seat is beyond the seats: overflow, not off its place");
                Assert.AreEqual(1, Of(tally, "Waiting", PeopleViewCheck.Overflow), "four people, three seats");
                Assert.AreEqual(0, Of(tally, "Waiting", PeopleViewCheck.PoseMismatch), "standing where nothing asks them to lie");
                Assert.AreEqual(0, tally.Overall[PeopleViewCheck.InObstacle], "no walk grid and no walls");

                var answer = tally.Answer(false);
                Assert.AreEqual(2, ((Dictionary<string, object>)answer["totals"])["piles"]);
                StringAssert.StartsWith("Waiting: piles 2, overflow 1", (string)((List<object>)answer["byObject"])[0]);
            }
        }

        [Test]
        public void PeopleHiddenByALabelAreNotPassed()
        {
            using (var test = new TestScene("Model"))
            {
                var waiting = Chairs(test, out var seats);
                waiting.Items.Add(Drawn(Person(test, "Patient#1", new Vector3(seats[0].position.x, 0f, seats[0].position.z)), "Waiting"));
                var snap = new ViewStateCheck.Snapshot();
                snap.Elements.Add(waiting);
                string Verdict()
                {
                    var tally = new PeopleViewCheck.Tally();
                    tally.Take(snap, null);
                    return (string)tally.Answer(false)["verdict"];
                }
                Assert.AreEqual("pass", Verdict(), "everybody seen");

                var hidden = new ViewStateCheck.ElementView { Object = test.Make<UnityQueue>("Behind").gameObject, Name = "Behind", LabelHides = true };
                for (int k = 2; k <= 6; k++)
                {
                    var item = Drawn(Person(test, "Patient#" + k, new Vector3(k * 3f, 0f, 9f)), "Behind");
                    item.Shown = false;
                    item.Box = null;
                    hidden.Items.Add(item);
                }
                snap.Elements.Add(hidden);
                StringAssert.StartsWith("incomplete: 5 not checked: hidden by a label (at Behind)", Verdict());
                snap.Elements.Remove(waiting);
                StringAssert.StartsWith("nothing checked: 5 not checked", Verdict());
                snap.Elements.Clear();
                StringAssert.StartsWith("nothing checked: nobody", Verdict());
            }
        }

        [Test]
        public void AMemberDrawnAtWorkAwayFromItsStationIsNotPassed()
        {
            using (var test = new TestScene("Model"))
            {
                var desk = new ViewStateCheck.ElementView
                {
                    Object = test.Make<UnityMultiServer>("Desk 1").gameObject, Name = "Desk 1", Type = "MultiServer",
                    Plan = new ModelLayout.Footprint(Vector2.zero, 0f, new Vector2(1f, 0.5f), 0f, 1f),
                };
                string Verdict(string travel, Vector3 feet, string worksAt = "Desk 1", Vector3? node = null)
                {
                    var agent = Person(test, "Agent", feet);
                    var team = new ViewStateCheck.TeamView { Name = "Agents", Travel = travel };
                    team.Members.Add(new ViewStateCheck.MemberView { Name = "Agents_1", View = agent, WorksAt = worksAt, Place = node });
                    var snap = new ViewStateCheck.Snapshot();
                    snap.Elements.Add(desk);
                    snap.Teams.Add(team);
                    var tally = new PeopleViewCheck.Tally();
                    tally.Take(snap, null);
                    return (string)tally.Answer(false)["verdict"];
                }
                var far = new Vector3(0f, 0f, 8.5f);
                string said = Verdict("Abstract", far);
                StringAssert.StartsWith("incomplete: 1 drawn at work away from the station, up to 8 m (Agents at Desk 1)", said);
                StringAssert.Contains("travel = Straight", said);
                StringAssert.StartsWith("fail: 1 drawn at work away", Verdict("Straight", far));
                Assert.AreEqual("pass", Verdict("Abstract", new Vector3(0f, 0f, 1.2f)), "beside its desk");
                Assert.AreEqual("pass", Verdict("Abstract", far, worksAt: null), "with no work it may stand anywhere");
                Assert.AreEqual("pass", Verdict("Network", far, node: far), "at the node of the station, off it on purpose");
            }
        }

        [Test]
        public void APatientOnACouchDrawnStandingIsAPoseMismatch()
        {
            using (var test = new TestScene("Model"))
            {
                var box = test.Make<UnityQueue>("Exam Box");
                var socket = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
                socket.SetParent(box.transform, false);
                socket.localPosition = new Vector3(0f, 0.7f, 0f);
                var patient = Person(test, "Patient#7", socket.position);
                var e = new ViewStateCheck.ElementView { Object = box.gameObject, Name = "Exam Box" };
                e.Items.Add(Drawn(patient, "Exam Box"));
                var snap = new ViewStateCheck.Snapshot();
                snap.Elements.Add(e);

                var tally = new PeopleViewCheck.Tally();
                tally.Take(snap, null);
                Assert.AreEqual(1, Of(tally, "Exam Box", PeopleViewCheck.PoseMismatch), "on the couch's socket, drawn standing (no lying clip)");
                Assert.AreEqual(0, Of(tally, "Exam Box", PeopleViewCheck.OffPlace), "at its place");
            }
        }

        [Test]
        public void APersonStandingInAWallAndOneDrawnFarSinceTheLastFrameAreCounted()
        {
            using (var test = new TestScene("Model"))
            {
                var waiting = Chairs(test, out _);
                var walker = Person(test, "Patient#9", new Vector3(5.1f, 0f, 0.1f));
                waiting.Items.Add(Drawn(walker, "Waiting"));
                var snap = new ViewStateCheck.Snapshot();
                snap.Elements.Add(waiting);

                // a wall cell where the walker stands (a grid of 1 m cells from (0, 0))
                var grid = new WalkGrid(0, 0, 1, 10, 4);
                grid.SetWalkable(5, 0, false);
                var tally = new PeopleViewCheck.Tally { Obstacles = new PeopleViewCheck.Obstacles() };
                tally.Obstacles.Grids.Add(grid);
                tally.Take(snap, null);
                Assert.AreEqual(1, Of(tally, "Waiting", PeopleViewCheck.InObstacle), "standing in a blocked cell");

                // frames: 1 m in a model second is a walk; 6 m in the next is faster than anyone walks; 50 m is past the cap
                var views = new[] { walker };
                tally.Frame(0, views);
                walker.transform.position += new Vector3(1f, 0f, 0f);
                tally.Frame(1, views);
                Assert.AreEqual(0, tally.Overall[PeopleViewCheck.Jumps], "a walk");
                walker.transform.position += new Vector3(6f, 0f, 0f);
                tally.Frame(2, views);
                walker.transform.position += new Vector3(0f, 0f, 50f);
                tally.Frame(200, views);
                Assert.AreEqual(2, Of(tally, "Waiting", PeopleViewCheck.Jumps), "too fast, then too far; the holder of the last sample");
            }
        }

        private static PeopleViewCheck.Person AsPerson(GameObject view, string holder, PersonAnimator.Pose pose)
            => new PeopleViewCheck.Person
            {
                View = view, Name = view.name, Holder = holder, Feet = view.transform.position, AtRest = true, Drawn = pose,
                OnCarrier = ItemCarrier.Of(view) != null,
            };

        [Test]
        public void APersonLyingWithNothingUnderItAndOneLyingAgainstItsPlaceAreCounted()
        {
            using (var test = new TestScene("Model"))
            {
                var box = test.Make<UnityQueue>("Exam Box");
                var couch = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
                couch.SetParent(box.transform, false);
                couch.localPosition = new Vector3(0f, 0.7f, 0f);
                var onCouch = Person(test, "Patient#1", couch.position);
                onCouch.transform.rotation = ServiceRule.LyingRotation(couch);
                var reversed = Person(test, "Patient#2", couch.position + new Vector3(0.1f, 0f, 0f));
                reversed.transform.rotation = Quaternion.LookRotation(ServiceRule.HeadOf(couch), Vector3.up);   // head at its foot end
                var onFloor = Person(test, "Patient#3", couch.position + new Vector3(5f, -0.7f, 0f));

                var tally = new PeopleViewCheck.Tally();
                tally.Take(new List<PeopleViewCheck.Person>
                {
                    AsPerson(onCouch, "Exam Box", PersonAnimator.Pose.Lie), AsPerson(reversed, "Exam Box", PersonAnimator.Pose.Lie),
                    AsPerson(onFloor, "Exam Box", PersonAnimator.Pose.Lie),
                }, new ViewStateCheck.Snapshot(), null);
                Assert.AreEqual(1, Of(tally, "Exam Box", PeopleViewCheck.LyingUnsupported), "the one on the floor: nothing under it");
                Assert.AreEqual(1, Of(tally, "Exam Box", PeopleViewCheck.HeadReversed), "the head at the couch's foot end");
            }
        }

        [Test]
        public void APersonInTheAirOneInsideFurnitureAndTwoCarriersOnOneSpotAreCounted()
        {
            using (var test = new TestScene("Model"))
            {
                Vector3 o = test.Root.transform.position;
                var up = Person(test, "Patient#4", o + new Vector3(0.5f, 1.2f, 0.5f));
                var inDesk = Person(test, "Patient#5", o + new Vector3(3.5f, 0f, 1.5f));
                var bedA = Person(test, "Patient#6", o + new Vector3(6f, 0f, 0.5f));
                var bedB = Person(test, "Patient#7", o + new Vector3(6.2f, 0f, 0.5f));
                foreach (var b in new[] { bedA, bedB })
                {
                    var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    c.name = ItemCarrier.CarrierChild;
                    c.transform.SetParent(b.transform, false);
                    c.transform.localScale = new Vector3(0.9f, 0.6f, 2f);
                }
                var furniture = new WalkGrid(o.x, o.z, 1, 10, 4, o.y);
                foreach (var (x, z) in new[] { (3, 1), (2, 1), (4, 1), (3, 0), (3, 2) }) furniture.SetWalkable(x, z, false);   // a desk, the feet well inside
                var tally = new PeopleViewCheck.Tally { Furniture = furniture };
                var snapshot = new ViewStateCheck.Snapshot { DefaultGround = o.y };
                tally.Take(new List<PeopleViewCheck.Person>
                {
                    AsPerson(up, "Ward", PersonAnimator.Pose.Stand), AsPerson(inDesk, "Ward", PersonAnimator.Pose.Stand),
                    AsPerson(bedA, "Ward", PersonAnimator.Pose.Lie), AsPerson(bedB, "Ward", PersonAnimator.Pose.Lie),
                }, snapshot, null);
                Assert.AreEqual(1, Of(tally, "Ward", PeopleViewCheck.Floating), "the one in the air, no place under it");
                Assert.AreEqual(1, Of(tally, "Ward", PeopleViewCheck.InFurniture), "the one standing inside the desk");
                Assert.AreEqual(2, Of(tally, "Ward", PeopleViewCheck.CarriersOverlap), "two beds on one spot");
                Assert.AreEqual(0, Of(tally, "Ward", PeopleViewCheck.LyingUnsupported), "the two on their beds");
                StringAssert.StartsWith("fail", (string)tally.Answer(false)["verdict"], "over the limits in one sample");
            }
        }

        [Test]
        public void AWheelchairDrawnInsideFurnitureIsCountedEvenAtItsCouch()
        {
            using (var test = new TestScene("Model"))
            {
                Vector3 o = test.Root.transform.position;
                var couch = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0)).transform;
                couch.SetParent(test.Root.transform, false);
                couch.position = o + new Vector3(3.5f, 0.7f, 1.5f);
                var inCouch = Person(test, "Patient#8", o + new Vector3(3.5f, 0f, 1.5f));
                var beside = Person(test, "Patient#9", o + new Vector3(6.5f, 0f, 1.5f));
                foreach (var p in new[] { inCouch, beside })
                {
                    var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    c.name = ItemCarrier.CarrierChild;
                    c.transform.SetParent(p.transform, false);
                    c.transform.localScale = new Vector3(0.65f, 0.9f, 1f);
                }
                var furniture = new WalkGrid(o.x, o.z, 1, 10, 4, o.y);
                foreach (var (x, z) in new[] { (3, 1), (2, 1), (4, 1), (3, 0), (3, 2) }) furniture.SetWalkable(x, z, false);
                var tally = new PeopleViewCheck.Tally { Furniture = furniture };
                tally.Take(new List<PeopleViewCheck.Person>
                {
                    AsPerson(inCouch, "Triage", PersonAnimator.Pose.Sit), AsPerson(beside, "Triage", PersonAnimator.Pose.Sit),
                }, new ViewStateCheck.Snapshot { DefaultGround = o.y }, null);
                Assert.AreEqual(1, Of(tally, "Triage", PeopleViewCheck.InFurniture), "the wheelchair inside the couch, not the one beside it");
            }
        }

        [Test]
        public void TheVerdictReadsTheTotalsPerSampleAgainstTheLimits()
        {
            var totals = new int[PeopleViewCheck.Figures.Length];
            Assert.IsEmpty(PeopleViewCheck.Verdict(totals, 10));
            totals[PeopleViewCheck.Stacked] = 1000;
            totals[PeopleViewCheck.Overflow] = 1000;
            Assert.IsEmpty(PeopleViewCheck.Verdict(totals, 10), "stacked and overflow are layouts: no limit");
            totals[PeopleViewCheck.Floating] = 2;
            StringAssert.StartsWith("floating 0.2 a sample", PeopleViewCheck.Verdict(totals, 10).Single());
        }

        [Test]
        public void AnItemDrawnOnAnotherItemWithoutACarrierIsStackedButOneOnTheFloorBesideItIsNot()
        {
            var e = new ViewStateCheck.ElementView { Name = "Buffer" };
            ViewStateCheck.ItemView Box(string name, Vector3 centre)
                => new ViewStateCheck.ItemView { Name = name, Box = new Bounds(centre, Vector3.one * 0.5f), Shown = true, Holder = "Buffer" };
            e.Items.Add(Box("Box#1", new Vector3(0f, 0.25f, 0f)));
            e.Items.Add(Box("Box#2", new Vector3(0.1f, 0.75f, 0f)));   // on Box#1
            e.Items.Add(Box("Box#3", new Vector3(2f, 0.25f, 0f)));     // on the floor
            var snap = new ViewStateCheck.Snapshot();
            snap.Elements.Add(e);
            var stacked = PeopleViewCheck.StackedItems(snap, new LayoutCheck.Layout()).ToList();
            Assert.AreEqual(1, stacked.Count);
            Assert.AreEqual("Box#2", stacked[0].item.Name);
        }
    }
}
