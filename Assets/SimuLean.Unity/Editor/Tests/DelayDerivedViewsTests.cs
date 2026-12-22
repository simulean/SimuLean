using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Delay's derived view (<see cref="ConveyorDelayView"/>) on models built and bound as a run does, stepped in edit
    /// mode: items in the order they came, a gap apart, accumulating at a blocked exit and catching up without a jump; a
    /// U-turn through two turning chambers in piece order (the tables aligned, the item still while it turns); a paced
    /// line's ends; a pose continuous from a queue onto the conveyor and on to a station; the extracted model identical with
    /// or without the view; no allocation in a frame.
    /// </summary>
    public class DelayDerivedViewsTests
    {
        private const double Dt = 0.05;

        private static RandomProcessConfig Constant(double v) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = v };

        private static GameObject Cube(string name, Vector3 scale, Transform parent = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localScale = scale;
            return go;
        }

        private static Transform Node(Transform parent, string name, Vector3 local, float yaw = 0f)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        // a source of 0.4 m boxes every `every` (the first after one interval)
        private static UnitySource Source(TestScene test, string name, double every, Vector3 at)
        {
            var box = Cube(name + "Box", Vector3.one * 0.4f, test.Root.transform);
            box.SetActive(false);
            var src = test.Make<UnitySource>(name);
            src.transform.position = at;
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = Constant(every);
            src.itemPrefab = box;
            src.separation = 0f;   // drawn at its point (no stacking offset): where the next element takes it from
            return src;
        }

        // the run's item views land at the scene root: whatever the test added there goes with it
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

        // builds and binds the scene model as a run does, then steps the model and the views every Dt
        private sealed class Run
        {
            public readonly SimClock Clock = new SimClock(1);
            public double Time;
            private readonly Action<double> views;

            public Run(TestScene test, Action<double> views)
            {
                this.views = views;
                SceneModelBuilder.Build(Clock, new List<SElement>(), test.Root).StartModel();
            }

            public void To(double to, Action<double> each = null)
            {
                double from = Time;
                int n = Math.Max(1, (int)Math.Ceiling((to - from) / Dt - 1e-9));
                for (int k = 1; k <= n; k++)
                {
                    Time = k == n ? to : from + k * Dt;
                    Clock.AdvanceClock(Time);
                    views(Time);
                    each?.Invoke(Time);
                }
            }
        }

        // the element built with the component as its view and bound to it, as a scene run does, without neighbours
        private static T Built<T>(SElement component, SimClock clock) where T : Element
        {
            var model = new HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => component as IVElement);
            model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(component) } });
            var built = (T)model.Find(component.name);
            component.Bind(built);
            return built;
        }

        private static GameObject View(Item it) => it?.vItem as GameObject;

        // a straight conveyor from (-5, 0.5, 0) to (5, 0.5, 0)
        private static UnityDelay StraightConveyor(TestScene test, double stay, float separation)
        {
            var d = test.Make<UnityDelay>("Conveyor");
            d.delayStrategy = Constant(stay);
            d.separation = separation;
            d.itemView = DelayItemView.Conveyor;
            Node(d.transform, ServicePlaces.WayInName, new Vector3(-5f, 0.5f, 0f));
            Node(d.transform, ServicePlaces.WayOutName, new Vector3(5f, 0.5f, 0f));
            return d;
        }

        // ── FIFO, accumulation, catch-up ─────────────────────────────────────

        // Reverted (no derived view: the Delay's layout), the items stand on a grid at once: the head is not at the exit and the
        // order / gap checks along the path fail.
        [Test]
        public void ItemsAccumulateAtABlockedExitInTheOrderTheyCameAGapApartAndCatchUpWithoutAJump()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 1, new Vector3(-8f, 0f, 0f));
                var conveyor = StraightConveyor(test, 3, 1f);
                conveyor.capacity = 10;   // what its 10 m hold a metre apart: the next ones wait at the source, not spilled back past it
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.transform.position = new Vector3(10f, 0f, 0f);
                booth.capacity = 1;
                booth.delayStrategy = Constant(5);
                src.nextElements = new List<SElement> { conveyor };
                conveyor.nextElements = new List<SElement> { booth };
                var run = new Run(test, conveyor.StepView);
                var view = (ConveyorDelayView)conveyor.View;
                var last = new Dictionary<Item, Vector3>();
                float maxStep = 0f;
                int checks = 0;
                run.To(25.0, t =>
                {
                    var order = view.TravelOrder.ToList();
                    for (int i = 0; i < order.Count; i++)
                    {
                        Vector3 p = View(order[i]).transform.position;
                        Assert.LessOrEqual(p.x, 5f + 1e-3f, $"t={t}: none past the exit");
                        if (i > 0)
                        {
                            Assert.Less(order[i - 1].GetId(), order[i].GetId(), "in the order they came");
                            Assert.GreaterOrEqual(View(order[i - 1]).transform.position.x - p.x, 1f - 1e-3f,
                                                  $"t={t}: #{order[i].GetId()} a gap behind the one ahead: no overlap");
                            checks++;
                        }
                        if (last.TryGetValue(order[i], out Vector3 was)) maxStep = Mathf.Max(maxStep, Vector3.Distance(was, p));
                    }
                    last.Clear();
                    foreach (var it in order) last[it] = View(it).transform.position;
                });
                Assert.Greater(checks, 100, "several items on the conveyor at once");
                var delay = (Delay)conveyor.GetElement();
                Assert.Greater(delay.GetQueueLength() - delay.RunningCount, 2, "finished items wait for the busy booth");
                Assert.AreEqual(5f, View(view.TravelOrder[0]).transform.position.x, 1e-3f, "the head waits at the exit");
                // pace 10 m / 3 = 0.17 m a step; catching up at twice that, or as fast as still reaching the exit in its stay
                Assert.Less(maxStep, 0.75f, "an item held behind catches up when the head leaves, never jumps");
            });
        }

        // ── a U-turn through two turning chambers, in piece order ───────────

        // two turning chambers as the curing oven's Oven_Turn: a Table part (rails along its local Z at rest) with its
        // Place_Occupant_Stand_0, and the chamber's Path_1 on the corner
        private static Transform Piece(Transform conveyor, string name, Vector3 at, float yaw, bool table = false, params string[] sockets)
        {
            var piece = Node(conveyor, name, at, yaw);
            Node(piece, "Path_1", new Vector3(0f, 0.5f, 0f));
            foreach (var s in sockets) Node(piece, s, s == ServicePlaces.WayInName ? new Vector3(0f, 0.5f, -2f) : new Vector3(0f, 0.5f, 3f));
            if (table)
            {
                var deck = Cube("Table", new Vector3(1f, 0.1f, 3f), piece).transform;
                Node(deck, "Place_Occupant_Stand_0", new Vector3(0f, 5f, 0f));   // 0.5 m up through the deck's 0.1 m scale
            }
            return piece;
        }

        // the oven's U: in along +X, two chambers turning it to +Z then to −X, out along −X; the exit row ends 1 m further
        // than the entry row (an exit at x = −1), so the entry → exit line is not the U's axis
        private static UnityDelay UTurnOven(GameObject root, out Transform turnA, out Transform turnB)
        {
            var go = new GameObject("Oven");
            go.transform.SetParent(root.transform, false);
            var d = go.AddComponent<UnityDelay>();
            d.delayStrategy = Constant(29.2);
            d.itemView = DelayItemView.Conveyor;
            d.conveyor.turnLength = 1f;
            Piece(go.transform, "Oven Entry", new Vector3(2f, 0f, 0f), 90f, false, ServicePlaces.WayInName);
            Piece(go.transform, "Oven Module N1", new Vector3(6f, 0f, 0f), 90f);
            turnA = Piece(go.transform, "Oven Turn 1", new Vector3(10f, 0f, 0f), 90f, true);
            turnB = Piece(go.transform, "Oven Turn 2", new Vector3(10f, 0f, 6.2f), 0f, true);
            Piece(go.transform, "Oven Module S1", new Vector3(6f, 0f, 6.2f), -90f);
            Piece(go.transform, "Oven Exit", new Vector3(2f, 0f, 6.2f), -90f, false, ServicePlaces.WayOutName);
            return d;
        }

        // Reverted to the points sorted along the entry → exit line, the U's rows come out of order (the exit row's points
        // project before the entry row's): the point list, the length and the table phases all fail.
        [Test]
        public void AUTurnFollowsThePiecesInOrderTheTablesMeetTurnAndReturnWithTheItemStillOnThem()
        {
            var root = new GameObject("Model");
            var box = Cube("Body", Vector3.one * 0.4f);
            try
            {
                var oven = UTurnOven(root, out var turnA, out var turnB);
                var clock = new SimClock(1);
                var delay = Built<Delay>(oven, clock);
                delay.Start();
                var item = new Item(0) { vItem = box };
                box.transform.position = new Vector3(0f, 0.7f, 0f);   // where the element before it left it: the entry
                delay.Receive(item);
                var view = (ConveyorDelayView)oven.View;
                oven.StepView(0);

                var expected = new[] { new Vector3(0f, 0.5f, 0f), new Vector3(2f, 0.5f, 0f), new Vector3(6f, 0.5f, 0f), new Vector3(10f, 0.5f, 0f),
                                       new Vector3(10f, 0.5f, 6.2f), new Vector3(6f, 0.5f, 6.2f), new Vector3(2f, 0.5f, 6.2f), new Vector3(-1f, 0.5f, 6.2f) };
                Assert.AreEqual(expected.Length, view.PathPoints.Count);
                for (int i = 0; i < expected.Length; i++)
                    Assert.Less(Vector3.Distance(expected[i], view.PathPoints[i]), 1e-3f, $"point {i}: the pieces' points in piece order");
                Assert.AreEqual(27.2f, view.Path.Length, 1e-3f, "entry row, crossover, exit row: no segment doubled back");
                Assert.AreEqual(29.2f, view.Path.TravelLength, 1e-3f, "two turns of a metre each");
                Assert.AreEqual(2, view.Path.Turntables);
                CollectionAssert.AreEqual(new[] { turnA.Find("Table"), turnB.Find("Table") }, view.Tables, "each chamber's own table, in path order");

                Vector3 cornerA = new Vector3(10f, 0.7f, 0f), cornerB = new Vector3(10f, 0.7f, 6.2f);
                void At(double t) { clock.AdvanceClock(t); oven.StepView(t); }
                float Yaw(Transform tr) => Vector3.SignedAngle(Vector3.forward, Vector3.ProjectOnPlane(tr.forward, Vector3.up), Vector3.up);

                // stay = travel: the item is t metres of travel along
                At(9.5);
                Assert.AreEqual(0f, view.TableAngle(0), 1e-3f, "table 1 aligned with the incoming leg as the item comes");
                Assert.AreEqual(90f, Yaw(box.transform), 1e-2f, "the item along +X");
                At(10.05);
                Vector3 still = box.transform.position;
                Assert.Less(Vector3.Distance(still, cornerA), 1e-3f, "the item stops centred on table 1");
                At(10.5);
                Assert.Less(Vector3.Distance(box.transform.position, still), 1e-4f, "the item still while it turns");
                Assert.AreEqual(-45f, view.TableAngle(0), 0.5f, "half its turn");
                Assert.AreEqual(45f, Yaw(box.transform), 0.5f, "the item turns with the table");
                At(10.95);
                Assert.Less(Vector3.Distance(box.transform.position, still), 1e-4f, "still to the end of the turn");
                At(11.3);
                Assert.AreEqual(-90f, view.TableAngle(0), 1e-3f, "table 1 waits at the way out while the item rolls off");
                Assert.Greater(box.transform.position.z, 0.2f, "rolling off along +Z");
                At(13.0);
                Assert.AreEqual(0f, view.TableAngle(0), 1e-3f, "table 1 back, aligned for the next item, once the item is clear");
                Assert.AreEqual(0f, view.TableAngle(1), 1e-3f, "table 2 aligned with its incoming leg");
                At(17.7);
                Assert.Less(Vector3.Distance(box.transform.position, cornerB), 1e-3f, "centred on table 2");
                Assert.AreEqual(-45f, view.TableAngle(1), 0.5f);
                At(29.2);
                Assert.Less(Vector3.Distance(box.transform.position, new Vector3(-1f, 0.7f, 6.2f)), 1e-3f, "at the exit when its stay ends");
                Assert.AreEqual(-90f, Yaw(box.transform), 1e-2f, "leaving along −X");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(box);
            }
        }

        // Reverted (the path not reversed, or the heading not flipped back): the items run from the entry, or face the way they
        // go — the point list, the ends, the tables' order or the backing check fails.
        [Test]
        public void AReversedPathIsTravelledFromItsEndToItsStartKeepingItsForwardHeading()
        {
            var root = new GameObject("Model");
            var box = Cube("Body", Vector3.one * 0.4f);
            try
            {
                var oven = UTurnOven(root, out var turnA, out var turnB);
                oven.conveyor.reverse = true;
                var clock = new SimClock(1);
                var delay = Built<Delay>(oven, clock);
                delay.Start();
                box.transform.position = new Vector3(-1f, 0.7f, 6.2f);   // left at the path's last point: where it backs in from
                delay.Receive(new Item(0) { vItem = box });
                var view = (ConveyorDelayView)oven.View;
                oven.StepView(0);

                var drawn = new[] { new Vector3(0f, 0.5f, 0f), new Vector3(2f, 0.5f, 0f), new Vector3(6f, 0.5f, 0f), new Vector3(10f, 0.5f, 0f),
                                    new Vector3(10f, 0.5f, 6.2f), new Vector3(6f, 0.5f, 6.2f), new Vector3(2f, 0.5f, 6.2f), new Vector3(-1f, 0.5f, 6.2f) };
                Assert.AreEqual(drawn.Length, view.PathPoints.Count);
                for (int i = 0; i < drawn.Length; i++)
                    Assert.Less(Vector3.Distance(drawn[drawn.Length - 1 - i], view.PathPoints[i]), 1e-3f, $"point {i}: travelled from the last to the first");
                Assert.AreEqual(29.2f, view.Path.TravelLength, 1e-3f, "the same path, the same travel");
                CollectionAssert.AreEqual(new[] { turnB.Find("Table"), turnA.Find("Table") }, view.Tables, "the tables in the order it meets them");

                float Yaw(Transform tr) => Vector3.SignedAngle(Vector3.forward, Vector3.ProjectOnPlane(tr.forward, Vector3.up), Vector3.up);
                Vector3 last = box.transform.position;
                int backing = 0;
                for (double t = Dt; t <= 29.2 + 1e-9; t += Dt)
                {
                    clock.AdvanceClock(t);
                    oven.StepView(t);
                    Vector3 step = box.transform.position - last;
                    if (step.magnitude > 1e-3f)
                    {
                        Assert.Less(Vector3.Dot(box.transform.forward, step.normalized), -0.9f, $"t={t:0.00}: it moves backwards, facing the way the path was drawn");
                        backing++;
                    }
                    last = box.transform.position;
                    if (Math.Abs(t - 1.0) < 1e-6)
                    {
                        Assert.Less(Vector3.Distance(box.transform.position, new Vector3(0f, 0.7f, 6.2f)), 1e-3f, "a metre back from the path's end");
                        Assert.AreEqual(-90f, Yaw(box.transform), 1e-2f, "facing −X, the exit row's way, while backing along +X");
                    }
                }
                Assert.Greater(backing, 400, "it backs along the whole path");
                Assert.Less(Vector3.Distance(box.transform.position, new Vector3(0f, 0.7f, 0f)), 1e-3f, "at the path's start when its stay ends");
                Assert.AreEqual(90f, Yaw(box.transform), 1e-2f, "facing +X, the entry row's way: backed in");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(box);
            }
        }

        // Reverted (no reversing point, the corner there rounded, or the facing snapped round): the item faces the way it goes
        // into the lane, cuts the reversing corner short, or turns at once — the facing, the corner or the turn-rate check fails.
        [Test]
        public void AnItemDrivesForwardToTheReversingPointThenBacksAlongTheRestFacingTheWayItCame()
        {
            var root = new GameObject("Model");
            var box = Cube("Truck", new Vector3(0.4f, 0.4f, 1.2f));
            try
            {
                // a road: forward along +X past the lane, back along −X, then back into the lane along −Z
                var go = new GameObject("Road");
                go.transform.SetParent(root.transform, false);
                var road = go.AddComponent<UnityDelay>();
                road.delayStrategy = Constant(10);
                road.capacity = 0;
                Node(road.transform, ServicePlaces.WayInName, new Vector3(0f, 0.5f, 0f));
                Node(road.transform, ServicePlaces.WayOutName, new Vector3(6f, 0.5f, -5f));
                road.itemView = DelayItemView.Conveyor;
                road.conveyor.waypoints.Add(new Vector3(10f, 0.5f, 0f));
                road.conveyor.waypoints.Add(new Vector3(6f, 0.5f, 0f));
                road.conveyor.cornerRadius = 1f;
                Assert.AreEqual(0, road.conveyor.backFrom, "no reversing point by default");
                road.conveyor.backFrom = 1;   // the first waypoint
                var clock = new SimClock(1);
                var delay = Built<Delay>(road, clock);
                delay.Start();
                box.transform.SetPositionAndRotation(new Vector3(0f, 0.7f, 0f), Quaternion.LookRotation(Vector3.right));
                delay.Receive(new Item(0) { vItem = box });
                var view = (ConveyorDelayView)road.View;
                road.StepView(0);

                var p = view.Path;
                Assert.AreEqual(10f, p.BackFrom, 1e-3f, "it backs from the reversing point, 10 m along");
                // the lane corner's quarter arc as PolylinePath draws it: 8 chords of 2 r sin(pi / 32)
                float arc = 8f * 2f * Mathf.Sin(Mathf.PI / 32f);
                Assert.AreEqual(17f + arc, p.TravelLength, 1e-3f, "the reversing corner sharp, the lane corner rounded, no turn added");
                Assert.AreEqual(0, p.Turntables, "the reversing point is no turntable");

                float Yaw(Transform tr) => Vector3.SignedAngle(Vector3.forward, Vector3.ProjectOnPlane(tr.forward, Vector3.up), Vector3.up);
                Vector3 last = box.transform.position;
                float lastYaw = Yaw(box.transform), farthest = 0f;
                int forward = 0, backing = 0;
                for (double t = Dt; t <= 10.0 + 1e-9; t += Dt)
                {
                    clock.AdvanceClock(t);
                    road.StepView(t);
                    Vector3 step = box.transform.position - last;
                    float yaw = Yaw(box.transform);
                    Assert.Less(Mathf.Abs(Mathf.DeltaAngle(lastYaw, yaw)), 15f, $"t={t:0.00}: it turns gradually, never at once");
                    farthest = Mathf.Max(farthest, box.transform.position.x);
                    float u = (float)(t / 10.0) * p.TravelLength, du = (float)(Dt / 10.0) * p.TravelLength;
                    float along = Vector3.Dot(box.transform.forward, step.normalized);
                    if (u < 10f - 0.1f)
                    {
                        Assert.Greater(along, 0.9f, $"t={t:0.00}: driving forward to the reversing point, facing the way it goes");
                        forward++;
                    }
                    else if (u - du > 10f + 0.1f)
                    {
                        Assert.Less(along, -0.5f, $"t={t:0.00}: backing, facing the way it came");
                        backing++;
                    }
                    last = box.transform.position;
                    lastYaw = yaw;
                }
                Assert.Greater(forward, 90, "it drove up to the reversing point");
                Assert.Greater(backing, 80, "it backed along the rest of the path");
                // at the reversing point itself (a rounded corner of radius 1 would stop 0.29 m short of it)
                Assert.AreEqual(10f, farthest, 0.1f, "it gets to the reversing point (sampled every step)");
                Assert.Less(Vector3.Distance(view.PathPoints[1], new Vector3(10f, 0.5f, 0f)), 1e-4f, "the reversing point is a path point");
                p.Pose(p.BackFrom, 0.6f, out Vector3 cusp, out _, out _, out _);
                Assert.Less(Vector3.Distance(cusp, new Vector3(10f, 0.5f, 0f)), 1e-3f, "the path passes through the reversing point: its corner not rounded");
                Assert.Less(Vector3.Distance(box.transform.position, new Vector3(6f, 0.7f, -5f)), 1e-3f, "in the lane when its stay ends");
                Assert.AreEqual(0f, Yaw(box.transform), 1e-2f, "facing +Z, out of the lane: backed in");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(box);
            }
        }

        // A paced line has no sockets of its own: its ends (IItemEnds, a reaction's Exit and a ride-in onto it) are where a
        // vehicle's bottom is on its last pitch (on a standing carrier, the carrier's root under the vehicle's raised pivot; on
        // a hanging one, the vehicle's pivot) and on its first pitch.
        [Test]
        public void APacedLinesEndsAreItsLastAndFirstPitchAtTheVehiclesBottom()
        {
            Scene(test =>
            {
                var skillet = new GameObject("Skillet");
                skillet.transform.SetParent(test.Root.transform, false);
                Node(skillet.transform, "BodySocket", new Vector3(0f, 0.27f, 0f));
                skillet.SetActive(false);
                var hanger = new GameObject("Hanger");
                hanger.transform.SetParent(test.Root.transform, false);
                Node(hanger.transform, ItemCarrier.HangSocket, new Vector3(0f, 1.4f, 0f));
                Node(hanger.transform, "BodySocket", new Vector3(0f, -0.19f, 0f));
                hanger.SetActive(false);
                var line = test.Make<UnityPacedLine>("Line");
                line.transform.position = new Vector3(2f, 0f, 1f);
                line.positions = 3;
                line.pitchLength = 4f;
                line.sections = new List<LineViewSection>
                {
                    new LineViewSection { fromPosition = 0, itemCarrier = skillet, setHeight = true, vehicleHeight = 0.27f },
                };
                IItemEnds ends = line;
                Assert.Less(Vector3.Distance(new Vector3(10f, 0f, 1f), ends.ReleaseWorld()), 1e-3f,
                            "let go at the last pitch, on the skillet's root: the vehicle's bottom, not its raised pivot");
                Assert.Less(Vector3.Distance(new Vector3(2f, 0f, 1f), ends.TakeWorld()), 1e-3f, "taken in at the first pitch");

                line.sections.Add(new LineViewSection { fromPosition = 2, itemCarrier = hanger, setHeight = true, vehicleHeight = 1.66f });
                Assert.Less(Vector3.Distance(new Vector3(10f, 1.66f, 1f), ends.ReleaseWorld()), 1e-3f,
                            "a vehicle hanging at the last pitch is let go at its own height");
            });
        }

        // ── a continuous pose from a queue onto the conveyor and on to a station ──

        // Reverted to the Delay's layout, the item jumps from the queue onto the layout's place and from there to the station.
        [Test]
        public void AnItemsPoseIsContinuousFromAQueueOntoTheConveyorAndOnToAStation()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 30, new Vector3(-8f, 0f, 0f));
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.transform.position = new Vector3(-8f, 0f, 0f);
                buffer.layoutMode = QueueLayoutMode.Stack;
                var conveyor = StraightConveyor(test, 16, 0f);
                var station = test.Make<UnityMultiServer>("Station");
                station.transform.position = new Vector3(7f, 0f, 0f);
                station.capacity = 1;
                station.delayStrategy = Constant(100);
                station.inItemPosition = Node(station.transform, "Slot", new Vector3(-2f, 0.5f, 0f));   // the conveyor's exit
                src.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { conveyor };
                conveyor.nextElements = new List<SElement> { station };
                var run = new Run(test, t => { conveyor.StepView(t); station.PlaceItems(); });
                Item item = null;
                Vector3? last = null;
                float maxStep = 0f;
                Vector3 first = Vector3.positiveInfinity;
                run.To(50.0, t =>
                {
                    item = item ?? conveyor.GetElement().StatsCollector.ItemsInside.FirstOrDefault();
                    if (item == null || View(item) == null) return;
                    Vector3 p = View(item).transform.position;
                    if (last.HasValue) maxStep = Mathf.Max(maxStep, Vector3.Distance(last.Value, p));
                    else first = p;
                    last = p;
                });
                Assert.IsNotNull(item, "an item went onto the conveyor");
                Assert.Less(Vector3.Distance(first, buffer.transform.position), 0.5f, "drawn on the conveyor first where the queue left it");
                Assert.AreEqual(1.0, station.GetElement().GetStatsInputCount(), "and on to the station");
                Assert.Less(maxStep, VisualStage.PoseJumpDistance, "no jump: it rides from the queue onto the path, and the station " +
                                                                   "takes it where the conveyor left it");
            });
        }

        // Reverted to a ride-in with a reach (placed at once from further than a few item lengths), the item jumps from where
        // the element before left it (a reaction stopped it mid-way, far from the conveyor's entry) onto its place.
        [Test]
        public void AnItemDrawnFarFromTheConveyorRidesOnFromWhereItWasDrawn()
        {
            Scene(test =>
            {
                var conveyor = StraightConveyor(test, 20, 0f);
                var box = Cube("Body", Vector3.one * 0.4f, test.Root.transform);
                var clock = new SimClock(1);
                var delay = Built<Delay>(conveyor, clock);
                delay.Start();
                Vector3 left = new Vector3(-30f, 0.7f, 6f);   // 25 m from the entry: where the element before left it
                box.transform.position = left;
                delay.Receive(new Item(0) { vItem = box });
                conveyor.StepView(0);
                Assert.Less(Vector3.Distance(box.transform.position, left), 1e-3f, "drawn first where it was left");
                Vector3 last = left;
                float maxStep = 0f;
                for (double t = Dt; t <= 10.0 + 1e-9; t += Dt)
                {
                    clock.AdvanceClock(t);
                    conveyor.StepView(t);
                    maxStep = Mathf.Max(maxStep, Vector3.Distance(last, box.transform.position));
                    last = box.transform.position;
                }
                // half its stay: on the path, half-way along it (pace 0.5 m/s; the ride lasts at most a quarter of the stay)
                Assert.Less(Vector3.Distance(box.transform.position, new Vector3(0f, 0.7f, 0f)), 1e-3f, "on its place on the path");
                Assert.Less(maxStep, 0.5f, "it rode there over the frames: no jump at the hand-over");
            });
        }

        // ── drawing only ──────────────────────────────────────────────────────

        // Reverted to a view that adds model settings, the extracted values differ; a default Delay keeps its own layout.
        [Test]
        public void ADerivedViewChangesNoExtractedSettingAndTheDefaultDelayHasNone()
        {
            var go = new GameObject("Cure");
            try
            {
                var d = go.AddComponent<UnityDelay>();
                d.delayStrategy = Constant(10);
                d.capacity = 4;
                Assert.AreEqual(DelayItemView.Layout, d.itemView, "a Delay draws its layout by default");
                Assert.IsNull(d.View, "no derived view on a default Delay: its own layout draws");
                string Values() => string.Join(";", SceneExtractor.ExtractElement(d).Values().Select(v => v.path + "=" + v.value));
                string layout = Values();
                d.itemView = DelayItemView.Conveyor;
                d.conveyor.waypoints.Add(new Vector3(1f, 0f, 2f));
                d.conveyor.turnLength = 3f;
                Assert.IsFalse(d.conveyor.reverse, "a conveyor view runs its path forward by default");
                d.conveyor.reverse = true;
                d.conveyor.backFrom = 1;
                Assert.AreEqual(layout, Values(), "the conveyor view, reversed or backing or not: same settings extracted");
                Assert.IsInstanceOf<ConveyorDelayView>(d.View);
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ── a frame allocates nothing ─────────────────────────────────────────

        [Test]
        public void AFrameOfTheConveyorViewAllocatesNothing()
        {
            var root = new GameObject("Model");
            var box = Cube("Body", Vector3.one * 0.4f);
            try
            {
                var oven = UTurnOven(root, out _, out _);
                var clock = new SimClock(1);
                var delay = Built<Delay>(oven, clock);
                delay.Start();
                delay.Receive(new Item(0) { vItem = box });
                clock.AdvanceClock(10.0);
                FrameAllocation.AssertNone(
                    () => { for (int i = 0; i < 5; i++) oven.StepView(9.9 + i * 0.01); },
                    () => { for (int i = 0; i < 100; i++) oven.StepView(9.95 + i * 0.0005); },   // up to and on the turning table
                    "a frame of the view allocates nothing");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(box);
            }
        }
    }
}
