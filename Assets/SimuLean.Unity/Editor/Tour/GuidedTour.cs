using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <i>SimuLean ▸ Guided Tour</i>: a first model made by the person, from the windows to an experiment. A card in the Scene view (in the Game
    /// view while it plays) says what to do and ticks each part when the scene shows that it is done; what it speaks of has a frame round it. It never does a step by
    /// itself (<i>Do it for me</i> does), never blocks, and works in a model of its own. It goes on through a reload of the scripts, and another day.
    /// </summary>
    [InitializeOnLoad]
    public static class GuidedTour
    {
        /// <summary>One step: what is asked, what shows that it is done and what does it for the person.</summary>
        internal sealed class Step
        {
            public string Name, Text;
            /// <summary>What it is made of, each with whether it is done; the step is done when all are.</summary>
            public Func<(string what, bool done)[]> Parts;
            public Action Enter, Help;
            /// <summary>What has a frame round it now.</summary>
            public Func<IEnumerable<string>> Marks;
            public bool Done => Parts().All(p => p.done);
        }

        private const string ActiveKey = "SimuLean.Tour.Active", StepKey = "SimuLean.Tour.Step", SceneKey = "SimuLean.Tour.Scene",
                             PlayedKey = "SimuLean.Tour.Played", RanKey = "SimuLean.Tour.Ran";
        private const double PlayFor = 30;   // model time: a few parts have gone through by then

        private static readonly List<Step> steps = MakeSteps();
        private static readonly HashSet<string> marked = new HashSet<string>();
        private static TourCard card;
        private static double next;
        private static int entered = -1;

        internal static IReadOnlyList<Step> Steps => steps;
        internal static bool Active { get => SessionState.GetBool(ActiveKey, false); private set => SessionState.SetBool(ActiveKey, value); }
        /// <summary>The step it is at; past the last one, the end.</summary>
        internal static int At { get => EditorPrefs.GetInt(StepKey, 0); private set => EditorPrefs.SetInt(StepKey, value); }
        private static string ScenePath { get => EditorPrefs.GetString(SceneKey, ""); set => EditorPrefs.SetString(SceneKey, value); }
        internal static bool EverStarted => ScenePath.Length > 0;
        internal static bool Unfinished => At > 0 && At < steps.Count && AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;

        static GuidedTour() => EditorApplication.update += Follow;

        [MenuItem(SimuLeanMenu.Root + "Guided Tour", true)]
        private static bool CanStart() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + "Guided Tour", priority = SimuLeanMenu.Help)]
        public static void Start()
        {
            bool goOn = false;
            if (Unfinished)
            {
                int answer = EditorUtility.DisplayDialogComplex("Guided tour", $"You left it at '{steps[At].Name}'.", "Go On", "Cancel", "Start Again");
                if (answer == 1) return;
                goOn = answer == 0;
            }
            if (goOn && SceneManager.GetActiveScene().path == ScenePath) { Begin(At); return; }
            if (!SimuLeanWindow.MayLeaveScene()) return;
            if (goOn) { EditorSceneManager.OpenScene(ScenePath); Begin(At); return; }
            ScenePath = SimuLeanModels.Create(SimuLeanModels.FreeName("First_Model"), open: true, description: "Made in the guided tour.").ScenePath;
            Begin(0);
        }

        private static void Begin(int step)
        {
            At = step;
            entered = -1;
            SessionState.EraseBool(PlayedKey);
            SessionState.EraseBool(RanKey);
            Active = true;
            SimuLeanWindow.Open();
        }

        internal static void Leave()
        {
            Active = false;
            card?.RemoveFromHierarchy();
            card = null;
            marked.Clear();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        // ── what there is in the scene ───────────────────────────────────────

        private static T The<T>() where T : Component => UnityCompat.FindAll<T>().OrderBy(c => c.transform.GetSiblingIndex()).FirstOrDefault();
        private static bool There<T>() where T : Component => UnityCompat.FindAny<T>() != null;

        private static bool Joined<TFrom, TTo>() where TFrom : SElement where TTo : SElement
            => ConnectionModel.All().Any(c => c.Kind == ConnectionKind.Flow && c.From is TFrom && c.To is TTo);

        private static bool Connecting => UnityEditor.EditorTools.ToolManager.activeToolType == typeof(SimuLeanConnectTool);

        private static bool FasterThanArrivals()
        {
            var t = The<UnityMultiServer>()?.delayStrategy;
            return t != null && (t.strategyType != SimuLean.Unity.RandomProcessType.Constant || t.constantValue < 5);
        }

        private static ParameterSpec ServersOf(Experimenter e) => e?.Parameters.FirstOrDefault(p => p.element is UnityMultiServer && p.key == "capacity");

        private static bool TriesTwoValues(Experimenter e)
        {
            int i = ServersOf(e) is ParameterSpec p ? e.Parameters.IndexOf(p) : -1;
            return i >= 0 && e.Scenarios.Where(s => i < s.parameterValues.Count).Select(s => s.parameterValues[i]).Distinct().Count() >= 2;
        }

        private static bool Measures(Experimenter e) => e != null && e.Metrics.Any(m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg);
        private static bool ShownIn(string tab) => SimuLeanWindow.IsShowing(tab);
        private static bool RanOnce => ResultsOutput.Last is ResultSet last && last.Source == "run" && last.Model == SceneManager.GetActiveScene().name;

        // ── the steps ────────────────────────────────────────────────────────

        private static Quaternion lookedFrom;
        private static float lookedSize;
        private static double lookedAt;
        private static bool turned, zoomed;

        private static List<Step> MakeSteps()
        {
            IEnumerable<string> Missing(params (string name, bool there)[] all) => all.Where(a => !a.there).Select(a => a.name);
            void ShowLibrary() => SimuLeanWindow.ShowElements();
            return new List<Step>
            {
                new Step
                {
                    Name = "Your windows",
                    Text = "The SimuLean window holds the library, your models and the results. Keep it in sight beside the scene: drag it by its tab to where you like it, or let Modelling Layout arrange them all.",
                    Parts = () => new[] { ("The SimuLean window is docked, and the scene in sight", SimuLeanWindow.IsDocked && InSight(SceneView.lastActiveSceneView)) },
                    Help = SimuLeanLayout.Apply,
                },
                new Step
                {
                    Name = "Move through the scene",
                    Text = "Everything happens on this floor. The middle button moves it, and F brings what is selected to the centre.",
                    Enter = () => { turned = zoomed = false; lookedAt = EditorApplication.timeSinceStartup + 1.5; },
                    Parts = () =>
                    {
                        var v = SceneView.lastActiveSceneView;
                        // a new model's view goes to its floor by itself: what counts is moved after that
                        if (v != null && EditorApplication.timeSinceStartup < lookedAt) { lookedFrom = v.rotation; lookedSize = v.size; }
                        else if (v != null) { turned |= Quaternion.Angle(v.rotation, lookedFrom) > 8; zoomed |= Mathf.Abs(v.size / Mathf.Max(0.01f, lookedSize) - 1) > 0.1f; }
                        return new[] { ("Turn round: drag with the right button", turned), ("Come closer: the wheel", zoomed) };
                    },
                    Help = () => { var v = SceneView.lastActiveSceneView; if (v != null) v.LookAt(Vector3.zero, Quaternion.Euler(40, -25, 0), 7); turned = zoomed = true; },
                },
                new Step
                {
                    Name = "Where the parts come in",
                    Text = "In the Library (Build), drag the Source into the scene. It makes the parts: one every 5 seconds on average, at random.",
                    Enter = ShowLibrary,
                    Parts = () => new[] { ("A Source", There<UnitySource>()) },
                    Marks = () => Missing(("Source", There<UnitySource>())),
                    Help = () => SimuLeanWindow.PlaceFromLibrary("Source", new Vector3(-4.5f, 0, 0)),
                },
                new Step
                {
                    Name = "Where they wait, are worked and leave",
                    Text = "Drag these three too, one after the other, to the right of the Source. The Queue and the Multi-Server are further down in the Library.",
                    Enter = ShowLibrary,
                    Parts = () => new[] { ("A Queue: they wait here", There<UnityQueue>()), ("A Multi-Server: the machine", There<UnityMultiServer>()), ("A Sink: they leave", There<UnitySink>()) },
                    Marks = () => Missing(("Queue", There<UnityQueue>()), ("Multi-Server", There<UnityMultiServer>()), ("Sink", There<UnitySink>())),
                    Help = () =>
                    {
                        float x = The<UnitySource>() is UnitySource s ? s.transform.position.x : -4.5f, z = The<UnitySource>() is UnitySource t ? t.transform.position.z : 0;
                        if (!There<UnityQueue>()) SimuLeanWindow.PlaceFromLibrary("Queue", new Vector3(x + 3, 0, z));
                        if (!There<UnityMultiServer>()) SimuLeanWindow.PlaceFromLibrary("Multi-Server", new Vector3(x + 6, 0, z));
                        if (!There<UnitySink>()) SimuLeanWindow.PlaceFromLibrary("Sink", new Vector3(x + 9, 0, z));
                    },
                },
                new Step
                {
                    Name = "The way they go",
                    Text = "Press Connect in the bar of the scene (Shift+C) and drag from each one to the next, in the order the parts go. Then leave Connect: while it is on, a click connects instead of selecting.",
                    Parts = () =>
                    {
                        bool first = Joined<UnitySource, UnityQueue>(), second = Joined<UnityQueue, UnityMultiServer>(), third = Joined<UnityMultiServer, UnitySink>();
                        return new[] { ("Source → Queue", first), ("Queue → Multi-Server", second), ("Multi-Server → Sink", third),
                                       ("Leave Connect: press its button again, or Esc", first && second && third && !Connecting) };
                    },
                    Marks = () => new[] { "Connect" },
                    Help = () =>
                    {
                        void Join<TFrom, TTo>() where TFrom : SElement where TTo : SElement
                        {
                            if (!Joined<TFrom, TTo>()) ConnectionModel.OptionsFor(The<TFrom>(), The<TTo>(), false, out _).Find(o => o.Kind == ConnectionKind.Flow)?.Apply();
                        }
                        Join<UnitySource, UnityQueue>(); Join<UnityQueue, UnityMultiServer>(); Join<UnityMultiServer, UnitySink>();
                        if (Connecting) SimuLeanPlaceTool.ReturnFromMode();
                        SceneView.RepaintAll();
                    },
                },
                new Step
                {
                    Name = "How long the machine takes",
                    Text = "It takes 5 seconds and a part comes every 5: it would never catch up. Click the Multi-Server; in the Inspector, unfold Parameters and set Process time to 4.",
                    // its component folded in the Inspector would hide them both
                    Enter = () => { if (The<UnityMultiServer>() is UnityMultiServer m) UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(m, true); },
                    Parts = () => new[] { ("Process time below 5", FasterThanArrivals()) },
                    Marks = () => new[] { "UnityMultiServer.Parameters", "Process time" },
                    Help = () =>
                    {
                        var machine = The<UnityMultiServer>();
                        if (machine == null) return;
                        Undo.RecordObject(machine, "Process time");
                        machine.delayStrategy.strategyType = SimuLean.Unity.RandomProcessType.Constant;
                        machine.delayStrategy.constantValue = 4;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(machine);
                        EditorSceneManager.MarkSceneDirty(machine.gameObject.scene);
                        Selection.activeGameObject = machine.gameObject;
                    },
                },
                new Step
                {
                    Name = "Save it",
                    Text = "Ctrl+S saves the model. It is in the Models tab from now on, with your others.",
                    Parts = () => new[] { ("Saved", SceneManager.GetActiveScene() is Scene s && s.path.Length > 0 && !s.isDirty) },
                    Help = () => EditorSceneManager.SaveScene(SceneManager.GetActiveScene()),
                },
                new Step
                {
                    Name = "Watch it work",
                    Text = "Press Play ▶, at the top of Unity. The parts come at random, so a queue forms although the machine is fast enough. The bar at the bottom sets the speed.",
                    Parts = () =>
                    {
                        bool played = SessionState.GetBool(PlayedKey, false);
                        if (!played && EditorApplication.isPlaying && UnitySimClock.Instance?.clock?.GetSimulationTime() >= PlayFor) SessionState.SetBool(PlayedKey, played = true);
                        return new[] { ($"It has run for {PlayFor} s", played), ("Press Play again to stop it", played && !EditorApplication.isPlayingOrWillChangePlaymode) };
                    },
                    Help = () =>
                    {
                        if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
                        else if (SessionState.GetBool(PlayedKey, false)) EditorApplication.isPlaying = false;
                        else if (UnitySimClock.Instance != null) UnitySimClock.Instance.TimeScale = 10;
                    },
                },
                new Step
                {
                    Name = "The results of a run",
                    Text = "A whole run needs no watching: click the Simulation Clock in the Hierarchy and press Run Headless in the Inspector. Then open the Results tab: how long did the parts stay in the Queue?",
                    Parts = () => new[] { ("A run without watching", RanOnce), ("Its results, in the Results tab", RanOnce && ShownIn("Results")) },
                    Marks = () => RanOnce ? new[] { "Results" } : new[] { "Run Headless" },
                    Help = () =>
                    {
                        if (RanOnce) SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Results"));
                        else HeadlessSceneRun.Start();
                    },
                },
                new Step
                {
                    Name = "A question for an experiment",
                    Text = "Would a second server be worth it? In the Experiments tab press Create Experimenter, and fill these in from its tabs: Parameters, Scenarios and Metrics.",
                    Parts = () =>
                    {
                        var e = The<Experimenter>();
                        return new[] { ("An Experimenter", e != null), ("Parameter: the Multi-Server's Servers", ServersOf(e) != null),
                                       ("Two scenarios: 1 and 2 servers", TriesTwoValues(e)), ("Metric: the Queue's average stay", Measures(e)) };
                    },
                    Marks = () => There<Experimenter>() ? new string[0] : new[] { "Experiments", "Create Experimenter" },
                    Help = SetUpExperiment,
                },
                new Step
                {
                    Name = "The answer",
                    Text = "Press Run All in the Experiments window. Each scenario runs several times with other arrivals. Then open the Results tab and compare the two.",
                    Parts = () =>
                    {
                        var e = The<Experimenter>();
                        bool ran = SessionState.GetBool(RanKey, false);
                        if (!ran && e != null && !e.IsRunning && e.Results.Count > 0) SessionState.SetBool(RanKey, ran = true);
                        return new[] { ("The experiment has run", ran), ("Its results, in the Results tab", ran && ShownIn("Results")) };
                    },
                    Marks = () => SessionState.GetBool(RanKey, false) ? new[] { "Results" } : new string[0],
                    Help = () =>
                    {
                        var e = The<Experimenter>();
                        if (SessionState.GetBool(RanKey, false)) { SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Results")); return; }
                        if (e == null) { SetUpExperiment(); e = The<Experimenter>(); }
                        if (e != null && !e.IsRunning) LayoutExperiments.Run(e);
                    },
                },
            };
        }

        private static void SetUpExperiment()
        {
            var machine = The<UnityMultiServer>();
            var queue = The<UnityQueue>();
            if (machine == null || queue == null) return;
            var e = The<Experimenter>();
            if (e == null) e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            Undo.RecordObject(e, "Experiment");
            if (ServersOf(e) == null || !TriesTwoValues(e))
            {
                e.Parameters.Clear();
                e.Scenarios.Clear();
                e.Parameters.Add(new ParameterSpec { name = "servers", target = ParameterTarget.Element, element = machine, key = "capacity" });
                foreach (string n in new[] { "1", "2" })
                    e.Scenarios.Add(new ExperimentScenario { scenarioName = n == "1" ? "One server" : "Two servers", replications = 10, parameterValues = new List<string> { n } });
            }
            if (!Measures(e)) e.Metrics.Add(new MetricSpec { name = "wait", scope = MetricScope.Element, element = queue, statistic = ResultMetrics.StayAvg });
            EditorUtility.SetDirty(e);
            EditorSceneManager.MarkSceneDirty(e.gameObject.scene);
        }

        // ── following the person ─────────────────────────────────────────────

        private static bool InSight(EditorWindow w) => w != null && w.rootVisualElement?.panel != null;

        private static void Follow()
        {
            if (!Active || EditorApplication.timeSinceStartup < next || EditorApplication.isCompiling) return;
            next = EditorApplication.timeSinceStartup + 0.25;
            if (card == null) card = new TourCard(Help, Skip, Leave);
            Host();
            if (SceneManager.GetActiveScene().path != ScenePath && !EditorApplication.isPlayingOrWillChangePlaymode) { Mark(null); card.Elsewhere(System.IO.Path.GetFileNameWithoutExtension(ScenePath), GoBack); return; }
            int at = At;
            if (at < steps.Count && entered != at) { entered = at; steps[at].Enter?.Invoke(); }
            if (at < steps.Count && steps[at].Done)
            {
                string was = steps[at].Name;
                At = ++at;
                card.Just = was;
                if (at < steps.Count) { entered = at; steps[at].Enter?.Invoke(); }
            }
            Mark(at < steps.Count ? steps[at].Marks?.Invoke() : null);
            if (at < steps.Count) card.Show(steps[at], at + 1, steps.Count); else card.End(Finish);
        }

        private static void Help()
        {
            if (At >= steps.Count) return;
            try { steps[At].Help?.Invoke(); }
            catch (Exception e) when (!(e is ExitGUIException)) { Debug.LogException(e); }
            next = 0;
        }

        private static void Skip() { At++; card.Just = null; next = 0; }

        private static void Finish(string then)
        {
            Leave();
            if (then == "examples") SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Models"));
        }

        private static void GoBack()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null) { Leave(); return; }
            if (SimuLeanWindow.MayLeaveScene()) EditorSceneManager.OpenScene(ScenePath);
        }

        // The card goes where the person looks: the Scene view, the Game view when that one is on top, else the SimuLean window.
        private static void Host()
        {
            EditorWindow host = null;
            bool playing = EditorApplication.isPlaying;
            var game = UnityEngine.Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(w => w.GetType().Name == "GameView" && InSight(w));
            if (playing) host = game;
            if (host == null) host = SceneView.sceneViews.Cast<SceneView>().FirstOrDefault(InSight);
            if (host == null) host = game;
            if (host == null) host = UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().FirstOrDefault(InSight);
            if (host == null || card.parent == host.rootVisualElement) return;
            card.RemoveFromHierarchy();
            host.rootVisualElement.Add(card);
        }

        // ── what the card speaks of ──────────────────────────────────────────

        private static void Mark(IEnumerable<string> what)
        {
            var now = what?.ToList() ?? new List<string>();
            if (marked.SetEquals(now)) return;
            marked.Clear();
            marked.UnionWith(now);
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        internal static bool IsMarked(string what) => marked.Contains(what);

        /// <summary>A frame round a control that the step speaks of; nothing otherwise. Called where the control is drawn.</summary>
        internal static void Frame(Rect r, string what)
        {
            if (marked.Count == 0 || Event.current.type != EventType.Repaint || !marked.Contains(what)) return;
            r = new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2);
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, TourCard.Frame, 2, 4);
        }

        /// <summary>The same for a control of UI Toolkit, which looks by itself whether it is spoken of.</summary>
        internal static void Frame(VisualElement control, string what)
        {
            bool on = false;
            control.schedule.Execute(() =>
            {
                bool now = marked.Contains(what);
                if (now == on) return;
                on = now;
                control.style.borderTopWidth = control.style.borderBottomWidth = control.style.borderLeftWidth = control.style.borderRightWidth = on ? new StyleFloat(2f) : new StyleFloat(StyleKeyword.Null);
                control.style.borderTopColor = control.style.borderBottomColor = control.style.borderLeftColor = control.style.borderRightColor = on ? new StyleColor(TourCard.Frame) : new StyleColor(StyleKeyword.Null);
            }).Every(250);
        }
    }
}
