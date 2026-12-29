using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The conveyor check and the route: <c>simulean_model section=conveyors</c> (<see cref="ConveyorLayout"/>) reports the
    /// joints of lanes drawn by their own bed that are wrong, each with the connect that clears it (the joiner's dry run);
    /// <c>simulean_add_element route=</c> lays one lane whose bed is shaped by the centre line (<see cref="ConveyorRoute"/>).
    /// Each test builds its lanes in a scene of its own, far from the origin.
    /// </summary>
    public class ConveyorLayoutTests : SceneTestFixture
    {
        private const string Root = "ConveyorModel";
        protected override string RootName => Root;

        private static readonly Vector3 Away = new Vector3(7000f, 0f, 7000f);
        private const float Mm = 0.003f;
        private const float Carton = 0.76f, Top = 0.85f;

        private static JObject J(object answer) => (JObject)answer;

        // a Conveyor (the Library's preset) with its exit at Away + exit, its flow turned by yaw (0 = +X, 90 = −Z, −90 = +Z)
        private UnityLengthLimitedQueue Lane(string name, Vector3 exit, float yaw, float length, float width = Carton)
        {
            var entry = SimuLeanWindow.CollectEntries().First(x => x.Name == "Conveyor");
            var go = SimuLeanWindow.Place(entry, Away + exit, Test.Root.transform);
            go.name = name;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var lane = go.GetComponent<UnityLengthLimitedQueue>();
            lane.laneLengths[0] = length;
            lane.speed = 0.5f;
            lane.itemHeight = Top;
            var bed = go.GetComponentInChildren<UnityRollerConveyor>();
            bed.width = width;
            bed.bedHeight = Top;
            bed.Rebuild();
            lane.FitLaneViews();
            return lane;
        }

        private static JObject Connect(string from, string to, string piece = "auto") => J(SimuLeanCommands.Connect(from, to, piece));

        private static List<ConveyorLayout.Problem> Problems() => ConveyorLayout.Check(ConveyorLayout.Bodies(GameObject.Find(Root)));

        private static string Describe(IEnumerable<ConveyorLayout.Problem> problems) => string.Join(" | ", problems.Select(p => p.ToString()));

        private static string P(float x, float z) => $"{(Away.x + x).ToString(CultureInfo.InvariantCulture)},{(Away.z + z).ToString(CultureInfo.InvariantCulture)}";

        // ── a route ─────────────────────────────────────────────────────────

        [Test]
        public void ARouteLaysOneLaneWhoseBedTurnsOnAnArcAtEachCorner()
        {
            var answer = J(SimuLeanCommands.AddElement("Conveyor", "Rt", parent: Root, route: $"{P(0, 0)};{P(6, 0)};{P(6, -6)};{P(12, -6)}"));
            Assert.IsEmpty(answer["errors"], answer.ToString());
            var lane = GameObject.Find("Rt").GetComponent<UnityLengthLimitedQueue>();
            var bed = ConveyorLayout.StraightOf(lane);
            float r = ConveyorJoiner.CurveRadius(Carton);
            CollectionAssert.AreEqual(new[] { ConveyorSegmentKind.Straight, ConveyorSegmentKind.Arc, ConveyorSegmentKind.Straight, ConveyorSegmentKind.Arc, ConveyorSegmentKind.Straight },
                                      bed.segments.Select(s => s.kind).ToArray());
            Assert.IsTrue(bed.segments[1].right, "the flow turns right from +X to −Z");
            Assert.IsFalse(bed.segments[3].right, "then left back to +X");
            float expected = 18f - 4f * r + Mathf.PI * r;
            Assert.AreEqual(expected, lane.laneLengths[0], Mm, "the length is the centre line's");
            Assert.AreEqual(Top, bed.bedHeight, Mm);
            var body = ConveyorLayout.LaneBody(lane);
            Assert.AreEqual(Away.x + 12f, body.Exit.x, Mm, "its bed ends at the last point");
            Assert.AreEqual(Away.z - 6f, body.Exit.z, Mm);
            Assert.AreEqual(Away.x + 12f, lane.transform.position.x, Mm, "the lane's exit at the last point");
            Assert.IsEmpty(Problems().Where(p => p.Warning), Describe(Problems()));
        }

        [Test]
        public void WhatStandsInsideTheTurnOfABeltDoesNotOverlapItAndWhatStandsOnItDoes()
        {
            SimuLeanCommands.AddElement("Conveyor", "Turn", parent: Root, route: $"{P(0, 0)};{P(10, 0)};{P(10, -10)}");
            SimuLeanCommands.AddElement("UnityQueue", "Table", Away.x + 4, 0, Away.z - 6, Root);
            var table = GameObject.Find("Table").transform;
            List<string> Told(float x, float z)
            {
                table.position = Away + new Vector3(x, 0f, z);
                return ModelLayout.Overlaps(GameObject.Find(Root), new[] { "Table" });
            }
            Assert.IsEmpty(Told(4, -6), "more than 3 m clear of either straight");
            Assert.AreEqual(1, Told(5, 0).Count, "on the first straight");
            Assert.AreEqual(1, Told(10, -5).Count, "on the second");

            // the same for a flow drawn across the inside of the turn, and for the gap to the belt
            SimuLeanCommands.AddElement("UnityQueue", "Next", Away.x + 4, 0, Away.z - 9, Root);
            SimuLeanCommands.Connect("Table", "Next");
            table.position = Away + new Vector3(4f, 0f, -6f);
            bool Says(LayoutCheck.ProblemKind kind) => LayoutCheck.CrossingConnections(LayoutCheck.Of()).Concat(LayoutCheck.NarrowGaps(LayoutCheck.Of()))
                                                                  .Any(p => p.Kind == kind && p.Names(new[] { "Turn" }));
            Assert.IsFalse(Says(LayoutCheck.ProblemKind.CrossingConnection), "the flow stays inside the turn");
            Assert.IsFalse(Says(LayoutCheck.ProblemKind.NarrowGap), "far from both straights");
            table.position = Away + new Vector3(4f, 0f, 5f);
            Assert.IsTrue(Says(LayoutCheck.ProblemKind.CrossingConnection), "across the first straight");
            GameObject.Find("Turn").transform.position += new Vector3(0f, 0f, 20f);
            Assert.IsEmpty(Told(10, -5), "the belt moved away");
        }

        [Test]
        public void ARouteTurningAnyAngleLaysAnArcOfThatAngle()
        {
            SimuLeanCommands.AddElement("Conveyor", "Ra", parent: Root, route: $"{P(0, 0)};{P(6, 0)};{P(10, 4)}", laneWidth: 0.56f);
            var bed = ConveyorLayout.StraightOf(GameObject.Find("Ra").GetComponent<UnityLengthLimitedQueue>());
            var arc = bed.segments.Single(s => s.kind == ConveyorSegmentKind.Arc);
            Assert.AreEqual(45f, arc.angle, 0.01f);
            Assert.IsFalse(arc.right, "from +X towards +Z is a left turn");
            Assert.AreEqual(ConveyorJoiner.CurveRadius(0.56f), arc.radius, Mm, "the joiner's radius for the lane's width");
            Assert.AreEqual(0.56f, bed.width, Mm);
        }

        [Test]
        public void ARouteThatCannotBeLaidIsRefusedAndPlacesNothing()
        {
            var tooShort = Assert.Throws<System.ArgumentException>(() =>
                SimuLeanCommands.AddElement("Conveyor", "Rs", parent: Root, route: $"{P(0, 0)};{P(6, 0)};{P(6, -0.5f)};{P(12, -0.5f)}"));
            StringAssert.Contains("shorter than the arcs", tooShort.Message);
            Assert.IsNull(GameObject.Find("Rs"), "a refused route places nothing");
            var uTurn = Assert.Throws<System.ArgumentException>(() =>
                SimuLeanCommands.AddElement("Conveyor", "Ru", parent: Root, route: $"{P(0, 0)};{P(6, 0)};{P(0, 0.2f)}"));
            StringAssert.Contains("U-turn", uTurn.Message);
            Assert.IsNull(GameObject.Find("Ru"));
        }

        // ── joints ──────────────────────────────────────────────────────────

        [Test]
        public void AnInLineGapIsClosedByTheLaneBefore()
        {
            var a = Lane("GA", Vector3.zero, 0f, 6f);
            var b = Lane("GB", new Vector3(4.5f, 0f, 0f), 0f, 4f);
            Assert.IsTrue(ConveyorLayout.Joint(ConveyorLayout.LaneBody(a), ConveyorLayout.LaneBody(b)).Any(p => p.Kind == ConveyorLayout.ProblemKind.Gap),
                          "a gap of 0.5 m before");
            Connect("GA", "GB");
            Assert.AreEqual(6.5f, a.laneLengths[0], Mm);
            Assert.IsEmpty(Problems().Where(p => p.Warning), Describe(Problems()));
        }

        [Test]
        public void AnInLineSideOffsetIsClosedByMovingTheLaneAfterOntoTheLine()
        {
            var a = Lane("OA", Vector3.zero, 0f, 4f);
            var b = Lane("OB", new Vector3(4.03f, 0f, 0.06f), 0f, 4f);   // 0.03 m apart and 0.06 m to the side
            Connect("OA", "OB", "none");
            Assert.IsNotNull(Problems().First(p => p.Kind == ConveyorLayout.ProblemKind.SideOffset).Fix, Describe(Problems()));
            Connect("OA", "OB");
            Assert.AreEqual(Away.z, b.transform.position.z, Mm);
            Assert.AreEqual(4.03f, a.laneLengths[0], Mm);
            Assert.AreEqual(4f, b.laneLengths[0], Mm, "moved whole: its length kept");
            Assert.IsEmpty(Problems().Where(p => p.Warning), Describe(Problems()));
        }

        [Test]
        public void ALaneWhoseEndLandsOnTheSideOfAnotherLaneIsASideJointWithoutATransfer()
        {
            Lane("Run Past", new Vector3(3f, 0f, 0f), 0f, 6f);                 // along +X from x = −3 to 3
            Lane("Into Side", new Vector3(0f, 0f, Carton / 2f), 90f, 4f);     // along −Z, ending at its side frame
            var side = Problems().Where(p => p.Kind == ConveyorLayout.ProblemKind.SideJoint).ToList();
            Assert.AreEqual(1, side.Count, Describe(Problems()));
            StringAssert.Contains("The end of 'Into Side' lands on the side of 'Run Past'", side[0].Text);
            Assert.AreEqual("simulean_connect from='Into Side' to='Run Past'", side[0].Fix);
            Connect("Into Side", "Run Past");
            Assert.IsNotNull(GameObject.Find("Run Past Merge")?.GetComponent<UnityTransfer>(), "the connect splits the run round a side Transfer");
            Assert.IsEmpty(Problems().Where(p => p.Warning), Describe(Problems()));
        }

        [Test]
        public void TheChecksFixesAreAllAcceptedByConnectAndClearAHandLaidLine()
        {
            // a hand-laid line of 0.65 m lanes: a heading change without a Transfer, an in-line joint with a gap and an offset,
            // and a spur starting on a lane's side
            const float w = 0.65f;
            Lane("W1", Vector3.zero, 0f, 5f, w);
            Lane("W2", new Vector3(0.3f, 0f, -5f), 90f, 4.5f, w);
            Lane("W3", new Vector3(0.35f, 0f, -9.3f), 90f, 4f, w);
            Lane("WSpur", new Vector3(3.5f, 0f, -7.3f), 0f, 3f, w);
            foreach (var (f, t) in new[] { ("W1", "W2"), ("W2", "W3"), ("W3", "WSpur") })
                Connect(f, t, "none");
            var kinds = Problems().Where(p => p.Warning).Select(p => p.Kind).ToList();
            CollectionAssert.IsSubsetOf(new[] { ConveyorLayout.ProblemKind.MissingCorner, ConveyorLayout.ProblemKind.Gap, ConveyorLayout.ProblemKind.SideOffset,
                                                ConveyorLayout.ProblemKind.SideJoint }, kinds, Describe(Problems()));
            var fix = new System.Text.RegularExpressions.Regex(@"^simulean_connect from=('(?<from>[^']*)'|(?<from>\S+)) to=('(?<to>[^']*)'|(?<to>\S+))$");
            var applied = new List<string>();
            for (int step = 0; step < 10; step++)
            {
                var warnings = Problems().Where(p => p.Warning).ToList();
                if (warnings.Count == 0) break;
                var p0 = warnings[0];
                Assert.IsNotNull(p0.Fix, $"every warning of a hand-laid line has a fix: {p0} (applied: {string.Join(" ; ", applied)})");
                var m = fix.Match(p0.Fix);
                Assert.IsTrue(m.Success, "a connect: " + p0.Fix);
                var answer = Connect(m.Groups["from"].Value, m.Groups["to"].Value);   // throws if refused
                Assert.IsNotNull(answer["conveyor"], $"'{p0.Fix}' lays something: {answer}");
                applied.Add(p0.Fix);
            }
            Assert.IsEmpty(Problems().Where(p => p.Warning), Describe(Problems()) + " (applied: " + string.Join(" ; ", applied) + ")");
            Assert.AreEqual(2, UnityCompat.FindAll<UnityTransfer>(true).Count(t => t.transform.IsChildOf(Test.Root.transform)), "a corner and a divert");
        }

        [Test]
        public void APieceBetweenElementsThatAreNotConveyorsIsRefusedUnchanged()
        {
            var q = Test.Make<UnityQueue>("PQ");
            var sink = Test.Make<UnitySink>("PS");
            var refused = Assert.Throws<System.ArgumentException>(() => Connect("PQ", "PS", "transfer"));
            StringAssert.Contains("Nothing changed", refused.Message);
            Assert.IsFalse(q.nextElements.Contains(sink));
            Connect("PQ", "PS");
            Assert.IsTrue(q.nextElements.Contains(sink), "auto connects them only");
        }

        // ── the check ───────────────────────────────────────────────────────

        [Test]
        public void TheCheckReportsEachBadJointOnce()
        {
            Lane("KA", Vector3.zero, 0f, 4f);
            Lane("KB", new Vector3(4.5f, 0f, 0f), 0f, 4f);                        // a gap of 0.5
            Lane("KC", new Vector3(8.2f, 0f, 0.05f), 0f, 4f);                     // overlap 0.3 and 0.05 sideways
            Lane("KD", new Vector3(12.2f, 0.2f, 0.05f), 0f, 4f);                  // a step of 0.2
            Connect("KA", "KB", "none");
            Connect("KB", "KC", "none");
            Connect("KC", "KD", "none");
            var all = Problems();
            Assert.AreEqual(1, all.Count(p => p.Kind == ConveyorLayout.ProblemKind.Gap), Describe(all));
            Assert.AreEqual(1, all.Count(p => p.Kind == ConveyorLayout.ProblemKind.Overlap), Describe(all));
            Assert.AreEqual(1, all.Count(p => p.Kind == ConveyorLayout.ProblemKind.SideOffset), Describe(all));
            Assert.AreEqual(1, all.Count(p => p.Kind == ConveyorLayout.ProblemKind.HeightStep), Describe(all));
            Assert.AreEqual(4, all.Count(p => p.Warning), Describe(all));
        }

        [Test]
        public void AStepBetweenABeltAndAMachineGivesTheMoveOfTheBelt()
        {
            var belt = Lane("SIn", Vector3.zero, 0f, 4f);
            var machine = Machine("Low", new Vector3(3f, -0.05f, 0f), 3f);
            var after = Lane("SOut", new Vector3(7f, 0f, 0f), 0f, 4f);
            belt.nextElements.Add(machine);
            machine.nextElements.Add(after);
            List<ConveyorLayout.Problem> Steps()
            {
                var bodies = ConveyorLayout.Bodies(GameObject.Find(Root));
                return ConveyorLayout.Check(bodies, null, ConveyorLayout.Machines(GameObject.Find(Root), bodies)).Where(p => p.Kind == ConveyorLayout.ProblemKind.HeightStep).ToList();
            }
            var steps = Steps();
            Assert.AreEqual(2, steps.Count, Describe(steps));
            foreach (var p in steps)
            {
                string name = p.Objects.Single(o => o != "Low");
                StringAssert.StartsWith("simulean_move object=" + name + " ", p.Fix);
                // as it is written, it clears the step
                SimuLeanEditCommands.Move(name, y: p.Fix.Substring(p.Fix.IndexOf("y=") + 2));
            }
            Assert.IsEmpty(Steps(), Describe(Steps()));
            // joined to another conveyor too, moving it would only move the step there
            belt.transform.position += new Vector3(0f, 0.05f, 0f);
            var before = Lane("SFirst", new Vector3(-4f, 0f, 0f), 0f, 4f);
            before.nextElements.Add(belt);
            var step = Steps().Single(p => p.Objects.Contains("Low"));
            Assert.IsNull(step.Fix, step.ToString());
        }

        [Test]
        public void MachinesAsMuchLowerThanTheirBeltsAreWarnedOfOnce()
        {
            // belt → belt → machine → belt → belt: no belt is free to meet the machine
            void Line(int k, float y)
            {
                var at = new Vector3(0f, 0f, 5f * k);
                var lanes = new[] { Lane("First" + k, at - new Vector3(4f, 0f, 0f), 0f, 4f), Lane("In" + k, at, 0f, 4f), Machine("Machine" + k, at + new Vector3(3f, y, 0f), 3f),
                                    Lane("Out" + k, at + new Vector3(7f, 0f, 0f), 0f, 4f), Lane("Last" + k, at + new Vector3(11f, 0f, 0f), 0f, 4f) };
                for (int i = 0; i + 1 < lanes.Length; i++) lanes[i].nextElements.Add(lanes[i + 1]);
            }
            List<string> Told() => ConveyorLayout.Warnings(GameObject.Find(Root)).Where(w => w.Contains("step")).ToList();
            Line(1, -0.05f);
            Line(2, -0.05f);
            string one = Told().Single();
            StringAssert.Contains("4 joints with the same step: 'Machine1', 'Machine2' carry their items 0.05 m lower", one);
            StringAssert.Contains("for example 'In1' → 'Machine1'", one);
            Line(3, 0.2f);
            var told = Told();
            Assert.AreEqual(2, told.Count, string.Join(" | ", told));
            StringAssert.Contains("'Machine3' carries its items 0.20 m higher", told.Single(w => w.Contains("'Machine3'")));
        }

        [Test]
        public void ABeltAndTheOneItFeedsOverlapWhereTheyMeetWithoutBeingAProblem()
        {
            var a = Lane("OA", Vector3.zero, 0f, 6f);
            var b = Lane("OB", new Vector3(5.5f, 0f, 0f), 0f, 6f);   // its start 0.5 m inside the end of the first
            Physics.SyncTransforms();
            int Told() => ModelLayout.Overlaps(GameObject.Find(Root)).Count(o => o.Contains("'OA'") && o.Contains("'OB'"));
            Assert.AreEqual(1, Told(), "one on the other, and nothing joins them");
            a.nextElements.Add(b);
            Assert.AreEqual(0, Told(), "their joint, which the conveyors' check looks at");
            Assert.AreEqual(1, Problems().Count(p => p.Kind == ConveyorLayout.ProblemKind.Overlap), "and tells: " + Describe(Problems()));
            b.transform.position += new Vector3(-5f, 0f, 0f);
            Assert.AreEqual(1, Told(), "one lies on the other along its whole length");

            var station = Test.Make<UnityMultiServer>("Station");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(station.transform, false);
            body.transform.localScale = new Vector3(2f, 1f, 2f);
            var c = Lane("OC", new Vector3(0f, 0f, 20f), 0f, 6f);
            station.transform.position = Away + new Vector3(0.7f, 0f, 20f);   // 0.3 m of the belt inside it
            int At() => ModelLayout.Overlaps(GameObject.Find(Root)).Count(o => o.Contains("'OC'") && o.Contains("'Station'"));
            Assert.AreEqual(1, At());
            c.nextElements.Add(station);
            Assert.AreEqual(0, At(), "the belt ends in the station it feeds");
            station.transform.position = Away + new Vector3(-3f, 0f, 20f);
            Assert.AreEqual(1, At(), "the station stands on the belt");
        }

        [Test]
        public void AStationOnABeltIsToldUnlessItStandsAtTheEndThatJoinsThem()
        {
            var belt = Lane("EB", Vector3.zero, 0f, 6f);   // from x -6 to x 0
            var station = Test.Make<UnityMultiServer>("Station");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(station.transform, false);
            body.transform.localScale = new Vector3(2.4f, 1f, 0.85f);
            bool Told(float x, float z, float turn)
            {
                station.transform.SetPositionAndRotation(Away + new Vector3(x, 0f, z), Quaternion.Euler(0f, turn, 0f));
                Physics.SyncTransforms();
                return ModelLayout.Overlaps(GameObject.Find(Root)).Any(o => o.Contains("'EB'") && o.Contains("'Station'"));
            }
            void OnTheBelt(string how)
            {
                foreach (float x in new[] { -1.5f, -3f, -4.5f }) Assert.IsTrue(Told(x, 0f, 90f), $"across it at {x}, {how}");
                Assert.IsTrue(Told(-3f, 0.6f, 0f), "beside it, " + how);
            }
            belt.nextElements.Add(station);
            OnTheBelt("fed by it");
            Assert.IsFalse(Told(0.2f, 0f, 90f), "at its exit");
            Assert.IsTrue(Told(-6f, 0f, 90f), "at its entry, and it feeds it");
            belt.nextElements.Clear();
            station.nextElements.Add(belt);
            OnTheBelt("feeding it");
            Assert.IsFalse(Told(-6.2f, 0f, 90f), "at its entry");
            Assert.IsTrue(Told(0f, 0f, 90f), "at its exit, and it takes from it");
        }

        [Test]
        public void AStepAtAMachineIsTakenOffWithTheBeltStandingOnTheFloor()
        {
            var belt = Lane("Sin Belt", Vector3.zero, 0f, 4f);
            var machine = Machine("High", new Vector3(3f, 0.5f, 0f), 3f);
            belt.nextElements.Add(machine);
            var root = GameObject.Find(Root);
            List<ConveyorLayout.Problem> All()
            {
                var bodies = ConveyorLayout.Bodies(root);
                return ConveyorLayout.Check(bodies, null, ConveyorLayout.Machines(root, bodies));
            }
            var step = All().Single(p => p.Kind == ConveyorLayout.ProblemKind.HeightStep);
            StringAssert.StartsWith("simulean_apply operations=", step.Fix);
            Assert.IsEmpty(J(SimuLeanCommands.Apply(step.Fix.Substring("simulean_apply operations=".Length)))["errors"]);
            Assert.IsEmpty(All(), Describe(All()));
            Assert.IsEmpty(ConveyorLayout.RaisedLegs(root), "its legs reach the floor");
            Assert.AreEqual(Top + 0.5f, belt.itemHeight, 1e-3f, "its items ride on its rollers");
            Assert.AreEqual(Top + 0.5f, ConveyorLayout.StraightOf(belt).bedHeight, 1e-3f);

            // a belt on a platform stays as high as it was drawn, and is moved
            belt.transform.position += Vector3.up;
            step = All().Single(p => p.Kind == ConveyorLayout.ProblemKind.HeightStep);
            StringAssert.StartsWith("simulean_move object='Sin Belt' ", step.Fix);
        }

        [Test]
        public void TheCheckFindsConveyorsRunningThroughEachOther()
        {
            Lane("XA", Vector3.zero, 0f, 6f);
            Lane("XB", new Vector3(-3f, 0f, -3f), 90f, 6f);
            var through = Problems().Where(p => p.Kind == ConveyorLayout.ProblemKind.RunsThrough).ToList();
            Assert.AreEqual(1, through.Count, Describe(Problems()));
        }

        [Test]
        public void TheCheckFindsALaneLongerInTheModelThanDrawn()
        {
            var a = Lane("LM", Vector3.zero, 0f, 6f);
            a.laneLengths[0] = 8.17f;   // the model's length changed, its bed left as it was
            var mismatch = Problems().Where(p => p.Kind == ConveyorLayout.ProblemKind.LengthMismatch).ToList();
            Assert.AreEqual(1, mismatch.Count, Describe(Problems()));
        }

        [Test]
        public void ElementsThatAreNotConveyorsAreNotChecked()
        {
            var q = Test.Make<UnityQueue>("NQ");
            q.transform.position = Away;
            var lane = Lane("NL", new Vector3(5f, 0f, -3f), 90f, 4f);
            var sink = Test.Make<UnitySink>("NS");
            sink.transform.position = Away + new Vector3(8f, 0f, 2f);
            q.nextElements.Add(lane);
            lane.nextElements.Add(sink);
            Assert.IsEmpty(Problems(), Describe(Problems()));
            var answer = J(SimuLeanCommands.Model(root: Root, section: "conveyors"));
            string line = (string)answer["conveyors"];
            StringAssert.Contains("no problems in them", line, answer.ToString());
            StringAssert.Contains("2 connections not checked", line, "it says what it did not look at");
            StringAssert.Contains("'NL' → 'NS'", line);
        }

        // a lane that moves its items through a station's model, with no bed of its own: its exit at Away + exit, the flow along +X
        private UnityLengthLimitedQueue Machine(string name, Vector3 exit, float length)
        {
            var lane = Test.Make<UnityLengthLimitedQueue>(name);
            lane.gameObject.AddComponent<StationModel>();
            lane.transform.position = Away + exit;
            lane.laneLengths = new List<float> { length };
            lane.speed = 0.3f;
            lane.itemHeight = Top;
            return lane;
        }

        [Test]
        public void AMachineThatMovesItsItemsIsCheckedWhereAConveyorMeetsIt()
        {
            var belt = Lane("MIn", new Vector3(0f, 0f, 0f), 0f, 4f);
            var machine = Machine("Scanner", new Vector3(7f, 0f, 0f), 3f);   // its entry 4 m from the belt's end
            var after = Lane("MOut", new Vector3(11f, 0f, 0f), 0f, 4f);      // starts at its exit
            belt.nextElements.Add(machine);
            machine.nextElements.Add(after);
            JObject Look() => J(SimuLeanCommands.Model(root: Root, section: "conveyors"));

            var answer = Look();
            StringAssert.Contains("1 problems", (string)answer["conveyors"], answer.ToString());
            StringAssert.Contains("'MIn' → 'Scanner': 4.00 m apart", (string)answer["problems"][0]);
            Assert.AreEqual(1, ConveyorLayout.Warnings(GameObject.Find(Root)).Count(w => w.Contains("'Scanner'")), "simulean_validate says it");

            belt.transform.position += new Vector3(4f, 0f, 0f);
            answer = Look();
            StringAssert.EndsWith("no problems", ((string)answer["conveyors"]).Split(new[] { "; rows" }, System.StringSplitOptions.None)[0], "belts that meet the machine: " + answer);
        }
    }
}
