using System;
using System.Collections.Generic;
using SimuLean.Expressions;

namespace SimuLean.Signals
{
    /// <summary>How a visual action's duration is read (<c>actions[i].durationMode</c>, the number in <c>actions[i].duration</c>).</summary>
    public enum VisualDuration
    {
        /// <summary>Model seconds.</summary>
        Seconds,
        /// <summary>A fraction (0 … 1] of the stay known at the signal (<c>signal.stay</c>); refused at build on a signal
        /// that carries none.</summary>
        Fraction,
        /// <summary>A speed: metres per second (a move, a translation) or degrees per second (a turn, a rotation); the view
        /// measures the distance.</summary>
        Speed,
        /// <summary>What is left: until the next action's signal or the item's exit (no number).</summary>
        Rest,
    }

    /// <summary>How an item turns or a part moves (<c>actions[i].motion</c>).</summary>
    public enum VisualMotion
    {
        /// <summary>Chosen from the fields given: Turn Item — to the place's heading when a place is given, by the amount
        /// when one is given, else to the flow; Animate Part — to the place when one is given, else a rotation by the amount.</summary>
        Auto,
        /// <summary>Rotates by <c>amount</c> degrees about <c>axis</c>.</summary>
        Rotate,
        /// <summary>Animate Part: moves by <c>amount</c> metres along <c>axis</c>.</summary>
        Translate,
        /// <summary>To a place: its position (Animate Part) or its +X heading (Turn Item).</summary>
        ToPlace,
        /// <summary>Turn Item: to the element's flow direction (its local +X).</summary>
        Flow,
        /// <summary>Move Item: square to the element's axes — across its flow (its local Z) onto the place's line first, then
        /// along it (local X): a ride-in that comes in sideways from a bank's lane enters along the element's own axis.</summary>
        Square,
    }

    /// <summary>The local axis of a rotation or translation (<c>actions[i].axis</c>; Y = up, X = the flow).</summary>
    public enum VisualAxis { Y, X, Z }

    /// <summary>The easing of a tween (<c>actions[i].ease</c>).</summary>
    public enum VisualEase { InOut, Linear, In, Out }

    /// <summary>What kinds of action a reaction has: view-only ones change only what is drawn.</summary>
    public static class ReactionActionKinds
    {
        /// <summary>A view-only action: nothing the model reads is written, nothing is scheduled (Set Item Look / Model and
        /// the visual actions).</summary>
        public static bool IsViewOnly(ReactionActionKind kind) => kind == ReactionActionKind.SetItemLook || kind == ReactionActionKind.SetItemModel || IsVisual(kind);

        /// <summary>A visual action: a timed cue for the 3D view (move, turn, animate, attach / detach, show / hide, effect).
        /// The engine holds its data and posts it to the view (<see cref="IVisualCueSink"/>); headless runs have none.</summary>
        public static bool IsVisual(ReactionActionKind kind)
            => kind == ReactionActionKind.MoveItem || kind == ReactionActionKind.TurnItem || kind == ReactionActionKind.AnimatePart
               || kind == ReactionActionKind.AttachItem || kind == ReactionActionKind.DetachItem || kind == ReactionActionKind.ShowPart
               || kind == ReactionActionKind.HidePart || kind == ReactionActionKind.Effect;

        /// <summary>A visual action that acts on the signal's item (it needs an item signal).</summary>
        public static bool NeedsItem(ReactionActionKind kind)
            => kind == ReactionActionKind.MoveItem || kind == ReactionActionKind.TurnItem || kind == ReactionActionKind.AttachItem
               || kind == ReactionActionKind.DetachItem;

        /// <summary>A visual action on a named node of the element's own model.</summary>
        public static bool UsesPart(ReactionActionKind kind)
            => kind == ReactionActionKind.AnimatePart || kind == ReactionActionKind.AttachItem || kind == ReactionActionKind.DetachItem
               || kind == ReactionActionKind.ShowPart || kind == ReactionActionKind.HidePart || kind == ReactionActionKind.Effect;
    }

    /// <summary>
    /// The data of a visual action (names and numbers only; the view resolves the names against the element's model when it
    /// binds and draws the tween in model time). Built and validated by the reaction builder.
    /// </summary>
    public sealed class VisualAction
    {
        /// <summary>Move Item / Turn Item / Animate Part to a place: a socket or node of the element's model (<c>Place_Occupant_Stand_0</c>,
        /// <c>Exit</c>, <c>MySlot</c>, <c>Next.Take</c>; for a part also <see cref="RestPlace"/>), or null. See
        /// <see cref="PlaceExpression"/>.</summary>
        public string Place;
        /// <summary>The place an Animate Part names to go back to its rest pose (as modelled).</summary>
        public const string RestPlace = "Rest";
        /// <summary>A place computed per item (<c>item.bay</c>, <c>item.lane == 1 ? 'Slot_1' : 'Slot_2'</c>), evaluated when
        /// the reaction fires; null for a plain name.</summary>
        public Expression PlaceExpression;
        /// <summary>Move Item: the waypoints, in order — a node pattern (<c>Path_*</c>: every node so named, by its number) or
        /// names separated by <c>|</c>; null = straight.</summary>
        public string Via;
        /// <summary>The named node of the element's own model it acts on (Animate / Attach / Detach / Show / Hide / Effect).</summary>
        public string Part;
        /// <summary>Effect: the cue's name (a particle system or light under the part, else a library effect).</summary>
        public string Effect;
        /// <summary>Turn Item / Animate Part: how (resolved at build: never <see cref="VisualMotion.Auto"/>).</summary>
        public VisualMotion Motion = VisualMotion.Auto;
        /// <summary>Degrees (rotations) or metres (translations); NaN when unused.</summary>
        public double Amount = double.NaN;
        public VisualAxis Axis = VisualAxis.Y;
        public VisualEase Ease = VisualEase.InOut;
        /// <summary>Animate Part: back to its rest pose after the motion (same duration).</summary>
        public bool ReturnAfter;
        /// <summary>How <see cref="Duration"/> is read.</summary>
        public VisualDuration DurationMode = VisualDuration.Seconds;
        /// <summary>Seconds, a fraction of the stay or a speed (NaN for <see cref="VisualDuration.Rest"/>).</summary>
        public double Duration = double.NaN;
        /// <summary>Runs alongside the action before it instead of after it.</summary>
        public bool WithPrevious;

        /// <summary>True when the place is an expression rather than a node name: it reads the item, the element or the
        /// signal (<c>item.bay</c>), or has a quote, a call or an operator (<c>item.lane == 1 ? 'Slot_1' : 'Slot_2'</c>).
        /// It is parsed at build and evaluated per item; its text is the place. A node name as Unity writes a copy
        /// (<c>Socket (1)</c>: a space before the bracket) stays a name.</summary>
        public static bool IsPlaceExpression(string place)
        {
            if (string.IsNullOrWhiteSpace(place)) return false;
            string p = place.Trim();
            return p.StartsWith("item.", StringComparison.Ordinal) || p.StartsWith("element.", StringComparison.Ordinal)
                   || p.StartsWith("signal.", StringComparison.Ordinal) || p.IndexOfAny(ExpressionChars) >= 0
                   || System.Text.RegularExpressions.Regex.IsMatch(p, @"\w\(");   // a call: pick(…)
        }

        private static readonly char[] ExpressionChars = { '\'', '"', '?', '=', '<', '>', '+', '%', '!', '&', '|' };
    }

    /// <summary>One step of a visual cue: the action, its place evaluated for the item, and its duration in model seconds
    /// when the engine knows it (Seconds; Fraction × the stay), else NaN (Speed, Rest, a fraction of an unknown stay: the
    /// view resolves it).</summary>
    public readonly struct VisualStep
    {
        /// <summary>The action's number in the reaction (0-based, as <c>actions[i]</c>).</summary>
        public readonly int Index;
        public readonly ReactionActionKind Kind;
        public readonly VisualAction Action;
        public readonly string Place;
        public readonly double Duration;

        public VisualStep(int index, ReactionActionKind kind, VisualAction action, string place, double duration)
        {
            Index = index; Kind = kind; Action = action; Place = place; Duration = duration;
        }
    }

    /// <summary>
    /// What a view-only reaction asks the view to draw when it fires: its steps in order (a step <see cref="VisualAction.WithPrevious"/>
    /// runs alongside the one before), starting at <see cref="Time"/> (model time), for the signal's element and item. The
    /// view owns the drawing, the exclusive parts and the timing it cannot know (Speed, Rest); the engine schedules nothing.
    /// </summary>
    public sealed class VisualCue
    {
        public Reaction Reaction { get; }
        public SignalKind Signal { get; }
        public Element Source { get; }
        /// <summary>The signal's item (null for an element signal).</summary>
        public Item Item { get; }
        /// <summary>When it fired (model time): the first step's start.</summary>
        public double Time { get; }
        /// <summary>The stay known at the signal (<c>signal.stay</c>), NaN when unknown.</summary>
        public double Stay { get; }
        /// <summary>An index: the vehicle's position, else −1.</summary>
        public int Pitch { get; }
        public IReadOnlyList<VisualStep> Steps { get; }

        public VisualCue(Reaction reaction, in SignalArgs signal, IReadOnlyList<VisualStep> steps)
        {
            Reaction = reaction ?? throw new ArgumentNullException(nameof(reaction));
            Signal = signal.Kind; Source = signal.Source; Item = signal.Item; Time = signal.Time; Stay = signal.Stay; Pitch = signal.Pitch;
            Steps = steps ?? Array.Empty<VisualStep>();
        }
    }

    /// <summary>The 3D view's side of the visual actions: attached to the model's signal table
    /// (<see cref="SignalHub.AttachViews"/>), it gets each cue when the reaction fires (in the raising step or the event of the
    /// model reaction before it; never an event of its own). It must stay read
    /// only: no events scheduled, no items moved in the model.</summary>
    public interface IVisualCueSink
    {
        void OnCue(VisualCue cue);
    }
}
