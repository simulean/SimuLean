using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The classification of the library's content into packs, shipped with the core so that a pack's content is known
    /// without the pack installed: each model folder's pack (a folder not listed is the core's) and each pack's prefabs
    /// and example scenes, at their path in the pack's folder. It is the generated file
    /// <see cref="FilePath"/>, written from the development tree by <c>python Tools/Packs/classify.py --write</c> and
    /// reviewed, never edited by hand (<c>docs/content-packs-design.md</c> §4).
    /// </summary>
    public static class PackContents
    {
        /// <summary>The classification file.</summary>
        public const string FilePath = "Assets/SimuLean.Unity/Core/PackContents.json";

        [Serializable] public class Folder { public string folder; public string pack; }
        [Serializable]
        public class Asset
        {
            public string path; public string pack;
            /// <summary>A scene: the other packs its models come from (none = its own pack and the core are enough).</summary>
            public List<string> requires = new List<string>();
        }

        [Serializable]
        public class Table
        {
            /// <summary>Model folders of a pack (a folder not listed is the core's).</summary>
            public List<Folder> folders = new List<Folder>();
            /// <summary>Other assets of a pack: its prefabs and example scenes (Showcases: the heavy scenes).</summary>
            public List<Asset> assets = new List<Asset>();
            /// <summary>Core assets allowed to reference a pack's content: registries that tolerate a missing entry.</summary>
            public List<string> softReferences = new List<string>();
        }

        static Dictionary<string, string> byFolder;

        /// <summary>Forget the loaded table (the file was rewritten).</summary>
        public static void Invalidate() { byFolder = null; assetPacks = null; }

        static Dictionary<string, string> Map()
        {
            if (byFolder != null) return byFolder;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var table = Read();
            foreach (var f in table.folders)
                if (!string.IsNullOrEmpty(f.folder) && !string.IsNullOrEmpty(f.pack)) map[f.folder] = f.pack;
            return byFolder = map;
        }

        static Table standIn;

        sealed class StandIn : IDisposable
        {
            public void Dispose() { standIn = null; Invalidate(); }
        }

        /// <summary>Reads <paramref name="table"/> instead of the file until the answer is disposed: what the Library and
        /// the commands show for a classification other than this tree's (a pack whose content is not in the project).</summary>
        public static IDisposable Using(Table table)
        {
            standIn = table;
            Invalidate();
            return new StandIn();
        }

        /// <summary>The table in the file; empty when there is none.</summary>
        public static Table Read()
        {
            if (standIn != null) return standIn;
            if (!File.Exists(FilePath)) return new Table();
            return JsonUtility.FromJson<Table>(File.ReadAllText(FilePath)) ?? new Table();
        }

        /// <summary>The pack of a library folder by the classification; null when the folder is the core's or not listed.</summary>
        public static string PackOfFolder(string folder) =>
            folder != null && Map().TryGetValue(folder, out var pack) && pack != SimuLeanPacks.Core ? pack : null;

        /// <summary>The pack of any project asset: the pack whose folder it lies in
        /// (<c>Assets/SimuLean.Packs/&lt;Pack&gt;/…</c>), else a model folder's by the classification, else the core's.</summary>
        public static string PackOfAsset(string path)
        {
            if (string.IsNullOrEmpty(path)) return SimuLeanPacks.Core;
            string p = path.Replace("\\", "/");
            if (p.StartsWith(LibraryModels.PacksRoot, StringComparison.Ordinal))
            {
                int end = p.IndexOf('/', LibraryModels.PacksRoot.Length);
                if (end > 0) return p.Substring(LibraryModels.PacksRoot.Length, end - LibraryModels.PacksRoot.Length);
            }
            string folder = LibraryModels.IsLibraryPath(p) ? LibraryModels.FolderOf(p) : null;
            return folder != null ? PackOfFolder(folder) ?? SimuLeanPacks.Core : SimuLeanPacks.Core;
        }

        /// <summary>The pack that provides a prefab id (<c>Prefabs/ResourceMembers/Welder.prefab</c>) by the classification,
        /// installed or not; null when no pack lists it (the core's, or unknown).</summary>
        public static string PackOfPrefab(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            assetPacks ??= Read().assets.Where(a => !string.IsNullOrEmpty(a.path))
                .ToDictionary(a => a.path, a => a.pack, StringComparer.Ordinal);
            foreach (var kv in assetPacks)
                if (kv.Key.EndsWith("/" + id, StringComparison.Ordinal)) return kv.Value;
            return null;
        }

        /// <summary>True when the classification gives the pack something of its own (model folders, prefabs, scenes).</summary>
        public static bool HasContent(string pack)
        {
            var table = Read();
            return table.folders.Any(f => f.pack == pack) || table.assets.Any(a => a.pack == pack);
        }

        /// <summary>The example scenes the classification gives to a pack (the Showcases pack: the heavy examples).</summary>
        public static IReadOnlyList<string> ScenesOf(string pack) =>
            Read().assets.Where(a => a.pack == pack && a.path != null && a.path.EndsWith(".unity", StringComparison.Ordinal))
                .Select(a => a.path).OrderBy(p => p, StringComparer.Ordinal).ToList();

        /// <summary>The packs a pack's scene takes content from: its own first, then the others the classification lists.
        /// Empty for a scene of the core or of the user.</summary>
        public static IReadOnlyList<string> PacksOfScene(string scenePath)
        {
            var row = string.IsNullOrEmpty(scenePath) ? null : Read().assets.FirstOrDefault(a => a.path == scenePath);
            return row == null ? new List<string>() : new[] { row.pack }.Concat(row.requires ?? new List<string>()).Distinct().ToList();
        }

        static Dictionary<string, string> assetPacks;

        /// <summary>The core assets allowed to reference a pack's content (registries that tolerate a missing entry).</summary>
        public static IReadOnlyList<string> SoftReferences() => Read().softReferences;

        /// <summary>The folders the classification gives to a pack.</summary>
        public static IReadOnlyList<string> FoldersOf(string pack) =>
            Map().Where(kv => kv.Value == pack).Select(kv => kv.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }
}
