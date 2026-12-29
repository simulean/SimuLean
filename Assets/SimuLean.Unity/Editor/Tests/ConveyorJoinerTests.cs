using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The conveyor joiner (<see cref="ConveyorJoiner"/>) through <c>simulean_connect</c>: in line a plain hand-over, a
    /// heading change a corner Transfer (or an arc with piece=curve), a lane's end on another's side a split around a side
    /// Transfer, a lane onto a Transfer's free side a port — each leaving no conveyor warning, connecting again laying
    /// nothing more, a joint that cannot be laid refused with nothing changed. Each test builds its lanes far from the origin.
    /// </summary>
    public class ConveyorJoinerTests : SceneTestFixture
    {
        private const string Root = "JoinerModel";
        protected override string RootName => Root;

        private static readonly Vector3 Away = new Vector3(-6000f, 0f, 6000f);
        private const float Mm = 0.003f, Tote = 0.56f, Top = 0.85f;

        private static JObject J(object answer) => (JObject)answer;

        // a Conveyor (the Library's preset) with its exit at Away + exit, its flow turned by yaw (0 = +X, 90 = −Z, −90 = +Z)
        private UnityLengthLimitedQueue Lane(string name, Vector3 exit, float yaw, float length, float width = Tote)
        {
            var entry = SimuLeanWindow.CollectEntries().First(x => x.Name == "Conveyor");
            var go = SimuLeanWindow.Place(entry, Away + exit, Test.Root.transform);
            go.name = name;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var lane = go.GetComponent<UnityLengthLimitedQueue>();
            lane.laneLengths[0] = length;
            lane.speed = 0.5f;
            lane.itemHeight = Top;
            var rollers = go.GetComponentInChildren<UnityRollerConveyor>();
            rollers.width = width;
            rollers.bedHeight = Top;
            rollers.Rebuild();
            lane.FitLaneViews();
            return lane;
        }

        private static JObject Connect(string from, string to, string piece = "auto") => J(SimuLeanCommands.Connect(from, to, piece));

        private static List<ConveyorLayout.Problem> Problems() => ConveyorLayout.Check(ConveyorLayout.Bodies(GameObject.Find(Root)));

        private static List<string> Warnings() => Problems().Where(p => p.Warning).Select(p => p.ToString()).ToList();

        private static T Named<T>(string name) where T : Component => GameObject.Find(name).GetComponent<T>();

        private static Vector3 Exit(UnityLengthLimitedQueue l) => ConveyorLayout.LaneBody(l).Exit;
        private static Vector3 Entry(UnityLengthLimitedQueue l) => ConveyorLayout.LaneBody(l).Entry;

        [Test]
        public void AnInLineGapIsClosedAndAnOffsetLaneMovedOntoTheLine()
        {
            var a = Lane("IA", Vector3.zero, 0f, 4f);
            var b = Lane("IB", new Vector3(4.4f, 0f, 0.06f), 0f, 4f);   // 0.4 m gap, 0.06 m to the side
            var answer = Connect("IA", "IB");
            Assert.IsNotNull(answer["conveyor"], answer.ToString());
            Assert.AreEqual(4.4f, a.laneLengths[0], Mm, "the lane before closes the gap");
            Assert.AreEqual(4f, b.laneLengths[0], Mm, "the lane after keeps its length");
            Assert.Less((Exit(a) - Entry(b)).magnitude, Mm, "end to end");
            CollectionAssert.Contains(a.nextElements, b);
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));
            var again = Connect("IA", "IB");
            StringAssert.Contains("nothing to lay", again["conveyor"]["joint"].ToString(), "connecting again lays nothing");
        }

        [Test]
        public void AHeadingChangeGetsACornerTransferAndBothLanesMeetItsPorts()
        {
            var a = Lane("CA", Vector3.zero, 0f, 5f);
            var b = Lane("CB", new Vector3(0f, 0f, -5f), 90f, 5f);   // starts at A's exit, flowing −Z: a right turn
            var answer = Connect("CA", "CB");
            var t = GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>().Single();
            StringAssert.Contains("corner", answer["conveyor"]["joint"].ToString());
            CollectionAssert.AreEqual(new SElement[] { t }, a.nextElements, "the lane before feeds the module");
            CollectionAssert.AreEqual(new SElement[] { b }, t.nextElements, "the module feeds the lane after");
            Assert.AreEqual(Tote, t.moduleWidth, Mm, "the module as wide as the lane before");
            Assert.AreEqual(Tote + ConveyorJoiner.ModuleMargin, t.moduleLength, Mm, "as long as the side lane plus its frame");
            var input = t.ports.Single(p => !p.output);
            var output = t.ports.Single(p => p.output);
            Assert.AreEqual(90f, output.heading, 0.1f, "out to the right");
            Assert.Less((Exit(a) - t.Socket(input)).magnitude, Mm, "the lane before ends on the input port");
            Assert.Less((Entry(b) - t.Socket(output)).magnitude, Mm, "the lane after starts on the output port");
            Assert.AreEqual(5f - 0.4f, a.laneLengths[0], Mm);
            Assert.AreEqual(5f - Tote / 2f, b.laneLengths[0], Mm);
            Assert.IsNotNull(t.transform.Find("Body"), "its body built from its ports");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));

            Connect("CA", "CB");
            Assert.AreEqual(1, GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>().Length, "connecting again re-lays the same module");
            Assert.AreEqual(5f - 0.4f, a.laneLengths[0], Mm, "and changes nothing");
        }

        [Test]
        public void PieceCurveLaysAnArcOnTheLaneAfterAndNoElement()
        {
            var a = Lane("UA", Vector3.zero, 0f, 5f);
            var b = Lane("UB", new Vector3(0f, 0f, 5f), -90f, 5f);   // flowing +Z from A's exit: a left turn
            Connect("UA", "UB", "curve");
            Assert.IsEmpty(GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>(), "no element");
            var bed = ConveyorJoiner.BedOf(b);
            Assert.IsTrue(bed.IsShaped, "the lane after is shaped");
            Assert.AreEqual(ConveyorSegmentKind.Arc, bed.segments[0].kind);
            Assert.IsFalse(bed.segments[0].right, "a left turn");
            float r = ConveyorJoiner.CurveRadius(Tote);
            Assert.AreEqual(5f - r, a.laneLengths[0], Mm, "the lane before stops where the arc starts");
            Assert.AreEqual(5f - r + Mathf.PI * r / 2f, b.laneLengths[0], Mm, "the lane after's length is its centre line's");
            Assert.Less((Exit(a) - Entry(b)).magnitude, Mm, "end to end");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));
        }

        [Test]
        public void ALaneEndingOnAnothersSideMergesThroughASideTransferSplittingIt()
        {
            var main = Lane("MM", Vector3.zero, 0f, 8f);                                    // x −8 … 0
            var side = Lane("MS", new Vector3(-4f, 0f, Tote / 2f), 90f, 3f);                // flowing −Z onto its left side at x = −4
            var answer = Connect("MS", "MM");
            var t = Named<UnityTransfer>("MM Merge");
            var part = Named<UnityLengthLimitedQueue>("MM 2");
            StringAssert.Contains("merge", answer["conveyor"]["joint"].ToString());
            CollectionAssert.AreEqual(new SElement[] { t }, main.nextElements);
            CollectionAssert.AreEqual(new SElement[] { t }, side.nextElements);
            CollectionAssert.AreEqual(new SElement[] { part }, t.nextElements);
            CollectionAssert.AreEqual(new SElement[] { main, side }, t.InputPorts().Select(p => p.element).ToArray(), "the run first");
            Assert.AreEqual(4f - 0.4f, main.laneLengths[0], Mm, "the run's upstream part ends at the module");
            Assert.AreEqual(4f - 0.4f, part.laneLengths[0], Mm, "its downstream part starts after it");
            Assert.AreEqual(3f, side.laneLengths[0], Mm, "the side lane already ended at the module's side");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));

            Connect("MS", "MM");
            Assert.AreEqual(1, GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>().Length, "connecting again splits nothing more");
            Assert.IsNull(GameObject.Find("MM 2 2"));
        }

        [Test]
        public void TheLengthsOfASplitLaneCarryNoRoundingNoise()
        {
            var main = Lane("NM", Vector3.zero, 0f, 17f);                                   // x −17 … 0
            Lane("N6", new Vector3(-11f, 0f, Tote / 2f), 90f, 3f);                          // 6 m from its entry
            Lane("N12", new Vector3(-5f, 0f, Tote / 2f), 90f, 3f);                          // 12 m from it
            Connect("N6", "NM");
            Connect("N12", "NM 2");
            var parts = Test.Root.GetComponentsInChildren<UnityLengthLimitedQueue>().Where(l => l.name.StartsWith("NM")).ToList();
            Assert.AreEqual(3, parts.Count, "split at 6 m and at 12 m");
            foreach (var l in parts)
                Assert.AreEqual((float)System.Math.Round(l.laneLengths[0], 4), l.laneLengths[0], 0f, $"{l.name}: a tenth of a millimetre at most");
            Assert.AreEqual(5.6f, main.laneLengths[0], Mm);

            // a joint that does not move the lane's ends leaves the length typed as it is
            var typed = Lane("NT", new Vector3(0f, 0f, 40f), 0f, 3.33333f);
            Lane("NU", new Vector3(4f, 0f, 40f), 0f, 4f);
            Connect("NT", "NU");
            Assert.AreEqual(3.33333f, typed.laneLengths[0], 0.0005f);
        }

        [Test]
        public void AnOffCentreSplitGivesEachPartItsOwnBedAtItsLengthAndTheLaneWidth()
        {
            var main = Lane("XM", Vector3.zero, 0f, 8f);                                    // x −8 … 0
            Lane("XS", new Vector3(-5.5f, 0f, Tote / 2f), 90f, 3f);                         // onto its left side 2.5 m from its entry
            J(SimuLeanCommands.Connect("XS", "XM", "auto", 0.6f));
            var part = Named<UnityLengthLimitedQueue>("XM 2");
            float module = Named<UnityTransfer>("XM Merge").moduleLength;
            Assert.AreEqual(2.5f - module / 2f, main.laneLengths[0], Mm, "the upstream part up to the module");
            Assert.AreEqual(5.5f - module / 2f, part.laneLengths[0], Mm, "the downstream part after it");
            var bedUp = ConveyorJoiner.BedOf(main);
            var bedDown = ConveyorJoiner.BedOf(part);
            Mesh up = bedUp.GetComponent<MeshFilter>().sharedMesh, down = bedDown.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreNotSame(up, down, "each part draws its own mesh");
            Assert.AreEqual(main.laneLengths[0], up.bounds.size.z, 0.15f, "the upstream bed as long as its part");
            Assert.AreEqual(part.laneLengths[0], down.bounds.size.z, 0.15f, "the downstream bed as long as its part");
            Assert.AreEqual(0.6f, bedUp.width, Mm, "laneWidth on the upstream part");
            Assert.AreEqual(0.6f, bedDown.width, Mm, "and on the downstream part");
        }

        [Test]
        public void AFortyFiveDegreeCornerOpensItsSidePortInsideTheModule()
        {
            Lane("FA", Vector3.zero, 0f, 5f);
            var dir = Quaternion.Euler(0f, 45f, 0f) * Vector3.right;
            Lane("FB", dir * 5f, 45f, 5f);   // starts at FA's exit, 45° to the right
            Connect("FA", "FB");
            var t = GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>().Single();
            var output = t.ports.Single(p => p.output);
            Vector3 edge = t.EdgeLocal(output);
            float opening = Tote / Mathf.Sin(45f * Mathf.Deg2Rad);
            Assert.LessOrEqual(Mathf.Abs(edge.x) + opening / 2f, t.moduleLength / 2f + Mm, "the side opening within the module's length");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));
        }

        [Test]
        public void ASplitMovesEyesReactionsWithThemAndNamesWhatStillReadsTheRun()
        {
            var main = Lane("EM", Vector3.zero, 0f, 8f);
            var head = Test.Make<UnityLaneSensor>("Head eye");
            head.transform.SetParent(main.transform, false);
            head.sensorName = "Head"; head.distance = 6.5f;
            var entry = Test.Make<UnityLaneSensor>("Entry eye");
            entry.transform.SetParent(main.transform, false);
            entry.sensorName = "Entry"; entry.distance = 0.5f;
            var jam = Test.Make<UnityReaction>("Head jam");
            jam.sources = new List<SElement> { main }; jam.signal = SignalKind.EyeJammed; jam.sensor = "Head";
            var counter = Test.Make<UnityReaction>("Lane counter");
            counter.sources = new List<SElement> { main }; counter.signal = SignalKind.ItemEntered;
            Lane("ES", new Vector3(-4f, 0f, Tote / 2f), 90f, 3f);
            var answer = Connect("ES", "EM");
            var part = Named<UnityLengthLimitedQueue>("EM 2");
            Assert.IsTrue(head == null, "the run's own head eye is gone: it stood after the cut");
            var moved = part.GetComponentsInChildren<UnityLaneSensor>().Single(e => e.sensorName == "Head");
            Assert.AreSame(part, moved.Lane, "the head eye now on the downstream part");
            Assert.AreEqual(6.5f - (4f + 0.4f), moved.distance, Mm, "at its distance from the part's entry");
            Assert.AreSame(main, entry.Lane, "the entry eye stays on the run");
            CollectionAssert.AreEqual(new SElement[] { part }, jam.sources, "its jam reaction listens to the part");
            CollectionAssert.AreEqual(new SElement[] { main }, counter.sources, "another reaction is left on the run");
            StringAssert.Contains("Lane counter", answer["conveyor"]["notes"].ToString(), "and named in the answer");
        }

        [Test]
        public void ClosingAGapKeepsTheLanesPhotoEyesAtTheirDistanceFromItsEntry()
        {
            var a = Lane("YA", Vector3.zero, 0f, 4f);
            var eye = Test.Make<UnityLaneSensor>("Eye");
            eye.transform.SetParent(a.transform, false);
            eye.distance = 1f;
            eye.Snap();
            float before = eye.transform.position.x;
            Lane("YB", new Vector3(4.4f, 0f, 0f), 0f, 4f);
            Connect("YA", "YB");
            Assert.AreEqual(4.4f, a.laneLengths[0], Mm, "the exit moved on");
            Assert.AreEqual(before, eye.transform.position.x, Mm, "the eye stays 1 m from the entry");
        }

        [Test]
        public void ALaneStartingOnAnothersSideIsADivertWhoseRoutingIsLeftToTheModel()
        {
            var main = Lane("DM", Vector3.zero, 0f, 8f);
            var spur = Lane("DS", new Vector3(-4f, 0f, -Tote / 2f - 3f), 90f, 3f);   // from the right side at x = −4, flowing −Z
            var answer = Connect("DM", "DS");
            var t = Named<UnityTransfer>("DM Divert");
            var part = Named<UnityLengthLimitedQueue>("DM 2");
            CollectionAssert.AreEqual(new SElement[] { part, spur }, t.nextElements, "on along the run first, then the spur");
            StringAssert.Contains("outputStrategy", answer["conveyor"].ToString(), "the routing is said to be the model's");
            Assert.AreEqual(90f, t.ports.Single(p => p.element == spur).heading, 0.1f);
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));
        }

        [Test]
        public void ALaneOntoATransfersFreeSideGetsAPortAndATakenSideIsRefused()
        {
            Lane("PA", Vector3.zero, 0f, 5f);
            Lane("PB", new Vector3(0f, 0f, -5f), 90f, 5f);
            Connect("PA", "PB");
            var t = GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>().Single();
            Vector3 c = t.CentreWorld - Away - Vector3.up * Top;
            var left = Lane("PL", c + new Vector3(0f, 0f, Tote / 2f + 0.05f), 90f, 3f);   // into its left side, 0.05 m short
            Connect("PL", t.name);
            var port = t.ports.Single(p => p.element == left);
            Assert.AreEqual(90f, port.heading, 0.1f);
            Assert.Less((Exit(left) - t.Socket(port)).magnitude, Mm, "snapped onto its port");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));

            Lane("PR", c + new Vector3(0f, 0f, Tote / 2f + 4f), 90f, 3f);   // the same side
            var refused = Assert.Throws<System.ArgumentException>(() => Connect("PR", t.name));
            StringAssert.Contains("taken", refused.Message);
            StringAssert.DoesNotContain("turn it more", refused.Message, "square to the module, an angle is not the reason");

            // a lane that leaves at a small angle still meets the end, where the run goes on
            Lane("PE", c + Vector3.right * (t.moduleLength / 2f + 3f), 0f, 3f);
            Connect(t.name, "PE");
            Lane("PS", c + Quaternion.Euler(0f, 20f, 0f) * Vector3.right * (t.moduleLength / 2f + 3f), 20f, 3f);
            var end = Assert.Throws<System.ArgumentException>(() => Connect(t.name, "PS"));
            StringAssert.Contains("meets a side instead", end.Message);
        }

        [Test]
        public void AJointThatWouldLeaveALaneTooShortIsRefusedWithNothingChanged()
        {
            var a = Lane("SA", Vector3.zero, 0f, 0.6f);
            var b = Lane("SB", new Vector3(0f, 0f, -5f), 90f, 5f);
            var refused = Assert.Throws<System.ArgumentException>(() => Connect("SA", "SB"));
            StringAssert.Contains("Nothing changed", refused.Message);
            Assert.AreEqual(0.6f, a.laneLengths[0], Mm);
            Assert.IsFalse(a.nextElements.Contains(b), "not connected either");
            Assert.IsEmpty(GameObject.Find(Root).GetComponentsInChildren<UnityTransfer>(), "no module made");
        }

        [Test]
        public void PieceMergeIsGone()
        {
            Lane("GA", Vector3.zero, 0f, 4f);
            Lane("GB", new Vector3(4f, 0f, 0f), 0f, 4f);
            var refused = Assert.Throws<System.ArgumentException>(() => Connect("GA", "GB", "merge"));
            StringAssert.Contains("side Transfer", refused.Message);
        }

        [Test]
        public void TheCheckReportsAHeadingChangeWithoutATransferAndItsFixClearsIt()
        {
            Lane("KA", Vector3.zero, 0f, 5f);
            Lane("KB", new Vector3(0f, 0f, -5f), 90f, 5f);
            Connect("KA", "KB", "none");
            var missing = Problems().Single(p => p.Kind == ConveyorLayout.ProblemKind.MissingCorner);
            StringAssert.Contains("without a Transfer", missing.Text);
            Assert.AreEqual("simulean_connect from=KA to=KB", missing.Fix);
            Connect("KA", "KB");
            Assert.IsEmpty(Warnings(), string.Join("\n", Warnings()));
        }

        [Test]
        public void TheCheckReportsALaneOffItsTransferPort()
        {
            Lane("OA", Vector3.zero, 0f, 5f);
            var b = Lane("OB", new Vector3(0f, 0f, -5f), 90f, 5f);
            Connect("OA", "OB");
            b.transform.position += new Vector3(0.05f, 0f, 0f);
            var misfit = Problems().Single(p => p.Kind == ConveyorLayout.ProblemKind.PortMisfit);
            CollectionAssert.Contains(misfit.Objects, "OB");
            Assert.IsNotNull(misfit.Fix, "the connect re-lays it");
        }
    }
}
