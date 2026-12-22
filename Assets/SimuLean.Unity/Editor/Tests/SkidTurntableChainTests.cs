using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Signals;
using SimuLean.Unity.Editor.Automotive;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Skid Turntable preset's chain (deck back at rest, ride on, attach, turn over the rest of the turn time, let go) fits
    /// its 12 s process whatever the arrivals: a body waiting for the deck to turn back (the one before has just left) or for
    /// the deck to be clear (a conveyor after it still rides the one before off it) loses that time from the turn, timed by
    /// the rest of the stay — never from the end — so nothing is noted late or compressed.
    /// </summary>
    public class SkidTurntableChainTests
    {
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

        [TestCase(5.0, false)]
        [TestCase(7.77, false)]
        [TestCase(13.7, false)]
        [TestCase(29.9, false)]
        [TestCase(5.0, true)]
        [TestCase(7.77, true)]
        [TestCase(17.31, true)]
        public void EveryTurnEndsInsideTheBodysStay(double every, bool intoConveyor)
        {
            Scene(test =>
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Body";
                Object.DestroyImmediate(box.GetComponent<Collider>());
                box.transform.SetParent(test.Root.transform);
                box.transform.localScale = new Vector3(0.8f, 0.5f, 2f);
                box.SetActive(false);
                var src = test.Make<UnitySource>("Bodies");
                src.transform.position = new Vector3(-5f, 0.5f, 0f);
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = every };
                src.itemPrefab = box;
                src.separation = 0f;
                var tableGo = AutomotivePresets.SkidTurntable(null, "Turntable");
                tableGo.transform.SetParent(test.Root.transform, true);
                var table = tableGo.GetComponent<UnityMultiServer>();
                var sink = test.Make<UnitySink>("Out");
                sink.transform.position = new Vector3(0f, 0f, -6f);
                src.nextElements = new List<SElement> { table };
                UnityDelay conveyor = null;
                if (intoConveyor)
                {
                    // a timed conveyor after it: it rides each body from the deck (where it is drawn) onto its path, so the
                    // next body's ride onto the deck waits until the deck is clear, as late as its stay allows
                    conveyor = test.Make<UnityDelay>("Conveyor");
                    conveyor.transform.position = new Vector3(0f, 0f, -8f);
                    conveyor.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 60 };
                    conveyor.capacity = 10;
                    conveyor.itemView = DelayItemView.Conveyor;
                    table.nextElements = new List<SElement> { conveyor };
                    conveyor.nextElements = new List<SElement> { sink };
                }
                else table.nextElements = new List<SElement> { sink };

                var clock = new SimClock(1);
                var stage = new VisualStage();
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root, null, stage);
                model.StartModel();
                try
                {
                    const double dt = 0.05, horizon = 1200;
                    int steps = (int)Math.Round(horizon / dt);
                    for (int k = 1; k <= steps; k++)
                    {
                        double t = k * dt;
                        clock.AdvanceClock(t);
                        stage.Tick(t);
                        conveyor?.StepView(t);
                    }
                    Assert.Greater(table.GetElement().StatsCollector.TotalOutput, 20, "bodies turned");
                    Assert.AreEqual(0, stage.Count(StageCheck.Late), "every chain ended by its body's exit");
                    Assert.AreEqual(0, stage.Count(StageCheck.Compressed), "none compressed");
                }
                finally { stage.Clear(); }
            });
        }

        // A body that has left the deck is still on it while the conveyor after it rolls it off (its rear clears the deck
        // last): the deck stays turned under it, square to the rails it leaves on, and turns back only once the deck is clear,
        // for the next body.
        [RequiresPack(SimuLeanPacks.Automotive)]
        [TestCase(60.0)]
        [TestCase(45.0)]
        public void TheDeckNeverTurnsUnderABodyStillOnIt(double every)
        {
            Scene(test =>
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Body";
                Object.DestroyImmediate(box.GetComponent<Collider>());
                box.transform.SetParent(test.Root.transform);
                box.transform.localScale = new Vector3(0.8f, 0.5f, 4.9f);
                box.SetActive(false);
                var src = test.Make<UnitySource>("Bodies");
                src.transform.position = new Vector3(-8f, 0.5f, 0f);
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = every };
                src.itemPrefab = box;
                src.separation = 0f;
                var tableGo = AutomotivePresets.SkidTurntable(null, "Turntable");
                tableGo.transform.SetParent(test.Root.transform, true);
                var table = tableGo.GetComponent<UnityMultiServer>();
                var conveyor = test.Make<UnityDelay>("Conveyor");
                conveyor.transform.position = new Vector3(0f, 0f, -12f);
                conveyor.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                conveyor.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 120 };
                conveyor.capacity = 10;
                conveyor.itemView = DelayItemView.Conveyor;
                var sink = test.Make<UnitySink>("Out");
                sink.transform.position = new Vector3(0f, 0f, -30f);
                src.nextElements = new List<SElement> { table };
                table.nextElements = new List<SElement> { conveyor };
                conveyor.nextElements = new List<SElement> { sink };
                var deck = tableGo.GetComponentsInChildren<Transform>(true).First(t => t.name == "Table");

                var clock = new SimClock(1);
                var stage = new VisualStage();
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root, null, stage);
                model.StartModel();
                try
                {
                    var after = conveyor.GetElement();
                    const double dt = 0.05, horizon = 900;
                    int steps = (int)Math.Round(horizon / dt), turnedUnder = 0;
                    float lastYaw = deck.eulerAngles.y;
                    string first = null;
                    var leftBefore = new HashSet<Item>();   // on the conveyor at the frame before (its own turn has ended)
                    for (int k = 1; k <= steps; k++)
                    {
                        double t = k * dt;
                        clock.AdvanceClock(t);
                        stage.Tick(t);
                        conveyor.StepView(t);
                        float yaw = deck.eulerAngles.y;
                        bool moved = Mathf.Abs(Mathf.DeltaAngle(yaw, lastYaw)) > 0.01f;
                        lastYaw = yaw;
                        var left = new HashSet<Item>(after.StatsCollector.ItemsInside);
                        var before = leftBefore;
                        leftBefore = left;
                        if (!moved) continue;
                        // a body that had left the deck and still stands over it (its footprint reaching the deck's centre)
                        foreach (var item in left)
                        {
                            if (!before.Contains(item)) continue;
                            if (!(item.vItem is GameObject go) || go == null) continue;
                            Vector3 d = go.transform.position - deck.position;
                            d.y = 0f;
                            if (d.magnitude < 0.5f * 4.9f)
                            {
                                turnedUnder++;
                                first ??= $"t = {t:0.00}, {item.Name} #{item.GetId()} {d.magnitude:0.00} m from the deck's centre";
                            }
                        }
                    }
                    Assert.Greater(table.GetElement().StatsCollector.TotalOutput, 10, "bodies turned");
                    Assert.AreEqual(0, turnedUnder, $"the deck turned under a body still on it ({first})");
                    Assert.AreEqual(0, stage.Count(StageCheck.Late), "every chain ended by its body's exit");
                }
                finally { stage.Clear(); }
            });
        }

        // A queue of bodies waits for the deck and the station after it is slower than the turn: each body is turned, then
        // held on the deck until the station takes it, and the next one rides on as soon as it has gone. Its deck must not
        // turn back under it: from the end of its turn to its exit a body stands square to the deck (along the deck's rails,
        // turned with it).
        [RequiresPack(SimuLeanPacks.Automotive)]
        [TestCase(40.0)]
        [TestCase(13.0)]
        public void AQueuedBodyHeldOnTheDeckStaysSquareToIt(double stationTime)
        {
            Scene(test =>
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Body";
                Object.DestroyImmediate(box.GetComponent<Collider>());
                box.transform.SetParent(test.Root.transform);
                box.transform.localScale = new Vector3(0.8f, 0.5f, 2f);
                box.SetActive(false);
                var src = test.Make<UnitySource>("Bodies");
                src.transform.position = new Vector3(-8f, 0.5f, 0f);
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 6 };
                src.itemPrefab = box;
                src.separation = 0f;
                var queue = test.Make<UnityQueue>("Waiting");
                queue.transform.position = new Vector3(-6f, 0f, 0f);
                queue.capacity = 50;
                var tableGo = AutomotivePresets.SkidTurntable(null, "Turntable");
                tableGo.transform.SetParent(test.Root.transform, true);
                var table = tableGo.GetComponent<UnityMultiServer>();
                var station = test.Make<UnityMultiServer>("Station");
                station.transform.position = new Vector3(0f, 0f, -8f);
                station.capacity = 1;
                station.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = stationTime };
                var sink = test.Make<UnitySink>("Out");
                sink.transform.position = new Vector3(0f, 0f, -14f);
                src.nextElements = new List<SElement> { queue };
                queue.nextElements = new List<SElement> { table };
                table.nextElements = new List<SElement> { station };
                station.nextElements = new List<SElement> { sink };
                var deck = tableGo.GetComponentsInChildren<Transform>(true).First(t => t.name == "Table");

                var clock = new SimClock(1);
                var stage = new VisualStage();
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root, null, stage);
                model.StartModel();
                try
                {
                    var engine = table.GetElement();
                    var entered = new Dictionary<Item, double>();
                    const double dt = 0.05, horizon = 900;
                    int steps = (int)Math.Round(horizon / dt), checkedSamples = 0;
                    float worst = 0f;
                    string worstAt = null;
                    for (int k = 1; k <= steps; k++)
                    {
                        double t = k * dt;
                        clock.AdvanceClock(t);
                        stage.Tick(t);
                        foreach (var item in engine.StatsCollector.ItemsInside)
                        {
                            if (!entered.ContainsKey(item)) entered[item] = t;
                            if (t - entered[item] < AutomotivePresets.TurntableTime + 0.1) continue;   // riding on or turning
                            if (!(item.vItem is GameObject go) || go == null) continue;
                            // the body's length (its local Z) along the deck's rails (the deck's local Z): 0° or 180° apart
                            float a = Vector3.Angle(Vector3.ProjectOnPlane(go.transform.forward, Vector3.up),
                                                    Vector3.ProjectOnPlane(deck.forward, Vector3.up));
                            float off = Mathf.Min(a, 180f - a);
                            checkedSamples++;
                            if (off > worst) { worst = off; worstAt = $"t = {t:0.00}, {item.Name} #{item.GetId()}"; }
                        }
                    }
                    Assert.Greater(engine.StatsCollector.TotalOutput, 10, "bodies turned");
                    Assert.Greater(checkedSamples, 100, "bodies held on the deck after their turn");
                    Assert.Less(worst, 1f, $"a body held on the deck stands {worst:0.0}° off its rails ({worstAt})");
                }
                finally { stage.Clear(); }
            });
        }
    }
}
