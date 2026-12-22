using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Continuous;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The <i>Continuous</i> module in the scene: its wrappers extract their keys and their material connections as
    /// <c>outputs</c> (items stay links), the connections refuse ends that do not fit, a scene of its presets runs exactly as
    /// the headless model, and its views (level, carousel, pipes, inspector rows) show the run.
    /// </summary>
    public class ContinuousSceneTests
    {
        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name) ?? throw new AssertionException($"No Library entry '{name}'.");

        private static T Preset<T>(TestScene test, string name, string rename) where T : UnityFlowElement
        {
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero, test.Root.transform);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            go.name = rename;
            var e = go.GetComponent<T>();
            Assert.IsNotNull(e, $"'{name}' is not a {typeof(T).Name}");
            return e;
        }

        private static Transform Node(Component c, string name)
            => c.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        private static ElementConfig Config(SceneExtraction x, SElement e) => x.Config.Elements.First(c => c.Id == x.ElementIds[e]);

        [Test]
        public void WrappersExtractTheirKeysAndTheirMaterialConnectionsAsOutputs()
        {
            using (var test = new TestScene())
            {
                var parts = test.Make<UnitySource>("Loads");
                parts.mode = SourceMode.InterArrival;
                parts.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 2 };
                parts.createLabels = new List<string> { "quantity = 4" };
                var pour = test.Make<UnityDischarge>("Pour");
                pour.dischargeRate = 8;
                var empties = test.Make<UnitySink>("Empties");
                var tank = test.Make<UnityTank>("Tank");
                tank.capacity = 50; tank.initialLevel = 10;
                tank.thresholds = new List<TankThreshold> { new TankThreshold { name = "high", rising = 40, falling = 30 } };
                var unit = test.Make<UnityFlowStation>("Unit");
                unit.maxRate = 5; unit.yield = 0.9; unit.secondFraction = 0.2;
                var good = test.Make<UnityFlowSink>("Good");
                var rejects = test.Make<UnityFlowSink>("Rejects");
                parts.nextElements = new List<SElement> { pour };
                pour.nextElements = new List<SElement> { tank, empties };
                tank.nextElements = new List<SElement> { unit };
                unit.nextElements = new List<SElement> { good, rejects };

                var x = SceneExtractor.Extract(test.Root);
                var tc = Config(x, tank);
                Assert.AreEqual("Tank", tc.Type);
                Assert.AreEqual(50.0, tc.Get<double>("capacity"));
                Assert.AreEqual(10.0, tc.Get<double>("initialLevel"));
                var th = tc.SettingsAs<TankSettings>().Thresholds.Single();
                Assert.AreEqual(("high", 40.0, 30.0), (th.Name, th.Rising, th.Falling));
                CollectionAssert.AreEqual(new[] { x.ElementIds[unit] }, tc.Get<List<string>>("outputs"));
                CollectionAssert.AreEqual(new[] { x.ElementIds[good], x.ElementIds[rejects] }, Config(x, unit).Get<List<string>>("outputs"),
                                          "the station's main then second output");
                Assert.AreEqual(0.9, Config(x, unit).Get<double>("yield"));
                CollectionAssert.AreEqual(new[] { x.ElementIds[tank] }, Config(x, pour).Get<List<string>>("outputs"));

                var links = x.Config.Connections.Select(c => (c.SourceId, c.TargetId)).ToList();
                CollectionAssert.AreEquivalent(new[] { (x.ElementIds[parts], x.ElementIds[pour]), (x.ElementIds[pour], x.ElementIds[empties]) }, links,
                                               "items come in and leave by links; material goes by the outputs only");

                // and it builds and runs headless
                var clock = new SimClock(5);
                var model = new HeadlessModelFactory(clock);
                model.BuildModel(x.Config);
                model.StartModel();
                clock.AdvanceClock(20);
                Assert.Greater(((FlowElement)model.Find("Good")).Throughput + ((FlowElement)model.Find("Rejects")).Throughput, 0, "material flows");
            }
        }

        [Test]
        public void GradesAndConsumablesExtractAndRunAsTheHeadlessModel()
        {
            using (var test = new TestScene())
            {
                var supply = test.Make<UnityFlowSource>("Supply");
                supply.maxRate = 100;
                supply.campaign = new List<FlowCampaignLot> { new FlowCampaignLot { grade = "A", quantity = 500 }, new FlowCampaignLot { grade = "B", quantity = 300 } };
                var unit = test.Make<UnityFlowStation>("Unit");
                unit.maxRate = 100; unit.holdUp = 50;
                unit.consumption = new List<FlowConsumable> { new FlowConsumable { name = "steam", perUnit = 0.5 } };
                var mix = test.Make<UnityTank>("Mix");
                mix.capacity = 200; mix.initialLevel = 200; mix.initialGrade = "A"; mix.gradeTolerance = 0.02;
                var tower = test.Make<UnityTank>("Tower");
                tower.capacity = 1000; tower.holding = Holding.Fifo; tower.maxOut = 0;
                var drain = test.Make<UnityFlowSink>("Drain");
                drain.maxRate = 100;
                supply.nextElements = new List<SElement> { unit };
                unit.nextElements = new List<SElement> { mix };
                mix.nextElements = new List<SElement> { tower };
                mix.maxOut = 100;
                tower.nextElements = new List<SElement> { drain };

                var x = SceneExtractor.Extract(test.Root);
                var lots = Config(x, supply).SettingsAs<FlowSourceSettings>().Campaign;
                CollectionAssert.AreEqual(new[] { ("A", 500.0), ("B", 300.0) }, lots.Select(l => (l.Grade, l.Quantity)).ToArray());
                Assert.AreEqual(("A", 0.02), (Config(x, mix).Get<string>("initialGrade"), Config(x, mix).Get<double>("gradeTolerance")));
                Assert.AreEqual("Fifo", Config(x, tower).Get<string>("holding"));
                Assert.AreEqual(("steam", 0.5), Config(x, unit).SettingsAs<FlowStationSettings>().Consumption.Select(c => (c.Name, c.PerUnit)).Single());

                // the scene's config runs as the same model built headless: the change-overs make off-spec at the mixing tank
                var a = RunFor(x.Config, 40);
                var b = RunFor(SimuLean.Serialization.ConfigJson.Deserialize(SimuLean.Serialization.ConfigJson.Serialize(x.Config)), 40);
                var mixId = x.ElementIds[mix];
                Assert.Greater(a[mixId][FlowMetrics.OffSpecQuantity], 0, "the mixing tank makes off-spec at the change-overs");
                Assert.AreEqual(a[mixId][FlowMetrics.OffSpecTime], b[mixId][FlowMetrics.OffSpecTime], 1e-9);
                Assert.AreEqual(0.5 * a[x.ElementIds[unit]][FlowMetrics.FlowIn], a[x.ElementIds[unit]][FlowMetrics.Consumed("steam")], 1e-9);
                Assert.AreEqual(a[x.ElementIds[drain]][FlowMetrics.OffSpecQuantity], b[x.ElementIds[drain]][FlowMetrics.OffSpecQuantity], 1e-9);
            }
        }

        private static Dictionary<string, Dictionary<string, double>> RunFor(SimulationConfig config, double horizon)
        {
            var clock = new SimClock(5);
            var model = new HeadlessModelFactory(clock, enableLogging: false);
            var built = model.BuildModel(config);
            model.StartModel();
            clock.AdvanceClock(horizon);
            var d = new Dictionary<string, Dictionary<string, double>>();
            foreach (var kv in built)
                if (kv.Value is FlowElement f) { var m = new Dictionary<string, double>(); f.ReportMetrics((n, v) => m[n] = v); d[kv.Key] = m; }
            return d;
        }

        [Test]
        public void ConnectionsRefuseTheEndsThatDoNotFit()
        {
            using (var test = new TestScene())
            {
                var queue = test.Make<UnityQueue>("Queue");
                var tank = test.Make<UnityTank>("Tank");
                var tank2 = test.Make<UnityTank>("Tank 2");
                var pour = test.Make<UnityDischarge>("Pour");
                var filler = test.Make<UnityFlowFiller>("Filler");
                var merge = test.Make<UnityFlowMerge>("Merge");
                var src = test.Make<UnityFlowSource>("Supply");
                var src2 = test.Make<UnityFlowSource>("Supply 2");
                var sink = test.Make<UnitySink>("Sink");

                StringAssert.Contains("through a Flow Discharge", SElement.ConnectionRefusal(queue, tank), "items into a tank");
                StringAssert.Contains("not items", SElement.ConnectionRefusal(tank, queue), "material into a queue");
                Assert.IsNotNull(SElement.ConnectionRefusal(tank, pour), "a discharge takes items, not material");
                Assert.IsNull(SElement.ConnectionRefusal(queue, pour), "items into a discharge");
                Assert.IsNull(SElement.ConnectionRefusal(pour, tank), "a discharge pours into a tank");
                Assert.IsNull(SElement.ConnectionRefusal(pour, sink), "and sends its items on");
                Assert.IsNull(SElement.ConnectionRefusal(tank, filler));
                Assert.IsNull(SElement.ConnectionRefusal(filler, sink), "a filled item leaves");
                Assert.IsFalse(pour.IsMaterialConnection(filler), "an emptied container goes to a filler as an item");
                Assert.IsNull(SElement.ConnectionRefusal(pour, filler));

                tank.nextElements.Add(filler);
                StringAssert.Contains("already connected", SElement.ConnectionRefusal(tank, tank2), "a tank has one output");
                src.nextElements.Add(tank2);
                StringAssert.Contains("Flow Merge", SElement.ConnectionRefusal(src2, tank2), "a tank has one input");
                src.nextElements.Clear();
                src.nextElements.Add(merge);
                Assert.IsNull(SElement.ConnectionRefusal(src2, merge), "a merge takes any number");

                var options = ConnectionModel.OptionsFor(queue, tank, false, out string why);
                Assert.IsFalse(options.Any(o => o.Kind == ConnectionKind.Flow), "the Connect tool offers nothing");
                StringAssert.Contains("through a Flow Discharge", why);
                Assert.IsTrue(ConnectionModel.OptionsFor(src2, merge, false, out _).Any(o => o.Kind == ConnectionKind.Flow));
            }
        }

        // a supply → silo → pasteuriser → tank → tee: the filler first, the rest to an overflow; bottles come to the filler
        private sealed class Line
        {
            public UnityFlowSource Supply;
            public UnityTank Silo, Buffer;
            public UnityFlowStation Pasteuriser;
            public UnityFlowSplit Tee;
            public UnityFlowFiller Filler;
            public UnityFlowSink Overflow;
            public UnitySink Packed;

            public static Line Build(TestScene test)
            {
                var l = new Line();
                l.Supply = test.Make<UnityFlowSource>("Supply");
                l.Supply.maxRate = 3;
                l.Silo = Preset<UnityTank>(test, "Process Silo", "Silo");
                l.Silo.capacity = 40; l.Silo.initialLevel = 20;
                l.Silo.thresholds = new List<TankThreshold> { new TankThreshold { name = "high", rising = 35, falling = 25 } };
                l.Pasteuriser = Preset<UnityFlowStation>(test, "Pasteuriser", "Pasteuriser");
                l.Pasteuriser.maxRate = 2.5; l.Pasteuriser.holdUp = 2; l.Pasteuriser.yield = 0.98;
                l.Buffer = Preset<UnityTank>(test, "Process Tank", "Buffer");
                l.Buffer.capacity = 12;
                l.Tee = Preset<UnityFlowSplit>(test, "Splitting Tee", "Tee");
                l.Filler = Preset<UnityFlowFiller>(test, "Rotary Filler", "Filler");
                l.Filler.fillRate = 2; l.Filler.fillQuantity = 1;
                l.Overflow = test.Make<UnityFlowSink>("Overflow");
                l.Overflow.maxRate = 0.4;
                var bottles = test.Make<UnitySource>("Bottles");
                bottles.mode = SourceMode.InterArrival;
                bottles.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 2.2 };
                bottles.createLabels = new List<string> { "capacity = 1" };
                var queue = test.Make<UnityQueue>("Bottle queue");
                queue.capacity = 10;
                l.Packed = test.Make<UnitySink>("Packed");
                l.Supply.nextElements = new List<SElement> { l.Silo };
                l.Silo.nextElements = new List<SElement> { l.Pasteuriser };
                l.Pasteuriser.nextElements = new List<SElement> { l.Buffer };
                l.Buffer.nextElements = new List<SElement> { l.Tee };
                l.Tee.nextElements = new List<SElement> { l.Filler, l.Overflow };
                bottles.nextElements = new List<SElement> { queue };
                queue.nextElements = new List<SElement> { l.Filler };
                l.Filler.nextElements = new List<SElement> { l.Packed };
                var cip = test.Make<UnityDowntime>("CIP");
                cip.kind = UnityDowntime.DowntimeKind.Periodic;
                cip.periodicFirst = 30; cip.periodicPeriod = 40; cip.periodicDuration = 6;
                cip.targets = new List<SElement> { l.Pasteuriser };
                return l;
            }
        }

        [Test, RequiresPack(SimuLeanPacks.Continuous)]
        public void ASceneOfThePresetsRunsAsTheHeadlessModel()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var line = Line.Build(test);

                var sceneClock = new SimClock(21);
                var bound = new List<SElement>();
                SceneModelBuilder.Build(sceneClock, bound, test.Root).StartModel();
                sceneClock.AdvanceClock(150);
                Assert.IsInstanceOf<Tank>(line.Silo.GetElement());
                Assert.AreSame(line.Silo, line.Silo.GetElement().vElement, "the component is the view of its element");
                Assert.AreSame(line.Silo.GetElement(), line.Silo.Flow);

                var clock = new SimClock(21);
                var headless = new HeadlessModelFactory(clock);
                headless.BuildModel(SceneExtractor.Extract(test.Root).Config);
                headless.StartModel();
                clock.AdvanceClock(150);

                Assert.Greater(line.Packed.GetElement().GetStatsInputCount(), 50, "bottles were filled");
                Assert.AreEqual(headless.Find("Packed").GetStatsInputCount(), line.Packed.GetElement().GetStatsInputCount(), "same bottles");
                int compared = 0;
                foreach (var f in new UnityFlowElement[] { line.Supply, line.Silo, line.Pasteuriser, line.Buffer, line.Tee, line.Filler, line.Overflow })
                {
                    var scene = new Dictionary<string, double>();
                    ((FlowElement)f.GetElement()).ReportMetrics((k, v) => scene[k] = v);
                    var head = new Dictionary<string, double>();
                    ((FlowElement)headless.Find(f.name)).ReportMetrics((k, v) => head[k] = v);
                    CollectionAssert.AreEquivalent(head.Keys, scene.Keys, f.name);
                    foreach (var kv in head)
                    {
                        Assert.AreEqual(kv.Value, scene[kv.Key], 1e-9, $"{f.name}/{kv.Key}");
                        compared++;
                    }
                }
                Assert.Greater(compared, 30);
                var silo = new Dictionary<string, double>();
                ((FlowElement)line.Silo.GetElement()).ReportMetrics((k, v) => silo[k] = v);
                Assert.Greater(silo[FlowMetrics.FlowIn], 100, "the silo took the supply");
            }
        }

        [Test, RequiresPack(SimuLeanPacks.Continuous)]
        public void TheLevelTheCarouselAndThePipesShowTheRun()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var line = Line.Build(test);
                var siloView = line.Silo.GetComponent<FlowView>();
                Assert.IsNotNull(siloView, "a flow element has its view");
                var level = Node(line.Silo, FlowView.LevelNode);
                Assert.IsNotNull(level, "the silo model's Level node");
                float restY = level.localScale.y;

                // before a run: the initial level
                siloView.Step(null, double.NaN, 0f);
                Assert.AreEqual(0.5f, siloView.LevelShown, 1e-6f);
                Assert.AreEqual(0.5f * restY, level.localScale.y, 1e-6f);

                var clock = new SimClock(21);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root).StartModel();
                clock.AdvanceClock(17.5);
                var tank = (Tank)line.Silo.Flow;
                siloView.Step(tank, 17.5, 0f);
                Assert.AreEqual(tank.FillAt(17.5), siloView.LevelShown, 1e-6, "the level node shows the tank's fill");
                Assert.AreEqual(FlowView.LevelScale(tank.FillAt(17.5), restY), level.localScale.y, 1e-6f);
                Assert.Greater(Mathf.Abs(siloView.LevelShown - 0.5f), 1e-3f, "it moved");

                // the filler's carousel turns with its fill rate
                var carousel = Node(line.Filler, FlowView.CarouselNode);
                Assert.IsNotNull(carousel, "the filler model's Carousel node");
                var fillerView = line.Filler.GetComponent<FlowView>();
                var filler = line.Filler.Flow;
                Quaternion before = carousel.localRotation;
                fillerView.Step(filler, 17.5, 0.5f);
                Assert.AreEqual(FlowView.CarouselSpeed(filler.InRate, filler.RateLimitNow, fillerView.carouselDegreesPerSecond), fillerView.CarouselSpeedShown, 1e-5f);
                if (filler.InRate > 0) Assert.Greater(Quaternion.Angle(before, carousel.localRotation), 0.01f, "it turned");
                Assert.AreEqual(0f, FlowView.CarouselSpeed(0, 2, 60f));
                Assert.AreEqual(30f, FlowView.CarouselSpeed(1, 2, 60f), 1e-5f);
                Assert.AreEqual(60f, FlowView.CarouselSpeed(5, 2, 60f), 1e-5f, "never faster than at its limit");

                // the silo's pipe: from its outlet to the pasteuriser's inlet, square, with the connection's rate
                var pipes = line.Silo.GetComponent<FlowPipes>();
                Assert.IsNotNull(pipes, "a flow element with outputs draws its pipes");
                line.Pasteuriser.transform.position = new Vector3(8f, 0f, 3f);
                pipes.Rebuild();
                Assert.AreEqual(1, pipes.Runs.Count);
                var run = pipes.Runs[0];
                Assert.AreEqual(Node(line.Silo, FlowPipes.OutletSocket).position, run.Points[0]);
                Assert.AreEqual(Node(line.Pasteuriser, FlowPipes.InletSocket).position, run.Points[run.Points.Count - 1]);
                for (int i = 1; i < run.Points.Count; i++)
                {
                    Vector3 d = run.Points[i] - run.Points[i - 1];
                    int axes = (Mathf.Abs(d.x) > 1e-4f ? 1 : 0) + (Mathf.Abs(d.y) > 1e-4f ? 1 : 0) + (Mathf.Abs(d.z) > 1e-4f ? 1 : 0);
                    Assert.LessOrEqual(axes, 1, $"leg {i} is square");
                }
                pipes.Step(tank, 0.25f);
                var edge = tank.Outputs.Single();
                Assert.AreEqual(edge.Rate, run.Rate, 1e-12, "the pipe shows its connection's rate");
                pipes.Step(null, 0f);
                Assert.AreEqual(0, run.Rate, "no run, no rate");
                Assert.AreEqual(0f, FlowPipes.MarkerSpeed(0, 3, 1f));
                Assert.AreEqual(0.5f, FlowPipes.MarkerSpeed(1.5, 3, 1f), 1e-6f);
            }
        }

        [Test]
        public void TheInspectorShowsTheRatesAndATanksLevel()
        {
            var clock = new SimClock(1);
            var model = new HeadlessModelFactory(clock);
            model.BuildModel(ContinuousReferenceModels.Dairy());
            model.StartModel();
            clock.AdvanceClock(5);
            var rows = UnityFlowElement.KpiRows((FlowElement)model.Find("raw_silo"), 5);
            var labels = rows.Select(r => r.Label).ToList();
            CollectionAssert.IsSubsetOf(new[] { "Rate in", "Rate out", "Level", "Quantity in", "Quantity out" }, labels);
            StringAssert.Contains("of 120000", rows.First(r => r.Label == "Level").Value);
            CollectionAssert.Contains(UnityFlowElement.KpiRows((FlowElement)model.Find("pasteuriser"), 5).Select(r => r.Label).ToList(), "Holds");
        }

        [Test]
        public void TheModuleRegistersAnExtractorForEveryTypeAndAWrapperInTheLibrary()
        {
            var registry = ElementExtractorRegistry.CreateDefault();
            var wrappers = new[] { typeof(UnityFlowSource), typeof(UnityFlowSink), typeof(UnityTank), typeof(UnityFlowStation), typeof(UnityFlowSplit),
                                   typeof(UnityFlowMerge), typeof(UnityDischarge), typeof(UnityFlowBatcher), typeof(UnityFlowFiller) };
            var types = new ContinuousModule().Handlers().Select(h => h.TypeName).ToList();
            CollectionAssert.AreEquivalent(types, wrappers.Select(w => registry.EngineTypeOf(w.Name)).ToList(), "one wrapper per engine type");
            foreach (var w in wrappers)
            {
                Assert.IsTrue(registry.TryGetExtractor(w.Name, out _), w.Name);
                var attr = (SimuLeanElementAttribute)System.Attribute.GetCustomAttribute(w, typeof(SimuLeanElementAttribute));
                Assert.AreEqual(SimuLeanModules.Continuous, attr.Module, w.Name);
            }
            Assert.IsTrue(ExtractorModule.All.Any(m => m is ContinuousExtractorModule), "found by discovery");
        }

        [Test]
        public void TheModuleIsAPackOfTheLibraryWithTheDairyEquipmentAsExamplesNeverFolded()
        {
            var entries = SimuLeanWindow.CollectEntries();
            Assert.IsTrue(SimuLeanPacks.IsModule(SimuLeanPacks.Continuous), "a module pack: it brings element types of its own");
            foreach (string name in new[] { "Flow Source", "Tank", "Flow Station", "Splitting Tee", "Joining Tee", "Bottle Conveyor", "Process Tank", "Process Silo", "Pasteuriser", "Rotary Filler" })
                Assert.AreEqual(SimuLeanPacks.Continuous, Entry(name).Pack, name);
            // each entry under the role it plays in a model, as in any pack
            foreach (var (name, role) in new[] { ("Flow Source", SimuLeanRoles.Arrivals), ("Flow Sink", SimuLeanRoles.Arrivals), ("Tank", SimuLeanRoles.Storage),
                                                 ("Process Silo", SimuLeanRoles.Storage), ("Flow Station", SimuLeanRoles.Stations), ("Flow Filler", SimuLeanRoles.Stations),
                                                 ("Pasteuriser", SimuLeanRoles.Stations), ("Flow Split", SimuLeanRoles.Queues), ("Joining Tee", SimuLeanRoles.Queues),
                                                 ("Bottle Conveyor", SimuLeanRoles.Queues) })
                Assert.AreEqual(role, Entry(name).Role, name);
            foreach (string name in new[] { "Process Tank", "Process Silo", "Pasteuriser", "Rotary Filler" })
                Assert.IsTrue(SimuLeanWindow.IsExample(Entry(name)), $"{name} is an example of the module");
            Assert.IsFalse(SimuLeanWindow.IsExample(Entry("Splitting Tee")), "a pipe tee is a general fitting");
            Assert.IsFalse(SimuLeanWindow.IsExample(Entry("Bottle Conveyor")), "a bottle conveyor is a general piece of a filling line");
            var presets = entries.Where(e => e.MenuPath != null && e.Pack == SimuLeanPacks.Continuous).ToList();
            Assert.AreEqual(7, presets.Count);
            foreach (var p in presets)
            {
                Assert.IsNull(p.VariantOf, $"{p.Name} is not folded under an element's tile");
                StringAssert.DoesNotContain("(", p.Name, "no parameters in a name");
            }
        }

        [Test, RequiresPack(SimuLeanPacks.Continuous)]
        public void TheBottleConveyorIsANarrowBeltWithGuideRailsWhichOtherConveyorsDoNotHave()
        {
            using (var test = new TestScene())
            {
                var go = SimuLeanWindow.Place(Entry("Bottle Conveyor"), Vector3.zero, test.Root.transform);
                var lane = go.GetComponent<UnityLengthLimitedQueue>();
                Assert.IsNotNull(lane, "the conveyor is a Length-Limited Lane");
                Assert.Greater(lane.speed, 0f, "it conveys");
                Assert.AreEqual(ContinuousPresets.BottlePitch, lane.defaultItemLength + lane.gap, 1e-5, "bottles single file");
                var bed = go.GetComponentInChildren<UnityRollerConveyor>();
                Assert.AreEqual(ConveyorSurface.Belt, bed.surface);
                Assert.IsTrue(bed.guideRails, "guides on");
                Assert.Less(bed.width, 0.2f, "a narrow belt");

                int With() => RollerConveyorMesh.TriangleCount(bed.GetComponent<MeshFilter>().sharedMesh);
                int railed = With();
                bed.guideRails = false;
                bed.Rebuild();
                Assert.Greater(railed, With(), "the rails are part of the bed's mesh");
                var plain = new GameObject("Plain");
                plain.transform.SetParent(test.Root.transform, false);
                Assert.IsFalse(plain.AddComponent<UnityRollerConveyor>().guideRails, "other conveyors have none by default");
            }
        }

        [Test, RequiresPack(SimuLeanPacks.Continuous)]
        public void TheDairyLineExampleRunsInTheSceneAsHeadlessAndGivesItsCardsNumbers()
        {
            const double horizon = 480;
            using (var iso = new IsolatedScene(LibraryModels.PacksRoot + SimuLeanPacks.Continuous + "/Scenes/Dairy_Line.unity"))
            {
                // the run's item views are made in the active scene: the example's, closed with it
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(iso.Scene);
                try { RunDairyLine(iso, horizon); }
                finally { if (active.IsValid()) UnityEngine.SceneManagement.SceneManager.SetActiveScene(active); }
            }
        }

        private static void RunDairyLine(IsolatedScene iso, double horizon)
        {
            var sceneClock = new SimClock(1);
            var bound = new List<SElement>();
            SceneModelBuilder.Build(sceneClock, bound, iso.Root).StartModel();
            sceneClock.AdvanceClock(horizon);

            var clock = new SimClock(1);
            var headless = new HeadlessModelFactory(clock);
            headless.BuildModel(SceneExtractor.Extract(iso.Root).Config);
            headless.StartModel();
            clock.AdvanceClock(horizon);

            SElement Scene(string name) => bound.Single(e => e.name == name);
            foreach (string item in new[] { "Milk Tankers", "Reception Bay", "Empty Tankers", "Bottle Infeed", "Filler", "Bottle Conveyor", "Empty Totes",
                                            "Packing Station", "Dispatch" })
            {
                Assert.AreEqual(headless.Find(item).GetStatsInputCount(), Scene(item).GetElement().GetStatsInputCount(), $"{item}: items in");
                Assert.AreEqual(headless.Find(item).GetStatsOutputCount(), Scene(item).GetElement().GetStatsOutputCount(), $"{item}: items out");
            }
            int compared = 0;
            foreach (var f in bound.OfType<UnityFlowElement>())
            {
                var scene = new Dictionary<string, double>();
                ((FlowElement)f.GetElement()).ReportMetrics((k, v) => scene[k] = v);
                var head = new Dictionary<string, double>();
                ((FlowElement)headless.Find(f.name)).ReportMetrics((k, v) => head[k] = v);
                CollectionAssert.AreEquivalent(head.Keys, scene.Keys, f.name);
                foreach (var kv in head)
                {
                    Assert.AreEqual(kv.Value, scene[kv.Key], 1e-9, $"{f.name}/{kv.Key}");
                    compared++;
                }
            }
            Assert.GreaterOrEqual(compared, 30, "five flow elements, every statistic");

            // the card's numbers (seed 1, 480 min)
            Assert.AreEqual(1318, Scene("Dispatch").GetElement().GetStatsInputCount(), "totes of 12 bottles packed");
            Assert.AreEqual(2, Scene("Empty Tankers").GetElement().GetStatsInputCount(), "tankers emptied");
            var buffer = new Dictionary<string, double>();
            ((FlowElement)Scene("Buffer Tank").GetElement()).ReportMetrics((k, v) => buffer[k] = v);
            Assert.AreEqual(2000, buffer[FlowMetrics.LevelMax], 1e-6, "the level band's top: the pasteuriser is slowed there");
            var filler = new Dictionary<string, double>();
            ((FlowElement)Scene("Filler").GetElement()).ReportMetrics((k, v) => filler[k] = v);
            Assert.AreEqual(15840, filler[FlowMetrics.FlowIn], 1, "litres filled: one litre a bottle");
        }
    }
}
