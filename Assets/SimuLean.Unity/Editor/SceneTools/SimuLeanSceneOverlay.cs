using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The one SimuLean bar of the Scene view, beside Unity's own along the bottom (movable and hideable as any overlay): the Place
    /// and Connect tools, Frame (on the selection, else on the whole model; Shift: from above), Validate (the model built without running,
    /// the answer in a notification and, when something is wrong, in the Model Check window), <i>Selection</i> (what is done to several elements),
    /// <i>Links</i> (which connections are drawn), <i>Layout</i> (only in a scene that has layouts) and <i>Options</i> (the switches Snap and Edit
    /// Parts). The bar is for what is done in the view with the mouse; what opens a window or is done to the whole model is in the <i>SimuLean</i> menu. What a tool is doing is told in one line at the top of the view (<see cref="SceneHint"/>).
    /// </summary>
    [Overlay(typeof(SceneView), "SimuLean Bar", "SimuLean", true, defaultDockZone = DockZone.BottomToolbar, defaultDockPosition = DockPosition.Bottom, defaultDockIndex = 100)]
    [Icon("d_UnityEditor.SceneView")]
    public class SimuLeanSceneOverlay : ToolbarOverlay
    {
        public const string Place = "SimuLean/Place", Connect = "SimuLean/Connect", Frame = "SimuLean/Frame", Validate = "SimuLean/Validate",
                            Several = "SimuLean/Selection", Connections = "SimuLean/Connections", Layout = "SimuLean/Layout", More = "SimuLean/More";

        public SimuLeanSceneOverlay() : base(Place, Connect, Frame, Validate, Several, Connections, Layout, More) { }

        // A built-in icon by name (the dark-skin variant first); null — text only — when Unity has none: FindTexture does not
        // log a missing icon as IconContent does.
        internal static Texture2D Icon(string name) =>
            (EditorGUIUtility.isProSkin ? EditorGUIUtility.FindTexture("d_" + name) : null) ?? EditorGUIUtility.FindTexture(name);

        /// <summary>Centres the Scene view, in edit mode and in Play: on the selection, else on the whole model
        /// (every element); <paramref name="fromAbove"/> looks straight down. The game camera is not touched (it frames an
        /// element by itself).</summary>
        public static void FrameView(bool fromAbove)
        {
            GameObject selected = Selection.activeGameObject;
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null) return;
            if (!ModelBounds(selected, out Bounds b)) { Notice.Show(view, "Nothing to frame"); return; }
            if (fromAbove) view.LookAt(b.center, Quaternion.Euler(90f, 0f, 0f), Mathf.Max(b.extents.x, b.extents.z) * 1.2f + 0.5f);
            else view.Frame(b, false);
        }

        // the bounds of the selection (its renderers), else of every element of the open scenes
        private static bool ModelBounds(GameObject selected, out Bounds bounds)
        {
            Bounds b = default;
            bool any = false;
            void Add(Bounds more)
            {
                if (any) b.Encapsulate(more); else { b = more; any = true; }
            }
            var objects = new System.Collections.Generic.List<GameObject>();
            if (selected != null) objects.AddRange(Selection.gameObjects);
            else foreach (var e in UnityCompat.FindAll<SElement>()) objects.Add(e.gameObject);
            foreach (var go in objects)
            {
                bool drawn = false;
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                    if (r.enabled) { Add(r.bounds); drawn = true; }
                if (!drawn) Add(new Bounds(go.transform.position, Vector3.one));   // an element without a model
            }
            bounds = b;
            return any;
        }

        /// <summary>Builds the scene's model without running it and says what a run would meet.</summary>
        public static void ValidateModel()
        {
            var found = ModelProblems.CollectShown();
            int errors = found.Count(p => p.Severity == MessageType.Error), warnings = found.Count(p => p.Severity == MessageType.Warning);
            // the panel says it all; without one to open, a word over the scene
            if (errors + warnings > 0 || HasOpenInstances()) { ModelProblemsWindow.Show(found); return; }
            Notice.InScene($"Model OK: {UnityCompat.FindAll<SElement>().Length} elements");
        }

        private static bool HasOpenInstances() => EditorWindow.HasOpenInstances<ModelProblemsWindow>();
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.Place, typeof(SceneView))]
    internal class PlaceToolButton : EditorToolbarToggle
    {
        public PlaceToolButton()
        {
            text = "Place"; icon = SimuLeanSceneOverlay.Icon("MoveTool");
            tooltip = "Move and turn elements on the floor (Shift+P)";
            this.RegisterValueChangedCallback(e =>
            {
                if (e.newValue) ToolManager.SetActiveTool<SimuLeanPlaceTool>();
                else if (ToolManager.activeToolType == typeof(SimuLeanPlaceTool)) ToolManager.RestorePreviousPersistentTool();
            });
            ToolManager.activeToolChanged += Sync;
            RegisterCallback<UnityEngine.UIElements.DetachFromPanelEvent>(_ => ToolManager.activeToolChanged -= Sync);
            Sync();
        }

        private void Sync() => SetValueWithoutNotify(ToolManager.activeToolType == typeof(SimuLeanPlaceTool));
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.Connect, typeof(SceneView))]
    internal class ConnectToolButton : EditorToolbarToggle
    {
        public ConnectToolButton()
        {
            text = "Connect"; icon = SimuLeanSceneOverlay.Icon("Linked");
            GuidedTour.Frame(this, "Connect");
            tooltip = "Drag from one object to another to connect them (Shift+C).\nShift: a one-way track. A click on a line and Delete removes it; a right-click opens its menu.";
            this.RegisterValueChangedCallback(e =>
            {
                if (e.newValue) SimuLeanConnectTool.Activate();
                else if (ToolManager.activeToolType == typeof(SimuLeanConnectTool)) SimuLeanPlaceTool.ReturnFromMode();
            });
            ToolManager.activeToolChanged += Sync;
            RegisterCallback<UnityEngine.UIElements.DetachFromPanelEvent>(_ => ToolManager.activeToolChanged -= Sync);
            Sync();
        }

        private void Sync() => SetValueWithoutNotify(ToolManager.activeToolType == typeof(SimuLeanConnectTool));
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.Frame, typeof(SceneView))]
    internal class FrameButton : EditorToolbarButton
    {
        public FrameButton()
        {
            text = "Frame"; icon = SimuLeanSceneOverlay.Icon("ViewToolZoom");
            tooltip = "Centre the Scene view on the selection, or on the whole model when nothing is selected (Shift: from above)";
            clicked += () => SimuLeanSceneOverlay.FrameView(Event.current != null && Event.current.shift);
        }
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.Validate, typeof(SceneView))]
    internal class ValidateButton : EditorToolbarButton
    {
        public ValidateButton()
        {
            text = "Validate"; icon = SimuLeanSceneOverlay.Icon("FilterSelectedOnly");
            tooltip = "Build the model without running it and list what a run would meet";
            clicked += SimuLeanSceneOverlay.ValidateModel;
        }
    }

    /// <summary>What is done to several elements at once.</summary>
    [EditorToolbarElement(SimuLeanSceneOverlay.Several, typeof(SceneView))]
    internal class SelectionDropdown : EditorToolbarDropdown
    {
        public SelectionDropdown()
        {
            text = "Selection"; icon = SimuLeanSceneOverlay.Icon("RectTool");
            tooltip = "Align, space, connect or edit the selected elements together, or select all of a type";
            clicked += () => Menu().DropDown(worldBound);
        }

        private static GenericMenu Menu()
        {
            var menu = new GenericMenu();
            var parts = SimuLeanPlaceTool.SelectedInOrder();
            var elements = ConnectInOrder.SelectedElements();
            bool edit = !EditorApplication.isPlayingOrWillChangePlaymode;   // a change made in Play is lost when it stops
            void Add(string label, bool can, GenericMenu.MenuFunction action)
            {
                if (can) menu.AddItem(new GUIContent(label), false, action);
                else menu.AddDisabledItem(new GUIContent(label));
            }
            Add("Align in Row (X)", edit && parts.Length >= 2, () => SimuLeanPlaceTool.AlignInRow(parts, true));
            Add("Align in Row (Z)", edit && parts.Length >= 2, () => SimuLeanPlaceTool.AlignInRow(parts, false));
            Add("Distribute Evenly", edit && parts.Length >= 3, () => SimuLeanPlaceTool.DistributeEvenly(parts));
            menu.AddSeparator("");
            Add("Connect in Order", edit && elements.Count >= 2, () => ConnectInOrder.ConnectSelection());
            var one = ElementTypes.Groups(Selection.gameObjects).FirstOrDefault();
            Add(one == null ? "Table…" : $"Table of {one.Count} × {ElementTypes.NameOf(one[0])}…", one != null, () => ElementTableWindow.Open(one));
            menu.AddSeparator("");
            foreach (var g in ElementTypes.Groups(UnityCompat.FindAll<SElement>().Select(e => e.gameObject).Distinct()))
                menu.AddItem(new GUIContent($"Select All/{ElementTypes.NameOf(g[0]).Replace('/', '-')} ({g.Count})"), false, () => ElementTypes.Select(g.Where(e => e != null)));
            return menu;
        }
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.Connections, typeof(SceneView))]
    internal class ConnectionsDropdown : EditorToolbarDropdown
    {
        public ConnectionsDropdown()
        {
            text = "Links"; icon = SimuLeanSceneOverlay.Icon("Linked");
            tooltip = "Which connections are drawn, and their colours";
            clicked += () => UnityEditor.PopupWindow.Show(worldBound, new ConnectionsPopup());
        }
    }

    /// <summary>Which layout the scene shows, going from one to another and saving it; not there in a scene without layouts.</summary>
    [EditorToolbarElement(SimuLeanSceneOverlay.Layout, typeof(SceneView))]
    internal class LayoutDropdown : EditorToolbarDropdown
    {
        public LayoutDropdown()
        {
            tooltip = "The arrangement the scene shows (* = with changes not saved)";
            clicked += () => Menu().DropDown(worldBound);
            Follow();
            schedule.Execute(Follow).Every(500);
        }

        private void Follow()
        {
            string open = LayoutActions.OpenName;
            style.display = open != null || LayoutActions.Rows.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            string now = $"Layout: {open ?? "Base"}{(LayoutActions.Unsaved ? " *" : "")}";
            if (text != now) text = now;
            SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
        }

        private static GenericMenu Menu()
        {
            string open = LayoutActions.OpenName;
            var menu = new GenericMenu();
            if (open != null)
            {
                if (LayoutActions.Unsaved) menu.AddItem(new GUIContent("Save"), false, () => LayoutActions.Later($"Saving '{open}'…", LayoutActions.Save));
                else menu.AddDisabledItem(new GUIContent("Save"));
                menu.AddSeparator("");
            }
            menu.AddItem(new GUIContent("Base"), open == null, () => { if (open != null) LayoutActions.Later("Opening the base…", () => LayoutActions.Leave()); });
            foreach (var row in LayoutActions.Rows)
                if (row.Problem != null) menu.AddDisabledItem(new GUIContent(row.Name));
                else menu.AddItem(new GUIContent(row.Name), row.Name == open, () => LayoutActions.Later($"Opening '{row.Name}'…", () => LayoutActions.Open(row.Name)));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("New from this…"), false, SimuLeanWindow.NameNewLayout);
            return menu;
        }
    }

    [EditorToolbarElement(SimuLeanSceneOverlay.More, typeof(SceneView))]
    internal class MoreDropdown : EditorToolbarDropdown
    {
        public MoreDropdown()
        {
            text = "Options";
            tooltip = "How the tools work: snapping, and whether a click selects an element or its parts";
            clicked += () =>
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent($"Snap to {SimuLeanPlaceTool.MoveStep} m and {SimuLeanPlaceTool.AngleStep}° (Ctrl: freely)"), SimuLeanPlaceTool.Snap,
                             () => SimuLeanPlaceTool.Snap = !SimuLeanPlaceTool.Snap);
                menu.AddItem(new GUIContent("Edit Element Parts (a click selects the part)"), ElementSelection.EditParts, () => ElementSelection.EditParts = !ElementSelection.EditParts);
                menu.DropDown(worldBound);
            };
        }
    }

    /// <summary>One line at the top of the Scene view that says what a tool is doing and what can be done next.</summary>
    internal static class SceneHint
    {
        private static GUIStyle style;

        public static void Draw(SceneView view, string text)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            if (style == null)
            {
                style = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter };
                style.normal.textColor = Color.white;
            }
            float room = view.position.width - 260f;   // the tools at the left and the axes at the right keep their place
            if (room < 120f) return;
            var content = new GUIContent(text);
            var r = new Rect(0, 8, Mathf.Min(room, style.CalcSize(content).x + 24f), 24);
            r.x = (view.position.width - r.width) * 0.5f;
            Handles.BeginGUI();
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(0.1f, 0.1f, 0.1f, 0.8f), Vector4.zero, 6f);
            style.clipping = TextClipping.Ellipsis;
            GUI.Label(r, content, style);
            style.clipping = TextClipping.Clip;   // with the dots, the size asked for above would be that of the dots
            Handles.EndGUI();
        }
    }
}
