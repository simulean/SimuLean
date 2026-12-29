using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Logic;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The open model as a drawing: a box for each element, list, team, reaction and downtime and a line for each connection,
    /// placed as in the scene or by the flow. It holds nothing of its own — the objects and lines come from
    /// <see cref="SceneConnections"/>, the decisions from the <see cref="LogicReport"/> — and no position is kept, so a new
    /// element type appears with no code here.
    /// </summary>
    internal sealed class ModelMap
    {
        public const float Width = 150f, Height = 36f, GapX = 60f, GapY = 14f;

        public sealed class Node
        {
            public GameObject Object;
            public string Name, Kind, Type;
            /// <summary>Its decisions; null when the report could not be read or does not hold it.</summary>
            public LogicOwner Owner;
            public Vector2 At;   // the box's top left corner
            /// <summary>Items pass through it; the others (teams, reactions, downtimes) act on those that do.</summary>
            /// <summary>How many decisions of its own it has, and how many things to check: what its badge says.</summary>
            public int Own => Owner == null ? 0 : Owner.Decisions.Count(d => !d.IsDefault);
            public int Checks => Owner == null ? 0 : Owner.Notes.Count + Owner.Decisions.Count(d => d.Problem != null);
            public bool InFlow => Kind == "element" || Kind == "list";
            public Rect Box => new Rect(At, new Vector2(Width, Height));
        }

        public sealed class Edge
        {
            public Node From, To;
            public ConnectionKind Kind;
            /// <summary>It closes a loop of the flow: drawn round, against the direction of the rest.</summary>
            public bool Back;
        }

        public readonly List<Node> Nodes = new List<Node>();
        public readonly List<Edge> Edges = new List<Edge>();
        private bool byFlow;   // how it was last arranged: it decides the shape of the lines

        /// <summary>The open scenes' objects, their lines and, from <paramref name="report"/> (may be null), their decisions.</summary>
        public static ModelMap Read(LogicReport report)
        {
            var map = new ModelMap();
            var of = new Dictionary<Component, Node>();
            var first = new Dictionary<GameObject, Node>();   // what a transport node or another part of an object stands for
            var owners = report == null ? new Dictionary<(string, string), Queue<LogicOwner>>()
                : report.Owners.GroupBy(o => (o.Kind, o.Name)).ToDictionary(g => g.Key, g => new Queue<LogicOwner>(g));
            void Add(Component c)
            {
                string kind = KindOf(c);
                if (kind == null || of.ContainsKey(c)) return;
                // several of a name, as two reactions of one object: each its own
                LogicOwner owner = !owners.TryGetValue((kind, c.name), out var named) ? null : named.Count > 1 ? named.Dequeue() : named.Peek();
                var n = new Node { Object = c.gameObject, Name = c.name, Kind = kind, Type = LibraryName(c), Owner = owner };
                of[c] = n;
                if (!first.ContainsKey(c.gameObject)) first[c.gameObject] = n;
                map.Nodes.Add(n);
            }
            foreach (var e in UnityCompat.FindAllInHierarchyOrder<SElement>()) Add(e);
            foreach (var c in UnityCompat.FindAllInHierarchyOrder<MonoBehaviour>()) if (!(c is SElement)) Add(c);
            Node At(Component c) => of.TryGetValue(c, out var n) || first.TryGetValue(c.gameObject, out n) ? n : null;
            var seen = new HashSet<(Node, Node, ConnectionGroup)>();
            foreach (var c in SceneConnections.All())
            {
                Node from = At(c.From), to = At(c.To);
                if (from == null || to == null || from == to) continue;
                if (seen.Add((from, to, SceneConnections.GroupOf(c.Kind)))) map.Edges.Add(new Edge { From = from, To = to, Kind = c.Kind });
            }
            return map;
        }

        private static string KindOf(Component c)
            => c is SElement ? "element" : c is UnitySimList ? "list" : c is UnityResourceTeam ? "team"
             : c is UnityReaction ? "reaction" : c is UnityDowntime ? "downtime" : null;

        private static string LibraryName(Component c)
            => ((SimuLeanElementAttribute)Attribute.GetCustomAttribute(c.GetType(), typeof(SimuLeanElementAttribute)))?.DisplayName
            ?? ((SimuLeanToolAttribute)Attribute.GetCustomAttribute(c.GetType(), typeof(SimuLeanToolAttribute)))?.DisplayName ?? c.GetType().Name;

        public static bool IsFlow(Edge e)
        {
            var g = SceneConnections.GroupOf(e.Kind);
            return g == ConnectionGroup.Flow || g == ConnectionGroup.Lists;
        }

        /// <summary>Where an item can go from <paramref name="node"/>, in the order of the lines.</summary>
        public List<Node> After(Node node) => Edges.Where(e => e.From == node && IsFlow(e)).Select(e => e.To).Distinct().ToList();

        /// <summary>Where items come into the model: what has a way out and nothing before it.</summary>
        public List<Node> Entrances() => Nodes.Where(n => n.InFlow && After(n).Count > 0 && !Edges.Any(e => e.To == n && IsFlow(e))).ToList();

        /// <summary>The box round <paramref name="nodes"/>.</summary>
        public static Rect Bounds(IEnumerable<Node> nodes)
        {
            bool any = false;
            Rect r = default;
            foreach (var n in nodes)
            {
                r = any ? Rect.MinMaxRect(Mathf.Min(r.xMin, n.At.x), Mathf.Min(r.yMin, n.At.y), Mathf.Max(r.xMax, n.At.x + Width), Mathf.Max(r.yMax, n.At.y + Height)) : n.Box;
                any = true;
            }
            return r;
        }

        // ── lines ────────────────────────────────────────────────────────────

        /// <summary>The points of a line, from the border of one box to that of the other, and the direction it arrives in.</summary>
        public List<Vector2> Path(Edge e, out Vector2 way)
        {
            Rect a = e.From.Box, b = e.To.Box;
            var points = new List<Vector2>();
            void Curve(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
            {
                const int steps = 14;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps, u = 1f - t;
                    points.Add(u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3);
                }
            }
            Vector2 from = new Vector2(a.xMax, a.center.y), tip = new Vector2(b.xMin, b.center.y), bend = new Vector2(40f, 0f);
            if (byFlow && IsFlow(e) && e.Back && Mathf.Abs(a.y - b.y) < 6f * Height)   // round, under both
            {
                float under = Mathf.Max(a.yMax, b.yMax) + 24f;
                Curve(from, from + bend, new Vector2(a.xMax + 40f, under), new Vector2(a.center.x, under));
                Curve(new Vector2(b.center.x, under), new Vector2(b.xMin - 40f, under), tip - bend, tip);
                way = Vector2.right;
            }
            else if (byFlow && IsFlow(e) && !e.Back && a.xMax < b.xMin)
            {
                bend.x = Mathf.Max(30f, (tip.x - from.x) * 0.5f);
                Curve(from, from + bend, tip - bend, tip);
                way = Vector2.right;
            }
            else   // straight: teams and logic, as in the scene, or to the row below
            {
                way = (b.center - a.center).normalized;
                points.Add(Border(a, way));
                points.Add(Border(b, -way));
            }
            return points;
        }

        // where the way out of a box's middle crosses its border
        private static Vector2 Border(Rect r, Vector2 way)
        {
            float x = Mathf.Abs(way.x) < 1e-4f ? float.MaxValue : r.width / 2f / Mathf.Abs(way.x), y = Mathf.Abs(way.y) < 1e-4f ? float.MaxValue : r.height / 2f / Mathf.Abs(way.y);
            return r.center + way * Mathf.Min(x, y);
        }

        // ── by the flow ──────────────────────────────────────────────────────

        /// <summary>Left to right along the flow: each element one column after the last that feeds it, a loop's way back
        /// left out of the count; a long flow goes on in the row below, and separate flows one under another; teams, reactions and downtimes below what they act on.</summary>
        public void ArrangeByFlow()
        {
            byFlow = true;
            var flow = Nodes.Where(n => n.InFlow).ToList();
            var index = new Dictionary<Node, int>();
            for (int i = 0; i < flow.Count; i++) index[flow[i]] = i;
            var links = Edges.Where(e => IsFlow(e) && index.ContainsKey(e.From) && index.ContainsKey(e.To)).ToList();
            var outs = new List<Edge>[flow.Count];
            var ins = new List<Edge>[flow.Count];
            for (int i = 0; i < flow.Count; i++) { outs[i] = new List<Edge>(); ins[i] = new List<Edge>(); }
            foreach (var e in links) { e.Back = false; outs[index[e.From]].Add(e); ins[index[e.To]].Add(e); }

            var order = Forward(flow, index, outs, ins);   // marks the lines that close a loop
            var column = new int[flow.Count];
            foreach (int i in order)
                foreach (var e in outs[i])
                    if (!e.Back) column[index[e.To]] = Mathf.Max(column[index[e.To]], column[i] + 1);

            var parts = Parts(flow.Count, links, index).Where(p => p.Count > 1).OrderByDescending(p => p.Count).Select(p => Columns(p, column, index, outs, ins)).ToList();
            var alone = Enumerable.Range(0, flow.Count).Where(i => outs[i].Count + ins[i].Count == 0).ToList();
            int across = Across(parts, alone.Count);
            var bands = new List<List<Node>>();
            foreach (var part in parts)
                for (int first = 0; first < part.Count; first += across)
                {
                    var band = part.Skip(first).Take(across).ToList();
                    int most = band.Max(c => c.Count);
                    for (int x = 0; x < band.Count; x++)
                        for (int k = 0; k < band[x].Count; k++)
                            flow[band[x][k]].At = new Vector2(x * PitchX, (k + (most - band[x].Count) / 2f) * PitchY);
                    bands.Add(band.SelectMany(c => c).Select(i => flow[i]).ToList());
                }
            if (alone.Count > 0)
            {
                for (int k = 0; k < alone.Count; k++) flow[alone[k]].At = new Vector2(k % across * PitchX, k / across * PitchY);
                bands.Add(alone.Select(i => flow[i]).ToList());
            }
            Stack(bands, across * PitchX);
        }

        private const float PitchX = Width + GapX, PitchY = Height + GapY;

        // A long flow goes on in the row below, as a text does: the number of columns with which the whole drawing is seen
        // largest in a window rather wider than high.
        private static int Across(List<List<List<int>>> parts, int alone)
        {
            const float shape = 1.6f;
            int best = 6;
            float size = float.MaxValue;
            int most = Mathf.Max(6, parts.Select(p => p.Count).DefaultIfEmpty(0).Max());
            for (int n = 6; n <= most; n++)
            {
                float height = (alone + n - 1) / n * PitchY;
                foreach (var p in parts)
                    for (int first = 0; first < p.Count; first += n)
                        height += (p.Skip(first).Take(n).Max(c => c.Count) + 1) * PitchY;
                float needed = Mathf.Max(n * PitchX / shape, height);
                if (needed < size) { size = needed; best = n; }
            }
            return best;
        }

        // Depth first from what nothing feeds: a line to an element still open closes a loop. Returns the elements so that
        // every line not marked goes forward.
        private static List<int> Forward(List<Node> flow, Dictionary<Node, int> index, List<Edge>[] outs, List<Edge>[] ins)
        {
            var state = new byte[flow.Count];   // 0 not seen, 1 open, 2 done
            var done = new List<int>();
            var stack = new Stack<(int node, int next)>();
            foreach (int root in Enumerable.Range(0, flow.Count).OrderBy(i => ins[i].Count == 0 ? 0 : 1))
            {
                if (state[root] != 0) continue;
                state[root] = 1;
                stack.Push((root, 0));
                while (stack.Count > 0)
                {
                    var (i, k) = stack.Pop();
                    if (k == outs[i].Count) { state[i] = 2; done.Add(i); continue; }
                    stack.Push((i, k + 1));
                    int to = index[outs[i][k].To];
                    if (state[to] == 1) outs[i][k].Back = true;
                    else if (state[to] == 0) { state[to] = 1; stack.Push((to, 0)); }
                }
            }
            done.Reverse();
            return done;
        }

        private static List<List<int>> Parts(int count, List<Edge> links, Dictionary<Node, int> index)
        {
            var parent = Enumerable.Range(0, count).ToArray();
            int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            foreach (var e in links) parent[Root(index[e.From])] = Root(index[e.To]);
            return Enumerable.Range(0, count).GroupBy(Root).Select(g => g.ToList()).ToList();
        }

        // The columns of one connected flow, each ordered so that lines cross little (a box at the mean of its neighbours, a
        // few passes to and fro).
        private static List<List<int>> Columns(List<int> part, int[] column, Dictionary<Node, int> index, List<Edge>[] outs, List<Edge>[] ins)
        {
            var columns = part.GroupBy(i => column[i]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
            var place = new Dictionary<int, float>();
            void Number(List<int> c) { for (int k = 0; k < c.Count; k++) place[c[k]] = k - (c.Count - 1) / 2f; }
            foreach (var c in columns) Number(c);
            for (int pass = 0; pass < 8; pass++)
            {
                bool forward = pass % 2 == 0;
                foreach (var c in forward ? columns : Enumerable.Reverse(columns))
                {
                    float Mean(int i)
                    {
                        var near = forward ? ins[i].Where(e => !e.Back).Select(e => place[index[e.From]]) : outs[i].Where(e => !e.Back).Select(e => place[index[e.To]]);
                        return near.DefaultIfEmpty(place[i]).Average();
                    }
                    var sorted = c.OrderBy(Mean).ToList();   // stable: equal means keep their order
                    c.Clear();
                    c.AddRange(sorted);
                    Number(c);
                }
            }
            return columns;
        }

        // The bands one under another, each followed by the teams, reactions and downtimes that act mostly on it, as near as
        // they fit to the middle of what they act on.
        private void Stack(List<List<Node>> bands, float width)
        {
            var near = Edges.Where(e => !IsFlow(e)).SelectMany(e => new[] { (e.From, e.To), (e.To, e.From) }).ToLookup(p => p.Item1, p => p.Item2);
            var bandOf = new Dictionary<Node, int>();
            for (int b = 0; b < bands.Count; b++) foreach (var n in bands[b]) bandOf[n] = b;
            var helpers = Nodes.Where(n => !n.InFlow).OrderBy(n => n.Kind, StringComparer.Ordinal).ToLookup(n =>
                near[n].Where(bandOf.ContainsKey).GroupBy(m => bandOf[m]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).DefaultIfEmpty(Mathf.Max(0, bands.Count - 1)).First());
            float top = 0f;
            for (int b = 0; b < Mathf.Max(1, bands.Count); b++)
            {
                if (b < bands.Count)
                {
                    Rect r = Bounds(bands[b]);
                    foreach (var n in bands[b]) n.At += new Vector2(0f, top - r.yMin);
                    top += r.height + GapY * 2f;
                }
                var rows = new List<List<float>>();   // the left sides of the boxes of each row
                foreach (var n in helpers[b])
                {
                    float wanted = near[n].Where(m => bandOf.TryGetValue(m, out int of) && of == b).Select(m => m.At.x).DefaultIfEmpty(0f).Average();
                    for (int row = 0; ; row++)
                    {
                        if (row == rows.Count) rows.Add(new List<float>());
                        bool Free(float x) => x > -1f && x + Width < Mathf.Max(width, PitchX) + 1f && rows[row].All(o => Mathf.Abs(o - x) >= Width + GapY);
                        var free = new[] { wanted }.Concat(rows[row].SelectMany(o => new[] { o - Width - GapY, o + Width + GapY })).Where(Free).OrderBy(x => Mathf.Abs(x - wanted)).ToList();
                        if (free.Count == 0 || (Mathf.Abs(free[0] - wanted) > 2.5f * PitchX)) continue;
                        rows[row].Add(free[0]);
                        n.At = new Vector2(free[0], top + row * PitchY);
                        break;
                    }
                }
                top += rows.Count * PitchY + Height;
            }
        }

        // ── as in the scene ──────────────────────────────────────────────────

        /// <summary>From above, as the scene has them, at the scale that leaves room for the boxes; those that would still
        /// overlap are moved apart. What has no place of its own in a layout goes below.</summary>
        public void ArrangeAsScene()
        {
            byFlow = false;
            foreach (var e in Edges) e.Back = false;
            var placed = Nodes.Where(n => n.Kind == "element").ToList();
            var at = placed.Select(n => new Vector2(n.Object.transform.position.x, -n.Object.transform.position.z)).ToList();
            var gaps = new List<float>();
            for (int i = 0; i < at.Count; i++)
            {
                float d = float.MaxValue;
                for (int j = 0; j < at.Count; j++) if (j != i) d = Mathf.Min(d, (at[i] - at[j]).magnitude);
                if (d < float.MaxValue && d > 0.01f) gaps.Add(d);
            }
            gaps.Sort();
            float scale = gaps.Count == 0 ? 1f : (Width + GapX) / gaps[gaps.Count / 2];
            if (at.Count > 1)
            {
                // a few elements close together would spread the rest too far to be read: no more than some boxes' room for each
                float w = at.Max(p => p.x) - at.Min(p => p.x), h = at.Max(p => p.y) - at.Min(p => p.y), longest = Mathf.Max(w, h);
                float area = Mathf.Max(w, longest / 4f) * Mathf.Max(h, longest / 4f);
                if (area > 0.01f) scale = Mathf.Min(scale, Mathf.Sqrt(3.5f * at.Count * PitchX * PitchY / area));
            }
            for (int i = 0; i < placed.Count; i++) placed[i].At = at[i] * scale;
            Separate(placed);
            // the lists: between those that use them, which is where their items pass
            var lists = Nodes.Where(n => n.Kind == "list").ToList();
            foreach (var l in lists)
            {
                var users = Edges.Where(e => e.From == l || e.To == l).Select(e => e.From == l ? e.To : e.From).Where(n => n.Kind == "element").ToList();
                l.At = users.Count == 0 ? Bounds(placed).min - new Vector2(0f, 2f * Height) : new Vector2(users.Average(n => n.At.x), users.Average(n => n.At.y));
            }
            var all = placed.Concat(lists).ToList();
            Separate(all);
            if (all.Count > 0) { Vector2 corner = Bounds(all).min; foreach (var n in all) n.At -= corner; }
            Stack(all.Count > 0 ? new List<List<Node>> { all } : new List<List<Node>>(), Bounds(all).width);
        }

        private static void Separate(List<Node> nodes)
        {
            nodes = nodes.ToList();
            for (int pass = 0; pass < 400; pass++)
            {
                bool moved = false;
                nodes.Sort((a, b) => a.At.x.CompareTo(b.At.x));
                for (int i = 0; i < nodes.Count; i++)
                    for (int j = i + 1; j < nodes.Count; j++)
                    {
                        Vector2 d = nodes[j].At - nodes[i].At;
                        if (d.x > 2f * (Width + GapY)) break;   // from here on all are to the right
                        float x = Width + GapY - Mathf.Abs(d.x), y = Height + GapY - Mathf.Abs(d.y);
                        if (x <= 0.01f || y <= 0.01f) continue;
                        // along the shorter way out; boxes at the same place go one under another
                        Vector2 push = x < y ? new Vector2(d.x < 0f ? -x : x, 0f) : new Vector2(0f, d.y < 0f ? -y : y);
                        nodes[i].At -= push / 2f;
                        nodes[j].At += push / 2f;
                        moved = true;
                    }
                if (!moved) return;
            }
        }

        /// <summary><paramref name="node"/> and what a line joins to it.</summary>
        public HashSet<Node> Neighbours(Node node)
        {
            var near = new HashSet<Node> { node };
            foreach (var e in Edges) { if (e.From == node) near.Add(e.To); if (e.To == node) near.Add(e.From); }
            return near;
        }
    }
}
