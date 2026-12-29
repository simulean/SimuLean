using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Storage;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Where held loads are drawn, as options of the views: a stacker's layers side by side in its carrier and the released
    /// stack on that carrier; a double-deep lane's places side by side along its depth; a shuttle's body kept on its track
    /// while its load reaches across to the lane; a bench's waiting order containers hidden. View only: nothing here
    /// changes a run.
    /// </summary>
    public class StorageAndStackPlaceViewTests
    {
        private const float Parcel = 0.25f;

        private static GameObject Box(TestScene test, float size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.localScale = Vector3.one * size;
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

        private static UnitySource Feed(TestScene test, string name, GameObject box, SElement to, float every)
        {
            var src = test.Make<UnitySource>(name);
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = every };
            src.itemPrefab = box;
            src.nextElements = new List<SElement> { to };
            return src;
        }

        private static UnityStacker LayeredStacker(TestScene test, int capacity)
        {
            var stacker = test.Make<UnityStacker>("Cages");
            stacker.positionCount = 1;
            stacker.capacity = capacity;
            stacker.itemThickness = Parcel;
            stacker.stackBaseHeight = 0.2f;
            stacker.stackLayout = UnityStacker.StackLayout.Layers;
            stacker.layerSize = new Vector2(0.8f, 0.7f);   // 3 × 2 parcels of 0.25
            return stacker;
        }

        [Test]
        public void ALayeredStackFillsALayerSideBySideBeforeTheNextLayer()
        {
            Scene(test =>
            {
                var stacker = LayeredStacker(test, 20);
                Feed(test, "Parcels", Box(test, Parcel), stacker, 1f);

                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                clock.AdvanceClock(8.5);   // 8 or 9 parcels: a full layer of 6 and the next ones on the second

                Assert.IsTrue(stacker.LayerGrid(0, out int cols, out int rows, out _));
                Assert.AreEqual((3, 2), (cols, rows), "as many as the parcel's footprint fits in the layer");
                var items = stacker.Stacker.Positions[0].Items;
                Assert.GreaterOrEqual(items.Count, 8, "parcels stacked");
                Vector3 baseAt = stacker.StackBaseWorld(0);
                Vector3 P(int i) => ((GameObject)items[i].vItem).transform.position;
                for (int i = 0; i < items.Count; i++)
                {
                    int layer = i / 6;
                    Assert.AreEqual(baseAt.y + Parcel * (layer + 0.5f), P(i).y, 1e-3f, $"parcel {i} on layer {layer}");
                    Assert.LessOrEqual(Mathf.Abs(P(i).x - baseAt.x), 0.4f + 1e-3f, $"parcel {i} within the layer across");
                    Assert.LessOrEqual(Mathf.Abs(P(i).z - baseAt.z), 0.4f + 1e-3f, $"parcel {i} within the layer along");
                }
                var firstLayer = Enumerable.Range(0, 6).Select(P).ToList();
                for (int i = 0; i < 6; i++)
                    for (int j = i + 1; j < 6; j++)
                        Assert.Greater((firstLayer[i] - firstLayer[j]).magnitude, Parcel - 1e-3f, $"parcels {i} and {j} side by side, not on one point");
            });
        }

        [Test]
        public void TheDefaultStackIsStillOneColumn()
        {
            Scene(test =>
            {
                var stacker = LayeredStacker(test, 20);
                stacker.stackLayout = UnityStacker.StackLayout.Column;
                Feed(test, "Parcels", Box(test, Parcel), stacker, 1f);
                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                clock.AdvanceClock(3.5);
                var items = stacker.Stacker.Positions[0].Items;
                Vector3 baseAt = stacker.StackBaseWorld(0);
                for (int i = 0; i < items.Count; i++)
                {
                    Vector3 p = ((GameObject)items[i].vItem).transform.position;
                    Assert.AreEqual(baseAt.y + Parcel * (i + 0.5f), p.y, 1e-3f, $"parcel {i} on the one below");
                    Assert.AreEqual(baseAt.x, p.x, 1e-3f);
                    Assert.AreEqual(baseAt.z, p.z, 1e-3f);
                }
            });
        }

        // a roll cage (0.8 × 1.8 × 0.72) standing on the floor, its LoadSocket on the deck 0.2 above its bottom
        private static GameObject Cage(TestScene test, out Transform socket)
        {
            var cage = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cage.name = "Cage";
            Object.DestroyImmediate(cage.GetComponent<Collider>());
            cage.transform.localScale = new Vector3(0.8f, 1.8f, 0.72f);
            cage.transform.position = new Vector3(0f, 0.9f, 0f);
            cage.transform.SetParent(test.Root.transform, true);
            socket = new GameObject("LoadSocket").transform;
            socket.SetParent(cage.transform, false);
            socket.localPosition = new Vector3(0f, (0.2f - 0.9f) / 1.8f, 0f);
            return cage;
        }

        // a parcel whose pivot is at its bottom (as the library's), drawn at 0.6 of its 0.25 m size (a look's scale)
        private static GameObject SmallParcel(TestScene test)
        {
            var parcel = new GameObject("Parcel");
            parcel.transform.SetParent(test.Root.transform);
            parcel.transform.localScale = Vector3.one * 0.6f;
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(parcel.transform, false);
            body.transform.localScale = Vector3.one * Parcel;
            body.transform.localPosition = new Vector3(0f, Parcel / 2f, 0f);
            parcel.SetActive(false);
            return parcel;
        }

        private static float Bottom(GameObject go) => go.GetComponentInChildren<Renderer>().bounds.min.y;

        [Test]
        public void ParcelsInARollCageRestLayerOnLayerOnItsDeckAsTheyAreDrawnAndAfterRelease()
        {
            Scene(test =>
            {
                Cage(test, out Transform deck);
                var carrier = Cage(test, out _);
                carrier.SetActive(false);
                var stacker = LayeredStacker(test, 12);
                stacker.positionAnchors = new List<Transform> { deck };   // the cage's deck, as a scene anchors it
                stacker.stackBaseHeight = 0.2f;                             // would stand the stack 0.2 above the deck
                stacker.itemPivotAtCentre = true;                           // what the measured view overrides
                stacker.layerColumns = 3;
                stacker.layerRows = 2;
                stacker.heightLabel = "height";
                stacker.stackCarrier = carrier;
                var staging = test.Make<UnityQueue>("Staging");
                staging.transform.position = new Vector3(10f, 0f, 0f);
                stacker.nextElements = new List<SElement> { staging };
                var src = Feed(test, "Parcels", SmallParcel(test), stacker, 1f);
                src.createLabels = new List<string> { "height = 0.25" };   // its size label: the model's height

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                clock.AdvanceClock(9.5);
                var items = stacker.Stacker.Positions[0].Items;
                Assert.GreaterOrEqual(items.Count, 8, "parcels stacked on two layers");
                const float drawn = 0.6f * Parcel;
                float deckY = deck.position.y;
                for (int i = 0; i < items.Count; i++)
                {
                    int layer = i / 6;
                    Assert.AreEqual(deckY + layer * drawn, Bottom((GameObject)items[i].vItem), 1e-3f,
                                    $"parcel {i} rests on layer {layer}: its bottom on the deck or on the parcels below, as drawn");
                }
                int layers = Mathf.CeilToInt(items.Count / 6f);
                float top = items.Max(it => ((GameObject)it.vItem).GetComponentInChildren<Renderer>().bounds.max.y);
                Assert.AreEqual(deckY + layers * drawn, top, 1e-3f, $"{items.Count} parcels make {layers} layers, filled across and along first");

                clock.AdvanceClock(14.5);   // 12 parcels: the stack is released
                var stack = staging.GetElement() is ItemsQueue q ? q.GetItems().FirstOrDefault() : null;
                Assert.IsNotNull(stack, "the stack is released into the staging queue");
                var root = (GameObject)stack.vItem;
                var load = ItemVisuals.LoadSocket(root.transform.Find(UnityStacker.CarrierChild).gameObject);
                var parcels = stack.subItems.Cast<Item>().Select(it => (GameObject)it.vItem).ToList();
                Assert.AreEqual(12, parcels.Count);
                for (int i = 0; i < parcels.Count; i++)
                    Assert.AreEqual(load.position.y + (i / 6) * drawn, Bottom(parcels[i]), 1e-3f,
                                    $"released, parcel {i} still rests on its layer on the carrier's deck");
            });
        }

        [Test]
        public void AReleasedStackStandsOnItsCarrierWithItsItemsInside()
        {
            Scene(test =>
            {
                var cage = GameObject.CreatePrimitive(PrimitiveType.Cube);   // a 0.8 × 1.8 × 0.72 cage, its floor 0.2 up
                cage.name = "Cage";
                cage.transform.localScale = new Vector3(0.8f, 1.8f, 0.72f);
                cage.transform.SetParent(test.Root.transform);
                var socket = new GameObject("LoadSocket").transform;
                socket.SetParent(cage.transform, false);
                socket.localPosition = new Vector3(0f, (0.2f - 0.9f) / 1.8f, 0f);   // 0.2 above its bottom
                cage.SetActive(false);

                var stacker = LayeredStacker(test, 6);
                stacker.layerSize = Vector2.zero;   // from the carrier: 0.72 × 0.64 → 2 × 2
                stacker.stackCarrier = cage;
                var staging = test.Make<UnityQueue>("Staging");
                staging.transform.position = new Vector3(10f, 0f, 0f);
                stacker.nextElements = new List<SElement> { staging };
                Feed(test, "Parcels", Box(test, Parcel), stacker, 1f);

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                Assert.IsTrue(stacker.LayerGrid(0, out int cols, out int rows, out _));
                clock.AdvanceClock(7.5);   // 6 parcels: the stack is released

                var stack = staging.GetElement() is ItemsQueue q ? q.GetItems().FirstOrDefault() : null;
                Assert.IsNotNull(stack, "the stack is released into the staging queue");
                var root = (GameObject)stack.vItem;
                var carrier = root.transform.Find(UnityStacker.CarrierChild);
                Assert.IsNotNull(carrier, "the released stack stands on its carrier");
                var load = ItemVisuals.LoadSocket(carrier.gameObject);
                Assert.AreEqual(0f, (load.position - root.transform.position).magnitude, 1e-3f, "its floor at the stack base");
                var parcels = root.GetComponentsInChildren<Transform>().Where(t => t.parent == root.transform && t != carrier).ToList();
                Assert.AreEqual(6, parcels.Count, "the parcels travel with the stack");
                Bounds cb = carrier.GetComponent<Renderer>().bounds;
                foreach (var p in parcels)
                {
                    Vector3 c = p.position;
                    Assert.IsTrue(c.x > cb.min.x && c.x < cb.max.x && c.z > cb.min.z && c.z < cb.max.z && c.y > load.position.y && c.y < cb.max.y,
                                  $"parcel at {c} inside the cage {cb}");
                }
            });
        }

        [Test]
        public void ADoubleDeepLanesPlacesAreDrawnSideBySideAlongItsDepth()
        {
            Scene(test =>
            {
                var store = test.Make<UnityStorageSystem>("Rack");
                store.transform.rotation = Quaternion.Euler(0f, 90f, 0f);   // the offsets turn with the storage
                store.itemStackSeparation = 0f;
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = "L{x}", countX = 1, countZ = 1, capacity = 2, access = AccessDiscipline.Lifo,
                    placeOffsets = new List<Vector3> { new Vector3(-0.31f, 0f, 0f), new Vector3(0.31f, 0f, 0f) },
                });
                Feed(test, "Totes", Box(test, 0.4f), store, 1f);

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                var lane = store.GetStorageSystem().Lanes.Single();
                double t = 0;
                void Until(int count) { while (lane.Count < count && t < 10) clock.AdvanceClock(t += 0.25); }
                Until(1);
                var c = lane.Coordinate;
                Vector3 at = new Vector3((float)c.X, (float)c.Y, (float)c.Z);
                Vector3 Of(int depth) => ((GameObject)lane.Contents[depth].Item.vItem).transform.position;
                Assert.AreEqual(1, lane.Count);
                Assert.AreEqual(0f, (Of(0) - (at + new Vector3(0f, 0f, 0.31f))).magnitude, 1e-3f, "the first load on place 1 (the rear), turned with the storage");

                Until(2);
                Assert.AreEqual(2, lane.Count);
                Assert.AreEqual(0f, (Of(0) - (at + new Vector3(0f, 0f, -0.31f))).magnitude, 1e-3f, "the newest (the access face) on place 2, in front");
                Assert.AreEqual(0f, (Of(1) - (at + new Vector3(0f, 0f, 0.31f))).magnitude, 1e-3f, "the first one stays behind it");
                Assert.AreEqual(Of(1), store.GridPlace(lane, 0), "the place a carrier sets a load down at is the one drawn");
            });
        }

        [Test]
        public void ALoadAStorageTakesAtOnceStandsInItsBufferUntilTheShuttleLoadsIt()
        {
            Scene(test =>
            {
                UnityTransportNode Node(string id, Vector3 at)
                {
                    var n = test.Make<UnityTransportNode>(id);
                    n.transform.position = at;
                    return n;
                }
                var team = test.Make<UnityResourceTeam>("Shuttle");
                team.travel = TeamTravel.Axes;
                team.axisSpeed = new Vector3(1f, 1f, 1f);
                team.memberPrefab = LibraryModels.Load("ToteShuttleAsrs/ToteShuttle.fbx");
                // far away: a load waits 20 for it
                team.members.Add(new ResourceMemberSpec { name = "Shuttle 1", homeNode = Node("Home", new Vector3(20f, 0f, 0f)), loadTime = 4f, unloadTime = 4f });

                var store = test.Make<UnityStorageSystem>("Rack");
                store.laneGrids.Add(new StorageLaneGridDefinition { pattern = "E{z}", origin = new Vector3(3f, 0f, 3f), countX = 1, countZ = 5, pitchZ = 0.5f });
                store.lanePoints = true;
                store.location = Node("In", Vector3.zero);
                store.transportBy.team = team;

                // a buffer of two places on a shelf 1 m high, its exit towards +X
                var shelf = new GameObject("Shelf Place").transform;
                shelf.SetParent(test.Root.transform);
                shelf.position = new Vector3(-1f, 1f, 0f);
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.transform.position = new Vector3(-1f, 0f, 0f);
                buffer.capacity = 2;
                buffer.layoutMode = QueueLayoutMode.Line;
                buffer.separation = 0.75f;
                buffer.itemPosition = shelf;
                buffer.nextElements = new List<SElement> { store };
                Feed(test, "Totes", Box(test, 0.4f), buffer, 10f).transform.position = new Vector3(-9f, 0f, 0f);

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                team.OnRunStarted();   // the member views, as the clock spawns them in Play
                var view = team.MemberViews[0].GetComponent<UnityVehicleAnimator>();
                void Until(double t) { clock.AdvanceClock(t); view.Animate(t, 1); }
                var system = store.GetStorageSystem();
                Vector3 first = shelf.position + Vector3.up * 0.2f, second = first + Vector3.left * 0.75f;

                double now = 0;
                while (system.PutAwaysInProgress == 0 && now < 30) Until(now += 0.5);
                Item load = system.StoredItems.Single().Item;
                Vector3 At(Item item) => ((GameObject)item.vItem).transform.position;
                Assert.AreEqual(0, buffer.Content, "the storage took it at once: the buffer holds nothing");
                Assert.IsTrue(system.AwaitsPutAway(load));
                Assert.Less((At(load) - first).magnitude, 1e-3f, "it stands on the buffer's first place, not where it came from");

                while (buffer.Content == 0 && now < 60) Until(now += 0.5);
                Item next = ((ItemsQueue)buffer.GetElement()).GetItems().Single();
                Assert.IsTrue(system.AwaitsPutAway(load), "the shuttle has not come yet");
                Assert.Less((At(load) - first).magnitude, 1e-3f, "it keeps its place");
                Assert.Less((At(next) - second).magnitude, 1e-3f, "the next one stands behind it, not in it");

                while (system.AwaitsPutAway(load) && now < 90) Until(now += 0.5);
                Assert.IsTrue(UnityVehicleAnimator.DrawsOnCarrier(load), "the shuttle has it");
                Assert.IsTrue(system.AwaitsPutAway(next), "the storage took the next one");
                Assert.Less((At(next) - first).magnitude, 1e-3f, "which moved up to the first place");
            });
        }

        [Test]
        public void AShuttleReachingFromItsTrackKeepsItsBodyOnTheAisleWhileTheLoadReachesTheLane()
        {
            Scene(test =>
            {
                var team = test.Make<UnityResourceTeam>("Shuttle");
                team.travel = TeamTravel.Axes;
                team.axisSpeed = new Vector3(1f, 1f, 1f);
                team.memberPrefab = LibraryModels.Load("ToteShuttleAsrs/ToteShuttle.fbx");
                Assert.IsNotNull(team.memberPrefab, "the library's tote shuttle");
                team.reachFromTrack = true;
                var home = test.Make<UnityTransportNode>("Home");
                home.transform.position = new Vector3(0f, 0f, -2f);   // on the aisle axis, x = 0
                team.members.Add(new ResourceMemberSpec { name = "Shuttle 1", homeNode = home, loadTime = 4f, unloadTime = 4f });

                var inbound = test.Make<UnityTransportNode>("In");
                inbound.transform.position = Vector3.zero;
                var store = test.Make<UnityStorageSystem>("Rack");
                store.itemStackSeparation = 0f;
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = "E{z}", origin = new Vector3(1.07f, 0f, 3f), countX = 1, countZ = 3, pitchZ = 0.5f, capacity = 2,
                    access = AccessDiscipline.Lifo,
                    placeOffsets = new List<Vector3> { new Vector3(0.31f, 0f, 0f), new Vector3(-0.31f, 0f, 0f) },
                });
                store.lanePoints = true;
                store.location = inbound;
                store.transportBy.team = team;
                Feed(test, "Totes", Box(test, 0.4f), store, 60f);

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                team.OnRunStarted();   // the member views, as the clock spawns them in Play
                var view = team.MemberViews[0].GetComponent<UnityVehicleAnimator>();
                Assert.IsNotNull(view, "the shuttle is drawn as a vehicle");
                var shuttle = view.Executor;
                var arms = team.MemberViews[0].GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Arms");
                Vector3 armsRest = arms != null ? arms.localPosition : Vector3.zero;

                float offTrack = 0f, reached = 0f, armsOut = 0f;
                int atLane = 0;
                for (double t = 0.25; t <= 180; t += 0.25)
                {
                    clock.AdvanceClock(t);
                    view.Animate(t, 1);
                    offTrack = Mathf.Max(offTrack, Mathf.Abs(view.transform.position.x));
                    var step = shuttle.CurrentStep;
                    if (shuttle.CurrentLeg == null && step != null && step.Kind == StepKind.Unload && shuttle.Location != inbound.NodeId)
                    {
                        atLane++;
                        double u = (t - shuttle.StepStartTime) / (shuttle.StepEndTime - shuttle.StepStartTime);
                        if (u > 0.55 && u < 0.65) reached = Mathf.Max(reached, ((GameObject)step.Item.vItem).transform.position.x);
                        if (arms != null) armsOut = Mathf.Max(armsOut, (arms.localPosition - armsRest).magnitude);
                    }
                }
                Assert.Greater(atLane, 0, "the shuttle set loads down at the lanes' points");
                Assert.Less(offTrack, 1e-3f, "its body stays on the aisle axis, never at the lane points 1.07 m off it");
                Assert.AreEqual(1.07f + 0.31f, reached, 0.02f, "the load reaches across to its place in the lane (the rear one first)");
                if (arms != null) Assert.Greater(armsOut, 0.3f, "the model's arms reach out with it");
            });
        }

        [Test]
        public void LevelShuttlesOnOneAisleRailPassEachOtherEachDrawnAtItsOwnLevel()
        {
            Scene(test =>
            {
                UnityTransportNode Node(string id, Vector3 at)
                {
                    var n = test.Make<UnityTransportNode>(id);
                    n.transform.position = at;
                    return n;
                }
                var team = test.Make<UnityResourceTeam>("Shuttles");
                team.travel = TeamTravel.Axes;
                team.axisSpeed = new Vector3(1f, 1f, 1f);
                team.memberPrefab = LibraryModels.Load("ToteShuttleAsrs/ToteShuttle.fbx");
                team.reachFromTrack = true;
                // one rail along the aisle (Z), gap 3: the two homes are 2 m apart along it, allowed only on separate lanes
                team.useRail = true;
                team.rail = new TeamRailSpec { axis = RailAxis.Z, gap = 3f, laneKey = "level" };
                var home1 = Node("Home 1", new Vector3(0f, 0f, -1f));
                var home2 = Node("Home 2", new Vector3(0f, 2f, 1f));
                var far1 = Node("Far 1", new Vector3(0f, 0f, 8f));
                var far2 = Node("Far 2", new Vector3(0f, 2f, -8f));
                team.members.Add(new ResourceMemberSpec { name = "Level 1", homeNode = home1, properties = new List<string> { "level = 1" } });
                team.members.Add(new ResourceMemberSpec { name = "Level 2", homeNode = home2, properties = new List<string> { "level = 2" } });

                Assert.AreEqual("level", SceneExtractor.Extract(test.Root).Config.ResourceTeams.Single().Rail.LaneKey, "the lane key extracted");
                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                team.OnRunStarted();   // the member views, as the clock spawns them in Play
                var rail = team.Dispatcher.Rail;
                var views = team.MemberViews.Select(v => v.GetComponent<UnityVehicleAnimator>()).ToList();
                Assert.AreEqual(2, views.Count(v => v != null), "both shuttles drawn as vehicles");
                Assert.AreEqual("1", rail.LaneOf(views[0].Executor));
                Assert.AreEqual("2", rail.LaneOf(views[1].Executor));

                // each drives past the other along the aisle at once
                views[0].Executor.Execute(new TaskSequence(TaskType.Transport, null, "out").Travel(far1.NodeId));
                views[1].Executor.Execute(new TaskSequence(TaskType.Transport, null, "out").Travel(far2.NodeId));
                float[] offLevel = { 0f, 0f };
                for (double t = 0.25; t <= 12; t += 0.25)
                {
                    clock.AdvanceClock(t);
                    for (int i = 0; i < 2; i++)
                    {
                        views[i].Animate(t, 1);
                        offLevel[i] = Mathf.Max(offLevel[i], Mathf.Abs(views[i].transform.position.y - 2f * i));
                    }
                }
                Assert.AreEqual(0, rail.Waits, "neither waited for the other");
                Assert.AreEqual(8f, views[0].transform.position.z, 0.01f, "level 1 drawn at its far end, past level 2's home");
                Assert.AreEqual(-8f, views[1].transform.position.z, 0.01f, "level 2 drawn at its far end, past level 1's home");
                Assert.Less(offLevel[0] + offLevel[1], 1e-3f, "each drawn at its own level all along");
                Assert.Less(Mathf.Abs(views[0].transform.position.x) + Mathf.Abs(views[1].transform.position.x), 1e-3f, "both on the aisle axis");
            });
        }

        [Test]
        public void ABenchCanHideItsWaitingOrderContainersOrDrawThemOnlyOnItsSockets()
        {
            // two stock sockets, and none (a single-line bench model: Sockets Only then draws no waiting order, as Hidden)
            foreach (int sockets in new[] { 2, 0 })
            foreach (var mode in new[] { UnityPickingStation.OpenOrderView.Row, UnityPickingStation.OpenOrderView.SocketsOnly, UnityPickingStation.OpenOrderView.Hidden })
            {
                var go = new GameObject("Bench");
                var made = new List<GameObject>();
                try
                {
                    foreach (var (name, x) in new[] { ("StockSocket_0", 0.4f), ("StockSocket_1", -0.4f) }.Take(sockets))
                    {
                        var s = new GameObject(name).transform;
                        s.SetParent(go.transform, false);
                        s.localPosition = new Vector3(x, 0.8f, 0f);
                    }
                    var view = go.AddComponent<UnityPickingStation>();
                    view.sourceContainers = true;
                    view.stockCapacity = 1;
                    view.openOrders = 4;
                    view.openOrderView = mode;
                    var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => view);
                    model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(view) } });
                    var station = (PickingStation)model.Find("Bench");
                    view.Bind(station);
                    station.Start();

                    var orders = new List<Item>();
                    for (int k = 0; k < 4; k++)
                    {
                        var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        b.name = "Order" + k;
                        b.transform.localScale = new Vector3(0.6f, 0.3f, 0.4f);
                        made.Add(b);
                        var order = new Item(0) { vItem = b };
                        order.SetLabelValue("pick_C", 1);   // no source holds C: the orders stay open
                        Assert.IsTrue(station.Receive(order), "an open order enters");
                        orders.Add(order);
                    }
                    var lateUpdate = typeof(UnityPickingStation).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    lateUpdate.Invoke(view, null);
                    var job = typeof(UnityPickingStation).GetMethod("Job", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(view, null) as Item;

                    bool Shown(Item it) => ((GameObject)it.vItem).GetComponent<Renderer>().enabled;
                    foreach (var order in orders)
                    {
                        int cell = station.PutWallCell(order);
                        bool expected = order == job || mode == UnityPickingStation.OpenOrderView.Row
                                        || mode == UnityPickingStation.OpenOrderView.SocketsOnly && cell >= 0 && cell < sockets;
                        Assert.AreEqual(expected, Shown(order), $"{mode}, {sockets} sockets: the order on cell {cell}");
                        Assert.AreEqual(!expected, view.Hides((GameObject)order.vItem), $"{mode}, {sockets} sockets: hidden by the bench");
                    }

                    view.openOrderView = UnityPickingStation.OpenOrderView.Row;   // shown again when it no longer hides them
                    lateUpdate.Invoke(view, null);
                    Assert.IsTrue(orders.All(Shown), $"{mode}, {sockets} sockets, then Row: every order drawn again");
                }
                finally
                {
                    foreach (var m in made) if (m != null) Object.DestroyImmediate(m);
                    Object.DestroyImmediate(go);
                }
            }
        }
    }
}
