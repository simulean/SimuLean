using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>The person's look as a list of the catalog's looks (<see cref="PeopleLooks"/>), the rest as usual.</summary>
    [CustomEditor(typeof(OperatorAppearance))]
    [CanEditMultipleObjects]
    public class OperatorAppearanceEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var catalog = serializedObject.FindProperty("catalog");
            var look = serializedObject.FindProperty("look");
            EditorGUILayout.PropertyField(catalog);
            var names = (catalog.objectReferenceValue as PeopleLooks)?.Names().ToArray();
            if (names != null && names.Length > 0 && !look.hasMultipleDifferentValues)
            {
                int i = System.Array.FindIndex(names, n => string.Equals(n, look.stringValue, System.StringComparison.OrdinalIgnoreCase));
                var options = names.Select(n => (value: n, label: n)).ToList();
                int now = SimuLeanGUI.KeepSaved(options, look.stringValue, i);
                int j = EditorGUILayout.Popup(new GUIContent("Look", look.tooltip), now, options.Select(o => o.label).ToArray());
                if (j != now) look.stringValue = options[j].value;
            }
            else EditorGUILayout.PropertyField(look);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("gender"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("helmet"));
            if (catalog.objectReferenceValue == null) EditorGUILayout.PropertyField(serializedObject.FindProperty("femaleModel"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
