using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using SimuLean.Signals;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The visual stage draws the cues of view-only reactions on a scene model built and bound as a run does
    /// (<see cref="SceneModelBuilder"/>), stepped in edit mode with the stage ticked at each model time: a turntable chain
    /// (the table aligned when the item arrives, the item still while it turns, done inside the stay, one item on the table
    /// at a time), a pose continuous across hand-overs between stage-driven and plain elements, paused / faster / fast detail
    /// / blocked, the ride-in recipe, a model without visual reactions drawn by its element views alone, and no allocation in a frame.
    /// </summary>
    public class VisualStageTests
    {
        private const double Dt = 0.05;

        // a source of 0.4 m boxes every `every` (the first one after one interval), its prefab a cube kept off under the root
        private static UnitySource Source(TestScene test, string name, double every, Vector3 at)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name + "Box";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * 0.4f;
            box.SetActive(false);
            var src = test.Make<UnitySource>(name);
            src.transform.position = at;
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = Constant(every);
            src.itemPrefab = box;
            src.separation = 0f;   // drawn at its point (no stacking offset): where the next element takes it from
            return src;
        }

        private static RandomProcessConfig Constant(double v) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = v };

        private static Transform Node(Component owner, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(owner.transform, false);
            t.localPosition = local;
            return t;
        }

        private static UnityReaction.ActionSpec Act(ReactionActionKind kind, string place = "", string part = "", VisualDuration mode = VisualDuration.Seconds,
                                                    double duration = 0, float amount = 0, bool withPrevious = false, VisualMotion motion = VisualMotion.Auto)
            => new UnityReaction.ActionSpec { kind = kind, place = place, part = part, durationMode = mode, duration = duration, amount = amount, withPrevious = withPrevious, motion = motion };

        private static UnityReaction Reaction(TestScene test, string name, SElement source, SignalKind signal, params UnityReaction.ActionSpec[] actions)
        {
            var r = test.Make<UnityReaction>(name);
            r.signal = signal;
            r.sources.Add(source);
            r.actions.AddRange(actions);
            return r;
        }

        // the turntable of the design: on entry the table turns to the incoming side while the item rolls onto it, the item
        // rides it a quarter turn, rolls off to the exit in the rest of the stay, and the table returns after
        private static UnityReaction Turntable(TestScene test, UnityDelay delay)
            => Reaction(test, "Turn", delay, SignalKind.ItemEntered,
                        Act(ReactionActionKind.AnimatePart, part: "Table", mode: VisualDuration.Fraction, duration: 0.1, amount: 90, motion: VisualMotion.Rotate),
                        Act(ReactionActionKind.MoveItem, place: "Table", mode: VisualDuration.Fraction, duration: 0.25, withPrevious: true),
                        Act(ReactionActionKind.AttachItem, part: "Table"),
                        Act(ReactionActionKind.AnimatePart, part: "Table", mode: VisualDuration.Fraction, duration: 0.15, amount: 90, motion: VisualMotion.Rotate),
                        Act(ReactionActionKind.DetachItem, part: "Table"),
                        Act(ReactionActionKind.MoveItem, place: "Exit", mode: VisualDuration.Rest),
                        Act(ReactionActionKind.AnimatePart, part: "Table", duration: 2, amount: -180, motion: VisualMotion.Rotate));

        private static UnityDelay TurntableDelay(TestScene test, double stay, out Transform table, out Transform exit)
        {
            var delay = test.Make<UnityDelay>("Turntable");
            delay.transform.position = new Vector3(5f, 0f, 0f);
            delay.delayStrategy = Constant(stay);
            table = Node(delay, "Table", new Vector3(0f, 0.5f, 0f));
            exit = Node(delay, "Way_Out", new Vector3(3f, 0.5f, 0f));
            return delay;
        }

        // builds and binds the scene model as a run does, the stage bound last
        private sealed class Run : IDisposable
        {
            public readonly SimClock Clock = new SimClock(1);
            public readonly VisualStage Stage = new VisualStage();
            public double Time;

            public Run(TestScene test)
            {
                var model = SceneModelBuilder.Build(Clock, new List<SElement>(), test.Root, null, Stage);
                model.StartModel();
            }

            /// <summary>Steps the model and the stage to <paramref name="to"/>, every <paramref name="dt"/> (a frame;
            /// default <see cref="Dt"/>).</summary>
            public void To(double to, Action each = null, double dt = Dt)
            {
                double from = Time;
                int n = Math.Max(1, (int)Math.Ceiling((to - from) / dt - 1e-9));
                for (int k = 1; k <= n; k++)
                {
                    Time = k == n ? to : from + k * dt;
                    Clock.AdvanceClock(Time);
                    Stage.Tick(Time);
                    each?.Invoke();
                }
            }

            public void Dispose() => Stage.Clear();
        }

        private static Item Inside(SElement e) => e.GetElement().StatsCollector.ItemsInside.FirstOrDefault();
        private static GameObject Visual(Item item) => item?.vItem as GameObject;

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

        [Test]
        public void ATurntableIsAlignedWhenTheItemArrivesTurnsItStillAndIsDoneInsideTheStay()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(0f, 0f, 0f));
                var delay = TurntableDelay(test, 10, out var table, out var exit);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { delay };
                delay.nextElements = new List<SElement> { sink };
                var turn = Turntable(test, delay);
                using (var run = new Run(test))
                {
                    Assert.IsTrue(run.Stage.Active, "a model with visual reactions binds the stage");
                    run.To(20);
                    var item = Inside(delay);
                    Assert.IsNotNull(item, "the first box is on the turntable at 20");
                    double te = turn.Bound.LastFired;
                    Assert.AreEqual(20, te, 1e-9);
                    Assert.IsTrue(VisualStage.Drives(item), "the stage draws it, not the Delay's layout");

                    run.To(te + 2.5);
                    Assert.AreEqual(90f, table.localEulerAngles.y, 0.5f, "the table turned to the incoming side (in a tenth of the stay)");
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, table.position + Vector3.up * 0.2f), 0.01f,
                                "the item is on the table, its bottom on it, at a quarter of the stay — the table already aligned");

                    // riding the table: still on it while it turns
                    Vector3 onTable = table.InverseTransformPoint(Visual(item).transform.position);
                    float worst = 0f;
                    int fewestOn = int.MaxValue;
                    run.To(te + 4.0, () =>
                    {
                        worst = Mathf.Max(worst, Vector3.Distance(table.InverseTransformPoint(Visual(item).transform.position), onTable));
                        // the turn ends at te + 4: the item is let off at that instant (Detach Item follows at once)
                        if (run.Time < te + 4.0 - 1e-9) fewestOn = Math.Min(fewestOn, run.Stage.ItemsOn(delay.GetElement(), "Table"));
                    });
                    Assert.Less(worst, 0.01f, "the item stays still on the table while the table turns");
                    Assert.AreEqual(180f, table.localEulerAngles.y, 0.5f, "a quarter turn more");
                    Assert.AreEqual(1, fewestOn, "on the table at every frame while it turns");

                    run.To(te + 9.99);
                    Assert.AreEqual(0, run.Stage.ItemsOn(delay.GetElement(), "Table"), "let off the table");
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, exit.position + Vector3.up * 0.2f), 0.02f,
                                "at the exit by the end of its stay (Rest = what is left)");
                    run.To(te + 12.5);
                    Assert.AreEqual(0f, Mathf.DeltaAngle(0f, table.localEulerAngles.y), 0.5f, "the table back at rest after the item left");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.Late), "the chain fits the stay: nothing late");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.Compressed), "nor compressed");
                    Assert.AreEqual(0, run.Stage.ChainCount, "every chain done");
                }
            });
        }

        [Test]
        public void APartMovesInMetresUnderAParentOfAnotherScale()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 5, Vector3.zero);
                var delay = test.Make<UnityDelay>("Stop");
                delay.delayStrategy = Constant(1);
                var pad = Node(delay, "Pad", Vector3.zero);
                pad.localScale = new Vector3(3f, 0.05f, 3f);
                pad.localRotation = Quaternion.Euler(0f, 90f, 0f);
                var arm = new GameObject("Arm").transform;
                arm.SetParent(pad, false);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { delay };
                delay.nextElements = new List<SElement> { sink };
                var lift = Act(ReactionActionKind.AnimatePart, part: "Arm", duration: 1, amount: 2, motion: VisualMotion.Translate);
                lift.axis = VisualAxis.Y;
                Reaction(test, "Lift", delay, SignalKind.ItemEntered, lift);
                Vector3 from = arm.position;
                using (var run = new Run(test))
                {
                    run.To(8);
                    Assert.Less(Vector3.Distance(from + Vector3.up * 2f, arm.position), 0.01f, "2 m up, whatever the scale above it");
                }
            });
        }

        [Test]
        public void AnExclusivePartCarriesOneItemAtATime()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 4, Vector3.zero);
                var delay = TurntableDelay(test, 10, out _, out _);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { delay };
                delay.nextElements = new List<SElement> { sink };
                Turntable(test, delay);
                using (var run = new Run(test))
                {
                    int most = 0;
                    run.To(60, () => most = Math.Max(most, run.Stage.ItemsOn(delay.GetElement(), "Table")));
                    Assert.AreEqual(1, most, "the table carried an item, never two");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PartShared), "no part shared");
                    Assert.Greater(run.Stage.Count(StageCheck.Late), 0,
                                   "an item every 4 s on a table busy 12 s per item: the next ones wait for the table and leave before their chain ends (the model wins)");
                }
            });
        }

        [Test]
        public void APoseIsContinuousAcrossHandOversBetweenStageDrivenAndPlainElements()
        {
            Scene(test =>
            {
                // a cure (stage-driven: it rides the box to the buffer's take point), a plain buffer, a press (stage-driven:
                // the box moves to its work socket)
                var src = Source(test, "Src", 20, new Vector3(-4f, 0f, 0f));
                var cure = test.Make<UnityDelay>("Cure");
                cure.delayStrategy = Constant(5);
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.transform.position = new Vector3(4f, 0f, 0f);
                buffer.layoutMode = QueueLayoutMode.Stack;
                buffer.capacity = 10;
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(8f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(30);
                var socket = Node(press, "Place_Occupant_Stand_0", new Vector3(0f, 1f, 0f));
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { cure };
                cure.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };
                Reaction(test, "RideOn", cure, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Next.Take", mode: VisualDuration.Fraction, duration: 1));
                Reaction(test, "ToSocket", press, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 2));
                using (var run = new Run(test))
                {
                    run.To(40);
                    // the second box: created at 40, cured 40–45, waits in the buffer 45–55 (the press is busy), pressed from 55
                    var box = Inside(cure);
                    Assert.IsNotNull(box, "the second box in the cure at 40");
                    var go = Visual(box);
                    Vector3 last = go.transform.position;
                    float jump = 0f;
                    bool sawBuffer = false;
                    run.To(60, () =>
                    {
                        if (go == null) return;
                        jump = Mathf.Max(jump, Vector3.Distance(last, go.transform.position));
                        last = go.transform.position;
                        sawBuffer |= Inside(buffer) == box;
                    });
                    Assert.IsTrue(sawBuffer, "the box waited in the plain buffer");
                    Assert.Less(jump, 0.3f, "no jump between two frames: cure → buffer (taken where the cure left it) → press (from where the buffer drew it)");
                    Assert.Less(Vector3.Distance(go.transform.position, socket.position + Vector3.up * 0.2f), 0.01f, "on the press's work socket");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump), "no pose jump at any hand-over");
                }
            });
        }

        [Test]
        public void PausedFreezesFasterKeepsModelTimeFastDetailJumpsAndASpeedKeepsAnOnScreenFloor()
        {
            Vector3 PoseAt(double after, double timeScale, bool fast, VisualDuration mode, double duration, out Vector3 target)
            {
                Vector3 pose = default, exitAt = default;
                Scene(test =>
                {
                    var src = Source(test, "Src", 10, Vector3.zero);
                    var delay = test.Make<UnityDelay>("Hold");
                    delay.delayStrategy = Constant(100);
                    var exit = Node(delay, "Way_Out", new Vector3(3f, 0f, 0f));
                    src.nextElements = new List<SElement> { delay };
                    Reaction(test, "Out", delay, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Exit", mode: mode, duration: duration));
                    using (var run = new Run(test))
                    {
                        run.Stage.TimeScale = timeScale;
                        run.Stage.Fast = fast;
                        run.To(10 + after);
                        var item = Inside(delay);
                        pose = Visual(item).transform.position;
                        exitAt = exit.position + Vector3.up * 0.2f;
                        if (!fast && mode == VisualDuration.Seconds)
                        {
                            // paused: the smooth time stands, the drawing too
                            int chains = run.Stage.ChainCount;
                            run.Stage.Tick(run.Time);
                            run.Stage.Tick(run.Time);
                            Assert.AreEqual(pose, Visual(item).transform.position, "paused: nothing moves");
                            Assert.AreEqual(chains, run.Stage.ChainCount);
                        }
                    }
                });
                target = exitAt;
                return pose;
            }

            Vector3 normal = PoseAt(2, 1, false, VisualDuration.Seconds, 4, out Vector3 exitPoint);
            Assert.Greater(Vector3.Distance(normal, exitPoint), 0.1f, "half-way at 2 of 4 s");
            Vector3 faster = PoseAt(2, 60, false, VisualDuration.Seconds, 4, out _);
            Assert.Less(Vector3.Distance(normal, faster), 1e-4f, "faster: the same pose at the same model time");
            Vector3 jumped = PoseAt(0.05, 1, true, VisualDuration.Seconds, 4, out _);
            Assert.Less(Vector3.Distance(jumped, exitPoint), 1e-4f, "fast detail mode: the action at its end at once");
            // 3 m at 10 m/s = 0.3 s; at ×60 a speed lasts at least 0.2 s on screen = 12 model s
            Vector3 slow = PoseAt(0.5, 60, false, VisualDuration.Speed, 10, out _);
            Assert.Greater(Vector3.Distance(slow, exitPoint), 0.1f, "a speed keeps an on-screen floor at a high run speed");
            Vector3 quick = PoseAt(0.5, 1, false, VisualDuration.Speed, 10, out _);
            Assert.Less(Vector3.Distance(quick, exitPoint), 1e-3f, "at real time 3 m at 10 m/s take 0.3 s");
        }

        // Reverted (the turn's speed read as degrees per second), the half turn alongside needs 90 s: the move waits for it
        // and the chain is compressed into the stay.
        [Test]
        public void ATurnAlongsideAMoveAtASpeedTurnsOnTheWayOverTheMove()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 10, Vector3.zero);
                var delay = test.Make<UnityDelay>("Hold");
                delay.delayStrategy = Constant(60);
                var exit = Node(delay, "Way_Out", new Vector3(6f, 0f, 0f));
                src.nextElements = new List<SElement> { delay };
                Reaction(test, "RideOut", delay, SignalKind.ItemEntered,
                         Act(ReactionActionKind.MoveItem, place: "Exit", mode: VisualDuration.Speed, duration: 2),
                         Act(ReactionActionKind.TurnItem, mode: VisualDuration.Speed, duration: 2, amount: 180, withPrevious: true, motion: VisualMotion.Rotate));
                using (var run = new Run(test))
                {
                    run.To(13.05);   // 6 m at 2 m/s: 3 s
                    var item = Inside(delay);
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, exit.position + Vector3.up * 0.2f), 1e-3f, "at the exit after 3 s");
                    Assert.AreEqual(180f, Quaternion.Angle(src.FlowHeading, Visual(item).transform.rotation), 0.5f, "turned half round on the way (from the source's heading)");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.Compressed), "the chain fits its stay");
                }
            });
        }

        // Reverted (a place shared freely), the next box rides onto the work socket while the one before is still drawn there.
        // A Square move (a ride-in from a bank lane beside the booth's axis): across the booth's flow onto its axis first, then
        // along it to the work socket — every frame's step along one of the booth's axes, never diagonal — and on the socket at
        // the end. Straight (Auto), the same ride is a diagonal.
        [Test]
        public void ASquareRideInComesInAcrossThenAlongTheElementsFlow()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 10, new Vector3(-6f, 0f, -4f));   // behind the booth and 4 m to its side
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.transform.rotation = Quaternion.Euler(0f, 30f, 0f);      // its axes turned: the corner is in its own frame
                booth.capacity = 1;
                booth.delayStrategy = Constant(8);
                var socket = Node(booth, "Place_Occupant_Stand_0", new Vector3(0f, 0.5f, 0f));
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { booth };
                booth.nextElements = new List<SElement> { sink };
                var ride = Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 4);
                ride.motion = VisualMotion.Square;
                Reaction(test, "RideIn", booth, SignalKind.ItemEntered, ride);
                using (var run = new Run(test))
                {
                    run.To(10.0);
                    var item = Inside(booth);
                    Assert.IsNotNull(item);
                    Vector3 last = booth.transform.InverseTransformPoint(Visual(item).transform.position);
                    int diagonal = 0, moving = 0;
                    run.To(14.0, () =>
                    {
                        Vector3 now = booth.transform.InverseTransformPoint(Visual(item).transform.position);
                        Vector3 d = now - last;
                        if (new Vector2(d.x, d.z).magnitude > 1e-4f) moving++;
                        if (Mathf.Min(Mathf.Abs(d.x), Mathf.Abs(d.z)) > 1e-3f) diagonal++;   // the frame over the corner at most
                        last = now;
                    });
                    Assert.Greater(moving, 40, "it rode in over the frames");
                    Assert.LessOrEqual(diagonal, 1, $"across, then along the booth's flow: never diagonal ({diagonal} frames moved both ways)");
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, socket.position + Vector3.up * 0.2f), 1e-3f, "on the socket");
                }
            });
        }

        [Test]
        public void ARideInToAWorkSocketWaitsUntilTheItemBeforeHasClearedIt()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 10, new Vector3(-6f, 0f, 0f));
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.capacity = 1;
                booth.delayStrategy = Constant(5);
                var socket = Node(booth, "Place_Occupant_Stand_0", new Vector3(0f, 0.5f, 0f));
                // the element after it draws the box it took on the booth's work socket for 8 s (a transfer not yet away)
                var after = test.Make<UnityDelay>("After");
                after.transform.position = new Vector3(6f, 0f, 0f);
                after.delayStrategy = Constant(8);
                after.itemPosition = socket;
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { booth };
                booth.nextElements = new List<SElement> { after };
                after.nextElements = new List<SElement> { sink };
                Reaction(test, "RideIn", booth, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 2));
                using (var run = new Run(test))
                {
                    run.To(20.05);   // the first box: in at 10, on the socket at 12, out at 15, drawn there until 23; the second in at 20
                    var second = Inside(booth);
                    var first = Inside(after);
                    Assert.IsNotNull(second);
                    Assert.IsNotNull(first);
                    float closest = float.PositiveInfinity;
                    run.To(22.9, () => closest = Mathf.Min(closest, Vector3.Distance(Visual(first).transform.position, Visual(second).transform.position)));
                    Assert.Greater(closest, 0.4f, "the second box waits off the socket while the first is still drawn there");
                    run.To(25.1);
                    Assert.Less(Vector3.Distance(Visual(second).transform.position, socket.position + Vector3.up * 0.2f), 1e-3f,
                                "it rode in once the first had gone (23–25)");
                }
            });
        }

        // A booth's colour (Set Item Look, Immediate, built first) and its ride-in (view only, Immediate) on the same entry: the
        // ride-in starts at the entry. The element after the booth keeps the box before drawn on the booth's work socket longer
        // than the next box's whole stay (a blocked conveyor under the booth): the next box waits for the socket only as long
        // as its ride still fits its stay. Reverted (the wait unbounded), it stays where it was for the whole stay and is cut at
        // its exit (Late) far from the socket.
        [Test]
        public void ARideInWaitingForAWorkSocketStillEndsOnItBeforeTheItemLeaves()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 10, new Vector3(-6f, 0f, 0f));
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.capacity = 1;
                booth.delayStrategy = Constant(10);
                var socket = Node(booth, "Place_Occupant_Stand_0", new Vector3(0f, 0.5f, 0f));
                var after = test.Make<UnityDelay>("After");
                after.transform.position = new Vector3(6f, 0f, 0f);
                after.delayStrategy = Constant(40);
                after.itemPosition = socket;
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { booth };
                booth.nextElements = new List<SElement> { after };
                after.nextElements = new List<SElement> { sink };
                var look = Reaction(test, "Look", booth, SignalKind.ItemEntered,
                                    new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemLook, color = Color.red });
                look.timing = SignalDelivery.Immediate;
                var ride = Reaction(test, "RideIn", booth, SignalKind.ItemEntered,
                                    Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 2),
                                    Act(ReactionActionKind.TurnItem, duration: 2, amount: 90, withPrevious: true, motion: VisualMotion.Rotate));
                ride.timing = SignalDelivery.Immediate;
                Vector3 onSocket = socket.position + Vector3.up * 0.2f;
                using (var run = new Run(test))
                {
                    run.To(10.5);
                    var first = Inside(booth);
                    Assert.IsNotNull(first);
                    Assert.IsNotNull(first.Look, "the colour reaction fired");
                    Assert.Greater(Vector3.Distance(Visual(first).transform.position, src.transform.position), 0.3f,
                                   "the ride-in started at the entry, the colour reaction beside it");
                    run.To(12.05);
                    Assert.Less(Vector3.Distance(Visual(first).transform.position, onSocket), 1e-3f, "on the socket after 2 s");

                    // the first box leaves at 20 and stays drawn on the socket by the element after the booth until 60; the
                    // second is in the booth 20–30
                    run.To(20.05);
                    var second = Inside(booth);
                    Assert.IsNotNull(second);
                    Vector3 waiting = Visual(second).transform.position;
                    run.To(27.95);
                    Assert.Less(Vector3.Distance(Visual(second).transform.position, waiting), 1e-3f, "it waits while the socket is taken");
                    run.To(29.95);
                    Assert.Less(Vector3.Distance(Visual(second).transform.position, onSocket), 0.05f,
                                "it rode in at the latest start that still fits its stay (28–30)");
                    run.To(30.5);
                    Assert.IsFalse(run.Stage.Log.Any(e => e.Kind == StageCheck.Late && e.Reaction == "RideIn"),
                                   "never cut at its exit: " + string.Join(" | ", run.Stage.Log.Select(e => e.Text)));
                }
            });
        }

        // A ride-in onto a moving conveyor (a Length-Limited Lane with a speed): the box's place moves on along the lane while
        // it rides, so the move follows it and ends on it, where the lane goes on drawing it. Reverted (the place read once,
        // when the ride starts), the lane puts the box where it is by then at the hand-back: a jump of the distance it moved.
        [Test]
        public void ARideInOntoAMovingConveyorFollowsItsPlaceAndEndsOnIt()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 3f));
                var lane = test.Make<UnityLengthLimitedQueue>("Conveyor");
                lane.laneLengths = new List<float> { 10f };
                lane.speed = 1f;
                lane.defaultItemLength = 1f;
                lane.lengthLabel = "";
                lane.gap = 0.2f;
                lane.itemHeight = 0.5f;
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { lane };
                lane.nextElements = new List<SElement> { sink };
                Reaction(test, "RideIn", lane, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "MySlot", duration: 3));
                using (var run = new Run(test))
                {
                    run.To(20.05);
                    var item = Inside(lane);
                    Assert.IsNotNull(item, "the box is on the conveyor at 20");
                    var go = Visual(item);
                    Assert.IsTrue(VisualStage.Drives(item));
                    Vector3 last = go.transform.position;
                    float jump = 0f;
                    // the lane draws its items every frame in Play (its Update): asked here at each step
                    run.To(25, () =>
                    {
                        ((IVElement)lane).ReportState("");
                        jump = Mathf.Max(jump, Vector3.Distance(last, go.transform.position));
                        last = go.transform.position;
                    });
                    Assert.IsFalse(VisualStage.Drives(item), "handed back to the lane at the end of the ride (23)");
                    Assert.IsTrue(lane.SlotOf(item, out Vector3 slot, out _));
                    Assert.Less(Vector3.Distance(go.transform.position, slot), 1e-3f, "where the lane draws it now");
                    // a conveyor draws an item's centre from its entry (−10) to its exit over the model's travel
                    Assert.Less(Vector3.Distance(slot, new Vector3(-5f, 0.5f, 0f)), 1e-3f, "its centre carried 5 m along the lane since it entered");
                    Assert.Less(jump, 0.4f, "no jump between two frames: the ride followed its moving place");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump), "no jump at the hand-back");
                }
            });
        }

        // The same ride-in in fast detail mode: the move is drawn at its end at once, on the slot. Reverted (drawn there once
        // and left), the box stands still while the lane carries its slot on, and the lane takes it over 3 m ahead at the
        // hand-back.
        [Test]
        public void InFastDetailModeARideInOntoAMovingConveyorStaysOnItsPlaceUntilTheHandBack()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 3f));
                var lane = test.Make<UnityLengthLimitedQueue>("Conveyor");
                lane.laneLengths = new List<float> { 10f };
                lane.speed = 1f;
                lane.defaultItemLength = 1f;
                lane.lengthLabel = "";
                lane.itemHeight = 0.5f;
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { lane };
                lane.nextElements = new List<SElement> { sink };
                Reaction(test, "RideIn", lane, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "MySlot", duration: 3));
                using (var run = new Run(test))
                {
                    run.Stage.Fast = true;
                    run.To(20.05);
                    var item = Inside(lane);
                    Assert.IsNotNull(item, "the box is on the conveyor at 20");
                    var go = Visual(item);
                    Assert.IsTrue(VisualStage.Drives(item), "the ride-in draws it until 23");
                    run.To(22.9);
                    Assert.IsTrue(lane.SlotOf(item, out Vector3 slot, out _));
                    Assert.Less(Vector3.Distance(go.transform.position, slot), 1e-3f, "on its place as the lane carries it on");
                    run.To(25);
                    Assert.IsFalse(VisualStage.Drives(item), "handed back to the lane");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump), "no jump at the hand-back: " + string.Join(" | ", run.Stage.Log.Select(e => e.Text)));
                }
            });
        }

        // A box left by its station's chain on the work socket (no hand-back), then a ride-in on the conveyor after it, the
        // whole ride inside one frame (a fast run): the conveyor's own chain drew it there. Reverted (the station's release
        // still checked), the ride counted as a jump of the distance from the socket to the conveyor.
        [Test]
        public void ARideDrawnWithinOneFrameAfterAReleaseIsNoJump()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 0f));
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.capacity = 1;
                booth.delayStrategy = Constant(5);
                var socket = Node(booth, "Place_Occupant_Stand_0", new Vector3(0f, 0.5f, 0f));
                var lane = test.Make<UnityLengthLimitedQueue>("Conveyor");
                lane.transform.position = new Vector3(20f, 0f, 0f);
                lane.laneLengths = new List<float> { 10f };
                lane.speed = 1f;
                lane.defaultItemLength = 1f;
                lane.lengthLabel = "";
                lane.itemHeight = 0.5f;
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { booth };
                booth.nextElements = new List<SElement> { lane };
                lane.nextElements = new List<SElement> { sink };
                Reaction(test, "ToSocket", booth, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 2));
                Reaction(test, "RideIn", lane, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "MySlot", duration: 3));
                using (var run = new Run(test))
                {
                    run.To(24, dt: 0.05);   // in the booth at 20, on the socket at 22, out at 25
                    var item = Inside(booth);
                    Assert.IsNotNull(item);
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, socket.position + Vector3.up * 0.2f), 1e-3f, "on the socket");
                    run.To(28.05, dt: 4.05);   // one frame: out of the booth at 25, the ride onto the conveyor 25–28
                    Assert.AreEqual(item, Inside(lane));
                    Assert.IsTrue(lane.SlotOf(item, out Vector3 slot, out _));
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, slot), 1e-3f, "where the lane draws it");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump), "the ride is no jump: " + string.Join(" | ", run.Stage.Log.Select(e => e.Text)));
                }
            });
        }

        [Test]
        public void ABlockedItemStaysWhereItsChainLeftIt()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 2, Vector3.zero);
                var delay = test.Make<UnityDelay>("Oven");
                delay.delayStrategy = Constant(5);
                delay.layoutMode = QueueLayoutMode.Line;
                var exit = Node(delay, "Way_Out", new Vector3(3f, 0f, 0f));
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(8f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(1000);
                src.nextElements = new List<SElement> { delay };
                delay.nextElements = new List<SElement> { press };
                Reaction(test, "ToExit", delay, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Exit", mode: VisualDuration.Fraction, duration: 0.5));
                using (var run = new Run(test))
                {
                    // the first box at the press from 7; the second ready at 9 and blocked; more boxes enter the oven after it
                    run.To(12.5);
                    var blocked = ((Delay)delay.GetElement()).Items.OrderBy(i => i.GetId()).First();   // the oldest: blocked since 9
                    Assert.Greater(delay.Content, 2, "the blocked box and the ones that came in after it");
                    Assert.IsTrue(VisualStage.Drives(blocked), "held by the stage while it waits");
                    Assert.Less(Vector3.Distance(Visual(blocked).transform.position, exit.position + Vector3.up * 0.2f), 1e-3f,
                                "blocked: the last pose held, though the oven laid its items out again as others came in");
                }
            });
        }

        [Test]
        public void TheRideInRecipeRidesAnItemToItsPlaceAndHandsItBack()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 0f));
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.layoutMode = QueueLayoutMode.Stack;
                buffer.capacity = 10;
                src.nextElements = new List<SElement> { buffer };
                VisualRecipes.RideIn(test.Make<UnityReaction>("RideIn"), buffer, 2f);
                using (var run = new Run(test))
                {
                    run.To(20.05);
                    var item = Inside(buffer);
                    Assert.IsNotNull(item);
                    ItemVisuals.Footprint(buffer, out _, out Vector3 top);
                    Vector3 slot = top + Vector3.up * 0.2f;
                    Assert.Greater(Vector3.Distance(Visual(item).transform.position, slot), 5f, "it starts where the source drew it, not on the buffer");
                    Assert.IsTrue(VisualStage.Drives(item));
                    run.To(23.2);   // 6 m at 2 m/s
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, slot), 1e-3f, "at its place in the buffer");
                    Assert.IsFalse(VisualStage.Drives(item), "handed back to the buffer's own view (it ended at MySlot)");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump));
                }
            });
        }

        // Reverted (the slot read once, when the ride starts), the box ahead leaving moves the box's place up by one while it
        // rides in, and the queue puts it there at once at the hand-back: a jump.
        [Test]
        public void ARideInFollowsItsSlotWhenTheQueueMovesUpMeanwhile()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 4, new Vector3(-10f, 0f, 0f));
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.layoutMode = QueueLayoutMode.Line;
                buffer.capacity = 10;
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(8f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(10);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };
                VisualRecipes.RideIn(test.Make<UnityReaction>("RideIn"), buffer, 1f);
                using (var run = new Run(test))
                {
                    run.To(12.05);   // the third box rides in from 12; the one ahead of it leaves for the press at 14
                    var boxes = ((ItemsQueue)buffer.GetElement()).GetItems().ToList();
                    var go = Visual(boxes[boxes.Count - 1]);
                    Vector3 last = go.transform.position;
                    float jump = 0f;
                    run.To(24, () => { if (go != null) { jump = Mathf.Max(jump, Vector3.Distance(last, go.transform.position)); last = go.transform.position; } });
                    Assert.Less(jump, 0.5f, "no jump between two frames: the ride re-aims at its slot");
                    Assert.IsFalse(run.Stage.Log.Any(e => e.Kind == StageCheck.PoseJump && e.Element == "Buffer"),
                                   "handed back where the queue draws it (the box cut off mid-ride by the press may jump there)");
                }
            });
        }

        [Test]
        public void AModelWithoutVisualReactionsIsDrawnByItsElementViewsAlone()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 0f));
                var delay = test.Make<UnityDelay>("Cure");
                delay.delayStrategy = Constant(100);
                delay.layoutMode = QueueLayoutMode.Line;
                var head = Node(delay, "Head", new Vector3(4f, 0f, 0f));
                delay.itemPosition = head;
                src.nextElements = new List<SElement> { delay };
                using (var run = new Run(test))
                {
                    Assert.IsFalse(run.Stage.Active, "no visual reaction: nothing bound, nothing hooked");
                    Assert.IsNull(VisualStage.Current);
                    run.To(20.05);
                    var item = Inside(delay);
                    Assert.IsFalse(VisualStage.Drives(item, delay));
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, head.position + Vector3.up * 0.2f), 1e-3f,
                                "the Delay puts it at its layout place at once");
                }
            });
        }

        [Test]
        public void APlainElementBesideAStageDrivenOneDrawsItsItemsItself()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-6f, 0f, 0f));
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.layoutMode = QueueLayoutMode.Stack;
                buffer.capacity = 10;
                var cure = test.Make<UnityDelay>("Cure");
                cure.transform.position = new Vector3(6f, 0f, 0f);
                cure.delayStrategy = Constant(1);
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(12f, 0f, 0f);
                press.delayStrategy = Constant(1000);
                src.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { cure };
                Reaction(test, "Look", cure, SignalKind.ItemEntered, Act(ReactionActionKind.TurnItem, duration: 1, amount: 90, motion: VisualMotion.Rotate));
                using (var run = new Run(test))
                {
                    Assert.IsTrue(run.Stage.Active);
                    run.To(40.05);   // the first box in the press, the second in the buffer
                    var waiting = Inside(buffer);
                    Assert.IsNotNull(waiting);
                    Assert.IsFalse(VisualStage.Drives(waiting, buffer), "no reaction on the buffer: its own view draws it");
                    ItemVisuals.Footprint(buffer, out _, out Vector3 top);
                    Assert.Less(Vector3.Distance(Visual(waiting).transform.position, top + Vector3.up * 0.2f), 1e-3f, "on the buffer at once");
                }
            });
        }

        [Test]
        public void ALiftCarriesABodyToItsSlotInAResequencingBankAndDownOnItsExit()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 30, new Vector3(-6f, 0f, 0f));
                var bank = test.Make<UnityResequencingBuffer>("Bank");
                bank.lanes = 1;
                bank.laneCapacity = 2;
                bank.laneRule = ResequencingLaneRule.Shortest;
                bank.itemHeight = 0.3f;
                var store = Node(bank, "Store", Vector3.zero);
                bank.slotsRoot = store;
                var slot = new GameObject("Slot_1").transform;
                slot.SetParent(store, false);
                slot.localPosition = new Vector3(0f, 3f, 2f);
                var lift = Node(bank, "Lift", new Vector3(-2f, 0f, 2f));
                Node(lift, "LiftSocket", Vector3.zero);
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(6f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(45);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { bank };
                bank.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };
                // up to its compartment on the lift; down to the press on its way out (a carry-out)
                var up = Reaction(test, "Up", bank, SignalKind.ItemEntered,
                                  Act(ReactionActionKind.MoveItem, place: "LiftSocket", duration: 3),
                                  Act(ReactionActionKind.AttachItem, part: "Lift"),
                                  Act(ReactionActionKind.AnimatePart, part: "Lift", duration: 1.5, amount: 3, motion: VisualMotion.Translate),
                                  Act(ReactionActionKind.DetachItem, part: "Lift"),
                                  Act(ReactionActionKind.MoveItem, place: "MySlot", duration: 2),
                                  Act(ReactionActionKind.AnimatePart, part: "Lift", duration: 1.5, amount: -3, motion: VisualMotion.Translate));
                Reaction(test, "Down", bank, SignalKind.ItemExited, Act(ReactionActionKind.MoveItem, place: "Next.Take", duration: 4));
                using (var run = new Run(test))
                {
                    run.Stage.TimeScale = 10;   // a carry-out may last 10 model s
                    // the first body passes the bank at once (the press is free); the second waits in it 60–75
                    run.To(60);
                    var body = Inside(bank);
                    Assert.IsNotNull(body, "the second body in the bank at 60");
                    var go = Visual(body);
                    Assert.Less(Vector3.Distance(go.transform.position, new Vector3(-6f, 0f, 0f)), 0.05f,
                                "it starts where the source drew it: the bank does not put it in its slot first");
                    Vector3 last = go.transform.position;
                    float jump = 0f;
                    void Track() { if (go != null) { jump = Mathf.Max(jump, Vector3.Distance(last, go.transform.position)); last = go.transform.position; } }
                    run.To(64.5, Track);
                    Assert.AreEqual(3f, lift.localPosition.y, 1e-3f, "the lift up");
                    Assert.AreEqual(3.2f, go.transform.position.y, 1e-3f, "the body raised on it");
                    run.To(66.6, Track);
                    Assert.Less(Vector3.Distance(go.transform.position, slot.position + Vector3.up * 0.3f), 1e-3f, "in its compartment");
                    Assert.IsFalse(VisualStage.Drives(body), "handed back to the bank's own view (it ended at MySlot)");
                    run.To(70, Track);
                    Assert.AreEqual(0f, lift.localPosition.y, 1e-3f, "the lift back down after the body left it");
                    run.To(80, Track);
                    Assert.AreEqual(body, Inside(press), "the body went on to the press at 75");
                    Assert.Less(Vector3.Distance(go.transform.position, press.transform.position + Vector3.up * 0.2f), 1e-3f,
                                "carried down to the press on its exit, then the press's own view");
                    Assert.Less(jump, 0.3f, "no jump between two frames, hand-overs included");
                    Assert.AreEqual(0, run.Stage.Count(StageCheck.PoseJump));
                    Assert.Greater(up.Bound.Fired, 1, "the reaction fired for both bodies");
                }
            });
        }

        // Reverted (a store's items drawn at their lane position), the second box moves down to the first compartment when
        // the front one leaves and the stay check fails.
        [Test]
        public void ABankStoresEachItemInOneCompartmentForItsWholeStay()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 10, new Vector3(-6f, 0f, 0f));
                var bank = test.Make<UnityResequencingBuffer>("Bank");
                bank.lanes = 1;
                bank.laneCapacity = 3;
                bank.laneRule = ResequencingLaneRule.Shortest;
                bank.itemHeight = 0.3f;
                var store = Node(bank, "Store", Vector3.zero);
                bank.slotsRoot = store;
                var slots = new List<Transform>();
                for (int i = 0; i < 3; i++) slots.Add(Node(store, $"Slot_{i + 1}", new Vector3(0f, 2f * i, 2f)));
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(6f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(25);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { bank };
                bank.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };
                Vector3 In(int i) => slots[i].position + Vector3.up * 0.3f;
                using (var run = new Run(test))
                {
                    // box 1 passes at 10 (the press is free until 35); boxes 2 and 3 are stored at 20 and 30
                    run.To(31);
                    var lane = ((ResequencingBuffer)bank.GetElement()).ItemsOnLane(0);
                    Assert.AreEqual(2, lane.Count);
                    var third = Visual(lane[1]);
                    Assert.Less(Vector3.Distance(third.transform.position, In(1)), 1e-3f, "the third box in the second compartment");
                    run.To(36);
                    Assert.AreEqual(1, lane.Count, "the second box left at 35");
                    Assert.Less(Vector3.Distance(third.transform.position, In(1)), 1e-3f, "the third box stays in its compartment");
                    run.To(41);
                    Assert.AreEqual(2, lane.Count);
                    var fourth = Visual(lane[1]);
                    Assert.Less(Vector3.Distance(fourth.transform.position, In(0)), 1e-3f, "the fourth box takes the free first one");
                }
            });
        }

        [Test]
        public void AVehicleRidesOntoAPacedLinesFirstPitchFromWhereItWasDrawn()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 25, new Vector3(-6f, 0f, 0f));
                var line = test.Make<UnityPacedLine>("Line");
                line.positions = 3;
                line.pitchLength = 4f;
                line.takt = Constant(10);
                line.stations = new List<LineStationDef>();
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { line };
                line.nextElements = new List<SElement> { sink };
                var ride = VisualRecipes.RideIn(test.Make<UnityReaction>("RideIn"), line, 2f);
                using (var run = new Run(test))
                {
                    Item vehicle = null;
                    while (vehicle == null && run.Time < 60) { run.To(run.Time + Dt); vehicle = Inside(line); }
                    Assert.IsNotNull(vehicle, "a vehicle entered the line");
                    var go = Visual(vehicle);
                    Assert.Less(Vector3.Distance(go.transform.position, new Vector3(-6f, 0f, 0f)), 0.05f,
                                "it starts where the source drew it: the line does not put it on its pitch first");
                    double te = ride.Bound.LastFired;
                    Vector3 last = go.transform.position;
                    float jump = 0f;
                    run.To(te + 4.5, () => { jump = Mathf.Max(jump, Vector3.Distance(last, go.transform.position)); last = go.transform.position; });
                    Vector3 pitch = line.PitchPose(0, out _);
                    Assert.Less(Vector3.Distance(go.transform.position, pitch), 1e-3f, "on the first pitch (≈ 6 m at 2 m/s)");
                    Assert.IsFalse(VisualStage.Drives(vehicle), "handed back to the line's own view");
                    Assert.Less(jump, 0.3f, "no jump between two frames");
                }
            });
        }

        [Test]
        public void APalletizersWaitingCasesKeepTheirPlacesWhileAReactionMovesTheOneAhead()
        {
            Scene(test =>
            {
                var pallets = Source(test, "Pallets", 1, new Vector3(-4f, 0f, 2f));
                var cases = Source(test, "Cases", 4, new Vector3(-4f, 0f, -2f));
                var palletizer = test.Make<UnityCombiner>("Palletizer");
                var sm = palletizer.gameObject.AddComponent<StationModel>();
                sm.options.Add(new StationModel.Option
                {
                    name = "Column palletizer",
                    model = LibraryModels.Load("Palletizer/Palletizer.fbx"),
                });
                sm.selected = 0;
                sm.Rebuild();
                palletizer.requirements = new[] { 12 };
                palletizer.delayStrategy = Constant(5);
                pallets.nextElements = new List<SElement> { palletizer };
                cases.nextElements = new List<SElement> { palletizer };
                palletizer.inputOrder = new List<SElement> { pallets, cases };
                // the first case (in at 4) is moved aside slowly by a reaction; the second (in at 8) waits on the infeed
                var aside = Reaction(test, "Aside", palletizer, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Exit", duration: 100));
                aside.condition = "signal.time > 3 && signal.time < 5";
                using (var run = new Run(test))
                {
                    var arm = ColumnArm.Find(palletizer);
                    Assert.IsNotNull(arm, "the palletizer model has its column arm");
                    run.To(8.05);
                    var gathered = ((Combiner)palletizer.GetElement()).Assemblies[0].PartsOf(0);
                    Assert.AreEqual(2, gathered.Count, "two cases gathered");
                    var first = gathered.First(i => VisualStage.Drives(i));
                    var second = gathered.First(i => !VisualStage.Drives(i));
                    ((IStagePlaces)palletizer).PlaceItems(null);   // the view's frame step
                    var secondGo = Visual(second);
                    float behind = Mathf.Abs((Quaternion.Inverse(palletizer.transform.rotation) * ItemVisuals.SizeOf(Visual(first))).x) + ColumnArm.InfeedGap;
                    Assert.Less(Vector3.Distance(secondGo.transform.position, arm.InfeedPoint(secondGo, palletizer.transform, behind)), 1e-3f,
                                "the second case waits one place back: the first, which a reaction is moving, keeps its place on the infeed");
                    Assert.Greater(Vector3.Distance(secondGo.transform.position, arm.InfeedPoint(secondGo, palletizer.transform, 0f)), 0.1f,
                                   "not closed up onto the pick point");
                }
            });
        }

        [Test]
        public void AMainItemWhosePartsAllWaitedIsDrawnOnTheWorkPointWhileItIsProcessed()
        {
            Scene(test =>
            {
                // the parts come every 1, the main item at 10: its parts are all there, so it is processed as it arrives
                var totes = Source(test, "Totes", 10, new Vector3(-4f, 0f, 3f));
                var bottles = Source(test, "Bottles", 1, new Vector3(-4f, 0f, -3f));
                var packer = test.Make<UnityCombiner>("Packer");
                packer.requirements = new[] { 2 };
                packer.delayStrategy = Constant(5);
                packer.componentLayout = UnityCombiner.ComponentLayout.OnLoad;
                totes.nextElements = new List<SElement> { packer };
                bottles.nextElements = new List<SElement> { packer };
                packer.inputOrder = new List<SElement> { totes, bottles };
                using (var run = new Run(test))
                {
                    run.To(11);
                    var a = ((Combiner)packer.GetElement()).Assemblies[0];
                    Assert.AreEqual(ElementState.PROCESSING, a.State, "processed as it arrived");
                    ((IStagePlaces)packer).PlaceItems(null);   // the view's frame step
                    Vector3 at = Visual(a.Process.theItem).transform.position - packer.transform.position;
                    at.y = 0f;
                    Assert.Less(at.magnitude, 0.05f, "the main item stands on the work point, not where its source drew it");
                }
            });
        }

        // two assemblies, one operator: the first is processed, the second has its set complete and waits for the operator
        private static void WithACompleteSetWaiting(UnityCombiner.ComponentLayout layout, Action<UnityCombiner, Item, List<GameObject>, GameObject> check)
        {
            Scene(test =>
            {
                var crew = test.Make<UnityResourceTeam>("Crew");
                crew.travel = TeamTravel.Abstract;
                crew.AddMembers(1);
                var orders = Source(test, "Orders", 1, new Vector3(-9f, 0f, 3f));
                var panels = Source(test, "Panels", 1, new Vector3(-9f, 0f, 0f));
                var kits = Source(test, "Kits", 1, new Vector3(-9f, 0f, -3f));
                orders.itemPrefab.transform.localScale = new Vector3(2f, 0.1f, 1f);   // the size of what the panels make
                panels.itemPrefab.transform.localScale = new Vector3(1f, 0.1f, 1f);
                var bay = test.Make<UnityCombiner>("Bay");
                bay.capacity = 2;
                bay.assemblySpacing = 4f;
                bay.requirements = new[] { 2, 1 };
                bay.delayStrategy = Constant(1000);
                bay.processBy = new ProcessResourceUse { team = crew };
                bay.componentLayout = layout;
                bay.visualMode = UnityCombiner.VisualMode.NewItem;
                bay.combinedItemPrefab = orders.itemPrefab;
                bay.componentEntries = new List<Transform> { null, Node(bay, "Kit Place", new Vector3(0f, 0f, 5f)) };
                foreach (var src in new[] { orders, panels, kits }) src.nextElements = new List<SElement> { bay };
                bay.inputOrder = new List<SElement> { orders, panels, kits };
                using (var run = new Run(test))
                {
                    run.To(8, () => ((IStagePlaces)bay).PlaceItems(null));
                    var a = ((Combiner)bay.GetElement()).Assemblies.First(x => x.State == ElementState.WAITING_FOR_RESOURCE);
                    var subs = a.Main.GetSubItems().Select(Visual).ToList();
                    Assert.AreEqual(3, subs.Count, "two panels and a kit");
                    check(bay, a.Main, subs.Take(2).ToList(), subs[2]);
                }
            });
        }

        [Test]
        public void OnLoadAKitWaitsAtItsEntryAndThePanelsLieSideBySideInTheOrdersFootprint()
        {
            WithACompleteSetWaiting(UnityCombiner.ComponentLayout.OnLoad, (bay, order, panels, kit) =>
            {
                Vector3 at = Visual(order).transform.position;
                var x = panels.Select(p => p.transform.position.x - at.x).OrderBy(v => v).ToList();
                Assert.AreEqual(-0.5f, x[0], 0.02f, "one panel on the left half of the order's footprint");
                Assert.AreEqual(0.5f, x[1], 0.02f, "the other on the right half");
                foreach (var p in panels) Assert.AreEqual(at.z, p.transform.position.z, 0.02f, "in one row");
                Assert.AreEqual(5f, kit.transform.position.z - bay.transform.position.z, 0.02f, "the kit beside the bay, at its entry");
            });
        }

        [Test]
        public void ThePartsOfACompleteSetStayInTheirPlacesWhileItWaitsForItsCrew()
        {
            // the last part in is not left where its carrier (here its source) set it down
            WithACompleteSetWaiting(UnityCombiner.ComponentLayout.Behind, (bay, order, panels, kit) =>
            {
                foreach (var p in panels)
                    Assert.Greater(p.transform.position.x, bay.transform.position.x - 5f, "at the bay, not at its source");
                Assert.AreEqual(5f, kit.transform.position.z - bay.transform.position.z, 0.02f, "the kit at its entry");
            });
        }

        [Test]
        public void APalletizerCarriesACaseAReactionWasMovingFromWhereItWasDrawn()
        {
            Scene(test =>
            {
                test.Make<UnitySimClock>("Clock");   // the parts' travel is timed by the scene clock (edit mode: time 0)
                var pallets = Source(test, "Pallets", 1, new Vector3(-4f, 0f, 2f));
                var cases = Source(test, "Cases", 4, new Vector3(-4f, 0f, -2f));
                var palletizer = test.Make<UnityCombiner>("Palletizer");
                var sm = palletizer.gameObject.AddComponent<StationModel>();
                sm.options.Add(new StationModel.Option
                {
                    name = "Column palletizer",
                    model = LibraryModels.Load("Palletizer/Palletizer.fbx"),
                });
                sm.selected = 0;
                sm.Rebuild();
                palletizer.requirements = new[] { 2 };   // the load starts when the second case comes in, at 8
                palletizer.delayStrategy = Constant(5);
                pallets.nextElements = new List<SElement> { palletizer };
                cases.nextElements = new List<SElement> { palletizer };
                palletizer.inputOrder = new List<SElement> { pallets, cases };
                // a place beside the pick point, within the arm's reach: the reaction lifts the first case there
                Transform pickSocket = null;
                foreach (var t in sm.Instance.GetComponentsInChildren<Transform>()) if (t.name == "PickSocket") pickSocket = t;
                var lifted = new GameObject("Lifted").transform;
                lifted.SetParent(palletizer.transform, true);
                lifted.position = pickSocket.position + Vector3.up * 0.3f;
                var aside = Reaction(test, "Aside", palletizer, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Lifted", duration: 1));
                aside.condition = "signal.time > 3 && signal.time < 5";
                using (var run = new Run(test))
                {
                    var arm = ColumnArm.Find(palletizer);
                    Assert.IsNotNull(arm);
                    run.To(7.95);
                    var gathered = ((Combiner)palletizer.GetElement()).Assemblies[0].PartsOf(0);
                    var first = gathered.First(i => VisualStage.Drives(i));
                    var go = Visual(first);
                    Vector3 drawn = go.transform.position;
                    Assert.Greater(Vector3.Distance(drawn, arm.InfeedPoint(go, palletizer.transform, 0f)), 0.2f, "lifted off the infeed by the reaction");
                    Assert.IsTrue(arm.Reaches(go, drawn), "within the arm's reach");
                    run.Clock.AdvanceClock(8.0);   // the second case: the load starts, the arm takes the cases
                    Assert.IsFalse(VisualStage.Drives(first), "the palletizer took it over");
                    Assert.Less(Vector3.Distance(go.transform.position, drawn), 1e-3f,
                                "it waits for the arm where the reaction drew it, not back on its infeed slot");
                }
            });
        }

        // Reverted (every node by name, the first in hierarchy order winning), the reaction moves the body to the decoration
        // booth's Place_Occupant_Stand_0, 7 m past the station's own.
        [Test]
        public void AReactionsPlaceIsTheStationModelsSocketNotADecorationsOfTheSameName()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, new Vector3(-8f, 0f, 0f));
                var booth = test.Make<UnityMultiServer>("Booth");
                booth.capacity = 1;
                booth.delayStrategy = Constant(100);
                var sm = booth.gameObject.AddComponent<StationModel>();
                sm.options.Add(new StationModel.Option
                {
                    name = "Paint booth",
                    model = LibraryModels.Load("PaintBooth/PaintBooth.fbx"),
                });
                sm.selected = 0;
                sm.Rebuild();
                Transform own = null;
                foreach (var t in sm.Instance.GetComponentsInChildren<Transform>()) if (t.name == "Place_Occupant_Stand_0") own = t;
                Assert.IsNotNull(own, "the booth model has its Place_Occupant_Stand_0");
                // a second booth placed under the element as decoration, first in its hierarchy
                var decoration = new GameObject("Second Booth").transform;
                decoration.SetParent(booth.transform, false);
                decoration.SetSiblingIndex(0);
                Node(decoration, "Place_Occupant_Stand_0", own.localPosition + new Vector3(-7f, 0f, 0f));
                src.nextElements = new List<SElement> { booth };
                Reaction(test, "RideIn", booth, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Place_Occupant_Stand_0", duration: 2));
                using (var run = new Run(test))
                {
                    run.To(23);
                    var item = Inside(booth);
                    Assert.IsNotNull(item);
                    Assert.Less(Vector3.Distance(Visual(item).transform.position, own.position + Vector3.up * 0.2f), 1e-3f,
                                "on the station model's own Place_Occupant_Stand_0");
                }
            });
        }

        [Test]
        public void AFrameAllocatesNothing()
        {
            Scene(test =>
            {
                var src = Source(test, "Src", 20, Vector3.zero);
                var delay = TurntableDelay(test, 10, out _, out _);
                src.nextElements = new List<SElement> { delay };
                Turntable(test, delay);
                using (var run = new Run(test))
                {
                    run.To(26.0);   // inside the roll to the exit (Rest, 24–30): no step starts or ends in the frames below
                    var stage = run.Stage;
                    FrameAllocation.AssertNone(
                        () => { for (int i = 0; i < 5; i++) stage.Tick(26.0 + i * 0.01); },
                        () => { for (int i = 0; i < 100; i++) stage.Tick(26.1 + i * 0.02); },
                        "a frame of the stage allocates nothing");
                }
            });
        }

        [Test]
        public void ARideToTheNextTakePointWaitsOnItsOwnPlaceWhileTheNextElementIsFull()
        {
            Scene(test =>
            {
                // a table rides each body to the next element's take point; the next (a buffer of one) is full while the
                // press behind it is busy: the body waits on the table, not on top of the buffer's body
                var src = Source(test, "Src", 10, new Vector3(-4f, 0f, 0f));
                var table = test.Make<UnityDelay>("Table");
                table.delayStrategy = Constant(5);
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.transform.position = new Vector3(4f, 0f, 0f);
                buffer.capacity = 1;
                var press = test.Make<UnityMultiServer>("Press");
                press.transform.position = new Vector3(8f, 0f, 0f);
                press.capacity = 1;
                press.delayStrategy = Constant(100);
                var sink = test.Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { table };
                table.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };
                Reaction(test, "Ride", table, SignalKind.ItemEntered, Act(ReactionActionKind.MoveItem, place: "Next.Take", mode: VisualDuration.Fraction, duration: 1));
                using (var run = new Run(test))
                {
                    // bodies at 10, 20, 30: the first in the press, the second in the buffer, the third on the table from 30
                    run.To(37);
                    var onTable = Inside(table);
                    var inBuffer = Inside(buffer);
                    Assert.IsNotNull(onTable, "a body on the table at 37");
                    Assert.IsNotNull(inBuffer, "the buffer full at 37");
                    Vector3 a = Visual(onTable).transform.position, b = Visual(inBuffer).transform.position;
                    Assert.Greater(Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z)), 1f,
                                   $"the body waits on the table ({a}), not on the buffer's body ({b})");
                    Assert.Less(Mathf.Abs(a.x - table.transform.position.x), 1f, "on its own place on the table");
                }
            });
        }
    }
}
