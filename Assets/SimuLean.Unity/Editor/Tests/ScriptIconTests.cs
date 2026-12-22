using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>Every SimuLean script shows an icon (the SimuLean logo or its element's own icon).</summary>
    public class ScriptIconTests
    {
        [Test]
        public void EverySimuLeanScriptHasAnIcon()
        {
            var folders = new List<string>();
            foreach (string f in SimuLeanScriptIcons.CodeFolders)
            {
                string folder = f.TrimEnd('/');
                if (AssetDatabase.IsValidFolder(folder)) folders.Add(folder);
            }
            var missing = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:MonoScript", folders.ToArray()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".cs")) continue;
                var importer = AssetImporter.GetAtPath(path) as MonoImporter;
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                bool hasIcon = (importer != null && importer.GetIcon() != null)
                            || (script != null && EditorGUIUtility.GetIconForObject(script) != null);
                if (!hasIcon) missing.Add(path);
            }
            Assert.IsEmpty(missing, "Scripts without an icon (run python Tools/Icons/apply_script_icons.py):\n" + string.Join("\n", missing));
        }
    }
}
