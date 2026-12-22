using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Dressing the scene by kits (<c>simulean_place_model action=dress</c>): the floor fitted to the model plus a margin,
    /// a hall round it with doors at the source and the exit, columns under a crane runway that has none, the packs'
    /// decoration by role, the generated objects kept when the plan is the same, following a re-layout, cleared without
    /// touching what was placed by hand, a preview that changes nothing and one undo step. Each test builds its model in a
    /// scene of its own, far from the origin, on a floor of its own; nothing is saved.
    /// </summary>
    public class AgentDressTests : SceneTestFixture
    {
        private const string Root = "DressModel";
        protected override string RootName => Root;

        private static readonly Vector3 Away = new Vector3(6000f, 0f, -6000f);

        private static JObject J(object answer) => (JObject)answer;
        private static string F(float v) => v.ToString(CultureInfo.InvariantCulture);
        private static GameObject Go(string name) => GameObject.Find(name);

        private static string Add(string type, string name, float dx, float dz = 0f)
            => $@"{{""op"": ""add"", ""type"": ""{type}"", ""name"": ""{name}"", ""x"": {F(Away.x + dx)}, ""z"": {F(Away.z + dz)}, ""parent"": ""{Root}""}}";

        private static string Connect(string from, string to) => $@"{{""op"": ""connect"", ""from"": ""{from}"", ""to"": ""{to}""}}";

        private static void Build(params string[] ops) => SimuLeanCommands.Apply("[" + string.Join(",", ops) + "]");

        private static JObject Dress(string kits = "", string margin = "", string height = "", string objects = "", bool clear = false,
                                     bool preview = false, string detail = "", string hall = "", string origin = "", string doors = "")
            => J(SimuLeanCommands.PlaceModel(action: "dress", kits: kits, margin: margin, height: height, objects: objects, clear: clear,
                                             preview: preview, detail: detail, hall: hall, origin: origin, doors: doors));

        private SimuLeanFloor Floor()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Test Floor";
            floor.transform.SetParent(Test.Root.transform, false);
            floor.transform.position = Away;
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            return floor.AddComponent<SimuLeanFloor>();
        }

        /// <summary>Source → Queue → Server → Sink laid out along +X from <see cref="Away"/>.</summary>
        private static void Line(string p)
        {
            Build(Add("UnitySource", p + "Src", 10, 7), Add("UnityQueue", p + "Buf", -6, 3), Add("UnityMultiServer", p + "Srv", 4, -9),
                  Add("UnitySink", p + "Sink", -12, -4), Connect(p + "Src", p + "Buf"), Connect(p + "Buf", p + "Srv"), Connect(p + "Srv", p + "Sink"));
            SimuLeanEditCommands.Move(action: "arrange", origin: $"{F(Away.x)},{F(Away.z)}");
        }

        private static Bounds ModelBox(params string[] names)
        {
            Bounds? all = null;
            foreach (var n in names)
            {
                var b = ModelLayout.BoundsOf(Go(n)).Value;
                if (all == null) all = b; else { var x = all.Value; x.Encapsulate(b); all = x; }
            }
            return all.Value;
        }

        private static Transform DressingRoot()
            => UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                   .Select(g => g.GetComponent<SimuLeanDressing>()).FirstOrDefault(m => m != null && m.kit == "")?.transform;

        private static List<SimuLeanDressing> Made(string kit = null)
        {
            var root = DressingRoot();
            return root == null ? new List<SimuLeanDressing>()
                 : root.GetComponentsInChildren<SimuLeanDressing>(true).Where(m => m.kit != "" && m.key != SceneDress.GroupKey && (kit == null || m.kit == kit)).ToList();
        }

        private static List<LayoutCheck.Problem> Problems(params LayoutCheck.ProblemKind[] kinds)
            => LayoutCheck.Check(LayoutCheck.Of()).Where(p => kinds.Contains(p.Kind)).ToList();

        private static void ClearDirt(UnityEngine.SceneManagement.Scene scene)
        {
            var clear = typeof(UnityEditor.SceneManagement.EditorSceneManager).GetMethod("ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.IsNotNull(clear, "the editor's scene-dirtiness reset");
            clear.Invoke(null, new object[] { scene });
        }

        // ── the floor ────────────────────────────────────────────────────────

        [Test]
        public void TheFloorFitsTheModelPlusTheMargin()
        {
            var floor = Floor();
            Line("F");
            int floors = UnityCompat.FindAll<SimuLeanFloor>().Count(f => f.gameObject.scene == Test.Scene);
            var answer = Dress("floor", margin: "4");
            var box = ModelBox("FSrc", "FBuf", "FSrv", "FSink");
            var (size, centre) = SceneFloor.Extent(floor);
            Vector2 min = centre - size * 0.5f, max = centre + size * 0.5f;
            Assert.LessOrEqual(min.x, box.min.x - 4f + 0.01f, "4 m before the model along X: " + answer);
            Assert.LessOrEqual(min.y, box.min.z - 4f + 0.01f, "and along Z");
            Assert.GreaterOrEqual(max.x, box.max.x + 4f - 0.01f);
            Assert.GreaterOrEqual(max.y, box.max.z + 4f - 0.01f);
            Assert.LessOrEqual(size.x, Mathf.Max(SceneFloor.MinSize, box.size.x + 8f) + floor.gridCell + 0.01f, "no bigger than the model and margin, on whole cells");
            Assert.LessOrEqual(size.y, Mathf.Max(SceneFloor.MinSize, box.size.z + 8f) + floor.gridCell + 0.01f);
            Assert.AreEqual(floors, UnityCompat.FindAll<SimuLeanFloor>().Count(f => f.gameObject.scene == Test.Scene), "the scene's floor resized, not a second one");
            StringAssert.Contains("was 200 × 200 m", (string)answer["kits"]["floor"]);
        }

        // ── the building ─────────────────────────────────────────────────────

        [Test]
        public void AHallEnclosesTheModelWithDoorsAtTheSourceAndTheExit()
        {
            Floor();
            Line("B");
            var answer = Dress("floor,building");
            var walls = Made("building").SelectMany(m => m.GetComponentsInChildren<UnityModularWall>()).ToList();
            Assert.AreEqual(4, walls.Count, answer.ToString());
            Assert.AreEqual(2, walls.Sum(w => w.openings.Count), "a door for the source and one for the exit");
            Assert.AreEqual(1, walls.Single(w => w.name == "Wall_West").openings.Count, "the source's door in the wall upstream");
            Assert.AreEqual(1, walls.Single(w => w.name == "Wall_East").openings.Count, "the exit's door in the wall downstream");
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.OutsideBuilding, LayoutCheck.ProblemKind.OffFloor), "everything inside the hall, on the floor");
            var line = (string)answer["kits"]["building"];
            StringAssert.Contains("'BSrc' (west wall)", line);
            StringAssert.Contains("'BSink' (east wall)", line);
            Assert.IsTrue(UnityCompat.FindAll<UnitySteelColumn>().Any(c => c.gameObject.scene == Test.Scene), "the kit's columns");
        }

        [Test]
        public void AHallOfAGivenSizeAndPlaceHasTheDoorsListed()
        {
            Floor();
            Line("S");
            var answer = Dress("building", hall: "40,30", origin: $"{F(Away.x - 20f)},{F(Away.z - 15f)}",
                               doors: $"west:{F(Away.z)}:dock; east:{F(Away.z + 4f)}:personnel; south:{F(Away.x + 6f)}");
            var walls = Made("building").SelectMany(m => m.GetComponentsInChildren<UnityModularWall>()).ToList();
            Assert.AreEqual(4, walls.Count, answer.ToString());
            Assert.AreEqual(1, walls.Single(w => w.name == "Wall_West").openings.Count, "the dock door asked on the west wall: " + answer);
            Assert.AreEqual(1, walls.Single(w => w.name == "Wall_East").openings.Count, "the personnel door on the east wall");
            Assert.AreEqual(1, walls.Single(w => w.name == "Wall_South").openings.Count, "the door on the south wall");
            Assert.AreEqual(0, walls.Single(w => w.name == "Wall_North").openings.Count, "none where none was asked (no door per source and exit)");
            var line = (string)answer["kits"]["building"];
            StringAssert.Contains("a hall of 40 × 30 ×", line);
            StringAssert.Contains($"as given: from {F(Away.x - 20f)}, {F(Away.z - 15f)}", line);
            StringAssert.Contains("(personnel)", line);
            var hall = Made("building").Single();
            Assert.AreEqual(Away.x, hall.transform.position.x, 0.01f, "the hall's centre from its south-west corner and size");
            Assert.AreEqual(Away.z, hall.transform.position.z, 0.01f);

            string corner = $"{F(Away.x - 20f)},{F(Away.z - 15f)}";
            StringAssert.Contains("clear of its corners", Assert.Throws<ArgumentException>(() =>
                Dress("building", hall: "40,30", origin: corner, doors: $"west:{F(Away.z + 15f)}")).Message);
            StringAssert.Contains("'wall:position", Assert.Throws<ArgumentException>(() => Dress("building", hall: "40,30", doors: "up:3")).Message);
            // dock doors 3.7 m apart do not fit the kit's 2 m cells: the refusal says the closest pitch
            StringAssert.Contains("6 m apart at the closest", Assert.Throws<ArgumentException>(() =>
                Dress("building", hall: "40,30", origin: corner, doors: $"west:{F(Away.z)}:dock; west:{F(Away.z + 3.7f)}:dock")).Message);
            StringAssert.Contains("give hall=", Assert.Throws<ArgumentException>(() => Dress("building", origin: corner)).Message);
            StringAssert.Contains("give kits=building", Assert.Throws<ArgumentException>(() => Dress("floor", hall: "40,30")).Message);
            StringAssert.Contains("give action=dress", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(hall: "40,30")).Message);
        }

        [Test]
        public void AWallInAStationIsTheSameProblemForTheDressingAndTheLayoutCheck()
        {
            Floor();
            Line("K");
            // the exit moved onto the east wall of the hall about to be built (its body a cube, so it has one)
            SimuLeanEditCommands.MoveOf("KSink", Away.x + 20f, Away.z);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(Go("KSink").transform, false);
            body.transform.localPosition = Vector3.up * 0.5f;
            var answer = Dress("building", hall: "40,30", origin: $"{F(Away.x - 20f)},{F(Away.z - 15f)}", doors: "none");
            var layout = Problems(LayoutCheck.ProblemKind.BuildingInElement).Where(p => p.Objects.Contains("KSink")).Select(p => p.Text).ToList();
            Assert.IsNotEmpty(layout, "the layout check finds the wall in the station: " + answer);
            // a gable column may stand in it too: the wall is among the problems, in whatever order they are found
            Assert.IsTrue(layout.Any(t => t.Contains("The building's wall 'Wall_East' stands in 'KSink'")), string.Join(" | ", layout));
            var dressing = answer["problems"]?.Select(p => (string)p).ToList() ?? new List<string>();
            CollectionAssert.IsSubsetOf(layout, dressing, "the dressing says the same sentence");
        }

        // ── idempotent, follows the layout, clears only its own ──────────────

        [Test]
        public void DressingTwiceChangesNothing()
        {
            var floor = Floor();
            Line("T");
            SimuLeanCommands.AddTeam("TCrew", 2, "", Away.x, 0f, Away.z - 20f, Root, "operator");
            SimuLeanCommands.Set("TSrv", "processBy.team", "TCrew");
            var first = Dress("floor,building,markings,decor");
            var made = Made().ToDictionary(m => m.name, m => (UnityCompat.ObjectId(m.gameObject), m.transform.position));
            var extent = SceneFloor.Extent(floor);
            Assert.Greater(made.Count, 3, first.ToString());
            ClearDirt(Test.Scene);
            var again = Dress("floor,building,markings,decor");
            StringAssert.StartsWith("Dressed already", (string)again["dressed"], again.ToString());
            Assert.IsFalse(Test.Scene.isDirty, "nothing touched");
            var now = Made().ToDictionary(m => m.name, m => (UnityCompat.ObjectId(m.gameObject), m.transform.position));
            CollectionAssert.AreEquivalent(made, now, "the same objects, where they were");
            Assert.AreEqual(extent, SceneFloor.Extent(floor), "the floor as it was");
        }

        [Test]
        public void ArrangedThenDressedTheMarkingsFollowTheModel()
        {
            Floor();
            Line("A");
            Dress("markings");
            var zone = Made("markings").Single(m => m.name == "Area ASrv");
            Assert.AreEqual(LayoutArrange.PlanOf(Go("ASrv")).Value.Center.x, zone.transform.position.x, 0.01f, "the zone on its station");
            var moved = J(SimuLeanEditCommands.Move(action: "arrange", origin: $"{F(Away.x + 12f)},{F(Away.z + 5f)}"));
            Assert.IsTrue(moved["notes"].Any(n => ((string)n).Contains("dress again")), "arrange says the dressing stays: " + moved);
            var again = Dress("markings");
            StringAssert.StartsWith("Dressed: made", (string)again["dressed"], again.ToString());
            zone = Made("markings").Single(m => m.name == "Area ASrv");
            var c = LayoutArrange.PlanOf(Go("ASrv")).Value.Center;
            Assert.AreEqual(c.x, zone.transform.position.x, 0.01f, "the zone followed its station");
            Assert.AreEqual(c.y, zone.transform.position.z, 0.01f);
            Assert.AreEqual(1, Made("markings").Count(m => m.name == "Area ASrv"), "one zone, not a second one");
        }

        [Test]
        public void ClearRemovesOnlyWhatDressingMadeAndPutsTheFloorBack()
        {
            var floor = Floor();
            Line("C");
            var before = SceneFloor.Extent(floor);
            SimuLeanCommands.PlaceModel("WarehouseLoadUnits/EuroPallet", "Hand pallet", near: "CSrv", side: "back", gap: "3");
            Dress("all");
            Assert.IsNotEmpty(Made(), "dressed");
            var cleared = Dress(clear: true);
            StringAssert.StartsWith("Removed", (string)cleared["cleared"], cleared.ToString());
            Assert.IsNull(DressingRoot(), "nothing of the dressing left");
            Assert.IsNotNull(Go("Hand pallet"), "the pallet placed by hand stays");
            var after = SceneFloor.Extent(floor);
            Assert.AreEqual(before.size.x, after.size.x, 0.01f, "the floor back to its size");
            Assert.AreEqual(before.center.y, after.center.y, 0.01f);
        }

        [Test]
        public void APreviewChangesNothing()
        {
            var floor = Floor();
            Line("P");
            var extent = SceneFloor.Extent(floor);
            LayoutCheck.Of();   // the teams' previews built first
            ClearDirt(Test.Scene);
            var answer = Dress("all", preview: true);
            StringAssert.StartsWith("Preview, nothing changed: would make", (string)answer["dressed"], answer.ToString());
            Assert.IsFalse(Test.Scene.isDirty, "a preview touches nothing");
            Assert.IsNull(DressingRoot());
            Assert.AreEqual(extent, SceneFloor.Extent(floor));
            var done = Dress("all");
            CollectionAssert.AreEqual(((JObject)answer["kits"]).Properties().Select(p => p.Name + p.Value).ToList(),
                                      ((JObject)done["kits"]).Properties().Select(p => p.Name + p.Value).ToList(), "the preview is what is made");
        }

        [Test]
        public void OneUndoTakesTheDressingAway()
        {
            var floor = Floor();
            Line("U");
            var extent = SceneFloor.Extent(floor);
            Dress("floor,building,markings,decor,lighting");
            Assert.IsNotNull(DressingRoot());
            Undo.PerformUndo();
            Assert.IsNull(DressingRoot(), "the dressing is one undo step");
            Assert.AreEqual(extent.size, SceneFloor.Extent(floor).size, "the floor too");
        }

        // ── cranes and roles ─────────────────────────────────────────────────

        [Test]
        public void ACraneWithoutColumnsGetsItsRunwayCarried()
        {
            Floor();
            Line("K");
            SimuLeanCommands.AddTeam("KCranes", 1, "", Away.x + 5f, 0f, Away.z + 2f, Root, "hall crane");
            SimuLeanCommands.Set("KSrv", "processBy.team", "KCranes");
            LayoutCheck.Of();   // the crane's preview, fitted round the station
            var crane = Go("KCranes").GetComponentInChildren<UnityOverheadCrane>(true);
            Assert.IsNotNull(crane, "the team shows its crane");
            var own = Dress("cranes");
            StringAssert.Contains("1 crane stands on its own columns", (string)own["kits"]["cranes"], own.ToString());
            Assert.IsEmpty(Made("cranes"), "nothing to add");

            crane.buildColumns = false;   // a crane that expects a building's columns, with no building
            crane.Rebuild();
            Assert.IsNotEmpty(Problems(LayoutCheck.ProblemKind.UnsupportedRunway), "its runway floats");
            var answer = Dress("cranes");
            StringAssert.Contains("columns made under the runways of 1 crane ('KCranes')", (string)answer["kits"]["cranes"], answer.ToString());
            Assert.Greater(Made("cranes").SelectMany(m => m.GetComponentsInChildren<UnitySteelColumn>()).Count(), 3, "columns under both rails");
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.UnsupportedRunway), "the runway is carried");
            Assert.IsNull(answer["problems"], "no problem left: " + answer);
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void EachRoleGetsItsPacksDecorationOnlyInItsSector()
        {
            Floor();
            Build(Add("UnitySource", "RSrc", 0, 0), Add("UnityQueue", "RQ", 6, 0), Add("UnityMultiServer", "RSrv", 12, 0), Add("UnitySink", "RSink", 18, 0),
                  Add("UnityStorageRack", "RRack", 6, 12), Add("CNC Machine", "RCnc", 30, 0),
                  Connect("RSrc", "RQ"), Connect("RQ", "RSrv"), Connect("RSrv", "RSink"));
            Go("RRack").GetComponent<UnityStorageRack>().Rebuild();
            Go("RSrc").GetComponent<UnitySource>().itemPrefab = LibraryModels.Load(LibraryPresets.Items + "Patient.prefab");
            SimuLeanCommands.AddTeam("RStaff", 1, "", Away.x + 12f, 0f, Away.z - 4f, Root, "nurse");
            SimuLeanCommands.Set("RSrv", "processBy.team", "RStaff");
            SimuLeanCommands.AddTeam("RCrew", 1, "", Away.x + 30f, 0f, Away.z - 5f, Root, "operator");
            SimuLeanCommands.Set("RCnc", "processBy.team", "RCrew");
            var answer = Dress("decor");
            var decor = Made("decor");
            Assert.IsFalse(decor.Any(m => m.name.StartsWith("RSrv ")), "a nurse's room gets no Manufacturing pallet: " + answer);
            var supply = decor.Single(m => m.name == "RCnc supply");
            Assert.Greater(supply.transform.position.z, LayoutArrange.PlanOf(Go("RCnc")).Value.Center.y, "the supply behind the CNC machine");
            Assert.AreEqual(4, decor.Count(m => m.name.StartsWith("RQ seat ")), "a waiting row for the queue of patients");
            var rails = decor.Where(m => m.name.StartsWith("RRack aisle rail")).ToList();
            Assert.IsNotEmpty(rails, "the rack's aisle rail (a Core rule)");
            var rack = LayoutArrange.PlanOf(Go("RRack")).Value;
            Assert.IsTrue(rails.All(r => r.transform.position.z < rack.Along(Vector2.up).min), "in front of the rack");
            Assert.IsTrue(decor.All(m => m.anchors.Count == 1), "each anchored to its element");
            var line = (string)answer["kits"]["decor"];
            StringAssert.Contains("manual-station 1 × PalletLoad_SmallLoadCarriers (Manufacturing)", line);
            StringAssert.Contains("people-queue 4 × Seat_Row (Healthcare)", line);
            StringAssert.Contains("× Aisle_Rail (Core)", line);
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.DecorInElement, LayoutCheck.ProblemKind.DecorOverlap), "clear of the elements and of each other");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void TheSectorOfAnElementComesFromItsModelItsPeopleOrItsItems()
        {
            Floor();
            Build(Add("UnitySource", "SSrc", 0, 0), Add("UnityQueue", "SQ", 6, 0), Add("CNC Machine", "SCnc", 12, 0), Add("UnityMultiServer", "SSrv", 20, 0),
                  Connect("SSrc", "SQ"));
            Go("SSrc").GetComponent<UnitySource>().itemPrefab = LibraryModels.Load(LibraryPresets.Items + "Patient.prefab");
            SimuLeanCommands.AddTeam("SNurses", 1, "", Away.x + 20f, 0f, Away.z - 4f, Root, "nurse");
            SimuLeanCommands.Set("SSrv", "processBy.team", "SNurses");
            LayoutCheck.Of();   // the teams' previews
            var folders = SceneDress.FolderPacks();
            var feeds = new Dictionary<SElement, List<SElement>> { [Go("SQ").GetComponent<SElement>()] = new List<SElement> { Go("SSrc").GetComponent<SElement>() } };
            Assert.AreEqual(SimuLeanPacks.Manufacturing, SceneDress.PackOf(Go("SCnc").GetComponent<SElement>(), feeds, folders), "by its station model");
            Assert.AreEqual(SimuLeanPacks.Healthcare, SceneDress.PackOf(Go("SSrv").GetComponent<SElement>(), feeds, folders), "by the people of its team");
            Assert.AreEqual(SimuLeanPacks.Healthcare, SceneDress.PackOf(Go("SQ").GetComponent<SElement>(), feeds, folders), "by the items it receives");
            Assert.IsNull(SceneDress.PackOf(Go("SSrc").GetComponent<SElement>(), feeds, folders), "a plain source says no sector");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [RequiresPack(SimuLeanPacks.Healthcare)]
        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [RequiresPack(SimuLeanPacks.Ports)]
        [Test]
        public void EveryPackRuleNamesARoleALibraryModelAndAPlace()
        {
            var rules = SceneDress.Rules();
            Assert.IsNotEmpty(rules);
            var roles = SceneDress.Roles.Select(r => r.role).ToList();
            foreach (var r in rules)
            {
                var d = r.Data;
                CollectionAssert.Contains(roles, d.Role, $"{r.DeclaredOn.Name}: role '{d.Role}'");
                Assert.IsNotNull(LibraryModels.Load(d.Asset), $"{r.DeclaredOn.Name}: model '{d.Asset}'");
                Assert.IsTrue(d.Pack == SimuLeanPacks.Core || SimuLeanPacks.Optional.Contains(d.Pack), $"pack '{d.Pack}'");
                var side = LayoutArrange.ParseSide(d.Side);
                Assert.DoesNotThrow(() => LayoutArrange.ParseAlign(d.Align, side));
            }
        }

        [Test]
        public void DecorationsInEachOtherAreAProblem()
        {
            Floor();
            SimuLeanCommands.PlaceModel("WarehouseLoadUnits/MetalMeshBoxPallet", "Pallet A", x: Away.x, z: Away.z);
            SimuLeanCommands.PlaceModel("WarehouseLoadUnits/MetalMeshBoxPallet", "Box B", x: Away.x + 0.2f, z: Away.z);
            var problems = Problems(LayoutCheck.ProblemKind.DecorOverlap);
            Assert.AreEqual(1, problems.Count, string.Join(" | ", problems));
            StringAssert.Contains("stand in each other", problems[0].Text);
            CollectionAssert.AreEquivalent(new[] { "Pallet A", "Box B" }, problems[0].Objects);
        }

        [Test]
        public void TheFloorStaysUnderAHallBuiltBefore()
        {
            var floor = Floor();
            Line("H");
            Dress("all", margin: "5");
            var hall = Made("building").Single();
            Bounds walls = hall.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
            var answer = Dress();   // the default kits: no building this time
            var (size, centre) = SceneFloor.Extent(floor);
            Assert.LessOrEqual(centre.x - size.x / 2f, walls.min.x + 0.01f, "the floor still under the hall: " + answer);
            Assert.GreaterOrEqual(centre.x + size.x / 2f, walls.max.x - 0.01f);
            Assert.LessOrEqual(centre.y - size.y / 2f, walls.min.z + 0.01f);
            Assert.GreaterOrEqual(centre.y + size.y / 2f, walls.max.z - 0.01f);
            StringAssert.Contains("round the hall", (string)answer["kits"]["floor"]);
            Assert.IsFalse(answer["problems"]?.Any(p => ((string)p).Contains("off the floor")) ?? false, "no wall off the floor: " + answer);
        }

        [Test]
        public void DressingASceneWithoutGroundTwiceChangesNothing()
        {
            foreach (var f in UnityCompat.FindAll<SimuLeanFloor>(true).Where(f => f.gameObject.scene == Test.Scene).ToList())
                UnityEngine.Object.DestroyImmediate(f.gameObject);   // the set-up's floor of the new test scene: no ground at all
            foreach (var g in Test.Scene.GetRootGameObjects().Where(g => g.name == "Floor" || g.name == "Ground").ToList())
                UnityEngine.Object.DestroyImmediate(g);
            Line("G");
            var first = Dress();
            StringAssert.Contains("laid", (string)first["kits"]["floor"], first.ToString());
            var again = Dress();
            StringAssert.StartsWith("Dressed already", (string)again["dressed"], "the ground read the same way twice: " + again);
        }

        [Test]
        public void TwoCranesOfOneTeamEachKeepTheirColumns()
        {
            Floor();
            Line("W");
            SimuLeanCommands.AddTeam("WCranes", 2, "", Away.x + 5f, 0f, Away.z + 2f, Root, "hall crane");
            SimuLeanCommands.Set("WSrv", "processBy.team", "WCranes");
            LayoutCheck.Of();
            var cranes = Go("WCranes").GetComponentsInChildren<UnityOverheadCrane>(true);
            Assert.AreEqual(2, cranes.Length, "two cranes shown");
            foreach (var c in cranes) { c.buildColumns = false; c.Rebuild(); }
            var answer = Dress("cranes");
            var made = Made("cranes");
            Assert.AreEqual(2, made.Count, "a column set per crane: " + answer);
            Assert.AreEqual(2, made.Select(m => m.name).Distinct().Count(), "with names of their own");
            var ids = made.Select(m => UnityCompat.ObjectId(m.gameObject)).ToList();
            var again = Dress("cranes");
            StringAssert.StartsWith("Dressed already", (string)again["dressed"], again.ToString());
            CollectionAssert.AreEquivalent(ids, Made("cranes").Select(m => UnityCompat.ObjectId(m.gameObject)).ToList(), "both kept");
        }

        [Test]
        public void TheHallsDoorsStandClearOfItsColumns()
        {
            Floor();
            Build(Add("UnitySource", "DSrc", 0, 0), Add("UnitySource", "DSrc2", 0, 3), Add("UnityMultiServer", "DSrv", 9, 0), Add("UnitySink", "DSink", 18, 0),
                  Add("UnitySink", "DSink2", 18, 3), Connect("DSrc", "DSrv"), Connect("DSrc2", "DSrv"), Connect("DSrv", "DSink"), Connect("DSrv", "DSink2"));
            var answer = Dress("building");
            var hall = Made("building").Single();
            var columns = hall.GetComponentsInChildren<UnitySteelColumn>();
            int doors = 0;
            foreach (var wall in hall.GetComponentsInChildren<UnityModularWall>())
            {
                float k = wall.length / (wall.Cells * UnityModularWall.Cell);
                foreach (var o in wall.openings)
                {
                    doors++;
                    float a = o.cell * UnityModularWall.Cell * k, b = (o.cell + 2) * UnityModularWall.Cell * k;
                    foreach (var c in columns)
                    {
                        var local = wall.transform.InverseTransformPoint(c.transform.position);
                        if (Mathf.Abs(local.z) > 1f) continue;   // a column of another wall
                        Assert.IsFalse(local.x > a - 0.15f && local.x < b + 0.15f, $"{wall.name}: the door at cell {o.cell} clear of '{c.name}' (at {local.x:0.##} m): " + answer);
                    }
                }
            }
            Assert.AreEqual(4, doors, "a door for each source and exit: " + answer);
        }

        [Test]
        public void AColumnOfTheDressingInAStationIsAProblem()
        {
            Floor();
            Line("Q");
            SimuLeanCommands.AddTeam("QCranes", 1, "", Away.x + 5f, 0f, Away.z + 2f, Root, "hall crane");
            SimuLeanCommands.Set("QSrv", "processBy.team", "QCranes");
            LayoutCheck.Of();
            var crane = Go("QCranes").GetComponentInChildren<UnityOverheadCrane>(true);
            crane.buildColumns = false;
            crane.Rebuild();
            Dress("cranes");
            var column = Made("cranes").Single().GetComponentsInChildren<UnitySteelColumn>().First();
            // a station put where a column stands (it is not served by the crane: the crane stays where it is)
            var station = Test.Make<UnitySink>("QInTheWay").gameObject;
            station.transform.position = column.transform.position;
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(station.transform, false);
            box.transform.localPosition = Vector3.up * 0.5f;
            var answer = Dress("cranes");
            Assert.IsTrue(answer["problems"].Any(p => ((string)p).Contains($"column '{column.name}'") && ((string)p).Contains("stands in 'QInTheWay'")),
                          "the column through the station is said: " + answer);
            var preview = Dress("cranes", preview: true);
            Assert.IsTrue(preview["problems"].Any(p => ((string)p).Contains("would stand in 'QInTheWay'")), "and in a preview: " + preview);
        }

        [Test]
        public void AnElementNamedLikeTheHallKeepsItsProblemsAndAPropUnderTheDressingSurvivesClear()
        {
            Floor();
            Line("N");
            Dress("building");
            // an element called as the dressing's hall, overlapping another: its problem is not the dressing's
            Build(Add("UnityMultiServer", "Hall", 40, 0), Add("UnityMultiServer", "NOther", 40.3f, 0));
            var overlaps = Problems(LayoutCheck.ProblemKind.Overlap).Where(p => p.Objects.Contains("Hall")).ToList();
            Assert.IsNotEmpty(overlaps, "the overlap is found");
            Assert.IsFalse(overlaps.Any(p => p.Concerns(SceneDress.Marked(Test.Scene))), "and it is the element's, not the dressing's");
            Assert.IsFalse(SceneDress.IsGenerated(Go(Root + "/Hall") ?? Test.Root.transform.Find("Hall").gameObject), "an element is never the dressing's");
            // a prop the user put under the generated hall
            var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prop.name = "NProp";
            prop.transform.SetParent(Made("building").Single().transform, true);
            Assert.IsFalse(SceneDress.IsGenerated(prop), "a prop placed by hand is not the dressing's");
            var cleared = Dress(clear: true);
            Assert.IsNotNull(GameObject.Find("NProp"), "the prop survives: " + cleared);
            Assert.IsNull(GameObject.Find("NProp").transform.parent, "moved to the scene root");
            Assert.IsTrue(cleared["notes"].Any(n => ((string)n).Contains("'NProp'")), "and said");
        }

        [Test]
        public void TheDressingArgumentsAreCheckedTogether()
        {
            Floor();
            Line("E");
            StringAssert.Contains("leave them out", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("HospitalBed", action: "dress")).Message);
            StringAssert.Contains("is not a kit", Assert.Throws<ArgumentException>(() => Dress("walls")).Message);
            StringAssert.Contains("give kits=building", Assert.Throws<ArgumentException>(() => Dress("floor", height: "9")).Message);
            StringAssert.Contains("leave objects= out", Assert.Throws<ArgumentException>(() => Dress("floor", objects: "ESrv")).Message);
            StringAssert.Contains("give action=dress", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(kits: "floor")).Message);
            StringAssert.Contains("is not dress", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(action: "tidy")).Message);
            Assert.IsNull(DressingRoot(), "a refused dressing makes nothing");
        }
    }
}
