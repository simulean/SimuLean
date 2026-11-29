using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The core element views draw their plain layouts: a Delay and a Queue put an item straight at its layout place, a
    /// Multi-Server puts it in its slot keeping the heading it came with, and a pitched item is measured upright. Motions
    /// made for one kind of element are not part of these views.
    /// </summary>
    public class CoreViewDefaultsTests
    {
        private static GameObject Cube(string name, Vector3 at, Quaternion rotation)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetPositionAndRotation(at, rotation);
            return go;
        }

        // builds the element with the component as its view and binds the component to it, as a scene run does
        // (SceneModelBuilder): a plain headless build gives the element a headless view, which drops the item's visual
        private static T Built<T>(SElement component, SimClock clock) where T : Element
        {
            var model = new HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => component as IVElement);
            model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(component) } });
            var built = (T)model.Find(component.name);
            component.Bind(built);
            return built;
        }

        [Test]
        public void ADelayLaysItsItemsOutInALineAtOnce()
        {
            var go = new GameObject("Cure");
            var head = new GameObject("Head");
            var box = Cube("Box", new Vector3(-20f, 3f, 7f), Quaternion.Euler(0f, 30f, 0f));
            var next = Cube("Box2", new Vector3(-20f, 3f, 7f), Quaternion.identity);
            try
            {
                var d = go.AddComponent<UnityDelay>();
                d.delayStrategy.strategyType = RandomProcessType.Constant;
                d.delayStrategy.constantValue = 10.0;
                d.layoutMode = QueueLayoutMode.Line;
                d.separation = 2f;
                head.transform.SetParent(go.transform, false);
                head.transform.localPosition = new Vector3(4f, 0f, 0f);
                d.itemPosition = head.transform;
                var clock = new SimClock(1);
                var delay = Built<Delay>(d, clock);
                delay.Start();
                var first = new Item(0) { vItem = box };
                var second = new Item(0) { vItem = next };
                delay.Receive(first);
                delay.Receive(second);

                Assert.AreEqual(new Vector3(4f, 0.5f, 0f).ToString("F3"), box.transform.position.ToString("F3"),
                                "the head at its place at once, its bottom on the item position");
                Assert.AreEqual(new Vector3(2f, 0.5f, 0f).ToString("F3"), next.transform.position.ToString("F3"), "the next one a step behind, along −X");
                Assert.Less(Quaternion.Angle(ItemVisuals.AlongFlow, box.transform.rotation), 0.01f, "facing the flow");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(box);
                Object.DestroyImmediate(next);
            }
        }

        [Test]
        public void AQueuePutsAnItemAtItsLayoutPlaceAtOnce()
        {
            var go = new GameObject("Buffer");
            var box = Cube("Box", new Vector3(12f, 0f, -5f), Quaternion.identity);
            try
            {
                var q = go.AddComponent<UnityQueue>();
                q.layoutMode = QueueLayoutMode.Stack;
                q.capacity = 5;
                var clock = new SimClock(1);
                var queue = Built<ItemsQueue>(q, clock);
                queue.Start();
                var item = new Item(0) { vItem = box };
                queue.Receive(item);

                ItemVisuals.Footprint(q, out _, out Vector3 top);
                Assert.AreEqual((top + Vector3.up * 0.5f).ToString("F3"), box.transform.position.ToString("F3"),
                                "on the queue at once, its bottom on the top of its footprint: no glide from where it came");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(box);
            }
        }

        [Test]
        public void AMultiServerPutsAnItemInItsSlotKeepingTheHeadingItCameWith()
        {
            var go = new GameObject("Press");
            var box = Cube("Box", new Vector3(-6f, 0f, 3f), Quaternion.Euler(0f, 30f, 0f));
            try
            {
                go.transform.position = new Vector3(5f, 0f, 2f);
                var m = go.AddComponent<UnityMultiServer>();
                m.capacity = 1;
                m.delayStrategy.strategyType = RandomProcessType.Constant;
                m.delayStrategy.constantValue = 100.0;
                var clock = new SimClock(1);
                var server = Built<MultiServer>(m, clock);
                server.Start();
                var item = new Item(0) { vItem = box };
                Assert.IsTrue(server.Receive(item), "the station takes the item");
                m.PlaceItems();

                ItemVisuals.Footprint(m, out _, out Vector3 top);
                Assert.AreEqual((top + Vector3.up * 0.5f).ToString("F3"), box.transform.position.ToString("F3"),
                                "in its slot at once, its bottom on the station: no ride from where it came");
                Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 30f, 0f), box.transform.rotation), 0.01f,
                            "the station does not turn the item to its flow");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(box);
            }
        }

        // A new item passing straight on to a station that only positions its items: reverted (the source set its position
        // only), it stands at its prefab's heading (sideways to the line) in the station's slot.
        [Test]
        public void ASourcesNewItemFacesItsFlowAndAStationKeepsThatHeading()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new System.Collections.Generic.HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var prefab = Cube("BodyPrefab", Vector3.zero, Quaternion.identity);
                    prefab.transform.SetParent(test.Root.transform);
                    prefab.SetActive(false);
                    var srcGo = new GameObject("Src");
                    srcGo.transform.SetParent(test.Root.transform);
                    srcGo.transform.SetPositionAndRotation(new Vector3(-6f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));   // a line flowing along world −X
                    var src = srcGo.AddComponent<UnitySource>();
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10 };
                    src.itemPrefab = prefab;
                    src.separation = 0f;
                    var stGo = new GameObject("Station");
                    stGo.transform.SetParent(test.Root.transform);
                    stGo.transform.SetPositionAndRotation(new Vector3(-12f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
                    var station = stGo.AddComponent<UnityMultiServer>();
                    station.capacity = 1;
                    station.delayStrategy.strategyType = RandomProcessType.Constant;
                    station.delayStrategy.constantValue = 100.0;
                    src.nextElements = new System.Collections.Generic.List<SElement> { station };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new System.Collections.Generic.List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(10.5);
                    station.PlaceItems();
                    var item = System.Linq.Enumerable.FirstOrDefault(station.GetElement().StatsCollector.ItemsInside);
                    Assert.IsNotNull(item, "the first item went straight into the station");
                    var go = (GameObject)item.vItem;
                    Quaternion flow = srcGo.transform.rotation * ItemVisuals.AlongFlow;
                    Assert.Less(Quaternion.Angle(flow, src.FlowHeading), 0.01f);
                    Assert.Less(Quaternion.Angle(flow, go.transform.rotation), 0.01f,
                                "its front (+Z) along the flow (the source's +X), kept in the station's slot");
                    Assert.AreEqual(1f, Vector3.Dot(go.transform.forward, Vector3.left), 1e-4f, "facing world −X, the way it travels");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void APitchedItemsPivotHeightIsMeasuredUpright()
        {
            var box = Cube("Box", Vector3.zero, Quaternion.Euler(45f, 30f, 0f));
            try
            {
                Assert.AreEqual(0.5f, ItemVisuals.PivotHeight(box), 1e-3f,
                                "an item still pitched (from a sloped path) is placed level: measured as if upright, not by its tilted box");
                box.transform.rotation = Quaternion.identity;
                Assert.AreEqual(0.5f, ItemVisuals.PivotHeight(box), 1e-3f);
            }
            finally { Object.DestroyImmediate(box); }
        }
    }
}
