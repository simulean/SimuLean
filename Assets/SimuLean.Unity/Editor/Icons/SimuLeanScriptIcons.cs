using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A new script under a SimuLean code folder gets the SimuLean logo as its icon when it has none, so every
    /// SimuLean script is recognisable in the Project window and the Inspector. Existing scripts carry the icon in
    /// their meta (<c>Tools/Icons/apply_script_icons.py</c>); a script with its own icon keeps it.
    /// </summary>
    public sealed class SimuLeanScriptIcons : AssetPostprocessor
    {
        public const string LogoPath = "Assets/SimuLean.Unity/Editor/Icons/SimuLean.png";

        public static readonly string[] CodeFolders =
        {
            "Assets/SimuLean.Net/", "Assets/SimuLean.Unity/", "Assets/SimuLean.Optimization/",
            "Assets/SimuLean.Experimentation/", "Assets/SimuLean.UserLogic/", "Assets/SimuLean.Continuous/",
        };

        // Paths already handled this session: setting the icon re-imports the script, which must not loop.
        private static readonly HashSet<string> handled = new HashSet<string>();
        private static readonly List<string> pending = new List<string>();

        public static bool IsSimuLeanScript(string path)
        {
            if (!path.EndsWith(".cs")) return false;
            foreach (string f in CodeFolders) if (path.StartsWith(f)) return true;
            return false;
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool any = false;
            foreach (string p in imported) any |= Queue(p);
            foreach (string p in moved) any |= Queue(p);
            if (any) EditorApplication.delayCall += ApplyPending;
        }

        private static bool Queue(string path)
        {
            if (!IsSimuLeanScript(path) || handled.Contains(path)) return false;
            pending.Add(path);
            return true;
        }

        private static void ApplyPending()
        {
            if (pending.Count == 0) return;
            var logo = AssetDatabase.LoadAssetAtPath<Texture2D>(LogoPath);
            var paths = pending.ToArray();
            pending.Clear();
            if (logo == null) return;
            // one import pass for the whole batch (a package or a pull can bring many scripts at once)
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                {
                    if (!handled.Add(path)) continue;
                    if (!(AssetImporter.GetAtPath(path) is MonoImporter importer) || importer.GetIcon() != null) continue;
                    importer.SetIcon(logo);
                    importer.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        // A script with an icon also gets that icon drawn as a gizmo at every object that carries it in the Scene view
        // (a logo on the floor under every element). The icons are for the Project window, the Inspector and the
        // Hierarchy, so the Scene view gizmo icons of SimuLean components are switched off at every script load (a
        // component type the Gizmos menu did not know yet at the previous load keeps its icon otherwise).
        [InitializeOnLoadMethod]
        private static void HideSceneIcons() => EditorApplication.delayCall += HideSceneIconsNow;

        public static void HideSceneIconsNow()
        {
            var names = new HashSet<string>();
            foreach (System.Type t in SimuLeanComponentTypes()) names.Add(t.Name);
            // GizmoUtility.SetIconEnabled left the script icons on (the Gizmos menu's list still had them enabled), so
            // this goes through the annotation list the Gizmos menu itself edits (internal: reflection, guarded)
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public |
                                                       System.Reflection.BindingFlags.NonPublic;
            System.Type au = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.AnnotationUtility");
            var get = au?.GetMethod("GetAnnotations", any);
            var set = au?.GetMethod("SetIconEnabled", any, null, new[] { typeof(int), typeof(string), typeof(int) }, null);
            if (get == null || set == null) return;
            try
            {
                foreach (object a in (System.Array)get.Invoke(null, null))
                {
                    System.Type at = a.GetType();
                    string script = at.GetField("scriptClass")?.GetValue(a) as string;
                    if (string.IsNullOrEmpty(script) || !names.Contains(script)) continue;
                    if (!(at.GetField("iconEnabled")?.GetValue(a) is int on) || on == 0) continue;
                    set.Invoke(null, new object[] { (int)at.GetField("classID").GetValue(a), script, 0 });
                }
            }
            catch (System.Exception ex) { Debug.LogWarning("[SimuLean] Could not hide the Scene view icons: " + ex.Message); }
        }

        internal static IEnumerable<System.Type> SimuLeanComponentTypes()
        {
            foreach (System.Type t in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
                if (!t.IsAbstract && !t.IsGenericType && t.Namespace != null && t.Namespace.StartsWith("SimuLean"))
                    yield return t;
        }
    }
}
