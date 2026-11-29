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
            string condition = rs.Condition;
            bool timeSignal = SignalKinds.IsTime(signal);
            var context = SignalKinds.HasItem(signal) ? ExpressionContext.ReactionItem
                        : timeSignal ? ExpressionContext.ReactionTime : ExpressionContext.ReactionElement;
            Expression Parse(string text, string at, bool asCondition = false)
            {
                try { return asCondition ? Expression.ParseCondition(text, context, "reaction:" + name, at) : Expression.Parse(text, context, "reaction:" + name, at); }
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
                switch (a.Kind)
                {
                    case ReactionActionKind.SetItemLabel:
                        if (!itemSignal) throw new FormatException($"{at}: an item label needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut), not {signal}.");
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
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the Queue to release (a time signal has no element of its own).");
                        if (a.Target != null && !(a.Target is ItemsQueue q && q.Gated))
                            throw new FormatException($"{at}: a release acts on a Queue released on command, not on '{a.Target.Name}'.");
                        if (a.Value.IsSet && a.Value.Expression == null && (a.Value.Number < 0 || a.Value.Number != Math.Floor(a.Value.Number)))
                            throw new FormatException($"{at}: the number of items to release ({a.Value.Number}) must be a whole number ≥ 0.");
                        break;
                    case ReactionActionKind.Retry:
                        a.Target = Resolve(target, elements, at);
                        if (a.Target == null && timeSignal)
                            throw new FormatException($"{at}: choose the element to offer again (a time signal has no element of its own).");
                        break;
                    case ReactionActionKind.SetItemLook:
                    {
                        if (!itemSignal) throw new FormatException($"{at}: an item look needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut), not {signal}.");
                        LookColor? color = null;
                        if (!string.IsNullOrWhiteSpace(s.Color))
                        {
                            if (!LookColor.TryParse(s.Color, out var c, out string error)) throw new FormatException($"{at}: {error}.");
                            color = c;
                        }
                        double scale = s.Scale ?? double.NaN;
                        if (!double.IsNaN(scale) && (!(scale > 0) || double.IsInfinity(scale)))
                            throw new FormatException($"{at}: the scale {scale} must be > 0.");
                        if (color == null && double.IsNaN(scale) && !a.Value.IsSet)
                            throw new FormatException($"{at}: give the colour, the scale or the look variant (value: 'Primer', item.colour) of the item.");
                        a.Look = color == null && double.IsNaN(scale) ? null : new ItemLook(color, scale);
                        break;
                    }
                    case ReactionActionKind.SetItemModel:
                        if (!itemSignal) throw new FormatException($"{at}: an item model needs an item signal (ItemEntered, ItemExited, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, WaitTimedOut), not {signal}.");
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

            if (timeSignal)
            {
                if (cfg.Sources.Count > 0)
                    throw new FormatException(Where($"a time signal ({signal}) listens to no element; read elements by name in the expressions (content('X'))."));
                return reaction;
            }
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
                reaction.Listen(Resolve(id, elements, Where("source")) ?? throw new FormatException(Where("a source is empty.")));
            if (reaction.Sources.Count == 0) throw new FormatException(Where("no element to listen to."));
            return reaction;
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
                throw new FormatException($"{at}: {kind} acts on the signal's item and needs an item signal (ItemEntered, ProcessStarted, ProcessEnded, ItemReady, ItemBlocked, Indexed, ItemExited), not {signal}.");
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
                        throw new FormatException($"{at}: a fraction of the stay needs a signal that knows it (ItemEntered, ProcessStarted, Indexed), not {signal}: give seconds, a speed or the rest.");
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
    }
}
