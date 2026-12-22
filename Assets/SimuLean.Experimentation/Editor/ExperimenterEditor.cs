using System.Linq;
using UnityEditor;
using UnityEngine;
using SimuLean.Optimization.Editor;
using SimuLean.Experimentation.Controller;
using SimuLeanGUI = SimuLean.Unity.Editor.SimuLeanGUI;

namespace SimuLean.Experimentation.Editor
{
    /// <summary>
    /// The Experimenter's inspector: foldable sections with their counts (parameters, scenarios and runs, metrics, run
    /// settings), Validate with its answer in place, and Run with the number of runs. A small design shows every
    /// scenario's values here; a large one shows one line per scenario and is edited in the <see cref="ExperimenterWindow"/>
    /// table (Open Table).
    /// </summary>
    [CustomEditor(typeof(Experimenter))]
    public class ExperimenterEditor : UnityEditor.Editor
    {
        /// <summary>Scenario cards (scenarios × parameters values) the inspector draws in full; above it, one line each.</summary>
        public const int MaxInspectorCells = 48;
        private const int MaxCompactRows = 30;

        // the last Validate's answer: null = not validated since the last change
        private string validation;
        private bool validated;

        public override bool RequiresConstantRepaint() => ((Experimenter)target).IsRunning;

        // A section foldout that is not a change of the set-up: opening or closing it keeps the Validate answer.
        private static bool Fold(string key, string title)
        {
            bool changed = GUI.changed;
            bool open = SimuLeanGUI.Section(key, title);
            GUI.changed = changed;
            return open;
        }

        public override void OnInspectorGUI()
        {
            var exp = (Experimenter)target;
            serializedObject.Update();
            SimuLeanGUI.ToolHeader(exp, exp.IsRunning ? "RUNNING" : null);
            EditorGUI.BeginChangeCheck();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("modelRoot"),
                new GUIContent("Model Root (empty = scene)", "The model's root GameObject; empty = every SimuLean object of the scene."));
            var parameters = serializedObject.FindProperty("parameters");
            var scenarioList = serializedObject.FindProperty("scenarios");
            var metrics = serializedObject.FindProperty("metrics");
            long runs = ExperimentTable.RunTotal(exp.Scenarios.Select(s => s.replications));

            if (Fold("Experimenter.Parameters", $"Parameters ({parameters.arraySize})"))
                SpecGUI.ParameterList(parameters, "", ranges: false, remove: i => RemoveParameter(parameters, scenarioList, i));

            if (Fold("Experimenter.Scenarios", $"Scenarios ({scenarioList.arraySize} · {runs} run{(runs == 1 ? "" : "s")})"))
            {
                var infos = new System.Collections.Generic.List<SimuLean.Optimization.ParameterInfo>();
                foreach (var spec in exp.Parameters) infos.Add(SpecGUI.Info(spec));   // the kind of each value (null: schedule order / text)
                DrawScenarios(scenarioList, parameters, infos, exp);
            }

            if (Fold("Experimenter.Metrics", $"Metrics ({metrics.arraySize})"))
                SpecGUI.MetricList(metrics, "");

            var headless = serializedObject.FindProperty("headlessMode");
            if (Fold("Experimenter.Runs", "Runs"))
            {
                string unit = SimuLeanGUI.TimeUnit;
                EditorGUILayout.PropertyField(serializedObject.FindProperty("runTime"), new GUIContent($"Run Time ({unit})", "Length of each run; 0 = the clock's Max Simulation Time."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("warmupTime"), new GUIContent($"Warm-up Time ({unit})", "Statistics start after it; 0 = none."));
                EditorGUILayout.PropertyField(headless);
                if (headless.boolValue) EditorGUILayout.PropertyField(serializedObject.FindProperty("threads"),
                    new GUIContent($"Threads (0 = auto: {SimuLean.Optimization.Study.DefaultThreads} here)",
                        "Runs at once. 0 = automatic: half the logical processors (about one per physical core), 1 to 16. 1 = one after " +
                        "another. More threads than physical cores rarely help: the runs are bound by memory."));
                else EditorGUILayout.HelpBox("In the scene: every scenario × replication runs visibly in Play mode, one after another, with the same seeds as the headless runs.", MessageType.Info);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("randomSeed"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("exportFormats"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("exportElementStats"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("seriesInterval"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("recordTimeline"));
            }
            if (EditorGUI.EndChangeCheck()) validated = false;   // the answer was about the set-up before this change

            EditorGUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !exp.IsRunning;
            if (GUILayout.Button(new GUIContent("Validate", "Builds the parameters and every scenario's values without running."), GUILayout.Height(28)))
            {
                validation = exp.Validate();
                validated = true;
                if (validation != null) Debug.LogWarning("[Experimenter] " + validation);
            }
            GUI.enabled = !exp.IsRunning && (headless.boolValue || Application.isPlaying);
            if (GUILayout.Button(new GUIContent($"▶ Run ({runs})", $"{runs} run(s): every scenario × its replications."), GUILayout.Height(28))) exp.StartExperiments();
            GUI.enabled = exp.IsRunning;
            if (GUILayout.Button("■ Stop", GUILayout.Height(28), GUILayout.Width(70))) exp.CancelExperiments();
            GUI.enabled = true;
            if (GUILayout.Button(new GUIContent("Open Table", "Scenarios × parameters as a grid (Excel copy / paste), the lists searchable, the results by scenario."), GUILayout.Height(28), GUILayout.Width(90)))
                ExperimenterWindow.Open(exp);
            EditorGUILayout.EndHorizontal();
            if (validated)
                EditorGUILayout.HelpBox(validation ?? "The set-up is valid.", validation == null ? MessageType.Info : MessageType.Warning);
            EditorGUILayout.LabelField("Status", exp.Status, EditorStyles.wordWrappedLabel);
            if (exp.Results.Count > 0 && !exp.IsRunning && GUILayout.Button(new GUIContent("Results by Scenario", "Mean ± confidence half-width of each metric per scenario.")))
                ExperimenterWindow.Open(exp, 3);
            SimuLean.Unity.Editor.RunnerGUI.Line();

            serializedObject.ApplyModifiedProperties();
        }

        private static void DrawScenarios(SerializedProperty scenarios, SerializedProperty parameters,
                                          System.Collections.Generic.List<SimuLean.Optimization.ParameterInfo> infos, Experimenter exp)
        {
            for (int s = 0; s < scenarios.arraySize; s++)
            {
                var values = scenarios.GetArrayElementAtIndex(s).FindPropertyRelative("parameterValues");
                if (values.arraySize != parameters.arraySize) values.arraySize = parameters.arraySize;   // one value per parameter
            }
            bool cards = scenarios.arraySize * Mathf.Max(1, parameters.arraySize) <= MaxInspectorCells;
            if (!cards)
                EditorGUILayout.HelpBox($"{scenarios.arraySize} scenarios × {parameters.arraySize} parameters: edit the values in the table (Open Table). " +
                                        "Here: names, replications and how many values differ from the first (base) scenario.", MessageType.None);
            var baseValues = scenarios.arraySize > 0 ? scenarios.GetArrayElementAtIndex(0).FindPropertyRelative("parameterValues") : null;
            int shown = cards ? scenarios.arraySize : Mathf.Min(scenarios.arraySize, MaxCompactRows);
            for (int s = 0; s < shown; s++)
            {
                var row = scenarios.GetArrayElementAtIndex(s);
                var values = row.FindPropertyRelative("parameterValues");
                if (cards) EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(row.FindPropertyRelative("scenarioName"), GUIContent.none);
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
                EditorGUILayout.LabelField(" ", $"… {scenarios.arraySize - shown} more in the table.", EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Scenario"))
            {
                string name = NewScenarioName(scenarios);
                scenarios.InsertArrayElementAtIndex(scenarios.arraySize);   // copies the last row (a good start for the next)
                scenarios.GetArrayElementAtIndex(scenarios.arraySize - 1).FindPropertyRelative("scenarioName").stringValue = name;
            }
            if (GUILayout.Button(new GUIContent("Open Table", "Scenarios × parameters as a grid, with Excel copy / paste."), GUILayout.Width(90)))
                ExperimenterWindow.Open(exp, 0);
            EditorGUILayout.EndHorizontal();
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
