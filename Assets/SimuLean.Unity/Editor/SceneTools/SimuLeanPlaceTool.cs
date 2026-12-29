using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The SimuLean Place tool: moving, turning and looking round the floor in one tool, usable with a touchpad.
    /// <list type="bullet">
    /// <item><b>Move</b>: drag a selected object, or anywhere inside the ring round the selection, to slide it over the
    /// ground (its height kept). Over a selected object, moving always wins.</item>
    /// <item><b>Turn</b>: drag the ring's band (±<see cref="PlaceToolGeometry.RingBandPx"/> px) or one of its four knobs
    /// to turn the selection about the vertical through the pivot. The ring is sized on screen, always
    /// <see cref="PlaceToolGeometry.RingMarginPx"/> px outside the projected footprint, so it never covers the object; it
    /// is hidden while the selection is tiny on screen (turning stays in the context menu).</item>
    /// <item><b>Pan</b>: a left drag that starts elsewhere pans the Scene view like a map (the grabbed ground point stays
    /// under the cursor); with <b>Shift</b> only the ring's band and knobs are the tool's (Shift + drag is Unity's
    /// rectangle selection, Shift + click extends the selection), <b>Alt</b> + drag is Unity's orbit. A click without a
    /// drag (under <see cref="PlaceToolGeometry.DragThresholdPx"/> px) selects as Unity does: Ctrl / Shift toggles, a
    /// click on one of several selected objects keeps only it.</item>
    /// </list>
    /// Moves and turns snap — <see cref="MoveStep"/> metres and <see cref="AngleStep"/> degrees — unless <b>Ctrl</b> is held
    /// or snapping is off (<see cref="Snap"/>, per user). The cursor shows what a press will do. Right-click a selected
    /// object for its menu (turn by 90°, select all of its type, align in a row, distribute, connect, duplicate, delete,
    /// fit the floor). With <see cref="AutoActivate"/> (per user, on) the tool takes over from Unity's Move / Rotate /
    /// Transform tools while SimuLean objects are selected, and gives them back when the selection is something else.
    /// Edits are undoable.
    /// </summary>
    [EditorTool("SimuLean Place")]
    public class SimuLeanPlaceTool : EditorTool
    {
        public const float MoveStep = 0.5f;
        public const float AngleStep = 15f;
        private const string SnapPref = "SimuLean.PlaceSnap";
        private const string AutoPref = "SimuLean.PlaceAuto";
        private const float KnobDrawPx = 5f;

        /// <summary>Snap moves and turns (per user, on).</summary>
        public static bool Snap
        {
            get => EditorPrefs.GetBool(SnapPref, true);
            set => EditorPrefs.SetBool(SnapPref, value);
        }

        /// <summary>Use this tool instead of Unity's move / rotate tools while SimuLean objects are selected (per user, on).</summary>
        public static bool AutoActivate
        {
            get => EditorPrefs.GetBool(AutoPref, true);
            set => EditorPrefs.SetBool(AutoPref, value);
        }

        private static GUIContent icon;

        public override GUIContent toolbarIcon
        {
            get
            {
                if (icon == null)
                {
                    var tex = EditorGUIUtility.IconContent("d_MoveTool").image ?? EditorGUIUtility.IconContent("MoveTool").image;
                    icon = new GUIContent("Place", tex,
                        "SimuLean Place (Shift+P): drag an element (or inside its ring) to move it, drag the ring or a knob " +
                        "to turn it, drag empty floor to pan the view (Shift+drag: rectangle selection). Ctrl: no snapping; " +
                        "right-click an element for more.");
                }
                return icon;
            }
        }

        [Shortcut("SimuLean/Place Tool", typeof(SceneView), KeyCode.P, ShortcutModifiers.Shift)]
        public static void Activate() => ToolManager.SetActiveTool<SimuLeanPlaceTool>();

        // ── interaction state ────────────────────────────────────────────────

        private enum Mode { None, Move, Turn, Pan }

        private static readonly int ControlHint = "SimuLeanPlaceTool".GetHashCode();

        private readonly List<Transform> moving = new List<Transform>();
        private readonly List<Vector3> startPositions = new List<Vector3>();
        private readonly List<Quaternion> startRotations = new List<Quaternion>();
        private Mode mode;          // what the press in progress does
        private Mode hover;         // what a press at the cursor would do (cursor and highlight)
        private bool dragging;      // the press has passed the drag threshold
        private bool downOnSelected;
        private Vector2 downMouse;
        private Plane dragPlane;
        private Vector3 dragStart;
        private Vector3 turnPivot;
        private float lastBearing, turned;
        private Vector3 panGrab;
        private bool panOnGround;

        /// <summary>The ring as drawn this event: its pivot, world radius and screen outline / knobs (radius &lt; 0: none).</summary>
        private struct Ring
        {
            public Vector3 Pivot;
            public float Radius;
            public Vector2[] Screen;
            public Vector3[] KnobsWorld;
            public Vector2[] Knobs;
            public bool Visible => Radius > 0f && Screen != null;
            /// <summary>The selection's bounds on screen (GUI points): the selection under the cursor without a pick.</summary>
            public Rect Footprint;
            public bool HasFootprint;
        }

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView view)) return;
            Event e = Event.current;
            int id = GUIUtility.GetControlID(ControlHint, FocusType.Passive);
            if (mode != Mode.None && GUIUtility.hotControl != id && e.type == EventType.Layout) EndPress();

            Transform[] selected = Selection.GetTransforms(SelectionMode.TopLevel | SelectionMode.Editable);
            bool snap = Snap && !e.control;
            Ring ring = BuildRing(selected, view.camera);
            view.wantsMouseMove = true;

            // Escape cancels a move or turn in progress
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && GUIUtility.hotControl == id)
            {
                Restore();
                GUIUtility.hotControl = 0;
                EndPress();
                e.Use();
                return;
            }

            switch (e.GetTypeForControl(id))
            {
                // the tool is a control like any handle: over the selection and its ring it is at distance 0, elsewhere it
                // is the default control (panning), so a nearer handle of another editor (a network's edge buttons) wins;
                // with Shift it stays out of the way except on the ring
                case EventType.Layout:
                {
                    Mode at = Classify(e.mousePosition, e.shift, selected, ring, out _);
                    if (at == Mode.Pan) HandleUtility.AddDefaultControl(id);
                    else if (at != Mode.None) HandleUtility.AddControl(id, 0f);
                    break;
                }
                case EventType.MouseMove:
                {
                    Mode now = Classify(e.mousePosition, e.shift, selected, ring, out _);
                    if (now != hover) { hover = now; view.Repaint(); }
                    break;
                }
                case EventType.Repaint:
                    Draw(ring, view.camera);
                    Mode shown = mode != Mode.None ? mode : hover;
                    if (shown != Mode.None)
                        EditorGUIUtility.AddCursorRect(new Rect(Vector2.zero, view.position.size), CursorFor(shown));
                    break;
                case EventType.MouseDown when e.button == 0 && !e.alt && GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id:
                    if (Press(e, selected, ring, view)) { GUIUtility.hotControl = id; e.Use(); }
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    Drag(e, snap, view);
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id && e.button == 0:
                    if (!dragging && (mode == Mode.Pan || mode == Mode.Move) && !KeepsSelection(e))
                        ClickSelect(downMouse, e.shift || EditorGUI.actionKey);
                    GUIUtility.hotControl = 0;
                    EndPress();
                    e.Use();
                    break;
                case EventType.ContextClick when selected.Length > 0:
                {
                    GameObject hit = HandleUtility.PickGameObject(e.mousePosition, false);
                    if (hit == null || !IsSelected(hit, selected)) break;
                    ShowMenu(selected, Tools.handlePosition, ElementSelection.OwnerOf(hit));
                    e.Use();
                    break;
                }
                // anything else is Unity's (Shift rectangle selection, Alt orbit, right / middle buttons)
            }
        }

        // What a press at mouse would do: over a selected object move always wins, then the ring (band / knob turns,
        // inside moves), then panning. With Shift only the band and the knobs are the tool's: a Shift-drag elsewhere is
        // Unity's rectangle selection and a Shift-click extends the selection.
        // Only a press picks (HandleUtility.PickGameObject renders the scene for picking): on Layout and MouseMove — every
        // repaint of the Scene view — a pick ran inside the view's own rendering ("GUI Window tried to begin rendering…",
        // the view left grey), so there the selection under the cursor is its bounds on screen.
        private Mode Classify(Vector2 mouse, bool shift, Transform[] selected, Ring ring, out GameObject hit, bool pick = false)
        {
            hit = pick ? HandleUtility.PickGameObject(mouse, false) : null;
            bool onSelected = pick ? hit != null && IsSelected(hit, selected)
                                   : ring.HasFootprint && ring.Footprint.Contains(mouse);
            PlaceToolGeometry.RingHit r = ring.Visible ? PlaceToolGeometry.HitRing(mouse, ring.Screen, ring.Knobs)
                                                       : PlaceToolGeometry.RingHit.Outside;
            bool onBand = r == PlaceToolGeometry.RingHit.Band || r == PlaceToolGeometry.RingHit.Knob;
            if (shift) return onBand && !onSelected ? Mode.Turn : Mode.None;
            if (onSelected) return Mode.Move;
            if (onBand) return Mode.Turn;
            if (r == PlaceToolGeometry.RingHit.Inside) return Mode.Move;
            return Mode.Pan;
        }

        // A plain click on the only selected object keeps it (a press that did not become a move); on one of several
        // selected objects it reduces the selection to that one, and Ctrl / Cmd-click deselects it, as Unity does.
        private bool KeepsSelection(Event e) =>
            downOnSelected && !e.shift && !EditorGUI.actionKey && Selection.gameObjects.Length <= 1;

        private bool Press(Event e, Transform[] selected, Ring ring, SceneView view)
        {
            Mode m = Classify(e.mousePosition, e.shift, selected, ring, out GameObject hit, pick: true);
            if (m == Mode.None) return false;
            downMouse = e.mousePosition;
            downOnSelected = hit != null && IsSelected(hit, selected);
            dragging = false;
            switch (m)
            {
                case Mode.Move:
                    dragPlane = new Plane(Vector3.up, Tools.handlePosition);
                    if (!Raycast(dragPlane, e.mousePosition, out dragStart)) return false;
                    Capture(selected);
                    break;
                case Mode.Turn:
                    turnPivot = ring.Pivot;
                    dragPlane = new Plane(Vector3.up, turnPivot);
                    if (!Raycast(dragPlane, e.mousePosition, out Vector3 p)) return false;
                    lastBearing = PlaceToolGeometry.Bearing(turnPivot, p);
                    turned = 0f;
                    Capture(selected);
                    break;
                case Mode.Pan:
                    panOnGround = Raycast(new Plane(Vector3.up, Vector3.zero), e.mousePosition, out panGrab) &&
                                  Vector3.Distance(panGrab, view.camera.transform.position) < PanReach(view);
                    break;
            }
            mode = m;
            return true;
        }

        private void Drag(Event e, bool snap, SceneView view)
        {
            if (!dragging)
            {
                if (!PlaceToolGeometry.IsDrag(downMouse, e.mousePosition)) return;
                dragging = true;
            }
            switch (mode)
            {
                case Mode.Move:
                {
                    if (!Raycast(dragPlane, e.mousePosition, out Vector3 now)) break;
                    Vector3 delta = now - dragStart;
                    delta.y = 0f;
                    if (snap && moving.Count > 0)
                    {
                        // the first object lands on the grid; the others keep their offsets to it
                        Vector3 lead = startPositions[0] + delta;
                        delta = new Vector3(SnapTo(lead.x, MoveStep), lead.y, SnapTo(lead.z, MoveStep)) - startPositions[0];
                    }
                    Shift(delta);
                    break;
                }
                case Mode.Turn:
                {
                    if (!Raycast(dragPlane, e.mousePosition, out Vector3 now)) break;
                    float bearing = PlaceToolGeometry.Bearing(turnPivot, now);
                    turned += Mathf.DeltaAngle(lastBearing, bearing);   // incremental, so a drag can turn past 180°
                    lastBearing = bearing;
                    float yaw = snap ? SnapTo(turned, AngleStep) : turned;
                    Quaternion q = Quaternion.AngleAxis(yaw, Vector3.up);
                    Record("Turn");
                    for (int i = 0; i < moving.Count; i++)
                    {
                        if (moving[i] == null) continue;
                        moving[i].position = turnPivot + q * (startPositions[i] - turnPivot);
                        moving[i].rotation = q * startRotations[i];
                    }
                    break;
                }
                case Mode.Pan:
                    Pan(e, view);
                    break;
            }
        }

        // at each step, before the change: Unity keeps only what has changed when the event ends, and the first steps of a slow drag are still on the
        // same point of the grid. The steps of one drag are one Undo group.
        private void Record(string what) => Undo.RecordObjects(moving.FindAll(t => t != null).ToArray(), what);

        private void Shift(Vector3 delta)
        {
            Record("Place");
            for (int i = 0; i < moving.Count; i++)
                if (moving[i] != null) moving[i].position = startPositions[i] + delta;
        }

        /// <summary>The steps of a drag of <paramref name="objects"/>, each an offset from where they were.</summary>
        internal void DragBy(Transform[] objects, IEnumerable<Vector3> offsets, System.Action afterEach)
        {
            Capture(objects);
            foreach (var o in offsets) { Shift(o); afterEach(); }
        }

        // Pans like a map: the ground point grabbed at the press stays under the cursor. Moving the camera by a
        // horizontal offset moves the ground point under a fixed screen position by the same offset, so the offset is
        // exactly grab − now. Looking near the horizon the ground is too far for that; the view then follows the mouse
        // in screen space at the pivot's scale.
        private void Pan(Event e, SceneView view)
        {
            Camera cam = view.camera;
            float perPixel = WorldPerPixel(view.pivot, cam);
            if (perPixel <= 0f || float.IsNaN(perPixel) || float.IsInfinity(perPixel)) return;
            Vector2 d = e.delta;
            Vector3 screenShift = (-cam.transform.right * d.x + cam.transform.up * d.y) * perPixel;
            Vector3 shift = screenShift;
            if (panOnGround && Raycast(new Plane(Vector3.up, Vector3.zero), e.mousePosition, out Vector3 now) &&
                Vector3.Distance(now, cam.transform.position) < PanReach(view))
            {
                shift = panGrab - now;
                shift.y = 0f;
                // a ground point far down the view moves the camera far for a few pixels (and a pad drag sends
                // many small jumps): never move more than a few times what the screen-space pan would
                float cap = Mathf.Max(screenShift.magnitude * 3f, perPixel);
                if (shift.magnitude > cap) shift = shift.normalized * cap;
            }
            if (float.IsNaN(shift.x) || float.IsNaN(shift.z)) return;
            view.pivot += shift;
            view.Repaint();
        }

        private static float PanReach(SceneView view) => Mathf.Max(20f, view.cameraDistance * 5f);

        private void Capture(Transform[] selected)
        {
            moving.Clear(); startPositions.Clear(); startRotations.Clear();
            foreach (Transform t in selected) { moving.Add(t); startPositions.Add(t.position); startRotations.Add(t.rotation); }
        }

        private void Restore()
        {
            if (!dragging || (mode != Mode.Move && mode != Mode.Turn)) return;
            Record(mode == Mode.Move ? "Place" : "Turn");
            for (int i = 0; i < moving.Count; i++)
                if (moving[i] != null) { moving[i].position = startPositions[i]; moving[i].rotation = startRotations[i]; }
        }

        private void EndPress()
        {
            mode = Mode.None;
            dragging = false;
            moving.Clear(); startPositions.Clear(); startRotations.Clear();
        }

        // A click selects as Unity's does: the prefab root first, the object itself when that root is already the
        // selection; Ctrl / Cmd toggles; a click on nothing clears the selection.
        private static void ClickSelect(Vector2 mouse, bool toggle)
        {
            GameObject hit = HandleUtility.PickGameObject(mouse, true);
            if (hit != null && Selection.activeGameObject == hit && Selection.gameObjects.Length == 1)
                hit = HandleUtility.PickGameObject(mouse, false) ?? hit;
            if (!toggle) { Selection.activeGameObject = hit; return; }
            if (hit == null) return;
            var objects = new List<Object>(Selection.objects);
            GameObject owner = ElementSelection.OwnerOf(hit);
            if (objects.Remove(owner) || objects.Remove(hit)) Selection.objects = objects.ToArray();
            else { objects.Add(hit); Selection.objects = objects.ToArray(); }
        }

        private static bool IsSelected(GameObject hit, Transform[] selected)
        {
            for (Transform t = hit.transform; t != null; t = t.parent)
                if (System.Array.IndexOf(selected, t) >= 0) return true;
            return false;
        }

        private static bool Raycast(Plane plane, Vector2 mouse, out Vector3 point)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
            if (plane.Raycast(ray, out float d)) { point = ray.GetPoint(d); return true; }
            point = default;
            return false;
        }

        private static float SnapTo(float v, float step) => Mathf.Round(v / step) * step;

        private static MouseCursor CursorFor(Mode m) => m == Mode.Turn ? MouseCursor.RotateArrow
                                                       : m == Mode.Move ? MouseCursor.MoveArrow : MouseCursor.Pan;

        // ── the ring ─────────────────────────────────────────────────────────

        private static Vector3 Project(Vector3 world, Camera cam)
        {
            Vector2 gui = HandleUtility.WorldToGUIPoint(world);
            return new Vector3(gui.x, gui.y, cam.WorldToScreenPoint(world).z);
        }

        // World size of one GUI pixel at the point (0 when it is behind the camera).
        private static float WorldPerPixel(Vector3 at, Camera cam)
        {
            Vector3 a = Project(at, cam), b = Project(at + cam.transform.right, cam);
            if (a.z <= 0f || b.z <= 0f) return 0f;
            float px = Vector2.Distance(a, b);
            return px > 1e-4f ? 1f / px : 0f;
        }

        private static Ring BuildRing(Transform[] selected, Camera cam)
        {
            var ring = new Ring { Radius = -1f };
            if (selected.Length == 0 || cam == null) return ring;
            ring.Pivot = Tools.handlePosition;
            Bounds bounds = Footprint(selected);
            System.Func<Vector3, Vector3> project = p => Project(p, cam);
            ring.HasFootprint = ScreenRect(bounds, project, out ring.Footprint);
            ring.Radius = PlaceToolGeometry.RingRadius(ring.Pivot, PlaceToolGeometry.FootprintCorners(bounds, ring.Pivot.y), project);
            if (ring.Radius <= 0f) return ring;
            ring.Screen = PlaceToolGeometry.ProjectRing(ring.Pivot, ring.Radius, project);
            ring.KnobsWorld = PlaceToolGeometry.KnobPositions(ring.Pivot, ring.Radius);
            ring.Knobs = PlaceToolGeometry.Project(ring.KnobsWorld, project);
            if (ring.Knobs == null) ring.Screen = null;
            return ring;
        }

        // The screen rectangle of a box's corners in front of the camera (false when none is).
        private static bool ScreenRect(Bounds b, System.Func<Vector3, Vector3> project, out Rect rect)
        {
            rect = default;
            bool any = false;
            float minX = 0, minY = 0, maxX = 0, maxY = 0;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 p = project(c);
                if (p.z <= 0f) continue;
                if (!any) { minX = maxX = p.x; minY = maxY = p.y; any = true; }
                else { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y); }
            }
            if (any) rect = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return any;
        }

        // The selection's renderer bounds (a 1 m box round each pivot when it has none).
        private static Bounds Footprint(Transform[] selected)
        {
            Bounds? all = null;
            foreach (Transform t in selected)
            {
                Renderer[] renderers = t.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) Add(new Bounds(t.position, Vector3.one));
                foreach (Renderer r in renderers) Add(r.bounds);
            }
            return all ?? new Bounds(Tools.handlePosition, Vector3.one);

            void Add(Bounds b)
            {
                if (all == null) all = b;
                else { Bounds a = all.Value; a.Encapsulate(b); all = a; }
            }
        }

        private void Draw(Ring ring, Camera cam)
        {
            if (!ring.Visible) return;
            bool hot = mode == Mode.Turn || (mode == Mode.None && hover == Mode.Turn);
            Color baseColor = new Color(1f, 0.75f, 0.2f, hot ? 1f : 0.7f);
            Handles.color = baseColor;
            Handles.DrawWireDisc(ring.Pivot, Vector3.up, ring.Radius, hot ? 4f : 2f);
            foreach (Vector3 k in ring.KnobsWorld)
            {
                float size = WorldPerPixel(k, cam) * (hot ? KnobDrawPx + 1.5f : KnobDrawPx);
                if (size > 0f) Handles.DrawSolidDisc(k, -cam.transform.forward, size);
            }
        }

        // ── edits ────────────────────────────────────────────────────────────

        /// <summary>Turns <paramref name="selected"/> by <paramref name="yaw"/> degrees about the vertical through
        /// <paramref name="pivot"/> (undoable).</summary>
        public static void Turn(Transform[] selected, Vector3 pivot, float yaw, string undo)
        {
            if (Mathf.Approximately(yaw, 0f)) return;
            Undo.RecordObjects(selected, undo);
            Quaternion q = Quaternion.AngleAxis(yaw, Vector3.up);
            foreach (Transform t in selected)
            {
                t.position = pivot + q * (t.position - pivot);
                t.rotation = q * t.rotation;
            }
        }

        /// <summary>Puts <paramref name="selected"/> in a row (undoable): along X every one takes the Z of the first,
        /// along Z its X.</summary>
        public static void AlignInRow(Transform[] selected, bool alongX)
        {
            if (selected.Length < 2) return;
            Apply(selected, PlaceToolGeometry.AlignInRow(Positions(selected), 0, alongX), alongX ? "Align in Row (X)" : "Align in Row (Z)");
        }

        /// <summary>Spaces <paramref name="selected"/> evenly along their dominant axis between the two extreme ones (undoable).</summary>
        public static void DistributeEvenly(Transform[] selected)
        {
            if (selected.Length < 3) return;
            Apply(selected, PlaceToolGeometry.DistributeEvenly(Positions(selected)), "Distribute Evenly");
        }

        private static Vector3[] Positions(Transform[] ts)
        {
            var p = new Vector3[ts.Length];
            for (int i = 0; i < ts.Length; i++) p[i] = ts[i].position;
            return p;
        }

        private static void Apply(Transform[] ts, Vector3[] positions, string undo)
        {
            Undo.RecordObjects(ts, undo);
            for (int i = 0; i < ts.Length; i++) ts[i].position = positions[i];
        }

        /// <summary>The SimuLean component that makes <paramref name="go"/> an element or library tool, or null.</summary>
        public static MonoBehaviour ElementComponent(GameObject go)
        {
            foreach (MonoBehaviour c in go.GetComponents<MonoBehaviour>())
                if (c != null && IsSimuLeanType(c)) return c;
            return null;
        }

        /// <summary>Every active scene object carrying a component of exactly <paramref name="type"/>.</summary>
        public static GameObject[] AllOfType(System.Type type)
        {
            var result = new List<GameObject>();
            foreach (Object o in UnityCompat.FindAll(type, false))
                if (o is Component c && c.GetType() == type && c.gameObject.scene.IsValid() && !result.Contains(c.gameObject))
                    result.Add(c.gameObject);
            return result.ToArray();
        }

        private static string DisplayName(System.Type type)
        {
            var element = (SimuLeanElementAttribute)System.Attribute.GetCustomAttribute(type, typeof(SimuLeanElementAttribute));
            if (element != null) return element.DisplayName;
            var tool = (SimuLeanToolAttribute)System.Attribute.GetCustomAttribute(type, typeof(SimuLeanToolAttribute));
            if (tool != null) return tool.DisplayName;
            string name = type.Name.StartsWith("Unity") ? type.Name.Substring(5) : type.Name;
            return ObjectNames.NicifyVariableName(name);
        }

        /// <summary>The selected objects that can be moved, in the order they were selected.</summary>
        internal static Transform[] SelectedInOrder() => InSelectionOrder(Selection.GetTransforms(SelectionMode.TopLevel | SelectionMode.Editable));

        // An ordered selection, the order the objects were selected in, for "the first selected".
        private static Transform[] InSelectionOrder(Transform[] selected)
        {
            var ordered = new List<Transform>();
            foreach (GameObject go in Selection.gameObjects)
                if (System.Array.IndexOf(selected, go.transform) >= 0 && !ordered.Contains(go.transform)) ordered.Add(go.transform);
            foreach (Transform t in selected)
                if (!ordered.Contains(t)) ordered.Add(t);
            return ordered.ToArray();
        }

        private static void ShowMenu(Transform[] selected, Vector3 pivot, GameObject clicked)
        {
            Transform[] ordered = InSelectionOrder(selected);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Turn 90° Left"), false, () => Turn(selected, pivot, -90f, "Turn 90°"));
            menu.AddItem(new GUIContent("Turn 90° Right"), false, () => Turn(selected, pivot, 90f, "Turn 90°"));
            menu.AddItem(new GUIContent("Turn 180°"), false, () => Turn(selected, pivot, 180f, "Turn 180°"));
            menu.AddSeparator("");

            MonoBehaviour element = clicked != null ? ElementComponent(clicked) : null;
            if (element != null)
            {
                System.Type type = element.GetType();
                menu.AddItem(new GUIContent($"Select All '{DisplayName(type).Replace('/', '-')}'"), false,
                    () => Selection.objects = AllOfType(type));
            }
            else menu.AddDisabledItem(new GUIContent("Select All of This Type"));
            bool edit = SimuLeanMenu.CanEdit;
            AddIf(menu, "Align in Row (X)", edit && ordered.Length >= 2, () => AlignInRow(ordered, true));
            AddIf(menu, "Align in Row (Z)", edit && ordered.Length >= 2, () => AlignInRow(ordered, false));
            AddIf(menu, "Distribute Evenly", edit && ordered.Length >= 3, () => DistributeEvenly(ordered));
            menu.AddSeparator("");

            menu.AddItem(new GUIContent("Connect…"), false, SimuLeanConnectTool.Activate);
            menu.AddItem(new GUIContent("Duplicate"), false, () => EditorApplication.ExecuteMenuItem("Edit/Duplicate"));
            menu.AddItem(new GUIContent("Delete"), false, () => EditorApplication.ExecuteMenuItem("Edit/Delete"));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Snap to Grid"), Snap, () => Snap = !Snap);
            AddIf(menu, "Fit Floor to Model", edit, () => EditorApplication.ExecuteMenuItem(SimuLeanMenu.Root + "Fit Floor to Model"));
            menu.ShowAsContext();
        }

        private static void AddIf(GenericMenu menu, string label, bool enabled, GenericMenu.MenuFunction action)
        {
            if (enabled) menu.AddItem(new GUIContent(label), false, action);
            else menu.AddDisabledItem(new GUIContent(label));
        }

        // ── automatic activation ─────────────────────────────────────────────

        [InitializeOnLoadMethod]
        private static void Hook() => ElementSelection.Settled += OnSelectionChanged;

        private static bool activatedBySelection;

        private static void OnSelectionChanged()
        {
            if (!AutoActivate || EditorApplication.isPlayingOrWillChangePlaymode) return;
            bool ours = Selection.gameObjects.Length > 0;
            foreach (GameObject go in Selection.gameObjects)
                if (!go.scene.IsValid() || ElementSelection.OwnerOf(go) != go || !IsSimuLean(go)) { ours = false; break; }

            if (ours && IsUnityTransformTool())
            {
                ToolManager.SetActiveTool<SimuLeanPlaceTool>();
                activatedBySelection = true;
            }
            else if (!ours && activatedBySelection && ToolManager.activeToolType == typeof(SimuLeanPlaceTool))
            {
                activatedBySelection = false;
                Tools.current = Tool.Move;
            }
        }

        /// <summary>The tool to return to after a SimuLean mode (Connect): Place when the selection is SimuLean or empty
        /// (and <see cref="AutoActivate"/> is on), otherwise the previous persistent tool. Restoring the previous tool
        /// alone often lands on Unity's Transform tool, which is not where the user came from.</summary>
        public static void ReturnFromMode()
        {
            if (AutoActivate && SelectionIsSimuLeanOrEmpty())
            {
                ToolManager.SetActiveTool<SimuLeanPlaceTool>();
                activatedBySelection = true;   // so Unity's Move tool comes back when something else is selected later
            }
            else ToolManager.RestorePreviousPersistentTool();
        }

        internal static bool SelectionIsSimuLeanOrEmpty()
        {
            foreach (GameObject go in Selection.gameObjects)
                if (!go.scene.IsValid() || ElementSelection.OwnerOf(go) != go || !IsSimuLean(go)) return false;
            return true;
        }

        private static bool IsUnityTransformTool()
        {
            if (ToolManager.activeToolType == typeof(SimuLeanPlaceTool)) return false;
            return Tools.current == Tool.Move || Tools.current == Tool.Rotate || Tools.current == Tool.Transform;
        }

        private static bool IsSimuLean(GameObject go) => ElementComponent(go) != null;

        private static bool IsSimuLeanType(MonoBehaviour c)
        {
            System.Type type = c.GetType();
            return c is SElement || type.IsDefined(typeof(SimuLeanElementAttribute), true) ||
                   type.IsDefined(typeof(SimuLeanToolAttribute), true);
        }
    }
}
