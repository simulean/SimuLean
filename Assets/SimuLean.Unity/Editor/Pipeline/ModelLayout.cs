using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The layout of a model on the floor, for the agent commands: an element's footprint (the floor
    /// area of its own renderers), the footprints that overlap, and what a picture of the model frames — the elements, the
    /// transport network's nodes, the teams' members (their edit-mode previews) and the objects without a mesh (lists,
    /// downtimes, reactions), never the floor or decoration. Read-only.
    /// </summary>
    internal static class ModelLayout
    {
        /// <summary>Two footprints overlapping by less than this (m, in either direction) only touch.</summary>
        public const float OverlapTolerance = 0.1f;

        // ── footprints ───────────────────────────────────────────────────────

        /// <summary>The renderers that draw <paramref name="go"/> itself: its children's too, except those of another
        /// element under it, of the floor, of a view's hidden objects (<see cref="IsHiddenView"/>) and lines / trails /
        /// particles (disabled ones left out).</summary>
        internal static IEnumerable<Renderer> OwnRenderers(GameObject go)
        {
            var self = go.GetComponent<SElement>();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!IsShape(r)) continue;
                if (IsHiddenView(r.transform, go.transform)) continue;
                if (self != null && r.GetComponentInParent<SElement>() != self) continue;   // a nested element's
                if (r.GetComponentInParent<SimuLeanFloor>() != null) continue;
                if (UnderDecoration(r.transform, go.transform)) continue;   // dress placed under it, not its body
                yield return r;
            }
        }

        /// <summary>An object a view builds and hides from the hierarchy (it or a parent below <paramref name="root"/> has
        /// <c>HideInHierarchy</c>): a flow element's pipe runs to the next element, drawn but no part of its body.</summary>
        internal static bool IsHiddenView(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if ((t.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0) return true;
            return false;
        }

        // a renderer under decoration placed as a child of the element (a dip tank's modules under its Delay, lamps): not the
        // element's own shape — its station model (the Model child) is
        private static bool UnderDecoration(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (t.name != StationModel.ModelChild && t.name != StationModel.AtItsSizeChild && SimuLeanCommands.IsDecoration(t.gameObject)) return true;
            return false;
        }

        /// <summary>A renderer that draws a shape: on, and not a line, a trail or particles.</summary>
        internal static bool IsShape(Renderer r)
            => r != null && r.enabled && !(r is LineRenderer) && !(r is TrailRenderer) && !(r is ParticleSystemRenderer);

        /// <summary>A shape that may stand in the way or hold something up: also no text (a label over an object).</summary>
        internal static bool IsSolid(Renderer r) => IsShape(r) && r.GetComponent<TextMesh>() == null;

        /// <summary>The world bounds of <paramref name="go"/>'s own renderers (<see cref="OwnRenderers"/>). Null when it
        /// has none (a replenisher, a milk run without a model).</summary>
        public static Bounds? BoundsOf(GameObject go)
        {
            Bounds? b = null;
            foreach (var r in OwnRenderers(go))
                if (b == null) b = r.bounds; else { var x = b.Value; x.Encapsulate(r.bounds); b = x; }
            return b;
        }

        /// <summary>An element's footprint: its size on the floor [width along X, depth along Z] in metres (0.1 m), or null.</summary>
        public static float[] SizeOf(GameObject go)
        {
            var b = BoundsOf(go);
            return b == null ? null : new[] { R1(b.Value.size.x), R1(b.Value.size.z) };
        }

        /// <summary>A footprint as it stands on the floor: a rectangle turned with its object (its own X and Z axes), and
        /// the height it spans. A conveyor turned 45° covers its own strip, not the square around it.</summary>
        internal readonly struct Footprint
        {
            /// <summary>The rectangle's centre on the floor (world x, z).</summary>
            public readonly Vector2 Center;
            /// <summary>The object's turn about the vertical (degrees) and its own X and Z axes on the floor.</summary>
            public readonly float Yaw;
            public readonly Vector2 AxisX, AxisZ;
            /// <summary>Half its length along its own X and half its depth along its own Z (m).</summary>
            public readonly Vector2 Half;
            public readonly float MinY, MaxY;

            public Footprint(Vector2 center, float yaw, Vector2 half, float minY, float maxY)
            {
                Center = center; Yaw = yaw; Half = half; MinY = minY; MaxY = maxY;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                Vector3 x = rot * Vector3.right, z = rot * Vector3.forward;
                AxisX = new Vector2(x.x, x.z);
                AxisZ = new Vector2(z.x, z.z);
            }

            /// <summary>Its sides run along the world's X and Z (a turn of 0°, 90°, 180°…).</summary>
            public bool Aligned
            {
                get
                {
                    float r = Mathf.Repeat(Yaw, 90f);
                    return r < 0.5f || r > 89.5f;
                }
            }

            /// <summary>Its four corners on the floor, each pulled in by <paramref name="inset"/> (m) along both axes.</summary>
            public Vector2[] Corners(float inset = 0f)
            {
                float hx = Mathf.Max(0f, Half.x - inset), hz = Mathf.Max(0f, Half.y - inset);
                return new[] { Center - AxisX * hx - AxisZ * hz, Center + AxisX * hx - AxisZ * hz,
                               Center + AxisX * hx + AxisZ * hz, Center - AxisX * hx + AxisZ * hz };
            }

            /// <summary>The interval its rectangle covers along the unit axis <paramref name="n"/>.</summary>
            public (float min, float max) Along(Vector2 n)
            {
                float c = Vector2.Dot(Center, n);
                float r = Half.x * Mathf.Abs(Vector2.Dot(AxisX, n)) + Half.y * Mathf.Abs(Vector2.Dot(AxisZ, n));
                return (c - r, c + r);
            }

            /// <summary>A world point (x, z) in its own frame: along its X and along its Z from its centre.</summary>
            public Vector2 Local(Vector2 p) => new Vector2(Vector2.Dot(p - Center, AxisX), Vector2.Dot(p - Center, AxisZ));
        }

        /// <summary>The footprint of <paramref name="go"/>'s own renderers in its own frame (turned by its rotY); null
        /// without renderers.</summary>
        internal static Footprint? FootprintOf(GameObject go) => FootprintOf(go.transform, OwnRenderers(go));

        /// <summary>The footprint of <paramref name="renderers"/> in the frame of <paramref name="frame"/> (its position and
        /// turn about the vertical): each renderer's local box turned into that frame (a skinned mesh: its world box).</summary>
        internal static Footprint? FootprintOf(Transform frame, IEnumerable<Renderer> renderers)
        {
            float yaw = frame.eulerAngles.y;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 ax = rot * Vector3.right, az = rot * Vector3.forward, o = frame.position;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            bool any = false;
            foreach (var r in renderers)
            {
                any = true;
                bool skinned = r is SkinnedMeshRenderer;
                var lb = skinned ? r.bounds : r.localBounds;
                var m = r.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? lb.min.x : lb.max.x, (i & 2) == 0 ? lb.min.y : lb.max.y, (i & 4) == 0 ? lb.min.z : lb.max.z);
                    var w = skinned ? c : m.MultiplyPoint3x4(c);
                    float u = Vector3.Dot(w - o, ax), v = Vector3.Dot(w - o, az);
                    u0 = Mathf.Min(u0, u); u1 = Mathf.Max(u1, u); v0 = Mathf.Min(v0, v); v1 = Mathf.Max(v1, v);
                    y0 = Mathf.Min(y0, w.y); y1 = Mathf.Max(y1, w.y);
                }
            }
            if (!any) return null;
            Vector3 centre = o + ax * ((u0 + u1) * 0.5f) + az * ((v0 + v1) * 0.5f);
            return new Footprint(new Vector2(centre.x, centre.z), yaw, new Vector2((u1 - u0) * 0.5f, (v1 - v0) * 0.5f), y0, y1);
        }

        /// <summary>The footprints that overlap on the floor — <see cref="LayoutCheck.Overlaps"/>, the same check and scope
        /// as <c>simulean_model section=layout</c>: the elements and team members of the active scene, or under
        /// <paramref name="root"/> (or of <paramref name="scene"/>: a moved object's) — one plain sentence each; with <paramref name="involving"/>, only the pairs naming one
        /// of those (a team member counts as its team).</summary>
        public static List<string> Overlaps(GameObject root = null, ICollection<string> involving = null, Scene? scene = null, ICollection<GameObject> wholes = null)
            => LayoutCheck.Overlaps(LayoutCheck.Of(root, bodiesOnly: true, scene: scene))
                          .Where(p => p.Names(involving) && !(wholes?.Any(p.Within) ?? false))
                          .Select(p => p.Text.TrimEnd('.') + MoveOne)
                          .ToList();

        private const string MoveOne = ": move one of them (its footprint is in simulean_model section=layout; a team member stands at its home node, " +
                                       "else at the team's position).";

        /// <summary>The same overlaps, a line per cause: the elements that stand on one another (three or more, each on another of them) together,
        /// and the rest by who overlaps with whom; with how many and the largest. The first line says what to do.</summary>
        public static List<string> OverlapsByCause(IEnumerable<LayoutCheck.Problem> overlaps)
        {
            var all = overlaps.ToList();
            // the elements joined by their overlaps
            var heap = new Dictionary<GameObject, HashSet<GameObject>>();
            HashSet<GameObject> Of(GameObject go) => heap.TryGetValue(go, out var with) ? with : heap[go] = new HashSet<GameObject> { go };
            bool Elements(LayoutCheck.Problem p) => p.Severity == LayoutCheck.Severity.Error;   // a member's is a warning
            foreach (var p in all.Where(Elements))
            {
                var one = Of(p.Sources[0]);
                var other = Of(p.Sources[1]);
                if (one == other) continue;
                one.UnionWith(other);
                foreach (var go in other) heap[go] = one;
            }
            var lines = new List<string>();
            foreach (var cause in all.GroupBy(p => Elements(p) && Of(p.Sources[0]).Count > 2 ? (object)Of(p.Sources[0])
                         : string.CompareOrdinal(p.Objects[0], p.Objects[1]) <= 0 ? (p.Objects[0], p.Objects[1]) : (p.Objects[1], p.Objects[0])))
            {
                string most = cause.OrderByDescending(p => p.Amount).First().Text.TrimEnd('.');
                if (cause.Key is HashSet<GameObject> on)
                    lines.Add($"{on.Count} elements stand on one another ({TravelEffects.Names(on.Select(go => go.name).OrderBy(n => n, System.StringComparer.Ordinal))}), the most: {most}");
                else if (cause.Key is (string a, string b))
                    lines.Add(cause.Count() == 1 ? most : $"'{a}' and '{b}' overlap {cause.Count()} times, the most: {most}");
            }
            return lines.Select((line, i) => line + (i == 0 ? MoveOne : ".")).ToList();
        }

        // the members' edit-mode previews of every team in the open scenes, with their team
        private static IEnumerable<(GameObject go, Bounds? b, UnityResourceTeam team)> MemberPreviews()
        {
            foreach (var t in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                var preview = t.transform.Find(TeamMemberPreviews.Child);
                if (preview == null) continue;
                foreach (Transform m in preview) yield return (m.gameObject, BoundsOf(m.gameObject), t);
            }
        }

        // ── who a renderer belongs to ────────────────────────────────────────

        private static readonly List<MonoBehaviour> ownerBuffer = new List<MonoBehaviour>();

        /// <summary>The SimuLean object <paramref name="t"/> belongs to, in one walk up its parents (the nearest wins): an
        /// element, a team (its member previews too), a transport node or network, a list, downtime, reaction, floor zone or
        /// sign, a floor plan, a building-kit piece or a SimuLean floor; null for anything else (decoration, the scene's
        /// own objects). The floor test, the layout and the view check's occluders all read ownership here.</summary>
        internal static MonoBehaviour OwnerOf(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                t.GetComponents(ownerBuffer);
                foreach (var c in ownerBuffer)
                    if (c is SElement || c is UnityResourceTeam || c is UnityTransportNode || c is UnityTransportNetwork
                        || c is UnitySimList || c is UnityDowntime || c is UnityReaction || c is UnityFloorZone || c is UnitySign
                        || c is FloorPlanUnderlay || c is ModularAssetBehaviour || c is SimuLeanFloor)
                        return c;
            }
            return null;
        }

        /// <summary>Where a team placed without a position goes (at the origin its members would stand on an element):
        /// in front of the model (−Z, where the elements' fronts face), 3 m beyond the nearest footprint of the elements and
        /// teams, at the model's left edge; the origin when the scene has no element. <paramref name="except"/> = the team being
        /// placed (its own place and members left out).</summary>
        public static Vector3 FreeSpotForTeam(UnityResourceTeam except = null)
        {
            TeamMemberPreviews.EnsureAll();
            Bounds? all = null;
            void Add(Bounds? b) { if (b == null) return; if (all == null) all = b; else { var x = all.Value; x.Encapsulate(b.Value); all = x; } }
            foreach (var e in Elements()) Add(BoundsOf(e) ?? new Bounds(e.transform.position, Vector3.one));
            foreach (var m in MemberPreviews()) if (except == null || m.team != except) Add(m.b);
            foreach (var t in UnityCompat.FindAll<UnityResourceTeam>())
                if (t != null && t != except && t.gameObject.activeInHierarchy) Add(new Bounds(t.transform.position, Vector3.one));
            if (all == null) return Vector3.zero;
            return new Vector3(R1(all.Value.min.x + 1f), 0f, R1(all.Value.min.z - 3f));
        }

        /// <summary>The tools of the model's logic that have no footprint but a place in a picture (a capture draws them as
        /// markers): lists, downtimes and reactions. Their position means nothing to a run, so one placed without a position
        /// goes beside the model (<see cref="FreeSpotForTool"/>; at the origin they would sit on an element). Other tools
        /// keep the position given: a transport node, a sign or a floor zone mean their place; data, study and analysis tools
        /// are not drawn.</summary>
        public static bool IsMarkerTool(Type type)
            => typeof(UnitySimList).IsAssignableFrom(type) || typeof(UnityDowntime).IsAssignableFrom(type)
               || typeof(UnityReaction).IsAssignableFrom(type);

        /// <summary>Spacing of the tools placed beside the model (m).</summary>
        public const float ToolSpacing = 2f;

        /// <summary>Where a list, downtime or reaction placed without a position goes: behind the model (+Z, the
        /// teams go in front), 3 m beyond the far edge of the elements' footprints, in a row from the model's left edge,
        /// <see cref="ToolSpacing"/> apart — the first spot no other such tool, transport node or team stands on (within 1 m;
        /// a list would land on a node); from the origin when the scene has no element. <paramref name="except"/> =
        /// the tool being placed.</summary>
        public static Vector3 FreeSpotForTool(GameObject except = null)
        {
            Bounds? all = null;
            foreach (var e in Elements())
            {
                var b = BoundsOf(e) ?? new Bounds(e.transform.position, Vector3.one);
                if (all == null) all = b; else { var x = all.Value; x.Encapsulate(b); all = x; }
            }
            var taken = MarkerTools().Where(c => c.gameObject != except).Select(c => c.transform.position)
                .Concat(UnityCompat.FindAll<UnityTransportNode>().Where(n => n != null && n.gameObject.activeInHierarchy).Select(n => n.transform.position))
                .Concat(UnityCompat.FindAll<UnityResourceTeam>().Where(t => t != null && t.gameObject.activeInHierarchy).Select(t => t.transform.position))
                .ToList();
            float x0 = all == null ? 0f : R1(all.Value.min.x + 1f), z0 = all == null ? 0f : R1(all.Value.max.z + 3f);
            for (int i = 0; ; i++)
            {
                var spot = new Vector3(x0 + i * ToolSpacing, 0f, z0);
                if (!taken.Any(p => new Vector2(p.x - spot.x, p.z - spot.z).magnitude < 1f)) return spot;
            }
        }

        // the lists, downtimes and reactions of the open scenes
        private static IEnumerable<Component> MarkerTools()
            => UnityCompat.FindAll<UnitySimList>().Cast<Component>().Concat(UnityCompat.FindAll<UnityDowntime>())
                          .Concat(UnityCompat.FindAll<UnityReaction>())
                          .Where(c => c != null && c.gameObject.activeInHierarchy);

        /// <summary>The model's elements in the open scenes (or under <paramref name="root"/>).</summary>
        public static List<GameObject> Elements(GameObject root = null)
            => UnityCompat.FindAllInHierarchyOrder<SElement>()
                          .Where(e => e != null && e.gameObject.activeInHierarchy && (root == null || e.transform.IsChildOf(root.transform)))
                          .Select(e => e.gameObject).ToList();

        /// <summary>Adds to each element of a <c>simulean_model</c> answer (its <c>elements</c>, matched by name) where it
        /// stands, <c>at</c> [x, z], and its footprint, <c>size</c> [width, depth] in metres (none without a renderer).</summary>
        public static void AddFootprints(IDictionary<string, object> description, GameObject root = null)
        {
            if (!(description.TryGetValue("elements", out var list) && list is System.Collections.IEnumerable entries)) return;
            var byName = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var go in Elements(root)) if (!byName.ContainsKey(go.name)) byName[go.name] = go;
            foreach (var entry in entries)
            {
                if (!(entry is IDictionary<string, object> e) || !(e.TryGetValue("name", out var n) && n is string name)) continue;
                if (!byName.TryGetValue(name, out var go)) continue;
                // after the name and type, before the (long) parameters
                var rest = e.Where(kv => kv.Key != "name" && kv.Key != "type").ToList();
                e.TryGetValue("type", out var type);
                e.Clear();
                e["name"] = name;
                if (type != null) e["type"] = type;
                e["at"] = new[] { R1(go.transform.position.x), R1(go.transform.position.z) };
                var size = SizeOf(go);
                if (size != null) e["size"] = size;
                foreach (var kv in rest) e[kv.Key] = kv.Value;
            }
        }

        // ── flow order ───────────────────────────────────────────────────────

        /// <summary>Each object's stage along the flow: the most flow steps from a start (an object nothing flows into) on
        /// any path, through lists and milk runs too, the steps back up the flow left out (a rework loop, a cycle: an edge to
        /// an object still open in a depth-first walk from the starts) — so a station two lines merge into stands after both
        /// of them. An object the flow does not reach takes the stage of the nearest one it does; without any flow, the
        /// stages follow +X (the flow direction of the layout rule) in 2 m steps. Shared by the automatic tour (its areas in
        /// flow order) and the layout section of <c>simulean_model</c> (each row's <c>stage</c>, and which flow steps go
        /// forward). <paramref name="connections"/> = the scene's connections when the caller has them (null: read here).</summary>
        internal static Dictionary<GameObject, int> FlowStages(List<GameObject> objects, List<Connection> connections = null)
        {
            var next = new Dictionary<GameObject, List<GameObject>>();
            var incoming = new HashSet<GameObject>();
            var nodes = new List<GameObject>();
            var known = new HashSet<GameObject>();
            void Node(GameObject g) { if (known.Add(g)) nodes.Add(g); }
            foreach (var c in connections ?? SceneConnections.All())
            {
                if (!c.IsValid || !IsForwardFlow(c.Kind)) continue;
                GameObject a = c.From.gameObject, b = c.To.gameObject;
                if (a == b) continue;
                if (!next.TryGetValue(a, out var list)) next[a] = list = new List<GameObject>();
                if (!list.Contains(b)) list.Add(b);
                incoming.Add(b);
                Node(a);
                Node(b);
            }

            var depth = LongestPaths(next, nodes, incoming, out _, out _);
            var stage = new Dictionary<GameObject, int>();
            if (objects.Count == 0) return stage;
            var reached = objects.Where(depth.ContainsKey).ToList();
            float minX = objects.Min(e => e.transform.position.x);
            foreach (var e in objects)
            {
                if (depth.TryGetValue(e, out int d)) { stage[e] = d; continue; }
                if (reached.Count > 0)
                    stage[e] = depth[reached.OrderBy(r => Flat(r.transform.position - e.transform.position)).First()];
                else stage[e] = Mathf.FloorToInt((e.transform.position.x - minX) / 2f);
            }
            return stage;
        }

        /// <summary>The connections that carry items forward along the flow: next elements, lists pushed to and pulled from,
        /// a combiner's list inputs, a milk run's deliveries (not its empties going back).</summary>
        internal static bool IsForwardFlow(ConnectionKind kind)
            => kind == ConnectionKind.Flow || kind == ConnectionKind.PushList || kind == ConnectionKind.PullList ||
               kind == ConnectionKind.CombinerListInput || kind == ConnectionKind.MilkRunFlow;

        /// <summary>The most steps from a start (an object nothing flows into) to each of <paramref name="nodes"/> along
        /// <paramref name="next"/>, the steps back up the flow left out (<paramref name="back"/>: an edge to an object still open
        /// in a depth-first walk from the starts, then — for a part that is all loops — from the object furthest upstream along
        /// X). <paramref name="finished"/> = the walk's finishing order: every object after those it leads to.</summary>
        internal static Dictionary<GameObject, int> LongestPaths(Dictionary<GameObject, List<GameObject>> next, List<GameObject> nodes,
                                                                 HashSet<GameObject> incoming, out HashSet<(GameObject, GameObject)> back,
                                                                 out List<GameObject> finished)
        {
            // a depth-first walk from the starts (then, for a part that is all loops, from the object furthest upstream
            // along X): an edge to an object still open is a step back; the finishing order reversed orders the rest
            var state = new Dictionary<GameObject, int>();   // 1 open, 2 done
            back = new HashSet<(GameObject, GameObject)>();
            finished = new List<GameObject>();
            var roots = nodes.Where(n => !incoming.Contains(n)).Concat(nodes.OrderBy(n => n.transform.position.x)).ToList();
            foreach (var root in roots)
            {
                if (state.ContainsKey(root)) continue;
                var stack = new Stack<(GameObject node, int edge)>();
                state[root] = 1;
                stack.Push((root, 0));
                while (stack.Count > 0)
                {
                    var (n, i) = stack.Pop();
                    var outs = next.TryGetValue(n, out var l) ? l : null;
                    if (outs != null && i < outs.Count)
                    {
                        stack.Push((n, i + 1));
                        var m = outs[i];
                        if (!state.TryGetValue(m, out int st)) { state[m] = 1; stack.Push((m, 0)); }
                        else if (st == 1) back.Add((n, m));
                        continue;
                    }
                    state[n] = 2;
                    finished.Add(n);
                }
            }
            // the longest path over the steps forward, in topological order
            var depth = nodes.ToDictionary(n => n, n => 0);
            for (int k = finished.Count - 1; k >= 0; k--)
            {
                var n = finished[k];
                if (!next.TryGetValue(n, out var outs)) continue;
                foreach (var m in outs)
                    if (!back.Contains((n, m)) && depth[m] < depth[n] + 1) depth[m] = depth[n] + 1;
            }
            return depth;
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).sqrMagnitude;

        private static float R1(float v) => (float)Math.Round(v, 1);

        // ── what a picture of the model frames ───────────────────────────────

        /// <summary>The content of a model picture: boxes (rendered objects) and points (objects without a mesh), the
        /// markers to draw and the counts per kind.</summary>
        public sealed class Content
        {
            public readonly List<Bounds> Boxes = new List<Bounds>();
            public readonly List<Vector3> Points = new List<Vector3>();
            /// <summary>Objects drawn as a disc (no mesh of their own) with their colour and name.</summary>
            public readonly List<(Vector3 at, Color color, string name)> Markers = new List<(Vector3, Color, string)>();
            public int Elements, Nodes, Teams, Members, Lists, Downtimes, Reactions;
            /// <summary>The teams' members (<see cref="Members"/> = those framed where they are drawn: a run's view, else the
            /// edit-mode preview; the others by their team's place).</summary>
            public int TeamMembers;
            /// <summary>The whole model (a minimum size applies) rather than named objects.</summary>
            public bool WholeModel;

            public bool IsEmpty => Boxes.Count == 0 && Points.Count == 0;

            public string Describe()
            {
                var parts = new List<string> { $"{Elements} elements" };
                if (Nodes > 0) parts.Add($"{Nodes} transport nodes");
                if (Teams > 0) parts.Add(TeamsText(Teams, TeamMembers, Members));
                if (Lists > 0) parts.Add($"{Lists} lists");
                if (Downtimes > 0) parts.Add($"{Downtimes} downtimes");
                if (Reactions > 0) parts.Add($"{Reactions} reactions");
                return "the model (" + string.Join(", ", parts) + ")";
            }

            /// <summary>"2 teams (3 members)", or with members that are not drawn (no preview, no view in the run) "2 teams (3
            /// members: none framed by an edit-mode preview, the rest at their team's place)".</summary>
            internal static string TeamsText(int teams, int members, int previewed)
            {
                string head = $"{teams} team{(teams == 1 ? "" : "s")} ({members} member{(members == 1 ? "" : "s")}";
                if (previewed >= members) return head + ")";
                string some = previewed == 0 ? "none" : $"{previewed} of them";
                return head + $": {some} framed by an edit-mode preview, the rest at their team's place)";
            }

            internal void Add(Bounds? b, Vector3 fallback)
            {
                if (b != null) Boxes.Add(b.Value); else Points.Add(fallback);
            }

            internal void Mark(Component c, string name)
            {
                Points.Add(c.transform.position);
                Markers.Add((c.transform.position, ConnectionModel.HandleColor(c), name));
            }
        }

        /// <summary>Every object of the model in the open scenes (or in <paramref name="scene"/>): the elements, the transport
        /// nodes, the teams with their members' previews, lists, downtimes and reactions. Not the floor, the floor plan,
        /// decoration placed with <c>simulean_place_model</c> or the analysis tools (charts, reports: they show results, not
        /// the layout).</summary>
        public static Content OfModel(Scene? scene = null)
        {
            bool In(Component c) => c != null && c.gameObject.activeInHierarchy && (scene == null || c.gameObject.scene == scene.Value);
            var content = new Content { WholeModel = true };
            foreach (var e in UnityCompat.FindAllInHierarchyOrder<SElement>().Where(In))
            {
                content.Elements++;
                var b = BoundsOf(e.gameObject);
                content.Add(b, e.transform.position);
                if (b == null) content.Markers.Add((e.transform.position, ConnectionModel.HandleColor(e), e.name));
            }
            foreach (var n in UnityCompat.FindAll<UnityTransportNode>().Where(In)) { content.Nodes++; content.Mark(n, n.name); }
            foreach (var t in UnityCompat.FindAll<UnityResourceTeam>().Where(In)) AddTeam(content, t);
            foreach (var l in UnityCompat.FindAll<UnitySimList>().Where(In)) { content.Lists++; content.Mark(l, l.name); }
            foreach (var d in UnityCompat.FindAll<UnityDowntime>().Where(In)) { content.Downtimes++; content.Mark(d, d.name); }
            foreach (var r in UnityCompat.FindAll<UnityReaction>().Where(In)) { content.Reactions++; content.Mark(r, r.name); }
            return content;
        }

        /// <summary>The named objects: an element (or any object) by its renderers, else its position; a team with its
        /// members; an object without a mesh as a marker.</summary>
        public static Content OfObjects(IEnumerable<GameObject> objects)
        {
            var content = new Content();
            foreach (var go in objects)
            {
                var team = go.GetComponent<UnityResourceTeam>();
                if (team != null) { AddTeam(content, team); continue; }
                if (go.GetComponent<SElement>() != null) content.Elements++;
                var b = BoundsOf(go);
                content.Add(b, go.transform.position);
                var handle = ConnectionModel.EndpointOf(go);
                if (b == null && handle != null) content.Markers.Add((go.transform.position, ConnectionModel.HandleColor(handle), go.name));
            }
            return content;
        }

        // a team: its members — in a run the views that move, else their previews (TeamMemberPreviews) — and, without any, a
        // marker at the team; its home node, which the members of a run have left
        private static void AddTeam(Content content, UnityResourceTeam t)
        {
            content.Teams++;
            content.TeamMembers += t.members != null ? t.members.Count : 0;
            var preview = t.transform.Find(TeamMemberPreviews.Child);
            int shown = 0;
            void Add(GameObject member)
            {
                var b = member != null ? BoundsOf(member) : null;
                if (b == null) return;
                content.Boxes.Add(b.Value);
                shown++;
            }
            foreach (var view in t.MemberViews) Add(view);
            bool inRun = shown > 0;
            if (!inRun && preview != null) foreach (Transform m in preview) Add(m.gameObject);
            content.Members += shown;
            if (shown == 0) content.Mark(t, t.name);
            if (t.homeNode != null && !inRun) content.Points.Add(t.homeNode.transform.position);
        }

        /// <summary>The connections a picture draws: <paramref name="groups"/> = group names comma-separated (flow, lists,
        /// resources, locations, network, downtimes, logic), all or none.</summary>
        public static HashSet<ConnectionGroup> Groups(string groups)
        {
            var set = new HashSet<ConnectionGroup>();
            string text = (groups ?? "").Trim();
            if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase)) return set;
            if (text.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (ConnectionGroup g in Enum.GetValues(typeof(ConnectionGroup))) set.Add(g);
                return set;
            }
            foreach (string part in text.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Enum.TryParse(part.Trim(), true, out ConnectionGroup g) || !Enum.IsDefined(typeof(ConnectionGroup), g))
                    throw new ArgumentException($"connections: '{part.Trim()}' is not a group (flow, lists, resources, locations, network, " +
                                                "downtimes, logic), all or none.");
                set.Add(g);
            }
            return set;
        }
    }
}
