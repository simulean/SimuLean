using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization.Evaluator;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    public partial class SimuLeanWindow
    {
        private void DrawExperiments()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            GroupHeader("Experimenter", "Experiments", "scenarios × replications");
            var experimenters = InScenes<Experimenter>().ToList();
            foreach (var e in experimenters)
                RunBlock(e, e.Status, e.IsRunning, () => LayoutExperiments.Run(e), e.CancelExperiments,
                         $"{e.Scenarios.Count} scenario(s) · {(e.LayoutsRun.Count > 1 ? $"{e.LayoutsRun.Count} layouts · " : "")}{e.Parameters.Count} parameter(s) · {e.Metrics.Count} metric(s)", null);
            CreateButton(typeof(Experimenter), "Experimenter", experimenters.Count == 0);

            GroupHeader("Optimizer", "Experiments", "search for the best parameters");
            var optimizers = InScenes<Optimizer>().ToList();
            foreach (var o in optimizers)
                RunBlock(o, o.Status, o.IsRunning, o.StartOptimization, o.CancelOptimization,
                         $"{o.Parameters.Count} parameter(s) · {o.Metrics.Count} metric(s)",
                         o.HasBest ? $"best fitness {SimuLeanGUI.Format(o.BestFitness)}: {string.Join(", ", o.BestValues)}" : null);
            CreateButton(typeof(Optimizer), "Optimizer", optimizers.Count == 0);

            var last = ResultsOutput.Last;
            if (last != null)
            {
                EditorGUILayout.Space(4);
                if (GUILayout.Button(new GUIContent($"Show results: {last.Name}", "Charts of the last results (Results tab).")))
                    OpenResults(last);
            }

            GroupHeader("Python", "Experiments", "the model evaluated from your own program");
            if (GUILayout.Button(new GUIContent("Export for Python…", "Writes the scene's model, the Python module that evaluates it and a script to start from. What the script saves opens in the Results tab."), GUILayout.MinWidth(60)))
                ExportForPython();

            GroupHeader("Analysis", "Runtime", "reports and calibration");
            foreach (var (type, info) in tools.Where(t => t.info.Category == SimuLeanToolCategories.Analysis
                                                       || (t.info.Category == SimuLeanToolCategories.Experiments && t.type != typeof(Experimenter) && t.type != typeof(Optimizer))))
            {
                var instances = UnityCompat.FindAll(type, true).OfType<Component>().Where(c => c.gameObject.scene.IsValid()).ToList();
                var r = EditorGUILayout.GetControlRect();
                GUI.Label(new Rect(r.x + 10, r.y, r.width * 0.45f, r.height), new GUIContent(info.DisplayName, info.Description));
                GUI.Label(new Rect(r.x + 10 + r.width * 0.45f, r.y, r.width * 0.25f, r.height),
                          instances.Count == 0 ? "none" : instances.Count == 1 ? instances[0].gameObject.name : $"{instances.Count} in the scene", EditorStyles.miniLabel);
                bool single = info.Singleton && instances.Count > 0;
                if (instances.Count > 0 && GUI.Button(new Rect(r.xMax - 124, r.y, 60, r.height), "Select", EditorStyles.miniButton)) Select(instances[0]);
                if (!single && GUI.Button(new Rect(r.xMax - 60, r.y, 60, r.height), "Create", EditorStyles.miniButton)) CreateComponent(type, info.DisplayName);
            }
            EditorGUILayout.EndScrollView();
        }

        private void ExportForPython()
        {
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            string file = EditorUtility.SaveFilePanel("Export for Python", System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), string.IsNullOrEmpty(scene) ? "model" : scene, "json");
            if (string.IsNullOrEmpty(file)) return;
            try
            {
                string script = PythonExport.Write(SceneStudy.Of().Model, file, ResultsOutput.ProjectRoot);
                ExternalRunner.Obtain();   // the program that simulates: made ready now, if it is not
                told.Say($"Exported: {System.IO.Path.GetFileName(file)}, with the module it needs and {System.IO.Path.GetFileName(script)} to start from." +
                         (ExternalRunner.State(out _) == ExternalRunner.RunnerState.Ready ? "" : " The program that simulates is being prepared: give it a minute before the first run."), MessageType.Info, script);
            }
            catch (System.Exception e) { told.Say("Could not export the model: " + e.Message, MessageType.Error); }
            GUIUtility.ExitGUI();
        }

        private static void RunBlock(Component c, string status, bool running, System.Action run, System.Action stop, string summary, string result)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(c.gameObject.name, EditorStyles.boldLabel)) Select(c);
            GUILayout.FlexibleSpace();
            GUI.enabled = !running;
            if (GUILayout.Button("▶ Run", EditorStyles.miniButtonLeft, GUILayout.Width(60))) run();
            GUI.enabled = running;
            if (GUILayout.Button("■ Stop", EditorStyles.miniButtonMid, GUILayout.Width(60))) stop();
            GUI.enabled = true;
            if (GUILayout.Button(new GUIContent("Set up…", "Parameters, metrics, runs and results in the Experiments window"), EditorStyles.miniButtonRight, GUILayout.Width(64))) SetUp(c);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Set up " + c.GetType().Name);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(summary, EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Status", status, EditorStyles.wordWrappedMiniLabel);
            if (result != null) EditorGUILayout.LabelField("Result", result, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
        }

        private static void SetUp(Component c)
        {
            if (c is Experimenter e) SimuLean.Experimentation.Editor.ExperimenterWindow.Open(e);
            else if (c is Optimizer o) SimuLean.Experimentation.Editor.ExperimenterWindow.Open(o);
        }

        private static void CreateButton(System.Type type, string name, bool none)
        {
            var r = EditorGUILayout.GetControlRect();
            if (none) GUI.Label(new Rect(r.x + 10, r.y, r.width * 0.6f, r.height), $"No {name} in the scene.", EditorStyles.miniLabel);
            string label = none ? $"Create {name}" : $"Add another {name}";
            float bw = EditorStyles.miniButton.CalcSize(new GUIContent(label)).x + 16;
            if (GUI.Button(new Rect(r.xMax - bw, r.y, bw, r.height), label, EditorStyles.miniButton))
                CreateComponent(type, name);
            GuidedTour.Frame(new Rect(r.xMax - bw, r.y, bw, r.height), label);
        }

        /// <summary>A new object with the component (it lands in its hierarchy group by itself).</summary>
        private static void CreateComponent(System.Type type, string name)
            => SetUp(Make(type, name));

        internal static T CreateTool<T>(string name) where T : Component => (T)Make(typeof(T), name);

        private static Component Make(System.Type type, string name)
        {
            var go = new GameObject(GameObjectUtility.GetUniqueNameForSibling(null, name));
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            var added = Undo.AddComponent(go, type);
            Select(added);
            return added;
        }

        // ── the run under way, from any tab ──────────────────────────────────

        private Component running;          // the experiment or optimisation followed: while it runs, and until its end is read
        private ResultSet lastBefore;       // the results there were when it was first seen running
        private double lookAgain;
        private static bool IsBusy(Component c) => c is Experimenter e ? e.IsRunning : c is Optimizer o && o.IsRunning;

        /// <summary>True when the strip has something new to show.</summary>
        private bool FollowRuns()
        {
            if (running != null && IsBusy(running))
            {
                if (!following) lastBefore = ResultsOutput.Last;   // it runs again
                return true;
            }
            if (EditorApplication.timeSinceStartup < lookAgain) return false;
            lookAgain = EditorApplication.timeSinceStartup + 0.5;   // finding objects is not free: twice a second is enough
            var now = InScenes<Experimenter>().Cast<Component>().Concat(InScenes<Optimizer>()).FirstOrDefault(IsBusy);
            if (now == null) return false;
            lastBefore = ResultsOutput.Last;
            running = now;
            return true;
        }

        private void DrawRunStrip()
        {
            if (running == null) return;
            var experiment = running as Experimenter;
            var optimizer = running as Optimizer;
            string status = experiment != null ? experiment.Status : optimizer.Status;
            EditorGUILayout.BeginHorizontal();
            if (IsBusy(running))
            {
                var r = EditorGUILayout.GetControlRect(false, 18);
                EditorGUI.ProgressBar(r, experiment != null ? experiment.Progress : optimizer.Progress, $"{running.name}: {status}");
                if (GUILayout.Button("Stop", EditorStyles.miniButton, GUILayout.Width(44)))
                {
                    if (experiment != null) experiment.CancelExperiments(); else optimizer.CancelOptimization();
                }
            }
            else
            {
                EditorGUILayout.LabelField(new GUIContent($"{running.name}: {status}", status), EditorStyles.miniLabel);
                if (ResultsOutput.Last != null && !ReferenceEquals(ResultsOutput.Last, lastBefore) && GUILayout.Button("See results", EditorStyles.miniButton, GUILayout.Width(80))) { running = null; OpenResults(ResultsOutput.Last); }
                if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22))) running = null;
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}
