using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Drawings;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>Lays a drawing of the plant under the model (<see cref="FloorPlanFromDrawing"/>): the person sees it, chooses its layers, checks how large it is and leaves out what lies far from the rest.</summary>
    public sealed class FloorPlanWindow : EditorWindow
    {
        internal const string Title = "Floor Plan from a Drawing", FolderKey = "SimuLean.FloorPlan.Folder";
        private const int PreviewPoints = 1000;
        private static readonly Color32 Paper = new Color32(244, 245, 247, 255), Ink = new Color32(33, 41, 56, 255), Marked = new Color32(226, 92, 20, 255);
        private static readonly Color Ruler = new Color(0.8f, 0.05f, 0.35f);

        // what a reload of the scripts keeps: the drawing is read again
        [SerializeField] private string file = "", unit = "";
        [SerializeField] private List<string> leftOut = new List<string>();
        [SerializeField] private double[] window = Array.Empty<double>();
        [SerializeField] private double metres;     // of a unit, when it was measured
        [SerializeField] private string said = "";
        [SerializeField] private MessageType kind;
        [SerializeField] private bool again;       // the file could not be read the last time

        private PlanDrawing drawing;
        private long written;
        private FloorPlanFromDrawing.Choices chosen;
        private PlanBox? extent, covers;            // what is chosen; what the preview shows
        private Texture2D preview;
        private Vector2 scroll, layerScroll;
        private Vector2? dragFrom;
        private (double x, double y)? live;         // where the second one would be with a click now
        private bool measuring;                     // the mouse on the preview measures; else it makes the rectangle
        private (double x, double y)? one, two;     // what is measured, in the drawing
        private double really;                      // the metres that the person says it is
        private string lit;                         // the layer whose lines stand out
        private Texture2D litLines;
        private PlanBox litCovers;
        private bool litFrames;                     // the preview does not show that layer: its own picture is what is seen
        private readonly Dictionary<string, Rect> drawn = new Dictionary<string, Rect>();
        private List<(string Picture, string Why)> before = new List<(string, string)>();
        private double tried;
        private FloorPlanUnderlay there;
        private string thereFrom;

        [MenuItem(SimuLeanMenu.Root + Title + "…", true)]
        private static bool CanOpen() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + Title + "…", priority = SimuLeanMenu.Scene + 3)]
        public static void Open()
        {
            var w = GetWindow<FloorPlanWindow>(Title);
            w.minSize = new Vector2(440, 620);
        }

        private void OnEnable()
        {
            wantsMouseMove = wantsMouseEnterLeaveWindow = true;
            if (file.Length > 0) EditorApplication.delayCall += () => { if (this != null && drawing == null) Restore(); };
            Undo.undoRedoPerformed += LookAtScene;
            LookAtScene();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= LookAtScene;
            if (preview != null) DestroyImmediate(preview);
            if (litLines != null) DestroyImmediate(litLines);
        }

        // it may have been saved again in the CAD program meanwhile
        private void OnFocus()
        {
            LookAtScene();
            // (not at once after a try: closing its progress bar gives the focus back)
            if (EditorApplication.timeSinceStartup - tried < 2 || file.Length == 0 || !File.Exists(file)) return;
            if (again || drawing != null && File.GetLastWriteTimeUtc(file).Ticks != written) Look(false);
        }

        private void LookAtScene()
        {
            var scene = SceneManager.GetActiveScene();
            there = FloorPlanFromDrawing.Of(scene);
            thereFrom = there != null ? Data.MiniJson.GetString(FloorPlanFromDrawing.NoteOf(there), "source") : null;
            try { before = FloorPlanFromDrawing.Before(scene); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { before.Clear(); }
            Repaint();
        }

        internal string Said => said;
        /// <summary>What is chosen of the drawing; null: there is none.</summary>
        internal FloorPlanFromDrawing.Choices Chosen => drawing == null ? null : chosen;

        // ── the drawing ──────────────────────────────────────────────────────

        internal void Take(string path)
        {
            file = path;
            Look(true);
        }

        /// <summary>The drawing of before a reload of the scripts, with what was chosen of it. Of one that could not be read, nothing was.</summary>
        internal void Restore() => Look(unit.Length == 0);

        /// <summary>Reads the file. <paramref name="fresh"/>: another drawing, which begins with its own unit and layers; else what was chosen stays, and so does the drawing
        /// that there was if the file cannot be read now, as while the CAD program is saving it.</summary>
        internal void Look(bool fresh)
        {
            if (fresh)
            {
                StandOut(null);
                drawing = null;
                Measure(false);
                // (a reload of the scripts would give them to this one, if it cannot be read now)
                (unit, metres, window) = ("", 0, Array.Empty<double>());
                leftOut.Clear();
            }
            again = false;
            (said, kind) = ("", MessageType.None);
            try
            {
                EditorUtility.DisplayProgressBar("SimuLean", "Reading " + Path.GetFileName(file), 0.5f);
                long when = File.GetLastWriteTimeUtc(file).Ticks;
                var read = DxfReader.Read(file);
                if (read.Layers.Count == 0) throw new FormatException("The drawing has no lines that a plan can show." + (read.LeftOut.Count > 0 ? " It has " + read.LeftOutInWords() + "." : "") + string.Concat(read.Notes.Select(n => " " + n)));
                LookAtScene();
                chosen = FloorPlanFromDrawing.Choices.For(read, Path.GetFileName(file), fresh ? there : null);
                if (fresh && there != null && thereFrom == chosen.Source) (said, kind) = ("It begins with what was chosen for the plan that is in the scene.", MessageType.Info);
                if (!fresh && unit.Length > 0)
                {
                    chosen.Unit = metres > 0 ? PlanUnit.Measured(metres) : PlanUnit.Named(unit) ?? chosen.Unit;
                    chosen.LeftOut.Clear();
                    chosen.LeftOut.UnionWith(leftOut);
                    chosen.Window = window.Length == 4 ? new PlanBox(window[0], window[1], window[2], window[3]) : (PlanBox?)null;
                }
                drawing = read;
                written = when;
                Show();
            }
            catch (Exception e) when (Expected(e))
            {
                again = !fresh;
                (said, kind) = drawing == null ? (e.Message, MessageType.Error)
                    : ("The drawing changed and cannot be read now; perhaps your CAD program is still saving it. What you see is the one of before. It is read again when you come back to this window. " + e.Message, MessageType.Warning);
            }
            finally { EditorUtility.ClearProgressBar(); tried = EditorApplication.timeSinceStartup; }
            Repaint();
        }

        private static bool Expected(Exception e) => e is FormatException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException || e is NotSupportedException || e is OutOfMemoryException;

        /// <summary>The size and the preview of what is chosen now.</summary>
        private void Show()
        {
            unit = chosen.Unit.Name;
            metres = chosen.Unit.IsMeasured ? chosen.Unit.Metres : 0;
            leftOut = chosen.LeftOut.ToList();
            window = chosen.Window is PlanBox w ? new[] { w.X0, w.Y0, w.X1, w.Y1 } : Array.Empty<double>();
            extent = chosen.Extent(drawing);
            notDrawn = drawing.LeftOutInWords(chosen.LeftOut);
            damaged = drawing.DamagedInWords(chosen.LeftOut);
            string stands = lit;
            StandOut(null);
            if (preview != null) DestroyImmediate(preview);
            covers = null;
            if (extent is PlanBox box)
            {
                var p = PlanPicture.Of(chosen.Layers(drawing), box, PreviewPoints, double.MaxValue, box.Longest / 3000);
                preview = Picture(p, Paper, Ink);
                covers = p.Covers;
            }
            StandOut(stands);
        }

        private static Texture2D Picture(PlanPicture p, Color32 none, Color32 line)
        {
            var points = new Color32[p.Grey.Length];
            for (int i = 0; i < points.Length; i++) points[i] = Color32.Lerp(none, line, p.Grey[i] / (float)PlanPicture.Line);
            var t = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(points);
            t.Apply(true);
            return t;
        }

        /// <summary>The lines of a layer stand out on the preview, also when it is not ticked; null: of none.</summary>
        internal void StandOut(string layer)
        {
            if (layer == lit) return;
            lit = layer;
            if (litLines != null) DestroyImmediate(litLines);
            var its = layer == null ? null : drawing.Layers.Where(l => l.Name == layer).ToList();
            if (its != null && its.Count > 0)
            {
                bool Has(PlanBox? part) => PlanDrawing.Extent(its, part) != null;
                // nothing of it where the preview looks, or nothing is chosen: it is seen in the whole drawing
                litFrames = !(extent is PlanBox e && Has(e));
                var box = litFrames ? PlanDrawing.Extent(drawing.Layers, Has(chosen.Window) ? chosen.Window : null).Value : extent.Value;
                var p = PlanPicture.Of(its, box, PreviewPoints, double.MaxValue, box.Longest / 250);
                litLines = Picture(p, new Color32(Marked.r, Marked.g, Marked.b, 0), Marked);
                litCovers = p.Covers;
            }
            Repaint();
        }

        // ── the scale ────────────────────────────────────────────────────────

        /// <summary>The preview measures between two places of the drawing, or goes back to its rectangle.</summary>
        internal void Measure(bool on)
        {
            measuring = on;
            one = two = live = null;
            dragFrom = null;
        }

        internal void Measure((double x, double y) from, (double x, double y) to)
        {
            measuring = true;
            (one, two) = (from, to);
            really = Math.Round(Measured, 3);
        }

        /// <summary>The metres between the two places, as the scale is now.</summary>
        internal double Measured => one is (double, double) a && two is (double, double) b ? Apart(a, b) * chosen.Unit.Metres : 0;
        /// <summary>The metres that the preview says: between the two places, or to where the mouse is when the second is not chosen yet.</summary>
        internal double Between => one is (double, double) a && (two ?? live) is (double, double) b ? Apart(a, b) * chosen.Unit.Metres : 0;
        private static double Apart((double x, double y) a, (double x, double y) b) => Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y));

        /// <summary>What was measured is this many metres: the scale of the drawing comes from it.</summary>
        internal void Scale(double said)
        {
            if (!(Measured > 0) || !(said > 0) || double.IsInfinity(said)) return;
            chosen.Unit = PlanUnit.Measured(chosen.Unit.Metres * said / Measured);
            really = said;
            Show();
        }

        // ── the window ───────────────────────────────────────────────────────

        /// <summary>Where a control was drawn the last time, in the window, by its text: for the tests, which press them as a person does.</summary>
        internal Rect Where(string control) => drawn[control];
        internal Vector2 Where(double x, double y) => OnScreen(x, y, drawn["the plan"], covers.Value);
        internal (string Layer, bool Seen) Lit => (lit, litLines != null);
        private void Drawn(string control) => Drawn(control, GUILayoutUtility.GetLastRect());
        private void Drawn(string control, Rect r) { if (Event.current.type == EventType.Repaint) drawn[control] = new Rect(GUIUtility.GUIToScreenPoint(r.position) - position.position, r.size); }

        private void OnGUI()
        {
            if (Event.current.type == EventType.MouseLeaveWindow && drawing != null) StandOut(null);
            if (Event.current.type == EventType.MouseMove) Repaint();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("The drawing of your plant (.dxf) under the model, to put each machine in its place. It is only a drawing: it does not change any result.", MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Drawing", file), new GUIContent(file.Length > 0 ? Path.GetFileName(file) : "none yet", file));
                if (GUILayout.Button("Choose…", GUILayout.Width(80))) EditorApplication.delayCall += Choose;
            }
            if (drawing == null)
            {
                if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
                EditorGUILayout.EndScrollView();
                return;
            }
            DrawPreview();
            DrawSize();
            DrawLayers();
            if (notDrawn.Length > 0) EditorGUILayout.LabelField("Not drawn, of these layers: " + notDrawn + ".", EditorStyles.wordWrappedMiniLabel);
            if (damaged.Length > 0) EditorGUILayout.HelpBox("Damaged in the file, and not drawn: " + damaged + ". Something of the plant may be missing. Save it as DXF again in your CAD program.", MessageType.Warning);
            foreach (string note in drawing.Notes) EditorGUILayout.HelpBox(note, MessageType.Warning);
            EditorGUILayout.HelpBox("The plan goes with the model when you export it. The plan of a real plant is often confidential: ask before you send it.", MessageType.Info);
            DrawPlace();
            EditorGUILayout.EndScrollView();
        }

        private string notDrawn = "", damaged = "";

        private void Choose()
        {
            if (this == null) return;
            string folder = file.Length > 0 ? Path.GetDirectoryName(file) : EditorPrefs.GetString(FolderKey, "");
            // the other kind is offered too: whoever has only that one is told what to do with it
            string picked = EditorUtility.OpenFilePanelWithFilters(Title, Directory.Exists(folder) ? folder : "", new[] { "Drawings", "dxf,dwg", "All files", "*" });
            if (string.IsNullOrEmpty(picked)) return;
            EditorPrefs.SetString(FolderKey, Path.GetDirectoryName(picked));
            Take(picked);
        }

        private void DrawPreview()
        {
            var area = GUILayoutUtility.GetRect(100, 4000, 240, 4000, GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(area, Paper);
            int id = GUIUtility.GetControlID(FocusType.Passive);
            bool other = litLines != null && litFrames;
            if (preview == null && !other) { GUI.Label(area, "Nothing is chosen", EditorStyles.centeredGreyMiniLabel); dragFrom = null; }
            else
            {
                var frame = other ? litLines : preview;
                PlanBox shown = other ? litCovers : covers.Value;
                float scale = Mathf.Min((area.width - 8) / frame.width, (area.height - 8) / frame.height);
                var at = new Rect(0, 0, frame.width * scale, frame.height * scale) { center = area.center };
                if (!other) { GUI.DrawTexture(at, preview, ScaleMode.StretchToFill); Drawn("the plan", at); }
                if (litLines != null)
                {
                    Vector2 low = OnScreen(litCovers.X0, litCovers.Y0, at, shown), high = OnScreen(litCovers.X1, litCovers.Y1, at, shown);
                    GUI.BeginClip(area);
                    GUI.DrawTexture(Rect.MinMaxRect(low.x - area.x, high.y - area.y, high.x - area.x, low.y - area.y), litLines, ScaleMode.StretchToFill);
                    GUI.EndClip();
                }
                EditorGUIUtility.AddCursorRect(area, measuring ? MouseCursor.Arrow : MouseCursor.Zoom);
                if (other) dragFrom = null; else if (measuring) Points(id, area, at, shown); else Drag(id, area, at, shown);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(measuring ? "Click on the two ends of something that you know: a door or, better, a long wall. To see a part larger, press the button again and drag a rectangle round it first."
                    : "To leave out what lies far from the plant, drag a rectangle round it.", EditorStyles.wordWrappedMiniLabel);
                bool now = GUILayout.Toggle(measuring, new GUIContent("Set by a Distance…", "Measures between two points of the plan: to check its size, or to give it the right one."), EditorStyles.miniButton, GUILayout.Width(120));
                Drawn("Set by a Distance…");
                if (now != measuring) Measure(now);
                using (new EditorGUI.DisabledScope(chosen.Window == null))
                    if (GUILayout.Button("Whole Drawing", EditorStyles.miniButton, GUILayout.Width(100))) { chosen.Window = null; Show(); }
            }
            if (measuring) DrawMeasured();
        }

        private void DrawMeasured()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                if (!(Measured > 0)) { GUILayout.Label("Nothing is measured yet.", EditorStyles.miniLabel); return; }
                GUILayout.Label($"It measures {Length(Measured)}. If it is not so, it is really", EditorStyles.label);
                really = EditorGUILayout.DoubleField(really, GUILayout.Width(70));
                Drawn("really");
                GUILayout.Label("m", GUILayout.Width(16));
                using (new EditorGUI.DisabledScope(!(really > 0)))
                {
                    bool set = GUILayout.Button("Set", GUILayout.Width(50));
                    Drawn("Set");
                    if (set) { GUI.FocusControl(null); Scale(really); }
                }
                GUILayout.FlexibleSpace();
            }
            if (!chosen.Unit.IsMeasured || !(PlanUnit.Near(chosen.Unit.Metres) is PlanUnit near) || !(extent is PlanBox box)) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"That is nearly {near.Name.ToLowerInvariant()}, and the drawing is probably in them: {FloorPlanFromDrawing.Said(box, near)}.", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Use " + near.Name, EditorStyles.miniButton, GUILayout.Width(120))) { chosen.Unit = near; Show(); }
            }
        }

        private static string Length(double m) => m.ToString(m >= 100 ? "#,##0.0" : m >= 0.1 ? "0.00" : "0.####", System.Globalization.CultureInfo.InvariantCulture) + " m";
        private static Vector2 OnScreen(double x, double y, Rect at, PlanBox shown) => new Vector2((float)(at.x + (x - shown.X0) / shown.Width * at.width), (float)(at.y + (shown.Y1 - y) / shown.Height * at.height));
        private static (double x, double y) InDrawing(Vector2 p, Rect at, PlanBox shown) => (shown.X0 + (p.x - at.x) / at.width * shown.Width, shown.Y1 - (p.y - at.y) / at.height * shown.Height);

        // two clicks, or one drag from end to end; each goes to the nearest end of a line, if there is one beside it
        private void Points(int id, Rect area, Rect at, PlanBox shown)
        {
            var e = Event.current;
            (double x, double y) Snapped()
            {
                var p = InDrawing(e.mousePosition, at, shown);
                return PlanDrawing.Nearest(chosen.Layers(drawing), p.x, p.y, 8 / at.width * shown.Width) ?? p;
            }
            void Second() { Measure(one.Value, Snapped()); if (!(Measured > 0)) two = null; }
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && area.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUI.FocusControl(null);
                    if (one == null || two != null) { (one, two, live) = (Snapped(), null, null); dragFrom = e.mousePosition; } else { Second(); dragFrom = null; }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseMove when one != null && two == null: live = Snapped(); break;
                case EventType.MouseDrag when GUIUtility.hotControl == id: live = Snapped(); Repaint(); e.Use(); break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    if (dragFrom is Vector2 from && (e.mousePosition - from).magnitude > 5) Second();
                    dragFrom = null;
                    e.Use();
                    Repaint();
                    break;
                case EventType.Repaint when one is (double, double) a:
                    var b = two ?? live ?? a;
                    Vector2 p0 = OnScreen(a.Item1, a.Item2, at, shown), p1 = OnScreen(b.x, b.y, at, shown);
                    GUI.BeginClip(area);
                    p0 -= area.position;
                    p1 -= area.position;
                    Handles.color = Ruler;
                    Handles.DrawAAPolyLine(4, p0, p1);
                    Handles.DrawSolidDisc(p0, Vector3.forward, 4);
                    Handles.DrawSolidDisc(p1, Vector3.forward, 4);
                    Handles.color = Color.white;
                    var text = new GUIContent(Length(Between));
                    Vector2 size = EditorStyles.boldLabel.CalcSize(text) + new Vector2(8, 2);
                    var label = new Rect((p0 + p1) / 2 + new Vector2(10, -size.y - 8), size);
                    label.x = Mathf.Clamp(label.x, 2, Mathf.Max(2, area.width - size.x - 2));
                    label.y = Mathf.Max(2, label.y);
                    EditorGUI.DrawRect(label, Ruler);
                    GUI.Label(label, text, White);
                    GUI.EndClip();
                    break;
            }
        }

        private static GUIStyle white;
        private static GUIStyle White => white ?? (white = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white }, hover = { textColor = Color.white } });

        private void Drag(int id, Rect area, Rect at, PlanBox shown)
        {
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && area.Contains(e.mousePosition): dragFrom = e.mousePosition; GUIUtility.hotControl = id; e.Use(); break;
                case EventType.MouseDrag when GUIUtility.hotControl == id: Repaint(); e.Use(); break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    if (dragFrom is Vector2 from && Mathf.Abs(e.mousePosition.x - from.x) > 5 && Mathf.Abs(e.mousePosition.y - from.y) > 5)
                    {
                        var (x0, y0) = InDrawing(from, at, shown);
                        var (x1, y1) = InDrawing(e.mousePosition, at, shown);
                        Keep(new PlanBox(x0, y0, x1, y1));
                    }
                    dragFrom = null;
                    e.Use();
                    Repaint();
                    break;
                case EventType.Repaint when dragFrom is Vector2 start && GUIUtility.hotControl == id:
                    var r = Rect.MinMaxRect(Mathf.Min(start.x, e.mousePosition.x), Mathf.Min(start.y, e.mousePosition.y), Mathf.Max(start.x, e.mousePosition.x), Mathf.Max(start.y, e.mousePosition.y));
                    Handles.DrawSolidRectangleWithOutline(r, new Color(0.15f, 0.45f, 0.9f, 0.12f), new Color(0.15f, 0.45f, 0.9f, 1));
                    break;
            }
        }

        /// <summary>Takes only what is inside a rectangle of the drawing; one with nothing in it changes nothing.</summary>
        internal void Keep(PlanBox box)
        {
            var before = chosen.Window;
            chosen.Window = box;
            if (chosen.Extent(drawing) == null) { chosen.Window = before; (said, kind) = ("There are no lines in that rectangle.", MessageType.Info); }
            else { (said, kind) = ("", MessageType.None); Show(); }
        }

        private GUIStyle large;

        private void DrawSize()
        {
            if (large == null) large = new GUIStyle(EditorStyles.boldLabel) { fontSize = 22, fixedHeight = 30, alignment = TextAnchor.MiddleLeft };
            EditorGUILayout.Space();
            GUILayout.Label(extent is PlanBox box ? FloorPlanFromDrawing.Said(box, chosen.Unit) : "—", large, GUILayout.Height(30));
            GUILayout.Label("Width × depth of the plan. Is that the size of your plant? The unit that a drawing says is often wrong: measure a door or a wall with Set by a Distance…", EditorStyles.wordWrappedMiniLabel);
            var units = chosen.Unit.IsMeasured ? new[] { chosen.Unit }.Concat(PlanUnit.All).ToList() : PlanUnit.All;
            int was = units.ToList().IndexOf(chosen.Unit), now = EditorGUILayout.Popup(new GUIContent("Drawn In", "The unit of the drawing. Only the size of the plan depends on it."), was, units.Select(u => new GUIContent(u.IsMeasured ? $"Set by a distance (1 unit is {u.Metres.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)} m)" : u.Name)).ToArray());
            if (now != was) { chosen.Unit = units[now]; Show(); }
            double longest = extent is PlanBox b ? b.Longest * chosen.Unit.Metres : 0;
            if (longest > 0 && !PlanUnit.Believable(longest)) EditorGUILayout.HelpBox(Unbelievable(extent.Value, longest), MessageType.Warning);
            else if (drawing.Unit == null && !chosen.Unit.IsMeasured) EditorGUILayout.HelpBox("The drawing does not say its unit. This one is supposed: check the size, or measure something that you know with Set by a Distance…", MessageType.Warning);
            else if (drawing.Unit != chosen.Unit) EditorGUILayout.LabelField(" ", drawing.Unit == null ? "The drawing does not say its unit." : $"The drawing says {drawing.Unit.Name.ToLowerInvariant()}.", EditorStyles.miniLabel);
        }

        internal static string Unbelievable(PlanBox box, double longest)
        {
            var others = PlanUnit.BelievableFor(box.Longest).Select(u => $"in {u.Name.ToLowerInvariant()}, {FloorPlanFromDrawing.Said(box, u)}").ToList();
            return (longest < 3 ? "That is very small for a plant: the unit is probably another." : "That is very large for a plant: the unit is probably another, or something lies far from the rest.")
                + (others.Count > 0 ? " It would be " + string.Join("; ", others) + "." : "") + " To be sure, measure something that you know with Set by a Distance…";
        }

        // the end of a long name tells more than its beginning, which those of one drawing often share
        private static string Fitting(string name, float width)
        {
            var style = EditorStyles.label;
            if (style.CalcSize(new GUIContent(name)).x <= width) return name;
            for (int keep = name.Length - 2; keep > 4; keep--)
            {
                int head = keep / 4;
                string s = name.Substring(0, head) + "…" + name.Substring(name.Length - (keep - head));
                if (style.CalcSize(new GUIContent(s)).x <= width) return s;
            }
            return name;
        }

        private void DrawLayers()
        {
            string over = null;
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"Layers ({drawing.Layers.Count(l => !chosen.LeftOut.Contains(l.Name))} of {drawing.Layers.Count})", EditorStyles.boldLabel);
                GUILayout.Label("pass over one to see its lines", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("All", EditorStyles.miniButtonLeft, GUILayout.Width(50))) { chosen.LeftOut.Clear(); Show(); }
                bool none = GUILayout.Button("None", EditorStyles.miniButtonRight, GUILayout.Width(50));
                Drawn("None");
                if (none) { chosen.LeftOut.UnionWith(drawing.Layers.Select(l => l.Name)); Show(); }
            }
            const float line = 18;
            int rows = drawing.Layers.Count;
            float high = Mathf.Min(rows, 8) * line + 4;
            layerScroll = EditorGUILayout.BeginScrollView(layerScroll, EditorStyles.helpBox, GUILayout.Height(high + 6));
            var all = GUILayoutUtility.GetRect(100, rows * line);
            // only those in view: a drawing may have hundreds
            for (int i = Mathf.Max(0, (int)(layerScroll.y / line)); i < rows && i * line < layerScroll.y + high + line; i++)
            {
                var layer = drawing.Layers[i];
                var r = new Rect(all.x, all.y + i * line, all.width, line);
                bool was = !chosen.LeftOut.Contains(layer.Name);
                float mouse = Event.current.mousePosition.y - layerScroll.y;
                if (r.Contains(Event.current.mousePosition) && mouse >= 0 && mouse <= high) over = layer.Name;
                if (layer.Name == lit && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, new Color(0.5f, 0.5f, 0.5f, 0.2f));
                Drawn(layer.Name, r);
                float room = r.width - (layer.Hidden ? 170 : 60);
                bool now = EditorGUI.ToggleLeft(new Rect(r.x, r.y, room, line), new GUIContent(Fitting(layer.Name, room - 22), layer.Name), was);
                GUI.Label(new Rect(r.xMax - 165, r.y, 165, line), (layer.Hidden ? "hidden in the drawing · " : "") + layer.Lines.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture), Right);
                if (now == was) continue;
                if (now) chosen.LeftOut.Remove(layer.Name); else chosen.LeftOut.Add(layer.Name);
                Show();
            }
            EditorGUILayout.EndScrollView();
            if (Event.current.type == EventType.MouseMove) StandOut(over);
        }

        private static GUIStyle right;
        private static GUIStyle Right => right ?? (right = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight });

        private void DrawPlace()
        {
            if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
            if (there != null) EditorGUILayout.LabelField($"It replaces the plan of the scene, '{there.name}'" + (string.IsNullOrEmpty(thereFrom) ? "." : $", made from {thereFrom}."), EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(extent == null || !SimuLeanMenu.CanEdit))
            {
                bool place = GUILayout.Button("Place It", GUILayout.Height(28));
                Drawn("Place It");
                if (place)
                {
                    Place();
                    GUIUtility.ExitGUI();
                }
            }
            foreach (var (_, why) in before) if (why != null) EditorGUILayout.LabelField("An earlier picture of the plan stays in the folder of the model: " + why, EditorStyles.wordWrappedMiniLabel);
            var unused = before.Where(p => p.Why == null).Select(p => p.Picture).ToList();
            if (unused.Count == 0) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(unused.Count == 1 ? "An earlier picture of the plan is still in the folder of the model, and would go with it." : $"{unused.Count} earlier pictures of the plan are still in the folder of the model, and would go with it.", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(new GUIContent("Remove", "To the system's bin: " + string.Join(", ", unused.Select(Path.GetFileName)) + ".\nUndo cannot show a plan whose picture was removed."), EditorStyles.miniButton, GUILayout.Width(70)))
                {
                    // (something may use one since they were looked for)
                    try { FloorPlanFromDrawing.Remove(FloorPlanFromDrawing.Unused(SceneManager.GetActiveScene()).Intersect(unused).ToList()); }
                    catch (IOException e) { (said, kind) = (e.Message, MessageType.Error); }
                    LookAtScene();
                    GUIUtility.ExitGUI();
                }
            }
        }

        internal FloorPlanUnderlay Place()
        {
            try
            {
                EditorUtility.DisplayProgressBar("SimuLean", "Drawing the plan", 0.5f);
                var plan = FloorPlanFromDrawing.Place(drawing, chosen, SceneManager.GetActiveScene(), out string told);
                Selection.activeGameObject = plan.gameObject;
                if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(plan.transform.TransformPoint(new Vector3(plan.drawingRect.center.x, 0, plan.drawingRect.center.y)), new Vector3(plan.drawingRect.width, 1, plan.drawingRect.height)), false);
                (said, kind) = told.Length > 0 ? ("It is in the scene. " + told, MessageType.Warning) : ("It is in the scene. Move or turn the object to match your machines; in Play, the key P hides it.", MessageType.Info);
                LookAtScene();
                return plan;
            }
            catch (Exception e) when (Expected(e) || e is UnityException) { (said, kind) = (e.Message, MessageType.Error); return null; }
            finally { EditorUtility.ClearProgressBar(); }
        }
    }
}
