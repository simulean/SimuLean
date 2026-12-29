using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>The card of the guided tour (<see cref="GuidedTour"/>): the step, its parts with a tick for those done, and its buttons. It is drawn over a view and
    /// can be dragged by its top out of the way.</summary>
    internal sealed class TourCard : VisualElement
    {
        /// <summary>The colour of what the tour points at.</summary>
        internal static readonly Color Frame = new Color(1f, 0.72f, 0.15f);

        private readonly Label count = new Label(), just = new Label(), title = new Label(), text = new Label();
        private readonly VisualElement parts = new VisualElement(), buttons = new VisualElement();
        private readonly Action help, skip;
        private string shown;   // what the card was made from: the same again is not made again

        /// <summary>The step that has just been done, said above the one that begins.</summary>
        public string Just;

        public TourCard(Action help, Action skip, Action leave)
        {
            this.help = help; this.skip = skip;
            bool dark = EditorGUIUtility.isProSkin;
            style.position = Position.Absolute;
            style.right = 12; style.bottom = 56; style.width = 310;
            style.backgroundColor = dark ? new Color(0.17f, 0.17f, 0.17f, 0.97f) : new Color(0.93f, 0.93f, 0.93f, 0.98f);
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = 6;
            style.borderLeftWidth = 4;
            style.borderLeftColor = Frame;
            style.paddingLeft = 12; style.paddingRight = 10; style.paddingTop = 8; style.paddingBottom = 10;

            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween, alignItems = Align.Center } };
            count.style.fontSize = 11; count.style.opacity = 0.7f; count.style.flexGrow = 1;
            top.Add(count);
            var close = new Button(leave) { text = "Leave", tooltip = "SimuLean ▸ Guided Tour goes on from here." };
            close.style.fontSize = 11;
            top.Add(close);
            Add(top);
            just.style.color = SimuLeanGUI.Accent; just.style.fontSize = 11; just.style.whiteSpace = WhiteSpace.Normal; just.style.marginTop = 2;
            Add(just);
            title.style.unityFontStyleAndWeight = FontStyle.Bold; title.style.fontSize = 14; title.style.whiteSpace = WhiteSpace.Normal; title.style.marginTop = 4;
            Add(title);
            text.style.whiteSpace = WhiteSpace.Normal; text.style.marginTop = 4; text.style.marginBottom = 6;
            Add(text);
            Add(parts);
            buttons.style.flexDirection = FlexDirection.Row; buttons.style.marginTop = 8;
            Add(buttons);
            Draggable(top);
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
                style.right = Mathf.Clamp(resolvedStyle.right - by.x, 0, Mathf.Max(0, parent.layout.width - layout.width));
                style.bottom = Mathf.Clamp(resolvedStyle.bottom - by.y, 0, Mathf.Max(0, parent.layout.height - layout.height));
                e.StopPropagation();
            });
            handle.RegisterCallback<PointerUpEvent>(e => handle.ReleasePointer(e.pointerId));
        }

        public void Show(GuidedTour.Step step, int number, int all)
        {
            var now = step.Parts();
            string key = number + Just + string.Concat(Array.ConvertAll(now, p => p.what + p.done));
            if (key == shown) return;
            shown = key;
            Say($"Guided tour · {number} of {all}", step.Name, step.Text);
            foreach (var (what, done) in now)
            {
                var line = new Label((done ? "✓  " : "○  ") + what);
                line.style.whiteSpace = WhiteSpace.Normal;
                if (done) line.style.color = SimuLeanGUI.Accent;
                parts.Add(line);
            }
            Offer("Do it for me", help);
            Offer("Skip", skip);
        }

        public void Elsewhere(string model, Action open)
        {
            if (shown == "elsewhere") return;
            shown = "elsewhere";
            Just = null;
            Say("Guided tour", "Another scene is open", $"The tour goes on in {model}.");
            Offer("Open " + model, open);
        }

        public void End(Action<string> then)
        {
            if (shown == "end") return;
            shown = "end";
            Say("Guided tour", "That is the whole way", "You have built a model, run it and answered a question with it. With random arrivals a little spare time makes the wait far shorter: hard to guess without simulating.\n\n" +
                "Save the model to keep the experiment. Next: open an example to see larger models, or look for the best values with the Optimizer (Experiments tab).");
            Offer("Open an example", () => then("examples"));
            Offer("Finish", () => then(null));
        }

        private void Say(string above, string name, string what)
        {
            count.text = above; title.text = name; text.text = what;
            just.text = Just != null ? "✓ " + Just : "";
            just.style.display = Just != null ? DisplayStyle.Flex : DisplayStyle.None;
            parts.Clear();
            buttons.Clear();
        }

        private void Offer(string label, Action act) => buttons.Add(new Button(act) { text = label });
    }
}
