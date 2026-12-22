using System;
using System.Collections.Generic;
using System.Linq;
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
                .Where(p => p != Showcases && !SimuLeanPacks.Optional.Contains(p)).Distinct().ToList();
            Assert.IsEmpty(unknown, "packs SimuLean does not know: " + string.Join(", ", unknown));
        }
    }
}
