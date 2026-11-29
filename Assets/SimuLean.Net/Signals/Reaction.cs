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
        /// (empty = 1).</summary>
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
        public bool Enabled { get; set; } = true;
        /// <summary>State changes: only to this state; stops / resumes: only stops in this state (null = any).</summary>
        public ElementState? State { get; set; }
        /// <summary>Null = always.</summary>
        public Expression Condition { get; set; }
        /// <summary>Time signals: the period (<see cref="SignalKind.Every"/>), its first time (NaN = one period), the time
        /// (<see cref="SignalKind.AtTime"/>).</summary>
        public double Period { get; set; }
        public double First { get; set; } = double.NaN;
        public double At { get; set; }
        public SignalDelivery Delivery { get; set; } = SignalDelivery.NextEvent;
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

        private readonly List<Element> sources = new List<Element>();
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
            clock.Context.Signals.ReactionStops.Clear();
            clock.Context.Signals.StoppedMembers.Clear();
            clock.Context.Signals.Register(this);
        }

        /// <summary>The warm-up: the counts start again (the reaction carries on).</summary>
        public void ResetStatistics() { Fired = Skipped = 0; }

        /// <summary>Time signals: schedules the first one (the model's <c>StartModel</c>, after the elements started).</summary>
        public void Start()
        {
            switch (Signal)
            {
                case SignalKind.RunStarted: clock.ScheduleEvent(new Tick(this, 0), 0); break;
                case SignalKind.AtTime: clock.ScheduleEvent(new Tick(this, 0), Math.Max(0, At - clock.GetSimulationTime())); break;
                case SignalKind.Every:
                    double first = double.IsNaN(First) ? Period : First;
                    clock.ScheduleEvent(new Tick(this, Period), Math.Max(0, first - clock.GetSimulationTime()));
                    break;
            }
        }

        /// <summary>A time signal: fires, then (every) comes again one period later.</summary>
        private sealed class Tick : IEvent
        {
            private readonly Reaction owner; private readonly double period;
            public Tick(Reaction owner, double period) { this.owner = owner; this.period = period; }
            public void Execute()
            {
                if (period > 0) owner.clock.ScheduleEvent(this, period);
                ((ISignalSink)owner).OnSignal(new SignalArgs(owner.Signal, null, null, default, default, owner.clock.GetSimulationTime()));
            }
        }

        private Dictionary<Element, List<(StopToken token, string group)>> Stops => clock.Context.Signals.ReactionStops;

        void ISignalSink.OnSignal(in SignalArgs s)
        {
            if (!Enabled) return;
            if (State.HasValue && SignalKinds.HasState(Signal) && !s.To.Equals(State.Value)) return;
            scope.Item = s.Item; scope.Element = s.Source; scope.Signal = s;
            try
            {
                if (Condition != null && !Condition.Condition(scope)) { Skipped++; return; }
                Fired++;
                LastFired = s.Time; LastSource = s.Source;
                LastItem = s.Item != null ? $"{s.Item.Name} #{s.Item.GetId()}" : null;
                List<VisualStep> steps = null;
                var views = clock.Context.Signals.Views;
                for (int i = 0; i < Actions.Count; i++)
                {
                    var a = Actions[i];
                    if (a.Condition != null && !a.Condition.Condition(scope)) continue;
                    if (a.Visual != null)
                    {
                        if (views == null) continue;   // nothing draws it
                        (steps ?? (steps = new List<VisualStep>(Actions.Count))).Add(Step(i, a, s));
                    }
                    else Run(a, s);
                }
                if (steps != null) views.OnCue(new VisualCue(this, s, steps));
            }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is ReactionException))
            {
                string where = s.Source != null ? " of '" + s.Source.Name + "'" : "";
                throw new ReactionException($"Reaction '{Name}' (on {s.Kind}{where} at t = {s.Time.ToString("0.###", CultureInfo.InvariantCulture)}): {e.Message}", e);
            }
            finally { scope.Item = null; scope.Element = null; scope.Signal = default; }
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
                    if (!(target is ItemsQueue gate) || !gate.Gated)
                        throw new InvalidOperationException($"a release acts on a Queue released on command, not on '{target?.Name ?? "(none)"}'.");
                    double n = a.Value.IsSet ? a.Value.Evaluate(scope).AsNumber() : 1;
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
            }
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
            public Scope(Reaction owner) { this.owner = owner; }
            public double Now => owner.clock.GetSimulationTime();
            public SimuLean.Data.ModelData Data => owner.clock.Context.Data;
            public SimuLean.Stochastics.Streams.IRandomEngine Random
                => random ?? (random = owner.clock.Context.CreateRandomStream("reaction:" + owner.Name, "expr"));
            public SimContext Model => owner.clock.Context;

            public ExprValue Get(string root, string name)
            {
                switch (root)
                {
                    case null:
                    case "item": return EntityScope.OfItem(Item, name, Now);
                    case "element": return EntityScope.OfElement(Element, name);
                    case "signal": return OfSignal(name);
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
