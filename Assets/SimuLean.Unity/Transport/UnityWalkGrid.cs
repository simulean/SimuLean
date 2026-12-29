using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;
using UnityEngine.AI;

namespace SimuLean.Unity
{
    /// <summary>
    /// The walkable area of the layout for teams with <b>Grid</b> travel — operators, forklifts moving freely around
    /// obstacles. A rectangle centred on this transform (floor at its height), divided in
    /// cells; <see cref="Bake"/> marks each cell free or blocked from what stands in the scene — its colliders and, by
    /// default, the models without any (<see cref="BakeSource.CollidersAndModels"/>), or its NavMesh — and the
    /// result is plain data (<see cref="rows"/>) that the engine searches with its own A* — scene and headless runs
    /// use the same grid, and a layout optimiser can change it without Unity. Re-bake after moving obstacles.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Transport, "Walk Grid", Order = 3,
        Description = "Walkable area (baked from the scene's models and colliders, or the NavMesh) where resources move freely, paths by A*")]
    [AddComponentMenu("SimuLean/Walk Grid")]
    public class UnityWalkGrid : MonoBehaviour
    {
        /// <summary>Where <see cref="Bake"/> finds the obstacles. Values are only appended: saved grids keep theirs.</summary>
        public enum BakeSource
        {
            /// <summary>The colliders only (a model without one blocks nothing).</summary>
            Colliders,
            /// <summary>The NavMesh (a cell is free when the NavMesh covers its centre).</summary>
            NavMesh,
            /// <summary>The colliders, and the meshes of every object without one (<see cref="WalkGridModels"/>).</summary>
            CollidersAndModels,
        }

        [Tooltip("Size of the area along x and z (world units), centred on this transform.")]
        public Vector2 size = new Vector2(20f, 20f);
        [Min(0.05f)] public float cellSize = 0.5f;

        [Tooltip("Colliders and models (default): a cell is blocked by a collider of the mask, or by the mesh of an object " +
                 "without colliders (a station's model, decoration, the building's walls) — a closed body's inside too —, " +
                 "between the floor and the obstacle height; floors, floor zones, doors and the team members block nothing, " +
                 "and the places where people work stay reachable. Colliders: the colliders only. NavMesh: a cell is free " +
                 "when the NavMesh covers its centre.")]
        public BakeSource source = BakeSource.CollidersAndModels;
        [Tooltip("Colliders / models: layers that block (the floor is ignored: only what rises above it counts).")]
        public LayerMask obstacleMask = ~0;
        [Tooltip("Colliders / models: height checked above the floor.")]
        [Min(0.01f)] public float obstacleHeight = 1.8f;
        [Tooltip("Extra margin around obstacles (e.g. half the width of whoever walks).")]
        [Min(0f)] public float clearance = 0.2f;

        [Tooltip("Objects or elements that block nothing although their kind does (a low table, a counter people walk " +
                 "round): their models and colliders, children included. Bake again after a change (a run bakes first).")]
        public List<GameObject> exclude = new List<GameObject>();
        [Tooltip("Objects that block although their kind does not (a floor zone used as a barrier): their footprint, the " +
                 "full obstacle height, children included. Bake again after a change (a run bakes first).")]
        public List<GameObject> include = new List<GameObject>();

        [Tooltip("Side of the cells the footfall of a run is counted in (m): the grid's cells grouped to about this size — " +
                 "where people walk needs no finer. Never finer than the grid's cells.")]
        [Min(0.05f)] public float footfallCellSize = 1f;

        [Tooltip("Baked cells: one string per row along z, one char per cell along x ('#' blocked, '.' free).")]
        public List<string> rows = new List<string>();
        [Tooltip("The Exclude / Include lists the rows were baked with (a run bakes again when they changed).")]
        [HideInInspector] public string bakedWith = "";
        [Tooltip("What the rows were baked from (WalkGridModels.Fingerprint; empty = baked before it was kept).")]
        [HideInInspector] public string bakedFrom = "";

        [Tooltip("Draw the grid area and its blocked cells in the Scene view when the object is selected (default on).")]
        public bool showGrid = true;

        public int Width => Mathf.Max(1, Mathf.CeilToInt(size.x / cellSize));
        public int Depth => Mathf.Max(1, Mathf.CeilToInt(size.y / cellSize));
        public Vector3 Origin => transform.position - new Vector3(Width * cellSize, 0f, Depth * cellSize) * 0.5f;

        /// <summary>Marks every cell free or blocked (editor helper; also usable at run time before the model starts).</summary>
        [SimuLeanAction("Bake the walkable cells from the scene")]
        public void Bake()
        {
            // an excluded object's colliders are off while the colliders are read
            var off = new List<Collider>();
            if (source != BakeSource.NavMesh && exclude != null)
                foreach (var x in exclude)
                    if (InScene(x))
                        foreach (var c in x.GetComponentsInChildren<Collider>())
                            if (c.enabled) { c.enabled = false; off.Add(c); }
            try { BakeRows(); }
            finally { foreach (var c in off) c.enabled = true; }
            bakedWith = ListsKey();
            bakedFrom = WalkGridModels.Fingerprint(this);
        }

        /// <summary>True when what stands on the floor is no longer what the rows were baked from (an obstacle, a work place or
        /// a node moved, added or removed). A run keeps the rows as they are: baking again is the user's, or a layout's,
        /// decision. False when unknown: rows never baked, baked from the NavMesh, or before the fingerprint was kept. Reads
        /// the scene: for a check, not for every frame.</summary>
        public bool OlderThanScene()
            => rows != null && rows.Count > 0 && !string.IsNullOrEmpty(bakedFrom) && bakedFrom != WalkGridModels.Fingerprint(this);

        /// <summary>The Exclude / Include lists as text (empty when both are): rows baked with other lists are stale.</summary>
        public string ListsKey()
        {
            var sb = new System.Text.StringBuilder();
            if (exclude != null) foreach (var x in exclude) if (InScene(x)) sb.Append('-').Append(x.name).Append('|');
            if (include != null) foreach (var x in include) if (InScene(x)) sb.Append('+').Append(x.name).Append('|');
            return sb.ToString();
        }

        /// <summary>A list entry that counts: an object of a scene (a prefab asset dragged in is ignored).</summary>
        public static bool InScene(GameObject x) => x != null && x.scene.IsValid();

        /// <summary>True when the rows are missing, or were baked with other Exclude / Include lists.</summary>
        public bool NeedsBake => rows == null || rows.Count == 0 || (bakedWith ?? "") != ListsKey();

        private void BakeRows()
        {
            if (source != BakeSource.NavMesh) Physics.SyncTransforms();   // colliders just created / moved in the editor
            rows = new List<string>(Depth);
            Vector3 o = Origin;
            var chars = new char[Width];
            for (int iz = 0; iz < Depth; iz++)
            {
                for (int ix = 0; ix < Width; ix++)
                {
                    var c = new Vector3(o.x + (ix + 0.5f) * cellSize, o.y, o.z + (iz + 0.5f) * cellSize);
                    chars[ix] = Free(c) ? '.' : '#';
                }
                rows.Add(new string(chars));
            }
            if (source == BakeSource.CollidersAndModels) rows = WalkGridModels.Block(this, rows);
        }

        private bool Free(Vector3 cellCentre)
        {
            if (source == BakeSource.NavMesh)
                return NavMesh.SamplePosition(cellCentre, out NavMeshHit hit, cellSize * 0.5f + clearance, NavMesh.AllAreas)
                       && new Vector2(hit.position.x - cellCentre.x, hit.position.z - cellCentre.z).magnitude <= cellSize * 0.5f;
            var centre = cellCentre + Vector3.up * (WalkGridModels.Lift + obstacleHeight * 0.5f);
            var half = new Vector3(cellSize * 0.5f + clearance, obstacleHeight * 0.5f, cellSize * 0.5f + clearance);
            return !Physics.CheckBox(centre, half, Quaternion.identity, obstacleMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>The baked grid as engine data (bakes first if it never was).</summary>
        public WalkGrid Build()
        {
            if (NeedsBake) Bake();
            Vector3 o = Origin;
            return WalkGrid.FromRows(o.x, o.z, cellSize, rows, o.y);
        }

        public SimuLean.Serialization.WalkGridConfig ToConfig(string id)
        {
            if (NeedsBake) Bake();
            Vector3 o = Origin;
            return new SimuLean.Serialization.WalkGridConfig
            {
                Id = id, OriginX = o.x, OriginZ = o.z, Y = o.y, CellSize = cellSize.AsTyped(), Rows = new List<string>(rows),
                FootfallCellSize = footfallCellSize.AsTyped(),
            };
        }

        private void OnDrawGizmosSelected()
        {
            if (!showGrid) return;
            Vector3 o = Origin;
            Gizmos.color = new Color(0.3f, 0.9f, 0.4f, 0.6f);
            Gizmos.DrawWireCube(transform.position, new Vector3(Width * cellSize, 0.01f, Depth * cellSize));
            if (rows == null) return;
            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.45f);
            for (int iz = 0; iz < rows.Count; iz++)
                for (int ix = 0; ix < rows[iz].Length; ix++)
                    if (rows[iz][ix] == '#')
                        Gizmos.DrawCube(new Vector3(o.x + (ix + 0.5f) * cellSize, o.y + 0.02f, o.z + (iz + 0.5f) * cellSize),
                                        new Vector3(cellSize * 0.95f, 0.02f, cellSize * 0.95f));
        }
    }

    /// <summary>
    /// The obstacles a walk grid finds in what is drawn (<see cref="UnityWalkGrid.BakeSource.CollidersAndModels"/>): the
    /// library's models carry no colliders, so the colliders alone left an oven, a dip tank or a wall walkable. Every
    /// object without colliders blocks by its meshes (<see cref="WalkGridSolid"/>: the triangles between the floor and the
    /// obstacle height, a closed body's inside too), grouped by what it belongs to — an element, a building-kit piece, a
    /// placed model; a renderer under a collider is left to the collider pass. Walkable things block nothing: floors, floor zones, pathway arrows, floor plans, transport nodes and
    /// tracks, doors, labels, the walk grid, a team's members (a crane's building-kit runway and columns do block) and
    /// editor previews; nor what the library marks passable (<see cref="LibraryPassages"/>: a wall's door piece — opened in
    /// a combined strip too —, a bay's curtain). The grid's <see cref="UnityWalkGrid.exclude"/> objects block nothing and
    /// its <see cref="UnityWalkGrid.include"/> objects block their footprint whatever their kind. The places people go stay reachable: a closed pocket with a work place inside is a room (not
    /// filled), and each work place (an element's staff position), team start without a home node and transport node in a
    /// blocked cell gets a lane to the nearest free one.
    /// </summary>
    public static class WalkGridModels
    {
        /// <summary>Height above the floor where obstacles start: what lies lower is floor (markings, zones, the floor's
        /// own collider).</summary>
        public const float Lift = 0.05f;

        /// <summary><paramref name="rows"/> (the colliders' bake) with the models' cells blocked and the work places opened.</summary>
        public static List<string> Block(UnityWalkGrid g, List<string> rows)
        {
            Vector3 o = g.Origin;
            var grid = WalkGrid.FromRows(o.x, o.z, g.cellSize, rows, o.y);
            float lo = o.y + Lift, hi = lo + g.obstacleHeight;
            float reach = g.clearance + g.cellSize;
            var area = new Rect(o.x - reach, o.z - reach, g.Width * g.cellSize + 2f * reach, g.Depth * g.cellSize + 2f * reach);
            var scene = g.gameObject.scene;

            // where people stand (a pocket holding one is a room) and where they go
            var stand = new List<Vector3>();
            foreach (var se in UnityCompat.FindAll<SElement>())
                if (se.gameObject.scene == scene) stand.Add(StationModel.StaffPosition(se, out _));
            foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
                if (team.gameObject.scene == scene && team.homeNode == null) stand.Add(team.transform.position);   // its start
            var go = new List<Vector3>();
            foreach (var n in UnityCompat.FindAll<UnityTransportNode>())
                if (n.gameObject.scene == scene) go.Add(n.transform.position);
            var keepOpen = new HashSet<int>();
            foreach (var p in stand)
            {
                int ix = grid.Cell(p.x, grid.OriginX), iz = grid.Cell(p.z, grid.OriginZ);
                if (grid.Inside(ix, iz)) keepOpen.Add(iz * grid.Width + ix);
            }

            // the solids: the renderers that may stand in the way, grouped by what they belong to
            var groups = new Dictionary<GameObject, List<Renderer>>();
            var excluded = SceneObjects(g.exclude);
            var included = SceneObjects(g.include);
            foreach (var r in Blocking(g, excluded, included, lo, hi, area))
            {
                var root = GroupOf(r.transform);
                if (!groups.TryGetValue(root, out var list)) groups[root] = list = new List<Renderer>();
                list.Add(r);
            }
            var meshes = new Dictionary<Mesh, (Vector3[] v, int[] t)>();
            foreach (var kv in groups)
            {
                var solid = new WalkGridSolid(grid, lo, hi, g.clearance);
                foreach (var r in kv.Value) Add(solid, r, meshes);
                solid.Apply(keepOpen);
            }
            // what the grid includes: its footprint, from the floor to the obstacle height
            foreach (var x in included)
            {
                var solid = new WalkGridSolid(grid, lo, hi, g.clearance);
                bool any = false;
                foreach (var r in x.GetComponentsInChildren<Renderer>())
                    if (r.enabled && !(r is ParticleSystemRenderer)) { AddFootprint(solid, r.bounds, lo, hi); any = true; }
                foreach (var c in x.GetComponentsInChildren<Collider>())
                    if (c.enabled) { AddFootprint(solid, c.bounds, lo, hi); any = true; }
                if (any) solid.Apply(keepOpen);
            }
            // a wall's door piece drawn in one mesh with the wall (a combined strip): its stretch is opened
            foreach (var strip in UnityCompat.FindAll<UnityModularStrip>())
                if (strip.gameObject.scene == scene && !Listed(strip.transform, included) && strip.PassableSpan(out float from, out float to))
                    OpenSpan(grid, strip.transform, from, to, g.clearance + g.cellSize);

            var places = new List<(double x, double z)>();
            foreach (var p in stand) places.Add((p.x, p.z));
            foreach (var p in go) places.Add((p.x, p.z));
            grid.OpenTo(places);
            return grid.ToRows();
        }

        private static HashSet<GameObject> SceneObjects(List<GameObject> list)
        {
            var set = new HashSet<GameObject>();
            if (list != null) foreach (var x in list) if (UnityWalkGrid.InScene(x)) set.Add(x);
            return set;
        }

        // the renderers that block by their mesh: not listed, not under a collider, in the band and over the area
        private static IEnumerable<Renderer> Blocking(UnityWalkGrid g, HashSet<GameObject> excluded, HashSet<GameObject> included,
                                                      float lo, float hi, Rect area)
        {
            var scene = g.gameObject.scene;
            foreach (var r in UnityCompat.FindAll<Renderer>())
            {
                if (r.gameObject.scene != scene || !InBand(r.bounds, lo, hi, area)) continue;
                if (Listed(r.transform, excluded) || Listed(r.transform, included)) continue;
                if (!MayBlock(r, scene, g.obstacleMask) || UnderCollider(r.transform, g.obstacleMask)) continue;
                if (LibraryPassages.Passable(r)) continue;
                yield return r;
            }
        }

        private static bool InBand(Bounds b, float lo, float hi, Rect area)
            => !(b.max.y < lo || b.min.y > hi || b.max.x < area.xMin || b.min.x > area.xMax || b.max.z < area.yMin || b.min.z > area.yMax);

        /// <summary>
        /// What a bake of <paramref name="g"/> reads, as a short text that is the same whenever a bake would give the same rows:
        /// the grid's place and settings, the colliders and models in its band (which, where, turned how, to the millimetre)
        /// and the places it keeps reachable — no object ids and no order of the scene. Empty for a NavMesh grid, whose
        /// source is not read here.
        /// </summary>
        public static string Fingerprint(UnityWalkGrid g)
        {
            if (g.source == UnityWalkGrid.BakeSource.NavMesh) return "";
            Physics.SyncTransforms();   // a collider moved in the editor keeps its old bounds until then
            Vector3 o = g.Origin;
            float lo = o.y + Lift, hi = lo + g.obstacleHeight, reach = g.clearance + g.cellSize;
            var area = new Rect(o.x - reach, o.z - reach, g.Width * g.cellSize + 2f * reach, g.Depth * g.cellSize + 2f * reach);
            var scene = g.gameObject.scene;
            var excluded = SceneObjects(g.exclude);
            var included = SceneObjects(g.include);
            var parts = new List<ulong>();
            void Part(string kind, params float[] at)
            {
                ulong h = Hash(HashStart, kind);
                foreach (float v in at) h = Hash(h, System.Math.Round(v * 1000.0));
                parts.Add(h);
            }
            void PartBounds(string kind, Bounds b) => Part(kind, b.center.x, b.center.y, b.center.z, b.extents.x, b.extents.y, b.extents.z);
            Part("grid " + (int)g.source + " " + g.obstacleMask.value + " " + g.ListsKey(), o.x, o.y, o.z, g.Width, g.Depth, g.cellSize, g.obstacleHeight, g.clearance);
            foreach (var c in UnityCompat.FindAll<Collider>())
            {
                if (!c.enabled || c.isTrigger || c.gameObject.scene != scene || (c.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if ((g.obstacleMask.value & (1 << c.gameObject.layer)) == 0 || !InBand(c.bounds, lo, hi, area) || Listed(c.transform, excluded)) continue;
                var t = c.transform;
                PartBounds("collider " + c.GetType().Name, c.bounds);
                Part("collider's turn", t.right.x, t.right.z, t.forward.x, t.forward.z);
            }
            if (g.source == UnityWalkGrid.BakeSource.CollidersAndModels)
            {
                foreach (var r in Blocking(g, excluded, included, lo, hi, area))
                {
                    var filter = r.GetComponent<MeshFilter>();
                    var mesh = filter != null ? filter.sharedMesh : null;
                    Matrix4x4 m = r.localToWorldMatrix;
                    // a generated mesh keeps its name when its size changes: its bounds tell
                    PartBounds(mesh != null ? "mesh " + mesh.name + " " + mesh.vertexCount : "box", r.bounds);
                    Part("turn", m.m00, m.m01, m.m02, m.m10, m.m11, m.m12, m.m20, m.m21, m.m22);
                }
                foreach (var x in included)
                {
                    foreach (var r in x.GetComponentsInChildren<Renderer>()) if (r.enabled && !(r is ParticleSystemRenderer)) PartBounds("include", r.bounds);
                    foreach (var c in x.GetComponentsInChildren<Collider>()) if (c.enabled) PartBounds("include", c.bounds);
                }
                foreach (var strip in UnityCompat.FindAll<UnityModularStrip>())
                    if (strip.gameObject.scene == scene && strip.PassableSpan(out float from, out float to))
                    {
                        Vector3 a = strip.transform.TransformPoint(new Vector3(0f, 0f, from)), b = strip.transform.TransformPoint(new Vector3(0f, 0f, to));
                        if (InBand(new Bounds((a + b) * 0.5f, new Vector3(Mathf.Abs(a.x - b.x), 2f * (hi - lo), Mathf.Abs(a.z - b.z))), lo, hi, area))
                            Part("door", a.x, a.z, b.x, b.z);
                    }
                // the places it keeps reachable, by cell: one that moves inside its cell changes nothing
                void Place(Vector3 p)
                {
                    int ix = Mathf.FloorToInt((p.x - o.x) / g.cellSize), iz = Mathf.FloorToInt((p.z - o.z) / g.cellSize);
                    if (ix >= 0 && iz >= 0 && ix < g.Width && iz < g.Depth) Part("place", ix, iz);
                }
                foreach (var se in UnityCompat.FindAll<SElement>())
                    if (se.gameObject.scene == scene) Place(StationModel.StaffPosition(se, out _));
                foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
                    if (team.gameObject.scene == scene && team.homeNode == null) Place(team.transform.position);
                foreach (var n in UnityCompat.FindAll<UnityTransportNode>())
                    if (n.gameObject.scene == scene) Place(n.transform.position);
            }
            parts.Sort();
            ulong all = HashStart;
            foreach (ulong p in parts) all = Hash(all, p);
            return all.ToString("x16");
        }

        // FNV-1a: the same text in every session (string.GetHashCode is not)
        private const ulong HashStart = 14695981039346656037UL;

        private static ulong Hash(ulong h, ulong v)
        {
            unchecked { for (int i = 0; i < 8; i++) { h = (h ^ (v & 0xff)) * 1099511628211UL; v >>= 8; } }
            return h;
        }

        private static ulong Hash(ulong h, double whole) => Hash(h, unchecked((ulong)(long)whole));

        private static ulong Hash(ulong h, string text)
        {
            foreach (char c in text) h = Hash(h, c);
            return h;
        }

        // t or one of its parents is in the list
        private static bool Listed(Transform t, HashSet<GameObject> list)
        {
            if (list.Count == 0) return false;
            for (; t != null; t = t.parent) if (list.Contains(t.gameObject)) return true;
            return false;
        }

        private static void AddFootprint(WalkGridSolid solid, Bounds b, float lo, float hi)
        {
            float h = (hi - lo) * 0.5f;
            solid.AddBox(b.center.x, lo + h, b.center.z, new double[] { b.extents.x, 0, 0 }, new double[] { 0, h, 0 },
                         new double[] { 0, 0, b.extents.z });
        }

        // the cells whose centre lies in the strip's stretch [from, to] along its Z, within reach of its line across it
        private static void OpenSpan(WalkGrid grid, Transform strip, float from, float to, float reach)
        {
            float margin = 0.05f * (to - from);
            Vector3 a = strip.TransformPoint(new Vector3(0f, 0f, from)), b = strip.TransformPoint(new Vector3(0f, 0f, to));
            float pad = reach + (to - from);
            int x0 = grid.Cell(Mathf.Min(a.x, b.x) - pad, grid.OriginX), x1 = grid.Cell(Mathf.Max(a.x, b.x) + pad, grid.OriginX);
            int z0 = grid.Cell(Mathf.Min(a.z, b.z) - pad, grid.OriginZ), z1 = grid.Cell(Mathf.Max(a.z, b.z) + pad, grid.OriginZ);
            for (int iz = z0; iz <= z1; iz++)
                for (int ix = x0; ix <= x1; ix++)
                {
                    if (!grid.Inside(ix, iz)) continue;
                    var c = new Vector3((float)(grid.OriginX + (ix + 0.5) * grid.CellSize), strip.position.y,
                                        (float)(grid.OriginZ + (iz + 0.5) * grid.CellSize));
                    Vector3 l = strip.InverseTransformPoint(c);
                    float sx = strip.lossyScale.x == 0f ? 1f : Mathf.Abs(strip.lossyScale.x);
                    if (l.z >= from + margin && l.z <= to - margin && Mathf.Abs(l.x) * sx <= reach)
                        grid.SetWalkable(ix, iz, true);
                }
        }

        // A drawn shape of this scene that may stand in the way: a mesh, on, not text, not an editor-only object (a team's
        // member previews), on a blocking layer, and not part of something walkable or moving.
        private static bool MayBlock(Renderer r, UnityEngine.SceneManagement.Scene scene, LayerMask mask)
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) return false;
            if (!r.enabled || !r.gameObject.activeInHierarchy || r.gameObject.scene != scene) return false;
            if ((r.gameObject.hideFlags & HideFlags.DontSave) != 0 || (mask.value & (1 << r.gameObject.layer)) == 0) return false;
            if (r.GetComponent<TextMesh>() != null) return false;
            // up to what it belongs to (an element or a building-kit piece: a crane's runway and columns block even under
            // its team; what holds an element — a zone, a network — does not make it walkable)
            for (var t = r.transform; t != null; t = t.parent)
            {
                bool owner = false;
                foreach (var c in t.GetComponents<MonoBehaviour>())
                {
                    if (c is SElement || c is ModularAssetBehaviour) owner = true;
                    else if (c is UnityResourceTeam || c is SimuLeanFloor || c is UnityFloorZone || c is UnityPathwayArrows
                             || c is FloorPlanUnderlay || c is UnityTransportNode || c is UnityTransportNetwork
                             || c is UnityIndustrialDoor || c is UnityWalkGrid)
                        return false;
                }
                if (owner) return true;
            }
            return true;
        }

        // What a renderer belongs to: its element, its building-kit piece, else the placed model (its outermost prefab
        // instance) or its own object.
        private static GameObject GroupOf(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.GetComponent<SElement>() != null || p.GetComponent<ModularAssetBehaviour>() != null) return p.gameObject;
#if UNITY_EDITOR
            var prefab = UnityEditor.PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
            if (prefab != null) return prefab;
#endif
            return t.gameObject;
        }

        // A renderer under a collider of the mask (on its object or a parent: a primitive, a model with an authored collider)
        // is left to the collider pass; a small collider elsewhere in the same model does not hide the model's mesh.
        private static bool UnderCollider(Transform t, LayerMask mask)
        {
            for (; t != null; t = t.parent)
                foreach (var c in t.GetComponents<Collider>())
                    if (c.enabled && !c.isTrigger && (mask.value & (1 << c.gameObject.layer)) != 0) return true;
            return false;
        }

        // A renderer's triangles in world space (the editor reads every mesh, in Play too, so a scene run and a headless
        // extraction bake alike); a skinned mesh, or one a built player cannot read: its box. A mesh renderer without a
        // mesh draws nothing and blocks nothing.
        private static void Add(WalkGridSolid solid, Renderer r, Dictionary<Mesh, (Vector3[] v, int[] t)> meshes)
        {
            var filter = r is MeshRenderer ? r.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (r is MeshRenderer && mesh == null) return;
            if (mesh == null || (!mesh.isReadable && !Application.isEditor))
            {
                bool skinned = r is SkinnedMeshRenderer;
                Bounds lb = skinned ? r.bounds : r.localBounds;
                Matrix4x4 m = skinned ? Matrix4x4.identity : r.localToWorldMatrix;
                Vector3 c = m.MultiplyPoint3x4(lb.center);
                Vector3 ax = m.MultiplyVector(new Vector3(lb.extents.x, 0f, 0f));
                Vector3 ay = m.MultiplyVector(new Vector3(0f, lb.extents.y, 0f));
                Vector3 az = m.MultiplyVector(new Vector3(0f, 0f, lb.extents.z));
                solid.AddBox(c.x, c.y, c.z, new double[] { ax.x, ax.y, ax.z }, new double[] { ay.x, ay.y, ay.z },
                             new double[] { az.x, az.y, az.z });
                return;
            }
            if (!meshes.TryGetValue(mesh, out var data)) meshes[mesh] = data = (mesh.vertices, mesh.triangles);
            Matrix4x4 w = r.localToWorldMatrix;
            var world = new Vector3[data.v.Length];
            for (int i = 0; i < world.Length; i++) world[i] = w.MultiplyPoint3x4(data.v[i]);
            for (int i = 0; i + 2 < data.t.Length; i += 3)
            {
                Vector3 a = world[data.t[i]], b = world[data.t[i + 1]], c = world[data.t[i + 2]];
                solid.AddTriangle(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
            }
        }
    }
}
