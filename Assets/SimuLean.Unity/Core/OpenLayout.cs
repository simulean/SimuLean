using UnityEngine.SceneManagement;

namespace SimuLean.Unity
{
    /// <summary>
    /// The layout that a scene shows in place of its base (<c>simulean_layout action=open</c>, the SimuLean window): what is
    /// run or seen meanwhile is that layout, and its results, answers and title say so. Only the editor opens one.
    /// </summary>
    public static class OpenLayout
    {
#if UNITY_EDITOR
        /// <summary>Where the editor keeps it, across Play and domain reloads: scene path, name and state, by '|'.</summary>
        public const string Key = "SimuLean.OpenLayout";
#endif

        /// <summary>Its name, or null when <paramref name="scene"/> is its own base.</summary>
        public static string NameIn(Scene scene)
        {
#if UNITY_EDITOR
            var parts = (UnityEditor.SessionState.GetString(Key, "") ?? "").Split('|');
            return parts.Length == 3 && parts[0] == scene.path ? parts[1] : null;
#else
            return null;
#endif
        }

        /// <summary>The model's title: the scene's name in words, and the layout it shows.</summary>
        public static string TitleOf(Scene scene)
        {
            string title = string.IsNullOrEmpty(scene.name) ? "Model" : scene.name.Replace('_', ' ');
            return NameIn(scene) is string layout ? $"{title} · {layout}" : title;
        }
    }
}
