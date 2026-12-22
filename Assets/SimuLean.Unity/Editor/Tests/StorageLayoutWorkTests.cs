using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Storage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The storage view lays out only the lanes whose contents changed: its stock at time 0 costs one lane layout per load
    /// (not every lane at every load), an event in the run one or two, and every load is still drawn at its place.
    /// </summary>
    public class StorageLayoutWorkTests
    {
        private const int CountX = 40, CountZ = 10, Lanes = CountX * CountZ, Loads = 300;

        // the run's item views land at the scene root: whatever the test added there goes with it
        private static void Scene(System.Action<TestScene> body)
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

        // a block of 400 lanes (no Transform per lane) holding 300 loads at time 0, one per lane
        private static UnityStorageSystem StockedBlock(TestScene test)
        {
            var store = test.Make<UnityStorageSystem>("Block");
            store.laneGrids.Add(new StorageLaneGridDefinition
            {
                pattern = "{x}_{z}", countX = CountX, countZ = CountZ, pitchX = 1f, pitchZ = 1.5f, capacity = 2,
            });
            var lanes = new List<string>();
            for (int i = 0; i < Loads; i++) lanes.Add($"{i % CountX + 1}_{i / CountX + 1}");
            var table = test.Make<UnityDataTable>("Stock");
            table.tableName = "block stock";
            table.Rows = new Dictionary<string, List<string>> { [StorageContents.DefaultLaneColumn] = lanes };
            store.contentsFrom = table;
            return store;
        }

        [Test]
        public void TheStockAtTimeZeroIsLaidOutOnceALoadNotOnceALoadPerLane()
        {
            Scene(test =>
            {
                var store = StockedBlock(test);
                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();

                var system = store.GetStorageSystem();
                Assert.AreEqual(Lanes, system.Lanes.Count);
                Assert.AreEqual(Loads, system.StoredItems.Count, "the stock at time 0 is stored");
                // the first load lays out every lane once (a new run), each later one its own lane: lanes + loads, where a
                // layout of every lane at every load would be loads × lanes (120 000)
                Assert.LessOrEqual(store.LanesVisited, Lanes + Loads, "lane layouts grow with the loads, not loads × lanes");

                foreach (StorageLane lane in system.Lanes)
                    for (int depth = 0; depth < lane.Count; depth++)
                    {
                        var go = lane.Contents[depth].Item.vItem as GameObject;
                        Assert.IsNotNull(go, $"a load of lane {lane.LaneId} has its view");
                        Vector3 place = store.GridPlace(lane, UnityStorageSystem.TierOf(lane, depth, lane.Count));
                        Assert.AreEqual(0f, (go.transform.position - place).magnitude, 1e-4f, $"the load of lane {lane.LaneId} at its place");
                    }
            });
        }

        [Test]
        public void ALoadPutAwayInTheRunLaysOutItsLaneNotEveryLane()
        {
            Scene(test =>
            {
                var store = StockedBlock(test);
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Box";
                Object.DestroyImmediate(box.GetComponent<Collider>());
                box.transform.SetParent(test.Root.transform);
                box.SetActive(false);
                var src = test.Make<UnitySource>("Totes");
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1f };
                src.itemPrefab = box;
                src.nextElements = new List<SElement> { store };

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                var system = store.GetStorageSystem();
                int stocked = system.StoredItems.Count, laidOutAtStart = store.LanesVisited;
                clock.AdvanceClock(10.5);

                int putAway = system.StoredItems.Count - stocked;
                Assert.Greater(putAway, 5, "loads put away in the run");
                Assert.LessOrEqual(store.LanesVisited - laidOutAtStart, 2 * putAway, "about one lane laid out per put-away");
                foreach (StorageLane lane in system.Lanes)
                    for (int depth = 0; depth < lane.Count; depth++)
                    {
                        var go = (GameObject)lane.Contents[depth].Item.vItem;
                        Vector3 place = store.GridPlace(lane, UnityStorageSystem.TierOf(lane, depth, lane.Count));
                        Assert.AreEqual(0f, (go.transform.position - place).magnitude, 1e-4f, $"the loads of lane {lane.LaneId} at their places");
                    }
            });
        }

        // the views of the stock at time 0 are made from the prefab in one batch: each load still gets its own active copy at
        // its place, and no copy is left over once the run started
        [Test]
        public void EachLoadOfTheStockAtTimeZeroGetsItsOwnCopyOfThePrefabAndNoneIsLeftOver()
        {
            Scene(test =>
            {
                var store = StockedBlock(test);
                var tote = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tote.name = "Tote";
                Object.DestroyImmediate(tote.GetComponent<Collider>());
                tote.transform.SetParent(test.Root.transform);
                tote.transform.localScale = new Vector3(0.6f, 0.3f, 0.4f);
                tote.SetActive(false);
                store.initialItemPrefab = tote;

                var clock = new SimClock(1);
                var bound = new List<SElement>();
                SceneModelBuilder.Build(clock, bound, test.Root).StartModel();
                foreach (var element in bound) element.OnRunStarted();

                var system = store.GetStorageSystem();
                Assert.AreEqual(Loads, system.StoredItems.Count, "the stock at time 0 is stored");
                var views = new HashSet<GameObject>();
                foreach (StorageLane lane in system.Lanes)
                    for (int depth = 0; depth < lane.Count; depth++)
                    {
                        var go = lane.Contents[depth].Item.vItem as GameObject;
                        Assert.IsNotNull(go, $"a load of lane {lane.LaneId} has its view");
                        Assert.IsTrue(views.Add(go), "a view per load");
                        Assert.IsTrue(go.activeInHierarchy, "its view is shown");
                        Assert.AreEqual(tote.transform.localScale, go.transform.localScale, "a copy of the prefab");
                        Vector3 place = store.GridPlace(lane, UnityStorageSystem.TierOf(lane, depth, lane.Count));
                        Assert.AreEqual(0f, (go.transform.position - place).magnitude, 1e-4f, $"the load of lane {lane.LaneId} at its place");
                    }

                int copies = 0;
                foreach (var go in test.Root.scene.GetRootGameObjects())
                    if (go.name.StartsWith("Tote")) copies++;
                Assert.AreEqual(Loads, copies, "one copy per stored load, none left over");
            });
        }
    }
}
