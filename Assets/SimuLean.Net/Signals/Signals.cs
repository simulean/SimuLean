using System;
using System.Collections.Generic;

namespace SimuLean.Signals
{
    /// <summary>What happened at an element: the hook points elements already have.</summary>
    public enum SignalKind
    {
        /// <summary>An item entered the element (the link layer's entry, after the hand-over).</summary>
        ItemEntered,
        /// <summary>An item left the element.</summary>
        ItemExited,
        /// <summary>The element's visible state changed.</summary>
        StateChanged,
        /// <summary>A stop started on the element (downtime, a shift, a reaction).</summary>
        Stopped,
        /// <summary>A stop on the element ended.</summary>
        Resumed,
        /// <summary>A station finished processing an item (before sending it on).</summary>
        ProcessEnded,
        /// <summary>Time: once, when the run starts (no element).</summary>
        RunStarted,
        /// <summary>Time: every <c>period</c> (the first at <c>first</c>, default one period; no element).</summary>
        Every,
        /// <summary>Time: once, at time <c>at</c> (no element).</summary>
        AtTime,
        /// <summary>A wait of the element reached its max wait (<see cref="SimuLean.WaitLimit"/>), whatever its
        /// action: the item if any (a queued item, a job's), <c>signal.kind</c> (Resource, Queue, ListPull),
        /// <c>signal.waited</c> (the time it waited) and <c>signal.action</c> (KeepWaiting, GiveUp, Reroute).</summary>
        WaitTimedOut,
        /// <summary>A station started processing an item (its work scheduled): Multi-Server, single-job station, Combiner,
        /// assembly station (each task), Separator (its process time), Paced Line (a station's work on a vehicle).
        /// <c>signal.stay</c> = the work's duration.</summary>
        ProcessStarted,
        /// <summary>A Delay's item reached its due time (before it tries to leave). Stations: see
        /// <see cref="ProcessEnded"/>.</summary>
        ItemReady,
        /// <summary>An item ready to leave was refused downstream and waits (per item, beside the element's
        /// <see cref="StateChanged"/> to BLOCKED): Delay, Multi-Server, single-job station, Combiner, assembly station, Paced
        /// Line (its last vehicle, once per vehicle).</summary>
        ItemBlocked,
        /// <summary>A Paced Line indexed: one signal per vehicle on the line, after the move, with <c>signal.pitch</c> (its
        /// position, 0-based) and <c>signal.stay</c> (the new takt).</summary>
        Indexed,
        /// <summary>A team's member (a vehicle, a crane, a person carrying) starts to load an item: the item and
        /// <c>signal.stay</c> = the load's time. A signal of the members of a team (a reaction's <c>sourceTeam</c>).</summary>
        Loading,
        /// <summary>A team's member starts to set an item down: the item and <c>signal.stay</c> = the unload's time.</summary>
        Unloading,
        /// <summary>A message another reaction sent (<see cref="ReactionActionKind.SendMessage"/>), by its name: the sender's
        /// item, <c>signal.value</c> and <c>signal.message</c>. Heard by the reactions listening to it — all of them when it is
        /// sent to nobody in particular, else those whose sources include the element or team it is sent to.</summary>
        Message,
        /// <summary>Time: at each time of a list (<c>atTimes</c>, e.g. the carrier cut-offs; no element), in time order; a
        /// time given twice fires twice.</summary>
        AtTimes,
        /// <summary>A lane's photo-eye became blocked: an item's front reached it (the item; <c>signal.sensor</c> names the
        /// sensor). A signal of a Length-Limited Queue with sensors.</summary>
        EyeBlocked,
        /// <summary>A lane's photo-eye cleared: the back of the item that covered it passed it (that item).</summary>
        EyeCleared,
        /// <summary>A lane's photo-eye stayed blocked for its jam time (the item covering it): an accumulation reached it.</summary>
        EyeJammed,
        /// <summary>A holder of material (a tank) crossed a named level threshold (<c>signal.threshold</c>), rising
        /// (<c>signal.rising</c> = 1) at its rising level or falling (0) at its falling level — a hysteresis band, so a level
        /// hovering at a threshold raises one signal, not a stream; <c>signal.level</c> = the level, in the holder's unit.</summary>
        LevelReached,
        /// <summary>A holder of material became full (<c>signal.level</c>).</summary>
        Full,
        /// <summary>A holder of material became empty.</summary>
        Empty,
        /// <summary>A flow element's rate crossed zero or its limit (it started or stopped moving material, or reached or
        /// left its maximum rate): <c>signal.rate</c> = the new rate.</summary>
        RateChanged,
    }

    /// <summary>A signal of an element that carries material (<see cref="Element.FlowSignalled"/>): what, the threshold's
    /// name and direction, the level and the rate at the event.</summary>
    public readonly struct FlowSignal
    {
        public readonly SignalKind Kind;
        /// <summary><see cref="SignalKind.LevelReached"/>: the threshold's name, else null.</summary>
        public readonly string Threshold;
        /// <summary><see cref="SignalKind.LevelReached"/>: rising (true) or falling.</summary>
        public readonly bool Rising;
        /// <summary>The level (the holder's own unit) and the rate at the event (NaN = not carried).</summary>
        public readonly double Level, Rate;

        public FlowSignal(SignalKind kind, string threshold, bool rising, double level, double rate)
        {
            Kind = kind; Threshold = threshold; Rising = rising; Level = level; Rate = rate;
        }
    }

    /// <summary>
    /// An element whose flow a reaction can control (an optional module's: a source, a sink, a continuous unit, a split):
    /// <see cref="ReactionActionKind.SetRate"/>, <see cref="ReactionActionKind.SetFractions"/>,
    /// <see cref="ReactionActionKind.Bypass"/>. Each is a rate event of its network: the rates are solved again at once.
    /// </summary>
    public interface IFlowControl
    {
        /// <summary>Why the element cannot take <paramref name="kind"/> (null = it can); <paramref name="fractions"/>: how many
        /// fractions a SetFractions gives.</summary>
        string Refuses(ReactionActionKind kind, int fractions);
        /// <summary>Its maximum rate from now on (quantity per time unit, ≥ 0; 0 holds it).</summary>
        void SetRate(double rate);
        /// <summary>Its split fractions from now on (one per output, ≥ 0, normalised).</summary>
        void SetFractions(IReadOnlyList<double> fractions);
        /// <summary>Passes its flow unchanged and unlimited (on), or works again (off).</summary>
        void SetBypass(bool on);
    }

    /// <summary>What a signal kind carries.</summary>
    public static class SignalKinds
    {
        /// <summary>An item signal: the reaction sees the item (item labels allowed).</summary>
        public static bool HasItem(SignalKind kind) => kind == SignalKind.ItemEntered || kind == SignalKind.ItemExited || kind == SignalKind.ProcessEnded
                                                       || kind == SignalKind.WaitTimedOut   // a timeout's item, if any
                                                       || kind == SignalKind.ProcessStarted || kind == SignalKind.ItemReady
                                                       || kind == SignalKind.ItemBlocked || kind == SignalKind.Indexed
                                                       || kind == SignalKind.Message   // the sender's item, if any
                                                       || IsMemberOnly(kind) || IsEye(kind);
        /// <summary>A photo-eye's signal (a lane's sensor; <c>signal.sensor</c> names it, a reaction's <c>sensor</c> filters it).</summary>
        public static bool IsEye(SignalKind kind) => kind == SignalKind.EyeBlocked || kind == SignalKind.EyeCleared || kind == SignalKind.EyeJammed;
        /// <summary>A time signal: raised by the clock, from no element.</summary>
        public static bool IsTime(SignalKind kind) => kind == SignalKind.RunStarted || kind == SignalKind.Every || kind == SignalKind.AtTime
                                                       || kind == SignalKind.AtTimes;
        /// <summary>A signal with a state (the state filter applies).</summary>
        public static bool HasState(SignalKind kind) => kind == SignalKind.StateChanged || kind == SignalKind.Stopped || kind == SignalKind.Resumed;
        /// <summary>A signal that can carry <c>signal.stay</c> (the stay known at the event): an entry into an element that
        /// knows its items' stay (<see cref="Element.KnowsStay"/>: Delay, Multi-Server, single-job station, Paced Line), a
        /// process start (its duration), an index (the takt).</summary>
        public static bool HasStay(SignalKind kind) => kind == SignalKind.ItemEntered || kind == SignalKind.ProcessStarted || kind == SignalKind.Indexed
                                                       || IsMemberOnly(kind);
        /// <summary>A signal only a team's member raises (a load or an unload it starts).</summary>
        public static bool IsMemberOnly(SignalKind kind) => kind == SignalKind.Loading || kind == SignalKind.Unloading;
        /// <summary>A signal a team's member raises: its loads and unloads, its state changes and its stops.</summary>
        public static bool IsMemberSignal(SignalKind kind) => IsMemberOnly(kind) || HasState(kind);
        /// <summary>A signal of an element that carries material (<see cref="Element.FlowSignalled"/>).</summary>
        public static bool IsFlow(SignalKind kind) => kind == SignalKind.LevelReached || kind == SignalKind.Full || kind == SignalKind.Empty
                                                      || kind == SignalKind.RateChanged;
    }

    /// <summary>When a signal reaches a subscriber.</summary>
    public enum SignalDelivery
    {
        /// <summary>A zero-delay event after the one that raised it (the default): deterministic, and the subscriber never
        /// runs in the middle of another element's step.</summary>
        NextEvent,
        /// <summary>At once, inside the step that raised it: sees the state before anything else moves (advanced).</summary>
        Immediate,
    }

    /// <summary>One signal: what, where, with which item / states, when. Passed by reference; nothing allocated per signal
    /// for an immediate subscriber.</summary>
    public readonly struct SignalArgs
    {
        public readonly SignalKind Kind;
        public readonly Element Source;
        /// <summary>The item (item signals), else null.</summary>
        public readonly Item Item;
        /// <summary>State changes: the former and the new state; stops: the stop's state (both); item signals: none
        /// (<c>default</c>).</summary>
        public readonly ElementState From, To;
        public readonly double Time;
        /// <summary>A timeout (<see cref="SignalKind.WaitTimedOut"/>): the wait's kind and action, and the time it waited;
        /// otherwise null / NaN.</summary>
        public readonly string WaitKind, WaitAction;
        public readonly double Waited;
        /// <summary>The item's stay known at the event (<c>signal.stay</c>): what is left of its work in the element (a Delay's
        /// delay, a station's process, a Paced Line's takt; a process start: its duration), NaN when unknown. Read from the
        /// element's own work (<see cref="Element.KnownStay"/>): nothing drawn, nothing scheduled.</summary>
        public readonly double Stay;
        /// <summary><see cref="SignalKind.Indexed"/>: the vehicle's position on the line (0-based), else −1.</summary>
        public readonly int Pitch;
        /// <summary>A message (<see cref="SignalKind.Message"/>): its name and the value it carries; otherwise null / none.</summary>
        public readonly string Message;
        public readonly SimuLean.Expressions.ExprValue Value;
        /// <summary>A flow signal (<see cref="SignalKinds.IsFlow"/>): the threshold's name (or null), its direction (1 rising,
        /// 0 falling, −1 none), the level and the rate (NaN = not carried).</summary>
        public readonly string Threshold;
        public readonly int Rising;
        public readonly double Level, Rate;
        /// <summary>A photo-eye's signal: the sensor's index on its lane (<see cref="LengthLimitedQueue.SensorName"/>), else −1.</summary>
        public readonly int Sensor;

        public SignalArgs(SignalKind kind, Element source, Item item, ElementState from, ElementState to, double time)
            : this(kind, source, item, from, to, time, double.NaN) { }

        /// <summary>An item signal with the stay known at the event (and, for an index, the position).</summary>
        public SignalArgs(SignalKind kind, Element source, Item item, ElementState from, ElementState to, double time, double stay, int pitch = -1)
        {
            Kind = kind; Source = source; Item = item; From = from; To = to; Time = time;
            WaitKind = null; WaitAction = null; Waited = double.NaN; Stay = stay; Pitch = pitch;
            Message = null; Value = default; Sensor = -1;
            Threshold = null; Rising = -1; Level = double.NaN; Rate = double.NaN;
        }

        /// <summary>A photo-eye's signal: sensor <paramref name="sensor"/> of the lane <paramref name="source"/> and the item
        /// that covers (or covered) it.</summary>
        public SignalArgs(SignalKind kind, Element source, Item item, int sensor, double time)
        {
            Kind = kind; Source = source; Item = item; From = default; To = default; Time = time;
            WaitKind = null; WaitAction = null; Waited = double.NaN; Stay = double.NaN; Pitch = -1;
            Message = null; Value = default; Sensor = sensor;
            Threshold = null; Rising = -1; Level = double.NaN; Rate = double.NaN;
        }

        /// <summary>A message's signal: from (or to) <paramref name="source"/>, with the sender's item and a value.</summary>
        public SignalArgs(string message, Element source, Item item, SimuLean.Expressions.ExprValue value, double time)
        {
            Kind = SignalKind.Message; Source = source; Item = item; From = default; To = default; Time = time;
            WaitKind = null; WaitAction = null; Waited = double.NaN; Stay = double.NaN; Pitch = -1;
            Message = message; Value = value; Sensor = -1;
            Threshold = null; Rising = -1; Level = double.NaN; Rate = double.NaN;
        }

        /// <summary>A timeout's signal.</summary>
        public SignalArgs(Element source, in SimuLean.WaitTimeout timeout, double time)
        {
            Kind = SignalKind.WaitTimedOut; Source = source; Item = timeout.Item; From = default; To = default; Time = time;
            // the kind as the metric spells it (resource, queue, list_pull)
            WaitKind = SimuLean.WaitLimit.KindName(timeout.Kind); WaitAction = timeout.Action.ToString(); Waited = timeout.Waited;
            Stay = double.NaN; Pitch = -1; Message = null; Value = default; Sensor = -1;
            Threshold = null; Rising = -1; Level = double.NaN; Rate = double.NaN;
        }

        /// <summary>A flow signal of <paramref name="source"/>.</summary>
        public SignalArgs(Element source, in FlowSignal flow, double time)
        {
            Kind = flow.Kind; Source = source; Item = null; From = default; To = default; Time = time;
            WaitKind = null; WaitAction = null; Waited = double.NaN; Stay = double.NaN; Pitch = -1;
            Message = null; Value = default; Sensor = -1;
            Threshold = flow.Threshold; Rising = flow.Kind == SignalKind.LevelReached ? (flow.Rising ? 1 : 0) : -1;
            Level = flow.Level; Rate = flow.Rate;
        }
    }

    /// <summary>Something that reacts to signals (a <see cref="Reaction"/>, or code).</summary>
    public interface ISignalSink
    {
        void OnSignal(in SignalArgs signal);
    }

    /// <summary>
    /// The model's signal table (<c>SimContext.Signals</c>): subscribers register once, when the model is built,
    /// for a signal of an element; the table hooks that element's event only then, so a model without subscribers pays
    /// nothing. Firing walks a short list; a <see cref="SignalDelivery.NextEvent"/> subscriber gets the signal from a
    /// pooled zero-delay event.
    /// </summary>
    public sealed class SignalHub
    {
        private readonly SimClock clock;
        private readonly Dictionary<(Element, SignalKind), Channel> channels = new Dictionary<(Element, SignalKind), Channel>();
        private readonly Stack<Delivery> pool = new Stack<Delivery>();

        public SignalHub(SimClock clock) { this.clock = clock ?? throw new ArgumentNullException(nameof(clock)); }

        /// <summary>Subscriptions in the table.</summary>
        public int Count { get; private set; }

        /// <summary>The stops reactions started, by element, still active, with their group: a resume action ends those of
        /// its group (whichever reaction stopped the element), never a downtime's.</summary>
        internal readonly Dictionary<Element, List<(StopToken token, string group)>> ReactionStops = new Dictionary<Element, List<(StopToken, string)>>();
        /// <summary>Team members reactions stopped, with the group, in order (a resume calls them back in that order).</summary>
        internal readonly List<(Element member, string group)> StoppedMembers = new List<(Element, string)>();

        private readonly List<Reaction> reactions = new List<Reaction>();
        /// <summary>The model's reactions (what the views list for an element).</summary>
        public IReadOnlyList<Reaction> Reactions => reactions;
        internal void Register(Reaction reaction) { if (!reactions.Contains(reaction)) reactions.Add(reaction); }

        /// <summary><paramref name="sink"/> gets <paramref name="kind"/> of <paramref name="publisher"/> from now on.</summary>
        public void Subscribe(Element publisher, SignalKind kind, ISignalSink sink, SignalDelivery delivery = SignalDelivery.NextEvent)
            => Subscribe(publisher, kind, sink, delivery, viewOnly: false);

        /// <summary>A view-only subscriber (<paramref name="viewOnly"/>) never gets an event of its own: with
        /// <see cref="SignalDelivery.Immediate"/> it runs inside the raising step; with <see cref="SignalDelivery.NextEvent"/>
        /// it runs right after the last next-event subscriber registered before it, inside that subscriber's event (so it sees
        /// the labels that one wrote, as in build order), or inside the step when there is none.</summary>
        internal void Subscribe(Element publisher, SignalKind kind, ISignalSink sink, SignalDelivery delivery, bool viewOnly)
        {
            if (publisher == null) throw new ArgumentNullException(nameof(publisher));
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            if (!channels.TryGetValue((publisher, kind), out var channel))
            {
                channel = new Channel(this, publisher, kind);
                channels[(publisher, kind)] = channel;
            }
            channel.Add(sink, delivery, viewOnly);
            Count++;
        }

        /// <summary>Whether a subscriber would act on <paramref name="kind"/> of <paramref name="publisher"/> now: not a reaction that
        /// is off, nor one that only draws. Null: nothing subscribed here.</summary>
        internal bool? Hears(Element publisher, SignalKind kind)
            => channels.TryGetValue((publisher, kind), out var channel) ? channel.IsHeard : (bool?)null;

        // the view-only subscriptions that need a view (visual cues): hooked only while a view sink is attached
        private readonly List<(Element publisher, SignalKind kind, ISignalSink sink, SignalDelivery delivery)> viewSubscriptions
            = new List<(Element, SignalKind, ISignalSink, SignalDelivery)>();

        /// <summary>The view that draws the visual cues of view-only reactions (<see cref="IVisualCueSink"/>), or null —
        /// headless runs have none. Kept when the model is built again on the same clock (it belongs to the view) until
        /// <see cref="DetachViews"/>.</summary>
        public IVisualCueSink Views { get; private set; }

        /// <summary><paramref name="sink"/> gets <paramref name="kind"/> of <paramref name="publisher"/> while a view is
        /// attached (<see cref="AttachViews"/>), as a view-only subscriber (no event of its own): a reaction whose actions
        /// only draw. Without a view nothing is hooked, so a headless run pays nothing and schedules nothing.</summary>
        public void SubscribeView(Element publisher, SignalKind kind, ISignalSink sink, SignalDelivery delivery = SignalDelivery.NextEvent)
        {
            if (publisher == null) throw new ArgumentNullException(nameof(publisher));
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            viewSubscriptions.Add((publisher, kind, sink, delivery));
            if (Views != null) Subscribe(publisher, kind, sink, delivery, viewOnly: true);
        }

        /// <summary>A view draws the visual cues from now on: the view-only subscriptions are hooked (before or after the
        /// model is built). One view per model; attaching another replaces it.</summary>
        public void AttachViews(IVisualCueSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            bool hooked = Views != null;
            Views = sink;
            if (hooked) return;
            foreach (var (publisher, kind, s, delivery) in viewSubscriptions) Subscribe(publisher, kind, s, delivery, viewOnly: true);
        }

        /// <summary>The view is gone (its teardown): the view-only subscriptions are unhooked and no cue is posted.</summary>
        public void DetachViews()
        {
            if (Views == null) return;
            Views = null;
            foreach (var (publisher, kind, s, _) in viewSubscriptions)
                if (channels.TryGetValue((publisher, kind), out var channel) && channel.Remove(s)) Count--;
        }

        /// <summary>Unhooks every subscription (a model built again on the same clock). The attached view stays: the
        /// view-only reactions of the new model are hooked as they subscribe.</summary>
        // ── messages ─────────────────────────────────────────────────────

        // the listeners of each message name: a sink and the elements it listens for (null = every message of that name)
        private readonly Dictionary<string, List<(ISignalSink sink, HashSet<Element> addressees)>> messageListeners
            = new Dictionary<string, List<(ISignalSink, HashSet<Element>)>>(StringComparer.Ordinal);
        private double messageTime = double.NaN;
        private int messagesNow;

        /// <summary>A message chain stops the run when more than this many messages are sent at one time (a reaction that
        /// answers its own message for ever).</summary>
        public const int MessagesAtOneTime = 100000;

        /// <summary><paramref name="sink"/> hears the message <paramref name="name"/> from now on: sent to nobody in
        /// particular, or to one of <paramref name="addressees"/> (null or empty = every message of that name).</summary>
        public void ListenMessage(string name, ISignalSink sink, IEnumerable<Element> addressees = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("a message needs a name.");
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            HashSet<Element> set = null;
            if (addressees != null) { set = new HashSet<Element>(addressees); if (set.Count == 0) set = null; }
            if (!messageListeners.TryGetValue(name, out var list)) messageListeners[name] = list = new List<(ISignalSink, HashSet<Element>)>(2);
            list.Add((sink, set));
            Count++;
        }

        /// <summary>The message names something listens to.</summary>
        public IEnumerable<string> MessagesHeard => messageListeners.Keys;

        /// <summary>Sends the message <paramref name="name"/> with <paramref name="item"/> and <paramref name="value"/>: to
        /// <paramref name="to"/> (null = to nobody in particular, so every listener hears it), else to the listeners that
        /// listen for one of them. Always delivered as the next event (never inside the sender's step), in the order the
        /// listeners subscribed.</summary>
        public void Send(string name, Element sender, Item item, SimuLean.Expressions.ExprValue value, IReadOnlyCollection<Element> to = null)
        {
            double now = clock.GetSimulationTime();
            if (now != messageTime) { messageTime = now; messagesNow = 0; }
            if (++messagesNow > MessagesAtOneTime)
                throw new InvalidOperationException($"more than {MessagesAtOneTime} messages at t = {now}: the message '{name}' answers itself for ever (a loop of reactions).");
            if (!messageListeners.TryGetValue(name, out var list)) return;
            Element source = to != null && to.Count == 1 ? First(to) : sender;
            var args = new SignalArgs(name, source, item, value, now);
            foreach (var (sink, addressees) in list)
            {
                if (to != null && to.Count > 0 && addressees != null && !Overlaps(addressees, to)) continue;
                Deliver(sink, args);
            }
        }

        private static Element First(IReadOnlyCollection<Element> c) { foreach (var e in c) return e; return null; }
        private static bool Overlaps(HashSet<Element> a, IReadOnlyCollection<Element> b) { foreach (var e in b) if (a.Contains(e)) return true; return false; }

        public void Clear()
        {
            messageListeners.Clear(); messageTime = double.NaN; messagesNow = 0;
            foreach (var c in channels.Values) c.Detach();
            channels.Clear();
            viewSubscriptions.Clear();
            ReactionStops.Clear();
            StoppedMembers.Clear();
            reactions.Clear();
            Count = 0;
        }

        private Delivery Deliver(ISignalSink sink, in SignalArgs args)
        {
            var d = pool.Count > 0 ? pool.Pop() : new Delivery(this);
            d.Sink = sink; d.Args = args;
            clock.ScheduleEvent(d, 0);
            return d;
        }

        private sealed class Delivery : IEvent
        {
            private readonly SignalHub hub;
            public ISignalSink Sink;
            public SignalArgs Args;
            /// <summary>View-only subscribers that run right after <see cref="Sink"/>, in this event (null = none).</summary>
            public List<ISignalSink> Followers;
            public Delivery(SignalHub hub) { this.hub = hub; }

            public void Execute()
            {
                var sink = Sink; var args = Args; var followers = Followers;
                Sink = null; Args = default; Followers = null;
                hub.pool.Push(this);
                sink.OnSignal(args);
                if (followers != null) foreach (var f in followers) f.OnSignal(args);
            }
        }

        /// <summary>The subscribers of one signal of one element, hooked to its event once.</summary>
        private sealed class Channel
        {
            private readonly SignalHub hub;
            private readonly Element element;
            private readonly SignalKind kind;
            private readonly List<(ISignalSink sink, SignalDelivery delivery, bool viewOnly)> subscribers = new List<(ISignalSink, SignalDelivery, bool)>(2);
            private readonly Action<Element, Item> onItem;
            private readonly Action<Element, ElementState, ElementState> onState;
            private readonly Action<Element, StopToken> onStop;
            private readonly Action<Element, SimuLean.WaitTimeout> onTimeout;
            private readonly Action<Element, Item, double> onStarted;
            private readonly Action<Element, Item, int, double> onIndexed;
            private readonly Action<Element, FlowSignal> onFlow;
            private readonly Action<LengthLimitedQueue, int, Item, SignalKind> onSensor;

            public Channel(SignalHub hub, Element element, SignalKind kind)
            {
                this.hub = hub; this.element = element; this.kind = kind;
                switch (kind)
                {
                    // an entry carries the stay the element knows for the item (its own work, read only)
                    case SignalKind.ItemEntered:
                        onItem = (e, i) => RaiseItem(i, element.KnownStay(i));
                        element.ItemEntered += onItem;
                        foreach (var port in element.EntryPorts) port.ItemEntered += onItem;   // a combiner's components enter it too
                        break;
                    case SignalKind.ItemExited: onItem = (e, i) => Raise(i, default, default); element.ItemExited += onItem; break;
                    case SignalKind.ProcessEnded: onItem = (e, i) => Raise(i, default, default); element.ProcessEnded += onItem; break;
                    case SignalKind.ProcessStarted: onStarted = (e, i, d) => RaiseItem(i, d); element.ItemProcessStarted += onStarted; break;
                    case SignalKind.ItemReady: onItem = (e, i) => Raise(i, default, default); element.ItemReady += onItem; break;
                    case SignalKind.ItemBlocked: onItem = (e, i) => Raise(i, default, default); element.ItemBlocked += onItem; break;
                    case SignalKind.Indexed:
                        onIndexed = (e, i, pitch, takt) => Raise(new SignalArgs(kind, element, i, default, default, hub.clock.GetSimulationTime(), takt, pitch));
                        element.ItemIndexed += onIndexed; break;
                    case SignalKind.Loading:
                    case SignalKind.Unloading:
                    {
                        if (!(element is SimuLean.Resources.TaskExecutor member))
                            throw new ArgumentException($"{kind} is a signal of a team's members, not of '{element.Name}'.");
                        onStarted = (e, i, d) => RaiseItem(i, d);
                        if (kind == SignalKind.Loading) member.LoadStarted += onStarted; else member.UnloadStarted += onStarted;
                        break;
                    }
                    case SignalKind.EyeBlocked:
                    case SignalKind.EyeCleared:
                    case SignalKind.EyeJammed:
                    {
                        if (!(element is LengthLimitedQueue lane) || lane.Sensors.Count == 0)
                            throw new ArgumentException($"{kind} is a signal of a lane with photo-eyes (sensors), not of '{element.Name}'.");
                        onSensor = (l, k, i, raised) => { if (raised == kind) Raise(new SignalArgs(kind, element, i, k, hub.clock.GetSimulationTime())); };
                        lane.SensorChanged += onSensor;
                        break;
                    }
                    default: throw new ArgumentException($"{kind} is not a signal of an element.");
                    case SignalKind.StateChanged: onState = (e, from, to) => Raise(null, from, to); element.StateChanged += onState; break;
                    case SignalKind.Stopped: onStop = (e, t) => Raise(null, t.State, t.State); element.Stopped += onStop; break;
                    case SignalKind.Resumed: onStop = (e, t) => Raise(null, t.State, t.State); element.Resumed += onStop; break;
                    case SignalKind.WaitTimedOut: onTimeout = (e, t) => Raise(new SignalArgs(element, t, hub.clock.GetSimulationTime())); element.WaitTimedOut += onTimeout; break;
                    case SignalKind.LevelReached:
                    case SignalKind.Full:
                    case SignalKind.Empty:
                    case SignalKind.RateChanged:
                        if (!element.RaisesFlowSignal(kind)) throw new ArgumentException($"'{element.Name}' does not raise {kind}.");
                        onFlow = (e, f) => { if (f.Kind == kind) Raise(new SignalArgs(element, f, hub.clock.GetSimulationTime())); };
                        element.FlowSignalled += onFlow;
                        break;
                }
            }

            public void Add(ISignalSink sink, SignalDelivery delivery, bool viewOnly) => subscribers.Add((sink, delivery, viewOnly));

            public bool IsHeard => subscribers.Exists(x => !x.viewOnly && !(x.sink is Reaction r && !r.Enabled));

            public bool Remove(ISignalSink sink)
            {
                int i = subscribers.FindIndex(x => x.sink == sink);
                if (i < 0) return false;
                subscribers.RemoveAt(i);
                return true;
            }

            public void Detach()
            {
                switch (kind)
                {
                    case SignalKind.ItemEntered:
                        element.ItemEntered -= onItem;
                        foreach (var port in element.EntryPorts) port.ItemEntered -= onItem;
                        break;
                    case SignalKind.ItemExited: element.ItemExited -= onItem; break;
                    case SignalKind.ProcessEnded: element.ProcessEnded -= onItem; break;
                    case SignalKind.ProcessStarted: element.ItemProcessStarted -= onStarted; break;
                    case SignalKind.ItemReady: element.ItemReady -= onItem; break;
                    case SignalKind.ItemBlocked: element.ItemBlocked -= onItem; break;
                    case SignalKind.Indexed: element.ItemIndexed -= onIndexed; break;
                    case SignalKind.Loading: ((SimuLean.Resources.TaskExecutor)element).LoadStarted -= onStarted; break;
                    case SignalKind.Unloading: ((SimuLean.Resources.TaskExecutor)element).UnloadStarted -= onStarted; break;
                    case SignalKind.StateChanged: element.StateChanged -= onState; break;
                    case SignalKind.Stopped: element.Stopped -= onStop; break;
                    case SignalKind.Resumed: element.Resumed -= onStop; break;
                    case SignalKind.WaitTimedOut: element.WaitTimedOut -= onTimeout; break;
                    case SignalKind.LevelReached:
                    case SignalKind.Full:
                    case SignalKind.Empty:
                    case SignalKind.RateChanged: element.FlowSignalled -= onFlow; break;
                    case SignalKind.EyeBlocked:
                    case SignalKind.EyeCleared:
                    case SignalKind.EyeJammed: ((LengthLimitedQueue)element).SensorChanged -= onSensor; break;
                }
            }

            private void Raise(Item item, ElementState from, ElementState to)
                => Raise(new SignalArgs(kind, element, item, from, to, hub.clock.GetSimulationTime()));

            private void RaiseItem(Item item, double stay)
                => Raise(new SignalArgs(kind, element, item, default, default, hub.clock.GetSimulationTime(), stay));

            private void Raise(in SignalArgs args)
            {
                // In the order the subscribers registered (the reactions' build order): the immediate ones now, the
                // next-event ones as zero-delay events, which the clock runs in the order they were scheduled. A view-only
                // next-event subscriber rides the last next-event delivery before it (no event of its own), else runs now.
                Delivery last = null;
                for (int i = 0; i < subscribers.Count; i++)
                {
                    var (sink, delivery, viewOnly) = subscribers[i];
                    if (delivery == SignalDelivery.Immediate) sink.OnSignal(args);
                    else if (!viewOnly) last = hub.Deliver(sink, args);
                    else if (last != null) (last.Followers ?? (last.Followers = new List<ISignalSink>(1))).Add(sink);
                    else sink.OnSignal(args);
                }
            }
        }
    }
}
