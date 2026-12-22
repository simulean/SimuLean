using System;
using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A tote along conveyor lanes and a pop-up transfer between them, drawn as a run draws it: a conveyor lane draws an
    /// item's centre from its entry to its exit over the model's travel, so the lane's exit is where the transfer's path
    /// starts and the next lane's entry where it ends; the transfer moves the tote at the lane's speed and stands it at the
    /// module centre for the rest of its time. No stop at a free lane end, no surge, no snap.
    /// </summary>
    public class ConveyorHandOverViewTests
    {
        private const double Dt = 0.05;
        private const float Speed = 1f, Tote = 0.6f, Gap = 0.2f;
        private const double TransferTime = 1.2;
        private const float LaneStep = Speed * (float)Dt;   // how far a tote goes on a lane in a step
        private static readonly Vector3 ModuleCentre = new Vector3(0.4f, 0f, 0f);

        private static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);

        // ── the lane on its own ─────────────────────────────────────────────

        private static (UnityLengthLimitedQueue lane, LengthLimitedQueue queue, SimClock clock) Lane(GameObject go, float length)
        {
            var lane = go.AddComponent<UnityLengthLimitedQueue>();
            lane.laneLengths = new List<float> { length };
            lane.defaultItemLength = Tote;
            lane.lengthLabel = "";
            lane.gap = Gap;
            lane.speed = Speed;
            lane.itemHeight = 0f;
            var clock = new SimClock(1);
            var model = new HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => lane);
            model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(lane) } });
            var queue = (LengthLimitedQueue)model.Find(lane.name);
            lane.Bind(queue);
            queue.Start();
            return (lane, queue, clock);
        }

        private static float DrawnX(UnityLengthLimitedQueue lane, Item item)
        {
            Assert.IsTrue(lane.SlotOf(item, out Vector3 p, out _), "the lane holds it");
            return p.x;
        }

        [Test]
        public void ALaneItemsCentreReachesTheExitAtTheModelsArrivalTimeWithNoStandingStop()
        {
            var go = new GameObject("Lane");
            var made = new List<GameObject> { go };
            try
            {
                var (lane, queue, clock) = Lane(go, 2f);   // exit at the origin, entry 2 m back along −X
                var first = new Item(0) { vItem = Track(made, "First") };
                Assert.IsTrue(queue.Receive(first));
                // its centre at the entry when it comes in, then at the lane's speed all the way to the exit: no stop short of
                // it (the front convention stood it len ÷ speed at the end before the model let it go)
                for (int k = 0; k <= 20; k++)
                {
                    double t = k * 0.1;
                    clock.AdvanceClock(t);
                    Assert.AreEqual(-2f + (float)t * Speed, DrawnX(lane, first), 1e-4f, $"t={t}: its centre {2 - t:0.0} m before the exit");
                    Assert.AreEqual(k < 20, queue.InTransit(first), $"t={t}: the model lets it go when its centre reaches the exit");
                }
                Assert.Less(Vector3.Distance(lane.ReleaseWorld(), go.transform.position), 1e-4f, "released with its centre at the exit");

                // the one behind accumulates its spacing behind the head, whose centre stays at the exit
                clock.AdvanceClock(2.5);
                var second = new Item(0) { vItem = Track(made, "Second") };
                Assert.IsTrue(queue.Receive(second));
                Assert.AreEqual(-2f, DrawnX(lane, second), 1e-4f, "comes in with its centre at the entry");
                clock.AdvanceClock(3.9);
                Assert.AreEqual(-(Tote + Gap), DrawnX(lane, second), 1e-4f, "stands its length and gap behind the head");
                Assert.AreEqual(0f, DrawnX(lane, first), 1e-4f, "the head still stands with its centre at the exit");
            }
            finally { foreach (var g in made) Object.DestroyImmediate(g); }
        }

        private static GameObject Track(List<GameObject> made, string name)
        {
            var g = new GameObject(name);
            made.Add(g);
            return g;
        }

        // ── lane → side transfer → lane, as a run draws it ──────────────────

        private struct Sample
        {
            public double T;
            public string Where;
            public Vector2 At;
            public float Yaw;   // the tote's heading (degrees, 0 = +Z)
        }

        // a 2 m lane along +X ending at the origin, a pop-up transfer there turning right (0.4 m to the module centre, 0.28 m
        // out sideways along −Z), a 2 m lane on along −Z, and a sink; one tote, followed every Dt as a run draws it
        // (`inShort`: the first lane ends that far short of the transfer's entry; `outShort`: the last lane starts that far
        // past the transfer's exit — a kit whose pieces do not quite meet)
        private static List<Sample> FollowOneTote(out float pauseAt, out HandOver ends, float inShort = 0f, float outShort = 0f)
        {
            var samples = new List<Sample>();
            pauseAt = float.NaN;
            ends = default;
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "ToteBox";
                    Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.transform.SetParent(test.Root.transform, false);
                    box.transform.localScale = new Vector3(0.4f, 0.3f, Tote);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Src");
                    src.transform.position = new Vector3(-2f, 0f, 0f);
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 50 };
                    src.itemPrefab = box;
                    src.separation = 0f;

                    var inLane = MakeLane(test, "In", new Vector3(-inShort, 0f, 0f), 0f);
                    var transfer = test.Make<UnityDelay>("Transfer");
                    transfer.capacity = 1;
                    transfer.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = TransferTime };
                    transfer.itemView = DelayItemView.Conveyor;
                    Socket(transfer.transform, ServicePlaces.WayInName, Vector3.zero);
                    Socket(transfer.transform, ServicePlaces.WayOutName, new Vector3(0.4f, 0f, -0.28f));
                    transfer.conveyor = new ConveyorViewSettings { waypoints = new List<Vector3> { ModuleCentre } };
                    var outLane = MakeLane(test, "Out", new Vector3(0.4f, 0f, -2.28f - outShort), 90f);   // flows along −Z from the module's side
                    var sink = test.Make<UnitySink>("Sink");
                    sink.transform.position = new Vector3(0.4f, 0f, -3f);
                    src.nextElements = new List<SElement> { inLane };
                    inLane.nextElements = new List<SElement> { transfer };
                    transfer.nextElements = new List<SElement> { outLane };
                    outLane.nextElements = new List<SElement> { sink };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    var view = (ConveyorDelayView)transfer.View;
                    Item tote = null;
                    for (int k = 1; k * Dt <= 56.0 + 1e-9; k++)
                    {
                        double t = k * Dt;
                        clock.AdvanceClock(t);
                        // the views' frame: the lanes place their items (their Update), then the transfer steps
                        Draw(inLane);
                        Draw(outLane);
                        transfer.StepView(t);
                        if (tote == null) foreach (var it in inLane.Queue.Items) { tote = it; break; }
                        if (tote == null) continue;
                        string where = inLane.Queue.LaneOf(tote) >= 0 ? "in" : outLane.Queue.LaneOf(tote) >= 0 ? "out"
                                     : ((Delay)transfer.GetElement()).Progress(tote, t) >= 0 ? "transfer" : null;
                        if (where == "transfer" && float.IsNaN(pauseAt))
                        {
                            var tr = transfer.transform;
                            pauseAt = view.PauseAt;
                            ends = new HandOver
                            {
                                LaneRelease = Flat(inLane.ReleaseWorld()),
                                PathStart = Flat(tr.position + tr.rotation * view.PathPoints[0]),
                                PathEnd = Flat(tr.position + tr.rotation * view.PathPoints[view.PathPoints.Count - 1]),
                                LaneTake = Flat(outLane.TakeWorld()),
                            };
                        }
                        if (where == null) break;   // gone into the sink
                        var tt = ((GameObject)tote.vItem).transform;
                        samples.Add(new Sample { T = t, Where = where, At = Flat(tt.position), Yaw = Mathf.Atan2(tt.forward.x, tt.forward.z) * Mathf.Rad2Deg });
                    }
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
                return samples;
            }
        }

        private struct HandOver
        {
            public Vector2 LaneRelease, PathStart, PathEnd, LaneTake;
        }

        private static UnityLengthLimitedQueue MakeLane(TestScene test, string name, Vector3 exit, float yaw)
        {
            var lane = test.Make<UnityLengthLimitedQueue>(name);
            lane.transform.SetPositionAndRotation(exit, Quaternion.Euler(0f, yaw, 0f));
            lane.laneLengths = new List<float> { 2f };
            lane.defaultItemLength = Tote;
            lane.lengthLabel = "";
            lane.gap = Gap;
            lane.speed = Speed;
            lane.itemHeight = 0.15f;   // the tote's pivot above its bottom, as the transfer lifts it onto its path
            return lane;
        }

        private static void Socket(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
        }

        // what a conveyor lane's Update does in Play: every item it holds placed where it draws it
        private static void Draw(UnityLengthLimitedQueue lane)
        {
            foreach (var it in lane.Queue.Items)
                if (it.vItem is GameObject go && lane.SlotOf(it, out Vector3 p, out Quaternion r)) go.transform.SetPositionAndRotation(p, r);
        }

        [Test]
        public void TheLaneExitAndTheTransferPathStartCoincideWithNoJumpAtTheHandOver()
        {
            var samples = FollowOneTote(out _, out var ends);
            Assert.Greater(samples.Count, 50, "followed from the first lane to the last");
            Assert.AreEqual("out", samples[samples.Count - 1].Where, "followed onto the last lane");
            Assert.Less(Vector2.Distance(ends.LaneRelease, ends.PathStart), 1e-3f,
                        "the lane releases the tote's centre where the transfer's path starts");
            Assert.Less(Vector2.Distance(ends.LaneTake, ends.PathEnd), 1e-3f,
                        "the next lane takes it where the transfer's path ends");
            float most = 0f;
            for (int i = 1; i < samples.Count; i++)
            {
                float step = Vector2.Distance(samples[i - 1].At, samples[i].At);
                Assert.LessOrEqual(step, LaneStep * 1.05f + 1e-3f,
                                   $"t={samples[i].T:0.00} ({samples[i - 1].Where} → {samples[i].Where}): never faster than the lanes, no surge or snap " + string.Join("; ", samples.GetRange(Math.Max(0, i - 4), Math.Min(8, samples.Count - Math.Max(0, i - 4))).ConvertAll(x => $"{x.T:0.00} {x.Where} {x.At:F3}")));
                most = Mathf.Max(most, step);
            }
            Assert.Greater(most, LaneStep * 0.95f, "it moves at the lanes' speed");
            // on the lanes it never stands: every step moves it a lane's step (the next lane takes it over where the transfer
            // drew it last, up to a sample before its path's end, and closes that over its travel)
            for (int i = 1; i < samples.Count; i++)
                if (samples[i].Where != "transfer" && samples[i - 1].Where != "transfer")
                    Assert.AreEqual(LaneStep, Vector2.Distance(samples[i - 1].At, samples[i].At), LaneStep * 0.03f, $"t={samples[i].T:0.00}: on the move along a free lane");
        }

        [Test]
        public void ASideTransferMovesAtTheLaneSpeedAndPausesAtTheModuleCentreForTheRestOfItsTime()
        {
            var samples = FollowOneTote(out float pauseAt, out _);
            int standing = 0, moving = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                if (samples[i].Where != "transfer" || samples[i - 1].Where != "transfer") continue;
                float step = Vector2.Distance(samples[i - 1].At, samples[i].At);
                if (step < 1e-4f)
                {
                    standing++;
                    Assert.Less(Vector2.Distance(Flat(ModuleCentre), samples[i].At), 1e-3f, $"t={samples[i].T:0.00}: it stands at the module centre");
                }
                else
                {
                    moving++;
                    if (Mathf.Abs(step - LaneStep) > 1e-3f)   // the steps that pass the module centre are part move, part stand
                        Assert.Less(step, LaneStep, $"t={samples[i].T:0.00} {samples[i - 1].At:F3} → {samples[i].At:F3}: on the move at the lane's speed");
                }
            }
            double pause = TransferTime - 0.68 / Speed;
            Assert.AreEqual(pause, standing * Dt, 2 * Dt, "the lift and turn: the time the move at the lane's speed leaves over");
            Assert.Greater(moving, 8, "moved in and out of the module");
            Assert.AreEqual(0.4f, pauseAt, 1e-3f, "the module centre is the path's turn");
        }

        [Test]
        public void AToteLeavesTheLaneWhereTheTransferPicksItUpWhenThePiecesDoNotQuiteMeet()
        {
            // the first lane ends 0.3 m short of the transfer, the last one starts 0.3 m past it: each takes the tote over
            // where the one before left it, so it never jumps, never rolls back and keeps its heading up to the turn
            var samples = FollowOneTote(out float pauseAt, out _, inShort: 0.3f, outShort: 0.3f);
            Assert.AreEqual("out", samples[samples.Count - 1].Where, "followed onto the last lane");
            float fastest = LaneStep * (2.3f + LaneStep) / 2f + 1e-3f;   // the last lane closes the 0.3 m (and a sample) over its travel
            int handOvers = 0, standing = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                Sample a = samples[i - 1], b = samples[i];
                Vector2 step = b.At - a.At;
                string at = $"t={b.T:0.00} ({a.Where} → {b.Where}) {a.At:F3} → {b.At:F3}";
                Assert.LessOrEqual(step.magnitude, fastest, at + ": no jump at a hand-over");
                Vector2 facing = new Vector2(Mathf.Sin(a.Yaw * Mathf.Deg2Rad), Mathf.Cos(a.Yaw * Mathf.Deg2Rad));
                Assert.GreaterOrEqual(Vector2.Dot(step, facing), -1e-4f, at + ": never backwards");
                if (b.Where != "out" && b.At.x < ModuleCentre.x - 1e-3f)
                    Assert.AreEqual(90f, b.Yaw, 0.5f, at + ": it keeps its heading until it stands at the module centre");
                if (a.Where != b.Where) handOvers++;
                if (step.magnitude < 1e-4f && b.Where != "transfer") standing++;
            }
            Assert.AreEqual(2, handOvers, "lane → transfer → lane");
            Assert.LessOrEqual(standing, 1, "it stands at most the one sample the next element takes it over in");
            Assert.AreEqual(0.4f, pauseAt, 1e-3f, "it still turns at the module centre");
        }

        [Test]
        public void AWaitingHeadDoesNotReachIntoABusyModule() => WaitingHeadBeforeABusyModule(drawnPath: false);

        [Test]
        public void AWaitingHeadAlongADrawnPathDoesNotReachIntoABusyModule() => WaitingHeadBeforeABusyModule(drawnPath: true);

        // (`drawnPath`: the lane draws its items along a shaped bed's centre line over the same line instead of from its origin)
        private static void WaitingHeadBeforeABusyModule(bool drawnPath)
        {
            // totes every second into a 2 m lane before a transfer that holds one for 10 s at its module centre: the next
            // one waits behind it, never past the lane's end (its centre there, it would reach 0.2 m into the tote and into
            // its turn), never backwards, and the transfer takes it from there
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "ToteBox";
                    Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.transform.SetParent(test.Root.transform, false);
                    box.transform.localScale = new Vector3(0.4f, 0.3f, Tote);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Src");
                    src.transform.position = new Vector3(-2f, 0f, 0f);
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
                    src.itemPrefab = box;
                    src.separation = 0f;
                    var inLane = MakeLane(test, "In", Vector3.zero, 0f);
                    if (drawnPath) ShapedBed(inLane, new Vector3(-2f, 0f, 0f), 0.15f);
                    var transfer = test.Make<UnityDelay>("Transfer");
                    transfer.capacity = 1;
                    transfer.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10 };
                    transfer.itemView = DelayItemView.Conveyor;
                    Socket(transfer.transform, ServicePlaces.WayInName, Vector3.zero);
                    Socket(transfer.transform, ServicePlaces.WayOutName, new Vector3(0.4f, 0f, -0.28f));
                    transfer.conveyor = new ConveyorViewSettings { waypoints = new List<Vector3> { ModuleCentre } };
                    var outLane = MakeLane(test, "Out", new Vector3(0.4f, 0f, -2.28f), 90f);
                    var sink = test.Make<UnitySink>("Sink");
                    sink.transform.position = new Vector3(0.4f, 0f, -3f);
                    src.nextElements = new List<SElement> { inLane };
                    inLane.nextElements = new List<SElement> { transfer };
                    transfer.nextElements = new List<SElement> { outLane };
                    outLane.nextElements = new List<SElement> { sink };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    var delay = transfer.GetElement();
                    float worst = 0f, waited = float.NegativeInfinity, busyWait = float.NegativeInfinity;
                    string worstAt = "";

                    var last = new Dictionary<Item, float>();
                    for (int k = 1; k * Dt <= 30.0 + 1e-9; k++)
                    {
                        double t = k * Dt;
                        clock.AdvanceClock(t);
                        Draw(inLane);
                        Draw(outLane);
                        transfer.StepView(t);
                        var heads = inLane.Queue.ItemsOnLane(0);
                        if (heads.Count == 0) continue;
                        var headGo = (GameObject)heads[0].vItem;
                        var head = headGo.transform.position;
                        if (last.TryGetValue(heads[0], out float was))
                            Assert.GreaterOrEqual(head.x, was - 1e-4f, $"t={t:0.00}: the head never moves backwards");
                        last[heads[0]] = head.x;
                        Bounds mine = headGo.GetComponent<Renderer>().bounds;
                        foreach (Item inside in delay.StatsCollector.ItemsInside)
                        {
                            Bounds other = ((GameObject)inside.vItem).GetComponent<Renderer>().bounds;   // a turning tote's box holds its corners
                            float along = Mathf.Min(mine.max.x, other.max.x) - Mathf.Max(mine.min.x, other.min.x);
                            float across = Mathf.Min(mine.max.z, other.max.z) - Mathf.Max(mine.min.z, other.min.z);
                            if (along > 0f && across > 0f && Mathf.Min(along, across) > worst) { worst = Mathf.Min(along, across); worstAt = $"t={t:0.00}: head {mine.center:F3}, in the module {other.center:F3}"; }
                            busyWait = Mathf.Max(busyWait, head.x);
                        }
                        waited = Mathf.Max(waited, head.x);
                    }
                    Assert.Less(worst, 1e-3f, worstAt + ": the waiting head never overlaps the tote in the module, nor its turn");
                    Assert.AreEqual(ModuleCentre.x - Tote - Gap, busyWait, 1e-3f,
                                    "while the module is busy it waits its length and gap behind the tote at the module centre, short of the lane's end");
                    Assert.LessOrEqual(waited, 1e-4f, "no head is drawn past the lane's end");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        // a shaped bed under `lane` (two 1 m straights from `entry` along +X, its centre line at `top`): the lane draws along it
        private static void ShapedBed(UnityLengthLimitedQueue lane, Vector3 entry, float top)
        {
            var go = new GameObject("Bed", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(lane.transform, false);
            var bed = go.AddComponent<UnityRollerConveyor>();
            bed.bedHeight = top;
            bed.segments = new List<ConveyorSegment> { ConveyorSegment.Straight(1f), ConveyorSegment.Straight(1f) };
            go.transform.SetPositionAndRotation(entry, Quaternion.LookRotation(Vector3.right, Vector3.up));
            bed.Rebuild();
        }

        [Test]
        public void TwoItemsLeavingALaneAtOneTimeMoveTheRestUpAtOnce()
        {
            // an accumulation lane (no speed) of four items before a stopped Delay that takes two: when it resumes both leave
            // at the same time, and the ones left are drawn in their places at once, not one place back
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "ToteBox";
                    Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.transform.SetParent(test.Root.transform, false);
                    box.transform.localScale = new Vector3(0.4f, 0.3f, Tote);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Src");
                    src.transform.position = new Vector3(-4f, 0f, 0f);
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000 };
                    src.itemPrefab = box;
                    src.separation = 0f;
                    var lane = MakeLane(test, "Lane", Vector3.zero, 0f);
                    lane.laneLengths = new List<float> { 4f };
                    lane.speed = 0f;
                    var delay = test.Make<UnityDelay>("Hold");
                    delay.transform.position = new Vector3(2f, 0f, 0f);
                    delay.capacity = 2;
                    delay.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 100 };
                    src.nextElements = new List<SElement> { lane };
                    lane.nextElements = new List<SElement> { delay };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    var hold = delay.GetElement();
                    var stop = hold.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate));
                    clock.AdvanceClock(1);
                    for (int i = 0; i < 4; i++)   // four items, and no more to come while the two leave
                    {
                        var go = Object.Instantiate(box, test.Root.transform);
                        go.SetActive(true);
                        Assert.IsTrue(lane.Queue.Receive(new Item(0) { vItem = go }));
                    }
                    clock.AdvanceClock(10);
                    Assert.AreEqual(4, lane.Queue.GetQueueLength(), "four items wait on the lane");
                    Assert.IsTrue(hold.Resume(stop));
                    clock.AdvanceClock(10.5);
                    Assert.AreEqual(2, hold.StatsCollector.ItemsInside.Count, "two left the lane at the same time");
                    var rest = lane.Queue.ItemsOnLane(0);
                    Assert.AreEqual(2, rest.Count);
                    for (int i = 0; i < rest.Count; i++)
                    {
                        Assert.IsTrue(lane.SlotOf(rest[i], out Vector3 place, out _));
                        Assert.AreEqual(-(Tote / 2f + i * (Tote + Gap)), place.x, 1e-3f, $"item {i}: its place in the accumulation");
                        Assert.AreEqual(place.x, ((GameObject)rest[i].vItem).transform.position.x, 1e-3f, $"item {i} is drawn there at once");
                    }
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void AToteThatPassesALaneTwiceTravelsItAgain()
        {
            // a loop: a 2 m lane hands its tote to a transfer whose path runs back to the lane's entry, which takes it again;
            // the second time the tote travels the lane as the first (the lane does not keep it clear of itself)
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "ToteBox";
                    Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.transform.SetParent(test.Root.transform, false);
                    box.transform.localScale = new Vector3(0.4f, 0.3f, Tote);
                    box.SetActive(false);
                    var src = test.Make<UnitySource>("Src");
                    src.transform.position = new Vector3(-2f, 0f, 0f);
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 100 };
                    src.itemPrefab = box;
                    src.separation = 0f;
                    var lane = MakeLane(test, "Lane", Vector3.zero, 0f);
                    var back = test.Make<UnityDelay>("Back");
                    back.capacity = 1;
                    back.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 3 };
                    back.itemView = DelayItemView.Conveyor;
                    Socket(back.transform, ServicePlaces.WayInName, Vector3.zero);
                    Socket(back.transform, ServicePlaces.WayOutName, new Vector3(-2f, 0f, 0f));
                    back.conveyor = new ConveyorViewSettings { waypoints = new List<Vector3> { new Vector3(0f, 0f, -1f), new Vector3(-2f, 0f, -1f) } };
                    src.nextElements = new List<SElement> { lane };
                    lane.nextElements = new List<SElement> { back };
                    back.nextElements = new List<SElement> { lane };

                    var clock = new SimClock(1);
                    SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                    Item tote = null;
                    int passes = 0;
                    bool onLane = false;
                    float enteredX = 0f;
                    double enteredAt = 0;
                    for (int k = 1; k * Dt <= 120.0 + 1e-9; k++)
                    {
                        double t = k * Dt;
                        clock.AdvanceClock(t);
                        Draw(lane);
                        back.StepView(t);
                        if (tote == null) foreach (var it in lane.Queue.Items) { tote = it; break; }
                        if (tote == null) continue;
                        bool now = lane.Queue.LaneOf(tote) >= 0;
                        float x = ((GameObject)tote.vItem).transform.position.x;
                        if (now && !onLane) { passes++; enteredX = x; enteredAt = t; }
                        if (now && t - enteredAt > 0.9 && t - enteredAt < 1.0)
                            Assert.AreEqual(enteredX + 0.9f * Speed, x, 0.1f, $"pass {passes}, t={t:0.00}: on its way along the lane");
                        onLane = now;
                    }
                    Assert.GreaterOrEqual(passes, 3, "it went round the loop and along the lane again");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void ATransfersTravelMovesAtTheSpeedAndPausesAtTheCentreOrFlowsWhenItsTimeIsTheMove()


        {
            // 0.68 m at 1 m/s in 1.2 s: 0.4 s in, 0.52 s standing at 0.4 m, 0.28 s out
            Assert.AreEqual(0.2f, ConveyorDelayView.TravelAt(0.2 / 1.2, 1.2, 0.68f, 1f, 0.4f), 1e-5f);
            Assert.AreEqual(0.4f, ConveyorDelayView.TravelAt(0.5 / 1.2, 1.2, 0.68f, 1f, 0.4f), 1e-5f);
            Assert.AreEqual(0.4f, ConveyorDelayView.TravelAt(0.92 / 1.2, 1.2, 0.68f, 1f, 0.4f), 1e-5f);
            Assert.AreEqual(0.58f, ConveyorDelayView.TravelAt(1.1 / 1.2, 1.2, 0.68f, 1f, 0.4f), 1e-5f);
            Assert.AreEqual(0.68f, ConveyorDelayView.TravelAt(1.0, 1.2, 0.68f, 1f, 0.4f), 1e-5f);
            // a through transfer whose time is its path at the speed just flows; one shorter moves at path ÷ time
            Assert.AreEqual(0.3f, ConveyorDelayView.TravelAt(0.375, 0.8, 0.8f, 1f, 0.4f), 1e-5f);
            Assert.AreEqual(0.4f, ConveyorDelayView.TravelAt(0.5, 0.5, 0.8f, 1f, 0.4f), 1e-5f);
            // no speed: spread over the stay
            Assert.AreEqual(0.34f, ConveyorDelayView.TravelAt(0.5, 1.2, 0.68f, 0f, 0.4f), 1e-5f);
        }
    }
}
