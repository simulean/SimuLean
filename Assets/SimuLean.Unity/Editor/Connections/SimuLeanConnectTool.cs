using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The SimuLean Connect tool (Scene view Tools overlay, <b>Shift+C</b>): one way to wire every connection of a
    /// model. While it is active it owns the clicks of the Scene view (no Unity selection fights it):
    /// <list type="bullet">
    /// <item>drag from one object to another — or click one, then the other — to connect them. The kind is inferred
    /// (element → element flow, element → list push, list → element pull or combiner input, element ↔ team process /
    /// transport resources, element ↔ node location, node → node track — <b>Shift</b> for one-way —, team ↔ node home
    /// node, downtime ↔ element); a menu asks when more than one kind fits;</item>
    /// <item>aiming is forgiving: an object is picked anywhere in its on-screen bounds plus a margin (a marker within a
    /// minimum size, and first when it overlaps a meshed object; otherwise the nearest centre wins), and while
    /// connecting the line snaps to the nearest valid target within <see cref="ConnectAiming.MagnetPixels"/> — releasing
    /// or clicking there connects to it; invalid objects never attract (rules in <see cref="ConnectAiming"/>);</item>
    /// <item>a click (no drag) on an object selects it for the inspector <i>and</i> arms it as the source: the line
    /// follows the cursor until a click on another object connects (same options / menu as a drop). A click on the
    /// armed object again, on empty space, on an object that cannot connect, or <b>Esc</b> disarms;</item>
    /// <item>click a line to select it, <b>Delete</b> removes it; right-click a line for delete / reverse / owner;</item>
    /// <item>"Connect in order" (overlay, <c>Tools ▸ SimuLean</c>) chains the selected elements along the line's main axis (X or Z)
    /// (<see cref="ConnectInOrder"/>);</item>
    /// <item><b>Esc</b> cancels; a second Esc, Shift+C or the overlay's Done leaves the tool.</item>
    /// </list>
    /// The edits are the inspector fields (Undo-recorded); the overlay filters what is drawn and shows the legend.
    /// </summary>
    [EditorTool("SimuLean Connect")]
    public class SimuLeanConnectTool : EditorTool
    {
        private static GUIContent icon;

        private readonly List<Component> endpoints = new List<Component>();
        private readonly List<AimRect> rects = new List<AimRect>();
        private readonly List<Connection> shown = new List<Connection>();
        private readonly HashSet<Component> validTargets = new HashSet<Component>();

        private Component hoverEndpoint;   // under the cursor (pick area)
        private Component pressed;         // the object a drag may start from
        private Component armed;           // the source of a click-click connection
        private Component aimTarget;          // where a connection being made would land (magnet or hover)
        private int hoverConnection = -1;
        private Connection? selected;
        private bool dragging;
        private Vector2 mouseDownPos;

        private Component Source => dragging ? pressed : armed;
        private bool Connecting => Source != null;

        /// <summary>The last hint for the overlay (what a drop would do, or why it cannot).</summary>
        internal static string Status = "";

        private const string IdleHint = "Drag from one object to another, or click one then the other, to connect them.";

        public override GUIContent toolbarIcon
        {
            get
            {
                if (icon == null)
                {
                    var tex = EditorGUIUtility.IconContent("d_Linked").image ?? EditorGUIUtility.IconContent("Linked").image;
                    icon = new GUIContent("Connect", tex, "SimuLean Connect (Shift+C): drag between objects to connect them");
                }
                return icon;
            }
        }

        /// <summary>Activates the tool from a button elsewhere (inspector, SimuLean window): the Scene view gets the focus
        /// and says so, otherwise nothing seems to happen.</summary>
        public static void Activate()
        {
            ToolManager.SetActiveTool<SimuLeanConnectTool>();
            var view = SceneView.lastActiveSceneView;
            if (view == null) return;
            view.Focus();
            view.ShowNotification(new GUIContent("Connect: drag from one object to another"), 2.0);
            view.Repaint();
        }

        [Shortcut("SimuLean/Connect Tool", typeof(SceneView), KeyCode.C, ShortcutModifiers.Shift)]
        public static void Toggle()
        {
            if (ToolManager.activeToolType == typeof(SimuLeanConnectTool)) SimuLeanPlaceTool.ReturnFromMode();
            else ToolManager.SetActiveTool<SimuLeanConnectTool>();
        }

        public override void OnActivated()
        {
            Status = IdleHint;
            selected = null;
            SceneView.RepaintAll();
        }

        public override void OnWillBeDeactivated()
        {
            ResetConnecting();
            selected = null;
            Status = "";
            SceneView.RepaintAll();
        }

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView view)) return;
            Event evt = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);

            if (evt.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(id);   // own the clicks: no rectangle / object selection
                Refresh(view.camera);
            }

            switch (evt.type)
            {
                case EventType.MouseMove:
                    UpdateHover(evt.mousePosition);
                    if (armed != null) Status = DropHint(evt.shift);
                    window.Repaint();
                    break;

                case EventType.MouseDown when evt.button == 0 && !evt.alt:
                    UpdateHover(evt.mousePosition);
                    mouseDownPos = evt.mousePosition;
                    if (armed != null || hoverEndpoint != null)
                    {
                        pressed = armed != null ? null : hoverEndpoint;
                        dragging = false;
                        GUIUtility.hotControl = id;
                    }
                    else
                    {
                        selected = hoverConnection >= 0 ? shown[hoverConnection] : (Connection?)null;
                        Status = selected.HasValue
                            ? $"Selected: {Describe(selected.Value)} — Delete removes it, right-click for more."
                            : IdleHint;
                    }
                    evt.Use();
                    break;

                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (armed == null && pressed != null && !dragging && Vector2.Distance(evt.mousePosition, mouseDownPos) > 4f)
                    {
                        dragging = true;
                        selected = null;
                        CollectTargets(pressed);
                    }
                    if (Connecting)
                    {
                        UpdateHover(evt.mousePosition);
                        Status = DropHint(evt.shift);
                    }
                    evt.Use();
                    window.Repaint();
                    break;

                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    UpdateHover(evt.mousePosition);
                    if (dragging)
                    {
                        var from = pressed;
                        var to = aimTarget;
                        ResetConnecting();
                        Connect(from, to, evt.shift);
                    }
                    else if (armed != null) SecondClick(evt.mousePosition, evt.shift);
                    else if (pressed != null) Arm(pressed);
                    pressed = null;
                    dragging = false;
                    evt.Use();
                    window.Repaint();
                    break;

                case EventType.ContextClick:
                    UpdateHover(evt.mousePosition);
                    if (hoverConnection >= 0)
                    {
                        ConnectionMenu(shown[hoverConnection]);
                        evt.Use();
                    }
                    break;

                case EventType.KeyDown:
                    if ((evt.keyCode == KeyCode.Delete || evt.keyCode == KeyCode.Backspace) && selected.HasValue)
                    {
                        Remove(selected.Value);
                        evt.Use();
                    }
                    else if (evt.keyCode == KeyCode.Escape)
                    {
                        if (Connecting || pressed != null || selected.HasValue)
                        {
                            ResetConnecting();
                            selected = null;
                            GUIUtility.hotControl = 0;
                            Status = IdleHint;
                        }
                        else SimuLeanPlaceTool.ReturnFromMode();
                        evt.Use();
                    }
                    break;

                case EventType.Repaint:
                    Paint(evt.mousePosition);
                    break;
            }
        }

        // ── state ────────────────────────────────────────────────────────────

        private void Refresh(Camera cam)
        {
            endpoints.Clear();
            endpoints.AddRange(ConnectionModel.Endpoints());
            ConnectionDrawing.ScreenRects(endpoints, cam, rects);
            shown.Clear();
            foreach (var c in ConnectionModel.All())
                if (ConnectionModel.IsGroupShown(ConnectionModel.GroupOf(c.Kind))) shown.Add(c);
            if (selected.HasValue)
            {
                Connection? still = null;
                foreach (var c in shown) if (c.Same(selected.Value)) still = c;
                selected = still;
            }
            if ((armed != null || dragging) && Source == null) ResetConnecting();   // the source was deleted (Undo, hierarchy)
        }

        private void UpdateHover(Vector2 mouse)
        {
            if (rects.Count != endpoints.Count) ConnectionDrawing.ScreenRects(endpoints, Camera.current, rects);
            int hover = ConnectAiming.Pick(mouse, rects);
            hoverEndpoint = hover >= 0 ? endpoints[hover] : null;
            if (Connecting)
            {
                int t = ConnectAiming.DropTarget(mouse, rects, i => validTargets.Contains(endpoints[i]), endpoints.IndexOf(Source));
                aimTarget = t >= 0 ? endpoints[t] : null;
            }
            else aimTarget = null;
            hoverConnection = Connecting || hoverEndpoint != null ? -1 : ConnectionDrawing.PickConnection(mouse, shown);
            if (hoverConnection >= shown.Count) hoverConnection = -1;
        }

        private void CollectTargets(Component source)
        {
            validTargets.Clear();
            foreach (var e in endpoints)
                if (e != null && ConnectionModel.OptionsFor(source, e, false, out _).Count > 0) validTargets.Add(e);
        }

        private void ResetConnecting()
        {
            dragging = false;
            pressed = null;
            armed = null;
            aimTarget = null;
            validTargets.Clear();
        }

        // a click (no drag) on an object: it is selected for the inspector and armed as the source
        private void Arm(Component source)
        {
            Selection.activeGameObject = source.gameObject;
            selected = null;
            armed = source;
            CollectTargets(source);
            aimTarget = null;
            Status = DropHint(false);
        }

        // the click after arming: on the armed object again or where nothing is in reach it disarms, otherwise it
        // connects (or says why it cannot, and disarms)
        private void SecondClick(Vector2 mouse, bool oneWay)
        {
            var from = armed;
            int on = ConnectAiming.Pick(mouse, rects);
            var to = on >= 0 && endpoints[on] == from ? from : aimTarget;
            ResetConnecting();
            if (to == from || to == null)
            {
                Status = IdleHint;
                return;
            }
            Connect(from, to, oneWay);
        }

        private string DropHint(bool oneWay)
        {
            var source = Source;
            if (source == null) return IdleHint;
            string verb = dragging ? "Release" : "Click";
            if (aimTarget == null)
                return dragging
                    ? $"From '{source.name}' ({ConnectionModel.Kind(source)}): drop on or near a highlighted object."
                    : $"'{source.name}' ({ConnectionModel.Kind(source)}) armed: click a highlighted object to connect it — click it again, empty space or Esc to cancel.";
            var options = ConnectionModel.OptionsFor(source, aimTarget, oneWay, out string why);
            if (options.Count == 0) return why;
            if (options.Count == 1) return $"{verb}: {options[0].Label} — '{source.name}' → '{aimTarget.name}'.";
            return $"{verb} to choose: {string.Join(" / ", options.ConvertAll(o => o.Label))}.";
        }

        // ── edits ────────────────────────────────────────────────────────────

        private void Connect(Component from, Component to, bool oneWay)
        {
            var options = ConnectionModel.OptionsFor(from, to, oneWay, out string why);
            if (options.Count == 0)
            {
                Status = why;
                SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(why), 2.0);
                return;
            }
            string fromName = from.name, toName = to.name;
            if (options.Count == 1)
            {
                options[0].Apply();
                Status = $"Connected: {options[0].Label} — '{fromName}' → '{toName}'.";
                return;
            }
            var menu = new GenericMenu();
            foreach (var o in options)
            {
                var option = o;
                menu.AddItem(new GUIContent(option.Label), false, () =>
                {
                    option.Apply();
                    Status = $"Connected: {option.Label} — '{fromName}' → '{toName}'.";
                });
            }
            menu.ShowAsContext();
        }

        private void Remove(Connection c)
        {
            Status = $"Removed: {Describe(c)}.";
            ConnectionModel.Remove(c);
            selected = null;
            hoverConnection = -1;
        }

        private void ConnectionMenu(Connection c)
        {
            selected = c;
            var menu = new GenericMenu();
            menu.AddDisabledItem(new GUIContent(Describe(c)));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Delete"), false, () => Remove(c));
            if (ConnectionModel.CanReverse(c)) menu.AddItem(new GUIContent("Reverse"), false, () => { ConnectionModel.Reverse(c); selected = null; });
            else menu.AddDisabledItem(new GUIContent("Reverse"));
            menu.AddItem(new GUIContent($"Select '{c.Owner.name}' (holds it)"), false, () => Selection.activeObject = ((Component)c.Owner).gameObject);
            if (c.Owner != (Object)c.From) menu.AddItem(new GUIContent($"Select '{c.From.name}'"), false, () => Selection.activeGameObject = c.From.gameObject);
            if (c.Owner != (Object)c.To) menu.AddItem(new GUIContent($"Select '{c.To.name}'"), false, () => Selection.activeGameObject = c.To.gameObject);
            menu.ShowAsContext();
        }

        private static string Describe(Connection c) => $"{ConnectionModel.Label(c.Kind)}: '{c.From.name}' → '{c.To.name}'";

        // ── drawing ──────────────────────────────────────────────────────────

        private void Paint(Vector2 mouse)
        {
            for (int i = 0; i < shown.Count; i++)
                ConnectionDrawing.Draw(shown[i], i == hoverConnection, selected.HasValue && shown[i].Same(selected.Value));

            var source = Source;
            foreach (var e in endpoints)
                if (e != null && ConnectionModel.NeedsHandle(e))
                    ConnectionDrawing.DrawHandle(e, ConnectionModel.HandleColor(e), e == hoverEndpoint || e == source || e == aimTarget);

            if (source != null)
            {
                foreach (var t in validTargets) if (t != null) ConnectionDrawing.Ring(t, new Color(0.3f, 1f, 0.3f, 0.6f));
                ConnectionDrawing.Ring(source, Color.yellow, 1.2f);
                bool ok = aimTarget != null && validTargets.Contains(aimTarget);
                if (aimTarget != null) ConnectionDrawing.Ring(aimTarget, ok ? Color.green : Color.red, 1.35f, 5f);
                Vector3 from = ConnectionDrawing.Anchor(source);
                Vector3 to = aimTarget != null ? ConnectionDrawing.Anchor(aimTarget) : MouseOnPlane(mouse, from.y);
                Handles.color = aimTarget == null ? Color.yellow : ok ? Color.green : Color.red;
                Handles.DrawAAPolyLine(4f, from, to);
            }
            else if (hoverEndpoint != null)
                ConnectionDrawing.Ring(hoverEndpoint, Color.white);
        }

        private static Vector3 MouseOnPlane(Vector2 mouse, float y)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
            var plane = new Plane(Vector3.up, new Vector3(0f, y, 0f));
            return plane.Raycast(ray, out float d) ? ray.GetPoint(d) : ray.GetPoint(10f);
        }
    }

    /// <summary>The Connect tool's panel: legend and group filters, what is drawn when the tool is off, the hint.</summary>
    [Overlay(typeof(SceneView), "SimuLean Connections", true)]
    public class SimuLeanConnectOverlay : IMGUIOverlay, ITransientOverlay
    {
        public bool visible => ToolManager.activeToolType == typeof(SimuLeanConnectTool);

        public override void OnGUI()
        {
            GUILayout.Label("Show", EditorStyles.boldLabel);
            foreach (ConnectionGroup g in System.Enum.GetValues(typeof(ConnectionGroup)))
            {
                GUILayout.BeginHorizontal();
                var rect = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12));
                rect.y += 3;
                EditorGUI.DrawRect(rect, ConnectionModel.ColorOf(g));
                bool on = GUILayout.Toggle(ConnectionModel.IsGroupShown(g), " " + g);
                if (on != ConnectionModel.IsGroupShown(g)) ConnectionModel.SetGroupShown(g, on);
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(4);
            GUILayout.Label("When the tool is off", EditorStyles.boldLabel);
            bool idle = GUILayout.Toggle(ConnectionModel.ShowWhenIdle, " Draw connections");
            if (idle != ConnectionModel.ShowWhenIdle) ConnectionModel.ShowWhenIdle = idle;
            using (new EditorGUI.DisabledScope(!idle))
            {
                bool only = GUILayout.Toggle(ConnectionModel.OnlySelected, " Only of the selection");
                if (only != ConnectionModel.OnlySelected) ConnectionModel.OnlySelected = only;
            }
            GUILayout.Space(4);
            var wrap = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            int selectedElements = ConnectInOrder.SelectedElements().Count;
            using (new EditorGUI.DisabledScope(selectedElements < 2))
            {
                if (GUILayout.Button(new GUIContent(selectedElements >= 2 ? $"Connect {selectedElements} in order" : "Connect in order",
                        "Chains the selected elements with flow connections, ordered along the line's main axis (X or Z, whichever " +
                        "they spread over most). Select 2 or more.")))
                    ConnectInOrder.ConnectSelection();
            }
            GUILayout.Space(4);
            GUILayout.Label(SimuLeanConnectTool.Status, wrap, GUILayout.Width(220));
            GUILayout.Label("Drag, or click one object then another: connect — the line snaps to the nearest highlighted object " +
                            "(Shift: one-way track) · a click also selects; click it again, empty space or Esc: cancel · " +
                            "click line + Delete: remove · right-click line: menu · Esc: leave",
                            wrap, GUILayout.Width(220));
            if (GUILayout.Button("Done")) SimuLeanPlaceTool.ReturnFromMode();
        }
    }
}
