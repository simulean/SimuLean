using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Optimization.Evaluator;
using SimuLean.Serialization;
using SimuLean.Stochastics.Streams;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A model as one file (<see cref="ModelFile"/>): what it takes, that it opens as a model of one's own that gives the same results,
    /// and what is refused, which leaves nothing behind.
    /// </summary>
    public class ModelFileTests
    {
        private const string Temp = "Assets/__ModelFileTest__", Models = Temp + "/Models";
        private const string Rule = "namespace Sent\n{\n    // class NotThis\n    public sealed class SentRule { }\n}\n";
        private string outside;      // a folder that is not of the project
        private bool hosted;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Models;
            ModelFile.RulesFolder = Temp + "/Rules~";   // Unity does not see it: nothing is compiled
            outside = Path.Combine(Path.GetTempPath(), "simulean_file_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            var active = SceneManager.GetActiveScene();
            hosted = string.IsNullOrEmpty(active.path);
            if (hosted) Assert.IsTrue(EditorSceneManager.SaveScene(active, Temp + "/Host.unity"));
        }

        [TearDown]
        public void TearDown()
        {
            SimuLeanModels.ModelsFolderOverride = null;
            ModelFile.RulesFolder = SimuLeanCommands.RulesFolder;
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path.StartsWith(Temp + "/") && SceneManager.sceneCount > 1 && !(hosted && s.path == Temp + "/Host.unity")) EditorSceneManager.CloseScene(s, true);
            }
            if (hosted) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
            Directory.Delete(outside, true);
        }

        private string FileOf(string name) => Path.Combine(outside, name + "." + ModelFile.Extension);

        private static SimuLeanModels.Model With(SimuLeanModels.Model m, Action<GameObject> add)
        {
            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            var go = new GameObject("Added");
            SceneManager.MoveGameObjectToScene(go, scene);
            add(go);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            EditorSceneManager.CloseScene(scene, true);
            return SimuLeanModels.Get(m.Name);
        }

        private static T In<T>(SimuLeanModels.Model m, Func<GameObject, T> read)
        {
            var scene = EditorSceneManager.OpenScene(m.ScenePath, OpenSceneMode.Additive);
            try { return read(scene.GetRootGameObjects().First(g => g.name == "Added")); }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        private static SimuLeanModels.Model Bring(string file)
        {
            using (var incoming = ModelFile.Read(file)) return ModelFile.Bring(incoming, open: false);
        }

        // the file with other contents, its list of files made again unless it is told not to
        private static void Change(string file, Action<JObject, Dictionary<string, byte[]>> change, bool listed = true)
        {
            var entries = new Dictionary<string, byte[]>();
            using (var zip = ZipFile.OpenRead(file))
                foreach (var e in zip.Entries)
                    using (var from = e.Open()) { var to = new MemoryStream(); from.CopyTo(to); entries[e.FullName] = to.ToArray(); }
            var about = JObject.Parse(Encoding.UTF8.GetString(entries["model.json"]));
            entries.Remove("model.json");
            change(about, entries);
            if (listed)
                using (var sha = SHA256.Create())
                    about["files"] = new JArray(entries.Select(e => new JObject
                        { ["path"] = e.Key, ["size"] = e.Value.Length, ["sha256"] = BitConverter.ToString(sha.ComputeHash(e.Value)).Replace("-", "").ToLowerInvariant() }));
            File.Delete(file);
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                foreach (var e in entries.Append(new KeyValuePair<string, byte[]>("model.json", Encoding.UTF8.GetBytes(about.ToString()))))
                    using (var to = zip.CreateEntry(e.Key).Open()) to.Write(e.Value, 0, e.Value.Length);
        }

        private static string[] Project() => Directory.GetFileSystemEntries(Temp, "*", SearchOption.AllDirectories).OrderBy(p => p).ToArray();

        private string Exported(string name = "Line")
        {
            var m = SimuLeanModels.Create(name, open: false, description: "A line.");
            ModelFile.Export(m, FileOf(name));
            return FileOf(name);
        }

        // what is refused says why, and leaves the project as it was
        private static void Refuses(string file, string says)
        {
            var before = Project();
            var e = Assert.Throws<InvalidDataException>(() => ModelFile.Read(file).Dispose());
            StringAssert.Contains(says, e.Message);
            StringAssert.Contains(Path.GetFileName(file), e.Message);
            CollectionAssert.AreEqual(before, Project());
            Assert.IsTrue(!Directory.Exists("Temp/SimuLeanIn") || Directory.GetFileSystemEntries("Temp/SimuLeanIn").Length == 0, "what was unpacked is gone");
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test, Timeout(300000)]
        public void AModelSentAndOpenedGivesTheSameResultsWithTheSameSeed()
        {
            const string start = "Assets/SimuLean.Packs/Education/Scenes/Push_and_Pull_Start.unity";
            var sent = SimuLeanModels.CopyExample(start, "Shelf", open: false);
            var contents = ModelFile.Export(sent, FileOf("Shelf"));
            CollectionAssert.Contains(contents.Packs, SimuLeanPacks.Education);
            Assert.IsEmpty(contents.LeftOut);
            var opened = Bring(FileOf("Shelf"));
            Assert.AreEqual("Shelf_2", opened.Name);
            Assert.AreEqual(start, opened.CopiedFrom, "it still says where it comes from");

            Dictionary<string, double> Run(SimuLeanModels.Model m)
            {
                using (var iso = new IsolatedScene(m.ScenePath))
                {
                    var run = SceneStudy.Of(iso.Root).WithReplications(1).Metric("served", "Served.input").Metric("made", "Varnish.output").Metric("late", "model.kpi:late").Run().Runs.Single();
                    Assert.IsNull(run.Error);
                    return run.Metrics.ToDictionary(x => x.Key, x => x.Value);
                }
            }
            var first = Run(sent);
            Assert.Greater(first["served"], 0);
            CollectionAssert.AreEquivalent(first, Run(opened));
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [TestCase("Assets/SimuLean.Packs/Education/Solutions/Variability/Variability_Line.unity")]
        [RequiresPack(SimuLeanPacks.Healthcare)]
        [TestCase("Assets/SimuLean.Packs/Healthcare/Scenes/Walk_In_Clinic.unity")]
        [RequiresPack(SimuLeanPacks.Showcases)]
        [TestCase("Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse.unity")]
        [Timeout(300000)]
        public void AnExampleSentAndOpenedAsksNothingLosesNothingAndIsTheSameModel(string example)
        {
            string Model(SimuLeanModels.Model m)
            {
                using (var iso = new IsolatedScene(m.ScenePath))
                    // (an element's id has the number that Unity gives its object while it is open)
                    return System.Text.RegularExpressions.Regex.Replace(ConfigJson.Serialize(SceneExtractor.Extract(iso.Root).Config), @"_-?\d+:\d+", "").Replace(m.Folder, "").Replace('"' + m.Name + '"', "");
            }
            var sent = SimuLeanModels.CopyExample(example, "Sent", open: false);
            Assert.IsNull(SimuLeanWindow.AboutExport(ModelFile.Export(sent, FileOf("Sent"))));
            using (var incoming = ModelFile.Read(FileOf("Sent")))
            {
                Assert.IsNull(SimuLeanWindow.NewerText(incoming) ?? SimuLeanWindow.CodeText(incoming) ?? SimuLeanWindow.DoesText(incoming));
                Assert.IsEmpty(incoming.TakenOut.Concat(incoming.OldNames).Concat(incoming.MissingPacks));
                Assert.AreEqual(Model(sent), Model(ModelFile.Bring(incoming, open: false)));
            }
        }

        [Test]
        public void ALongMeshKeptInASceneDoesNotHoldTheExport()
        {
            var took = System.Diagnostics.Stopwatch.StartNew();
            CollectionAssert.AreEqual(new[] { "Racks/Tall.fbx" }, ModelFile.LibraryIdsIn("  _typelessdata: " + new string('a', 500000) + "\n  modelId: Racks/Tall.fbx\n"));
            Assert.Less(took.Elapsed.TotalSeconds, 5);
        }

        [Test]
        public void TheSameFileTwiceMakesTwoModelsThatShareNothing()
        {
            var m = SimuLeanModels.Create("Line", open: false, description: "A line.");
            SimuLeanModels.SetCardField(m.Card, "author", "Ana");
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Hidden/InternalErrorShader"));
            AssetDatabase.CreateAsset(mat, m.Folder + "/Paint.mat");
            m = With(m, go => go.AddComponent<MeshRenderer>().sharedMaterial = mat);
            ModelFile.Export(m, FileOf("Line"));

            var a = Bring(FileOf("Line"));
            var b = Bring(FileOf("Line"));
            Assert.AreEqual("Line_2", a.Name);
            Assert.AreEqual("Line_3", b.Name);
            Assert.AreEqual("Line_2", a.DisplayName, "told apart in the list");
            Assert.AreEqual("Ana", b.Card.author, "its author is who made it");
            Assert.AreEqual("A line.", b.Description);
            Assert.AreEqual(b.ScenePath, b.Card.scenePath);
            foreach (var copy in new[] { m, a, b })
                Assert.AreEqual(copy.Folder + "/Paint.mat", In(copy, go => AssetDatabase.GetAssetPath(go.GetComponent<MeshRenderer>().sharedMaterial)));
            var guids = new[] { m, a, b }.SelectMany(x => new[] { x.ScenePath, x.CardPath, x.Folder + "/Paint.mat" }).Select(AssetDatabase.AssetPathToGUID).ToList();
            CollectionAssert.AllItemsAreUnique(guids);
        }

        [Test]
        public void TheTitleOfAModelThatComesTwiceTellsThemApart()
        {
            var m = SimuLeanModels.Create("Line", open: false);
            SimuLeanModels.SetCardField(m.Card, "displayName", "Bottling line");
            ModelFile.Export(m, FileOf("Line"));
            Assert.AreEqual("Bottling line_2", Bring(FileOf("Line")).DisplayName);
        }

        [TestCase("Line", "Line")]
        [TestCase("Garcia_Lab2", "Garcia_Lab2")]
        [TestCase("Zoë Müller - Lab 2", "Zoe Muller - Lab 2")]
        [TestCase("Line (1)", "Line")]
        [TestCase("Line - Copy", "Line")]
        [TestCase("Line - Copy (2)", "Line")]
        [TestCase("Line copy 3", "Line")]
        [TestCase("line", "Line")]
        [TestCase("Garcia (12)", "Garcia")]
        [TestCase("Garcia%20Lab", "Garcia Lab")]
        [TestCase("Garcia, Ana [Lab2]", "Garcia_ Ana _Lab2")]
        [TestCase("..Garcia..", "Garcia")]
        [TestCase("(1)", "Line")]
        [TestCase("CON", "Line")]
        [TestCase("東京", "Line")]
        public void AFileWithANameOfItsOwnGivesItToTheModel(string file, string name) => Assert.AreEqual(name, ModelFile.NameFrom(file, "Line"));

        [Test]
        public void NamesWithSpacesOrLongOnesStayUsable()
        {
            Assert.AreEqual("My line", ModelFile.NameFrom("My_line (1)", "My line"), "a mail program writes _ for a space");
            Assert.AreEqual("Line copy", ModelFile.NameFrom("Line copy", "Line copy"), "the model's own name");
            Assert.LessOrEqual(ModelFile.NameFrom(new string('a', 200), "Line").Length, 60);
        }

        [Test]
        public void HandInsOfOneStartAreToldApartByTheNameOfTheirFile()
        {
            var m = SimuLeanModels.Create("Lab2", open: false);
            SimuLeanModels.SetCardField(m.Card, "displayName", "The second lab");
            LayoutFiles.Write(m.ScenePath, new SceneLayout { Name = "Wide" });
            foreach (string who in new[] { "Garcia_Lab2", "Lopez_Lab2 (1)", "Lab2 (1)" }) ModelFile.Export(m, FileOf(who));
            using (var incoming = ModelFile.Read(FileOf("Garcia_Lab2")))
            {
                var a = ModelFile.Bring(incoming, open: false);
                Assert.AreEqual(("Garcia_Lab2", "Garcia_Lab2"), (a.Name, a.DisplayName));
                Assert.AreEqual(a.Folder + "/Garcia_Lab2.unity", a.ScenePath);
                Assert.AreEqual(a.ScenePath, a.Card.scenePath);
                CollectionAssert.AreEqual(new[] { "Wide" }, LayoutFiles.Names(a.ScenePath));
                string text = SimuLeanWindow.ArrivedText(incoming, a);
                StringAssert.Contains("its sender's model is called 'Lab2'", text);
                StringAssert.DoesNotContain("already", text);
            }
            Assert.AreEqual("Lopez_Lab2", Bring(FileOf("Lopez_Lab2 (1)")).Name);
            Assert.AreEqual("Lab2_2", Bring(FileOf("Lab2 (1)")).Name);
            using (var again = ModelFile.Read(FileOf("Garcia_Lab2")))
            {
                var b = ModelFile.Bring(again, open: false);
                Assert.AreEqual("Garcia_Lab2_2", b.Name);
                StringAssert.Contains("already had a model 'Garcia_Lab2'", SimuLeanWindow.ArrivedText(again, b));
            }
        }

        [Test, Timeout(300000)]
        public void CodeThatWouldStopTheProjectIsRefused()
        {
            string file = Exported();
            byte[] good = File.ReadAllBytes(file);
            void Code(string path, string code) { File.WriteAllBytes(file, good); Change(file, (_, e) => e[path] = Encoding.UTF8.GetBytes(code)); }
            Code("rules/SentRule.cs", Rule.Replace("{ }", "{ int x = \"one\"; }"));
            Refuses(file, "SentRule.cs does not compile here");
            Refuses(file, "CS0029");
            Code("model/Helper.cs", "class HelperOfAnother : NothingOfHere { }");
            Refuses(file, "Helper.cs does not compile here");
            Code("model/Helper.cs", "class HelperOfAnother : UnityEngine.MonoBehaviour { SimuLean.Unity.UnityQueue queue; }");
            using (var incoming = ModelFile.Read(file)) Assert.IsTrue(incoming.CodeCompiles, "compiled with the scripts of the project");
            Code("rules/SentRule.cs", Rule);
            using (var incoming = ModelFile.Read(file)) Assert.IsTrue(incoming.CodeCompiles);
        }

        [Test]
        public void ARuleTakesTheOneThatItUses()
        {
            Directory.CreateDirectory(ModelFile.RulesFolder);
            File.WriteAllText(ModelFile.RulesFolder + "/SentRule.cs", "class SentRule { Base b; }");
            File.WriteAllText(ModelFile.RulesFolder + "/Base.cs", "class Base { }");
            File.WriteAllText(ModelFile.RulesFolder + "/Apart.cs", "class Apart { }");
            var m = With(SimuLeanModels.Create("Line", open: false), go => go.AddComponent<UnitySource>().tableSource = "SentRule");
            CollectionAssert.AreEqual(new[] { "Base.cs", "SentRule.cs" }, ModelFile.Look(m).Rules.Select(Path.GetFileName));
        }

        [Test]
        public void TheFilesOfItsTablesGoWithIt()
        {
            var m = SimuLeanModels.Create("Line", open: false);
            string shared = Temp + "/Shared data/Orders of the café with a long name.csv", apart = Path.Combine(outside, "private.csv");
            Directory.CreateDirectory(Temp + "/Shared data");
            File.WriteAllText(shared, "t\n1\n");
            File.WriteAllText(m.Folder + "/Own.csv", "t\n2\n");
            File.WriteAllText(apart, "t\n3\n");
            AssetDatabase.Refresh();
            void Table(GameObject go, string name, string file) { var t = new GameObject(name); t.transform.SetParent(go.transform); t.AddComponent<UnityDataTable>().fileName = file; }
            m = With(m, go =>
            {
                Table(go, "Own", Path.GetFullPath(m.Folder + "/Own.csv"));   // typed with the path of this computer
                Table(go, "Shared", shared);
                Table(go, "Apart", apart);
                go.AddComponent<UnitySource>().tableSource = "naval:blocks;interval=13:" + shared;
            });

            var contents = ModelFile.Export(m, FileOf("Line"));
            CollectionAssert.AreEqual(new[] { shared }, contents.Pieces.Keys);
            Assert.AreEqual(1, contents.LeftOut.Count, string.Join("; ", contents.LeftOut));
            StringAssert.Contains("private.csv (a data file outside the project)", contents.LeftOut[0]);
            StringAssert.Contains(shared, SimuLeanWindow.AboutExport(contents));

            AssetDatabase.DeleteAsset(m.Folder);
            AssetDatabase.DeleteAsset(Temp + "/Shared data");
            var opened = Bring(FileOf("Line"));
            Assert.AreEqual("Line", opened.Name, "the name is free");
            var read = In(opened, go => go.GetComponentsInChildren<UnityDataTable>().ToDictionary(t => t.name, t => t.fileName));
            Assert.AreEqual(opened.Folder + "/Own.csv", read["Own"]);
            StringAssert.StartsWith(opened.Folder + "/" + ModelFile.PiecesFolder + "/", read["Shared"]);
            Assert.AreEqual("t\n1\n", File.ReadAllText(read["Shared"]));
            Assert.AreEqual(apart, read["Apart"]);
            Assert.AreEqual("naval:blocks;interval=13:" + read["Shared"], In(opened, go => go.GetComponent<UnitySource>().tableSource));
        }

        [Test]
        public void WhatItUsesFromAnotherFolderGoesWithIt()
        {
            var m = SimuLeanModels.Create("Line", open: false);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Hidden/InternalErrorShader"));
            AssetDatabase.CreateAsset(mat, Temp + "/Shared.mat");
            m = With(m, go => go.AddComponent<MeshRenderer>().sharedMaterial = mat);
            CollectionAssert.AreEqual(new[] { Temp + "/Shared.mat" }, ModelFile.Export(m, FileOf("Line")).Pieces.Keys);
            var opened = Bring(FileOf("Line"));
            string used = In(opened, go => AssetDatabase.GetAssetPath(go.GetComponent<MeshRenderer>().sharedMaterial));
            StringAssert.StartsWith(opened.Folder + "/" + ModelFile.PiecesFolder + "/", used);

            // sent back, it is of its folder
            Assert.IsEmpty(ModelFile.Look(opened).Pieces);
        }

        [Test]
        public void ItsLayoutsComeUnderItsNewName()
        {
            var m = SimuLeanModels.Create("Line", open: false);
            LayoutFiles.Write(m.ScenePath, new SceneLayout { Name = "Wide" });
            ModelFile.Export(m, FileOf("Line"));
            var opened = Bring(FileOf("Line"));
            CollectionAssert.AreEqual(new[] { "Wide" }, LayoutFiles.Names(opened.ScenePath));
            CollectionAssert.AreEqual(new[] { "Wide" }, LayoutFiles.Names(m.ScenePath));
        }

        [Test]
        public void TablesOfTheProjectsDatabaseAreSaidToStay()
        {
            var m = With(SimuLeanModels.Create("Line", open: false), go => go.AddComponent<UnityDataTable>().source = Serialization.DataSourceKind.Sql);
            StringAssert.Contains("database", string.Join("; ", ModelFile.Look(m).LeftOut));
            m = With(SimuLeanModels.Create("Other", open: false), go => go.AddComponent<UnitySource>().tableSource = "sql:SELECT * FROM orders");
            StringAssert.Contains("database", string.Join("; ", ModelFile.Look(m).LeftOut));
            Assert.IsEmpty(ModelFile.Look(SimuLeanModels.Create("Plain", open: false)).LeftOut);
        }

        [Test]
        public void APackThatIsNotInstalledIsNamed()
        {
            string file = Exported();
            Change(file, (about, _) => about["packs"] = new JArray("Core", "Volcanoes"));
            using (PackContents.Using(new PackContents.Table { assets = { new PackContents.Asset { path = "Assets/SimuLean.Packs/Volcanoes/A.unity", pack = "Volcanoes" } } }))
            using (var incoming = ModelFile.Read(file))
            {
                CollectionAssert.AreEqual(new[] { "Volcanoes" }, incoming.MissingPacks);
                StringAssert.Contains("Volcanoes", SimuLeanWindow.ArrivedText(incoming, ModelFile.Bring(incoming, open: false)));
            }
        }

        [Test]
        public void ItsChoiceRulesTravelAndAreAskedAbout()
        {
            Directory.CreateDirectory(ModelFile.RulesFolder);
            string rule = ModelFile.RulesFolder + "/SentRule.cs";
            File.WriteAllText(rule, Rule);
            File.WriteAllText(ModelFile.RulesFolder + "/OtherRule.cs", "class OtherRule { }");
            var m = With(SimuLeanModels.Create("Line", open: false), go => go.AddComponent<UnitySource>().tableSource = "SentRule");
            CollectionAssert.AreEqual(new[] { rule }, ModelFile.Export(m, FileOf("Line")).Rules, "only the one that it names");

            using (var here = ModelFile.Read(FileOf("Line")))
            {
                Assert.IsEmpty(here.Code, "the project has the same one");
                Assert.IsNull(SimuLeanWindow.CodeText(here));
            }
            File.WriteAllText(rule, Rule + "// mine\n");
            using (var other = ModelFile.Read(FileOf("Line")))
            {
                CollectionAssert.AreEqual(new[] { "SentRule.cs" }, other.OtherCode);
                StringAssert.Contains("Yours stays", SimuLeanWindow.CodeText(other));
                ModelFile.Bring(other, open: false);
                Assert.AreEqual(Rule + "// mine\n", File.ReadAllText(rule), "never written over");
            }
            File.Delete(rule);
            using (var incoming = ModelFile.Read(FileOf("Line")))
            {
                CollectionAssert.AreEqual(new[] { "SentRule.cs" }, incoming.Code);
                StringAssert.Contains("only if you trust who sent it", SimuLeanWindow.CodeText(incoming));
                Assert.IsFalse(File.Exists(rule), "nothing comes before the person says so");
                ModelFile.Bring(incoming, open: false);
                Assert.AreEqual(Rule, File.ReadAllText(rule));
            }
        }

        [Test]
        public void CodeOfTheModelsFolderIsAskedAboutAndAClassThatIsHereDoesNotComeAgain()
        {
            string file = Exported();
            Change(file, (_, e) => { e["model/Helper.cs"] = Encoding.UTF8.GetBytes("class HelperOfAnother { }"); e["model/ModelFileTests.cs"] = Encoding.UTF8.GetBytes("namespace SimuLean.Unity.Editor.Tests { class ModelFileTests { } }"); });
            using (var incoming = ModelFile.Read(file))
            {
                CollectionAssert.AreEqual(new[] { "Helper.cs" }, incoming.Code);
                CollectionAssert.AreEqual(new[] { "ModelFileTests.cs" }, incoming.OtherCode);
            }
            Change(file, (_, e) => e["model/tool.dll"] = new byte[4]);
            Refuses(file, "brings a program");
        }

        [Test]
        public void TheFileSaysTheVersionAndTheRandomGeneratorAsTheOtherFilesDo()
            => Change(Exported(), (about, _) =>
            {
                Assert.AreEqual(SimuLeanVersion.Current, (string)about[SimuLeanVersion.Key]);
                Assert.AreEqual(DefaultRandomEngine.Algorithm, (string)about[SimuLeanVersion.RandomKey]);
            });

        [Test]
        public void AnotherVersionIsSaidWhenItIsNewer()
        {
            string file = Exported();
            void Made(string with) => Change(file, (about, _) => about["simulean"] = with);
            Made("0.9.0");
            using (var old = ModelFile.Read(file)) Assert.IsNull(SimuLeanWindow.NewerText(old));
            Made("99.0.0");
            using (var next = ModelFile.Read(file)) StringAssert.Contains("99.0.0", SimuLeanWindow.NewerText(next));
            Change(file, (about, _) => about["format"] = ModelFile.Format + 1);
            Refuses(file, "Update SimuLean");
        }

        [Test]
        public void ADamagedFileIsRefused()
        {
            string file = Exported(), bad = FileOf("Bad");
            byte[] good = File.ReadAllBytes(file);
            void Is(byte[] bytes, string says) { File.WriteAllBytes(bad, bytes); Refuses(bad, says); }
            Is(new byte[0], "not a model");
            Is(Encoding.UTF8.GetBytes("A letter, not a model."), "not a model");
            Is(good.Take(good.Length / 2).ToArray(), "damaged");
            Refuses(FileOf("Nowhere"), "There is no file");

            void Changed(Action<JObject, Dictionary<string, byte[]>> change, string says, bool listed = true) { File.WriteAllBytes(bad, good); Change(bad, change, listed); Refuses(bad, says); }
            Changed((_, e) => e["model/Line.unity"][40] ^= 1, "damaged", listed: false);
            Changed((_, e) => e.Remove("model/ModelCard.asset"), "damaged", listed: false);
            Changed((_, e) => e["model/more.txt"] = new byte[3], "damaged", listed: false);
            Changed((_, e) => e.Remove("model/Line.unity"), "damaged");
            Changed((_, e) => e["model/Line.unity"] = new byte[100], "damaged");
            Changed((about, _) => about.Remove("format"), "damaged");
            Changed((about, _) => about["files"] = "none", "damaged", listed: false);
            // a zip of something else
            File.Delete(bad);
            using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create)) zip.CreateEntry("letter.txt");
            Refuses(bad, "not a model");
        }

        [Test]
        public void AFileThatPointsOutsideTheModelIsRefused()
        {
            string file = Exported();
            byte[] good = File.ReadAllBytes(file);
            foreach (string path in new[] { "../out.txt", "model/../../out.txt", "model/a/../b.txt", "/out.txt", "C:/out.txt", "model/C:/out.txt", "model\\out.txt", "model//out.txt", "model/CON.txt", "model/a. /b.txt",
                                            "model/.hidden", "model/what?.txt", "rules/../x.cs", "rules/a/x.cs", "rules/x.txt", "other/x.txt", "model/" + new string('a', 300) })
            {
                File.WriteAllBytes(file, good);
                Change(file, (_, e) => e[path] = new byte[3]);
                Refuses(file, "was not opened");
            }
            foreach (string name in new[] { "../Line", "Line/x", "", "." })
            {
                File.WriteAllBytes(file, good);
                Change(file, (about, _) => about["name"] = name);
                Refuses(file, "was not opened");
            }
        }

        [Test, Platform("Win")]
        public void APathThatWindowsDoesNotTakeIsSaid()
        {
            string file = Exported();
            Change(file, (_, e) => e["model/" + new string('a', 230) + ".txt"] = new byte[3]);
            Refuses(file, "too long for Windows");
        }

        [Test]
        public void AFileThatIsTooLargeIsRefused()
        {
            string file = Exported();
            Change(file, (_, e) => e["model/zeros.bin"] = new byte[4 * 1024 * 1024]);   // small in the zip
            long most = ModelFile.MaxBytes;
            try
            {
                ModelFile.MaxBytes = 2 * 1024 * 1024;
                Refuses(file, "too large");
                // it says less than it unpacks to
                Change(file, (about, _) => about["files"].First(f => (string)f["path"] == "model/zeros.bin")["size"] = 10, listed: false);
                Refuses(file, "damaged");
            }
            finally { ModelFile.MaxBytes = most; }
        }

        [Test]
        public void AnOpeningThatFailsLeavesNothing()
        {
            string file = Exported();
            Change(file, (_, e) => e["rules/SentRule.cs"] = Encoding.UTF8.GetBytes(Rule));
            ModelFile.RulesFolder = Temp + "/Rules~/taken";   // where its rule would go there is a file
            Directory.CreateDirectory(Temp + "/Rules~");
            File.WriteAllText(ModelFile.RulesFolder, "");
            var before = Project();
            using (var incoming = ModelFile.Read(file)) Assert.Catch(() => ModelFile.Bring(incoming, open: false));
            CollectionAssert.AreEqual(before, Project());
            Assert.AreEqual(1, SimuLeanModels.List().Count);
        }

        [Test]
        public void TheCommandsExportAndImport()
        {
            var made = SessionState.GetString(AgentModels.Key, "");
            try
            {
                SimuLeanModels.Create("Line", open: false);
                JObject Do(string action, string model, string file) => JObject.FromObject(SimuLeanCommands.Models(action, model, open: false, file: file));
                Assert.AreEqual("Line", (string)Do("export", "Line", FileOf("Line"))["exported"]);
                void Fails(string says, string action, string model, string file) => StringAssert.Contains(says, Assert.Catch(() => Do(action, model, file)).Message);
                Fails("exists already", "export", "Line", FileOf("Line"));
                Fails("ends in", "export", "Line", Path.Combine(outside, "Line.zip"));
                Assert.AreEqual("Line_2", (string)Do("import", "", FileOf("Line"))["created"]["name"]);
                File.Copy(FileOf("Line"), FileOf("Garcia"));
                var named = Do("import", "", FileOf("Garcia"));
                Assert.AreEqual(("Garcia", "Line"), ((string)named["created"]["name"], (string)named["sentAs"]));
                Change(FileOf("Line"), (_, e) => e["model/Helper.cs"] = Encoding.UTF8.GetBytes("class HelperOfAnother { }"));
                Fails("Open Model File", "import", "", FileOf("Line"));
                Assert.AreEqual(3, SimuLeanModels.List().Count, "code is a person's to accept");
                Fails("file:", "list", "", "x.simulean");
            }
            finally { SessionState.SetString(AgentModels.Key, made); }
        }

        [Test]
        public void WhatThePersonIsToldNamesTheFileAndTheCopy()
        {
            string file = Exported();
            var m = SimuLeanModels.Get("Line");
            StringAssert.Contains(file.Replace('\\', '/'), SimuLeanWindow.ExportedText(ModelFile.Look(m), file));
            using (var incoming = ModelFile.Read(file))
            {
                string text = SimuLeanWindow.ArrivedText(incoming, ModelFile.Bring(incoming, open: false));
                StringAssert.Contains("copy of your own", text);
                StringAssert.Contains("this one is 'Line_2'", text);
            }
        }

        // ── what it could start or reach by itself ───────────────────────────

        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

        // the text of its scene with something else in it
        private static void InScene(string file, Func<string, string> change) => Change(file, (_, e) => e["model/Line.unity"] = Bytes(change(Encoding.UTF8.GetString(e["model/Line.unity"]))));

        // the file of a model with one component
        private string WithComponent<T>(Action<T> set) where T : Component
        {
            var m = With(SimuLeanModels.Create("Line", open: false), go => set(go.AddComponent<T>()));
            ModelFile.Export(m, FileOf("Line"));
            return FileOf("Line");
        }

        [Test]
        public void AModelNeverSaysWhichProgramRecordsItsVideo()
        {
            string file = WithComponent<SimRecorder>(r => { r.output = SimRecorder.VideoOutput.Ffmpeg; r.ffmpegPath = "Assets/Models/Line/data.bytes"; r.outputFolder = "../../elsewhere"; });
            using (var incoming = ModelFile.Read(file))
            {
                Assert.IsEmpty(incoming.Does, "there is nothing left to accept");
                var m = ModelFile.Bring(incoming, open: false);
                Assert.AreEqual(("", "Recordings", SimRecorder.VideoOutput.Ffmpeg), In(m, go => { var r = go.GetComponent<SimRecorder>(); return (r.ffmpegPath, r.outputFolder, r.output); }));
                string said = SimuLeanWindow.ArrivedText(incoming, m);
                StringAssert.Contains("data.bytes", said);
                StringAssert.Contains("elsewhere", said);
            }
            // as an override of a prefab's, whatever the order of its lines
            InScene(file, s => s + "--- !u!1001 &77\nPrefabInstance:\n  m_Modification:\n    m_Modifications:\n    - target: {fileID: 1}\n      value: evil.bytes\n      propertyPath: ffmpegPath\n");
            using (var incoming = ModelFile.Read(file)) StringAssert.Contains("evil.bytes", string.Join("; ", incoming.TakenOut));
            // in a layout
            Change(file, (_, e) => e["model/Layouts/Line/Wide.json"] = Bytes("{\"name\":\"Wide\",\"operations\":[{\"op\":\"set\",\"key\":\"ffmpegPath\",\"value\":\"by_key\"}],\"byHand\":{\"changed\":[{\"fields\":{\"SimRecorder.ffmpegPath\":\"by_\\u0068and\"}}]}}"));
            using (var incoming = ModelFile.Read(file))
            {
                string said = string.Join("; ", incoming.TakenOut);
                StringAssert.Contains("by_key", said);
                StringAssert.Contains("by_hand", said);
                StringAssert.DoesNotContain("by_", File.ReadAllText(incoming.Staging + "/model/Layouts/Line/Wide.json"));
            }
        }

        [Test]
        public void TheRecorderStartsOnlyAnFfmpegOfThisComputer()
        {
            Assert.AreEqual("ffmpeg", SimRecorder.FfmpegProgram(""));
            Assert.AreEqual("ffmpeg.exe", SimRecorder.FfmpegProgram("ffmpeg.exe"), "on the PATH");
            string own = Path.Combine(outside, "ffmpeg-7", "ffmpeg.exe");
            Assert.AreEqual(Path.GetFullPath(own).Replace('\\', '/'), SimRecorder.FfmpegProgram(own));
            foreach (string path in new[] { "//server/share/ffmpeg.exe", Path.Combine(outside, "data.bytes"), "notepad", SimuLeanProjectSettings.Load().modelsFolder + "/Line/ffmpeg.bytes" })
                Assert.IsNull(SimRecorder.FfmpegProgram(path), path);
        }

        [Test]
        public void WhatAModelWouldDoByItselfIsAskedAboutAndRefusedToAgents()
        {
            string file = WithComponent<SimuLean.Unity.Naval.UnityBlockBreakdown>(b => b.databasePath = "D:/data/ships.db");
            byte[] good = File.ReadAllBytes(file);
            using (var incoming = ModelFile.Read(file)) StringAssert.Contains("D:/data/ships.db", SimuLeanWindow.DoesText(incoming));
            Assert.IsNull(SimuLeanWindow.CodeText(new ModelFile.Incoming()));
            Assert.IsNull(SimuLeanWindow.DoesText(new ModelFile.Incoming()));
            var made = SessionState.GetString(AgentModels.Key, "");
            try
            {
                int before = SimuLeanModels.List().Count;
                StringAssert.Contains("Open Model File", Assert.Catch(() => SimuLeanCommands.Models("import", "", open: false, file: file)).Message);
                Assert.AreEqual(before, SimuLeanModels.List().Count);
            }
            finally { SessionState.SetString(AgentModels.Key, made); }

            void Does(string says, Action<Dictionary<string, byte[]>> change)
            {
                File.WriteAllBytes(file, good);
                Change(file, (_, e) => change(e));
                using (var incoming = ModelFile.Read(file)) StringAssert.Contains(says, string.Join("; ", incoming.Does));
            }
            const string head = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &1\nMonoBehaviour:\n";
            string Event(string calls) => head + $"  m_OnClick:\n    m_PersistentCalls:\n      {calls}:\n      - m_Target: {{fileID: 0}}\n        m_TargetAssemblyTypeName: System.Diagnostics.Process, System\n        m_MethodName: Start\n        m_Arguments:\n          m_StringArgument: calc.exe\n";
            foreach (string calls in new[] { "m_Calls", "m_Listeners" })   // the second is what Unity called it before
                Does("System.Diagnostics.Process.Start (\"calc.exe\")", e => e["model/Button.prefab"] = Bytes(Event(calls)));
            Does("an event calls", e => e["model/Button.prefab"] = Bytes(head + "  a: {m_Calls: [{m_MethodName: Start}]}\n"));
            Does("calls the method Quit", e => e["model/Walk.fbx.meta"] = Bytes("fileFormatVersion: 2\nModelImporter:\n  animations:\n  - events:\n    - time: 0\n      functionName: Quit\n"));
            Does(@"\\server\share", e => e["model/Table.asset"] = Bytes(head + "  fileName: '\\\\server\\share\\a.csv'\n"));
            Does("//server/share", e => e["model/Table.asset"] = Bytes(head + "  texts:\n  - naval:blocks://server/share/a.csv\n"));
            Does("names it makes", e => e["model/Layouts/Line/Wide.json"] = Bytes("{\"operations\":[{\"op\":\"set\",\"key\":\"ffmpeg${x}\",\"value\":\"a\"}]}"));
            Does("an event calls", e => e["model/Layouts/Line/Wide.json"] = Bytes("{\"byHand\":{\"fields\":{\"Button.m_OnClick.m_PersistentCalls.m_C\\u0061lls.Array.data[0].m_MethodName\":\"Start\"}}}"));
            Does("Hull.blend", e => e["model/Hull.blend"] = new byte[8]);
            Does("http://a.b/c", e => e["model/Film.prefab"] = Bytes(head + "  m_Url: http://a.b/c\n"));
            File.WriteAllBytes(file, good);
            InScene(file, s => s.Replace("D:/data/ships.db", "") + "--- !u!114 &78\nMonoBehaviour:\n  note: https://a.b/c // and more\n  m_OnClick:\n    m_PersistentCalls:\n      m_Calls: []\n");
            using (var incoming = ModelFile.Read(file)) Assert.IsEmpty(incoming.Does, "an address in a text, and an event that calls nothing");
        }

        [Test]
        public void APlannerOfThisComputerIsAskedAboutWithItsCommand()
        {
            var reach = new ModelReach(new List<SimuLean.Planning.PlannerProgram> { new SimuLean.Planning.PlannerProgram { Name = "My solver", Executable = "C:/Python/python.exe", Arguments = { "C:/plan.py" } } });
            reach.LookAt("Line.unity", "%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  description: about My solver\n", false);
            Assert.IsEmpty(reach.Does, "a text that mentions it starts nothing");
            reach.LookAt("Line.unity", "%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  planner: My solver\n", false);
            StringAssert.Contains("'My solver': C:/Python/python.exe C:/plan.py", reach.Does.Single());
        }

        [Test]
        public void AProgramIsRefusedWhateverItsNameIs()
        {
            string file = Exported();
            byte[] good = File.ReadAllBytes(file);
            var windows = new byte[128];
            windows[0] = (byte)'M'; windows[1] = (byte)'Z';
            foreach (byte[] program in new[] { windows, new byte[] { 0x7f, (byte)'E', (byte)'L', (byte)'F', 2 }, new byte[] { 0xcf, 0xfa, 0xed, 0xfe, 7 }, new byte[] { 0xca, 0xfe, 0xba, 0xbe, 0 } })
            {
                File.WriteAllBytes(file, good);
                Change(file, (_, e) => e["model/data.bytes"] = program);
                Refuses(file, "brings a program");
            }
            File.WriteAllBytes(file, good);
            Change(file, (_, e) => { e["model/data.bytes"] = Bytes("MZ,quantity\n1,2\n"); });
            using (ModelFile.Read(file)) { }
            var m = SimuLeanModels.Get("Line");
            File.WriteAllBytes(m.Folder + "/data.bytes", windows);
            CollectionAssert.DoesNotContain(ModelFile.Look(m).Files, "data.bytes");
            StringAssert.Contains("data.bytes", string.Join("; ", ModelFile.Look(m).LeftOut));
        }

        [Test]
        public void WhatCannotBeCheckedIsRefused()
        {
            string file = Exported();
            byte[] good = File.ReadAllBytes(file);
            void Is(string path, byte[] bytes, string says) { File.WriteAllBytes(file, good); Change(file, (_, e) => e[path] = bytes); Refuses(file, says); }
            Is("model/A.prefab", Bytes("%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  \"ffmpeg\\x50ath\": evil.exe\n"), "not written as Unity writes it");
            Is("model/A.prefab", Bytes("%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  ? ffmpegPath\n  : evil.exe\n"), "not written as Unity writes it");
            Is("model/A.prefab", new byte[200], "not saved as text");
            Is("model/A.inputactions.meta", Bytes("fileFormatVersion: 2\nScriptedImporter:\n  a: {generateWrapperCode: 1}\n"), "would write code");
        }

        [Test]
        public void AnAssetInBinaryFormThatHoldsMoreThanDataIsNotOpened()
        {
            string binary = Temp + "/Card.asset", file = Exported();
            UnityEditorInternal.InternalEditorUtility.SaveToSerializedFileAndForget(new UnityEngine.Object[] { ScriptableObject.CreateInstance<SimuLeanModelCard>() }, binary, false);
            byte[] bytes = File.ReadAllBytes(binary);
            File.Delete(binary);
            Change(file, (_, e) => e["model/More.asset"] = bytes);
            using (var incoming = ModelFile.Read(file)) StringAssert.Contains("binary form", Assert.Throws<InvalidDataException>(() => ModelFile.Bring(incoming, open: false)).Message);
            Assert.AreEqual(1, SimuLeanModels.List().Count);
        }

        // ── what goes with it, at the end of the chain ───────────────────────

        [Test]
        public void WhatIsNamedInAPieceAStudyOrALayoutGoesWithIt()
        {
            Directory.CreateDirectory(ModelFile.RulesFolder);
            File.WriteAllText(ModelFile.RulesFolder + "/SentRule.cs", Rule);
            Directory.CreateDirectory(Temp + "/Shared");
            foreach (string t in new[] { "piece", "level", "layout", "unused" }) File.WriteAllText(Temp + $"/Shared/{t}.csv", t + "\n1\n");
            AssetDatabase.Refresh();
            var part = new GameObject("Part");
            part.AddComponent<UnityDataTable>().fileName = Temp + "/Shared/piece.csv";
            part.AddComponent<UnitySource>().tableSource = "SentRule";
            PrefabUtility.SaveAsPrefabAsset(part, Temp + "/Shared/Part.prefab");
            UnityEngine.Object.DestroyImmediate(part);
            var m = With(SimuLeanModels.Create("Line", open: false), go =>
            {
                PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Temp + "/Shared/Part.prefab"), go.transform);
                go.AddComponent<Optimizer>().Parameters.Add(new SimuLean.Optimization.ParameterSpec { texts = { "other", Temp + "/Shared/level.csv" } });
            });
            LayoutFiles.Write(m.ScenePath, new SceneLayout { Name = "Wide", Operations = new JArray(new JObject { ["op"] = "set", ["key"] = "fileName", ["value"] = Temp + "/Shared/layout.csv" }) });

            var contents = ModelFile.Export(m, FileOf("Line"));
            CollectionAssert.AreEquivalent(new[] { "Part.prefab", "piece.csv", "level.csv", "layout.csv" }, contents.Pieces.Keys.Select(Path.GetFileName));
            CollectionAssert.AreEqual(new[] { "SentRule.cs" }, contents.Rules.Select(Path.GetFileName));
            Assert.IsEmpty(contents.LeftOut);

            AssetDatabase.DeleteAsset(m.Folder);
            AssetDatabase.DeleteAsset(Temp + "/Shared");
            var opened = Bring(FileOf("Line"));
            var named = In(opened, go => (piece: go.GetComponentInChildren<UnityDataTable>().fileName, level: go.GetComponent<Optimizer>().Parameters[0].texts[1]));
            string layout = (string)LayoutFiles.Read(opened.ScenePath, "Wide").Operations[0]["value"];
            foreach (var (path, holds) in new[] { (named.piece, "piece"), (named.level, "level"), (layout, "layout") })
            {
                StringAssert.StartsWith(opened.Folder + "/", path);
                StringAssert.StartsWith(holds, File.ReadAllText(path));
            }
        }

        // ── names, paths and what is deleted ─────────────────────────────────

        [Test]
        public void DeletingAModelNamesThoseThatShareItsScript()
        {
            var a = SimuLeanModels.Create("Line", open: false);
            var b = SimuLeanModels.Create("Other", open: false);
            StringAssert.DoesNotContain("will not work", SimuLeanWindow.DeleteText(a));
            // a script that Unity does not compile here: only its reference counts
            File.WriteAllText(a.Folder + "/Helper.txt", "class HelperOfAnother { }");
            AssetDatabase.Refresh();
            File.AppendAllText(b.ScenePath, $"--- !u!114 &79\nMonoBehaviour:\n  m_Script: {{fileID: 11500000, guid: {AssetDatabase.AssetPathToGUID(a.Folder + "/Helper.txt")}, type: 3}}\n");
            StringAssert.Contains("Other", SimuLeanWindow.DeleteText(a));
            StringAssert.Contains("will not work without them", SimuLeanWindow.DeleteText(a));
        }

        [Test]
        public void AnOpeningThatFailsNeverTakesTheFolderOfTheModelsWithIt()
        {
            string file = Exported();
            Change(file, (_, e) => e["rules/SentRule.cs"] = Bytes(Rule));
            SimuLeanModels.ModelsFolderOverride = Temp + "/Other models";
            Directory.CreateDirectory(Temp + "/Other models/Mine");   // Unity has not seen it yet
            File.WriteAllText(Temp + "/Other models/Mine/notes.txt", "mine");
            ModelFile.RulesFolder = Temp + "/Rules~/taken";
            Directory.CreateDirectory(Temp + "/Rules~");
            File.WriteAllText(ModelFile.RulesFolder, "");
            using (var incoming = ModelFile.Read(file)) Assert.Catch(() => ModelFile.Bring(incoming, open: false));
            Assert.AreEqual("mine", File.ReadAllText(Temp + "/Other models/Mine/notes.txt"));
            CollectionAssert.AreEqual(new[] { "Mine" }, Directory.GetDirectories(Temp + "/Other models").Select(Path.GetFileName));
            CollectionAssert.DoesNotContain(Directory.GetDirectories(Temp).Select(Path.GetFileName), "Other models 1");

            SimuLeanModels.ModelsFolderOverride = Temp + "/No models yet";
            using (var incoming = ModelFile.Read(file)) Assert.Catch(() => ModelFile.Bring(incoming, open: false));
            Assert.IsFalse(Directory.Exists(Temp + "/No models yet"), "the one that it made goes");
        }

        [Test]
        public void AModelWithAnotherSceneOfTheNewNameTakesTheNextOne()
        {
            string file = Exported();
            Change(file, (_, e) => { e["model/Line_2.unity"] = e["model/Line.unity"]; e["model/Layouts/Line_3/Wide.json"] = Bytes("{\"operations\":[]}"); });
            var m = Bring(file);
            Assert.AreEqual("Line_4", m.Name);
            Assert.IsTrue(File.Exists(m.Folder + "/Line_2.unity") && File.Exists(m.Folder + "/Line_4.unity") && Directory.Exists(m.Folder + "/Layouts/Line_3"));
            File.Copy(file, FileOf("Line_2"));
            Assert.AreEqual("Line_2_2", Bring(FileOf("Line_2")).Name, "also when the name of the file is the one");
        }

        [Test, Platform("Win")]
        public void ThePathsAreMeasuredWithTheNameThatTheModelGets()
        {
            int root = (Path.GetFullPath(Models) + "/").Length;
            string file = Exported("L"), other = new string('n', 30), named = FileOf(other);
            // with the longer name it fits in the model's folder, and not in that of its layouts, which takes the name too
            string layout = "Layouts/L/" + new string('a', 259 - 5 - root - $"{other}_99/Layouts/L/.json".Length - 10) + ".json";
            Change(file, (_, e) => e["model/" + layout] = Bytes("{\"operations\":[]}"));
            using (ModelFile.Read(file)) { }
            File.Copy(file, named);
            Refuses(named, "too long for Windows");
        }
    }
}
