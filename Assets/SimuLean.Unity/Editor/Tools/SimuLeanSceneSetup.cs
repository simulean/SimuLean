using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Prepares a scene for modelling: one <see cref="UnitySimClock"/> with the default runtime views
    /// on the same object (<see cref="SimHud"/>, <see cref="ElementInspector"/>,
    /// <see cref="SimVisualDetail"/>) and a <see cref="SimCameraController"/> on the main camera, all
    /// wired to each other, and a 100 × 100 m floor when the scene has no ground (<see cref="SceneFloor"/>). Editor-only (nothing is added at run time); the views never change
    /// simulation results.
    /// <para>Runs: from <i>SimuLean ▸ Set Up Scene</i>; when the clock is created from the
    /// SimuLean window or added by hand; automatically in every new scene and, once per project, in the
    /// scene open when SimuLean is first loaded — both switchable with
    /// <i>Auto Set-Up New Scenes</i> in the SimuLean window ▸ Settings (project setting,
    /// <c>ProjectSettings/SimuLeanSettings.json</c>). Never in batch mode.</para>
    /// </summary>
    [InitializeOnLoad]
    public static class SimuLeanSceneSetup
    {
        static SimuLeanSceneSetup()
        {
            if (Application.isBatchMode) return;
            EditorSceneManager.newSceneCreated += OnNewScene;
            ObjectFactory.componentWasAdded += OnComponentAdded;
            EditorApplication.update += FirstLoadOnce;   // first editor tick after loading (delayCall can be skipped)
        }

        // ── settings ─────────────────────────────────────────────────────────

        // the project settings (shared with the results settings: SimuLeanProjectSettings)
        private static SimuLeanProjectSettings Load() => SimuLeanProjectSettings.Load();
        private static void Save(SimuLeanProjectSettings s) => s.Save();

        /// <summary>New scenes (and the first load of the project) are set up automatically (SimuLean window ▸ Settings).</summary>
        public static bool AutoSetUpNewScenes
        {
            get => Load().autoSetUpNewScenes;
            set { var s = Load(); s.autoSetUpNewScenes = value; Save(s); }
        }

        // ── triggers ─────────────────────────────────────────────────────────

        private static void FirstLoadOnce()
        {
            EditorApplication.update -= FirstLoadOnce;
            FirstLoad();
        }

        private static void FirstLoad()
        {
            var s = Load();
            if (s.initialSetUpDone || EditorApplication.isPlayingOrWillChangePlaymode) return;
            s.initialSetUpDone = true;
            Save(s);
            if (s.autoSetUpNewScenes && UnityCompat.FindAny<UnitySimClock>() == null)
                SetUpScene(SceneManager.GetActiveScene());
        }

        private static void OnNewScene(Scene scene, NewSceneSetup setup, NewSceneMode mode)
        {
            if (mode == NewSceneMode.Single && Load().autoSetUpNewScenes)
            {
                SetUpScene(scene);
                CentreViewOnFloor();
            }
        }

        /// <summary>Points the Scene view at the middle of the floor from a three-quarter view. Unity keeps the Scene view
        /// camera of the previous scene, so without this a new model can start off the floor, and the library's click
        /// placement (at the view's centre) lands there too.</summary>
        public static void CentreViewOnFloor()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null) return;
            Vector3 centre = Vector3.zero;
            var floor = UnityCompat.FindAny<SimuLeanFloor>();
            if (floor != null && floor.GetComponentInChildren<Renderer>() is Renderer r) centre = new Vector3(r.bounds.center.x, 0f, r.bounds.center.z);
            view.LookAt(centre, Quaternion.Euler(40f, 0f, 0f), 15f);
        }

        private static void OnComponentAdded(Component c)
        {
            // Adding the clock by hand gives it its default views too.
            if (c is UnitySimClock clock) AddDefaultViews(clock);
        }

        // ── set-up ───────────────────────────────────────────────────────────

        [MenuItem(SimuLeanMenu.Root + "Set Up Scene", true)]
        private static bool CanSetUp() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + "Set Up Scene", priority = SimuLeanMenu.Scene)]
        public static void SetUpActiveScene() => Selection.activeObject = SetUpScene(SceneManager.GetActiveScene());

        /// <summary>Ensures the scene has a clock with its default views and a navigation camera.
        /// Idempotent: existing components are kept and wired. Returns the clock.</summary>
        public static UnitySimClock SetUpScene(Scene scene)
        {
            // the scene's own clock (with several scenes open, another scene's clock is not this one's)
            UnitySimClock clock = InScene<UnitySimClock>(scene);
            if (clock == null)
            {
                var go = new GameObject("SimClock");
                if (scene.IsValid()) SceneManager.MoveGameObjectToScene(go, scene);
                Undo.RegisterCreatedObjectUndo(go, "Set up SimuLean scene");
                clock = Undo.AddComponent<UnitySimClock>(go);   // componentWasAdded adds the views
                if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);   // Runtime group, now (not at the next editor tick)
            }
            AddDefaultViews(clock);
            SceneFloor.Ensure(scene);   // a ground to drag the elements onto (none added when the scene has one)
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
            return clock;
        }

        /// <summary>Adds (if missing) and wires the default runtime views of <paramref name="clock"/>.</summary>
        public static void AddDefaultViews(UnitySimClock clock)
        {
            if (clock == null) return;
            GameObject host = clock.gameObject;
            Scene scene = host.scene;

            SimCameraController cam = EnsureCameraController(scene);

            var hud = InScene<SimHud>(scene) ?? Undo.AddComponent<SimHud>(host);
            var panel = InScene<ElementInspector>(scene) ?? Undo.AddComponent<ElementInspector>(host);
            if (InScene<SimVisualDetail>(scene) == null) Undo.AddComponent<SimVisualDetail>(host);

            // wired inside this scene only: a reference to another open scene's clock or camera (a model made beside an
            // open scene, simulean_models action=new open=false) is dropped by Unity on save
            Undo.RecordObjects(new Object[] { hud, panel }, "Wire SimuLean views");
            if (!InThisScene(hud.simClock, scene)) hud.simClock = clock;
            if (!InThisScene(hud.cameraController, scene)) hud.cameraController = cam;
            if (!InThisScene(panel.simClock, scene)) panel.simClock = clock;
            if (!InThisScene(panel.cameraController, scene)) panel.cameraController = cam;
            EditorUtility.SetDirty(hud);
            EditorUtility.SetDirty(panel);
        }

        /// <summary>The scene's navigation camera: its <see cref="SimCameraController"/>, else one added (undoable) to its
        /// main camera (the camera tagged MainCamera, else its first camera); null when the scene has no camera. Only the
        /// controller: the clock's views are <see cref="AddDefaultViews"/>'s.</summary>
        internal static SimCameraController EnsureCameraController(Scene scene)
        {
            SimCameraController cam = InScene<SimCameraController>(scene);
            if (cam != null) return cam;
            Camera main = InScene<Camera>(scene, c => c.CompareTag("MainCamera")) ?? InScene<Camera>(scene);
            return main != null ? Undo.AddComponent<SimCameraController>(main.gameObject) : null;
        }

        /// <summary>True when <paramref name="c"/> is set and lives in <paramref name="scene"/>.</summary>
        private static bool InThisScene(Component c, Scene scene) => c != null && c.gameObject.scene == scene;

        /// <summary>The first <typeparamref name="T"/> of <paramref name="scene"/> (optionally matching), or null.</summary>
        private static T InScene<T>(Scene scene, System.Func<T, bool> match = null) where T : Component
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<T>(true))
                    if (match == null || match(c)) return c;
            return null;
        }
    }
}
