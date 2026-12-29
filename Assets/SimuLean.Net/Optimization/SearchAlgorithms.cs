using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SimuLean.Optimization
{
    /// <summary>
    /// Tabu search for mixed spaces: each step tries several neighbours of where it is, at once, and moves to the best of them
    /// even when it is worse; what a move changed cannot take its former value for some steps, so that the search does not
    /// return where it was and leaves a local optimum. A forbidden move is still made when it gives the best candidate so far.
    /// Suited to whole numbers, options and orders; a real number seldom takes the same value twice.
    /// </summary>
    public sealed class TabuSearch : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Tabu search";

        public long LargestIteration => Math.Max(1, Neighbours);
        public long PlannedEvaluations => StudyLimits.Multiply(LargestIteration, Math.Max(1, Steps));

        /// <summary>Steps, the first candidates among them.</summary>
        public int Steps { get; set; } = 60;
        /// <summary>Neighbours tried in each step (simulated at once).</summary>
        public int Neighbours { get; set; } = 10;
        /// <summary>Steps during which a decision cannot go back to the value it left.</summary>
        public int Memory { get; set; } = 8;

        public void Run(OptimizationRun run)
        {
            int batch = Math.Max(1, Neighbours);
            var tried = run.FirstCandidates(batch);
            var evals = run.Evaluate(tried);
            run.EndIteration();
            Candidate current = tried[BestOf(evals, _ => true)];
            var forbiddenUntil = new Dictionary<string, int>();
            int patience = Math.Max(5, Steps / 4), sinceBest = 0;

            for (int s = 1; s < Steps && !run.ShouldStop; s++)
            {
                double before = run.BestEvaluation.Fitness;
                tried = Neighbourhood(run, current, batch);
                evals = run.Evaluate(tried);
                int to = BestOf(evals, n => evals[n].Fitness > before || !Forbidden(run.Space, current, tried[n], forbiddenUntil, s));
                if (to >= 0)
                {
                    for (int i = 0; i < run.Space.Count; i++)
                        if (Differs(current, tried[to], i)) forbiddenUntil[Mark(current, i)] = s + Math.Max(0, Memory);
                    current = tried[to];
                }
                sinceBest = run.BestEvaluation.Fitness > before ? 0 : sinceBest + 1;
                if (sinceBest >= patience) { current = run.Best; sinceBest = 0; }   // it has been away for long: back to the best
                run.EndIteration();
            }
        }

        // the best of those evaluated that may be taken; −1: none
        private static int BestOf(IReadOnlyList<Evaluation> evals, Func<int, bool> may)
        {
            int best = -1;
            for (int i = 0; i < evals.Count; i++)
                if (evals[i] != null && (best < 0 || evals[i].Fitness > evals[best].Fitness) && may(i)) best = i;
            return best < 0 && evals.Count > 0 && evals[0] == null ? 0 : best;
        }

        private static List<Candidate> Neighbourhood(OptimizationRun run, Candidate from, int count)
        {
            var found = new List<Candidate>(count);
            var seen = new HashSet<string> { from.Key };
            // a small space has fewer neighbours than asked for
            for (int attempt = 0; attempt < 10 * count && found.Count < count; attempt++)
            {
                var c = from.Clone();
                int sure = run.RandomInt(0, run.Space.Count - 1);
                double reach = 0.25 * Math.Pow(0.02, run.Random.NextDouble());   // near and far ones, whatever the scale of the answer
                for (int i = 0; i < run.Space.Count; i++)
                    if (i == sure || run.Random.NextDouble() < 1.0 / (4 * run.Space.Count)) Moves.Step(run, c, i, reach);
                if (seen.Add(c.Key)) found.Add(c);
            }
            return found;
        }

        private static bool Forbidden(SearchSpace space, Candidate from, Candidate to, Dictionary<string, int> until, int step)
        {
            for (int i = 0; i < space.Count; i++)
                if (Differs(from, to, i) && until.TryGetValue(Mark(to, i), out int last) && step <= last) return true;
            return false;
        }

        private static bool Differs(Candidate a, Candidate b, int i)
        {
            double[] x = a.Values(i), y = b.Values(i);
            for (int k = 0; k < x.Length; k++) if (x[k] != y[k]) return true;
            return false;
        }

        private static string Mark(Candidate c, int i) => i + "=" + c.Text(i);
    }

    /// <summary>
    /// Differential evolution for mixed spaces: a population in which each candidate competes with a trial made of others —
    /// one of them moved by the difference between two more, so that the steps shrink by themselves as the population gathers.
    /// Strong with several real or wide whole numbers. An order is given by a number for each item (its rank); options and
    /// yes / no decisions are taken from the candidates it mixes. One iteration = one generation.
    /// </summary>
    public sealed class DifferentialEvolution : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Differential evolution";

        public long LargestIteration => Math.Max(4, PopulationSize);
        public long PlannedEvaluations => StudyLimits.Multiply(LargestIteration, Math.Max(1, Generations));

        /// <summary>Candidates in the population (four at least).</summary>
        public int PopulationSize { get; set; } = 24;
        public int Generations { get; set; } = 40;
        /// <summary>How much of the difference between two candidates a trial moves.</summary>
        public double StepSize { get; set; } = 0.6;
        /// <summary>Probability that each value of a trial comes from the mix (else it keeps the candidate's own).</summary>
        public double CrossoverRate { get; set; } = 0.9;

        public void Run(OptimizationRun run)
        {
            int size = Math.Max(4, PopulationSize);
            var genes = new NumberCoding(run.Space);
            var candidates = run.FirstCandidates(size);
            var evals = run.Evaluate(candidates);
            var population = new List<double[]>(size);
            var fitness = new double[size];
            for (int i = 0; i < size; i++) { population.Add(genes.Encode(candidates[i])); fitness[i] = Of(evals[i]); }
            run.EndIteration();

            for (int g = 1; g < Generations && !run.ShouldStop; g++)
            {
                int best = 0;
                for (int i = 1; i < size; i++) if (fitness[i] > fitness[best]) best = i;
                var trials = new List<double[]>(size);
                var tried = new List<Candidate>(size);
                for (int i = 0; i < size; i++)
                {
                    var t = Trial(run, genes, population, i, best);
                    var c = genes.Decode(t);
                    // the differences between orders, options and yes / no decisions vanish long before the best is found: some change by themselves
                    bool changed = false;
                    for (int v = 0; v < run.Space.Count; v++)
                        if (!NumberCoding.IsQuantity(run.Space.Variables[v]) && run.Random.NextDouble() < 0.15) { Moves.Step(run, c, v, 0.1); changed = true; }
                    trials.Add(changed ? genes.Encode(c) : t);
                    tried.Add(c);
                }
                evals = run.Evaluate(tried);
                for (int i = 0; i < size; i++)
                    if (evals[i] != null && evals[i].Fitness >= fitness[i]) { population[i] = trials[i]; fitness[i] = evals[i].Fitness; }
                run.EndIteration();
            }
        }

        private static double Of(Evaluation e) => e?.Fitness ?? double.NegativeInfinity;   // null: beyond the budget

        private double[] Trial(OptimizationRun run, NumberCoding genes, List<double[]> population, int own, int best)
        {
            int a = Other(run, population.Count, own, -1, -1), b = Other(run, population.Count, own, a, -1), c = Other(run, population.Count, own, a, b);
            // half of them start on the way to the best one: faster, and the others keep the variety
            bool towardsBest = run.Random.NextDouble() < 0.5;
            double[] x = population[own], from = population[a], p = population[b], q = population[c], top = population[best];
            var t = (double[])x.Clone();
            int sure = run.RandomInt(0, t.Length - 1);
            for (int k = 0; k < t.Length; k++)
            {
                if (k != sure && run.Random.NextDouble() >= CrossoverRate) continue;
                if (genes.IsNumber(k))
                {
                    double start = towardsBest ? x[k] + StepSize * (top[k] - x[k]) : from[k];
                    double v = start + StepSize * (p[k] - q[k]);
                    // past an end of its range: somewhere between it and where it started
                    t[k] = v < 0 ? start * run.Random.NextDouble() : v > 1 ? 1 - (1 - start) * run.Random.NextDouble() : v;
                }
                else
                {
                    t[k] = towardsBest && run.Random.NextDouble() < StepSize ? top[k] : from[k];
                    if (p[k] != q[k] && run.Random.NextDouble() < StepSize) t[k] = p[k];
                }
            }
            return t;
        }

        private static int Other(OptimizationRun run, int count, int x, int y, int z)
        {
            int n;
            do n = run.RandomInt(0, count - 1); while (n == x || n == y || n == z);
            return n;
        }
    }

    /// <summary>
    /// Bayesian optimisation, for runs that take long: it learns from every candidate simulated how the fitness depends on the
    /// decisions (a Gaussian process, with one scale per decision and the noise of the runs) and simulates next those that
    /// promise most — a good forecast, or little known around them. Tens of candidates where a population needs hundreds;
    /// each iteration takes longer to think. Stops early when it finds nothing new to try.
    /// </summary>
    public sealed class BayesianOptimizer : IOptimizationAlgorithm, IPlannedSearch
    {
        public string Name => "Bayesian optimisation";

        public long LargestIteration => Math.Max(1, Math.Min(Candidates, Math.Max(FirstCandidates, BatchSize)));
        public long PlannedEvaluations => Math.Max(1, Candidates);

        /// <summary>Candidates to simulate, the first ones among them.</summary>
        public int Candidates { get; set; } = 60;
        /// <summary>Random candidates it starts to learn from.</summary>
        public int FirstCandidates { get; set; } = 12;
        /// <summary>Candidates chosen and simulated at once in each iteration.</summary>
        public int BatchSize { get; set; } = 4;

        private const int Remembered = 200;        // the cost of learning grows with the cube of the candidates
        private const int Drawn = 400, Near = 200; // what it chooses among: anywhere, and around the best ones

        public void Run(OptimizationRun run)
        {
            var coding = new NumberCoding(run.Space, orderPositions: true);
            var seen = new HashSet<string>();
            var known = new List<(Candidate candidate, double[] at, double fitness)>();
            var scales = new double[coding.Groups];
            for (int g = 0; g < scales.Length; g++) scales[g] = 0.5;
            double noise = 0.01;

            var batch = run.FirstCandidates((int)Math.Max(1, Math.Min(Candidates, FirstCandidates)));
            while (batch.Count > 0)
            {
                var evals = run.Evaluate(batch);
                for (int i = 0; i < batch.Count; i++)
                    if (evals[i] != null && seen.Add(batch[i].Key)) known.Add((batch[i], coding.Encode(batch[i]), evals[i].Fitness));
                run.EndIteration();
                if (run.ShouldStop || run.Evaluations >= Candidates || known.Count == 0) return;
                batch = Next(run, coding, known, seen, scales, ref noise, Math.Min(Math.Max(1, BatchSize), Candidates - run.Evaluations));
            }
        }

        private static List<Candidate> Next(OptimizationRun run, NumberCoding coding, List<(Candidate candidate, double[] at, double fitness)> known,
                                            HashSet<string> seen, double[] scales, ref double noise, int count)
        {
            var ranked = new List<(Candidate candidate, double[] at, double fitness)>(known);
            ranked.Sort((x, y) => y.fitness.CompareTo(x.fitness));   // equal ones: any order, the same with the same seed
            var kept = known.Count <= Remembered ? known : ranked.GetRange(0, Remembered);
            var at = new List<double[]>();
            foreach (var k in kept) at.Add(k.at);
            double[] y = Standard(kept.ConvertAll(k => k.fitness));
            int threads = Math.Max(1, run.Settings.Parallelism);
            var model = GaussianProcess.Learn(at, y, coding, scales, ref noise, threads);

            // what it chooses among
            var pool = new List<Candidate>();
            var points = new List<GaussianProcess.Asked>();
            var offered = new HashSet<string>();
            void Offer(Candidate c)
            {
                if (seen.Contains(c.Key) || !offered.Add(c.Key)) return;
                pool.Add(c); points.Add(new GaussianProcess.Asked(coding.Encode(c)));
            }
            for (int i = 0; i < Drawn; i++) Offer(run.RandomCandidate());
            int parents = Math.Min(5, ranked.Count);
            for (int i = 0; i < Near; i++)
            {
                var c = ranked[i % parents].candidate.Clone();
                int moves = run.RandomInt(1, 2);
                double reach = 0.25 * Math.Pow(0.02, run.Random.NextDouble());
                for (int m = 0; m < moves; m++) Moves.Step(run, c, run.RandomInt(0, run.Space.Count - 1), reach);
                Offer(c);
            }

            var chosen = new List<Candidate>();
            while (chosen.Count < count && pool.Count > 0)
            {
                double top = model.BestForecast();
                int best = 0;
                double most = double.NegativeInfinity, forecast = 0;
                var forecasts = new (double mean, double sd)[pool.Count];
                Parallel.For(0, pool.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i => forecasts[i] = model.At(points[i]));
                for (int i = 0; i < pool.Count; i++)
                {
                    var (mean, sd) = forecasts[i];
                    double gain = Improvement(mean, sd, top);
                    if (gain > most) { most = gain; best = i; forecast = mean; }
                }
                chosen.Add(pool[best]);
                // the next one of the batch is chosen as if this one had given its forecast, so that they are not all alike
                if (chosen.Count < count) model.Add(points[best].Point, forecast);
                pool.RemoveAt(best); points.RemoveAt(best);
            }
            return chosen;
        }

        // Mean 0 and deviation 1; a candidate that failed or is far below the rest counts as a bad one, not as a cliff that hides the others.
        private static double[] Standard(List<double> fitness)
        {
            var finite = fitness.FindAll(f => !double.IsInfinity(f) && !double.IsNaN(f));
            if (finite.Count == 0) return new double[fitness.Count];
            finite.Sort();
            double median = finite[finite.Count / 2], high = finite[finite.Count - 1];
            double low = high > median ? Math.Max(finite[0], median - 3 * (high - median)) : finite[0];
            var y = new double[fitness.Count];
            double mean = 0, square = 0;
            for (int i = 0; i < y.Length; i++) { y[i] = Math.Max(low, fitness[i]); mean += y[i] / y.Length; }
            foreach (double v in y) square += (v - mean) * (v - mean) / y.Length;
            double sd = Math.Sqrt(square);
            for (int i = 0; i < y.Length; i++) y[i] = sd > 0 ? (y[i] - mean) / sd : 0;
            return y;
        }

        // The improvement over the best one that is expected of a normal forecast.
        private static double Improvement(double mean, double sd, double best)
        {
            if (sd < 1e-9) return Math.Max(0, mean - best);
            double z = (mean - best) / sd;
            return (mean - best) * Phi(z) + sd * Math.Exp(-z * z / 2) / Math.Sqrt(2 * Math.PI);
        }

        // The normal distribution function (Abramowitz and Stegun 26.2.17).
        private static double Phi(double z)
        {
            double t = 1 / (1 + 0.2316419 * Math.Abs(z));
            double tail = Math.Exp(-z * z / 2) / Math.Sqrt(2 * Math.PI) *
                          t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
            return z >= 0 ? 1 - tail : tail;
        }
    }

    /// <summary>Candidates as a row of numbers in [0, 1], for the algorithms that reckon with distances and differences.</summary>
    internal sealed class NumberCoding
    {
        private readonly SearchSpace space;
        private readonly bool positions;
        private readonly int[] first;
        private readonly List<int> group = new List<int>();

        /// <param name="space">The decisions.</param>
        /// <param name="orderPositions">For distances only, not decoded: an option is one place per option, a decision without part in the candidate is
        /// always alike.</param>
        public NumberCoding(SearchSpace space, bool orderPositions = false)
        {
            this.space = space; positions = orderPositions;
            first = new int[space.Count];
            for (int i = 0; i < space.Count; i++)
            {
                var v = space.Variables[i];
                first[i] = group.Count;
                int length = positions && v.Kind == VariableKind.Choice ? v.Options.Count : v.Length;
                for (int k = 0; k < length; k++) group.Add(i);
            }
        }

        public int Length => group.Count;
        /// <summary>Decisions: the places of one share a scale.</summary>
        public int Groups => space.Count;
        public int GroupOf(int place) => group[place];

        /// <summary>Whether a place is a quantity (else an option or yes / no, which are taken and not reckoned with).</summary>
        public bool IsNumber(int place)
        {
            var kind = space.Variables[group[place]].Kind;
            return kind == VariableKind.Integer || kind == VariableKind.Real || kind == VariableKind.Permutation;
        }

        /// <summary>Whether a decision is of whole or real numbers.</summary>
        public static bool IsQuantity(DecisionVariable v) => v.Kind == VariableKind.Integer || v.Kind == VariableKind.Real;

        public double[] Encode(Candidate c)
        {
            var x = new double[Length];
            for (int i = 0; i < space.Count; i++)
            {
                if (positions && !space.IsUsed(i, c)) continue;
                var v = space.Variables[i];
                double[] values = c.Values(i);
                if (positions && v.Kind == VariableKind.Choice) { x[first[i] + (int)values[0]] = 1; continue; }
                for (int k = 0; k < values.Length; k++)
                    switch (v.Kind)
                    {
                        case VariableKind.Integer:
                        case VariableKind.Real: x[first[i] + k] = v.Max > v.Min ? (values[k] - v.Min) / (v.Max - v.Min) : 0; break;
                        case VariableKind.Permutation: x[first[i] + (int)values[k]] = (k + 0.5) / values.Length; break;   // the place of each item
                        default: x[first[i] + k] = values[k]; break;
                    }
            }
            return x;
        }

        public Candidate Decode(double[] x)
        {
            var c = new Candidate(space);
            for (int i = 0; i < space.Count; i++)
            {
                var v = space.Variables[i];
                var values = new double[v.Length];
                if (v.Kind == VariableKind.Permutation)
                {
                    var items = new int[v.Length];
                    var keys = new double[v.Length];
                    for (int k = 0; k < items.Length; k++) { items[k] = k; keys[k] = x[first[i] + k]; }
                    Array.Sort(items, (p, q) => { int o = keys[p].CompareTo(keys[q]); return o != 0 ? o : p.CompareTo(q); });
                    for (int k = 0; k < items.Length; k++) values[k] = items[k];
                }
                else
                    for (int k = 0; k < values.Length; k++)
                        values[k] = IsNumber(first[i]) ? v.Min + x[first[i] + k] * (v.Max - v.Min) : x[first[i] + k];
                c.SetValues(i, values);
            }
            return c;
        }
    }

    /// <summary>A Gaussian process (Matern 5/2, one scale per decision, noise): the forecast of a function at a point, with its
    /// uncertainty, from the points known. The values are taken with mean 0 and deviation 1.</summary>
    internal sealed class GaussianProcess
    {
        private static readonly double[] Factors = { 0.5, 2 };
        private static readonly double[] Noises = { 0.0001, 0.01, 0.1, 0.4 };
        private const double Shortest = 0.05, Longest = 8;

        private readonly NumberCoding coding;
        private readonly double[] scales;
        private readonly double noise;
        private readonly List<double[]> at;
        private readonly List<double> values;
        private readonly List<double[]> lower = new List<double[]>();   // the Cholesky factor, by rows
        private double[] weights;

        private GaussianProcess(List<double[]> at, IEnumerable<double> values, NumberCoding coding, double[] scales, double noise)
        {
            this.at = new List<double[]>(at); this.values = new List<double>(values);
            this.coding = coding; this.scales = (double[])scales.Clone(); this.noise = noise;
            for (int i = 0; i < at.Count; i++) lower.Add(RowFor(at[i], i, 1 + noise));
            Weigh();
        }

        /// <summary>The scales and the noise that explain the values best, looked for from those of the last time (changed in place).</summary>
        public static GaussianProcess Learn(List<double[]> at, double[] values, NumberCoding coding, double[] scales, ref double noise, int threads)
        {
            var from = scales;
            var best = new GaussianProcess(at, values, coding, from, noise);
            double likelihood = best.LogLikelihood();
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads };
            var others = new GaussianProcess[Noises.Length];
            Parallel.For(0, others.Length, parallel, i => others[i] = new GaussianProcess(at, values, coding, from, Noises[i]));
            foreach (var other in others)
            {
                double l = other.LogLikelihood();
                if (l > likelihood) { best = other; likelihood = l; }
            }
            double least = noise = best.noise;
            // One step after another, each from the best so far: all the decisions together first (with few points one alone says little), then
            // each one. Several are reckoned at once as if none before them were better; past one that is, they are reckoned again.
            int steps = (scales.Length + 1) * Factors.Length;
            for (int step = 0; step < steps;)
            {
                int first = step;
                var start = best.scales;
                var ahead = new GaussianProcess[Math.Min(threads, steps - first)];
                Parallel.For(0, ahead.Length, parallel, i =>
                {
                    int g = (first + i) / Factors.Length - 1;
                    var tried = (double[])start.Clone();
                    for (int k = 0; k < tried.Length; k++) if (g < 0 || k == g) tried[k] = Math.Min(Longest, Math.Max(Shortest, tried[k] * Factors[(first + i) % Factors.Length]));
                    ahead[i] = new GaussianProcess(at, values, coding, tried, least);
                });
                foreach (var other in ahead)
                {
                    step++;
                    double l = other.LogLikelihood();
                    if (l > likelihood) { best = other; likelihood = l; break; }
                }
            }
            Array.Copy(best.scales, scales, scales.Length);
            return best;
        }

        public void Add(double[] point, double value)
        {
            lower.Add(RowFor(point, at.Count, 1 + noise));
            at.Add(point); values.Add(value);
            Weigh();
        }

        /// <summary>A point whose forecast is asked for again as points are added: what does not change is kept.</summary>
        internal sealed class Asked
        {
            public readonly double[] Point;
            internal double[] Alike = new double[0], Row = new double[0];
            internal int Known;   // the points of the model already taken in
            internal double Explained;
            public Asked(double[] point) { Point = point; }
        }

        /// <summary>The forecast at a point, always asked of the same model. Different points may be asked at once.</summary>
        public (double mean, double sd) At(Asked asked)
        {
            int n = at.Count;
            if (asked.Row.Length < n) { Array.Resize(ref asked.Alike, n + 8); Array.Resize(ref asked.Row, n + 8); }
            double[] row = asked.Row;
            for (; asked.Known < n; asked.Known++)
            {
                int i = asked.Known;
                double s = asked.Alike[i] = Alike(asked.Point, at[i]);
                double[] li = lower[i];
                for (int j = 0; j < i; j++) s -= li[j] * row[j];
                row[i] = s / li[i];
                asked.Explained += row[i] * row[i];
            }
            double mean = 0;
            for (int i = 0; i < n; i++) mean += asked.Alike[i] * weights[i];
            return (mean, Math.Sqrt(Math.Max(0, 1 - asked.Explained)));
        }

        /// <summary>The highest forecast at the points known: the best value without the luck of its runs.</summary>
        public double BestForecast()
        {
            double best = double.NegativeInfinity;
            for (int i = 0; i < at.Count; i++) best = Math.Max(best, values[i] - noise * weights[i]);
            return best;
        }

        private double LogLikelihood()
        {
            double l = 0;
            for (int i = 0; i < at.Count; i++) l -= 0.5 * values[i] * weights[i] + Math.Log(lower[i][i]);
            return l;
        }

        // the row of the factor of a new point, given those before it
        private double[] RowFor(double[] point, int n, double itself)
        {
            var row = new double[n + 1];
            double rest = itself;
            for (int i = 0; i < n; i++)
            {
                double[] li = lower[i];
                double s = Alike(point, at[i]);
                for (int j = 0; j < i; j++) s -= li[j] * row[j];
                row[i] = s / li[i];
                rest -= row[i] * row[i];
            }
            row[n] = Math.Sqrt(Math.Max(1e-10, rest));
            return row;
        }

        // the values divided by the matrix: forwards and back through the factor
        private void Weigh()
        {
            int n = at.Count;
            var w = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s = values[i];
                for (int j = 0; j < i; j++) s -= lower[i][j] * w[j];
                w[i] = s / lower[i][i];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                w[i] /= lower[i][i];
                for (int j = 0; j < i; j++) w[j] -= lower[i][j] * w[i];
            }
            weights = w;
        }

        private double Alike(double[] x, double[] y)
        {
            double square = 0;
            for (int k = 0; k < x.Length; k++)
            {
                double d = (x[k] - y[k]) / scales[coding.GroupOf(k)];
                square += d * d;
            }
            double r = Math.Sqrt(5 * square);
            return (1 + r + r * r / 3) * Math.Exp(-r);
        }
    }
}
