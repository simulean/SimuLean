using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using SimuLean.Unity;
using SimuLean.Serialization;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Experimentation.Core;
using Debug = UnityEngine.Debug;

namespace SimuLean.Experimentation.Controller
{
    /// <summary>
    /// Scenarios × replications of the scene's model. Parameters and metrics are the same <see cref="ParameterSpec"/> /
    /// <see cref="MetricSpec"/> as the Optimizer's; each scenario gives one value per parameter.
    /// <list type="bullet">
    /// <item><b>Headless</b> (default): the scene is extracted once and every run (scenario, replication) is a
    /// <see cref="SimulationObjective.Run"/> in the background, in Edit or Play mode; replication r uses the seed
    /// base + r − 1 in every scenario (common random numbers).</item>
    /// <item><b>In the scene</b> (Play mode): the <see cref="UnitySimClock"/> runs each scenario once, visibly — the
    /// scenario's values are applied to the extracted config before the build (<see cref="UnitySimClock.ConfigureModel"/>),
    /// the metrics are read from the run's model at its end.</item>
    /// </list>
    /// A scenario may run another layout of the model (<see cref="ExperimentScenario.layout"/>): its values are applied to
    /// that layout. The models of the layouts are given by who starts the experiment, since only the editor can make them.
    /// </summary>
    [AddComponentMenu("SimuLean/Experimenter")]
    [SimuLean.Unity.SimuLeanTool(SimuLean.Unity.SimuLeanToolCategories.Experiments, "Experimenter", Description = "Scenarios x replications, headless or in the scene")]
    public class Experimenter : MonoBehaviour, IExperimenter
    {
        [Tooltip("Root of the model (empty = the whole scene).")]
        [SerializeField] private GameObject modelRoot;

        [Tooltip("The parameters the scenarios set (element keys, team members / speed).")]
        [SerializeField] private List<ParameterSpec> parameters = new List<ParameterSpec>();

        [Tooltip("The values observed after each run.")]
        [SerializeField] private List<MetricSpec> metrics = new List<MetricSpec>();

        [Tooltip("One row per scenario: a value per parameter, in order.")]
        [SerializeField] private List<ExperimentScenario> scenarios = new List<ExperimentScenario>();

        [Tooltip("Simulated time of each run (0 = the Simulation Clock's max time).")]
        [SerializeField] private double runTime = 0;
        [Tooltip("Warm-up (simulated time): statistics restart then, so results cover the steady state. 0 = the clock's.")]
        [SerializeField] private double warmupTime = 0;

        [Tooltip("On: background runs (Edit or Play mode). Off: every scenario × replication runs in the scene, one after another (Play mode).")]
        [SerializeField] private bool headlessMode = true;
        [Tooltip("Runs at once (headless; 0 = half the logical processors, 1 to 16; 1 = one after another).")]
        [Min(0)] [SerializeField] private int threads = 0;
        [Tooltip("Seed of replication 1 (replication r: seed + r − 1, the same in every scenario). 0 = a new seed each time.")]
        [SerializeField] private int randomSeed = 1;

        [Tooltip("Formats the results are exported to when the experiment completes (the results folder of the project settings; SQLite: the project database). Nothing = no file (the SimuLean window's Results tab still shows them).")]
        [SerializeField] private ResultFormats exportFormats = ResultFormats.None;   // the Results tab shows them; a file on request
        [Tooltip("Record every statistic of each run (elements, resources, teams, lists…) — the model sheets of the report.")]
        [SerializeField] private bool exportElementStats = true;
        [Tooltip("Interval of the time series recorded in each headless run (content, throughput, states per interval). 0 = none.")]
        [Min(0)] [SerializeField] private double seriesInterval = 0;
        [Tooltip("Keep every state interval of elements and resources (the Gantt charts). Off by default: the results grow with every state change.")]
        [SerializeField] private bool recordTimeline = false;

        [Tooltip("Scenarios this experiment may have (0 = the project's limit, by default 10,000): a larger one is refused before it runs. Raise it on purpose.")]
        [Min(0)] [SerializeField] private long maxScenarios = 0;
        [Tooltip("Runs (scenarios x replications) this experiment may make (0 = the project's limit, by default 100,000). Raise it on purpose.")]
        [Min(0)] [SerializeField] private long maxRuns = 0;

        // progress and results: in memory only (the report keeps them) — never saved with the scene
        [NonSerialized] private string status = "Ready";
        [NonSerialized] private int completedRuns;
        [NonSerialized] private int totalRuns;

        private volatile bool running;
        private CancellationTokenSource cancellation;
        private readonly List<ResultRun> results = new List<ResultRun>();
        private string projectRoot;
        private DateTime started;
        private List<(ExperimentScenario scenario, int rep)> sceneRuns;
        private int sceneRun, sceneBaseSeed;
        private SeedMode savedSeedMode;
        private int savedSeed;
        private bool savedRecordTimeline;

        public bool IsRunning => running;
        public string Status => status;
        /// <summary>The share of the runs done, 0 to 1 (0 while they are being prepared).</summary>
        public float Progress => totalRuns > 0 ? Mathf.Clamp01((float)(sceneRuns != null && !headlessMode ? sceneRun : completedRuns) / totalRuns) : 0f;
        public List<ParameterSpec> Parameters => parameters;
        public List<MetricSpec> Metrics => metrics;
        public List<ExperimentScenario> Scenarios => scenarios;
        /// <summary>Root of the model (null = the whole scene).</summary>
        public GameObject ModelRoot => modelRoot;
        /// <summary>The layouts its scenarios run, the base (<see cref="Study.BaseLayout"/>) among them or not.</summary>
        public IReadOnlyList<string> LayoutsRun => Runs.Select(s => s.LayoutName).Distinct().ToList();
        private bool OtherLayouts => LayoutsRun.Any(l => l != Study.BaseLayout);
        /// <summary>The runs of the last experiment (scenario, replication, seed, metrics, statistics).</summary>
        public IReadOnlyList<ResultRun> Results => results;
        /// <summary>Formats exported at the end (<see cref="ResultFormats.None"/> = no export).</summary>
        public ResultFormats ExportFormats { get => exportFormats; set => exportFormats = value; }

        /// <summary>Checks the set-up (builds the parameters and every scenario's values without running); null when valid,
        /// else the problem.</summary>
        public string Validate() => Validate(null);

        /// <param name="layouts">The model of each layout the scenarios run (<see cref="LayoutsRun"/>; the base's is not needed).</param>
        /// <param name="notes">Gets what is worth knowing of a valid set-up: values that do not apply in a layout or with a distribution, or undo the layout.</param>
        public string Validate(IReadOnlyDictionary<string, SimulationConfig> layouts, List<string> notes = null)
        {
            try
            {
                var study = BuildStudy(SceneExtractor.ExtractForRun(modelRoot).Config, layouts);
                string problem = study.Validate();
                if (problem == null && notes != null) notes.AddRange(NotesOf(study));
                return problem;
            }
            catch (Exception e) { return e.Message; }
        }

        private static IEnumerable<string> NotesOf(Study study)
        {
            foreach (var s in study.Scenarios)
                for (int i = 0; i < s.Values.Count; i++)
                    if (study.WhyNotApplicable(s, i) is string why) yield return $"Scenario '{s.Name}': {why}, so the value is not used.";
            foreach (string line in study.ScenariosAlike()) yield return line;
            foreach (string line in study.LayoutValuesTakenBack()) yield return line;
            if (study.WarmupNotReached(out _) is string warmup) yield return warmup;
        }

        /// <summary>The experiment as a <see cref="Study"/> over its model (the scene extracted now, under the model root):
        /// what the MCP's runs use with <c>experimenter</c>.</summary>
        public Study PrepareStudy(IReadOnlyDictionary<string, SimulationConfig> layouts = null) => BuildStudy(SceneExtractor.ExtractForRun(modelRoot).Config, layouts);

        /// <summary>The model run once per layout of <paramref name="names"/>, a scenario each with the layout's name, with this
        /// experiment's metrics and run settings (its scenarios and their values take no part).</summary>
        public Study LayoutStudy(IReadOnlyList<string> names, IReadOnlyDictionary<string, SimulationConfig> layouts)
        {
            var study = NewStudy(SceneExtractor.ExtractForRun(modelRoot).Config, names, layouts);
            study.Factor(Study.LayoutFactor, names.ToArray());
            foreach (string name in names) study.Scenario(name, name);
            study.Metrics.AddRange(metrics.Select(m => m.ToModelMetric()));
            return study;
        }

        /// <summary>
        /// The experiment as a <see cref="Study"/> over <paramref name="config"/>: this component's parameters
        /// (the range of a number = the scenarios' values), scenarios with their replications, metrics and settings. The
        /// headless runs go through it; scripts and the MCP can build one the same way (or add factors to it).
        /// </summary>
        /// <param name="layouts">The model of each layout the scenarios run; refused without one of them.</param>
        public Study BuildStudy(SimulationConfig config, IReadOnlyDictionary<string, SimulationConfig> layouts = null)
        {
            if (scenarios.Count == 0 && parameters.Count > 0) throw new InvalidOperationException("Add at least one scenario.");
            foreach (var s in scenarios)
                if (s.parameterValues.Count != parameters.Count)
                    throw new InvalidOperationException($"Scenario '{s.scenarioName}': {s.parameterValues.Count} values for {parameters.Count} parameters.");
            bool laid = OtherLayouts;
            var study = NewStudy(config, LayoutsRun, layouts);
            if (laid) study.Factor(Study.LayoutFactor, LayoutsRun.ToArray());
            for (int i = 0; i < parameters.Count; i++)
            {
                // a text setting: a choice among the scenarios' texts (a row takes the text to try)
                int k = i;
                // (so is the type of a distribution when a row makes it a formula: the catalog's choice has the numeric ones)
                if (parameters[i].IsText(config) || parameters[i].IsDistributionType(config) && Runs.Any(s => (s.parameterValues[k] ?? "").Trim() == "Expression"))
                {
                    study.Factor(parameters[i].ToTextParameter(config, Runs.Select(s => s.parameterValues.Count > k ? s.parameterValues[k] ?? "" : "")));
                    continue;
                }
                string sample = Runs.Select(s => s.parameterValues[k]).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                var p = parameters[i].ToModelParameter(config, parameters, sample);
                var kind = p.Variable.Kind;
                if (kind == VariableKind.Integer || kind == VariableKind.Real)
                {
                    var (lo, hi) = ScenarioRange(i);
                    p = parameters[i].ToModelParameter(config, lo, hi, parameters, sample);
                }
                study.Factor(p);
            }
            foreach (var s in Runs)
            {
                // a value whose object the scenario's layout does not have, or that its distribution does not use, is not given there
                IEnumerable<string> values = laid ? new[] { s.LayoutName }.Concat(s.parameterValues) : s.parameterValues;
                study.Scenario(s.scenarioName, Math.Max(1, s.replications), study.WhereTheyApply(values));
            }
            study.Metrics.AddRange(metrics.Select(m => m.ToModelMetric()));
            return study;
        }

        // the study with the experiment's settings and the models of its layouts; no factor, scenario or metric yet
        private Study NewStudy(SimulationConfig config, IEnumerable<string> names, IReadOnlyDictionary<string, SimulationConfig> layouts)
        {
            var study = new Study(config)
            {
                Name = $"Experiment_{gameObject.name}_{DateTime.Now:yyyyMMdd_HHmmss}",   // a study may be prepared without starting a batch here
                RunTime = runTime > 0 ? runTime : config.MaxSimulationTime,
                BaseSeed = randomSeed != 0 ? randomSeed : Environment.TickCount,
                SeriesInterval = seriesInterval, RecordTimeline = recordTimeline, Threads = threads, RecordStatistics = exportElementStats,
                TableLoader = path => TableFiles.Read(path),   // Excel too (Unity reader)
                ModelRoot = SceneStudy.RootPath(modelRoot),
            }.AsLayout(OpenLayout.NameIn(gameObject.scene));
            foreach (string name in names.Where(n => n != Study.BaseLayout))
            {
                if (layouts == null || !layouts.TryGetValue(name, out var model))
                    throw new InvalidOperationException($"The scenarios run other layouts of the model ('{name}'), which are made in the editor: with Headless Mode on and " +
                                                        "outside Play, start the experiment from its inspector, the SimuLean window or simulean_run_start.");
                study.Layout(name, model);
            }
            // after the layouts, which are compared as extracted; they take it too
            if (warmupTime > 0) { config.WarmupTime = warmupTime; study.WithWarmup(warmupTime); }
            // its size limits (its own, else the project's): every run path checks them before enumerating (Study.EnsureSize)
            var project = SimuLeanProjectSettings.Load();
            study.MaxScenarios = maxScenarios > 0 ? maxScenarios : project.maxStudyScenarios;
            study.MaxRuns = maxRuns > 0 ? maxRuns : project.maxStudyRuns;
            return study;
        }

        /// <summary>Lowest and highest number among the scenarios' values of parameter <paramref name="i"/> (every value of
        /// a vector).</summary>
        private (double lo, double hi) ScenarioRange(int i)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var s in Runs)
                foreach (string part in (s.parameterValues[i] ?? "").Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!double.TryParse(part.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
                        throw new InvalidOperationException($"Scenario '{s.scenarioName}', parameter '{parameters[i].Label}': '{part.Trim()}' is not a number.");
                    lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                }
            return lo <= hi ? (lo, hi) : (0, 0);
        }

        // the one scenario that is being started, or -1: only while its study is built, so that nothing else is made of one
        [NonSerialized] private int only = -1;
        private int sceneOnly = -1;   // that of the runs in the scene, whose study is built again at each

        private List<ExperimentScenario> Runs => only >= 0 && only < scenarios.Count ? new List<ExperimentScenario> { scenarios[only] } : scenarios.Count > 0 ? scenarios
            : new List<ExperimentScenario> { new ExperimentScenario { scenarioName = OpenLayout.NameIn(gameObject.scene) ?? "Baseline" } };

        // The metadata of the last headless study (null in the scene mode).
        private List<KeyValuePair<string, string>> studyMetadata;
        // Its scenarios as they ran, when they ran layouts or a value has no use in one (else they are read from the set-up).
        private List<ResultScenario> laidScenarios;
        // As they were when the experiment began: the set-up may be edited since.
        private List<ResultScenario> ranScenarios;

        private List<ResultScenario> ScenariosNow()
        {
            var now = new List<ResultScenario>();
            foreach (var s in Runs)
            {
                var scenario = new ResultScenario { Name = s.scenarioName };
                for (int i = 0; i < parameters.Count; i++)
                    scenario.Parameters.Add(new KeyValuePair<string, string>(parameters[i].Label, i < s.parameterValues.Count ? s.parameterValues[i] : ""));
                now.Add(scenario);
            }
            return now;
        }

        public void StartExperiments() => StartExperiments(null);

        /// <param name="layouts">The model of each layout the scenarios run.</param>
        /// <param name="scenario">The place of the only scenario to run, or -1 for all of them.</param>
        public void StartExperiments(IReadOnlyDictionary<string, SimulationConfig> layouts, int scenario = -1)
        {
            if (running) return;
            only = sceneOnly = scenario;
            try { StartRuns(layouts); }
            finally { only = -1; }
        }

        private void StartRuns(IReadOnlyDictionary<string, SimulationConfig> layouts)
        {
            studyMetadata = null;
            laidScenarios = null;
            ranScenarios = ScenariosNow();
            projectRoot = ResultsOutput.ProjectRoot;
            results.Clear();
            completedRuns = 0;
            started = DateTime.Now;
            if (headlessMode) RunHeadless(layouts);
            else RunInScene();
        }

        // Leaving Play mode, disabling or deleting the component stops the headless runs going on in the
        // background.
        private void OnDisable() => cancellation?.Cancel();

        public void CancelExperiments()
        {
            if (!running) return;
            cancellation?.Cancel();
            if (!headlessMode) FinishInScene("Cancelled");
        }

        // ── Headless ───────────────────────────────────────────────────────────

        private async void RunHeadless(IReadOnlyDictionary<string, SimulationConfig> layouts)
        {
            Study study;
            try { study = BuildStudy(SceneExtractor.ExtractForRun(modelRoot).Config, layouts); }
            catch (SimuLean.Unity.SceneNotHeadlessException e)
            {
                // a model that needs Unity's physics runs only in the scene
                Fail(e.Message + " Or switch this Experimenter off Headless to run it in the scene (Play).");
                return;
            }
            catch (Exception e) { Fail(e.Message); return; }
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            var executor = ExternalRunner.Prepare();   // main thread: the runner outside the editor, or here
            running = true;
            try
            {
                bool complete = await Task.Run(() => Execute(study, token, executor));
                Complete(complete ? "Done" : "Cancelled");
            }
            catch (Exception e)
            {
                // a study's own errors keep their text (an engine error may carry the one it wraps as its inner exception)
                Fail((e is AggregateException || e is System.Reflection.TargetInvocationException) && e.InnerException != null ? e.InnerException.Message : e.Message);
            }
        }

        /// <summary>Runs the whole experiment headless on the calling thread (blocking; scripts and tests).</summary>
        public IReadOnlyList<ResultRun> RunHeadlessNow(IReadOnlyDictionary<string, SimulationConfig> layouts = null)
        {
            ranScenarios = ScenariosNow();
            results.Clear();
            started = DateTime.Now;
            completedRuns = 0;
            Execute(BuildStudy(SceneExtractor.ExtractForRun(modelRoot).Config, layouts), CancellationToken.None, ExternalRunner.Prepare());
            return results;
        }

        /// <summary>Every (scenario, replication) in parallel (<see cref="Study.Run"/>; outside the editor when the runner is
        /// there, <see cref="ExternalRunner"/>); the results in run order. False when cancelled (the runs done are kept).</summary>
        private bool Execute(Study study, CancellationToken token, ExternalRunner.Executor executor)
        {
            study.EnsureSize();   // refused with its count and the limit before anything is listed
            totalRuns = (int)Math.Min(int.MaxValue, study.RunCount);
            string where = executor.RunnerPath != null ? " outside the editor" : "";
            status = $"Running {totalRuns} runs{where}…";
            var set = executor.Run(study, token, (n, total) => { completedRuns = n; status = $"Run {n} / {total}{where}"; });
            results.AddRange(set.Runs);
            studyMetadata = set.Metadata;   // base_seed actually used, cancelled, failed_runs / first_error, the layouts' models
            laidScenarios = study.LayoutNames.Count > 1 || study.Scenarios.Exists(s => s.Values.Contains(Study.NotApplicable)) ? set.Scenarios : null;
            return !token.IsCancellationRequested;
        }

        // ── In the scene ───────────────────────────────────────────────────────

        private void RunInScene()
        {
            var clock = UnitySimClock.Instance;
            if (!Application.isPlaying || clock == null) { Fail("Running in the scene needs Play mode and a Simulation Clock."); return; }
            // Validate returns the problem (discarding it would let an invalid set-up run anyway)
            string problem;
            try { problem = BuildStudy(SceneExtractor.ExtractForRun(modelRoot).Config).Validate(); }
            catch (Exception e) { problem = e.Message; }
            if (problem != null) { Fail(problem); return; }
            // every scenario × replication, replication r with seed + r − 1 in every scenario (common random numbers,
            // the same seeds as the headless runs); the clock's own seed settings are restored at the end
            sceneRuns = new List<(ExperimentScenario, int)>();
            foreach (var sc in Runs) for (int r = 1; r <= Math.Max(1, sc.replications); r++) sceneRuns.Add((sc, r));
            totalRuns = sceneRuns.Count;
            sceneRun = 0;
            sceneBaseSeed = randomSeed != 0 ? randomSeed : Environment.TickCount;
            savedSeedMode = clock.SeedMode;
            savedSeed = clock.Seed;
            // the experiment's Record Timeline also attaches the job recorder, which the clock does at the build only
            // with its own switch on (the jobs Gantt was missing unless the clock's switch was on too)
            savedRecordTimeline = clock.RecordTimeline;
            if (recordTimeline) clock.RecordTimeline = true;
            running = true;
            clock.SimEvents.OnSimFinish += NextScenario;
            clock.SimEvents.OnSimFailed += SceneRunFailed;
            StartSceneRun(clock);
        }

        private void StartSceneRun(UnitySimClock clock)
        {
            var (s, rep) = sceneRuns[sceneRun];
            clock.UseFixedSeed(sceneBaseSeed + rep - 1);
            status = $"Scenario '{s.scenarioName}', replication {rep} ({sceneRun + 1} / {totalRuns}) in the scene";
            clock.ConfigureModel = config =>
            {
                // an error here would be thrown from the clock's Update every frame, leaving the experiment "running"
                // and the scenario's configuration on the clock: it ends the experiment instead
                int before = only;
                only = sceneOnly;
                try { BuildStudy(config).Apply(config, s.scenarioName); }
                catch (Exception e) { FailInScene($"scenario '{s.scenarioName}': {e.Message}"); }
                finally { only = before; }
            };
            clock.SimEvents.OnSimStart?.Invoke(runTime > 0 ? runTime : clock.MaxTime);   // a double: no float rounding
        }

        /// <summary>The clock's run ended (scene mode): records the scenario's metrics and starts the next one.</summary>
        public void NextScenario()
        {
            var clock = UnitySimClock.Instance;
            if (!running || headlessMode || clock == null) return;
            var (s, rep) = sceneRuns[sceneRun];
            try
            {
                var model = clock.Model;
                var runResults = RunResults.Capture(model, gameObject.scene.name, recordTimeline, footfall: recordTimeline);
                var result = new ResultRun { Scenario = s.scenarioName, Replication = rep, Seed = runResults.Info.Seed, Planners = runResults.Info.Planners,
                                             Warnings = runResults.Info.Warnings, Generator = runResults.Info.Generator };
                foreach (var m in metrics) result.Metrics[m.name] = MetricCatalog.Read(m.ToModelMetric(), runResults, model);
                if (exportElementStats) result.Results = runResults;
                results.Add(result);
            }
            catch (Exception e) { FailInScene($"scenario '{s.scenarioName}', replication {rep}: {e.Message}"); return; }
            completedRuns++;
            sceneRun++;
            if (sceneRun < sceneRuns.Count) StartSceneRun(clock);
            else FinishInScene("Done");
        }

        private void SceneRunFailed(string problem)
        {
            var (s, rep) = sceneRuns[sceneRun];
            FailInScene($"scenario '{s.scenarioName}', replication {rep}: {problem}");
        }

        private void FinishInScene(string how)
        {
            var clock = UnitySimClock.Instance;
            if (clock != null)
            {
                clock.SimEvents.OnSimFinish -= NextScenario;
                clock.SimEvents.OnSimFailed -= SceneRunFailed;
                clock.ConfigureModel = null;
                clock.Seed = savedSeed;
                clock.SeedMode = savedSeedMode;
                clock.RecordTimeline = savedRecordTimeline;
                clock.SimEvents.OnExperimentFinish?.Invoke();
            }
            Complete(how);
        }

        // An error during an in-scene run: the clock gets its own settings back, the runs done are kept.
        private void FailInScene(string message)
        {
            Debug.LogError("[Experimenter] " + message);
            FinishInScene("Failed (" + message + ")");
        }

        // ── End ────────────────────────────────────────────────────────────────

        private void Fail(string message)
        {
            running = false;
            status = "Invalid: " + message;
            Debug.LogError("[Experimenter] " + message);
        }

        private void Complete(string how)
        {
            running = false;
            status = $"{how}: {results.Count} run(s) in {(DateTime.Now - started).TotalSeconds:F1} s";
            Debug.Log("[Experimenter] " + status);
            if (results.Count > 0)   // published for the Results tab; written in the chosen formats
            {
                try
                {
                    foreach (string path in ResultsOutput.Keep(BuildResultSet((DateTime.Now - started).TotalSeconds), exportFormats, projectRoot))
                    {
                        Debug.Log($"[Experimenter] Results: {path}");
                        status += " · written: " + System.IO.Path.GetFileName(path);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Experimenter] Results export failed: {e.Message}");
                    status += " · the results could not be written: " + e.Message;
                }
            }
        }

        /// <summary>The last experiment as a result set (scenarios with their parameter values, runs, settings).</summary>
        public ResultSet BuildResultSet(double seconds = 0)
        {
            var set = new ResultSet
            {
                Name = $"Experiment_{gameObject.name}_{started:yyyyMMdd_HHmmss}", Source = "experiment",
                Model = gameObject.scene.name, Created = started,
            };
            set.MetricNames.AddRange(metrics.Select(m => m.name));
            if (laidScenarios != null) set.Scenarios.AddRange(laidScenarios);
            else set.Scenarios.AddRange(ranScenarios ?? ScenariosNow());
            set.Runs.AddRange(results);
            set.Metadata.Add(new KeyValuePair<string, string>("experiment", gameObject.name));
            set.Metadata.Add(new KeyValuePair<string, string>("mode", headlessMode ? "headless" : "scene"));
            set.Metadata.Add(new KeyValuePair<string, string>("run_time", (runTime > 0 || UnitySimClock.Instance == null ? runTime : UnitySimClock.Instance.MaxTime).ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            // the seed actually used (randomSeed 0 = a new base each run) and the study's own notes (cancelled, failed runs)
            if (studyMetadata != null)
            {
                foreach (var kv in studyMetadata)
                    if (kv.Key == "base_seed" || kv.Key == "cancelled" || kv.Key == "failed_runs" || kv.Key == "first_error"
                        || kv.Key == Study.WarmupNotReachedKey || kv.Key == Study.ModelWarmupKey || kv.Key == Study.ModelRootKey || kv.Key == Study.LayoutValuesKey || kv.Key.StartsWith(Study.LayoutKey, StringComparison.Ordinal)
                        || kv.Key.StartsWith(Study.LayoutChangesKey, StringComparison.Ordinal)) set.Metadata.Add(kv);
            }
            else
            {
                if (OpenLayout.NameIn(gameObject.scene) is string shown) set.Metadata.Add(new KeyValuePair<string, string>(Study.LayoutKey + shown, ""));
                set.Metadata.Add(new KeyValuePair<string, string>("base_seed", (randomSeed != 0 ? randomSeed : sceneBaseSeed).ToString()));
            }
            if (seriesInterval > 0) set.Metadata.Add(new KeyValuePair<string, string>("series_interval", seriesInterval.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            if (seconds > 0) set.Metadata.Add(new KeyValuePair<string, string>("wall_seconds", seconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));
            return set;
        }
    }
}
