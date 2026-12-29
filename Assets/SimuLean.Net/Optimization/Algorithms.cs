using System;
using System.Collections.Generic;

namespace SimuLean.Optimization
{
    /// <summary>
    /// Uniform random sampling of the space, in batches: the baseline any algorithm must beat, and a reasonable choice
    /// for small spaces. Stops after <see cref="Samples"/> evaluations (or the run's budget).
    /// </summary>
    public sealed class RandomSearch : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Random search";

        /// <summary>A batch is built and evaluated at once.</summary>
        public long LargestIteration => Math.Max(1, Math.Min(BatchSize, Samples));
        public long PlannedEvaluations => Math.Max(0, Samples);

        /// <summary>Candidates to evaluate.</summary>
        public int Samples { get; set; } = 100;

        /// <summary>Candidates per iteration (one progress point each).</summary>
        public int BatchSize { get; set; } = 10;

        public void Run(OptimizationRun run)
        {
            int done = 0;
            long attempts = 0;
            while (done < Samples && !run.ShouldStop && attempts < StudyLimits.Multiply(Samples, 20))
            {
                int n = Math.Min(Math.Max(1, BatchSize), Samples - done);
                var batch = run.FirstCandidates(n);
                int before = run.Evaluations;
                run.Evaluate(batch);
                done += Math.Max(1, run.Evaluations - before);   // repeated points cost nothing; avoid looping forever
                attempts += n;
                run.EndIteration();
            }
        }
    }

    /// <summary>
    /// Genetic algorithm for mixed spaces (integers, reals — single or vectors —, choices, permutations, binary
    /// vectors), reproducible with the run's seed: tournament selection, elitism, and per-variable operators — uniform /
    /// blend crossover and step / Gaussian mutation for numbers (per component for vectors), a parent's option and a
    /// different option for choices, order crossover (OX) and swap mutation for permutations, uniform crossover and bit
    /// flips for binary vectors. One iteration = one generation.
    /// </summary>
    public sealed class GeneticOptimizer : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Genetic algorithm";

        /// <summary>A generation is built and evaluated at once.</summary>
        public long LargestIteration => Math.Max(2, PopulationSize);
        public long PlannedEvaluations => StudyLimits.Multiply(LargestIteration, Math.Max(1, Generations));

        public int PopulationSize { get; set; } = 30;
        public int Generations { get; set; } = 50;
        /// <summary>Probability that two parents are crossed (else the child copies the first parent).</summary>
        public double CrossoverRate { get; set; } = 0.9;
        /// <summary>Probability that each variable of a child is mutated.</summary>
        public double MutationRate { get; set; } = 0.15;
        /// <summary>Best candidates copied unchanged to the next generation.</summary>
        public int Elites { get; set; } = 2;
        public int TournamentSize { get; set; } = 3;

        public void Run(OptimizationRun run)
        {
            int size = Math.Max(2, PopulationSize);
            var population = run.FirstCandidates(size);
            var fitness = Fitness(run.Evaluate(population));
            run.EndIteration();

            for (int g = 1; g < Generations && !run.ShouldStop; g++)
            {
                var order = Ranking(fitness);
                var next = new List<Candidate>(size);
                for (int e = 0; e < Math.Min(Elites, size); e++) next.Add(population[order[e]]);
                while (next.Count < size)
                {
                    Candidate a = population[Tournament(run, fitness)], b = population[Tournament(run, fitness)];
                    Candidate child = run.Random.NextDouble() < CrossoverRate ? Cross(run, a, b) : a.Clone();
                    Mutate(run, child);
                    next.Add(child);
                }
                population = next;
                fitness = Fitness(run.Evaluate(population));
                run.EndIteration();
            }
        }

        private static double[] Fitness(IReadOnlyList<Evaluation> evals)
        {
            var f = new double[evals.Count];
            for (int i = 0; i < f.Length; i++) f[i] = evals[i]?.Fitness ?? double.NegativeInfinity;   // beyond the budget
            return f;
        }

        private static int[] Ranking(double[] fitness)
        {
            var idx = new int[fitness.Length];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            Array.Sort(idx, (x, y) => { int c = fitness[y].CompareTo(fitness[x]); return c != 0 ? c : x.CompareTo(y); });
            return idx;
        }

        private int Tournament(OptimizationRun run, double[] fitness)
        {
            int best = run.RandomInt(0, fitness.Length - 1);
            for (int k = 1; k < Math.Max(1, TournamentSize); k++)
            {
                int c = run.RandomInt(0, fitness.Length - 1);
                if (fitness[c] > fitness[best]) best = c;
            }
            return best;
        }

        private static Candidate Cross(OptimizationRun run, Candidate a, Candidate b)
        {
            var child = a.Clone();
            for (int i = 0; i < run.Space.Count; i++)
            {
                var v = run.Space.Variables[i];
                switch (v.Kind)
                {
                    case VariableKind.Integer:
                    case VariableKind.Choice:
                        if (v.Length == 1) child.SetNumber(i, run.Random.NextDouble() < 0.5 ? a.Number(i) : b.Number(i));
                        else
                        {
                            var x = a.Values(i); var y = b.Values(i); var r = new double[x.Length];
                            for (int k = 0; k < r.Length; k++) r[k] = run.Random.NextDouble() < 0.5 ? x[k] : y[k];
                            child.SetValues(i, r);
                        }
                        break;
                    case VariableKind.Real:
                    {
                        // blend (BLX-0.5): anywhere between the parents, a little beyond (per component)
                        var x = a.Values(i); var y = b.Values(i); var r = new double[x.Length];
                        for (int k = 0; k < r.Length; k++)
                        {
                            double lo = Math.Min(x[k], y[k]), hi = Math.Max(x[k], y[k]), d = hi - lo;
                            r[k] = lo - 0.5 * d + run.Random.NextDouble() * 2 * d;
                        }
                        if (r.Length == 1) child.SetNumber(i, r[0]); else child.SetValues(i, r);
                        break;
                    }
                    case VariableKind.Permutation:
                        child.SetVector(i, OrderCrossover(run, a.Vector(i), b.Vector(i)));
                        break;
                    case VariableKind.Binary:
                    {
                        var x = a.Vector(i); var y = b.Vector(i); var bits = new int[x.Length];
                        for (int k = 0; k < bits.Length; k++) bits[k] = run.Random.NextDouble() < 0.5 ? x[k] : y[k];
                        child.SetVector(i, bits);
                        break;
                    }
                }
            }
            return child;
        }

        /// <summary>OX1: a slice of the first parent, the rest in the second parent's order.</summary>
        private static int[] OrderCrossover(OptimizationRun run, int[] p1, int[] p2)
        {
            int n = p1.Length;
            if (n < 2) return (int[])p1.Clone();
            int s = run.RandomInt(0, n - 1), e = run.RandomInt(0, n - 1);
            if (s > e) { int t = s; s = e; e = t; }
            var child = new int[n];
            var used = new bool[n];
            for (int k = s; k <= e; k++) { child[k] = p1[k]; used[p1[k]] = true; }
            int pos = (e + 1) % n;
            for (int k = 0; k < n; k++)
            {
                int gene = p2[(e + 1 + k) % n];
                if (used[gene]) continue;
                child[pos] = gene; used[gene] = true;
                pos = (pos + 1) % n;
            }
            return child;
        }

        private void Mutate(OptimizationRun run, Candidate c)
        {
            for (int i = 0; i < run.Space.Count; i++)
                if (run.Random.NextDouble() < MutationRate) Moves.Step(run, c, i, 0.1);
        }
    }

    /// <summary>A small change of one decision, whatever its kind: what an algorithm that improves a candidate step by step needs.</summary>
    internal static class Moves
    {
        /// <summary>Changes variable <paramref name="i"/> of <paramref name="c"/>: a number (one of a vector) moves by up to about
        /// <paramref name="reach"/> of its range, a choice takes another option, an order swaps two items, yes / no decisions flip.</summary>
        public static void Step(OptimizationRun run, Candidate c, int i, double reach)
        {
            var v = run.Space.Variables[i];
            switch (v.Kind)
            {
                case VariableKind.Integer:
                {
                    int range = (int)(v.Max - v.Min);
                    int step = Math.Max(1, (int)(range * reach));
                    int delta = run.RandomInt(1, step) * (run.Random.NextDouble() < 0.5 ? -1 : 1);
                    int k = v.Length == 1 ? 0 : run.RandomInt(0, v.Length - 1);   // one component of a vector
                    var x = (double[])c.Values(i).Clone(); x[k] += delta;
                    c.SetValues(i, x);
                    break;
                }
                case VariableKind.Real:
                {
                    int k = v.Length == 1 ? 0 : run.RandomInt(0, v.Length - 1);
                    var x = (double[])c.Values(i).Clone(); x[k] += run.Random.NextStandardNormal() * reach * (v.Max - v.Min);
                    c.SetValues(i, x);
                    break;
                }
                case VariableKind.Choice:
                    if (v.Options.Count > 1)
                    {
                        int o = run.RandomInt(0, v.Options.Count - 2);   // another option
                        c.SetNumber(i, o >= (int)c.Number(i) ? o + 1 : o);
                    }
                    break;
                case VariableKind.Permutation:
                {
                    var p = (int[])c.Vector(i).Clone();
                    int x = run.RandomInt(0, p.Length - 1), y = run.RandomInt(0, p.Length - 1);
                    int t = p[x]; p[x] = p[y]; p[y] = t;
                    c.SetVector(i, p);
                    break;
                }
                case VariableKind.Binary:
                {
                    var bits = (int[])c.Vector(i).Clone();
                    bool flipped = false;
                    for (int k = 0; k < bits.Length; k++)
                        if (run.Random.NextDouble() < 1.0 / bits.Length) { bits[k] = 1 - bits[k]; flipped = true; }
                    if (!flipped) { int k = run.RandomInt(0, bits.Length - 1); bits[k] = 1 - bits[k]; }
                    c.SetVector(i, bits);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Simulated annealing for mixed spaces: from the best of some first candidates, each step tries a few neighbours at once
    /// (small changes of one or more decisions) and moves to the best of them — also to a worse one, often at first and hardly
    /// ever at the end, so that it leaves a local optimum. The steps shrink as it cools, and it goes back to the best found
    /// when it has been away for long. The temperature is a share of the spread of the first candidates' fitness, so it needs
    /// no scale of the objective. Fewer runs than a genetic algorithm when the runs are expensive.
    /// </summary>
    public sealed class SimulatedAnnealing : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Simulated annealing";

        public long LargestIteration => Math.Max(1, Neighbours);
        public long PlannedEvaluations => StudyLimits.Multiply(LargestIteration, Math.Max(1, Steps));

        /// <summary>Steps, the first candidates among them.</summary>
        public int Steps { get; set; } = 60;
        /// <summary>Neighbours tried in each step (simulated at once).</summary>
        public int Neighbours { get; set; } = 8;
        /// <summary>The temperature at the beginning, as a share of the spread of the first candidates' fitness (0 = never accepts a worse one).</summary>
        public double StartTemperature { get; set; } = 0.3;

        private const double Cooled = 0.01;                      // the temperature at the end, as a share of the first one
        private const double FarReach = 0.25, NearReach = 0.02;   // of a number's range, at the beginning and at the end

        public void Run(OptimizationRun run)
        {
            int batch = Math.Max(1, Neighbours);
            var first = run.FirstCandidates(batch);
            var evals = run.Evaluate(first);
            run.EndIteration();
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            int at = -1;
            for (int i = 0; i < first.Count; i++)
            {
                double f = Of(evals[i]);
                if (at < 0 || f > Of(evals[at])) at = i;
                if (double.IsInfinity(f)) continue;
                low = Math.Min(low, f); high = Math.Max(high, f);
            }
            Candidate current = first[at];
            double fitness = Of(evals[at]);
            double spread = high > low ? high - low : high == low && high != 0 ? Math.Abs(high) * 0.1 : 1;
            int patience = Math.Max(3, Steps / 5), away = 0;

            for (int s = 1; s < Steps && !run.ShouldStop; s++)
            {
                double done = (double)s / Steps;
                double temperature = StartTemperature * spread * Math.Pow(Cooled, done);
                double reach = FarReach + (NearReach - FarReach) * done;
                var tried = new List<Candidate>(batch);
                for (int n = 0; n < batch; n++) tried.Add(Neighbour(run, current, reach));
                evals = run.Evaluate(tried);
                int best = -1;
                for (int i = 0; i < tried.Count; i++)
                    if (evals[i] != null && (best < 0 || evals[i].Fitness > evals[best].Fitness)) best = i;
                if (best >= 0)
                {
                    double f = evals[best].Fitness;
                    if (f >= fitness || !double.IsInfinity(f) && temperature > 0 && run.Random.NextDouble() < Math.Exp((f - fitness) / temperature))
                    { current = tried[best]; fitness = f; }
                }
                away = run.Best != null && fitness < run.BestEvaluation.Fitness ? away + 1 : 0;
                if (away >= patience) { current = run.Best; fitness = run.BestEvaluation.Fitness; away = 0; }
                run.EndIteration();
            }
        }

        private static double Of(Evaluation e) => e?.Fitness ?? double.NegativeInfinity;   // null: beyond the budget

        private static Candidate Neighbour(OptimizationRun run, Candidate from, double reach)
        {
            var c = from.Clone();
            int sure = run.RandomInt(0, run.Space.Count - 1);
            for (int i = 0; i < run.Space.Count; i++)
                if (i == sure || run.Random.NextDouble() < 1.0 / (2 * run.Space.Count)) Moves.Step(run, c, i, reach);
            return c;
        }
    }

    /// <summary>
    /// Every combination of the decisions, in order: certain to find the best one, for a space small enough to try whole (a few
    /// whole numbers, options, a short order). A real number takes <see cref="RealValues"/> values spread over its range. How
    /// many there are is counted before anything starts, and refused past the project's limits.
    /// </summary>
    public sealed class EveryCombination : IOptimizationAlgorithm, IPlannedOverSpace
    {
        public string Name => "Every combination";

        /// <summary>Values tried of a real number, both ends of its range among them.</summary>
        public int RealValues { get; set; } = 5;
        /// <summary>Candidates per iteration (one progress point each).</summary>
        public int BatchSize { get; set; } = 20;

        public long LargestIterationOver(SearchSpace space) => Math.Min(Math.Max(1, BatchSize), PlannedOver(space));

        public long PlannedOver(SearchSpace space)
        {
            long n = 1;
            foreach (var v in space.Variables)
                if (v.Kind == VariableKind.Permutation) for (int k = 2; k <= v.Length; k++) n = StudyLimits.Multiply(n, k);
                else for (int k = 0; k < v.Length; k++) n = StudyLimits.Multiply(n, ValuesOf(v));
            return n;
        }

        // the values one component of the variable takes
        private long ValuesOf(DecisionVariable v)
            => v.Kind == VariableKind.Real ? (v.Max > v.Min ? Math.Max(2, RealValues) : 1) : (long)(v.Max - v.Min) + 1;

        public void Run(OptimizationRun run)
        {
            long all = PlannedOver(run.Space);
            for (long next = 0; next < all && !run.ShouldStop;)
            {
                var batch = new List<Candidate>();
                for (; next < all && batch.Count < Math.Max(1, BatchSize); next++) batch.Add(At(run.Space, next));
                run.Evaluate(batch);
                run.EndIteration();
            }
        }

        // the combination of a number: its digits, each in the base of its component
        private Candidate At(SearchSpace space, long number)
        {
            var c = new Candidate(space);
            for (int i = 0; i < space.Count; i++)
            {
                var v = space.Variables[i];
                var values = new double[v.Length];
                if (v.Kind == VariableKind.Permutation)
                {
                    var left = new List<int>();
                    for (int k = 0; k < v.Length; k++) left.Add(k);
                    for (int k = 0; k < v.Length; k++)
                    {
                        int pick = (int)(number % left.Count);
                        number /= left.Count;
                        values[k] = left[pick];
                        left.RemoveAt(pick);
                    }
                }
                else
                {
                    long n = ValuesOf(v);
                    for (int k = 0; k < v.Length; k++)
                    {
                        values[k] = v.Kind == VariableKind.Real && n > 1 ? v.Min + (v.Max - v.Min) * (number % n) / (n - 1) : v.Min + number % n;
                        number /= n;
                    }
                }
                c.SetValues(i, values);
            }
            return c;
        }
    }
}
