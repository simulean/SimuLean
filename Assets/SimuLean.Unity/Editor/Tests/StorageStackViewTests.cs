using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Storage;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A storage's stacks as drawn: a Lifo lane's newest load (its access face) on top of the stack, a Fifo lane in its
    /// order; a crane putting a load away lowers it onto the stack's top (the storage view answers where it will rest), not
    /// down to the lane's point, and over the place it will rest at when that is beside the point. View only.
    /// </summary>
    public class StorageStackViewTests
    {
        private const float Sep = 1f;

        private static GameObject Box(TestScene test)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.SetActive(false);
            return box;
        }

        // the run's item and member views land at the scene root: whatever the test added there goes with it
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

        private static UnityStorageSystem Fed(TestScene test, string name, Vector3 at, GameObject box)
        {
            var store = test.Make<UnityStorageSystem>(name);
            store.transform.position = at;
            store.itemStackSeparation = Sep;
            var src = test.Make<UnitySource>(name + " Boxes");
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10 };
            src.itemPrefab = box;
            src.nextElements = new List<SElement> { store };
            return store;
        }

        private static StorageLaneGridDefinition OneStack(AccessDiscipline access)
            => new StorageLaneGridDefinition { pattern = "S{x}", countX = 1, countZ = 1, capacity = 4, access = access };

        [Test]
        public void TheNewestLoadOfALifoLaneIsDrawnOnTopOfItsStack()
        {
            Scene(test =>
            {
                var box = Box(test);
                var lifoGrid = Fed(test, "Lifo Grid", new Vector3(0f, 0f, 0f), box);
                lifoGrid.laneGrids.Add(OneStack(AccessDiscipline.Lifo));
                var fifoGrid = Fed(test, "Fifo Grid", new Vector3(10f, 0f, 0f), box);
                fifoGrid.laneGrids.Add(OneStack(AccessDiscipline.Fifo));
                var floor = Fed(test, "Floor Stack", new Vector3(20f, 0f, 0f), box);
                var anchor = new GameObject("Stack").transform;
                anchor.SetParent(floor.transform, false);
                floor.lanes.Add(new StorageLaneDefinition { anchor = anchor, kind = StorageLaneKind.FloorBlock, capacity = 4 });

                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                clock.AdvanceClock(35);

                void Check(UnityStorageSystem s, float baseY, bool newestOnTop)
                {
                    var lane = s.GetStorageSystem().Lanes.Single();
                    int n = lane.Count;
                    Assert.GreaterOrEqual(n, 3, $"{s.name}: loads stored");
                    for (int d = 0; d < n; d++)
                    {
                        int tier = newestOnTop ? n - 1 - d : d;
                        float y = ((GameObject)lane.Contents[d].Item.vItem).transform.position.y;
                        Assert.AreEqual(baseY + Sep * tier, y, 1e-4f, $"{s.name}: the load at depth {d} of {n} on tier {tier}");
                    }
                }
                Check(lifoGrid, 0f, newestOnTop: true);      // the access face (the newest) on top, the oldest on the ground
                Check(fifoGrid, 0f, newestOnTop: false);     // a Fifo lane in its order (index 0, its oldest, on the ground)
                Check(floor, Sep, newestOnTop: true);        // above its anchor, the newest on top
            });
        }

        [Test]
        public void TheCraneSetsALoadDownOnTheStackTop()
        {
            Scene(test =>
            {
                var box = Box(test);
                var team = test.Make<UnityResourceTeam>("Crane");
                team.travel = TeamTravel.Axes;
                team.axisSpeed = new Vector3(2f, 1f, 1f);
                team.memberPrefab = LibraryModels.Load(LibraryPresets.Members + "GoliathCrane.prefab");
                Assert.IsNotNull(team.memberPrefab);
                var home = test.Make<UnityTransportNode>("Home");
                home.transform.position = new Vector3(6f, 0f, -4f);
                team.members.Add(new ResourceMemberSpec { name = "Crane 1", homeNode = home, loadTime = 10f, unloadTime = 10f });

                var inbound = test.Make<UnityTransportNode>("In");
                inbound.transform.position = Vector3.zero;
                var store = Fed(test, "Stack", Vector3.zero, box);
                var grid = OneStack(AccessDiscipline.Lifo);
                grid.origin = new Vector3(12f, 0f, 0f);
                store.laneGrids.Add(grid);
                store.lanePoints = true;
                store.location = inbound;
                store.transportBy.team = team;
                test.Root.GetComponentsInChildren<UnitySource>().Single().interArrivalDistribution.constantValue = 60;

                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                team.OnRunStarted();   // the member views, as the clock spawns them in Play
                var view = team.MemberViews[0].GetComponent<CraneResourceView>();
                Assert.IsNotNull(view, "the member is drawn as a crane");
                var crane = view.Executor;
                var lane = store.GetStorageSystem().Lanes.Single();
                float laneY = (float)lane.Coordinate.Y;

                var held = new Dictionary<Item, float>();   // a load's height while the crane holds it down, before the release
                float worst = 0f, highest = float.MinValue;
                int checkedLoads = 0;
                for (double t = 0.5; t <= 400; t += 0.5)
                {
                    clock.AdvanceClock(t);
                    view.DrawAt(t);
                    var step = crane.CurrentStep;
                    if (step != null && step.Kind == StepKind.Unload && crane.Location == lane.NodeId)
                    {
                        double u = (t - crane.StepStartTime) / (crane.StepEndTime - crane.StepStartTime);
                        if (u > view.lowerShare + 0.01 && u < 0.49) held[step.Item] = ((GameObject)step.Item.vItem).transform.position.y;
                    }
                    foreach (var kv in held.ToList())
                    {
                        if (crane.Carried.Contains(kv.Key) || !lane.Contents.Any(c => c.Item == kv.Key)) continue;
                        float rest = ((GameObject)kv.Key.vItem).transform.position.y;
                        worst = Mathf.Max(worst, Mathf.Abs(rest - kv.Value));
                        highest = Mathf.Max(highest, rest);
                        checkedLoads++;
                        held.Remove(kv.Key);
                    }
                }
                Assert.GreaterOrEqual(checkedLoads, 3, "loads put away by the crane");
                Assert.GreaterOrEqual(highest, laneY + 2 * Sep - 1e-3f, "set down on top of two others");
                Assert.Less(worst, 0.02f, $"lowered to where it rests on the stack, not to the lane's point ({worst:0.###} m off)");
            });
        }

        // a view with a place beside the point (a crane's own platform): it answers for that point only
        private sealed class Beside : IItemRestPlace
        {
            public string Node;
            public Vector3 At;
            public bool RestOf(Item item, string node, TaskExecutor carrier, out Vector3 pivot)
            {
                pivot = At;
                return node == Node && carrier != null;
            }
        }

        // a crane's head in the world's plan, never clamped: what the view asks of it is what it draws
        private sealed class FreeRig : ICraneRig
        {
            private float cup = 20f;
            public bool HasHead => true;
            public float RestCup => 20f;
            public Vector2 Plan { get; private set; }
            public Vector3 CupWorld => new Vector3(Plan.x, cup, Plan.y);
            public Vector2 PlanOf(Vector3 world) => new Vector2(world.x, world.z);
            public float HeightOf(Vector3 world) => world.y;
            public void SetHead(Vector2 plan, float c) { Plan = plan; cup = c; }
            public void FitAround(IEnumerable<Vector3> worldPoints, float margin = 1f) { }
        }

        // Reverted (the head kept over the point): the crane lowers the load over the point and it jumps sideways to its
        // place when released — the plan check fails.
        [Test]
        public void TheCraneLowersALoadOverItsRestPlaceWhenThatIsBesideThePoint()
        {
            var go = new GameObject("Crane");
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var beside = new Beside { Node = "P", At = new Vector3(10.5f, 17f, 3f) };   // the platform's place beside the point
            try
            {
                var clock = new SimClock(1);
                var points = new SimuLean.Transport.TransportNetwork();
                points.AddNode("P", 12, 0, 0);
                var crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "P" };
                crane.Start();
                var view = go.AddComponent<CraneResourceView>();
                view.Bind(crane, points, new FreeRig());
                box.transform.position = new Vector3(12f, 0.5f, 0f);   // where it lies, under the point
                var item = new Item(0) { vItem = box };
                crane.Execute(new TaskSequence(TaskType.Transport, null, "Set down").Load(item, () => 10).Unload(item, () => 10));
                ItemRestPlaces.Register(beside);   // asked first (the last registered)

                int held = 0;
                for (double t = 0.25; t <= 20; t += 0.25)
                {
                    clock.AdvanceClock(t);
                    view.DrawAt(t);
                    var step = crane.CurrentStep;
                    if (step == null || step.Kind != StepKind.Unload) continue;
                    double u = (t - crane.StepStartTime) / (crane.StepEndTime - crane.StepStartTime);
                    if (u <= view.lowerShare + 0.01 || u >= 1 - view.lowerShare - 0.01) continue;
                    Assert.Less(Vector2.Distance(view.Rig.Plan, new Vector2(beside.At.x, beside.At.z)), 1e-3f,
                                "down over the place the load will rest at, not over the point");
                    held++;
                }
                Assert.Greater(held, 0, "the load held down while the test watched");
                Assert.Less(Vector2.Distance(view.Rig.Plan, new Vector2(12f, 0f)), 1e-3f, "back over the point once the step is over");
            }
            finally
            {
                ItemRestPlaces.Unregister(beside);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(box);
            }
        }
    }
}
