using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Experimentation.Editor;
using SimuLean.Optimization;
using SimuLean.Optimization.Evaluator;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Pictures of the editor's interface — each tab of the SimuLean window, the map and experiment windows, the Scene view
    /// and one inspector per type — for some scenes, to compare a change of the interface before and after. It needs an
    /// editor with windows (no <c>-batchmode</c>), opened only for this:
    /// <c>Unity.exe -projectPath &lt;project&gt; -executeMethod SimuLean.Unity.Editor.InterfaceCapture.Run
    /// -scenes "Assets/…/A.unity;Assets/…/B.unity" -out Captures/before</c>, with <c>-only map</c> (or <c>"map;results"</c>) for the pictures whose name has that word, and
    /// (<c>tour</c>: each card of the tutorials over its model, and the inspector that it speaks of; <c>tour-Vehicles</c>, by its id: of one),
    /// <c>-results set.json</c> for the Results tab with an exported set, whose time to draw goes to the log. It saves no scene, puts the window's tab back
    /// and closes that editor, with 0 when every picture was taken.
    /// </summary>
    public static class InterfaceCapture
    {
        private const double Settle = 1.5;   // seconds a window has to lay itself out and load its icons

        private static readonly Queue<Action> steps = new Queue<Action>();
        private static readonly List<string> failures = new List<string>();
        private static string output, only;
        private static double next;
        private static int taken;
        private static string tabBefore;
        private static EditorWindow window;

        public static void Run()
        {
            string scenes = PlayerBuild.Argument("-scenes");
            output = PlayerBuild.Argument("-out");
            only = PlayerBuild.Argument("-only");
            if (Application.isBatchMode || string.IsNullOrEmpty(scenes) || string.IsNullOrEmpty(output))
            {
                Debug.LogError("[SimuLean] InterfaceCapture.Run needs an editor with windows, -scenes <A.unity;B.unity> and -out <folder>.");
                EditorApplication.Exit(1);
                return;
            }
            // the plan lives in memory: a compilation that Unity asks for just after it starts would lose it
            EditorApplication.LockReloadAssemblies();
            // windows that a capture stopped half-way left in the layout
            foreach (var left in UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>()) left.Close();
            foreach (var left in UnityEngine.Resources.FindObjectsOfTypeAll<ModelMapWindow>()) left.Close();
            tabBefore = SimuLeanWindow.LastTab;
            foreach (string scene in scenes.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0)) Plan(scene);
            PlanNotice();
            PlanTours();
            string set = PlayerBuild.Argument("-results");
            if (!string.IsNullOrEmpty(set)) PlanResults(set);
            next = EditorApplication.timeSinceStartup + 5;
            EditorApplication.update += Step;
        }

        private static void Plan(string scene)
        {
            string name = Path.GetFileNameWithoutExtension(scene);
            steps.Enqueue(() => EditorSceneManager.OpenScene(scene));
            foreach (string tab in new[] { "My models", "Tutorials", "Examples", "Library", "Model", "Data", "Fit", "Experiments", "Results", "Settings" })
            {
                Shot(name + "/narrow-" + tab, () =>
                {
                    SimuLeanWindow.LastTab = tab;
                    var w = Floating<SimuLeanWindow>();
                    if (tab == "Fit") w.Fit(Enumerable.Range(1, 60).Select(i => 5 + Math.Sin(i) * 2 + i % 7).ToList(), "sample");
                    return w;
                }, 330, 1100);
                Shot(name + "/window-" + tab, () => { SimuLeanWindow.LastTab = tab; return Floating<SimuLeanWindow>(); }, 480, 900);
            }
            Shot(name + "/window-Examples-search", () => { SimuLeanWindow.LastTab = "Examples"; var w = Floating<SimuLeanWindow>(); w.SearchModels("a"); return w; }, 480, 1300);
            Shot(name + "/map-kinds", () => { var map = Map(true); map.Choose(null); return map; }, 1500, 900);
            Shot(name + "/map-one-kind", () => { var map = Map(true); map.OfOneKind("resources"); return map; }, 1500, 900);
            Shot(name + "/map", () => Map(true), 1500, 900);
            Shot(name + "/map-light", () => Map(true, true), 1500, 900);
            foreach (string extension in new[] { "html", "svg", "png" })
                if (Wanted("map")) steps.Enqueue(() => Try(name + "/export", path =>
                {
                    var model = SceneStudy.ModelOf(null);
                    var report = SimuLean.Logic.ModelLogic.Of(model);
                    var map = ModelMap.Read(report);
                    map.ArrangeByFlow();
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    ModelMapExport.Save(map, null, ModelMapTheme.Light, name.Replace('_', ' '), Path.ChangeExtension(path, extension), new LogicSearch(report, model));
                }));
            Shot(name + "/map-scene", () => Map(false), 1500, 900);
            Shot(name + "/map-search", () => { var map = Map(true); map.Search("item."); map.Next(); return map; }, 1500, 900);
            Shot(name + "/map-sets", () => { var map = Map(true, true); map.Search("item."); map.FilterBy(SearchIn.Writes, "Elements"); return map; }, 1500, 900);
            Shot(name + "/map-near", () => { var map = Map(true); map.Search("item."); map.Next(); map.OnlyNeighbours(); return map; }, 1500, 900);
            // two scenarios that differ in the slots of the first station, short: the tab with something to show and to compare
            if (Wanted("results") || Wanted("map-busy")) steps.Enqueue(() =>
            {
                var station = UnityCompat.FindAll<UnityMultiServer>().OrderBy(s => s.name, StringComparer.Ordinal).FirstOrDefault();
                var study = SceneStudy.Of();
                study.RunTime = Math.Min(study.EffectiveRunTime, 4000);
                study.Replications = 3;
                study.SeriesInterval = study.RunTime / 40;
                study.RecordTimeline = true;
                if (station != null) study.Factor(station.name + ".capacity", station.capacity.ToString(), (station.capacity + 1).ToString());
                var set = study.Run();
                set.Model = name;
                ResultsOutput.Publish(set, ResultsOutput.ProjectRoot);
            });
            foreach (var (file, width) in new[] { ("/results", 520), ("/results-wide", 1100) })
                Shot(name + file, () => { SimuLeanWindow.LastTab = "Results"; var w = Floating<SimuLeanWindow>(); var shown = ResultsOutput.Last.Scenarios; w.Compare(shown.Last().Name, shown[0].Name); return w; }, width, 1000);
            foreach (var (file, width) in new[] { ("/results-time", 1100), ("/results-time-narrow", 520) })
                Shot(name + file, () => { SimuLeanWindow.LastTab = "Results"; var w = Floating<SimuLeanWindow>(); var shown = ResultsOutput.Last.Scenarios;
                                          w.Compare(shown.Last().Name, shown[0].Name); w.ShowOnly(ResultsView.Figures, ResultsView.Series, ResultsView.Objects); return w; }, width, 1100);
            Shot(name + "/results-gantt", () => { SimuLeanWindow.LastTab = "Results"; var w = Floating<SimuLeanWindow>(); var shown = ResultsOutput.Last.Scenarios; w.Compare(shown.Last().Name, shown[0].Name); w.ShowOnly(ResultsView.Timeline); return w; }, 1100, 700);
            Shot(name + "/results-chart", () => { SimuLeanWindow.LastTab = "Results"; var w = Floating<SimuLeanWindow>(); var shown = ResultsOutput.Last.Scenarios;
                                                  w.Compare(shown.Last().Name, shown[0].Name); w.ShowOnly(ResultsView.Charts); w.EditAChart(); return w; }, 700, 1000);
            Shot(name + "/map-busy", () => { var map = Map(true); map.ShowBusy(); return map; }, 1500, 900);
            Shot(name + "/map-follow", () => { var map = Map(true); map.FollowItem(true); map.StepOn(); map.StepOn(); return map; }, 1500, 900);
            Shot(name + "/problems", () => { var problems = Floating<ModelProblemsWindow>(); problems.Refresh(); return problems; }, 560, 600);
            // the scene's experiment, or one made for the picture (the scene is not saved)
            foreach (int tab in new[] { ExperimenterWindow.ParametersTab, ExperimenterWindow.ScenariosTab, ExperimenterWindow.RunsTab })
                Shot($"{name}/experiments-{tab}", () =>
                {
                    var experimenter = UnityCompat.FindAny<Experimenter>();
                    if (experimenter == null) experimenter = SampleExperiment();
                    Selection.activeGameObject = experimenter.gameObject;
                    ExperimenterWindow.StartTab = tab; ExperimenterWindow.StartSelected = tab == ExperimenterWindow.ScenariosTab ? 1 : -1;
                    return Floating<ExperimenterWindow>();
                }, 900, 600);
            if (Wanted("algorithms"))
            {
                steps.Enqueue(() =>
                {
                    var search = SampleSearch();
                    search.CompareWith.Add(new SimulatedAnnealingSettings());
                    search.CompareWith.Add(new BayesianOptimizationSettings());
                    if (search.Algorithm is RandomSearchSettings random) random.samples = 30;
                    search.StartOptimization();
                });
                Shot(name + "/algorithms-objective", () =>
                {
                    Selection.activeGameObject = SampleSearch().gameObject;
                    ExperimenterWindow.StartTab = ExperimenterWindow.ObjectiveTab; ExperimenterWindow.StartWithSearch = true;
                    try { return Floating<ExperimenterWindow>(); }
                    finally { ExperimenterWindow.StartWithSearch = false; }
                }, 900, 900);
                steps.Enqueue(() => waiting = () => SampleSearch().IsRunning);
                Shot(name + "/algorithms-results", () => { SimuLeanWindow.LastTab = "Results"; return Floating<SimuLeanWindow>(); }, 900, 1100);
            }
            // the search of the scene, or one that takes its parameters from the experiment
            if (Wanted("search")) steps.Enqueue(() => SampleSearch().StartOptimization());
            foreach (int tab in new[] { ExperimenterWindow.ParametersTab, ExperimenterWindow.ObjectiveTab, ExperimenterWindow.RunsTab, ExperimenterWindow.ResultsTab })
                Shot($"{name}/search-{tab}", () =>
                {
                    Selection.activeGameObject = SampleSearch().gameObject;
                    ExperimenterWindow.StartTab = tab; ExperimenterWindow.StartWithSearch = true;
                    try { return Floating<ExperimenterWindow>(); }
                    finally { ExperimenterWindow.StartWithSearch = false; }
                }, 900, 600);
            if (Wanted("inspector-optimizer")) steps.Enqueue(() => Try(name + "/inspector-optimizer", path => InspectorCapture.Capture(SampleSearch().gameObject, path, 460, 1000)));
            if (Wanted("inspector-experimenter")) steps.Enqueue(() => Try(name + "/inspector-experimenter", path =>
            {
                var experimenter = UnityCompat.FindAny<Experimenter>();
                InspectorCapture.Capture((experimenter != null ? experimenter : SampleExperiment()).gameObject, path, 460, 1000);
            }));
            Shot(name + "/scene", () =>
            {
                var element = UnityCompat.FindAny<SElement>();
                if (element != null) Selection.activeGameObject = element.gameObject;
                var view = EditorWindow.GetWindow<SceneView>();
                view.FrameSelected();
                return view;
            }, 1100, 700);
            Shot(name + "/scene-connecting", () => { SimuLeanConnectTool.Activate(); return EditorWindow.GetWindow<SceneView>(); }, 1100, 700);
            Shot(name + "/table", () => { var like = ElementTypes.Groups(UnityCompat.FindAll<SElement>().Select(e => e.gameObject)).First();
                                          var w = ScriptableObject.CreateInstance<ElementTableWindow>(); w.Show(); w.Show(like); return w; }, 1000, 420);
            if (Wanted("inspector")) steps.Enqueue(() =>
            {
                var like = ElementTypes.Groups(UnityCompat.FindAll<SElement>().Select(e => e.gameObject)).First();
                Try(name + "/inspector-several", path => InspectorCapture.Capture(like.Cast<Component>().ToArray(), path, 460, 1000));
            });
            if (Wanted("inspector")) steps.Enqueue(() =>
            {
                var parts = UnityCompat.FindAll<SElement>().Cast<Component>().Concat(UnityCompat.FindAll<UnityResourceTeam>())
                    .GroupBy(c => c.GetType()).Select(g => g.OrderBy(c => c.name, StringComparer.Ordinal).First())
                    .OrderBy(c => c.GetType().Name, StringComparer.Ordinal);
                foreach (var c in parts)
                    Try(name + "/inspector-" + c.GetType().Name, path => InspectorCapture.Capture(c.gameObject, path, 460, 1000));
            });
        }

        // the Results tab with an exported set: a picture of its top and one further down, and how long the window takes to draw itself
        private static void PlanResults(string file)
        {
            foreach (var (picture, width, down) in new[] { ("/top", 520, 0f), ("/wide", 1100, 0f), ("/down", 520, 900f) })
            {
                string name = "results-" + Path.GetFileNameWithoutExtension(file) + picture;
                Shot(name, () => { SimuLeanWindow.LastTab = "Results"; var w = Floating<SimuLeanWindow>(); w.ShowFile(file, down); return w; }, width, 1000, w =>
                {
                    const int Times = 10;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < Times; i++) InspectorCapture.Redraw(w);
                    if (picture == "/top") File.WriteAllText(Path.Combine(output, name + ".html"), ((SimuLeanWindow)w).ReportPage());
                    Debug.Log($"[SimuLean] InterfaceCapture: {name} draws itself in {watch.Elapsed.TotalMilliseconds / Times:0.0} ms");
                });
            }
        }

        private static void PlanNotice()
        {
            Shot("notice/window", () => { SimuLeanWindow.LastTab = "My models"; var w = Floating<SimuLeanWindow>(); Notice.Show(w, "Copied 12 lines"); return w; }, 520, 500);
        }

        // each tour followed by its own help: before a step is done, its card over the scene, and what it asks to click on in the inspector
        private static void PlanTours()
        {
            // the list with one done and one half-way, whatever the person at this machine has followed
            string prefs = Tour.Prefs;
            foreach (var (tab, width) in new[] { ("Tutorials", 560), ("Tutorials", 330), ("Model", 480) })
                Shot($"tour-list-{tab}-{width}", () =>
                {
                    Tour.Prefs = "SimuLean.TourPicture.";
                    GuidedTour.All[0].Finished = true;
                    GuidedTour.All[1].At = 3;
                    GuidedTour.All[1].ScenePath = SimuLeanTestRunner.NeutralScene;
                    EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    SimuLeanWindow.LastTab = tab;
                    return Floating<SimuLeanWindow>();
                }, width, 1100, _ => { foreach (var tour in GuidedTour.All) tour.Forget(); Tour.Prefs = prefs; });
            // the row that a step asks to click on, and the card where there is little room
            Shot("tour-row", () =>
            {
                SimuLeanSceneSetup.SetUpScene(EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single));
                var clock = UnityCompat.FindAny<UnitySimClock>().gameObject;
                GuidedTour.Mark(new[] { GuidedTour.RowOf(clock) });
                var rows = Floating<global::Unity.Hierarchy.Editor.HierarchyWindow>();
                rows.Focus();
                EditorGUIUtility.PingObject(clock);   // opens its group, as a step does
                return rows;
            }, 360, 400, _ => GuidedTour.Mark(null));
            foreach (bool past in new[] { false, true })
                Shot("tour-card-narrow-" + (past ? "past" : "next"), () =>
                {
                    Tour.Prefs = "SimuLean.TourPicture.";
                    var tour = GuidedTour.All[0];
                    int at = Array.FindIndex(tour.Steps, s => s.Needs == Tour.Needs.Run);
                    tour.At = past ? at + 1 : at;
                    var w = Floating<SimuLeanWindow>();
                    var small = new TourCard(() => { }, () => { }, () => { }) { Next = () => { }, Back = () => { }, Forward = () => { }, Return = () => { } };
                    if (past) small.Past(tour, at); else small.Show(tour, at);
                    w.rootVisualElement.Add(small);
                    return w;
                }, 330, 600, _ => { foreach (var tour in GuidedTour.All) tour.Forget(); Tour.Prefs = prefs; });
            const string Models = "Assets/__TourPictures__";
            PlanModelsPages(Models);
            // what a tutorial saves beside its model goes to a folder of the pictures
            steps.Enqueue(() => SimuLeanModels.ModelsFolderOverride = Models);
            foreach (var each in GuidedTour.All)
            {
                var tour = each;
                if (!Wanted($"tour-{tour.Id}/")) continue;
                TourCard card = null;
                Tour.Step present = null;
                Action<SceneView> names = _ => { if (tour.Lay != null) GuidedTour.DrawNames(); if (Event.current.type == EventType.Repaint) present?.Draw?.Invoke(); };
                steps.Enqueue(() =>
                {
                    SimuLeanSceneSetup.SetUpScene(EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single));
                    GuidedTour.LayBase(tour);
                    SimuLeanModels.EnsureFolder(Models);
                    EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), $"{Models}/{tour.Model ?? tour.Id}.unity");   // as the model of a person is: layouts are kept beside it
                    SceneView.duringSceneGui += names;
                });
                for (int i = 0; i <= tour.Steps.Length + 1; i++)   // the last one is the card over the finished model
                {
                    int at = i;
                    string name = $"tour-{tour.Id}/{at + 1:00}";
                    Shot(name, () =>
                    {
                        var view = EditorWindow.GetWindow<SceneView>();
                        present = at < tour.Steps.Length ? tour.Steps[at] : null;
                        if (present != null && present.InLayout) LayoutsTour.LookDown(view); else GuidedTour.LookAtBase(view);
                        card = new TourCard(() => { }, () => { }, () => { });
                        if (at < tour.Steps.Length) { GuidedTour.Mark(GuidedTour.MarksOf(tour.Steps[at])); card.Show(tour, at); } else if (at == tour.Steps.Length) card.End(tour, _ => { }); else card.Finished(tour, () => { }, () => { });
                        view.rootVisualElement.Add(card);
                        return view;
                    }, 0, 0, _ => card.RemoveFromHierarchy());
                    // what is done in a layout, without the card, and where its buttons are
                    if (at < tour.Steps.Length && tour.Steps[at].InLayout) Shot(name + "-above", () => EditorWindow.GetWindow<SceneView>(), 0, 0);
                    if (at < tour.Steps.Length && tour.Steps[at].Enter == SimuLeanWindow.ShowLayouts)
                        Shot(name + "-window", () => { SimuLeanWindow.LastTab = "Model"; var w = Floating<SimuLeanWindow>(); SimuLeanWindow.ShowLayouts(); GuidedTour.Mark(GuidedTour.MarksOf(tour.Steps[at])); return w; }, 480, 500);
                    // once it has been played, and as it is read later
                    if (at < tour.Steps.Length && tour.Steps[at].Needs == Tour.Needs.Play)
                        foreach (string later in new[] { "-seen", "-past" })
                            Shot(name + later, () =>
                            {
                                var view = EditorWindow.GetWindow<SceneView>();
                                Tour.Prefs = "SimuLean.TourPicture.";   // the progress of the person at this machine stays as it is
                                TourParts.Began(tour.Id + "." + at);
                                TourParts.Played = 1000;
                                GuidedTour.Mark(null);
                                card = new TourCard(() => { }, () => { }, () => { }) { Next = () => { }, Back = () => { }, Forward = () => { }, Return = () => { } };
                                if (later == "-seen") card.Show(tour, at); else { tour.At = at + 1; tour.Keep(at, tour.Steps[at].Answer?.Invoke()); card.Past(tour, at); }
                                view.rootVisualElement.Add(card);
                                return view;
                            }, 0, 0, _ => { card.RemoveFromHierarchy(); tour.Forget(); Tour.Prefs = prefs; TourParts.Forget(); });
                    if (at >= tour.Steps.Length) continue;
                    steps.Enqueue(() =>
                    {
                        if (tour.Steps[at].Needs != Tour.Needs.Nothing) return;
                        tour.Steps[at].Help();
                        if (Selection.activeGameObject != null) Try(name + "-inspector", path => InspectorCapture.Capture(Selection.activeGameObject, path, 460, 1000));
                        GuidedTour.Mark(null);
                    });
                }
                steps.Enqueue(() => SceneView.duringSceneGui -= names);
            }
            steps.Enqueue(() => { SimuLeanModels.ModelsFolderOverride = null; AssetDatabase.DeleteAsset(Models); });
        }

        // the three pages of the Models tab, for a person with a model of their own, a copy of an example and one of a tutorial
        private static void PlanModelsPages(string folder)
        {
            if (!Wanted("models-pages")) return;
            // as it opens for who has no model and has followed nothing
            string prefs = Tour.Prefs;
            steps.Enqueue(() => { SimuLeanModels.ModelsFolderOverride = folder; EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single); });
            Shot("models-pages/first", () => { Tour.Prefs = "SimuLean.TourPicture."; SimuLeanWindow.LastTab = ""; return Floating<SimuLeanWindow>(); }, 560, 700, _ => Tour.Prefs = prefs);
            SimuLeanModels.Model copy = null;
            steps.Enqueue(() =>
            {
                SimuLeanModels.ModelsFolderOverride = folder;
                SimuLeanModels.Create("Lists", description: "Made in the tutorial Lists.", tutorial: "Lists");
                SimuLeanModels.Create("Workshop", description: "Three machines and a team that looks after them.");
                copy = SimuLeanModels.CopyExample(SimuLeanModels.Examples().First(e => e.Category == "Packs").ScenePath);
                EditorPrefs.SetBool("SimuLean.Fold.Models.FromTutorials", true);
            });
            foreach (int width in new[] { 560, 330 })
            {
                foreach (string page in new[] { "My models", "Tutorials", "Examples" })
                    Shot($"models-pages/{page}-{width}", () => { SimuLeanWindow.LastTab = page; return Floating<SimuLeanWindow>(); }, width, 1000);
                Shot($"models-pages/Examples-opened-{width}", () => { SimuLeanWindow.LastTab = "Examples"; var w = Floating<SimuLeanWindow>(); w.SayCopyOpened(copy); return w; }, width, 700);
                Shot($"models-pages/My models-exported-{width}", () =>
                {
                    SimuLeanWindow.LastTab = "My models";
                    var w = Floating<SimuLeanWindow>();
                    string file = Path.Combine(Path.GetTempPath(), "Workshop." + ModelFile.Extension);
                    w.Tell(SimuLeanWindow.ExportedText(ModelFile.Export(SimuLeanModels.Get("Workshop"), file), file), file);
                    return w;
                }, width, 700);
                Shot($"models-pages/My models-arrived-{width}", () =>
                {
                    SimuLeanWindow.LastTab = "My models";
                    var w = Floating<SimuLeanWindow>();
                    using (var incoming = ModelFile.Read(Path.Combine(Path.GetTempPath(), "Workshop." + ModelFile.Extension)))
                    {
                        w.Tell(SimuLeanWindow.ArrivedText(incoming, ModelFile.Bring(incoming, open: false)));
                    }
                    File.Delete(Path.Combine(Path.GetTempPath(), "Workshop." + ModelFile.Extension));
                    return w;
                }, width, 700);
                Shot($"models-pages/Examples-search-{width}", () => { SimuLeanWindow.LastTab = "Examples"; var w = Floating<SimuLeanWindow>(); w.SearchModels("shop"); return w; }, width, 700);
            }
            steps.Enqueue(() => { EditorPrefs.DeleteKey("SimuLean.Fold.Models.FromTutorials"); EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single); SimuLeanModels.ModelsFolderOverride = null; AssetDatabase.DeleteAsset(folder); });
        }

        private static Experimenter SampleExperiment()
        {
            var experimenter = new GameObject("Experiment").AddComponent<Experimenter>();
            foreach (var station in UnityCompat.FindAll<UnityMultiServer>().OrderBy(s => s.name, StringComparer.Ordinal).Take(3))
                experimenter.Parameters.Add(new ParameterSpec { name = station.name + " slots", target = ParameterTarget.Element, element = station, key = "capacity" });
            for (int i = 0; i < 4; i++)
                experimenter.Scenarios.Add(new ExperimentScenario { scenarioName = i == 0 ? "Base" : "Option " + i,
                                                                    parameterValues = experimenter.Parameters.Select((p, k) => k == i - 1 ? "2" : "1").ToList() });
            return experimenter;
        }

        private static Optimizer SampleSearch()
        {
            var search = UnityCompat.FindAny<Optimizer>();
            if (search != null) return search;
            var experimenter = UnityCompat.FindAny<Experimenter>();
            search = new GameObject("Search").AddComponent<Optimizer>();
            ExperimenterWindow.TakeFrom(experimenter != null ? experimenter : SampleExperiment(), search);
            var sink = UnityCompat.FindAny<UnitySink>();
            if (sink != null && search.Metrics.Count == 0)
                search.Metrics.Add(new MetricSpec { name = "throughput", scope = MetricScope.Element, element = sink, statistic = "input" });
            var so = new SerializedObject(search);
            so.FindProperty("fitness").stringValue = search.Metrics.Count > 0 ? SimuLean.Optimization.StudyOptions.NameOf(search.Metrics[0].name) : "";
            so.ApplyModifiedProperties();
            search.Algorithm = new RandomSearchSettings { samples = 12 };
            return search;
        }

        // the map placed one way, with the user's own choice of it left as it was
        private static ModelMapWindow Map(bool flow, bool light = false)
        {
            bool was = ModelMapWindow.ByFlow, wasLight = ModelMapWindow.LightColours;
            ModelMapWindow.ByFlow = flow;
            ModelMapWindow.LightColours = light;
            try { return Floating<ModelMapWindow>(); }
            finally { ModelMapWindow.ByFlow = was; ModelMapWindow.LightColours = wasLight; }
        }

        private static bool Wanted(string file) => string.IsNullOrEmpty(only) || only.Split(';').Any(o => file.IndexOf(o, StringComparison.OrdinalIgnoreCase) >= 0);

        // a window of its own, always the same size, whatever the user's layout has docked
        private static T Floating<T>() where T : EditorWindow
        {
            var w = ScriptableObject.CreateInstance<T>();
            w.Show();
            return w;
        }

        // A window opened and sized in one step and photographed in the next, once it has drawn itself, then closed (not the
        // Scene view, which is the layout's).
        private static void Shot(string file, Func<EditorWindow> open, float width, float height, Action<EditorWindow> also = null)
        {
            if (!Wanted(file)) return;
            steps.Enqueue(() =>
            {
                window = null;
                Try(file, _ =>
                {
                    window = open();
                    if (window == null) return;
                    if (!(window is SceneView)) window.position = new Rect(40, 60, width, height);
                    window.Focus();
                    window.Repaint();
                }, picture: false);
            });
            steps.Enqueue(() =>
            {
                if (window == null) return;
                Try(file, path => InspectorCapture.Grab(window, path));
                also?.Invoke(window);
                if (!(window is SceneView)) window.Close();
            });
        }

        private static void Try(string file, Action<string> action, bool picture = true)
        {
            try
            {
                action(Path.Combine(output, file + ".png"));
                if (picture) taken++;
            }
            catch (Exception e)
            {
                failures.Add(file + ": " + e.Message);
                Debug.LogException(e);
            }
        }

        // while it is true, the next step waits
        private static Func<bool> waiting;

        private static void Step()
        {
            // not isCompiling: with the reload locked, a compilation asked for after the start never ends
            if (EditorApplication.timeSinceStartup < next || EditorApplication.isUpdating) return;
            if (waiting != null) { if (waiting()) return; waiting = null; }
            if (steps.Count > 0)
            {
                try { steps.Dequeue()(); }
                catch (Exception e) { failures.Add(e.Message); Debug.LogException(e); }
                next = EditorApplication.timeSinceStartup + Settle;
                return;
            }
            EditorApplication.update -= Step;
            SimuLeanWindow.LastTab = tabBefore;
            Debug.Log($"[SimuLean] InterfaceCapture: {taken} picture(s) in {output}, {failures.Count} failure(s)" + string.Concat(failures.Select(f => "\n  " + f)));
            EditorApplication.Exit(failures.Count == 0 ? 0 : 1);
        }
    }
}
