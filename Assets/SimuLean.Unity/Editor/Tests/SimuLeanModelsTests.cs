using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Model management (<see cref="SimuLeanModels"/>): create, duplicate, rename, an example copied once then
    /// numbered, the card round trip, the setting's default and the per-model results folder. Everything is made under a
    /// temporary folder (the models folder overridden), deleted afterwards; the project's settings file is never touched.
    /// </summary>
    public class SimuLeanModelsTests
    {
        private const string Temp = "Assets/__SimuLeanModelsTest__";
        private const string Models = Temp + "/Models";
        private bool hosted;
        private string made;                     // the list of the models made by the commands, kept through a test
        private Func<string, bool> trash;
        private EditorApplication.CallbackFunction later;   // what others left for later before a test

        [SetUp]
        public void SetUp()
        {
            made = SessionState.GetString(AgentModels.Key, "");
            SessionState.EraseString(AgentModels.Key);
            later = EditorApplication.delayCall;
            EditorApplication.delayCall = null;
            // a test run sends nothing to the machine's trash
            trash = SimuLeanModels.MoveToTrash;
            SimuLeanModels.MoveToTrash = AssetDatabase.DeleteAsset;
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Models;
            // a model is made beside the open scenes, which needs no untitled one (the batch runner's is): save it here
            var active = SceneManager.GetActiveScene();
            hosted = string.IsNullOrEmpty(active.path);
            if (hosted) Assert.IsTrue(EditorSceneManager.SaveScene(active, Temp + "/Host.unity"));
        }

        [TearDown]
        public void TearDown()
        {
            SessionState.SetString(AgentModels.Key, made);
            EditorApplication.delayCall = later + EditorApplication.delayCall;
            SimuLeanModels.MoveToTrash = trash;
            SimuLeanModels.ModelsFolderOverride = null;
            AgentModels.InPlay = () => EditorApplication.isPlaying;
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path.StartsWith(Temp + "/") && SceneManager.sceneCount > 1 && !(hosted && s.path == Temp + "/Host.unity"))
                    EditorSceneManager.CloseScene(s, true);
            }
            if (hosted) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
        }

        [Test]
        public void TheModelsFolderSettingHasItsDefault()
        {
            Assert.AreEqual("Assets/SimuLeanModels", new SimuLeanProjectSettings().modelsFolder);
            string root = Path.Combine(Path.GetTempPath(), "simulean_models_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
                string file = Path.Combine(root, SimuLeanProjectSettings.RelativePath);
                File.WriteAllText(file, "{ \"autoSetUpNewScenes\": true }");   // an older file without the key
                Assert.AreEqual(SimuLeanProjectSettings.DefaultModelsFolder, SimuLeanProjectSettings.Load(root).modelsFolder);
                File.WriteAllText(file, "{ \"modelsFolder\": \"Assets\\\\Mine\\\\\" }");
                Assert.AreEqual("Assets/Mine", SimuLeanProjectSettings.Load(root).modelsFolder);
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void AModelsResultsGoToItsOwnSubfolder()
        {
            string root = Path.Combine(Path.GetTempPath(), "simulean_models_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
                File.WriteAllText(Path.Combine(root, SimuLeanProjectSettings.RelativePath), "{ \"modelsFolder\": \"Assets/M\", \"resultsFolder\": \"R\" }");
                Directory.CreateDirectory(Path.Combine(root, "Assets", "M", "Line"));
                File.WriteAllText(Path.Combine(root, "Assets", "M", "Line", "Line.unity"), "");
                Assert.AreEqual(Path.Combine(root, "R", "Line"), ResultsOutput.Folder(root, "Line"));
                Assert.AreEqual(Path.Combine(root, "R"), ResultsOutput.Folder(root, "NotAModel"));
                Assert.AreEqual(Path.Combine(root, "R"), ResultsOutput.Folder(root, ""));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void CreateMakesTheFolderASetUpSceneAndTheCard()
        {
            var m = SimuLeanModels.Create("Alpha", open: false, description: "A test line.");
            Assert.AreEqual(Models + "/Alpha", m.Folder);
            Assert.AreEqual(Models + "/Alpha/Alpha.unity", m.ScenePath);
            Assert.IsNotNull(m.Card);
            Assert.AreEqual("Alpha", m.Card.displayName);
            Assert.AreEqual("A test line.", m.Card.description);
            Assert.AreEqual(m.ScenePath, m.Card.scenePath);
            Assert.AreEqual("", m.Card.copiedFrom);
            Assert.IsNotEmpty(m.Card.created);
            Assert.AreEqual(1, SimuLeanModels.List().Count);
            Assert.AreSame(m.Card, SimuLeanModels.CardOf(m.ScenePath));

            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            try
            {
                Assert.IsTrue(scene.GetRootGameObjects().Any(r => r.GetComponentInChildren<UnitySimClock>(true) != null), "the scene is set up (clock)");
                Assert.IsFalse(scene.isDirty, "opening a model does not dirty it");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }

            Assert.Throws<ArgumentException>(() => SimuLeanModels.Create("alpha", open: false), "a taken name (any case)");
            Assert.Throws<ArgumentException>(() => SimuLeanModels.Create("a/b", open: false), "not a valid name");
            Assert.AreEqual("Alpha_2", SimuLeanModels.FreeName("Alpha"));
        }

        [Test]
        public void ACardFieldWrittenWithAppendKeepsItsText()
        {
            // a write replaced the whole field: a note added later lost what was there
            var m = SimuLeanModels.Create("Gamma", open: false);
            SimuLeanCommands.Card("assumptions", "One shift.", "Gamma");
            var added = (Newtonsoft.Json.Linq.JObject)SimuLeanCommands.Card("assumptions", "No breakdowns.", "Gamma", append: true);
            Assert.AreEqual("One shift.\nNo breakdowns.", m.Card.assumptions, added.ToString());
            Assert.AreEqual("One shift.", (string)added["previous"]);
            SimuLeanCommands.Card("assumptions", "Two shifts.", "Gamma");
            Assert.AreEqual("Two shifts.", m.Card.assumptions, "without append the text is replaced");
        }

        [Test]
        public void ANewModelUsesAFolderThatHoldsOnlyItsData()
        {
            // a folder made on disk with a data file, not yet imported by Unity (as a script would prepare it)
            SimuLeanModels.EnsureFolder(Models);
            string dataDir = Path.Combine(Directory.GetCurrentDirectory(), Models, "Crib");
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, "service.csv"), "minutes\n1.5\n2.5\n");
            var m = SimuLeanModels.Create("Crib", open: false);
            Assert.AreEqual(Models + "/Crib", m.Folder);
            Assert.IsTrue(File.Exists(Path.Combine(dataDir, "service.csv")), "the data stays");
            Assert.IsTrue(AssetDatabase.IsValidFolder(Models + "/Crib"));
            Assert.IsFalse(Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), Models, "Crib 1")), "no 'Crib 1' folder left behind");
            var ex = Assert.Throws<ArgumentException>(() => SimuLeanModels.Create("Crib", open: false), "a folder that holds a model is taken");
            StringAssert.Contains("already a model", ex.Message);
        }

        [Test]
        public void AModelMadeClosedHasItsViewsWiredInsideItsOwnScene()
        {
            // another open scene with a clock and a camera controller: the new model's views must not reference them
            // (Unity drops cross-scene references on save)
            var previous = SceneManager.GetActiveScene();
            var other = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var otherClock = new GameObject("OtherClock");
            SceneManager.MoveGameObjectToScene(otherClock, other);
            otherClock.AddComponent<UnitySimClock>();
            var otherCam = new GameObject("OtherCamera");
            SceneManager.MoveGameObjectToScene(otherCam, other);
            otherCam.AddComponent<Camera>();
            otherCam.AddComponent<SimCameraController>();
            Assert.IsTrue(EditorSceneManager.SaveScene(other, Temp + "/Other.unity"));
            SceneManager.SetActiveScene(other);
            try
            {
                var m = SimuLeanModels.Create("Closed", open: false);
                var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
                try
                {
                    T One<T>() where T : Component
                    {
                        var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToList();
                        Assert.AreEqual(1, all.Count, typeof(T).Name + " in the model's scene");
                        return all[0];
                    }
                    var clock = One<UnitySimClock>();
                    var cam = One<SimCameraController>();
                    var hud = One<SimHud>();
                    var panel = One<ElementInspector>();
                    One<SimVisualDetail>();
                    Assert.AreSame(clock, hud.simClock, "the HUD's clock");
                    Assert.AreSame(cam, hud.cameraController, "the HUD's camera");
                    Assert.AreSame(clock, panel.simClock, "the inspector panel's clock");
                    Assert.AreSame(cam, panel.cameraController, "the inspector panel's camera");
                    Assert.IsNotNull(cam.GetComponent<Camera>(), "the controller is on the scene's camera");
                }
                finally { EditorSceneManager.CloseScene(scene, true); }
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(other, true);
            }
        }

        [Test]
        public void DuplicateCopiesTheFolderUnderANewName()
        {
            var a = SimuLeanModels.Create("Alpha", open: false);
            var b = SimuLeanModels.Duplicate(a);
            Assert.AreEqual("Alpha_2", b.Name);
            Assert.IsTrue(File.Exists(b.ScenePath), b.ScenePath);
            Assert.IsFalse(File.Exists(b.Folder + "/Alpha.unity"), "the copied scene is renamed");
            Assert.AreEqual("Alpha_2", b.Card.displayName);
            Assert.AreEqual(b.ScenePath, b.Card.scenePath);
            Assert.AreNotEqual(AssetDatabase.AssetPathToGUID(a.CardPath), AssetDatabase.AssetPathToGUID(b.CardPath));
            Assert.AreEqual(2, SimuLeanModels.List().Count);
        }

        [Test]
        public void AModelOfATutorialIsToldApartUntilItIsDuplicated()
        {
            var own = SimuLeanModels.Create("Alpha", open: false);
            var made = SimuLeanModels.Create("Beta", open: false, tutorial: "Lists");
            Assert.IsFalse(own.FromTutorial);
            Assert.IsTrue(made.FromTutorial);
            Assert.IsTrue(SimuLeanModels.Rename(made, "Gamma").FromTutorial);
            Assert.IsFalse(SimuLeanModels.Duplicate(SimuLeanModels.Find("Gamma")).FromTutorial, "a copy to go on with is the person's own");
        }

        [Test]
        public void RenameMovesTheFolderSceneAndCard()
        {
            var a = SimuLeanModels.Create("Alpha", open: false);
            string cardGuid = AssetDatabase.AssetPathToGUID(a.CardPath);
            var b = SimuLeanModels.Rename(a, "Beta");
            Assert.AreEqual(Models + "/Beta/Beta.unity", b.ScenePath);
            Assert.IsTrue(File.Exists(b.ScenePath));
            Assert.IsFalse(AssetDatabase.IsValidFolder(Models + "/Alpha"));
            Assert.AreEqual("Beta", b.Card.displayName);
            Assert.AreEqual(b.ScenePath, b.Card.scenePath);
            Assert.AreEqual(cardGuid, AssetDatabase.AssetPathToGUID(b.CardPath), "the same card, moved");
            Assert.IsNull(SimuLeanModels.Find("Alpha"));
            Assert.Throws<ArgumentException>(() => SimuLeanModels.Rename(b, "bad/name"));
        }

        [Test]
        public void ACardFollowsItsSceneWhenTheSceneMoves()
        {
            var a = SimuLeanModels.Create("Gamma", open: false);
            // a model's folder moved by hand: its card is found at the new path and names it
            string moved = Models + "/Gamma/Delta.unity";
            Assert.IsEmpty(AssetDatabase.MoveAsset(a.ScenePath, moved));
            SimuLeanModels.SceneMoved(a.ScenePath, moved);
            Assert.AreEqual(moved, SimuLeanModels.CardOf(moved)?.scenePath, "the model's card names the moved scene");
            Assert.IsFalse(SimuLeanModels.FollowScene(SimuLeanModels.CardOf(moved), moved), "nothing to change the second time");

            // an example's card beside its scene (<folder>/<scene>/ModelCard.asset): saved with another path, it follows
            string scene = Temp + "/Example.unity";
            Assert.IsTrue(AssetDatabase.CopyAsset(moved, scene));
            var card = ScriptableObject.CreateInstance<SimuLeanModelCard>();
            card.scenePath = "Assets/Elsewhere/Example.unity";
            SimuLeanModels.EnsureFolder(Temp + "/Example");
            AssetDatabase.CreateAsset(card, SimuLeanModels.ExampleCardPath(scene));
            Assert.IsTrue(SimuLeanModels.FollowScene(SimuLeanModels.CardOf(scene), scene));
            Assert.AreEqual(scene, SimuLeanModels.CardOf(scene).scenePath);
        }

        [Test]
        public void AnExampleIsCopiedWithItsOwnAssetsAndThenNumbered()
        {
            // an example with an asset of its own folder (Ex_Data/Mat.mat) used by its scene
            string exFolder = Temp + "/Examples";
            SimuLeanModels.EnsureFolder(exFolder + "/Ex_Data");
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Hidden/InternalErrorShader"));
            AssetDatabase.CreateAsset(mat, exFolder + "/Ex_Data/Mat.mat");
            string exPath = exFolder + "/Ex.unity";
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(cube, ex);
            cube.GetComponent<MeshRenderer>().sharedMaterial = mat;
            Assert.IsTrue(EditorSceneManager.SaveScene(ex, exPath));
            EditorSceneManager.CloseScene(ex, true);

            var copy = SimuLeanModels.CopyExample(exPath, null, open: false);
            Assert.AreEqual("Ex", copy.Name);
            Assert.AreEqual(exPath, copy.Card.copiedFrom);
            Assert.AreEqual(1, SimuLeanModels.CopiesOf(exPath).Count);
            string copiedMat = copy.Folder + "/Ex_Data/Mat.mat";
            Assert.IsTrue(File.Exists(copiedMat), "the example's own folder is copied");
            var scene = EditorSceneManager.OpenScene(copy.ScenePath, OpenSceneMode.Additive);
            try
            {
                var r = scene.GetRootGameObjects().Select(g => g.GetComponent<MeshRenderer>()).First(x => x != null);
                Assert.AreEqual(copiedMat, AssetDatabase.GetAssetPath(r.sharedMaterial), "the copy uses the copied asset, not the example's");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }

            var again = SimuLeanModels.CopyExample(exPath, null, open: false);
            Assert.AreEqual("Ex_2", again.Name, "a new copy gets a numbered name");
            Assert.AreEqual(2, SimuLeanModels.CopiesOf(exPath).Count);
            Assert.IsTrue(File.Exists(exPath), "the example is left as it was");

            var examples = SimuLeanModels.Examples();
            Assert.IsEmpty(examples.Where(e => e.ScenePath.StartsWith(SimuLeanModels.TestScenesFolder)).Select(e => e.Name), "the scenes of the tests are not listed");
            Assert.IsFalse(examples.Any(e => e.ScenePath == SimuLeanTestRunner.NeutralScene), "the neutral scene is not an example");
        }

        [Test]
        public void TheExamplesOfAPackStayTogether()
        {
            var packs = SimuLeanModels.ExamplesWithNotInstalled().Where(e => e.Category == "Packs").ToList();
            CollectionAssert.AreEqual(packs.Select(e => e.Field).Distinct().OrderBy(f => f), packs.Select(e => e.Field).Where((f, i) => i == 0 || packs[i - 1].Field != f), "each pack once, in order");
            foreach (var pack in packs.GroupBy(e => e.Field)) CollectionAssert.AreEqual(pack.Select(e => e.Name).OrderBy(n => n), pack.Select(e => e.Name), pack.Key + " by name");
        }

        [Test]
        public void EveryPublishedCardNamesItsAuthors()
        {
            var cards = AssetDatabase.FindAssets("t:SimuLeanModelCard", new[] { "Assets/SimuLean.Unity", LibraryModels.PacksRoot.TrimEnd('/') }.Where(AssetDatabase.IsValidFolder).ToArray())
                .Select(g => AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(AssetDatabase.GUIDToAssetPath(g))).ToList();
            Assert.IsNotEmpty(cards);
            Assert.IsEmpty(cards.Where(c => c.author != "Javier Pernas-Álvarez and Diego Crespo-Pereira").Select(c => $"{AssetDatabase.GetAssetPath(c)}: '{c.author}'"));
        }

        [Test]
        public void ACopyNamesTheExampleAssetsItsSceneUsesAsCopies()
        {
            // an example whose scene uses an asset of its own folder, and an asset there it does not use
            string exFolder = Temp + "/Examples";
            SimuLeanModels.EnsureFolder(exFolder + "/Own_Data");
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Hidden/InternalErrorShader");
            var used = new Material(shader);
            AssetDatabase.CreateAsset(used, exFolder + "/Own_Data/Used.mat");
            AssetDatabase.CreateAsset(new Material(shader), exFolder + "/Own_Data/Unused.mat");
            string exPath = exFolder + "/Own.unity";
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(cube, ex);
            cube.GetComponent<MeshRenderer>().sharedMaterial = used;
            Assert.IsTrue(EditorSceneManager.SaveScene(ex, exPath));
            EditorSceneManager.CloseScene(ex, true);

            SimuLeanModels.CopyExample(exPath, null, false, out var own);
            CollectionAssert.AreEqual(new[] { exFolder + "/Own_Data/Used.mat" }, own,
                                      "the copied scene uses the copy of Used.mat (a new GUID): said, so it is never written back over the example");
        }

        // a scene with a table file of its own folder, named twice, and one of another folder
        private static void AddTables(Scene scene, string own, string elsewhere)
        {
            var go = new GameObject("Tables");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<UnityDataTable>().fileName = own;
            go.AddComponent<UnitySource>().tableSource = "naval:blocks;interval=13:" + own;
            var other = new GameObject("Shared");
            SceneManager.MoveGameObjectToScene(other, scene);
            other.AddComponent<UnityDataTable>().fileName = elsewhere;
        }

        private static (string own, string source, string elsewhere) TablesOf(string scenePath)
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            try
            {
                GameObject Named(string n) => scene.GetRootGameObjects().First(g => g.name == n);
                return (Named("Tables").GetComponent<UnityDataTable>().fileName, Named("Tables").GetComponent<UnitySource>().tableSource, Named("Shared").GetComponent<UnityDataTable>().fileName);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [Test]
        public void ACopiedExampleReadsItsOwnTables()
        {
            string exFolder = Temp + "/Examples of tables", exPath = exFolder + "/Ex.unity", elsewhere = Temp + "/Shared/Rates.csv";
            SimuLeanModels.EnsureFolder(exFolder + "/Ex");
            File.WriteAllText(exFolder + "/Ex/Blocks.csv", "block,t\nA,1\n");
            AssetDatabase.ImportAsset(exFolder + "/Ex/Blocks.csv");
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            AddTables(ex, exFolder + "/Ex/Blocks.csv", elsewhere);
            Assert.IsTrue(EditorSceneManager.SaveScene(ex, exPath));
            EditorSceneManager.CloseScene(ex, true);
            byte[] example = File.ReadAllBytes(exPath);

            var copy = SimuLeanModels.CopyExample(exPath, "Mine", false, out var own);
            string table = copy.Folder + "/Ex/Blocks.csv";
            Assert.IsTrue(File.Exists(table));
            var read = TablesOf(copy.ScenePath);
            Assert.AreEqual(table, read.own);
            Assert.AreEqual("naval:blocks;interval=13:" + table, read.source, "also inside a longer text");
            Assert.AreEqual(elsewhere, read.elsewhere, "a file that was not copied is read where it is");
            CollectionAssert.Contains(own, exFolder + "/Ex/Blocks.csv", "told as one of the files the copy has its own of");
            CollectionAssert.AreEqual(example, File.ReadAllBytes(exPath), "the example is left as it was");
        }

        [Test]
        public void ADuplicatedOrRenamedModelReadsItsOwnTables()
        {
            var a = SimuLeanModels.Create("Alpha", open: false);
            File.WriteAllText(a.Folder + "/Rates.csv", "t\n1\n");
            AssetDatabase.ImportAsset(a.Folder + "/Rates.csv");
            string elsewhere = Temp + "/Shared/Rates.csv";
            var scene = EditorSceneManager.OpenScene(a.ScenePath, OpenSceneMode.Additive);
            AddTables(scene, a.Folder + "/Rates.csv", elsewhere);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            EditorSceneManager.CloseScene(scene, true);

            var b = SimuLeanModels.Duplicate(a, "Beta");
            Assert.AreEqual((b.Folder + "/Rates.csv", "naval:blocks;interval=13:" + b.Folder + "/Rates.csv", elsewhere), TablesOf(b.ScenePath));
            Assert.AreEqual(a.Folder + "/Rates.csv", TablesOf(a.ScenePath).own, "the model duplicated keeps its own");

            var c = SimuLeanModels.Rename(b, "Gamma");
            Assert.AreEqual((c.Folder + "/Rates.csv", "naval:blocks;interval=13:" + c.Folder + "/Rates.csv", elsewhere), TablesOf(c.ScenePath));

            // renamed while it is open: its scene is saved with the new paths, not read again from its file
            scene = EditorSceneManager.OpenScene(c.ScenePath, OpenSceneMode.Additive);
            var d = SimuLeanModels.Rename(c, "Delta");
            Assert.IsFalse(SceneManager.GetSceneByPath(d.ScenePath).isDirty);
            Assert.AreEqual(d.Folder + "/Rates.csv", scene.GetRootGameObjects().First(g => g.name == "Tables").GetComponent<UnityDataTable>().fileName);
            EditorSceneManager.CloseScene(scene, true);
            Assert.AreEqual(d.Folder + "/Rates.csv", TablesOf(d.ScenePath).own);
        }

        // ── deleting ─────────────────────────────────────────────────────────

        private static Newtonsoft.Json.Linq.JObject Command(string action, string model = "", string newName = "")
            => Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models(action, model, newName, open: false));

        private static void AssertKept(string model, string why)
        {
            var e = Assert.Catch<Exception>(() => SimuLeanCommands.Models("delete", model));
            StringAssert.Contains(why, e.Message);
            StringAssert.Contains("nothing was deleted", e.Message);
            Assert.IsNotNull(SimuLeanModels.Find(model), "kept: " + e.Message);
        }

        [Test]
        public void DeleteTakesAwayAModelThatTheCommandsMade()
        {
            Command("new", "Alpha");
            Command("duplicate", "Alpha", "Beta");
            SimuLeanCommands.Card("represents", "A line.", "Alpha");   // what a command writes in it later is the commands' too
            var gone = Command("delete", "Alpha");
            Assert.AreEqual("Alpha", (string)gone["deleted"], gone.ToString());
            StringAssert.Contains("trash", (string)gone["to"]);
            Assert.IsFalse(Directory.Exists(Models + "/Alpha"));
            Assert.IsTrue(File.Exists(Models + "/Beta/Beta.unity"), "only the one named");
            // followed through a rename of the commands
            Command("rename", "Beta", "Gamma");
            Command("delete", "Gamma");
            Assert.IsFalse(Directory.Exists(Models + "/Gamma"));
        }

        [Test]
        public void DeleteRefusesAModelThatTheCommandsDidNotMake()
        {
            var m = SimuLeanModels.Create("Users", open: false);
            AssertKept("Users", "was not made by simulean_models");
            SimuLeanCommands.RecordAgentScene(m.ScenePath);   // opened by the commands, which saves it but does not make it theirs
            AssertKept("Users", "having opened it does not count");
            StringAssert.Contains("an example is never deleted", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("delete", example: "Road_Map")).Message);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("delete"));
            // a title is not a name: two models may have the same
            Command("new", "Own");
            SimuLeanModels.SetCardField(SimuLeanModels.Find("Own").Card, "displayName", "The line");
            StringAssert.Contains("Give its name", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("delete", "The line")).Message);
            Assert.IsNotNull(SimuLeanModels.Find("Own"));
        }

        [Test]
        public void DeleteDoesNotTrustAListLeftByAnotherSession()
        {
            Command("new", "Alpha");
            var list = Newtonsoft.Json.Linq.JObject.Parse(SessionState.GetString(AgentModels.Key, ""));
            list["owner"] = "another project or session";
            SessionState.SetString(AgentModels.Key, list.ToString());
            AssertKept("Alpha", "was not made by simulean_models");
        }

        [Test]
        public void DeleteRefusesAnotherModelWithTheNameOfOneTheCommandsMade()
        {
            Command("new", "Alpha");
            AssetDatabase.DeleteAsset(Models + "/Alpha");
            // made again at the same path, Unity gives its files the identity of those deleted: their contents tell
            SimuLeanModels.Create("Alpha", open: false);
            AssertKept("Alpha", "2 files that these commands did not write");
            // brought from elsewhere to that place, it has its own
            AssetDatabase.DeleteAsset(Models + "/Alpha");
            SimuLeanModels.Rename(SimuLeanModels.Create("Beta", open: false), "Alpha");
            AssertKept("Alpha", "another one in its place");
        }

        [Test]
        public void DeleteRefusesAModelRenamedOutsideTheCommands()
        {
            Command("new", "Alpha");
            SimuLeanModels.Rename(SimuLeanModels.Get("Alpha"), "Beta");
            AssertKept("Beta", "moved or renamed outside them");
        }

        [Test]
        public void DeleteRefusesAModelWithSomebodysFileOrChange()
        {
            Command("new", "Alpha");
            File.WriteAllText(Models + "/Alpha/Notes.txt", "mine");
            AssertKept("Alpha", "a file that these commands did not write, or that changed since they did: Notes.txt");
            Command("duplicate", "Alpha", "Beta");
            // a rename does not make the file the commands'
            Command("rename", "Alpha", "Gamma");
            AssertKept("Gamma", "Notes.txt");

            Command("new", "Delta");
            var scene = EditorSceneManager.OpenScene(Models + "/Delta/Delta.unity", OpenSceneMode.Additive);
            SceneManager.MoveGameObjectToScene(new GameObject("By hand"), scene);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            EditorSceneManager.CloseScene(scene, true);
            AssertKept("Delta", "Delta.unity");

            // a folder that held somebody's data before the model was made in it
            SimuLeanModels.EnsureFolder(Models + "/Orders");
            File.WriteAllText(Models + "/Orders/Orders.csv", "t\n1\n");
            AssetDatabase.ImportAsset(Models + "/Orders/Orders.csv");
            Command("new", "Orders");
            AssertKept("Orders", "Orders.csv");
        }

        // a model open and active, as beside a person: closed at the end without saving
        private static void WithOpen(string model, Action<Scene> work)
        {
            var host = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.OpenScene($"{Models}/{model}/{model}.unity", OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                work(scene);
            }
            finally
            {
                if (host.IsValid()) SceneManager.SetActiveScene(host);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        // what the editor does with a click and an edit of a person
        private static void EditByHand(Scene scene) => EditByHand(scene, true);

        private static void EditByHand(Scene scene, bool click)
        {
            if (click) Undo.IncrementCurrentGroup();
            var go = new GameObject("By hand");
            SceneManager.MoveGameObjectToScene(go, scene);
            Undo.RegisterCreatedObjectUndo(go, "By hand");
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private const string ByHand = "was changed in the editor outside these commands";

        [Test]
        public void DeleteRefusesAModelWorkedOnInTheEditorAndSavedByACommand()
        {
            Command("new", "Alpha");
            Command("list");   // the last command leaves another scene in front, as after action=neutral
            WithOpen("Alpha", scene => { EditByHand(scene); Command("save"); });
            AssertKept("Alpha", ByHand);
            Command("rename", "Alpha", "Beta");
            AssertKept("Beta", ByHand);
        }

        [Test]
        public void DeleteRefusesAModelWorkedOnBetweenTheEditsOfTheCommands()
        {
            foreach (bool click in new[] { true, false })   // from a menu Unity may start no undo group
            {
                string model = click ? "Alpha" : "Beta";
                Command("new", model);
                WithOpen(model, scene =>
                {
                    SimuLeanCommands.AddElement("Source", "In");
                    Assert.IsTrue(scene.isDirty, "left unsaved, as between two edits");
                    EditByHand(scene, click);
                    SimuLeanCommands.AddElement("Sink", "Out");
                    Command("save");
                });
                AssertKept(model, ByHand);
            }
        }

        [Test]
        public void DeleteRefusesAModelWorkedOnAfterACommandInPlay()
        {
            Command("new", "Alpha");
            Command("new", "Beta");
            void Played(string model, Action<Scene> after) => WithOpen(model, scene =>
            {
                SimuLeanCommands.AddElement("Source", "In");
                AgentModels.InPlay = () => true;
                Command("list");
                AgentModels.InPlay = () => EditorApplication.isPlaying;
                after(scene);
                Command("save");
            });
            Played("Alpha", EditByHand);
            AssertKept("Alpha", ByHand);
            Played("Beta", _ => { });
            Command("delete", "Beta");
            Assert.IsNull(SimuLeanModels.Find("Beta"), "nobody touched it: Play alone is no change");
        }

        [Test]
        public void DeleteRefusesAModelWhoseCardWasBeingWritten()
        {
            Command("new", "Alpha");
            var card = SimuLeanModels.Find("Alpha").Card;
            card.assumptions = "Typed in the inspector, not saved yet.";
            EditorUtility.SetDirty(card);
            SimuLeanCommands.Card("represents", "A line.", "Alpha");   // saves the card, with the text typed
            AssertKept("Alpha", ByHand);
        }

        [UnityTest]
        public IEnumerator DeleteTakesAwayAModelEditedByCommandsOnly()
        {
            var edits = new Action[]
            {
                () => SimuLeanCommands.AddElement("Source", "In"),
                () => SimuLeanCommands.AddElement("Sink", "Out"),
                () => SimuLeanCommands.AddElement("Tank", "Vat", 5),   // its view sets the level's scale by itself
                () => SimuLeanCommands.AddTeam("Crew", 2),             // and draws its members, which are not saved
                () => SimuLeanCommands.Connect("In", "Out"),
                () => Command("save"),
                () => Command("save"),
                () => SimuLeanCommands.Set("In", "itemsPerArrival", "2"),
                () => SimuLeanRecordCommands.RecordShot(shot: "Wide", framing: "fixed", position: "0,20,-20", rotation: "45,0,0", seconds: "4"),   // it places a Recorder with a command of its own
                () => SimuLeanEditCommands.Remove("Crew"),
                () => SimuLeanCommands.Card("description", "A trial"),
                () => Command("save"),
            };
            Command("new", "Alpha");
            var host = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.OpenScene(Models + "/Alpha/Alpha.unity", OpenSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            for (int n = 0; n < edits.Length; n++)
            {
                edits[n]();
                for (int i = 0; i < 6; i++) yield return null;   // the views follow in the next updates
                if (n % 3 == 2) RunWhatIsLeftForLater();   // with the editor in the background it waits, for some or for all
                Undo.SetCurrentGroupName("Edit " + n);           // Unity gives a command's undo group another name later
            }
            SceneManager.SetActiveScene(host);
            EditorSceneManager.CloseScene(scene, true);
            EditorUtility.UnloadUnusedAssetsImmediate();   // as opening another scene does
            Command("delete", "Alpha");
            Assert.IsNull(SimuLeanModels.Find("Alpha"));
        }

        // as Unity does at the next update, or when somebody comes back to an editor in the background
        private static void RunWhatIsLeftForLater()
        {
            var calls = EditorApplication.delayCall;
            EditorApplication.delayCall = null;
            calls?.Invoke();
        }

        [Test]
        public void DeleteKnowsWhatACommandLeftForLaterFromWhatSomebodyDidBeforeIt()
        {
            foreach (bool somebody in new[] { false, true })
            {
                string model = somebody ? "Beta" : "Alpha";
                Command("new", model);
                WithOpen(model, scene =>
                {
                    // as a component that builds its parts after a change in it
                    EditorApplication.delayCall += () => EditByHand(scene, false);
                    SimuLeanCommands.AddElement("Source", "In");
                    if (somebody) EditByHand(scene, false);
                    RunWhatIsLeftForLater();
                    Command("save");
                });
                if (somebody) AssertKept(model, ByHand);
                else Command("delete", model);
            }
            Assert.IsNull(SimuLeanModels.Find("Alpha"));
        }

        [Test]
        public void DeleteRefusesAModelWhereSomebodyMadeTheSameAsTheCommandBefore()
        {
            Command("new", "Alpha");
            WithOpen("Alpha", scene =>
            {
                SimuLeanCommands.AddElement("Source", "In");
                string undo = Undo.GetCurrentGroupName();
                EditByHand(scene, false);
                Undo.SetCurrentGroupName(undo);   // the menu's item works in the same undo group, and calls it the same
                SimuLeanCommands.AddElement("Sink", "Out");
                Command("save");
            });
            AssertKept("Alpha", ByHand);
        }

        [Test]
        public void DeleteRefusesAModelWhateverSomebodyChangedInIt()
        {
            var changes = new (string what, Action<GameObject> change)[]
            {
                ("moved", go => go.transform.position += Vector3.right),
                ("a value", go => { var s = go.GetComponent<UnitySource>(); Undo.RecordObject(s, "Set"); s.itemsPerArrival++; Undo.FlushUndoRecordObjects(); }),
                ("marked", go => EditorUtility.SetDirty(go.GetComponent<UnitySource>())),
                ("removed", go => Undo.DestroyObjectImmediate(go)),
                ("reordered", go => new GameObject("Other").transform.SetParent(go.transform.parent)),
                ("switched off", go => { Undo.RecordObject(go, "Off"); go.SetActive(false); Undo.FlushUndoRecordObjects(); }),
            };
            for (int i = 0; i < changes.Length; i++)
            {
                string model = "Model " + i;
                Command("new", model);
                WithOpen(model, scene =>
                {
                    SimuLeanCommands.AddElement("Source", "In");
                    changes[i].change(GameObject.Find("In"));
                    Command("save");
                });
                var e = Assert.Catch<Exception>(() => SimuLeanCommands.Models("delete", model), changes[i].what);
                StringAssert.Contains(ByHand, e.Message, changes[i].what);
            }
        }

        // a model of the commands with a material of its own, copied from one of the user's
        private static Material WithMaterial(string model)
        {
            if (SimuLeanModels.Find("Users") == null)
            {
                var users = SimuLeanModels.Create("Users", open: false);
                AssetDatabase.CreateAsset(new Material(Shader.Find("Universal Render Pipeline/Lit")), users.Folder + "/Paint.mat");
            }
            Command("duplicate", "Users", model);
            return AssetDatabase.LoadAssetAtPath<Material>($"{Models}/{model}/Paint.mat");
        }

        [Test]
        public void DeleteRefusesAModelWithAnAssetChangedAndNotSaved()
        {
            var paint = WithMaterial("Alpha");
            WithMaterial("Beta");
            Undo.RecordObject(paint, "Colour");
            paint.color = Color.red;
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(paint);
            AssertKept("Alpha", ByHand);
            Command("delete", "Beta");
            Assert.IsNull(SimuLeanModels.Find("Beta"), "nobody touched its material");
        }

        [Test]
        public void DeleteRefusesAModelWhoseHudSomebodyKeptFromPlay()
        {
            Command("new", "Alpha");
            WithOpen("Alpha", scene =>
            {
                var hud = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SimHud>(true)).First();
                SimHud.KeepProfile(hud);
                typeof(HudProfileKeeper).GetMethod("OnPlayMode", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                                        .Invoke(null, new object[] { PlayModeStateChange.EnteredEditMode });
                AgentModels.After(null);   // back from Play, what the components built is noted
                Command("save");
            });
            AssertKept("Alpha", ByHand);
        }

        [Test]
        public void DeleteRefusesAModelWithAnAssetChangedInPlay()
        {
            var paint = WithMaterial("Alpha");
            AgentModels.InPlay = () => true;
            paint.color = Color.red;
            EditorUtility.SetDirty(paint);
            Command("list");
            AgentModels.InPlay = () => EditorApplication.isPlaying;
            AssertKept("Alpha", ByHand);
        }

        [Test]
        public void DeleteRefusesAnOpenModel()
        {
            Command("new", "Alpha");
            WithOpen("Alpha", scene =>
            {
                AssertKept("Alpha", "is open: nothing was deleted. Close it first");
                SimuLeanCommands.AddElement("Source", "In");
                AssertKept("Alpha", "has unsaved changes");
            });
            Command("delete", "Alpha");
            Assert.IsNull(SimuLeanModels.Find("Alpha"), "closed, it goes");
        }

        [Test]
        public void DeleteRefusesAModelWhoseFilesAnotherOneUses()
        {
            Command("new", "Alpha");
            var other = SimuLeanModels.Create("Reader", open: false);
            SimuLeanModels.SetCardField(other.Card, "assumptions", $"Its rates are those of {Models}/Alpha/Rates.csv.");
            AssertKept("Alpha", "'Reader' uses files of 'Alpha'");
        }

        [Test]
        public void DeleteDoesNotTakeAModelForAnotherWhoseNameGoesOn()
        {
            Command("new", "Alpha");
            Command("new", "Alpha 2");   // its card says where its scene is
            Command("delete", "Alpha");
            Assert.IsNull(SimuLeanModels.Find("Alpha"));
            Assert.IsNotNull(SimuLeanModels.Find("Alpha 2"));
            // the folder named and no more is the model's, with a longer name beside it too
            Command("new", "Alpha");
            var other = SimuLeanModels.Create("Reader", open: false);
            SimuLeanModels.SetCardField(other.Card, "assumptions", $"Its rates are in {Models}/Alpha 2 and in {Models}/Alpha as they were.");
            AssertKept("Alpha", "'Reader' uses files of 'Alpha'");
            AssertKept("Alpha 2", "'Reader' uses files of 'Alpha 2'");
        }

        [Test]
        public void APathIsFoundHoweverASceneWritesItsLetters()
        {
            const string from = "Assets/Modèles/Ligne Fenêtre", to = "Assets/Modèles/Œuvre";
            var folders = new[] { (from, to) };
            string Of(string text) => PathsInText.Repoint(text, folders);
            Assert.AreEqual("fileName: \"Assets/Mod\\u00E8les/\\u0152uvre/T.csv\"", Of("fileName: \"Assets/Mod\\xE8les/Ligne Fen\\xEAtre/T.csv\""), "a scene");
            Assert.AreEqual("\"Assets/Mod\\u00E8les/\\u0152uvre/T.csv\"", Of("\"Assets/Mod\\u00e8les/Ligne Fen\\u00eaTRE/T.csv\""), "a layout, in another case");
            Assert.AreEqual(to + "/T.csv", Of(from + "/T.csv"), "the text as it is");
            Assert.AreEqual("\"A\\nAssets/New/T.csv\"", PathsInText.Repoint("\"A\\nAssets/Old/T.csv\"", new[] { ("Assets/Old", "Assets/New") }), "after a line break written as an escape");
            Assert.AreEqual("\"C:\\\\nAssets/Old/T.csv\"", PathsInText.Repoint("\"C:\\\\nAssets/Old/T.csv\"", new[] { ("Assets/Old", "Assets/New") }), "a folder called nAssets is another");
            // a letter written as an escape goes on with the name: it is not a folder's end
            var plan = new[] { ("Assets/Plan", "Assets/New") };
            Assert.AreEqual("\"Assets/Plan\\xE8te/T.csv\"", PathsInText.Repoint("\"Assets/Plan\\xE8te/T.csv\"", plan));
            Assert.AreEqual("\"Assets/Plan\\u00E8te/T.csv\"", PathsInText.Repoint("\"Assets/Plan\\u00E8te/T.csv\"", plan));
            Assert.AreEqual("Assets/New\\xls/T.csv", PathsInText.Repoint("Assets/Plan\\xls/T.csv", plan), "a folder whose name starts by x");
            Assert.IsFalse(PathsInText.Names("\"Assets/Plan\\xE8te/T.csv\"", "Assets/Plan"));
            Assert.IsTrue(PathsInText.Names("Assets\\Plan\\T.csv", "Assets/Plan"));
            Assert.IsTrue(PathsInText.Names("\"Assets/Mod\\xE8les/Ligne Fen\\xEAtre/T.csv\"", from));
            Assert.IsFalse(PathsInText.Names("\"Assets/Mod\\xE8les/Ligne Fenetre/T.csv\"", from));
        }

        [Test]
        public void AModelInAFolderWithAnAccentReadsItsOwnTablesWhenItIsCopied()
        {
            SimuLeanModels.ModelsFolderOverride = Temp + "/Modèles";
            var a = SimuLeanModels.Create("Line", open: false);
            File.WriteAllText(a.Folder + "/Rates.csv", "t\n1\n");
            AssetDatabase.ImportAsset(a.Folder + "/Rates.csv");
            var scene = EditorSceneManager.OpenScene(a.ScenePath, OpenSceneMode.Additive);
            AddTables(scene, a.Folder + "/Rates.csv", Temp + "/Shared/Rates.csv");
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            EditorSceneManager.CloseScene(scene, true);
            StringAssert.Contains("Mod\\xE8les/Line/Rates.csv", File.ReadAllText(a.ScenePath), "how Unity writes it");
            var b = SimuLeanModels.Duplicate(a, "Line 2");
            Assert.AreEqual(b.Folder + "/Rates.csv", TablesOf(b.ScenePath).own);
            Assert.AreEqual(a.Folder + "/Rates.csv", TablesOf(a.ScenePath).own);
            CollectionAssert.IsEmpty(SimuLeanModels.UsersOf(a), "the copy reads nothing of it");
        }

        [Test]
        public void TheListOfModelsIsShortUnlessAskedInFull()
        {
            Command("new", "Alpha");
            SimuLeanModels.SetCardField(SimuLeanModels.Find("Alpha").Card, "description", "A line of two stations. It is studied for its buffer.");
            var list = Command("list");
            var full = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("list", detail: "full"));
            Assert.AreEqual("A line of two stations.", (string)list["models"].Single()["description"]);
            StringAssert.Contains("studied for its buffer", full["models"].ToString());
            CollectionAssert.AreEquivalent(full["examples"].Select(e => (string)e["name"]), list["examples"].Select(e => (string)e["name"]), "every example is in it");
            string text = list.ToString(Newtonsoft.Json.Formatting.None);
            Assert.Less(text.Length, 12000, "an answer that a caller can read whole");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("list", detail: "long"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("save", detail: "full"));
        }

        [Test]
        public void ADescriptionIsCutAtItsFirstSentenceOrAWord()
        {
            Assert.AreEqual("Fills 1 L. bottles, e.g. of milk.", SimuLeanCommands.Start("Fills 1 L. bottles, e.g. of milk. Then packs them."));
            Assert.AreEqual("No full stop", SimuLeanCommands.Start("No full stop"));
            Assert.AreEqual("one two…", SimuLeanCommands.Start("one two three", 10));
        }

        [Test]
        public void AnExamplesCardIsReadForItsSceneAndGoesWithACopy()
        {
            // an example's card lives in its own folder <Example>/ (examples share their folder)
            string exFolder = Temp + "/Examples";
            SimuLeanModels.EnsureFolder(exFolder + "/Ex");
            string exPath = exFolder + "/Ex.unity";
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Assert.IsTrue(EditorSceneManager.SaveScene(ex, exPath));
            EditorSceneManager.CloseScene(ex, true);
            var exCard = ScriptableObject.CreateInstance<SimuLeanModelCard>();
            exCard.displayName = "An example"; exCard.description = "What it shows."; exCard.author = "SimuLean";
            exCard.kpis = "out=Exit.input"; exCard.assumptions = "One shift.";
            AssetDatabase.CreateAsset(exCard, exFolder + "/Ex/" + SimuLeanModelCard.FileName);
            Assert.AreEqual(exFolder + "/Ex/" + SimuLeanModelCard.FileName, SimuLeanModels.ExampleCardPath(exPath));
            Assert.AreSame(exCard, SimuLeanModels.CardOf(exPath), "the example scene's card (simulean_card, simulean_model info)");

            var copy = SimuLeanModels.CopyExample(exPath, null, open: false);
            Assert.AreEqual(copy.CardPath, AssetDatabase.GetAssetPath(copy.Card), "the copy's card sits beside its scene");
            Assert.AreEqual(exPath, copy.Card.copiedFrom);
            Assert.AreEqual("What it shows.", copy.Description, "the example's text goes with the copy");
            Assert.AreEqual("out=Exit.input", copy.Card.kpis);
            Assert.AreEqual("One shift.", copy.Card.assumptions);
            Assert.AreEqual(copy.ScenePath, copy.Card.scenePath);
            Assert.IsFalse(AssetDatabase.IsValidFolder(copy.Folder + "/Ex"), "no stale copy of the example's card");
            Assert.AreSame(copy.Card, SimuLeanModels.CardOf(copy.ScenePath));
            Assert.AreEqual("An example", exCard.displayName, "the example's card is left as it was");
        }

        [Test, RequiresPack(SimuLeanPacks.Roads)]
        public void TheExamplesOfTheRepositoryAreListedWithTheirCard()
        {
            var roads = SimuLeanModels.Examples().FirstOrDefault(e => e.Name == "Road_Map");
            Assert.IsNotNull(roads?.Card, "listed, with its card");
            Assert.IsFalse(string.IsNullOrWhiteSpace(roads.Description));
            Assert.AreNotEqual(roads.Name, roads.DisplayName);
        }

        [Test]
        public void ASceneOfTheTestsIsFoundByItsPathAndByNoName()
        {
            string path = SimuLeanModels.TestScenesFolder + "/05_Workshop.unity";
            Assert.AreEqual(path, SimuLeanCommands.ExampleNamed(path).ScenePath);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.ExampleNamed("05_Workshop"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.ExampleNamed(SimuLeanModels.TestScenesFolder + "/None.unity"));
        }

        [Test]
        public void ATemplateIsKeptWithItsModelAndListedByTheCard()
        {
            var m = SimuLeanModels.Create("Kept", open: true);
            File.WriteAllText(m.Folder + "/Lines.csv", "n,x\n1,4\n2,8\n");
            string ops = "[{\"op\": \"each\", \"rows\": \"Lines.csv\", \"save\": \"Queues\", \"do\": [{\"op\": \"add\", \"type\": \"Queue\", " +
                         "\"name\": \"Q${n}\", \"x\": \"${x}\", \"set\": {\"capacity\": 5}}]}]";
            SimuLeanCommands.Apply(ops, true);
            Assert.IsFalse(Directory.Exists(m.Folder + "/Templates"), "validateOnly keeps nothing");
            var a = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Apply(ops));
            Assert.AreEqual(m.Folder + "/Templates/Queues.json", (string)a["templates"][0]["saved"], a.ToString());
            var record = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(m.Folder + "/Templates/Queues.json"));
            Assert.AreEqual("Templates/Queues.csv", (string)record["template"]["rows"], "the record has its own copy of the table");
            Assert.AreEqual(File.ReadAllText(m.Folder + "/Lines.csv"), File.ReadAllText(m.Folder + "/Templates/Queues.csv"));
            var card = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Card());
            Assert.AreEqual("Queues", (string)card["templates"][0]["name"], card.ToString());
            Assert.AreEqual(2, (int)card["templates"][0]["objects"]);
            // a joined list's table is kept too
            File.WriteAllText(m.Folder + "/Parts.csv", "part\na\nb\n");
            SimuLeanCommands.Apply("[{\"op\": \"each\", \"count\": 1, \"save\": \"Joined\", \"let\": {\"all\": {\"rows\": \"Parts.csv\", \"text\": \"${part}\"}}, " +
                                   "\"do\": [{\"op\": \"add\", \"type\": \"Queue\", \"name\": \"J${all}\", \"x\": 20}]}]");
            Assert.IsTrue(File.Exists(m.Folder + "/Templates/Joined_Parts.csv"));
            StringAssert.Contains("Templates/Joined_Parts.csv", File.ReadAllText(m.Folder + "/Templates/Joined.json"));
            // the record can be applied elsewhere as it is: its rows are found beside the model
            Assert.AreEqual(2, EditTemplates.Expand(new Newtonsoft.Json.Linq.JArray(record["template"]), m.Folder).Uses[0].Rows);
        }

        [Test]
        public void TheCardRoundTrips()
        {
            var m = SimuLeanModels.Create("Alpha", open: false);
            SimuLeanModels.SetCardField(m.Card, "kpis", "out=Exit.input; wip=Buffer.content_avg");
            SimuLeanModels.SetCardField(m.Card, "Represents", "A two-station line.");
            var reread = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(m.CardPath);
            Assert.AreEqual("out=Exit.input; wip=Buffer.content_avg", reread.kpis);
            Assert.AreEqual("A two-station line.", reread.Get("represents"));
            var all = reread.ToDictionary();
            Assert.AreEqual(SimuLeanModelCard.Fields.Count, all.Count);
            Assert.IsTrue(all.ContainsKey("assumptions") && all.ContainsKey("copiedFrom"));
            Assert.Throws<ArgumentException>(() => SimuLeanModels.SetCardField(m.Card, "created", "never"), "kept by SimuLean");
            Assert.Throws<ArgumentException>(() => SimuLeanModels.SetCardField(m.Card, "colour", "blue"), "no such field");
            Assert.IsTrue(File.ReadAllText(m.CardPath).Contains("A two-station line."), "saved to the asset");
        }

        [Test]
        public void NewEchoesItsDefaultsInWordsAndTheCardGivesTheTextItReplaced()
        {
            var made = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("new", "Delta", open: false));
            StringAssert.StartsWith("none", (string)made["settings"]["warmup"], "no warm-up in words: " + made);
            StringAssert.Contains("headless runs and studies use seeds 1..N", (string)made["settings"]["seed"]);
            var first = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Card("represents", "A line.", "Delta"));
            var second = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Card("represents", "Two lines.", "Delta"));
            Assert.AreEqual("A line.", (string)second["previous"], "the overwritten text: " + second);
            Assert.IsNotNull(first["previous"]);
            Assert.AreEqual(Newtonsoft.Json.Linq.JTokenType.Null, Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Card(model: "Delta"))["previous"].Type, "a read replaces nothing");
        }

        /// <summary><c>simulean_models action=discard</c>: the open model back to its file, under the rule of <c>save</c>.</summary>
        [Test]
        public void DiscardRefusesWhatTheCommandsDidNotOpen()
        {
            var host = SceneManager.GetActiveScene();
            StringAssert.Contains("not one of the project's models", Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("discard")).Message);
            var m = SimuLeanModels.Create("Epsilon", open: false);
            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var clean = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("discard"));
                Assert.IsFalse((bool)clean["discarded"], "nothing to discard: " + clean);
                SceneManager.MoveGameObjectToScene(new GameObject("EpsilonEdit"), scene);
                EditorSceneManager.MarkSceneDirty(scene);
                SessionStateForget(m.ScenePath);
                StringAssert.Contains("someone else's", Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("discard")).Message);
                SimuLeanCommands.RecordAgentScene(m.ScenePath);
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("discard", "Alpha"), "the open model only");
                // another scene open beside it would close with it
                StringAssert.Contains("other scenes", Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("discard")).Message);
                Assert.IsTrue(scene.isDirty, "nothing was discarded");
            }
            finally
            {
                if (host.IsValid()) SceneManager.SetActiveScene(host);
                SessionStateForget(m.ScenePath);
            }
        }

        /// <summary><c>simulean_models action=save</c>: only the open model, only when the
        /// commands created or opened it in this editor session; never another scene.</summary>
        [Test]
        public void SaveSavesOnlyAModelTheCommandsOpened()
        {
            var host = SceneManager.GetActiveScene();
            var notAModel = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save"));
            StringAssert.Contains("not one of the project's models", notAModel.Message);

            var m = SimuLeanModels.Create("Gamma", open: false);
            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var clean = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("save"));
                Assert.IsFalse((bool)clean["saved"], "nothing to save: " + clean);

                var go = new GameObject("GammaEdit");
                SceneManager.MoveGameObjectToScene(go, scene);
                EditorSceneManager.MarkSceneDirty(scene);
                // not opened through the commands in this session: its changes may be someone else's
                SessionStateForget(m.ScenePath);
                var e = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save"));
                StringAssert.Contains("ask the user", e.Message);
                Assert.IsTrue(scene.isDirty);

                SimuLeanCommands.RecordAgentScene(m.ScenePath);
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("save", "Alpha"), "save saves the open model only");
                var saved = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("save", "Gamma"));
                Assert.IsTrue((bool)saved["saved"], saved.ToString());
                Assert.IsFalse(scene.isDirty);
                StringAssert.Contains("GammaEdit", File.ReadAllText(m.ScenePath));
            }
            finally
            {
                if (host.IsValid()) SceneManager.SetActiveScene(host);
                SessionStateForget(m.ScenePath);
            }
        }

        [Test]
        public void ACopyOfAnExampleTakesItsNameFromNewNameToo()
        {
            const string exFolder = SimuLeanModels.ExamplesFolder + "/__SimuLeanCopyNameTest__", copy = "SimuLean Copy Name Test";
            AssetDatabase.DeleteAsset(exFolder);
            SimuLeanModels.EnsureFolder(exFolder);
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                Assert.IsTrue(EditorSceneManager.SaveScene(ex, exFolder + "/CopyNameEx.unity"));
                var two = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("copy_example", copy, copy + "2", "CopyNameEx", open: false));
                StringAssert.Contains(copy + "2", two.Message, "two names for one copy");
                SimuLeanCommands.Models("copy_example", newName: copy, example: "CopyNameEx", open: false);
                Assert.IsTrue(SimuLeanModels.List().Any(m => m.Name == copy), "the name asked for");
            }
            finally
            {
                EditorSceneManager.CloseScene(ex, true);
                AssetDatabase.DeleteAsset(exFolder);
                AssetDatabase.DeleteAsset(SimuLeanModels.ModelsFolder + "/" + copy);
            }
        }

        /// <summary>An example is protected by default (never opened, never saved), and saved in place only when its maintainer
        /// opened it with <c>maintain=true</c> in this editor session.</summary>
        [Test]
        public void AnExampleIsSavedInPlaceOnlyWhenOpenedToMaintainIt()
        {
            const string exFolder = SimuLeanModels.ExamplesFolder + "/__SimuLeanMaintainTest__";
            string exPath = exFolder + "/MaintainEx.unity";
            var host = SceneManager.GetActiveScene();
            AssetDatabase.DeleteAsset(exFolder);
            SimuLeanModels.EnsureFolder(exFolder);
            var ex = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                Assert.IsTrue(EditorSceneManager.SaveScene(ex, exPath));
                Assert.IsTrue(SimuLeanModels.Examples().Any(e => e.ScenePath == exPath), "a scene under the examples folder is an example");

                var closed = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("open", example: "MaintainEx"));
                StringAssert.Contains("copy_example", closed.Message, "the default protection says how to work on a copy");
                StringAssert.Contains("maintain=true", closed.Message);
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Models("copy_example", example: "MaintainEx", open: false, maintain: true),
                                                 "maintain opens an example; it never goes with another action");

                SceneManager.SetActiveScene(ex);
                var go = new GameObject("MaintainEdit");
                SceneManager.MoveGameObjectToScene(go, ex);
                EditorSceneManager.MarkSceneDirty(ex);
                ForgetMaintained(exPath);
                var refused = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save"));
                StringAssert.Contains("repository example", refused.Message);
                Assert.IsTrue(ex.isDirty, "not saved");

                SimuLeanCommands.RecordMaintainedExample(exPath);   // what action=open example= maintain=true records
                var saved = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("save"));
                Assert.IsTrue((bool)saved["saved"], saved.ToString());
                Assert.IsFalse(ex.isDirty);
                StringAssert.Contains("MaintainEdit", File.ReadAllText(exPath));
            }
            finally
            {
                ForgetMaintained(exPath);
                if (host.IsValid()) SceneManager.SetActiveScene(host);
                if (ex.IsValid()) EditorSceneManager.CloseScene(ex, true);
                AssetDatabase.DeleteAsset(exFolder);
            }
        }

        [Test]
        public void ASceneOfTheTestsOpenedByItsMaintainerIsSaved()
        {
            string path = SimuLeanModels.TestScenesFolder + "/MaintainTest.unity";
            var host = SceneManager.GetActiveScene();
            var opened = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                Assert.IsTrue(EditorSceneManager.SaveScene(opened, path));
                SceneManager.SetActiveScene(opened);
                EditorSceneManager.MarkSceneDirty(opened);
                StringAssert.Contains("maintain=true", Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save")).Message);
                SimuLeanCommands.RecordMaintainedExample(path);
                Assert.IsTrue((bool)Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Models("save"))["saved"]);
                Assert.IsFalse(opened.isDirty);
            }
            finally
            {
                ForgetMaintained(path);
                if (host.IsValid()) SceneManager.SetActiveScene(host);
                if (opened.IsValid()) EditorSceneManager.CloseScene(opened, true);
                AssetDatabase.DeleteAsset(path);
            }
        }

        private static void ForgetMaintained(string scenePath)
        {
            var kept = SimuLeanCommands.MaintainedExamples;
            kept.Remove(scenePath);
            SessionState.SetString("SimuLean.MaintainedExamples", string.Join("|", kept));
        }

        private static void SessionStateForget(string scenePath)
        {
            var kept = SimuLeanCommands.AgentScenes;
            kept.Remove(scenePath);
            SessionState.SetString("SimuLean.AgentModelScenes", string.Join("|", kept));
        }
    }
}
