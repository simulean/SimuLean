using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SimuLean.Stochastics.Streams;

namespace SimuLean.Optimization
{
    /// <summary>The result of evaluating one candidate. Algorithms <b>maximise</b> <see cref="Fitness"/>.</summary>
    public sealed class Evaluation
    {
        public double Fitness { get; set; }
        /// <summary>Observed values (e.g. throughput, utilisation) for reports.</summary>
        public Dictionary<string, double> Metrics { get; } = new Dictionary<string, double>();
        /// <summary>Each replication's value of every metric, in seed order (the mean is <see cref="Metrics"/>); may be empty.</summary>
        public Dictionary<string, List<double>> MetricValues { get; } = new Dictionary<string, List<double>>();
        /// <summary>Not null when the evaluation failed (its fitness is then −∞).</summary>
        public string Error { get; set; }

        public static Evaluation Failed(string error) => new Evaluation { Fitness = double.NegativeInfinity, Error = error };
    }

    /// <summary>What is being optimised: evaluates a candidate. Called from several threads at once — keep it stateless.</summary>
    public interface IObjective
    {
        Evaluation Evaluate(Candidate candidate);
    }

    /// <summary>
    /// An objective that evaluates a whole batch of candidates at once (a generation sent to the
    /// out-of-editor runner, <see cref="BatchedObjective"/>). <see cref="OptimizationRun.Evaluate(IReadOnlyList{Candidate})"/>
    /// uses it instead of one <see cref="IObjective.Evaluate"/> per candidate; a candidate it could not evaluate (cancelled)
    /// is null.
    /// </summary>
    public interface IBatchObjective : IObjective
    {
        IReadOnlyList<Evaluation> EvaluateAll(IReadOnlyList<Candidate> candidates, int parallelism, CancellationToken cancellation);
    }

    /// <summary>
    /// A <see cref="SimulationObjective"/> whose batches run through a function (e.g. in the out-of-editor runner): one
    /// <see cref="StudyBatch"/> per batch of candidates (<see cref="SimulationObjective.BatchFor"/>), the evaluations rebuilt
    /// from its runs (<see cref="SimulationObjective.EvaluationFrom"/>) — the same evaluations as evaluating each candidate.
    /// </summary>
    public sealed class BatchedObjective : IBatchObjective
    {
        private readonly SimulationObjective inner;
        private readonly Func<StudyBatch, CancellationToken, SimuLean.Results.ResultSet> run;

        public BatchedObjective(SimulationObjective objective, Func<StudyBatch, CancellationToken, SimuLean.Results.ResultSet> run)
        {
            inner = objective ?? throw new ArgumentNullException(nameof(objective));
            this.run = run ?? throw new ArgumentNullException(nameof(run));
        }

        public SimulationObjective Objective => inner;

        public Evaluation Evaluate(Candidate candidate) => inner.Evaluate(candidate);

        public IReadOnlyList<Evaluation> EvaluateAll(IReadOnlyList<Candidate> candidates, int parallelism, CancellationToken cancellation)
        {
            var batch = inner.BatchFor(candidates);
            batch.Threads = Math.Max(1, parallelism);
            // the search's size was checked before it started (OptimizationEngine.SizeProblem, its own limits)
            batch.MaxRuns = Math.Max(StudyLimits.DefaultMaxRuns, batch.RunTotal);
            var set = run(batch, cancellation);
            var byScenario = new Dictionary<string, List<SimuLean.Results.ResultRun>>();
            foreach (var r in set.Runs)
            {
                if (!byScenario.TryGetValue(r.Scenario, out var list)) byScenario[r.Scenario] = list = new List<SimuLean.Results.ResultRun>();
                list.Add(r);
            }
            var result = new Evaluation[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
                result[i] = inner.EvaluationFrom(candidates[i], byScenario.TryGetValue(batch.Scenarios[i].Name, out var runs) ? runs : new List<SimuLean.Results.ResultRun>());
            return result;
        }
    }

    /// <summary>
    /// A search strategy (genetic algorithm, random search, a metaheuristics library…). It proposes candidates and asks
    /// the <see cref="OptimizationRun"/> to evaluate them; the run gives every algorithm the same services — parallel
    /// evaluation, caching, budget, cancellation, the best solution and the history — so a new algorithm only writes
    /// its search logic. Plug one in by implementing this interface.
    /// </summary>
    public interface IOptimizationAlgorithm
    {
        string Name { get; }

        /// <summary>Searches until <see cref="OptimizationRun.ShouldStop"/> (or its own end), calling
        /// <see cref="OptimizationRun.EndIteration"/> after each iteration.</summary>
        void Run(OptimizationRun run);
    }

    /// <summary>Settings common to every algorithm.</summary>
    public sealed class OptimizationSettings
    {
        /// <summary>Stop after this many evaluations (0 = no limit; the algorithm's own end).</summary>
        public int MaxEvaluations { get; set; }
        /// <summary>Stop after this wall-clock time in seconds (0 = no limit).</summary>
        public double MaxSeconds { get; set; }
        /// <summary>Candidates evaluated at once (1 = sequential).</summary>
        public int Parallelism { get; set; } = 1;
        /// <summary>Seed of the algorithm's random decisions (same seed + same objective = same search).</summary>
        public int Seed { get; set; } = 1;
        /// <summary>Candidates one iteration may build and evaluate at once (a generation, a batch: a batch of scenarios;
        /// ≤ 0 = <see cref="StudyLimits.DefaultMaxScenarios"/>).</summary>
        public long MaxScenarios { get; set; } = StudyLimits.DefaultMaxScenarios;
        /// <summary>Runs (candidates × replications) one iteration, and the whole search as planned, may make (≤ 0 =
        /// <see cref="StudyLimits.DefaultMaxRuns"/>).</summary>
        public long MaxRuns { get; set; } = StudyLimits.DefaultMaxRuns;
    }

    /// <summary>One point of the history: after an iteration.</summary>
    public struct ProgressPoint
    {
        public int Iteration;
        public int Evaluations;
        public double BestFitness;
        public double Seconds;
    }

    /// <summary>Progress reported after every iteration.</summary>
    public sealed class OptimizationProgress
    {
        public int Iteration { get; internal set; }
        public int Evaluations { get; internal set; }
        public double Seconds { get; internal set; }
        public Candidate Best { get; internal set; }
        public Evaluation BestEvaluation { get; internal set; }
    }

    /// <summary>One simulated candidate of an optimisation: its iteration, the value of each decision variable (as text),
    /// its evaluation (fitness, metric means and per-replication values, or the error).</summary>
    public sealed class EvaluatedCandidate
    {
        public int Iteration { get; set; }
        public List<KeyValuePair<string, string>> Values { get; } = new List<KeyValuePair<string, string>>();
        public Evaluation Evaluation { get; set; }
    }

    public sealed class OptimizationResult
    {
        public string Algorithm { get; internal set; }
        public Candidate Best { get; internal set; }
        public Evaluation BestEvaluation { get; internal set; }
        public int Evaluations { get; internal set; }
        public double Seconds { get; internal set; }
        public string StopReason { get; internal set; }
        public List<ProgressPoint> History { get; } = new List<ProgressPoint>();
        /// <summary>Every candidate simulated, in evaluation order (kept in the results store, as optimisation
        /// tools keep them) — cache hits are not repeated.</summary>
        public List<EvaluatedCandidate> Candidates { get; } = new List<EvaluatedCandidate>();

        /// <summary>The candidates as result-set rows (<see cref="SimuLean.Results.ResultSet.Candidates"/>).</summary>
        public void CopyCandidatesTo(SimuLean.Results.ResultSet set)
        {
            foreach (var c in Candidates)
            {
                var row = new SimuLean.Results.ResultCandidate { Iteration = c.Iteration, Fitness = c.Evaluation?.Fitness ?? double.NaN, Error = c.Evaluation?.Error };
                row.Parameters.AddRange(c.Values);
                if (c.Evaluation != null) foreach (var kv in c.Evaluation.Metrics) row.Metrics[kv.Key] = kv.Value;
                set.Candidates.Add(row);
            }
        }
    }

    /// <summary>
    /// The services an algorithm uses during one optimisation: the space, a seeded random engine, evaluation of
    /// candidates (in parallel, cached — a candidate seen before is not simulated again —, counted against the budget),
    /// the stop conditions, the best candidate so far and the progress history.
    /// </summary>
    public sealed class OptimizationRun
    {
        private readonly IObjective objective;
        private readonly Dictionary<string, Evaluation> cache = new Dictionary<string, Evaluation>();
        private readonly object sync = new object();
        private readonly Stopwatch watch = new Stopwatch();
        private readonly Action<OptimizationProgress> progress;
        private readonly CancellationToken cancellation;
        private int iteration;

        public SearchSpace Space { get; }
        public OptimizationSettings Settings { get; }
        /// <summary>The algorithm's random engine (seeded with <see cref="OptimizationSettings.Seed"/>).</summary>
        public IRandomEngine Random { get; }
        public int Evaluations { get; private set; }
        public Candidate Best { get; private set; }
        public Evaluation BestEvaluation { get; private set; }
        public OptimizationResult Result { get; } = new OptimizationResult();

        internal OptimizationRun(SearchSpace space, IObjective objective, OptimizationSettings settings,
                                 Action<OptimizationProgress> progress, CancellationToken cancellation)
        {
            Space = space; this.objective = objective; Settings = settings;
            this.progress = progress; this.cancellation = cancellation;
            Random = new DefaultRandomEngine(settings.Seed);
            watch.Start();
        }

        public double Seconds => watch.Elapsed.TotalSeconds;

        /// <summary>True when the budget (evaluations, time) is spent or the run was cancelled.</summary>
        public bool ShouldStop => StopReason() != null;

        /// <summary>Evaluations still allowed (int.MaxValue without a limit).</summary>
        public int RemainingEvaluations => Settings.MaxEvaluations > 0 ? Math.Max(0, Settings.MaxEvaluations - Evaluations) : int.MaxValue;

        /// <summary>
        /// Evaluates the candidates (in parallel up to <see cref="OptimizationSettings.Parallelism"/>); candidates already
        /// evaluated come from the cache. Beyond the evaluation budget the remaining ones are not simulated (null).
        /// </summary>
        public IReadOnlyList<Evaluation> Evaluate(IReadOnlyList<Candidate> candidates)
        {
            var results = new Evaluation[candidates.Count];
            var todo = new List<int>();
            var firstOfKey = new Dictionary<string, int>();
            lock (sync)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    string k = candidates[i].Key;
                    if (cache.TryGetValue(k, out Evaluation e)) results[i] = e;
                    else if (!firstOfKey.ContainsKey(k) && todo.Count < RemainingEvaluations && !cancellation.IsCancellationRequested)
                    {
                        firstOfKey[k] = i;
                        todo.Add(i);
                    }
                }
            }

            Action<int> one = i =>
            {
                // the time limit and a cancellation stop the batch too (they were checked only between batches: a Stop
                // waited for the whole generation); a candidate not evaluated stays null
                if (ShouldStop) return;
                Evaluation e;
                try { e = objective.Evaluate(candidates[i]) ?? Evaluation.Failed("no evaluation"); }
                catch (Exception ex) { e = Evaluation.Failed(ex.GetType().Name + ": " + ex.Message); }
                // no fitness (NaN: e.g. a makespan not reached) is the worst, never the best: x > NaN is always false,
                // so a NaN first evaluation could never be replaced
                if (double.IsNaN(e.Fitness))
                {
                    e.Fitness = double.NegativeInfinity;
                    if (e.Error == null) e.Error = "the fitness is not a number (a metric was not reached?)";
                }
                results[i] = e;
            };
            if (objective is IBatchObjective batched && todo.Count > 0 && !ShouldStop)
            {
                // the whole batch at once (the out-of-editor runner); the time limit is checked between batches
                IReadOnlyList<Evaluation> all;
                try { all = batched.EvaluateAll(todo.Select(i => candidates[i]).ToList(), Settings.Parallelism, cancellation); }
                catch (OperationCanceledException) { all = new Evaluation[todo.Count]; }
                catch (Exception ex) { all = todo.Select(_ => Evaluation.Failed(ex.GetType().Name + ": " + ex.Message)).ToList(); }
                for (int t = 0; t < todo.Count; t++)
                {
                    var e = all[t];
                    if (e != null && double.IsNaN(e.Fitness))
                    {
                        e.Fitness = double.NegativeInfinity;
                        if (e.Error == null) e.Error = "the fitness is not a number (a metric was not reached?)";
                    }
                    results[todo[t]] = e;
                }
            }
            else if (Settings.Parallelism > 1 && todo.Count > 1)
                Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Settings.Parallelism }, one);
            else
                foreach (int i in todo) one(i);

            // a planner that failed says nothing of the candidate, and may depend on the machine (it was late, or is not on it): to
            // take the candidate for a bad one would give another best solution here than there
            foreach (int i in todo)
                if (results[i]?.Error?.StartsWith(nameof(SimuLean.Planning.PlannerException) + ": ", StringComparison.Ordinal) == true)
                    throw new InvalidOperationException("The search ends because a planner failed (" + string.Join(", ", Enumerable.Range(0, Space.Count).Select(v => Space.Variables[v].Name + " = " + candidates[i].Text(v))) +
                                                        "): " + results[i].Error.Substring(nameof(SimuLean.Planning.PlannerException).Length + 2));

            lock (sync)
            {
                foreach (int i in todo)
                {
                    if (results[i] == null) continue;   // not evaluated (stopped): neither cached nor counted
                    cache[candidates[i].Key] = results[i];
                    Evaluations++;
                    var record = new EvaluatedCandidate { Iteration = iteration + 1, Evaluation = results[i] };
                    for (int v = 0; v < Space.Count; v++) record.Values.Add(new KeyValuePair<string, string>(Space.Variables[v].Name, candidates[i].Text(v)));
                    Result.Candidates.Add(record);
                    if (BestEvaluation == null || results[i].Fitness > BestEvaluation.Fitness)
                    {
                        BestEvaluation = results[i];
                        Best = candidates[i].Clone();
                    }
                }
                // duplicates inside the batch share the first one's evaluation
                for (int i = 0; i < candidates.Count; i++)
                    if (results[i] == null && firstOfKey.TryGetValue(candidates[i].Key, out int f)) results[i] = results[f];
            }
            return results;
        }

        public Evaluation Evaluate(Candidate candidate) => Evaluate(new[] { candidate })[0];

        /// <summary>Records the end of an iteration (history point) and reports progress.</summary>
        public void EndIteration()
        {
            iteration++;
            var point = new ProgressPoint { Iteration = iteration, Evaluations = Evaluations, BestFitness = BestEvaluation?.Fitness ?? double.NegativeInfinity, Seconds = Seconds };
            Result.History.Add(point);
            progress?.Invoke(new OptimizationProgress
            {
                Iteration = iteration, Evaluations = Evaluations, Seconds = point.Seconds, Best = Best, BestEvaluation = BestEvaluation,
            });
        }

        // ── helpers for algorithms ────────────────────────────────────────────

        /// <summary>A uniformly random candidate.</summary>
        public Candidate RandomCandidate()
        {
            var c = new Candidate(Space);
            for (int i = 0; i < Space.Count; i++)
            {
                var v = Space.Variables[i];
                switch (v.Kind)
                {
                    case VariableKind.Integer:
                    case VariableKind.Choice:
                        if (v.Length == 1) c.SetNumber(i, RandomInt((int)v.Min, (int)v.Max));
                        else { var x = new double[v.Length]; for (int k = 0; k < x.Length; k++) x[k] = RandomInt((int)v.Min, (int)v.Max); c.SetValues(i, x); }
                        break;
                    case VariableKind.Real:
                        if (v.Length == 1) c.SetNumber(i, v.Min + Random.NextDouble() * (v.Max - v.Min));
                        else { var x = new double[v.Length]; for (int k = 0; k < x.Length; k++) x[k] = v.Min + Random.NextDouble() * (v.Max - v.Min); c.SetValues(i, x); }
                        break;
                    case VariableKind.Permutation: c.SetVector(i, RandomPermutation(v.Length)); break;
                    case VariableKind.Binary:
                        var bits = new int[v.Length];
                        for (int k = 0; k < bits.Length; k++) bits[k] = Random.NextDouble() < 0.5 ? 1 : 0;
                        c.SetVector(i, bits);
                        break;
                }
            }
            return c;
        }

        // The values to try first that were already given out.
        private int startsGiven;

        /// <summary><paramref name="count"/> candidates to begin with: random ones, of which as many as there are, and half of them when there are other
        /// decisions, have a value that the space says to try first (<see cref="SearchSpace.Starts"/>), each in turn. Asked for more, those that are left; then just random ones.</summary>
        public List<Candidate> FirstCandidates(int count)
        {
            var first = new List<Candidate>(count);
            for (int i = 0; i < count; i++) first.Add(RandomCandidate());
            var starts = Space.Starts;
            // with other decisions a value is worth trying with several of their values; alone, once
            int left = starts.Count - startsGiven;
            int tries = left <= 0 ? 0 : Math.Min(count, startsGiven == 0 && Space.Count > 1 ? Math.Max(left, count / 2) : left);
            for (int i = 0; i < tries; i++, startsGiven++) first[i].SetValues(starts[startsGiven % starts.Count].variable, starts[startsGiven % starts.Count].value);
            return first;
        }

        /// <summary>A random whole number in [min, max] (both included).</summary>
        public int RandomInt(int min, int max) => min >= max ? min : Random.NextInt(min, max + 1);

        public int[] RandomPermutation(int n)
        {
            var p = new int[n];
            for (int i = 0; i < n; i++) p[i] = i;
            for (int i = n - 1; i > 0; i--) { int j = RandomInt(0, i); int t = p[i]; p[i] = p[j]; p[j] = t; }
            return p;
        }

        internal string StopReason()
        {
            if (cancellation.IsCancellationRequested) return "cancelled";
            if (Settings.MaxEvaluations > 0 && Evaluations >= Settings.MaxEvaluations) return "evaluation budget";
            if (Settings.MaxSeconds > 0 && Seconds >= Settings.MaxSeconds) return "time limit";
            return null;
        }
    }

    /// <summary>Entry point: runs an algorithm on a problem.</summary>
    public static class OptimizationEngine
    {
        public static OptimizationResult Run(SearchSpace space, IObjective objective, IOptimizationAlgorithm algorithm,
                                             OptimizationSettings settings = null, Action<OptimizationProgress> progress = null,
                                             CancellationToken cancellation = default)
        {
            if (space == null || space.Count == 0) throw new ArgumentException("The search space has no decision variables.");
            if (objective == null) throw new ArgumentNullException(nameof(objective));
            if (algorithm == null) throw new ArgumentNullException(nameof(algorithm));
            settings = settings ?? new OptimizationSettings();
            string size = SizeProblem(algorithm, objective, settings, space);
            if (size != null) throw new StudyTooLargeException(size);
            var run = new OptimizationRun(space, objective, settings, progress, cancellation);
            algorithm.Run(run);
            var r = run.Result;
            r.Algorithm = algorithm.Name;
            r.Best = run.Best;
            r.BestEvaluation = run.BestEvaluation;
            r.Evaluations = run.Evaluations;
            r.Seconds = run.Seconds;
            r.StopReason = run.StopReason() ?? "finished";
            return r;
        }

        /// <summary>
        /// Why a search is too large to start, or null — known before the algorithm allocates anything
        /// (<see cref="IPlannedSearch"/>): one iteration's candidates past <see cref="OptimizationSettings.MaxScenarios"/>, or
        /// its runs (candidates × the objective's replications) or the whole search's as planned (its own end, capped by
        /// <see cref="OptimizationSettings.MaxEvaluations"/>) past <see cref="OptimizationSettings.MaxRuns"/>. An algorithm that
        /// does not say what it plans is not checked; one whose size depends on the space (<see cref="IPlannedOverSpace"/>) needs <paramref name="space"/>.
        /// </summary>
        public static string SizeProblem(IOptimizationAlgorithm algorithm, IObjective objective, OptimizationSettings settings, SearchSpace space = null)
        {
            if (settings == null || !(PlanOf(algorithm, settings, space) is (long batch, long evaluations))) return null;
            long maxScenarios = StudyLimits.Effective(settings.MaxScenarios, StudyLimits.DefaultMaxScenarios);
            long maxRuns = StudyLimits.Effective(settings.MaxRuns, StudyLimits.DefaultMaxRuns);
            var simulation = objective as SimulationObjective ?? (objective as BatchedObjective)?.Objective;
            int replications = Math.Max(1, simulation?.Replications ?? 1);
            if (batch <= maxScenarios && StudyLimits.Multiply(batch, replications) <= maxRuns && StudyLimits.Multiply(evaluations, replications) <= maxRuns)
                return null;
            return StudyLimits.TooLargeSearch(algorithm.Name, batch, evaluations, replications, maxScenarios, maxRuns);
        }

        /// <summary>The candidates of the largest iteration and of the whole search, at most, under the evaluation budget; null when
        /// the algorithm does not say (or says it only of a <paramref name="space"/> and there is none).</summary>
        public static (long iteration, long evaluations)? PlanOf(IOptimizationAlgorithm algorithm, OptimizationSettings settings, SearchSpace space)
        {
            long batch, evaluations;
            if (algorithm is IPlannedOverSpace over && space != null) { batch = over.LargestIterationOver(space); evaluations = over.PlannedOver(space); }
            else if (algorithm is IPlannedSearch planned) { batch = planned.LargestIteration; evaluations = planned.PlannedEvaluations; }
            else return null;
            if (settings != null && settings.MaxEvaluations > 0) { evaluations = Math.Min(evaluations, settings.MaxEvaluations); batch = Math.Min(batch, settings.MaxEvaluations); }
            return (batch, evaluations);
        }
    }
}
