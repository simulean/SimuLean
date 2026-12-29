using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using SimuLean.Signals;
using SimuLean.Unity.Editor.Airport;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Airport pack: its presets (<see cref="AirportPresets"/>) are in the pack with their own description and place an
    /// element that fits its model — the machine's lane is its belt, a desk serves one party in its mean time — and does what it
    /// says: a full carousel still turns, a bag cleared in time never reaches the next check —, and every
    /// model of the pack is imported as its spec (<c>Tools/Blender/specs</c>) says: size, sockets, triangles and renderers of
    /// each level, one material with its maps.
    /// </summary>
    public class AirportPresetsTests : SceneTestFixture
    {
        // a station's model child is named Model: the root needs another name to be found by it
        protected override string RootName => "AirportModel";

        private static readonly string[] Presets = { "Check-In Desk", "Baggage Screening Machine", "Baggage Tractors", "Baggage Trains",
                                                    "Make-Up Carousel", "Two-Level Screening" };

        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name && e.Pack == SimuLeanPacks.Airport)
            ?? throw new AssertionException($"No Airport entry '{name}'.");

        private GameObject Place(string name)
        {
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero, Test.Root.transform);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        private static Vector3 At(GameObject root, string node)
        {
            var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == node);
            Assert.IsNotNull(t, $"{root.name} has a node {node}");
            return root.transform.InverseTransformPoint(t.position);
        }

        [Test]
        public void EveryPresetIsInTheAirportPackWithItsOwnDescription()
        {
            CollectionAssert.DoesNotContain(SimuLeanPacks.DefaultShown, SimuLeanPacks.Airport, "a sector pack: shown on demand");
            foreach (var name in Presets)
            {
                var e = Entry(name);
                Assert.IsFalse(e.Visual, $"{name}: it simulates");
                StringAssert.DoesNotStartWith("Creates a ready", e.Description, $"{name}: its own one-line description");
                Assert.Less(e.Description.Length, 240, $"{name}: one line");
            }
        }

        [Test]
        public void ACheckInDeskServesOnePartyInItsMeanTime()
        {
            var desk = Place("Check-In Desk").GetComponent<UnityMultiServer>();
            Assert.AreEqual(1, desk.capacity);
            var t = desk.delayStrategy;
            Assert.AreEqual(RandomProcessType.LogNormal, t.strategyType);
            double mean = System.Math.Exp(t.logNormalMu + t.logNormalSigma * t.logNormalSigma / 2);
            double sd = mean * System.Math.Sqrt(System.Math.Exp(t.logNormalSigma * t.logNormalSigma) - 1);
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1;
            Assert.AreEqual(AirportPresets.DeskTimeMean, mean * unit, 1e-3);
            Assert.AreEqual(AirportPresets.DeskTimeSd, sd * unit, 1e-3);
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheScreeningMachinesLaneIsItsModelsBelt()
        {
            var go = Place("Baggage Screening Machine");
            var lane = go.GetComponent<UnityLengthLimitedQueue>();
            Vector3 entry = At(go, "Way_In"), exit = At(go, "Way_Out"), end = go.transform.InverseTransformPoint(lane.laneOrigin.position);
            Assert.AreEqual(exit.x, end.x, 5e-3f, "the lane ends at the belt's exit");
            Assert.AreEqual(exit.x - entry.x, lane.laneLengths.Single(), 5e-3f, "and is as long as the belt");
            Assert.AreEqual(exit.y, lane.itemHeight, 5e-3f, "its bags on the belt");
            Assert.AreEqual(AirportPresets.ScreenerPitch, lane.entryPitch, "a bag every pitch");
            Assert.IsNotEmpty(SceneExtractor.Extract(Test.Root).Config.Elements, "it extracts");
        }

        /// <summary>With bags always waiting, the machine passes one per pitch: 3 600 × 0.30 / 1.60 = 675 an hour, less the few
        /// still on its belt.</summary>
        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void AScreeningMachineWithBagsWaitingPassesOnePerPitch()
        {
            var machine = Place("Baggage Screening Machine").GetComponent<UnityLengthLimitedQueue>();
            T Add<T>(string name) where T : SElement
            {
                var go = new GameObject(name);
                go.transform.SetParent(Test.Root.transform, false);
                return LibraryPresets.AddElement<T>(go);
            }
            var bags = Add<UnitySource>("ScBags");
            bags.mode = SourceMode.InterArrival;
            bags.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = AirportPresets.ScreenerSpeed / machine.speed };
            var sink = Add<UnitySink>("ScOut");
            bags.nextElements = new List<SElement> { machine };
            machine.nextElements = new List<SElement> { sink };
            double hour = 3600 * AirportPresets.ScreenerSpeed / machine.speed;
            var run = JObject.FromObject(SimuLeanCommands.RunHeadless(hour, 1, 1, "", "out=ScOut.input", Test.Root.name, "metrics"));
            double passed = (double)run["scenarios"][0]["metrics"]["out"]["mean"];
            double onBelt = AirportPresets.ScreenerLength / AirportPresets.ScreenerPitch;
            Assert.AreEqual(675 - onBelt, passed, 2, run.ToString());
            Assert.IsEmpty(run["warnings"] ?? new JArray(), "the preset runs as placed, with nothing to correct: " + run["warnings"]);
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheScreeningMachinesReactionsNameLampsOfItsModelAndOnlyChangeTheView()
        {
            var go = Place("Baggage Screening Machine");
            Transform Lamp(string part) => ModelParts.Find(go.GetComponent<StationModel>().Instance, new List<string> { part }).First();
            Assert.IsFalse(Lamp(AirportPresets.LampAlarm).gameObject.activeSelf, "no alarm before the first bag");
            Assert.IsTrue(Lamp(AirportPresets.LampClear).gameObject.activeSelf);
            var actions = go.GetComponentsInChildren<UnityReaction>().SelectMany(r => r.actions).ToList();
            Assert.IsNotEmpty(actions);
            foreach (var a in actions)
            {
                Assert.IsTrue(a.kind == ReactionActionKind.ShowPart || a.kind == ReactionActionKind.HidePart, $"{a.kind}: view only");
                Assert.IsNotEmpty(ModelParts.Find(go.GetComponent<StationModel>().Instance, new List<string> { a.part }), $"the model has a part {a.part}");
            }
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheTractorsAreTheAirportsAndRideOnTheGround()
        {
            var team = Place("Baggage Tractors").GetComponent<UnityResourceTeam>();
            Assert.AreEqual(LibraryModels.Load(AirportPresets.TractorModel), team.memberPrefab);
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void ATrainHasAPlaceForALoadOnEachCartAndHitchesToBend()
        {
            var team = Place("Baggage Trains").GetComponent<UnityResourceTeam>();
            Assert.AreEqual(LibraryModels.Load(AirportPresets.TrainModel), team.memberPrefab);
            Assert.AreEqual(AirportPresets.TrainCarts, team.capacity);
            var places = MilkRunTrainView.CargoPlaces(team.memberPrefab.transform);
            Assert.AreEqual(AirportPresets.TrainCarts, places.Count, "a place on each cart");
            var parts = team.memberPrefab.GetComponentsInChildren<Transform>(true);
            Assert.AreEqual(AirportPresets.TrainCarts, parts.Count(t => t.name == "Hitch_Front"), "each cart is pulled");
            Assert.IsFalse(parts.Any(t => t.name.StartsWith("Fill_") && t.gameObject.activeInHierarchy), "the carts are empty");
            var box = ModelCheck.BoundsIn(team.memberPrefab.GetComponentsInChildren<Renderer>().ToList(), Matrix4x4.identity).Value;
            Assert.AreEqual(AirportPresets.TrainLength, box.size.z, 0.1f, "as long as the guides say a network must keep clear");
        }

        private T Add<T>(string name) where T : SElement
        {
            var go = new GameObject(name);
            go.transform.SetParent(Test.Root.transform, false);
            return LibraryPresets.AddElement<T>(go);
        }

        private UnitySource Bags(double everySeconds, params string[] labels)
        {
            var bags = Add<UnitySource>("PrBags");
            bags.mode = SourceMode.InterArrival;
            bags.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = everySeconds / UnitSeconds };
            bags.createLabels = labels.ToList();
            return bags;
        }

        private static double UnitSeconds
        {
            get
            {
                var clock = UnityCompat.FindAny<UnitySimClock>();
                return clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1;
            }
        }

        private JObject Run(double seconds, string metrics, string told = null)
        {
            var run = JObject.FromObject(SimuLeanCommands.RunHeadless(seconds / UnitSeconds, 1, 1, "", metrics, Test.Root.name, "metrics"));
            var warnings = (run["warnings"] ?? new JArray()).Select(w => (string)w).ToList();
            Assert.IsTrue(told == null ? warnings.Count == 0 : warnings.Count == 1 && warnings[0].Contains(told), "the preset runs with nothing else to correct: " + run["warnings"]);
            return (JObject)run["scenarios"][0]["metrics"];
        }

        private static T Part<T>(GameObject preset, string name) where T : SElement
            => preset.GetComponentsInChildren<T>().Single(e => e.name == preset.name + " " + name);

        [Test]
        public void ACarouselThatNobodyEmptiesKeepsTurningAndGivesEachBagToItsPoint()
        {
            var go = Place("Make-Up Carousel");
            var sorter = Part<UnityCrossBeltSorter>(go, "Loop");
            Assert.AreEqual(AirportPresets.CarouselPlaces, sorter.Spec().RingLength / sorter.Spec().CarrierPitch, 1e-3, "whole plates close the loop");
            // nobody at the far point; bags for it fill the carousel while the near point goes on taking its own
            const string FarIsFull = "'PrFar' is full";
            var bags = Bags(8, "side = rand() < 0.2 ? 0 : 1");
            var closed = Add<UnityQueue>("PrFar");
            closed.capacity = 1;
            var taken = Add<UnitySink>("PrNear");
            taken.tallies = new List<string> { "other = item.side == 0 ? 1 : 0" };
            sorter.nextElements = new List<SElement> { closed, taken };
            bags.nextElements = new List<SElement> { Part<UnityLengthLimitedQueue>(go, "Slide") };
            var first = Run(600, "near=PrNear.input;other=PrNear.tally:other:mean", FarIsFull);
            Assert.Greater((double)first["near"]["mean"], 40, "the near point is served");
            Assert.AreEqual(0, (double)first["other"]["mean"], "with its own bags only");
            var late = Run(7200, "near=PrNear.input;far=PrFar.input;loop=" + sorter.PartNames().First() + ".input", FarIsFull);
            Assert.AreEqual(1, (double)late["far"]["mean"], "the far point took what it has room for");
            Assert.Greater((double)late["loop"]["mean"], 2000, $"it still turns with its {AirportPresets.CarouselFull} bags");
        }

        /// <summary>Every bag comes out, once; the next check gets the bags not cleared (four in ten of the marked ones) and the few whose
        /// review ended too late.</summary>
        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void ABagClearedWhileItTravelsGoesBackToTheLineAndTheRestToTheNextCheck()
        {
            var go = Place("Two-Level Screening");
            var bags = Bags(6);
            var clear = Add<UnitySink>("PrClear");
            var next = Add<UnitySink>("PrNext");
            clear.tallies = new List<string> { "wrong = item.alarm == 1 && item.cleared != 1 ? 1 : 0" };
            next.tallies = new List<string> { "wrong = item.alarm != 1 || item.cleared == 1 ? 1 : 0", "right = item.ok" };
            bags.nextElements = new List<SElement> { Part<UnityLengthLimitedQueue>(go, "Machine") };
            Part<UnityLengthLimitedQueue>(go, "Clear Bags").nextElements.Add(clear);
            Part<UnityLengthLimitedQueue>(go, "To Next Check").nextElements.Add(next);
            var m = Run(6 * 5000, "in=PrBags.output;clear=PrClear.input;next=PrNext.input;w1=PrClear.tally:wrong:mean;w2=PrNext.tally:wrong:mean;" +
                                  $"seen={go.name} Images Reviewed.input;dropped={go.name} Images Dropped.input");
            double V(string k) => (double)m[k]["mean"];
            Assert.AreEqual(V("in"), V("clear") + V("next"), 25, "no bag stays behind nor comes out twice: " + m);
            Assert.AreEqual(0, V("w1"), "no marked bag gets through without a clearance");
            Assert.AreEqual(0, V("w2"), "and no cleared one is checked again");
            double marked = V("seen") + V("dropped");
            Assert.AreEqual(0.2, marked / V("in"), 0.02, "an image of each marked bag");
            Assert.AreEqual(0.41, V("next") / marked, 0.05, "the ones not cleared, and those cleared too late");
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TwoScreeningLinesOfOneNameDoNotClearEachOthersBags()
        {
            // both show a bag at the same moments, so only the message tells one line's clearances from the other's
            string Message(GameObject line) => line.GetComponentsInChildren<UnityReaction>().SelectMany(r => r.actions).Where(a => a.message != "")
                                                   .Select(a => a.message).Distinct().Single();
            GameObject one = AirportPresets.TwoLevelScreening(new UnityEditor.MenuCommand(Test.Root), "PrLine"),
                       other = AirportPresets.TwoLevelScreening(new UnityEditor.MenuCommand(Test.Root), "PrLine");
            Assert.AreNotEqual(Message(one), Message(other));
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheCasesOfATravellerStandOnTheFloorBesideThem()
        {
            string path = AssetDatabase.FindAssets("Traveller t:Prefab").Select(AssetDatabase.GUIDToAssetPath).Single(p => Path.GetFileName(p) == "Traveller.prefab");
            var traveller = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            var cases = new[] { "Large", "Cabin" }.Select(s => Object.Instantiate(LibraryModels.Load($"Suitcases/Suitcase_{s}_Upright.fbx"))).ToList();
            try
            {
                UnityCombiner.LayOnLoad(traveller, cases, cases.Select(ItemVisuals.SizeOf).ToList(), true);
                foreach (var one in cases)
                {
                    Assert.IsTrue(ItemVisuals.Bounds(one, out var box));
                    Assert.AreEqual(0f, box.min.y, 0.02f, one.name + ": on the floor");
                    Assert.Greater(box.min.x, 0.2f, one.name + ": clear of the traveller");
                }
            }
            finally { Object.DestroyImmediate(traveller); foreach (var c in cases) if (c != null) Object.DestroyImmediate(c); }
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [TestCase("AircraftDoubleDeck/AircraftDoubleDeck.fbx")]
        [TestCase("AircraftSingleAisle/AircraftSingleAisle.fbx")]
        [TestCase("BaggageScreener/BaggageScreener.fbx")]
        [TestCase("BaggageTrain/BaggageCart.fbx")]
        [TestCase("BaggageTrain/BaggageTractor.fbx")]
        [TestCase("CheckInDesk/CheckInDesk.fbx")]
        [TestCase("Suitcases/Suitcase_Cabin.fbx")]
        [TestCase("Suitcases/Suitcase_Holdall.fbx")]
        [TestCase("Suitcases/Suitcase_Large.fbx")]
        [TestCase("Suitcases/Suitcase_Medium.fbx")]
        [TestCase("Suitcases/Suitcase_Cabin_Upright.fbx")]
        [TestCase("Suitcases/Suitcase_Large_Upright.fbx")]
        [TestCase("Suitcases/Suitcase_Medium_Upright.fbx")]
        public void AModelIsImportedAsItsSpecSays(string id)
        {
            string name = Path.GetFileNameWithoutExtension(id);
            var spec = JObject.Parse(File.ReadAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Tools", "Blender", "specs", name + ".json")));
            var model = LibraryModels.Load(id);
            Assert.IsNotNull(model, id);

            var lods = model.GetComponent<LODGroup>()?.GetLODs();
            Assert.AreEqual(3, lods?.Length ?? 0, "one LODGroup of three levels on the root");
            // a cart's load is switched by its own parts and has a budget of its own
            bool IsLoad(Renderer r) => r.name.StartsWith("Fill_");
            var level0 = lods[0].renderers.Where(r => !IsLoad(r)).ToList();
            var box = ModelCheck.BoundsIn(level0, Matrix4x4.identity).Value;
            float tolerance = (float?)spec["size_tolerance"] ?? 0.03f;
            for (int axis = 0; axis < 3; axis++)
            {
                float want = (float)spec["size"][axis];
                Assert.AreEqual(want, box.size[axis], want * tolerance + 2e-3f, $"{name}: size along {"xyz"[axis]}");
            }
            Assert.AreEqual((float?)spec["base"] ?? 0f, box.min.y, 3e-3f, $"{name}: it stands on the floor");

            float near = ((float?)spec["socket_tolerance"] ?? 0.002f) + 2e-3f;
            foreach (var s in ((JObject)spec["sockets"]).Properties())
                Assert.Less(Vector3.Distance(new Vector3((float)s.Value[0], (float)s.Value[1], (float)s.Value[2]), At(model, s.Name)), near * 1.8f, $"{name}: {s.Name}");

            for (int k = 0; k < 3; k++)
            {
                var rs = lods[k].renderers.Where(r => !IsLoad(r)).ToList();
                int tris = rs.Sum(r => (int)(Mesh(r).GetIndexCount(0) / 3));
                Assert.LessOrEqual(tris, (int)spec["budget"]["tris"][k], $"{name}: triangles of LOD{k}");
                Assert.LessOrEqual(rs.Count, (int)spec["budget"]["renderers"][k], $"{name}: renderers of LOD{k}");
            }

            var material = model.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Distinct().Single();
            foreach (var map in new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap" })
                Assert.IsNotNull(material.GetTexture(map), $"{material.name}: {map}");
        }

        private static Mesh Mesh(Renderer r) => r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
    }
}
