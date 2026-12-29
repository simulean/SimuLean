using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SimuLean.Data;

namespace SimuLean.Optimization
{
    /// <summary>
    /// Several algorithms on the same problem, to know which one suits it: every search has the same number of evaluations and the
    /// same runs of each candidate, and each algorithm searches several times with other seeds, since one search says as much of its luck
    /// as of the algorithm.
    /// </summary>
    public static class AlgorithmComparison
    {
        /// <summary>The tables of a comparison: a row for each algorithm, and how its best improved with the evaluations.</summary>
        public const string SummaryTable = "algorithms", HistoryTable = "algorithm_history";

        /// <summary>One of the algorithms, by the name it is shown with.</summary>
        public sealed class Rival
        {
            public string Name;
            public Func<IOptimizationAlgorithm> Create;
        }

        /// <summary>One search of one algorithm.</summary>
        public sealed class Search
        {
            public string Algorithm;
            /// <summary>1, 2, 3…: the searches with the same number have the same seed.</summary>
            public int Number;
            public OptimizationResult Result;
        }

        /// <summary>The evaluations each search may use: as many as the algorithm that plans the fewest, or the limit of the settings when it is
        /// lower. 0: none of them says, and there is no limit.</summary>
        public static int Budget(IEnumerable<Rival> rivals, OptimizationSettings settings, SearchSpace space)
        {
            long least = settings.MaxEvaluations > 0 ? settings.MaxEvaluations : long.MaxValue;
            foreach (var r in rivals)
                if (OptimizationEngine.PlanOf(r.Create(), null, space) is (long _, long planned) && planned > 0) least = Math.Min(least, planned);
            return least == long.MaxValue ? 0 : (int)Math.Min(int.MaxValue, least);
        }

        /// <summary>How many times an algorithm searches: once when the seed changes nothing.</summary>
        public static int SearchesOf(IOptimizationAlgorithm algorithm, int searches) => algorithm is EveryCombination ? 1 : Math.Max(1, searches);

        /// <summary>Why it is too large to start, or null: one search of any of them (<see cref="OptimizationEngine.SizeProblem"/>), or all together.</summary>
        public static string SizeProblem(IReadOnlyList<Rival> rivals, int searches, IObjective objective, OptimizationSettings settings, SearchSpace space)
        {
            var each = Shared(settings, Budget(rivals, settings, space), settings.Seed);
            long all = 0, batch = 0;
            foreach (var r in rivals)
            {
                var algorithm = r.Create();
                if (OptimizationEngine.SizeProblem(algorithm, objective, each, space) is string size) return size;
                if (!(OptimizationEngine.PlanOf(algorithm, each, space) is (long iteration, long evaluations))) continue;
                all += StudyLimits.Multiply(evaluations, SearchesOf(algorithm, searches));
                batch = Math.Max(batch, iteration);
            }
            int replications = Math.Max(1, ((objective as BatchedObjective)?.Objective ?? objective as SimulationObjective)?.Replications ?? 1);
            long maxRuns = StudyLimits.Effective(settings.MaxRuns, StudyLimits.DefaultMaxRuns);
            return StudyLimits.Multiply(all, replications) <= maxRuns ? null
                : StudyLimits.TooLargeSearch("The comparison of algorithms", batch, all, replications, StudyLimits.Effective(settings.MaxScenarios, StudyLimits.DefaultMaxScenarios), maxRuns);
        }

        /// <summary>Runs every search, the first of each algorithm before the second of any: stopped halfway, what there is compares them all. A
        /// search that was stopped is the last one.</summary>
        /// <param name="progress">The search under way (from 0), how many there are, its algorithm, and its own progress.</param>
        public static List<Search> Run(SearchSpace space, IObjective objective, IReadOnlyList<Rival> rivals, int searches, OptimizationSettings settings,
                                       Action<int, int, string, OptimizationProgress> progress = null, CancellationToken cancellation = default)
        {
            if (rivals == null || rivals.Count == 0) throw new ArgumentException("There is no algorithm to compare.");
            if (SizeProblem(rivals, searches, objective, settings, space) is string size) throw new StudyTooLargeException(size);
            int budget = Budget(rivals, settings, space);
            var times = rivals.Select(r => SearchesOf(r.Create(), searches)).ToArray();
            int total = times.Sum();
            var done = new List<Search>();
            for (int number = 1; number <= times.Max(); number++)
                for (int i = 0; i < rivals.Count; i++)
                {
                    if (number > times[i]) continue;
                    if (cancellation.IsCancellationRequested && done.Count > 0) return done;
                    int at = done.Count;
                    string name = rivals[i].Name;
                    done.Add(new Search
                    {
                        Algorithm = name, Number = number,
                        Result = OptimizationEngine.Run(space, objective, rivals[i].Create(), Shared(settings, budget, settings.Seed + number - 1), p => progress?.Invoke(at, total, name, p), cancellation),
                    });
                }
            return done;
        }

        /// <summary>The search that found the best candidate; the first of them when several did.</summary>
        public static Search Best(IEnumerable<Search> searches)
        {
            Search best = null;
            foreach (var s in searches)
                if (s.Result.BestEvaluation != null && (best?.Result.BestEvaluation == null || s.Result.BestEvaluation.Fitness > best.Result.BestEvaluation.Fitness)) best = s;
                else best ??= s;
            return best;
        }

        /// <summary>The comparison as tables, the algorithm with the best mean first; none when fewer than two algorithms finished a search.</summary>
        /// <param name="negated">The fitness is written with the other sign: that of a search that minimises.</param>
        public static List<ResultTable> Tables(IEnumerable<Search> searches, bool negated = false)
        {
            var whole = searches.Where(s => s.Result.StopReason != "cancelled").GroupBy(s => s.Algorithm)
                                .Select(g => (name: g.Key, results: g.Select(s => s.Result).ToList(), traces: g.Select(s => Trace(s.Result)).ToList())).ToList();
            if (whole.Count < 2) return new List<ResultTable>();
            double Mean(IEnumerable<double> values) => values.DefaultIfEmpty(double.NaN).Average();
            double Last(double[] trace) => trace.Length > 0 ? trace[trace.Length - 1] : double.NegativeInfinity;
            object Written(double f) => double.IsNaN(f) || double.IsInfinity(f) ? null : (object)(negated ? 0 - f : f);
            whole = whole.OrderByDescending(a => Mean(a.traces.Select(Last))).ToList();   // the order given, among equals

            var summary = new ResultTable(SummaryTable, "algorithm", "searches", "mean_best", "best", "worst", "evaluations", "evaluations_to_best", "elapsed_s");
            var history = new ResultTable(HistoryTable, "algorithm", "evaluations", "mean_best", "best", "worst");
            foreach (var (name, results, traces) in whole)
            {
                var ends = traces.Select(Last).ToList();
                summary.Add(name, results.Count, Written(Mean(ends)), Written(ends.Max()), Written(ends.Min()), Mean(results.Select(r => (double)r.Evaluations)),
                            Mean(traces.Select(t => (double)(Array.IndexOf(t, Last(t)) + 1))), Mean(results.Select(r => r.Seconds)));
                int length = traces.Max(t => t.Length);
                double before = double.NaN;
                for (int e = 0; e < length; e++)
                {
                    var now = traces.Select(t => t.Length == 0 ? double.NegativeInfinity : t[Math.Min(e, t.Length - 1)]).ToList();
                    double mean = Mean(now);
                    // where it changes, and its end; nothing until every search has a valid candidate
                    if (double.IsInfinity(mean) || mean == before && e < length - 1) continue;
                    history.Add(name, e + 1, Written(mean), Written(now.Max()), Written(now.Min()));
                    before = mean;
                }
            }
            return new List<ResultTable> { summary, history };
        }

        // the best fitness after each evaluation
        private static double[] Trace(OptimizationResult result)
        {
            var trace = new double[result.Candidates.Count];
            double best = double.NegativeInfinity;
            for (int i = 0; i < trace.Length; i++) trace[i] = best = Math.Max(best, result.Candidates[i].Evaluation?.Fitness ?? double.NegativeInfinity);
            return trace;
        }

        private static OptimizationSettings Shared(OptimizationSettings s, int budget, int seed) => new OptimizationSettings
        {
            MaxEvaluations = budget, MaxSeconds = s.MaxSeconds, Parallelism = s.Parallelism, Seed = seed, MaxScenarios = s.MaxScenarios, MaxRuns = s.MaxRuns,
        };
    }
}
