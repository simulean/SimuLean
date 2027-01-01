using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A question whose safe answer is <i>Cancel</i>: Enter, Escape and closing the window all cancel, and accepting takes the mouse
    /// or going to that button first. Unity's own dialog gives Enter to the button that accepts, and with the two texts exchanged
    /// Escape would accept.
    /// </summary>
    internal sealed class CautiousQuestion : EditorWindow
    {
        /// <summary>Asks: title, text, the button that accepts; true only when it was chosen (a test answers instead).</summary>
        internal static Func<string, string, string, bool> Ask = (title, text, accept) =>
        {
            if (Application.isBatchMode) return false;   // nobody to ask
            var w = Make(title, text, accept);
            w.ShowModalUtility();
            return answer;
        };

        // static: the window is destroyed when its answer is read
        private static bool answer;
        internal static bool Answer => answer;

        private string text, accept;
        internal Button Yes { get; private set; }
        internal Button No { get; private set; }

        internal static CautiousQuestion Make(string title, string text, string accept)
        {
            answer = false;
            var w = CreateInstance<CautiousQuestion>();
            w.titleContent = new GUIContent(title);
            w.text = text;
            w.accept = accept;
            var main = EditorGUIUtility.GetMainWindowPosition();
            // counted, not measured: the styles of the editor are not there before its first window is drawn. A longer text scrolls
            int lines = 0;
            foreach (string line in text.Split('\n')) lines += 1 + line.Length / 65;
            float height = Mathf.Clamp(100 + 15 * lines, 160, 520);
            var size = new Vector2(520, height);
            w.minSize = w.maxSize = size;
            w.position = new Rect(main.center - size / 2, size);
            return w;
        }

        private void CreateGUI()
        {
            if (accept == null) { EditorApplication.delayCall += Close; return; }   // left from before the scripts were compiled
            var root = rootVisualElement;
            root.style.paddingLeft = root.style.paddingRight = root.style.paddingTop = root.style.paddingBottom = 14;
            var body = new VisualElement { style = { flexDirection = FlexDirection.Row, flexGrow = 1 } };
            var icon = new Image { image = EditorGUIUtility.IconContent("console.warnicon").image };
            icon.style.width = icon.style.height = 32;
            icon.style.flexShrink = 0;
            icon.style.marginRight = 12;
            var scroll = new ScrollView { style = { flexGrow = 1, flexShrink = 1 } };
            scroll.Add(new Label(text) { enableRichText = false, style = { whiteSpace = WhiteSpace.Normal } });
            body.Add(icon);
            body.Add(scroll);
            root.Add(body);
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.FlexEnd, marginTop = 12, flexShrink = 0 } };
            Yes = new Button(() => Say(true)) { text = accept };
            No = new Button(() => Say(false)) { text = "Cancel" };
            foreach (var b in new[] { Yes, No }) { b.style.height = 24; b.style.minWidth = 90; row.Add(b); }
            root.Add(row);
            root.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            No.Focus();
        }

        private void OnKey(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Escape) Say(false);
            else if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Say(Yes.focusController?.focusedElement == Yes);
            else return;
            e.StopImmediatePropagation();
        }

        private void Say(bool yes) { answer = yes; Close(); }
    }
}
