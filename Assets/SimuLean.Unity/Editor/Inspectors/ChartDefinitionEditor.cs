using System;
using System.Collections.Generic;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Inspector of a <see cref="ChartDefinition"/>: its fields by the question it answers (<see cref="ChartQuestions"/>), chosen from what
    /// the results have (the last ones, or the first stored set), and a preview drawn by the engine, as in the Results tab and the PNG.
    /// </summary>
    [CustomEditor(typeof(ChartDefinition))]
    public sealed class ChartDefinitionEditor : UnityEditor.Editor
    {
        private Texture2D preview;
        private string previewKey, dataKey;
        private ChartData data;
        private IReadOnlyDictionary<string, ResultTable> names;
        private object namesFrom;

        public override void OnInspectorGUI()
        {
            var def = (ChartDefinition)target;
            serializedObject.Update();
            var tables = Tables(def);
            ChartQuestions.Fields(serializedObject, tables);
            serializedObject.ApplyModifiedProperties();

            // preview
            EditorGUILayout.Space();
            string newDataKey = EditorJsonUtility.ToJson(def) + "|" + RuntimeHelpersId(namesFrom);
            if (data == null || newDataKey != dataKey)   // built when the definition or the results change, not on every GUI event
            {
                data = def.Build(def.source == ChartDataSource.ShownResults ? tables : null, ResultsOutput.ProjectRoot);
                dataKey = newDataKey;
            }
            var rect = GUILayoutUtility.GetRect(10, 240, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && rect.width > 20)
            {
                float ppp = EditorGUIUtility.pixelsPerPoint;
                int w = Mathf.RoundToInt(rect.width * ppp), h = Mathf.RoundToInt(rect.height * ppp);
                string key = dataKey + w + "x" + h;
                if (preview == null || key != previewKey)
                {
                    preview = ChartTextures.ToTexture(ChartRenderer.Render(data, w, h, EditorGUIUtility.isProSkin ? ChartTheme.Dark : ChartTheme.Light, ppp), preview);
                    previewKey = key;
                }
                GUI.DrawTexture(rect, preview);
            }
            EditorGUILayout.LabelField(def.source == ChartDataSource.ShownResults ? "Preview with the last results of this session." : "Preview with the stored sets.",
                                       EditorStyles.miniLabel);
            if (GUILayout.Button("Open in Results")) SimuLeanWindow.OpenResults(null);
        }

        private void OnDisable()
        {
            if (preview != null) DestroyImmediate(preview);
        }

        private static int RuntimeHelpersId(object o) => o == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

        // ── where the names come from ────────────────────────────────────────
        private IReadOnlyDictionary<string, ResultTable> Tables(ChartDefinition def)
        {
            object from = ResultsOutput.Last;
            if (def.source == ChartDataSource.StoredSets && def.storedSets.Count > 0) from = def.storedSets[0];
            if (Equals(from, namesFrom) && names != null) return names;
            namesFrom = from;
            names = null;
            try
            {
                if (from is ResultSet set) names = ChartDefinition.Tables(set);
                else if (from is int id) names = ChartDefinition.Tables(ResultsOutput.Store(ResultsOutput.ProjectRoot).Load(id));
            }
            catch (Exception) { names = null; }
            return names;
        }
    }
}
