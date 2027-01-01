using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using SimuLean.Drawings;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A floor plan from the drawing of a plant (<see cref="FloorPlanFromDrawing"/>, <see cref="FloorPlanWindow"/>): where it lies, its size, placing it again, Undo, and that it
    /// goes with the model. The reader of the drawings has tests of its own, without Unity (<c>StandaloneTests/drawingtests</c>).
    /// </summary>
    public class FloorPlanFromDrawingTests
    {
        private const string Temp = "Assets/__FloorPlanTest__", Models = Temp + "/Models";
        private string outside;
        private bool hosted;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Models;
            outside = Path.Combine(Path.GetTempPath(), "simulean_plan_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            var active = SceneManager.GetActiveScene();
            hosted = string.IsNullOrEmpty(active.path);
            if (hosted) Assert.IsTrue(EditorSceneManager.SaveScene(active, Temp + "/Host.unity"));
        }

        [TearDown]
        public void TearDown()
        {
            SimuLeanModels.ModelsFolderOverride = null;
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path.StartsWith(Temp + "/") && SceneManager.sceneCount > 1 && !(hosted && s.path == Temp + "/Host.unity")) EditorSceneManager.CloseScene(s, true);
            }
            if (hosted) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
            Directory.Delete(outside, true);
        }

        // a plant of 24 x 14 m in millimetres, its lower left corner at (x, y): outer walls, one inside, a layer of furniture that is off, and a stray line 2 km away
        private static string Plant(double x = 100000, double y = 50000, double width = 24000, int unit = 4, bool stray = true)
        {
            var s = new StringBuilder();
            void T(params object[] pairs) { for (int i = 0; i < pairs.Length; i += 2) s.Append(pairs[i]).Append('\n').Append(Convert.ToString(pairs[i + 1], CultureInfo.InvariantCulture)).Append('\n'); }
            void Line(string layer, double x0, double y0, double x1, double y1) => T(0, "LINE", 8, layer, 10, x + x0, 20, y + y0, 11, x + x1, 21, y + y1);
            T(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1032", 9, "$INSUNITS", 70, unit, 0, "ENDSEC", 0, "SECTION", 2, "TABLES", 0, "LAYER", 2, "FURNITURE", 70, 0, 62, -7, 0, "ENDSEC", 0, "SECTION", 2, "ENTITIES");
            T(0, "LWPOLYLINE", 8, "WALLS", 70, 1, 10, x, 20, y, 10, x + width, 20, y, 10, x + width, 20, y + 14000, 10, x, 20, y + 14000);
            Line("PARTITIONS", 6000, 0, 6000, 14000);
            Line("FURNITURE", 1000, 1000, 2000, 1000);
            if (stray) Line("PARTITIONS", 2000000, 0, 2000100, 0);
            T(0, "TEXT", 8, "WALLS", 1, "Hall", 0, "ENDSEC", 0, "EOF");
            return s.ToString();
        }

        private static PlanDrawing Read(string text) => DxfReader.Read(Encoding.UTF8.GetBytes(text));
        private static FloorPlanFromDrawing.Choices Near(PlanDrawing d, FloorPlanUnderlay plan = null)
        {
            var c = FloorPlanFromDrawing.Choices.For(d, "plant.dxf", plan);
            if (c.Window == null) c.Window = new PlanBox(0, 0, 400000, 400000);
            return c;
        }

        private static Scene Opened(SimuLeanModels.Model m)
        {
            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            return scene;
        }

        private static int Plans(Scene s) => s.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<FloorPlanUnderlay>(true).Length);

        // how dark the picture is at a place of the model
        private static byte At(FloorPlanUnderlay plan, float x, float z)
        {
            var picture = new Texture2D(2, 2);
            try
            {
                Assert.IsTrue(picture.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(plan.texture))));
                var r = plan.GetDrawingRect();
                Vector3 p = plan.transform.InverseTransformPoint(new Vector3(x, 0, z));
                return ((Color32)picture.GetPixel((int)((p.x - r.xMin) / r.width * picture.width), (int)((p.z - r.yMin) / r.height * picture.height))).r;
            }
            finally { UnityEngine.Object.DestroyImmediate(picture); }
        }

        [Test]
        public void ThePlanLiesUnderTheModelWithItsMeasures()
        {
            using (var t = new TestScene(activate: true))
            {
                var d = Read(Plant());
                var chosen = Near(d);
                CollectionAssert.AreEquivalent(new[] { "FURNITURE" }, chosen.LeftOut, "the layer that is off starts unticked");
                Assert.AreEqual("24.00 × 14.00 m", FloorPlanFromDrawing.Said(chosen.Extent(d).Value, chosen.Unit));
                var plan = FloorPlanFromDrawing.Place(d, chosen, t.Scene);
                try
                {
                    Assert.IsTrue(plan.showInEditor && plan.Available, "it is seen in the editor");
                    var quad = plan.GetComponentInChildren<MeshRenderer>().bounds;
                    Assert.AreEqual(24, quad.size.x, 0.15f);
                    Assert.AreEqual(14, quad.size.z, 0.15f);
                    Assert.AreEqual(0, quad.center.x, 0.1f, "its middle is at the centre of the scene");
                    Assert.Greater(At(plan, -12, 3), 200, "the west wall");
                    Assert.Greater(At(plan, 12, 3), 200, "the east wall");
                    Assert.Greater(At(plan, 5, 7), 200, "the north wall");
                    Assert.Greater(At(plan, -6, 1), 200, "the one inside, 6 m from the west");
                    Assert.AreEqual(0, At(plan, 6, 1), "and not 6 m from the east");
                    Assert.AreEqual(0, At(plan, -10.5f, -6), "the furniture is not drawn");
                    Assert.Greater(plan.texture.width, 2000, "Unity does not make it smaller");
                    Assert.AreEqual(TextureFormat.R8, plan.texture.format, "one byte a point");
                }
                finally { AssetDatabase.DeleteAsset(Models); }
            }
        }

        [Test]
        public void PlacingAgainChangesThatPlanAndUndoGoesBack()
        {
            var model = SimuLeanModels.Create("Plant", false);
            var scene = Opened(model);
            Undo.IncrementCurrentGroup();
            var d = Read(Plant());
            var plan = FloorPlanFromDrawing.Place(d, Near(d), scene);
            string first = AssetDatabase.GetAssetPath(plan.texture);
            Assert.AreEqual(model.Folder + "/Floor Plan.png", first, "in the folder of the model");
            plan.transform.SetPositionAndRotation(new Vector3(3, 0, 5), Quaternion.Euler(0, 90, 0));
            plan.opacity = 0.3f;
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            CollectionAssert.IsEmpty(FloorPlanFromDrawing.Unused(scene));

            // the plant was made 4 m longer to the east
            var longer = Read(Plant(width: 28000));
            var chosen = Near(longer, plan);
            Undo.IncrementCurrentGroup();
            var again = FloorPlanFromDrawing.Place(longer, chosen, scene);
            Assert.AreSame(plan, again);
            Assert.AreEqual(1, Plans(scene));
            Assert.AreEqual(0.3f, plan.opacity, "its look stays");
            Assert.AreEqual(new Vector3(3, 0, 5), plan.transform.position, "and its place");
            Assert.AreEqual(-12, plan.GetDrawingRect().xMin, 0.1f, "the west wall is where it was");
            Assert.AreEqual(16, plan.GetDrawingRect().xMax, 0.1f);
            CollectionAssert.IsEmpty(FloorPlanFromDrawing.Unused(scene), "the saved scene still shows the first");

            Undo.PerformUndo();
            Assert.AreEqual(1, Plans(scene));
            Assert.AreEqual(first, AssetDatabase.GetAssetPath(plan.texture), "one step back, the picture of before");
            plan.Rebuild();
            Assert.AreEqual(24, plan.GetComponentInChildren<MeshRenderer>().bounds.size.z, 0.15f, "(it is turned a quarter)");
            Undo.PerformRedo();
            Assert.AreNotEqual(first, AssetDatabase.GetAssetPath(plan.texture));

            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            CollectionAssert.AreEqual(new[] { first }, FloorPlanFromDrawing.Unused(scene), "no longer shown anywhere");
            var bin = SimuLeanModels.MoveToTrash;
            try { SimuLeanModels.MoveToTrash = AssetDatabase.DeleteAsset; FloorPlanFromDrawing.Remove(FloorPlanFromDrawing.Unused(scene)); }
            finally { SimuLeanModels.MoveToTrash = bin; }
            Assert.IsFalse(File.Exists(first) || File.Exists(Path.ChangeExtension(first, ".json")));
            Assert.IsNotNull(plan.texture);
        }

        [Test]
        public void UndoTakesANewPlanAwayInOneStep()
        {
            using (var t = new TestScene(activate: true))
            {
                int before = Plans(t.Scene);
                var d = Read(Plant());
                FloorPlanFromDrawing.Place(d, Near(d), t.Scene);
                Assert.AreEqual(before + 1, Plans(t.Scene));
                Undo.PerformUndo();
                Assert.AreEqual(before, Plans(t.Scene));
                AssetDatabase.DeleteAsset(Models);
            }
        }

        [Test]
        public void AWrongUnitIsPutRightWhereThePlanIs()
        {
            using (var t = new TestScene(activate: true))
            {
                var d = Read(Plant(unit: 0, stray: false));
                Assert.IsNull(d.Unit, "the drawing does not say it");
                var chosen = Near(d);
                Assert.AreEqual("Millimetres", chosen.Unit.Name, "the likely one");
                chosen.Unit = PlanUnit.Named("Centimetres");
                Assert.AreEqual("240.0 × 140.0 m", FloorPlanFromDrawing.Said(chosen.Extent(d).Value, chosen.Unit));
                var plan = FloorPlanFromDrawing.Place(d, chosen, t.Scene);
                Assert.AreEqual(240, plan.GetDrawingRect().width, 1);
                var next = FloorPlanFromDrawing.Choices.For(d, "plant.dxf", plan);
                Assert.AreEqual("Centimetres", next.Unit.Name, "the same drawing begins with what was chosen");
                Assert.IsNotNull(next.Window);
                Assert.AreEqual("Millimetres", FloorPlanFromDrawing.Choices.For(d, "another.dxf", plan).Unit.Name);
                next.Unit = PlanUnit.Named("Millimetres");
                Assert.AreSame(plan, FloorPlanFromDrawing.Place(d, next, t.Scene));
                Assert.AreEqual(24, plan.GetDrawingRect().width, 0.15f);
                Assert.AreEqual(0, plan.GetDrawingRect().center.x, 0.1f);

                next.Unit = PlanUnit.Named("Kilometres");
                Assert.Throws<InvalidOperationException>(() => FloorPlanFromDrawing.Place(d, next, t.Scene), "24 000 km");
                next.LeftOut.UnionWith(d.Layers.Select(l => l.Name));
                Assert.Throws<InvalidOperationException>(() => FloorPlanFromDrawing.Place(d, next, t.Scene), "no layer");
                Assert.AreEqual(24, plan.GetDrawingRect().width, 0.15f, "the plan stays as it was");
                AssetDatabase.DeleteAsset(Models);
            }
        }

        [Test]
        public void AnEmptyUnderlayIsUsedAndAPictureOfThePersonIsNot()
        {
            using (var t = new TestScene(activate: true))
            {
                var theirs = t.Make<FloorPlanUnderlay>("Photo");
                theirs.texture = Texture2D.whiteTexture;
                var empty = t.Make<FloorPlanUnderlay>("Added");
                var d = Read(Plant());
                Assert.AreSame(empty, FloorPlanFromDrawing.Place(d, Near(d), t.Scene));
                Assert.AreSame(Texture2D.whiteTexture, theirs.texture);
                Assert.AreSame(empty, FloorPlanFromDrawing.Of(t.Scene));
                AssetDatabase.DeleteAsset(Models);
            }
        }

        // rectangles in metres, each on a layer of its own: x, y, width, depth
        private static PlanDrawing Site(params (string layer, double x, double y, double w, double d)[] parts)
        {
            var s = new StringBuilder("0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n6\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n");
            foreach (var (layer, x, y, w, d) in parts) s.Append(FormattableString.Invariant($"0\nLWPOLYLINE\n8\n{layer}\n70\n1\n10\n{x}\n20\n{y}\n10\n{x + w}\n20\n{y}\n10\n{x + w}\n20\n{y + d}\n10\n{x}\n20\n{y + d}\n"));
            return Read(s.Append("0\nENDSEC\n0\nEOF\n").ToString());
        }

        [Test]
        public void APlaceOfTheDrawingStaysWhereItIsWhateverIsChosenOfIt()
        {
            using (var t = new TestScene(activate: true))
            {
                var d = Site(("FENCE", 0, 0, 500, 300), ("HALL", 40, 30, 60, 40), ("STORE", 400, 200, 50, 30));
                var c = FloorPlanFromDrawing.Choices.For(d, "site.dxf");
                var plan = FloorPlanFromDrawing.Place(d, c, t.Scene, out string told);
                Assert.IsEmpty(told);
                plan.transform.SetPositionAndRotation(new Vector3(7, 0, 9), Quaternion.Euler(0, 90, 0));
                void Hall(string what)
                {
                    // its south west corner, 210 m west and 120 m south of the middle of the site
                    Vector3 corner = plan.transform.TransformPoint(new Vector3(-210, 0, -120));
                    Assert.Greater(At(plan, corner.x, corner.z), 100, what);
                }
                Hall("the whole site");
                c.LeftOut.UnionWith(new[] { "FENCE", "STORE" });
                Assert.AreSame(plan, FloorPlanFromDrawing.Place(d, c, t.Scene, out told));
                Assert.AreEqual(60, plan.GetDrawingRect().width, 0.2f);
                Hall("only the hall");
                Assert.IsEmpty(told);
                c.LeftOut.Clear();
                c.Window = new PlanBox(390, 190, 460, 240);
                FloorPlanFromDrawing.Place(d, c, t.Scene, out told);
                Assert.AreEqual(150, plan.GetDrawingRect().xMin, 0.2f, "the store, on the other side");
                Assert.IsEmpty(told);
                c.Window = new PlanBox(30, 20, 110, 80);
                FloorPlanFromDrawing.Place(d, c, t.Scene, out told);
                Hall("the hall, by a rectangle");

                // another drawing, in the coordinates of a country, also when a stray line of it is at the origin
                foreach (bool stray in new[] { false, true })
                {
                    var far = stray ? Site(("HALL", 548000, 4815000, 60, 40), ("STRAY", 0, 0, 1, 1)) : Site(("HALL", 548000, 4815000, 60, 40));
                    c = FloorPlanFromDrawing.Choices.For(far, "other.dxf");
                    c.LeftOut.Add("STRAY");
                    FloorPlanFromDrawing.Place(Site(("HALL", 40, 30, 60, 40)), FloorPlanFromDrawing.Choices.For(d, "site.dxf"), t.Scene);
                    FloorPlanFromDrawing.Place(far, c, t.Scene, out told);
                    StringAssert.Contains("another place", told);
                    Assert.AreEqual(0, plan.GetDrawingRect().center.x, 0.2f, "its middle is at the object");
                }
                AssetDatabase.DeleteAsset(Models);
            }
        }

        [Test]
        public void APlanThatWouldBeTooLargeNamesTheUnitAndWhatLiesFar()
        {
            using (var t = new TestScene(activate: true))
            {
                var d = Site(("HALL", 548000, 4815000, 60, 40), ("STRAY", 0, 0, 1, 1));
                var e = Assert.Throws<InvalidOperationException>(() => FloorPlanFromDrawing.Place(d, FloorPlanFromDrawing.Choices.For(d, "site.dxf"), t.Scene));
                StringAssert.Contains("unit", e.Message);
                StringAssert.Contains("rectangle", e.Message);
            }
        }

        [Test]
        public void ThePlanHasItsMeasuresAndIsSeenAlsoWhenItsObjectWasScaledOrSwitchedOff()
        {
            using (var t = new TestScene(activate: true))
            {
                var d = Site(("HALL", 0, 0, 60, 40));
                var c = FloorPlanFromDrawing.Choices.For(d, "hall.dxf");
                var plan = FloorPlanFromDrawing.Place(d, c, t.Scene);
                var parent = t.Make<BoxCollider>("Group").gameObject;
                parent.transform.localScale = new Vector3(4, 1, 4);
                plan.transform.SetParent(parent.transform, false);
                plan.transform.localScale = new Vector3(0.5f, 1, 3);
                plan.gameObject.SetActive(false);
                Undo.IncrementCurrentGroup();
                FloorPlanFromDrawing.Place(d, c, t.Scene, out string told);
                StringAssert.Contains("scaled", told);
                Assert.IsTrue(plan.isActiveAndEnabled && plan.Available);
                var size = plan.GetComponentInChildren<MeshRenderer>().bounds.size;
                Assert.AreEqual(60, size.x, 0.2f);
                Assert.AreEqual(40, size.z, 0.2f);
                Undo.PerformUndo();
                Assert.IsFalse(plan.gameObject.activeSelf, "in the same step of Undo");
                Assert.AreEqual(0.5f, plan.transform.localScale.x, 1e-4f);

                parent.SetActive(false);
                FloorPlanFromDrawing.Place(d, c, t.Scene, out told);
                StringAssert.Contains("'Group'", told, "what hides it is named, and is not switched on");
                Assert.IsFalse(parent.activeSelf);
                AssetDatabase.DeleteAsset(Models);
            }
        }

        [Test]
        public void APictureThatAnotherSceneShowsOrRedoNeedsIsNotOffered()
        {
            var model = SimuLeanModels.Create("Plant", false);
            var scene = Opened(model);
            var d = Site(("HALL", 0, 0, 60, 40));
            var c = FloorPlanFromDrawing.Choices.For(d, "hall.dxf");
            Undo.IncrementCurrentGroup();
            var plan = FloorPlanFromDrawing.Place(d, c, scene);
            string first = AssetDatabase.GetAssetPath(plan.texture);
            var prefab = PrefabUtility.SaveAsPrefabAsset(plan.gameObject, Temp + "/Shared.prefab");
            Assert.IsNotNull(prefab);
            Undo.IncrementCurrentGroup();
            FloorPlanFromDrawing.Place(d, c, scene);
            string second = AssetDatabase.GetAssetPath(plan.texture);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            CollectionAssert.IsEmpty(FloorPlanFromDrawing.Unused(scene));
            StringAssert.Contains("Shared.prefab", FloorPlanFromDrawing.Before(scene).Single().Why);
            AssetDatabase.DeleteAsset(Temp + "/Shared.prefab");
            CollectionAssert.AreEqual(new[] { first }, FloorPlanFromDrawing.Unused(scene));

            Undo.PerformUndo();
            Assert.AreEqual(first, AssetDatabase.GetAssetPath(plan.texture));
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            CollectionAssert.IsEmpty(FloorPlanFromDrawing.Unused(scene));
            StringAssert.Contains("Redo", FloorPlanFromDrawing.Before(scene).Single(p => p.Picture == second).Why);
            FloorPlanFromDrawing.Place(d, c, scene);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            CollectionAssert.AreEquivalent(new[] { first, second }, FloorPlanFromDrawing.Unused(scene), "there is nothing to redo any more");
        }

        [Test]
        public void ThePlanGoesWithTheModelWhenItIsExported()
        {
            var model = SimuLeanModels.Create("Plant", false);
            var scene = Opened(model);
            var d = Read(Plant());
            FloorPlanFromDrawing.Place(d, Near(d), scene);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            string file = Path.Combine(outside, "Sent." + ModelFile.Extension);
            ModelFile.Export(SimuLeanModels.Get("Plant"), file);
            using var incoming = ModelFile.Read(file);
            CollectionAssert.IsEmpty(incoming.Does, "nothing to ask about");
            var copy = ModelFile.Bring(incoming, false);
            EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.DeleteAsset(model.Folder);      // (so that the copy has to have its own)

            var opened = Opened(copy);
            var plan = FloorPlanFromDrawing.Of(opened);
            Assert.IsNotNull(plan, "the plan, with its note");
            Assert.AreEqual(copy.Folder + "/Floor Plan.png", AssetDatabase.GetAssetPath(plan.texture));
            Assert.AreEqual(24, plan.GetDrawingRect().width, 0.15f);
            Assert.Greater(At(plan, -6, 1), 200, "its lines");
        }

        [Test]
        public void TheWindowGoesFromTheFileToThePlan()
        {
            string dxf = Path.Combine(outside, "plant.dxf"), dwg = Path.Combine(outside, "plant.dwg");
            File.WriteAllText(dxf, Plant());
            File.WriteAllText(dwg, "AC1032\0\0");
            using (var t = new TestScene(activate: true))
            {
                var w = ScriptableObject.CreateInstance<FloorPlanWindow>();
                try
                {
                    w.Take(dwg);
                    StringAssert.Contains("DWG", w.Said);
                    Assert.IsNull(w.Chosen);
                    w.Take(Path.Combine(outside, "none.dxf"));
                    Assert.IsNotEmpty(w.Said, "a file that is not there");
                    w.Take(dxf);
                    Assert.IsEmpty(w.Said);
                    w.Keep(new PlanBox(-100, -100, -50, -50));
                    Assert.IsNull(w.Chosen.Window, "an empty rectangle changes nothing");
                    w.Keep(new PlanBox(90000, 40000, 130000, 70000));
                    var plan = w.Place();
                    Assert.IsNotNull(plan, w.Said);
                    Assert.AreEqual(24, plan.GetDrawingRect().width, 0.15f);
                    Assert.AreSame(plan, w.Place(), "pressed twice");
                    w.Take(dxf);
                    Assert.IsNotNull(w.Chosen.Window, "the same file again begins where it was left");
                }
                finally { UnityEngine.Object.DestroyImmediate(w); AssetDatabase.DeleteAsset(Models); }
            }
        }

        [Test]
        public void TheScaleComesFromADistanceThatThePersonKnowsAndIsKept()
        {
            // drawn in metres, and the file says millimetres
            string dxf = Path.Combine(outside, "hall.dxf");
            File.WriteAllText(dxf, "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nLWPOLYLINE\n8\nWALLS\n70\n0\n10\n10.95\n20\n0\n10\n48\n20\n0\n10\n48\n20\n27\n10\n0\n20\n27\n10\n0\n20\n0\n10\n10\n20\n0\n0\nENDSEC\n0\nEOF\n");
            using (var t = new TestScene(activate: true))
            {
                var w = ScriptableObject.CreateInstance<FloorPlanWindow>();
                try
                {
                    w.Take(dxf);
                    Assert.AreEqual("Millimetres", w.Chosen.Unit.Name);
                    string warning = FloorPlanWindow.Unbelievable(new PlanBox(0, 0, 48, 27), 0.048);
                    StringAssert.Contains("in metres, 48.00 × 27.00 m", warning);
                    StringAssert.Contains("Set by a Distance", warning);

                    w.Measure((10, 0), (10.95, 0));
                    Assert.AreEqual(0.00095, w.Measured, 1e-9, "what it is now, without changing anything");
                    Assert.AreEqual("Millimetres", w.Chosen.Unit.Name);
                    w.Scale(0.95);
                    Assert.AreEqual(0.95, w.Measured, 1e-9);
                    Assert.IsTrue(w.Chosen.Unit.IsMeasured);
                    var plan = w.Place();
                    Assert.AreEqual(48, plan.GetDrawingRect().width, 0.2f);

                    w.Take(dxf);
                    Assert.AreEqual(1, w.Chosen.Unit.Metres, 1e-9, "the same drawing again has its scale");
                    w.Look(false);
                    Assert.AreEqual(1, w.Chosen.Unit.Metres, 1e-9, "and when its file changes");
                    w.Scale(3);
                    Assert.AreEqual(1, w.Chosen.Unit.Metres, 1e-9, "nothing is measured: nothing changes");
                    // a sheet at 1:50, whose door of 0.9 m is 18 mm on the paper: any scale will do
                    w.Measure((0, 0), (0.018, 0));
                    w.Scale(0.9);
                    Assert.AreEqual(50, w.Chosen.Unit.Metres, 1e-9);
                    w.Chosen.Unit = PlanUnit.Named("Metres");
                    Assert.AreEqual(0.018, w.Measured, 1e-9, "a unit of the list takes its place");
                }
                finally { UnityEngine.Object.DestroyImmediate(w); AssetDatabase.DeleteAsset(Models); }
            }
        }

        /// <summary>The window drawn for real and used with the mouse and the keys, as a person does: nothing of it may fail while it is drawn. Only the choice of the file is given by code, as its
        /// dialog is of the system.</summary>
        [TestCase(4, Description = "the drawing says millimetres")]
        [TestCase(0, Description = "the drawing says no unit")]
        public void TheWindowIsUsedWithTheMouseFromTheDrawingToThePlan(int unit)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("nothing is drawn without graphics");
            string dxf = Path.Combine(outside, "plant.dxf");
            File.WriteAllText(dxf, Plant(unit: unit));
            var wrong = new StringBuilder();
            void Heard(string text, string trace, LogType type) { if (type != LogType.Log && type != LogType.Warning) wrong.AppendLine(text + "\n" + trace); }
            using (var t = new TestScene(activate: true))
            {
                var w = ScriptableObject.CreateInstance<FloorPlanWindow>();
                Application.logMessageReceived += Heard;
                try
                {
                    w.ShowPopup();
                    w.position = new Rect(40, 40, 560, 900);
                    void After(string step) { InspectorCapture.Redraw(w); InspectorCapture.Redraw(w); Assert.AreEqual("", wrong.ToString(), step); }
                    void Mouse(EventType type, Vector2 at) => w.SendEvent(new Event { type = type, mousePosition = at, button = 0, clickCount = type == EventType.MouseMove ? 0 : 1 });
                    void Press(Vector2 at, string step) { Mouse(EventType.MouseMove, at); Mouse(EventType.MouseDown, at); Mouse(EventType.MouseUp, at); After(step); }
                    void Button(string control) => Press(w.Where(control).center, control);

                    After("nothing chosen yet");
                    w.Take(dxf);
                    After("the drawing is chosen");
                    Assert.Greater(w.Chosen.Extent(Read(Plant(unit: unit))).Value.Width, 1e6, "with the stray line 2 km away");

                    // a rectangle round the plant, which is now a few points wide at the left
                    Rect plan = w.Where("the plan");
                    Vector2 from = new Vector2(plan.x - 3, plan.center.y - 30), to = new Vector2(plan.x + 30, plan.center.y + 30);
                    Mouse(EventType.MouseDown, from);
                    Mouse(EventType.MouseDrag, (from + to) / 2);
                    After("half of the rectangle");
                    Mouse(EventType.MouseDrag, to);
                    Mouse(EventType.MouseUp, to);
                    After("the rectangle");
                    Assert.AreEqual(24000, w.Chosen.Extent(Read(Plant(unit: unit))).Value.Width, 1, "what is inside it");

                    Button("Set by a Distance…");
                    Assert.AreEqual(0, w.Between, "nothing is measured yet");
                    double point = 24 / w.Where("the plan").width;      // metres
                    Press(w.Where(100000, 50000) + new Vector2(2, -2), "the first point");
                    Mouse(EventType.MouseMove, w.Where(112000, 57000));
                    After("on the way to the second");
                    Assert.AreEqual(Math.Sqrt(12 * 12 + 7 * 7), w.Between, 2 * point, "the figure beside the mouse, before the second click");
                    Assert.AreEqual(0, w.Measured, "which is not chosen yet");
                    Press(w.Where(124000, 50000) + new Vector2(-2, 2), "the second point");
                    Assert.AreEqual(24, w.Measured, 1e-9, "from corner to corner: each click goes to the end of a line");

                    Button("really");
                    foreach (char c in "12") w.SendEvent(new Event { type = EventType.KeyDown, character = c });
                    After("the real metres are written");
                    Button("Set");
                    Assert.IsTrue(w.Chosen.Unit.IsMeasured);
                    Assert.AreEqual(0.0005, w.Chosen.Unit.Metres, 1e-12);

                    Mouse(EventType.MouseMove, w.Where("PARTITIONS").center);
                    After("over a layer");
                    Assert.AreEqual(("PARTITIONS", true), w.Lit);
                    Button("None");
                    Assert.AreEqual(3, w.Chosen.LeftOut.Count);
                    Assert.IsNull(w.Lit.Layer, "the mouse has left the layers");
                    foreach (string layer in new[] { "WALLS", "FURNITURE" })
                    {
                        Mouse(EventType.MouseMove, w.Where(layer).center);
                        After("over " + layer + ", with no layer ticked");
                        Assert.AreEqual((layer, true), w.Lit, "seen also when nothing is chosen");
                    }
                    Rect row = w.Where("WALLS");
                    Press(new Vector2(row.x + 8, row.center.y), "a layer is ticked");
                    CollectionAssert.AreEquivalent(new[] { "PARTITIONS", "FURNITURE" }, w.Chosen.LeftOut);

                    Button("Place It");
                    var placed = FloorPlanFromDrawing.Of(SceneManager.GetActiveScene());
                    Assert.IsNotNull(placed, w.Said);
                    Assert.AreEqual(12, placed.GetDrawingRect().width, 0.1f, "with the scale that was written");
                }
                finally
                {
                    Application.logMessageReceived -= Heard;
                    w.Close();
                    AssetDatabase.DeleteAsset(Models);
                }
            }
        }

        [Test]
        public void ADrawingThatCannotBeReadDoesNotTakeWhatWasChosenOfTheOneBefore()
        {
            string a = Path.Combine(outside, "a.dxf"), b = Path.Combine(outside, "b.dxf");
            File.WriteAllText(a, Plant());
            File.WriteAllText(b, "being saved");
            FloorPlanWindow w = ScriptableObject.CreateInstance<FloorPlanWindow>(), reloaded = null;
            try
            {
                w.Take(a);
                w.Keep(new PlanBox(0, 0, 400000, 400000));
                w.Measure((100000, 50000), (124000, 50000));
                w.Scale(12);
                reloaded = UnityEngine.Object.Instantiate(w);
                reloaded.Restore();
                Assert.AreEqual(0.0005, reloaded.Chosen.Unit.Metres, 1e-12, "a reload of the scripts keeps what was chosen");
                Assert.IsNotNull(reloaded.Chosen.Window);
                UnityEngine.Object.DestroyImmediate(reloaded);

                w.Take(b);
                Assert.IsNull(w.Chosen);
                File.WriteAllText(b, Plant(unit: 5));
                reloaded = UnityEngine.Object.Instantiate(w);
                reloaded.Restore();
                Assert.AreEqual("Centimetres", reloaded.Chosen.Unit.Name, "and the other drawing has its own unit,");
                Assert.IsNull(reloaded.Chosen.Window, "no rectangle,");
                CollectionAssert.AreEqual(new[] { "FURNITURE" }, reloaded.Chosen.LeftOut, "and its own layers");
            }
            finally { UnityEngine.Object.DestroyImmediate(w); if (reloaded != null) UnityEngine.Object.DestroyImmediate(reloaded); }
        }

        [Test]
        public void TheWindowKeepsTheDrawingWhileItsFileCannotBeRead()
        {
            string dxf = Path.Combine(outside, "plant.dxf");
            File.WriteAllText(dxf, Plant());
            var w = ScriptableObject.CreateInstance<FloorPlanWindow>();
            try
            {
                w.Take(dxf);
                w.Chosen.LeftOut.Add("PARTITIONS");
                w.Chosen.Unit = PlanUnit.Named("Centimetres");
                w.Keep(new PlanBox(90000, 40000, 130000, 70000));
                var was = w.Chosen;
                File.WriteAllText(dxf, Plant().Substring(0, 300));
                w.Look(false);
                Assert.AreSame(was, w.Chosen, "half a file: what there was stays");
                StringAssert.Contains("still saving", w.Said);
                using (new FileStream(dxf, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) w.Look(false);
                Assert.AreSame(was, w.Chosen, "a file that is held");
                File.WriteAllText(dxf, Plant(width: 28000));
                w.Look(false);
                Assert.IsEmpty(w.Said);
                Assert.AreNotSame(was, w.Chosen);
                Assert.AreEqual("Centimetres", w.Chosen.Unit.Name);
                CollectionAssert.Contains(w.Chosen.LeftOut, "PARTITIONS");
                Assert.AreEqual(90000, w.Chosen.Window.Value.X0);
            }
            finally { UnityEngine.Object.DestroyImmediate(w); }
        }
    }
}
