using System;
using System.Collections.Generic;
using SimuLean.Expressions;
using SimuLean.Signals;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Builds a <see cref="Reaction"/> from a <see cref="ReactionConfig"/> once the elements exist, and
    /// subscribes it to its sources. A malformed reaction fails the build naming it and the field: an unknown element,
    /// team, signal, action or list, an expression that does not parse, an item label on a signal without an item, a time
    /// signal with elements or without its time.
    /// </summary>
    public static class ReactionBuilder
    {
        public static Reaction Build(ReactionConfig cfg, IReadOnlyDictionary<string, Element> elements, SimClock clock,
                                     IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams = null)
        {
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));
            string name = string.IsNullOrWhiteSpace(cfg.Id) ? "Reaction" : cfg.Id;
            string Where(string what) => $"Reaction '{name}': {what}";

            var rs = cfg.Settings ?? new ReactionSettings();   // an unknown key or option failed when it was written
            var signal = rs.Signal;
            var reaction = new Reaction(name, signal, clock) { Enabled = rs.ReactionEnabled, Delivery = rs.Timing };
            if (!string.IsNullOrWhiteSpace(rs.State)) reaction.State = ElementState.Of(rs.State.Trim());
            if (!string.IsNullOrWhiteSpace(rs.Sensor))
            {
                if (!SignalKinds.IsEye(signal))
                    throw new FormatException(Where($"a sensor filters the photo-eye signals (EyeBlocked, EyeCleared, EyeJammed), not {signal}."));
                reaction.Sensor = rs.Sensor.Trim();
            }
            string condition = rs.Condition;
            bool timeSignal = SignalKinds.IsTime(signal);
            var context = SignalKinds.HasItem(signal) ? ExpressionContext.ReactionItem
                        : timeSignal ? ExpressionContext.ReactionTime : ExpressionContext.ReactionElement;
            var expressions = new List<Expression>();
            Expression Parse(string text, string at, bool asCondition = false)
            {
                try
                {
                    var parsed = asCondition ? Expression.ParseCondition(text, context, "reaction:" + name, at) : Expression.Parse(text, context, "reaction:" + name, at);
                    expressions.Add(parsed);
                    return parsed;
                }
                catch (FormatException e) { throw new FormatException($"{at}: {e.Message}", e); }
            }
            if (!string.IsNullOrWhiteSpace(condition)) reaction.Condition = Parse(condition, Where("condition"), asCondition: true);
            if (signal == SignalKind.Every)
            {
                reaction.Period = rs.Period ?? 0.0;
                if (!(reaction.Period > 0) || double.IsInfinity(reaction.Period))
                    throw new FormatException(Where($"the period {reaction.Period} must be > 0."));
                double first = rs.FirstTime ?? double.NaN;
                if (!double.IsNaN(first) && first < 0) throw new FormatException(Where($"the first time {first} must be ≥ 0."));
                reaction.First = first;
            }
            if (signal == SignalKind.AtTime)
            {
                reaction.At = rs.AtTime ?? double.NaN;
                if (double.IsNaN(reaction.At) || reaction.At < 0) throw new FormatException(Where("give the time (at ≥ 0)."));
            }
            if (signal == SignalKind.AtTimes)
            {
                var times = rs.AtTimes ?? new double[0];
                if (times.Length == 0) throw new FormatException(Where("give the times (atTimes: one or more, each ≥ 0)."));
                foreach (double t in times)
                    if (double.IsNaN(t) || double.IsInfinity(t) || t < 0)
                        throw new FormatException(Where($"the time {t.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} must be ≥ 0."));
                reaction.Times = times;
            }

            bool itemSignal = SignalKinds.HasItem(signal);
            int n = 0;
            foreach (var s in rs.Actions ?? new List<ReactionActionSettings>())
            {
                n++;
                if (s == null) continue;
                string at = Where($"action {n}");
                var a = new ReactionAction { Kind = s.Kind, Index = n - 1 };
                string target = s.Target;
                a.Name = s.Name?.Trim();
                // the value: a plain number, else an expression's text
                string text = s.Value?.Trim();
                a.Value = string.IsNullOrEmpty(text) ? new ReactionValue(double.NaN)
                        : double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number)
                          ? new ReactionValue(number) : new ReactionValue(Parse(text, at));
                if (!string.IsNullOrWhiteSpace(s.OnlyIf)) a.Condition = Parse(s.OnlyIf, at + " (only if)", asCondition: true);
                a.Group = s.Group?.Trim() ?? "";
                if ((a.Kind == ReactionActionKind.Stop || a.Kind == ReactionActionKind.Resume) && a.Group.StartsWith(HoldGroup, StringComparison.Ordinal))
                    throw new FormatException($"{at}: the group '{a.Group}' is reserved for holds (Hold / Release Hold).");
                if ((a.Kind == ReactionActionKind.Release || a.Kind == ReactionActionKind.SetRate) && a.Value.Expression?.ConstantWord is string word)
                    throw new FormatException($"{at}: {Reaction.TextValue(a.Kind, word)}");
                switch (a.Kind)
                {
                    case ReactionActionKind.SetItemLabel:
                        if (!itemSignal) throw new FormatException($"{at}: an item label needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut, Loading, Unloading), not {signal}.");
                        Require(a, at, value: true);
                        if (a.Value.Expression != null && !string.IsNullOrEmpty(a.Name)) a.Value.Expression.WritesLabel = a.Name;   // the build check of computed names
                        break;
                    case ReactionActionKind.SetElementProperty:
                        a.Target = Resolve(target, elements, at);
                        Require(a, at, value: true);
                        break;
                    case ReactionActionKind.Stop:
                        a.Team = Team(s.Team, teams, at);
                        a.Count = Count(s.Count ?? 0, at);
                        a.Target = a.Team == null ? Resolve(target, elements, at) : null;
                        if (a.Team == null && a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the element or team to stop (a time signal has no element of its own).");
                        if (!string.IsNullOrWhiteSpace(s.State)) a.State = ElementState.Of(s.State.Trim());
                        a.Mode = s.Mode;
                        a.Duration = s.Duration ?? 0.0;
                        if (a.Duration < 0 || double.IsNaN(a.Duration)) throw new FormatException($"{at}: duration {a.Duration} must be ≥ 0.");
                        break;
                    case ReactionActionKind.Resume:
                        a.Team = Team(s.Team, teams, at);
                        a.Count = Count(s.Count ?? 0, at);
                        a.Target = a.Team == null ? Resolve(target, elements, at) : null;
                        if (a.Team == null && a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the element or team to resume (a time signal has no element of its own).");
                        break;
                    case ReactionActionKind.Release:
                    {
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the Queue or Stacker to release (a time signal has no element of its own).");
                        if (a.Target != null && !(a.Target is ItemsQueue q && q.Gated) && !(a.Target is Stacker))
                            throw new FormatException($"{at}: a release acts on a Queue released on command or a Stacker, not on '{a.Target.Name}'.");
                        // the Stackers it closes stacks of: the target, else the sources that are Stackers (the signalling one;
                        // a message's is its sender, not known here)
                        var stackers = new List<Stacker>();
                        if (a.Target is Stacker ts) stackers.Add(ts);
                        else if (a.Target == null && signal != SignalKind.Message)
                        {
                            int others = 0;
                            foreach (string id in cfg.Sources)
                            {
                                var e = Quiet(id, elements);   // an unknown source fails later, naming it
                                if (e is Stacker ss) stackers.Add(ss); else if (e != null) others++;
                            }
                            // one meaning of the value: a stack position or a number of items, never both
                            if (stackers.Count > 0 && others > 0)
                                throw new FormatException($"{at}: a release without a target listens to Stackers only or to Queues only (give the target).");
                        }
                        string shown = a.Value.Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                        if (a.Value.IsSet && a.Value.Expression == null && (a.Value.Number < 0 || a.Value.Number != Math.Floor(a.Value.Number)))
                            throw new FormatException(stackers.Count > 0
                                ? $"{at}: the stack position to release ({shown}) must be a whole number ≥ 0 (empty = every open stack)."
                                : $"{at}: the number of items to release ({shown}) must be a whole number ≥ 0.");
                        foreach (var st in stackers)
                            if (a.Value.IsSet && a.Value.Expression == null && a.Value.Number >= st.PositionCount)
                                throw new FormatException($"{at}: the Stacker '{st.Name}' has positions 0 to {st.PositionCount - 1}, not {shown}.");
                        // inside another step a stacker could be sending a stack already: it would go out twice
                        if (stackers.Count > 0 && rs.Timing == SignalDelivery.Immediate)
                            throw new FormatException($"{at}: a release of a Stacker runs as the next event (timing NextEvent), never inside another step.");
                        break;
                    }
                    case ReactionActionKind.Retry:
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the element to offer again (a time signal has no element of its own).");
                        break;
                    case ReactionActionKind.SetItemLook:
                    {
                        if (!itemSignal) throw new FormatException($"{at}: an item look needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut, Loading, Unloading), not {signal}.");
                        LookColor? color = null;
                        if (!string.IsNullOrWhiteSpace(s.Color))
                        {
                            if (!LookColor.TryParse(s.Color, out var c, out string error)) throw new FormatException($"{at}: {error}.");
                            color = c;
                        }
                        double scale = s.Scale ?? double.NaN;
                        if (!double.IsNaN(scale) && (!(scale > 0) || double.IsInfinity(scale)))
                            throw new FormatException($"{at}: the scale {scale} must be > 0.");
                        ItemFill fill = null;
                        if (!string.IsNullOrWhiteSpace(s.FillLabel))
                        {
                            double cap = s.FillCapacity ?? double.NaN;
                            if (!double.IsNaN(cap) && (!(cap > 0) || double.IsInfinity(cap)))
                                throw new FormatException($"{at}: the fill capacity {cap} must be > 0 (absent = the item's capacity label).");
                            string fl = s.FillLabel.Trim();
                            if (fl == "*") throw new FormatException($"{at}: give the fill label, or a prefix before the * (stock_*).");
                            fill = new ItemFill(fl, cap);
                        }
                        else if (s.FillCapacity != null)
                            throw new FormatException($"{at}: a fill capacity needs the fill label (fillLabel: a label, or a prefix ending in *: stock_*).");
                        if (color == null && double.IsNaN(scale) && fill == null && !a.Value.IsSet)
                            throw new FormatException($"{at}: give the colour, the scale, the fill label or the look variant (value: 'Primer', item.colour) of the item.");
                        a.Look = color == null && double.IsNaN(scale) && fill == null ? null : new ItemLook(color, scale, fill: fill);
                        break;
                    }
                    case ReactionActionKind.SetItemModel:
                        if (!itemSignal) throw new FormatException($"{at}: an item model needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut, Loading, Unloading), not {signal}.");
                        if (string.IsNullOrWhiteSpace(s.Model)) throw new FormatException($"{at}: give the model (a library model by name, as simulean_place_model names it).");
                        if (s.ModelMode == ItemModelMode.AddInside)
                        {
                            double inside = s.Scale ?? double.NaN;
                            if (!double.IsNaN(inside) && (!(inside > 0) || double.IsInfinity(inside)))
                                throw new FormatException($"{at}: the scale {inside} must be > 0 (absent = fitted to the item's inside).");
                            a.Look = new ItemLook(null, contents: new[] { new ItemContentModel(s.Model, inside) });
                        }
                        else a.Look = new ItemLook(null, double.NaN, null, s.Model, s.KeepScale == true);
                        break;
                    case ReactionActionKind.SendMessage:
                    {
                        a.Message = s.Message?.Trim();
                        if (string.IsNullOrEmpty(a.Message)) throw new FormatException($"{at}: give the message's name.");
                        var to = new List<Element>();
                        var toElement = Resolve(target, elements, at);
                        if (toElement != null) to.Add(toElement);
                        var toTeam = Team(s.Team, teams, at);
                        if (toTeam != null) to.AddRange(toTeam.Members);
                        a.To = to.Count > 0 ? to : null;
                        break;
                    }
                    case ReactionActionKind.WaitForSignal:
                    {
                        if (s.WaitSignal == null) throw new FormatException($"{at}: give the signal to wait for (waitSignal: Loading, ItemEntered, Message…).");
                        a.WaitSignal = s.WaitSignal.Value;
                        if (SignalKinds.IsTime(a.WaitSignal) || a.WaitSignal == SignalKind.WaitTimedOut)
                            throw new FormatException($"{at}: a wait waits for an element's, a team member's or a message's signal, not {a.WaitSignal}.");
                        a.Duration = s.Duration ?? 0.0;
                        if (a.Duration < 0 || double.IsNaN(a.Duration)) throw new FormatException($"{at}: the timeout {a.Duration} must be ≥ 0 (0 = none).");
                        if (!string.IsNullOrWhiteSpace(s.Until))
                        {
                            try { a.Until = Expression.ParseCondition(s.Until, ExpressionContext.ReactionWait, "reaction:" + name, at + " (until)"); }
                            catch (FormatException e) { throw new FormatException($"{at} (until): {e.Message}", e); }
                        }
                        var waitTeam = Team(s.Team, teams, at);
                        var waitElement = Resolve(target, elements, at);
                        var waiter = reaction.WaiterOf(a);
                        if (a.WaitSignal == SignalKind.Message)
                        {
                            a.Message = s.Message?.Trim();
                            if (string.IsNullOrEmpty(a.Message)) throw new FormatException($"{at}: give the message to wait for (message).");
                            var addressees = new List<Element>();
                            if (waitElement != null) addressees.Add(waitElement);
                            if (waitTeam != null) addressees.AddRange(waitTeam.Members);
                            clock.Context.Signals.ListenMessage(a.Message, waiter, addressees);
                            break;
                        }
                        var waitSources = new List<Element>();
                        if (waitElement != null) waitSources.Add(waitElement);
                        if (waitTeam != null) waitSources.AddRange(waitTeam.Members);
                        if (waitSources.Count == 0) throw new FormatException($"{at}: give the element (target) or the team whose {a.WaitSignal} it waits for.");
                        if (SignalKinds.IsMemberOnly(a.WaitSignal) && waitElement != null)
                            throw new FormatException($"{at}: {a.WaitSignal} is a signal of a team's members: give the team, not an element.");
                        if (waitTeam != null && !SignalKinds.IsMemberSignal(a.WaitSignal))
                            throw new FormatException($"{at}: a team's members signal Loading, Unloading, StateChanged, Stopped and Resumed, not {a.WaitSignal}.");
                        foreach (var e in waitSources)
                            if (SignalKinds.IsFlow(a.WaitSignal) && !e.RaisesFlowSignal(a.WaitSignal))
                                throw new FormatException($"{at}: '{e.Name}' does not raise {a.WaitSignal}.");
                            else if (a.WaitSignal == SignalKind.ItemReady && NeverReady(e) is string raises) throw new FormatException($"{at}: {raises}");
                        foreach (var e in waitSources) clock.Context.Signals.Subscribe(e, a.WaitSignal, waiter, SignalDelivery.NextEvent);
                        break;
                    }
                    case ReactionActionKind.Hold:
                    case ReactionActionKind.ReleaseHold:
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the element to {(a.Kind == ReactionActionKind.Hold ? "hold" : "release")} (a time signal has no element of its own).");
                        // a hold is a stop of its own group (a Resume of the default group never ends it), until its release
                        a.Group = HoldGroup + (string.IsNullOrEmpty(a.Group) ? "" : a.Group);
                        a.State = ElementState.Of(string.IsNullOrWhiteSpace(s.State) ? "HELD" : s.State.Trim());
                        a.Mode = StopMode.Immediate;
                        a.Duration = 0;
                        break;
                    case ReactionActionKind.SetRate:
                    case ReactionActionKind.SetFractions:
                    case ReactionActionKind.Bypass:
                    {
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the flow element to control (a time signal has no element of its own).");
                        if (a.Kind == ReactionActionKind.SetRate)
                        {
                            if (!a.Value.IsSet) throw new FormatException($"{at}: give the rate (value: a number ≥ 0 or an expression).");
                            if (a.Value.Expression == null && (!(a.Value.Number >= 0) || double.IsInfinity(a.Value.Number)))
                                throw new FormatException($"{at}: the rate {a.Value.Number} must be ≥ 0.");
                        }
                        if (a.Kind == ReactionActionKind.SetFractions)
                        {
                            a.Fractions = s.Fractions;
                            if (a.Fractions == null || a.Fractions.Length == 0)
                                throw new FormatException($"{at}: give the fractions (fractions: one per output of the split).");
                            if (Array.Exists(a.Fractions, f => f < 0 || double.IsNaN(f) || double.IsInfinity(f)) || Array.TrueForAll(a.Fractions, f => f <= 0))
                                throw new FormatException($"{at}: the fractions must be ≥ 0 and not all 0.");
                        }
                        // the element it acts on: the target, else every source (a message's sender is checked when it runs)
                        var controlled = new List<Element>();
                        if (a.Target != null) controlled.Add(a.Target);
                        else if (signal != SignalKind.Message) foreach (string id in cfg.Sources) { var e = Quiet(id, elements); if (e != null) controlled.Add(e); }
                        foreach (var e in controlled)
                        {
                            string why = e is IFlowControl fc ? fc.Refuses(a.Kind, a.Fractions?.Length ?? 0) : "it is not a flow element";
                            if (why != null) throw new FormatException($"{at}: {a.Kind} cannot act on '{e.Name}': {why}.");
                        }
                        break;
                    }
                    case ReactionActionKind.PushToList:
                        if (string.IsNullOrEmpty(a.Name)) throw new FormatException($"{at}: choose the list.");
                        if (clock.Context.GetList(a.Name) == null)
                            throw new FormatException($"{at}: no list '{a.Name}' in the model.");
                        if (!a.Value.IsSet) throw new FormatException($"{at}: give the value to push.");
                        break;
                    default:
                        if (ReactionActionKinds.IsVisual(a.Kind)) a.Visual = Visual(s, a.Kind, signal, n, at, text => Parse(text, at + " (place)"));
                        break;
                }
                reaction.Actions.Add(a);
            }
            Unmixed(reaction, Where);

            var sourceTeam = string.IsNullOrWhiteSpace(rs.SourceTeam) ? null : Team(rs.SourceTeam.Trim(), teams, Where("source team"));
            if (signal == SignalKind.Message)
            {
                // a message: heard from anyone, for the sources / the team's members (none = every message of that name)
                string message = rs.Message?.Trim();
                if (string.IsNullOrEmpty(message)) throw new FormatException(Where("give the message it listens to (message)."));
                if (rs.Timing == SignalDelivery.Immediate)
                    throw new FormatException(Where("a message is always heard as the next event: set the timing to NextEvent."));
                var addressees = new List<Element>();
                foreach (string id in cfg.Sources) addressees.Add(Resolve(id, elements, Where("source")) ?? throw new FormatException(Where("a source is empty.")));
                if (sourceTeam != null) addressees.AddRange(sourceTeam.Members);
                reaction.Message = message;
                clock.Context.Signals.Register(reaction);
                clock.Context.Signals.ListenMessage(message, reaction, addressees);
                return reaction;
            }
            if (timeSignal)
            {
                if (cfg.Sources.Count > 0 || sourceTeam != null)
                    throw new FormatException(Where($"a time signal ({signal}) listens to no element; read elements by name in the expressions (content('X'))."));
                return reaction;
            }
            if (sourceTeam != null)
            {
                // a team's members load, unload, change state and stop; items enter and leave elements, never a member
                if (!SignalKinds.IsMemberSignal(signal))
                    throw new FormatException(Where($"a team's members signal Loading, Unloading, StateChanged, Stopped and Resumed, not {signal}."));
                // a member has no element view of its own: its parts are animated, the item is drawn by the member's view
                foreach (var a in reaction.Actions)
                    if (ReactionActionKinds.NeedsItem(a.Kind))
                        throw new FormatException(Where($"action {a.Index + 1} ({a.Kind}) moves the item on an element's model; on a team's " +
                                                        "members use Animate Part, Show / Hide Part or Effect (the member's view carries the item)."));
                foreach (var member in sourceTeam.Members) reaction.Listen(member);
            }
            if (SignalKinds.IsEye(signal))
            {
                if (sourceTeam != null) throw new FormatException(Where($"{signal} is a signal of a lane's photo-eyes, not of a team's members."));
                foreach (string id in cfg.Sources)
                {
                    var e = Resolve(id, elements, Where("source"));
                    if (e == null) continue;
                    if (!(e is LengthLimitedQueue lane) || lane.Sensors.Count == 0)
                        throw new FormatException(Where($"{signal} is a signal of a lane's photo-eyes; '{e.Name}' has none (sensors)."));
                    if (reaction.Sensor != null && lane.SensorIndex(reaction.Sensor) < 0)
                        throw new FormatException(Where($"lane '{e.Name}' has no sensor '{reaction.Sensor}' (its sensors: " +
                                                        string.Join(", ", System.Linq.Enumerable.Select(lane.Sensors, x => x.Name)) + ")."));
                }
            }
            if (SignalKinds.IsMemberOnly(signal) && cfg.Sources.Count > 0)
                throw new FormatException(Where($"{signal} is a signal of a team's members: give the team (sourceTeam), not elements."));
            // an entry's stay is known only where the element knows it (a Queue holds an item for as long as it must)
            if (signal == SignalKind.ItemEntered && reaction.Actions.Exists(a => a.Visual?.DurationMode == VisualDuration.Fraction))
                foreach (string id in cfg.Sources)
                {
                    var e = Resolve(id, elements, Where("source"));
                    if (e != null && !e.KnowsStay)
                        throw new FormatException(Where($"a visual action timed as a fraction of the stay listens to '{e.Name}', which does not know " +
                                                        "its items' stay at their entry (a Delay, a Multi-Server, a single-job station and a Paced Line do): " +
                                                        "give seconds, a speed or the rest."));
                }
            foreach (string id in cfg.Sources)
            {
                var source = Resolve(id, elements, Where("source")) ?? throw new FormatException(Where("a source is empty."));
                // a flow signal comes only from an element that carries material and raises it
                if (SignalKinds.IsFlow(signal) && !source.RaisesFlowSignal(signal))
                    throw new FormatException(Where($"'{source.Name}' does not raise {signal} (a tank raises LevelReached, Full and Empty; a flow element RateChanged)."));
                if (signal == SignalKind.ItemReady && NeverReady(source) is string raises) throw new FormatException(Where(raises));
                reaction.Listen(source);
            }
            if (reaction.Sources.Count == 0)
                throw new FormatException(Where(sourceTeam != null ? $"the team '{sourceTeam.Name}' has no members to listen to." : "no element to listen to."));
            if (signal == SignalKind.LevelReached) WarnUnknownThresholds(reaction, expressions, clock);
            if (signal == SignalKind.ItemEntered) WarnLateLabels(reaction, clock);
            return reaction;
        }

        // Only a Delay says that an item is ready: listening for it to another element never acts, in silence. Null: it raises it
        // (or it may: an element made outside the engine).
        private static string NeverReady(Element e)
        {
            if (e is Delay || e.GetType().Assembly != typeof(Element).Assembly) return null;
            string raises = e is MultiServer || e is SingleJobStation || e is Combiner || e is AssemblyStation ? "ProcessEnded when its work on an item is over, and ItemExited when the item leaves"
                : e is LengthLimitedQueue lane ? "ItemEntered when an item gets on, ItemExited when it leaves at the end" + (lane.Sensors.Count > 0 ? ", and EyeBlocked and EyeCleared at its photo-eyes" : "")
                : "ItemEntered and ItemExited";
            return $"'{e.Name}' does not raise ItemReady, which only a Delay does. It raises {raises}.";
        }

        // An item that enters a lane waits as it travels: an answer that comes after the lane's end is written on an item that is
        // gone, whatever the lane was to decide by it.
        private static void WarnLateLabels(Reaction reaction, SimClock clock)
        {
            int wait = reaction.Actions.FindIndex(a => a.Kind == ReactionActionKind.WaitForSignal && a.Duration > 0);
            if (wait < 0 || !reaction.Actions.Exists(a => a.Kind == ReactionActionKind.SetItemLabel && a.Index > wait)) return;
            string N(double x) => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            double limit = reaction.Actions[wait].Duration;
            foreach (var source in reaction.Sources)
            {
                if (!(source is LengthLimitedQueue lane) || !(lane.Speed > 0)) continue;
                double shortest = double.MaxValue;
                foreach (double length in lane.LaneLengths) shortest = Math.Min(shortest, length);
                double travel = shortest / lane.Speed;
                if (limit > travel * (1 + 1e-9))
                    clock.Context.Warn($"[SimuLean] Reaction '{reaction.Name}': it waits up to {N(limit)} for each item on '{lane.Name}', which an item crosses in {N(travel)}: " +
                                       "an answer that comes later is written on an item that has left. Give a limit no longer than that, or a longer lane.");
            }
        }

        // A threshold's name that none of the sources has compares equal to nothing: the reaction would never act, in silence.
        private static void WarnUnknownThresholds(Reaction reaction, List<Expression> expressions, SimClock clock)
        {
            var names = new List<string>();
            foreach (var source in reaction.Sources)
                foreach (string t in source.LevelThresholdNames) if (!names.Contains(t)) names.Add(t);
            var said = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in expressions)
                foreach (string t in e.TextsComparedWith("signal", "threshold"))
                    if (!names.Contains(t) && said.Add(t))
                        clock.Context.Warn($"[SimuLean] Reaction '{reaction.Name}': '{e.Text}' compares signal.threshold with '{t}', which no tank it listens to " +
                                           $"has (thresholds: {string.Join(", ", names)}).");
        }

        /// <summary>The stop group of the holds (followed by the action's own group): a Stop / Resume cannot name it, so
        /// a Resume never ends a hold.</summary>
        public const string HoldGroup = "~hold:";

        /// <summary>The messages sent that nothing listens to, and those listened to that nothing sends (a misspelt name,
        /// usually): one warning each.</summary>
        public static IEnumerable<string> MessageWarnings(IEnumerable<ReactionConfig> reactions)
        {
            var sent = new Dictionary<string, string>(StringComparer.Ordinal);
            var heard = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var r in reactions ?? new List<ReactionConfig>())
            {
                var rs = r?.Settings;
                if (rs == null) continue;
                if (rs.Signal == SignalKind.Message && !string.IsNullOrWhiteSpace(rs.Message)) heard[rs.Message.Trim()] = r.Id;
                foreach (var a in rs.Actions ?? new List<ReactionActionSettings>())
                {
                    if (a == null || string.IsNullOrWhiteSpace(a.Message)) continue;
                    if (a.Kind == ReactionActionKind.SendMessage && !sent.ContainsKey(a.Message.Trim())) sent[a.Message.Trim()] = r.Id;
                    if (a.Kind == ReactionActionKind.WaitForSignal && a.WaitSignal == SignalKind.Message) heard[a.Message.Trim()] = r.Id;
                }
            }
            foreach (var kv in sent)
                if (!heard.ContainsKey(kv.Key)) yield return $"Reaction '{kv.Value}' sends the message '{kv.Key}', which no reaction listens to or waits for.";
            foreach (var kv in heard)
                if (!sent.ContainsKey(kv.Key)) yield return $"Reaction '{kv.Value}' listens to the message '{kv.Key}', which no reaction sends.";
        }

        /// <summary>A reaction is view-only (every action changes only what is drawn) or a model reaction, never both: a
        /// view-only one is delivered inside the raising step and is absent headless, so its results are provably the same.</summary>
        private static void Unmixed(Reaction reaction, Func<string, string> where)
        {
            var view = new List<string>(); var model = new List<string>();
            for (int i = 0; i < reaction.Actions.Count; i++)
                (ReactionActionKinds.IsViewOnly(reaction.Actions[i].Kind) ? view : model).Add($"{i + 1} ({reaction.Actions[i].Kind})");
            if (view.Count > 0 && model.Count > 0)
                throw new FormatException(where($"actions {string.Join(", ", view)} only change what is drawn and actions {string.Join(", ", model)} " +
                                                "change the model: a reaction is either view only or a model reaction. Split it into two reactions on the same signal."));
        }

        /// <summary>A visual action's data, validated: what it needs for its kind, its duration for the signal.</summary>
        private static VisualAction Visual(ReactionActionSettings s, ReactionActionKind kind, SignalKind signal, int n, string at, Func<string, Expression> parse)
        {
            bool timeSignal = SignalKinds.IsTime(signal);
            if (timeSignal)
                throw new FormatException($"{at}: a visual action ({kind}) listens to an element's signal: a clock signal would schedule events for the picture.");
            if (ReactionActionKinds.NeedsItem(kind) && !SignalKinds.HasItem(signal))
                throw new FormatException($"{at}: {kind} acts on the signal's item and needs an item signal (ItemEntered, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, ItemExited, Loading, Unloading), not {signal}.");
            var v = new VisualAction
            {
                Place = s.Place?.Trim(), Via = s.Via?.Trim(), Part = s.Part?.Trim(), Effect = s.Effect?.Trim(),
                Motion = s.Motion, Amount = s.Amount ?? double.NaN, Axis = s.Axis, Ease = s.Ease,
                ReturnAfter = s.ReturnAfter == true, WithPrevious = s.WithPrevious == true,
                DurationMode = s.DurationMode, Duration = s.Duration ?? double.NaN,
            };
            if (string.IsNullOrEmpty(v.Place)) v.Place = null;
            if (string.IsNullOrEmpty(v.Via)) v.Via = null;
            if (string.IsNullOrEmpty(v.Part)) v.Part = null;
            if (string.IsNullOrEmpty(v.Effect)) v.Effect = null;
            if (v.Place != null && VisualAction.IsPlaceExpression(v.Place)) v.PlaceExpression = parse(v.Place);
            if (double.IsInfinity(v.Amount)) throw new FormatException($"{at}: the amount must be a finite number.");
            if (v.WithPrevious && n == 1) throw new FormatException($"{at}: 'with previous' on the first action: there is no action before it.");

            switch (kind)
            {
                case ReactionActionKind.MoveItem:
                    if (v.Place == null) throw new FormatException($"{at}: give the place to move the item to (a socket of the element's model, Exit, MySlot, Next.Take).");
                    if (v.Motion != VisualMotion.Auto && v.Motion != VisualMotion.Square)
                        throw new FormatException($"{at}: an item moves straight (Auto, or along a via) or Square to the element's axes, not {v.Motion}.");
                    if (v.Motion == VisualMotion.Square && v.Via != null)
                        throw new FormatException($"{at}: a Square move makes its own corner: give it no via.");
                    break;
                case ReactionActionKind.TurnItem:
                    if (v.Motion == VisualMotion.Auto) v.Motion = v.Place != null ? VisualMotion.ToPlace : !double.IsNaN(v.Amount) ? VisualMotion.Rotate : VisualMotion.Flow;
                    if (v.Motion == VisualMotion.Translate || v.Motion == VisualMotion.Square) throw new FormatException($"{at}: an item turns (Rotate, ToPlace, Flow); move it with Move Item.");
                    if (v.Motion == VisualMotion.ToPlace && v.Place == null) throw new FormatException($"{at}: give the place whose heading the item takes.");
                    if (v.Motion == VisualMotion.Rotate && double.IsNaN(v.Amount)) throw new FormatException($"{at}: give the angle (amount, degrees).");
                    break;
                case ReactionActionKind.AnimatePart:
                    if (v.Part == null) throw new FormatException($"{at}: give the part (a named node of the element's model).");
                    if (v.Motion == VisualMotion.Auto) v.Motion = v.Place != null ? VisualMotion.ToPlace : VisualMotion.Rotate;
                    if (v.Motion == VisualMotion.Flow) throw new FormatException($"{at}: a part rotates, translates or goes to a place (Flow turns an item).");
                    if (v.Motion == VisualMotion.Square) throw new FormatException($"{at}: a part rotates, translates or goes to a place (Square moves an item).");
                    if (v.Motion == VisualMotion.ToPlace && v.Place == null) throw new FormatException($"{at}: give the place the part goes to.");
                    // a translation to a place (no amount) moves along the axis only, until the part's carry point is level with
                    // the place; the place Rest is the part's rest pose, whatever the motion
                    if (v.Place == VisualAction.RestPlace && !double.IsNaN(v.Amount))
                        throw new FormatException($"{at}: the place Rest is the part's rest pose (a reserved name): it takes no amount.");
                    if (v.Motion == VisualMotion.Rotate && double.IsNaN(v.Amount) && v.Place != VisualAction.RestPlace)
                        throw new FormatException($"{at}: give the amount (degrees).");
                    if (v.Motion == VisualMotion.Translate && double.IsNaN(v.Amount) && v.Place == null)
                        throw new FormatException($"{at}: give the amount (metres), or the place to translate to along the axis.");
                    break;
                case ReactionActionKind.AttachItem:
                case ReactionActionKind.ShowPart:
                case ReactionActionKind.HidePart:
                    if (v.Part == null) throw new FormatException($"{at}: give the part (a named node of the element's model).");
                    break;
                case ReactionActionKind.Effect:
                    if (v.Effect == null) throw new FormatException($"{at}: give the effect (its name).");
                    break;
            }

            // the duration: instantaneous actions (attach, detach, show, hide) take none
            bool instant = kind == ReactionActionKind.AttachItem || kind == ReactionActionKind.DetachItem
                           || kind == ReactionActionKind.ShowPart || kind == ReactionActionKind.HidePart;
            if (instant)
            {
                v.DurationMode = VisualDuration.Seconds; v.Duration = 0;
                return v;
            }
            double d = v.Duration;
            switch (v.DurationMode)
            {
                case VisualDuration.Seconds:
                    if (double.IsNaN(d)) throw new FormatException($"{at}: give the duration (seconds of model time), or another duration mode (Fraction, Speed, Rest).");
                    if (d < 0 || double.IsInfinity(d)) throw new FormatException($"{at}: the duration {d} must be ≥ 0 seconds.");
                    break;
                case VisualDuration.Fraction:
                    if (!SignalKinds.HasStay(signal))
                        throw new FormatException($"{at}: a fraction of the stay needs a signal that knows it (ItemEntered, ProcessStarted, Indexed, Loading, Unloading), not {signal}: give seconds, a speed or the rest.");
                    if (!(d > 0 && d <= 1)) throw new FormatException($"{at}: the fraction of the stay {d} must be in (0, 1].");
                    break;
                case VisualDuration.Speed:
                    if (!(d > 0) || double.IsInfinity(d)) throw new FormatException($"{at}: the speed {d} must be > 0 (m/s, or degrees/s for a turn).");
                    if (kind == ReactionActionKind.Effect) throw new FormatException($"{at}: an effect lasts seconds, a fraction of the stay or the rest, not a speed.");
                    break;
                case VisualDuration.Rest:
                    v.Duration = double.NaN;
                    break;
            }
            return v;
        }

        /// <summary>A team by id, else by name; null for no reference.</summary>
        private static SimuLean.Resources.ResourceDispatcher Team(string reference, IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams, string at)
        {
            if (string.IsNullOrWhiteSpace(reference)) return null;
            if (teams != null)
            {
                if (teams.TryGetValue(reference, out var byId)) return byId;
                foreach (var t in teams.Values) if (t.Name == reference) return t;
            }
            throw new FormatException($"{at}: no resource team '{reference}' in the model.");
        }

        private static int Count(int value, string at)
        {
            if (value < 0) throw new FormatException($"{at}: the number of members {value} must be ≥ 0 (0 = all).");
            return value;
        }

        private static void Require(ReactionAction a, string at, bool value)
        {
            if (string.IsNullOrEmpty(a.Name)) throw new FormatException($"{at}: give the name to set.");
            if (value && !a.Value.IsSet) throw new FormatException($"{at}: give the value of '{a.Name}'.");
        }

        /// <summary>An element by id, else by display name; null for an empty reference (= the signal's element).</summary>
        private static Element Resolve(string reference, IReadOnlyDictionary<string, Element> elements, string at)
        {
            if (string.IsNullOrWhiteSpace(reference)) return null;
            if (elements.TryGetValue(reference, out var byId)) return byId;
            Element found = null;
            foreach (var e in elements.Values)
                if (e.Name == reference)
                {
                    if (found != null) throw new FormatException($"{at}: several elements are named '{reference}'.");
                    found = e;
                }
            return found ?? throw new FormatException($"{at}: no element '{reference}' in the model.");
        }

        // as Resolve, without failing (null when unknown or ambiguous): the sources are checked, naming them, later
        private static Element Quiet(string reference, IReadOnlyDictionary<string, Element> elements)
        {
            try { return Resolve(reference, elements, ""); }
            catch (FormatException) { return null; }
        }
    }
}
