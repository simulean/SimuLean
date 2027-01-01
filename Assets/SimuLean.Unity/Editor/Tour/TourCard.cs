using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>The card of a tutorial (<see cref="GuidedTour"/>): the step, its parts with a tick for those done, and its buttons. It is drawn over a view and
    /// can be dragged by its top out of the way. It is always whole in the view: what does not fit of the step scrolls, between its heading and its buttons.</summary>
    internal sealed class TourCard : VisualElement
    {
        /// <summary>The colour of what a tour points at.</summary>
        internal static readonly Color Frame = new Color(1f, 0.72f, 0.15f);

        private readonly Label count = new Label(), just = new Label(), title = new Label(), text = new Label();
        private readonly ScrollView body = new ScrollView(ScrollViewMode.Vertical);
        private readonly VisualElement parts = new VisualElement(), buttons = new VisualElement();
        private readonly Action help, skip;
        private string shown;   // what the card was made from: the same again is not made again

        private const float Wide = 310;
        private const float Aside = 12, Above = 56;   // from the right and the bottom of the view; in a narrow one, over the tools of its bottom left
        private const float Bar = 392;                // what those tools take
        private const float Axes = 138;               // what the axes of the Scene view take of its top right corner, downwards
        private const float AxesWide = 118;           // and from the right
        private const float Whole = 330;              // the last card with its figures and its text
        private const float Tools = 48;               // and its tools, of the left
        private const float Least = 170;              // the heading, the buttons and a few lines

        // where the person has left it, from the bottom right corner; else it goes to its own place
        private Vector2 place;
        private bool moved, last;

        /// <summary>The step that has just been done, or what was found in it, said above the one that begins.</summary>
        public string Just;

        /// <summary>To the step that follows, once what the present one shows has been seen; to a past step and forward again; and back to the present one.</summary>
        public Action Next, Back, Forward, Return;

        public TourCard(Action help, Action skip, Action leave)
        {
            this.help = help; this.skip = skip;
            bool dark = EditorGUIUtility.isProSkin;
            style.position = Position.Absolute;
            style.right = Aside; style.bottom = Above; style.width = Wide;
            style.backgroundColor = dark ? new Color(0.17f, 0.17f, 0.17f, 0.97f) : new Color(0.93f, 0.93f, 0.93f, 0.98f);
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = 6;
            style.borderLeftWidth = 4;
            style.borderLeftColor = Frame;
            style.paddingLeft = 12; style.paddingRight = 10; style.paddingTop = 8; style.paddingBottom = 10;

            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween, alignItems = Align.Center } };
            count.style.fontSize = 11; count.style.opacity = 0.7f; count.style.flexGrow = 1;
            top.Add(count);
            var close = new Button(leave) { text = "Leave", tooltip = "SimuLean ▸ Tutorials goes on from here." };
            close.style.fontSize = 11;
            top.Add(close);
            Add(top);
            just.style.color = SimuLeanGUI.Accent; just.style.fontSize = 11; just.style.whiteSpace = WhiteSpace.Normal; just.style.marginTop = 2;
            Add(just);
            title.style.unityFontStyleAndWeight = FontStyle.Bold; title.style.fontSize = 14; title.style.whiteSpace = WhiteSpace.Normal; title.style.marginTop = 4;
            Add(title);
            text.style.whiteSpace = WhiteSpace.Normal; text.style.marginTop = 4; text.style.marginBottom = 6;
            body.style.flexShrink = 1; body.style.flexGrow = 0; body.style.minHeight = 0;
            body.Add(text);
            body.Add(parts);
            Add(body);
            buttons.style.flexDirection = FlexDirection.Row; buttons.style.marginTop = 8;
            Add(buttons);
            foreach (var always in new VisualElement[] { top, just, title, buttons }) always.style.flexShrink = 0;
            Draggable(top);
            RegisterCallback<AttachToPanelEvent>(_ => { parent.RegisterCallback<GeometryChangedEvent>(Resized); Fit(); });
            RegisterCallback<DetachFromPanelEvent>(_ => parent?.UnregisterCallback<GeometryChangedEvent>(Resized));
            RegisterCallback<GeometryChangedEvent>(_ => Fit());
        }

        private void Resized(GeometryChangedEvent _) => Fit();

        // keeps it whole in the view, and in its own place below the axes
        private void Fit()
        {
            if (parent == null || !(parent.layout.width > 0) || !(parent.layout.height > 0)) return;
            var view = parent.layout.size;
            float most = Most(view, moved, last);
            if (style.maxHeight.value.value != most) style.maxHeight = most;
            var at = Inside(moved ? place : Own(view, last), view, new Vector2(layout.width, Mathf.Min(layout.height, most)));
            if (style.right.value.value != at.x) style.right = at.x;
            if (style.bottom.value.value != at.y) style.bottom = at.y;
        }

        /// <summary>The most it may be high: in its own place, what is left below the axes, unless that is too little to read, or all the height beside them; where the person takes it, all the view.</summary>
        /// <param name="last">It is the last card, with what was found and what it means: nothing is left to do in the view.</param>
        internal static float Most(Vector2 view, bool moved, bool last)
            => moved ? view.y : Mathf.Min(view.y, Mathf.Max(Least, view.y - Own(view, last).y - (Beside(view, last) ? Aside : Axes)));

        /// <summary>Its own place, from the bottom right corner.</summary>
        internal static Vector2 Own(Vector2 view, bool last)
        {
            float right = Beside(view, last) ? AxesWide : Aside;
            return new Vector2(right, FromBottom(view, right));
        }

        private static float FromBottom(Vector2 view, float right) => view.x - right - Wide > Bar ? Aside : Above;

        // below the axes it leaves more of the model in sight, so a step goes beside them only when there is too little to read there; the last card, when it is not all there
        private static bool Beside(Vector2 view, bool last)
            => view.x >= Tools + Wide + AxesWide && view.y - FromBottom(view, Aside) - Axes < (last ? Whole : Least);

        /// <summary>The place, from the bottom right corner, that has a card of that size whole in the view and beside its tools, as near as can be to the one asked for.</summary>
        internal static Vector2 Inside(Vector2 place, Vector2 view, Vector2 size)
            => new Vector2(Mathf.Clamp(place.x, 0, Mathf.Max(0, view.x - size.x - Tools)), Mathf.Clamp(place.y, 0, Mathf.Max(0, view.y - size.y)));

        /// <summary>Takes it to a place, from the bottom right corner of the view.</summary>
        internal void MoveTo(Vector2 to)
        {
            moved = true;
            place = parent == null ? to : Inside(to, parent.layout.size, layout.size);
            Fit();
        }

        private void Draggable(VisualElement handle)
        {
            Vector2 from = default;
            handle.RegisterCallback<PointerDownEvent>(e => { if (e.target is Button) return; from = e.position; handle.CapturePointer(e.pointerId); e.StopPropagation(); });
            handle.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!handle.HasPointerCapture(e.pointerId) || parent == null) return;
                Vector2 by = (Vector2)e.position - from;
                from = e.position;
                MoveTo(new Vector2(resolvedStyle.right - by.x, resolvedStyle.bottom - by.y));
                e.StopPropagation();
            });
            handle.RegisterCallback<PointerUpEvent>(e => handle.ReleasePointer(e.pointerId));
        }

        /// <param name="waits">Its work is on the model, which cannot be changed in Play: it says so, and offers no help.</param>
        /// <param name="already">It was done before the tutorial began: it says so, and goes on with <i>Next</i>.</param>
        public void Show(Tour tour, int at, bool waits = false, bool already = false)
        {
            var step = tour.Steps[at];
            var now = step.Parts();
            string key = tour.Id + at + Just + waits + already + string.Concat(Array.ConvertAll(now, p => p.what + p.done));
            if (key == shown) return;
            shown = key;
            Say($"{tour.Title} · {at + 1} of {tour.Steps.Length}", step.Name, step.Text);
            if (waits)
            {
                var stop = new Label("Stop Play first: what is changed now is lost.");
                stop.style.whiteSpace = WhiteSpace.Normal; stop.style.color = Frame; stop.style.marginBottom = 4;
                parts.Add(stop);
            }
            foreach (var (what, done) in now)
            {
                var line = Line((done ? "✓  " : "○  ") + what);
                if (done) line.style.color = SimuLeanGUI.Accent;
                parts.Add(line);
            }
            bool seen = (step.Look || already) && !waits && Array.TrueForAll(now, p => p.done);
            if (seen)
            {
                var go = new Label(already && !step.Look ? "You already have this. Press Next to go on." : "Press Next when you have seen it.");
                go.style.whiteSpace = WhiteSpace.Normal; go.style.unityFontStyleAndWeight = FontStyle.Bold; go.style.marginTop = 4;
                parts.Add(go);
            }
            if (at > 0) Offer("Back", Back, "To read the steps before this one.");
            if (!waits && !seen) Offer("Do it for me", help);
            if (step.Look || already) Offer("Next", Next).SetEnabled(seen);
            if (!seen) Offer("Skip", skip);
        }

        /// <summary>A step that is past, to be read: nothing on it can be done.</summary>
        public void Past(Tour tour, int at)
        {
            string key = $"past {tour.Id} {at} of {tour.At}";
            if (key == shown) return;
            shown = key;
            var step = tour.Steps[at];
            bool ended = tour.At >= tour.Steps.Length;
            string present = Just;
            Just = null;
            Say($"{tour.Title} · {at + 1} of {tour.Steps.Length}", step.Name, step.Text);
            Just = present;
            foreach (var (what, _) in step.Parts()) parts.Add(Line("·  " + what));
            if (tour.Found(at) is string found)
            {
                var line = Line("✓  " + found);
                line.style.color = SimuLeanGUI.Accent;
                parts.Add(line);
            }
            var past = Line("A past step, only to read: your model and your place stay as they are.");
            past.style.color = Frame; past.style.marginTop = 4;
            parts.Add(past);
            if (at > 0) Offer("Back", Back);
            Offer("Forward", Forward);
            Offer(ended ? "Return to the end" : $"Return to step {tour.At + 1}", Return);
        }

        private static Label Line(string what)
        {
            var line = new Label(what);
            line.style.whiteSpace = WhiteSpace.Normal;
            line.selection.isSelectable = true;   // what has to be written can be copied from here
            return line;
        }

        public void Elsewhere(string model, Action open)
        {
            if (shown == "elsewhere " + model) return;
            shown = "elsewhere " + model;
            Just = null;
            Say("Tutorial", "Another scene is open", $"The tutorial goes on in {model}.");
            Offer("Open " + model, open);
        }

        public void End(Tour tour, Action<bool> then)
        {
            if (shown == "end " + tour.Id) return;
            shown = "end " + tour.Id;
            Say(tour.Title, tour.EndTitle, tour.EndText, end: true);
            Offer("Back", Back, "To read the steps again.");
            Offer(tour.EndOffer, () => then(true));
            Offer("Finish", () => then(false));
        }

        /// <summary>Over the finished model: what it is, and the way to make it oneself (null in Play, when no other model can be opened).</summary>
        public void Finished(Tour tour, Action follow, Action close)
        {
            string key = "finished " + tour.Id + tour.Unfinished + (follow != null);
            if (shown == key) return;
            shown = key;
            Just = null;
            Say("Tutorial · the finished model", tour.Title, tour.About);
            if (follow != null) Offer(tour.Unfinished ? "Go On with the Tutorial" : "Follow the Tutorial", follow);
            Offer("Close", close);
        }

        private void Say(string above, string name, string what, bool end = false)
        {
            last = end;
            if (title.text != name) body.scrollOffset = Vector2.zero;   // a part that is done does not take the reader back to the top
            count.text = above; title.text = name; text.text = what;
            just.text = Just != null ? "✓ " + Just : "";
            just.style.display = Just != null ? DisplayStyle.Flex : DisplayStyle.None;
            parts.Clear();
            buttons.Clear();
            Fit();
        }

        private Button Offer(string label, Action act, string tooltip = null)
        {
            var button = new Button(act) { text = label, tooltip = tooltip };
            buttons.Add(button);
            return button;
        }
    }
}
