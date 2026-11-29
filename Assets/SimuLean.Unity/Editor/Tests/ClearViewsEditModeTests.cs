using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Element views clear their item views outside Play (EditMode tests, scene runs in the editor): Unity refuses
    /// <c>Object.Destroy</c> there and logs an error, which fails the test, so views destroy through
    /// <see cref="UnityCompat.DestroyObject"/>.
    /// </summary>
    public class ClearViewsEditModeTests
    {
        private static RandomProcessConfig Constant(float v) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = v };

        [Test]
        public void ElementsHoldingItemsClearTheirViewsInEditMode()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "Box";
                    box.transform.SetParent(test.Root.transform);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Arrivals");
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = Constant(1);
                    src.itemPrefab = box;
                    var queue = test.Make<UnityQueue>("Buffer");
                    var server = test.Make<UnityMultiServer>("Machine");
                    server.delayStrategy = Constant(5);
                    var oven = test.Make<UnityDelay>("Oven");
                    oven.delayStrategy = Constant(10);
                    var sink = test.Make<UnitySink>("Out");
                    src.nextElements = new List<SElement> { queue };
                    queue.nextElements = new List<SElement> { server };
                    server.nextElements = new List<SElement> { oven };
                    oven.nextElements = new List<SElement> { sink };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    clock.AdvanceClock(22);

                    var held = new Dictionary<string, List<GameObject>>
                    {
                        ["queue"] = Views(((ItemsQueue)queue.GetElement()).GetItems()),
                        ["server"] = Views(((MultiServer)server.GetElement()).GetItems()),
                        ["delay"] = Views(((Delay)oven.GetElement()).Items),
                    };
                    foreach (var kv in held) Assert.IsNotEmpty(kv.Value, $"the {kv.Key} holds item views");

                    foreach (var element in test.Root.GetComponentsInChildren<SElement>()) element.ClearViews();

                    foreach (var kv in held)
                        Assert.IsTrue(kv.Value.All(v => v == null), $"the {kv.Key}'s item views are destroyed at once");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void AStorageClearsTheLoadsWaitingForItsOutput()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "Box";
                    box.transform.SetParent(test.Root.transform);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Arrivals");
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = Constant(1);
                    src.itemPrefab = box;
                    var store = test.Make<UnityStorageSystem>("Store");
                    for (int i = 0; i < 4; i++)
                    {
                        var lane = new GameObject("L" + i);
                        lane.transform.SetParent(store.transform);
                        lane.transform.localPosition = new Vector3(i, 0f, 0f);
                    }
                    store.releaseAfterDwell = true;
                    var full = test.Make<UnityQueue>("Full");
                    full.capacity = 1;   // takes one load, then the retrieved ones wait at the storage's outbound point
                    src.nextElements = new List<SElement> { store };
                    store.nextElements = new List<SElement> { full };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    clock.AdvanceClock(6);

                    var waiting = Views(((SimuLean.Storage.StorageSystem)store.GetElement()).OutboundItems);
                    Assert.IsNotEmpty(waiting, "loads retrieved and waiting for the full output");
                    store.ClearViews();
                    Assert.IsTrue(waiting.All(v => v == null), "their views are destroyed with the run's");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        private static List<GameObject> Views(IEnumerable<Item> items)
            => items.Select(it => it.vItem as GameObject).Where(g => g != null).ToList();
    }
}
