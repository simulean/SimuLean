using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Experimentation.Editor;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>What the tutorials are written with: what there is in the scene, how a prepared model is laid, and the steps that several of them have.</summary>
    internal static class TourParts
    {
        // what has happened since the step began; it outlives the reload of the scripts that Play brings
        private const string StepKey = "SimuLean.Tour.In", SinceKey = "SimuLean.Tour.Since", PlayedKey = "SimuLean.Tour.Played";

        internal static void Forget()
        {
            foreach (string key in new[] { StepKey, SinceKey, PlayedKey }) SessionState.EraseString(key);
        }

        /// <summary>The step <paramref name="id"/> begins: what was played and run before it does not count for it. Nothing when it had begun.</summary>
        internal static void Began(string id)
        {
            if (SessionState.GetString(StepKey, "") == id) return;
            Forget();
            SessionState.SetString(StepKey, id);
            SessionState.SetString(SinceKey, DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture));
        }

        private static bool SinceItBegan(ResultSet results)
            => !long.TryParse(SessionState.GetString(SinceKey, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) || results.Created.Ticks >= ticks;

        // ── what there is in the scene ───────────────────────────────────────

        internal static T The<T>() where T : Component => UnityCompat.FindAll<T>().OrderBy(c => c.transform.GetSiblingIndex()).FirstOrDefault();
        /// <summary>The object of that name in a prepared model; null when the person has renamed or removed it.</summary>
        internal static T The<T>(string name) where T : Component => UnityCompat.FindAll<T>().FirstOrDefault(c => c.name == name);
        internal static bool There<T>() where T : Component => UnityCompat.FindAny<T>() != null;

        internal static bool Connecting => UnityEditor.EditorTools.ToolManager.activeToolType == typeof(SimuLeanConnectTool);
        internal static bool InSight(EditorWindow w) => w != null && w.rootVisualElement?.panel != null;
        private static bool ShownIn(string tab) => SimuLeanWindow.IsShowing(tab);

        internal static bool Joined(Component from, Component to, ConnectionKind kind = ConnectionKind.Flow)
            => from != null && to != null && ConnectionModel.All().Any(c => c.Kind == kind && (c.From == from && c.To == to || !ConnectionModel.IsDirected(c) && c.From == to && c.To == from));

        /// <summary>Whether something of the first kind sends to something of the second, whichever they are: for what the person places.</summary>
        internal static bool Joined<TFrom, TTo>() where TFrom : SElement where TTo : SElement
            => ConnectionModel.All().Any(c => c.Kind == ConnectionKind.Flow && c.From is TFrom && c.To is TTo);

        internal static void Join<TFrom, TTo>() where TFrom : SElement where TTo : SElement { if (!Joined<TFrom, TTo>()) Join(The<TFrom>(), The<TTo>()); }

        internal static void Join(Component from, Component to, ConnectionKind kind = ConnectionKind.Flow)
        {
            if (from == null || to == null || Joined(from, to, kind)) return;
            ConnectionModel.OptionsFor(from, to, false, out _).Find(o => o.Kind == kind)?.Apply();
            SceneView.RepaintAll();
        }

        internal static void LeaveConnect() { if (Connecting) SimuLeanPlaceTool.ReturnFromMode(); }

        /// <summary>The part that every step made with Connect ends with: while the tool is on, a click connects instead of selecting.</summary>
        internal static (string, bool) ConnectLeft(bool joined) => ("Leave Connect: press its button again, or Esc", joined && !Connecting);

        /// <summary>Whether two texts of a field say the same, whatever the spaces and the kind of quotes.</summary>
        internal static bool Same(string a, string b) => Bare(a) == Bare(b);
        private static string Bare(string s) => (s ?? "").Replace(" ", "").Replace('"', '\'');

        /// <summary>Edits a component as the Inspector does (it can be undone, and the scene has to be saved) and shows it there.</summary>
        internal static void Edit<T>(T component, Action<T> change) where T : Component
        {
            if (component == null) return;
            Undo.RecordObject(component, "Tutorial");
            change(component);
            EditorUtility.SetDirty(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
            Selection.activeGameObject = component.gameObject;
        }

        /// <summary>A component folded in the Inspector would hide what the step speaks of.</summary>
        internal static void Unfold(params Component[] components)
        {
            foreach (var c in components) if (c != null) UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(c, true);
        }

        // ── a prepared model ─────────────────────────────────────────────────

        internal static T Lay<T>(string entry, string name, float x, float z) where T : Component
        {
            var go = SimuLeanWindow.PlaceFromLibrary(entry, new Vector3(x, 0, z));
            go.name = name;
            return go.GetComponent<T>();
        }

        internal static UnitySource LaySource(string name, float x, float z, double every, params string[] labels)
        {
            var source = Lay<UnitySource>("Source", name, x, z);
            source.interArrivalDistribution.strategyType = RandomProcessType.Exponential;
            source.interArrivalDistribution.exponentialRate = 1 / every;
            source.createLabels = labels.ToList();
            return source;
        }

        internal static UnityMultiServer LayMachine(string name, float x, float z, double time)
        {
            var machine = Lay<UnityMultiServer>("Multi-Server", name, x, z);
            machine.delayStrategy.strategyType = RandomProcessType.Constant;
            machine.delayStrategy.constantValue = time;
            return machine;
        }

        /// <summary>A network with no places: they are added with <see cref="LayNode"/>, and its tracks are drawn by the person.</summary>
        internal static UnityTransportNetwork LayNetwork(string name) => Lay<UnityTransportNetwork>("Transport Network", name, 0, 0);

        internal static UnityTransportNode LayNode(UnityTransportNetwork network, string name, float x, float z)
        {
            var go = new GameObject(name);
            go.transform.SetParent(network.transform, false);
            go.transform.position = new Vector3(x, 0.05f, z);   // off the floor, which would hide its tracks
            var node = go.AddComponent<UnityTransportNode>();
            network.nodes.Add(node);
            return node;
        }

        internal static void Chain(params SElement[] line) { for (int i = 1; i < line.Length; i++) Join(line[i - 1], line[i]); }

        internal static void RunFor(double time) { if (The<UnitySimClock>() is UnitySimClock clock) clock.MaxTime = time; }

        // ── the steps that several have ──────────────────────────────────────

        internal static Tour.Step Save(string text) => new Tour.Step
        {
            Name = "Save it",
            Text = text,
            Needs = Tour.Needs.Saving,
            Parts = () => new[] { ("Saved", SceneManager.GetActiveScene() is Scene s && s.path.Length > 0 && !s.isDirty) },
            Help = () => EditorSceneManager.SaveScene(SceneManager.GetActiveScene()),
        };

        /// <summary>Play for <paramref name="time"/> of the model, look at what the card asks, then stop.</summary>
        /// <param name="answer">What there was to see.</param>
        /// <param name="said">How the card says that time, when its figure says little.</param>
        /// <param name="speed">How fast the help makes it go.</param>
        internal static Tour.Step Watch(string name, string text, double time, string answer, string said = null, float speed = 10) => new Tour.Step
        {
            Name = name,
            Text = text,
            Needs = Tour.Needs.Play,
            Look = true,
            Answer = () => answer,
            Parts = () =>
            {
                if (EditorApplication.isPlaying && UnitySimClock.Instance?.clock?.GetSimulationTime() is double now && now > Played) Played = now;
                return new[] { (said ?? $"It has run for {time} {SimuLeanGUI.TimeUnit}", Played >= time), ("Press Play again to stop it", Played >= time && !EditorApplication.isPlayingOrWillChangePlaymode) };
            },
            Help = () =>
            {
                if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
                else if (Played >= time) EditorApplication.isPlaying = false;
                else if (UnitySimClock.Instance != null) UnitySimClock.Instance.TimeScale = speed;
            },
        };

        /// <summary>How far it has been played since the step began, in the time of the model.</summary>
        internal static double Played
        {
            get => double.TryParse(SessionState.GetString(PlayedKey, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ? t : 0;
            set => SessionState.SetString(PlayedKey, value.ToString("R", CultureInfo.InvariantCulture));
        }

        private const string ResultsPart = "Its results, in the Results tab of the SimuLean window";

        // the last results, when they are of the scene that is open
        private static ResultSet LastOf(string source) => ResultsOutput.Last is ResultSet last && last.Source == source && last.Model == SceneManager.GetActiveScene().name ? last : null;

        /// <summary>Whether results are of the model that the tutorial is making now, not of one of the same name that it made another time.</summary>
        internal static bool OfThisModel(ResultSet results) => GuidedTour.Current == null || results.Created >= GuidedTour.Current.Begun;

        /// <summary>Run Headless and a look at its results. With <paramref name="again"/> only a run made since the step began counts.</summary>
        /// <param name="answer">What there was to find in them.</param>
        internal static Tour.Step Run(string name, string text, Func<string> answer, bool again = true)
        {
            bool Ran() => LastOf("run") is ResultSet last && (again ? SinceItBegan(last) : OfThisModel(last));
            return new Tour.Step
            {
                Name = name,
                Text = text,
                Needs = Tour.Needs.Run,
                Look = true,
                Answer = answer,
                Parts = () => { bool ran = Ran(); return new[] { ("A run without watching", ran), (ResultsPart, ran && ShownIn("Results")) }; },
                Marks = () => Ran() ? new[] { "Results" } : new[] { "Run Headless" },
                Pick = () => Ran() ? null : new[] { The<UnitySimClock>() },
                Help = () =>
                {
                    if (Ran()) SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Results"));
                    else HeadlessSceneRun.Start();
                },
            };
        }

        /// <summary>Run the experiment of the scene and look at its results; <paramref name="make"/> makes it when it is not there.</summary>
        /// <param name="answer">What there was to find in them.</param>
        internal static Tour.Step Experiment(string name, string text, Action make, Func<string> answer)
        {
            bool Running() => UnityCompat.FindAll<Experimenter>().Any(e => e.IsRunning);
            bool Ran() => LastOf("experiment") is ResultSet last && SinceItBegan(last) && !Running();
            return new Tour.Step
            {
                Name = name,
                Text = text,
                Needs = Tour.Needs.Experiment,
                Look = true,
                Answer = answer,
                Parts = () => { bool ran = Ran(); return new[] { ("The experiment has run", ran), (ResultsPart, ran && ShownIn("Results")) }; },
                Marks = () => Ran() ? new[] { "Results" } : Running() ? new string[0] : WayTo<Experimenter>(null, "Run All"),
                Help = () =>
                {
                    if (Ran()) { SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Results")); return; }
                    var e = The<Experimenter>();
                    if (e == null) { make(); e = The<Experimenter>(); }
                    if (e != null && !e.IsRunning) LayoutExperiments.Run(e);
                },
            };
        }

        // ── what came out ────────────────────────────────────────────────────

        /// <summary>A statistic of an element, or of a team, in the last run of this model; NaN when there is none.</summary>
        internal static double InRun(string name, string statistic, ResultScope scope = ResultScope.Element)
            => LastOf("run")?.Runs.FirstOrDefault(r => r.Error == null)?.Results?.Find(scope, name) is ResultObject o && o.TryGet(statistic, out double v) ? v : double.NaN;

        /// <summary>A sentence with figures of the last run in it; null, and then the card says nothing, when one is missing.</summary>
        internal static string Say(string sentence, params (string element, string statistic)[] figures)
        {
            var values = figures.Select(f => (f.statistic, x: InRun(f.element, f.statistic))).ToList();
            return values.Any(v => double.IsNaN(v.x)) ? null : string.Format(CultureInfo.InvariantCulture, sentence, values.Select(v => (object)SimuLeanWindow.Written(v.statistic, v.x)).ToArray());
        }

        /// <summary>What each scenario of the last experiment gave in a metric, with its interval: "One server: 6.02 ± 1.4 s · Two servers: 0.4 ± 0.1 s".</summary>
        internal static string Compared(Func<MetricSpec, bool> which, string unit)
        {
            var all = Figures(which, unit);
            return all.Count == 0 ? null : string.Join(" · ", all.Select(f => $"{f.scenario}: {f.figure}"));
        }

        /// <summary>The same for an experiment of one scenario: the figure alone.</summary>
        internal static string Measured(Func<MetricSpec, bool> which, string unit) => Figures(which, unit).FirstOrDefault().figure;

        /// <summary>A sentence with those figures in it; null when one is missing.</summary>
        internal static string With(string sentence, params string[] figures) => figures.Any(f => f == null) ? null : string.Format(CultureInfo.InvariantCulture, sentence, figures);

        /// <summary>The figure of that metric in each scenario of the last experiment: the mean and its interval, as the Results tab writes them.</summary>
        internal static List<(string scenario, string figure)> Figures(Func<MetricSpec, bool> which, string unit)
        {
            var metric = The<Experimenter>()?.Metrics.FirstOrDefault(which);
            if (metric == null || !(LastOf("experiment") is ResultSet set)) return new List<(string, string)>();
            return set.Runs.Where(r => r.Error == null && r.Metrics.TryGetValue(metric.name, out double v) && !double.IsNaN(v)).GroupBy(r => r.Scenario).Select(g =>
            {
                var s = StatSummary.Of(g.Select(r => r.Metrics[metric.name]).ToList(), set.Confidence);
                return (g.Key, $"{SimuLeanWindow.Written(metric.statistic, (s.Mean, s.HalfWidth))} {unit}".TrimEnd());
            }).ToList();
        }

        // ── what has a frame ─────────────────────────────────────────────────

        /// <summary>Of the controls that a step asks to fill in, those that are not done.</summary>
        internal static IEnumerable<string> Left(params (string control, bool done)[] all) => all.Where(a => !a.done).Select(a => a.control).Distinct();

        /// <summary>Of the objects that a step asks to click, those whose part is not done.</summary>
        internal static IEnumerable<Component> Left(params (Component thing, bool done)[] all) => all.Where(a => !a.done).Select(a => a.thing);

        /// <summary>The button Connect: to begin and, once all is joined, to leave it. While lines are being drawn it is not what is missing.</summary>
        internal static IEnumerable<string> ConnectMark(bool joined) => Connecting == joined ? new[] { "Connect" } : new string[0];

        /// <summary>The next control to press on the way to one of the Experiments window: the tab of the SimuLean window, what opens it, its part, its tab, the control.</summary>
        /// <param name="tab">Null when the control is in all of them.</param>
        internal static IEnumerable<string> WayTo<T>(string tab, string control) where T : Component
        {
            string part = typeof(T).Name;
            if (!There<T>()) return FromExperiments("Create " + part);
            if (!(ExperimenterWindow.Showing is (string shownPart, string shownTab))) return FromExperiments("Set up " + part);
            if (shownPart != part) return new[] { ExperimenterWindow.Framed + part };
            if (tab != null && shownTab != tab) return new[] { ExperimenterWindow.Framed + tab };
            return new[] { control };
        }

        /// <summary>The way to some controls of a page of the SimuLean window.</summary>
        internal static IEnumerable<string> InPage(string page, params string[] controls) => controls.Select(c => SimuLeanWindow.WayTo(page, c)).Distinct();

        private static string[] FromExperiments(string control) => new[] { ShownIn("Experiments") ? control : "Experiments" };

        /// <summary>The way to what is missing of an experiment or a search, the tab that is open first; nothing when all is there.</summary>
        internal static IEnumerable<string> WayToTheRest<T>(params (bool done, string tab, string control)[] asked) where T : Component
        {
            var rest = asked.Where(a => !a.done).ToList();
            if (rest.Count == 0) return new string[0];
            string open = ExperimenterWindow.Showing?.tab;
            var (_, tab, control) = rest.Any(a => a.tab == open) ? rest.First(a => a.tab == open) : rest[0];
            return WayTo<T>(tab, control);
        }

        /// <summary>The box or the row that is begun and is none of those asked for, or the button that adds one.</summary>
        internal static string OneMore<T>(string what, IReadOnlyList<T> all, Func<T, bool> asked)
        {
            for (int i = 0; all != null && i < all.Count; i++) if (!asked(all[i])) return $"{what} {i + 1}";
            return "+ " + what;
        }

        /// <summary>The row that nobody misses: without values, or with those of one before it, as + Scenario leaves it. Null when there is none, and then one more is added.</summary>
        internal static ExperimentScenario RowToWrite(Experimenter e)
        {
            if (e == null) return null;
            // a row may have no value yet for the last parameters
            string Values(ExperimentScenario s) => s.LayoutName + "\n" + string.Join("\n", e.Parameters.Select((_, i) => i < s.parameterValues.Count ? s.parameterValues[i]?.Trim() : ""));
            bool Empty(ExperimentScenario s) => s.parameterValues.All(string.IsNullOrWhiteSpace);
            return e.Scenarios.Where((s, i) => Empty(s) || e.Scenarios.Take(i).Any(o => Values(o) == Values(s))).FirstOrDefault();
        }

        /// <summary>That row, or the button that adds one.</summary>
        internal static string NextScenario(Experimenter e) => RowToWrite(e) is ExperimentScenario row ? "Scenario " + (e.Scenarios.IndexOf(row) + 1) : "+ Scenario";

        internal static double RunTimeOf(Experimenter e) => e == null ? 0 : new SerializedObject(e).FindProperty("runTime").doubleValue;
        internal static double WarmUpOf(Experimenter e) => e == null ? 0 : new SerializedObject(e).FindProperty("warmupTime").doubleValue;

        /// <summary>How long each run of the experiment is, and how much of its start does not count.</summary>
        internal static void SetRuns(Experimenter e, double time, double warmUp)
        {
            if (e == null) return;
            var so = new SerializedObject(e);
            so.FindProperty("runTime").doubleValue = time;
            so.FindProperty("warmupTime").doubleValue = warmUp;
            so.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(e.gameObject.scene);
        }

        /// <summary>
        /// The parameters that a step asks for, in the experiment: what is there is left, what is missing is added with its present value in every scenario, and one that
        /// is begun and points elsewhere goes, as it would be one factor more.
        /// </summary>
        internal static void Vary(Experimenter e, params (Func<ParameterSpec, bool> which, ParameterSpec spec, string now)[] all) => Edit(e, x =>
        {
            for (int i = x.Parameters.Count - 1; i >= 0; i--)
            {
                if (all.Any(a => x.Parameters.FindIndex(p => a.which(p)) == i)) continue;
                x.Parameters.RemoveAt(i);
                foreach (var s in x.Scenarios) if (i < s.parameterValues.Count) s.parameterValues.RemoveAt(i);
            }
            foreach (var (which, spec, now) in all)
            {
                if (x.Parameters.Any(p => which(p))) continue;
                foreach (var s in x.Scenarios)
                {
                    while (s.parameterValues.Count < x.Parameters.Count) s.parameterValues.Add("");
                    s.parameterValues.Insert(x.Parameters.Count, now);
                }
                x.Parameters.Add(spec);
            }
        });

        /// <summary>The value that a scenario gives to the parameter that <paramref name="which"/> picks; null without one.</summary>
        internal static string ValueOf(Experimenter e, ExperimentScenario s, Func<ParameterSpec, bool> which)
        {
            int i = e == null ? -1 : e.Parameters.FindIndex(p => which(p));
            return i >= 0 && i < s.parameterValues.Count ? s.parameterValues[i]?.Trim() : null;
        }

        internal const string RunsOfEach = "Runs of each scenario";
        internal static bool RunsEach(Experimenter e, int count) => e != null && e.Scenarios.Count > 0 && e.Scenarios.All(s => s.replications >= count);
    }
}
