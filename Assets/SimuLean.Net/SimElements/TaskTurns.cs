using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Expressions;

namespace SimuLean
{
    /// <summary>Which of the tasks of an <see cref="AssemblyStation"/> goes first when several could, at equal priority.</summary>
    public enum TaskRule
    {
        /// <summary>No turn of its own: first ready, first served; at the same instant, as they are written.</summary>
        Declared,
        /// <summary>The one with the longest way to the end after it, with its own time: what it delays, the end is delayed by.</summary>
        LongestPath,
        /// <summary>The one with most time of work in all that follows it, near or far, with its own.</summary>
        MostWork,
        /// <summary>The one that most tasks follow, near or far.</summary>
        MostTasks,
        /// <summary>The shortest one.</summary>
        Shortest,
        /// <summary>The longest one.</summary>
        Longest,
    }

    /// <summary>
    /// The turns of a network of tasks: which goes first where several wait for the same people or equipment. From a list that names them in order; those
    /// that it leaves out come after, by a rule. Worked out once, from the expected times: with neither, there are no turns.
    /// </summary>
    public static class TaskTurns
    {
        /// <summary>The names of a list written <c>first &gt; second &gt; third</c>, or one per line.</summary>
        public static List<string> Names(string order)
            => (order ?? "").Split('>', '\n').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();

        /// <summary>The list of <paramref name="names"/>, as <see cref="Names"/> reads it.</summary>
        public static string Text(IEnumerable<string> names) => string.Join(" > ", names);

        /// <summary>The first of <paramref name="ids"/> that such a list cannot name, null when it can name them all.</summary>
        internal static string Unnameable(IEnumerable<string> ids) => ids.FirstOrDefault(id => id.IndexOfAny(new[] { '>', '\n' }) >= 0);

        /// <summary>The turn of each task (1 = the first), by position; null when there are none. The network names no task that is not in it.</summary>
        /// <param name="unknown">The tasks whose time is not known before the run (an expression that reads it): a rule by times counts them as 0.</param>
        internal static int[] Of(IReadOnlyList<AssemblyTaskSpec> tasks, TaskRule rule, string order, List<string> unknown = null)
        {
            var named = Names(order);
            if (tasks.Count == 0 || (rule == TaskRule.Declared && named.Count == 0)) return null;
            var place = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < tasks.Count; i++) place[tasks[i].Id] = i;
            if (named.Count > 0 && Unnameable(place.Keys) is string bad)
                throw new ArgumentException($"the task '{bad}' has '>' in its name, which separates the tasks of an order: give it another name.");
            var first = new List<int>();
            var seen = new HashSet<int>();
            foreach (string n in named)
            {
                if (!place.TryGetValue(n, out int i)) throw new ArgumentException($"the order of the tasks names '{n}', which is no task of the station.");
                if (!seen.Add(i)) throw new ArgumentException($"the order of the tasks names '{n}' twice.");
                first.Add(i);
            }
            var weight = seen.Count == tasks.Count ? new double[tasks.Count] : Weights(tasks, place, rule, unknown);
            var turns = new int[tasks.Count];
            int turn = 0;
            foreach (int i in first.Concat(Enumerable.Range(0, tasks.Count).Where(i => !seen.Contains(i)).OrderByDescending(i => weight[i]))) turns[i] = ++turn;
            return turns;
        }

        // the higher, the sooner
        private static double[] Weights(IReadOnlyList<AssemblyTaskSpec> tasks, Dictionary<string, int> place, TaskRule rule, List<string> unknown)
        {
            int n = tasks.Count;
            if (rule == TaskRule.Declared) return new double[n];
            var time = new double[n];
            for (int i = 0; i < n && rule != TaskRule.MostTasks; i++)
            {
                time[i] = Samplers.Expected(tasks[i].Duration, null, null) * (tasks[i].TimeFactor == null ? 1 : Samplers.Expected(tasks[i].TimeFactor, null, null));
                if (!double.IsNaN(time[i])) continue;
                time[i] = 0;
                unknown?.Add(tasks[i].Id);
            }
            if (rule == TaskRule.Shortest) return time.Select(t => -t).ToArray();
            if (rule == TaskRule.Longest) return time;

            // the instants: the start (2i) and the end (2i + 1) of each task, and how long after one the other may be
            var next = Enumerable.Range(0, 2 * n).Select(_ => new List<(int to, double after)>()).ToArray();
            var before = new int[2 * n];
            void Tie(int from, int to, double after) { next[from].Add((to, after)); before[to]++; }
            for (int i = 0; i < n; i++)
            {
                Tie(2 * i, 2 * i + 1, time[i]);
                foreach (string p in tasks[i].Predecessors) Tie(2 * place[p] + 1, 2 * i, 0);
                foreach (var r in tasks[i].Relations)
                    Tie(2 * place[r.Task] + (r.Type == TaskRelationType.FinishToStart || r.Type == TaskRelationType.FinishToFinish ? 1 : 0),
                        2 * i + (r.Type == TaskRelationType.FinishToFinish || r.Type == TaskRelationType.StartToFinish ? 1 : 0), r.Lag);
            }
            var sorted = new List<int>(2 * n);
            for (int k = 0; k < 2 * n; k++) if (before[k] == 0) sorted.Add(k);
            for (int k = 0; k < sorted.Count; k++) foreach (var (to, _) in next[sorted[k]]) if (--before[to] == 0) sorted.Add(to);
            if (sorted.Count < 2 * n) throw new ArgumentException("the relations of the tasks go round in a cycle: there is no order for them.");

            if (rule == TaskRule.LongestPath)
            {
                var left = new double[2 * n];
                for (int k = sorted.Count - 1; k >= 0; k--) foreach (var (to, after) in next[sorted[k]]) left[sorted[k]] = Math.Max(left[sorted[k]], after + left[to]);
                return Enumerable.Range(0, n).Select(i => left[2 * i]).ToArray();
            }

            // everything that comes after the start of a task, each once: a set of bits for each instant
            int words = (n + 63) / 64;
            var after_ = new ulong[2 * n][];
            var weight = new double[n];
            for (int k = sorted.Count - 1; k >= 0; k--)
            {
                int at = sorted[k];
                var set = after_[at] = new ulong[words];
                foreach (var (to, _) in next[at])
                {
                    for (int w = 0; w < words; w++) set[w] |= after_[to][w];
                    if (to % 2 == 0) set[to / 2 / 64] |= 1UL << (to / 2 % 64);
                }
                if (at % 2 != 0) continue;
                int i = at / 2;
                double sum = rule == TaskRule.MostWork ? time[i] : 0;
                for (int j = 0; j < n; j++)
                    if (j != i && (set[j / 64] >> (j % 64) & 1) != 0) sum += rule == TaskRule.MostWork ? time[j] : 1;
                weight[i] = sum;
            }
            return weight;
        }
    }
}
