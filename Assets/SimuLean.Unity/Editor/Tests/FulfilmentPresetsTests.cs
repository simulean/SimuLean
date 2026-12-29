using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Unity.Editor.Intralogistics;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Intralogistics pack's fulfilment-centre presets (<see cref="FulfilmentPresets"/>): each is in the pack with its own
    /// description, is placed by the commands, validates and runs headless, every key it sets is decided for the optimiser,
    /// and the pieces whose behaviour is their point do it: the spur takes the totes that name it, the shuttle aisle stores
    /// totes on their levels and sends a called one out, the sorter sends parcels down their route's chute, the dock
    /// dispatches the cages released at the cut-off, the waves release their batches and orders on the hour.
    /// </summary>
    public class FulfilmentPresetsTests : SceneTestFixture
    {
        private const string Root = "FulfilmentModel";
        protected override string RootName => Root;

        private static readonly string[] Presets =
        {
            "Shuttle AS-RS Aisle", "Tote Spur Module", "Tote Picking Station", "Put Wall + Packing Benches", "Single Bench", "Decant Station",
            "Cross-Belt Sorter", "Dispatch Dock", "Fulfilment Waves",
        };

        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name && e.Pack == SimuLeanPacks.Intralogistics)
            ?? throw new AssertionException($"No Intralogistics entry '{name}'.");

        private GameObject Place(string name)
        {
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero, Test.Root.transform);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        private static JObject J(object answer) => (JObject)(answer is System.Threading.Tasks.Task<object> t ? t.Result : answer);

        private static T Named<T>(GameObject root, string suffix) where T : Component =>
            root.GetComponentsInChildren<T>(true).SingleOrDefault(c => c.name.EndsWith(suffix))
            ?? throw new AssertionException($"No {typeof(T).Name} '…{suffix}' in {root.name}.");

        // a source of `count` items at time 0 with the labels given, into `target`
        private UnitySource Feed(string name, SElement target, int count, params string[] labels)
        {
            var src = Test.Make<UnitySource>(name);
            var table = new GameObject(name + " table").AddComponent<UnityDataTable>();
            table.transform.SetParent(src.transform, false);
            table.source = DataSourceKind.Inline;
            table.Rows = new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { name }, ["Q"] = new List<string> { count.ToString() },
            };
            src.mode = SourceMode.Schedule;
            src.dataTable = table;
            src.createLabels = labels.ToList();
            src.nextElements.Add(target);
            return src;
        }

        private UnitySink SinkAfter(string name, params SElement[] from)
        {
            var sink = Test.Make<UnitySink>(name);
            foreach (var e in from) e.nextElements.Add(sink);
            return sink;
        }

        private HeadlessModelFactory Run(double horizon)
        {
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            cfg.UseFixedSeed = true;
            var clock = new SimClock(3);
            var model = new HeadlessModelFactory(clock, enableLogging: false);
            model.BuildModel(cfg);
            model.StartModel();
            clock.AdvanceClock(horizon);
            return model;
        }

        private static double Input(HeadlessModelFactory model, SElement e) =>
            model.GetElement(SceneExtractor.ElementId(e)).GetStatsInputCount();

        [Test]
        public void EveryPresetIsInTheIntralogisticsPackWithItsOwnDescription()
        {
            foreach (var name in Presets)
            {
                var e = Entry(name);
                Assert.AreEqual("Presets", e.Group, name);
                Assert.AreEqual(SimuLeanPacks.Intralogistics, e.Pack, $"{name}: drawn in the pack's block");
                Assert.IsNull(e.VariantOf, $"{name}: a group of elements, folded under none");
                Assert.IsFalse(e.Visual, $"{name}: it simulates");
                StringAssert.DoesNotStartWith("Creates a ready", e.Description, $"{name}: its own one-line description");
                Assert.Less(e.Description.Length, 240, $"{name}: one line");
            }
            var types = JObject.FromObject(SimuLeanCommands.Types(pack: SimuLeanPacks.Intralogistics))["types"];
            foreach (var name in Presets)
                Assert.IsTrue(types.Any(t => (string)t["name"] == name), $"simulean_types pack=Intralogistics lists {name}");
        }

        [Test]
        public void ThePresetsArePlacedByTheCommands()
        {
            foreach (var name in Presets)
            {
                var answer = J(SimuLeanCommands.AddElement(name, "", 0, 0, 0, Root));
                Assert.IsFalse(answer["errors"] is JArray errors && errors.Count > 0, $"{name}: {answer}");
            }
        }

        [Test]
        public void EveryKeyThePresetsSetIsDecided()
        {
            foreach (var name in Presets) Place(name);
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var undecided = ModelParameterCatalog.Undecided(cfg);
            Assert.IsEmpty(undecided, "keys no schema decides: " + string.Join(", ", undecided));
        }

        [Test]
        public void EveryPresetsNamesAreItsOwnTwice()
        {
            foreach (var name in Presets) { Place(name); Place(name); }
            var names = Test.Root.GetComponentsInChildren<SElement>(true).Select(e => e.name)
                .Concat(Test.Root.GetComponentsInChildren<UnityTransportNode>(true).Select(n => n.name))
                .Concat(Test.Root.GetComponentsInChildren<UnityResourceTeam>(true).Select(t => t.TeamName))
                .Concat(Test.Root.GetComponentsInChildren<UnitySimList>(true).Select(l => l.ListName)).ToList();
            var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.IsEmpty(twice, "names used twice (expressions and lookups go by name): " + string.Join(", ", twice));
        }

        [TestCaseSource(nameof(Presets))]
        public void ThePresetValidatesAndRunsHeadless(string name)
        {
            Place(name);
            var check = J(SimuLeanCommands.Validate(root: Root));
            Assert.IsTrue((bool)check["ok"], check.ToString());
            Assert.DoesNotThrow(() => Run(1800));
        }

        [Test]
        public void TheSpurModuleDivertsTheTotesThatNameItsSpurAndMergesTheOthersBack()
        {
            var root = Place("Tote Spur Module");
            var laneIn = Named<UnityLengthLimitedQueue>(root, " Lane In");
            var spurIn = Named<UnityLengthLimitedQueue>(root, " Spur In");
            var spurOut = Named<UnityLengthLimitedQueue>(root, " Spur Out");
            var laneOut = Named<UnityLengthLimitedQueue>(root, " Lane Out");
            var divert = Named<UnityTransfer>(root, " Divert");
            StringAssert.Contains($"'{spurIn.name}'", divert.outputStrategy.routingExpression, "routed by the spur's own name");
            Assert.AreEqual(2, root.GetComponentsInChildren<UnityTransfer>().Length, "a divert and a merge Transfer");
            var toSpur = Feed("ToSpur", laneIn, 5, $"dest = '{spurIn.name}'");
            var passing = Feed("Passing", laneIn, 5, "dest = 'elsewhere'");
            var back = Feed("Back", spurOut, 3);
            var station = SinkAfter("Station", spurIn);
            var onward = SinkAfter("Onward", laneOut);
            var model = Run(900);
            Assert.AreEqual(5, Input(model, station), "the totes for the spur went down it");
            Assert.AreEqual(5 + 3, Input(model, onward), "the others passed, and the spur's totes merged back");
        }

        [Test]
        public void TheSpurModulesLanesAndTransfersMeetWithNoConveyorWarning()
        {
            var root = Place("Tote Spur Module");
            var warnings = ConveyorLayout.Check(ConveyorLayout.Bodies(root)).Where(p => p.Warning).Select(p => p.ToString()).ToList();
            Assert.IsEmpty(warnings, string.Join("\n", warnings));
        }

        [Test]
        public void TheShuttleAisleStoresTotesOnTheirLevelsAndSendsACalledOneOut()
        {
            var root = FulfilmentPresets.ShuttleAsrsAisle(null, "Aisle", 2, 8);
            root.transform.SetParent(Test.Root.transform, false);
            var store = root.GetComponentInChildren<UnityStorageSystem>();
            Assert.AreEqual(2, root.GetComponentInChildren<UnityResourceTeam>().members.Count, "a shuttle per level");
            var lifts = root.GetComponentsInChildren<UnityResourceTeam>().Where(t => t.oneDrop).ToList();
            Assert.AreEqual(2, lifts.Count, "an in-lift and an out-lift");
            foreach (var lift in lifts)
            {
                Assert.AreEqual(2, lift.capacity, lift.name);
                Assert.AreEqual("Carriage", lift.members.Single().view?.name, $"{lift.name}: it moves the carriage of its model");
                Assert.AreEqual(lift.members[0].view.position.y, lift.homeNode.transform.position.y, 0.01f, $"{lift.name}: at rest at its I/O");
            }
            var inSpur = Named<UnityQueue>(root, " In Spur");
            var outSpur = Named<UnityQueue>(root, " Out Spur");
            Feed("Totes", inSpur, 4);
            var picker = Test.Make<UnityQueue>("Picker");
            picker.capacity = 1;
            picker.receiveFrom = SElement.ReceiveMode.List;
            picker.pullFromList = root.GetComponentInChildren<UnitySimList>();
            picker.pullsInTransit = 1;
            outSpur.nextElements.Add(picker);

            var model = Run(1800);
            Assert.AreEqual(4, Input(model, store), "every tote went up its lift into the racks");
            Assert.AreEqual(1, Input(model, picker), "the called tote came out through a level's out-buffer, the out-lift and the spur");
            var stored = ((SimuLean.Storage.StorageSystem)model.GetElement(SceneExtractor.ElementId(store))).StoredItems.Count();
            Assert.AreEqual(3, stored, "the others stay stored");
        }

        [Test]
        public void TheSorterSendsEachParcelDownItsRoutesChute()
        {
            var root = Place("Cross-Belt Sorter");
            var sorter = root.GetComponentInChildren<UnityCrossBeltSorter>();
            Assert.AreEqual(2 * FulfilmentPresets.ChutesPerStraight, sorter.Spec().Chutes.Count);
            Assert.AreEqual(FulfilmentPresets.SorterLoop, sorter.Spec().RingLength, 1e-3, "the loop");
            Assert.AreEqual(FulfilmentPresets.CarrierPitch, sorter.Spec().CarrierPitch, 1e-3, "whole carriers close it at the pitch");
            Feed("Parcels", Named<UnityLengthLimitedQueue>(root, " Infeed"), 12, "route = 5");
            var cage = SinkAfter("Cage 5");
            for (int k = 1; k < 5; k++) sorter.nextElements.Add(null);
            sorter.nextElements.Add(cage);
            var reject = SinkAfter("Rejected");
            sorter.rejectTo = reject;
            var model = Run(600);
            Assert.AreEqual(12, Input(model, cage), "every parcel down chute 5");
            Assert.AreEqual(0, Input(model, reject), "none rejected");
        }

        [Test]
        public void TheDockDispatchesTheCagesReleasedAtTheCutOff()
        {
            var root = Place("Dispatch Dock");
            var cages = root.GetComponentInChildren<UnityStacker>();
            Assert.AreEqual(FulfilmentPresets.Routes, cages.positionCount, "a roll cage per route");
            var staging = root.GetComponentInChildren<UnityLengthLimitedQueue>();
            Assert.IsTrue(staging.slotLane);
            Assert.AreEqual(FulfilmentPresets.StagingLanes * FulfilmentPresets.StagingSlots, staging.slotNodes.Count, "a point per slot");
            Feed("Parcels A", cages, 10, "route = 1");
            Feed("Parcels B", cages, 10, "route = 2");
            var departed = Named<UnitySink>(root, " Departed");
            var trailer = Named<UnityQueue>(root, " Trailer");
            var model = Run(FulfilmentPresets.Departures[0] + 600);
            Assert.AreEqual(2, Input(model, trailer), "the two routes' cages loaded after the cut-off");
            Assert.AreEqual(2, Input(model, departed), "and left with the trailer at the departure");
        }

        [Test]
        public void TheWavesReleaseTheirWorkOnTheHour()
        {
            var root = Place("Fulfilment Waves");
            var queues = root.GetComponentsInChildren<UnityQueue>();
            var batches = queues.Single(q => q.name.EndsWith("Batches Waiting"));
            var multi = queues.Single(q => q.name.EndsWith("Multi-Line Orders Waiting"));
            var single = queues.Single(q => q.name.EndsWith("Single-Line Orders Waiting"));
            var model = Run((FulfilmentPresets.FirstWave + 1.5) * 3600);
            Assert.AreEqual(2 * 2 * FulfilmentPresets.BatchesPerSide, Input(model, batches), "two waves of batches for both sides");
            Assert.AreEqual(2 * FulfilmentPresets.Routes * FulfilmentPresets.MultiPerRoute, Input(model, multi));
            Assert.AreEqual(2 * FulfilmentPresets.Routes * FulfilmentPresets.SinglePerRoute, Input(model, single));
        }
    }
}
