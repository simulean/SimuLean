using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>The drawing of a <see cref="ModelMap"/>: boxes and lines, moved by dragging and zoomed with the wheel. What is
    /// chosen, marked or found is given to it; it changes nothing of the model.</summary>
    internal sealed class ModelMapView : VisualElement
    {
        // a painter's mesh has a limit of vertices, so the lines are shared out among several
        private const int LinesPerPainter = 120;

        private readonly VisualElement content = new VisualElement { usageHints = UsageHints.GroupTransform };
        private readonly List<VisualElement> painters = new List<VisualElement>();
        private readonly Dictionary<ModelMap.Node, VisualElement> boxes = new Dictionary<ModelMap.Node, VisualElement>();
        private ModelMap map;
        private float zoom = 1f;
        private Vector2 pan;
        private bool whole = true;   // whole: everything is kept in view until the user moves it
        private List<ModelMap.Node> waiting;   // to frame as soon as the view has a size
        private ModelMap.Node chosen;
        private HashSet<ModelMap.Node> marked = new HashSet<ModelMap.Node>(), lit;   // lit null = nothing dimmed

        private readonly Dictionary<ModelMap.Node, double> busy = new Dictionary<ModelMap.Node, double>();

        public event Action<ModelMap.Node> Chosen;

        /// <summary>The colours it is drawn in.</summary>
        public ModelMapTheme Theme { get => theme; set { theme = value; if (map != null) Colours(); } }
        private ModelMapTheme theme = ModelMapTheme.Dark;

        /// <summary>What is drawn now: everything, or what <see cref="Only"/> left.</summary>
        public HashSet<ModelMap.Node> Shown => new HashSet<ModelMap.Node>(boxes.Keys.Where(Drawn));

        public ModelMapView()
        {
            style.flexGrow = 1f;
            style.overflow = Overflow.Hidden;
            content.style.position = Position.Absolute;
            content.style.transformOrigin = new TransformOrigin(0, 0);
            Add(content);
            Vector2 last = default;
            bool moved = false;
            RegisterCallback<PointerDownEvent>(e => { last = e.position; moved = false; this.CapturePointer(e.pointerId); });
            RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!this.HasPointerCapture(e.pointerId)) return;
                Vector2 d = (Vector2)e.position - last;
                if (!moved && d.magnitude < 4f) return;   // a click with an unsteady hand
                moved = true;
                whole = false;
                last = e.position;
                pan += d;
                Place();
            });
            RegisterCallback<PointerUpEvent>(e =>
            {
                if (!this.HasPointerCapture(e.pointerId)) return;
                this.ReleasePointer(e.pointerId);
                if (!moved) Chosen?.Invoke(At(e.localPosition));
            });
            RegisterCallback<WheelEvent>(e =>
            {
                float to = Mathf.Clamp(zoom * Mathf.Pow(0.94f, e.delta.y), 0.05f, 2.5f);
                Vector2 at = e.localMousePosition;
                pan = at - (at - pan) * (to / zoom);
                zoom = to;
                whole = false;
                Place();
                Lines();
                e.StopPropagation();
            });
            RegisterCallback<GeometryChangedEvent>(_ => { if (whole || waiting != null) Frame(waiting); });
        }

        private ModelMap.Node At(Vector2 point)
        {
            Vector2 p = (point - pan) / zoom;
            return map?.Nodes.LastOrDefault(n => boxes[n].style.display != DisplayStyle.None && n.Box.Contains(p));
        }

        public void Show(ModelMap model)
        {
            map = model;
            chosen = null;
            marked.Clear();
            lit = null;
            content.Clear();
            painters.Clear();
            boxes.Clear();
            busy.Clear();
            for (int i = 0; i < map.Edges.Count; i += LinesPerPainter)
            {
                int from = i;
                var p = new VisualElement { pickingMode = PickingMode.Ignore };
                p.style.position = Position.Absolute;
                p.style.width = p.style.height = 1f;
                p.generateVisualContent += c => Paint(c.painter2D, from);
                painters.Add(p);
                content.Add(p);
            }
            foreach (var n in map.Nodes) { var b = Box(n); boxes[n] = b; content.Add(b); Text(b); }
            Arranged();
        }

        /// <summary>The boxes were given other places.</summary>
        public void Arranged()
        {
            foreach (var kv in boxes) { kv.Value.style.left = kv.Key.At.x; kv.Value.style.top = kv.Key.At.y; }
            Colours();
            Frame(null);
        }

        /// <summary>The chosen box, those a decision names and those a search found (null = no search).</summary>
        public void Mark(ModelMap.Node node, IEnumerable<ModelMap.Node> named, HashSet<ModelMap.Node> found)
        {
            chosen = node;
            marked = new HashSet<ModelMap.Node>(named);
            lit = found;
            Colours();
        }

        /// <summary>The share of time each one works, drawn along the foot of its box (none = the boxes as they are).</summary>
        public void Busy(IReadOnlyDictionary<ModelMap.Node, double> shares)
        {
            busy.Clear();
            foreach (var kv in shares) if (boxes.ContainsKey(kv.Key)) busy[kv.Key] = kv.Value;
            foreach (var kv in boxes)
            {
                kv.Value.Q("busy")?.RemoveFromHierarchy();
                kv.Value.style.paddingBottom = busy.ContainsKey(kv.Key) ? 5f : 0f;   // the text above the bar
                if (!busy.TryGetValue(kv.Key, out double share)) continue;
                var bar = new VisualElement { name = "busy", pickingMode = PickingMode.Ignore };
                bar.style.position = Position.Absolute;
                bar.style.left = bar.style.bottom = 0f;
                bar.style.height = 5f;
                bar.style.width = Length.Percent(100f * Mathf.Clamp01((float)share));
                bar.style.backgroundColor = ModelMapTheme.Of(Results.Charts.ChartPalette.StateColor(share > 0.9 ? "BLOCKED" : "PROCESSING"));
                kv.Value.Add(bar);
            }
            foreach (var b in boxes) Type(b.Key, b.Value);
        }

        private void Type(ModelMap.Node n, VisualElement box)
            => box.Q<Label>("type").text = busy.TryGetValue(n, out double share) ? $"{100 * share:0} % busy" : n.Type;

        /// <summary>Only <paramref name="shown"/> is drawn (null = everything).</summary>
        public void Only(HashSet<ModelMap.Node> shown)
        {
            foreach (var kv in boxes) kv.Value.style.display = shown == null || shown.Contains(kv.Key) ? DisplayStyle.Flex : DisplayStyle.None;
            Lines();
        }

        private bool Drawn(ModelMap.Node n) => boxes[n].style.display != DisplayStyle.None;

        /// <summary>The view on <paramref name="nodes"/> (null = all that is drawn).</summary>
        public void Frame(IEnumerable<ModelMap.Node> nodes)
        {
            whole = nodes == null;
            if (map == null) return;
            Rect view = contentRect;
            if (float.IsNaN(view.width) || view.width < 10f) { waiting = nodes?.ToList(); return; }
            waiting = null;
            var wanted = (nodes ?? map.Nodes).Where(Drawn).ToList();
            if (wanted.Count == 0) return;
            Rect b = ModelMap.Bounds(wanted);
            zoom = Mathf.Clamp(Mathf.Min(view.width / (b.width + 60f), view.height / (b.height + 60f)), 0.05f, nodes == null ? 1.2f : 1f);
            pan = view.size / 2f - b.center * zoom;
            Place();
            Lines();
        }

        /// <summary>Moves the view, at its zoom, when <paramref name="node"/> is out of it.</summary>
        public void Reveal(ModelMap.Node node)
        {
            if (float.IsNaN(contentRect.width) || contentRect.width < 10f) return;   // not on screen yet: the first framing shows everything
            Vector2 at = node.Box.center * zoom + pan;
            if (new Rect(20f, 20f, contentRect.width - 40f, contentRect.height - 40f).Contains(at)) return;
            pan = contentRect.size / 2f - node.Box.center * zoom;
            whole = false;
            Place();
        }

        private void Place()
        {
            content.style.translate = new Translate(pan.x, pan.y);
            content.style.scale = new Scale(new Vector3(zoom, zoom, 1f));
            // from afar only the names, larger: the type would not be read anyway
            bool far = zoom < 0.55f;
            if (far == fromAfar) return;
            fromAfar = far;
            foreach (var b in boxes.Values) Text(b);
        }

        private bool fromAfar;

        private void Text(VisualElement box)
        {
            box.Q("name").style.fontSize = fromAfar ? 19f : 12f;
            box.Q("type").style.display = fromAfar ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void Lines() { foreach (var p in painters) p.MarkDirtyRepaint(); }

        // ── boxes ────────────────────────────────────────────────────────────

        private static VisualElement Box(ModelMap.Node n)
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.width = ModelMap.Width;
            b.style.height = ModelMap.Height;
            b.style.borderLeftWidth = 4f;
            b.style.borderTopWidth = b.style.borderRightWidth = b.style.borderBottomWidth = 1f;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 3f;
            b.style.paddingLeft = 5f;
            b.style.paddingRight = 3f;
            b.style.justifyContent = Justify.Center;
            Label Line(string text, float size, float alpha)
            {
                var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
                l.style.fontSize = size;
                l.style.opacity = alpha;
                l.style.overflow = Overflow.Hidden;
                l.style.textOverflow = TextOverflow.Ellipsis;
                l.style.unityTextOverflowPosition = TextOverflowPosition.Middle;   // names often differ only at the end: "Weld 1", "Weld 2"
                l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0f;
                b.Add(l);
                return l;
            }
            var name = Line(n.Name, 12f, 1f);
            name.name = "name";
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            Line(n.Type, 10f, 1f).name = "type";
            // a decision of its own, or something to check: said on the box, since it is what the map is read for
            int own = n.Own, notes = n.Checks;
            if (own + notes > 0)
            {
                name.style.marginRight = 15f;
                var badge = Line(notes > 0 ? "!" : own.ToString(), 9f, 1f);
                badge.style.position = Position.Absolute;
                badge.style.right = badge.style.top = 2f;
                badge.style.minWidth = 13f;
                badge.style.height = 13f;
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.color = notes > 0 ? new Color(0.08f, 0.08f, 0.08f) : Color.white;
                badge.name = notes > 0 ? "note" : "badge";
            }
            return b;
        }

        private void Colours()
        {
            style.backgroundColor = ModelMapTheme.Of(theme.Back);
            foreach (var kv in boxes)
            {
                var s = kv.Value.style;
                bool on = kv.Key == chosen, named = marked.Contains(kv.Key);
                Color line = ModelMapTheme.Of(on ? theme.Chosen : named ? theme.Named : theme.Border);
                s.borderTopColor = s.borderRightColor = s.borderBottomColor = line;
                s.borderLeftColor = on || named ? line : ModelMapTheme.Of(theme.Kind(kv.Key.Kind));
                s.backgroundColor = ModelMapTheme.Of(theme.Box);
                kv.Value.Q("name").style.color = ModelMapTheme.Of(theme.Text);
                kv.Value.Q("type").style.color = ModelMapTheme.Of(theme.Muted);
                if (kv.Value.Q("badge") is VisualElement badge) badge.style.backgroundColor = ModelMapTheme.Of(theme.Badge);
                if (kv.Value.Q("note") is VisualElement note) note.style.backgroundColor = ModelMapTheme.Of(theme.Note);
                s.borderTopWidth = s.borderRightWidth = s.borderBottomWidth = on || named ? 3f : 1f;
                s.opacity = lit == null || on || named || lit.Contains(kv.Key) ? 1f : 0.22f;
            }
            Lines();
        }

        // ── lines ────────────────────────────────────────────────────────────

        private void Paint(Painter2D p, int first)
        {
            for (int i = first; i < Mathf.Min(first + LinesPerPainter, map.Edges.Count); i++)
            {
                var e = map.Edges[i];
                if (!Drawn(e.From) || !Drawn(e.To)) continue;
                bool ofChosen = chosen != null && (e.From == chosen || e.To == chosen);
                Color c = ModelMapTheme.Of(theme.Line(SceneConnections.GroupOf(e.Kind)));
                // the lines of the teams and the logic cross the whole drawing: faint until an end of theirs is chosen
                c.a = ofChosen ? 1f : chosen != null || lit != null ? 0.16f : ModelMap.IsFlow(e) ? 0.85f : theme.Faint;
                p.strokeColor = p.fillColor = c;
                p.lineWidth = Mathf.Max(ofChosen ? 2.5f : 1.5f, (ofChosen ? 2f : 1f) / zoom);
                var points = map.Path(e, out Vector2 way);
                Vector2 tip = points[points.Count - 1];
                p.BeginPath();
                p.MoveTo(points[0]);
                for (int k = 1; k < points.Count; k++) p.LineTo(points[k]);
                p.Stroke();
                float size = Mathf.Max(7f, 4.5f / zoom);
                Vector2 side = new Vector2(-way.y, way.x) * size * 0.5f;
                p.BeginPath();
                p.MoveTo(tip);
                p.LineTo(tip - way * size + side);
                p.LineTo(tip - way * size - side);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
