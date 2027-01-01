using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using SimuLean.Serialization;
using SimuLean.Unity;
using SimuLean.Results;

namespace SimuLean.Optimization.Evaluator
{
    /// <summary>
    /// Optimises parameters of the scene's model: the scene is extracted once, each candidate is run headless
    /// (<see cref="SimulationObjective"/>: replications with common random numbers, the fitness expression over the
    /// metrics) by the chosen algorithm (<see cref="AlgorithmSettings"/> — any subclass appears in the inspector), in the
    /// background, in Edit or Play mode. The best candidate, its metrics and an optional Excel report are the result.
    /// </summary>
    [AddComponentMenu("SimuLean/Optimizer")]
    [SimuLean.Unity.SimuLeanTool(SimuLean.Unity.SimuLeanToolCategories.Experiments, "Optimizer", Description = "Optimisation of model parameters (genetic algorithm, random search or any plugged-in algorithm)", Order = 1)]
    public class Optimizer : MonoBehaviour
    {
        [Tooltip("Root of the model (empty = the whole scene).")]
        [SerializeField] private GameObject modelRoot;

        [Tooltip("The parameters to optimise: element keys, team sizes, schedule sequences…")]
        [SerializeField] private List<ParameterSpec> parameters = new List<ParameterSpec>();

        [Tooltip("The observed values: their names are the variables of the fitness.")]
        [SerializeField] private List<MetricSpec> metrics = new List<MetricSpec>();

        [Tooltip("Whether the best candidate is the one with the lowest fitness (a cost, a waiting time) instead of the highest.")]
        [SerializeField] private bool minimise = false;
        [Tooltip("What makes a candidate better: an expression over the metric names, e.g. throughput - 50 * operators. A name with spaces or signs is written with _: Pick 1 is Pick_1.")]
        [SimuLean.Unity.SimuLeanExpression("fitness")]
        [SerializeField] private string fitness = "throughput";

        [SerializeReference] private AlgorithmSettings algorithm = new GeneticAlgorithmSettings();
        [Tooltip("Other algorithms on the same problem, to know which one suits it: all with the same number of candidates and the same runs of each.")]
        [SerializeReference] private List<AlgorithmSettings> compareWith = new List<AlgorithmSettings>();
        [Tooltip("When algorithms are compared, how many times each one searches, with other seeds: one search says as much of its luck as of the algorithm.")]
        [Min(1)] [SerializeField] private int searchesOfEach = 3;

        [Tooltip("Runs per candidate (averaged); every candidate uses the same seeds (common random numbers).")]
        [Min(1)] [SerializeField] private int replications = 1;
        [Tooltip("Simulated time of each run (0 = the Simulation Clock's max time).")]
        [SerializeField] private double runTime = 0;
        [Tooltip("Seed of the runs and of the algorithm.")]
        [SerializeField] private int seed = 1;
        [Tooltip("Stop after this many simulated candidates (0 = the algorithm's own end).")]
        [Min(0)] [SerializeField] private int maxEvaluations = 0;
        [Tooltip("Stop after this many seconds (0 = no limit).")]
        [Min(0)] [SerializeField] private float maxSeconds = 0;
        [Tooltip("Candidates simulated at once (0 = half the logical processors, 1 to 16).")]
        [Min(0)] [SerializeField] private int threads = 0;
        [Tooltip("Formats the results are exported to when the run completes (the results folder of the project settings; SQLite: the project database): the best solution re-run for every replication, the history. Nothing = no file (the SimuLean window's Results tab still shows them).")]
        [SerializeField] private ResultFormats exportFormats = ResultFormats.None;   // as the Experimenter: a file on request
        [Tooltip("Interval of the time series recorded in the best solution's re-run (content, throughput, states per interval). 0 = none.")]
        [Min(0)] [SerializeField] private double seriesInterval = 0;
        [Tooltip("Keep every state interval of elements and resources (the Gantt charts). Off by default: the results grow with every state change. (the best solution's re-run)")]
        [SerializeField] private bool recordTimeline = false;

        // results: in memory only (shown by the inspector, written to the report) — never saved with the scene
        [NonSerialized] private string status = "Ready";
        [NonSerialized] private double bestFitness;
        [NonSerialized] private readonly List<string> bestValues = new List<string>();
        [NonSerialized] private readonly List<string> bestMetrics = new List<string>();

        private CancellationTokenSource cancellation;
        private volatile bool running;

        public bool IsRunning => running;
        public string Status => status;
        /// <summary>The best candidate of the last run (empty before a run or when none was evaluated).</summary>
        public bool HasBest => bestValues.Count > 0;
        public double BestFitness => bestFitness;
        /// <summary>Whether the lowest fitness is the best.</summary>
        // a new one, in the editor: the field's own values are those of the searches saved without them, which go on as they were.
        // The fitness starts empty, as no metric has a name yet: a name written beforehand could be the wrong thing to minimise
        private void Reset() { minimise = true; fitness = ""; }

        public bool Minimise { get => minimise; set => minimise = value; }
        public IReadOnlyList<string> BestValues => bestValues;
        public IReadOnlyList<string> BestMetrics => bestMetrics;
        public AlgorithmSettings Algorithm { get => algorithm; set => algorithm = value; }
        /// <summary>The algorithms <see cref="Algorithm"/> is compared with; empty: it searches alone.</summary>
        public List<AlgorithmSettings> CompareWith => compareWith;
        public int SearchesOfEach { get => searchesOfEach; set => searchesOfEach = Math.Max(1, value); }
        public List<ParameterSpec> Parameters => parameters;
        public List<MetricSpec> Metrics => metrics;
        /// <summary>The last search as the algorithm saw it: it always maximises, so the fitness of one that minimises is negated here.</summary>
        public OptimizationResult LastResult { get; private set; }
        /// <summary>The last search as published: its best re-run, its candidates and its history; null before one.</summary>
        public ResultSet LastSet { get; private set; }

        private volatile float progress;
        /// <summary>The share of the search done, 0 to 1, by its iterations or by the limit that will stop it first.</summary>
        public float Progress => progress;

        /// <summary>Checks the setup (builds the problem without running it); null when valid, else everything that is missing or the
        /// first problem: what would stop the search from starting.</summary>
        /// <param name="notes">Gets what is worth knowing of a valid setup: how many candidates it will try, and what makes the search weaker.</param>
        public string Validate(List<string> notes = null)
        {
            try
            {
                var setup = SetUp();
                string warmup = setup.CheckWarmup(), size = setup.SizeProblem();
                if (size != null) return size;
                notes?.AddRange(setup.Notes());
                if (warmup != null) notes?.Add(warmup);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }

        // all of it at once, so that it is not found out one press at a time
        private string Missing()
        {
            var missing = new List<string>();
            if (algorithm == null) missing.Add("Choose an algorithm.");
            if (parameters.Count == 0) missing.Add("Add at least one parameter: what the search may change.");
            if (metrics.Count == 0) missing.Add("Add at least one metric: what the fitness is made of.");
            if (string.IsNullOrWhiteSpace(fitness)) missing.Add("Write the fitness: an expression over the metrics.");
            return missing.Count > 0 ? string.Join("\n", missing) : null;
        }

        private SimulationObjective BuildProblem(out SimulationConfig config, out SearchSpace space)
        {
            if (Missing() is string missing) throw new InvalidOperationException(missing);
            config = SceneExtractor.ExtractForRun(modelRoot).Config;
            var ps = new List<ModelParameter>();
            foreach (var p in parameters) ps.Add(p.ToModelParameter(config, parameters));
            ps = Study.SearchOver(config, ps);   // the keys of a distribution with the type that uses them
            var ms = new List<ModelMetric>();
            foreach (var m in metrics) ms.Add(m.ToModelMetric());
            var objective = new SimulationObjective(config, ps, ms, minimise ? $"-({fitness})" : fitness)   // the algorithms maximise
            {
                Replications = replications,
                RunTime = runTime > 0 ? runTime : config.MaxSimulationTime,
                BaseSeed = seed,
            };
            space = objective.BuildSpace();
            return objective;
        }

        /// <summary>A search ready to run: the problem (the scene extracted once), the algorithm's settings and the run
        /// settings. Built on the main thread; run anywhere (<see cref="Run"/>).</summary>
        public sealed class Setup
        {
            public SimulationObjective Objective;
            public SearchSpace Space;
            public AlgorithmSettings Algorithm;
            public OptimizationSettings Settings;
            /// <summary>The algorithms compared with <see cref="Algorithm"/>, and how many times each one searches.</summary>
            public List<AlgorithmSettings> CompareWith = new List<AlgorithmSettings>();
            public int SearchesOfEach = 3;
            public bool Compares => CompareWith.Count > 0;

            /// <summary>All of them, each with a name of its own: two genetic algorithms with other settings are told apart by a number.</summary>
            public List<AlgorithmComparison.Rival> Rivals()
            {
                var rivals = new List<AlgorithmComparison.Rival>();
                foreach (var a in new[] { Algorithm }.Concat(CompareWith))
                {
                    int same = rivals.Count(r => r.Name == a.DisplayName || r.Name.StartsWith(a.DisplayName + " (", StringComparison.Ordinal));
                    rivals.Add(new AlgorithmComparison.Rival { Name = same == 0 ? a.DisplayName : $"{a.DisplayName} ({same + 1})", Create = a.Create });
                }
                return rivals;
            }

            /// <summary>The search under way in a comparison (from 0), how many there are and its algorithm; null in a single search.</summary>
            public Tuple<int, int, string> Under => under;
            private volatile Tuple<int, int, string> under;
            public string Fitness;
            /// <summary>The lowest <see cref="Fitness"/> is the best: the objective holds it negated.</summary>
            public bool Minimise;
            /// <summary>The fitness as the user wrote it, of one that the objective gave.</summary>
            public double Shown(double fitness) => AsWritten(fitness, Minimise);
            public double SeriesInterval;
            public bool RecordTimeline;
            /// <summary>Where the candidates run (decided on the main thread, <see cref="ExternalRunner.Prepare()"/>):
            /// with a runner, each generation is one batch outside the editor (<see cref="BatchedObjective"/>: the same
            /// search); null or no runner = in the editor.</summary>
            public ExternalRunner.Executor Executor;

            /// <summary>Whether its runs get past the model's warm-up: refused when they never can, a warning when only these runs
            /// are shorter than the model's, null when they do. Asked once the run time is the final one.</summary>
            public string CheckWarmup()
                => Objective.WarmupNotReached(out bool never) is string warmup && never ? throw new InvalidOperationException(warmup) : Objective.WarmupNotReached(out _);

            /// <summary>Why it is too large to start, or null (<see cref="OptimizationEngine.SizeProblem"/>).</summary>
            public string SizeProblem() => Compares ? AlgorithmComparison.SizeProblem(Rivals(), SearchesOfEach, Objective, Settings, Space)
                                                    : OptimizationEngine.SizeProblem(Algorithm.Create(), Objective, Settings, Space);

            /// <summary>What an algorithm that tries them all leaves out under the limit of evaluations, or null.</summary>
            public string LeftOut()
                => Compares ? null : Algorithm is EveryCombinationSettings && Settings.MaxEvaluations > 0 && OptimizationEngine.PlanOf(Algorithm.Create(), null, Space) is (long _, long all) && all > Settings.MaxEvaluations
                    ? $"Only the first {StudyLimits.Count(Settings.MaxEvaluations)} of {StudyLimits.Count(all)} combinations are tried (Max Evaluations), and they are alike: the last parameters hardly change. Set it to 0, narrow the ranges or choose another algorithm."
                    : null;

            /// <summary>The iterations it has planned, without the limit of evaluations; 0 when the algorithm does not say. A search that meets
            /// again what it has tried goes on past them.</summary>
            public long PlannedIterations => OptimizationEngine.PlanOf(Algorithm.Create(), null, Space) is (long batch, long all) && batch > 0 ? (all + batch - 1) / batch : 0;

            /// <summary>What is worth knowing before it starts: its size, and what weakens it.</summary>
            public List<string> Notes()
            {
                var notes = new List<string>();
                if (Compares)
                {
                    var rivals = Rivals();
                    int budget = AlgorithmComparison.Budget(rivals, Settings, Space), searches = rivals.Sum(r => AlgorithmComparison.SearchesOf(r.Create(), SearchesOfEach));
                    notes.Add($"It compares {rivals.Count} algorithms in {searches} searches" + (budget > 0
                        ? $" of up to {StudyLimits.Count(budget)} candidates each: {(Settings.MaxEvaluations > 0 && budget == Settings.MaxEvaluations ? "the limit of evaluations" : "what the shortest of them plans")}, the same for all. " +
                          $"Up to {StudyLimits.Count(StudyLimits.Multiply(StudyLimits.Multiply(budget, searches), Objective.Replications))} runs in all." : "."));
                    if (Settings.MaxSeconds > 0) notes.Add("Max Seconds is for each search: those that it stops have tried fewer candidates than the others.");
                    if (Objective.TooFewReplications() is string noisy) notes.Add(noisy);
                    return notes;
                }
                long planned = OptimizationEngine.PlanOf(Algorithm.Create(), Settings, Space) is (long _, long all) ? all : 0;
                bool counted = true;
                foreach (var v in Space.Variables) counted &= v.Kind != VariableKind.Real;
                long there = counted ? new EveryCombination().PlannedOver(Space) : long.MaxValue;
                if (planned > 0)
                {
                    long most = Math.Min(planned, there), runs = StudyLimits.Multiply(most, Objective.Replications);
                    notes.Add($"It tries up to {StudyLimits.Count(most)} candidate{(most == 1 ? "" : "s")}" + (Objective.Replications > 1 ? $" × {Objective.Replications} replications = {StudyLimits.Count(runs)} runs." : ", one run each."));
                }
                if (there <= planned && !(Algorithm is EveryCombinationSettings))
                    notes.Add($"These ranges have only {StudyLimits.Count(there)} combination{(there == 1 ? "" : "s")}: the algorithm 'Every combination' tries them all and is sure of the best.");
                foreach (var p in Objective.Parameters)
                    if (Study.RangeNote(p) != null) notes.Add($"'{p.Variable.Name}' is a real number: it is searched between its limits with decimals too.");
                if (LeftOut() is string left) notes.Add(left);
                if (Objective.TooFewReplications() is string few) notes.Add(few);
                return notes;
            }

            /// <summary>Runs the search and re-runs the best candidate for every replication (the result set; null with the
            /// error when it could not be built). Off the main thread: it never touches Unity.</summary>
            public (OptimizationResult result, ResultSet set, string setError) Run(Action<OptimizationProgress> progress, CancellationToken token)
            {
                DateTime start = DateTime.Now;
                IObjective objective = Executor?.RunnerPath != null
                    ? new BatchedObjective(Objective, (batch, t) => Executor.Run(batch, t))
                    : (IObjective)Objective;
                OptimizationResult r;
                List<AlgorithmComparison.Search> searches = null;
                var used = Algorithm;
                try
                {
                    if (Compares)
                    {
                        var rivals = Rivals();
                        searches = AlgorithmComparison.Run(Space, objective, rivals, SearchesOfEach, Settings,
                                                           (at, all, name, p) => { under = Tuple.Create(at, all, name); progress?.Invoke(p); }, token);
                        var best = AlgorithmComparison.Best(searches);
                        r = best.Result;
                        used = new[] { Algorithm }.Concat(CompareWith).ElementAt(rivals.FindIndex(x => x.Name == best.Algorithm));
                    }
                    else r = OptimizationEngine.Run(Space, objective, Algorithm.Create(), Settings, progress, token);
                }
                finally { if (Executor?.RunnerPath != null) ExternalRunner.ReleasePlanners(); }
                try
                {
                    var set = BuildResultSet(r, Objective, Fitness, used.Describe(), start, SeriesInterval, RecordTimeline, Minimise);
                    if (searches != null)
                    {
                        set.Name = $"AlgorithmComparison_Report_{start:yyyyMMdd_HHmmss}";
                        set.Extra.AddRange(AlgorithmComparison.Tables(searches, Minimise));
                        set.Metadata.Add(new KeyValuePair<string, string>("compared", $"{Rivals().Count} algorithms, {searches.Count} searches, {searches.Sum(s => s.Result.Evaluations)} candidates"));
                    }
                    set.Metadata.Add(new KeyValuePair<string, string>("ran_in", Executor?.RunnerPath != null ? Executor.Description : "editor"));
                    return (r, set, null);
                }
                catch (Exception e) { return (r, null, e.Message); }
            }
        }

        /// <summary>The search this component is set up for (what <see cref="StartOptimization"/> runs, and the MCP's
        /// <c>simulean_optimize_start</c>); throws when the setup is not valid. The algorithm's settings are a copy.</summary>
        public Setup Prepare()
        {
            var setup = SetUp();
            setup.Executor = ExternalRunner.Prepare();
            return setup;
        }

        private Setup SetUp()
        {
            var objective = BuildProblem(out _, out SearchSpace space);
            return new Setup
            {
                Objective = objective, Space = space, Fitness = fitness, Minimise = minimise, SeriesInterval = seriesInterval, RecordTimeline = recordTimeline,
                Algorithm = CopyOf(algorithm),
                CompareWith = compareWith.Where(a => a != null).Select(CopyOf).ToList(), SearchesOfEach = Math.Max(1, searchesOfEach),
                Settings = new OptimizationSettings
                {
                    MaxEvaluations = maxEvaluations, MaxSeconds = maxSeconds, Seed = seed,
                    Parallelism = threads > 0 ? threads : Study.DefaultThreads,
                    // the project's limits: a search past them is refused before it starts (StudyLimits)
                    MaxScenarios = SimuLeanProjectSettings.Load().maxStudyScenarios,
                    MaxRuns = SimuLeanProjectSettings.Load().maxStudyRuns,
                },
            };
        }

        private static AlgorithmSettings CopyOf(AlgorithmSettings a) => (AlgorithmSettings)JsonUtility.FromJson(JsonUtility.ToJson(a), a.GetType());

        public async void StartOptimization()
        {
            if (running) return;
            Setup setup;
            progress = 0;
            try
            {
                setup = Prepare();
                if (setup.SizeProblem() is string size) throw new InvalidOperationException(size);
                if (setup.CheckWarmup() is string warmup) Debug.LogWarning("[Optimizer] " + warmup);
                if (setup.Objective.TooFewReplications() is string few) Debug.LogWarning("[Optimizer] " + few);
            }
            catch (Exception e)
            {
                status = "Invalid: " + e.Message;
                Debug.LogError("[Optimizer] " + e.Message);
                return;
            }
            string root = ResultsOutput.ProjectRoot;
            string sceneName = gameObject.scene.name;   // read now: the component may be gone when the search ends
            cancellation = new CancellationTokenSource();
            running = true;
            status = setup.Compares ? $"Comparing {setup.CompareWith.Count + 1} algorithms…" : $"Running {setup.Algorithm.DisplayName}…";
            long iterations = setup.Compares ? 0 : setup.PlannedIterations;
            int limit = setup.Compares ? AlgorithmComparison.Budget(setup.Rivals(), setup.Settings, setup.Space) : setup.Settings.MaxEvaluations;
            try
            {
                var token = cancellation.Token;
                // the search AND the re-run of the best (every replication) off the main thread: the re-run froze the
                // editor for as many simulations
                var (result, set, exportError) = await Task.Run(() => setup.Run(
                    p =>
                    {
                        double done = iterations > 0 ? (double)p.Iteration / iterations : 0;
                        if (limit > 0) done = Math.Max(done, (double)p.Evaluations / limit);
                        if (setup.Settings.MaxSeconds > 0) done = Math.Max(done, p.Seconds / setup.Settings.MaxSeconds);
                        var at = setup.Under;
                        if (at != null) done = (at.Item1 + Math.Min(1, done)) / at.Item2;
                        progress = (float)Math.Min(0.99, done);   // full only when it ends
                        status = (at != null ? $"{at.Item3}, search {at.Item1 + 1} of {at.Item2} · " : "") + $"Iteration {p.Iteration}{(iterations >= p.Iteration ? " / " + iterations : "")} · {Candidates(p.Evaluations)} · best {(p.BestEvaluation == null || double.IsInfinity(p.BestEvaluation.Fitness) ? "none yet" : setup.Shown(p.BestEvaluation.Fitness).ToString("G6"))} · {p.Seconds:F0} s";
                    },
                    token));
                LastResult = result;
                if (this == null) return;   // destroyed meanwhile (left Play mode): it was cancelled, nothing to show
                ShowResult(LastResult, setup.Minimise);
                if (setup.Compares && LastResult.Best != null)
                    status = (token.IsCancellationRequested ? "Stopped before every search had ended" : $"Done: {setup.CompareWith.Count + 1} algorithms compared") + $". The best candidate is of {LastResult.Algorithm}: the Results tab shows how each one went";
                ExportResults(set, exportError, sceneName, root);   // published for the Results tab; written in the chosen formats
            }
            catch (Exception e)
            {
                status = "Failed: " + e.Message;
                Debug.LogError("[Optimizer] " + e);
            }
            finally
            {
                running = false;
            }
        }

        public void CancelOptimization() => cancellation?.Cancel();

        // Leaving Play mode, disabling or deleting the component stops a search running in the background (it went on
        // for its whole budget).
        private void OnDisable() => cancellation?.Cancel();

        private void ShowResult(OptimizationResult r, bool least)
        {
            bestValues.Clear(); bestMetrics.Clear();
            if (r.Best == null) { status = "No candidate evaluated"; return; }
            bestFitness = AsWritten(r.BestEvaluation.Fitness, least);
            for (int i = 0; i < r.Best.Space.Count; i++) bestValues.Add(r.Best.Space.Variables[i].Name + " = " + r.Best.DisplayText(i));
            foreach (var kv in r.BestEvaluation.Metrics) bestMetrics.Add($"{kv.Key} = {kv.Value:G6}");
            status = $"Done ({r.StopReason}): {Candidates(r.Evaluations)} in {r.Seconds:F1} s";
            if (AllAlike(r)) status += ". Every candidate gave the same fitness: within these ranges the parameters do not change it";
            Debug.Log($"[Optimizer] {status}. Best fitness {bestFitness:G6}: {r.Best}");
        }

        // 0 - x: the negative of 0 is written "-0"
        private static double AsWritten(double fitness, bool negated) => negated && !double.IsInfinity(fitness) ? 0 - fitness : fitness;

        private static string Candidates(int n) => n == 1 ? "1 candidate" : n + " candidates";

        /// <summary>Whether the search tells nothing apart: two candidates or more, all with the same fitness.</summary>
        public static bool AllAlike(OptimizationResult r)
            => r.Candidates.Count > 1 && r.Candidates.TrueForAll(c => c.Evaluation != null && c.Evaluation.Error == null && c.Evaluation.Fitness == r.Candidates[0].Evaluation?.Fitness);

        // "Genetic algorithm" → "GeneticAlgorithm" (report file names)
        private static string FileNamePart(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var word in name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries))
                sb.Append(char.ToUpperInvariant(word[0])).Append(word.Substring(1));
            return sb.ToString();
        }

        /// <summary>
        /// The run as a result set: the best solution (scenario <c>best</c>, its parameter values) re-run for every
        /// replication with its metrics and statistics, the history per iteration (<c>history</c>), the algorithm and
        /// settings in the metadata.
        /// </summary>
        public static ResultSet BuildResultSet(OptimizationResult r, SimulationObjective objective, string fitnessExpression,
                                               IEnumerable<KeyValuePair<string, string>> hyperparameters, DateTime start, double seriesInterval = 0,
                                               bool recordTimeline = false, bool minimise = false)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var set = new ResultSet { Name = $"{FileNamePart(r.Algorithm)}_Report_{start:yyyyMMdd_HHmmss}", Source = "optimization", Created = start };
            foreach (var m in objective.Metrics) set.MetricNames.Add(m.Name);
            set.Metadata.Add(new KeyValuePair<string, string>("algorithm", r.Algorithm));
            set.Metadata.Add(new KeyValuePair<string, string>("fitness", fitnessExpression ?? ""));
            set.Metadata.Add(new KeyValuePair<string, string>(StudySpec.GoalKey, minimise ? StudySpec.Minimise : StudySpec.Maximise));
            set.Metadata.Add(new KeyValuePair<string, string>("stop_reason", r.StopReason ?? ""));
            set.Metadata.Add(new KeyValuePair<string, string>("evaluations", r.Evaluations.ToString(ci)));
            set.Metadata.Add(new KeyValuePair<string, string>("seconds", r.Seconds.ToString("F2", ci)));
            set.Metadata.Add(new KeyValuePair<string, string>("replications", objective.Replications.ToString(ci)));
            set.Metadata.Add(new KeyValuePair<string, string>("run_time", objective.RunTime.ToString("R", ci)));
            set.Metadata.Add(new KeyValuePair<string, string>("base_seed", objective.BaseSeed.ToString(ci)));
            objective.NoteWarmup(set);
            if (hyperparameters != null)
                foreach (var kv in hyperparameters) set.Metadata.Add(new KeyValuePair<string, string>("algorithm." + kv.Key, kv.Value));

            var history = new SimuLean.Data.ResultTable("history", "iteration", "evaluations", "best_fitness", "elapsed_s");
            foreach (var h in r.History) history.Add(h.Iteration, h.Evaluations, ResultSetNum(AsWritten(h.BestFitness, minimise)), h.Seconds);
            if (history.RowCount > 0) set.Extra.Add(history);
            r.CopyCandidatesTo(set);
            foreach (var c in set.Candidates) c.Fitness = AsWritten(c.Fitness, minimise);

            // nothing to re-run when no candidate has a valid evaluation (they all failed: the history and the candidates'
            // errors are the result)
            if (r.Best == null || r.BestEvaluation.Error != null || double.IsNegativeInfinity(r.BestEvaluation.Fitness)) return set;
            set.Metadata.Add(new KeyValuePair<string, string>("best_fitness", AsWritten(r.BestEvaluation.Fitness, minimise).ToString("R", ci)));
            var best = new ResultScenario { Name = "best" };
            for (int i = 0; i < r.Best.Space.Count; i++)
                best.Parameters.Add(new KeyValuePair<string, string>(r.Best.Space.Variables[i].Name, r.Best.Text(i)));
            set.Scenarios.Add(best);

            var runs = new List<RunResults>();
            double previous = objective.SeriesInterval;
            bool previousTimeline = objective.RecordTimeline;
            objective.SeriesInterval = seriesInterval;
            objective.RecordTimeline = recordTimeline;
            Evaluation again;
            try { again = objective.Replicate(r.Best, runs); }   // every replication, with its statistics
            finally { objective.SeriesInterval = previous; objective.RecordTimeline = previousTimeline; }
            for (int k = 0; k < runs.Count; k++)
            {
                var run = new ResultRun { Scenario = "best", Replication = k + 1, Seed = runs[k].Info.Seed, Results = runs[k] };
                foreach (var kv in again.MetricValues) if (k < kv.Value.Count) run.Metrics[kv.Key] = kv.Value[k];
                set.Runs.Add(run);
            }
            return set;
        }

        private static object ResultSetNum(double v) => double.IsNaN(v) || double.IsInfinity(v) ? null : (object)v;

        private void ExportResults(ResultSet set, string buildError, string sceneName, string root)
        {
            LastSet = set;
            if (set == null) { NotWritten(buildError); return; }
            try
            {
                set.Model = sceneName;
                foreach (string path in ResultsOutput.Keep(set, exportFormats, root))
                {
                    Debug.Log($"[Optimizer] Results: {path}");
                    status += " · written: " + System.IO.Path.GetFileName(path);
                }
            }
            catch (Exception e) { NotWritten(e.Message); }
        }

        private void NotWritten(string why)
        {
            Debug.LogWarning($"[Optimizer] Results export failed: {why}");
            status += " · the results could not be written: " + why;
        }
    }
}
