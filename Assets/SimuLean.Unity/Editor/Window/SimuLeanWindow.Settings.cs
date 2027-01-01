using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    public partial class SimuLeanWindow
    {
        private void DrawSettings()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.BeginVertical(GUILayout.Width(BodyWidth - 18));   // what is too wide is squeezed, not the rest pushed out

            GroupHeader("Scene", "Runtime");
            EditorGUI.BeginDisabledGroup(!SimuLeanMenu.CanEdit);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Set Up Scene", "Adds what a modelling scene needs: the clock with its views and the navigation camera.")))
                SimuLeanSceneSetup.SetUpActiveScene();
            if (GUILayout.Button(new GUIContent("Organize Hierarchy", "Moves the SimuLean objects at the scene root into their groups.")))
                ModelHierarchy.OrganizeOpenScenes();
            EditorGUILayout.EndHorizontal();
            EditorGUI.EndDisabledGroup();
            bool auto = EditorGUILayout.ToggleLeft(new GUIContent("Set up new scenes automatically", "Project setting (ProjectSettings/SimuLeanSettings.json)."),
                                                   SimuLeanSceneSetup.AutoSetUpNewScenes);
            if (auto != SimuLeanSceneSetup.AutoSetUpNewScenes) SimuLeanSceneSetup.AutoSetUpNewScenes = auto;
            bool org = EditorGUILayout.ToggleLeft(new GUIContent("Put new objects in their hierarchy group", "Per user."), ModelHierarchy.AutoOrganize);
            if (org != ModelHierarchy.AutoOrganize) ModelHierarchy.AutoOrganize = org;

            GroupHeader("Simulation clock", "Runtime");
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var clock = InScenes<UnitySimClock>().FirstOrDefault(c => c.gameObject.scene == active);
            var r = EditorGUILayout.GetControlRect();
            GUI.Label(new Rect(r.x + 10, r.y, r.width * 0.6f, r.height),
                      clock != null ? $"{clock.gameObject.name}: run time, speed, calendar, seed, warm-up" : "No clock in the scene: the model cannot run.",
                      clock != null ? EditorStyles.miniLabel : EditorStyles.miniBoldLabel);
            if (GUI.Button(new Rect(r.xMax - 90, r.y, 90, r.height), clock != null ? "Select" : "Create", EditorStyles.miniButton))
            {
                if (clock != null) Select(clock);
                else SimuLeanSceneSetup.SetUpActiveScene();
            }

            GroupHeader("Run-time views", "Runtime", "what Play shows");
            foreach (var (type, info) in tools.Where(t => (t.info.Category == SimuLeanToolCategories.Visualization
                                                       || t.info.Category == SimuLeanToolCategories.Simulation) && t.type != typeof(UnitySimClock)))
            {
                var instances = UnityCompat.FindAll(type, true).OfType<Component>().Where(c => c.gameObject.scene.IsValid()).ToList();
                if (info.Singleton) ViewSwitch(type, info, instances.FirstOrDefault(), clock);
                else
                {
                    var row = EditorGUILayout.GetControlRect();
                    GUI.Label(new Rect(row.x + 10, row.y, row.width * 0.6f, row.height), new GUIContent($"{info.DisplayName} ({instances.Count})", info.Description));
                    if (instances.Count > 0 && GUI.Button(new Rect(row.xMax - 124, row.y, 60, row.height), "Select", EditorStyles.miniButton)) Select(instances[0]);
                    if (GUI.Button(new Rect(row.xMax - 60, row.y, 60, row.height), "Add", EditorStyles.miniButton)) CreateComponent(type, info.DisplayName);
                    if (type != typeof(FloorPlanUnderlay)) continue;
                    row = EditorGUILayout.GetControlRect();
                    GUI.Label(new Rect(row.x + 22, row.y, row.width * 0.6f, row.height), new GUIContent("from the drawing of your plant (.dxf)", "You choose its layers and check its size."));
                    using (new EditorGUI.DisabledScope(!SimuLeanMenu.CanEdit))
                        if (GUI.Button(new Rect(row.xMax - 80, row.y, 80, row.height), "Drawing…", EditorStyles.miniButton)) FloorPlanWindow.Open();
                }
            }

            GroupHeader("Models", "Flow", "project setting");
            {
                var s = SimuLeanProjectSettings.Load();
                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                string models = EditorGUILayout.DelayedTextField(new GUIContent("Folder",
                    "Where the models are kept (Models ▸ My models): one subfolder per model with its scene, model card and data. Under Assets; " +
                    "the models already made stay where they are."), s.modelsFolder);
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    string assets = System.IO.Path.GetFullPath(Application.dataPath);
                    string picked = EditorUtility.OpenFolderPanel("Models folder", assets, "");
                    if (!string.IsNullOrEmpty(picked))
                    {
                        string full = System.IO.Path.GetFullPath(picked);
                        if (full.StartsWith(assets, System.StringComparison.OrdinalIgnoreCase))
                            models = ("Assets" + full.Substring(assets.Length)).Replace('\\', '/');
                        else told.Say("The models folder must be inside the project's Assets folder.", MessageType.Warning);
                        GUI.FocusControl(null);
                    }
                }
                EditorGUILayout.EndHorizontal();
                models = (models ?? "").Trim().Replace('\\', '/').TrimEnd('/');
                EditorGUI.EndChangeCheck();
                if (models != s.modelsFolder)
                {
                    if (models.StartsWith("Assets/", System.StringComparison.Ordinal)) { s.modelsFolder = models; s.Save(); modelList = null; }
                    else told.Say($"'{models}' is not a folder under Assets: the models folder must be (e.g. {SimuLeanProjectSettings.DefaultModelsFolder}).", MessageType.Warning);
                }
                EditorGUILayout.LabelField("Each model's exported results go to its own subfolder of the results folder.", EditorStyles.miniLabel);
            }

            GroupHeader("Results", "Experiments", "project setting");
            {
                var s = SimuLeanProjectSettings.Load();
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.BeginHorizontal();
                s.resultsFolder = EditorGUILayout.TextField(new GUIContent("Folder", "Where results are exported: relative to the project, or absolute (git-ignored)."), s.resultsFolder);
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    string root = ResultsOutput.ProjectRoot;
                    string picked = EditorUtility.OpenFolderPanel("Results folder", ResultsOutput.Folder(root), "");
                    if (!string.IsNullOrEmpty(picked))
                    {
                        string full = System.IO.Path.GetFullPath(picked), rootFull = System.IO.Path.GetFullPath(root) + System.IO.Path.DirectorySeparatorChar;
                        s.resultsFolder = full.StartsWith(rootFull, System.StringComparison.OrdinalIgnoreCase) ? full.Substring(rootFull.Length) : full;
                        GUI.FocusControl(null);
                    }
                }
                EditorGUILayout.EndHorizontal();
                s.confidence = EditorGUILayout.Slider(new GUIContent("Confidence level", "Of the intervals across replications (t-based)."), (float)s.confidence, 0.80f, 0.99f);
                s.defaultFormats = (SimuLean.Results.ResultFormats)EditorGUILayout.EnumFlagsField(
                    new GUIContent("Export formats", "The formats you usually want together: with several, Export (the clock's run, the Results tab) has an entry that writes them all. The Experimenter, the Optimizer and the clock's run-end export have their own."),
                    s.defaultFormats);
                s.storeResults = EditorGUILayout.Toggle(new GUIContent("Store results",
                    "Keep every experiment, study and optimisation (with all its candidates) in the project database — Results tab ▸ Stored, " +
                    "where they are deleted by hand. Off by default: a result set is kept only with its Save button."), s.storeResults);
                s.runOutsideEditor = EditorGUILayout.Toggle(new GUIContent("Run outside the editor",
                    "Experiments, studies and optimisations run on .NET in a separate process (the runner, built once per engine version " +
                    "in Library/SimuLeanRunner; about 10x faster per run). Off, or while there is no runner, they run in the editor."), s.runOutsideEditor);
                using (new EditorGUI.DisabledScope(!s.runOutsideEditor))
                    s.downloadRunner = EditorGUILayout.Toggle(new GUIContent("Download the runner",
                        "When there is no runner, download the release's prebuilt one (once, about 40 MB, from the SimuLean repository " +
                        "on GitHub) into SimuLeanRunner/ — only while the project's engine is the release's own. Off: a .NET 10 SDK " +
                        "builds it, or the work runs in the editor."), s.downloadRunner);
                RunnerGUI.Line();
                s.maxStudyScenarios = System.Math.Max(1, EditorGUILayout.LongField(new GUIContent("Max scenarios",
                    "Scenarios a study or experiment may have (a full factorial multiplies its factors' levels): a larger one is refused " +
                    "before anything is enumerated. Default 10,000; raise it on purpose."), s.maxStudyScenarios));
                s.maxStudyRuns = System.Math.Max(1, EditorGUILayout.LongField(new GUIContent("Max runs",
                    "Runs (scenarios x replications; a search: candidates x replications) a study, experiment or search may make. " +
                    "Default 100,000; raise it on purpose."), s.maxStudyRuns));
                if (EditorGUI.EndChangeCheck()) { s.confidence = System.Math.Round(s.confidence, 3); s.Save(); }
            }

            DrawPlanners();

            GroupHeader("Maintenance", "Presets");
            // the checks a modeller uses here; the developers' (test runs, camera measurements) in a closed foldout
            var checks = new System.Collections.Generic.List<string>();
            foreach (var m in TypeCache.GetMethodsWithAttribute<MenuItem>())
                foreach (MenuItem mi in m.GetCustomAttributes(typeof(MenuItem), false))
                    if (!mi.validate && mi.menuItem.StartsWith(SimuLeanMenu.Checks)) checks.Add(mi.menuItem);
            bool IsDeveloper(string item) => item.StartsWith(SimuLeanMenu.Developer) || item.Contains("Test") || item.Contains("Camera Controller");
            foreach (string item in checks.Where(i => !IsDeveloper(i)))
                if (GUILayout.Button(item.Substring(SimuLeanMenu.Checks.Length), GUILayout.MinWidth(60))) EditorApplication.ExecuteMenuItem(item);
            bool dev = EditorPrefs.GetBool("SimuLean.Settings.Developer", false);
            bool open = EditorGUILayout.Foldout(dev, "Developer tools", true);
            if (open != dev) EditorPrefs.SetBool("SimuLean.Settings.Developer", open);
            if (open)
                foreach (string item in checks.Where(IsDeveloper))
                    if (GUILayout.Button(item.Substring(SimuLeanMenu.Checks.Length), GUILayout.MinWidth(60))) EditorApplication.ExecuteMenuItem(item);

            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        /// <summary>A view that is one per scene, as an on / off switch (added to the clock's object, the camera controller to the camera).</summary>
        private void ViewSwitch(System.Type type, SimuLeanToolAttribute info, Component instance, UnitySimClock clock)
        {
            var r = EditorGUILayout.GetControlRect();
            bool on = EditorGUI.ToggleLeft(new Rect(r.x + 10, r.y, r.width - 80, r.height), new GUIContent(info.DisplayName, info.Description), instance != null);
            if (instance != null && GUI.Button(new Rect(r.xMax - 60, r.y, 60, r.height), "Select", EditorStyles.miniButton)) Select(instance);
            if (on == (instance != null)) return;
            if (!on) { Undo.DestroyObjectImmediate(instance); return; }

            GameObject host;
            if (info.OnMainCamera)
            {
                var cam = Camera.main != null ? Camera.main : UnityCompat.FindAny<Camera>();
                if (cam == null) { told.Say($"{info.DisplayName} needs a camera in the scene.", MessageType.Warning); return; }
                host = cam.gameObject;
            }
            else if (clock != null) host = clock.gameObject;
            else { told.Say("Create the simulation clock first (Simulation clock ▸ Create).", MessageType.Warning); return; }

            var added = Undo.AddComponent(host, type);
            var camCtl = UnityCompat.FindAny<SimCameraController>();
            if (added is SimHud hud) { hud.simClock = clock; hud.cameraController = camCtl; EditorUtility.SetDirty(hud); }
            if (added is ElementInspector panel) { panel.simClock = clock; panel.cameraController = camCtl; EditorUtility.SetDirty(panel); }
        }
    }
}
