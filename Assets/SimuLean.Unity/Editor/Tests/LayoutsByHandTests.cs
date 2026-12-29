using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A layout changed by hand while it is open: whatever a person does in the scene view or the inspector is kept, and
    /// opening the layout again gives the same scene and the same model; what cannot be kept is refused with its name and the
    /// work stays. The scene's file is not written while it shows a layout.
    /// </summary>
    public class LayoutsByHandTests
    {
        private const string Temp = "Assets/__LayoutsByHandTest__";
        private const string Scene = Temp + "/Models/Line/Line.unity";

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Temp + "/Models";
            SimuLeanCommands.Models("new", "Line", horizon: 200);
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"type\":\"Source\",\"name\":\"Parts\",\"x\":0,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Buffer\",\"x\":4,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnityMultiServer\",\"name\":\"Press\",\"x\":8,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnitySink\",\"name\":\"Out\",\"x\":20,\"z\":0}," +
                 "{\"op\":\"connect\",\"from\":\"Parts\",\"to\":\"Buffer\"},{\"op\":\"connect\",\"from\":\"Buffer\",\"to\":\"Press\"},{\"op\":\"connect\",\"from\":\"Press\",\"to\":\"Out\"}]");
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
        }

        [TearDown]
        public void TearDown()
        {
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
        }

        private static JObject Do(string action, string name = "", string operations = "", bool append = false, bool force = false)
            => JObject.FromObject(SimuLeanCommands.Layout(action, name, operations, append, force: force));
        private static GameObject Find(string name) => GameObject.Find(name);
        private static string Model() => ModelComparison.Fingerprint(SceneStudy.Of().Model);

        // saves what the scene shows, goes back to the base and opens it again: the same scene and the same model
        private static JObject KeptAndTheSame(string name)
        {
            byte[] file = File.ReadAllBytes(Scene);
            var before = SceneStudy.Of().Model;
            string model = Model();
            var saved = Do("save", name);
            Assert.AreEqual(model, Model(), $"what was saved is what was there: {string.Join(" | ", ModelComparison.Changes(before, SceneStudy.Of().Model))} {saved}");
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty, "nothing is left to save");
            string state = LayoutReplay.State();
            Do("base");
            Assert.AreNotEqual(state, LayoutReplay.State());
            Do("open", name);
            Assert.AreEqual(model, Model(), "opened again: " + saved);
            Assert.AreEqual(state, LayoutReplay.State());
            CollectionAssert.AreEqual(file, File.ReadAllBytes(Scene), "the scene's file is never written");
            Assert.AreEqual(1, SceneManager.sceneCount);
            Assert.IsFalse(File.Exists("Assets/__SimuLeanLayout__.unity"));
            return saved;
        }

        private static void StartEmpty(string name) => LayoutReplay.SaveOpen(name);

        [Test]
        public void WhatIsMovedTurnedScaledAndSetByHandIsKept()
        {
            StartEmpty("By hand");
            Find("Press").transform.SetPositionAndRotation(new Vector3(11.37f, 0f, 2.219f), Quaternion.Euler(0f, 37f, 0f));
            Find("Out").transform.localScale = new Vector3(1.2f, 1f, 1f);
            Find("Buffer").GetComponent<UnityQueue>().capacity = 3;
            Find("Buffer").name = "Small buffer";
            var saved = KeptAndTheSame("By hand");
            Assert.AreEqual(3, (int)saved["byHand"], saved.ToString());
            Assert.AreEqual(11.37f, Find("Press").transform.position.x, 1e-4f);
            Assert.AreEqual(3, Find("Small buffer").GetComponent<UnityQueue>().capacity);
        }

        [Test]
        public void AnElementAddedCopiedOrDeletedByHandIsKeptWithItsConnections()
        {
            StartEmpty("Two presses");
            var press = Find("Press");
            var twin = GameObjectUtility.DuplicateGameObject(press);
            twin.name = "Press 2";
            twin.transform.position = new Vector3(8f, 0f, 5f);
            var queue = Find("Buffer").GetComponent<UnityQueue>();
            queue.nextElements.Add(twin.GetComponent<SElement>());
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"type\":\"UnitySink\",\"name\":\"Scrap\",\"x\":20,\"z\":5}]");
            twin.GetComponent<SElement>().nextElements.Clear();
            twin.GetComponent<SElement>().nextElements.Add(Find("Scrap").GetComponent<SElement>());
            KeptAndTheSame("Two presses");
            CollectionAssert.AreEqual(new[] { "Press", "Press 2" }, Find("Buffer").GetComponent<SElement>().nextElements.Select(n => n.name));
            Assert.AreEqual("Scrap", Find("Press 2").GetComponent<SElement>().nextElements.Single().name);
            Assert.IsTrue(File.Exists(Temp + "/Models/Line/Layouts/Line/Two presses.prefab"));

            // saved again without them: the file with the added objects goes too
            UnityEngine.Object.DestroyImmediate(Find("Press 2"));
            UnityEngine.Object.DestroyImmediate(Find("Scrap"));
            Find("Buffer").GetComponent<SElement>().nextElements.RemoveAll(n => n == null);
            UnityEngine.Object.DestroyImmediate(Find("Out"));
            Find("Press").GetComponent<SElement>().nextElements.RemoveAll(n => n == null);
            KeptAndTheSame("Two presses");
            Assert.IsNull(Find("Out"));
            Assert.IsFalse(File.Exists(Temp + "/Models/Line/Layouts/Line/Two presses.prefab"));
        }

        [Test]
        public void ObjectsPutUnderAnotherOrInAnotherOrderAreKept()
        {
            StartEmpty("Grouped");
            var cell = new GameObject("Cell");
            cell.transform.position = new Vector3(3f, 0f, 1f);
            Find("Press").transform.SetParent(cell.transform, true);
            Find("Out").transform.SetSiblingIndex(0);
            var note = new GameObject("Mark");
            note.transform.SetParent(Find("Press").transform, false);
            note.AddComponent<BoxCollider>().size = new Vector3(1f, 2f, 3f);
            Find("Buffer").AddComponent<BoxCollider>().center = new Vector3(0f, 1f, 0f);
            KeptAndTheSame("Grouped");
            Assert.AreEqual("Cell", Find("Press").transform.parent.name);
            Assert.AreEqual(0, Find("Out").transform.GetSiblingIndex());
            Assert.AreEqual(new Vector3(1f, 2f, 3f), Find("Mark").GetComponent<BoxCollider>().size);
            Assert.AreEqual(new Vector3(0f, 1f, 0f), Find("Buffer").GetComponent<BoxCollider>().center);
        }

        [Test]
        public void AgentEditsAndHandEditsOfOneLayoutAreKeptTogether()
        {
            Do("save", "Mixed", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3},{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\",\"x\":4,\"z\":6}]");
            Do("open", "Mixed");
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty, "a layout just opened has nothing to save");
            Find("Extra").transform.position = new Vector3(4f, 0f, 8f);
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":3}]");
            var saved = KeptAndTheSame("Mixed");
            Assert.AreEqual(2, (int)saved["edits"]);
            Assert.AreEqual(2, (int)saved["byHand"]);
            Do("base");
            StringAssert.Contains("made by hand", Assert.Throws<InvalidOperationException>(() => Do("save", "Mixed", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":25,\"z\":0}]")).Message);
            Do("save", "Mixed", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":25,\"z\":0}]", append: true);
            Do("open", "Mixed");
            Assert.AreEqual(8f, Find("Extra").transform.position.z, 1e-4f, "adding edits keeps what was done by hand");
            Assert.AreEqual(25f, Find("Out").transform.position.x, 1e-4f);
        }

        [Test]
        public void ChangesMadeOnTheBaseBecomeANewLayoutAndALayoutIsSavedUnderAnotherName()
        {
            Find("Press").transform.position = new Vector3(9f, 0f, 4f);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            LayoutReplay.SaveOpen("First");
            Assert.AreEqual("First", LayoutReplay.Open?.name);
            Find("Press").transform.position = new Vector3(9f, 0f, 7f);
            StringAssert.Contains("already", Assert.Throws<ArgumentException>(() => { LayoutFiles.Write(Scene, new SceneLayout { Name = "Taken" }); LayoutReplay.SaveOpen("taken"); }).Message);
            Assert.AreEqual(7f, Find("Press").transform.position.z, 1e-4f, "a refused save leaves the work");
            LayoutReplay.SaveOpen("Second");
            Do("base");
            Assert.AreEqual(0f, Find("Press").transform.position.z, 1e-4f);
            Do("open", "First");
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f);
            Do("base");
            LayoutFiles.Rename(Scene, "second", "SECOND");
            Do("open", "SECOND");
            Assert.AreEqual(7f, Find("Press").transform.position.z, 1e-4f);
        }

        [Test]
        public void WhatCannotBeKeptIsRefusedByNameAndTheWorkStays()
        {
            StartEmpty("Sign");
            string file = File.ReadAllText(LayoutFiles.PathOf(Scene, "Sign"));
            Find("Press").transform.position = new Vector3(9f, 0f, 4f);
            var mark = new GameObject("Mark");
            mark.AddComponent<MeshFilter>().sharedMesh = new Mesh { name = "Drawn by hand" };
            mark.transform.position = new Vector3(1f, 2f, 3f);
            var e = Assert.Throws<InvalidOperationException>(() => Do("save"));
            StringAssert.Contains("Mark", e.Message);
            Assert.AreEqual("Sign", LayoutReplay.Open?.name);
            Assert.AreEqual(1, SceneManager.sceneCount);
            Assert.AreEqual(Scene, SceneManager.GetActiveScene().path);
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f);
            Assert.AreEqual("Buffer", Find("Parts").GetComponent<SElement>().nextElements.Single().name);
            Assert.AreEqual("Drawn by hand", Find("Mark").GetComponent<MeshFilter>().sharedMesh.name);
            Assert.AreEqual(file, File.ReadAllText(LayoutFiles.PathOf(Scene, "Sign")));
            UnityEngine.Object.DestroyImmediate(Find("Mark"));
            KeptAndTheSame("Sign");
        }

        [Test]
        public void HandEditsThatNoLongerFitTheBaseAreRefusedByName()
        {
            StartEmpty("Moved");
            Find("Press").transform.position = new Vector3(9f, 0f, 4f);
            Do("save");
            Do("base");
            SimuLeanCommands.Apply("[{\"op\":\"rename\",\"object\":\"Press\",\"newName\":\"Mill\"}]");
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            StringAssert.Contains("Press", Assert.Throws<ArgumentException>(() => Do("open", "Moved")).Message);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(8f, Find("Mill").transform.position.x, 1e-4f);
        }

        [Test]
        public void TheSceneIsNotSavedWhileItShowsALayout()
        {
            StartEmpty("Shown");
            byte[] file = File.ReadAllBytes(Scene);
            Find("Press").transform.position = new Vector3(9f, 0f, 4f);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            LogAssert.Expect(LogType.Warning, new Regex("shows a layout"));
            Assert.IsFalse(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            LogAssert.Expect(LogType.Warning, new Regex("shows a layout"));
            Assert.IsFalse(EditorSceneManager.SaveOpenScenes());
            CollectionAssert.AreEqual(file, File.ReadAllBytes(Scene));
            Assert.AreEqual("Shown", LayoutReplay.Open?.name);
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f);
            Do("base", force: true);
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()), "the base is saved as always");
        }

        [Test]
        public void CanvasObjectsAreToldNotLost()
        {
            var sign = new GameObject("Board", typeof(Canvas));
            var text = new GameObject("Text", typeof(RectTransform));
            text.transform.SetParent(sign.transform, false);
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            StartEmpty("Signs");
            MovePress(4f);
            KeptAndTheSame("Signs");   // a canvas nobody touched stops nothing
            Find("Text").GetComponent<RectTransform>().anchoredPosition = new Vector2(5f, 7f);
            StringAssert.Contains("Board: a canvas object", Assert.Throws<InvalidOperationException>(() => Do("save")).Message);
            Assert.AreEqual(5f, Find("Text").GetComponent<RectTransform>().anchoredPosition.x, 1e-4f, "the work stays");
            UnityEngine.Object.DestroyImmediate(Find("Board"));
            StringAssert.Contains("removed", Assert.Throws<InvalidOperationException>(() => Do("save")).Message);
        }

        [Test]
        public void AnyUnsavedChangeStopsAnAgentGoingBack()
        {
            StartEmpty("Lit");
            Find("Press").AddComponent<BoxCollider>();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            StringAssert.Contains("force=true", Assert.Throws<InvalidOperationException>(() => Do("base")).Message);
            Assert.IsNotNull(Find("Press").GetComponent<BoxCollider>());
        }

        [Test]
        public void TheSceneStaysProtectedUnderAnotherName()
        {
            StartEmpty("Shown");
            Assert.IsEmpty(AssetDatabase.RenameAsset(Scene, "Other"));
            Assert.AreEqual("Shown", LayoutReplay.Open?.name);
            MovePress(4f);
            LogAssert.Expect(LogType.Warning, new Regex("shows a layout"));
            Assert.IsFalse(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
        }

        [Test]
        public void AnotherOpenSceneStopsGoingBack()
        {
            StartEmpty("Shown");
            var beside = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Assert.Throws<InvalidOperationException>(() => LayoutActions.Leave());
            Assert.IsTrue(beside.isLoaded);
        }

        [Test]
        public void ACopiedModelsLayoutUsesItsOwnFiles()
        {
            string mine = Temp + "/Models/Line/Steel.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Universal Render Pipeline/Lit")), mine);
            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.name = "Plate";
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            StartEmpty("Steel");
            plate.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(mine);
            Do("save");
            Do("base");
            SimuLeanModels.Duplicate(SimuLeanModels.Find("Line"), "Copy", open: true);
            Do("open", "Steel");
            Assert.AreEqual(Temp + "/Models/Copy/Steel.mat", AssetDatabase.GetAssetPath(Find("Plate").GetComponent<MeshRenderer>().sharedMaterial));
        }

        [Test]
        public void ARenameThatFailsLeavesBothFilesAsTheyWere()
        {
            new GameObject("Mark");
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            LayoutReplay.SaveOpen("Marked");
            string parts = LayoutFiles.PartsOf(Scene, "Marked"), guid = AssetDatabase.AssetPathToGUID(parts);
            new GameObject("Mark 2");
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            LayoutReplay.SaveOpen("Marked");
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(parts), "saved again, the same asset");
            Do("base");
            string taken = LayoutFiles.PathOf(Scene, "Taken");
            Directory.CreateDirectory(taken);   // a folder where the file has to go
            AssetDatabase.Refresh();
            Assert.Throws<InvalidOperationException>(() => LayoutFiles.Rename(Scene, "Marked", "Taken"));
            Do("open", "Marked");
            Assert.IsNotNull(Find("Mark 2"));
        }

        // what the window's buttons do; each answer is given in turn, and none may be left over
        private static void Answering(Action work, params int[] answers)
        {
            var ask = LayoutActions.Ask;
            int asked = 0;
            LayoutActions.Ask = (_, text, _, _, _) => asked < answers.Length ? answers[asked++] : throw new AssertionException("asked: " + text);
            try { work(); }
            finally { LayoutActions.Ask = ask; }
            Assert.AreEqual(answers.Length, asked, "questions asked");
        }

        private static void MovePress(float z)
        {
            Find("Press").transform.position = new Vector3(8f, 0f, z);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        [Test]
        public void TheWindowAsksBeforeWorkIsLost()
        {
            const int yes = 0, cancel = 1, no = 2;
            Answering(() => LayoutActions.New("A"));
            MovePress(4f);
            Answering(() => Assert.IsFalse(LayoutActions.Leave()), cancel);
            Assert.AreEqual("A", LayoutActions.OpenName);
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f);
            Answering(() => Assert.IsTrue(LayoutActions.Leave()), yes);
            Assert.IsNull(LayoutActions.OpenName);
            Answering(() => LayoutActions.Open("A"));
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f, "saved when leaving");
            MovePress(6f);
            Answering(() => Assert.IsTrue(LayoutActions.Leave()), no);
            Answering(() => LayoutActions.Open("A"));
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f, "not saved when leaving");
            Answering(() => Assert.IsTrue(LayoutActions.Leave()));
            MovePress(1f);
            Answering(() => LayoutActions.Open("A"), cancel);
            Assert.IsNull(LayoutActions.OpenName);
            Assert.AreEqual(1f, Find("Press").transform.position.z, 1e-4f, "the base's own changes stay");
        }

        [Test]
        public void TheWindowShowsDifferencesRenamesAndDeletes()
        {
            LayoutActions.New("A");
            MovePress(4f);
            LayoutActions.Save();
            Assert.AreEqual(1, LayoutActions.Rows.Single().Edits);
            LayoutActions.Differences("A");
            StringAssert.Contains("Press", string.Join("\n", LayoutActions.Told.lines));
            Assert.AreEqual("A", LayoutActions.OpenName, "the layout is shown again");
            Assert.AreEqual(4f, Find("Press").transform.position.z, 1e-4f);
            Assert.Throws<InvalidOperationException>(() => LayoutActions.Rename("A", "B"));
            LayoutActions.Leave();
            LayoutActions.Rename("A", "B");
            CollectionAssert.AreEqual(new[] { "B" }, LayoutFiles.Names(Scene));
            LayoutActions.Open("B");
            Answering(() => LayoutActions.Delete("B"), 0);
            Assert.IsNull(LayoutActions.OpenName);
            Assert.AreEqual(0f, Find("Press").transform.position.z, 1e-4f);
            CollectionAssert.IsEmpty(LayoutFiles.Names(Scene));
        }
    }

    /// <summary>
    /// A layout in Play: Unity puts the scene back on the way in and out, and the layout must come back with it. Play is
    /// entered without reloading the scripts: the whole suite's reload can wait for ever for a thread an earlier test left.
    /// </summary>
    public class LayoutInPlayTests
    {
        private const string Folder = "Assets/__LayoutInPlayTest__";

        [UnityTest]
        public IEnumerator AnOpenLayoutIsStillThereAfterPlay()
        {
            bool enabled = EditorSettings.enterPlayModeOptionsEnabled;
            var options = EditorSettings.enterPlayModeOptions;
            try
            {
                AssetDatabase.DeleteAsset(Folder);
                SimuLeanModels.EnsureFolder(Folder);
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("Press").transform.position = new Vector3(8f, 0f, 0f);
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, Folder + "/Line.unity"));
                LayoutReplay.SaveOpen("Played");
                GameObject.Find("Press").transform.position = new Vector3(9f, 0f, 4f);
                LayoutReplay.SaveOpen("Played");
                Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
                yield return new EnterPlayMode(false);
                Assert.AreEqual(4f, GameObject.Find("Press").transform.position.z, 1e-4f, "Play runs the layout");
                yield return new ExitPlayMode();
                Assert.AreEqual(4f, GameObject.Find("Press").transform.position.z, 1e-4f, "and it is still there");
                Assert.AreEqual("Played", LayoutReplay.Open?.name);
                SimuLeanCommands.Layout("base");
                Assert.AreEqual(0f, GameObject.Find("Press").transform.position.z, 1e-4f);
            }
            finally
            {
                EditorSettings.enterPlayModeOptions = options;
                EditorSettings.enterPlayModeOptionsEnabled = enabled;
                if (!EditorApplication.isPlaying)
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    AssetDatabase.DeleteAsset(Folder);
                }
            }
        }
    }
}
