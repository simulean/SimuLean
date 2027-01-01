using System.Linq;
using UnityEditor;
using UnityEngine;
using SimuLean.Optimization.Editor;
using SimuLean.Experimentation.Controller;
using SimuLean.Unity.Editor;
using Study = SimuLean.Optimization.Study;
using SimuLeanGUI = SimuLean.Unity.Editor.SimuLeanGUI;

namespace SimuLean.Experimentation.Editor
{
    /// <summary>
    /// The Experimenter's inspector: what it holds, the way to the <see cref="ExperimenterWindow"/> where it is set up, and
    /// Validate and Run. The same lists are here too, folded with their counts: a small design shows every scenario's
    /// values, a large one one line per scenario.
    /// </summary>
    [CustomEditor(typeof(Experimenter))]
    public class ExperimenterEditor : UnityEditor.Editor
    {
        /// <summary>Scenario cards (scenarios × parameters values) the inspector draws in full; above it, one line each.</summary>
        public const int MaxInspectorCells = 48;
        private const int MaxCompactRows = 30;

        private static readonly SpecGUI.Answer validation = new SpecGUI.Answer();

        public override bool RequiresConstantRepaint() => ((Experimenter)target).IsRunning;

        // A section foldout that is not a change of the set-up: opening or closing it keeps the Validate answer.
        internal static bool Fold(string key, string title)
        {
            bool changed = GUI.changed;
            bool open = SimuLeanGUI.Section(key, title, false);
            GUI.changed = changed;
            return open;
        }

        public override void OnInspectorGUI()
        {
            var exp = (Experimenter)target;
            serializedObject.Update();
            SimuLeanGUI.ToolHeader(exp, exp.IsRunning ? "RUNNING" : null);
            LayoutNotice();
            long runs = ExperimentTable.RunTotal(exp.Scenarios.Select(s => s.replications));
            SimuLeanGUI.Figures(new System.Collections.Generic.List<(string, string)>
            {
                (exp.Parameters.Count.ToString(), "parameters"), (exp.Scenarios.Count.ToString(), "scenarios"), (runs.ToString(), "runs"),
            });
            if (GUILayout.Button(new GUIContent("Set Up and Run…", "Parameters, scenarios (copied to and from Excel), metrics, runs and results in one window."), GUILayout.Height(28)))
                ExperimenterWindow.Open(exp);
            EditorGUI.BeginChangeCheck();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("modelRoot"),
                new GUIContent("Model Root", "The model's root GameObject; empty = every SimuLean object of the scene."));
            var parameters = serializedObject.FindProperty("parameters");
            var scenarioList = serializedObject.FindProperty("scenarios");
            var metrics = serializedObject.FindProperty("metrics");

            if (Fold("Experimenter.Parameters", $"Parameters ({parameters.arraySize})"))
                SpecGUI.ParameterList(parameters, "", ranges: false, remove: i => RemoveParameter(parameters, scenarioList, i));

            if (Fold("Experimenter.Scenarios", $"Scenarios ({scenarioList.arraySize} · {runs} run{(runs == 1 ? "" : "s")})"))
            {
                var infos = new System.Collections.Generic.List<SimuLean.Optimization.ParameterInfo>();
                foreach (var spec in exp.Parameters) infos.Add(SpecGUI.Info(spec, exp.Parameters));   // the kind of each value (null: schedule order / text)
                DrawScenarios(scenarioList, parameters, infos, exp);
            }

            if (Fold("Experimenter.Metrics", $"Metrics ({metrics.arraySize})"))
                SpecGUI.MetricList(metrics, "");

            if (Fold("Experimenter.Runs", "Runs")) RunFields(serializedObject);
            if (EditorGUI.EndChangeCheck()) ForgetValidation();

            EditorGUILayout.Space(6);
            RunRow(serializedObject, exp);
            if (exp.Results.Count > 0 && !exp.IsRunning && GUILayout.Button(new GUIContent("Results by Scenario", "Mean ± confidence half-width of each metric per scenario.")))
                ExperimenterWindow.Open(exp, ExperimenterWindow.ResultsTab);
            SimuLean.Unity.Editor.RunnerGUI.Line();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>The set-up has changed: what Validate answered was about the one before.</summary>
        internal static void ForgetValidation() => validation.Forget();

        /// <summary>How the experiment runs: length, warm-up, where, seeds and what is kept.</summary>
        internal static void RunFields(SerializedObject so)
        {
            var headless = so.FindProperty("headlessMode");
            string unit = SimuLeanGUI.TimeUnit;
            SpecGUI.RunTime(so.FindProperty("runTime"));
            EditorGUILayout.PropertyField(so.FindProperty("warmupTime"), new GUIContent($"Warm-up Time ({unit})", "The start of each run that the statistics leave out. 0 = the Warm-up Time of the Simulation Clock."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Warm-up Time");
            EditorGUILayout.PropertyField(headless);
            if (headless.boolValue) SpecGUI.Threads(so.FindProperty("threads"));
            else EditorGUILayout.HelpBox("In the scene: every scenario × replication runs visibly in Play mode, one after another, with the same seeds as the headless runs.", MessageType.Info);
            foreach (string field in new[] { "randomSeed", "exportFormats", "exportElementStats", "seriesInterval", "recordTimeline" })
                EditorGUILayout.PropertyField(so.FindProperty(field));
        }

        /// <summary>Validate with its answer, Run with the number of runs, Stop, and the progress. With a scenario selected
        /// (<paramref name="selected"/>) among several, a second button runs it alone.</summary>
        internal static void RunRow(SerializedObject so, Experimenter exp, int selected = -1)
        {
            bool several = exp.Scenarios.Count > 1;
            long runs = ExperimentTable.RunTotal(exp.Scenarios.Select(s => s.replications));
            bool headless = so.FindProperty("headlessMode").boolValue;
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !exp.IsRunning;
            if (GUILayout.Button(new GUIContent("Validate", "Builds the parameters and every scenario's values without running."), GUILayout.Height(28)))
            {
                so.ApplyModifiedProperties();
                LayoutExperiments.Validate(exp, (e, problem, notes) => validation.Say(e, problem, notes));
            }
            GUI.enabled = !exp.IsRunning && (headless || Application.isPlaying);
            const string NeedsPlay = "This experiment runs in the scene: press Play first, or tick Headless Mode in Runs.";
            bool can = headless || Application.isPlaying;
            bool all = GUILayout.Button(new GUIContent($"▶ {(several ? "Run All" : "Run")} ({Runs(runs)})", can ? "Every scenario × its replications." : NeedsPlay), GUILayout.Height(28));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Run All");
            if (all)
            {
                so.ApplyModifiedProperties();
                LayoutExperiments.Run(exp);
            }
            if (several && selected >= 0 && selected < exp.Scenarios.Count)
            {
                var one = exp.Scenarios[selected];
                string name = one.scenarioName ?? "", brief = name.Length > 24 ? name.Substring(0, 23) + "…" : name;
                if (GUILayout.Button(new GUIContent($"▶ Run Only '{brief}' ({Runs(ExperimentTable.RunTotal(new[] { one.replications }))})",
                                                    can ? $"Runs '{name}' alone, with its replications: a quick look before running them all. " +
                                                          "The table of results and the Results tab show it instead of the last experiment." : NeedsPlay), GUILayout.Height(28)))
                {
                    so.ApplyModifiedProperties();
                    LayoutExperiments.Run(exp, selected);
                }
            }
            GUI.enabled = exp.IsRunning;
            if (GUILayout.Button("■ Stop", GUILayout.Height(28), GUILayout.Width(70))) exp.CancelExperiments();
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            validation.Draw(exp);
            SpecGUI.RunState(exp.IsRunning, exp.Progress, exp.Status);
        }

        private static string Runs(long n) => n == 1 ? "1 run" : n + " runs";

        /// <summary>One value per parameter: a new one is empty, to be filled with its current setting (Unity would give it a copy of the last).</summary>
        internal static void OneValueEach(SerializedProperty values, int parameters)
        {
            int had = values.arraySize;
            if (had == parameters) return;
            values.arraySize = parameters;
            for (int p = had; p < parameters; p++) values.GetArrayElementAtIndex(p).stringValue = "";
        }

        private static void DrawScenarios(SerializedProperty scenarios, SerializedProperty parameters,
                                          System.Collections.Generic.List<SimuLean.Optimization.ParameterInfo> infos, Experimenter exp)
        {
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var values = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("parameterValues");
                OneValueEach(values, parameters.arraySize);
            }
            bool cards = scenarios.arraySize * Mathf.Max(1, parameters.arraySize) <= MaxInspectorCells;
            if (!cards)
                EditorGUILayout.HelpBox($"{scenarios.arraySize} scenarios × {parameters.arraySize} parameters: edit the values in the window (Set Up and Run). " +
                                        "Here: names, replications and how many values differ from the first (base) scenario.", MessageType.None);
            var layouts = LayoutChoices(scenarios);
            var baseValues = scenarios.arraySize > 0 ? scenarios.GetArrayElementAtIndex(0).FindPropertyRelative("parameterValues") : null;
            int shown = cards ? scenarios.arraySize : Mathf.Min(scenarios.arraySize, MaxCompactRows);
            for (int s = 0; s < shown; s++)
            {
                var row = scenarios.GetArrayElementAtIndex(s);
                var values = row.FindPropertyRelative("parameterValues");
                if (cards) EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(row.FindPropertyRelative("scenarioName"), GUIContent.none);
                if (layouts != null) LayoutPopup(EditorGUILayout.GetControlRect(GUILayout.Width(90)), row.FindPropertyRelative("layout"), layouts);
                if (!cards)
                {
                    int differ = 0;
                    for (int p = 0; s > 0 && p < values.arraySize; p++)
                        if (!ExperimentTable.SameValue(baseValues.GetArrayElementAtIndex(p).stringValue, values.GetArrayElementAtIndex(p).stringValue)) differ++;
                    GUILayout.Label(s == 0 ? "base" : $"{differ} differ", EditorStyles.miniLabel, GUILayout.Width(52));
                }
                EditorGUILayout.LabelField("reps", GUILayout.Width(30));
                var reps = row.FindPropertyRelative("replications");
                reps.intValue = Mathf.Max(1, EditorGUILayout.IntField(reps.intValue, GUILayout.Width(40)));
                bool remove = GUILayout.Button("✕", GUILayout.Width(22));
                EditorGUILayout.EndHorizontal();
                if (cards)
                {
                    for (int p = 0; p < parameters.arraySize; p++)
                    {
                        string label = parameters.GetArrayElementAtIndex(p).FindPropertyRelative("name").stringValue;
                        SpecGUI.Value(values.GetArrayElementAtIndex(p), p < infos.Count ? infos[p] : null, string.IsNullOrEmpty(label) ? $"Parameter {p + 1}" : label);
                    }
                    EditorGUILayout.EndVertical();
                }
                if (remove) { scenarios.DeleteArrayElementAtIndex(s); break; }
            }
            if (shown < scenarios.arraySize)
                EditorGUILayout.LabelField(" ", $"… {scenarios.arraySize - shown} more in the window.", EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Scenario"))
            {
                string name = NewScenarioName(scenarios);
                scenarios.InsertArrayElementAtIndex(scenarios.arraySize);   // copies the last row (a good start for the next)
                scenarios.GetArrayElementAtIndex(scenarios.arraySize - 1).FindPropertyRelative("scenarioName").stringValue = name;
            }
            if (GUILayout.Button(new GUIContent("As a table", "Scenarios × parameters as a grid, with Excel copy / paste."), GUILayout.Width(90)))
                ExperimenterWindow.Open(exp, ExperimenterWindow.ScenariosTab);
            EditorGUILayout.EndHorizontal();
        }

        // ── layouts ──────────────────────────────────────────────────────────

        /// <summary>The layouts a scenario may run (first the base), or null when the scene has none and no scenario names one.</summary>
        internal static System.Collections.Generic.List<string> LayoutChoices(SerializedProperty scenarios)
        {
            var names = new System.Collections.Generic.List<string> { Study.BaseLayout };
            names.AddRange(LayoutActions.Rows.Select(l => l.Name));
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                string named = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("layout").stringValue;
                if (!string.IsNullOrWhiteSpace(named) && !names.Contains(named)) names.Add(named);   // gone: shown as it is, and refused when run
            }
            return names.Count > 1 ? names : null;
        }

        internal static void LayoutPopup(Rect rect, SerializedProperty layout, System.Collections.Generic.List<string> names)
        {
            int now = string.IsNullOrWhiteSpace(layout.stringValue) ? 0 : Mathf.Max(0, names.IndexOf(layout.stringValue));
            int pick = EditorGUI.Popup(rect, now, names.ToArray());
            if (pick != now) layout.stringValue = pick == 0 ? "" : names[pick];
            SimuLeanGUI.WholeText(rect, names[pick]);
        }

        /// <summary>Adds a scenario for each layout that none runs, a copy of the first one on that layout.</summary>
        internal static void AddLayouts(SerializedProperty scenarios, System.Collections.Generic.List<string> names)
        {
            var used = new System.Collections.Generic.HashSet<string>();
            var taken = new System.Collections.Generic.HashSet<string>();
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var row = scenarios.GetArrayElementAtIndex(s);
                string layout = row.FindPropertyRelative("layout").stringValue;
                used.Add(string.IsNullOrWhiteSpace(layout) ? Study.BaseLayout : layout);
                taken.Add(row.FindPropertyRelative("scenarioName").stringValue);
            }
            foreach (string name in names.Where(n => !used.Contains(n)))
            {
                int at = scenarios.arraySize;
                scenarios.InsertArrayElementAtIndex(at);
                if (at > 0)
                {   // the new one is a copy of the last: of the first instead
                    var first = scenarios.GetArrayElementAtIndex(0);
                    var values = first.FindPropertyRelative("parameterValues");
                    var own = scenarios.GetArrayElementAtIndex(at).FindPropertyRelative("parameterValues");
                    own.arraySize = values.arraySize;
                    for (int p = 0; p < values.arraySize; p++) own.GetArrayElementAtIndex(p).stringValue = values.GetArrayElementAtIndex(p).stringValue;
                    scenarios.GetArrayElementAtIndex(at).FindPropertyRelative("replications").intValue = first.FindPropertyRelative("replications").intValue;
                }
                else scenarios.GetArrayElementAtIndex(at).FindPropertyRelative("replications").intValue = 1;
                var added = scenarios.GetArrayElementAtIndex(at);
                added.FindPropertyRelative("layout").stringValue = name == Study.BaseLayout ? "" : name;
                added.FindPropertyRelative("scenarioName").stringValue = taken.Contains(name) ? ExperimentTable.UniqueName(name, taken) : name;
                taken.Add(added.FindPropertyRelative("scenarioName").stringValue);
            }
        }

        /// <summary>Says that the scene shows a layout: what is changed in the experiment now would go into it.</summary>
        internal static void LayoutNotice()
        {
            if (LayoutActions.OpenName is string open)
                EditorGUILayout.HelpBox($"The scene shows the layout '{open}': a change made here would be kept in it, not in the scene. Go back to the base to set up the experiment.", MessageType.Warning);
        }

        /// <summary>
        /// Removes parameter <paramref name="index"/> and its value in every scenario (shortening only the list would make each
        /// scenario lose its LAST value and the values after <paramref name="index"/> move to the next parameter).
        /// </summary>
        public static void RemoveParameter(SerializedProperty parameters, SerializedProperty scenarios, int index)
        {
            parameters.DeleteArrayElementAtIndex(index);
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var values = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("parameterValues");
                if (index < values.arraySize) values.DeleteArrayElementAtIndex(index);
            }
        }

        /// <summary>The first "Scenario k" no scenario uses ("Scenario n+1" could repeat a name after a
        /// delete, and scenarios are told apart by name).</summary>
        public static string NewScenarioName(SerializedProperty scenarios)
        {
            var used = new System.Collections.Generic.HashSet<string>();
            for (int s = 0; s < scenarios.arraySize; s++) used.Add(scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("scenarioName").stringValue);
            for (int k = scenarios.arraySize + 1; ; k++)
                if (!used.Contains($"Scenario {k}")) return $"Scenario {k}";
        }
    }
}
