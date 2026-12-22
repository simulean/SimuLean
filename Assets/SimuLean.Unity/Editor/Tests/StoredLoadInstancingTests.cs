using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Collections;
using SimuLean.Storage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A storage with Instance Stored Loads draws the loads resting in its lanes GPU-instanced: one instance per stored load
    /// (its renderers stop drawing, the object stays), following stores and retrievals; a load that moves (a carrier lifting
    /// it) draws itself again and rests instanced once its lane is laid out again; a load keeps its colour. View only.
    /// </summary>
    public class StoredLoadInstancingTests
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private static GameObject Box(TestScene test)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.SetActive(false);
            return box;
        }

        // the run's item views land at the scene root: whatever the test added there goes with it
        private static void Scene(System.Action<TestScene> body)
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try { body(test); }
                finally
                {
                    // no OnDisable outside Play: the instancers stop drawing (and listening) here
                    foreach (var s in test.Root.GetComponentsInChildren<UnityStorageSystem>(true)) s.RestingLoads?.Clear();
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        // a stack of 8 fed a box every 10 time units, emptied into a sink by retrievals
        private static UnityStorageSystem Store(TestScene test, out SimClock clock, bool instanced = true)
        {
            var store = test.Make<UnityStorageSystem>("Store");
            store.itemStackSeparation = 1f;
            store.instanceStoredLoads = instanced;
            store.laneGrids.Add(new StorageLaneGridDefinition { pattern = "S{x}", capacity = 8, access = AccessDiscipline.Direct });
            var src = test.Make<UnitySource>("Boxes");
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10 };
            src.itemPrefab = Box(test);
            src.nextElements = new List<SElement> { store };
            var sink = test.Make<UnitySink>("Out");
            store.nextElements = new List<SElement> { sink };

            clock = new SimClock(1);
            var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
            model.StartModel();
            return store;
        }

        private static Renderer RendererOf(Item item) => ((GameObject)item.vItem).GetComponentInChildren<Renderer>(true);

        [Test]
        public void TheInstancedLoadsFollowStoresAndRetrievals()
        {
            Scene(test =>
            {
                var plain = Store(test, out var plainClock, instanced: false);
                Assert.IsNull(plain.RestingLoads, "off by default: every stored load keeps its own renderer");
                Object.DestroyImmediate(plain.gameObject);
            });
            Scene(test =>
            {
                var store = Store(test, out var clock);
                var loads = store.RestingLoads;
                Assert.IsNotNull(loads, "Instance Stored Loads on");
                var lane = store.GetStorageSystem().Lanes.Single();

                clock.AdvanceClock(35);
                loads.Frame(null);
                int n = lane.Count;
                Assert.GreaterOrEqual(n, 3, "loads stored");
                Assert.AreEqual(n, loads.Loads, "every stored load rests instanced");
                Assert.AreEqual(n, loads.Instances, "one instance per load (a box: one mesh, one material)");
                Assert.AreEqual(1, loads.DrawCalls, "the loads of one mesh, material and colour in one draw");
                foreach (var s in lane.Contents)
                {
                    Assert.IsTrue(RendererOf(s.Item).forceRenderingOff, "its own renderer does not draw it");
                    Assert.IsTrue(RendererOf(s.Item).enabled, "the renderer stays enabled (picking still finds it)");
                }

                var taken = lane.Contents[0].Item;
                Assert.IsTrue(store.GetStorageSystem().RequestRetrieval(ListQuery.All.Where(e => e.Item == taken), null), "retrieval accepted");
                clock.AdvanceClock(36);
                loads.Frame(null);
                Assert.IsFalse(loads.Holds(taken), "a retrieved load is no longer drawn instanced");
                if (taken.vItem is GameObject go && go != null)
                    Assert.IsFalse(go.GetComponentInChildren<Renderer>(true).forceRenderingOff, "it draws itself again");
                Assert.AreEqual(lane.Count, loads.Loads, "the instanced loads are the lane's");
                Assert.AreEqual(lane.Count, loads.Instances, "and so are the instances");

                clock.AdvanceClock(55);
                loads.Frame(null);
                Assert.AreEqual(lane.Count, loads.Instances, "a new store adds its instance");
            });
        }

        [Test]
        public void AStoredLoadThatMovesDrawsItselfUntilItsLaneIsLaidOutAgain()
        {
            Scene(test =>
            {
                var store = Store(test, out var clock);
                var loads = store.RestingLoads;
                var lane = store.GetStorageSystem().Lanes.Single();
                clock.AdvanceClock(35);
                loads.Frame(null);
                int n = lane.Count;

                var item = lane.Contents[0].Item;
                var go = (GameObject)item.vItem;
                Vector3 rest = go.transform.position;
                go.transform.position = rest + Vector3.up * 5f;   // lifted, as a carrier does
                loads.Frame(null);
                Assert.IsFalse(loads.Holds(item), "a load that moves is an ordinary object again");
                Assert.IsFalse(RendererOf(item).forceRenderingOff, "it draws itself while it moves");
                Assert.AreEqual(n - 1, loads.Instances, "its instance is gone");

                clock.AdvanceClock(45);   // the next store lays the lane out again
                loads.Frame(null);
                Assert.IsTrue(loads.Holds(item), "back in its place, it rests instanced again");
                Assert.AreEqual(rest, go.transform.position, "at its place in the lane");
                Assert.AreEqual(lane.Count, loads.Instances, "one instance per stored load");
            });
        }

        [Test]
        public void StoredLoadsKeepTheirColourWhenInstanced()
        {
            Scene(test =>
            {
                ItemViews.Install();   // item looks applied to the visuals, as the scene's clock does
                var store = Store(test, out var clock);
                var loads = store.RestingLoads;
                var lane = store.GetStorageSystem().Lanes.Single();
                clock.AdvanceClock(35);
                loads.Frame(null);

                var red = lane.Contents[0].Item;
                red.SetLook(new ItemLook(new LookColor(1, 0, 0)));
                loads.Frame(null);
                Assert.IsTrue(loads.Holds(red), "a new look is captured again, still instanced");
                var colours = loads.ColorsOf(red);
                Assert.IsNotEmpty(colours);
                foreach (var c in colours) Assert.AreEqual((Color?)Color.red, c, "drawn with the colour its look gives it");

                foreach (var s in lane.Contents)
                {
                    var r = RendererOf(s.Item);
                    Color? own = null;
                    if (r.HasPropertyBlock())
                    {
                        var block = new MaterialPropertyBlock();
                        r.GetPropertyBlock(block);
                        if (!block.isEmpty && block.HasColor(BaseColor)) own = block.GetColor(BaseColor);
                    }
                    foreach (var c in loads.ColorsOf(s.Item)) Assert.AreEqual(own, c, "each load drawn with its renderer's colour");
                }
                Assert.AreEqual(lane.Count, loads.Instances, "one instance per stored load");
                Assert.AreEqual(2, loads.DrawCalls, "the red load in a draw of its own");
            });
        }
    }
}
