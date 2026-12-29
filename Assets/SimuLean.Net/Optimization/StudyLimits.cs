using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimuLean.Optimization
{
    /// <summary>
    /// The size a study, an experiment or an optimisation may reach before anything is enumerated or allocated: its
    /// scenarios (a full factorial multiplies the factors' levels) and its runs (scenarios × replications). Counted with
    /// saturating arithmetic (<see cref="Multiply"/>, <see cref="Add"/>: a count past <see cref="long.MaxValue"/> stays
    /// there), checked before the scenario list exists, and refused above the limit with a message that says the count, the
    /// limit, what multiplies it and how to reduce it (<see cref="TooManyScenarios"/>, <see cref="TooManyRuns"/>).
    /// <para><b>Defaults</b> — <see cref="DefaultMaxScenarios"/> = 10 000 and <see cref="DefaultMaxRuns"/> = 100 000: a
    /// scenario is a copy of the model's config (tens of KB to a few MB for a large model) while its batch is built, and a
    /// run keeps its metrics and, by default, every statistic (tens of KB): 10 000 scenarios and 100 000 runs stay within a few
    /// GB on a workstation, and 100 000 runs of a second each on 8 threads take about 3.5 hours — a deliberate study. Raise
    /// them on purpose: a command's <c>maxScenarios</c> / <c>maxRuns</c>, a study file's <c>MaxScenarios</c> /
    /// <c>MaxRuns</c>, the project settings (the SimuLean window ▸ Settings), or <see cref="Study.MaxScenarios"/> /
    /// <see cref="Study.MaxRuns"/> from code.</para>
    /// </summary>
    public static class StudyLimits
    {
        /// <summary>Scenarios a study may have by default.</summary>
        public const long DefaultMaxScenarios = 10_000;
        /// <summary>Runs (scenarios × replications) a study may have by default.</summary>
        public const long DefaultMaxRuns = 100_000;
        /// <summary>A <c>where</c> filter walks every combination of the factors: at most this many times the scenario
        /// limit (1 000 000 by default), walked lazily, never held.</summary>
        public const long FilterWalkFactor = 100;
        /// <summary>The factors named in a refusal (those with the most levels).</summary>
        public const int FactorsNamed = 5;

        /// <summary>A limit as given (≤ 0 = the default).</summary>
        public static long Effective(long limit, long fallback) => limit > 0 ? limit : fallback;

        /// <summary><paramref name="a"/> × <paramref name="b"/> for counts (≥ 0), <see cref="long.MaxValue"/> when it
        /// overflows.</summary>
        public static long Multiply(long a, long b)
        {
            if (a <= 0 || b <= 0) return 0;
            return a > long.MaxValue / b ? long.MaxValue : a * b;
        }

        /// <summary><paramref name="a"/> + <paramref name="b"/> for counts (≥ 0), <see cref="long.MaxValue"/> when it
        /// overflows.</summary>
        public static long Add(long a, long b)
        {
            if (a < 0) a = 0;
            if (b < 0) b = 0;
            return a > long.MaxValue - b ? long.MaxValue : a + b;
        }

        /// <summary>A count as written in a message: <c>4,294,967,296</c>, or "more than 9.2 × 10^18" when it saturated.</summary>
        public static string Count(long n)
            => n == long.MaxValue ? "more than 9.2 × 10^18" : n.ToString("#,0", CultureInfo.InvariantCulture);

        /// <summary>How a limit is raised on purpose (the end of every refusal).</summary>
        public const string HowToRaise =
            "A larger study on purpose: maxScenarios= / maxRuns= on the command (a study file's MaxScenarios / MaxRuns, the " +
            "Experimenter's or the project settings' limits).";

        /// <summary>
        /// The refusal of a study with more scenarios than <paramref name="limit"/>: the count, the limit, the factors that
        /// multiply it most (<paramref name="factors"/>: label and level count, a full factorial) or the explicit scenarios
        /// given, and how to reduce it.
        /// </summary>
        public static string TooManyScenarios(long count, long limit, IReadOnlyList<(string label, int levels)> factors, bool explicitScenarios,
                                              string what = null)
        {
            bool factorial = !explicitScenarios && factors != null && factors.Count > 0;
            if (what == null && !factorial) what = $"{Count(count)} scenarios given";
            else if (what == null)
            {
                var most = factors.Select((f, i) => (f.label, f.levels, i)).OrderByDescending(f => f.levels).ThenBy(f => f.i).ToList();
                var named = most.Take(FactorsNamed).Select(f => $"{f.label} ({f.levels} levels)").ToList();
                int rest = most.Count - named.Count;
                string others = rest > 0 ? $" and {rest} more with {most.Skip(FactorsNamed).Max(f => f.levels)} levels or fewer" : "";
                what = $"{Count(count)} scenarios (the full factorial of {factors.Count} factors: every combination of their levels)" +
                       $"; the factors that multiply it most: {string.Join(", ", named)}{others}";
            }
            // a filter walks every combination: offered only while there are few enough to walk
            string filter = factorial && count <= Multiply(limit, FilterWalkFactor) ? ", a where= filter on the combinations" : "";
            return $"The study is too large: {what}, over the limit of {Count(limit)} scenarios. Nothing was enumerated. " +
                   "To reduce it: fewer levels per factor, fewer factors (screen them first: one study per factor, or explicit " +
                   $"scenarios= that change one factor at a time from a base case){filter}, a design that picks a few of the " +
                   "combinations (design=fractional with two levels per factor, design=lhs:n over ranges), or a sampled search " +
                   "(simulean_optimize_start algorithm=random over the same factors as ranges). " + HowToRaise;
        }

        /// <summary>The refusal of a study with more runs (scenarios × replications) than <paramref name="limit"/>.</summary>
        public static string TooManyRuns(long scenarios, long runs, long limit, int replications, bool ownReplications)
            => $"The study is too large: {Count(scenarios)} scenarios × " +
               (ownReplications ? "their replications" : $"{replications.ToString(CultureInfo.InvariantCulture)} replications") +
               $" = {Count(runs)} runs, over the limit of {Count(limit)} runs. Nothing was enumerated. To reduce it: fewer " +
               "replications (a confidence interval narrows with their square root: 4 times the replications halve it), or fewer " +
               "scenarios. " + HowToRaise;

        /// <summary>The refusal of a <c>where</c> filter over more combinations than it may walk.</summary>
        public static string TooManyToFilter(long combinations, long walkLimit)
            => $"where: the factors make {Count(combinations)} combinations, more than the {Count(walkLimit)} a filter walks " +
               $"({FilterWalkFactor.ToString(CultureInfo.InvariantCulture)} × maxScenarios). Nothing was enumerated. Give fewer " +
               "levels or factors, or explicit scenarios=. " + HowToRaise;

        /// <summary>The refusal of an optimisation whose one iteration (a generation, a batch) or whole search is larger than
        /// the limits: the candidates of one iteration are a batch of scenarios, each candidate's replications its runs.</summary>
        public static string TooLargeSearch(string algorithm, long batch, long evaluations, int replications, long maxScenarios, long maxRuns)
        {
            long batchRuns = Multiply(batch, Math.Max(1, replications));
            long runs = Multiply(evaluations, Math.Max(1, replications));
            var parts = new List<string>();
            if (batch > maxScenarios) parts.Add($"{Count(batch)} candidates in one iteration, over the limit of {Count(maxScenarios)} scenarios");
            else if (batchRuns > maxRuns) parts.Add($"{Count(batch)} candidates × {replications} replications = {Count(batchRuns)} runs in one iteration, over the limit of {Count(maxRuns)} runs");
            if (runs > maxRuns) parts.Add($"up to {Count(evaluations)} candidates × {replications} replications = {Count(runs)} runs in all, over the limit of {Count(maxRuns)} runs");
            return $"The search is too large ({algorithm}): {string.Join("; ", parts)}. Nothing was run. To reduce it: a smaller " +
                   "population / batch, fewer generations or samples, narrower ranges, maxEvaluations=, or fewer replications. " + HowToRaise;
        }
    }

    /// <summary>A study that exceeds its limits (<see cref="StudyLimits"/>): refused before anything is enumerated.</summary>
    public sealed class StudyTooLargeException : ArgumentException
    {
        public StudyTooLargeException(string message) : base(message) { }
    }

    /// <summary>
    /// What an algorithm will evaluate at most, known before it starts: the candidates of its largest iteration (a
    /// generation, a batch: built and held at once) and in all (its own end; the run's evaluation budget may stop it
    /// earlier). <see cref="OptimizationEngine.Run"/> refuses a search past the limits (<see cref="StudyLimits"/>) before
    /// the algorithm allocates anything.
    /// </summary>
    public interface IPlannedSearch
    {
        long LargestIteration { get; }
        long PlannedEvaluations { get; }
    }

    /// <summary>As <see cref="IPlannedSearch"/>, for an algorithm whose size depends on what is searched (every combination).</summary>
    public interface IPlannedOverSpace
    {
        long LargestIterationOver(SearchSpace space);
        long PlannedOver(SearchSpace space);
    }
}
