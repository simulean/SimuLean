using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Footprint = SimuLean.Unity.Editor.ModelLayout.Footprint;
using ItemKind = SimuLean.Unity.Editor.LayoutCheck.ItemKind;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The layout by parameters, for <c>simulean_move</c> and <c>simulean_place_model</c>: an object placed beside another
    /// (<see cref="Beside"/>: a side in the other's own frame, a clear gap, an alignment, a row of copies) and the whole model
    /// laid out from its graph (<see cref="Arrange"/>). Both work on footprints (<see cref="ModelLayout.FootprintOf(GameObject)"/>)
    /// and answer what <see cref="LayoutCheck"/> finds afterwards, so an agent lays out a scene in a few calls and never
    /// reads a picture or moves objects one by one.
    /// <para>The arrangement follows the layout rule — the flow runs along +X, the fronts face −Z: the elements in columns by
    /// their stage along the flow (the longest path from a start, <see cref="ModelLayout.FlowStages"/>), elements of one
    /// stage in rows along Z, each as near as the others allow to the mean place of the elements that feed it (so a branch
    /// keeps its row and a merge stands between its branches), columns and rows spaced by the footprints plus the aisle;
    /// the teams on the open side of the stations they serve (the front, −Z, of the main row; the outer side of a U's return
    /// leg; a lane of their own in front of a grid's later band), the lists, downtimes and reactions in a row behind the
    /// model (+Z, as <see cref="ModelLayout.FreeSpotForTool"/>), each at the place of what it connects; a transport node with
    /// the element whose location it is. Decoration, signs and floor zones keep their places. One undo step; a preview plans
    /// and checks the same moves on the layout's boxes without touching the scene.</para>
    /// </summary>
    internal static class LayoutArrange
    {
        /// <summary>The clear gap (m) of a relative placement when none is given, for objects and decoration alike: an aisle
        /// (<see cref="LayoutCheck.DefaultAisle"/>); <c>gap=0</c> makes them touch.</summary>
        public const float DefaultGap = LayoutCheck.DefaultAisle;

        /// <summary>Half the size (m) given to an object without renderers (a list, a milk run without a model): two of them
        /// never share a spot.</summary>
        public const float MinHalf = 0.25f;

        /// <summary>How far (m) behind the model the row of lists, downtimes and reactions stands (as
        /// <see cref="ModelLayout.FreeSpotForTool"/>).</summary>
        public const float ToolDistance = 3f;

        /// <summary>At most this many problems in an answer (the rest counted; <c>simulean_model section=layout problems=only</c>
        /// gives them all).</summary>
        public const int MaxProblems = 30;

        /// <summary>At most this many rows of moves or copies in an answer (<c>detail=full</c>: all of them).</summary>
        public const int MaxRows = 20;

        private const float Eps = 1e-3f;

        // ── relative placement ───────────────────────────────────────────────

        /// <summary>A side of an object in its own frame: front = its −Z (where its front faces), back = +Z, upstream = −X
        /// (left as seen from the front), downstream = +X (right).</summary>
        public enum Side { Front, Back, Upstream, Downstream }

        private const string Sides = "front, back, left, right, upstream or downstream";

        internal static Side ParseSide(string side)
        {
            switch ((side ?? "").Trim().ToLowerInvariant())
            {
                case "front": return Side.Front;
                case "back": return Side.Back;
                case "left": case "upstream": return Side.Upstream;
                case "right": case "downstream": return Side.Downstream;
                case "":
                    throw new ArgumentException($"near= needs side= ({Sides}), in the near object's own frame: front = its −Z (where its front " +
                                                "faces), back = +Z, upstream = left = −X, downstream = right = +X.");
                default: throw new ArgumentException($"side: '{side}' is not {Sides}.");
            }
        }

        internal static string Name(Side side) => side.ToString().ToLowerInvariant();

        /// <summary>How the placed object lines up along the side (<paramref name="side"/>'s tangent): −1 its low end (upstream in
        /// front or behind, front beside an end), 0 centred, +1 its high end (downstream, back).</summary>
        internal static int ParseAlign(string align, Side side)
        {
            string a = (align ?? "").Trim().ToLowerInvariant();
            bool along = side == Side.Front || side == Side.Back;   // in front or behind: the row runs along the other's X
            switch (a)
            {
                case "": case "center": case "centre": return 0;
                case "upstream": case "left": case "downstream": case "right":
                    if (!along)
                        throw new ArgumentException($"align={a} with side={Name(side)}: beside an end the object lines up along the other's Z — " +
                                                    "align=center, front or back.");
                    return a == "upstream" || a == "left" ? -1 : 1;
                case "front": case "back":
                    if (along)
                        throw new ArgumentException($"align={a} with side={Name(side)}: in front of or behind the other the object lines up along " +
                                                    "its X — align=center, upstream or downstream.");
                    return a == "front" ? -1 : 1;
                default: throw new ArgumentException($"align: '{align}' is not center, front, back, upstream or downstream.");
            }
        }

        /// <summary>An object's footprint as it stands: a team's is its members' that stand at the team's own place (those at a
        /// spawn point or a home node stand elsewhere), anything else's its own renderers'; null without any.</summary>
        internal static Footprint? PlanOf(GameObject go)
        {
            var team = go.GetComponent<UnityResourceTeam>();
            if (team != null) return ModelLayout.FootprintOf(team.transform, OwnPlaceMembers(team).SelectMany(ModelLayout.OwnRenderers));
            return ModelLayout.FootprintOf(go);
        }

        // the member previews standing at the team's own place, side by side along its right
        private static IEnumerable<GameObject> OwnPlaceMembers(UnityResourceTeam team)
        {
            var preview = team.transform.Find(TeamMemberPreviews.Child);
            if (preview == null) yield break;
            int shared = 0;
            for (int i = 0; i < team.members.Count; i++) if (TeamMemberPreviews.PointOf(team, i) == team.transform) shared++;
            if (shared == 0) yield break;
            float reach = shared * TeamMemberPreviews.Spacing * 0.5f + 1f;
            var at = team.transform.position;
            foreach (Transform m in preview)
                if (new Vector2(m.position.x - at.x, m.position.z - at.z).magnitude <= reach) yield return m.gameObject;
        }

        // an object without renderers: a point at its place, turned with it
        private static Footprint PointPlan(GameObject go)
        {
            var p = go.transform.position;
            return new Footprint(new Vector2(p.x, p.z), go.transform.eulerAngles.y, Vector2.zero, p.y, p.y);
        }

        private static float HalfAlong(Footprint f, Vector2 n)
        {
            var (a, b) = f.Along(n);
            return (b - a) * 0.5f;
        }

        // the outward direction of a side and the direction along it, in the near object's frame
        private static (Vector2 normal, Vector2 tangent) Axes(Footprint near, Side side)
        {
            Vector2 ax = near.AxisX, az = near.AxisZ;
            switch (side)
            {
                case Side.Front: return (-az, ax);
                case Side.Back: return (az, ax);
                case Side.Upstream: return (-ax, az);
                default: return (ax, az);
            }
        }

        /// <summary>The size of <paramref name="go"/> (m) along <paramref name="side"/> of <paramref name="near"/>: the step of a
        /// row of copies standing side by side (1 m without renderers).</summary>
        internal static float SizeAlong(GameObject go, GameObject near, Side side)
        {
            var plan = PlanOf(go);
            if (plan == null) return 1f;
            var (_, t) = Axes(PlanOf(near) ?? PointPlan(near), side);
            return Mathf.Max(0.01f, 2f * HalfAlong(plan.Value, t));
        }

        /// <summary>The size of <paramref name="go"/> (m) along the world direction <paramref name="dir"/> (1 m without renderers).</summary>
        internal static float SizeAlong(GameObject go, Vector2 dir)
        {
            var plan = PlanOf(go);
            return plan == null ? 1f : Mathf.Max(0.01f, 2f * HalfAlong(plan.Value, dir.normalized));
        }

        /// <summary>Where <paramref name="go"/>'s pivot goes (world x, z), its turn kept, so that its footprint stands on
        /// <paramref name="side"/> of <paramref name="near"/>'s footprint (in that object's own frame), <paramref name="gap"/> m
        /// clear of it (negative: into it), lined up by <paramref name="align"/> (<see cref="ParseAlign"/>); for a row, the
        /// <paramref name="k"/>-th of <paramref name="count"/> copies <paramref name="step"/> m apart along that side (centred,
        /// or from the aligned end).</summary>
        internal static Vector2 Beside(GameObject go, GameObject near, Side side, float gap, int align, int k = 0, int count = 1, float step = 0f)
        {
            var p = go.transform.position;
            return Beside(PlanOf(go) ?? PointPlan(go), new Vector2(p.x, p.z), NearPlan(near), side, gap, align, k, count, step);
        }

        /// <summary>The footprint a relative placement measures from: its own, else a point at its place.</summary>
        internal static Footprint NearPlan(GameObject near) => PlanOf(near) ?? PointPlan(near);

        /// <summary>The length (m) of <paramref name="np"/>'s side <paramref name="side"/>, and the size of
        /// <paramref name="gp"/> along it.</summary>
        internal static (float side, float size) Along(Footprint np, Footprint gp, Side side)
        {
            var (_, t) = Axes(np, side);
            return (2f * HalfAlong(np, t), 2f * HalfAlong(gp, t));
        }

        /// <summary><see cref="Beside(GameObject, GameObject, Side, float, int, int, int, float)"/> for a planned object: its
        /// footprint <paramref name="gp"/> when its pivot stands at <paramref name="pivot"/>, beside the footprint
        /// <paramref name="np"/>.</summary>
        internal static Vector2 Beside(Footprint gp, Vector2 pivot, Footprint np, Side side, float gap, int align, int k = 0, int count = 1, float step = 0f)
        {
            var (n, t) = Axes(np, side);
            float nearN = HalfAlong(np, n), nearT = HalfAlong(np, t), goN = HalfAlong(gp, n), goT = HalfAlong(gp, t);
            float along = align == 0 ? (k - (count - 1) * 0.5f) * step
                        : align < 0 ? -nearT + goT + k * step
                        : nearT - goT - (count - 1 - k) * step;
            Vector2 centre = np.Center + n * (nearN + gap + goN) + t * along;
            return centre - (gp.Center - pivot);
        }

        /// <summary>One sentence for a relative placement: "1 m in front of 'Press' (its own frame), centred".</summary>
        internal static string Said(Side side, float gap, int align, string near)
        {
            string where = side == Side.Front ? "in front of" : side == Side.Back ? "behind" : side == Side.Upstream ? "upstream of" : "downstream of";
            string line = align == 0 ? "centred"
                        : side == Side.Front || side == Side.Back ? (align < 0 ? "lined up with its upstream end" : "lined up with its downstream end")
                        : (align < 0 ? "lined up with its front" : "lined up with its back");
            return $"{LayoutCheck.M(gap)} m {where} '{near}' (its own frame), {line}";
        }

        /// <summary>The problems <see cref="LayoutCheck"/> finds in <paramref name="scene"/> that name one of
        /// <paramref name="names"/>, but the kinds in <paramref name="except"/>; their sentences, the first
        /// <see cref="MaxProblems"/>.</summary>
        internal static List<string> ProblemsOf(Scene scene, ICollection<string> names, float aisle = LayoutCheck.DefaultAisle,
                                                params LayoutCheck.ProblemKind[] except)
            => ProblemsOf(scene, names, null, aisle, except);

        /// <summary>As the other, without those only about parts of <paramref name="whole"/> (a group placed by a preset; null = none).</summary>
        internal static List<string> ProblemsOf(Scene scene, ICollection<string> names, GameObject whole, float aisle, params LayoutCheck.ProblemKind[] except)
            => Capped(LayoutCheck.Check(LayoutCheck.Of(scene: scene), aisle)
                                 .Where(p => p.Names(names) && !except.Contains(p.Kind) && !(whole != null && p.Within(whole))).Select(p => p.Text).ToList(),
                      MaxProblems, "simulean_model section=layout problems=only");

        /// <summary>The first <paramref name="max"/> rows, then how many more and where to read them.</summary>
        internal static List<string> Capped(List<string> rows, int max, string all)
        {
            if (rows.Count <= max) return rows;
            var kept = rows.Take(max).ToList();
            kept.Add($"… and {rows.Count - max} more ({all} lists all).");
            return kept;
        }

        // ── the arrangement ──────────────────────────────────────────────────

        public enum Style { Line, U, Grid }

        private struct Rect
        {
            public Vector2 Min, Max;
            public Rect(Vector2 min, Vector2 max) { Min = min; Max = max; }
            public static Rect Around(Vector2 centre, Vector2 half) => new Rect(centre - half, centre + half);
            public Rect Union(Rect o) => new Rect(Vector2.Min(Min, o.Min), Vector2.Max(Max, o.Max));
            public Vector2 Centre => (Min + Max) * 0.5f;
        }

        /// <summary>An object the arrangement moves: where it stands and goes, and for an element its place in the flow.</summary>
        private sealed class Slot
        {
            public GameObject Go;
            public string Kind;
            public Vector3 From, To;
            public Quaternion FromRotation, ToRotation;
            public float Turn;
            public Footprint? Plan;
            /// <summary>Its column along the flow (the rank of its stage), its leg (a U's return or a grid's band) and its place
            /// from the line's axis along Z before folding.</summary>
            public int Rank, Column, Leg, Order, OutIndex = int.MaxValue;
            public bool Mirror;
            public float Z;
            /// <summary>Half its size along the world's X and Z, and its footprint's centre from its pivot, at its final turn.</summary>
            public Vector2 Half, Offset;
            public readonly List<Slot> Preds = new List<Slot>(), Succs = new List<Slot>();

            public float Yaw => FromRotation.eulerAngles.y;
            public Vector2 Centre => new Vector2(To.x + Offset.x, To.z + Offset.y);
            public Rect Box => Rect.Around(Centre, Half);
            public Vector3 Delta => To - From;
            public bool Turned => Mathf.Abs(Turn) > 0.05f;
            public bool Moved => new Vector2(To.x - From.x, To.z - From.z).magnitude > 0.005f || Turned;
            public void Place(Vector2 centre) => To = new Vector3(centre.x - Offset.x, From.y, centre.y - Offset.y);
        }

        /// <summary>A team to place: on which leg's open side (−1 = −Z, +1 = +Z) of the elements it serves.</summary>
        private sealed class TeamPlace
        {
            public Slot Slot;
            public UnityResourceTeam Team;
            public List<GameObject> Served;
            public int Leg, Side = -1;
        }

        private static Slot SlotOf(GameObject go, string kind, Footprint? plan, int order = 0)
            => new Slot
            {
                Go = go, Kind = kind, Plan = plan, Order = order,
                From = go.transform.position, To = go.transform.position,
                FromRotation = go.transform.rotation, ToRotation = go.transform.rotation,
            };

        // the footprint's centre from the pivot and its half sizes along the world's axes, at a turn
        private static (Vector2 offset, Vector2 half) Measure(Slot s, float yaw)
        {
            if (!(s.Plan is Footprint p)) return (Vector2.zero, new Vector2(MinHalf, MinHalf));
            var pivot = new Vector2(s.From.x, s.From.z);
            var local = new Vector2(Vector2.Dot(p.Center - pivot, p.AxisX), Vector2.Dot(p.Center - pivot, p.AxisZ));
            var q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 x3 = q * Vector3.right, z3 = q * Vector3.forward;
            Vector2 ax = new Vector2(x3.x, x3.z), az = new Vector2(z3.x, z3.z);
            return (ax * local.x + az * local.y,
                    new Vector2(Mathf.Max(MinHalf, p.Half.x * Mathf.Abs(ax.x) + p.Half.y * Mathf.Abs(az.x)),
                                Mathf.Max(MinHalf, p.Half.x * Mathf.Abs(ax.y) + p.Half.y * Mathf.Abs(az.y))));
        }

        // its final turn about the vertical (its tilt kept), and its half sizes and footprint offset at that turn
        private static void Shape(Slot s, float yaw)
        {
            s.Turn = Mathf.DeltaAngle(s.Yaw, yaw);
            s.ToRotation = Quaternion.Euler(0f, s.Turn, 0f) * s.FromRotation;
            (s.Offset, s.Half) = Measure(s, yaw);
        }

        // where it stands now, measured as the arrangement measures it (an arranged object reads back its own place)
        private static Rect Now(Slot s)
        {
            var (offset, half) = Measure(s, s.Yaw);
            return Rect.Around(new Vector2(s.From.x, s.From.z) + offset, half);
        }

        private static Rect RectOf(Footprint f)
        {
            var (x0, x1) = f.Along(Vector2.right);
            var (z0, z1) = f.Along(Vector2.up);
            return new Rect(new Vector2(x0, z0), new Vector2(x1, z1));
        }

        private static Rect PointRect(Vector3 p) => Rect.Around(new Vector2(p.x, p.z), new Vector2(MinHalf, MinHalf));

        // closer than an aisle in both directions (overlapping included)
        private static bool TooClose(Rect a, Rect b, float aisle)
        {
            float gx = Mathf.Max(a.Min.x - b.Max.x, b.Min.x - a.Max.x), gz = Mathf.Max(a.Min.y - b.Max.y, b.Min.y - a.Max.y);
            return gx < aisle - Eps && gz < aisle - Eps;
        }

        private static GameObject TopOf(GameObject g)
        {
            GameObject top = null;
            for (var t = g.transform; t != null; t = t.parent) if (t.GetComponent<SElement>() != null) top = t.gameObject;
            return top ?? g;
        }

        private static List<GameObject> Resolve(string text, string what)
        {
            if (!SimuLeanCommands.IsGiven(text)) return null;
            var list = new List<GameObject>();
            foreach (string part in text.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0))
            {
                try { list.Add(SimuLeanCommands.FindObject(part)); }
                catch (ArgumentException e) { throw new ArgumentException($"{what}: {e.Message}"); }
            }
            return list;
        }

        internal static Style ParseStyle(string style)
        {
            switch ((style ?? "").Trim().ToLowerInvariant())
            {
                case "": case "line": return Style.Line;
                case "u": return Style.U;
                case "grid": return Style.Grid;
                default: throw new ArgumentException($"style: '{style}' is not line, u or grid.");
            }
        }

        internal static float Number(string text, string what)
        {
            if (!float.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v))
                throw new ArgumentException($"{what}: '{text}' is not a number (metres, '.' for decimals).");
            return v;
        }

        private static Vector2 ParseOrigin(string origin)
        {
            var parts = origin.Split(',').Select(p => p.Trim()).ToArray();
            if (parts.Length != 2) throw new ArgumentException($"origin: '{origin}' is not 'x,z' (world metres where the line starts).");
            return new Vector2(Number(parts[0], "origin x"), Number(parts[1], "origin z"));
        }

        /// <summary>
        /// Lays out the model of the active scene (or the part <paramref name="objects"/> names) from its graph and answers how
        /// many objects moved, one row per object moved (the first <see cref="MaxRows"/>, all with <paramref name="full"/>), the
        /// problems <see cref="LayoutCheck"/> finds afterwards, the notes (what kept its place and why) and the travel warnings.
        /// <paramref name="preview"/>: the same answer from the planned boxes, the scene untouched.
        /// </summary>
        internal static Dictionary<string, object> Arrange(string objects, string keep, string style, string origin, string aisleText,
                                                           bool rotate, bool preview, bool full = false)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("action=arrange lays out the scene as edited: in Play the run's items and member views stand " +
                                                    "in it. Stop Play and ask again.");
            var st = ParseStyle(style);
            float aisle = SimuLeanCommands.IsGiven(aisleText) ? Number(aisleText, "aisle") : LayoutCheck.DefaultAisle;
            if (aisle < 0f) throw new ArgumentException($"aisle: {aisleText} — a clear gap in metres, 0 or more.");
            Vector2? org = SimuLeanCommands.IsGiven(origin) ? ParseOrigin(origin) : (Vector2?)null;
            var scope = Resolve(objects, "objects");
            var kept = Resolve(keep, "keep") ?? new List<GameObject>();
            var scene = SceneManager.GetActiveScene();
            bool InScope(GameObject g) => scope == null || scope.Any(s => g == s || g.transform.IsChildOf(s.transform));
            bool IsKept(GameObject g) => kept.Any(k => g == k || g.transform.IsChildOf(k.transform));

            var layout = LayoutCheck.Of(scene: scene);
            var items = layout.Items;
            var order = new Dictionary<GameObject, int>();
            for (int i = 0; i < items.Count; i++) if (!order.ContainsKey(items[i].Object)) order[items[i].Object] = i;
            var tops = items.Where(i => i.Kind == ItemKind.Element && TopOf(i.Object) == i.Object).ToList();
            var connections = SceneConnections.All().Where(c => c.IsValid && c.From.gameObject.scene == scene && c.To.gameObject.scene == scene).ToList();
            // the elements each transport node is the location of (their outermost elements), and the teams each spawn point
            // or home node is theirs: read once
            var locatedAt = new Dictionary<UnityTransportNode, List<GameObject>>();
            foreach (var e in UnityCompat.FindAll<SElement>())
            {
                if (e == null || e.gameObject.scene != scene) continue;
                foreach (var node in new[] { e.location, e.pickupLocation })
                {
                    if (node == null) continue;
                    if (!locatedAt.TryGetValue(node, out var list)) locatedAt[node] = list = new List<GameObject>();
                    var top = TopOf(e.gameObject);
                    if (!list.Contains(top)) list.Add(top);
                }
            }
            var teamsAt = new Dictionary<Transform, List<UnityResourceTeam>>();
            foreach (var t in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (t == null || t.gameObject.scene != scene) continue;
                var points = Enumerable.Range(0, t.members.Count).Select(t.SpawnPointOf).Where(p => p != null && p != t.transform).ToList();
                if (t.homeNode != null) points.Add(t.homeNode.transform);
                foreach (var p in points.Distinct())
                {
                    if (!teamsAt.TryGetValue(p, out var list)) teamsAt[p] = list = new List<UnityResourceTeam>();
                    list.Add(t);
                }
            }

            // the flow between the outermost elements (a rack's lane, a cell's station count as their holder) and lists
            Component Up(Component c) => c is SElement ? TopOf(c.gameObject).GetComponent<SElement>() : c;
            var flowKinds = new[] { ConnectionKind.Flow, ConnectionKind.PushList, ConnectionKind.PullList, ConnectionKind.CombinerListInput, ConnectionKind.MilkRunFlow };
            var flows = connections.Where(c => flowKinds.Contains(c.Kind)).Select(c => new Connection(c.Kind, Up(c.From), Up(c.To), c.Owner, c.Index)).ToList();
            var staged = tops.Select(i => i.Object).Concat(items.Where(i => i.Type == "List").Select(i => i.Object)).ToList();
            var stages = ModelLayout.FlowStages(staged, flows);

            // ── the elements: stages, rows, columns ──
            var slots = new List<Slot>();
            var bySlot = new Dictionary<GameObject, Slot>();
            foreach (var i in tops)
            {
                if (!InScope(i.Object) || IsKept(i.Object)) continue;
                var s = SlotOf(i.Object, "element", i.Plan, order[i.Object]);
                slots.Add(s);
                bySlot[i.Object] = s;
            }
            var teamItems = items.Where(i => i.Kind == ItemKind.Team && InScope(i.Object) && !IsKept(i.Object)).ToList();
            var toolItems = items.Where(i => (i.Type == "List" || i.Type == "Downtime" || i.Type == "Reaction") && InScope(i.Object) && !IsKept(i.Object)).ToList();
            if (slots.Count == 0 && teamItems.Count == 0 && toolItems.Count == 0)
                throw new ArgumentException(scope == null ? "Nothing to arrange: the open scene has no element, team or list (or keep= holds them all)."
                                                          : $"Nothing to arrange in '{objects}': no element, team or list (or keep= holds them all).");

            void Link(Slot from, Slot to, Connection c)
            {
                if (stages[from.Go] >= stages[to.Go] || to.Preds.Contains(from)) return;
                to.Preds.Add(from);
                from.Succs.Add(to);
                if (c.Kind == ConnectionKind.Flow) to.OutIndex = Math.Min(to.OutIndex, c.Index);
            }
            foreach (var c in flows)
            {
                if (!bySlot.TryGetValue(c.To.gameObject, out var to)) continue;
                if (bySlot.TryGetValue(c.From.gameObject, out var from)) Link(from, to, c);
                else if (c.From is UnitySimList)   // through a list: what feeds the list feeds the element
                    foreach (var c2 in flows)
                        if (c2.To == c.From && bySlot.TryGetValue(c2.From.gameObject, out var f2)) Link(f2, to, c2);
            }
            var ranks = slots.Select(s => stages[s.Go]).Distinct().OrderBy(v => v).ToList();
            var rankOf = new Dictionary<int, int>();
            for (int r = 0; r < ranks.Count; r++) rankOf[ranks[r]] = r;
            foreach (var s in slots) s.Rank = rankOf[stages[s.Go]];
            int n = ranks.Count;
            int perBand = Math.Max(1, Mathf.CeilToInt(Mathf.Sqrt(n)));
            foreach (var s in slots)
            {
                if (st == Style.U && n >= 2)
                {
                    int half = (n + 1) / 2;
                    if (s.Rank < half) { s.Leg = 0; s.Column = s.Rank; }
                    else { s.Leg = 1; s.Column = n - 1 - s.Rank; s.Mirror = true; }
                }
                else if (st == Style.Grid) { s.Leg = s.Rank / perBand; s.Column = s.Rank % perBand; }
                else { s.Leg = 0; s.Column = s.Rank; }
                Shape(s, rotate ? (s.Mirror ? 180f : 0f) : s.Yaw);
            }
            // rows: twice, the second time a start takes the mean row of what it feeds
            StackRows(slots, aisle, false);
            StackRows(slots, aisle, true);
            float Zr(Slot s) => s.Mirror ? -s.Z : s.Z;

            // ── the teams, before the geometry: which leg's open side each one stands on ──
            var notes = new List<string>();
            var useKinds = new[] { ConnectionKind.ProcessTeam, ConnectionKind.TransportTeam, ConnectionKind.SetupCrew };
            var teams = new List<TeamPlace>();
            foreach (var i in teamItems)
            {
                if (i.Carried)
                {
                    notes.Add($"The crane team '{i.Name}' kept its place: it runs on its runway above what it serves.");
                    continue;
                }
                var team = i.Object.GetComponent<UnityResourceTeam>();
                var tp = new TeamPlace
                {
                    Team = team, Slot = SlotOf(i.Object, "team", PlanOf(i.Object), order[i.Object]),
                    Served = connections.Where(c => useKinds.Contains(c.Kind) && c.To == team).Select(c => TopOf(c.From.gameObject)).Distinct().ToList(),
                };
                var legs = tp.Served.Where(bySlot.ContainsKey).Select(g => bySlot[g].Leg).ToList();
                tp.Leg = legs.Count > 0 ? legs.GroupBy(l => l).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key : 0;
                // a U's return leg is open behind (+Z); the main row and a grid's bands in front (−Z)
                tp.Side = st == Style.U && tp.Leg == 1 ? 1 : -1;
                Shape(tp.Slot, rotate ? (tp.Side > 0 ? 180f : 0f) : tp.Slot.Yaw);
                teams.Add(tp);
            }

            // where the line starts: given, else where the main row (leg 0's elements) starts now — its upstream edge and its
            // axis — so a second arrangement finds the first one's origin and moves nothing
            if (org == null)
            {
                var main = slots.Where(s => s.Leg == 0).ToList();
                if (main.Count > 0)
                    org = new Vector2(main.Min(s => Now(s).Min.x), main.Average(s => Now(s).Centre.y - Zr(s)));
                else
                {
                    var places = teamItems.Concat(toolItems).Select(i => i.Position).ToList();
                    org = new Vector2(places.Min(p => p.x), (places.Min(p => p.z) + places.Max(p => p.z)) * 0.5f);
                }
            }
            var o = org.Value;

            int columns = slots.Count == 0 ? 0 : slots.Max(s => s.Column) + 1;
            var width = new float[columns];
            foreach (var s in slots) width[s.Column] = Mathf.Max(width[s.Column], 2f * s.Half.x);
            var cx = new float[columns];
            float left = o.x;
            for (int c = 0; c < columns; c++)
            {
                cx[c] = left + width[c] * 0.5f;
                left += width[c] + aisle;
            }
            int legCount = slots.Count == 0 ? 0 : slots.Max(s => s.Leg) + 1;
            var axis = new float[legCount];
            for (int l = 0; l < legCount; l++)
            {
                if (l == 0) { axis[0] = o.y; continue; }
                var inLeg = slots.Where(s => s.Leg == l).ToList();
                var prev = slots.Where(s => s.Leg == l - 1).ToList();
                // a grid's later band keeps a lane in front of it for the teams that serve it (never the aisle between bands)
                float lane = teams.Where(t => t.Leg == l && t.Side < 0).Select(t => 2f * t.Slot.Half.y + aisle).DefaultIfEmpty(0f).Max();
                axis[l] = axis[l - 1] + prev.Max(s => Zr(s) + s.Half.y) + aisle + lane - inLeg.Min(s => Zr(s) - s.Half.y);
            }
            void PlaceSlots() { foreach (var s in slots) s.Place(new Vector2(cx[s.Column], axis[s.Leg] + Zr(s))); }
            PlaceSlots();

            // what stays where it is: kept objects (elements, teams, tools, those without renderers too) and the elements and
            // teams outside objects=; the columns that come closer than the aisle move downstream past them
            var keptRects = new List<Rect>();
            var outside = new List<Rect>();
            foreach (var i in items)
            {
                if (i.Kind == ItemKind.Decor || i.Kind == ItemKind.Node || i.Type == "FloorZone" || i.Type == "Sign") continue;
                if (i.Kind == ItemKind.Element && TopOf(i.Object) != i.Object) continue;
                if (bySlot.ContainsKey(i.Object)) continue;
                bool isKept = IsKept(i.Object);
                if (!isKept && InScope(i.Object)) continue;   // arranged below (teams, tools)
                Footprint? plan = i.Kind == ItemKind.Team ? (i.Carried ? null : PlanOf(i.Object)) : i.Plan;
                if (plan != null) (isKept ? keptRects : outside).Add(RectOf(plan.Value));
                else if (isKept && !i.Carried) keptRects.Add(PointRect(i.Position));
            }
            var obstacles = keptRects.Concat(outside).ToList();
            for (int c = 0; c < columns && obstacles.Count > 0; c++)
                for (int guard = 0; guard < 100; guard++)
                {
                    float need = 0f;
                    foreach (var s in slots.Where(s => s.Column == c))
                    {
                        var r = s.Box;
                        foreach (var ob in obstacles)
                            if (TooClose(r, ob, aisle)) need = Mathf.Max(need, ob.Max.x + aisle - r.Min.x);
                    }
                    if (need <= Eps) break;
                    for (int c2 = c; c2 < columns; c2++) cx[c2] += need;
                    PlaceSlots();
                }

            var moved = new List<Slot>(slots);
            bool Taken(Transform t) => moved.Any(m => t == m.Go.transform || t.IsChildOf(m.Go.transform));
            // the model's extent: what is arranged and what is kept in it, never the elements outside objects=
            Rect? model = null;
            foreach (var r in slots.Select(s => s.Box).Concat(keptRects)) model = model?.Union(r) ?? r;

            // ── the teams: on the open side of the stations they serve ──
            Rect RectNow(GameObject g)
            {
                if (bySlot.TryGetValue(g, out var s)) return s.Box;
                var plan = ModelLayout.FootprintOf(g);
                return plan != null ? RectOf(plan.Value) : PointRect(g.transform.position);
            }
            var blockers = slots.Select(s => s.Box).Concat(obstacles).ToList();
            var placedTeams = new List<Rect>();
            foreach (var tp in teams)
            {
                var s = tp.Slot;
                var inLeg = tp.Served.Where(g => bySlot.TryGetValue(g, out var x) && x.Leg == tp.Leg).ToList();
                var rects = (inLeg.Count > 0 ? inLeg : tp.Served).Select(RectNow).ToList();
                Vector2 at;
                if (rects.Count > 0)
                    at = new Vector2(rects.Average(r => r.Centre.x),
                                     tp.Side < 0 ? rects.Min(r => r.Min.y) - aisle - s.Half.y : rects.Max(r => r.Max.y) + aisle + s.Half.y);
                else if (model != null) at = new Vector2(model.Value.Min.x + s.Half.x, model.Value.Min.y - aisle - s.Half.y);
                else at = new Vector2(o.x + s.Half.x, o.y);
                for (int guard = 0; guard < 200; guard++)
                {
                    var r = Rect.Around(at, s.Half);
                    var element = blockers.Where(b => TooClose(r, b, aisle)).ToList();
                    if (element.Count > 0)   // further out on its side
                    {
                        at.y = tp.Side < 0 ? element.Min(b => b.Min.y) - aisle - s.Half.y : element.Max(b => b.Max.y) + aisle + s.Half.y;
                        continue;
                    }
                    var other = placedTeams.Where(b => TooClose(r, b, aisle)).ToList();
                    if (other.Count > 0) { at.x = other.Max(b => b.Max.x) + aisle + s.Half.x; continue; }   // beside the other team
                    break;
                }
                s.Place(at);
                placedTeams.Add(s.Box);
                moved.Add(s);
            }

            // a team's own spawn points (free markers) with the station nearest them, its home node without tracks with it —
            // unless kept, held by an element, or shared with a team that does not move the same way
            var tracked = new HashSet<UnityTransportNode>();
            foreach (var nw in UnityCompat.FindAll<UnityTransportNetwork>(true).Where(nw => nw != null && nw.gameObject.scene == scene))
                foreach (var e in nw.edges ?? new List<UnityTransportNetwork.EdgeDefinition>())
                    if (e?.nodeA != null && e.nodeB != null) { tracked.Add(e.nodeA); tracked.Add(e.nodeB); }
            var teamSlot = teams.ToDictionary(t => t.Team, t => t.Slot);
            bool Free(Transform p) => !IsKept(p.gameObject) && !Taken(p) && p.GetComponentInParent<SElement>(true) == null
                                      && !(p.GetComponent<UnityTransportNode>() is UnityTransportNode nd && (tracked.Contains(nd) || locatedAt.ContainsKey(nd)));
            bool OnlyMoving(Transform p, Slot with) => teamsAt.TryGetValue(p, out var users)
                                                       && users.All(u => teamSlot.TryGetValue(u, out var us) && us.Delta == with.Delta);
            foreach (var tp in teams)
            {
                for (int m = 0; m < tp.Team.members.Count; m++)
                {
                    var spawn = tp.Team.SpawnPointOf(m);
                    if (spawn == null || spawn == tp.Team.transform || !Free(spawn) || !OnlyMoving(spawn, tp.Slot)) continue;
                    var nearest = tp.Served.Where(bySlot.ContainsKey).Select(g => bySlot[g])
                        .OrderBy(x => (x.From - spawn.position).sqrMagnitude).FirstOrDefault() ?? tp.Slot;
                    var p = SlotOf(spawn.gameObject, "spawn point", null);
                    p.To = p.From + nearest.Delta;
                    moved.Add(p);
                }
                var home = tp.Team.homeNode;
                if (home != null && Free(home.transform) && OnlyMoving(home.transform, tp.Slot))
                {
                    var p = SlotOf(home.gameObject, "home node", null);
                    p.To = p.From + tp.Slot.Delta;
                    moved.Add(p);
                }
            }

            // ── the transport nodes: with the element whose location they are, when every element there moves alike ──
            foreach (var kv in locatedAt)
            {
                var node = kv.Key;
                if (node.gameObject.scene != scene || Taken(node.transform)) continue;
                var owners = kv.Value;
                var moving = owners.Where(bySlot.ContainsKey).Select(g => bySlot[g]).ToList();
                if (moving.Count == 0) continue;
                if (IsKept(node.gameObject))
                {
                    notes.Add($"The node '{node.name}' kept its place (keep=): {TravelEffects.Names(moving.Select(x => x.Go.name))} moved away from it.");
                    continue;
                }
                if (node.transform.GetComponentInParent<SElement>(true) != null)
                {
                    notes.Add($"The node '{node.name}' kept its place: it belongs to '{node.transform.GetComponentInParent<SElement>(true).name}', which did not move.");
                    continue;
                }
                var still = owners.Where(g => !bySlot.ContainsKey(g)).Select(g => g.name).ToList();
                if (still.Count > 0)
                {
                    notes.Add($"The node '{node.name}' kept its place: it is also the location of {TravelEffects.Names(still)}, which did not move " +
                              $"(kept or not arranged), while {TravelEffects.Names(moving.Select(x => x.Go.name))} moved.");
                    continue;
                }
                if (moving.Select(x => x.Delta).Distinct().Count() > 1)
                {
                    notes.Add($"The node '{node.name}' kept its place: it is the location of {TravelEffects.Names(moving.Select(x => x.Go.name))}, which moved apart.");
                    continue;
                }
                var p = SlotOf(node.gameObject, "node", null);
                p.To = p.From + moving[0].Delta;
                moved.Add(p);
            }

            // ── the lists, downtimes and reactions: in a row behind the model, each at what it connects ──
            float XNow(GameObject g)
            {
                var top = TopOf(g);
                if (bySlot.TryGetValue(top, out var s)) return s.Centre.x;
                var t = g.GetComponent<UnityResourceTeam>();
                if (t != null && teamSlot.TryGetValue(t, out var ts)) return ts.Centre.x;
                return RectNow(top).Centre.x;
            }
            var row = new List<(Slot slot, float anchor)>();
            foreach (var i in toolItems)
            {
                if (Taken(i.Object.transform)) continue;
                var linked = new List<GameObject>();
                foreach (var k in connections)
                {
                    bool from = k.From.gameObject == i.Object, to = k.To.gameObject == i.Object;
                    if (!from && !to) continue;
                    var other = from ? k.To.gameObject : k.From.gameObject;
                    if (other.GetComponent<SElement>() != null || other.GetComponent<UnityResourceTeam>() != null) linked.Add(other);
                }
                float anchor = linked.Count > 0 ? linked.Average(XNow) : float.PositiveInfinity;
                row.Add((SlotOf(i.Object, i.Type.ToLowerInvariant(), null, order[i.Object]), anchor));
            }
            if (row.Count > 0)
            {
                Rect? back = model;
                foreach (var r in placedTeams) back = back?.Union(r) ?? r;
                float rowZ = (back?.Max.y ?? o.y) + ToolDistance;
                float start = back?.Min.x + 1f ?? o.x;
                float last = float.NegativeInfinity;
                foreach (var (s, anchor) in row.OrderBy(t => t.anchor).ThenBy(t => t.slot.Order))
                {
                    float want = float.IsPositiveInfinity(anchor) ? (float.IsNegativeInfinity(last) ? start : last + ModelLayout.ToolSpacing) : anchor;
                    float x = float.IsNegativeInfinity(last) ? want : Mathf.Max(want, last + ModelLayout.ToolSpacing);
                    s.To = new Vector3(x, s.From.y, rowZ);
                    last = x;
                    moved.Add(s);
                }
            }

            // what keeps its place on purpose
            var marks = items.Where(i => (i.Type == "Sign" || i.Type == "FloorZone") && InScope(i.Object) && !Taken(i.Object.transform)
                                         && !SceneDress.IsGenerated(i.Object)).Select(i => i.Name).ToList();
            if (marks.Count > 0)
                notes.Add($"{TravelEffects.Names(marks)} ({(marks.Count == 1 ? "a sign or floor zone" : "signs and floor zones")}) kept {(marks.Count == 1 ? "its" : "their")} " +
                          "place: they mark it — move them with simulean_move (near= the area they mark) if the area moved.");

            // ── apply (or check the plan on the layout's boxes), then read what it leaves ──
            var changes = moved.Where(m => m.Moved).OrderBy(m => Depth(m.Go.transform)).ToList();
            var poses = changes.ToDictionary(m => m.Go, m => new LayoutCheck.Pose(m.From, m.To, m.Turn));
            var before = TravelEffects.TrackLengths(scene);
            List<LayoutCheck.Problem> after;
            Dictionary<string, float> lengths;
            if (preview)
            {
                LayoutCheck.Move(layout, poses);
                after = LayoutCheck.Check(layout, aisle);
                lengths = TravelEffects.TrackLengths(scene, at: t => LayoutCheck.MoveOf(poses, t) is LayoutCheck.Pose p ? p.Apply(t.position) : t.position);
            }
            else
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Arrange layout");
                try
                {
                    foreach (var m in changes)
                    {
                        Undo.RecordObject(m.Go.transform, "Arrange layout");
                        m.Go.transform.SetPositionAndRotation(m.To, m.ToRotation);
                    }
                    after = LayoutCheck.Check(LayoutCheck.Of(scene: scene), aisle);
                    lengths = TravelEffects.TrackLengths(scene);
                }
                catch
                {
                    TeamMemberPreviews.Revert(group);   // every transform back, the previews rebuilt
                    throw;
                }
                Undo.CollapseUndoOperations(group);
                if (changes.Count > 0) EditorSceneManager.MarkSceneDirty(scene);
            }

            // the problems: those naming the arranged part (all of them for the whole model); the decoration counted
            var names = scope == null ? null
                      : new HashSet<string>(moved.Select(m => m.Go.name).Concat(kept.Select(k => k.name))
                                                 .Concat(tops.Where(i => InScope(i.Object)).Select(i => i.Name)));
            var problems = after.Where(p => p.Names(names)).ToList();
            // the scene's dressing (simulean_place_model action=dress) is made around the layout: dressing again fits it
            var dressed = SceneDress.Marked(scene);
            var decor = problems.Where(p => p.Kind == LayoutCheck.ProblemKind.DecorInElement && !p.Concerns(dressed))
                                .Select(p => p.Objects[0]).Distinct().ToList();
            problems.RemoveAll(p => p.Kind == LayoutCheck.ProblemKind.DecorInElement || p.Kind == LayoutCheck.ProblemKind.DecorOverlap
                                    || p.Concerns(dressed));
            if (changes.Count > 0 && SceneDress.RootOf(scene) != null)
                notes.Add("The dressing (simulean_place_model action=dress) stays where it was made: dress again to fit the floor, " +
                          "building, markings and decoration to the new layout (it rebuilds only what moved).");
            if (st != Style.Line)
            {
                // a U's return leg and a grid's jump to the next band run against +X on purpose
                var byName = new Dictionary<string, Slot>();
                foreach (var s in slots) byName[s.Go.name] = s;
                int folded = problems.RemoveAll(p => p.Kind == LayoutCheck.ProblemKind.ReversedFlow && p.Objects.Count == 2
                                                     && byName.TryGetValue(p.Objects[0], out var a) && byName.TryGetValue(p.Objects[1], out var b)
                                                     && (a.Leg != b.Leg || a.Mirror));
                if (folded > 0)
                    notes.Add(st == Style.U ? $"The U's return leg runs along −X by design: its {folded} flow {(folded == 1 ? "step" : "steps")} against +X {(folded == 1 ? "is" : "are")} not listed."
                                            : $"The grid's jumps to the next band run against +X by design: {folded} not listed.");
            }
            if (decor.Count > 0)
                notes.Add($"{decor.Count} decoration {(decor.Count == 1 ? "object now stands" : "objects now stand")} inside elements ({TravelEffects.Names(decor)}): " +
                          "arrange does not move decoration — place it again beside them (simulean_place_model near=…).");

            var warnings = new List<string>();
            TravelEffects.Describe(changes.Where(m => m.Delta.sqrMagnitude > 1e-6f).Select(m => m.Go).ToList(), before, lengths, warnings, notes, one: false);
            int e1 = changes.Count(m => m.Kind == "element"), t1 = changes.Count(m => m.Kind == "team"),
                l1 = changes.Count(m => m.Kind == "list" || m.Kind == "downtime" || m.Kind == "reaction"), o1 = changes.Count - e1 - t1 - l1;
            var parts = new List<string>();
            if (e1 > 0) parts.Add($"{e1} {(e1 == 1 ? "element" : "elements")}");
            if (t1 > 0) parts.Add($"{t1} {(t1 == 1 ? "team" : "teams")}");
            if (l1 > 0) parts.Add($"{l1} {(l1 == 1 ? "tool" : "tools")}");
            if (o1 > 0) parts.Add($"{o1} {(o1 == 1 ? "node or spawn point" : "nodes and spawn points")}");
            string styleText = st == Style.Line ? "a line" : st == Style.U ? "a U" : $"a grid of {perBand} columns";
            string summary = (preview ? "Preview, nothing changed: " : "") +
                             $"{changes.Count} {(changes.Count == 1 ? "object" : "objects")} {(preview ? "would move" : "moved")}" +
                             (parts.Count > 0 ? $" ({string.Join(", ", parts)})" : "") +
                             $" — {styleText} along +X from ({LayoutCheck.M(o.x)}, {LayoutCheck.M(o.y)}), {ranks.Count} {(ranks.Count == 1 ? "stage" : "stages")}, " +
                             $"aisles {LayoutCheck.M(aisle)} m" +
                             (kept.Count > 0 ? $", {kept.Count} kept" : "") + (rotate ? ", turned to the flow" : "") +
                             $"; {(problems.Count == 0 ? "no problems" : $"{problems.Count} {(problems.Count == 1 ? "problem" : "problems")}")} left.";

            var rows = changes.Select(Row).ToList();
            var answer = new Dictionary<string, object>
            {
                ["arranged"] = summary,
                ["moved"] = changes.Count,
                ["moves"] = full ? rows : Capped(rows, MaxRows, "simulean_move action=arrange detail=full"),
            };
            if (problems.Count > 0) answer["problems"] = Capped(problems.Select(p => p.Text).ToList(), MaxProblems, "simulean_model section=layout problems=only");
            if (notes.Count > 0) answer["notes"] = notes;
            if (warnings.Count > 0) answer["warnings"] = warnings;
            return answer;
        }

        // one compact row: "Press: 12.5, 3 → 20, 0" (and the turn when it changed)
        private static string Row(Slot s)
        {
            string kind = s.Kind == "element" ? "" : $" ({s.Kind})";
            string turn = s.Turned ? $", rotY {LayoutCheck.M(Mathf.Repeat(s.Yaw, 360f))} → {LayoutCheck.M(Mathf.Repeat(s.ToRotation.eulerAngles.y, 360f))}" : "";
            return $"{s.Go.name}{kind}: {LayoutCheck.M(s.From.x)}, {LayoutCheck.M(s.From.z)} → {LayoutCheck.M(s.To.x)}, {LayoutCheck.M(s.To.z)}{turn}";
        }

        /// <summary>The elements of one column in rows along Z: each wants the mean row of the elements feeding it (a start, on
        /// the second pass, of those it feeds); in that order (then by its index among its feeder's outputs, then the hierarchy),
        /// rows that would come closer than the aisle are joined into a block centred on what its members want.</summary>
        private static void StackRows(List<Slot> slots, float aisle, bool startsFollowSuccessors)
        {
            foreach (var group in slots.GroupBy(s => s.Rank).OrderBy(g => g.Key))
            {
                var want = new Dictionary<Slot, float>();
                foreach (var s in group)
                    want[s] = s.Preds.Count > 0 ? s.Preds.Average(p => p.Z)
                            : startsFollowSuccessors && s.Succs.Count > 0 ? s.Succs.Average(p => p.Z) : 0f;
                var sorted = group.OrderBy(s => Mathf.Round(want[s] * 1000f)).ThenBy(s => s.OutIndex).ThenBy(s => s.Order).ToList();
                var blocks = new List<(List<Slot> slots, List<float> off, float start)>();
                foreach (var s in sorted)
                {
                    blocks.Add((new List<Slot> { s }, new List<float> { 0f }, want[s]));
                    while (blocks.Count > 1)
                    {
                        var a = blocks[blocks.Count - 2];
                        var b = blocks[blocks.Count - 1];
                        var aLast = a.slots[a.slots.Count - 1];
                        float aEnd = a.start + a.off[a.off.Count - 1] + aLast.Half.y;
                        if (aEnd + aisle <= b.start - b.slots[0].Half.y + Eps) break;
                        float baseOff = a.off[a.off.Count - 1] + aLast.Half.y + aisle + b.slots[0].Half.y;
                        for (int i = 0; i < b.slots.Count; i++) { a.slots.Add(b.slots[i]); a.off.Add(baseOff + b.off[i]); }
                        float start = 0f;
                        for (int i = 0; i < a.slots.Count; i++) start += want[a.slots[i]] - a.off[i];
                        blocks[blocks.Count - 2] = (a.slots, a.off, start / a.slots.Count);
                        blocks.RemoveAt(blocks.Count - 1);
                    }
                }
                foreach (var (members, off, start) in blocks)
                    for (int i = 0; i < members.Count; i++) members[i].Z = start + off[i];
            }
        }

        private static int Depth(Transform t)
        {
            int d = 0;
            for (; t.parent != null; t = t.parent) d++;
            return d;
        }
    }
}
