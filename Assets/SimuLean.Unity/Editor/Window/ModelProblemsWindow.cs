using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <i>SimuLean ▸ Model Check</i>: what is wrong in the open model (<see cref="ModelProblems"/>), one row each — a click selects
    /// the object and frames it, a button fixes it where a fix exists. The model is read when the window opens, on
    /// <i>Check</i> and from the Scene bar's <i>Validate</i>; after a change of the scene the list says that it may be old,
    /// since reading a large model on every change would hold the editor.
    /// </summary>
    public class ModelProblemsWindow : EditorWindow
    {
        private const float RowHeight = 40f;

        private List<ModelProblem> all;
        private readonly List<ModelProblem> shown = new List<ModelProblem>();
        private readonly HashSet<MessageType> hidden = new HashSet<MessageType>();
        [NonSerialized] private string failure;   // Unity would bring a null back as ""
        [NonSerialized] private bool stale;
        [NonSerialized] private double took;     // the seconds of the last reading
        [NonSerialized] private int settling;    // the ticks in which the changes of a fix are still told
        private Label status;
        private ListView list;
        private readonly Dictionary<MessageType, ToolbarButtonOf> filters = new Dictionary<MessageType, ToolbarButtonOf>();

        private sealed class ToolbarButtonOf { public UnityEditor.UIElements.ToolbarToggle Toggle; public string One, Many; }

        [MenuItem(SimuLeanMenu.Root + "Model Check", priority = SimuLeanMenu.Windows + 1)]
        public static void Open() => Check();

        /// <summary>Opens the window with the model read now.</summary>
        private static void Check() => GetWindow<ModelProblemsWindow>("Model Check").Refresh();

        /// <summary>Opens the window on problems already gathered.</summary>
        internal static void Show(List<ModelProblem> problems)
        {
            var w = GetWindow<ModelProblemsWindow>("Model Check");
            w.all = problems;
            w.failure = null;
            w.stale = false;
            w.Fill();
        }

        private int Errors => Count(MessageType.Error);

        private int Count(MessageType severity) => all == null ? 0 : all.Count(p => p.Severity == severity);

        /// <summary>Reads the open model again.</summary>
        internal void Refresh()
        {
            double from = EditorApplication.timeSinceStartup;
            try { all = ModelProblems.CollectShown(); failure = null; }
            catch (Exception e) { all = null; failure = e.Message; }
            took = EditorApplication.timeSinceStartup - from;
            stale = false;
            Fill();
        }

        private void OnEnable()
        {
            minSize = new Vector2(320, 160);
            titleContent = new GUIContent("Model Check", EditorGUIUtility.IconContent("console.warnicon.sml").image);
            ObjectChangeEvents.changesPublished += OnChanges;
            UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode += OnScene;
        }

        private void OnDisable()
        {
            ObjectChangeEvents.changesPublished -= OnChanges;
            EditorApplication.update -= Settle;
            UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode -= OnScene;
        }

        private void OnChanges(ref ObjectChangeEventStream stream) { if (!EditorApplication.isPlaying && settling == 0) MarkStale(); }

        private void Settle() { if (--settling <= 0) { settling = 0; EditorApplication.update -= Settle; } }

        private void OnScene(UnityEngine.SceneManagement.Scene from, UnityEngine.SceneManagement.Scene to) { all = null; failure = null; Fill(); }

        private void MarkStale()
        {
            if (stale || all == null) return;
            stale = true;
            Status();
        }

        private void CreateGUI()
        {
            var bar = new UnityEditor.UIElements.Toolbar();
            bar.Add(new UnityEditor.UIElements.ToolbarButton(Refresh) { text = "Check", tooltip = "Read the open model again, without running it" });
            Filter(bar, MessageType.Error, "error", "errors");
            Filter(bar, MessageType.Warning, "warning", "warnings");
            Filter(bar, MessageType.Info, "note", "notes");
            bar.Add(new UnityEditor.UIElements.ToolbarSpacer { flex = true });
            bar.Add(new UnityEditor.UIElements.ToolbarButton(Copy) { text = "Copy", tooltip = "Copy the list as text" });
            rootVisualElement.Add(bar);

            status = new Label();
            status.style.whiteSpace = WhiteSpace.Normal;
            status.style.paddingLeft = status.style.paddingRight = 6f;
            status.style.paddingTop = status.style.paddingBottom = 4f;
            rootVisualElement.Add(status);

            list = new ListView(shown, -1, Row, Bind)
            {
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                selectionType = SelectionType.Single, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
            };
            list.makeNoneElement = () => new VisualElement();   // the line above says why it is empty
            list.style.flexGrow = 1f;
            list.selectionChanged += _ => GoTo(list.selectedItem as ModelProblem);
            rootVisualElement.Add(list);
            Fill();
        }

        private void Filter(VisualElement bar, MessageType severity, string one, string many)
        {
            var toggle = new UnityEditor.UIElements.ToolbarToggle { value = !hidden.Contains(severity) };
            toggle.RegisterValueChangedCallback(e => { if (e.newValue) hidden.Remove(severity); else hidden.Add(severity); Fill(); });
            filters[severity] = new ToolbarButtonOf { Toggle = toggle, One = one, Many = many };
            bar.Add(toggle);
        }

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = RowHeight;
            row.style.paddingLeft = row.style.paddingRight = 6f;
            var icon = new Image { name = "icon" };
            icon.style.width = icon.style.height = 16f;
            icon.style.flexShrink = 0f;
            row.Add(icon);
            var texts = new VisualElement();
            texts.style.flexGrow = texts.style.flexShrink = 1f;
            texts.style.marginLeft = 6f;
            texts.style.paddingTop = texts.style.paddingBottom = 3f;
            var who = new Label { name = "who", enableRichText = false };
            who.style.unityFontStyleAndWeight = FontStyle.Bold;
            texts.Add(who);
            var what = new Label { name = "what", enableRichText = false };
            what.style.whiteSpace = WhiteSpace.Normal;
            texts.Add(what);
            row.Add(texts);
            var fix = new Button { name = "fix" };
            fix.style.flexShrink = 0f;
            row.Add(fix);
            return row;
        }

        private void Bind(VisualElement row, int index)
        {
            var p = shown[index];
            row.Q<Image>("icon").image = EditorGUIUtility.IconContent(p.Severity == MessageType.Error ? "console.erroricon.sml"
                : p.Severity == MessageType.Warning ? "console.warnicon.sml" : "console.infoicon.sml").image;
            var who = row.Q<Label>("who");
            who.text = p.Object != null ? p.Object.name : "";
            who.style.display = p.Object != null ? DisplayStyle.Flex : DisplayStyle.None;
            row.Q<Label>("what").text = p.Text;
            row.tooltip = p.Object != null ? "Click: select it and show it in the Scene view" : "";
            var fix = row.Q<Button>("fix");
            fix.style.display = p.Fix != null ? DisplayStyle.Flex : DisplayStyle.None;
            fix.text = p.FixLabel;
            fix.clickable = new Clickable(() => Repair(p));
        }

        private static void GoTo(ModelProblem p)
        {
            if (p?.Object == null) return;
            Selection.activeGameObject = p.Object;
            EditorGUIUtility.PingObject(p.Object);
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
        }

        // the fix acts on the element of its problem; those that only open a tool work on the selection
        private void Repair(ModelProblem p)
        {
            if (p.Object == null) { MarkStale(); return; }   // deleted since the model was read
            GoTo(p);
            p.Fix();
            Undo.FlushUndoRecordObjects();
            // Unity tells the change some ticks later: what is read now has it already
            if (settling == 0) EditorApplication.update += Settle;
            settling = 10;
            if (took < 1.5 || all == null) { Refresh(); return; }
            // a large model: only what was fixed is read again, and the line above says that the rest is from before
            int at = all.IndexOf(p);
            all.RemoveAll(x => x.Object == p.Object);
            all.InsertRange(Mathf.Clamp(at, 0, all.Count), ModelProblems.Of(p.Object));
            stale = true;
            Fill();
        }

        private void Copy()
        {
            EditorGUIUtility.systemCopyBuffer = string.Join("\n", shown.Select(p => $"{p.Severity}\t{(p.Object != null ? p.Object.name : "")}\t{p.Text}"));
            Notice.Show(this, shown.Count == 1 ? "Copied 1 line" : $"Copied {shown.Count} lines");
        }

        private void Fill()
        {
            if (list == null) return;
            shown.Clear();
            if (all != null) shown.AddRange(all.Where(p => !hidden.Contains(p.Severity)));
            foreach (var kv in filters) { int n = Count(kv.Key); kv.Value.Toggle.text = $"{n} {(n == 1 ? kv.Value.One : kv.Value.Many)}"; }
            list.ClearSelection();
            list.Rebuild();
            Status();
        }

        private void Status()
        {
            if (status == null) return;
            bool empty = UnityCompat.FindAny<SElement>() == null;
            status.text = failure != null ? "The model could not be read: " + failure
                : empty ? "The open scene has no model yet. Start one in the SimuLean window (SimuLean ▸ Open SimuLean, Models ▸ My models)."
                : all == null ? "Press Check to read the open model."
                : stale ? "The model changed since it was read: press Check."
                : all.Count == 0 ? "No problems found: the model can be built and run."
                : Errors > 0 ? "The model will not run until its errors are fixed." : "The model can be built and run.";
        }
    }
}
