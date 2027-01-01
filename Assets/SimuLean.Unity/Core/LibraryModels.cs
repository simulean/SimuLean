using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The one way to find a model of the 3D library. Code names a model by an <b>id</b>, never by a path:
    /// <list type="bullet">
    /// <item><c>Folder</c>: the folder's own model (<c>Folder/Folder.fbx</c>, else <c>.prefab</c>, else its only model);</item>
    /// <item><c>Folder/File</c> (with or without its extension): a kit piece, a variant, a controller, a sub-folder;</item>
    /// <item><c>Assets/…</c>: a project path, kept for models outside the library.</item>
    /// </list>
    /// A library <b>prefab</b> (a team member, an item look) is named the same way, by an id that starts with
    /// <see cref="Prefabs"/>: <c>Prefabs/ResourceMembers/Operator.prefab</c> is the core's
    /// <c>Assets/SimuLean.Unity/Prefabs/…</c> or a pack's <c>Assets/SimuLean.Packs/&lt;Pack&gt;/Prefabs/…</c>.
    /// A library folder lives under one of the <see cref="Roots"/>: the core's <see cref="CoreRoot"/> or a content pack's
    /// <c>Assets/SimuLean.Packs/&lt;Pack&gt;/Art/Models/</c>. Where it lives can change (a pack is moved, installed or
    /// removed) without any caller changing. A model that is not there is never an error: lookups give null, and
    /// <see cref="LoadOrWarn"/> says once which pack provides it (<c>docs/content-packs-design.md</c>).
    /// Asset lookups work in the editor only (players reach models through serialized references).
    /// </summary>
    public static class LibraryModels
    {
        /// <summary>The core's library root.</summary>
        public const string CoreRoot = "Assets/SimuLean.Unity/Art/Models/";
        /// <summary>Where content packs are installed: <c>&lt;PacksRoot&gt;&lt;Pack&gt;/Art/Models/</c>.</summary>
        public const string PacksRoot = "Assets/SimuLean.Packs/";
        const string PackModels = "/Art/Models/";
        /// <summary>The prefix of a prefab id (<c>Prefabs/ResourceMembers/…</c>, <c>Prefabs/Items/…</c>).</summary>
        public const string Prefabs = "Prefabs/";
        /// <summary>The folder of the core's library prefabs: <c>&lt;CoreHome&gt;Prefabs/…</c>.</summary>
        public const string CoreHome = "Assets/SimuLean.Unity/";

        /// <summary>The end of the name of a library folder that is kept only for the models people made: what a version took out of the
        /// library stays under its GUIDs for at least a year, since a scene finds it by them and takes places and sizes from it. No list offers it
        /// (<see cref="IsKept"/>). The prefabs of the same kind are in <c>Prefabs/Kept</c>.</summary>
        public const string KeptSuffix = "_Kept";

        /// <summary>Whether a model id is of a folder that is only kept for older models.</summary>
        public static bool IsKept(string id)
            => id != null && id.IndexOf('/') is int slash && slash > 0 && id.Substring(0, slash).EndsWith(KeptSuffix, StringComparison.Ordinal);

        // folder name -> its root ("Assets/…/Art/Models/"); null until first used, dropped when the asset database changes
        static Dictionary<string, string> index;
        static readonly HashSet<string> warned = new HashSet<string>();

        /// <summary>The library root of a content pack (whether or not it is installed).</summary>
        public static string PackRoot(string pack) => PacksRoot + pack + PackModels;

        /// <summary>The library roots present in the project: the core's first, then each pack's, by pack name.</summary>
        public static IReadOnlyList<string> Roots()
        {
            var roots = new List<string> { CoreRoot };
            if (Directory.Exists(PacksRoot))
                foreach (var pack in Directory.GetDirectories(PacksRoot).OrderBy(d => d, StringComparer.Ordinal))
                {
                    string root = pack.Replace('\\', '/') + PackModels;
                    if (Directory.Exists(root)) roots.Add(root);
                }
            return roots;
        }

        /// <summary>Forget the folder index (the asset database changed: a pack moved, installed or removed).</summary>
        public static void Invalidate() => index = null;

        static Dictionary<string, string> Index()
        {
            if (index != null) return index;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var root in Roots())
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    string folder = System.IO.Path.GetFileName(dir);
                    if (!map.ContainsKey(folder)) map[folder] = root;      // a duplicate is reported by DuplicateFolders
                }
            }
            return index = map;
        }

        /// <summary>Folders found under more than one root (a configuration error: ids would be ambiguous).</summary>
        public static IReadOnlyList<string> DuplicateFolders()
        {
            return Roots().Where(Directory.Exists)
                .SelectMany(r => Directory.GetDirectories(r).Select(System.IO.Path.GetFileName))
                .GroupBy(f => f, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key)
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        /// <summary>The project path of a library folder (<c>Assets/…/Art/Models/Folder</c>), or null when no root has it.</summary>
        public static string FolderPath(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            return Index().TryGetValue(folder, out var root) ? root + folder : null;
        }

        /// <summary>Every library folder present, by name.</summary>
        public static IReadOnlyList<string> Folders() => Index().Keys.OrderBy(f => f, StringComparer.Ordinal).ToList();

        /// <summary>The library folder of a project path under any root (<c>…/Art/Models/Folder/…</c>), or of an id; null for
        /// a path outside the library.</summary>
        public static string FolderOf(string pathOrId)
        {
            if (string.IsNullOrEmpty(pathOrId)) return null;
            string p = pathOrId.Replace('\\', '/');
            if (p.StartsWith("Assets/", StringComparison.Ordinal))
            {
                string root = RootOf(p);
                if (root == null) return null;
                p = p.Substring(root.Length);
            }
            if (p.StartsWith(Prefabs, StringComparison.Ordinal)) return null;      // a prefab id: in no model folder
            int slash = p.IndexOf('/');
            if (slash > 0) return p.Substring(0, slash);
            return p.Length > 0 && p.IndexOf('.') < 0 ? p : null;      // a bare file name is not a folder
        }

        /// <summary>True for a project path inside a library root.</summary>
        public static bool IsLibraryPath(string path) => !string.IsNullOrEmpty(path) && RootOf(path.Replace('\\', '/')) != null;

        // the root a project path is under: the core's, or a pack's (whether or not that pack is indexed yet)
        static string RootOf(string p)
        {
            if (p.StartsWith(CoreRoot, StringComparison.Ordinal)) return CoreRoot;
            if (!p.StartsWith(PacksRoot, StringComparison.Ordinal)) return null;
            int i = p.IndexOf(PackModels, PacksRoot.Length, StringComparison.Ordinal);
            return i > PacksRoot.Length && p.IndexOf('/', PacksRoot.Length) == i ? p.Substring(0, i + PackModels.Length) : null;
        }

        /// <summary>The id of a project path in the library (<c>Folder/File.ext</c>, the path below its root), else the path.</summary>
        public static string IdOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            string p = path.Replace('\\', '/');
            string root = RootOf(p);
            return root == null ? p : p.Substring(root.Length);
        }

        /// <summary>The project path of a model id, or null when it is not in the project. A library path in the old
        /// <c>Assets/SimuLean.Unity/Art/Models/…</c> form is looked up by its id, so it still resolves after its folder moves
        /// to a pack.</summary>
        public static string Path(string id)
        {
#if UNITY_EDITOR
            if (string.IsNullOrWhiteSpace(id)) return null;
            string m = id.Trim().Replace('\\', '/').TrimEnd('/');
            if (m.StartsWith("Assets/", StringComparison.Ordinal))
            {
                if (IsFile(m)) return m;
                if (!IsLibraryPath(m)) return null;
                m = IdOf(m);
            }
            if (m.StartsWith(Prefabs, StringComparison.Ordinal)) return PrefabPath(m);
            int slash = m.IndexOf('/');
            string folder = slash > 0 ? m.Substring(0, slash) : m;
            string folderPath = FolderPath(folder);
            if (folderPath == null) return null;
            string path = slash > 0 ? folderPath + m.Substring(slash) : folderPath;
            foreach (var ext in new[] { "", ".fbx", ".prefab" })
                if (IsFile(path + ext)) return path + ext;
            if (!UnityEditor.AssetDatabase.IsValidFolder(path)) return null;
            // a folder: its own model (<leaf>.fbx / .prefab), else its only model
            string leaf = path.Substring(path.LastIndexOf('/') + 1);
            foreach (var ext in new[] { ".fbx", ".prefab" })
                if (IsFile($"{path}/{leaf}{ext}")) return $"{path}/{leaf}{ext}";
            var all = UnityEditor.AssetDatabase.FindAssets("t:Model", new[] { path });
            return all.Length == 1 ? UnityEditor.AssetDatabase.GUIDToAssetPath(all[0]) : null;
#else
            return null;
#endif
        }

#if UNITY_EDITOR
        // a prefab id in the core's prefabs, else in the one pack that has it
        static string PrefabPath(string id)
        {
            if (IsFile(CoreHome + id)) return CoreHome + id;
            if (!Directory.Exists(PacksRoot)) return null;
            foreach (var pack in Directory.GetDirectories(PacksRoot).OrderBy(d => d, StringComparer.Ordinal))
            {
                string p = pack.Replace('\\', '/') + "/" + id;
                if (IsFile(p)) return p;
            }
            return null;
        }

        static bool IsFile(string path) =>
            !UnityEditor.AssetDatabase.IsValidFolder(path)
            && !string.IsNullOrEmpty(UnityEditor.AssetDatabase.AssetPathToGUID(path, UnityEditor.AssetPathToGUIDOptions.OnlyExistingAssets));
#endif

        /// <summary>The model (a GameObject asset) of an id, or null; never logs.</summary>
        public static GameObject Load(string id) => Load<GameObject>(id);

        /// <summary>The asset of type <typeparamref name="T"/> at an id (a controller, a material…), or null; never logs.</summary>
        public static T Load<T>(string id) where T : UnityEngine.Object
        {
#if UNITY_EDITOR
            string p = Path(id);
            return p == null ? null : UnityEditor.AssetDatabase.LoadAssetAtPath<T>(p);
#else
            return null;
#endif
        }

        /// <summary>" Did you mean 'BaggageTrain/BaggageCart'?" for a model name no library model has: the closest ids, by
        /// their whole id or by their file's name alone; "" when none is close.</summary>
        public static string DidYouMean(string name)
        {
#if UNITY_EDITOR
            string wanted = System.IO.Path.GetFileNameWithoutExtension((name ?? "").Trim().Replace('\\', '/').TrimEnd('/'));
            if (wanted.Length == 0) return "";
            var byFile = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:Model", Roots().Select(r => r.TrimEnd('/')).ToArray()))
            {
                string id = IdOf(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (IsKept(id)) continue;
                string file = System.IO.Path.GetFileNameWithoutExtension(id);
                if (!byFile.TryGetValue(file, out var ids)) byFile[file] = ids = new List<string>();
                ids.Add(id.Substring(0, id.Length - System.IO.Path.GetExtension(id).Length));
            }
            var close = SimuLean.Serialization.NameSuggestions.Closest(wanted, byFile.Keys).SelectMany(f => byFile[f]).Take(3).ToList();
            return close.Count == 0 ? "" : " Did you mean " + string.Join(" or ", close.Select(x => "'" + x + "'")) + "?";
#else
            return "";
#endif
        }

        /// <summary>The model of an id, else null with one warning per id and editor session that names what is missing
        /// and, when the id belongs to a content pack, the pack that provides it. <paramref name="context"/> says who asked
        /// (a preset, a command).</summary>
        public static GameObject LoadOrWarn(string id, string context = null)
        {
            var asset = Load(id);
            if (asset == null && warned.Add(id ?? "")) Debug.LogWarning(MissingMessage(id, context));
            return asset;
        }

        /// <summary>Why a model id is not found, naming its pack when one provides it.</summary>
        public static string MissingMessage(string id, string context = null)
        {
            string who = string.IsNullOrEmpty(context) ? "" : $" ({context})";
            string pack = PackOf(id);
            return pack != null && pack != SimuLeanPacks.Core && !IsInstalled(pack)
                ? $"[SimuLean] Library model '{id}'{who} is in the {pack} pack, which is not installed (SimuLean window ▸ Library ▸ {pack})."
                : $"[SimuLean] Library model '{id}'{who} not found.";
        }

        /// <summary>The content pack a library folder (or a prefab id) belongs to, installed or not: a pack's root it is in,
        /// else the classification shipped with the core (<see cref="PackContents"/>), else <see cref="SimuLeanPacks.Core"/>;
        /// null for an id outside the library.</summary>
        public static string PackOf(string pathOrId)
        {
            if (!string.IsNullOrEmpty(pathOrId) && pathOrId.Replace('\\', '/').StartsWith(Prefabs, StringComparison.Ordinal))
                return PackContents.PackOfAsset(Path(pathOrId)) is string here && here != SimuLeanPacks.Core
                    ? here : PackContents.PackOfPrefab(pathOrId.Replace('\\', '/')) ?? SimuLeanPacks.Core;
            string folder = FolderOf(pathOrId);
            if (folder == null) return null;
            string folderPath = FolderPath(folder);
            if (folderPath != null && folderPath.StartsWith(PacksRoot, StringComparison.Ordinal))
                return folderPath.Substring(PacksRoot.Length, folderPath.IndexOf('/', PacksRoot.Length) - PacksRoot.Length);
            return PackContents.PackOfFolder(folder) ?? SimuLeanPacks.Core;
        }

        /// <summary>True when the pack's content is in the project: the core always; a pack when its folder
        /// (<c>Assets/SimuLean.Packs/&lt;Pack&gt;/</c>) is there, or when the classification gives it nothing to install
        /// (its content is the core's: Manufacturing, Intralogistics).</summary>
        public static bool IsInstalled(string pack)
        {
            if (string.IsNullOrEmpty(pack) || pack == SimuLeanPacks.Core) return true;
            return Directory.Exists(PacksRoot + pack) || !PackContents.HasContent(pack);
        }
    }
}
