using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using SimuLean.Optimization;
using SimuLean.Optimization.Evaluator;
using Unity.Pipeline.Commands;
using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Optimisation through the MCP, without setting up, polling and reading the Optimizer in C# through
    /// <c>eval</c>. <c>simulean_optimize_start</c> runs a search in the
    /// background — given in the call (parameters, metrics and fitness in the study grammar) or set up on a scene
    /// Optimizer — and <c>simulean_optimize_status</c> reports it (with <c>wait</c>). The scene is never changed.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        private sealed class OptimizeJob
        {
            public Task<object> Task;
            public CancellationTokenSource Cancel;
            public Optimizer.Setup Setup;
            public DateTime Started;
            public AgentReply.LogCapture Log;
            public volatile OptimizationProgress Progress;
            // the published set of the best's re-run: the status pages to it while it is the last one
            public volatile SimuLean.Results.ResultSet Set;
        }
        private static OptimizeJob optimizeJob;

        [CliCommand("simulean_optimize_start", "Start an optimisation in the background and return at once (poll simulean_optimize_status " +
                                               "with wait). Either give the search here — factors (study paths with a range " +
                                               "'Buffer.capacity=1..10;team:Welders.members=1..4', or options 'a|b|c', searched over those values only; 'Site.taskOrder=*' looks " +
                                               "for the best order of an assembly station's tasks), metrics " +
                                               "('name=path;…' as simulean_run_headless) and fitness (maximised expression over the " +
                                               "metric names; negate to minimise) — or name a scene Optimizer set up in the inspector; " +
                                               "the other arguments override its settings. Checked before it starts. One search at a time.",
                    Tags = new[] { Tag })]
        public static object OptimizeStart(
            [CliArg("factors", "Decision variables: 'path=lo..hi' (a range) or 'path=a|b|c' (those values only, numbers too), 'Station.taskOrder=*' (the best order of its tasks) or JSON {\"path\": [lo, hi]} (empty = the Optimizer's).")] string factors = "",
            [CliArg("metrics", "Observed values 'name=path;…' or JSON (empty = the Optimizer's).")] string metrics = "",
            [CliArg("fitness", "Maximised expression over the metric names, e.g. 'out - 50*operators' (a name with spaces is written with _: 'Pick 1' is Pick_1); name_p80 = what 80 of each 100 replications do not go over: '-end_p80' (empty = the Optimizer's, or the only metric).")] string fitness = "",
            [CliArg("optimizer", "A scene Optimizer (name or path) whose setup is used (empty = none: the search given here).")] string optimizer = "",
            [CliArg("algorithm", "'genetic', 'annealing' (fewer runs), 'tabu' (whole numbers, options, orders), 'differential' (real numbers), 'bayesian' (the fewest runs, for slow models), 'every' (all the combinations of a small space) or 'random' (any AlgorithmSettings type by name; empty = the Optimizer's, else genetic). Several, 'genetic|annealing', are compared: three searches of each, all with the same number of candidates.")] string algorithm = "",
            [CliArg("algorithmSettings", "The algorithm's settings 'populationSize=20;generations=10' or JSON.")] string algorithmSettings = "",
            [CliArg("maxEvaluations", "Stop after this many candidates (0 = the algorithm's end; -1 = the Optimizer's).")] int maxEvaluations = -1,
            [CliArg("maxSeconds", "Stop after this many seconds (0 = no limit; -1 = the Optimizer's).")] double maxSeconds = -1,
            [CliArg("replications", "Runs per candidate, common random numbers (-1 = the Optimizer's, else 1).")] int replications = -1,
            [CliArg("horizon", "Simulated time of each run (-1 = the Optimizer's, else the model's).")] double horizon = -1,
            [CliArg("seed", "Seed of the runs and of the algorithm (-1 = the Optimizer's, else 1).")] int seed = -1,
            [CliArg("threads", "Candidates simulated at once (-1 = the Optimizer's, else half the logical processors, 1 to 16).")] int threads = -1,
            [CliArg("root", "Model root GameObject when no Optimizer is named (empty = the scene's model).")] string root = "",
            [CliArg("file", "The best candidate's re-run (every replication) also records every item's stay in each element and " +
                            "writes it to this project-relative CSV, as simulean_run_headless file= (empty = none).")] string file = "",
            [CliArg("timeline", "The best candidate's re-run also records the state intervals of every element and resource and " +
                                "writes them to this project-relative CSV, as simulean_run_headless timeline= (empty = none).")] string timeline = "",
            [CliArg("maxScenarios", "Candidates one iteration (a generation, a batch) may build at once (0 = the project's limit, by default 10,000); a larger search is refused before it starts.")] int maxScenarios = 0,
            [CliArg("maxRuns", MaxRunsHelp)] int maxRuns = 0
            )
            => AgentReply.Of(() =>
            {
                Action<SimuLean.Serialization.SimulationConfig> goOn = null;
                return OptimizeStartOf(factors, metrics, fitness, optimizer, algorithm, algorithmSettings, maxEvaluations,
                                       maxSeconds, replications, horizon, seed, threads, root, RunFiles.Of(file, timeline), maxScenarios, maxRuns, goOn);
            });

        [CliCommand("simulean_optimize_status", "The search of simulean_optimize_start: 'running' (iteration, candidates, best so far), " +
                                                "then 'completed' with the best candidate (fitness, values) and its metrics re-run for " +
                                                "every replication (mean ± half-width, min, max; from 5 on p50 and p80) and 'page', as a cut study's: its note says what " +
                                                "is read apart and next the exact call (simulean_results action=read: the best's KPIs — " +
                                                "elements, resources, teams, lists — paged as a study, the best candidates and the " +
                                                "convergence history), or 'failed'. wait=s answers as soon as it ends " +
                                                "(at most 55 s); cancel=true stops it (the best so far is kept).", Tags = new[] { Tag })]
        public static Task<object> OptimizeStatus(
            [CliArg("cancel", "Stop the search (the best so far is the result).")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for the search to end (0 = answer at once; at most 55).")] double wait = 0)
        {
            if (cancel && optimizeJob != null && !optimizeJob.Task.IsCompleted) optimizeJob.Cancel.Cancel();
            return JobWait.Until(() => AgentReply.Run(OptimizeStatusOf), wait);
        }

        private static object OptimizeStartOf(string factors, string metrics, string fitness, string optimizer, string algorithm,
                                              string algorithmSettings, int maxEvaluations, double maxSeconds, int replications,
                                              double horizon, int seed, int threads, string root, RunFiles files = default,
                                              int maxScenarios = 0, int maxRuns = 0, Action<SimuLean.Serialization.SimulationConfig> progress = null)
        {
            if (optimizeJob != null && !optimizeJob.Task.IsCompleted)
                throw new InvalidOperationException("A search is going on: poll simulean_optimize_status (or cancel it there).");

            Optimizer.Setup setup;
            List<string> warnings = new List<string>();
            if (!string.IsNullOrWhiteSpace(optimizer))
            {
                if (progress != null) throw new ArgumentException("progress: not with optimizer=. Put a Work Progress in the scene: its searches go on from there.");
                var component = FindObject(optimizer).GetComponent<Optimizer>()
                                ?? throw new ArgumentException($"'{optimizer}' has no Optimizer component.");
                if (!string.IsNullOrWhiteSpace(factors) || !string.IsNullOrWhiteSpace(metrics))
                    throw new ArgumentException("factors / metrics come from the Optimizer when one is named: set them on it " +
                                                "(simulean_set) or leave optimizer empty.");
                setup = component.Prepare();
                if (!string.IsNullOrWhiteSpace(fitness)) { setup.Objective = setup.Objective.WithFitness(fitness); setup.Fitness = fitness; setup.Minimise = false; }
            }
            else setup = SearchOf(factors, metrics, fitness, root, horizon, warnings, progress);

            if (!string.IsNullOrWhiteSpace(algorithm))
            {
                var named = algorithm.Split('|').Select(AlgorithmOf).ToList();
                setup.Algorithm = named[0];
                setup.CompareWith = named.Skip(1).ToList();
            }
            if (setup.Compares && !string.IsNullOrWhiteSpace(algorithmSettings))
                throw new ArgumentException("algorithmSettings: for one algorithm. Those that are compared have their usual settings, or the ones they have in a scene Optimizer.");
            ApplySettings(setup.Algorithm, algorithmSettings);
            if (maxEvaluations >= 0) setup.Settings.MaxEvaluations = maxEvaluations;
            if (maxSeconds >= 0) setup.Settings.MaxSeconds = maxSeconds;
            // -1 (the default) = the Optimizer's value; anything else is used as given (a seed 0 is a seed)
            if (replications != -1) setup.Objective.Replications = replications > 0 ? replications : throw new ArgumentException($"replications: {replications} — at least 1 (-1 = the Optimizer's).");
            if (setup.LeftOut() is string left) warnings.Add(left);
            if (setup.Objective.TooFewReplications() is string few) warnings.Add(few);
            if (horizon != -1) setup.Objective.RunTime = horizon > 0 ? horizon : throw new ArgumentException($"horizon: {horizon} — a time > 0 (-1 = the Optimizer's).");
            // (a search given here was checked with its horizon; an Optimizer's has its final one only now)
            if (!string.IsNullOrWhiteSpace(optimizer) && setup.CheckWarmup() is string warmup) warnings.Add(warmup);
            if (seed != -1) { setup.Objective.BaseSeed = seed; setup.Settings.Seed = seed; }
            if (threads != -1) setup.Settings.Parallelism = threads > 0 ? threads : throw new ArgumentException($"threads: {threads} — at least 1 (-1 = the Optimizer's).");

            // the search's size: the command's limits, else the project's; refused before it starts (OptimizationEngine.SizeProblem)
            var project = SimuLeanProjectSettings.Load();
            setup.Settings.MaxScenarios = maxScenarios > 0 ? maxScenarios : project.maxStudyScenarios;
            setup.Settings.MaxRuns = maxRuns > 0 ? maxRuns : project.maxStudyRuns;
            string size = setup.SizeProblem();
            if (size != null) throw new ArgumentException(size);
            if (files.Any) setup.RecordTimeline = true;   // the best candidate's re-run only, not the search
            setup.Executor = ExternalRunner.Prepare();   // main thread: each generation as one batch outside the editor, or here
            var job = new OptimizeJob { Setup = setup, Cancel = new CancellationTokenSource(), Started = DateTime.Now, Log = new AgentReply.LogCapture(job: true) };
            string projectRoot = ResultsOutput.ProjectRoot, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            using (job.Log.Enter(detached: true))   // its messages go to it alone
            job.Task = Task.Run(() =>
            {
                try
                {
                    var (result, set, setError) = setup.Run(p => job.Progress = p, job.Cancel.Token);
                    WrittenFiles written = null;
                    if (set != null) { Kept(set, projectRoot, scene); job.Set = set; written = files.Write(set, projectRoot, scene); }
                    else if (files.Any)
                        written = new WrittenFiles { Errors = { "file / timeline were not written: there is no re-run of a best candidate to record." } };
                    return (object)AgentReply.With(OptimizeAnswer(result, set, setError, job, written, setup.Objective.WarmupNotReached(out _), StudySpec.StartsFrom(setup.Objective.StartedFrom)), job.Log.Errors, job.Log.Warnings);
                }
                finally { job.Log.Dispose(); }
            });
            optimizeJob = job;
            return new
            {
                status = "running",
                algorithm = setup.Algorithm.Describe(),
                comparedWith = setup.Compares ? setup.CompareWith.Select(a => a.Describe()).ToList() : null,
                factors = setup.Objective.Parameters.Select(p => p.Variable.Name).ToList(),
                metrics = setup.Objective.Metrics.Select(m => m.Name).ToList(),
                fitness = setup.Fitness,
                goal = setup.Minimise ? StudySpec.Minimise : StudySpec.Maximise,
                replications = setup.Objective.Replications,
                horizon = setup.Objective.RunTime,
                seed = setup.Settings.Seed,
                maxEvaluations = setup.Settings.MaxEvaluations,
                maxSeconds = setup.Settings.MaxSeconds,
                threads = setup.Settings.Parallelism,
                startsFrom = StudySpec.StartsFrom(setup.Objective.StartedFrom),
                warnings,
            };
        }

        /// <summary>The search given in the call, on the scene's model, checked like a study (the metric paths on the built
        /// model).</summary>
        private static Optimizer.Setup SearchOf(string factors, string metrics, string fitness, string root, double horizon, List<string> warnings,
                                                Action<SimuLean.Serialization.SimulationConfig> progress = null)
        {
            if (string.IsNullOrWhiteSpace(factors)) throw new ArgumentException("factors: give at least one (e.g. 'Buffer.capacity=1..10'), or name an optimizer.");
            if (string.IsNullOrWhiteSpace(metrics)) throw new ArgumentException("metrics: give at least one (e.g. 'out=Sink.input'), or name an optimizer.");
            var study = SceneStudy.Of(string.IsNullOrEmpty(root) ? null : FindObject(root), progress);
            if (horizon > 0) study.WithRunTime(horizon);   // what is checked is what runs
            var given = OptimizationParametersOf(factors);
            foreach (var p in given)
                if (!p.options && p.values.Length == 2 && double.TryParse(p.values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double from)
                    && double.TryParse(p.values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double to) && from > to)
                    warnings.Add($"'{p.path}={p.values[0]}..{p.values[1]}' is given from high to low: searched as {p.values[1]}..{p.values[0]}.");
            var ps = study.SearchOver(given);
            foreach (var p in ps)
            {
                string note = SimuLean.Optimization.Study.RangeNote(p);
                if (note != null) warnings.Add(note);
            }
            var ms = SimuLean.Optimization.StudyInputs.MetricsOf(metrics);
            foreach (var (name, path) in ms) study.Metric(name, path);
            var check = study.Check();
            if (!check.Ok) throw new ArgumentException("The search cannot run: " + string.Join(" | ", check.Errors));
            warnings.AddRange(check.Warnings);
            if (string.IsNullOrWhiteSpace(fitness))
                fitness = ms.Count == 1 ? SimuLean.Optimization.StudyOptions.NameOf(ms[0].name) : throw new ArgumentException("fitness: give the expression to maximise over the metrics " +
                                                                                   $"({string.Join(", ", ms.Select(m => SimuLean.Optimization.StudyOptions.NameOf(m.name)))}).");
            var objective = new SimulationObjective(study.Model, ps, study.Metrics, fitness)
            {
                Replications = 1, RunTime = study.EffectiveRunTime, BaseSeed = 1,
            };
            return new Optimizer.Setup
            {
                Objective = objective, Space = objective.BuildSpace(), Fitness = fitness, Algorithm = new GeneticAlgorithmSettings(),
                Settings = new OptimizationSettings { Seed = 1, Parallelism = SimuLean.Optimization.Study.DefaultThreads },
            };
        }

        /// <summary>The decision variables of <c>parameters</c>: the <c>set</c> grammar, a level <c>lo..hi</c> giving the
        /// range, two or more levels <c>a|b|c</c> the options (searched over those values only, numbers too); JSON
        /// <c>{"path": [lo, hi]}</c> is a range.</summary>
        internal static List<(string path, string[] values, bool options)> OptimizationParametersOf(string parameters)
        {
            bool json = (parameters ?? "").TrimStart().StartsWith("{") || (parameters ?? "").TrimStart().StartsWith("[");
            return SimuLean.Optimization.StudyInputs.FactorsOf(parameters).Select(f =>
            {
                if (f.levels.Length == 1 && f.levels[0].Contains(".."))
                {
                    var parts = f.levels[0].Split(new[] { ".." }, StringSplitOptions.None);
                    if (parts.Length != 2) throw new ArgumentException($"parameters: '{f.path}={f.levels[0]}' is not a range lo..hi.");
                    return (f.path, new[] { parts[0].Trim(), parts[1].Trim() }, false);
                }
                return (f.path, f.levels, !json && f.levels.Length > 1);
            }).ToList();
        }

        /// <summary>An algorithm's settings by name: the type name (with or without "Settings"), its display name, or the
        /// start or the end of either (<c>genetic</c>, <c>annealing</c>).</summary>
        internal static AlgorithmSettings AlgorithmOf(string name)
        {
            var types = TypeCache.GetTypesDerivedFrom<AlgorithmSettings>().Where(t => !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null).ToList();
            string n = name.Trim().ToLowerInvariant().Replace(" ", "");
            string Key(Type t) => t.Name.ToLowerInvariant().Replace("settings", "");
            string Display(Type t) => ((AlgorithmSettings)Activator.CreateInstance(t)).DisplayName.ToLowerInvariant().Replace(" ", "");
            var match = types.Where(t => Key(t) == n || Display(t) == n).ToList();
            if (match.Count == 0) match = types.Where(t => Key(t).StartsWith(n) || Display(t).StartsWith(n) || Display(t).EndsWith(n)).ToList();
            if (match.Count != 1)
                throw new ArgumentException($"algorithm: '{name}' is {(match.Count == 0 ? "not" : "more than")} one of " +
                                            string.Join(", ", types.Select(t => ((AlgorithmSettings)Activator.CreateInstance(t)).DisplayName)) + ".");
            return (AlgorithmSettings)Activator.CreateInstance(match[0]);
        }

        /// <summary>Writes <c>name=value;…</c> (or a JSON object) into the algorithm's public fields.</summary>
        internal static void ApplySettings(AlgorithmSettings algorithm, string settings)
        {
            if (string.IsNullOrWhiteSpace(settings)) return;
            var fields = algorithm.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            IEnumerable<(string, string)> pairs = settings.Trim().StartsWith("{")
                ? JObject.Parse(settings).Properties().Select(p => (p.Name, p.Value.Type == JTokenType.String ? (string)p.Value
                                                                     : p.Value.ToString(Newtonsoft.Json.Formatting.None)))
                : SimuLean.Optimization.StudyInputs.Pairs(settings, "algorithmSettings");
            foreach (var (name, value) in pairs)
            {
                var f = fields.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"algorithmSettings: {algorithm.DisplayName} has no '{name}' (it has " +
                                                       string.Join(", ", fields.Select(x => x.Name)) + ").");
                try { f.SetValue(algorithm, Convert.ChangeType(value, f.FieldType, CultureInfo.InvariantCulture)); }
                catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
                { throw new ArgumentException($"algorithmSettings: {name}: '{value}' is not a {f.FieldType.Name}."); }
            }
        }

        private static object OptimizeStatusOf()
        {
            var job = optimizeJob;
            if (job == null) return new { status = "none" };
            if (!job.Task.IsCompleted)
            {
                var p = job.Progress;
                return new
                {
                    status = "running",
                    search = job.Setup.Under is Tuple<int, int, string> at ? $"{at.Item3}, {at.Item1 + 1} of {at.Item2}" : null,
                    iteration = p?.Iteration ?? 0,
                    evaluations = p?.Evaluations ?? 0,
                    bestFitness = p?.BestEvaluation != null ? Finite(job.Setup.Shown(p.BestEvaluation.Fitness)) : null,
                    best = p?.Best != null ? Values(p.Best) : null,
                    seconds = Math.Round((DateTime.Now - job.Started).TotalSeconds, 1),
                };
            }
            if (job.Task.IsFaulted)
            {
                string error = job.Task.Exception?.GetBaseException().Message;
                return new { status = "failed", error, errors = new[] { error }.Concat(job.Log.Errors).ToList(), warnings = job.Log.Warnings };
            }
            // the answer is the best candidate; the rest is read from its set, so every poll says where (it may stop being last)
            var answer = job.Task.Result is JObject done ? (JObject)done.DeepClone() : JObject.FromObject(job.Task.Result);
            if ((string)answer["status"] == "completed")
                answer["page"] = JObject.FromObject(OptimizePageOf(job.Set, ResultsOutput.Last));
            return answer;
        }

        /// <summary>
        /// The <c>page</c> of a completed optimisation, as a cut study answer (<see cref="AnswerPages.Study"/>) gives it: the
        /// status holds the best candidate, and the rest — the best's KPIs with every element, resource, team and list and each
        /// run, the best distinct candidates and the convergence (<see cref="StudySpec.OptimizationExtras"/>) — is read from the
        /// published result set through <c>simulean_results action=read</c> (<c>next</c>), paged as a study. While the set is
        /// no longer the last one (another run since), there is no <c>next</c> and the note says so.
        /// </summary>
        internal static Dictionary<string, object> OptimizePageOf(SimuLean.Results.ResultSet set, SimuLean.Results.ResultSet last)
        {
            if (set == null)
                return new Dictionary<string, object>
                {
                    ["truncated"] = false,
                    ["note"] = "No result set was published (no re-run of a best candidate): the KPIs, the candidates and the history are not available.",
                };
            bool isLast = ReferenceEquals(set, last);
            const string read = "simulean_results action=read resultSet=last detail=full";
            return new Dictionary<string, object>
            {
                ["scenarios"] = set.Scenarios.Count,
                ["truncated"] = true,
                ["next"] = isLast ? read : null,
                ["note"] = "This answer gives the best candidate. Read apart, from the published result set '" + set.Name + "': its " +
                           "KPIs — model, elements, resources, teams, lists, each run — paged as a study (top / offset / sort), the best " +
                           $"candidates (candidates; top= also how many, {StudySpec.DefaultCandidates} by default) and the convergence (history): " +
                           (isLast ? "next. " : "another run has replaced it as 'last' since: simulean_results action=list names the stored sets. ") +
                           "Every number in files: simulean_results action=export formats=csv.",
            };
        }

        private static object OptimizeAnswer(OptimizationResult r, SimuLean.Results.ResultSet set, string setError, OptimizeJob job,
                                             WrittenFiles written = null, string warmup = null, object startsFrom = null)
        {
            Dictionary<string, object> files = null;
            if (written != null)
            {
                files = new Dictionary<string, object>();
                NoteWritten(written);
                if (written.Trace != null) files["trace"] = new { file = written.Trace.File, rows = written.Trace.Rows.Values.Sum() };
                if (written.Timeline != null) files["timeline"] = new { file = written.Timeline.File, rows = written.Timeline.Rows.Values.Sum() };
            }
            object best = null;
            if (r.Best != null && r.BestEvaluation != null && r.BestEvaluation.Error == null && !double.IsNegativeInfinity(r.BestEvaluation.Fitness))
            {
                var metrics = new Dictionary<string, object>();
                if (set != null)
                    foreach (string m in set.MetricNames)
                        metrics[m] = SimuLean.Optimization.StudySpec.IntervalOf(set.Runs.Where(x => x.Metrics.ContainsKey(m)).Select(x => x.Metrics[m]), 0.95, range: true);
                best = new { fitness = Finite(job.Setup.Shown(r.BestEvaluation.Fitness)), values = Values(r.Best), metrics };
            }
            return new
            {
                status = "completed",
                seconds = Math.Round((DateTime.Now - job.Started).TotalSeconds, 1),
                stopReason = r.StopReason,
                evaluations = r.Evaluations,
                failedCandidates = r.Candidates.Count(c => c.Evaluation?.Error != null),
                firstError = r.Candidates.FirstOrDefault(c => c.Evaluation?.Error != null)?.Evaluation.Error,
                startsFrom,
                best,
                algorithms = set == null ? null : StudySpec.AlgorithmsOf(set, full: false),
                resultSet = set?.Name,
                files,
                warnings = (setError != null ? new List<string> { "The best candidate's re-run failed: " + setError } : new List<string>())
                           .Concat(warmup != null ? new[] { warmup } : new string[0]).Concat(written?.Errors ?? new List<string>()).ToList(),
            };
        }

        private static Dictionary<string, string> Values(Candidate c)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i < c.Space.Count; i++) d[c.Space.Variables[i].Name] = c.DisplayText(i);
            return d;
        }
    }
}
