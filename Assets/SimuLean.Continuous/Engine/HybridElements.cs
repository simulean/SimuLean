using System;
using System.Collections.Generic;
using SimuLean.Signals;

namespace SimuLean.Continuous
{
    /// <summary>How a <see cref="Discharge"/> pours an item's quantity.</summary>
    public enum DischargeMode
    {
        /// <summary>At its discharge rate (a blow, a tanker unloading): the item stays until it is empty.</summary>
        AtRate,
        /// <summary>At once: the quantity is in the tank downstream the instant the item enters (a level jump).</summary>
        AtOnce,
    }

    /// <summary>
    /// Items become flow: each item carries a quantity (its label <see cref="QuantityLabel"/>, else <see cref="Quantity"/>)
    /// that the discharge pours into its flow output — at its rate (<see cref="DischargeMode.AtRate"/>, paused by a stop like
    /// any rate) or at once (<see cref="DischargeMode.AtOnce"/>, a level jump in the tank it feeds). One item at a time,
    /// admitted only while the tank it feeds directly has room for its whole quantity, so the station upstream is BLOCKED
    /// meanwhile (the digester that cannot blow into a full blow tank); the instant the room is there is computed like any
    /// crossing. The emptied item then leaves by its item output (a sink, or back as an empty container). Its flow
    /// statistics: <c>flow_in</c> the quantity the items brought, <c>flow_out</c> what it poured.
    /// </summary>
    public sealed class Discharge : FlowElement
    {
        /// <summary>The item label that carries the quantity (network units).</summary>
        public string QuantityLabel = "quantity";
        /// <summary>The quantity of an item without the label (≤ 0: the label is required).</summary>
        public double Quantity;
        /// <summary>At its rate or at once.</summary>
        public DischargeMode Mode = DischargeMode.AtRate;
        /// <summary>At rate: the most it pours per time unit.</summary>
        public double DischargeRate = 1;
        /// <summary>The item text label of the grade it pours (empty: its items carry no grade). An item labelled
        /// <see cref="Blend.OffSpec"/> pours off-spec material.</summary>
        public string GradeLabel = "";

        private Item held;          // the item being poured, or poured and waiting to leave
        private Blend heldBlend = Blend.None;
        private string heldGrade = "";
        private bool blockedRaised;
        private double wanted;      // the room the items refused for room need (the smallest), 0 = none waits
        internal double Remaining;  // what is left to pour of the held item

        public Discharge(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }

        public override bool RatedIsInflow => false;
        internal override int MaxInputs => 0;
        internal override int MaxOutputs => 1;
        internal override int MinOutputs => 1;
        internal override bool IsHolder => true;
        internal override double ContentStored { get => Remaining; set => Remaining = value; }
        internal override double ContentAfter(double dt) => Math.Max(0, Remaining - OutRate * dt);
        protected internal override double RateLimit => Mode == DischargeMode.AtRate ? DischargeRate : double.PositiveInfinity;
        /// <summary>The item it holds (pouring, or poured and waiting to leave), else null.</summary>
        public Item Held => held;
        internal bool Pouring => held != null && Remaining > Network.Eps;
        internal bool AwaitsRoom => held == null && wanted > 0;
        internal override bool MakesGrades => !string.IsNullOrEmpty(GradeLabel);
        internal override bool PassesBlend => false;
        internal override void JudgeOutlet() { OutBlend = heldBlend; OutGrade = heldGrade; }

        // the grade an item brings: its label's text (off-spec named so), none without the label
        private void GradeOf(Item item, out Blend blend, out string grade)
        {
            string g = string.IsNullOrEmpty(GradeLabel) ? "" : item.GetLabelText(GradeLabel) ?? "";
            blend = Blend.Pure(g);
            grade = g == Blend.OffSpec ? null : g;
        }

        public override string Refuses(ReactionActionKind kind, int fractions)
            => kind == ReactionActionKind.SetRate && Mode == DischargeMode.AtRate ? null : base.Refuses(kind, fractions);

        public override void Start()
        {
            held = null; blockedRaised = false; wanted = 0;
            heldBlend = Blend.None; heldGrade = "";
            base.Start();
            if (GetOutput() == null)
                throw new FormatException($"'{Name}': the emptied items need an item output (a sink, or back as empty containers).");
            if (Mode == DischargeMode.AtOnce && !(Outs[0].To is Tank))
                throw new FormatException($"'{Name}': a pour at once goes straight into a tank; '{Outs[0].To.Name}' is a {Outs[0].To.GetType().Name}.");
        }

        protected override void Reset() => Remaining = 0;

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0) Remaining = Math.Max(0, Remaining - OutRate * dt);
            SentBlend = heldBlend;
            base.Integrate(now);
        }

        private double QuantityOf(Item item)
        {
            double? q = item.GetLabelValue(QuantityLabel);
            if (q.HasValue && !double.IsNaN(q.Value)) return Math.Max(0, q.Value);
            if (Quantity > 0) return Quantity;
            throw new InvalidOperationException($"'{Name}': the item {item.Name} #{item.GetId()} has no '{QuantityLabel}' label (the quantity it pours) and no default quantity is set.");
        }

        // room for q in the tank it feeds directly (anything else: no check)
        private bool Room(double q)
        {
            if (!(Outs.Count > 0 && Outs[0].To is Tank t)) return true;
            return t.CapacityQ - Network.ContentNow(t) >= q - Network.Eps;
        }

        // ── items ────────────────────────────────────────────────────

        public override int GetQueueLength() => held != null ? 1 : 0;
        public override int GetFreeCapacity() => held == null ? 1 : 0;

        public override bool CheckAvailability(Item theItem)
        {
            if (held != null) return false;
            double q = QuantityOf(theItem);
            if (Room(q)) return true;
            // refused for room: the instant there is room for it is a crossing of its own
            if (wanted <= 0 || q < wanted) { wanted = q; Network.MarkDirty(); }   // a smaller need: an earlier crossing
            return false;
        }

        public override bool Receive(Item theItem)
        {
            double q = QuantityOf(theItem);
            GradeOf(theItem, out var blend, out string grade);
            Change(() =>
            {
                held = theItem; blockedRaised = false; wanted = 0;
                heldBlend = blend; heldGrade = grade;
                Count(q, 0);
                if (Mode == DischargeMode.AtOnce)
                {
                    var tank = (Tank)Outs[0].To;
                    tank.Jump(q, blend, grade);
                    tank.Count(q, 0);
                    Count(0, q);
                    if (Network.Graded) CountGrade(q, 0, grade);
                    Remaining = 0;
                }
                else Remaining = q;
            });
            vElement.LoadItem(theItem);
            return true;
        }

        public override bool Unblock() => held != null && !Pouring && Send();

        private bool Send()
        {
            if (!SendOut(held))
            {
                if (!blockedRaised && !AwaitsCarrier(held)) { blockedRaised = true; RaiseItemBlocked(held); }   // not while its carrier is on the way
                return false;
            }
            held = null;
            Network.MarkDirty();
            NotifyInput();
            return true;
        }

        // ── the solve ────────────────────────────────────────────────

        internal override void SnapToLimits() { if (Remaining <= Network.Eps) Remaining = 0; }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            if (Pouring && OutRate > rateEps) { snap = () => Remaining = 0; return Remaining / OutRate; }
            // the room an item waits for: the tank's level falls to its capacity less the room wanted
            if (AwaitsRoom && Outs.Count > 0 && Outs[0].To is Tank t)
            {
                double net = t.InRate - t.OutRate, level = t.CapacityQ - wanted;
                if (net < -rateEps && t.Level > level) { snap = () => t.Level = level; return (t.Level - level) / -net; }
            }
            return double.PositiveInfinity;
        }

        internal override void AfterSolve()
        {
            base.AfterSolve();
            if (held != null && !Pouring) Send();                                     // poured: the item leaves
            else if (AwaitsRoom && Room(wanted)) { wanted = 0; NotifyInput(); }      // room again: upstream offers again
        }

        internal ElementState StateNow()
            => held != null ? (Pouring && OutRate > Network.RateEps ? ElementState.PROCESSING : ElementState.BLOCKED)
             : AwaitsRoom ? ElementState.BLOCKED : ElementState.IDLE;
    }

    /// <summary>The grade of what an item took in from the flow: the one grade it was on spec for throughout, else off-spec
    /// (off-spec material, or more than one grade).</summary>
    internal struct BatchGrade
    {
        private string grade;
        private bool offSpec, any;

        public void Clear() { grade = null; offSpec = any = false; }

        /// <summary>Material on spec for <paramref name="g"/> (null: off-spec) went in.</summary>
        public void Add(string g)
        {
            if (g == null) offSpec = true;
            else if (!any) grade = g;
            else if (grade != g) offSpec = true;
            any = true;
        }

        /// <summary>The text written on the item: its grade, <see cref="Blend.OffSpec"/>, or null when nothing graded went in.</summary>
        public string Label => !any ? null : offSpec ? Blend.OffSpec : grade;
    }

    /// <summary>
    /// Flow becomes items: it takes in material up to <see cref="MaxRate"/> until it holds <see cref="BatchSize"/>, then
    /// makes an item (named <see cref="ItemName"/>, its label <see cref="QuantityLabel"/> = the batch) and sends it on; while
    /// the item cannot leave it is BLOCKED and takes nothing in (bales, lots, drums). Its flow statistics: <c>flow_in</c>
    /// what it took in, <c>flow_out</c> what left in its items. An AfterCurrent stop takes effect at once: what it holds
    /// stays for the next batch.
    /// </summary>
    public sealed class FlowBatcher : FlowElement
    {
        /// <summary>The quantity of one item.</summary>
        public double BatchSize = 1;
        /// <summary>The most it takes in per time unit.</summary>
        public double MaxRate = 1;
        /// <summary>The label its items carry their quantity in.</summary>
        public string QuantityLabel = "quantity";
        /// <summary>The name (type) of its items.</summary>
        public string ItemName = "Batch";
        /// <summary>A graded network: the item text label its items carry their grade in (the batch's one grade, else
        /// <see cref="Blend.OffSpec"/>); empty: none written.</summary>
        public string GradeLabel = "grade";

        private Item held;   // a batch that could not leave
        private BatchGrade batchGrade;
        private bool blockedRaised;
        private int made;
        internal double Accumulated;

        public FlowBatcher(string name, SimClock clock, IVElement view = null) : base(name, clock, view)
        {
            StatsCollector.TracksContent = false;   // its items are made here: they leave without entering
        }

        internal override int MaxInputs => 1;
        internal override int MaxOutputs => 0;
        internal override bool IsHolder => true;
        internal override bool ThroughputIsInflow => true;
        internal override double ContentStored { get => Accumulated; set => Accumulated = value; }
        internal override double ContentAfter(double dt) => Math.Max(0, Math.Min(BatchSize, Accumulated + InRate * dt));
        protected internal override double RateLimit => MaxRate;
        /// <summary>Items it made since the run's start.</summary>
        public int Made => made;
        internal bool Waiting => held != null;
        internal bool Complete => Accumulated >= BatchSize - Network.Eps;

        public override string Refuses(ReactionActionKind kind, int fractions) => kind == ReactionActionKind.SetRate ? null : base.Refuses(kind, fractions);

        /// <summary>The item labels it writes itself.</summary>
        public override IEnumerable<string> OwnLabels => new[] { QuantityLabel, GradeLabel };

        public override void Start()
        {
            held = null; blockedRaised = false; made = 0;
            batchGrade.Clear();
            base.Start();
            if (GetOutput() == null) throw new FormatException($"'{Name}': its items need an item output.");
        }

        protected override void Reset() => Accumulated = 0;

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0) Accumulated = Math.Min(BatchSize, Accumulated + InRate * dt);
            if (dt > 0 && InRate > 0 && Network.Graded) batchGrade.Add(InGradeNow);
            base.Integrate(now);
        }

        public override int GetQueueLength() => held != null ? 1 : 0;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item theItem) => false;
        public override bool Receive(Item theItem) => false;
        public override bool Unblock() => held != null && Send();

        private bool Send()
        {
            if (!SendOut(held))
            {
                if (!blockedRaised && !AwaitsCarrier(held)) { blockedRaised = true; RaiseItemBlocked(held); }   // not while its carrier is on the way
                return false;
            }
            held = null;
            Network.MarkDirty();
            return true;
        }

        internal override void SnapToLimits() { if (Complete) Accumulated = BatchSize; }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            if (!(InRate > rateEps) || Complete) return double.PositiveInfinity;
            snap = () => Accumulated = BatchSize;
            return (BatchSize - Accumulated) / InRate;
        }

        internal override void AfterSolve()
        {
            base.AfterSolve();
            if (held != null || !Complete) return;
            double now = simClock.GetSimulationTime();
            Accumulated = 0;
            Count(0, BatchSize);
            var item = new Item(now);
            item.SetId(ItemName, ++made, 0);
            item.SetLabelValue(QuantityLabel, BatchSize);
            if (Network.Graded && !string.IsNullOrEmpty(GradeLabel) && batchGrade.Label is string g && g.Length > 0) item.SetLabelText(GradeLabel, g);
            batchGrade.Clear();
            item.vItem = vElement.GenerateItem(item.GetId());
            held = item; blockedRaised = false;
            Network.MarkDirty();
            Send();
        }

        internal ElementState StateNow()
            => held != null ? ElementState.BLOCKED : InRate > Network.RateEps ? ElementState.PROCESSING : ElementState.STARVED;
    }

    /// <summary>
    /// Flow fills items: it receives an item (a tanker, a container, a bottle batch), fills it at up to
    /// <see cref="FillRate"/> to its capacity (its label <see cref="CapacityLabel"/>, else <see cref="FillQuantity"/>; what it
    /// already holds, its label <see cref="QuantityLabel"/>, counts), writes the quantity on it and sends it on. One item at a
    /// time; BLOCKED while a full item cannot leave. A stop pauses the fill; an AfterCurrent stop lets it finish the item in
    /// hand first (its inlet stays open). Its flow statistics: <c>flow_in</c> what it took in, <c>flow_out</c> what left in
    /// its items.
    /// </summary>
    public sealed class FlowFiller : FlowElement
    {
        /// <summary>The most it fills per time unit.</summary>
        public double FillRate = 1;
        /// <summary>The item label of its capacity (network units).</summary>
        public string CapacityLabel = "capacity";
        /// <summary>The capacity of an item without the label (≤ 0: the label is required).</summary>
        public double FillQuantity;
        /// <summary>The label of the quantity an item holds (read before, written after the fill).</summary>
        public string QuantityLabel = "quantity";
        /// <summary>A graded network: the item text label of its grade (read before when it holds something, written after
        /// the fill: the one grade of all it holds, else <see cref="Blend.OffSpec"/>); empty: none.</summary>
        public string GradeLabel = "grade";

        private Item held;
        private BatchGrade fillGrade;
        private bool finished, blockedRaised;
        private double before;      // what the item held when it came
        internal double Filled, Target;

        public FlowFiller(string name, SimClock clock, IVElement view = null) : base(name, clock, view) { }

        internal override int MaxInputs => 1;
        internal override int MaxOutputs => 0;
        internal override bool IsHolder => true;
        internal override bool ThroughputIsInflow => true;
        internal override double ContentStored { get => Filled; set => Filled = value; }
        internal override double ContentAfter(double dt) => Math.Max(0, Math.Min(Target, Filled + InRate * dt));
        protected internal override double RateLimit => FillRate;
        internal override bool InletOpenWhileDraining => true;   // it finishes the item in hand
        internal override bool DrainOver => false;                // it says when itself (the item filled)
        internal override bool HoldsWork => Filling;
        /// <summary>The item it holds (filling, or full and waiting to leave), else null.</summary>
        public Item Held => held;
        internal bool Filling => held != null && !finished && Filled < Target - Network.Eps;

        public override string Refuses(ReactionActionKind kind, int fractions) => kind == ReactionActionKind.SetRate ? null : base.Refuses(kind, fractions);

        /// <summary>The item labels it writes itself.</summary>
        public override IEnumerable<string> OwnLabels => new[] { QuantityLabel, GradeLabel };

        public override void Start()
        {
            held = null; finished = blockedRaised = false; before = 0;
            fillGrade.Clear();
            base.Start();
            if (GetOutput() == null) throw new FormatException($"'{Name}': the filled items need an item output.");
        }

        protected override void Reset() { Filled = 0; Target = 0; }

        internal override void Integrate(double now)
        {
            double dt = now - LastT;
            if (dt > 0) Filled = Math.Min(Target, Filled + InRate * dt);
            if (dt > 0 && InRate > 0 && Network.Graded) fillGrade.Add(InGradeNow);
            base.Integrate(now);
        }

        public override int GetQueueLength() => held != null ? 1 : 0;
        public override int GetFreeCapacity() => held == null ? 1 : 0;
        public override bool CheckAvailability(Item theItem) => held == null;

        public override bool Receive(Item theItem)
        {
            double cap = theItem.GetLabelValue(CapacityLabel) ?? FillQuantity;
            if (!(cap > 0))
                throw new InvalidOperationException($"'{Name}': the item {theItem.Name} #{theItem.GetId()} has no '{CapacityLabel}' label (the quantity it takes) and no default is set.");
            double already = Math.Max(0, theItem.GetLabelValue(QuantityLabel) ?? 0);
            Change(() =>
            {
                held = theItem; finished = blockedRaised = false;
                before = already;
                fillGrade.Clear();
                // what it holds already counts with its grade
                if (already > 0 && !string.IsNullOrEmpty(GradeLabel) && theItem.GetLabelText(GradeLabel) is string had && had.Length > 0)
                    fillGrade.Add(had == Blend.OffSpec ? null : had);
                Filled = 0;
                Target = Math.Max(0, cap - already);
            });
            vElement.LoadItem(theItem);
            return true;
        }

        public override bool Unblock() => held != null && finished && Send();

        private bool Send()
        {
            if (!SendOut(held))
            {
                if (!blockedRaised && !AwaitsCarrier(held)) { blockedRaised = true; RaiseItemBlocked(held); }   // not while its carrier is on the way
                return false;
            }
            held = null; finished = false;
            Network.MarkDirty();
            NotifyInput();
            return true;
        }

        internal override void SnapToLimits() { if (held != null && !finished && Filled >= Target - Network.Eps) Filled = Target; }

        internal override double TimeToCrossing(double rateEps, out Action snap)
        {
            snap = null;
            if (!Filling || !(InRate > rateEps)) return double.PositiveInfinity;
            snap = () => Filled = Target;
            return (Target - Filled) / InRate;
        }

        internal override void AfterSolve()
        {
            base.AfterSolve();
            if (held == null || finished || Filling) return;
            // full: the quantity is the item's now
            finished = true;
            held.SetLabelValue(QuantityLabel, before + Filled);
            if (Network.Graded && !string.IsNullOrEmpty(GradeLabel) && fillGrade.Label is string g && g.Length > 0) held.SetLabelText(GradeLabel, g);
            fillGrade.Clear();
            Count(0, Filled);
            Filled = 0; Target = 0;
            Network.MarkDirty();
            if (Draining) DrainDone();   // the item in hand is filled: the AfterCurrent stop takes effect
            Send();
        }

        internal ElementState StateNow()
            => held == null ? ElementState.IDLE : finished ? ElementState.BLOCKED
             : InRate > Network.RateEps ? ElementState.PROCESSING : ElementState.STARVED;
    }
}
