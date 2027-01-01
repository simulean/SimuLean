using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The classification of the library into content packs (<see cref="PackContents"/>, written by
    /// <c>Tools/Packs/classify.py</c>): a missing pack must leave the core whole, so no core asset references a pack's
    /// asset and no pack references another pack's (the Showcases scenes may use every pack). Checked over Unity's own
    /// dependency graph: an asset's pack is the pack folder it lies in.
    /// </summary>
    public class PackContentTests
    {
        const string Showcases = "Showcases";
        static readonly string[] Kinds = { "t:Scene", "t:Prefab", "t:Material", "t:AnimatorController", "t:ScriptableObject" };

        [Test]
        public void PacksDependOnlyOnCore()
        {
            var soft = new HashSet<string>(PackContents.SoftReferences(), StringComparer.Ordinal);
            // the Models tab's folder holds the user's own models, not the library: they use any pack (classify.py skips it too)
            string userModels = (SimuLeanProjectSettings.Load().modelsFolder ?? "").Trim().Replace('\\', '/').TrimEnd('/') + "/";
            var owners = Kinds.SelectMany(k => AssetDatabase.FindAssets(k, new[] { "Assets" }))
                .Distinct().Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !soft.Contains(p) && !p.StartsWith(userModels, StringComparison.Ordinal)).ToList();
            Assert.Greater(owners.Count, 100, "the project's scenes, prefabs and materials");
            var wrong = new List<string>();
            foreach (var path in owners)
            {
                string mine = PackContents.PackOfAsset(path);
                if (mine == Showcases) continue;
                foreach (var dep in AssetDatabase.GetDependencies(path, false))
                {
                    if (dep.EndsWith(".cs", StringComparison.Ordinal)) continue;
                    string theirs = PackContents.PackOfAsset(dep);
                    if (theirs != SimuLeanPacks.Core && theirs != mine)
                        wrong.Add($"{path} ({mine}) -> {dep} ({theirs})");
                }
            }
            Assert.IsEmpty(wrong, "a pack's content used outside it (rerun Tools/Packs/classify.py --write, or hoist the " +
                                  "asset to the core): " + string.Join("; ", wrong.Take(20)));
        }

        /// <summary>An element made again as another type leaves a shot with no target, and nothing tells it until a take is asked.
        /// Read from the scenes' text: opening them all takes minutes.</summary>
        [Test]
        public void EveryShotOfAnExampleStillHasWhatItFrames()
        {
            var shot = new Regex(@"\n  - name: ([^\n]*)\n    framing: (\d+)\n(.*?)\n    distance:", RegexOptions.Singleline);
            var lost = new List<string>();
            foreach (var s in PackContents.Read().assets.Where(a => a.path.EndsWith(".unity", StringComparison.Ordinal) && File.Exists(a.path)))
                foreach (Match m in shot.Matches(File.ReadAllText(s.path).Replace("\r\n", "\n")))
                {
                    var framing = (SimRecorder.ShotFraming)int.Parse(m.Groups[2].Value);
                    bool needsTarget = framing == SimRecorder.ShotFraming.Element || framing == SimRecorder.ShotFraming.Orbit;
                    if ((needsTarget && m.Groups[3].Value.Contains("target: {fileID: 0}")) || m.Groups[3].Value.Contains("- {fileID: 0}"))
                        lost.Add($"{s.path}: {m.Groups[1].Value}");
                }
            Assert.IsEmpty(lost, "shots whose target is gone");
        }

        [Test]
        public void AnExampleListsThePacksItsModelsComeFrom()
        {
            var scenes = PackContents.Read().assets.Where(a => a.path.EndsWith(".unity", StringComparison.Ordinal)).ToList();
            Assert.IsNotEmpty(scenes);
            foreach (var s in scenes)
            {
                CollectionAssert.DoesNotContain(s.requires, s.pack, s.path + ": its own pack is not a requirement");
                if (!LibraryModels.IsInstalled(s.pack) || s.requires.Any(p => !LibraryModels.IsInstalled(p))) continue;
                // what the scene references itself, by Unity's own graph (a pack's prefab in between counts too)
                var used = AssetDatabase.GetDependencies(s.path, false).Select(PackContents.PackOfAsset)
                    .Where(p => p != SimuLeanPacks.Core && p != s.pack).Distinct().ToList();
                Assert.IsEmpty(used.Except(s.requires), $"{s.path} uses packs it does not list (python Tools/Packs/classify.py --write)");
            }
            CollectionAssert.AreEqual(new[] { SimuLeanPacks.Showcases, SimuLeanPacks.Shipbuilding },
                PackContents.PacksOfScene("Assets/SimuLean.Packs/Showcases/Scenes/Shipyard_Block_Workshop.unity"));
            CollectionAssert.IsEmpty(PackContents.PacksOfScene("Assets/MyModels/Line.unity"), "a user's scene is not classified");
        }

        [Test]
        public void NoFixtureSceneOfTestsIsListedAmongAPacksScenes()
        {
            CollectionAssert.IsEmpty(PackContents.Read().assets.Where(a => a.path.Contains("/Tests/")).Select(a => a.path));
        }

        [Test]
        public void TheExamplesOfAPackThatIsNotInstalledAreListedWithWhatTheyLack()
        {
            var table = new PackContents.Table
            {
                assets =
                {
                    new PackContents.Asset { path = "Assets/SimuLean.Packs/NotHere/Scenes/Big_Yard.unity", pack = "NotHere", requires = { "NorHere" } },
                    new PackContents.Asset { path = "Assets/SimuLean.Packs/NorHere/Prefabs/X.prefab", pack = "NorHere" },
                },
            };
            using (PackContents.Using(table))
            {
                var e = SimuLeanModels.ExamplesWithNotInstalled().Single(x => x.Name == "Big_Yard");
                Assert.IsFalse(e.InProject);
                Assert.AreEqual("Big Yard", e.DisplayName);
                CollectionAssert.AreEqual(new[] { "NotHere", "NorHere" }, e.MissingPacks);
                var error = Assert.Throws<ArgumentException>(() => SimuLeanCommands.ExampleNamed("big_yard"));
                StringAssert.Contains("simulean_packs action=install pack=NorHere", error.Message);
            }
            Assert.IsFalse(SimuLeanModels.Examples().Any(x => x.Name == "Big_Yard"), "only the project's scenes are examples to copy");
        }

        [Test]
        public void ThePacksOfSeveralShowcasesAreInstalledOnceEach()
        {
            var rows = new List<ShowcasePicker.Row>
            {
                new ShowcasePicker.Row { ScenePath = "a", Missing = { SimuLeanPacks.Showcases } },
                new ShowcasePicker.Row { ScenePath = "b", Missing = { SimuLeanPacks.Showcases, SimuLeanPacks.Healthcare } },
                new ShowcasePicker.Row { ScenePath = "c", Missing = { SimuLeanPacks.Showcases, SimuLeanPacks.Healthcare } },
                new ShowcasePicker.Row { ScenePath = "d", Missing = { SimuLeanPacks.Showcases, SimuLeanPacks.Ports } },
            };
            CollectionAssert.AreEqual(new[] { SimuLeanPacks.Showcases, SimuLeanPacks.Healthcare }, ShowcasePicker.PacksFor(rows, new[] { "a", "b", "c" }));
            CollectionAssert.IsEmpty(ShowcasePicker.PacksFor(rows, new string[0]));
        }

        [Test]
        public void EveryFolderHasOnePack()
        {
            var table = PackContents.Read();
            var twice = table.folders.GroupBy(f => f.folder).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.IsEmpty(twice, "a folder listed for two packs");
            var gone = table.folders.Where(f => LibraryModels.IsInstalled(f.pack) && LibraryModels.FolderPath(f.folder) == null)
                .Select(f => f.folder).ToList();
            Assert.IsEmpty(gone, "a folder classified but missing from its installed pack: " + string.Join(", ", gone));
            var unknown = table.folders.Select(f => f.pack).Concat(table.assets.Select(a => a.pack))
                .Where(p => !SimuLeanPacks.ContentOnly.Contains(p) && !SimuLeanPacks.Optional.Contains(p)).Distinct().ToList();
            Assert.IsEmpty(unknown, "packs SimuLean does not know: " + string.Join(", ", unknown));
        }
    }
}
