using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SimuLean.Continuous
{
    /// <summary>The rate solver a <see cref="FlowNetwork"/> uses.</summary>
    public enum FlowSolver
    {
        /// <summary>Version 1 for an acyclic network with no priority and no shared capacity; the linear programme
        /// otherwise.</summary>
        Auto,
        /// <summary>The linear programme (version 2) whatever the network (a comparison with version 1, a test).</summary>
        LinearProgramme,
    }

    /// <summary>
    /// The flow elements of a model and their rate solver. Rates are constant between
    /// events; a rate event (a start, a stop or resume, a holder reaching a limit, a source running out) marks the network
    /// dirty and one solve runs per instant, as a zero-delay event after the events already queued for it. A solve:
    /// <list type="number">
    /// <item>integrates every element to now (levels move linearly; statistics are exact integrals);</item>
    /// <item>snaps a level within the tolerance of a limit to it, and lets a drained element's AfterCurrent stop take effect;</item>
    /// <item>computes the rates: a backward pass gives what each element can take in (a full tank only its outflow, a split
    /// with fixed fractions its scarcest branch, a stopped element nothing), a forward pass sends what each can give, and
    /// where a merge cannot take all its inputs it holds them back (in proportion, by ratio or by priority) and both passes
    /// run again until no bound moves;</item>
    /// <item>shows each element's state and schedules every holder's next crossing (full, empty, hold-up filled or drained,
    /// a finite source exhausted) at its exact instant.</item>
    /// </list>
    /// That is version 1, kept for every acyclic network with no priority and no shared capacity. A network with a loop
    /// (a recycle), a shared capacity or priorities is solved by version 2, a lexicographic linear programme
    /// (<see cref="FlowLp"/>): the most material out of the origins, then the element priorities, then priority splits and
    /// merges in order, then what empty tanks pass on, then each free merge's and shared capacity's fair share, last the
    /// least material round each loop — on acyclic networks it gives version 1's rates (its test oracle).
    /// A loop with no way out fails when the network is sealed (the run's start), naming its elements; flow that can grow
    /// without limit round a loop stops the run, naming them. Tolerance (design D9): a level
    /// within <see cref="Eps"/> of a limit is at it and a rate below <see cref="RateEps"/> is zero; more than
    /// <see cref="MaxSolvesPerInstant"/> solves at one instant stop the run with a message (chattering).
    /// </summary>
    public sealed class FlowNetwork
    {
        private static readonly ConditionalWeakTable<SimClock, FlowNetwork> networks = new ConditionalWeakTable<SimClock, FlowNetwork>();

        /// <summary>The flow network of a model (its clock's).</summary>
        public static FlowNetwork Of(SimClock clock) => networks.GetValue(clock, c => new FlowNetwork(c));

        /// <summary>The most solves at one instant before the run stops as chattering.</summary>
        public const int MaxSolvesPerInstant = 10000;
        private const int MaxIterations = 1000;

        private readonly SimClock clock;
        private readonly List<FlowElement> elements = new List<FlowElement>();
        private List<FlowElement> order = new List<FlowElement>();
        private List<List<FlowElement>> loops = new List<List<FlowElement>>();   // the strongly connected parts with a cycle
        private readonly Dictionary<FlowElement, int> loopOf = new Dictionary<FlowElement, int>();
        private Dictionary<FlowEdge, int> edgeIndex = new Dictionary<FlowEdge, int>();
        private List<FlowEdge> edges = new List<FlowEdge>();
        private List<KeyValuePair<string, List<FlowElement>>> sharedGroups = new List<KeyValuePair<string, List<FlowElement>>>();
        private Dictionary<string, double> groupCapacity = new Dictionary<string, double>(StringComparer.Ordinal);
        private bool useLp;
        private EventHandle refresh;   // a loop through two or more mixed holders: the next re-solve of its blends

        /// <summary>A loop through two or more holders takes each other holder's blend at an interval's start: while a mixed
        /// holder's inlet differs from its content, the network is solved again after this share of its residence time.</summary>
        public const double LoopBlendRefresh = 0.01;
        private bool sealedNetwork, solvePending;
        private EventHandle pending;
        private double instant = double.NaN;
        private int solvesAtInstant;

        private FlowNetwork(SimClock clock) { this.clock = clock; }

        /// <summary>The quantity tolerance: a level this close to a limit is at it.</summary>
        public double Eps { get; private set; } = 1e-9;
        /// <summary>The rate tolerance: a rate below it is zero.</summary>
        public double RateEps { get; private set; } = 1e-12;
        /// <summary>The network carries grades (an element brings them: <see cref="FlowElement.MakesGrades"/>): the solve
        /// then tracks each stream's blend and the grade it is on spec for, and the elements report their grade statistics.</summary>
        public bool Graded => sealedNetwork ? graded : elements.Any(e => e.MakesGrades);
        private bool graded;
        private List<string> declaredGrades;

        /// <summary>The grades the model names (sources and their campaigns, merges, tanks' initial grades): every flow element
        /// reports a <c>grade:&lt;g&gt;</c> for each, so they can be read before the run; a grade only items bring is reported
        /// once it flows.</summary>
        public IReadOnlyList<string> DeclaredGrades => sealedNetwork && declaredGrades != null ? declaredGrades : Declared();

        private List<string> Declared()
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var e in elements)
                foreach (string g in e.NamedGrades()) if (!string.IsNullOrEmpty(g) && g != Blend.OffSpec) set.Add(g);
            return set.ToList();
        }
        /// <summary>The solver a network made from now on uses (<see cref="FlowSolver.Auto"/>; a test sets
        /// <see cref="FlowSolver.LinearProgramme"/> to check version 2 against version 1).</summary>
        public static FlowSolver DefaultSolver = FlowSolver.Auto;

        /// <summary>The solver this network uses (from <see cref="DefaultSolver"/> when it was made).</summary>
        public FlowSolver Solver { get; set; } = DefaultSolver;

        /// <summary>The network is solved by the linear programme (version 2): it has a loop, a shared capacity or
        /// priorities, or <see cref="Solver"/> asks for it. Known once the network is sealed (the run's start).</summary>
        public bool UsesLinearProgramme => sealedNetwork ? useLp : Solver == FlowSolver.LinearProgramme;

        /// <summary>The network has a loop (a recycle). Known once it is sealed.</summary>
        public bool HasLoops => sealedNetwork && loops.Count > 0;

        /// <summary>The flow elements, in the order they were built.</summary>
        public IReadOnlyList<FlowElement> Elements => elements;

        internal void Register(FlowElement e) { elements.Add(e); sealedNetwork = false; }

        /// <summary>Connects an output of <paramref name="from"/> to an input of <paramref name="to"/> (in that order:
        /// a split's outputs and a merge's inputs are numbered by it).</summary>
        public FlowEdge Connect(FlowElement from, FlowElement to)
        {
            if (from.Network != this || to.Network != this) throw new InvalidOperationException("Flow elements of different models cannot be connected.");
            var e = new FlowEdge(from, to);
            from.Outs.Add(e);
            to.Ins.Add(e);
            sealedNetwork = false;
            return e;
        }

        // ── the run ──────────────────────────────────────────────────

        internal void Started()
        {
            if (!sealedNetwork) Seal();
            else
            {
                // settings may change between runs
                graded = elements.Any(e => e.MakesGrades); declaredGrades = Declared();
                SealSharedCapacities();
                useLp = NeedsLp();
            }
            pending?.Cancel();
            refresh?.Cancel(); refresh = null;
            solvePending = false;
            instant = double.NaN;
            MarkDirty();
        }

        /// <summary>A rate event: one solve runs at this instant, after the events already queued for it.</summary>
        public void MarkDirty()
        {
            if (solvePending) return;
            solvePending = true;
            pending = clock.Schedule(Solve, 0);
        }

        /// <summary>Every element's integrals advanced to <paramref name="now"/> at the rates held since the last solve, in flow
        /// order (an element reads the blend its input sent over the interval).</summary>
        internal void IntegrateAll(double now)
        {
            if (!sealedNetwork || loops.Count == 0 || !graded) { foreach (var e in sealedNetwork ? order : elements) e.Integrate(now); return; }
            var done = new HashSet<int>();
            foreach (var e in order)
            {
                if (!loopOf.TryGetValue(e, out int g)) { e.Integrate(now); continue; }
                if (done.Add(g)) IntegrateLoop(loops[g], now);
            }
        }

        /// <summary>What an element holds at the current time (its stored content moved on at its current rates).</summary>
        internal double ContentNow(FlowElement e) => e.ContentAfter(Math.Max(0, clock.GetSimulationTime() - e.LastT));

        private void Solve()
        {
            solvePending = false;
            double now = clock.GetSimulationTime();
            if (!double.IsNaN(instant) && Math.Abs(now - instant) <= SimuLean.SimTime.ToleranceAt(now))
            {
                if (++solvesAtInstant > MaxSolvesPerInstant) Chattering(now);
            }
            else { instant = now; solvesAtInstant = 1; }

            IntegrateAll(now);
            foreach (var e in elements) { e.Crossing?.Cancel(); e.Crossing = null; }
            refresh?.Cancel(); refresh = null;
            TransferAtOnce();   // what nothing limits moves now, so the rates below are finite
            foreach (var e in elements) e.SnapToLimits();   // and the levels reached noted for their signals
            foreach (var e in elements)
                if (e.IsHolder && e.Draining && e.DrainOver) e.DrainDone();   // the drain is over: the stop takes effect
            if (useLp) RatesLp(); else Rates();
            UnlimitedRateGuard(now);
            if (Graded) JudgeAll();   // the blends and grades, in flow order
            ShowStates();
            ScheduleCrossings(now);
            // the signals, then the item side of the hybrid elements (an item leaving, one taken in): a change marks the
            // network dirty again, so it is solved once more at this instant
            foreach (var e in elements.ToArray()) e.AfterSolve();
            Solved?.Invoke();
        }

        /// <summary>After every solve, once its item work is done (a test's conservation check at every event).</summary>
        internal event Action Solved;

        private void Chattering(double now)
        {
            var holders = elements.Where(e => e.IsHolder)
                .Select(e => $"{e.Name} (content {e.ContentStored.ToString("G6", CultureInfo.InvariantCulture)}, in {e.InRate.ToString("G6", CultureInfo.InvariantCulture)}, out {e.OutRate.ToString("G6", CultureInfo.InvariantCulture)})");
            throw new InvalidOperationException($"Continuous: more than {MaxSolvesPerInstant} rate solves at t = {now.ToString("G6", CultureInfo.InvariantCulture)} — " +
                                                $"the rates chatter at a limit: {string.Join("; ", holders)}.");
        }

        // ── sealing: shape, order, tolerances ────────────────────────

        // A rate the transfer at once should have left finite: an infinite one would put each holder at its limit at its next
        // crossing whatever it was brought (material created or lost), so the run stops naming the elements instead.
        private void UnlimitedRateGuard(double now)
        {
            var bad = edges.Where(x => double.IsInfinity(x.Rate) || double.IsNaN(x.Rate)).ToList();
            if (bad.Count == 0) return;
            throw new InvalidOperationException($"Continuous: at t = {now.ToString("G6", CultureInfo.InvariantCulture)} nothing limits the flow " +
                                                string.Join(", ", bad.Select(x => $"'{x.From.Name}' → '{x.To.Name}'")) +
                                                " — give one of the elements on it a rate limit (a tank's max outflow or max inflow, a unit's max rate).");
        }

        // a tank with no max outflow straight into a tank with no max inflow: nothing limits the flow between them, so the
        // first moves what it holds into the second at once and then passes on what it is fed (legal, and what a gravity
        // drop does, but rarely what was meant)
        private void WarnUnlimitedTankToTank()
        {
            foreach (var e in elements)
            {
                if (!(e is Tank from) || from.MaxOut > 0) continue;
                foreach (var edge in from.Outs)
                    if (edge.To is Tank to && !(to.MaxIn > 0))
                        clock.Context.Warn($"Tank '{from.Name}' has no max outflow and feeds tank '{to.Name}', which has no max inflow: " +
                                           $"'{from.Name}' moves what it holds into '{to.Name}' at once (as much as fits) and holds nothing while " +
                                           $"'{to.Name}' has room. Set the max outflow of '{from.Name}' (or the max inflow of '{to.Name}') to the " +
                                           $"rate of the transfer.");
            }
        }

        private void Seal()
        {
            foreach (var e in elements)
            {
                if (e.Ins.Count > e.MaxInputs)
                    throw new FormatException($"'{e.Name}' ({e.GetType().Name}) has {e.Ins.Count} flow inputs; it takes {(e.MaxInputs == 0 ? "none" : "at most " + e.MaxInputs)} (join streams with a FlowMerge).");
                if (e.Outs.Count > e.MaxOutputs)
                    throw new FormatException($"'{e.Name}' ({e.GetType().Name}) has {e.Outs.Count} flow outputs; it takes {(e.MaxOutputs == 0 ? "none" : "at most " + e.MaxOutputs)} (divide a stream with a FlowSplit).");
                if (e.Outs.Count < e.MinOutputs)
                    throw new FormatException(e is FlowStation ? $"'{e.Name}' sends a share to its second output but has {e.Outs.Count} output(s)."
                                                               : $"'{e.Name}' ({e.GetType().Name}) needs a flow output.");
                if (e is FlowSplit sp && sp.Mode == SplitMode.Fractions && sp.Fractions != null && sp.Fractions.Length != sp.Outs.Count)
                    throw new FormatException($"'{e.Name}' has {sp.Fractions.Length} fractions for {sp.Outs.Count} outputs.");
                if (e is FlowMerge m && m.Mode == MergeMode.Ratio && m.Ratios != null && m.Ratios.Length != m.Ins.Count)
                    throw new FormatException($"'{e.Name}' has {m.Ratios.Length} ratios for {m.Ins.Count} inputs.");
            }
            order = FlowOrder();
            foreach (var loop in loops)
            {
                var set = new HashSet<FlowElement>(loop);
                if (!loop.Any(e => e.Outs.Any(o => !set.Contains(o.To))))
                    throw new FormatException("The flow loop " + LoopText(loop) + " has no way out: what enters it can never leave. " +
                                              "Give one of its elements an output that leaves the loop (a split to a sink or a tank).");
            }
            SealSharedCapacities();
            WarnUnlimitedTankToTank();
            edges = elements.SelectMany(e => e.Outs).ToList();
            edgeIndex = new Dictionary<FlowEdge, int>();
            for (int i = 0; i < edges.Count; i++) edgeIndex[edges[i]] = i;
            useLp = NeedsLp();
            double capacity = 1, rate = 1;
            foreach (var e in elements)
            {
                if (e is Tank t) capacity = Math.Max(capacity, t.CapacityQ);
                if (e is FlowStation s) capacity = Math.Max(capacity, s.HoldUp);
                if (e is FlowBatcher b) capacity = Math.Max(capacity, b.BatchSize);
                double r = e.RateLimit;
                if (r > 0 && !double.IsInfinity(r)) rate = Math.Max(rate, r);
            }
            Eps = 1e-9 * capacity;
            RateEps = 1e-12 * rate;
            graded = elements.Any(e => e.MakesGrades);
            declaredGrades = Declared();
            sealedNetwork = true;
        }

        // Kahn's order when the network is acyclic (version 1's order); else the order of its strongly connected parts
        // (Tarjan), each loop's elements in build order, the loops noted
        private List<FlowElement> FlowOrder()
        {
            loops = new List<List<FlowElement>>();
            loopOf.Clear();
            var indegree = elements.ToDictionary(e => e, e => e.Ins.Count);
            var ready = new Queue<FlowElement>(elements.Where(e => indegree[e] == 0));
            var result = new List<FlowElement>();
            while (ready.Count > 0)
            {
                var e = ready.Dequeue();
                result.Add(e);
                foreach (var o in e.Outs) if (--indegree[o.To] == 0) ready.Enqueue(o.To);
            }
            if (result.Count == elements.Count) return result;

            var index = new Dictionary<FlowElement, int>();
            var low = new Dictionary<FlowElement, int>();
            var stack = new Stack<FlowElement>();
            var onStack = new HashSet<FlowElement>();
            var parts = new List<List<FlowElement>>();
            int counter = 0;
            void Visit(FlowElement v)
            {
                index[v] = low[v] = counter++;
                stack.Push(v); onStack.Add(v);
                foreach (var o in v.Outs)
                {
                    var w = o.To;
                    if (!index.ContainsKey(w)) { Visit(w); low[v] = Math.Min(low[v], low[w]); }
                    else if (onStack.Contains(w)) low[v] = Math.Min(low[v], index[w]);
                }
                if (low[v] != index[v]) return;
                var part = new List<FlowElement>();
                FlowElement x;
                do { x = stack.Pop(); onStack.Remove(x); part.Add(x); } while (x != v);
                parts.Add(part);
            }
            foreach (var e in elements) if (!index.ContainsKey(e)) Visit(e);
            parts.Reverse();   // Tarjan finds the parts downstream first
            var position = elements.Select((e, i) => (e, i)).ToDictionary(p => p.e, p => p.i);
            result.Clear();
            foreach (var part in parts)
            {
                part.Sort((a, b) => position[a].CompareTo(position[b]));
                if (part.Count > 1 || part[0].Outs.Any(o => o.To == part[0]))
                {
                    foreach (var e in part) loopOf[e] = loops.Count;
                    loops.Add(part);
                }
                result.AddRange(part);
            }
            return result;
        }

        private bool NeedsLp() => Solver == FlowSolver.LinearProgramme || loops.Count > 0 || sharedGroups.Count > 0
                                  || elements.Select(e => e.Priority).Distinct().Count() > 1;

        private static string LoopText(List<FlowElement> loop) => "(" + string.Join(", ", loop.Select(e => "'" + e.Name + "'")) + ")";

        // the shared capacities: the elements of a group and its one max rate
        private void SealSharedCapacities()
        {
            sharedGroups = new List<KeyValuePair<string, List<FlowElement>>>();
            groupCapacity = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var g in elements.Where(e => !string.IsNullOrEmpty(e.CapacityGroup)).GroupBy(e => e.CapacityGroup, StringComparer.Ordinal))
            {
                var members = g.ToList();
                var given = members.Where(e => e.GroupCapacity > 0).ToList();
                string names = string.Join(", ", members.Select(e => "'" + e.Name + "'"));
                if (given.Count == 0)
                    throw new FormatException($"The shared capacity '{g.Key}' ({names}) has no max rate: give it on one of its elements (group capacity).");
                foreach (var e in members.Where(x => !(x.GroupUse > 0) || double.IsInfinity(x.GroupUse)))
                    throw new FormatException($"'{e.Name}': the use of its shared capacity '{g.Key}' per unit of its flow must be > 0.");
                var values = given.Select(e => e.GroupCapacity).Distinct().ToList();
                if (values.Count > 1)
                    throw new FormatException($"The shared capacity '{g.Key}' is given different max rates: " +
                                              string.Join(", ", given.Select(e => $"'{e.Name}' {e.GroupCapacity.ToString("G6", CultureInfo.InvariantCulture)}")) + " — give one.");
                sharedGroups.Add(new KeyValuePair<string, List<FlowElement>>(g.Key, members));
                groupCapacity[g.Key] = values[0];
            }
        }

        // ── the rates ────────────────────────────────────────────────

        private static double InCapFor(FlowEdge e)
        {
            var to = e.To;
            if (to is FlowMerge m && m.Mode == MergeMode.Ratio) return to.CapIn * m.RatioOf(to.Ins.IndexOf(e));
            return to.CapIn;
        }

        private static double Dc(FlowEdge e) => Math.Min(e.Cap, InCapFor(e));

        private static double Share(FlowStation s, int output) => output == 0 ? 1 - s.SecondFraction : s.SecondFraction;

        private void Rates()
        {
            foreach (var e in elements) foreach (var o in e.Outs) { o.Cap = double.PositiveInfinity; o.Rate = 0; }
            for (int it = 0; ; it++)
            {
                if (it > MaxIterations)
                    throw new InvalidOperationException($"Continuous: the rates of the flow network did not settle at t = {clock.GetSimulationTime().ToString("G6", CultureInfo.InvariantCulture)}.");
                Backward();
                if (!Forward()) break;
            }
            foreach (var e in elements)
            {
                double i = 0, o = 0;
                foreach (var x in e.Ins) i += x.Rate;
                foreach (var x in e.Outs) o += x.Rate;
                e.InRate = i < RateEps ? 0 : i;
                e.OutRate = o < RateEps ? 0 : o;
            }
        }

        // what each element can take in, from the sinks up
        private void Backward()
        {
            for (int k = order.Count - 1; k >= 0; k--)
            {
                var e = order[k];
                if (e.Halted || e.Draining && !e.InletOpenWhileDraining) { e.CapIn = 0; continue; }
                switch (e)
                {
                    case FlowSource _: e.CapIn = 0; break;
                    case Discharge _: e.CapIn = 0; break;
                    case FlowSink s: e.CapIn = s.RateNow(s.MaxRate); break;
                    case FlowBatcher b: e.CapIn = b.Waiting || b.Complete ? 0 : b.RateNow(b.MaxRate); break;
                    case FlowFiller f: e.CapIn = f.Filling ? f.RateNow(f.FillRate) : 0; break;
                    case Tank t:
                        if (t.IsFull)
                        {
                            double outCap = t.Outs.Count > 0 ? Math.Min(t.OutLimit, Dc(t.Outs[0])) : 0;
                            e.CapIn = Math.Min(t.InLimit, outCap);
                        }
                        else e.CapIn = t.InLimit;
                        break;
                    case FlowStation st:
                        if (st.BypassNow) { e.CapIn = st.Outs.Count > 0 ? Dc(st.Outs[0]) : 0; break; }
                        if (st.Filling) { e.CapIn = st.RateNow(st.MaxRate); break; }
                        double cap = st.RateNow(st.MaxRate);
                        for (int i = 0; i < 2; i++)
                        {
                            double share = st.Yield * Share(st, i);
                            if (share <= 0) continue;
                            cap = Math.Min(cap, i < st.Outs.Count ? Dc(st.Outs[i]) / share : 0);
                        }
                        e.CapIn = cap;
                        break;
                    case FlowSplit sp:
                        if (sp.Outs.Count == 0) { e.CapIn = 0; break; }
                        double c = sp.Mode == SplitMode.Fractions ? double.PositiveInfinity : 0;
                        for (int i = 0; i < sp.Outs.Count; i++)
                        {
                            if (sp.Mode == SplitMode.Fractions)
                            {
                                double f = sp.FractionOf(i);
                                if (f > 0) c = Math.Min(c, Dc(sp.Outs[i]) / f);
                            }
                            else c += Dc(sp.Outs[i]);
                        }
                        e.CapIn = c;
                        break;
                    case FlowMerge m: e.CapIn = m.Outs.Count > 0 ? Dc(m.Outs[0]) : 0; break;
                    default: e.CapIn = 0; break;
                }
                if (e.CapIn < 0) e.CapIn = 0;
            }
        }

        // what each element sends, from the sources down; true when a bound moved (run both passes again)
        private bool Forward()
        {
            bool changed = false;
            foreach (var e in order)
            {
                double supply = 0;
                foreach (var x in e.Ins) supply += x.Rate;
                // a single input that brings more than the element takes is held back (the backward pass bounds it already;
                // this guards a rounding)
                if (e.Ins.Count == 1 && supply > e.CapIn + RateEps) { changed |= Lower(e.Ins[0], e.CapIn); supply = e.CapIn; }
                switch (e)
                {
                    case FlowSource src:
                        Send(e, 0, e.Halted || src.Exhausted || e.Outs.Count == 0 ? 0 : Math.Min(src.RateNow(src.MaxRate), Dc(e.Outs[0])));
                        break;
                    case Discharge d:
                        if (e.Outs.Count == 0) break;
                        Send(e, 0, e.Halted || !d.Pouring ? 0 : Math.Min(d.RateNow(d.DischargeRate), Dc(e.Outs[0])));
                        break;
                    case Tank t:
                        if (e.Outs.Count == 0) break;
                        double lim = e.Halted ? 0 : Math.Min(t.OutLimit, Dc(e.Outs[0]));
                        if (t.IsEmpty) lim = Math.Min(lim, supply);
                        Send(e, 0, lim);
                        break;
                    case FlowStation st:
                        double total;
                        if (e.Halted) total = 0;
                        else if (e.Draining)
                        {
                            total = st.Held > Eps ? st.RateNow(st.MaxRate) * st.Yield : 0;
                            for (int i = 0; i < 2; i++)
                            {
                                double s = Share(st, i);
                                if (s > 0) total = Math.Min(total, i < st.Outs.Count ? Dc(st.Outs[i]) / s : 0);
                            }
                        }
                        else if (st.BypassNow)
                        {
                            // passed on unchanged, all of it by the main output
                            for (int i = 0; i < st.Outs.Count; i++) Send(e, i, i == 0 ? supply : 0);
                            break;
                        }
                        else if (st.Filling) total = 0;
                        else total = supply * st.Yield;
                        for (int i = 0; i < st.Outs.Count; i++) Send(e, i, total * Share(st, i));
                        break;
                    case FlowSplit sp:
                        double rest = supply;
                        for (int i = 0; i < sp.Outs.Count; i++)
                        {
                            if (sp.Mode == SplitMode.Fractions) Send(e, i, supply * sp.FractionOf(i));
                            else { double r = Math.Min(rest, Dc(sp.Outs[i])); Send(e, i, r); rest -= r; }
                        }
                        break;
                    case FlowMerge m:
                        changed |= Merge(m);
                        break;
                }
            }
            return changed;
        }

        private void Merge(FlowMerge m, out double total)
        {
            total = 0;
            int n = m.Ins.Count;
            var allowed = new double[n];
            double cap = m.Outs.Count > 0 ? Dc(m.Outs[0]) : 0;
            double sum = 0;
            for (int i = 0; i < n; i++) sum += m.Ins[i].Rate;
            switch (m.Mode)
            {
                case MergeMode.Free:
                    double s = sum > cap + RateEps && sum > 0 ? cap / sum : 1;
                    for (int i = 0; i < n; i++) allowed[i] = m.Ins[i].Rate * s;
                    break;
                case MergeMode.Priority:
                    double rest = cap;
                    for (int i = 0; i < n; i++) { allowed[i] = Math.Min(m.Ins[i].Rate, rest); rest -= allowed[i]; }
                    break;
                case MergeMode.Ratio:
                    double t = cap;
                    for (int i = 0; i < n; i++) { double w = m.RatioOf(i); if (w > 0) t = Math.Min(t, m.Ins[i].Rate / w); }
                    for (int i = 0; i < n; i++) allowed[i] = t * m.RatioOf(i);
                    break;
            }
            for (int i = 0; i < n; i++) total += Math.Min(allowed[i], m.Ins[i].Rate);
            lastAllowed = allowed;
        }

        private double[] lastAllowed;

        private bool Merge(FlowMerge m)
        {
            Merge(m, out double total);
            bool changed = false;
            for (int i = 0; i < m.Ins.Count; i++)
                if (lastAllowed[i] < m.Ins[i].Rate - RateEps) changed |= Lower(m.Ins[i], lastAllowed[i]);
            if (m.Outs.Count > 0) Send(m, 0, total);
            return changed;
        }

        private bool Lower(FlowEdge e, double cap)
        {
            cap = Math.Max(0, cap);
            if (cap >= e.Cap - RateEps) return false;
            e.Cap = cap;
            return true;
        }

        private static void Send(FlowElement e, int output, double rate) => e.Outs[output].Rate = Math.Max(0, rate);

        // ── version 2: the linear programme ─────────────────────────

        // the rows of every element's balance and limits over the edge variables (and the shared capacities); a probe adds a
        // free supply into one element's inlet (variable `probeVar`) to see what it could take in
        private List<LpRow> Rows(FlowElement probe = null, int probeVar = -1)
        {
            var rows = new List<LpRow>();
            LpRow Row(LpSense s, double b) { var r = new LpRow(s, b); rows.Add(r); return r; }
            void In(LpRow r, FlowElement e, double k) { foreach (var x in e.Ins) r.Add(edgeIndex[x], k); if (e == probe) r.Add(probeVar, k); }
            void Out(LpRow r, FlowElement e, double k) { foreach (var x in e.Outs) r.Add(edgeIndex[x], k); }
            void InsZero(FlowElement e) { foreach (var x in e.Ins) Row(LpSense.AtMost, 0).Add(edgeIndex[x], 1); if (e == probe) Row(LpSense.AtMost, 0).Add(probeVar, 1); }
            void OutsZero(FlowElement e) { foreach (var x in e.Outs) Row(LpSense.AtMost, 0).Add(edgeIndex[x], 1); }
            void InAtMost(FlowElement e, double v) { if (double.IsPositiveInfinity(v)) return; if (!(v > 0)) InsZero(e); else In(Row(LpSense.AtMost, v), e, 1); }
            void OutAtMost(FlowElement e, double v) { if (double.IsPositiveInfinity(v)) return; if (!(v > 0)) OutsZero(e); else Out(Row(LpSense.AtMost, v), e, 1); }

            foreach (var e in elements)
            {
                if (e.Halted) { InsZero(e); OutsZero(e); continue; }
                if (e.Draining && !e.InletOpenWhileDraining) InsZero(e);
                switch (e)
                {
                    case FlowSource src: OutAtMost(e, src.Exhausted ? 0 : src.RateNow(src.MaxRate)); break;
                    case Discharge d: OutAtMost(e, d.Pouring ? d.RateNow(d.DischargeRate) : 0); break;
                    case FlowSink s: InAtMost(e, s.RateNow(s.MaxRate)); break;
                    case FlowBatcher b: InAtMost(e, b.Waiting || b.Complete ? 0 : b.RateNow(b.MaxRate)); break;
                    case FlowFiller f: InAtMost(e, f.Filling ? f.RateNow(f.FillRate) : 0); break;
                    case Tank t:
                        InAtMost(e, t.InLimit);
                        OutAtMost(e, t.OutLimit);
                        if (t.IsFull) { var r = Row(LpSense.AtMost, 0); In(r, e, 1); Out(r, e, -1); }
                        if (t.IsEmpty) { var r = Row(LpSense.AtMost, 0); Out(r, e, 1); In(r, e, -1); }
                        break;
                    case FlowStation st:
                        if (e.Draining)
                        {
                            OutAtMost(e, st.Held > Eps ? st.RateNow(st.MaxRate) * st.Yield : 0);
                            for (int i = 0; i < 2; i++)
                            {
                                double share = Share(st, i);
                                if (i >= st.Outs.Count) { if (share > 0) OutsZero(e); continue; }
                                var r = Row(LpSense.Equal, 0).Add(edgeIndex[st.Outs[i]], 1);
                                Out(r, e, -share);
                            }
                        }
                        else if (st.BypassNow)
                        {
                            if (st.Outs.Count == 0) { InsZero(e); break; }
                            var r = Row(LpSense.Equal, 0).Add(edgeIndex[st.Outs[0]], 1);
                            In(r, e, -1);
                            for (int i = 1; i < st.Outs.Count; i++) Row(LpSense.AtMost, 0).Add(edgeIndex[st.Outs[i]], 1);
                        }
                        else if (st.Filling) { InAtMost(e, st.RateNow(st.MaxRate)); OutsZero(e); }
                        else
                        {
                            InAtMost(e, st.RateNow(st.MaxRate));
                            for (int i = 0; i < 2; i++)
                            {
                                double share = st.Yield * Share(st, i);
                                if (i >= st.Outs.Count) { if (share > 0) InsZero(e); continue; }
                                var r = Row(LpSense.Equal, 0).Add(edgeIndex[st.Outs[i]], 1);
                                In(r, e, -share);
                            }
                        }
                        break;
                    case FlowSplit sp:
                        if (sp.Outs.Count == 0) { InsZero(e); break; }
                        if (sp.Mode == SplitMode.Fractions)
                            for (int i = 0; i < sp.Outs.Count; i++) In(Row(LpSense.Equal, 0).Add(edgeIndex[sp.Outs[i]], 1), e, -sp.FractionOf(i));
                        else { var r = Row(LpSense.Equal, 0); Out(r, e, 1); In(r, e, -1); }
                        break;
                    case FlowMerge m:
                        if (m.Outs.Count == 0) { InsZero(e); break; }
                        var bal = Row(LpSense.Equal, 0); Out(bal, e, 1); In(bal, e, -1);
                        if (m.Mode == MergeMode.Ratio && e != probe)
                            for (int i = 0; i < m.Ins.Count; i++) Out(Row(LpSense.Equal, 0).Add(edgeIndex[m.Ins[i]], 1), e, -m.RatioOf(i));
                        break;
                    default: InsZero(e); break;
                }
            }
            foreach (var g in sharedGroups)
            {
                var r = Row(LpSense.AtMost, groupCapacity[g.Key]);
                foreach (var e in g.Value) if (e.RatedIsInflow) In(r, e, e.GroupUse); else Out(r, e, e.GroupUse);
            }
            return rows;
        }

        private Dictionary<int, double> Flow(IEnumerable<FlowEdge> list)
        {
            var c = new Dictionary<int, double>();
            foreach (var x in list) { c.TryGetValue(edgeIndex[x], out double k); c[edgeIndex[x]] = k + 1; }
            return c;
        }

        private IEnumerable<FlowEdge> Rated(FlowElement e) => e.RatedIsInflow ? e.Ins : e.Outs;

        private void Maximise(FlowLp lp, Dictionary<int, double> objective)
        {
            if (objective.Count == 0) return;
            if (lp.Maximise(objective) == LpStatus.Unbounded) Unbounded(lp.Ray);
            lp.RestrictToOptimalFace();
        }

        private void Unbounded(double[] ray)
        {
            var names = new List<string>();
            foreach (var e in elements)
                if (e.Outs.Any(o => edgeIndex[o] < ray.Length && ray[edgeIndex[o]] > 1e-12) || e.Ins.Any(o => edgeIndex[o] < ray.Length && ray[edgeIndex[o]] > 1e-12))
                    names.Add("'" + e.Name + "'");
            throw new InvalidOperationException($"Continuous: at t = {clock.GetSimulationTime().ToString("G6", CultureInfo.InvariantCulture)} the flow can grow without limit " +
                                                $"round {string.Join(", ", names)} — nothing on that loop limits its rate: give one of them a rate limit (a tank's max outflow, a unit's max rate).");
        }

        // the rates as the lexicographic optimum of the network's linear programme
        private void RatesLp()
        {
            var lp = Lexicographic(Rows(), sharedCapacities: true);
            foreach (var x in edges) x.Rate = lp.X(edgeIndex[x]);
            foreach (var e in elements)
            {
                double i = 0, o = 0;
                foreach (var x in e.Ins) i += x.Rate;
                foreach (var x in e.Outs) o += x.Rate;
                e.InRate = i < RateEps ? 0 : i;
                e.OutRate = o < RateEps ? 0 : o;
            }
        }

        // the lexicographic optimum over the edge variables of these rows (rates, or the quantities of a transfer at once)
        private FlowLp Lexicographic(List<LpRow> rows, bool sharedCapacities)
        {
            double tolerance = sharedCapacities ? RateEps : Eps;   // rates, or the quantities of a transfer
            int n = edges.Count;
            var lp = new FlowLp(n, rows);
            // 1. the most material out of the origins: sources, pours, tanks with content, draining units
            var origins = new List<FlowEdge>();
            foreach (var e in elements)
                if (e is FlowSource || e is Discharge || e is Tank t && !t.IsEmpty || e is FlowStation && e.Draining) origins.AddRange(e.Outs);
            Maximise(lp, Flow(origins));
            // 2. the element priorities, the highest first; the lowest takes what is left (maximising it too would push
            //    material round a loop for its own sake). An element on a loop counts as its loop: what the loop exchanges
            //    with the rest of the network, never what circulates in it
            var levels = elements.Select(e => e.Priority).Distinct().OrderByDescending(p => p).ToList();
            for (int k = 0; k + 1 < levels.Count; k++)
            {
                var level = elements.Where(e => e.Priority == levels[k]).ToList();
                var served = level.Where(e => !loopOf.ContainsKey(e)).SelectMany(Rated)
                                  .Concat(level.Where(e => loopOf.ContainsKey(e)).Select(e => loopOf[e]).Distinct().SelectMany(LoopExchange));
                Maximise(lp, Flow(served));
            }
            // 3. priority splits and merges, output by output, input by input, in flow order
            foreach (var e in order)
            {
                if (e is FlowSplit sp && sp.Mode == SplitMode.Priority)
                    for (int i = 0; i + 1 < sp.Outs.Count; i++) Maximise(lp, Flow(new[] { sp.Outs[i] }));
                if (e is FlowMerge pm && pm.Mode == MergeMode.Priority)
                    for (int i = 0; i + 1 < pm.Ins.Count; i++) Maximise(lp, Flow(new[] { pm.Ins[i] }));
            }
            // 4. an empty tank passes on all it is brought (version 1's rule; on a loop it may also hold some back)
            Maximise(lp, Flow(elements.OfType<Tank>().Where(t => t.IsEmpty).SelectMany(t => t.Outs)));
            // 5. each free merge shares its room in proportion to what each input could bring (version 1's rule), then each
            //    shared capacity among its elements alike
            //    (a recycle into a merge on its own loop is no competitor: the loop sets its rate)
            foreach (var m in order.OfType<FlowMerge>().Where(x => x.Mode == MergeMode.Free).ToList())
            {
                var competing = m.Ins.Where(x => !(loopOf.TryGetValue(m, out int gm) && loopOf.TryGetValue(x.From, out int gi) && gm == gi)).ToList();
                if (competing.Count > 1) lp = FairShare(lp, competing.Select(x => (IReadOnlyList<FlowEdge>)new[] { x }).ToList(), tolerance);
            }
            if (sharedCapacities)
                foreach (var g in sharedGroups.Where(x => x.Value.Count > 1))
                    lp = g.Value.Any(loopOf.ContainsKey) ? LoopGroupShare(lp, g.Value)
                                                         : FairShare(lp, g.Value.Select(e => (IReadOnlyList<FlowEdge>)Rated(e).ToList()).ToList(), RateEps);
            // 6. no material goes round a loop for nothing: what a loop carries beyond the stages above is the least it can be
            LeastCirculation(lp, edges.Where(x => loopOf.TryGetValue(x.From, out int gf) && loopOf.TryGetValue(x.To, out int gt) && gf == gt));
            return lp;
        }

        // ── transfers at once ────────────────────────────────────────

        // A tank with no max outflow whose material can reach, through elements that set no rate (a split, a merge, a
        // bypassed unit, a tank with neither limit), a tank with no max inflow that has room: nothing limits the rate between
        // them, so the transfer takes no time. It is a quantity, not a rate: the most the path can carry now, bounded by what
        // the first holds and the room in the last, moved before the rates are set (which are then finite). Version 1 gave
        // such a path an infinite rate — its crossing came at once and snapped each tank to its limit, so the second filled
        // to its capacity whatever the first held — and version 2 found its linear programme unbounded.
        private void TransferAtOnce()
        {
            for (int round = 0; round < 4 && UnlimitedPathExists(); round++)
            {
                var lp = Lexicographic(TransferRows(), sharedCapacities: false);
                var q = new double[edges.Count];
                double moved = 0;
                for (int i = 0; i < q.Length; i++)
                {
                    double v = lp.X(i);
                    q[i] = v > Eps * 1e-3 ? v : 0;   // below the quantity tolerance: the simplex's rounding
                    moved += q[i];
                }
                if (!(moved > Eps)) return;
                ApplyTransfer(q);
            }
        }

        // it sets no rate of its own: what it is brought passes on at once (a tank with neither limit only while not full)
        private static bool Unlimited(FlowElement e)
        {
            if (e.Halted || !string.IsNullOrEmpty(e.CapacityGroup)) return false;
            switch (e)
            {
                case FlowSplit _: case FlowMerge _: return true;
                case FlowStation st: return st.BypassNow && !st.Draining;
                case Tank t: return !t.Draining && double.IsPositiveInfinity(t.InLimit) && double.IsPositiveInfinity(t.OutLimit);
                default: return false;
            }
        }

        // a tank with content and no max outflow reaches a tank with room and no max inflow through unlimited elements
        private bool UnlimitedPathExists()
        {
            foreach (var e in elements)
            {
                if (!(e is Tank from) || from.Halted || from.IsEmpty || !double.IsPositiveInfinity(from.OutLimit)
                    || !string.IsNullOrEmpty(from.CapacityGroup)) continue;
                var seen = new HashSet<FlowElement> { from };
                var stack = new Stack<FlowElement>(from.Outs.Select(o => o.To));
                while (stack.Count > 0)
                {
                    var x = stack.Pop();
                    if (!seen.Add(x)) continue;
                    if (x is Tank to && !to.Halted && !to.Draining && double.IsPositiveInfinity(to.InLimit) && !to.IsFull) return true;
                    if (!Unlimited(x)) continue;
                    foreach (var o in x.Outs) stack.Push(o.To);
                }
            }
            return false;
        }

        // the rows of a transfer at once over the edge quantities: an element that sets a rate carries nothing in no time; a
        // tank gives at most what it holds (no max outflow) and takes at most its room (no max inflow); splits, merges and a
        // bypassed unit keep their balance and fractions
        private List<LpRow> TransferRows()
        {
            var rows = new List<LpRow>();
            LpRow Row(LpSense s, double b) { var r = new LpRow(s, b); rows.Add(r); return r; }
            void Zero(IEnumerable<FlowEdge> list) { foreach (var x in list) Row(LpSense.AtMost, 0).Add(edgeIndex[x], 1); }
            foreach (var e in elements)
            {
                bool grouped = !string.IsNullOrEmpty(e.CapacityGroup);
                if (e.Halted) { Zero(e.Ins); Zero(e.Outs); continue; }
                switch (e)
                {
                    case Tank t:
                        bool inOpen = !t.Draining && double.IsPositiveInfinity(t.InLimit);
                        bool outOpen = !grouped && double.IsPositiveInfinity(t.OutLimit);
                        if (!inOpen) Zero(e.Ins);
                        if (!outOpen) Zero(e.Outs);
                        var give = Row(LpSense.AtMost, Math.Max(0, t.Level));
                        foreach (var x in e.Outs) give.Add(edgeIndex[x], 1);
                        foreach (var x in e.Ins) give.Add(edgeIndex[x], -1);
                        var take = Row(LpSense.AtMost, Math.Max(0, t.CapacityQ - t.Level));
                        foreach (var x in e.Ins) take.Add(edgeIndex[x], 1);
                        foreach (var x in e.Outs) take.Add(edgeIndex[x], -1);
                        break;
                    case FlowSplit sp when !grouped && sp.Outs.Count > 0:
                        if (sp.Mode == SplitMode.Fractions)
                            for (int i = 0; i < sp.Outs.Count; i++)
                            {
                                var r = Row(LpSense.Equal, 0).Add(edgeIndex[sp.Outs[i]], 1);
                                foreach (var x in e.Ins) r.Add(edgeIndex[x], -sp.FractionOf(i));
                            }
                        else Balance(e);
                        break;
                    case FlowMerge m when !grouped && m.Outs.Count > 0:
                        Balance(e);
                        if (m.Mode == MergeMode.Ratio)
                            for (int i = 0; i < m.Ins.Count; i++)
                            {
                                var r = Row(LpSense.Equal, 0).Add(edgeIndex[m.Ins[i]], 1);
                                foreach (var x in e.Outs) r.Add(edgeIndex[x], -m.RatioOf(i));
                            }
                        break;
                    case FlowStation st when !grouped && st.BypassNow && !st.Draining && st.Outs.Count > 0:
                        var pass = Row(LpSense.Equal, 0).Add(edgeIndex[st.Outs[0]], 1);
                        foreach (var x in e.Ins) pass.Add(edgeIndex[x], -1);
                        Zero(st.Outs.Skip(1));
                        break;
                    default: Zero(e.Ins); Zero(e.Outs); break;
                }
            }
            return rows;

            void Balance(FlowElement e)
            {
                var r = Row(LpSense.Equal, 0);
                foreach (var x in e.Outs) r.Add(edgeIndex[x], 1);
                foreach (var x in e.Ins) r.Add(edgeIndex[x], -1);
            }
        }

        // moves the quantities of a transfer at once: each element in the order the material reaches it, counted in its
        // flow_in / flow_out (and its grades: the transfer is throughput in no time), a tank's level and blend or lots moved
        private void ApplyTransfer(double[] q)
        {
            bool graded = Graded;
            var carried = new Dictionary<FlowEdge, List<Lot>>();   // graded: what each edge carries, by lot
            foreach (var e in TransferOrder(q))
            {
                double qin = e.Ins.Sum(x => q[edgeIndex[x]]), qout = e.Outs.Sum(x => q[edgeIndex[x]]);
                if (!(qin > 0) && !(qout > 0)) continue;
                var brought = new List<Lot>();
                if (graded)
                    foreach (var x in e.Ins)
                        if (carried.TryGetValue(x, out var lots)) brought.AddRange(lots);
                List<Lot> sent;
                if (e is Tank t) sent = t.TransferAtOnce(qin, brought, qout, graded);
                else if (!graded) sent = null;
                else if (e is FlowMerge m && !string.IsNullOrEmpty(m.Grade)) sent = new List<Lot> { new Lot(qout, Blend.Pure(m.Grade), m.Grade) };
                else if (e is FlowMerge m2)
                {
                    // one stream: the grade they all bring, else the blend judged
                    var w = new Dictionary<string, double>(StringComparer.Ordinal);
                    foreach (var l in brought) (l.Blend ?? Blend.None).AddTo(w, l.Quantity);
                    var b = Blend.Of(w) ?? m2.OutBlend ?? Blend.None;
                    string g = brought.Count > 0 && brought.All(l => l.Grade == brought[0].Grade) ? brought[0].Grade : b.Judge(m2.GradeTolerance);
                    sent = new List<Lot> { new Lot(qout, b, g) };
                }
                else sent = brought.Count > 0 ? brought : new List<Lot> { new Lot(qout, e.OutBlend ?? Blend.None, e.OutGrade) };
                e.Count(qin, qout);
                if (!graded) continue;
                double total = sent.Sum(l => l.Quantity);
                foreach (var x in e.Outs)
                {
                    double share = total > 0 ? q[edgeIndex[x]] / total : 0;
                    if (!(q[edgeIndex[x]] > 0)) continue;
                    carried[x] = sent.Select(l => new Lot(l.Quantity * share, l.Blend, l.Grade)).ToList();
                }
                foreach (var l in sent) e.CountGrade(l.Quantity * (total > 0 ? qout / total : 0), 0, l.Grade);
            }
        }

        // the elements in the order a transfer reaches them (Kahn's order over the edges that carry it; the flow order breaks
        // ties and orders what is left, which only a transfer round a loop would leave)
        private List<FlowElement> TransferOrder(double[] q)
        {
            var indegree = order.ToDictionary(e => e, e => e.Ins.Count(x => q[edgeIndex[x]] > 0));
            var result = new List<FlowElement>();
            var done = new HashSet<FlowElement>();
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (var e in order)
                {
                    if (done.Contains(e) || indegree[e] > 0) continue;
                    done.Add(e); result.Add(e); progress = true;
                    foreach (var x in e.Outs) if (q[edgeIndex[x]] > 0) indegree[x.To]--;
                }
            }
            foreach (var e in order) if (done.Add(e)) result.Add(e);
            return result;
        }

        // flows sharing room: each as much as it can in proportion to what it could carry alone on the current face
        private FlowLp FairShare(FlowLp lp, List<IReadOnlyList<FlowEdge>> flows, double tolerance)
        {
            int n = lp.Variables;   // the share s is a new variable (an earlier fair share's stays, fixed by its face)
            var offer = new double[flows.Count];
            double sum = 0;
            for (int i = 0; i < offer.Length; i++)
            {
                if (lp.Maximise(Flow(flows[i])) == LpStatus.Unbounded) Unbounded(lp.Ray);
                offer[i] = lp.Value();
                sum += offer[i];
            }
            if (lp.Maximise(Flow(flows.SelectMany(f => f))) == LpStatus.Unbounded) Unbounded(lp.Ray);
            if (lp.Value() >= sum - tolerance * Math.Max(1, flows.Count)) { lp.RestrictToOptimalFace(); return lp; }   // all of each fits
            // flow i = s·offer_i, s as large as it can be (exactly so where it can; else at least so)
            foreach (var sense in new[] { LpSense.Equal, LpSense.AtLeast })
            {
                var rows = lp.FaceRows();
                for (int i = 0; i < offer.Length; i++)
                {
                    var r = new LpRow(sense, 0).Add(n, -offer[i]);
                    foreach (var x in flows[i]) r.Add(edgeIndex[x], 1);
                    rows.Add(r);
                }
                FlowLp fair;
                try { fair = new FlowLp(n + 1, rows); }
                catch (InvalidOperationException) { continue; }
                Maximise(fair, new Dictionary<int, double> { [n] = 1 });
                return fair;
            }
            return lp;
        }

        // the least total flow on these loop edges, kept
        private void LeastCirculation(FlowLp lp, IEnumerable<FlowEdge> loopEdges)
        {
            var least = new Dictionary<int, double>();
            foreach (var x in loopEdges) least[edgeIndex[x]] = -1;
            Maximise(lp, least);
        }

        // the edges between a loop and the rest of the network (one end on it)
        private IEnumerable<FlowEdge> LoopExchange(int loop) =>
            edges.Where(x => (loopOf.TryGetValue(x.From, out int a) && a == loop) != (loopOf.TryGetValue(x.To, out int b) && b == loop));

        private IEnumerable<FlowEdge> LoopInside(int loop) =>
            edges.Where(x => loopOf.TryGetValue(x.From, out int a) && a == loop && loopOf.TryGetValue(x.To, out int b) && b == loop);

        // a shared capacity with elements on loops: each its share in proportion to what it could take alone, an element on
        // a loop counted without needless circulation (its loop's exchange the most it can be, then the least flow round
        // the loop) — else the loop would be offered, and pushed round, room it only uses to circulate
        private FlowLp LoopGroupShare(FlowLp lp, List<FlowElement> members)
        {
            int n = lp.Variables;
            var offer = new double[members.Count];
            for (int i = 0; i < members.Count; i++)
            {
                var e = members[i];
                if (!loopOf.TryGetValue(e, out int loop))
                {
                    if (lp.Maximise(Flow(Rated(e))) == LpStatus.Unbounded) Unbounded(lp.Ray);
                    offer[i] = lp.Value();
                    continue;
                }
                var alone = new FlowLp(n, lp.FaceRows());
                Maximise(alone, Flow(LoopExchange(loop)));
                LeastCirculation(alone, LoopInside(loop));
                offer[i] = Rated(e).Sum(x => alone.X(edgeIndex[x]));
            }
            // flow i = s·offer_i, s ≤ 1 as large as it can be (exactly so where it can; else at least so)
            foreach (var sense in new[] { LpSense.Equal, LpSense.AtLeast })
            {
                var rows = lp.FaceRows();
                rows.Add(new LpRow(LpSense.AtMost, 1).Add(n, 1));
                for (int i = 0; i < offer.Length; i++)
                {
                    var r = new LpRow(sense, 0).Add(n, -offer[i]);
                    foreach (var x in Rated(members[i])) r.Add(edgeIndex[x], 1);
                    rows.Add(r);
                }
                FlowLp fair;
                try { fair = new FlowLp(n + 1, rows); }
                catch (InvalidOperationException) { continue; }
                Maximise(fair, new Dictionary<int, double> { [n] = 1 });
                return fair;
            }
            return lp;
        }

        // what an element that does not move could take in if something brought it (BLOCKED when nothing)
        private double CanTakeIn(FlowElement e)
        {
            int n = edges.Count;
            var lp = new FlowLp(n + 1, Rows(e, n));
            return lp.Maximise(new Dictionary<int, double> { [n] = 1 }) == LpStatus.Unbounded ? double.PositiveInfinity : lp.X(n);
        }

        // ── grades round a loop ──────────────────────────────────────

        // the outlet's blend follows its inlet now (a split, a unit holding nothing, a merge without a grade of its own, an
        // empty tank being fed); else it is the element's own (its content, its lot, its grade)
        private bool Follows(FlowElement e)
        {
            switch (e)
            {
                case FlowSource _: case Discharge _: return false;
                case FlowMerge m: return string.IsNullOrEmpty(m.Grade);
                case Tank t:
                    bool holds = t.Level > Eps;
                    if (t.Holding == Holding.Mixed) return holds ? t.Mix == null : t.InRate > RateEps;
                    return !(holds && t.Lots.Head != null && !t.Lots.Head.Adopts);
                case FlowStation s: return !(s.HoldUpMoves && s.Held > Eps && s.Lots.Head != null && !s.Lots.Head.Adopts);
                default: return true;
            }
        }

        // the weights of an element's inlet over the elements feeding it now (a merge: its inputs by rate)
        private static List<KeyValuePair<FlowElement, double>> Feeds(FlowElement e)
        {
            var w = new List<KeyValuePair<FlowElement, double>>();
            if (e.Ins.Count == 0) return w;
            if (e is FlowMerge)
            {
                double total = 0;
                foreach (var x in e.Ins) if (x.Rate > 0) total += x.Rate;
                if (total > 0) { foreach (var x in e.Ins) if (x.Rate > 0) w.Add(new KeyValuePair<FlowElement, double>(x.From, x.Rate / total)); return w; }
            }
            w.Add(new KeyValuePair<FlowElement, double>(e.Ins[0].From, 1));
            return w;
        }

        // A loop's following elements as weights over the others (its holders, what feeds the loop): b = A·b + C·k, so
        // b = (I − A)⁻¹·C·k. Null when singular (material going round with nothing coming in).
        private static Dictionary<FlowElement, Dictionary<FlowElement, double>> Weights(List<FlowElement> following)
        {
            int k = following.Count;
            var at = new Dictionary<FlowElement, int>();
            for (int i = 0; i < k; i++) at[following[i]] = i;
            var a = new double[k, k];
            var known = new List<FlowElement>();
            var knownAt = new Dictionary<FlowElement, int>();
            var c = new List<double[]>();   // per known element, its column
            for (int i = 0; i < k; i++)
            {
                a[i, i] = 1;
                foreach (var f in Feeds(following[i]))
                {
                    if (at.TryGetValue(f.Key, out int j)) { a[i, j] -= f.Value; continue; }
                    if (!knownAt.TryGetValue(f.Key, out int q)) { q = known.Count; knownAt[f.Key] = q; known.Add(f.Key); c.Add(new double[k]); }
                    c[q][i] += f.Value;
                }
            }
            // Gauss–Jordan with partial pivoting on [A | C]
            int nk = known.Count;
            var m = new double[k, k + nk];
            for (int i = 0; i < k; i++)
            {
                for (int j = 0; j < k; j++) m[i, j] = a[i, j];
                for (int q = 0; q < nk; q++) m[i, k + q] = c[q][i];
            }
            for (int col = 0; col < k; col++)
            {
                int piv = col;
                for (int i = col + 1; i < k; i++) if (Math.Abs(m[i, col]) > Math.Abs(m[piv, col])) piv = i;
                if (Math.Abs(m[piv, col]) < 1e-12) return null;
                if (piv != col) for (int j = 0; j < k + nk; j++) { double tmp = m[col, j]; m[col, j] = m[piv, j]; m[piv, j] = tmp; }
                double p = m[col, col];
                for (int j = 0; j < k + nk; j++) m[col, j] /= p;
                for (int i = 0; i < k; i++)
                {
                    if (i == col || m[i, col] == 0) continue;
                    double f = m[i, col];
                    for (int j = 0; j < k + nk; j++) m[i, j] -= f * m[col, j];
                }
            }
            var result = new Dictionary<FlowElement, Dictionary<FlowElement, double>>();
            for (int i = 0; i < k; i++)
            {
                var row = new Dictionary<FlowElement, double>();
                for (int q = 0; q < nk; q++) if (Math.Abs(m[i, k + q]) > 1e-15) row[known[q]] = m[i, k + q];
                result[following[i]] = row;
            }
            return result;
        }

        private static Blend Combine(IEnumerable<KeyValuePair<FlowElement, double>> weights, Func<FlowElement, Blend> blendOf, FlowElement except = null)
        {
            var w = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in weights) if (kv.Key != except && kv.Value > 0) (blendOf(kv.Key) ?? Blend.None).AddTo(w, kv.Value);
            return Blend.Of(w);
        }

        // an element's inlet as weights over the loop's own (non-following) elements and what feeds the loop
        private static IEnumerable<KeyValuePair<FlowElement, double>> InletWeights(FlowElement h, Dictionary<FlowElement, Dictionary<FlowElement, double>> weights)
        {
            if (h.Ins.Count == 0) yield break;
            var from = h.Ins[0].From;
            if (weights.TryGetValue(from, out var row)) { foreach (var kv in row) yield return kv; }
            else yield return new KeyValuePair<FlowElement, double>(from, 1);
        }

        private static double Self(FlowElement h, IEnumerable<KeyValuePair<FlowElement, double>> inlet)
        {
            double r = 0;
            foreach (var kv in inlet) if (kv.Key == h) r += kv.Value;
            return Math.Max(0, Math.Min(1, r));
        }

        // the outlets' blends and grades in flow order; a loop's at once
        private void JudgeAll()
        {
            var done = new HashSet<int>();
            foreach (var e in order)
            {
                if (!loopOf.TryGetValue(e, out int g)) { e.JudgeOutlet(); continue; }
                if (done.Add(g)) JudgeLoop(loops[g]);
            }
        }

        private void JudgeLoop(List<FlowElement> loop)
        {
            var following = new List<FlowElement>();
            foreach (var e in loop)
            {
                e.OnLoop = true;
                e.InletNow = e.InletSent = null;
                e.RecycleShare = 0;
                if (Follows(e)) following.Add(e);
                else e.JudgeOutlet();   // its own content, lot or grade
            }
            var weights = Weights(following);
            if (weights == null) { foreach (var e in following) e.OutBlend = e.OutBlend ?? Blend.None; }
            else foreach (var e in following) e.OutBlend = Combine(weights[e], x => x.OutBlend) ?? Blend.None;
            // the grades: a merge passes the one grade its flowing inputs from outside the following part carry, else judges
            // its blend; a mixed tank judges its blend; the others pass their input's, round the loop until it settles
            var set = new HashSet<FlowElement>(following);
            foreach (var e in following)
            {
                if (e is FlowMerge m)
                {
                    string same = null; bool one = true, any = false;
                    foreach (var x in m.Ins)
                    {
                        if (!(x.Rate > 0) || set.Contains(x.From)) continue;
                        if (!any) { same = x.From.OutGrade; any = true; }
                        else if (x.From.OutGrade != same) one = false;
                    }
                    m.OutGrade = any && one ? same : m.OutBlend.Judge(m.GradeTolerance);
                }
                else if (e is Tank t && t.Holding == Holding.Mixed) t.OutGrade = t.OutBlend.Judge(t.GradeTolerance);
            }
            for (int round = 0; round <= following.Count; round++)
                foreach (var e in following)
                    if (!(e is FlowMerge) && !(e is Tank t && t.Holding == Holding.Mixed)) e.OutGrade = e.InGradeNow;
            // each holder on the loop: the share of its inflow that is its own outflow, and the rest's blend now (also the
            // estimate of what it is fed until the next integration says)
            if (weights == null) return;
            foreach (var h in loop)
            {
                if (set.Contains(h) || h.Ins.Count == 0) continue;
                var inlet = InletWeights(h, weights).ToList();
                h.RecycleShare = Self(h, inlet);
                h.InletNow = h.InletSent = Combine(inlet, x => x.OutBlend, h);
            }
        }

        // a loop's integration: its holders in order, each fed by the blends sent this interval (its own outflow coming back
        // by its recycle share; another holder not yet integrated by its outlet's blend at the interval's start), then the
        // elements that follow their inlet, with what they passed on
        private void IntegrateLoop(List<FlowElement> loop, double now)
        {
            var following = loop.Where(e => Follows(e)).ToList();
            var weights = Weights(following);
            if (weights == null) { foreach (var e in loop) e.Integrate(now); return; }
            var set = new HashSet<FlowElement>(following);
            var integrated = new HashSet<FlowElement>();
            Blend Sent(FlowElement x) => !loopOf.ContainsKey(x) || integrated.Contains(x) ? x.SentBlend ?? x.OutBlend : x.OutBlend;
            foreach (var h in loop)
            {
                if (set.Contains(h)) continue;
                if (h.Ins.Count > 0)
                {
                    var inlet = InletWeights(h, weights).ToList();
                    h.RecycleShare = Self(h, inlet);
                    h.InletSent = Combine(inlet, Sent, h);
                }
                h.Integrate(now);
                integrated.Add(h);
            }
            foreach (var e in following) e.SentBlend = Combine(weights[e], Sent) ?? e.OutBlend;
            foreach (var e in following) e.Integrate(now);
        }

        // ── states and crossings ─────────────────────────────────────

        private void ShowStates()
        {
            foreach (var e in elements)
            {
                if (e.Halted) continue;   // the stop's state is shown by the element
                bool moving = e.InRate > RateEps || e.OutRate > RateEps;
                ElementState s;
                switch (e)
                {
                    case Tank t:
                        // at a limit only while it stays there (a tank empty now but filling is not EMPTY until its next event)
                        double net = t.InRate - t.OutRate;
                        s = t.IsFull && net >= -RateEps ? FlowStates.FULL : t.IsEmpty && net <= RateEps ? FlowStates.EMPTY
                          : moving ? ElementState.PROCESSING : ElementState.IDLE;
                        break;
                    case FlowSource src: s = moving ? ElementState.PROCESSING : src.Exhausted ? ElementState.IDLE : ElementState.BLOCKED; break;
                    case Discharge d: s = d.StateNow(); break;
                    case FlowBatcher b: s = b.StateNow(); break;
                    case FlowFiller f: s = f.StateNow(); break;
                    case FlowSink _: s = moving ? ElementState.PROCESSING : ElementState.STARVED; break;
                    default:
                        if (!moving && useLp) e.CapIn = CanTakeIn(e);
                        s = moving ? ElementState.PROCESSING : e.CapIn <= RateEps ? ElementState.BLOCKED : ElementState.STARVED;
                        break;
                }
                e.ShowState(s);
            }
        }

        private void ScheduleCrossings(double now)
        {
            bool again = false;
            foreach (var e in elements)
            {
                double t = e.TimeToCrossing(RateEps, out Action snap);
                if (double.IsInfinity(t) || snap == null) continue;
                if (now + t <= now) { snap(); again = true; continue; }   // below the clock's resolution: at the limit now
                e.Crossing = clock.Schedule(MarkDirty, t);
            }
            if (again) MarkDirty();
            if (!graded || loops.Count == 0) return;
            // a loop through two or more holders: re-solve while a mixed one's blend still moves toward its inlet's
            double next = double.PositiveInfinity;
            foreach (var loop in loops)
            {
                if (loop.Count(e => (e is Tank || e is FlowStation) && !Follows(e)) < 2) continue;
                foreach (var t in loop.OfType<Tank>())
                    if (t.Holding == Holding.Mixed && t.Level > Eps && t.InRate > RateEps && t.Mix != null && t.InletNow != null && Differs(t.Mix, t.InletNow))
                        next = Math.Min(next, LoopBlendRefresh * t.Level / t.InRate);
            }
            if (!double.IsInfinity(next) && now + next > now) refresh = clock.Schedule(MarkDirty, next);
        }

        private static bool Differs(Blend a, Blend b)
        {
            foreach (string g in a.Grades) if (Math.Abs(a.ShareOf(g) - b.ShareOf(g)) > 1e-6) return true;
            foreach (string g in b.Grades) if (Math.Abs(a.ShareOf(g) - b.ShareOf(g)) > 1e-6) return true;
            return false;
        }
    }
}
