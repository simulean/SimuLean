using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Expressions;

namespace SimuLean.Signals
{
    /// <summary>What a reaction does. New values go at the end (scenes store the number).</summary>
    public enum ReactionActionKind
    {
        /// <summary>Sets a label of the signal's item (<c>item.name = value</c>).</summary>
        SetItemLabel,
        /// <summary>Sets a property of an element (routing / admission rules read it with <c>get('Element', 'name')</c>).</summary>
        SetElementProperty,
        /// <summary>Stops an element, or members of a resource team (a state, a mode), for a time or until a
        /// <see cref="Resume"/> action.</summary>
        Stop,
        /// <summary>Ends the stops reactions started on an element, or on members of a team, in its group (any reaction: one
        /// stops a line, another resumes it; one sends an operator off, another calls them back).</summary>
        Resume,
        /// <summary>Pushes a value to a model list.</summary>
        PushToList,
        /// <summary>Releases items held by a gated Queue (the element, or the one that signalled): the value is how many
        /// (empty = 1). On a Stacker it closes open stacks, even partial, and sends them on: the value is the position
        /// (0-based; empty = every open stack) — a timed release at the cut-offs.</summary>
        Release,
        /// <summary>Offers an element (empty = the one that signalled) again the items waiting for it upstream, so its admission
        /// is evaluated again for a condition that reads something other than an element property
        /// (<c>content('Buffer') &lt; 5</c>, a table) — a property write wakes it by itself.</summary>
        Retry,
        /// <summary>Changes how the signal's item looks in the 3D view: its colour and / or scale. View-only:
        /// nothing scheduled, no label or property written, every result unchanged (headless runs ignore it).</summary>
        SetItemLook,
        /// <summary>Gives the signal's item a library model / prefab by name: <see cref="ItemModelMode.Replace"/> swaps its 3D
        /// model, <see cref="ItemModelMode.AddInside"/> shows the model inside it (a carton in an order tote when it enters
        /// the take-away conveyor; each firing adds one more). View-only, as <see cref="SetItemLook"/>: recorded on the item
        /// (<see cref="Item.Look"/>), applied by the 3D view now and to any visual the item gets later.</summary>
        SetItemModel,
        /// <summary>Moves the signal's item to a place of the element's model (a socket, <c>Exit</c>, <c>MySlot</c>,
        /// <c>Next.Take</c>, or computed per item: item.bay), straight or through waypoints (<c>via = Path_*</c>). View-only, as the
        /// visual actions below: data for the 3D view, timed by its duration; nothing scheduled, every result unchanged,
        /// absent headless (<see cref="ReactionActionKinds.IsVisual"/>).</summary>
        MoveItem,
        /// <summary>Turns the signal's item: to a place's heading, to the flow, or by an angle. View-only.</summary>
        TurnItem,
        /// <summary>Moves a named node of the element's own model: rotate / translate along an axis or to a place, eased,
        /// optionally back to its rest pose after. View-only.</summary>
        AnimatePart,
        /// <summary>The signal's item rides a named part from now on (its pose continuous). View-only.</summary>
        AttachItem,
        /// <summary>The signal's item leaves the part it rides (it stays where it is drawn). View-only.</summary>
        DetachItem,
        /// <summary>Shows a named node of the element's model. View-only.</summary>
        ShowPart,
        /// <summary>Hides a named node of the element's model. View-only.</summary>
        HidePart,
        /// <summary>Plays a particle / light cue at a part for its duration. View-only.</summary>
        Effect,
        /// <summary>Sends a message by its name (<see cref="ReactionAction.Message"/>) with the signal's item and a value: to an
        /// element or a team (only the reactions listening for it hear it), or to nobody in particular (every reaction
        /// listening to that message). Heard as the next event.</summary>
        SendMessage,
        /// <summary>The actions after it wait until a signal (<see cref="ReactionAction.WaitSignal"/>) of the given element or
        /// team members (or a message) meets its condition (<see cref="ReactionAction.Until"/>, over the waiting item and
        /// the <c>waited</c> signal's). Each firing waits on its own; with a timeout (<see cref="ReactionAction.Duration"/>)
        /// the rest runs anyway when it runs out, with <c>signal.timedOut</c> = 1.</summary>
        WaitForSignal,
        /// <summary>Holds an element or a team's member (the target, else the one that signalled) where it is, in a named
        /// state (<see cref="ReactionAction.State"/>, default HELD), until a <see cref="ReleaseHold"/>: a held member takes no
        /// request; its time is counted in that state.</summary>
        Hold,
        /// <summary>Ends the hold of the target, or of the one that signalled (its group's).</summary>
        ReleaseHold,
        /// <summary>Sets the maximum rate of a flow element (the target, or the one that signalled: a source, a sink, a
        /// continuous unit; <see cref="IFlowControl"/>) to the value (≥ 0; 0 holds it) — level-band control by reactions.</summary>
        SetRate,
        /// <summary>Sets the fractions of a split (<see cref="ReactionAction.Fractions"/>, one per output).</summary>
        SetFractions,
        /// <summary>Switches the bypass of a continuous unit: on (the value ≠ 0, or empty) it passes its flow unchanged and
        /// unlimited; off (0) it works again.</summary>
        Bypass,
    }

    /// <summary>A value of an action: a plain number (a study can vary it) or an expression over the item and the
    /// element.</summary>
    public readonly struct ReactionValue
    {
        public readonly double Number;
        public readonly Expression Expression;
        public ReactionValue(double number) { Number = number; Expression = null; }
        public ReactionValue(Expression expression) { Number = 0; Expression = expression; }
        public bool IsSet => Expression != null || !double.IsNaN(Number);
        public ExprValue Evaluate(IExpressionScope scope) => Expression != null ? Expression.Evaluate(scope) : ExprValue.Of(Number);
        public override string ToString() => Expression?.Text ?? Number.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>One action of a reaction.</summary>
    public sealed class ReactionAction
    {
        public ReactionActionKind Kind;
        /// <summary>The element it acts on (null = the signal's element); unused by item labels and lists.</summary>
        public Element Target;
        /// <summary>The label / property name; the list's name for <see cref="ReactionActionKind.PushToList"/>.</summary>
        public string Name;
        public ReactionValue Value;
        /// <summary>Stops: the state shown, the mode, and how long (0 = until a resume action).</summary>
        public ElementState State = ElementState.STOPPED;
        public StopMode Mode = StopMode.Immediate;
        public double Duration;
        /// <summary>Stop / resume members of this team instead of an element.</summary>
        public SimuLean.Resources.ResourceDispatcher Team;
        /// <summary>Team: how many members (0 = all). Stop takes the last members still working; resume calls back those
        /// reactions stopped, in the order they were stopped.</summary>
        public int Count;
        /// <summary>Stop / Resume: the group of the stop (empty = the default group). A resume ends only the stops of its
        /// group, so independent controls on one element (orders gating a station, an incident stopping it) do not end
        /// each other's stops; the element runs again when none is left.</summary>
        public string Group = "";
        /// <summary>Only if: the action runs only when this holds (null = always), evaluated when its turn comes, after the
        /// actions before it (e.g. decrement a counter, then stop if it reached zero).</summary>
        public Expression Condition;
        /// <summary>Set Item Look: the colour / scale it gives the item; Set Item Model: the model.</summary>
        public ItemLook Look;
        /// <summary>A visual action's data (<see cref="ReactionActionKinds.IsVisual"/>), else null.</summary>
        public VisualAction Visual;
        /// <summary>Send Message / Wait For Signal: the message's name.</summary>
        public string Message;
        /// <summary>Send Message: the elements it is sent to (null = nobody in particular).</summary>
        public IReadOnlyCollection<Element> To;
        /// <summary>Wait For Signal: the signal waited for, of its sources (a message: of anyone).</summary>
        public SignalKind WaitSignal;
        /// <summary>Wait For Signal: the condition the waited signal must meet (null = any); <c>item</c> / <c>element</c> are the
        /// waiting firing's, <c>waited</c> the waited signal's item and <c>signal</c> what it carries.</summary>
        public Expression Until;
        /// <summary>Set Fractions: the split's fractions, one per output.</summary>
        public double[] Fractions;
        /// <summary>Its number in the reaction's settings (<c>actions[i]</c>; an empty record is skipped, so it may differ
        /// from its place in <see cref="Reaction.Actions"/>).</summary>
        public int Index;
    }

    /// <summary>
    /// "When [elements] [signal] if [condition] do [actions]": subscribes to a signal of its source elements in
    /// the model's <see cref="SignalHub"/> and, each time the signal passes its state filter and condition, runs its actions
    /// in order (each with its optional "only if"). Several reactions on one signal run in the order they were built. Expressions see the signal's item and element (<c>item.x</c>, <c>element.content</c>, <c>get('E', 'p')</c>,
    /// data tables); random functions draw from the reaction's own stream. Counts what it did (the Play inspector shows it).
    /// A failing action stops the run with an error naming the reaction.
    /// </summary>
    public sealed class Reaction : ISignalSink, IWarmupStatistics
    {
        public string Name { get; }
        public SignalKind Signal { get; }
        /// <summary>Off, it does nothing, and its times to come do not keep a run going that ends when nothing is left. It may
        /// change during a run: switched on, the reaction fires at the times still to come.</summary>
        public bool Enabled
        {
            get => enabled;
            set
            {
                if (enabled == value) return;
                enabled = value;
                foreach (var t in ticks) t.Switched();
                if (Signal == SignalKind.WaitTimedOut) foreach (var s in sources) s.TimeoutListenerSwitched();
            }
        }
        private bool enabled = true;
        /// <summary>State changes: only to this state; stops / resumes: only stops in this state (null = any).</summary>
        public ElementState? State { get; set; }
        /// <summary>Photo-eye signals: only those of the sensor so named (null = any sensor of its lanes).</summary>
        public string Sensor { get; set; }
        /// <summary>Null = always.</summary>
        public Expression Condition { get; set; }
        /// <summary>Time signals: the period (<see cref="SignalKind.Every"/>), its first time (NaN = one period), the time
        /// (<see cref="SignalKind.AtTime"/>).</summary>
        public double Period { get; set; }
        public double First { get; set; } = double.NaN;
        public double At { get; set; }
        /// <summary><see cref="SignalKind.AtTimes"/>: the times it fires at, in time order (a time given twice fires twice).</summary>
        public IReadOnlyList<double> Times { get; set; }
        public SignalDelivery Delivery { get; set; } = SignalDelivery.NextEvent;
        /// <summary><see cref="SignalKind.Message"/>: the message it listens to.</summary>
        public string Message { get; set; }
        public List<ReactionAction> Actions { get; } = new List<ReactionAction>();
        public IReadOnlyList<Element> Sources => sources;

        /// <summary>Every action is view-only (Set Item Look / Model, the visual actions): the reaction changes only what is
        /// drawn. It never gets an event of its own: <see cref="SignalDelivery.Immediate"/> runs it inside the raising step,
        /// <see cref="SignalDelivery.NextEvent"/> right after the next-event reaction built before it on the same signal
        /// (inside that one's event, so it sees the labels it wrote), else inside the step. A model's results and event
        /// counts are the same with or without it. A reaction is either view-only or a model reaction: the builder refuses
        /// a mix.</summary>
        public bool ViewOnly
        {
            get
            {
                if (Actions.Count == 0) return false;
                foreach (var a in Actions) if (!ReactionActionKinds.IsViewOnly(a.Kind)) return false;
                return true;
            }
        }

        /// <summary>Every action is a visual action: it only posts cues to the view, so it is hooked only while a view is
        /// attached (<see cref="SignalHub.AttachViews"/>) — absent headless.</summary>
        public bool NeedsView
        {
            get
            {
                if (Actions.Count == 0) return false;
                foreach (var a in Actions) if (!ReactionActionKinds.IsVisual(a.Kind)) return false;
                return true;
            }
        }

        /// <summary>True when it listens to <paramref name="element"/> or one of its actions acts on it.</summary>
        public bool Involves(Element element)
        {
            if (element == null) return false;
            if (sources.Contains(element)) return true;
            foreach (var a in Actions) if (a.Target == element) return true;
            return false;
        }

        /// <summary>Times its actions ran.</summary>
        public int Fired { get; private set; }
        /// <summary>Signals its condition turned down.</summary>
        public int Skipped { get; private set; }
        public double LastFired { get; private set; } = double.NaN;
        /// <summary>The item of the last firing ("Type #id"), or null.</summary>
        public string LastItem { get; private set; }
        public Element LastSource { get; private set; }
        /// <summary>Firings waiting now (<see cref="ReactionActionKind.WaitForSignal"/>).</summary>
        public int Waiting { get; private set; }
        /// <summary>Waits that ran out of time (the rest of their actions ran anyway).</summary>
        public int TimedOut { get; private set; }
        /// <summary>The reaction has a Wait For Signal action (its waits are results).</summary>
        public bool Waits { get { foreach (var a in Actions) if (a.Kind == ReactionActionKind.WaitForSignal) return true; return false; } }
        /// <summary>The firings waiting now: since when, for which item and element, at which action (a stall report lists them).</summary>
        public IEnumerable<(double since, Item item, Element element, int action)> WaitingNow
        {
            get { foreach (var w in waiters) foreach (var p in w.Pending) yield return (p.Since, p.Signal.Item, p.Signal.Source, w.Action.Index); }
        }

        private readonly List<Element> sources = new List<Element>();
        private readonly List<Tick> ticks = new List<Tick>();   // a time signal's times to come
        private readonly SimClock clock;
        private readonly Scope scope;

        public Reaction(string name, SignalKind signal, SimClock clock)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Reaction" : name;
            Signal = signal;
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            scope = new Scope(this);
        }

        /// <summary>Listens to <paramref name="source"/> (the model's signal table).</summary>
        public void Listen(Element source)
        {
            if (source == null || sources.Contains(source)) return;
            sources.Add(source);
            clock.Context.Signals.Register(this);
            // view-only: no event of its own (it rides the step or the model reaction before it); visual cues only while
            // a view draws them
            if (NeedsView) clock.Context.Signals.SubscribeView(source, Signal, this, Delivery);
            else clock.Context.Signals.Subscribe(source, Signal, this, Delivery, viewOnly: ViewOnly);
        }

        /// <summary>A new run: counts and the reactions' stops forgotten.</summary>
        public void Reset()
        {
            Fired = Skipped = 0; LastFired = double.NaN; LastItem = null; LastSource = null;
            TimedOut = 0; Waiting = 0;
            foreach (var w in waiters) { w.Pending.Clear(); w.ForgetLate(); }
            clock.Context.Signals.ReactionStops.Clear();
            clock.Context.Signals.StoppedMembers.Clear();
            clock.Context.Signals.Register(this);
        }

        /// <summary>The warm-up: the counts start again (the reaction carries on).</summary>
        public void ResetStatistics()
        {
            Fired = Skipped = 0; TimedOut = 0;
            foreach (var w in waiters) w.Late = 0;
        }

        /// <summary>How many waits that ran out were looked at for a message nobody waited for: the work of telling the late ones.</summary>
        internal long LateLooks { get; private set; }

        /// <summary>The waits for a message that ran out before their message came: the wait, and how many messages did so.</summary>
        internal IEnumerable<(ReactionAction wait, int late)> LateMessages
        {
            get { foreach (var w in waiters) if (w.Late > 0) yield return (w.Action, w.Late); }
        }

        /// <summary>Time signals: schedules the first one (the model's <c>StartModel</c>, after the elements started).</summary>
        public void Start()
        {
            ticks.Clear();
            void In(double delay, double period = 0) { var t = new Tick(this, period); ticks.Add(t); t.In(delay); }
            switch (Signal)
            {
                case SignalKind.RunStarted: In(0); break;
                case SignalKind.AtTime: In(Math.Max(0, At - clock.GetSimulationTime())); break;
                case SignalKind.AtTimes:
                    if (Times == null || Times.Count == 0) throw new InvalidOperationException($"Reaction '{Name}': At Times has no time.");
                    var sorted = new List<double>(Times);
                    sorted.Sort();   // scheduled in time order (one event per time, equal times too)
                    foreach (double t in sorted) In(Math.Max(0, t - clock.GetSimulationTime()));
                    break;
                case SignalKind.Every:
                    double first = double.IsNaN(First) ? Period : First;
                    In(Math.Max(0, first - clock.GetSimulationTime()), Period);
                    break;
            }
        }

        /// <summary>A time signal: fires, then (every) comes again one period later. Of a reaction that is off it is a background
        /// event: it moves nothing, so the run need not wait for it.</summary>
        private sealed class Tick : IEvent
        {
            private readonly Reaction owner; private readonly double period;
            private EventHandle next;
            public Tick(Reaction owner, double period) { this.owner = owner; this.period = period; }
            public void In(double delay)
            {
                next = owner.clock.ScheduleEvent(this, delay);
                Switched();
            }
            public void Switched() => next.SetBackground(!owner.enabled);
            public void Execute()
            {
                if (period > 0) In(period);
                else owner.ticks.Remove(this);
                ((ISignalSink)owner).OnSignal(new SignalArgs(owner.Signal, null, null, default, default, owner.clock.GetSimulationTime()));
            }
        }

        private Dictionary<Element, List<(StopToken token, string group)>> Stops => clock.Context.Signals.ReactionStops;

        void ISignalSink.OnSignal(in SignalArgs s)
        {
            if (!Enabled) return;
            if (State.HasValue && SignalKinds.HasState(Signal) && !s.To.Equals(State.Value)) return;
            if (Sensor != null && SignalKinds.IsEye(Signal) && (s.Source as LengthLimitedQueue)?.SensorName(s.Sensor) != Sensor) return;
            scope.Item = s.Item; scope.Element = s.Source; scope.Signal = s;
            try
            {
                if (Condition != null && !Condition.Condition(scope)) { Skipped++; return; }
                Fired++;
                LastFired = s.Time; LastSource = s.Source;
                LastItem = s.Item != null ? $"{s.Item.Name} #{s.Item.GetId()}" : null;
                RunFrom(0, s);
            }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is ReactionException))
            {
                throw Failed(e, s);
            }
            finally { scope.Item = null; scope.Element = null; scope.Signal = default; scope.Waited = default; scope.TimedOut = false; }
        }

        private ReactionException Failed(Exception e, in SignalArgs s)
        {
            string where = s.Source != null ? " of '" + s.Source.Name + "'" : "";
            return new ReactionException($"Reaction '{Name}' (on {s.Kind}{where} at t = {clock.GetSimulationTime().ToString("0.###", CultureInfo.InvariantCulture)}): {e.Message}", e);
        }

        // runs the actions from index `start` (the scope holds the firing's item, element and signal); a wait parks the
        // firing and returns: the waited signal or the timeout runs the rest
        private void RunFrom(int start, in SignalArgs s)
        {
            List<VisualStep> steps = null;
            var views = clock.Context.Signals.Views;
            for (int i = start; i < Actions.Count; i++)
            {
                var a = Actions[i];
                if (a.Condition != null && !a.Condition.Condition(scope)) continue;
                if (a.Kind == ReactionActionKind.WaitForSignal) { Park(i, a, s); return; }
                if (a.Visual != null)
                {
                    if (views == null) continue;   // nothing draws it
                    (steps ?? (steps = new List<VisualStep>(Actions.Count))).Add(Step(i, a, s));
                }
                else Run(a, s);
            }
            if (steps != null) views.OnCue(new VisualCue(this, s, steps));
        }

        // ── waits ────────────────────────────────────────────────────────

        private readonly List<Waiter> waiters = new List<Waiter>();

        /// <summary>The sink of a Wait For Signal action: the builder subscribes it to the waited signal of its sources (or
        /// to the message). One per action.</summary>
        public ISignalSink WaiterOf(ReactionAction action)
        {
            foreach (var w in waiters) if (w.Action == action) return w;
            var waiter = new Waiter(this, action);
            waiters.Add(waiter);
            return waiter;
        }

        private sealed class Pending
        {
            public SignalArgs Signal;   // the firing's signal (its item, element)
            public int Next;            // the action after the wait
            public double Since;
            public bool Done;
            public EventHandle Timeout;   // it goes with the wait: a run that ends when nothing is left does not wait for it
        }

        private void Park(int index, ReactionAction a, in SignalArgs s)
        {
            var waiter = (Waiter)WaiterOf(a);
            var p = new Pending { Signal = s, Next = index + 1, Since = clock.GetSimulationTime() };
            waiter.Pending.Add(p);
            Waiting++;
            if (a.WaitSignal == SignalKind.Message) foreach (var w in waiters) w.WaitsAgain(a.Message, s.Item);
            if (a.Duration > 0) p.Timeout = clock.ScheduleEvent(new WaitTimeout(waiter, p), a.Duration);
        }

        // the rest of a parked firing: its own item, element and signal back in the scope
        private void Continue(Pending p, bool timedOut) => Continue(p, timedOut, default);

        private void Continue(Pending p, bool timedOut, in SignalArgs released)
        {
            p.Done = true;
            p.Timeout?.Cancel();
            Waiting--;
            if (timedOut) TimedOut++;
            var s = p.Signal;
            var keep = (scope.Item, scope.Element, scope.Signal, scope.Waited, scope.TimedOut);
            // the actions after the wait: the firing's own item / element / signal, and the signal that released it
            // (waited.x its item, signal.waitedValue what it carried; none after a timeout)
            scope.Item = s.Item; scope.Element = s.Source; scope.Signal = s; scope.Waited = released; scope.TimedOut = timedOut;
            try { RunFrom(p.Next, s); }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is ReactionException)) { throw Failed(e, s); }
            finally { (scope.Item, scope.Element, scope.Signal, scope.Waited, scope.TimedOut) = keep; }
        }

        private sealed class Waiter : ISignalSink
        {
            private readonly Reaction owner;
            public readonly ReactionAction Action;
            public readonly List<Pending> Pending = new List<Pending>();
            public Waiter(Reaction owner, ReactionAction action)
            {
                this.owner = owner; Action = action;
                byMatch = action.WaitSignal == SignalKind.Message && action.Until != null && !action.Until.IsRandom
                          && action.Until.Match(IsItem, IsWaited, out its, out carried);
                forOne = action.WaitSignal == SignalKind.Message && (action.Until == null || byMatch);
            }

            // ── late messages ──
            // The waits for a message that ran out: a message that would have ended one of them comes late. Only a message that is for
            // one firing: the condition asks that something it carries equals a label of the waiting item, or, without a condition, it
            // brings the item itself. One that anybody waiting then may take (a gate that opens) is late for nobody. They are
            // kept by that value, so that a message finds its own without evaluating the condition over all of them.
            private const int Kept = 100;
            private readonly bool forOne, byMatch;
            private readonly (string root, string name) its, carried;   // of the waiting item; of the message
            private readonly Dictionary<(object, double), Pending> ranOut = new Dictionary<(object, double), Pending>();
            private readonly Queue<((object, double) key, Pending p)> order = new Queue<((object, double) key, Pending p)>();   // the oldest first
            public int Late;
            public void ForgetLate() { ranOut.Clear(); order.Clear(); Late = 0; }

            private static bool IsItem(string root) => root == "item";
            private static bool IsWaited(string root) => root == "signal" || root == "waited";

            // a number and a text that reads as one are the same key: the condition itself decides then
            private static bool KeyOf(in ExprValue v, out (object, double) key)
            {
                double d = v.Number;
                bool number = !v.IsText || double.TryParse(v.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                key = number ? ((object)null, d) : (v.Text, 0);
                return !v.Missing;
            }

            private bool KeyOfFiring(Item item, out (object, double) key)
            {
                key = (item, 0);
                return item != null && (!byMatch || KeyOf(EntityScope.OfItem(item, its.name, owner.clock.GetSimulationTime()), out key));
            }

            private bool KeyOfMessage(in SignalArgs w, out (object, double) key)
            {
                key = (w.Item, 0);
                if (!byMatch) return w.Item != null;
                if (carried.root == "signal" && carried.name == "value") return KeyOf(w.Value, out key);   // the usual one, at once
                if (carried.root == "waited") return KeyOf(EntityScope.OfItem(w.Item, carried.name, owner.clock.GetSimulationTime()), out key);
                var keep = (owner.scope.Signal, owner.scope.Waited);
                owner.scope.Signal = w; owner.scope.Waited = w;
                try { return KeyOf(owner.scope.Get(carried.root, carried.name), out key); }
                finally { (owner.scope.Signal, owner.scope.Waited) = keep; }
            }

            private void RanOut(Pending p)
            {
                if (!forOne || !KeyOfFiring(p.Signal.Item, out var key)) return;
                ranOut[key] = p;
                order.Enqueue((key, p));
                if (order.Count <= Kept) return;
                var oldest = order.Dequeue();
                if (ranOut.TryGetValue(oldest.key, out var its) && its == oldest.p) ranOut.Remove(oldest.key);
            }

            /// <summary>The reaction waits again for the same message, for this item: what it waited before is over.</summary>
            public void WaitsAgain(string message, Item item)
            {
                if (ranOut.Count > 0 && Action.Message == message && KeyOfFiring(item, out var key)) ranOut.Remove(key);
            }

            private void LookLate(in SignalArgs w)
            {
                if (!KeyOfMessage(w, out var key) || !ranOut.TryGetValue(key, out var p)) return;
                owner.LateLooks++;
                if (byMatch)
                {
                    // only looked at: it tells nothing of the labels it reads, and stops no run
                    var message = w;
                    if (!(owner.clock.Context.Look(() => Meets(p, message) ? 1 : 0) == 1)) return;
                }
                ranOut.Remove(key);
                Late++;
            }

            private bool Meets(Pending p, in SignalArgs w)
            {
                if (Action.Until == null) return true;
                var scope = owner.scope;
                var keep = (scope.Item, scope.Element, scope.Signal, scope.Waited);
                scope.Item = p.Signal.Item; scope.Element = p.Signal.Source; scope.Signal = w; scope.Waited = w;
                try { return Action.Until.Condition(scope); }
                catch (Exception e) when (!(e is OutOfMemoryException) && !(e is ReactionException)) { throw owner.Failed(e, w); }
                finally { (scope.Item, scope.Element, scope.Signal, scope.Waited) = keep; }
            }

            // the waited signal: every parked firing whose condition it meets goes on, in the order they parked
            public void OnSignal(in SignalArgs w)
            {
                if (Pending.Count == 0) { if (ranOut.Count > 0) LookLate(w); return; }
                var matched = new List<Pending>();
                foreach (var p in Pending) if (Meets(p, w)) matched.Add(p);
                if (matched.Count == 0 && ranOut.Count > 0) LookLate(w);
                foreach (var p in matched) { Pending.Remove(p); owner.Continue(p, false, w); }
            }

            public void TimeOut(Pending p)
            {
                if (p.Done || !Pending.Remove(p)) return;
                RanOut(p);
                owner.Continue(p, true);
            }
        }

        private sealed class WaitTimeout : IEvent
        {
            private readonly Waiter waiter; private readonly Pending pending;
            public WaitTimeout(Waiter waiter, Pending pending) { this.waiter = waiter; this.pending = pending; }
            public void Execute() => waiter.TimeOut(pending);
        }

        private void Run(ReactionAction a, in SignalArgs s)
        {
            Element target = a.Target ?? s.Source;
            switch (a.Kind)
            {
                case ReactionActionKind.SetItemLabel:
                {
                    if (s.Item == null) return;
                    s.Item.Properties.Set(a.Name, a.Value.Evaluate(scope));
                    return;
                }
                case ReactionActionKind.SetElementProperty:
                {
                    target.Properties.Set(a.Name, a.Value.Evaluate(scope));
                    return;
                }
                case ReactionActionKind.Stop:
                    if (a.Team != null) { StopMembers(a); return; }
                    if (target == null) throw new InvalidOperationException("a stop needs an element (a time signal has none).");
                    StopOne(target, a);
                    return;
                case ReactionActionKind.Resume:
                {
                    if (a.Team != null) { ResumeMembers(a); return; }
                    if (target != null) EndGroup(target, Group(a));
                    return;
                }
                case ReactionActionKind.PushToList:
                {
                    var list = clock.Context.GetList(a.Name)
                               ?? throw new InvalidOperationException($"no list '{a.Name}' in the model.");
                    var v = a.Value.Evaluate(scope);
                    list.PushValue(v.IsText ? (object)v.Text : v.AsNumber(), null, s.Source);
                    return;
                }
                case ReactionActionKind.Release:
                {
                    if (target is Stacker stacker) { ReleaseStacks(stacker, a); return; }
                    if (!(target is ItemsQueue gate) || !gate.Gated)
                        throw new InvalidOperationException($"a release acts on a Queue released on command or a Stacker, not on '{target?.Name ?? "(none)"}'.");
                    double n = a.Value.IsSet ? NumberOf(a) : 1;
                    if (double.IsNaN(n) || n < 0 || n != Math.Floor(n))
                        throw new InvalidOperationException($"the number of items to release ({n}) must be a whole number ≥ 0.");
                    if (n > 0) gate.ReleaseItems((int)n);
                    return;
                }
                case ReactionActionKind.Retry:
                    if (target == null) throw new InvalidOperationException("a retry needs an element (a time signal has none).");
                    target.WakeInput();
                    return;
                case ReactionActionKind.SetItemLook:
                {
                    // view-only: nothing scheduled, nothing read by the model; the variant may be computed from the item
                    var look = a.Look;
                    if (a.Value.IsSet && s.Item != null)
                    {
                        var v = a.Value.Evaluate(scope);
                        string variant = v.Missing ? "" : v.ToString();
                        look = (look ?? new ItemLook(null)).With(new ItemLook(null, double.NaN, variant));
                    }
                    if (look != null) s.Item?.SetLook(look);
                    return;
                }
                case ReactionActionKind.SetItemModel:
                    // view-only: the model's name recorded on the item; the 3D view swaps the visual
                    if (a.Look != null) s.Item?.SetLook(a.Look);
                    return;
                case ReactionActionKind.SendMessage:
                {
                    var value = a.Value.IsSet ? a.Value.Evaluate(scope) : default;
                    clock.Context.Signals.Send(a.Message, s.Source, s.Item, value, a.To);
                    return;
                }
                case ReactionActionKind.Hold:
                    if (target == null) throw new InvalidOperationException("a hold needs an element or a team's member (a time signal has none).");
                    StopOne(target, a);
                    return;
                case ReactionActionKind.ReleaseHold:
                    if (target != null) EndGroup(target, Group(a));
                    return;
                case ReactionActionKind.SetRate:
                {
                    double rate = NumberOf(a);
                    if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0)
                        throw new InvalidOperationException($"the rate ({rate}) must be a number ≥ 0.");
                    Control(target, a).SetRate(rate);
                    return;
                }
                case ReactionActionKind.SetFractions:
                    Control(target, a).SetFractions(a.Fractions);
                    return;
                case ReactionActionKind.Bypass:
                    Control(target, a).SetBypass(!a.Value.IsSet || a.Value.Evaluate(scope).AsBool());
                    return;
            }
        }

        // the element a flow action controls (checked at build; a message's sender is known only now)
        private static IFlowControl Control(Element target, ReactionAction a)
        {
            string why = target is IFlowControl c ? c.Refuses(a.Kind, a.Fractions?.Length ?? 0) : "it is not a flow element";
            if (why != null) throw new InvalidOperationException($"{a.Kind} cannot act on '{target?.Name ?? "(none)"}': {why}.");
            return (IFlowControl)target;
        }

        // the value of a release or a rate: a text that is not a number is refused (it would count as 0)
        private double NumberOf(ReactionAction a)
        {
            var v = a.Value.Evaluate(scope);
            return v.IsNoNumber ? throw new InvalidOperationException(TextValue(a.Kind, v.Text)) : v.AsNumber();
        }

        internal static string TextValue(ReactionActionKind kind, string text)
            => (kind == ReactionActionKind.SetRate ? "the rate" : "the value of the release (how many items, or the stack's position)") +
               $" is the text '{text}': it must be a number.";

        // a Stacker: the stack on the value's position (empty = every open stack) closes, even partial, and leaves as its
        // output accepts; an empty position is nothing to release
        private void ReleaseStacks(Stacker stacker, ReactionAction a)
        {
            if (!a.Value.IsSet) { stacker.ReleaseAll(); return; }
            double p = NumberOf(a);
            if (double.IsNaN(p) || p < 0 || p != Math.Floor(p) || p >= stacker.PositionCount)
                throw new InvalidOperationException($"the stack position to release ({p}) must be a whole number from 0 to {stacker.PositionCount - 1}.");
            stacker.ReleaseStack((int)p);
        }

        // a visual action for this firing: its place evaluated for the item, its duration in model seconds when known
        private VisualStep Step(int index, ReactionAction a, in SignalArgs s)
        {
            var v = a.Visual;
            string place = v.Place;
            if (v.PlaceExpression != null)
            {
                var value = v.PlaceExpression.Evaluate(scope);
                place = value.Missing ? null : value.ToString();
            }
            double duration = v.DurationMode == VisualDuration.Seconds ? v.Duration
                            : v.DurationMode == VisualDuration.Fraction && !double.IsNaN(s.Stay) ? v.Duration * s.Stay
                            : double.NaN;
            return new VisualStep(a.Index, a.Kind, v, place, duration);
        }

        private void StopOne(Element target, ReactionAction a)
        {
            var token = target.Stop(new StopRequest { State = a.State, Mode = a.Mode, Reason = "Reaction " + Name });
            if (!Stops.TryGetValue(target, out var list)) Stops[target] = list = new List<(StopToken, string)>(1);
            list.Add((token, Group(a)));
            // its duration from when it takes effect: an AfterCurrent stop starts when the work in hand ends, whole
            if (a.Duration > 0) token.WhenEffective(t => clock.ScheduleEvent(new ResumeAfter(this, target, t), a.Duration));
            if (a.Team != null) StoppedMembers.Add((target, Group(a)));
        }

        private static string Group(ReactionAction a) => a.Group ?? "";

        // ends the reaction stops of one group on an element (the others stay), oldest first
        private void EndGroup(Element target, string group)
        {
            if (!Stops.TryGetValue(target, out var list)) return;
            var ended = new List<StopToken>();
            for (int i = 0; i < list.Count;)
                if (list[i].group == group) { ended.Add(list[i].token); list.RemoveAt(i); }
                else i++;
            foreach (var t in ended) target.Resume(t);
        }

        // the members reactions stopped (and the group), in the order they were stopped (a resume calls them back in that order)
        private List<(Element member, string group)> StoppedMembers => clock.Context.Signals.StoppedMembers;

        private void StopMembers(ReactionAction a)
        {
            int n = a.Count > 0 ? a.Count : int.MaxValue;
            var members = a.Team.Members;
            for (int i = members.Count - 1; i >= 0 && n > 0; i--)   // the last members still working first
            {
                var m = members[i];
                if (StoppedMembers.Exists(x => x.member == m)) continue;   // still working: stopped by no group
                StopOne(m, a);
                n--;
            }
        }

        private void ResumeMembers(ReactionAction a)
        {
            int n = a.Count > 0 ? a.Count : int.MaxValue;
            for (int i = 0; i < StoppedMembers.Count && n > 0;)
            {
                var (m, group) = StoppedMembers[i];
                bool ofTeam = false;
                foreach (var x in a.Team.Members) if (x == m) { ofTeam = true; break; }
                if (!ofTeam || group != Group(a)) { i++; continue; }
                StoppedMembers.RemoveAt(i);
                EndGroup(m, group);
                n--;
            }
        }

        private void EndStop(Element target, StopToken token)
        {
            if (Stops.TryGetValue(target, out var list))
            {
                int i = list.FindIndex(x => x.token == token);
                if (i >= 0)
                {
                    string group = list[i].group;
                    list.RemoveAt(i);
                    if (!list.Exists(x => x.group == group)) StoppedMembers.Remove((target, group));
                }
            }
            target.Resume(token);
        }

        private sealed class ResumeAfter : IEvent
        {
            private readonly Reaction owner; private readonly Element target; private readonly StopToken token;
            public ResumeAfter(Reaction owner, Element target, StopToken token) { this.owner = owner; this.target = target; this.token = token; }
            public void Execute() => owner.EndStop(target, token);
        }

        /// <summary>The expressions' scope: the signal's item and element, the model's data and elements, and the reaction's
        /// own random stream (so a reaction does not shift the draws of the element it listens to).</summary>
        private sealed class Scope : IExpressionScope, IDataScope, IRandomScope, IModelScope
        {
            private readonly Reaction owner;
            private SimuLean.Stochastics.Streams.IRandomEngine random;
            public Item Item;
            public Element Element;
            public SignalArgs Signal;
            /// <summary>A wait's condition: the signal waited for (<c>waited.x</c> = its item).</summary>
            public SignalArgs Waited;
            /// <summary>The actions after a wait that ran out of time (<c>signal.timedOut</c> = 1).</summary>
            public bool TimedOut;
            public Scope(Reaction owner) { this.owner = owner; }
            public double Now => owner.clock.GetSimulationTime();
            public SimuLean.Data.ModelData Data => owner.clock.Context.Data;
            public SimuLean.Stochastics.Streams.IRandomEngine Random
                => random ?? (random = owner.clock.Context.CreateRandomStream("reaction:" + owner.Name, "expr"));
            public SimContext Model => owner.clock.Context;
            public Item ReadItem => Item;

            public ExprValue Get(string root, string name)
            {
                switch (root)
                {
                    case null:
                    case "item": return EntityScope.OfItem(Item, name, Now);
                    case "element": return EntityScope.OfElement(Element, name);
                    case "signal": return OfSignal(name);
                    case "waited": return EntityScope.OfItem(Waited.Item, name, Now);
                }
                return ExprValue.None;
            }

            // what the signal carries (a timeout: kind, action, waited; every signal: its time)
            private ExprValue OfSignal(string name)
            {
                switch (name)
                {
                    case "time": return ExprValue.Of(Signal.Time);
                    case "waited": return double.IsNaN(Signal.Waited) ? ExprValue.None : ExprValue.Of(Signal.Waited);
                    case "kind": return Signal.WaitKind != null ? ExprValue.Of(Signal.WaitKind) : ExprValue.None;
                    case "action": return Signal.WaitAction != null ? ExprValue.Of(Signal.WaitAction) : ExprValue.None;
                    case "stay": return double.IsNaN(Signal.Stay) ? ExprValue.None : ExprValue.Of(Signal.Stay);
                    case "pitch": return Signal.Pitch < 0 ? ExprValue.None : ExprValue.Of(Signal.Pitch);
                    case "sensor": return (Signal.Source as LengthLimitedQueue)?.SensorName(Signal.Sensor) is string eye ? ExprValue.Of(eye) : ExprValue.None;
                    case "message": return Signal.Message != null ? ExprValue.Of(Signal.Message) : ExprValue.None;
                    case "value": return Signal.Message != null ? Signal.Value : ExprValue.None;
                    case "source": return Signal.Source != null ? ExprValue.Of(Signal.Source.Name) : ExprValue.None;
                    case "timedOut": return ExprValue.Of(TimedOut ? 1 : 0);
                    case "waitedValue": return Waited.Message != null ? Waited.Value : ExprValue.None;
                    case "waitedSource": return Waited.Source != null ? ExprValue.Of(Waited.Source.Name) : ExprValue.None;
                    // a flow signal: the threshold, its direction, the level and the rate
                    case "threshold": return Signal.Threshold != null ? ExprValue.Of(Signal.Threshold) : ExprValue.None;
                    case "rising": return Signal.Rising >= 0 ? ExprValue.Of(Signal.Rising) : ExprValue.None;
                    case "level": return double.IsNaN(Signal.Level) ? ExprValue.None : ExprValue.Of(Signal.Level);
                    case "rate": return double.IsNaN(Signal.Rate) ? ExprValue.None : ExprValue.Of(Signal.Rate);
                }
                return ExprValue.None;
            }
        }
    }

    /// <summary>A reaction's action failed (the run stops; the message names the reaction).</summary>
    public sealed class ReactionException : InvalidOperationException
    {
        public ReactionException(string message, Exception inner) : base(message, inner) { }
    }
}
