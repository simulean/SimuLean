using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>Inspector for <see cref="UnityWalkGrid"/>: bake button, the free / blocked count, the places it cannot reach
    /// (<see cref="WalkGridReach"/>) and <i>Use this grid for…</i>, which sets the teams that travel on it.</summary>
    [CustomEditor(typeof(UnityWalkGrid))]
    public class UnityWalkGridEditor : UnityEditor.Editor
    {
        private List<WalkGridReach.Spot> unreachable;
        private List<string> checkedRows;
        private SceneLook older;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "rows", "bakedWith", "bakedFrom");
            serializedObject.ApplyModifiedProperties();
            var g = (UnityWalkGrid)target;
            EditorGUILayout.Space();
            if (GUILayout.Button("Bake walkable area"))
            {
                Undo.RecordObject(g, "Bake walk grid");
                g.Bake();
                older?.Again();
                EditorUtility.SetDirty(g);
                SceneView.RepaintAll();
            }
            int blocked = 0, total = 0;
            if (g.rows != null) foreach (var r in g.rows) foreach (char c in r) { total++; if (c == '#') blocked++; }
            EditorGUILayout.HelpBox(total == 0 ? "Not baked yet (it bakes on its first use)."
                : $"{g.Width} × {g.Depth} cells, {blocked} blocked. Re-bake after moving obstacles.", MessageType.None);
            if (total > 0 && g.NeedsBake)
                EditorGUILayout.HelpBox("The Exclude / Include lists changed since the last bake: bake again (a run bakes first).",
                                        MessageType.Warning);

            if (total > 0 && !g.NeedsBake)
            {
                older ??= new SceneLook(g.OlderThanScene);
                if (older.Answer) EditorGUILayout.HelpBox(OldGeometry.TextOf(g), MessageType.Warning);
            }

            // the places it cannot reach (read again after a bake, or on demand)
            if (total > 0 && !g.NeedsBake)
            {
                if (unreachable == null || !ReferenceEquals(checkedRows, g.rows)) { unreachable = WalkGridReach.Unreachable(g); checkedRows = g.rows; }
                if (unreachable.Count == 0) EditorGUILayout.HelpBox("Every work place, way in / out and transport node is reachable.", MessageType.Info);
                else
                {
                    var sb = new System.Text.StringBuilder($"{unreachable.Count} place(s) it cannot reach (a wall without a passable door, " +
                                                           "an obstacle to put in Exclude):");
                    for (int i = 0; i < unreachable.Count && i < 12; i++) sb.Append("\n• ").Append(unreachable[i]);
                    if (unreachable.Count > 12) sb.Append($"\n… and {unreachable.Count - 12} more");
                    EditorGUILayout.HelpBox(sb.ToString(), MessageType.Warning);
                }
                if (GUILayout.Button("Check reach again")) unreachable = null;
            }

            // Use this grid for…: the scene's teams, ticked when they travel on this grid
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Use this grid for…", EditorStyles.boldLabel);
            bool anyTeam = false;
            foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (team.gameObject.scene != g.gameObject.scene) continue;
                anyTeam = true;
                bool on = team.travel == TeamTravel.Grid && team.walkGrid == g;
                bool now = EditorGUILayout.ToggleLeft(new GUIContent(team.name, on ? "Travels on this grid (Travel = Grid)." :
                    $"Travels {team.travel}: tick to make it travel on this grid (its travel times change)."), on);
                if (now == on) continue;
                Undo.RecordObject(team, now ? "Use walk grid" : "Stop using walk grid");
                if (now) { team.travel = TeamTravel.Grid; team.walkGrid = g; }
                else { team.travel = TeamTravel.Straight; if (team.walkGrid == g) team.walkGrid = null; }
                EditorUtility.SetDirty(team);
                unreachable = null;
            }
            if (!anyTeam) EditorGUILayout.LabelField("No team in the scene.", EditorStyles.miniLabel);
        }
    }
}
