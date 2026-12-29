using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Elements by their type: all those of a type selected at once, and, over the inspector of a selection of several types —
    /// where Unity shows no element settings — which types there are, with a button to keep one.
    /// </summary>
    [InitializeOnLoad]
    internal static class ElementTypes
    {
        static ElementTypes() => UnityEditor.Editor.finishedDefaultHeaderGUI += DrawTypes;

        /// <summary>The name of an element's type in the Library (Queue, Multi-Server…).</summary>
        public static string NameOf(SElement e)
            => ((SimuLeanElementAttribute)Attribute.GetCustomAttribute(e.GetType(), typeof(SimuLeanElementAttribute)))?.DisplayName
               ?? ObjectNames.NicifyVariableName(e.GetType().Name);

        /// <summary>The elements of <paramref name="objects"/> by type, the most numerous first.</summary>
        public static List<List<SElement>> Groups(IEnumerable<GameObject> objects)
            => objects.Where(g => g != null).SelectMany(g => g.GetComponents<SElement>()).GroupBy(e => e.GetType())
                      .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Name, StringComparer.Ordinal).Select(g => g.ToList()).ToList();

        /// <summary>Every element of the open scenes of the type of <paramref name="one"/>, by name.</summary>
        public static List<SElement> AllLike(SElement one)
            => UnityCompat.FindAll<SElement>().Where(e => e.GetType() == one.GetType()).OrderBy(e => e.name, StringComparer.Ordinal).ToList();

        [MenuItem("CONTEXT/SElement/Select All of This Type")]
        private static void SelectAll(MenuCommand command)
        {
            if (command.context is SElement e) Select(AllLike(e));
        }

        public static void Select(IEnumerable<SElement> elements) => Selection.objects = elements.Select(e => (UnityEngine.Object)e.gameObject).ToArray();

        private static List<List<SElement>> groups = new List<List<SElement>>();

        private static void DrawTypes(UnityEditor.Editor editor)
        {
            if (editor.targets.Length < 2 || !(editor.target is GameObject)) return;
            if (Event.current.type == EventType.Layout) groups = Groups(editor.targets.OfType<GameObject>());
            if (groups.Count == 0 || groups.Count == 1 && groups[0].Count == editor.targets.Length) return;   // one type: its own inspector says it all
            EditorGUILayout.LabelField("Elements of one type are edited together. Keep one type:", EditorStyles.wordWrappedMiniLabel);
            foreach (var g in groups)
                if (g[0] != null && GUILayout.Button($"{g.Count} × {NameOf(g[0])}")) { Select(g); GUIUtility.ExitGUI(); }
        }
    }
}
