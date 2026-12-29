using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The project files a command wrote for a scene without waiting for the scene to be saved (the roads of a map): discarding
    /// the scene's changes does not bring them back, so <c>simulean_models action=discard</c> names them. Kept across domain
    /// reloads, forgotten when the scene is saved.
    /// </summary>
    [InitializeOnLoad]
    internal static class SavedAtOnce
    {
        private const string Key = "SimuLean.SavedAtOnce:";

        static SavedAtOnce() => EditorSceneManager.sceneSaved += scene => SessionState.EraseString(Key + scene.path);

        /// <summary>Writes down that <paramref name="assetPath"/>, now holding <paramref name="what"/>, was replaced.</summary>
        public static void Record(string scenePath, string assetPath, string what)
        {
            if (string.IsNullOrEmpty(scenePath) || string.IsNullOrEmpty(assetPath)) return;
            var had = Lines(scenePath).Where(l => l.Split('|')[0] != assetPath).Append(assetPath + "|" + what);
            SessionState.SetString(Key + scenePath, string.Join("\n", had));
        }

        /// <summary>The files replaced since the scene was last saved that its saved file uses: 'path' (what it holds now).</summary>
        public static List<string> Since(string scenePath)
        {
            var lines = Lines(scenePath);
            if (lines.Length == 0) return new List<string>();
            var used = new HashSet<string>(AssetDatabase.GetDependencies(scenePath, true), StringComparer.Ordinal);
            return lines.Select(l => l.Split('|')).Where(l => used.Contains(l[0])).Select(l => $"'{l[0]}' ({l[1]})").ToList();
        }

        private static string[] Lines(string scenePath)
            => (SessionState.GetString(Key + scenePath, "") ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
