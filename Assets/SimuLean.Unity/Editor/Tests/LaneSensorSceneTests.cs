using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The scene side of the photo-eyes and of a picking station's returns: a lane's <see cref="UnityLaneSensor"/> children
    /// extracted as its <c>sensors</c>, the marker standing at its distance on the lane with its LED reading the eye, a
    /// reaction's photo-eye filter, and several returns destinations with their routing.
    /// </summary>
    public class LaneSensorSceneTests
    {
        private GameObject root;

        [TearDown]
        public void CleanUp()
        {
            if (root != null) Object.DestroyImmediate(root);
            root = null;
        }

        private T Add<T>(string name, Transform parent = null) where T : Component
        {
            if (root == null) root = new GameObject("SensorModel");
            var go = new GameObject(name);
            go.transform.SetParent(parent != null ? parent : root.transform, false);
            return go.AddComponent<T>();
        }

        private UnityLengthLimitedQueue Lane()
        {
            var lane = Add<UnityLengthLimitedQueue>("Line");
            lane.transform.SetPositionAndRotation(new Vector3(2f, 0f, 1f), Quaternion.Euler(0f, 20f, 0f));
            lane.laneLengths = new List<float> { 6f };
            lane.speed = 0.5f;
            lane.itemHeight = 0.85f;
            return lane;
        }

        [Test]
        public void ALanesPhotoEyesAreItsSensors()
        {
            var lane = Lane();
            var head = Add<UnityLaneSensor>("Head eye", lane.transform);
            head.sensorName = "Head"; head.distance = 5.5f; head.jamTime = 8f;
            var entry = Add<UnityLaneSensor>("Entry eye", lane.transform);
            entry.sensorName = "Entry"; entry.distance = 0.3f;
            var cfg = SceneExtractor.ExtractElement(lane);
            var sensors = cfg.SettingsAs<LengthLimitedQueueSettings>().Sensors;
            Assert.IsNotNull(sensors);
            CollectionAssert.AreEqual(new[] { "Head", "Entry" }, sensors.Select(s => s.Name).ToArray(), "in hierarchy order");
            Assert.AreEqual(5.5, sensors[0].Distance, 1e-6);
            Assert.AreEqual(8.0, sensors[0].JamTime, 1e-6);
            Assert.AreEqual(0, sensors[1].Lane);

            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => lane);
            model.BuildModel(new SimulationConfig { Elements = { cfg } });
            var q = (LengthLimitedQueue)model.Find(lane.name);
            Assert.AreEqual(2, q.Sensors.Count, "the engine lane has both eyes");
            Assert.AreEqual(UnityLaneSensor.Idle, head.LedColour(), "grey outside a run");
            lane.Bind(q);
            Assert.AreEqual(UnityLaneSensor.Clear, head.LedColour(), "green: nothing in front of it");
        }

        [Test]
        public void TheMarkerStandsAtItsDistanceFromTheEntry()
        {
            var lane = Lane();
            var eye = lane.AddPhotoEye();
            eye.distance = 2f;
            eye.Snap();
            Vector3 expected = lane.transform.TransformPoint(new Vector3(-(6f - 2f), 0.85f, 0f));
            Assert.Less(Vector3.Distance(eye.transform.position, expected), 1e-4f, "4 m before the exit, at the items' height");
            Assert.IsNotNull(eye.transform.Find("Post_Front"));
            Assert.IsNotNull(eye.transform.Find("Post_Back"));
            Assert.IsNotNull(eye.transform.Find("LED"));
            Assert.AreEqual(1, UnityLaneSensor.Of(lane).Count);
        }

        [Test]
        public void AReactionFiltersByPhotoEyeOnlyForEyeSignals()
        {
            var lane = Lane();
            var r = Add<UnityReaction>("Jam alarm");
            r.sources = new List<SElement> { lane };
            r.signal = SignalKind.EyeJammed;
            r.sensor = " Head ";
            Assert.AreEqual("Head", r.ToConfig(se => se.name).Settings.Sensor);
            r.signal = SignalKind.ItemEntered;
            Assert.IsNull(r.ToConfig(se => se.name).Settings.Sensor, "not an eye signal: no filter");
        }

        [Test]
        public void SeveralReturnsDestinationsAreRoutedByTheReturnsStrategy()
        {
            var station = Add<UnityPickingStation>("Pick");
            var a = Add<UnitySink>("Returns A");
            var b = Add<UnitySink>("Returns B");
            station.returnsDestinations = new List<SElement> { a, b, a };
            station.returnsStrategy.strategyType = OutputStrategyType.Expression;
            station.returnsStrategy.routingExpression = "1";
            var cfg = SceneExtractor.Extract(root).Config;
            string pickId = cfg.Elements.First(e => e.Name == "Pick").Id;
            var returns = cfg.Connections.Where(c => c.SourceId == pickId && ConnectionConfig.EffectiveType(c) == "ReturnsOutput")
                             .Select(c => cfg.Elements.First(e => e.Id == c.TargetId).Name).ToArray();
            CollectionAssert.AreEqual(new[] { "Returns A", "Returns B" }, returns, "each destination once, in order");
            var ec = cfg.Elements.First(e => e.Id == pickId);
            Assert.AreEqual("Expression", ec.Get<string>("returnsStrategy.strategyType"));
            Assert.AreEqual("1", ec.Get<string>("returnsStrategy.routingExpression"));

            station.returnsDestinations = new List<SElement> { a };
            var one = SceneExtractor.Extract(root).Config.Elements.First(e => e.Name == "Pick");
            Assert.IsNull(one.SettingsAs<PickingStationSettings>().ReturnsStrategy, "one destination needs no routing");
        }
    }
}
