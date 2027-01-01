using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What is broken in a scene's objects, as text: instances whose prefab asset no longer exists (Unity names them
    /// "<c>Name (Missing Prefab with guid: …)</c>") and components whose script is missing. <c>simulean_validate</c> warns
    /// about them by object and GUID, so they are found before an EditMode test or a build trips on them, and
    /// <c>simulean_remove</c> removes a missing-prefab instance as broken decoration, by its plain name
    /// (<see cref="BaseName"/>; <c>missing=true</c> for those of a name, or all of them). Read-only.
    /// </summary>
    internal static class SceneIntegrity
    {
        /// <summary>The most objects a warning names (the rest counted).</summary>
        public const int MaxNamed = 20;

        private static readonly Regex MissingName = new Regex(@"^(?<name>.*?) \(Missing Prefab(?: with guid: (?<guid>[0-9a-fA-F]+))?\)$");

        /// <summary>An object's name without Unity's "(Missing Prefab with guid: …)" suffix.</summary>
        public static string BaseName(string name)
        {
            var m = MissingName.Match(name ?? "");
            return m.Success ? m.Groups["name"].Value : name;
        }

        /// <summary>The GUID of the missing prefab of <paramref name="go"/> as its name gives it ("" when it does not).</summary>
        public static string GuidOf(GameObject go)
        {
            var m = MissingName.Match(go != null ? go.name : "");
            return m.Success ? m.Groups["guid"].Value : "";
        }

        /// <summary>The outermost root of a prefab instance in a scene whose prefab asset is missing (not a part of it).</summary>
        public static bool IsMissingPrefab(GameObject go)
        {
            if (go == null || EditorUtility.IsPersistent(go) || !go.scene.IsValid()) return false;
            if (!PrefabUtility.IsPrefabAssetMissing(go)) return false;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            return root == null || root == go;
        }

        private static IEnumerable<GameObject> ObjectsOf(Scene scene)
            => scene.IsValid() && scene.isLoaded
                ? scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject)
                       .Where(g => (g.hideFlags & HideFlags.DontSave) == 0)
                : Enumerable.Empty<GameObject>();

        /// <summary>The instances of <paramref name="scene"/> whose prefab is missing, in hierarchy order.</summary>
        public static List<GameObject> MissingPrefabs(Scene scene) => ObjectsOf(scene).Where(IsMissingPrefab).ToList();

        /// <summary>The objects of <paramref name="scene"/> with components whose script is missing, and how many.</summary>
        public static List<(GameObject go, int count)> MissingScripts(Scene scene)
            => ObjectsOf(scene).Where(g => !PrefabUtility.IsPrefabAssetMissing(g))
                               .Select(g => (g, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(g)))
                               .Where(x => x.Item2 > 0).ToList();

        /// <summary>The warnings of <paramref name="scene"/>: one line for the missing prefabs (by name and GUID), one for the
        /// missing scripts; none when the scene is whole.</summary>
        public static List<string> Warnings(Scene scene)
        {
            var list = new List<string>();
            // (a station's own model gives places to the model: LostReferences says it)
            var prefabs = MissingPrefabs(scene).Where(g => LostReferences.StationOf(g) == null).ToList();
            if (prefabs.Count > 0)
            {
                var named = prefabs.Take(MaxNamed).Select(g =>
                {
                    string guid = GuidOf(g);
                    return $"'{BaseName(g.name)}'" + (guid.Length > 0 ? $" (guid {guid})" : "");
                }).ToList();
                if (prefabs.Count > MaxNamed) named.Add($"… {prefabs.Count - MaxNamed} more");
                list.Add($"{prefabs.Count} object{(prefabs.Count == 1 ? "" : "s")} of the scene '{scene.name}' {(prefabs.Count == 1 ? "is an instance" : "are instances")} " +
                         $"of a prefab that no longer exists: {string.Join(", ", named)}. They draw nothing; remove them " +
                         "(simulean_remove missing=true, or object=<name> missing=true) or restore the prefab asset.");
            }
            var scripts = MissingScripts(scene);
            if (scripts.Count > 0)
            {
                var named = scripts.Take(MaxNamed).Select(x => $"'{SimuLeanCommands.PathOf(x.go.transform)}' ({x.count})").ToList();
                if (scripts.Count > MaxNamed) named.Add($"… {scripts.Count - MaxNamed} more");
                list.Add($"{scripts.Count} object{(scripts.Count == 1 ? "" : "s")} of the scene '{scene.name}' {(scripts.Count == 1 ? "has" : "have")} " +
                         $"components whose script is missing: {string.Join(", ", named)}. The script was deleted or renamed; ask the user " +
                         "before removing anything.");
            }
            return list;
        }
    }
}
