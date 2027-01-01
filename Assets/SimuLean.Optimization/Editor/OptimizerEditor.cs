using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SimuLean.Experimentation.Editor;
using SimuLean.Optimization.Evaluator;
using SimuLean.Unity.Editor;

namespace SimuLean.Optimization.Editor
{
    /// <summary>
    /// The Optimizer's inspector: what it holds, the way to the <see cref="ExperimenterWindow"/> where it is set up, and
    /// Validate and Run Optimization. The same settings are here too, folded.
    /// </summary>
    [CustomEditor(typeof(Optimizer))]
    public class OptimizerEditor : UnityEditor.Editor
    {
        private static readonly SpecGUI.Answer validation = new SpecGUI.Answer();

        public override bool RequiresConstantRepaint() => ((Optimizer)target).IsRunning;

        public override void OnInspectorGUI()
        {
            var opt = (Optimizer)target;
            serializedObject.Update();
            SimuLeanGUI.ToolHeader(opt, opt.IsRunning ? "RUNNING" : null);
            ExperimenterEditor.LayoutNotice();
            var parameters = serializedObject.FindProperty("parameters");
            var metrics = serializedObject.FindProperty("metrics");
            SimuLeanGUI.Figures(new List<(string, string)>
            {
                (parameters.arraySize.ToString(), "parameters"), (metrics.arraySize.ToString(), "metrics"), (opt.HasBest ? SimuLeanGUI.Format(opt.BestFitness) : "–", "best fitness"),
            });
            if (GUILayout.Button(new GUIContent("Set Up and Run…", "Parameters, objective, algorithm, metrics, runs and results in one window."), GUILayout.Height(28)))
                ExperimenterWindow.Open(opt);
            EditorGUI.BeginChangeCheck();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("modelRoot"),
                new GUIContent("Model Root", "The model's root GameObject; empty = every SimuLean object of the scene."));
            if (ExperimenterEditor.Fold("Optimizer.Parameters", $"Parameters ({parameters.arraySize})")) SpecGUI.ParameterList(parameters, "");
            if (ExperimenterEditor.Fold("Optimizer.Metrics", $"Metrics ({metrics.arraySize})")) SpecGUI.MetricList(metrics, "");
            if (ExperimenterEditor.Fold("Optimizer.Objective", "Objective and Algorithm")) ObjectiveFields(serializedObject);
            if (ExperimenterEditor.Fold("Optimizer.Runs", "Runs")) RunFields(serializedObject);

            if (EditorGUI.EndChangeCheck()) ForgetValidation();
            serializedObject.ApplyModifiedProperties();   // what the buttons read is what is seen

            EditorGUILayout.Space(6);
            RunRow(serializedObject, opt);
            if (opt.HasBest)
            {
                EditorGUILayout.Space(4);
                Result(opt);
            }
            RunnerGUI.Line();
            if (opt.IsRunning) Repaint();
        }

        /// <summary>The set-up has changed: what Validate answered was about the one before.</summary>
        internal static void ForgetValidation() => validation.Forget();

        private static readonly GUIContent[] Goals = { new GUIContent("Maximise"), new GUIContent("Minimise") };

        /// <summary>What is best, the algorithm that looks for it and when it stops.</summary>
        internal static void ObjectiveFields(SerializedObject so)
        {
            var minimise = so.FindProperty("minimise");
            var fitness = so.FindProperty("fitness");
            EditorGUI.BeginChangeCheck();
            int goal = EditorGUILayout.Popup(new GUIContent("Goal", "Whether the best candidate is the one with the highest fitness (what is produced, a profit) or with the lowest (a cost, a waiting time)."),
                                             minimise.boolValue ? 1 : 0, Goals);
            if (EditorGUI.EndChangeCheck()) minimise.boolValue = goal == 1;
            EditorGUILayout.PropertyField(fitness, new GUIContent("Fitness"));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Fitness");
            EditorGUILayout.LabelField(" ", "the names of the metrics and of the number parameters are its variables, with _ for what is not a letter or a digit: Pick 1 is Pick_1", EditorStyles.wordWrappedMiniLabel);
            // in words: a goal the wrong way round finds the worst candidate and calls it the best
            if (!string.IsNullOrWhiteSpace(fitness.stringValue))
                EditorGUILayout.LabelField(" ", $"The best candidate is the one with the {(minimise.boolValue ? "lowest" : "highest")} {fitness.stringValue.Trim()}.", EditorStyles.wordWrappedMiniLabel);

            bool several = so.FindProperty("compareWith").arraySize > 0;
            Heading(several ? "Algorithms" : "Algorithm");
            SpecGUI.Algorithm(so.FindProperty("algorithm"));
            Rivals(so);

            Heading(several ? "Limits, the same for every algorithm" : "Limits of the search");
            if (several)
                EditorGUILayout.PropertyField(so.FindProperty("searchesOfEach"), new GUIContent("Searches of Each", "How many times each algorithm searches, with other seeds: one search says as much of its luck as of the algorithm."));
            EditorGUILayout.PropertyField(so.FindProperty("maxEvaluations"), new GUIContent("Max Evaluations", "Stop after this many simulated candidates; 0 = when the algorithm ends. Algorithms that are compared have the same limit: this one, or what the shortest of them plans."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Max Evaluations");
            EditorGUILayout.PropertyField(so.FindProperty("maxSeconds"), new GUIContent("Max Seconds", "Wall-clock time limit of each search; 0 = no limit."));
        }

        /// <summary>The name of a group of settings, with room above it.</summary>
        internal static void Heading(string name)
        {
            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField(name, EditorStyles.boldLabel);
        }

        // the algorithms the one above is compared with, each with its settings
        private static void Rivals(SerializedObject so)
        {
            var others = so.FindProperty("compareWith");
            for (int i = 0; i < others.arraySize; i++)
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Compared with", EditorStyles.miniBoldLabel);
                bool remove = GUILayout.Button(new GUIContent("×", "Take it out of the comparison."), EditorStyles.miniButton, GUILayout.Width(20));
                EditorGUILayout.EndHorizontal();
                SpecGUI.Algorithm(others.GetArrayElementAtIndex(i));
                EditorGUILayout.EndVertical();
                if (!remove) continue;
                others.DeleteArrayElementAtIndex(i);
                so.ApplyModifiedProperties();
                ForgetValidation();
                GUIUtility.ExitGUI();   // the rows drawn are no longer the ones there are
            }
            var add = new GUIContent("Compare with…", "Adds another algorithm: all look for the best on the same problem, with the same number of candidates, and the Results tab shows how each one went.");
            var r = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
            r.xMin += EditorGUIUtility.labelWidth + 2;
            r.width = Mathf.Min(r.width, 130);
            if (!EditorGUI.DropdownButton(r, add, FocusType.Keyboard, EditorStyles.miniPullDown)) return;
            var menu = new GenericMenu();
            var there = new HashSet<System.Type> { ((Optimizer)so.targetObject).Algorithm?.GetType() };
            foreach (var a in ((Optimizer)so.targetObject).CompareWith) there.Add(a?.GetType());
            foreach (var (type, name) in SpecGUI.Algorithms())
                menu.AddItem(new GUIContent(there.Contains(type) ? name + " (again, with other settings)" : name), false, () => AddRival(so, type));
            menu.DropDown(r);
        }

        /// <summary>One more algorithm to compare with, with its usual settings.</summary>
        internal static void AddRival(SerializedObject so, System.Type type)
        {
            so.Update();
            var others = so.FindProperty("compareWith");
            others.arraySize++;
            others.GetArrayElementAtIndex(others.arraySize - 1).managedReferenceValue = System.Activator.CreateInstance(type);
            so.ApplyModifiedProperties();
            ForgetValidation();
        }

        /// <summary>How each candidate runs, and what is kept.</summary>
        internal static void RunFields(SerializedObject so)
        {
            EditorGUILayout.PropertyField(so.FindProperty("replications"));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Replications");
            SpecGUI.RunTime(so.FindProperty("runTime"));
            EditorGUILayout.PropertyField(so.FindProperty("seed"));
            SpecGUI.Threads(so.FindProperty("threads"));
            foreach (string f in new[] { "exportFormats", "seriesInterval", "recordTimeline" })
                EditorGUILayout.PropertyField(so.FindProperty(f));
        }

        /// <summary>Validate with its answer, Run Optimization, Stop, and the progress.</summary>
        internal static void RunRow(SerializedObject so, Optimizer opt)
        {
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !opt.IsRunning;
            if (GUILayout.Button(new GUIContent("Validate", "Checks what the search needs, without running it: everything that would stop it, and how many candidates it will try."), GUILayout.Height(28)))
            {
                so.ApplyModifiedProperties();
                var notes = new List<string>();
                string problem = opt.Validate(notes);
                validation.Say(opt, problem, notes);
            }
            bool run = GUILayout.Button(opt.CompareWith.Count == 0 ? new GUIContent("▶ Run Optimization", "Searches in the background; Stop keeps the best found so far.")
                                 : new GUIContent($"▶ Compare {opt.CompareWith.Count + 1} Algorithms", "Every algorithm searches, in the background; Stop keeps what has finished and the best found so far."), GUILayout.Height(28));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Run Optimization");
            if (run)
            {
                so.ApplyModifiedProperties();
                validation.Forget();   // a problem is said in the status
                opt.StartOptimization();
            }
            GUI.enabled = opt.IsRunning;
            if (GUILayout.Button("■ Stop", GUILayout.Height(28), GUILayout.Width(70))) opt.CancelOptimization();
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            validation.Draw(opt);
            SpecGUI.RunState(opt.IsRunning, opt.Progress, opt.Status);
        }

        /// <summary>The best of the last search, with the way to all of it.</summary>
        internal static void Result(Optimizer opt)
        {
            if (!opt.HasBest)
            {
                EditorGUILayout.HelpBox("No result yet: run the search (below). It is kept here until the editor reloads; the SimuLean window's Results tab has the earlier ones.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Best fitness", SimuLeanGUI.Format(opt.BestFitness), EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Best solution", EditorStyles.miniBoldLabel);
            Pairs(opt.BestValues);
            EditorGUILayout.LabelField("Metrics", EditorStyles.miniBoldLabel);
            Pairs(opt.BestMetrics);
            if (!opt.IsRunning && opt.LastSet != null && GUILayout.Button(new GUIContent("Open in Results", "The best solution's figures, the candidates tried and how the search went, in the Results tab.")))
                SimuLeanWindow.OpenResults(opt.LastSet);
        }

        // "name = value", each in its column
        private static void Pairs(IEnumerable<string> pairs)
        {
            foreach (string pair in pairs)
            {
                int at = pair.IndexOf(" = ", System.StringComparison.Ordinal);
                if (at < 0) EditorGUILayout.LabelField(pair);
                else EditorGUILayout.LabelField(new GUIContent(pair.Substring(0, at), pair), new GUIContent(pair.Substring(at + 3), pair));
            }
        }
    }
}
