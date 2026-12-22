using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Signals;
using SimuLean.Unity.Editor.Automotive;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The selectivity bank's stacker crane is a resource: the put-away (an infeed lane of one body → the bank) and the
    /// retrieval (the bank → the outfeed) are transports by its team of one, so its moves take model time and appear in its
    /// utilisation, and its view (the body store crane model) carries each body to its own compartment and from it, one body
    /// at a time, without a jump. The scene run and a headless run of the extracted model agree.
    /// </summary>
    public class BodyStoreCraneTests
    {
        private const double Dt = 0.1, Horizon = 400;

        private sealed class Store
        {
            public UnityResequencingBuffer Bank;
            public UnityResourceTeam Crane;
            public UnityQueue Infeed, Outfeed;
            public UnitySink Sink;
        }

        // bodies (0.4 m boxes) every 60 s → an infeed lane of one body at the store's infeed → the Selectivity Bank preset →
        // an outfeed of one body at its outfeed → a sink; the infeed's transport is the bank's crane team
        private static Store Build(TestScene test)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "BodyBox";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * 0.4f;
            box.SetActive(false);

            var s = new Store();
            var bankGo = AutomotivePresets.SelectivityBank(null, "Bank");
            bankGo.transform.SetParent(test.Root.transform, true);
            s.Bank = bankGo.GetComponent<UnityResequencingBuffer>();
            s.Crane = bankGo.GetComponentInChildren<UnityResourceTeam>();
            var inPoint = bankGo.transform.Find(AutomotivePresets.StoreInfeedPoint).GetComponent<UnityTransportNode>();
            var outPoint = bankGo.transform.Find(AutomotivePresets.StoreOutfeedPoint).GetComponent<UnityTransportNode>();

            var src = test.Make<UnitySource>("Bodies");
            src.transform.position = inPoint.transform.position + new Vector3(-6f, -AutomotivePresets.StoreSeat, 0f);
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 60 };
            src.itemPrefab = box;
            s.Infeed = test.Make<UnityQueue>("Infeed");
            s.Infeed.transform.position = inPoint.transform.position;   // its items at the roller top, as the conveyor's
            s.Infeed.capacity = 1;
            s.Infeed.location = inPoint;
            s.Infeed.transportBy.team = s.Crane;
            s.Outfeed = test.Make<UnityQueue>("Outfeed");
            s.Outfeed.transform.position = outPoint.transform.position;
            s.Outfeed.capacity = 1;
            s.Outfeed.location = outPoint;
            s.Sink = test.Make<UnitySink>("Line");
            s.Sink.transform.position = s.Outfeed.transform.position + new Vector3(6f, 0f, 0f);
            src.nextElements = new List<SElement> { s.Infeed };
            s.Infeed.nextElements = new List<SElement> { s.Bank };
            s.Bank.nextElements = new List<SElement> { s.Outfeed };
            s.Outfeed.nextElements = new List<SElement> { s.Sink };
            return s;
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
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSelectivityBankPresetGivesTheBankItsCraneTeam()
        {
            Scene(test =>
            {
                var s = Build(test);
                Assert.IsNotNull(s.Crane, "the crane is a team under the bank");
                Assert.AreSame(s.Crane, s.Bank.transportBy.team, "the bank's output is carried by its crane");
                Assert.AreEqual(1, s.Crane.members.Count, "one crane");
                Assert.AreEqual(TeamTravel.Straight, s.Crane.travel);
                Assert.AreEqual("BodyStore_Crane", s.Crane.memberPrefab.name, "its member is the body store crane model");
                Assert.IsTrue(StackerCraneView.IsStackerCrane(s.Crane.memberPrefab.transform), "driven by the stacker crane view");
                Assert.IsTrue(StackerCraneView.IsBodyStoreCrane(s.Crane.memberPrefab.transform), "with the body store crane's parts");
                Assert.AreEqual(AutomotivePresets.StoreCraneForkTime, s.Crane.members[0].loadTime, 1e-6f);
                Assert.AreEqual(AutomotivePresets.StoreCraneForkTime, s.Crane.members[0].unloadTime, 1e-6f);
                Assert.IsNull(s.Bank.slotsRoot.Find(AutomotivePresets.StoreCraneName), "no crane drawn in the store: the member is the crane");
                Assert.IsEmpty(s.Bank.GetComponentsInChildren<UnityReaction>(), "no view-only crane reactions");
                Assert.IsTrue(s.Bank.SlotsAreNodes, "its compartments are points of the model");

                var cfg = SceneExtractor.Extract(test.Root).Config;
                var bank = cfg.Elements.Single(e => e.Type == "ResequencingBuffer");
                var slots = bank.SettingsAs<ResequencingBufferSettings>().SlotNodes;
                Assert.AreEqual(s.Bank.lanes * s.Bank.laneCapacity, slots.Count, "a point per compartment");
                Assert.IsTrue(slots.All(id => cfg.Network.Nodes.Any(n => n.Id == id)), "each one a node of the model");
                var node = cfg.Network.Nodes.Single(n => n.Id == slots[5]);
                Assert.Less(Vector3.Distance(new Vector3((float)node.X, (float)node.Y, (float)node.Z), s.Bank.Slots()[5].position), 1e-3f,
                            "at its compartment's seat");
                Assert.IsEmpty(SimuLean.Optimization.ModelParameterCatalog.Undecided(cfg), "every key decided");
            });
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheCraneCarriesEachBodyToItsCompartmentAndFromItOneAtATime()
        {
            Scene(test =>
            {
                var s = Build(test);
                var stage = new VisualStage();
                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root, null, stage);
                model.StartModel();
                s.Crane.OnRunStarted();   // the member views, as the clock spawns them in Play
                var view = s.Crane.MemberViews[0].GetComponent<StackerCraneView>();
                Assert.IsNotNull(view, "the crane member is drawn by the stacker crane view");
                Assert.IsTrue(view.IsBodyStore);
                var crane = view.Executor;
                var bank = (ResequencingBuffer)s.Bank.GetElement();
                var slots = s.Bank.Slots();
                Vector3 SlotOf(Item it) => slots[bank.LaneOf(it) * s.Bank.laneCapacity + bank.PlaceOf(it)].position;

                int maxCarried = 0;
                float worstStore = 0f, worstRetrieve = 0f, worstStep = 0f;
                var stored = new HashSet<Item>(); var retrieved = new HashSet<Item>();
                var tracked = new Dictionary<Item, Vector3>();
                try
                {
                    for (double t = Dt; t <= Horizon + 1e-9; t += Dt)
                    {
                        clock.AdvanceClock(t);
                        stage.Tick(t);
                        view.DrawAt(t);
                        maxCarried = Mathf.Max(maxCarried, crane.Carried.Count);
                        // half-way through a set-down into the bank (its place given when the crane set off) or a take from
                        // it, the shuttle is out at the body's own compartment
                        var step = crane.CurrentStep;
                        bool fork = step != null && (step.Kind == SimuLean.Resources.StepKind.Load || step.Kind == SimuLean.Resources.StepKind.Unload);
                        int lane = fork ? bank.LaneOf(step.Item) : -1;
                        bool load = fork && step.Kind == SimuLean.Resources.StepKind.Load;
                        bool inBank = lane >= 0 && bank.ItemsOnLane(lane).Contains(step.Item);
                        // a take from the bank (in it), a set-down into it (on its way to its place: not in it yet)
                        if (lane >= 0 && load == inBank && (t - crane.StepStartTime) / (crane.StepEndTime - crane.StepStartTime) >= 0.5)
                        {
                            if ((load ? retrieved : stored).Add(step.Item))
                            {
                                float d = Vector3.Distance(view.SocketPosition, SlotOf(step.Item));
                                if (load) worstRetrieve = Mathf.Max(worstRetrieve, d); else worstStore = Mathf.Max(worstStore, d);
                            }
                        }
                        // a body on the crane or in the bank moves continuously from frame to frame (taken, carried, set down)
                        foreach (var it in crane.Carried.Concat(Enumerable.Range(0, bank.Lanes).SelectMany(l => bank.ItemsOnLane(l))))
                        {
                            if (!(it.vItem is GameObject go) || go == null) continue;
                            if (tracked.TryGetValue(it, out Vector3 last)) worstStep = Mathf.Max(worstStep, Vector3.Distance(last, go.transform.position));
                            tracked[it] = go.transform.position;
                        }
                        foreach (var gone in tracked.Keys.Where(k => !crane.Carried.Contains(k) && bank.LaneOf(k) < 0).ToList()) tracked.Remove(gone);
                    }
                }
                finally { stage.Clear(); }

                Assert.Greater(stored.Count, 3, "bodies stored by the crane");
                Assert.Greater(retrieved.Count, 3, "and retrieved by it");
                Assert.Less(worstStore, 0.15f, $"set down in its own compartment (worst {worstStore:0.###} m from it)");
                Assert.Less(worstRetrieve, 0.15f, $"taken from its own compartment (worst {worstRetrieve:0.###} m from it)");
                Assert.LessOrEqual(maxCarried, 1, "never two bodies at once");
                Assert.Less(worstStep, 0.75f, $"no jump between two frames, taking and setting down included ({worstStep:0.###} m)");
                Assert.AreEqual(0, stage.Count(StageCheck.PoseJump), "no pose jump");
            });
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void ABodySetDownInALongFrameIsDrawnWhereItIsSetDown()
        {
            Scene(test =>
            {
                var s = Build(test);
                var stage = new VisualStage();
                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root, null, stage);
                model.StartModel();
                s.Crane.OnRunStarted();
                var view = s.Crane.MemberViews[0].GetComponent<StackerCraneView>();
                var crane = view.Executor;
                var bank = (ResequencingBuffer)s.Bank.GetElement();
                var slots = s.Bank.Slots();
                Vector3 outfeed = s.Outfeed.location.transform.position;
                int setDowns = 0;
                float worst = 0f;
                try
                {
                    // frames of 7 s (a fast run): the crane travels metres between two frames, and a frame may first draw an
                    // unload past its half, when the body is set down
                    for (double t = 7; t <= Horizon + 1e-9; t += 7)
                    {
                        clock.AdvanceClock(t);
                        stage.Tick(t);
                        view.DrawAt(t);
                        var step = crane.CurrentStep;
                        if (step == null || step.Kind != SimuLean.Resources.StepKind.Unload || !crane.Carried.Contains(step.Item)) continue;
                        if ((t - crane.StepStartTime) / (crane.StepEndTime - crane.StepStartTime) < 0.5) continue;
                        int lane = bank.LaneOf(step.Item);
                        Vector3 place = lane >= 0 ? slots[lane * s.Bank.laneCapacity + bank.PlaceOf(step.Item)].position : outfeed;
                        var go = (GameObject)step.Item.vItem;
                        worst = Mathf.Max(worst, Vector2.Distance(new Vector2(go.transform.position.x, go.transform.position.z), new Vector2(place.x, place.z)));
                        setDowns++;
                    }
                }
                finally { stage.Clear(); }
                Assert.Greater(setDowns, 2, "frames drew bodies set down");
                Assert.Less(worst, 0.3f, $"a body set down is drawn where it is set down, not where the frame before left it ({worst:0.##} m away)");
            });
        }

        [Test]
        public void TheCranesTimeIsModelTimeAndHeadlessAndSceneAgree()
        {
            Scene(test =>
            {
                var s = Build(test);
                var clock = new SimClock(1);
                var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                model.StartModel();
                clock.AdvanceClock(Horizon);
                var scene = RunResults.Capture(model);

                var cfg = SceneExtractor.Extract(test.Root).Config;
                var hclock = new SimClock(1);
                var headless = new SimuLean.Headless.HeadlessModelFactory(hclock, enableLogging: false);
                headless.BuildModel(cfg);
                headless.StartModel();
                hclock.AdvanceClock(Horizon);
                var alone = RunResults.Capture(headless);

                var team = scene.Objects.Single(o => o.Scope == ResultScope.Team);
                var teamAlone = alone.Objects.Single(o => o.Scope == ResultScope.Team);
                Assert.Greater(team[ResultMetrics.Utilization], 0.2, "the crane's travel and fork times are its utilisation");
                Assert.AreEqual(teamAlone[ResultMetrics.Utilization], team[ResultMetrics.Utilization], 1e-9, "headless and scene agree");
                Assert.AreEqual(teamAlone[ResultMetrics.Tasks], team[ResultMetrics.Tasks], 1e-9);
                double shipped = scene.Objects.Single(o => o.Scope == ResultScope.Element && o.Name == "Line")[ResultMetrics.Input];
                Assert.AreEqual(alone.Objects.Single(o => o.Scope == ResultScope.Element && o.Name == "Line")[ResultMetrics.Input], shipped, 1e-9);
                Assert.Greater(shipped, 3, "bodies reach the line");
                Assert.AreEqual(2 * shipped, team[ResultMetrics.Tasks], 1.5, "two transports per body: put-away and retrieval");
                Assert.AreEqual(1, scene.Objects.Single(o => o.Scope == ResultScope.Element && o.Name == "Infeed")[ResultMetrics.ContentMax], 1e-9,
                                "the infeed lane holds one body");
            });
        }
    }
}
