using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>A model that somebody made with an earlier version opens and runs in this one, gives the figures of then while nobody
    /// has said otherwise (<c>StandaloneTests/versiontests/accepted.txt</c>), and what cannot be as it was is told.</summary>
    public class KeptScenesTests
    {
        [SetUp]
        public void SetUp() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        [TearDown]
        public void TearDown()
        {
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            KeptScenes.Drop();
        }

        private static IEnumerable<string> Versions() => KeptScenes.Files().Select(Path.GetFileNameWithoutExtension);
        private static string Zip(string version) => $"{KeptScenes.Zips}/{version}.zip";

        private static HashSet<string> Accepted(string version)
            => File.ReadLines("StandaloneTests/versiontests/accepted.txt").SkipWhile(l => l.Trim() != $"[since {version}]").Skip(1).TakeWhile(l => !l.StartsWith("["))
                   .Select(l => l.Split(new[] { "  # " }, StringSplitOptions.None)[0].Trim()).ToHashSet();

        [Test, Timeout(600000)]
        public void TheModelsOfARelease([ValueSource(nameof(Versions))] string version)
        {
            var accepted = Accepted(version);
            var wrong = new List<string>();
            int ran = 0;
            foreach (var (name, scene, figures) in KeptScenes.Bring(Zip(version)))
            {
                if (name.IndexOf('.') is int dot && dot > 0 && !LibraryModels.IsInstalled(name.Substring(0, dot)) || accepted.Contains("scene refused " + name)) continue;
                EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
                if (UnityCompat.FindAll<UnityMilkRun>().Any(m => m.WasOnDemand)) continue;   // refused: its own test
                wrong.AddRange(SceneIntegrity.Warnings(SceneManager.GetActiveScene()).Concat(LostReferences.Warnings(null, SceneManager.GetActiveScene())).Select(w => $"{name}: {w}"));
                string now;
                try { now = KeptScenes.Run(); }
                catch (Exception e) { wrong.Add($"{name} does not run: {e.GetBaseException().Message}"); continue; }
                ran++;
                if (figures == null || accepted.Contains("scene figures " + name)) continue;
                Assert.Greater(figures.Split('\n').Length, 20, name + " has figures");
                var others = KeptScenes.Differences(figures, now);
                if (others.Count > 0) wrong.Add($"scene figures {name}: {others.Count} statistics, such as {others[0]}");
            }
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
            if (LibraryModels.IsInstalled(SimuLeanPacks.Shipbuilding)) Assert.Greater(ran, 0);
        }

        private static string OnDemandScene() => KeptScenes.Bring(Zip("1.5.1")).Single(m => m.name == "On_Demand").scene;

        [Test]
        public void AMilkRunOnDemandIsRefusedUntilSomebodyDecidesAlsoAfterASave()
        {
            string scene = OnDemandScene();
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("'Train': a milk run has no tourMode 'Dynamic' since SimuLean 1.6.0"));
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            void Refused(string when)
            {
                foreach (var run in new Action[] { () => HeadlessSceneRun.Extract(), () => SceneExtractor.ExtractForRun(sceneRun: true),
                                                   () => SceneModelBuilder.Build(new SimClock(), new List<SElement>()) })
                {
                    string said = Assert.Throws<InvalidOperationException>(() => run(), when).Message;
                    StringAssert.Contains("'Train'", said);
                    StringAssert.Contains("SimuLean 1.5.1 still runs the model as it is", said);
                }
                var answer = (Newtonsoft.Json.Linq.JObject)SimuLeanCommands.Validate();
                Assert.IsFalse((bool)answer["ok"], when);
                StringAssert.Contains("tourMode", answer["errors"].ToString());
                var problem = ModelProblems.Collect().Single(p => p.Text.Contains("tourMode"));
                Assert.AreEqual(("Train", MessageType.Error, "Use fixed tours"), (problem.Object.name, problem.Severity, problem.FixLabel));
            }
            Refused("as it was opened");
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("tourMode"));
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            Refused("after it was saved");

            ModelProblems.Collect().Single(p => p.Text.Contains("tourMode")).Fix();
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.Text), "a model that runs has no errors in the Model Check");
            StringAssert.Contains("End1", KeptScenes.Run());
            Undo.PerformUndo();
            Assert.IsTrue(UnityCompat.FindAny<UnityMilkRun>().WasOnDemand, "the decision can be undone");
            SimuLeanCommands.Invoke("Train", nameof(UnityMilkRun.UseFixedTours));
            StringAssert.Contains("End1", KeptScenes.Run());
        }

        [Test]
        public void TheTextOfAModelFileSaysItsMilkRunOnDemandBeforeItComesIn()
        {
            string scene = OnDemandScene();
            StringAssert.Contains("'Train': a milk run has no tourMode", OldModels.InText(File.ReadLines(scene)).Single());
            string text = File.ReadAllText(scene).Replace("\r\n", "\n");
            StringAssert.Contains("  tourMode: 1\n", text);
            Assert.IsEmpty(OldModels.InText(text.Replace("  tourMode: 1\n", "  tourMode: 0\n").Split('\n')), "fixed tours: nothing to say");
            // the same setting changed in an instance of a prefab
            Assert.AreEqual(1, OldModels.InText("--- !u!1001 &5\nPrefabInstance:\n    m_Modifications:\n    - target: {fileID: 1}\n      propertyPath: tourMode\n      value: 1".Split('\n')).Count);

            SimuLeanModels.ModelsFolderOverride = KeptScenes.Folder + "/Models";
            string file = Path.Combine(Path.GetTempPath(), "simulean_" + Guid.NewGuid().ToString("N") + ".simulean");
            try
            {
                AssetDatabase.CreateFolder(KeptScenes.Folder, "Models");
                Assert.IsEmpty(AssetDatabase.MoveAsset(KeptScenes.Folder + "/On_Demand", KeptScenes.Folder + "/Models/On_Demand"));
                ModelFile.Export(SimuLeanModels.Get("On_Demand"), file);
                using var incoming = ModelFile.Read(file);
                Assert.AreEqual(1, incoming.OldNames.Count);
                StringAssert.Contains("'Train'", SimuLeanWindow.ArrivedText(incoming, ModelFile.Bring(incoming, open: false)));
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void TheModelCardSaysTheVersionThatLastSavedTheScene()
        {
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(KeptScenes.Folder));
            SimuLeanModels.ModelsFolderOverride = KeptScenes.Folder + "/Models";
            var m = SimuLeanModels.Create("Line", open: true);
            Assert.AreEqual(SimuLeanVersion.Current, m.Card.savedWith);
            m.Card.savedWith = "1.0.0";
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            SimuLeanModels.OnSceneSaved(SceneManager.GetActiveScene());   // Unity calls it, but not in a batch run
            Assert.AreEqual(SimuLeanVersion.Current, SimuLeanModels.Get("Line").Card.savedWith);
            Assert.IsFalse(SimuLeanModels.WritableFields.Contains(nameof(SimuLeanModelCard.savedWith)), "nobody writes it by hand through the commands");
        }

        [Test]
        public void APrefabOrAStationModelThatIsNotInTheProjectIsToldForWhatItDoes()
        {
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(KeptScenes.Folder));
            GameObject Prefab(string name)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var asset = PrefabUtility.SaveAsPrefabAsset(cube, $"{KeptScenes.Folder}/{name}.prefab");
                UnityEngine.Object.DestroyImmediate(cube);
                return asset;
            }
            var root = new GameObject("Model");
            T Make<T>(string name) where T : MonoBehaviour { var go = new GameObject(name); go.transform.SetParent(root.transform); return go.AddComponent<T>(); }
            var source = Make<UnitySource>("Arrivals");
            source.itemPrefab = Prefab("Part");
            var bare = Make<UnitySource>("Bare");
            var look = Make<LookByLabel>("Look");
            look.looks.Add(new LookByLabel.Entry { value = "a", prefab = Prefab("Look") });
            var station = Make<UnityMultiServer>("Bench").gameObject.AddComponent<StationModel>();
            station.options.Add(new StationModel.Option { name = "Bench", model = Prefab("Bench") });
            station.options.Add(new StationModel.Option { name = "Not chosen", model = Prefab("Other") });
            station.Rebuild();
            var combiner = Make<UnityCombiner>("Kit");
            combiner.visualMode = UnityCombiner.VisualMode.NewItem;
            var scene = SceneManager.GetActiveScene();
            Assert.AreEqual(1, LostReferences.Warnings(null, scene).Count, "only the empty one: " + string.Join("\n", LostReferences.Warnings(null, scene)));

            foreach (string name in new[] { "Part", "Look", "Bench", "Other" }) AssetDatabase.DeleteAsset($"{KeptScenes.Folder}/{name}.prefab");
            string path = KeptScenes.Folder + "/Lost.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var said = LostReferences.Warnings(null, scene);
            Assert.AreEqual(4, said.Count, string.Join("\n", said));
            StringAssert.Contains("'Bench' is not in the project. People and items stand at the places of that model", said[0]);
            Assert.IsTrue(said.Any(w => w.StartsWith("'Arrivals': its Item Prefab is not in the project")));
            Assert.IsTrue(said.Any(w => w.StartsWith("'Look': its Looks 1 is not in the project")));
            Assert.IsTrue(said.Any(w => w.StartsWith("'Kit': its visualMode is NewItem")));
            Assert.IsEmpty(SceneIntegrity.Warnings(scene), "nobody is told to remove the model of a station");
            Assert.AreEqual("'Bare' has no item prefab: its items are not shown in the scene (Visual).", LostReferences.NoItemPrefab(UnityCompat.FindAll<UnitySource>().Single(s => s.name == "Bare")));
            Assert.IsNull(LostReferences.NoItemPrefab(UnityCompat.FindAll<UnitySource>().Single(s => s.name == "Arrivals")), "said once, as lost");
        }

        /// <summary>What was in the library of 1.5.1 and is not offered any more stays under its GUID for a year after 1.6.0.</summary>
        [Test, RequiresPack(SimuLeanPacks.Shipbuilding)]
        public void WhatLeftTheLibraryIsStillThereForTheModelsThatUseItAndNoListOffersIt()
        {
            foreach (var (guid, name) in new[]
                     { ("9f5a6694a853cdb44a2ae0d00e6fea93", "BlockWorkspace.fbx"), ("0433296b9338c5942aed61148c59afed", "ShipBlockFlat.fbx"),
                       ("288225e12bec0eb48bcbfc140ad1aa68", "ShipBlockCurved.fbx"), ("e48c0972cf73a2149b4e2c3c65e8ca99", "MaterialKit.prefab"),
                       ("0a7f1cf9e6625384ab34cc33a6279849", "StageBlock.prefab"), ("6c94af92a6261104a9dea70702155e9d", "StagePanel.prefab"),
                       ("a632253f9e54f5349b87ed2d28db5605", "StagePart.prefab"), ("78ab81c542f27b246b31904f0e010d18", "StagePlate.prefab"),
                       ("754f6a4da1b900f49a6ef84d83d8a1bf", "StageSubBlock.prefab") })
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Assert.AreEqual(name, Path.GetFileName(path));
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(asset, name);
                Assert.IsFalse(asset.GetComponentsInChildren<Transform>(true).Any(t => PrefabUtility.IsPrefabAssetMissing(t.gameObject)), name + " has its pieces");
                Assert.IsTrue(asset.GetComponentsInChildren<Renderer>(true).All(r => r.sharedMaterials.All(m => m != null)), name + " has its materials");
            }
            var models = ((Newtonsoft.Json.Linq.JObject)SimuLeanCommands.PlaceModel())["models"].Select(m => (string)m).ToList();
            CollectionAssert.Contains(models, "FlatBlockBays/BlockWorkspace_FlatBlock.fbx");
            Assert.IsEmpty(models.Where(LibraryModels.IsKept));
            StringAssert.DoesNotContain("_Kept", LibraryModels.DidYouMean("ShipBlockFlat"));
        }
    }
}
