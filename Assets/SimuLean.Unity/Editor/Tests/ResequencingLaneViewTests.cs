using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Results;
using SimuLean.Unity.Editor.Automotive;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A Resequencing Bank drawn as conveyor lanes (<see cref="ResequencingLaneView"/>, the Colour Bank preset): a lane moving
    /// up rolls its bodies on at the lane speed instead of jumping them a pitch, a body comes in square to the lanes (no
    /// diagonal), two bodies on a lane stay a pitch apart, and the drawing changes no result.
    /// </summary>
    public class ResequencingLaneViewTests
    {
        private const double Dt = 0.1, Horizon = 900;

        private sealed class Line
        {
            public UnityResequencingBuffer Bank;
            public UnitySink Sink;
        }

        // boxes every 15 s from a point behind the bank's tail, beside its lanes → the Colour Bank preset → a booth of 40 s → a sink
        private static Line Build(TestScene test)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "BodyBox";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * 0.4f;
            box.SetActive(false);

            var bankGo = AutomotivePresets.ColourBank(null, "Bank");
            bankGo.transform.SetParent(test.Root.transform, true);
            var bank = bankGo.GetComponent<UnityResequencingBuffer>();
            float tail = (bank.laneCapacity - 1) * bank.pitch;

            var src = test.Make<UnitySource>("Bodies");
            src.transform.position = bankGo.transform.TransformPoint(new Vector3(-tail - 7f, 0f, -4f));   // behind the tail, beside lane 1
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 15 };
            src.itemPrefab = box;
            src.separation = 0f;
            var booth = test.Make<UnityMultiServer>("Booth");
            booth.transform.position = bankGo.transform.TransformPoint(new Vector3(8f, 0f, -6f));
            booth.capacity = 1;
            booth.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 40 };
            var sink = test.Make<UnitySink>("Out");
            src.nextElements = new List<SElement> { bank };
            bank.nextElements = new List<SElement> { booth };
            booth.nextElements = new List<SElement> { sink };
            return new Line { Bank = bank, Sink = sink };
        }

        private static void Scene(Action<TestScene> body)
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try { body(test); }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheColourBankPresetDrawsItsLanesAsConveyorsOnRollerBeds()
        {
            Scene(test =>
            {
                var bank = AutomotivePresets.ColourBank(null, "Bank").GetComponent<UnityResequencingBuffer>();
                bank.transform.SetParent(test.Root.transform, true);
                Assert.AreEqual(ResequencingLaneDrawing.Conveyor, bank.laneView, "drawn as conveyor lanes");
                Assert.AreEqual(ResequencingReleaseRule.GroupRuns, bank.releaseRule, "colour runs");
                Assert.AreEqual("colour", bank.groupLabel);
                Assert.AreEqual(AutomotivePresets.SkidGap, bank.pitch, 1e-6f, "a skid gap per body");
                var beds = bank.GetComponentsInChildren<UnityModularStrip>();
                Assert.AreEqual(bank.lanes, beds.Length, "a roller bed per lane");
                Assert.IsTrue(beds.All(b => b.HasGenerated), "built as placed");
                Assert.AreEqual(ResequencingLaneDrawing.Positions, new GameObject("Plain").AddComponent<UnityResequencingBuffer>().laneView,
                                "a plain bank keeps its base look");
            });
        }

        [Test]
        public void BodiesRollUpTheirLaneAndComeInSquareToIt()
        {
            Scene(test =>
            {
                var line = Build(test);
                var bank = line.Bank;
                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                var engine = (ResequencingBuffer)bank.GetElement();
                Transform frame = bank.transform;
                float pitch = bank.pitch, speed = bank.laneSpeed;
                var last = new Dictionary<Item, Vector3>();
                float worstStep = 0f, worstDiagonal = 0f, closest = float.MaxValue, rolledUp = 0f;
                int transfers = 0;
                var seenRiding = new HashSet<Item>();
                for (double t = Dt; t <= Horizon + 1e-9; t += Dt)
                {
                    clock.AdvanceClock(t);
                    bank.StepView(t);
                    for (int lane = 0; lane < engine.Lanes; lane++)
                    {
                        float ahead = float.NaN;
                        for (int k = 0; k < engine.CountOnLane(lane); k++)
                        {
                            var it = engine.ItemOnLane(lane, k);
                            var go = (GameObject)it.vItem;
                            Vector3 local = frame.InverseTransformPoint(go.transform.position);
                            float s = bank.View.DistanceFromFront(it);
                            if (float.IsNaN(s)) seenRiding.Add(it);
                            else
                            {
                                if (!float.IsNaN(ahead)) closest = Mathf.Min(closest, s - ahead);
                                ahead = s;
                            }
                            if (last.TryGetValue(it, out Vector3 before))
                            {
                                Vector3 d = local - before;
                                worstStep = Mathf.Max(worstStep, new Vector2(d.x, d.z).magnitude);
                                // square to the lanes: each frame's move along the lanes or across them, not both (a corner
                                // falls inside one frame at most: a frame's move is a few centimetres)
                                worstDiagonal = Mathf.Max(worstDiagonal, Mathf.Min(Mathf.Abs(d.x), Mathf.Abs(d.z)));
                                if (!float.IsNaN(s) && d.x > 0f) rolledUp += d.x;   // rolling towards the front (local +X)
                            }
                            last[it] = local;
                        }
                    }
                }
                transfers = seenRiding.Count;
                Assert.Greater(transfers, 5, "bodies came in over the transfer");
                Assert.LessOrEqual(worstStep, speed * (float)Dt * 1.5f + 1e-3f,
                                   $"no jump: a body moves at most the lane speed per frame ({worstStep:0.###} m in {Dt} s)");
                Assert.Less(worstDiagonal, 0.02f, $"square to the lanes, never diagonal ({worstDiagonal:0.###} m sideways in a frame)");
                Assert.GreaterOrEqual(closest, pitch - 1e-3f, $"a pitch apart on a lane (closest {closest:0.###} m)");
                Assert.Greater(rolledUp, pitch * 3, "lanes moved up, rolling their bodies on");
            });
        }

        [Test]
        public void ALanesNextBodyStaysAPitchBehindABodyThatLeftButStillStandsAtTheFront()
        {
            Scene(test =>
            {
                var line = Build(test);
                var bank = line.Bank;
                var clock = new SimClock(3);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                var engine = (ResequencingBuffer)bank.GetElement();
                Transform frame = bank.transform;
                float pitch = bank.pitch;
                const double hold = 10;   // the receiver waits that long before it rides the body in (a station still busy)
                var front = new Dictionary<Item, (int lane, Vector3 at)>();   // each lane's front body at the last frame
                Item held = null; int heldLane = -1; Vector3 heldAt = default; double heldUntil = 0;
                float closest = float.MaxValue;
                int checkedFrames = 0;
                for (double t = Dt; t <= Horizon + 1e-9; t += Dt)
                {
                    clock.AdvanceClock(t);
                    if (held != null && !(held.vItem is GameObject hg && hg != null)) held = null;
                    if (held != null && t > heldUntil) { ((GameObject)held.vItem).transform.position = line.Sink.transform.position; held = null; }
                    if (held == null)
                        foreach (var kv in front)
                            if (!Enumerable.Range(0, engine.CountOnLane(kv.Value.lane)).Any(k => engine.ItemOnLane(kv.Value.lane, k) == kv.Key))
                            {
                                held = kv.Key; heldLane = kv.Value.lane; heldAt = kv.Value.at; heldUntil = t + hold;
                                break;
                            }
                    if (held != null) ((GameObject)held.vItem).transform.position = heldAt;   // the receiver has not moved it yet
                    bank.StepView(t);
                    if (held != null && engine.CountOnLane(heldLane) > 0)
                    {
                        float s = bank.View.DistanceFromFront(engine.ItemOnLane(heldLane, 0));
                        float heldS = -frame.InverseTransformPoint(heldAt).x;
                        if (!float.IsNaN(s)) { closest = Mathf.Min(closest, s - heldS); checkedFrames++; }
                    }
                    front.Clear();
                    for (int lane = 0; lane < engine.Lanes; lane++)
                        if (engine.CountOnLane(lane) > 0)
                        {
                            var it = engine.ItemOnLane(lane, 0);
                            if (!float.IsNaN(bank.View.DistanceFromFront(it)) && bank.View.DistanceFromFront(it) < 0.01f)
                                front[it] = (lane, ((GameObject)it.vItem).transform.position);
                        }
                }
                Assert.Greater(checkedFrames, 50, "a body left while the next one stood on its lane");
                Assert.GreaterOrEqual(closest, pitch - 1e-3f,
                                      $"the next body never rolls into the one that left and still stands at the front (closest {closest:0.###} m)");
            });
        }

        [Test]
        public void DrawingTheLanesAsConveyorsChangesNoResult()
        {
            RunResults Run(ResequencingLaneDrawing drawing)
            {
                RunResults results = null;
                Scene(test =>
                {
                    var line = Build(test);
                    line.Bank.laneView = drawing;
                    var clock = new SimClock(7);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    for (double t = Dt * 10; t <= Horizon + 1e-9; t += Dt * 10)
                    {
                        clock.AdvanceClock(t);
                        line.Bank.StepView(t);
                    }
                    results = RunResults.Capture(model);
                });
                return results;
            }
            var plain = Run(ResequencingLaneDrawing.Positions);
            var conveyor = Run(ResequencingLaneDrawing.Conveyor);
            foreach (var o in plain.Objects.Where(o => o.Scope == ResultScope.Element))
            {
                var other = conveyor.Objects.Single(x => x.Scope == ResultScope.Element && x.Name == o.Name);
                Assert.AreEqual(o[ResultMetrics.Input], other[ResultMetrics.Input], 1e-9, $"{o.Name}: input");
                Assert.AreEqual(o[ResultMetrics.Output], other[ResultMetrics.Output], 1e-9, $"{o.Name}: output");
            }
            Assert.Greater(plain.Objects.Single(o => o.Scope == ResultScope.Element && o.Name == "Out")[ResultMetrics.Input], 10, "bodies went through");
        }
    }
}
