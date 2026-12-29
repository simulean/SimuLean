using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Footprint = SimuLean.Unity.Editor.ModelLayout.Footprint;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A scene's layout as data and what is wrong with it, without rendering: every object of the model with its place, its
    /// footprint on the floor (a rectangle turned with the object, <see cref="ModelLayout.FootprintOf(GameObject)"/>), its
    /// 3D model and its stage along the flow, the decoration around it, the floors and the building; and the checks —
    /// footprints that overlap, gaps narrower than an aisle, flow steps that run against +X, connections that cross another
    /// element, objects off the floor or outside the building, objects floating, decoration inside an element. Each check
    /// is a function of a <see cref="Layout"/> answering <see cref="Problem"/>s, so <c>simulean_model section=layout</c>
    /// answers them, <c>simulean_validate</c> / <c>simulean_move</c> report the same overlaps and an automatic arrangement
    /// can tell what it left. Renderers' boxes only (no meshes or colliders): cheap, and coarse where a box is much larger
    /// than its mesh. Reads the scene as edited (Play adds the run's items and member views). Read-only.
    /// </summary>
    internal static class LayoutCheck
    {
        /// <summary>The narrowest clear gap (m) between two footprints that is not reported (<c>aisle=</c>, default of
        /// <c>simulean_model section=layout</c>): about the width a person needs to walk between two machines with a tote
        /// or a hand trolley; a forklift or AGV aisle is about 3 m, which a model with vehicles passes as <c>aisle=3</c>.</summary>
        public const float DefaultAisle = 1f;

        /// <summary>Two footprints closer than this (m) touch rather than overlap or leave a gap (as <c>simulean_validate</c>).</summary>
        public const float Touch = ModelLayout.OverlapTolerance;

        /// <summary>A bottom more than this (m) above the ground with nothing holding it floats: a model's feet, a pallet
        /// under it or the floor's own thickness are a few centimetres.</summary>
        public const float FloatHeight = 0.2f;

        /// <summary>A flow step whose target stands this much (m) or more behind its source along X runs against the flow
        /// (the layout rule: the flow runs along +X); less is two stations side by side.</summary>
        public const float BackwardDistance = 1f;

        /// <summary>Two footprints face each other across a gap when their sides share at least this length (m); a
        /// corner-to-corner gap is a way round, not an aisle.</summary>
        public const float MinFacing = 0.5f;

        /// <summary>Renderers wider or deeper than this (m) are the ground or the site, not an object (as the view check).</summary>
        public const float MaxObjectSize = ViewCheck.DefaultMaxOccluderSize;

        /// <summary>A building's walls enclose at least this much (m) in both directions; less is a single wall.</summary>
        public const float MinBuilding = 4f;

        public enum ItemKind { Element, Team, Tool, Node, Decor }

        public enum ProblemKind { Overlap, Floating, OffFloor, OutsideBuilding, ReversedFlow, CrossingConnection, DecorInElement, NarrowGap,
                                  DecorOverlap, UnsupportedRunway, BuildingInElement }

        /// <summary>Error: the picture shows it wrong (elements inside each other, in the air, off the floor). Warning: a
        /// layout a reader would question (flow backwards, a line through a station, outside the hall, a member or decoration
        /// inside an element). Info: worth knowing (a narrow gap).</summary>
        public enum Severity { Info, Warning, Error }

        /// <summary>One problem: its kind, severity, sentence, the objects it names and its size (m: the overlap, the gap,
        /// the height, the distance backwards; 0 when none).</summary>
        public readonly struct Problem
        {
            public readonly ProblemKind Kind;
            public readonly Severity Severity;
            public readonly string Text;
            public readonly IReadOnlyList<string> Objects;
            public readonly float Amount;

            /// <summary>The objects it is about (the same order as <see cref="Objects"/>): who is concerned, whatever the names.</summary>
            public readonly IReadOnlyList<GameObject> Sources;

            public Problem(ProblemKind kind, Severity severity, string text, float amount, params string[] objects)
            {
                Kind = kind; Severity = severity; Text = text; Amount = amount; Objects = objects; Sources = Array.Empty<GameObject>();
            }

            private Problem(Problem p, GameObject[] sources)
            {
                Kind = p.Kind; Severity = p.Severity; Text = p.Text; Amount = p.Amount; Objects = p.Objects; Sources = sources;
            }

            /// <summary>The same problem, about these objects.</summary>
            public Problem About(params GameObject[] sources) => new Problem(this, sources);

            /// <summary>It names one of <paramref name="names"/> (null = any).</summary>
            public bool Names(ICollection<string> names) => names == null || Objects.Any(names.Contains);

            /// <summary>It is about one of <paramref name="objects"/>.</summary>
            public bool Concerns(ICollection<GameObject> objects) => Sources.Any(objects.Contains);

            /// <summary>It is only about parts of <paramref name="whole"/>.</summary>
            public bool Within(GameObject whole) => Sources.Count > 0 && Sources.All(s => s != null && s.transform.IsChildOf(whole.transform));

            public override string ToString() => Text;
        }

        /// <summary>Something that stands on the floor: an element, a team member, a decoration — its world box and its
        /// footprint turned with it.</summary>
        public sealed class Body
        {
            public GameObject Object;
            public Bounds Box;
            public Footprint Plan;
            /// <summary>The rectangles it is made of when one is much more than it covers (a conveyor that turns), else null.</summary>
            public List<Footprint> Parts;
            /// <summary>Where it would stand after a planned move (<see cref="Move"/>); null = where it stands.</summary>
            public Vector3? Planned;

            public Vector3 Position => Planned ?? Object.transform.position;
        }

        /// <summary>One object of the layout.</summary>
        public sealed class Item
        {
            public GameObject Object;
            public string Name;
            public ItemKind Kind;
            /// <summary>Its type: an element's without the Unity prefix, Team, List, Downtime, Reaction, FloorZone, Sign,
            /// Node, Decor.</summary>
            public string Type;
            /// <summary>The world box of its own renderers (a team: of its members' previews); null = none.</summary>
            public Bounds? Box;
            /// <summary>Its footprint on the floor in its own frame (a team: its members' in the team's frame); null = none.</summary>
            public Footprint? Plan;
            /// <summary>An element's footprint in parts (<see cref="Body.Parts"/>); null: one rectangle.</summary>
            public List<Footprint> Parts;
            /// <summary>A team's members: each preview with its box and footprint.</summary>
            public readonly List<Body> Members = new List<Body>();
            /// <summary>A team of cranes, or a crane placed as decoration: carried by its runway or legs, above what it
            /// serves (not compared for overlaps, nor floating).</summary>
            public bool Carried;
            /// <summary>Its stage along the flow (<see cref="ModelLayout.FlowStages"/>; elements and lists), else -1.</summary>
            public int Stage = -1;
            /// <summary>The 3D model it shows (a library model, a station model, a decoration's prefab), or null.</summary>
            public string Model;

            /// <summary>Where it would stand after a planned move (<see cref="Move"/>); null = where it stands.</summary>
            public Vector3? Planned;
            internal Pose? Moved;

            public Vector3 Position => Planned ?? Object.transform.position;
            /// <summary>Its centre on the floor (x, z): its footprint's, else its position.</summary>
            public Vector2 FloorCenter => Plan?.Center ?? new Vector2(Position.x, Position.z);
            /// <summary>It stands on the floor as a body (an element with renderers).</summary>
            public Body AsBody => Box != null && Plan != null ? new Body { Object = Object, Box = Box.Value, Plan = Plan.Value, Parts = Parts, Planned = Planned } : null;
        }

        /// <summary>The layout of a scene: its objects, floors, building and flow steps.</summary>
        public sealed class Layout
        {
            public Scene Scene;
            public readonly List<Item> Items = new List<Item>();
            /// <summary>The floors (<see cref="SceneFloor.IsFloor(Renderer)"/>).</summary>
            public readonly List<Bounds> Floors = new List<Bounds>();
            /// <summary>The building's walls' box (<see cref="UnityModularWall"/>), null without a building.</summary>
            public Bounds? Building;
            /// <summary>The building kit's walls and columns (<see cref="UnityModularWall"/>, <see cref="UnitySteelColumn"/>) with
            /// their renderers' box: what <see cref="BuildingInElements"/> checks, piece by piece.</summary>
            internal readonly Dictionary<GameObject, Bounds> BuildingPieces = new Dictionary<GameObject, Bounds>();
            /// <summary>The flow connections between two elements of the layout.</summary>
            public readonly List<(Item from, Item to)> Flows = new List<(Item, Item)>();
            /// <summary>Every renderer box that may hold an object up — model objects, decoration, the building kit — with
            /// the object it belongs to.</summary>
            internal readonly List<(Bounds box, GameObject owner)> Solids = new List<(Bounds, GameObject)>();
            internal float DefaultGround;
            /// <summary>The runways of the overhead cranes that do not stand on columns of their own
            /// (<see cref="UnityOverheadCrane.buildColumns"/> off): the crane's name (its team's), each rail's ends on the floor
            /// and the rail's height.</summary>
            internal readonly List<(string crane, GameObject owner, Vector2 a, Vector2 b, float rail)> Runways = new List<(string, GameObject, Vector2, Vector2, float)>();
            /// <summary>Where the building kit's crane brackets carry a runway (<see cref="UnitySteelColumn.bracket"/>): the
            /// runway axis on the floor and the rail's height.</summary>
            internal readonly List<(Vector2 at, float rail)> Brackets = new List<(Vector2, float)>();

            public IEnumerable<Item> Of(ItemKind kind) => Items.Where(i => i.Kind == kind);

            /// <summary>The ground under an object whose bottom is at <paramref name="bottom"/>: the highest floor under
            /// <paramref name="at"/> that is not above that bottom (a mezzanine under what stands on it), else
            /// <see cref="GroundUnder"/>.</summary>
            public float GroundBelow(Vector3 at, float bottom)
            {
                float best = float.MinValue;
                foreach (var f in Floors)
                    if (at.x >= f.min.x && at.x <= f.max.x && at.z >= f.min.z && at.z <= f.max.z && f.max.y <= bottom + FloatHeight)
                        best = Mathf.Max(best, f.max.y);
                return best > float.MinValue ? best : LayoutCheck.GroundUnder(Floors, DefaultGround, at);
            }

            /// <summary>The model's box: the elements' and members' boxes and the places of the other model objects (not the
            /// decoration); null for an empty scene.</summary>
            public Bounds? ModelBounds
            {
                get
                {
                    Bounds? all = null;
                    foreach (var i in Items.Where(i => i.Kind != ItemKind.Decor))
                    {
                        if (i.Kind == ItemKind.Team) { foreach (var m in i.Members) all = Union(all, m.Box); if (i.Members.Count == 0) all = Union(all, new Bounds(i.Position, Vector3.zero)); }
                        else all = Union(all, i.Box ?? new Bounds(i.Position, Vector3.zero));
                    }
                    return all;
                }
            }
        }

        /// <summary>The ground height under <paramref name="at"/> among <paramref name="floors"/>: the lowest floor whose
        /// footprint holds it, else the lowest floor, else <paramref name="fallback"/> (the view check's camera test).</summary>
        internal static float GroundUnder(IReadOnlyList<Bounds> floors, float fallback, Vector3 at)
        {
            float best = float.MaxValue;
            foreach (var f in floors)
                if (at.x >= f.min.x && at.x <= f.max.x && at.z >= f.min.z && at.z <= f.max.z) best = Mathf.Min(best, f.max.y);
            if (best < float.MaxValue) return best;
            foreach (var f in floors) best = Mathf.Min(best, f.max.y);
            return best < float.MaxValue ? best : fallback;
        }

        // ── reading the scene ────────────────────────────────────────────────

        /// <summary>The layout of the active scene (or of <paramref name="scene"/>, or of <paramref name="root"/>'s scene
        /// with its model objects under it). <paramref name="bodiesOnly"/> = the elements and teams alone (what the overlap
        /// check needs: no flow, floors or decoration).</summary>
        public static Layout Of(GameObject root = null, bool bodiesOnly = false, Scene? scene = null)
        {
            var sc = scene ?? (root != null ? root.scene : SceneManager.GetActiveScene());
            bool InModel(Component c) => c != null && c.gameObject.activeInHierarchy && c.gameObject.scene == sc
                                         && (root == null || c.transform.IsChildOf(root.transform));
            TeamMemberPreviews.EnsureAll();
            var layout = new Layout { Scene = sc };
            var controller = UnityCompat.FindInScene<SimCameraController>(sc);
            layout.DefaultGround = controller != null ? controller.groundHeight : 0f;

            foreach (var e in UnityCompat.FindAllInHierarchyOrder<SElement>().Where(InModel))
                layout.Items.Add(new Item
                {
                    Object = e.gameObject, Name = e.name, Kind = ItemKind.Element, Type = SimuLeanCommands.WithoutUnityPrefix(e.GetType().Name),
                    Box = ModelLayout.BoundsOf(e.gameObject), Plan = ModelLayout.FootprintOf(e.gameObject), Parts = PartsOf(e.gameObject), Model = ModelName(e.gameObject),
                });
            foreach (var t in UnityCompat.FindAllInHierarchyOrder<UnityResourceTeam>().Where(InModel))
            {
                var item = new Item
                {
                    Object = t.gameObject, Name = t.name, Kind = ItemKind.Team, Type = "Team",
                    Carried = IsCrane(t.memberPrefab) || (t.craneRigs != null && t.craneRigs.Count > 0),
                };
                var preview = t.transform.Find(TeamMemberPreviews.Child);
                if (preview != null)
                {
                    foreach (Transform m in preview)
                    {
                        var b = ModelLayout.BoundsOf(m.gameObject);
                        var plan = ModelLayout.FootprintOf(m.gameObject);
                        if (b != null && plan != null) item.Members.Add(new Body { Object = m.gameObject, Box = b.Value, Plan = plan.Value });
                    }
                    item.Plan = ModelLayout.FootprintOf(t.transform, item.Members.SelectMany(m => ModelLayout.OwnRenderers(m.Object)));
                }
                foreach (var m in item.Members) item.Box = Union(item.Box, m.Box);
                // a gantry standing in the scene shows a crane team's member too
                item.Carried |= item.Members.Any(m => IsCrane(m.Object));
                if (item.Members.Count > 0) item.Model = ModelName(item.Members[0].Object);
                layout.Items.Add(item);
            }
            if (bodiesOnly) return layout;

            void AddTool(Component c, string type, bool body)
                => layout.Items.Add(new Item
                {
                    Object = c.gameObject, Name = c.name, Kind = ItemKind.Tool, Type = type,
                    Box = body ? ModelLayout.BoundsOf(c.gameObject) : null, Plan = body ? ModelLayout.FootprintOf(c.gameObject) : null,
                });
            foreach (var l in UnityCompat.FindAllInHierarchyOrder<UnitySimList>().Where(InModel)) AddTool(l, "List", false);
            foreach (var d in UnityCompat.FindAllInHierarchyOrder<UnityDowntime>().Where(InModel)) AddTool(d, "Downtime", false);
            foreach (var r in UnityCompat.FindAllInHierarchyOrder<UnityReaction>().Where(InModel)) AddTool(r, "Reaction", false);
            foreach (var z in UnityCompat.FindAllInHierarchyOrder<UnityFloorZone>().Where(InModel)) AddTool(z, "FloorZone", true);
            foreach (var s in UnityCompat.FindAllInHierarchyOrder<UnitySign>().Where(InModel)) AddTool(s, "Sign", true);
            foreach (var n in UnityCompat.FindAllInHierarchyOrder<UnityTransportNode>().Where(InModel))
                layout.Items.Add(new Item { Object = n.gameObject, Name = n.name, Kind = ItemKind.Node, Type = "Node" });

            // the flow stages of the elements and lists, the flow steps between two elements (the connections read once)
            var connections = SceneConnections.All();
            var staged = layout.Items.Where(i => i.Kind == ItemKind.Element || i.Type == "List").ToList();
            var stages = ModelLayout.FlowStages(staged.Select(i => i.Object).ToList(), connections);
            foreach (var i in staged) i.Stage = stages[i.Object];
            var byObject = layout.Items.Where(i => i.Kind == ItemKind.Element).ToDictionary(i => i.Object);
            foreach (var c in connections)
                if (c.IsValid && c.Kind == ConnectionKind.Flow && byObject.TryGetValue(c.From.gameObject, out var a)
                    && byObject.TryGetValue(c.To.gameObject, out var b) && a != b)
                    layout.Flows.Add((a, b));

            // the scene's renderers: the floors, the building, the decoration and what may hold an object up
            var decor = new Dictionary<GameObject, (Item item, List<Renderer> renderers)>();
            Bounds? building = null;
            foreach (var r in UnityCompat.FindAll<Renderer>())
            {
                if (!ModelLayout.IsSolid(r) || !r.gameObject.activeInHierarchy || r.gameObject.scene != sc) continue;
                if (ModelLayout.IsHiddenView(r.transform, null)) continue;
                var owner = ModelLayout.OwnerOf(r.transform);
                var box = r.bounds;
                if (SceneFloor.IsFloor(r, owner)) { layout.Floors.Add(box); continue; }
                if (box.size.x > MaxObjectSize || box.size.z > MaxObjectSize || owner is FloorPlanUnderlay) continue;
                GameObject holder;
                if (owner is ModularAssetBehaviour kit)
                {
                    // the building kit: no decoration, but it holds things up (a hall light, a wall sign, a crane's runway)
                    if (kit is UnityModularWall) building = Union(building, box);
                    // the building's pieces, not those of a model object (a crane team's own columns)
                    if ((kit is UnityModularWall || kit is UnitySteelColumn) && kit.GetComponentInParent<SElement>(true) == null
                        && kit.GetComponentInParent<UnityResourceTeam>(true) == null)
                        layout.BuildingPieces[kit.gameObject] = layout.BuildingPieces.TryGetValue(kit.gameObject, out var had) ? Union(had, box).Value : box;
                    holder = kit.gameObject;
                }
                else if (owner == null)
                {
                    // decoration: grouped by the placed model it belongs to (its outermost prefab instance), else its object
                    holder = PrefabUtility.GetOutermostPrefabInstanceRoot(r.gameObject) ?? r.gameObject;
                    if (!decor.TryGetValue(holder, out var d))
                    {
                        string source = PrefabUtility.IsAnyPrefabInstanceRoot(holder)
                            ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(holder)?.name : null;
                        decor[holder] = d = (new Item { Object = holder, Name = holder.name, Kind = ItemKind.Decor, Type = "Decor", Model = source,
                                                        Carried = IsCrane(holder) },
                                             new List<Renderer>());
                    }
                    d.item.Box = Union(d.item.Box, box);
                    d.renderers.Add(r);
                }
                else holder = owner is UnityResourceTeam team ? MemberOf(team, r.transform) : owner.gameObject;
                layout.Solids.Add((box, holder));
            }
            foreach (var (item, renderers) in decor.Values)
            {
                item.Plan = ModelLayout.FootprintOf(item.Object.transform, renderers);
                layout.Items.Add(item);
            }
            // the overhead cranes' runways without columns of their own, and the brackets that may carry them
            foreach (var crane in SceneDress.InScene<UnityOverheadCrane>(sc))
            {
                if (!crane.buildRunways || crane.buildColumns || (root != null && !crane.transform.IsChildOf(root.transform))) continue;
                var team = crane.GetComponentInParent<UnityResourceTeam>();
                string name = team != null ? team.name : crane.name;
                float rail = crane.transform.position.y + crane.railHeight;
                foreach (int sx in new[] { 1, -1 })
                {
                    Vector3 a = crane.transform.TransformPoint(new Vector3(sx * crane.span * 0.5f, 0f, -crane.runwayLength * 0.5f));
                    Vector3 b = crane.transform.TransformPoint(new Vector3(sx * crane.span * 0.5f, 0f, crane.runwayLength * 0.5f));
                    layout.Runways.Add((name, crane.gameObject, new Vector2(a.x, a.z), new Vector2(b.x, b.z), rail));
                }
            }
            if (layout.Runways.Count > 0)
                foreach (var col in SceneDress.InScene<UnitySteelColumn>(sc))
                {
                    if (!col.bracket) continue;
                    var at = col.transform.position + col.transform.forward * UnitySteelColumn.BracketReach;
                    layout.Brackets.Add((new Vector2(at.x, at.z), col.transform.position.y + col.railHeight));
                }
            if (building != null && building.Value.size.x >= MinBuilding && building.Value.size.z >= MinBuilding) layout.Building = building;
            return layout;
        }

        /// <summary>A crane: an overhead or gantry crane (<see cref="UnityResourceTeam.IsCraneMember"/>) or a luffing jib
        /// crane — it reaches over what it serves.</summary>
        internal static bool IsCrane(GameObject go)
            => go != null && (UnityResourceTeam.IsCraneMember(go) || go.GetComponentInChildren<LevelLuffingCraneView>(true) != null);

        // the member preview a team's renderer belongs to, else the team
        private static GameObject MemberOf(UnityResourceTeam team, Transform t)
        {
            var preview = team.transform.Find(TeamMemberPreviews.Child);
            if (preview != null)
                for (; t != null && t != team.transform; t = t.parent)
                    if (t.parent == preview) return t.gameObject;
            return team.gameObject;
        }

        /// <summary>The 3D model an object shows: its station model's choice, else the first library model under it (a
        /// prefab instance of a library model) that is not an element nested in it, else null.</summary>
        internal static string ModelName(GameObject go)
        {
            var station = go.GetComponent<StationModel>();
            if (station != null && station.Chosen != null) return station.Chosen.name;
            var self = go.GetComponent<SElement>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                if (self != null && t.GetComponentInParent<SElement>(true) != self) continue;   // a nested element's own model
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject);
                if (source == null) continue;
                string path = AssetDatabase.GetAssetPath(source);
                if (LibraryModels.IsLibraryPath(path)) return source.name;
            }
            return null;
        }

        // ── a planned layout ─────────────────────────────────────────────────

        /// <summary>A rigid move on the floor: from a place to another, turned about the vertical by <c>Turn</c> degrees.</summary>
        public readonly struct Pose
        {
            public readonly Vector3 From, To;
            public readonly float Turn;
            public Pose(Vector3 from, Vector3 to, float turn) { From = from; To = to; Turn = turn; }

            /// <summary>Where a point carried by the move goes.</summary>
            public Vector3 Apply(Vector3 p) => To + Quaternion.Euler(0f, Turn, 0f) * (p - From);
        }

        /// <summary>The move that carries <paramref name="t"/>: its own or its nearest moved parent's; null = none.</summary>
        internal static Pose? MoveOf(IReadOnlyDictionary<GameObject, Pose> moves, Transform t)
        {
            for (; t != null; t = t.parent)
                if (moves.TryGetValue(t.gameObject, out var pose)) return pose;
            return null;
        }

        /// <summary>
        /// The layout as it would stand after <paramref name="moves"/> (each object with what it holds): every box, footprint,
        /// member and place under a moved object carried with it, in place in <paramref name="layout"/>, the scene untouched —
        /// so an arrangement's preview is checked on the boxes it plans. The floors and the building stay.
        /// </summary>
        public static void Move(Layout layout, IReadOnlyDictionary<GameObject, Pose> moves)
        {
            if (moves.Count == 0) return;
            foreach (var i in layout.Items)
            {
                if (MoveOf(moves, i.Object.transform) is Pose p)
                {
                    i.Planned = p.Apply(i.Object.transform.position);
                    i.Moved = p;
                    if (i.Box != null) i.Box = Carry(i.Box.Value, p);
                    if (i.Plan != null) i.Plan = Carry(i.Plan.Value, p);
                    i.Parts = i.Parts?.ConvertAll(f => Carry(f, p));
                }
                foreach (var m in i.Members)
                    if (MoveOf(moves, m.Object.transform) is Pose q)
                    {
                        m.Planned = q.Apply(m.Object.transform.position);
                        m.Box = Carry(m.Box, q);
                        m.Plan = Carry(m.Plan, q);
                    }
            }
            for (int k = 0; k < layout.Solids.Count; k++)
            {
                var (box, owner) = layout.Solids[k];
                if (owner != null && MoveOf(moves, owner.transform) is Pose p) layout.Solids[k] = (Carry(box, p), owner);
            }
        }

        private static Bounds Carry(Bounds b, Pose p)
        {
            if (Mathf.Abs(Mathf.DeltaAngle(0f, p.Turn)) < 0.01f) return new Bounds(p.Apply(b.center), b.size);
            var r = new Bounds(p.Apply(b.min), Vector3.zero);
            for (int i = 1; i < 8; i++)
                r.Encapsulate(p.Apply(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z)));
            return r;
        }

        private static Footprint Carry(Footprint f, Pose p)
        {
            var c = p.Apply(new Vector3(f.Center.x, 0f, f.Center.y));
            float dy = p.To.y - p.From.y;
            return new Footprint(new Vector2(c.x, c.z), f.Yaw + p.Turn, f.Half, f.MinY + dy, f.MaxY + dy);
        }

        // ── the checks ───────────────────────────────────────────────────────

        /// <summary>Every check, errors first (then warnings, then information), each kind in the order of the objects.</summary>
        public static List<Problem> Check(Layout layout, float aisle = DefaultAisle)
            => Overlaps(layout).Concat(Floating(layout)).Concat(OffFloor(layout)).Concat(OutsideBuilding(layout))
                               .Concat(ReversedFlows(layout)).Concat(CrossingConnections(layout)).Concat(DecorInElements(layout))
                               .Concat(NarrowGaps(layout, aisle)).Concat(DecorOverlaps(layout)).Concat(UnsupportedRunways(layout))
                               .Concat(BuildingInElements(layout))
                               .OrderByDescending(p => p.Severity).ToList();   // a stable sort: each kind keeps its order

        // what stands on the floor as the model: each element's body and each member's (a crane team's members only when
        // <paramref name="carried"/>: they run above what they serve)
        private static List<(Item item, Body body, string label)> Bodies(Layout layout, bool carried = false)
        {
            var list = new List<(Item, Body, string)>();
            foreach (var i in layout.Items)
            {
                if (i.Kind == ItemKind.Element && i.AsBody is Body b) list.Add((i, b, $"'{i.Name}'"));
                else if (i.Kind == ItemKind.Team && (carried || !i.Carried))
                    foreach (var m in i.Members) list.Add((i, m, $"team member '{m.Object.name.Replace(" (preview)", "")}' of '{i.Name}'"));
            }
            return list;
        }

        private static bool Nested(GameObject a, GameObject b) => a.transform.IsChildOf(b.transform) || b.transform.IsChildOf(a.transform);

        /// <summary>Footprints overlapping on the floor by more than <see cref="Touch"/> (their turned rectangles, separating
        /// axes): two elements (an error) or an element and a team member, or two members of two teams (a warning: a member
        /// stands where it works); an element and one nested in it, two members of one team, a crane team's members (they
        /// run above what they serve), a member and an element its team serves (it stands there to work) and a conveyor and what it
        /// feeds or is fed by where they meet (the joint of two conveyors is for their own check) are not compared.</summary>
        public static IEnumerable<Problem> Overlaps(Layout layout)
        {
            var bodies = Bodies(layout);
            for (int i = 0; i < bodies.Count; i++)
                for (int j = i + 1; j < bodies.Count; j++)
                {
                    var a = bodies[i];
                    var b = bodies[j];
                    if (a.item == b.item && a.item.Kind == ItemKind.Team) continue;
                    var o = PlanOverlap(a.body, b.body);
                    if (o.depth <= Touch || Nested(a.body.Object, b.body.Object)) continue;
                    bool member = a.item.Kind == ItemKind.Team || b.item.Kind == ItemKind.Team;
                    if (member ? WorksAt(a.item, b.item) || WorksAt(b.item, a.item) : MeetAtAJoint(a.item, a.body, b.item, b.body)) continue;
                    yield return new Problem(ProblemKind.Overlap, member ? Severity.Warning : Severity.Error,
                        $"{a.label} ({Dims(a.body.Plan)} m at {At(a.body.Position)}) and {b.label} ({Dims(b.body.Plan)} m at {At(b.body.Position)}) " +
                        $"overlap on the floor by {M(o.first)} × {M(o.second)} m.", o.depth, a.item.Name, b.item.Name).About(a.item.Object, b.item.Object);
                }
        }

        // the team works at the element or sets it up; who carries from it stands beside it
        private static bool WorksAt(Item team, Item element)
        {
            if (team.Kind != ItemKind.Team || element.Kind != ItemKind.Element) return false;
            var its = team.Object.GetComponent<UnityResourceTeam>();
            return its != null && element.Object.GetComponents<SElement>().Any(e => TravelEffects.WorkersOf(e).Contains(its));
        }

        // a conveyor gives its items to the other element, or takes them from it, and they overlap at the end that joins them: its exit when it
        // feeds, its entry when it is fed. A station across the belt before it is no joint, nor a belt that lies along the other. A conveyor meets a Transfer or a sorter anywhere on its body: its rectangle holds the ports, and the
        // room inside a loop
        private static bool MeetAtAJoint(Item a, Body pa, Item b, Body pb)
        {
            var ea = a.Object.GetComponent<SElement>();
            var eb = b.Object.GetComponent<SElement>();
            bool Module(SElement e) => e is UnityTransfer || e is UnityCrossBeltSorter;
            bool Moves(SElement e) => Module(e) || e is UnityLengthLimitedQueue;
            bool Feeds(SElement from, SElement to) => from.nextElements != null && from.nextElements.Contains(to) && !(from.transportBy != null && from.transportBy.IsUsed);
            if (ea == null || eb == null || !Moves(ea) && !Moves(eb) || !Feeds(ea, eb) && !Feeds(eb, ea)) return false;
            if (Moves(ea) && Moves(eb) && (Module(ea) || Module(eb))) return true;
            if (Inside(pa.Plan, pb.Plan) > 0.5f || Inside(pb.Plan, pa.Plan) > 0.5f) return false;
            bool Ends(Item belt, SElement e, SElement other, Body on)
                => e is UnityLengthLimitedQueue lane && new[] { true, false }.Where(exits => exits ? Feeds(e, other) : Feeds(other, e)).SelectMany(exits => EndsOf(belt, lane, exits))
                                                                             .Any(p => (on.Parts ?? new List<Footprint> { on.Plan }).Any(f => Reaches(f, p)));
            return Module(ea) || Module(eb) || Ends(a, ea, eb, pb) || Ends(b, eb, ea, pa);
        }

        // where a conveyor's lanes give their items (or take them), on the floor, where the item would stand
        private static IEnumerable<Vector2> EndsOf(Item belt, UnityLengthLimitedQueue lane, bool exits)
        {
            Vector2 Placed(Vector3 p)
            {
                if (belt.Moved is Pose moved) p = moved.Apply(p);
                return new Vector2(p.x, p.z);
            }
            if (ConveyorLayout.LaneBody(lane) is ConveyorLayout.Body drawn) { yield return Placed(exits ? drawn.Exit : drawn.Entry); yield break; }
            for (int k = 0; k < (lane.laneLengths?.Count ?? 0); k++)
            {
                lane.PoseOnLane(k, exits ? 0f : lane.LaneLength(k), out Vector3 at, out _);
                yield return Placed(at);
            }
        }

        private static bool Reaches(Footprint f, Vector2 p)
        {
            var l = f.Local(p);
            return Mathf.Abs(l.x) <= f.Half.x + Touch && Mathf.Abs(l.y) <= f.Half.y + Touch;
        }

        // the share of a rectangle's long centre line that lies inside another
        private static float Inside(Footprint f, Footprint of)
        {
            const int points = 20;
            var along = f.Half.x >= f.Half.y ? f.AxisX * f.Half.x : f.AxisZ * f.Half.y;
            int within = 0;
            for (int i = 0; i < points; i++)
            {
                var d = f.Center + along * (2f * (i + 0.5f) / points - 1f) - of.Center;
                if (Mathf.Abs(Vector2.Dot(d, of.AxisX)) <= of.Half.x && Mathf.Abs(Vector2.Dot(d, of.AxisZ)) <= of.Half.y) within++;
            }
            return within / (float)points;
        }

        /// <summary>Above this height (m) a model whose pivot is its top — a lamp, a cable tray, a sign: its suspension point —
        /// hangs (from a roof the scene need not have) and does not float.</summary>
        public const float HangHeight = 2f;

        // decoration made to hang: its pivot at its top (the suspension point), high above the floor
        private static bool Hangs(GameObject go, Bounds box)
            => go != null && box.min.y > HangHeight && Mathf.Abs(box.max.y - go.transform.position.y) < 0.15f;

        /// <summary>Elements, team members (not a crane team's: their runway or legs carry them) and decoration whose bottom
        /// is more than <see cref="FloatHeight"/> above the floor below it (a mezzanine counts) with nothing holding it:
        /// another box — the model's, decoration, the building kit — touching it on the floor whose top is near its bottom,
        /// that spans its bottom (a rack, a wall) or whose bottom is near its top (hung from a beam).</summary>
        public static IEnumerable<Problem> Floating(Layout layout)
        {
            var checks = Bodies(layout).Select(b => (b.item, b.body.Object, b.body.Box, b.label))
                .Concat(layout.Of(ItemKind.Decor).Where(d => d.Box != null && !d.Carried).Select(d => (item: d, Object: d.Object, Box: d.Box.Value, label: $"decoration '{d.Name}'")));
            foreach (var (item, go, box, label) in checks)
            {
                float above = box.min.y - layout.GroundBelow(box.center, box.min.y);
                if (above <= FloatHeight) continue;
                if (item.Kind == ItemKind.Decor && Hangs(go, box)) continue;
                bool held = false;
                foreach (var s in layout.Solids)
                {
                    // the cheap box tests first
                    if (Overlap1(s.box.min.x, s.box.max.x, box.min.x, box.max.x) < -Touch || Overlap1(s.box.min.z, s.box.max.z, box.min.z, box.max.z) < -Touch) continue;
                    bool under = s.box.min.y <= box.min.y + Touch && s.box.max.y >= box.min.y - FloatHeight;
                    bool over = s.box.min.y >= box.max.y - FloatHeight && s.box.min.y <= box.max.y + FloatHeight;
                    if (!under && !over) continue;
                    if (s.owner == go || (s.owner != null && Nested(s.owner, go))) continue;
                    held = true;
                    break;
                }
                if (held) continue;
                yield return new Problem(ProblemKind.Floating, item.Kind == ItemKind.Decor ? Severity.Warning : Severity.Error,
                    $"{Capital(label)} floats {M(above)} m above the floor with nothing under it.", above, item.Name).About(item.Object);
            }
        }

        /// <summary>Elements and team members (errors) and floor zones (warnings) not on the floor, wholly or partly (the
        /// corners of their turned footprints) — none when the scene has no floor.</summary>
        public static IEnumerable<Problem> OffFloor(Layout layout)
        {
            if (layout.Floors.Count == 0) yield break;
            var checks = Bodies(layout, carried: true).Select(b => (b.item, b.body.Plan, b.label))
                .Concat(layout.Items.Where(i => i.Type == "FloorZone" && i.Plan != null).Select(i => (item: i, Plan: i.Plan.Value, label: $"zone '{i.Name}'")));
            foreach (var (item, plan, label) in checks)
            {
                int inside = plan.Corners(Touch).Count(p => layout.Floors.Any(f => Holds(f, p)));
                if (inside == 4) continue;
                yield return new Problem(ProblemKind.OffFloor, item.Kind == ItemKind.Tool ? Severity.Warning : Severity.Error,
                    $"{Capital(label)} stands {(inside == 0 ? "off" : "partly off")} the floor.", 0f, item.Name).About(item.Object);
            }
        }

        /// <summary>Elements and team members outside the building's walls, wholly or partly — none without a building
        /// (a source or a sink outside a door may be meant: a warning).</summary>
        public static IEnumerable<Problem> OutsideBuilding(Layout layout)
        {
            if (layout.Building == null) yield break;
            var hall = layout.Building.Value;
            foreach (var (item, body, label) in Bodies(layout, carried: true))
            {
                int inside = body.Plan.Corners(Touch).Count(p => Holds(hall, p));
                if (inside == 4) continue;
                yield return new Problem(ProblemKind.OutsideBuilding, Severity.Warning,
                    $"{Capital(label)} stands {(inside == 0 ? "outside" : "partly outside")} the building.", 0f, item.Name).About(item.Object);
            }
        }

        /// <summary>Flow steps forward along the flow (to a later stage: a loop back is meant) whose target stands
        /// <see cref="BackwardDistance"/> or more behind the source along X: the layout rule has the flow run along +X.</summary>
        public static IEnumerable<Problem> ReversedFlows(Layout layout)
        {
            foreach (var (a, b) in layout.Flows)
            {
                if (b.Stage <= a.Stage) continue;
                float back = a.FloorCenter.x - b.FloorCenter.x;
                if (back < BackwardDistance) continue;
                yield return new Problem(ProblemKind.ReversedFlow, Severity.Warning,
                    $"The flow '{a.Name}' → '{b.Name}' runs against +X: '{b.Name}' stands {M(back)} m behind '{a.Name}' (the flow runs along +X).",
                    back, a.Name, b.Name).About(a.Object, b.Object);
            }
        }

        /// <summary>Flow steps whose straight line (between the two footprints' centres, on the floor) crosses another
        /// element's turned footprint (pulled in by <see cref="Touch"/>; an element nested in one of the two ends, or holding
        /// one of them, is not counted).</summary>
        public static IEnumerable<Problem> CrossingConnections(Layout layout)
        {
            var elements = layout.Of(ItemKind.Element).Where(e => e.Plan != null).ToList();
            foreach (var (a, b) in layout.Flows)
            {
                Vector2 p = a.FloorCenter, q = b.FloorCenter;
                foreach (var c in elements)
                {
                    if (c == a || c == b) continue;
                    var plans = c.Parts ?? new List<Footprint> { c.Plan.Value };
                    if (plans.Any(f => Holds(f, p) || Holds(f, q))) continue;   // an end inside it: an overlap, said as such
                    if (!plans.Any(f => Meets(f, p, q))) continue;
                    if (Nested(c.Object, a.Object) || Nested(c.Object, b.Object)) continue;
                    yield return new Problem(ProblemKind.CrossingConnection, Severity.Warning,
                        $"The flow '{a.Name}' → '{b.Name}' crosses '{c.Name}' on the floor.", 0f, a.Name, b.Name, c.Name).About(a.Object, b.Object, c.Object);
                }
            }
        }

        // the footprint, pulled in by Touch, holds the point; is met by the segment
        private static bool Holds(Footprint plan, Vector2 p) => Inside(plan.Local(p), plan.Half - new Vector2(Touch, Touch));

        private static bool Meets(Footprint plan, Vector2 p, Vector2 q)
        {
            Vector2 half = plan.Half - new Vector2(Touch, Touch);
            return half.x > 0f && half.y > 0f && SegmentHitsBox(plan.Local(p), plan.Local(q), -half, half);
        }

        /// <summary>Decoration entering an element's or a team member's body by more than <see cref="Touch"/> on the floor
        /// (turned footprints) and in height (a decoration that encloses it — a hall, a tent — or a crane over it is not
        /// counted).</summary>
        public static IEnumerable<Problem> DecorInElements(Layout layout)
        {
            var bodies = Bodies(layout);
            foreach (var d in layout.Of(ItemKind.Decor).Where(d => d.Box != null && d.Plan != null && !d.Carried))
            {
                var dp = d.Plan.Value;
                var db = d.Box.Value;
                foreach (var (item, body, label) in bodies)
                {
                    if (Overlap1(db.min.y, db.max.y, body.Box.min.y, body.Box.max.y) <= Touch) continue;
                    var o = PlanOverlap(new Body { Plan = dp }, body);
                    if (o.depth <= Touch) continue;
                    if (Encloses(dp, db, body)) continue;
                    yield return new Problem(ProblemKind.DecorInElement, Severity.Warning,
                        $"Decoration '{d.Name}' stands inside {label} ({M(o.first)} × {M(o.second)} m on the floor).", o.depth, d.Name, item.Name).About(d.Object, item.Object);
                }
            }
        }

        /// <summary>A wall or a column of the building kit entering an element's or a team member's body by more than
        /// <see cref="Touch"/> on the floor and in height, piece by piece (the hall as a whole encloses the model, so it is not
        /// decoration: its pieces are what can stand in the way). The dressing reports its own hall's pieces through this
        /// check, so both answers agree.</summary>
        public static IEnumerable<Problem> BuildingInElements(Layout layout)
        {
            if (layout.BuildingPieces.Count == 0) yield break;
            var bodies = Bodies(layout);
            foreach (var kv in layout.BuildingPieces)
            {
                var piece = kv.Key;
                if (piece == null) continue;
                var plan = ModelLayout.FootprintOf(piece);
                if (plan == null) continue;
                var box = kv.Value;
                string what = piece.GetComponent<UnityModularWall>() != null ? "wall" : "column";
                foreach (var (item, body, label) in bodies)
                {
                    if (Nested(piece, body.Object)) continue;
                    if (Overlap1(box.min.y, box.max.y, body.Box.min.y, body.Box.max.y) <= Touch) continue;
                    var o = PlanOverlap(new Body { Plan = plan.Value }, body);
                    if (o.depth <= Touch) continue;
                    yield return new Problem(ProblemKind.BuildingInElement, Severity.Warning,
                        $"The building's {what} '{piece.name}' stands in {label} ({M(o.first)} × {M(o.second)} m on the floor).", o.depth, piece.name, item.Name)
                        .About(piece, item.Object);
                }
            }
        }

        /// <summary>Two decorations whose footprints overlap by more than <see cref="Touch"/> and whose heights meet — two
        /// chairs in one place, a pallet through a rail. Not compared: flat ones (floor tapes, below <see cref="FloatHeight"/>),
        /// cranes, one that encloses the other (a tent over a table), one nested in the other, and two loose parts of one
        /// object built by hand (siblings that are no placed model).</summary>
        public static IEnumerable<Problem> DecorOverlaps(Layout layout)
        {
            var decor = layout.Of(ItemKind.Decor).Where(d => d.Box != null && d.Plan != null && !d.Carried && d.Box.Value.size.y > FloatHeight).ToList();
            for (int i = 0; i < decor.Count; i++)
                for (int j = i + 1; j < decor.Count; j++)
                {
                    Item a = decor[i], b = decor[j];
                    Bounds ba = a.Box.Value, bb = b.Box.Value;
                    if (Overlap1(ba.min.y, ba.max.y, bb.min.y, bb.max.y) <= Touch) continue;
                    if (Overlap1(ba.min.x, ba.max.x, bb.min.x, bb.max.x) <= Touch || Overlap1(ba.min.z, ba.max.z, bb.min.z, bb.max.z) <= Touch) continue;
                    var o = PlanOverlap(a.Plan.Value, b.Plan.Value);
                    if (o.depth <= Touch || Nested(a.Object, b.Object)) continue;
                    if (a.Object.transform.parent == b.Object.transform.parent && a.Object.transform.parent != null
                        && !PrefabUtility.IsAnyPrefabInstanceRoot(a.Object) && !PrefabUtility.IsAnyPrefabInstanceRoot(b.Object)) continue;
                    var bodyA = new Body { Object = a.Object, Box = ba, Plan = a.Plan.Value };
                    var bodyB = new Body { Object = b.Object, Box = bb, Plan = b.Plan.Value };
                    if (Encloses(a.Plan.Value, ba, bodyB) || Encloses(b.Plan.Value, bb, bodyA)) continue;
                    yield return new Problem(ProblemKind.DecorOverlap, Severity.Warning,
                        $"Decorations '{a.Name}' and '{b.Name}' stand in each other ({M(o.first)} × {M(o.second)} m on the floor).", o.depth, a.Name, b.Name).About(a.Object, b.Object);
                }
        }

        /// <summary>How far (m) a crane bracket may stand from a runway's axis and still carry it.</summary>
        public const float RunwayReach = 0.3f;

        /// <summary>Overhead-crane runways that float: a crane that does not stand on columns of its own (the default does)
        /// is carried by the building kit's crane brackets — a column whose bracket is within <see cref="RunwayReach"/> of the
        /// rail's axis, at its height; a stretch with none longer than <see cref="UnityOverheadCrane.MaxColumnSpacing"/> plus
        /// the end stops' overhang, or fewer than two, floats. One problem per crane.</summary>
        public static IEnumerable<Problem> UnsupportedRunways(Layout layout)
        {
            var reported = new HashSet<GameObject>();
            foreach (var (crane, owner, a, b, rail) in layout.Runways)
            {
                if (reported.Contains(owner) || !(FloatingStretch(a, b, rail, layout.Brackets) is float span)) continue;
                reported.Add(owner);
                yield return new Problem(ProblemKind.UnsupportedRunway, Severity.Warning,
                    $"The runway of crane '{crane}' floats: {M(span)} m of it with no column under it " +
                    "(simulean_place_model action=dress kits=cranes stands it on columns).", span, crane).About(owner);
            }
        }

        /// <summary>The longest stretch (m) of the rail from <paramref name="a"/> to <paramref name="b"/> (on the floor, its top
        /// at <paramref name="rail"/>) with no bracket under it, when it floats (fewer than two brackets, or a stretch longer
        /// than <see cref="UnityOverheadCrane.MaxColumnSpacing"/> plus the end stops' overhang); null when it is carried.</summary>
        internal static float? FloatingStretch(Vector2 a, Vector2 b, float rail, IEnumerable<(Vector2 at, float rail)> brackets)
        {
            float length = (b - a).magnitude;
            if (length < 0.01f) return null;
            Vector2 dir = (b - a) / length, across = new Vector2(-dir.y, dir.x);
            var along = new List<float>();
            foreach (var (at, h) in brackets)
            {
                if (Mathf.Abs(h - rail) > 0.25f) continue;
                float u = Vector2.Dot(at - a, dir);
                if (u < -RunwayReach || u > length + RunwayReach || Mathf.Abs(Vector2.Dot(at - a, across)) > RunwayReach) continue;
                along.Add(Mathf.Clamp(u, 0f, length));
            }
            along.Sort();
            float worst = 0f, last = 0f;
            foreach (var u in along) { worst = Mathf.Max(worst, u - last); last = u; }
            worst = Mathf.Max(worst, length - last);
            if (along.Count >= 2 && worst <= UnityOverheadCrane.MaxColumnSpacing + 1f) return null;
            return along.Count == 0 ? length : worst;
        }

        /// <summary>Two elements not linked by a flow step whose facing sides (sharing at least <see cref="MinFacing"/>)
        /// leave a clear gap wider than touching but narrower than <paramref name="aisle"/> (m; 0 = no check): nobody walks
        /// through it. Two stations the flow links stand close on purpose (a conveyor feeds a machine).</summary>
        public static IEnumerable<Problem> NarrowGaps(Layout layout, float aisle = DefaultAisle)
        {
            if (aisle <= 0f) yield break;
            var linked = new HashSet<(Item, Item)>();
            foreach (var (a, b) in layout.Flows) { linked.Add((a, b)); linked.Add((b, a)); }
            var elements = layout.Of(ItemKind.Element).Where(e => e.Plan != null).ToList();
            for (int i = 0; i < elements.Count; i++)
                for (int j = i + 1; j < elements.Count; j++)
                {
                    Item a = elements[i], b = elements[j];
                    if (linked.Contains((a, b))) continue;
                    // of a belt that turns, the part nearest to the other
                    Footprint pa = default, pb = default;
                    Vector2 axis = Vector2.zero;
                    float gap = float.MaxValue;
                    foreach (var fa in a.Parts ?? new List<Footprint> { a.Plan.Value })
                        foreach (var fb in b.Parts ?? new List<Footprint> { b.Plan.Value })
                        {
                            var (apart, across) = Separation(fa, fb);
                            if (apart < gap) { gap = apart; axis = across; pa = fa; pb = fb; }
                        }
                    // to the centimetre the answers give: an aisle laid exactly (an arrangement far from the origin) is not narrower
                    if (gap <= Touch || gap >= aisle - 0.005f) continue;
                    if (Overlap(pa, pb, new Vector2(-axis.y, axis.x)) < MinFacing) continue;
                    if (Nested(a.Object, b.Object)) continue;
                    string along = Mathf.Abs(axis.x) > 0.99f ? " along X" : Mathf.Abs(axis.y) > 0.99f ? " along Z" : "";
                    yield return new Problem(ProblemKind.NarrowGap, Severity.Info,
                        $"'{a.Name}' and '{b.Name}' leave a {M(gap)} m gap{along}, narrower than an aisle ({M(aisle)} m).", gap, a.Name, b.Name).About(a.Object, b.Object);
                }
        }

        // ── geometry ─────────────────────────────────────────────────────────

        private static Bounds? Union(Bounds? a, Bounds b)
        {
            if (a == null) return b;
            var x = a.Value;
            x.Encapsulate(b);
            return x;
        }

        private static float Overlap1(float amin, float amax, float bmin, float bmax) => Mathf.Min(amax, bmax) - Mathf.Max(amin, bmin);

        private static Vector2[] Axes(Footprint a, Footprint b) => new[] { a.AxisX, a.AxisZ, b.AxisX, b.AxisZ };

        // the axis that separates the two the most, and by how much: their sides face each other across it
        private static (float apart, Vector2 across) Separation(Footprint a, Footprint b)
        {
            var most = (apart: float.MinValue, across: Vector2.zero);
            foreach (var n in Axes(a, b))
            {
                float sep = -Overlap(a, b, n);
                if (sep > most.apart) most = (sep, n);
            }
            return most;
        }

        // how much the two rectangles overlap along the unit axis n (negative: the gap between them)
        private static float Overlap(Footprint a, Footprint b, Vector2 n)
        {
            var (a0, a1) = a.Along(n);
            var (b0, b1) = b.Along(n);
            return Overlap1(a0, a1, b0, b1);
        }

        /// <summary>How two turned rectangles overlap (separating axes): <c>depth</c> = the least overlap over their four
        /// axes (≤ 0: apart; the distance to move one to free them), <c>first</c> × <c>second</c> = the overlap along the
        /// world's X and Z when both stand square to them, else along the first one's own axes.</summary>
        internal static (float depth, float first, float second) PlanOverlap(Footprint a, Footprint b)
        {
            float depth = float.MaxValue;
            foreach (var n in Axes(a, b)) depth = Mathf.Min(depth, Overlap(a, b, n));
            bool square = a.Aligned && b.Aligned;
            Vector2 u = square ? Vector2.right : a.AxisX, v = square ? Vector2.up : a.AxisZ;
            return (depth, Overlap(a, b, u), Overlap(a, b, v));
        }

        /// <summary>The same of two bodies: of the parts that overlap the most, when either is made of several.</summary>
        internal static (float depth, float first, float second) PlanOverlap(Body a, Body b)
        {
            var whole = PlanOverlap(a.Plan, b.Plan);
            if (whole.depth <= 0f || (a.Parts == null && b.Parts == null)) return whole;
            var most = (depth: 0f, first: 0f, second: 0f);
            foreach (var p in a.Parts ?? new List<Footprint> { a.Plan })
                foreach (var q in b.Parts ?? new List<Footprint> { b.Plan })
                {
                    var o = PlanOverlap(p, q);
                    if (o.depth > most.depth) most = o;
                }
            return most;
        }

        // The strips of an element whose bed turns — one along each straight, short ones round each corner — and the rest of its
        // model as one rectangle a renderer; null when no bed of it turns.
        private static List<Footprint> PartsOf(GameObject go)
        {
            var beds = go.GetComponentsInChildren<UnityRollerConveyor>().Where(b => b.IsShaped).ToList();
            if (beds.Count == 0) return null;
            var own = ModelLayout.OwnRenderers(go).ToList();
            var parts = new List<Footprint>();
            foreach (var bed in beds)
            {
                var mine = own.Where(r => r.transform.IsChildOf(bed.transform)).ToList();
                if (!(ModelLayout.FootprintOf(bed.transform, mine) is Footprint all)) continue;
                own = own.Except(mine).ToList();
                var line = bed.CentreLineWorld();
                float half = bed.width * 0.5f + bed.railWidth;
                for (int i = 0; i + 1 < line.Count;)
                {
                    Vector3 way = Flat(line[i + 1] - line[i]);
                    int k = i + 1;
                    while (k + 1 < line.Count && Vector3.Angle(way, Flat(line[k + 1] - line[k])) < 1f) k++;
                    Vector3 a = line[i], b = line[k];
                    float length = Flat(b - a).magnitude;
                    if (length > 1e-3f)
                        parts.Add(new Footprint(new Vector2((a.x + b.x) * 0.5f, (a.z + b.z) * 0.5f), Quaternion.LookRotation(Flat(b - a)).eulerAngles.y, new Vector2(half, length * 0.5f), all.MinY, all.MaxY));
                    i = k;
                }
            }
            parts.AddRange(own.Select(r => ModelLayout.FootprintOf(r.transform, new[] { r })).Where(f => f != null).Select(f => f.Value));
            return parts.Count > 0 ? parts : null;

            static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        }

        // the decoration's footprint and height hold the whole body (a hall, a tent over it)
        private static bool Encloses(Footprint plan, Bounds box, Body body)
            => box.min.y <= body.Box.min.y + Touch && box.max.y >= body.Box.max.y - Touch
               && body.Plan.Corners().All(c => { var l = plan.Local(c); return Mathf.Abs(l.x) <= plan.Half.x + Touch && Mathf.Abs(l.y) <= plan.Half.y + Touch; });

        private static bool Holds(Bounds area, Vector2 p) => p.x >= area.min.x && p.x <= area.max.x && p.y >= area.min.z && p.y <= area.max.z;

        private static bool Inside(Vector2 p, Vector2 half) => Mathf.Abs(p.x) < half.x && Mathf.Abs(p.y) < half.y;

        /// <summary>Whether the segment <paramref name="p"/>–<paramref name="q"/> meets the rectangle (Liang–Barsky).</summary>
        internal static bool SegmentHitsBox(Vector2 p, Vector2 q, Vector2 min, Vector2 max)
        {
            float t0 = 0f, t1 = 1f;
            Vector2 d = q - p;
            bool Clip(float den, float num)
            {
                if (Mathf.Abs(den) < 1e-6f) return num >= 0f;   // parallel: inside that slab or never
                float t = num / den;
                if (den > 0f) { if (t < t1) t1 = t; }
                else if (t > t0) t0 = t;
                return t0 <= t1;
            }
            return Clip(-d.x, p.x - min.x) && Clip(d.x, max.x - p.x) && Clip(-d.y, p.y - min.y) && Clip(d.y, max.y - p.y);
        }

        private static string Dims(Footprint f) => $"{M(f.Half.x * 2f)} × {M(f.Half.y * 2f)}";
        private static string At(Vector3 p) => $"x {M(p.x)}, z {M(p.z)}";

        /// <summary>Metres to the centimetre, without trailing zeros.</summary>
        internal static string M(float v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

        private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
