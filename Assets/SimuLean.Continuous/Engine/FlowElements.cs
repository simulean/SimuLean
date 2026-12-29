using System;
using System.Collections.Generic;
using SimuLean.Signals;

namespace SimuLean.Continuous
{
    /// <summary>The states of the continuous elements beyond the engine's (a holder at a limit).</summary>
    public static class FlowStates
    {
        /// <summary>A tank at its capacity: its inflow is held to its outflow.</summary>
        public static readonly ElementState FULL = ElementState.Of("FULL");
        /// <summary>A tank with nothing in it: its outflow is held to its inflow.</summary>
        public static readonly ElementState EMPTY = ElementState.Of("EMPTY");
    }

    /// <summary>A directed flow connection from one element's output to another's input: no capacity, no hold-up.</summary>
    public sealed class FlowEdge
    {
        /// <summary>The element it leaves.</summary>
        public FlowElement From { get; }
        /// <summary>The element it enters.</summary>
        public FlowElement To { get; }
        /// <summary>Its rate (quantity per time unit), constant until the next solve.</summary>
        public double Rate { get; internal set; }
        internal double Cap = double.PositiveInfinity;   // the solver's bound on it (lowered where an input is shared)
        internal FlowEdge(FlowElement from, FlowElement to) { From = from; To = to; }
    }

    /// <summary>
    /// An element carrying continuous material (design: <c>docs/continuous-library-design.md</c>): flow connections in and
    /// out, rates constant between events and set by the network's solver (<see cref="FlowNetwork"/>), its own flow
    /// statistics (the third statistics source: quantities in / out, mean rate, a holder's level) reported through
    /// <see cref="IElementMetrics"/>. No item enters or leaves it. A stop is a rate event: <see cref="StopMode.Immediate"/>
    /// sets its rates to zero keeping what it holds; <see cref="StopMode.AfterCurrent"/> drains it first (the inlet closes,
    /// the outlet runs until it holds nothing, then the stop takes effect). Raises <see cref="SignalKind.RateChanged"/> when
    /// its rate crosses zero or its limit; reactions control it through <see cref="IFlowControl"/> (the types that take an
    /// action say so in <see cref="Refuses"/>).
    /// </summary>
    public abstract class FlowElement : Element, IElementMetrics, IContinuousActivity, IFlowControl
    {
        internal readonly List<FlowEdge> Ins = new List<FlowEdge>();
        internal readonly List<FlowEdge> Outs = new List<FlowEdge>();
        internal FlowNetwork Network;
        internal EventHandle Crossing;

        // solver scratch: the most it can take in now
        internal double CapIn;

        /// <summary>Where the solver may choose (a shared capacity, streams competing for room), the flow of elements with a
        /// higher priority is made as large as it can be first, once the network's throughput is the most it can be.
        /// Different priorities in one network make it use the linear programme (version 2).</summary>
        public int Priority;
        /// <summary>The name of a shared capacity it belongs to (empty: none): the rated flows of its elements (see
        /// <see cref="RatedIsInflow"/>) together stay within the group's <see cref="GroupCapacity"/>.</summary>
        public string CapacityGroup = "";
        /// <summary>The max rate of its shared capacity, given on one element of the group or on several alike (0: given by
        /// another element).</summary>
        public double GroupCapacity;
        /// <summary>What it uses of its shared capacity per unit of its rated flow (1: one for one; steam per litre, energy
        /// per tonne): the group's elements together use at most its <see cref="GroupCapacity"/>.</summary>
        public double GroupUse = 1;
        /// <summary>The flow its own rate limit bounds, and the one a shared capacity and a priority count: its inflow (a sink,
        /// a unit, a split or merge, a batcher, a filler) or its outflow (a source, a tank, a discharge).</summary>
        public virtual bool RatedIsInflow => true;

        // a holder on a loop of a graded network (set by the solver): the share of its inflow that is its own outflow come
        // back, and the blend of the rest of its inflow — now (InletNow) and over the interval being integrated (InletSent)
        internal double RecycleShare;
        internal Blend InletNow, InletSent;
        internal bool OnLoop;

        // a rate a reaction set (SetRate; NaN = the configured one), forgotten at the run's start
        internal double RateSet = double.NaN;
        /// <summary>Its rate limit now: the one a reaction set, else <paramref name="configured"/>.</summary>
        internal double RateNow(double configured) => double.IsNaN(RateSet) ? configured : RateSet;

        // the flow signals found by a solve, raised once it is over; the rate band its RateChanged watches
        private readonly List<FlowSignal> pendingSignals = new List<FlowSignal>();
        private int rateBand;

        // flow statistics (exact integrals of piecewise-constant rates)
        internal double LastT;
        private double statsStart, qIn, qOut;

        // grades (a graded network only): what its outlet carries now — set by the solve — and the blend of what it sent
        // over the interval just integrated (a mixed holder's changes within it)
        internal Blend OutBlend = Blend.None;
        internal string OutGrade = "";
        internal Blend SentBlend;
        // grade statistics of its throughput: off-spec quantity and time, changes of on-spec grade, quantity per grade
        private double offQ, offT;
        private int gradeChanges;
        private string lastGrade;
        private readonly Dictionary<string, double> byGrade = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>The start of the statistics period (the run's start, or the warm-up's end).</summary>
        internal double StatsStart => statsStart;

        protected FlowElement(string name, SimClock clock, IVElement view) : base(name, clock, view)
        {
            Network = FlowNetwork.Of(clock);
            Network.Register(this);
        }

        /// <summary>The flow connections into it.</summary>
        public IReadOnlyList<FlowEdge> Inputs => Ins;
        /// <summary>The flow connections out of it.</summary>
        public IReadOnlyList<FlowEdge> Outputs => Outs;
        /// <summary>Its total inflow rate now.</summary>
        public double InRate { get; internal set; }
        /// <summary>Its total outflow rate now.</summary>
        public double OutRate { get; internal set; }

        /// <summary>The quantity it holds now (a tank's level, a unit's hold-up; 0 for the others).</summary>
        public double Content => Network.ContentNow(this);
        /// <summary>What it holds at <paramref name="time"/> (a view's time, near now): its content carried linearly from its
        /// last integration at the current rates, within its limits. Read-only.</summary>
        public double ContentAt(double time) => ContentAfter(time - LastT);
        /// <summary>Its throughput rate now: a sink's inflow, else its outflow.</summary>
        public double Throughput => ThroughputIsInflow ? InRate : OutRate;
        /// <summary>Its rate limit now: a SetRate in force, else the configured one (infinite = none).</summary>
        public double RateLimitNow => LimitNow;
        internal virtual double ContentStored { get => 0; set { } }
        internal virtual bool IsHolder => false;
        /// <summary>What it holds <paramref name="dt"/> after its last integration at its current rates.</summary>
        internal virtual double ContentAfter(double dt) => 0;

        /// <summary>Its throughput is what it takes in (a sink), else what it sends.</summary>
        internal virtual bool ThroughputIsInflow => false;

        // ── grades ───────────────────────────────────────────────────

        /// <summary>It brings grades into the network (a source's grade or campaign, a discharge's grade label, a merge's
        /// own grade, a tank's initial grade): the network then tracks them.</summary>
        internal virtual bool MakesGrades => false;
        /// <summary>The grades its settings name.</summary>
        internal virtual IEnumerable<string> NamedGrades() { yield break; }
        /// <summary>The blend its (first) input brings now.</summary>
        internal Blend InBlendNow => OnLoop && InletNow != null ? InletNow : Ins.Count > 0 ? Ins[0].From.OutBlend : null;
        /// <summary>The grade its (first) input is on spec for now (null = off-spec).</summary>
        internal string InGradeNow => Ins.Count > 0 ? Ins[0].From.OutGrade : "";
        /// <summary>The blend its (first) input sent over the interval being integrated.</summary>
        internal Blend InSent => OnLoop && InletSent != null ? InletSent : Ins.Count > 0 ? Ins[0].From.SentBlend ?? Ins[0].From.OutBlend : null;
        /// <summary>It sends what it takes in, unchanged (a split, a unit with no hold-up).</summary>
        internal virtual bool PassesBlend => true;
        /// <summary>The blend of its outlet now and the grade it is on spec for (a solve step, in flow order).</summary>
        internal virtual void JudgeOutlet()
        {
            OutBlend = InBlendNow ?? Blend.None;
            OutGrade = InGradeNow;
        }

        /// <summary>The blend of its outlet now (a graded network; the material with no grade otherwise).</summary>
        public Blend OutletBlend => OutBlend;
        /// <summary>The grade its outlet is on spec for now: null while it is off-spec, empty for material with no grade.</summary>
        public string OutletGrade => OutGrade;

        /// <summary>The rate its utilisation is measured against (≤ 0 or infinite: none).</summary>
        protected internal virtual double RateLimit => double.PositiveInfinity;
        /// <summary>Its rate limit now (a reaction's rate, else <see cref="RateLimit"/>): the limit of its RateChanged.</summary>
        internal virtual double LimitNow => double.IsNaN(RateSet) ? RateLimit : RateSet;

        /// <summary>The most it may have in and out (0 = none) — checked when the network is sealed.</summary>
        internal abstract int MaxInputs { get; }
        internal abstract int MaxOutputs { get; }
        internal virtual int MinOutputs => 0;

        /// <summary>A stop holds it (Immediate, or an AfterCurrent one that took effect).</summary>
        internal bool Halted
        {
            get
            {
                foreach (var t in ActiveStops) if (t.Mode == StopMode.Immediate || t.IsEffective) return true;
                return false;
            }
        }

        /// <summary>An AfterCurrent stop waits for it to drain: inlet closed, outlet open.</summary>
        internal bool Draining
        {
            get
            {
                if (Halted) return false;
                foreach (var t in ActiveStops) if (t.Mode == StopMode.AfterCurrent && !t.IsEffective) return true;
                return false;
            }
        }

        /// <summary>An AfterCurrent stop waits while it holds material it can send on (drain first; a holder with no
        /// output keeps its content and stops at once).</summary>
        protected override bool HasWorkInProgress => base.HasWorkInProgress || HoldsWork;
        /// <summary>The work an AfterCurrent stop waits for (a holder: material it can send on).</summary>
        internal virtual bool HoldsWork => IsHolder && Outs.Count > 0 && Network.ContentNow(this) > Network.Eps;
        /// <summary>A drain is over: the stop takes effect (checked at every solve; false = the element ends it itself).</summary>
        internal virtual bool DrainOver => ContentStored <= Network.Eps || Outs.Count == 0;
        /// <summary>While draining its inlet stays open (it finishes the work in hand: a filler its container).</summary>
        internal virtual bool InletOpenWhileDraining => false;

        internal void DrainDone() => AfterWorkCompleted();
        internal void ShowState(ElementState s) { if (CurrentState != s) SetState(s); }

        /// <summary>IContinuousActivity: material moves through it now.</summary>
        public bool IsFlowing => InRate > Network.RateEps || OutRate > Network.RateEps;
        /// <summary>IContinuousActivity: it holds material.</summary>
        public bool HoldsMaterial => IsHolder && Network.ContentNow(this) > Network.Eps;

        public override void Start()
        {
            base.Start();
            Crossing?.Cancel();
            Crossing = null;
            InRate = OutRate = 0;
            foreach (var e in Outs) { e.Rate = 0; e.Cap = double.PositiveInfinity; }
            LastT = simClock.GetSimulationTime();
            statsStart = LastT; qIn = qOut = 0;
            RateSet = double.NaN;
            OutBlend = Blend.None; OutGrade = ""; SentBlend = null;
            RecycleShare = 0; InletNow = InletSent = null; OnLoop = false;
            ResetGradeStats();
            lastGrade = null;
            pendingSignals.Clear();
            rateBand = 0;
            Reset();
            ResetLevelStats();
            Network.Started();
            SetState(ElementState.IDLE);
        }

        /// <summary>Back to its initial content (a run's start).</summary>
        protected virtual void Reset() { }

        // ── the solve's steps of its own ─────────────────────────────

        /// <summary>A level within the tolerance of a limit is at it (and the signals of what it reached are noted).</summary>
        internal virtual void SnapToLimits() { }

        /// <summary>The time to its next crossing (a limit, a threshold) at its current rates, and how to put it exactly there
        /// when it is below the clock's resolution; infinite = none.</summary>
        internal virtual double TimeToCrossing(double rateEps, out Action snap) { snap = null; return double.PositiveInfinity; }

        /// <summary>After a solve: its rate signal, the signals noted during the solve, then its item work (hybrid elements).</summary>
        internal virtual void AfterSolve()
        {
            double r = ThroughputIsInflow ? InRate : OutRate, limit = LimitNow;
            int band = r <= Network.RateEps ? 0 : limit > 0 && !double.IsInfinity(limit) && r >= limit - Network.RateEps ? 2 : 1;
            if (band != rateBand)
            {
                rateBand = band;
                Note(new FlowSignal(SignalKind.RateChanged, null, false, double.NaN, r));
            }
            if (pendingSignals.Count == 0) return;
            var signals = pendingSignals.ToArray();
            pendingSignals.Clear();
            foreach (var s in signals) RaiseFlowSignal(s);
        }

        /// <summary>A signal to raise once the solve is over (only while something listens).</summary>
        internal void Note(FlowSignal signal) { if (FlowSignalHooked) pendingSignals.Add(signal); }

        public override bool RaisesFlowSignal(SignalKind kind) => kind == SignalKind.RateChanged;

        // ── control by reactions (IFlowControl) ──────────────────────

        public virtual string Refuses(ReactionActionKind kind, int fractions) => $"a {GetType().Name} takes no {kind}";

        public void SetRate(double rate)
        {
            if (Refuses(ReactionActionKind.SetRate, 0) is string why) throw new InvalidOperationException(why);
            Change(() => RateSet = Math.Max(0, rate));
        }

        public virtual void SetFractions(IReadOnlyList<double> fractions) => throw new InvalidOperationException(Refuses(ReactionActionKind.SetFractions, fractions?.Count ?? 0));
        public virtual void SetBypass(bool on) => throw new InvalidOperationException(Refuses(ReactionActionKind.Bypass, 0));

        /// <summary>A change of its parameters: everything integrated to now at the old ones, then a rate event.</summary>
        protected void Change(Action change)
        {
            Network.IntegrateAll(simClock.GetSimulationTime());
            change();
            Network.MarkDirty();
        }

        // ── statistics ───────────────────────────────────────────────

        /// <summary>Advances its own integrals to <paramref name="now"/> at the rates held since the last solve.</summary>
        internal virtual void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0)
            {
                qIn += InRate * dt;
                qOut += OutRate * dt;
                if (Network.Graded)
                {
                    if (PassesBlend) SentBlend = InSent;
                    CountGrade((ThroughputIsInflow ? InRate : OutRate) * dt, dt, ThroughputIsInflow ? InGradeNow : OutGrade);
                }
            }
            LastT = now;
        }

        /// <summary>Throughput <paramref name="q"/> over <paramref name="dt"/> on spec for <paramref name="grade"/> (null =
        /// off-spec) into its grade statistics.</summary>
        internal void CountGrade(double q, double dt, string grade)
        {
            if (!(q > 0)) return;
            if (grade == null) { offQ += q; offT += dt; return; }
            byGrade.TryGetValue(grade, out double had);
            byGrade[grade] = had + q;
            if (lastGrade != null && lastGrade != grade) gradeChanges++;
            lastGrade = grade;
        }

        private void ResetGradeStats() { offQ = offT = 0; gradeChanges = 0; byGrade.Clear(); }

        internal virtual void ResetLevelStats() { }

        /// <summary>A quantity counted in or out at once (an item's quantity poured at once, a batch or a fill that leaves
        /// in an item): the exact integrals stay exact across the jump.</summary>
        internal void Count(double inQuantity, double outQuantity) { qIn += inQuantity; qOut += outQuantity; }

        public override void ResetStatistics()
        {
            Network.IntegrateAll(simClock.GetSimulationTime());
            base.ResetStatistics();
            statsStart = simClock.GetSimulationTime();
            qIn = qOut = 0;
            ResetGradeStats();
            ResetLevelStats();
        }

        /// <summary>The statistic names every flow element reports.</summary>
        public static readonly string[] FlowStatistics = { FlowMetrics.FlowIn, FlowMetrics.FlowOut, FlowMetrics.RateAvg, FlowMetrics.RateUtilisation };

        public virtual void ReportMetrics(Action<string, double> set)
        {
            double now = simClock.GetSimulationTime();
            double dt = Math.Max(0, now - LastT);
            double inQ = qIn + InRate * dt, outQ = qOut + OutRate * dt;
            double span = now - statsStart;
            double avg = span > 0 ? (ThroughputIsInflow ? inQ : outQ) / span : 0;
            double limit = RateLimit;
            set(FlowMetrics.FlowIn, inQ);
            set(FlowMetrics.FlowOut, outQ);
            set(FlowMetrics.RateAvg, avg);
            set(FlowMetrics.RateUtilisation, limit > 0 && !double.IsInfinity(limit) ? avg / limit : 0);
            if (!Network.Graded) return;
            // the grade statistics, with the interval since the last solve at its rate and grade
            double q = (ThroughputIsInflow ? InRate : OutRate) * dt;
            string g = ThroughputIsInflow ? InGradeNow : OutGrade;
            bool flowing = q > 0;
            set(FlowMetrics.OffSpecQuantity, offQ + (flowing && g == null ? q : 0));
            set(FlowMetrics.OffSpecTime, offT + (flowing && g == null ? dt : 0));
            set(FlowMetrics.GradeChanges, gradeChanges + (flowing && g != null && lastGrade != null && lastGrade != g ? 1 : 0));
            var grades = new SortedDictionary<string, double>(byGrade, StringComparer.Ordinal);
            foreach (string named in Network.DeclaredGrades) if (!grades.ContainsKey(named)) grades[named] = 0;
            if (flowing && g != null) { grades.TryGetValue(g, out double had); grades[g] = had + q; }
            foreach (var kv in grades) if (kv.Key.Length > 0) set(FlowMetrics.GradeOf(kv.Key), kv.Value);
        }

        /// <summary>A graded network: the quantity of its throughput with no grade (not reported: the grade statistics count
        /// graded material; with <c>grade:&lt;g&gt;</c> and off-spec it makes up the throughput — a conservation check).</summary>
        internal double UngradedThroughputNow
        {
            get
            {
                double dt = Math.Max(0, simClock.GetSimulationTime() - LastT);
                double q = (ThroughputIsInflow ? InRate : OutRate) * dt;
                string g = ThroughputIsInflow ? InGradeNow : OutGrade;
                byGrade.TryGetValue("", out double had);
                return had + (q > 0 && g == "" ? q : 0);
            }
        }

        /// <summary>The quantity it took in over the statistics period (its consumables are counted per unit of it).</summary>
        internal double InQuantityNow => qIn + InRate * Math.Max(0, simClock.GetSimulationTime() - LastT);

        // Element's item side: no item ever enters or leaves a flow element.
        public override int GetQueueLength() => 0;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item theItem) => false;
        public override bool Receive(Item theItem) => false;
        public override bool Unblock() => false;

        protected override void OnStopped(StopToken token) => Network.MarkDirty();
        protected override void OnResumed(StopToken token) => Network.MarkDirty();
        protected override void OnStopShown(ElementState? stop) => Network.MarkDirty();
    }

    /// <summary>The statistic names of the continuous elements (declared by <see cref="ContinuousModule"/>).</summary>
    public static class FlowMetrics
    {
        /// <summary>Quantity that entered (exact integral of the inflow rate).</summary>
        public const string FlowIn = "flow_in";
        /// <summary>Quantity that left.</summary>
        public const string FlowOut = "flow_out";
        /// <summary>Mean throughput rate over the statistics period (outflow; a sink's inflow).</summary>
        public const string RateAvg = "rate_avg";
        /// <summary>Mean outflow rate / the element's rate limit (0 when it has none).</summary>
        public const string RateUtilisation = "rate_utilisation";
        /// <summary>A tank's time-weighted mean level (its capacity unit).</summary>
        public const string LevelAvg = "level_avg";
        /// <summary>A tank's lowest level.</summary>
        public const string LevelMin = "level_min";
        /// <summary>A tank's highest level.</summary>
        public const string LevelMax = "level_max";
        /// <summary>A tank's time at its capacity.</summary>
        public const string TimeFull = "time_full";
        /// <summary>A tank's time empty.</summary>
        public const string TimeEmpty = "time_empty";

        /// <summary>A graded network: the quantity of its throughput that was off-spec (a blend no grade is on spec for).</summary>
        public const string OffSpecQuantity = "offspec_quantity";
        /// <summary>A graded network: the time its throughput flowed off-spec (a mixed tank's: its transition time).</summary>
        public const string OffSpecTime = "offspec_time";
        /// <summary>A graded network: how many times the on-spec grade of its throughput changed (change-overs).</summary>
        public const string GradeChanges = "grade_changes";
        /// <summary>Prefix of the on-spec quantity of one grade through it: <c>grade:whole</c>.</summary>
        public const string GradePrefix = "grade:";
        /// <summary>Prefix of what a unit consumed of a consumable: <c>consumed:steam</c>.</summary>
        public const string ConsumedPrefix = "consumed:";
        /// <summary>The on-spec quantity of <paramref name="grade"/> through an element.</summary>
        public static string GradeOf(string grade) => GradePrefix + grade;
        /// <summary>What a unit consumed of <paramref name="consumable"/>.</summary>
        public static string Consumed(string consumable) => ConsumedPrefix + consumable;

        /// <summary>Every name, in order (the prefixed ones apart).</summary>
        public static readonly string[] All = { FlowIn, FlowOut, RateAvg, RateUtilisation, LevelAvg, LevelMin, LevelMax, TimeFull, TimeEmpty,
                                                OffSpecQuantity, OffSpecTime, GradeChanges };
    }

    /// <summary>Supplies material up to its rate, from an unlimited or a finite quantity (a reservoir, a silo).</summary>
    public sealed class FlowSource : FlowElement
    {
        /// <summary>The most it supplies per time unit.</summary>
        public double MaxRate = 1;
        /// <summary>The quantity it can supply in all (≤ 0 = unlimited).</summary>
        public double Quantity;
        /// <summary>The grade of what it supplies (empty: no grade), unless it has a <see cref="Campaign"/>.</summary>
        public string Grade = "";
        /// <summary>A sequence of lots it supplies in turn, over and over (a grade and its quantity each): the end of a lot is
        /// an event, a grade change-over at its outlet.</summary>
        public List<GradeLot> Campaign = new List<GradeLot>();
        internal double Remaining;

        private int lotIndex;
        private double lotLeft;
        private Blend lotBlend = Blend.None;

        public FlowSource(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        public override bool RatedIsInflow => false;
        internal override int MaxInputs => 0;
        internal override int MaxOutputs => 1;
        protected internal override double RateLimit => MaxRate;
        internal bool Exhausted => Quantity > 0 && Remaining <= Network.Eps;
        internal override bool MakesGrades => !string.IsNullOrEmpty(Grade) || Campaign.Count > 0;
        internal override IEnumerable<string> NamedGrades()
        {
            yield return Grade;
            foreach (var lot in Campaign) yield return lot.Grade;
        }
        internal override bool PassesBlend => false;
        /// <summary>The grade it supplies now (its campaign's lot, else its grade).</summary>
        public string GradeNow => Campaign.Count > 0 ? Campaign[lotIndex].Grade ?? "" : Grade ?? "";

        protected override void Reset()
        {
            Remaining = Quantity > 0 ? Quantity : double.PositiveInfinity;
            lotIndex = 0;
            lotLeft = Campaign.Count > 0 ? Campaign[0].Quantity : double.PositiveInfinity;
            lotBlend = Blend.Pure(GradeNow);
        }
        public override string Refuses(ReactionActionKind kind, int fractions) => kind == ReactionActionKind.SetRate ? null : base.Refuses(kind, fractions);

        internal override void SnapToLimits()
        {
            if (Quantity > 0 && Remaining <= Network.Eps) Remaining = 0;
            if (Campaign.Count > 0 && lotLeft <= Network.Eps)
            {
                // the lot is out: the next one, over and over
                lotIndex = (lotIndex + 1) % Campaign.Count;
                lotLeft = Campaign[lotIndex].Quantity;
                lotBlend = Blend.Pure(GradeNow);
            }
        }

        internal override void JudgeOutlet() { OutBlend = lotBlend; OutGrade = GradeNow; }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            if (!(OutRate > rateEps)) return double.PositiveInfinity;
            double best = double.PositiveInfinity;
            if (Quantity > 0) { best = Remaining / OutRate; snap = () => Remaining = 0; }
            if (Campaign.Count > 0 && Network.Graded && lotLeft / OutRate < best) { best = lotLeft / OutRate; snap = () => lotLeft = 0; }
            return best;
        }

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0 && Quantity > 0) Remaining = Math.Max(0, Remaining - OutRate * dt);
            if (dt > 0 && Campaign.Count > 0) lotLeft = Math.Max(0, lotLeft - OutRate * dt);
            SentBlend = lotBlend;
            base.Integrate(now);
        }
    }

    /// <summary>A lot of a <see cref="FlowSource"/>'s campaign: a grade and the quantity of it supplied.</summary>
    public sealed class GradeLot
    {
        public string Grade;
        public double Quantity;
        public GradeLot(string grade, double quantity) { Grade = grade; Quantity = quantity; }
    }

    /// <summary>Takes material up to its rate (a filling demand, a drying machine, an effluent).</summary>
    public sealed class FlowSink : FlowElement
    {
        /// <summary>The most it takes per time unit.</summary>
        public double MaxRate = 1;

        public FlowSink(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        internal override bool ThroughputIsInflow => true;
        internal override int MaxInputs => 1;
        internal override int MaxOutputs => 0;
        protected internal override double RateLimit => MaxRate;
        public override string Refuses(ReactionActionKind kind, int fractions) => kind == ReactionActionKind.SetRate ? null : base.Refuses(kind, fractions);
    }

    /// <summary>
    /// Holds material up to its capacity. Neither full nor empty it decouples its inflow from its outflow; full, its inflow
    /// is held to its outflow; empty, its outflow to its inflow. Its capacity is in its own unit (m³, tonnes of fibre…),
    /// converted to the network's quantity by <see cref="UnitFactor"/>. Raises <see cref="SignalKind.Full"/> and
    /// <see cref="SignalKind.Empty"/> when it becomes full or empty, and <see cref="SignalKind.LevelReached"/> at its named
    /// <see cref="Thresholds"/> (each a band: rising at its rising level, then falling at its lower falling level); its
    /// initial level raises none.
    /// </summary>
    public sealed class Tank : FlowElement
    {
        /// <summary>Capacity, in the tank's unit.</summary>
        public double Capacity = 1;
        /// <summary>Network quantity per unit of capacity (a tank in m³ of pulp at 10 % holds 0.1 t of fibre per m³).</summary>
        public double UnitFactor = 1;
        /// <summary>Level at the start, in the tank's unit.</summary>
        public double InitialLevel;
        /// <summary>Most inflow per time unit (≤ 0 = no limit).</summary>
        public double MaxIn;
        /// <summary>Most outflow per time unit (≤ 0 = no limit).</summary>
        public double MaxOut;

        /// <summary>Named level thresholds, in the tank's unit (a band each: rising level above its falling level).</summary>
        public List<LevelThreshold> Thresholds = new List<LevelThreshold>();

        /// <summary>How it keeps grades: mixed (agitated) or first in, first out (plug flow).</summary>
        public Holding Holding = Holding.Mixed;
        /// <summary>The grade of its initial level (empty: it takes the grade of the first material that comes in).</summary>
        public string InitialGrade = "";
        /// <summary>Mixed: its outlet is on spec for its leading grade while that grade's share is at least 1 − this.</summary>
        public double GradeTolerance = 0.01;

        internal double Level;   // in network quantity
        internal Blend Mix;      // mixed: the content's blend (null: the initial content, which takes the first grade in)
        internal readonly LotQueue Lots = new LotQueue();   // FIFO: the lots, oldest first
        private double levelArea, levelMin, levelMax, timeFull, timeEmpty;
        private bool[] above;    // each threshold: last crossed rising (the next signal is its fall)
        private bool wasFull, wasEmpty;

        public Tank(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        public override bool RatedIsInflow => false;
        internal override int MaxInputs => 1;
        internal override int MaxOutputs => 1;
        internal override bool IsHolder => true;
        internal override double ContentStored { get => Level; set => Level = value; }
        internal double CapacityQ => Capacity * UnitFactor;
        /// <summary>Its capacity in the network's quantity (capacity × unit factor).</summary>
        public double CapacityQuantity => CapacityQ;
        /// <summary>How full it is at <paramref name="time"/> (a view's time), from 0 (empty) to 1 (full).</summary>
        public double FillAt(double time) => CapacityQ > 0 ? Math.Max(0, Math.Min(1, ContentAt(time) / CapacityQ)) : 0;
        internal double InLimit => MaxIn > 0 ? MaxIn : double.PositiveInfinity;
        internal double OutLimit => MaxOut > 0 ? MaxOut : double.PositiveInfinity;
        protected internal override double RateLimit => OutLimit;
        internal bool IsFull => Level >= CapacityQ - Network.Eps;
        internal bool IsEmpty => Level <= Network.Eps;

        protected override void Reset()
        {
            Level = Math.Max(0, Math.Min(InitialLevel, Capacity)) * UnitFactor;
            above = new bool[Thresholds.Count];
            for (int i = 0; i < above.Length; i++) above[i] = Level >= Thresholds[i].Rising * UnitFactor;
            wasFull = Level >= CapacityQ;
            wasEmpty = Level <= 0;
            bool graded = !string.IsNullOrEmpty(InitialGrade);
            Mix = graded ? Blend.Pure(InitialGrade) : null;
            Lots.Initial(Level, graded ? Mix : Blend.None, graded ? InitialGrade : "", adopts: !graded);
        }

        internal override double ContentAfter(double dt) => Math.Max(0, Math.Min(CapacityQ, Level + (InRate - OutRate) * dt));

        internal override bool MakesGrades => !string.IsNullOrEmpty(InitialGrade);
        internal override IEnumerable<string> NamedGrades() { yield return InitialGrade; }
        internal override bool PassesBlend => false;

        // mixed: the rates its closed form sees — on a loop that brings part of its own outflow back, that part is neither
        // in nor out (what comes back has the content's blend): inflow qi·(1 − r), outflow qo − r·qi, the level unchanged
        private double MixIn => RecycleShare > 0 ? InRate * (1 - RecycleShare) : InRate;
        private double MixOut => RecycleShare > 0 ? Math.Max(0, OutRate - RecycleShare * InRate) : OutRate;

        /// <summary>The blend of what it holds now (mixed: the content's, by the closed form since the last event; FIFO: the
        /// oldest lot's at the last event).</summary>
        public Blend ContentBlend
        {
            get
            {
                if (Holding == Holding.Fifo) return Lots.Head?.Blend ?? Blend.None;
                var u = InSent;
                if (Mix == null || u == null) return Mix ?? u ?? Blend.None;
                double dt = Math.Max(0, simClock.GetSimulationTime() - LastT);
                return Blend.Toward(Mix, u, MixedVessel.Phi(Level, MixIn, MixOut, dt, Network.RateEps, Network.Eps));
            }
        }
        /// <summary>FIFO: how many lots it holds.</summary>
        public int LotCount => Holding == Holding.Fifo ? Lots.Count : (Level > 0 ? 1 : 0);

        internal override void JudgeOutlet()
        {
            var inBlend = InBlendNow;
            bool holds = Level > Network.Eps;
            if (Holding == Holding.Mixed)
            {
                // empty and fed, it passes its feed on; else its content (which takes the feed's grade when it has none)
                var b = (holds ? Mix ?? inBlend : InRate > Network.RateEps ? inBlend : Mix) ?? Blend.None;
                OutBlend = b;
                OutGrade = b.Judge(GradeTolerance);
            }
            else
            {
                var h = Lots.Head;
                if (holds && h != null && !h.Adopts) { OutBlend = h.Blend ?? Blend.None; OutGrade = h.Grade; }   // (initial content takes the feed's)
                else { OutBlend = inBlend ?? Blend.None; OutGrade = InGradeNow; }
            }
        }

        // the grades over an interval (before the level moves): the mixed closed form, or the lots in and out
        private void IntegrateGrades(double dt)
        {
            double qi = InRate, qo = OutRate, v0 = Level, v1 = Math.Max(0, Level + (qi - qo) * dt);
            var u = InSent;
            if (Holding == Holding.Mixed)
            {
                qi = MixIn; qo = MixOut;
                if (qi * dt > 0 && u != null)
                {
                    var c0 = Mix ?? u;
                    double phi = MixedVessel.Phi(v0, qi, qo, dt, Network.RateEps, Network.Eps);
                    var c1 = Blend.Toward(c0, u, phi);
                    if (qo * dt > 0)
                    {
                        // what left, by grade, from the balance: what came in plus what it held less what it holds
                        var w = new Dictionary<string, double>(StringComparer.Ordinal);
                        u.AddTo(w, qi * dt);
                        c0.AddTo(w, v0);
                        c1.AddTo(w, -v1);
                        SentBlend = Blend.Of(w) ?? c1;
                    }
                    Mix = c1;
                }
                else SentBlend = Mix ?? OutBlend;   // no grade of its own yet: what its outlet is labelled
            }
            else if (RecycleShare > 0)
            {
                // on its own loop: what leaves first, then what comes in — the rest of its inflow and its outflow come back
                var sent = Lots.Take(qo * dt);
                SentBlend = sent ?? u ?? Blend.None;
                Lots.Add(qi * dt, Blend.Mix(u, qi * (1 - RecycleShare) * dt, sent, qi * RecycleShare * dt) ?? Blend.None, InGradeNow);
            }
            else
            {
                Lots.Add(qi * dt, u ?? Blend.None, InGradeNow);
                SentBlend = Lots.Take(qo * dt) ?? u ?? Blend.None;
            }
        }

        public override bool RaisesFlowSignal(SignalKind kind)
            => base.RaisesFlowSignal(kind) || kind == SignalKind.Full || kind == SignalKind.Empty || kind == SignalKind.LevelReached && Thresholds.Count > 0;

        public override IEnumerable<string> LevelThresholdNames { get { foreach (var t in Thresholds) yield return t.Name; } }

        /// <summary>A sudden quantity (a pour at once, <see cref="Discharge"/>): in at once, above its capacity at most, of
        /// <paramref name="blend"/> on spec for <paramref name="grade"/>.</summary>
        internal void Jump(double quantity, Blend blend, string grade)
        {
            double q = Math.Min(CapacityQ, Level + quantity) - Level;
            if (Network.Graded && q > 0)
            {
                if (Holding == Holding.Mixed) Mix = Level > Network.Eps && Mix != null ? Blend.Mix(Mix, Level, blend, q) : blend;
                else Lots.Add(q, blend, grade);
            }
            Level += q;
            levelMax = Math.Max(levelMax, Level);
        }

        /// <summary>A transfer at once (no rate limits it): <paramref name="qin"/> in, of the lots <paramref name="brought"/>
        /// (graded), then <paramref name="qout"/> out — mixed, of the content with what came in; FIFO, from the oldest lot. The
        /// lots it sent (graded), else null.</summary>
        internal List<Lot> TransferAtOnce(double qin, List<Lot> brought, double qout, bool graded)
        {
            List<Lot> sent = null;
            double level0 = Level;
            if (graded)
            {
                // the lots carry the quantity in (their sum is qin); the level moves by qin below
                foreach (var l in brought)
                {
                    if (!(l.Quantity > 0)) continue;
                    if (Holding == Holding.Mixed) Mix = Level > Network.Eps && Mix != null ? Blend.Mix(Mix, Level, l.Blend, l.Quantity) : l.Blend;
                    else Lots.Add(l.Quantity, l.Blend, l.Grade);
                    Level += l.Quantity;
                }
                Level = level0 + qin;
                if (qout > 0)
                {
                    if (Holding == Holding.Mixed)
                    {
                        var b = Mix ?? Blend.None;
                        sent = new List<Lot> { new Lot(qout, b, b.Judge(GradeTolerance)) };
                    }
                    else sent = Lots.TakeLots(qout);
                }
                else sent = new List<Lot>();
            }
            else Level += qin;
            Level -= qout;
            Level = Math.Max(0, Math.Min(CapacityQ, Level));   // the simplex's rounding past a limit (the snap follows)
            levelMin = Math.Min(levelMin, Level);
            levelMax = Math.Max(levelMax, Level);
            return sent;
        }

        internal override void SnapToLimits()
        {
            double eps = Network.Eps;
            if (Level >= CapacityQ - eps) Level = CapacityQ;
            else if (Level <= eps) Level = 0;
            if (Holding == Holding.Fifo) Lots.Match(Level, eps);
            double shown = Level / UnitFactor;
            bool full = IsFull, empty = IsEmpty;
            if (full && !wasFull) Note(new FlowSignal(SignalKind.Full, null, true, shown, double.NaN));
            if (empty && !wasEmpty) Note(new FlowSignal(SignalKind.Empty, null, false, shown, double.NaN));
            wasFull = full; wasEmpty = empty;
            for (int i = 0; i < above.Length; i++)
            {
                var th = Thresholds[i];
                if (!above[i] && Level >= th.Rising * UnitFactor - eps) { above[i] = true; Note(new FlowSignal(SignalKind.LevelReached, th.Name, true, shown, double.NaN)); }
                else if (above[i] && Level <= th.Falling * UnitFactor + eps) { above[i] = false; Note(new FlowSignal(SignalKind.LevelReached, th.Name, false, shown, double.NaN)); }
            }
        }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            double net = InRate - OutRate, best = double.PositiveInfinity;
            if (net > rateEps && !IsFull) { best = (CapacityQ - Level) / net; snap = () => Level = CapacityQ; }
            else if (net < -rateEps && !IsEmpty) { best = Level / -net; snap = () => Level = 0; }
            for (int i = 0; i < above.Length; i++)
            {
                double target = !above[i] ? Thresholds[i].Rising * UnitFactor : Thresholds[i].Falling * UnitFactor;
                double t = !above[i] && net > rateEps && Level < target ? (target - Level) / net
                         : above[i] && net < -rateEps && Level > target ? (Level - target) / -net : double.PositiveInfinity;
                if (t < best) { best = t; snap = () => Level = target; }
            }
            if (Network.Graded && Level > Network.Eps)
            {
                if (Holding == Holding.Mixed && MixIn > rateEps && Mix != null && InBlendNow is Blend u)
                {
                    double t = SpecCrossing(u, rateEps, out double phi);
                    if (t < best) { best = t; var c0 = Mix; snap = () => Mix = Blend.Toward(c0, u, phi); }
                }
                else if (Holding == Holding.Fifo && OutRate > rateEps && Lots.Head != null
                         && (Lots.Count > 1 || InRate > rateEps && InGradeNow != Lots.Head.Grade))   // something else follows it
                {
                    double t = Lots.Head.Quantity / OutRate;   // the end of the oldest lot reaches the outlet
                    if (t < best) { best = t; snap = () => Lots.DropHead(); }
                }
            }
            return best;
        }

        // mixed: the next instant a grade's share crosses 1 − tolerance (on spec rising to it, off spec falling below it), from
        // the closed form c = u + (c0 − u)·φ; φ there in phi
        private double SpecCrossing(Blend u, double rateEps, out double phi)
        {
            phi = 1;
            double best = double.PositiveInfinity, j = 1 - GradeTolerance, slack = Blend.SpecSlack;
            var grades = new HashSet<string>(Mix.Grades, StringComparer.Ordinal);
            grades.UnionWith(u.Grades);
            foreach (string g in grades)
            {
                if (g == Blend.OffSpec) continue;
                double c0 = Mix.ShareOf(g), ug = u.ShareOf(g), target;
                if (c0 < j - slack && ug > j) target = j;                        // rising: on spec when it reaches it
                else if (c0 >= j - slack && ug < j - 2 * slack) target = j - 2 * slack;   // falling: off spec just below
                else continue;
                double p = (target - ug) / (c0 - ug);
                double t = MixedVessel.TimeTo(p, Level, MixIn, MixOut, rateEps);
                if (t < best) { best = t; phi = p; }
            }
            return best;
        }

        internal override void ResetLevelStats()
        {
            levelArea = timeFull = timeEmpty = 0;
            levelMin = levelMax = Level;
        }

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0)
            {
                if (Network.Graded) IntegrateGrades(dt);
                double l0 = Level, l1 = Level + (InRate - OutRate) * dt;
                levelArea += (l0 + l1) / 2 * dt;   // the level is linear between events: the trapezoid is exact
                levelMin = Math.Min(levelMin, Math.Min(l0, l1));
                levelMax = Math.Max(levelMax, Math.Max(l0, l1));
                if (IsFull && InRate - OutRate >= -Network.RateEps) timeFull += dt;
                if (IsEmpty && InRate - OutRate <= Network.RateEps) timeEmpty += dt;
                Level = l1;
            }
            base.Integrate(now);
        }

        public override void ReportMetrics(Action<string, double> set)
        {
            base.ReportMetrics(set);
            double now = simClock.GetSimulationTime();
            double dt = Math.Max(0, now - LastT);
            double l1 = Level + (InRate - OutRate) * dt;
            double area = levelArea + (Level + l1) / 2 * dt;
            double span = now - StatsStart;
            double f = UnitFactor != 0 ? 1 / UnitFactor : 1;
            set(FlowMetrics.LevelAvg, (span > 0 ? area / span : Level) * f);
            set(FlowMetrics.LevelMin, Math.Max(0, Math.Min(levelMin, l1)) * f);
            set(FlowMetrics.LevelMax, Math.Max(levelMax, l1) * f);
            set(FlowMetrics.TimeFull, timeFull + (IsFull && InRate - OutRate >= -Network.RateEps ? dt : 0));
            set(FlowMetrics.TimeEmpty, timeEmpty + (IsEmpty && InRate - OutRate <= Network.RateEps ? dt : 0));
        }
    }

    /// <summary>
    /// A continuous unit (a washer, a screen, a pasteuriser, a reactor in a pumped line): full displacement — what enters
    /// pushes the same quantity × <see cref="Yield"/> out, split between its outputs by <see cref="SecondFraction"/>. It
    /// holds <see cref="HoldUp"/> while running (retention time = hold-up / rate): after a drain it fills that hold-up again
    /// before anything leaves. A reaction may set its rate or switch its <see cref="Bypass"/>: on, it passes its flow
    /// unchanged and unlimited to its main output, its hold-up kept as it is.
    /// </summary>
    public sealed class FlowStation : FlowElement
    {
        /// <summary>The most it takes in per time unit.</summary>
        public double MaxRate = 1;
        /// <summary>Out / in (a loss, a concentration).</summary>
        public double Yield = 1;
        /// <summary>What it holds when running (input quantity).</summary>
        public double HoldUp;
        /// <summary>The share of its output that leaves by its second output (rejects, filtrate).</summary>
        public double SecondFraction;

        /// <summary>Passes its flow unchanged and unlimited to its main output (yield 1, no rate limit, nothing held back).</summary>
        public bool Bypass;

        /// <summary>What it consumes per unit it takes in (steam, a chemical, energy): <c>consumed:&lt;name&gt;</c>.</summary>
        public List<Consumable> Consumption = new List<Consumable>();

        internal double Held;   // input quantity inside
        private double processedIn;   // what it took in while not bypassed (its consumables are per unit of it)
        internal readonly LotQueue Lots = new LotQueue();   // its hold-up's lots, in plug flow (full displacement)
        internal bool BypassNow;   // the bypass now (a reaction's switch, else Bypass)

        public FlowStation(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        internal override int MaxInputs => 1;
        internal override int MaxOutputs => SecondFraction > 0 ? 2 : 1;
        internal override int MinOutputs => SecondFraction > 0 ? 2 : 0;
        internal override bool IsHolder => HoldUp > 0;
        internal override double ContentStored { get => Held; set => Held = value; }
        protected internal override double RateLimit => MaxRate;
        internal bool Filling => HoldUp > 0 && Held < HoldUp - Network.Eps;
        protected override void Reset()
        {
            Held = HoldUp; BypassNow = Bypass; processedIn = 0;
            Lots.Initial(Held, Blend.None, "", adopts: true);   // its first hold-up takes the grade of the first material in
        }

        internal override bool PassesBlend => !HoldUpMoves;

        internal override void ResetLevelStats() => processedIn = 0;

        internal override void JudgeOutlet()
        {
            var h = Lots.Head;
            if (HoldUpMoves && Held > Network.Eps && h != null && !h.Adopts) { OutBlend = h.Blend ?? Blend.None; OutGrade = h.Grade; }
            else base.JudgeOutlet();
        }

        public override void ReportMetrics(Action<string, double> set)
        {
            base.ReportMetrics(set);
            if (Consumption.Count == 0) return;
            bool processing = !(BypassNow && !Draining);
            double input = processedIn + (processing ? InRate * Math.Max(0, simClock.GetSimulationTime() - LastT) : 0);
            foreach (var c in Consumption) set(FlowMetrics.Consumed(c.Name), c.PerUnit * input);
        }

        // the hold-up moves while it works (not bypassed): in less what its output displaced
        internal bool HoldUpMoves => HoldUp > 0 && Yield > 0 && !(BypassNow && !Draining);

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0 && !(BypassNow && !Draining)) processedIn += InRate * dt;
            if (dt > 0 && HoldUpMoves)
            {
                if (Network.Graded && RecycleShare > 0)
                {
                    // on its own loop: what leaves first, then what comes in (part of it is that outflow come back)
                    var sent = Lots.Take(OutRate / Yield * dt);
                    SentBlend = sent ?? InSent ?? Blend.None;
                    Lots.Add(InRate * dt, Blend.Mix(InSent, InRate * (1 - RecycleShare) * dt, sent, InRate * RecycleShare * dt) ?? Blend.None, InGradeNow);
                }
                else if (Network.Graded)
                {
                    Lots.Add(InRate * dt, InSent ?? Blend.None, InGradeNow);
                    SentBlend = Lots.Take(OutRate / Yield * dt) ?? InSent ?? Blend.None;
                }
                Held = Math.Max(0, Math.Min(HoldUp, Held + (InRate - OutRate / Yield) * dt));
                if (Network.Graded) Lots.Match(Held, Network.Eps);
            }
            base.Integrate(now);
        }

        internal override double ContentAfter(double dt)
            => HoldUpMoves ? Math.Max(0, Math.Min(HoldUp, Held + (InRate - OutRate / Yield) * dt)) : HoldUp > 0 ? Held : 0;

        public override string Refuses(ReactionActionKind kind, int fractions)
            => kind == ReactionActionKind.SetRate || kind == ReactionActionKind.Bypass ? null : base.Refuses(kind, fractions);

        public override void SetBypass(bool on) => Change(() => BypassNow = on);

        internal override void SnapToLimits()
        {
            if (HoldUp <= 0) return;
            if (Held >= HoldUp - Network.Eps) Held = HoldUp;
            else if (Held <= Network.Eps) Held = 0;
        }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            if (!HoldUpMoves) return double.PositiveInfinity;
            double d = InRate - OutRate / Yield, best = double.PositiveInfinity;
            if (d > rateEps && Held < HoldUp) { snap = () => Held = HoldUp; best = (HoldUp - Held) / d; }
            else if (d < -rateEps && Held > 0) { snap = () => Held = 0; best = Held / -d; }
            if (Network.Graded && OutRate > rateEps && Lots.Head != null && !Lots.Head.Adopts
                && (Lots.Count > 1 || InRate > rateEps && InGradeNow != Lots.Head.Grade))   // something else follows it
            {
                double t = Lots.Head.Quantity / (OutRate / Yield);   // the end of the oldest lot reaches the outlet
                if (t < best) { best = t; snap = () => Lots.DropHead(); }
            }
            return best;
        }
    }

    /// <summary>How a <see cref="FlowSplit"/> divides its stream.</summary>
    public enum SplitMode
    {
        /// <summary>Fixed fractions: every output takes its share; one that cannot holds back the whole stream.</summary>
        Fractions,
        /// <summary>The first output takes what it can, the rest goes to the next (an overflow, a bypass).</summary>
        Priority,
    }

    /// <summary>Divides one stream into several (fixed fractions, or in priority order).</summary>
    public sealed class FlowSplit : FlowElement
    {
        /// <summary>How the stream is divided.</summary>
        public SplitMode Mode = SplitMode.Fractions;
        /// <summary>The share of each output, in the order of its outputs (normalised).</summary>
        public double[] Fractions;

        private double[] fractionsSet;   // a reaction's fractions (SetFractions), forgotten at the run's start

        public FlowSplit(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        internal override int MaxInputs => 1;
        internal override int MaxOutputs => int.MaxValue;
        protected override void Reset() => fractionsSet = null;
        internal double FractionOf(int i)
        {
            var fractions = fractionsSet ?? Fractions;
            if (fractions == null || fractions.Length != Outs.Count) return 1.0 / Outs.Count;
            double sum = 0;
            foreach (double f in fractions) sum += f;
            return fractions[i] / sum;
        }

        public override string Refuses(ReactionActionKind kind, int fractions)
        {
            if (kind != ReactionActionKind.SetFractions) return base.Refuses(kind, fractions);
            if (Mode != SplitMode.Fractions) return "it splits by priority, not by fractions";
            return fractions == Outs.Count ? null : $"it has {Outs.Count} outputs, not {fractions}";
        }

        public override void SetFractions(IReadOnlyList<double> fractions)
        {
            if (Refuses(ReactionActionKind.SetFractions, fractions?.Count ?? 0) is string why) throw new InvalidOperationException(why);
            double sum = 0;
            foreach (double f in fractions)
            {
                if (f < 0 || double.IsNaN(f) || double.IsInfinity(f)) throw new InvalidOperationException("the fractions must be numbers ≥ 0.");
                sum += f;
            }
            if (!(sum > 0)) throw new InvalidOperationException("the fractions must not all be 0.");
            var copy = new double[fractions.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = fractions[i];
            Change(() => fractionsSet = copy);
        }
    }

    /// <summary>How a <see cref="FlowMerge"/> joins its streams.</summary>
    public enum MergeMode
    {
        /// <summary>Every input as it comes; when the outlet cannot take them all, held back in proportion to what each
        /// brings, each counted up to what the outlet can take.</summary>
        Free,
        /// <summary>Fixed proportions (a recipe, a dilution): the scarcest input sets the pace of all.</summary>
        Ratio,
        /// <summary>The first input first; the others take what room is left.</summary>
        Priority,
    }

    /// <summary>Joins several streams into one.</summary>
    public sealed class FlowMerge : FlowElement
    {
        /// <summary>How the streams are joined.</summary>
        public MergeMode Mode = MergeMode.Free;
        /// <summary>The proportion of each input (Ratio), in the order its inputs are connected (normalised).</summary>
        public double[] Ratios;
        /// <summary>The grade of what it makes (a recipe makes a product of its own); empty: the blend of its inputs, on spec
        /// when they all bring the same grade or a grade's share is at least 1 − <see cref="GradeTolerance"/>.</summary>
        public string Grade = "";
        /// <summary>Without a grade of its own: the most share of other grades its outlet may carry and stay on spec.</summary>
        public double GradeTolerance = 0.01;

        public FlowMerge(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }
        internal override int MaxInputs => int.MaxValue;
        internal override int MaxOutputs => 1;
        internal override bool MakesGrades => !string.IsNullOrEmpty(Grade);
        internal override IEnumerable<string> NamedGrades() { yield return Grade; }
        internal override bool PassesBlend => false;

        // its inputs' blends weighted by their rates (now, or over the interval)
        private Blend Weighted(bool sent)
        {
            var w = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var e in Ins)
                if (e.Rate > 0) (sent ? e.From.SentBlend ?? e.From.OutBlend : e.From.OutBlend)?.AddTo(w, e.Rate);
            return Blend.Of(w);
        }

        internal override void JudgeOutlet()
        {
            if (!string.IsNullOrEmpty(Grade)) { OutBlend = Blend.Pure(Grade); OutGrade = Grade; return; }
            OutBlend = Weighted(false) ?? (Ins.Count > 0 ? Ins[0].From.OutBlend : null) ?? Blend.None;
            // the same grade from every input that flows is that grade; else the blend is judged
            string same = null; bool one = true, any = false;
            foreach (var e in Ins)
            {
                if (!(e.Rate > 0)) continue;
                if (!any) { same = e.From.OutGrade; any = true; }
                else if (e.From.OutGrade != same) one = false;
            }
            OutGrade = any && one ? same : OutBlend.Judge(GradeTolerance);
        }

        internal override void Integrate(double now)
        {
            if (now - LastT > 0 && Network.Graded)
                SentBlend = !string.IsNullOrEmpty(Grade) ? OutBlend : Weighted(true) ?? OutBlend;
            base.Integrate(now);
        }
        internal double RatioOf(int i)
        {
            if (Ratios == null || Ratios.Length != Ins.Count) return 1.0 / Ins.Count;
            double sum = 0;
            foreach (double r in Ratios) sum += r;
            return Ratios[i] / sum;
        }
    }

    /// <summary>A named level of a <see cref="Tank"/> with a hysteresis band: <see cref="SignalKind.LevelReached"/> rising
    /// when the level reaches <see cref="Rising"/>, then falling when it comes down to <see cref="Falling"/> (below it), so a
    /// level hovering at a threshold raises one signal, not a stream. In the tank's unit.</summary>
    public sealed class LevelThreshold
    {
        public string Name;
        public double Rising, Falling;
        public LevelThreshold(string name, double rising, double falling) { Name = name; Rising = rising; Falling = falling; }
    }
}
