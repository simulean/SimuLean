using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using SimuLean.Optimization;
using SimuLean.Optimization.Editor;
using SimuLean.Optimization.Evaluator;
using SimuLean.Experimentation.Controller;
using SimuLean.Unity.Editor;

namespace SimuLean.Experimentation.Editor
{
    /// <summary>
    /// An experiment set up, run and read in one place, in the order it is thought: what may change (<b>Parameters</b>), the
    /// <b>Scenarios</b> (a grid, scenarios × parameters, name and replications frozen at the left, cells that differ from the
    /// base scenario tinted, row actions, a column search; copied to and pasted from Excel, or read from a file), what is
    /// measured (<b>Metrics</b>), how it runs (<b>Runs</b>) and the <b>Results</b> (scenario × metric: mean ± confidence
    /// half-width of the last experiment). Validate, Run and the progress stay below, in every tab.
    /// The same tabs set up a search, with <b>Objective</b> where the scenarios are (the other part of this class).
    /// It shows the selected Experimenter or Optimizer and follows the selection; every edit goes through the component's
    /// <see cref="SerializedObject"/>, so it is undoable and marks the scene dirty like the inspector.
    /// </summary>
    public partial class ExperimenterWindow : EditorWindow
    {
        internal const int ParametersTab = 0, ScenariosTab = 1, MetricsTab = 2, RunsTab = 3, ResultsTab = 4;
        /// <summary>The tab a new window starts with.</summary>
        internal static int StartTab = ScenariosTab;
        /// <summary>The scenario a new window has selected (−1: none).</summary>
        internal static int StartSelected = -1;
        private static readonly GUIContent[] Tabs =
        {
            new GUIContent("Parameters", "What may change from one scenario to another"),
            new GUIContent("Scenarios", "The value of each parameter in each scenario, and its replications"),
            new GUIContent("Metrics", "What is measured in each run"),
            new GUIContent("Runs", "How long, how many and how they run"),
            new GUIContent("Results", "Each metric in each scenario, from the last experiment"),
        };
        private const float RowH = 22, HeaderH = 24, HandleW = 34, NameW = 170, RepsW = 52, LayoutW = 110, ColW = 130, ToggleColW = 80;
        private static readonly Color DiffTint = new Color(1f, 0.72f, 0.15f, 0.22f);
        private static readonly Color SelectTint = new Color(0.25f, 0.5f, 1f, 0.22f);
        private static readonly Color LineTint = new Color(0.5f, 0.5f, 0.5f, 0.25f);

        [SerializeField] private Experimenter experimenter;
        [SerializeField] private string experimenterPath;   // to find it again: opening a layout reads the scene from its file
        [SerializeField] private int tab = StartTab;
        [SerializeField] private Vector2 gridScroll, listScroll, resultScroll;
        [SerializeField] private string columnFilter = "", parameterFilter = "", metricFilter = "";
        [SerializeField] private int selected = StartSelected;
        private string message;
        private MessageType messageType;
        private SerializedObject so;
        private string resultKey;
        private List<string> resultMetrics;
        private List<ScenarioResult> resultTable;

        [MenuItem(SimuLean.Unity.Editor.SimuLeanMenu.Root + "Experiments", priority = SimuLean.Unity.Editor.SimuLeanMenu.Windows + 4)]
        private static void OpenFromMenu()
        {
            var go = Selection.activeGameObject;
            var chosen = go != null ? go.GetComponent<Experimenter>() : null;
            var search = go != null ? go.GetComponent<Optimizer>() : null;
            if (chosen == null && search == null)
            {
                chosen = SimuLean.Unity.UnityCompat.FindAny<Experimenter>();
                if (chosen == null) search = SimuLean.Unity.UnityCompat.FindAny<Optimizer>();
            }
            if (chosen == null && search != null) Open(search);
            else Open(chosen);
        }

        [MenuItem("CONTEXT/Experimenter/Set Up and Run")]
        private static void OpenFromContext(MenuCommand command) => Open(command.context as Experimenter);

        /// <summary>Opens the window on <paramref name="target"/> (null: the window asks for one) at a tab (none given: the
        /// scenarios, or the parameters while there is none). It opens on the next editor tick:
        /// the callers are buttons of other windows, and showing and focusing a window in the middle of another's OnGUI
        /// starts a nested GUI frame (Unity's "GUI Window tried to begin rendering…", views left grey).</summary>
        public static void Open(Experimenter target, int tabIndex = -1)
        {
            EditorApplication.delayCall += () => OpenNow(target, tabIndex);
        }

        private static void OpenNow(Experimenter target, int tabIndex)
        {
            var w = GetWindow<ExperimenterWindow>();
            w.minSize = new Vector2(560, 260);
            if (target != null) w.SetTarget(target);
            w.optimise = false;
            if (tabIndex < 0) tabIndex = w.experimenter != null && w.experimenter.Parameters.Count == 0 ? ParametersTab : ScenariosTab;
            w.tab = Mathf.Clamp(tabIndex, 0, Tabs.Length - 1);
            w.Show();
            w.Focus();
        }

        private void SetTarget(Experimenter target)
        {
            if (target == experimenter) return;
            experimenter = target;
            experimenterPath = target != null ? SimuLeanCommands.PathOf(target.transform) : null;
            so = null;
            selected = StartSelected;
            message = null;
            gridScroll = Vector2.zero;
        }

        private void OnEnable() => titleContent = new GUIContent("Experiments");

        // ── for the tutorials, which point at what is next ─────────────────────

        /// <summary>What goes before the names of its tabs and of its two parts among what a tutorial points at.</summary>
        internal const string Framed = "Experiments/";

        private static ExperimenterWindow Seen => UnityEngine.Resources.FindObjectsOfTypeAll<ExperimenterWindow>().FirstOrDefault(w => w.rootVisualElement?.panel != null);

        /// <summary>What it shows: null when it is not in sight, else <i>Experimenter</i> or <i>Optimizer</i> and the name of the tab.</summary>
        internal static (string part, string tab)? Showing
            => Seen is ExperimenterWindow w ? (Modes[w.optimise ? 1 : 0].text, (w.optimise ? SearchTabs : Tabs)[Mathf.Clamp(w.tab, 0, Tabs.Length - 1)].text) : ((string, string)?)null;

        /// <summary>The experiment and the search it was on are no longer looked for: another model has some of the same name.</summary>
        internal static void Forget()
        {
            foreach (var w in UnityEngine.Resources.FindObjectsOfTypeAll<ExperimenterWindow>())
            {
                w.SetTarget((Experimenter)null);
                w.SetTarget((Optimizer)null);
                w.experimenterPath = w.optimizerPath = null;
                w.columnFilter = w.parameterFilter = w.metricFilter = "";
                w.optimise = StartWithSearch;
                w.tab = StartTab;
                w.selected = StartSelected;
                w.Repaint();
            }
        }

        private void OnSelectionChange()
        {
            var go = Selection.activeGameObject;
            var e = go != null ? go.GetComponent<Experimenter>() : null;
            var o = go != null ? go.GetComponent<Optimizer>() : null;
            if (e != null) { SetTarget(e); optimise = false; Repaint(); }
            else if (o != null) { SetTarget(o); optimise = true; Repaint(); }
        }

        // the progress of a running experiment, and its results when it ends
        private void OnInspectorUpdate()
        {
            if (optimise ? optimizer != null && (optimizer.IsRunning || tab == ResultsTab)
                         : experimenter != null && (experimenter.IsRunning || tab == ResultsTab)) Repaint();
        }

        private void OnGUI()
        {
            int mode = GUILayout.Toolbar(optimise ? 1 : 0, Modes, GUILayout.Height(24));
            var both = GUILayoutUtility.GetLastRect();
            for (int m = 0; m < Modes.Length; m++) GuidedTour.Frame(new Rect(both.x + both.width * m / Modes.Length, both.y, both.width / Modes.Length, both.height), Framed + Modes[m].text);
            if (mode != (optimise ? 1 : 0))
            {
                optimise = mode == 1;
                message = null;
                GUIUtility.keyboardControl = 0;
                GUIUtility.ExitGUI();   // the other one has other controls: laid out from the start
            }
            if (optimise) SearchGUI(); else ExperimentGUI();
        }

        private void ExperimentGUI()
        {
            if (experimenter == null && !string.IsNullOrEmpty(experimenterPath) && GameObject.Find(experimenterPath) is GameObject again && again.GetComponent<Experimenter>() is Experimenter found && found != null)
                experimenter = found;
            // the only one of the scene needs no choice; in the layout event, so that what is laid out is what is drawn
            if (experimenter == null && Event.current.type == EventType.Layout)
            {
                var all = SimuLean.Unity.UnityCompat.FindAll<Experimenter>();
                if (all.Length == 1) SetTarget(all[0]);
            }
            if (experimenter == null)
            {
                EditorGUILayout.HelpBox("An experiment runs the model several times with other values and compares what comes out.", MessageType.Info);
                var there = SimuLean.Unity.UnityCompat.FindAll<Experimenter>();
                foreach (var e in there)
                    if (GUILayout.Button("Open '" + e.name + "'")) SetTarget(e);
                if (there.Length == 0 && GUILayout.Button("New experiment", GUILayout.Height(28)))
                {
                    SetTarget(SimuLeanWindow.CreateTool<Experimenter>("Experimenter"));
                    tab = ParametersTab;
                }
                return;
            }
            if (so == null || so.targetObject != experimenter) so = new SerializedObject(experimenter);
            so.Update();
            var parameters = so.FindProperty("parameters");
            var scenarios = so.FindProperty("scenarios");
            Align(parameters, scenarios);

            DrawHeader(scenarios);
            ExperimenterEditor.LayoutNotice();
            int newTab = SimuLeanGUI.Tabs(tab, Tabs);
            GuidedTour.FrameTabs(GUILayoutUtility.GetLastRect(), Tabs, Framed);
            using var rows = SimuLeanGUI.RoomyRows.Begin();
            using var body = new EditorGUILayout.VerticalScope(SimuLeanGUI.Body);
            if (newTab != tab) { tab = newTab; message = null; GUIUtility.keyboardControl = 0; }
            switch (tab)
            {
                case ScenariosTab: DrawScenarios(parameters, scenarios); break;
                case ParametersTab: DrawParameters(parameters, scenarios); break;
                case MetricsTab: DrawMetrics(so.FindProperty("metrics"), experimenter.Metrics, experimenter); break;
                case RunsTab: DrawRuns(scenarios); break;
                default: DrawResults(); break;
            }
            if (so.targetObject != null)
            {
                if (so.ApplyModifiedProperties()) ExperimenterEditor.ForgetValidation();
                ExperimenterEditor.RunRow(so, experimenter, tab == ScenariosTab ? selected : -1);
                if (!experimenter.IsRunning && experimenter.Results.Count > 0 && tab != ResultsTab && GUILayout.Button("See results"))
                {
                    if (experimenter.Metrics.Count > 0) tab = ResultsTab;
                    else ShowInResults();   // no table of its own to show: every statistic is there
                }
                EditorGUILayout.Space(4);
            }
        }

        // the set as it was published when it can be, so that the tab goes on with the next one
        private void ShowInResults()
        {
            var set = experimenter.BuildResultSet();
            var last = SimuLean.Unity.ResultsOutput.Last;
            SimuLeanWindow.OpenResults(last != null && last.Name == set.Name ? last : set);
        }

        private void DrawRuns(SerializedProperty scenarios)
        {
            listScroll = EditorGUILayout.BeginScrollView(listScroll);
            RunsOfEach(scenarios);
            ExperimenterEditor.RunFields(so);
            EditorGUILayout.EndScrollView();
        }

        private static void RunsOfEach(SerializedProperty scenarios)
        {
            if (scenarios.arraySize > 0)
            {
                int first = scenarios.GetArrayElementAtIndex(0).FindPropertyRelative("replications").intValue;
                EditorGUI.showMixedValue = Enumerable.Range(1, scenarios.arraySize - 1).Any(s => scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("replications").intValue != first);
                EditorGUI.BeginChangeCheck();
                int all = EditorGUILayout.DelayedIntField(new GUIContent("Runs of each scenario", "Replications, given here to all the scenarios; the table has one for each."), first);
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Runs of each scenario");
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                    for (int s = 0; s < scenarios.arraySize; s++) scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("replications").intValue = Mathf.Max(1, all);
            }
        }

        private void DrawHeader(SerializedProperty scenarios)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            Named(experimenter);
            long runs = ExperimentTable.RunTotal(experimenter.Scenarios.Select(s => s.replications));
            string each = SpecGUI.EachRun(so.FindProperty("runTime"));
            GUILayout.Label($"{scenarios.arraySize} scenario(s) · {runs} run(s){(each != null ? $" of {each}" : "")} · {experimenter.Parameters.Count} parameter(s) · {experimenter.Metrics.Count} metric(s)",
                            EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>One value per parameter in every scenario (the inspector keeps the same invariant).</summary>
        private static void Align(SerializedProperty parameters, SerializedProperty scenarios)
        {
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var values = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("parameterValues");
                ExperimenterEditor.OneValueEach(values, parameters.arraySize);
            }
        }

        // an empty number takes the current setting, in every row: a cell out of sight is not drawn, and the run needs its value
        private static void FillIn(SerializedProperty scenarios, List<ParameterInfo> infos)
        {
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var values = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("parameterValues");
                for (int p = 0; p < values.arraySize && p < infos.Count; p++)
                {
                    if (infos[p] == null || infos[p].IsText || string.IsNullOrEmpty(infos[p].CurrentText)) continue;   // an empty text is a value of its own
                    var value = values.GetArrayElementAtIndex(p);
                    if (string.IsNullOrEmpty(value.stringValue)) value.stringValue = infos[p].CurrentText;
                }
            }
        }

        // ── Scenarios ──────────────────────────────────────────────────────────

        private void DrawScenarios(SerializedProperty parameters, SerializedProperty scenarios)
        {
            var specs = experimenter.Parameters;
            var infos = new List<ParameterInfo>();
            foreach (var spec in specs) infos.Add(SpecGUI.Info(spec, specs));   // the kind of each value (null: schedule order / text)
            FillIn(scenarios, infos);

            // row actions, search, clipboard
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            int sel = selected >= 0 && selected < scenarios.arraySize ? selected : -1;
            if (GUILayout.Button(new GUIContent("+ Scenario", "A new scenario, a copy of the last one."), EditorStyles.toolbarButton))
            {
                string name = ExperimenterEditor.NewScenarioName(scenarios);
                scenarios.InsertArrayElementAtIndex(scenarios.arraySize);
                scenarios.GetArrayElementAtIndex(scenarios.arraySize - 1).FindPropertyRelative("scenarioName").stringValue = name;
                selected = scenarios.arraySize - 1;
                gridScroll.y = float.MaxValue;
            }
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "+ Scenario");
            using (new EditorGUI.DisabledScope(sel < 0))
            {
                if (GUILayout.Button(new GUIContent("Duplicate", "A copy of the selected scenario, below it."), EditorStyles.toolbarButton))
                {
                    string name = ExperimentTable.UniqueName(scenarios.GetArrayElementAtIndex(sel).FindPropertyRelative("scenarioName").stringValue,
                                                             Names(scenarios));
                    scenarios.InsertArrayElementAtIndex(sel);   // the copy goes at sel + 1
                    scenarios.GetArrayElementAtIndex(sel + 1).FindPropertyRelative("scenarioName").stringValue = name;
                    selected = sel + 1;
                }
                if (GUILayout.Button(new GUIContent("Delete", "Removes the selected scenario."), EditorStyles.toolbarButton))
                {
                    scenarios.DeleteArrayElementAtIndex(sel);
                    selected = Mathf.Min(sel, scenarios.arraySize - 1);
                }
                using (new EditorGUI.DisabledScope(sel <= 0))
                    if (GUILayout.Button(new GUIContent("▲", "Move the selected scenario up (the first one is the base the others are compared with)."), EditorStyles.toolbarButton, GUILayout.Width(24)))
                    { scenarios.MoveArrayElement(sel, sel - 1); selected = sel - 1; }
                using (new EditorGUI.DisabledScope(sel < 0 || sel >= scenarios.arraySize - 1))
                    if (GUILayout.Button(new GUIContent("▼", "Move the selected scenario down."), EditorStyles.toolbarButton, GUILayout.Width(24)))
                    { scenarios.MoveArrayElement(sel, sel + 1); selected = sel + 1; }
            }
            var layouts = ExperimenterEditor.LayoutChoices(scenarios);
            if (layouts != null && GUILayout.Button(new GUIContent("+ Layouts", "A scenario for each layout of the scene that none runs yet: a copy of the first scenario on that layout."), EditorStyles.toolbarButton))
                ExperimenterEditor.AddLayouts(scenarios, layouts);
            if (layouts != null) GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "+ Layouts");
            GUILayout.Space(8);
            GUILayout.Label(new GUIContent("Columns", "Shows only the parameters whose name, owner or key has every word typed."), EditorStyles.miniLabel, GUILayout.Width(50));
            columnFilter = EditorGUILayout.TextField(columnFilter ?? "", EditorStyles.toolbarSearchField, GUILayout.MinWidth(80), GUILayout.MaxWidth(220));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Copy", "The whole table (header: Scenario, Replications, parameter names), ready to paste into Excel."), EditorStyles.toolbarButton))
                CopyScenarios(scenarios);
            if (GUILayout.Button(new GUIContent("Paste", "Replaces the scenarios with a table copied from Excel (the header names the columns; scenarios matched by name keep what is not pasted). Undoable."), EditorStyles.toolbarButton))
                PasteScenarios(parameters, scenarios, infos, GUIUtility.systemCopyBuffer, "Paste");
            if (GUILayout.Button(new GUIContent("Open…", "Reads the scenarios from a CSV file, as Paste does: a design made in another program. Undoable."), EditorStyles.toolbarButton))
                OpenScenarios(parameters, scenarios, infos);
            EditorGUILayout.EndHorizontal();

            if (message != null) EditorGUILayout.HelpBox(message, messageType);
            if (parameters.arraySize == 0)
                EditorGUILayout.HelpBox("No parameter yet: add them in the Parameters tab; each becomes a column here.", MessageType.Info);

            var columns = new List<int>();
            for (int p = 0; p < specs.Count && p < parameters.arraySize; p++)
                if (ExperimentTable.Matches(columnFilter, specs[p].Label, specs[p].Owner, specs[p].key)) columns.Add(p);
            DrawGrid(parameters, scenarios, specs, infos, columns, layouts);
            EditorGUILayout.LabelField((columns.Count < parameters.arraySize ? $"{columns.Count} of {parameters.arraySize} parameter columns shown. " : "")
                                       + "Tinted: differs from the first (base) scenario. Click a row number to select the row.", EditorStyles.miniLabel);
            // what is measured and how many times, beside what changes: the whole experiment in one look
            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            string measured = experimenter.Metrics.Count == 0 ? "every statistic; no metric of your own" : string.Join(", ", experimenter.Metrics.Select(m => m.name));
            EditorGUILayout.LabelField("What is measured", measured);
            if (GUILayout.Button("Choose…", GUILayout.Width(80))) { tab = MetricsTab; GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            RunsOfEach(scenarios);
            EditorGUILayout.Space(4);
        }

        private float ColumnWidth(ParameterInfo info)
            => info != null && !info.IsText && info.Kind == VariableKind.Binary && info.Length == 1 ? ToggleColW : ColW;

        private void DrawGrid(SerializedProperty parameters, SerializedProperty scenarios, List<ParameterSpec> specs, List<ParameterInfo> infos, List<int> columns, List<string> layouts)
        {
            Rect area = GUILayoutUtility.GetRect(10, 100000, 60, 100000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Layout) return;   // pure GUI below: nothing to lay out

            float frozenW = HandleW + NameW + RepsW + (layouts != null ? LayoutW : 0);
            var xs = new float[columns.Count + 1];
            for (int c = 0; c < columns.Count; c++) xs[c + 1] = xs[c] + ColumnWidth(infos[columns[c]]);
            int rows = scenarios.arraySize;
            var content = new Rect(0, 0, Mathf.Max(xs[columns.Count], 1), rows * RowH);

            var headerFrozen = new Rect(area.x, area.y, frozenW, HeaderH);
            var bodyFrozen = new Rect(area.x, area.y + HeaderH, frozenW, area.height - HeaderH);
            var body = new Rect(area.x + frozenW, area.y + HeaderH, Mathf.Max(10, area.width - frozenW), area.height - HeaderH);
            bool hBar = content.width > body.width, vBar = content.height > body.height - (hBar ? GUI.skin.horizontalScrollbar.fixedHeight : 0);
            if (vBar && !hBar) hBar = content.width > body.width - GUI.skin.verticalScrollbar.fixedWidth;
            float barW = vBar ? GUI.skin.verticalScrollbar.fixedWidth : 0, barH = hBar ? GUI.skin.horizontalScrollbar.fixedHeight : 0;
            var headerScroll = new Rect(body.x, area.y, Mathf.Max(0, body.width - barW), HeaderH);
            bodyFrozen.height = Mathf.Max(0, bodyFrozen.height - barH);

            EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, HeaderH), new Color(0.5f, 0.5f, 0.5f, 0.12f));

            // the body: values, scrolled both ways
            var before = gridScroll;
            gridScroll = GUI.BeginScrollView(body, gridScroll, content, hBar, vBar);
            int first = Mathf.Max(0, Mathf.FloorToInt(gridScroll.y / RowH)), last = Mathf.Min(rows - 1, Mathf.CeilToInt((gridScroll.y + body.height) / RowH));
            var baseValues = rows > 0 ? scenarios.GetArrayElementAtIndex(0).FindPropertyRelative("parameterValues") : null;
            for (int r = first; r <= last; r++)
            {
                var values = scenarios.GetArrayElementAtIndex(r).FindPropertyRelative("parameterValues");
                float y = r * RowH;
                if (r == selected) EditorGUI.DrawRect(new Rect(gridScroll.x, y, body.width, RowH), SelectTint);
                for (int c = 0; c < columns.Count; c++)
                {
                    if (xs[c + 1] < gridScroll.x || xs[c] > gridScroll.x + body.width) continue;
                    int p = columns[c];
                    if (p >= values.arraySize) continue;
                    var cell = new Rect(xs[c], y, xs[c + 1] - xs[c], RowH);
                    var value = values.GetArrayElementAtIndex(p);
                    if (r > 0 && !ExperimentTable.SameValue(baseValues.GetArrayElementAtIndex(p).stringValue, value.stringValue))
                        EditorGUI.DrawRect(cell, DiffTint);
                    CellValue(new Rect(cell.x + 2, cell.y + 2, cell.width - 4, RowH - 4), value, infos[p]);
                }
                EditorGUI.DrawRect(new Rect(gridScroll.x, y + RowH - 1, Mathf.Max(content.width, body.width), 1), LineTint);
            }
            GUI.EndScrollView();
            // a text field being typed in moves to another cell when the drawn rows change: end the edit instead
            if (before != gridScroll) GUIUtility.keyboardControl = 0;

            // the frozen columns: row number, name, replications (scrolled vertically with the body)
            GUI.BeginClip(bodyFrozen);
            for (int r = first; r <= last; r++)
            {
                var row = scenarios.GetArrayElementAtIndex(r);
                float y = r * RowH - gridScroll.y;
                if (r == selected) EditorGUI.DrawRect(new Rect(0, y, frozenW, RowH), SelectTint);
                if (GUI.Button(new Rect(2, y + 2, HandleW - 4, RowH - 4), new GUIContent((r + 1).ToString(), r == 0 ? "The base scenario (select the row)." : "Select the row."), EditorStyles.miniButton))
                { selected = selected == r ? -1 : r; GUIUtility.keyboardControl = 0; }
                var name = row.FindPropertyRelative("scenarioName");
                name.stringValue = EditorGUI.TextField(new Rect(HandleW + 2, y + 2, NameW - 4, RowH - 4), name.stringValue);
                var reps = row.FindPropertyRelative("replications");
                reps.intValue = Mathf.Max(1, EditorGUI.IntField(new Rect(HandleW + NameW + 2, y + 2, RepsW - 4, RowH - 4), reps.intValue));
                if (layouts != null)
                {
                    var cell = new Rect(HandleW + NameW + RepsW, y, LayoutW, RowH);
                    if (r > 0 && row.FindPropertyRelative("layout").stringValue != scenarios.GetArrayElementAtIndex(0).FindPropertyRelative("layout").stringValue) EditorGUI.DrawRect(cell, DiffTint);
                    ExperimenterEditor.LayoutPopup(new Rect(cell.x + 2, y + 2, LayoutW - 4, RowH - 4), row.FindPropertyRelative("layout"), layouts);
                }
                EditorGUI.DrawRect(new Rect(0, y + RowH - 1, frozenW, 1), LineTint);
                GuidedTour.Frame(new Rect(1, y + 1, frozenW - 2, RowH - 2), "Scenario " + (r + 1));
            }
            GUI.EndClip();
            EditorGUI.DrawRect(new Rect(area.x + frozenW - 1, area.y, 1, area.height - barH), LineTint);

            // the headers: frozen labels, parameter names scrolled horizontally with the body
            GUI.Label(new Rect(headerFrozen.x + 4, headerFrozen.y + 3, HandleW - 4, HeaderH - 4), "#", EditorStyles.miniBoldLabel);
            GUI.Label(new Rect(headerFrozen.x + HandleW + 2, headerFrozen.y + 3, NameW - 4, HeaderH - 4), new GUIContent(ExperimentTable.NameHeader, "Name of the scenario (in the report)."), EditorStyles.boldLabel);
            GUI.Label(new Rect(headerFrozen.x + HandleW + NameW + 2, headerFrozen.y + 3, RepsW - 4, HeaderH - 4),
                      new GUIContent("Reps", "Replications: replication r uses the seed base + r − 1, the same in every scenario."), EditorStyles.boldLabel);
            if (layouts != null)
                GUI.Label(new Rect(headerFrozen.x + HandleW + NameW + RepsW + 2, headerFrozen.y + 3, LayoutW - 4, HeaderH - 4),
                          new GUIContent(ExperimentTable.LayoutHeader, "The layout of the model the scenario runs; its values are applied to that layout."), EditorStyles.boldLabel);
            GUI.BeginClip(headerScroll);
            for (int c = 0; c < columns.Count; c++)
            {
                if (xs[c + 1] < gridScroll.x || xs[c] > gridScroll.x + headerScroll.width) continue;
                int p = columns[c];
                var spec = specs[p];
                string tip = $"{spec.Owner ?? "?"} · {spec.key}" + (infos[p] != null ? "\n" + SpecGUI.Describe(infos[p]) : "");
                GUI.Label(new Rect(xs[c] - gridScroll.x + 4, 3, xs[c + 1] - xs[c] - 6, HeaderH - 4), new GUIContent(spec.Label, tip), EditorStyles.boldLabel);
                EditorGUI.DrawRect(new Rect(xs[c + 1] - gridScroll.x - 1, 0, 1, HeaderH), LineTint);
            }
            GUI.EndClip();
        }

        /// <summary>
        /// A scenario value in a grid cell, drawn by its parameter's kind with the inspector's rules
        /// (<see cref="SpecGUI.Value"/>, which lays itself out and so cannot be placed in a cell): a popup for a choice, a
        /// toggle for a yes / no, text for a text setting (empty is a value of its own), else text that starts as the
        /// current setting.
        /// </summary>
        private static void CellValue(Rect rect, SerializedProperty value, ParameterInfo info)
        {
            if (info != null && info.IsText)
            {
                bool offer = string.IsNullOrEmpty(value.stringValue) && !string.IsNullOrEmpty(info.CurrentText);
                var field = offer ? new Rect(rect.x, rect.y, rect.width - 40, rect.height) : rect;
                value.stringValue = EditorGUI.TextField(field, value.stringValue);
                if (offer && GUI.Button(new Rect(rect.xMax - 38, rect.y, 38, rect.height), new GUIContent("Now", $"Use the current text '{info.CurrentText}' (empty = the setting cleared)"), EditorStyles.miniButton))
                    value.stringValue = info.CurrentText;
            }
            else if (info != null && info.Kind == VariableKind.Choice && info.Options.Count > 0)
            {
                var opts = SpecGUI.Choices(info, value.stringValue, out int i);
                value.stringValue = opts[EditorGUI.Popup(rect, i, opts.Select(o => o.label).ToArray())].value;
                SimuLeanGUI.WholeText(rect, value.stringValue);
            }
            else if (info != null && info.Kind == VariableKind.Binary && info.Length == 1 && SpecGUI.YesNo(info, value.stringValue) is bool on)
                value.stringValue = EditorGUI.Toggle(rect, on) ? "true" : "false";
            else
            {
                if (string.IsNullOrEmpty(value.stringValue) && info != null) value.stringValue = info.CurrentText;
                value.stringValue = SpecGUI.Typed(info, EditorGUI.TextField(rect, value.stringValue));
            }
        }

        private static List<string> Names(SerializedProperty scenarios)
        {
            var names = new List<string>();
            for (int s = 0; s < scenarios.arraySize; s++) names.Add(scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("scenarioName").stringValue);
            return names;
        }

        private static List<ScenarioRow> Rows(SerializedProperty scenarios)
        {
            var rows = new List<ScenarioRow>();
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var row = scenarios.GetArrayElementAtIndex(s);
                var values = row.FindPropertyRelative("parameterValues");
                var list = new List<string>();
                for (int p = 0; p < values.arraySize; p++) list.Add(values.GetArrayElementAtIndex(p).stringValue);
                rows.Add(new ScenarioRow(row.FindPropertyRelative("scenarioName").stringValue, row.FindPropertyRelative("replications").intValue, list) { Layout = row.FindPropertyRelative("layout").stringValue });
            }
            return rows;
        }

        private List<string> ParameterNames() => experimenter.Parameters.Select(p => p.Label).ToList();

        private void CopyScenarios(SerializedProperty scenarios)
        {
            var rows = Rows(scenarios);
            GUIUtility.systemCopyBuffer = ExperimentTable.ToTsv(ParameterNames(), rows);
            message = $"Copied {rows.Count} scenario(s) × {experimenter.Parameters.Count} parameter(s): paste them into Excel, edit, copy the table back and Paste.";
            messageType = MessageType.Info;
        }

        private void OpenScenarios(SerializedProperty parameters, SerializedProperty scenarios, List<ParameterInfo> infos)
        {
            string path = EditorUtility.OpenFilePanel("Open scenarios", "", "csv,txt,tsv");
            if (string.IsNullOrEmpty(path)) return;
            try { PasteScenarios(parameters, scenarios, infos, ExperimentTable.FromFile(path), "Open"); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is FormatException)
            {
                message = "Could not read the file: " + e.Message;
                messageType = MessageType.Error;
            }
            GUIUtility.ExitGUI();   // the file dialog has ended this event's layout
        }

        private void PasteScenarios(SerializedProperty parameters, SerializedProperty scenarios, List<ParameterInfo> infos, string table, string verb)
        {
            GUIUtility.keyboardControl = 0;
            var paste = ExperimentTable.ParsePaste(table, ParameterNames(),
                                                   (p, v) => ExperimentTable.CheckValue(p < infos.Count ? infos[p] : null, ExperimentTable.DecimalPoint(p < infos.Count ? infos[p] : null, v)),
                                                   LayoutActions.Rows.Select(l => l.Name).ToList());
            if (!paste.Ok)
            {
                message = "Nothing changed:\n• " + string.Join("\n• ", paste.Errors);
                messageType = MessageType.Error;
                return;
            }
            var merge = ExperimentTable.Merge(paste, Rows(scenarios), parameters.arraySize);
            if (merge.Removed > 0 && !EditorUtility.DisplayDialog(verb + " scenarios",
                    $"The table has {merge.Rows.Count} scenario(s); {merge.Removed} scenario(s) not in it will be removed. (Undo restores them.)", verb, "Cancel"))
                return;
            scenarios.arraySize = merge.Rows.Count;
            for (int s = 0; s < merge.Rows.Count; s++)
            {
                var row = scenarios.GetArrayElementAtIndex(s);
                row.FindPropertyRelative("scenarioName").stringValue = merge.Rows[s].Name;
                row.FindPropertyRelative("replications").intValue = Mathf.Max(1, merge.Rows[s].Replications);
                row.FindPropertyRelative("layout").stringValue = merge.Rows[s].Layout;
                var values = row.FindPropertyRelative("parameterValues");
                values.arraySize = parameters.arraySize;
                for (int p = 0; p < parameters.arraySize; p++) values.GetArrayElementAtIndex(p).stringValue = ExperimentTable.DecimalPoint(p < infos.Count ? infos[p] : null, merge.Rows[s].Values[p]);
            }
            so.ApplyModifiedProperties();
            Undo.SetCurrentGroupName(verb + " Scenarios");
            selected = -1;
            message = ExperimentTable.Describe(paste, merge);
            messageType = paste.IgnoredColumns.Count > 0 ? MessageType.Warning : MessageType.Info;
        }

        // ── Parameters and metrics ─────────────────────────────────────────────

        private void DrawParameters(SerializedProperty parameters, SerializedProperty scenarios)
        {
            if (ParameterCards(parameters, experimenter.Parameters, false, "removing one removes its value in every scenario",
                               i => ExperimenterEditor.RemoveParameter(parameters, scenarios, i), experimenter))
                Align(parameters, scenarios);
        }

        // the parameters with their search; true when one was added
        private bool ParameterCards(SerializedProperty parameters, List<ParameterSpec> specs, bool ranges, string note, Action<int> removeAt, Component of)
        {
            bool added = false;
            parameterFilter = SearchBar(parameterFilter, $"{parameters.arraySize} parameter(s); {note}.");
            listScroll = EditorGUILayout.BeginScrollView(listScroll);
            if (parameters.arraySize == 0) OfferTheOthers(of);
            int shown = 0;
            for (int i = 0; i < parameters.arraySize && i < specs.Count; i++)
            {
                if (!ExperimentTable.Matches(parameterFilter, specs[i].Label, specs[i].Owner, specs[i].key)) continue;
                shown++;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField($"{i + 1}. {specs[i].Label}", EditorStyles.miniBoldLabel);
                bool remove = SpecGUI.Parameter(parameters.GetArrayElementAtIndex(i), ranges, specs);
                EditorGUILayout.EndVertical();
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Parameter " + (i + 1));
                if (remove) { removeAt(i); break; }
            }
            if (shown == 0 && parameters.arraySize > 0) EditorGUILayout.HelpBox("No parameter matches the search.", MessageType.Info);
            if (GUILayout.Button("+ Parameter"))
            {
                parameters.InsertArrayElementAtIndex(parameters.arraySize);
                parameterFilter = "";
                added = true;
            }
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "+ Parameter");
            EditorGUILayout.EndScrollView();
            return added;
        }

        private void DrawMetrics(SerializedProperty metrics, List<MetricSpec> specs, Component of)
        {
            metricFilter = SearchBar(metricFilter, $"{metrics.arraySize} metric(s), read after each run.");
            listScroll = EditorGUILayout.BeginScrollView(listScroll);
            if (metrics.arraySize == 0) OfferTheOthers(of);
            if (string.IsNullOrWhiteSpace(metricFilter)) SpecGUI.MetricList(metrics, "");
            else
            {
                // filtered: the matching metrics, to find, rename or remove; their scope and statistic are edited unfiltered
                int shown = 0;
                for (int i = 0; i < metrics.arraySize && i < specs.Count; i++)
                {
                    var m = specs[i];
                    string owner = Owner(m);
                    if (!ExperimentTable.Matches(metricFilter, m.name, m.statistic, m.scope.ToString(), owner)) continue;
                    shown++;
                    EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                    var name = metrics.GetArrayElementAtIndex(i).FindPropertyRelative("name");
                    name.stringValue = EditorGUILayout.TextField(name.stringValue, GUILayout.MinWidth(120));
                    GUILayout.Label($"{m.scope}{(owner != null ? " " + owner : "")} · {m.statistic}", EditorStyles.miniLabel, GUILayout.MinWidth(120));
                    bool remove = GUILayout.Button("✕", GUILayout.Width(22));
                    EditorGUILayout.EndHorizontal();
                    if (remove) { metrics.DeleteArrayElementAtIndex(i); break; }
                }
                if (shown == 0) EditorGUILayout.HelpBox("No metric matches the search.", MessageType.Info);
                EditorGUILayout.LabelField(" ", "Clear the search to change a metric's scope or statistic, or to add one.", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        private static string Owner(MetricSpec m)
        {
            UnityEngine.Object o = m.scope == MetricScope.Element ? m.element : m.scope == MetricScope.Team ? m.team
                                 : m.scope == MetricScope.Reaction ? m.reaction : m.scope == MetricScope.Downtime ? (UnityEngine.Object)m.downtime
                                 : m.scope == MetricScope.List ? m.list : null;
            return o != null ? o.name : null;
        }

        private static string SearchBar(string filter, string note)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            filter = EditorGUILayout.TextField(filter ?? "", EditorStyles.toolbarSearchField, GUILayout.MinWidth(120), GUILayout.MaxWidth(260));
            GUILayout.Space(8);
            GUILayout.Label(note, EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            return filter;
        }

        // ── Results ────────────────────────────────────────────────────────────

        private void DrawResults()
        {
            var runs = experimenter.Results;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(experimenter.IsRunning ? experimenter.Status : $"{runs.Count} run(s) of the last experiment (this editor session)", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            List<string> metricNames = null;
            List<ScenarioResult> table = null;
            if (runs.Count > 0 && !experimenter.IsRunning)
            {
                // summarised once per experiment (the window repaints several times a second on this tab)
                string key = $"{SimuLean.Unity.UnityCompat.ObjectId(experimenter)}|{experimenter.Status}|{runs.Count}|{string.Join("\n", experimenter.Scenarios.Select(s => s.scenarioName))}|{string.Join("\n", experimenter.Metrics.Select(m => m.name))}";
                if (key != resultKey)
                {
                    resultMetrics = ResultMetricNames(runs);
                    resultTable = ExperimentTable.Summarise(runs, experimenter.Scenarios.Select(s => s.scenarioName).ToList(), resultMetrics);
                    resultKey = key;
                }
                metricNames = resultMetrics;
                table = resultTable;
            }
            else metricNames = new List<string>();
            using (new EditorGUI.DisabledScope(table == null))
            {
                if (GUILayout.Button(new GUIContent("Copy", "The table below (mean and half-width per metric) for Excel."), EditorStyles.toolbarButton))
                    GUIUtility.systemCopyBuffer = ExperimentTable.ResultsTsv(table, metricNames);
                if (GUILayout.Button(new GUIContent("Open in Results", "Charts, statistics and exports of the experiment in the SimuLean window's Results tab."), EditorStyles.toolbarButton))
                    ShowInResults();
            }
            if (table == null && GUILayout.Button(new GUIContent("Results tab", "The SimuLean window's Results tab: the latest and the stored result sets."), EditorStyles.toolbarButton))
                SimuLean.Unity.Editor.SimuLeanWindow.OpenResults(null);
            EditorGUILayout.EndHorizontal();

            if (experimenter.IsRunning) { EditorGUILayout.HelpBox("The experiment is running: its table appears when it ends.", MessageType.Info); return; }
            if (table == null)
            {
                EditorGUILayout.HelpBox("No results of this Experimenter in this editor session: run it (below). Results of earlier sessions " +
                                        "are kept as result sets: open them in the SimuLean window's Results tab.", MessageType.Info);
                return;
            }
            if (metricNames.Count == 0) EditorGUILayout.HelpBox("The experiment had no metric of its own, so there is nothing to put in this table: every statistic is in Open in Results. Add metrics in the Metrics tab.", MessageType.Info);

            const float scenarioW = 170, runsW = 60, metricW = 150;
            resultScroll = EditorGUILayout.BeginScrollView(resultScroll);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(ExperimentTable.NameHeader, EditorStyles.boldLabel, GUILayout.Width(scenarioW));
            GUILayout.Label(new GUIContent("Runs", "Runs of the scenario (failed ones in brackets)."), EditorStyles.boldLabel, GUILayout.Width(runsW));
            foreach (string m in metricNames) GUILayout.Label(new GUIContent(m, "Mean ± half-width of the 95% confidence interval across the replications."), EditorStyles.boldLabel, GUILayout.Width(metricW));
            EditorGUILayout.EndHorizontal();
            foreach (var row in table)
            {
                var r = EditorGUILayout.BeginHorizontal();
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), LineTint);
                GUILayout.Label(row.Scenario, GUILayout.Width(scenarioW));
                GUILayout.Label(row.Failed > 0 ? $"{row.Runs} ({row.Failed})" : row.Runs.ToString(), GUILayout.Width(runsW));
                for (int m = 0; m < metricNames.Count; m++)
                {
                    var s = row.Metrics[m];
                    GUILayout.Label(new GUIContent(ExperimentTable.Format(s), s.N > 0 ? $"n = {s.N}, sd {s.StdDev:G4}, min {s.Min:G5}, max {s.Max:G5}" : "not measured"), GUILayout.Width(metricW));
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField(" ", "Mean ± half-width of the 95% confidence interval across replications (Student t); one value: no interval.", EditorStyles.miniLabel);
        }

        /// <summary>The metrics of the runs: the Experimenter's order first, then any other the runs measured.</summary>
        private List<string> ResultMetricNames(IReadOnlyList<SimuLean.Results.ResultRun> runs)
        {
            var seen = new HashSet<string>();
            foreach (var r in runs) foreach (var k in r.Metrics.Keys) seen.Add(k);
            var names = experimenter.Metrics.Select(m => m.name).Where(seen.Contains).Distinct().ToList();
            foreach (var r in runs) foreach (var k in r.Metrics.Keys) if (!names.Contains(k)) names.Add(k);
            return names;
        }
    }
}
