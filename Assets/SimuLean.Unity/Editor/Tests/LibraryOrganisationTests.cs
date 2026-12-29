using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Library's organisation, whatever is added to it: every entry belongs to one known pack and has one known
    /// role, a preset's menu path says both (so the menu and the window show it in the same place), a name is not used
    /// twice in a pack, a variant folds only under a tile of its own pack and role that shares its script, and a preset
    /// that places a type of another pack declares that pack.
    /// </summary>
    public class LibraryOrganisationTests
    {
        private static List<SimuLeanWindow.Entry> Shown() => SimuLeanWindow.CollectEntries().Where(e => !e.Hidden).ToList();

        [Test]
        public void EveryTabOfTheWindowIsInOneSection()
            => CollectionAssert.AreEqual(SimuLeanWindow.AllTabs, SimuLeanWindow.TabsInSections);

        [Test]
        public void EveryEntryHasAPackAndARole()
        {
            var entries = SimuLeanWindow.CollectEntries();
            Assert.Greater(entries.Count, 100);
            var noPack = entries.Where(e => e.Pack != SimuLeanPacks.Core && !SimuLeanPacks.Optional.Contains(e.Pack)).Select(e => e.Name).ToList();
            Assert.IsEmpty(noPack, "entries of a pack SimuLean does not know: " + string.Join(", ", noPack));
            var noRole = entries.Where(e => !SimuLeanRoles.IsKnown(e.Role)).Select(e => e.MenuPath ?? e.Name).ToList();
            Assert.IsEmpty(noRole, "entries without a known role (a preset's menu path is GameObject/SimuLean/[Pack/]Role[/Sub-heading]/Name, " +
                                   "written with the SimuLeanPacks and SimuLeanRoles constants): " + string.Join(", ", noRole));
            var noSection = entries.Where(e => string.IsNullOrEmpty(e.Section)).Select(e => e.Name).ToList();
            Assert.IsEmpty(noSection, "entries drawn in no section: " + string.Join(", ", noSection));
        }

        [Test]
        public void APresetsMenuPathIsItsPackItsRoleAndItsName()
        {
            var presets = SimuLeanWindow.CollectEntries().Where(e => e.MenuPath != null).ToList();
            Assert.Greater(presets.Count, 100);
            foreach (var e in presets)
            {
                string folder = SimuLeanRoles.MenuRoot + (e.Pack == SimuLeanPacks.Core ? "" : e.Pack + "/") + e.Role + "/"
                                + (e.Subheading.Length > 0 ? e.Subheading + "/" : "");
                Assert.AreEqual(folder + e.Name, e.MenuPath, $"'{e.Name}': the menu shows it where the Library does");
            }
        }

        [Test]
        public void TheMenuPathSaysThePackAndTheRole()
        {
            Assert.IsTrue(SimuLeanRoles.TryParseMenu("GameObject/SimuLean/Storage/Pallet Rack", out string pack, out string role, out string sub, out string name));
            Assert.AreEqual((SimuLeanPacks.Core, SimuLeanRoles.Storage, "", "Pallet Rack"), (pack, role, sub, name), "no pack folder: the core");
            Assert.IsTrue(SimuLeanRoles.TryParseMenu("GameObject/SimuLean/Healthcare/Templates/Rooms/Triage Room", out pack, out role, out sub, out name));
            Assert.AreEqual((SimuLeanPacks.Healthcare, SimuLeanRoles.Templates, "Rooms", "Triage Room"), (pack, role, sub, name), "a sub-heading");
            Assert.IsFalse(SimuLeanRoles.TryParseMenu("GameObject/SimuLean/Healthcare/Triage", out _, out _, out _, out _), "a pack's preset says its role too");
            Assert.IsFalse(SimuLeanRoles.TryParseMenu("GameObject/SimuLean/Teams/Operators", out _, out _, out _, out _), "a folder that is no role");
            Assert.IsFalse(SimuLeanRoles.TryParseMenu("GameObject/SimuLean/Stations/A/B/Bench", out _, out _, out _, out _), "one sub-heading at most");
            Assert.IsFalse(SimuLeanRoles.TryParseMenu("GameObject/Other/Stations/Bench", out _, out _, out _, out _));
            foreach (string role2 in SimuLeanRoles.Elements.Concat(SimuLeanRoles.Tools))
                Assert.IsFalse(string.IsNullOrEmpty(SimuLeanRoles.Heading(role2)), role2);
            CollectionAssert.IsEmpty(SimuLeanRoles.Elements.Intersect(SimuLeanRoles.Tools), "a role is under Elements or under Tools");
            CollectionAssert.IsEmpty(SimuLeanRoles.Elements.Concat(SimuLeanRoles.Tools).Intersect(SimuLeanPacks.Optional), "a role is not named as a pack");
        }

        [Test]
        public void ANameIsUsedOnceInAPack()
        {
            var twice = Shown().GroupBy(e => (e.Pack, e.Name)).Where(g => g.Count() > 1)
                .Select(g => g.Key.Pack + " / " + g.Key.Name).OrderBy(n => n).ToList();
            Assert.IsEmpty(twice, "two Library entries of a pack share a name: " + string.Join(", ", twice));
        }

        [Test]
        public void ANameHasNoParameterInParentheses()
        {
            var marked = Shown().Where(e => e.Name.Contains("(") || e.Name.Contains(")")).Select(e => e.Name).ToList();
            Assert.IsEmpty(marked, "a Library name is the object and what tells it apart, no parameters in parentheses: " + string.Join(", ", marked));
        }

        [Test]
        public void AVariantNamesTheScriptItPlaces()
        {
            var all = SimuLeanWindow.CollectEntries();
            var scripts = new HashSet<System.Type>(all.Where(e => e.MenuPath == null && e.Type != null).Select(e => e.Type));
            var loose = all.Where(e => e.VariantOf != null && !scripts.Contains(e.VariantOf)).Select(e => $"{e.Name} ({e.VariantOf.Name})").ToList();
            Assert.IsEmpty(loose, "variants of a type that is no element or tool of the Library (a preset of several elements is a template: " +
                                  "no [SimuLeanVariantOf], the Templates role): " + string.Join(", ", loose));
        }

        [Test]
        public void AVariantFoldsOnlyUnderATileOfItsOwnPackRoleAndScript()
        {
            var all = SimuLeanWindow.CollectEntries();
            var visible = Shown();
            int variants = visible.Count(e => e.VariantOf != null);
            var folds = SimuLeanWindow.Fold(visible, all);
            Assert.IsNotEmpty(folds, "the Library folds some variants");
            foreach (var fold in folds)
                foreach (var v in fold.Value)
                {
                    Assert.AreEqual(fold.Key.Pack, v.Pack, $"'{v.Name}' folded under '{fold.Key.Name}' of another pack");
                    Assert.AreEqual(fold.Key.Role, v.Role, $"'{v.Name}' folded under '{fold.Key.Name}' of another section");
                    var script = fold.Key.VariantOf ?? fold.Key.Type;
                    Assert.AreEqual(script, v.VariantOf, $"'{v.Name}' folded under '{fold.Key.Name}', which is another script");
                }
            Assert.AreEqual(variants, folds.Sum(f => f.Value.Count) + visible.Count(e => e.VariantOf != null),
                "a variant is either folded once or still a tile");
        }

        /// <summary>The packs, other than the core, of the Library types a preset places: the type it is a variant of and,
        /// placed once in <paramref name="scene"/>, every element and tool under what it made.</summary>
        private static HashSet<string> PacksPlacedBy(SimuLeanWindow.Entry preset, Dictionary<System.Type, string> packOfType, Scene scene)
        {
            var packs = new HashSet<string>();
            if (preset.VariantOf != null && packOfType.TryGetValue(preset.VariantOf, out string own)) packs.Add(own);
            SimuLeanWindow.Place(preset, Vector3.zero);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (c != null && packOfType.TryGetValue(c.GetType(), out string pack)) packs.Add(pack);
                Object.DestroyImmediate(root);
            }
            return packs;
        }

        [Test]
        public void APresetDeclaresThePacksOfTheTypesItPlaces()
        {
            var all = SimuLeanWindow.CollectEntries();
            var packOfType = all.Where(e => e.MenuPath == null && e.Type != null && e.Pack != SimuLeanPacks.Core)
                                .GroupBy(e => e.Type).ToDictionary(g => g.Key, g => g.First().Pack);
            Assert.IsNotEmpty(packOfType, "the packs bring types of their own");
            foreach (var e in all.Where(e => e.Requires.Length > 0))
            {
                Assert.IsNotNull(e.MenuPath, $"'{e.Name}': [SimuLeanRequires] is a preset's");
                foreach (string r in e.Requires)
                {
                    CollectionAssert.Contains(SimuLeanPacks.Optional, r, $"'{e.Name}' requires '{r}', which is no pack");
                    Assert.AreNotEqual(e.Pack, r, $"'{e.Name}' requires its own pack");
                }
            }

            // each preset placed once, in a scene of its own when the open one is saved (nothing of the user's is touched)
            var active = SceneManager.GetActiveScene();
            bool temporary = !string.IsNullOrEmpty(active.path);
            var scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            var undeclared = new List<string>();
            int placed = 0;
            bool ignore = LogAssert.ignoreFailingMessages;
            try
            {
                if (temporary) SceneManager.SetActiveScene(scene);
                LogAssert.ignoreFailingMessages = true;      // a preset says what it lacks; this test reads what it places
                foreach (var e in all.Where(e => e.MenuPath != null && !e.NotInstalled && e.Available))
                {
                    HashSet<string> uses;
                    try { uses = PacksPlacedBy(e, packOfType, scene); }
                    catch (System.Exception) { foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root); continue; }
                    placed++;
                    uses.Remove(e.Pack);
                    uses.ExceptWith(e.Requires);
                    if (uses.Count > 0)
                        undeclared.Add($"{e.Pack} / {e.Name} places types of {string.Join(", ", uses.OrderBy(p => p))}");
                }
            }
            finally
            {
                LogAssert.ignoreFailingMessages = ignore;
                if (temporary) { if (active.IsValid()) SceneManager.SetActiveScene(active); EditorSceneManager.CloseScene(scene, true); }
                else foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
            }
            Assert.Greater(placed, 50, "the presets were placed");
            Assert.IsEmpty(undeclared, "a preset that places a type of another pack declares it with [SimuLeanRequires(SimuLeanPacks.X)] " +
                                       "(it is listed only while that pack is installed):\n" + string.Join("\n", undeclared));
        }

        [Test]
        public void APresetIsListedOnlyWhileThePacksItRequiresAreInstalled()
        {
            foreach (var e in SimuLeanWindow.CollectEntries())
                Assert.AreEqual(e.Requires.All(LibraryModels.IsInstalled), e.Available, e.Name);
            // a classification that gives a pack content which is not in the project: that pack is not installed
            var table = PackContents.Read();
            var absent = new PackContents.Table { folders = table.folders.ToList(), assets = table.assets.ToList(), softReferences = table.softReferences.ToList() };
            absent.folders.Add(new PackContents.Folder { folder = "PhantomModel", pack = "Phantom" });
            using (PackContents.Using(absent))
            {
                Assert.IsFalse(LibraryModels.IsInstalled("Phantom"));
                var needs = new SimuLeanWindow.Entry { Name = "Phantom Tank", MenuPath = "GameObject/SimuLean/Stations/Phantom Tank", Requires = new[] { "Phantom" } };
                Assert.IsFalse(needs.Available, "it needs a pack that is not installed: not listed");
                Assert.IsFalse(needs.NotInstalled, "its own pack is there");
                StringAssert.Contains("needs the Phantom pack, which is not installed", SimuLeanCommands.NotPlaceable(needs));
                var preset = new SimuLeanWindow.Entry { Name = "Phantom Station", MenuPath = "GameObject/SimuLean/Phantom/Stations/Phantom Station", Pack = "Phantom" };
                Assert.IsTrue(preset.NotInstalled, "a preset of a pack that is not installed");
                Assert.IsTrue(preset.Available, "listed, as not installed");
                StringAssert.Contains("simulean_packs action=install pack=Phantom", SimuLeanCommands.NotPlaceable(preset));
                var element = new SimuLeanWindow.Entry { Name = "Phantom Element", Type = typeof(UnityQueue), Pack = "Phantom" };
                Assert.IsFalse(element.NotInstalled, "a pack's element type is code: it places without the pack's content");
                Assert.IsNull(SimuLeanCommands.NotPlaceable(element));
            }
            Assert.IsTrue(LibraryModels.IsInstalled("Phantom"), "the tree's own classification again: a pack it gives nothing has nothing to install");
            var plain = new SimuLeanWindow.Entry { Name = "Needs a pack without content", MenuPath = "GameObject/SimuLean/Stations/Y", Requires = new[] { SimuLeanPacks.Manufacturing } };
            Assert.IsTrue(plain.Available, "Manufacturing has no content of its own: always there");
        }

        [Test]
        public void EveryShownPackHasTilesOfItsOwn()
        {
            var all = SimuLeanWindow.CollectEntries();
            foreach (string pack in SimuLeanPacks.Optional)
            {
                var visible = Shown().Where(e => e.Pack == pack && !e.IsTool && !e.Visual).ToList();
                SimuLeanWindow.Fold(visible, all);
                Assert.GreaterOrEqual(visible.Count, 3, $"the {pack} pack shows tiles of its own under Elements");
            }
        }

    }
}
