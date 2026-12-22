using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Transfer in a scene (<see cref="UnityTransfer"/>, <see cref="TransferView"/>, the extractor): legs and headings
    /// derived from the module and its ports, the input order written as the feeders' ids, a port derived for a connection
    /// without one, the item drawn edge → centre → edge on its pair's path (at each port's edge where the lane meets it), a
    /// lifted item turning to its output's heading (or keeping it), the body generated from the ports or the kit's pop-up where they match it, and the
    /// inspector's sentence.
    /// </summary>
    public class TransferViewTests
    {
        private GameObject root;

        [TearDown]
        public void CleanUp()
        {
            if (root != null) Object.DestroyImmediate(root);
            root = null;
        }

        private T Add<T>(string name, Vector3 at) where T : Component
        {
            if (root == null) root = new GameObject("TransferModel");
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.position = at;
            return go.AddComponent<T>();
        }

        // feeder F (behind the module, −X) → T → straight on S1 (+X) or sideways S2 (right, −Z); T at (10, 0, 5) turned 30°
        private (UnityQueue f, UnityTransfer t, UnitySink through, UnitySink side) Junction(bool listPorts = true)
        {
            var t = Add<UnityTransfer>("T", new Vector3(10f, 0f, 5f));
            t.transform.rotation = Quaternion.Euler(0f, 30f, 0f);
            var f = Add<UnityQueue>("F", t.transform.TransformPoint(new Vector3(-3f, 0f, 0f)));
            var s1 = Add<UnitySink>("S1", t.transform.TransformPoint(new Vector3(3f, 0f, 0f)));
            var s2 = Add<UnitySink>("S2", t.transform.TransformPoint(new Vector3(0f, 0f, -3f)));
            f.nextElements = new List<SElement> { t };
            t.nextElements = new List<SElement> { s1, s2 };
            t.outputStrategy.strategyType = OutputStrategyType.Expression;
            t.outputStrategy.routingExpression = "1";   // every item sideways (output 1)
            if (listPorts)
                t.ports = new List<TransferPort>
                {
                    new TransferPort { element = s2, output = true, heading = 90f },
                    new TransferPort { element = f, output = false, heading = 0f },
                    new TransferPort { element = s1, output = true, heading = 0f },
                };
            return (f, t, s1, s2);
        }

        [Test]
        public void LegsAndHeadingsComeFromTheModuleAndItsPorts()
        {
            var (f, t, _, _) = Junction();
            var cfg = SceneExtractor.Extract(root).Config;
            var ec = cfg.Elements.First(e => e.Name == "T");
            Assert.AreEqual("Transfer", ec.Type);
            CollectionAssert.AreEqual(new[] { 0.4, 0.28 }, ec.Get<double[]>("outputLegs"), "through: half the length; sideways: half the width");
            CollectionAssert.AreEqual(new[] { 0.0, 90.0 }, ec.Get<double[]>("outputHeadings"), "in connection order, not the ports' list order");
            CollectionAssert.AreEqual(new[] { 0.4 }, ec.Get<double[]>("inputLegs"));
            CollectionAssert.AreEqual(new[] { 0.0 }, ec.Get<double[]>("inputHeadings"));
            string fId = cfg.Elements.First(e => e.Name == "F").Id;
            CollectionAssert.AreEqual(new[] { fId }, ec.Get<List<string>>("inputs"), "the input order as the feeders' ids");
        }

        [Test]
        public void AConnectionWithoutAPortGetsOneFromWhereItsElementStands()
        {
            var (_, t, s1, s2) = Junction(listPorts: false);
            var outs = t.OutputPorts();
            Assert.AreEqual(0f, outs[0].heading, 1e-3f, "S1 ahead: straight on");
            Assert.AreEqual(90f, outs[1].heading, 1e-3f, "S2 on the right (−Z): heading 90");
            var ins = t.InputPorts();
            Assert.AreEqual(1, ins.Count);
            Assert.AreEqual(0f, ins[0].heading, 1e-3f, "the feeder behind: travelling along the run");
        }

        [Test]
        public void PortEdgesAreTheLanesEnds()
        {
            var (_, t, _, _) = Junction();
            var ins = t.InputPorts();
            var outs = t.OutputPorts();
            Vector3 c = t.CentreWorld;
            Assert.Less(Vector3.Distance(t.Socket(ins[0]), c - t.transform.right * 0.4f), 1e-4f, "the input edge 0.4 m behind the centre");
            Assert.Less(Vector3.Distance(t.Socket(outs[1]), c - t.transform.forward * 0.28f), 1e-4f, "the right edge 0.28 m to −Z");
            Assert.Less(Vector3.Distance(t.TakeWorld(0), t.Socket(ins[0])), 1e-5f);
            Assert.Less(Vector3.Distance(t.ReleaseWorld(1), t.Socket(outs[1])), 1e-5f);
            Assert.AreEqual(t.transform.position.y + t.bedHeight, c.y, 1e-5f);
        }

        [Test]
        public void TheItemRunsEdgeToCentreToEdgeKeepingItsHeadingOnALift()
        {
            var (f, t, _, _) = Junction();
            t.itemTurn = TransferItemTurn.KeepHeading;
            var cfg = SceneExtractor.Extract(root).Config;
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            var transfer = (Transfer)model.Find("T");
            var item = new Item(0);
            Assert.IsTrue(model.Find("F").Receive(item));
            var ins = new List<TransferPort>();
            var outs = new List<TransferPort>();
            t.PortsOf(transfer, ins, outs);
            Vector3 c = t.CentreWorld;

            clock.AdvanceClock(0.2);   // half the 0.4 m in-leg at 1 m/s
            Assert.AreEqual(Transfer.TransferPhase.InLeg, transfer.Phase(item));
            Assert.IsTrue(TransferView.Pose(t, transfer, ins, outs, item, clock.GetSimulationTime(), out var p, out var r, out float raised));
            Assert.Less(Vector3.Distance(p, Vector3.Lerp(t.Socket(ins[0]), c, 0.5f)), 1e-3f, "halfway along the in-leg");
            Assert.AreEqual(0f, raised);
            Quaternion inFrame = t.transform.rotation * ItemVisuals.AlongFlow;
            Assert.Less(Quaternion.Angle(r, inFrame), 0.1f);
            StringAssert.Contains("running in from input 0 (F)", TransferView.Sentence(transfer, clock.GetSimulationTime()));

            // the out-phase: the 0.82 lift, then the 0.28 m sideways leg; halfway along the leg
            clock.AdvanceClock(0.4 + Transfer.DefaultLiftTime + 0.14);
            Assert.AreEqual(Transfer.TransferPhase.OutLeg, transfer.Phase(item));
            Assert.AreEqual(1, transfer.OutputOf(item));
            Assert.IsTrue(TransferView.Pose(t, transfer, ins, outs, item, clock.GetSimulationTime(), out p, out r, out raised));
            Assert.Less(Vector3.Distance(p, Vector3.Lerp(c, t.Socket(outs[1]), 0.5f)), 1e-3f, "halfway along the out-leg");
            Assert.AreEqual(1f, raised, 1e-4f, "the strips up for the side move");
            Assert.Less(Quaternion.Angle(r, inFrame), 0.1f, "a lifted item keeps its heading");
            StringAssert.Contains("with a lift", TransferView.Sentence(transfer, clock.GetSimulationTime()));
        }

        [Test]
        public void ALiftedItemTurnsToTheLanesHeadingAndTheLaneTakesItWithoutASnap()
        {
            // the side output is a 2 m conveyor lane whose entry is the module's right edge
            var (f, t, _, side) = Junction();
            Assert.AreEqual(TransferItemTurn.Rotate, t.itemTurn, "rotating is the default");
            Object.DestroyImmediate(side.gameObject);
            Vector3 dir = t.transform.rotation * UnityTransfer.Direction(90f);
            Vector3 socket = t.transform.TransformPoint(UnityTransfer.Direction(90f) * 0.28f);
            var lane = Add<UnityLengthLimitedQueue>("S2", socket + dir * 2f);
            lane.transform.rotation = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, -90f, 0f);
            lane.laneLengths = new List<float> { 2f };
            lane.speed = 1f;
            lane.itemHeight = t.bedHeight;
            var end = Add<UnitySink>("End", socket + dir * 3f);
            lane.nextElements = new List<SElement> { end };
            t.nextElements[1] = lane;
            t.ports[0].element = lane;

            var clock = new SimClock(1);
            SceneModelBuilder.Build(clock, new List<SElement>(), root).StartModel();   // bound, as a run: the lane draws too
            var transfer = t.Engine;
            var item = new Item(0);
            Assert.IsTrue(f.GetElement().Receive(item), "the feeder takes the item");
            var ins = new List<TransferPort>();
            var outs = new List<TransferPort>();
            t.PortsOf(transfer, ins, outs);
            Quaternion inFrame = t.transform.rotation * ItemVisuals.AlongFlow;
            Quaternion outFrame = t.transform.rotation * Quaternion.Euler(0f, 90f, 0f) * ItemVisuals.AlongFlow;

            // halfway through the out-phase (lift + leg): halfway between the two headings
            double lift = Transfer.DefaultLiftTime, leg = 0.28;
            clock.AdvanceClock(0.4 + (lift + leg) / 2.0);
            Assert.AreEqual(1, transfer.OutputOf(item));
            Assert.IsTrue(TransferView.Pose(t, transfer, ins, outs, item, clock.GetSimulationTime(), out _, out var r, out _), "in the module, turning");
            Assert.AreEqual(45f, Quaternion.Angle(r, inFrame), 0.5f, "turning: halfway between the headings");
            Assert.AreEqual(45f, Quaternion.Angle(r, outFrame), 0.5f);

            // at the edge: the lane's own entry pose
            clock.AdvanceClock(0.4 + lift + leg - 1e-6);
            Assert.IsTrue(TransferView.Pose(t, transfer, ins, outs, item, clock.GetSimulationTime(), out var edgeP, out var edgeR, out _), "in the module, at its edge");
            Assert.Less(Quaternion.Angle(edgeR, outFrame), 0.1f, "aligned with the output when it reaches the edge");
            lane.PoseOnLane(0, 2f, out Vector3 entryP, out Quaternion entryR);
            Assert.Less(Vector3.Distance(edgeP, entryP), 1e-3f, "the edge is the lane's entry");
            Assert.Less(Quaternion.Angle(edgeR, entryR), 0.1f, "the lane's entry heading: no turn when it takes the item");

            // handed over: the lane's first drawn pose is the module's last
            clock.AdvanceClock(0.4 + lift + leg + 1e-6);
            Assert.IsNull(transfer.Current, "the lane took the item at the edge");
            Assert.IsTrue(lane.SlotOf(item, out Vector3 laneP, out Quaternion laneR), "the lane holds it");
            Assert.Less(Vector3.Distance(edgeP, laneP), 1e-3f);
            Assert.Less(Quaternion.Angle(edgeR, laneR), 0.1f);
        }

        [Test]
        public void AStraightThroughItemNeverTurns()
        {
            var (f, t, _, _) = Junction();
            t.outputStrategy.routingExpression = "0";   // straight on
            var cfg = SceneExtractor.Extract(root).Config;
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            var transfer = (Transfer)model.Find("T");
            var item = new Item(0);
            Assert.IsTrue(model.Find("F").Receive(item));
            var ins = new List<TransferPort>();
            var outs = new List<TransferPort>();
            t.PortsOf(transfer, ins, outs);
            Quaternion inFrame = t.transform.rotation * ItemVisuals.AlongFlow;
            foreach (double at in new[] { 0.2, 0.5, 0.7 })
            {
                clock.AdvanceClock(at);
                Assert.IsTrue(TransferView.Pose(t, transfer, ins, outs, item, clock.GetSimulationTime(), out _, out var r, out float raised));
                Assert.AreEqual(0f, raised, $"no lift at {at}");
                Assert.Less(Quaternion.Angle(r, inFrame), 0.1f, $"along the run at {at}");
            }
        }

        [Test]
        public void TheBodyIsTheKitPopUpWhereThePortsMatchItElseGenerated()
        {
            var (_, t, _, _) = Junction();
            var all = t.InputPorts().Concat(t.OutputPorts()).ToList();
            Assert.AreEqual(UnityTransfer.KitPopUp, t.KitModelFor(all), "0.80 × 0.56, a side port on the right");
            t.useKitModel = false;
            Assert.IsNull(t.KitModelFor(all));
            t.RebuildBody();
            var body = t.transform.Find("Body");
            Assert.IsNotNull(body);
            Assert.IsNotNull(body.GetComponentInChildren<UnityRollerConveyor>(), "a generated roller bed");
            Assert.IsNotNull(t.Wheels, "chain strips for the side move");

            t.useKitModel = true;
            t.ports[0].heading = 45f;   // an angled outlet: no kit piece, a generated inlet
            all = t.InputPorts().Concat(t.OutputPorts()).ToList();
            Assert.IsNull(t.KitModelFor(all));
            t.RebuildBody();
            Assert.IsNotNull(t.transform.Find("Body/Inlet_0"), "a short bed at the angled port");
            Assert.AreEqual(1, t.transform.Cast<Transform>().Count(c => c.name == "Body"), "rebuilt, not added");
        }

        [Test]
        public void EachEngineInputIsDrawnFromItsOwnFeedersPort()
        {
            // two feeders with no listed port, the second placed above the first in the hierarchy: the build's input order
            // follows the hierarchy, and the view's ports follow the build, not a scene search
            var (f, t, _, _) = Junction(listPorts: false);
            var g = Add<UnityQueue>("G", t.transform.TransformPoint(new Vector3(0f, 0f, 3f)));
            g.transform.SetSiblingIndex(0);
            g.nextElements = new List<SElement> { t };
            var cfg = SceneExtractor.Extract(root).Config;
            var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
            model.BuildModel(cfg);
            var transfer = (Transfer)model.Find("T");
            var ins = new List<TransferPort>();
            var outs = new List<TransferPort>();
            t.PortsOf(transfer, ins, outs);
            Assert.AreEqual(transfer.InputOrder.Count, ins.Count);
            for (int i = 0; i < ins.Count; i++)
                Assert.AreEqual(transfer.InputOrder[i].Name, ins[i].element.name, $"input {i} drawn from its own feeder's edge");
            Assert.AreEqual(new[] { "S1", "S2" }, outs.Select(o => o.element.name).ToArray(), "outputs in connection order");
        }

        [Test]
        public void AnEmptyModuleSaysSo()
        {
            var transfer = new Transfer("T", new SimClock(1));
            StringAssert.StartsWith("Empty", TransferView.Sentence(transfer, 0));
        }
    }
}
