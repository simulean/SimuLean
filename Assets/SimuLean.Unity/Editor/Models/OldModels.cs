using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What a model of an earlier version holds that this one no longer has, said as soon as it is known: when its scene is
    /// opened, and of a model file before it enters the project. What a scene saved is kept by the component itself
    /// (<see cref="UnityMilkRun.WasOnDemand"/>), so that a save does not lose it and nothing is read twice; the model is
    /// refused where it is taken to run (<see cref="SceneExtractor.ExtractForRun"/>). The model files of the engine have their own
    /// table, with the same words (<see cref="SimuLean.Serialization.OldNames"/>).
    /// </summary>
    internal static class OldModels
    {
        [InitializeOnLoadMethod]
        private static void Listen() => EditorSceneManager.sceneOpened += (scene, mode) => Tell(scene);

        private static void Tell(Scene scene)
        {
            if (Refusal(null, scene, out var first) is string refusal)
                Debug.LogWarning($"[SimuLean] {refusal}{SavedWith(SimuLeanModels.ModelCardOf(scene.path)?.savedWith)}", first);
        }

        /// <summary>Why the model does not run in this version, or null.</summary>
        internal static string Refusal(GameObject root, Scene scene, out Component first)
        {
            var trains = (root != null ? new[] { root } : scene.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<UnityMilkRun>()).Where(m => m.WasOnDemand).ToList();
            first = trains.FirstOrDefault();
            return trains.Count > 0 ? UnityMilkRun.WasOnDemandText(trains.Select(t => t.name).ToList()) : null;
        }

        private static string SavedWith(string version) => string.IsNullOrEmpty(version) ? "" : $" The model was last saved with SimuLean {version}.";

        /// <summary>The same of the text of a scene or a prefab that is not in the project yet.</summary>
        public static List<string> InText(IEnumerable<string> lines)
        {
            string script = AssetDatabase.FindAssets(nameof(UnityMilkRun) + " t:MonoScript").FirstOrDefault(g =>
                AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(g))?.GetClass() == typeof(UnityMilkRun));
            var names = new Dictionary<string, string>();   // object → its name
            var on = new List<string>();                    // objects with a milk run on demand; "" in an instance of a prefab
            string document = "", of = "";
            bool train = false, overridden = false;
            foreach (string line in lines)
            {
                if (line.StartsWith("--- ", StringComparison.Ordinal))
                {
                    document = line.Substring(line.IndexOf('&') + 1).Split(' ')[0];
                    train = false;
                    of = "";
                }
                else if (line.StartsWith("  m_GameObject: {fileID: ", StringComparison.Ordinal)) of = line.Substring(25).TrimEnd('}', ' ');
                else if (line.StartsWith("  m_Name: ", StringComparison.Ordinal)) names[document] = line.Substring(10).Trim('\'', '"');
                else if (line.StartsWith("  m_Script: ", StringComparison.Ordinal)) train = script != null && line.Contains(script);
                else if (train && IsOn(line, "  tourMode: ")) on.Add(of);
                else if (overridden && IsOn(line, "      value: ")) on.Add("");
                overridden = line == "      propertyPath: tourMode";
            }
            if (on.Count == 0) return new List<string>();
            var called = on.Select(o => names.TryGetValue(o, out string n) && n.Length > 0 ? n : "Milk Run").ToList();
            return new List<string> { UnityMilkRun.WasOnDemandText(called) };
        }

        private static bool IsOn(string line, string key)
            => line.StartsWith(key, StringComparison.Ordinal) && int.TryParse(line.Substring(key.Length), out int mode) && mode != 0;
    }
}
