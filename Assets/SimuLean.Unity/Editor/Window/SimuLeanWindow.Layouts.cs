using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>The Layouts section of the Model tab: the base and the scene's layouts, the open one marked.</summary>
    public partial class SimuLeanWindow
    {
        private const string PrefLayouts = "SimuLean.Window.Layouts";
        private bool layoutNaming;
        private string layoutRenaming, layoutName = "";
        // what is compared: every layout but those unticked, the metrics of an Experimenter (by its path) or the model's KPIs
        private readonly HashSet<string> layoutsLeftOut = new HashSet<string>();
        private string layoutMetrics;
        private int layoutReplications = 10;

        /// <summary>Opens the Model tab with the name of a new layout to be written.</summary>
        internal static void NameNewLayout()
        {
            Open(TabIndex("Model"));
            var w = GetWindow<SimuLeanWindow>();
            EditorPrefs.SetBool(PrefLayouts, true);
            w.StartLayoutName(null);
        }

        private void StartLayoutName(string renaming)
        {
            layoutNaming = true;
            layoutRenaming = renaming;
            layoutName = renaming ?? "";
            GUI.FocusControl(null);
            Repaint();
        }

        private void DrawLayouts()
        {
            var rows = LayoutActions.Rows;
            string open = LayoutActions.OpenName;
            EditorGUILayout.BeginHorizontal();
            bool shown = EditorGUILayout.Foldout(EditorPrefs.GetBool(PrefLayouts, true), rows.Count == 0 ? "Layouts" : $"Layouts ({rows.Count})", true, EditorStyles.foldoutHeader);
            if (shown != EditorPrefs.GetBool(PrefLayouts, true)) EditorPrefs.SetBool(PrefLayouts, shown);
            bool untitled = string.IsNullOrEmpty(SceneManager.GetActiveScene().path);
            using (new EditorGUI.DisabledScope(untitled || EditorApplication.isPlayingOrWillChangePlaymode))
                if (shown && GUILayout.Button(new GUIContent("+ New", open != null ? $"A new layout that starts as '{open}' is shown now."
                        : LayoutActions.Unsaved ? "A new layout with the changes made on the scene since it was saved; the scene's file stays as it is."
                        : "A new layout, equal to the scene until you change it."), EditorStyles.miniButton, GUILayout.Width(60)))
                    StartLayoutName(null);
            if (shown) GuidedTour.Frame(GUILayoutUtility.GetLastRect(), LayoutMark("+ New"));
            EditorGUILayout.EndHorizontal();
            if (!shown) return;
            if (untitled) { EditorGUILayout.LabelField("Save the scene first: its layouts are kept beside it.", EditorStyles.wordWrappedMiniLabel); return; }
            if (layoutNaming && layoutRenaming == null) DrawLayoutName();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                DrawBaseRow(open == null);
                foreach (var row in rows)
                {
                    if (layoutNaming && layoutRenaming == row.Name) DrawLayoutName();
                    else DrawLayoutRow(row, row.Name == open);
                }
            }
            if (rows.Count == 0 && !layoutNaming)
                EditorGUILayout.LabelField("Several arrangements of this model, kept beside the scene: make one, move things, save it. The scene itself is not changed.",
                                           EditorStyles.wordWrappedMiniLabel);
            if (LayoutActions.Warnings is List<string> look)
            {
                EditorGUILayout.HelpBox(string.Join("\n", look), MessageType.Warning);
                if (GUILayout.Button("Close", EditorStyles.miniButton, GUILayout.Width(50))) LayoutActions.ForgetWarnings();
            }
            if (open != null)
                EditorGUILayout.HelpBox($"The scene shows '{open}'. Saving the scene is off meanwhile, so the base stays as it is: use Save here.", MessageType.Info);
            DrawLayoutDifferences();
            if (rows.Count > 0) DrawLayoutComparison(rows);
            EditorGUILayout.Space(6);
        }

        private static Rect LayoutLine(bool isOpen, string name, string note, string tooltip)
        {
            var r = EditorGUILayout.GetControlRect(false, 20);
            if (isOpen) EditorGUI.DrawRect(r, new Color(0.24f, 0.48f, 0.9f, 0.25f));
            GUI.Label(new Rect(r.x + 22, r.y + 1, 16, 18), isOpen ? "●" : "○");
            float w = r.width - 42 - 190;
            GUI.Label(new Rect(r.x + 38, r.y + 1, w * 0.6f, 18), new GUIContent(name, tooltip), isOpen ? EditorStyles.boldLabel : EditorStyles.label);
            GUI.Label(new Rect(r.x + 38 + w * 0.6f, r.y + 1, w * 0.4f, 18), new GUIContent(note, note), EditorStyles.miniLabel);
            return r;
        }

        private void LayoutTick(Rect line, string name)
        {
            bool now = !layoutsLeftOut.Contains(name), then = GUI.Toggle(new Rect(line.x + 3, line.y + 1, 18, 18), now, new GUIContent("", "Compare it (below)."));
            if (then == now) return;
            if (then) layoutsLeftOut.Remove(name); else layoutsLeftOut.Add(name);
        }

        private static bool LayoutButton(Rect line, float right, float width, string text, string tooltip, string of = null)
        {
            var r = new Rect(line.xMax - right - width, line.y + 1, width, 18);
            bool pressed = GUI.Button(r, new GUIContent(text, tooltip), EditorStyles.miniButton);
            if (of != null) GuidedTour.Frame(r, LayoutMark(text, of));
            return pressed;
        }

        private void DrawBaseRow(bool isOpen)
        {
            var r = LayoutLine(isOpen, "Base" + (isOpen && LayoutActions.Unsaved ? " *" : ""), "the scene as saved", "The scene's own file, which every layout starts from.");
            if (LayoutActions.Rows.Count > 0) LayoutTick(r, Study.BaseLayout);
            if (!isOpen && LayoutButton(r, 28, 50, "Open", "Back to the scene as saved (asks first about changes not saved).", LayoutFiles.BaseName))
                LayoutActions.Later("Opening the base…", () => LayoutActions.Leave());
        }

        private void DrawLayoutRow(LayoutActions.Row row, bool isOpen)
        {
            var r = LayoutLine(isOpen, row.Name + (isOpen && LayoutActions.Unsaved ? " *" : ""),
                               row.Problem != null ? "⚠ not readable" : row.Edits == 0 ? "no changes" : row.Edits == 1 ? "1 change" : $"{row.Edits} changes",
                               row.Problem ?? (string.IsNullOrEmpty(row.Note) ? row.Name : row.Note));
            if (row.Problem == null)
            {
                LayoutTick(r, row.Name);
                if (LayoutButton(r, 28, 80, "Differences", "What it changes from the base: on the floor and in the simulated model."))
                    LayoutActions.Later($"Comparing '{row.Name}' with the base…", () => LayoutActions.Differences(row.Name));
                if (isOpen)
                {
                    using (new EditorGUI.DisabledScope(!LayoutActions.Unsaved))
                        if (LayoutButton(r, 112, 50, "Save", "Keeps in the layout what the scene shows.", row.Name)) LayoutActions.Later($"Saving '{row.Name}'…", LayoutActions.Save);
                }
                else if (LayoutButton(r, 112, 50, "Open", "Shows the layout in the scene, to look at it, change it or run it.", row.Name))
                    LayoutActions.Later($"Opening '{row.Name}'…", () => LayoutActions.Open(row.Name));
            }
            if (!LayoutButton(r, 0, 24, "…", "Rename, delete, show its file")) return;
            var menu = new GenericMenu();
            if (isOpen || row.Problem != null) menu.AddDisabledItem(new GUIContent("Rename"));
            else menu.AddItem(new GUIContent("Rename"), false, () => StartLayoutName(row.Name));
            menu.AddItem(new GUIContent("Show its file"), false,
                         () => EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(LayoutFiles.PathOf(SceneManager.GetActiveScene().path, row.Name))));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Delete…"), false, () => LayoutActions.Later($"Deleting '{row.Name}'…", () => LayoutActions.Delete(row.Name)));
            menu.ShowAsContext();
        }

        private void DrawLayoutName()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(layoutRenaming == null ? "New layout" : "New name", EditorStyles.miniLabel, GUILayout.Width(72));
            GUI.SetNextControlName("SimuLeanLayoutName");
            layoutName = EditorGUILayout.TextField(layoutName);
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return && GUI.GetNameOfFocusedControl() == "SimuLeanLayoutName";
            bool ok = GUILayout.Button("OK", EditorStyles.miniButtonLeft, GUILayout.Width(32)) || enter;
            if (GUILayout.Button("Cancel", EditorStyles.miniButtonRight, GUILayout.Width(50))) { layoutNaming = false; GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            if (!ok) return;
            string name = layoutName, old = layoutRenaming;
            layoutNaming = false;
            if (old == null) LayoutActions.Later($"Making '{name}'…", () => LayoutActions.New(name));
            else LayoutActions.Later($"Renaming '{old}'…", () => LayoutActions.Rename(old, name));
            GUIUtility.ExitGUI();
        }

        private static void DrawLayoutDifferences()
        {
            var (name, lines) = LayoutActions.Told;
            if (name == null) return;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label($"'{name}' against the base", EditorStyles.miniBoldLabel);
            GUILayout.FlexibleSpace();
            bool close = GUILayout.Button(new GUIContent("×", "Close"), EditorStyles.miniButton, GUILayout.Width(20));
            EditorGUILayout.EndHorizontal();
            foreach (string line in lines) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
            if (!close) return;
            LayoutActions.Forget();
            GUIUtility.ExitGUI();
        }

        // ── the comparison of the ticked layouts ──────────────────────────────

        private void DrawLayoutComparison(List<LayoutActions.Row> rows)
        {
            var ticked = new[] { Study.BaseLayout }.Concat(rows.Where(l => l.Problem == null).Select(l => l.Name)).Where(n => !layoutsLeftOut.Contains(n)).ToList();
            var experimenters = InScenes<Experimenter>().Where(e => e.Metrics.Count > 0).ToList();
            var paths = experimenters.Select(e => SimuLeanCommands.PathOf(e.transform)).ToList();
            int chosen = layoutMetrics == null ? (paths.Count > 0 ? 1 : 0) : paths.IndexOf(layoutMetrics) + 1;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Compare", "Runs the ticked layouts as they are, on the same seeds, in the background."), EditorStyles.miniLabel, GUILayout.Width(52));
            int pick = EditorGUILayout.Popup(chosen, new[] { new GUIContent("Model's KPIs") }.Concat(experimenters.Select(e => new GUIContent(e.name, "Its metrics and run settings; not its scenarios (give those a layout in its table)."))).ToArray(),
                                             GUILayout.MinWidth(80));
            if (pick != chosen) layoutMetrics = pick == 0 ? "" : paths[pick - 1];
            GUILayout.Label(new GUIContent("runs each", "Replications of each layout: replication r uses the same seed in all."), EditorStyles.miniLabel, GUILayout.Width(54));
            layoutReplications = Mathf.Max(1, EditorGUILayout.IntField(layoutReplications, GUILayout.Width(36)));
            if (LayoutComparison.Running)
            {
                if (GUILayout.Button("Stop", EditorStyles.miniButton, GUILayout.Width(76))) LayoutComparison.Stop();
            }
            else
                using (new EditorGUI.DisabledScope(ticked.Count < 2 || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(new GUIContent($"▶ {(long)ticked.Count * layoutReplications} runs", ticked.Count < 2 ? "Tick two or more." : string.Join(", ", ticked)), EditorStyles.miniButton, GUILayout.Width(76)))
                    {
                        string at = pick == 0 ? null : paths[pick - 1];
                        int replications = layoutReplications;
                        LayoutActions.Later("Making the layouts…", () =>
                        {
                            if (LayoutActions.AtTheBase()) LayoutComparison.Start(ticked, at == null ? null : LayoutExperiments.At(at), replications);
                        });
                    }
            EditorGUILayout.EndHorizontal();
            if (LayoutComparison.Running)
            {
                var r = EditorGUILayout.GetControlRect(false, 16);
                EditorGUI.ProgressBar(r, LayoutComparison.Total > 0 ? (float)LayoutComparison.Done / LayoutComparison.Total : 0, $"{LayoutComparison.Done} of {LayoutComparison.Total} runs");
            }
            if (LayoutComparison.Problem != null) EditorGUILayout.HelpBox(LayoutComparison.Problem, MessageType.Warning);
            if (LayoutComparison.Table is ScenarioComparison table) DrawComparisonTable(table);
        }

        private void DrawComparisonTable(ScenarioComparison table)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(table.Replications > 1 ? $"mean ± {table.Confidence * 100:0.#} % interval, {table.Replications} runs each; below, the difference from '{table.Base}' run by run"
                                                   : "one run each: no interval, so a difference may be chance", EditorStyles.wordWrappedMiniLabel);
            GUILayout.FlexibleSpace();
            bool open = GUILayout.Button(new GUIContent("Results", "Charts, every statistic and exports, in the Results tab."), EditorStyles.miniButton, GUILayout.Width(56));
            bool close = GUILayout.Button(new GUIContent("×", "Close"), EditorStyles.miniButton, GUILayout.Width(20));
            EditorGUILayout.EndHorizontal();
            float name = Mathf.Clamp(BodyWidth * 0.26f, 80, 180), col = Mathf.Max(70, (BodyWidth - name - 40) / Mathf.Max(1, table.Scenarios.Count));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(name));
            foreach (var s in table.Scenarios) GUILayout.Label(new GUIContent(s.Name, s.Name), EditorStyles.miniBoldLabel, GUILayout.Width(col));
            EditorGUILayout.EndHorizontal();
            foreach (var row in table.Rows)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent(row.Label, row.Metric), EditorStyles.wordWrappedMiniLabel, GUILayout.Width(name));
                foreach (var cell in row.Cells)
                {
                    EditorGUILayout.BeginVertical(GUILayout.Width(col));
                    GUILayout.Label(new GUIContent(cell.N == 0 ? "not there" : cell.Text, cell.N == 0 ? "The layout does not have what this measures, or no run gave a value." : $"{cell.N} runs"), EditorStyles.miniLabel);
                    if (cell.Difference == 0 && cell.Pairs > 1 && cell.DifferenceHalfWidth == 0)
                        GUILayout.Label(new GUIContent("the same", "The same value in every run: the layout does not change it."), EditorStyles.wordWrappedMiniLabel);
                    else if (cell.DifferenceText.Length > 0 && !double.IsNaN(cell.Difference))
                    {
                        var before = GUI.contentColor;
                        if (cell.Verdict == ComparisonVerdict.Better) GUI.contentColor = new Color(0.35f, 0.8f, 0.4f);
                        else if (cell.Verdict == ComparisonVerdict.Worse) GUI.contentColor = new Color(0.95f, 0.5f, 0.4f);
                        string said = cell.Verdict == ComparisonVerdict.Better ? "better" : cell.Verdict == ComparisonVerdict.Worse ? "worse"
                                    : cell.Verdict == ComparisonVerdict.NoClearDifference ? "no clear difference" : "";
                        GUILayout.Label(new GUIContent(said.Length > 0 ? $"{cell.DifferenceText} · {said}" : cell.DifferenceText,
                                                       cell.Verdict == ComparisonVerdict.None ? "A KPI display says which way is better." : ""), EditorStyles.wordWrappedMiniLabel);
                        GUI.contentColor = before;
                    }
                    EditorGUILayout.EndVertical();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
            if (open) { OpenResults(LayoutComparison.Results); GUIUtility.ExitGUI(); }
            if (close) { LayoutComparison.Forget(); GUIUtility.ExitGUI(); }
        }
    }
}
