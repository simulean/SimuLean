using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// A conveyor junction module (a pop-up transfer, a corner, an angled merge): several inputs and outputs, one item at a
    /// time, the time of each item set by the pair of input and output it takes. An item comes in by one of its inputs, runs
    /// to the centre (its input's leg ÷ <see cref="Speed"/>), waits there until a place at its output can be reserved, then
    /// lifts when its heading changes by <see cref="LiftAngle"/> or more (a <see cref="LiftTime"/> sample) and runs out
    /// (its output's leg ÷ speed) to be handed over.
    /// <para><b>Route at entry.</b> The output is chosen once, when the item enters, by the element's output strategy (any:
    /// an expression, first available, probability, best score, a rule) and kept: the item waits in the module for a place
    /// there and never re-routes. That is where a conveyor line decides (at the lane's exit before the module), so the
    /// routing reads the downstream state at the same instant. With no output able to take it at entry the choice is made
    /// at the centre, as soon as one can.</para>
    /// <para><b>Why one element.</b> A lane has one way in and out, one length and one speed; a junction's time depends on
    /// the pair (through 0.8 s, sideways 1.5 s) and it holds one item whichever pair it serves.</para>
    /// <para>Timed phases are the element's work (<see cref="Element.ScheduleWork"/>), so an Immediate stop pauses them.
    /// States: IDLE, PROCESSING (a leg or the lift), BLOCKED (at the centre waiting for its place, or at the edge for the
    /// next element's entry). Inputs and outputs are plain connections (the build refuses carried, walking or list ones).
    /// Statistics only through the links. See docs/architecture.md §3.2.</para>
    /// <para><b>Route length.</b> For destination routing the distance through it is the pair's own: its input's leg plus
    /// its output's leg (<see cref="IRouteLength"/>), so a long side leg counts against the route that takes it.</para>
    /// </summary>
    public class Transfer : Element, IRouteLength
    {
        /// <summary>Where the item in the module is.</summary>
        public enum TransferPhase
        {
            /// <summary>No item.</summary>
            Empty,
            /// <summary>Running from its input to the centre.</summary>
            InLeg,
            /// <summary>At the centre, waiting for a place at its output.</summary>
            AtCentre,
            /// <summary>Lifting (a heading change) and running out to its output.</summary>
            OutLeg,
            /// <summary>At the edge, waiting for the next element to take it.</summary>
            AtEdge,
        }

        /// <summary>A leg's length when none is given (m): half a 0.80 m module.</summary>
        public const double DefaultLeg = 0.4;
        /// <summary>The default lift time (s): with the default legs a sideways pass of a 0.80 × 0.56 module takes 1.5 s.</summary>
        public const double DefaultLiftTime = 0.82;
        /// <summary>The default heading change from which an item is lifted (degrees): a 90° pop-up lifts, a 45° merge does not.</summary>
        public const double DefaultLiftAngle = 60;

        private readonly IRandomSampler liftTime;
        private readonly double speed, liftAngle;
        private readonly double[] inputLegs, outputLegs, inputHeadings, outputHeadings;
        private readonly OutputStrategyContext context = new OutputStrategyContext();

        private Item item;
        private int inIndex = -1, outIndex = -1;
        private double lift;   // the lift time drawn for the item in its out-phase (0 = no lift)
        private TransferPhase phase;
        private WorkHandle work;
        private List<Element> feeders;

        /// <summary>Its inputs in the order of its input legs and headings (the order of the connections into it in a
        /// configuration; set by the build). Null = the order its input links were made.</summary>
        public IReadOnlyList<Element> InputOrder { get; set; }

        /// <param name="speed">Speed along the legs (m per time unit, &gt; 0).</param>
        /// <param name="liftTime">The lift's time (null = <see cref="DefaultLiftTime"/>); drawn only when the item lifts.</param>
        /// <param name="liftAngle">The heading change (degrees) from which the item lifts.</param>
        /// <param name="inputLegs">Each input's leg from its edge to the centre (m), input order; missing = <see cref="DefaultLeg"/>.</param>
        /// <param name="outputLegs">Each output's leg from the centre to its edge (m), connection order.</param>
        /// <param name="inputHeadings">Each input's heading of travel (degrees, module frame); missing = 0.</param>
        /// <param name="outputHeadings">Each output's heading of travel (degrees, module frame); missing = 0.</param>
        public Transfer(string name, SimClock clock, double speed = 1.0, IRandomSampler liftTime = null, double liftAngle = DefaultLiftAngle,
                        double[] inputLegs = null, double[] outputLegs = null, double[] inputHeadings = null, double[] outputHeadings = null,
                        InputStrategy inputStrategy = null, IVElement vElement = null)
            : base(name, clock, vElement)
        {
            if (!(speed > 0) || double.IsInfinity(speed)) throw new ArgumentOutOfRangeException(nameof(speed), $"'{name}': the speed must be > 0.");
            if (double.IsNaN(liftAngle) || liftAngle < 0) throw new ArgumentOutOfRangeException(nameof(liftAngle), $"'{name}': the lift angle must be ≥ 0 degrees.");
            Check(inputLegs, name, "input legs"); Check(outputLegs, name, "output legs");
            this.speed = speed;
            this.liftTime = liftTime ?? new ConstantRandomProcess(DefaultLiftTime);
            this.liftAngle = liftAngle;
            this.inputLegs = inputLegs ?? new double[0];
            this.outputLegs = outputLegs ?? new double[0];
            this.inputHeadings = inputHeadings ?? new double[0];
            this.outputHeadings = outputHeadings ?? new double[0];
            this.inputStrategy = inputStrategy;
        }

        private static void Check(double[] legs, string name, string what)
        {
            if (legs == null) return;
            foreach (double l in legs)
                if (!(l >= 0) || double.IsInfinity(l)) throw new ArgumentOutOfRangeException(what, $"'{name}': the {what} must be ≥ 0 m.");
        }

        /// <summary>Speed along the legs (m per time unit).</summary>
        public double Speed => speed;
        /// <summary>The heading change (degrees) from which an item lifts.</summary>
        public double LiftAngle => liftAngle;
        /// <summary>The lift's time.</summary>
        public IRandomSampler LiftTime => liftTime;
        /// <summary>The lift time drawn for <paramref name="theItem"/> (0 when it does not lift, or before its out-phase): the
        /// share of its out-phase a view draws as the lift.</summary>
        public double LiftDuration(Item theItem) => theItem != null && theItem == item ? lift : 0.0;

        /// <summary>The distance through the module from the hand-over by <paramref name="from"/> to the one to
        /// <paramref name="to"/>: that input's leg plus that output's leg (an unknown one counts <see cref="DefaultLeg"/>).</summary>
        double IRouteLength.RouteLength(Element from, Element to)
        {
            var outputs = Outputs();
            int output = outputs != null && to != null ? outputs.IndexOf(to) : -1;
            return Math.Max(0, InputLeg(InputIndexOf(from))) + Math.Max(0, OutputLeg(output));
        }

        /// <summary>The leg of input <paramref name="input"/> (m; −1 or beyond the list = <see cref="DefaultLeg"/>).</summary>
        public double InputLeg(int input) => input >= 0 && input < inputLegs.Length ? inputLegs[input] : DefaultLeg;
        /// <summary>The leg of output <paramref name="output"/> (m).</summary>
        public double OutputLeg(int output) => output >= 0 && output < outputLegs.Length ? outputLegs[output] : DefaultLeg;
        /// <summary>The heading of input <paramref name="input"/> (degrees; 0 when not given).</summary>
        public double InputHeading(int input) => input >= 0 && input < inputHeadings.Length ? inputHeadings[input] : 0;
        /// <summary>The heading of output <paramref name="output"/> (degrees).</summary>
        public double OutputHeading(int output) => output >= 0 && output < outputHeadings.Length ? outputHeadings[output] : 0;

        /// <summary>True when an item from <paramref name="input"/> to <paramref name="output"/> lifts: its heading changes by
        /// <see cref="LiftAngle"/> or more (the smaller angle between the two headings).</summary>
        public bool Lifts(int input, int output)
        {
            double d = Math.Abs(InputHeading(input) - OutputHeading(output)) % 360.0;
            if (d > 180) d = 360 - d;
            return d >= liftAngle - 1e-9;
        }

        // ── read-only views (inspectors, visuals) ────────────────────────────

        /// <summary>The item in the module (null = none).</summary>
        public Item Current => item;
        /// <summary>Where the item is (<see cref="TransferPhase.Empty"/> without one).</summary>
        public TransferPhase Phase(Item theItem) => theItem != null && theItem == item ? phase : TransferPhase.Empty;
        /// <summary>The input the item came by (its index in input order; −1 = not held or unknown).</summary>
        public int InputOf(Item theItem) => theItem != null && theItem == item ? inIndex : -1;
        /// <summary>The output chosen for the item (connection order; −1 = not held or not chosen yet).</summary>
        public int OutputOf(Item theItem) => theItem != null && theItem == item ? outIndex : -1;

        /// <summary>How far the item is through its current timed phase at <paramref name="now"/> (0 … 1; a paused phase keeps
        /// its fraction): the in-leg, or the lift and out-leg; 1 waiting at the centre or the edge, −1 when not held.</summary>
        public double Progress(Item theItem, double now)
        {
            if (theItem == null || theItem != item) return -1;
            if (phase == TransferPhase.AtCentre || phase == TransferPhase.AtEdge || work == null) return 1;
            if (!(work.Duration > 0)) return 1;
            double left = work.GetRemaining(now);
            return Math.Max(0.0, Math.Min(1.0, 1.0 - left / work.Duration));
        }

        /// <summary>Its items' stay is not known at entry (it waits for places downstream).</summary>
        public override bool KnowsStay => false;

        // ── Element contract ─────────────────────────────────────────────────

        public override void Start()
        {
            item = null; inIndex = -1; outIndex = -1; lift = 0; phase = TransferPhase.Empty; work = null; feeders = null;
            base.Start();
            ForgetExitReservations();
        }

        public override int GetQueueLength() => item == null ? 0 : 1;
        public override int GetFreeCapacity() => item == null ? 1 : 0;
        // room; the admission (input strategy, merge priority) is checked by the link
        public override bool CheckAvailability(Item theItem) => item == null;

        public override bool Receive(Item theItem) => ReceiveFrom(theItem, null);

        public override bool ReceiveFrom(Item theItem, Element source)
        {
            if (theItem == null || item != null) return false;
            item = theItem;
            inIndex = InputIndexOf(source);
            outIndex = ChooseOutput(theItem);
            phase = TransferPhase.InLeg;
            work = ScheduleWork(new PhaseEvent(this, theItem), InputLeg(inIndex) / speed);
            vElement.LoadItem(theItem);
            SetState(ElementState.PROCESSING);
            return true;
        }

        // the input an item came by, in the order of the plain connections into it (its feeders)
        private int InputIndexOf(Element source)
        {
            if (source == null) return -1;
            if (InputOrder != null)
                for (int i = 0; i < InputOrder.Count; i++) if (InputOrder[i] == source) return i;
            if (InputOrder != null) return -1;
            if (feeders == null) feeders = PlainFeeders(out _);
            return feeders.IndexOf(source);
        }

        private List<Element> Outputs() => (GetOutput() as GeneralLink)?.Outputs as List<Element>;

        // The output strategy's choice for the item, once: a rule (expression, probability, code) names it over every output
        // (the item waits for room there); any other chooses among the outputs that can take it now, by their place: the
        // item reaches the output only after its out-leg, so a lane's entry still covered by the item before does not
        // count (ChoosingAhead) — the hand-over at the edge waits for it, the out-leg overlapping the clearance. −1 = none now.
        private int ChooseOutput(Item theItem)
        {
            var outputs = Outputs();
            if (outputs == null || outputs.Count == 0) return -1;
            var strategy = GetOutputStrategy();
            int index = strategy is IRuleRouting rule ? rule.Route(outputs, theItem, this)
                      : SelectOutputAhead(strategy, outputs, theItem, context.Set(this, outputs, simClock));
            if (index < 0 || index >= outputs.Count) return -1;
            Counters.Chose(outputs[index], theItem);   // read-only counter (logic viewer)
            return index;
        }

        private void PhaseDone(Item theItem)
        {
            if (theItem != item) return;   // a new run
            work = null;
            if (phase == TransferPhase.InLeg)
            {
                phase = TransferPhase.AtCentre;
                AdvanceFromCentre();
            }
            else if (phase == TransferPhase.OutLeg)
            {
                phase = TransferPhase.AtEdge;
                if (!HandOver()) RaiseItemBlocked(theItem);
            }
        }

        // at the centre: the place at its output reserved, it lifts (a heading change) and runs out; false = it waits here
        private bool AdvanceFromCentre()
        {
            if (outIndex < 0) outIndex = ChooseOutput(item);
            var outputs = Outputs();
            if (outIndex < 0 || outputs == null || !TryReserveExitAt(item, outputs[outIndex]))
            {
                SetState(ElementState.BLOCKED);
                return false;
            }
            lift = Lifts(inIndex, outIndex) ? Math.Max(0.0, SimuLean.Expressions.Samplers.Sample(liftTime, item, this)) : 0;
            phase = TransferPhase.OutLeg;
            work = ScheduleWork(new PhaseEvent(this, item), lift + OutputLeg(outIndex) / speed);
            SetState(ElementState.PROCESSING);
            return true;
        }

        // at the edge: handed to its reserved output (the link sends it there); false = that entry is not clear yet
        private bool HandOver()
        {
            Item it = item;
            if (!SendOut(it))
            {
                SetState(ElementState.BLOCKED);
                return false;
            }
            item = null; inIndex = -1; outIndex = -1; lift = 0; phase = TransferPhase.Empty;
            vElement.ReportState("Exit");
            SetState(ElementState.IDLE);
            NotifyInput();
            return true;
        }

        /// <summary>The downstream freed a place (or an entry cleared): the item at the centre reserves its place, the one at
        /// the edge is handed over. True only when an item left.</summary>
        public override bool Unblock()
        {
            if (item == null) return false;
            if (phase == TransferPhase.AtCentre) { AdvanceFromCentre(); return false; }
            if (phase == TransferPhase.AtEdge) return HandOver();
            return false;
        }

        private sealed class PhaseEvent : IEvent
        {
            private readonly Transfer owner;
            private readonly Item item;
            public PhaseEvent(Transfer owner, Item item) { this.owner = owner; this.item = item; }
            void IEvent.Execute() => owner.PhaseDone(item);
        }
    }
}
