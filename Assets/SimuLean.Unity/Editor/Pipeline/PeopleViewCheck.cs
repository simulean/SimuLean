using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The people figures of a view check (<c>simulean_capture at= until=</c>, and <c>check=true</c> at one moment): how
    /// the views draw the people of a run — patients, visitors, staff, operators — counted per element (or team) and
    /// overall, so a change to the people views is judged by numbers rather than captures.
    /// Each sample counts, for the people drawn then:
    /// <list type="bullet">
    /// <item><b>inObstacle</b> — standing in a blocked cell of the scene's walk grid (one standing at rest at its own
    /// element, in its footprint or at its places, is that element's and not counted), or, without a grid, inside a wall of
    /// the building kits (<see cref="WallKits"/>, door leaves left out);</item>
    /// <item><b>piles</b> — at rest closer than <see cref="PileDistance"/> to another person at rest;</item>
    /// <item><b>stacked</b> — an item (a person or not) drawn on top of another item, not its container, with no carrier;</item>
    /// <item><b>offPlace</b> / <b>overflow</b> — a person at rest in an element that has places (seats, item sockets, its
    /// slot places) more than <see cref="PlaceReach"/> from all of them (the people beyond the number of places left out),
    /// and those people beyond the places;</item>
    /// <item><b>poseMismatch</b> — a person that should lie (on a lying place, riding a bed or stretcher) drawn
    /// otherwise, or one drawn seated with no seat near and no carrier;</item>
    /// <item><b>standIn</b> — items drawn at an element whose own model is a generic stand-in (<see cref="StandInModels"/>);</item>
    /// <item><b>lyingUnsupported</b> — a person drawn lying with nothing under it: no carrier, no lying place, no bay's own
    /// trolley;</item>
    /// <item><b>headReversed</b> — a person lying at rest whose head points against its place's head end (that of the lying
    /// place, or of the carrier place its carrier stands on: <see cref="ServiceRule.HeadOf"/>);</item>
    /// <item><b>inFurniture</b> — a person standing inside furniture (an element's or a placed model's mesh between
    /// <see cref="FurnitureLow"/> and <see cref="FurnitureHigh"/> above the floor) away from every place;</item>
    /// <item><b>floating</b> — a person not lying, on no carrier and not in a container, more than <see cref="RaisedAbove"/> above its floor
    /// with no place under it;</item>
    /// <item><b>carriersOverlap</b> — carriers (beds, stretchers, wheelchairs, a bay's own trolley) drawn closer than
    /// <see cref="CarrierOverlap"/> to each other;</item>
    /// </list>
    /// and between the frames of a span, <b>jumps</b>: a person's drawn move in one frame longer than
    /// <see cref="JumpDistance"/>, or longer than <see cref="JumpStep"/> and faster than <see cref="JumpSpeed"/> in model
    /// time. A showcase meets <see cref="Limits"/> (the answer's <c>verdict</c>). Read-only: it reads transforms, the views'
    /// own state and the snapshot; it moves nothing and schedules nothing.
    /// </summary>
    internal static class PeopleViewCheck
    {
        /// <summary>Two people at rest closer than this (m, on the floor) pile up.</summary>
        public const float PileDistance = 0.4f;
        /// <summary>A person within this (m, on the floor) of a place stands at it.</summary>
        public const float PlaceReach = 0.75f;
        /// <summary>A person within this (m) of its own element's footprint is at that element (a grid blocks the model's
        /// cells: a patient on its bed stands in them).</summary>
        public const float ElementMargin = 0.5f;
        /// <summary>A member at work stands within this (m, on the floor) of the element, or of its node.</summary>
        public const float StationReach = 1.5f;
        /// <summary>A drawn move longer than this in one frame (m) is a jump (the walk views' own cap).</summary>
        public const float JumpDistance = 40f;
        /// <summary>A drawn move in one frame longer than this (m) and faster than <see cref="JumpSpeed"/> (m per model
        /// second) is a jump: a person drawn faster than anyone walks.</summary>
        public const float JumpStep = 1f;
        public const float JumpSpeed = 2.5f;
        /// <summary>The cell (m) of the wall map baked when the scene has no walk grid.</summary>
        public const float WallCell = 0.2f;
        /// <summary>The band above the floor (m) where a wall stops a person (what lies below or above it does not).</summary>
        public const float WallLow = 0.05f, WallHigh = 1.8f;

        /// <summary>The library folders whose pieces are walls (building kits).</summary>
        public static readonly string[] WallKits = { ModularKit.BuildingKit, "HospitalWall" };
        /// <summary>The library models that stand in for a station without a model of its own (the generic element
        /// prefabs' models).</summary>
        public static readonly string[] StandInModels = { "WorkstationProcessor", "AssemblyWorkstation" };
        /// <summary>Parts of a wall piece by these names are door leaves (the hospital kit's, the industrial doors'): people
        /// pass through them, open or shut.</summary>
        public static readonly string[] DoorLeaves = { "Door", "Leaf" };

        /// <summary>The figures, in the order they are answered.</summary>
        public static readonly string[] Figures =
        {
            "inObstacle", "piles", "stacked", "offPlace", "overflow", "poseMismatch", "jumps", "standIn",
            "lyingUnsupported", "headReversed", "inFurniture", "floating", "carriersOverlap",
        };
        public const int InObstacle = 0, Piles = 1, Stacked = 2, OffPlace = 3, Overflow = 4, PoseMismatch = 5, Jumps = 6, StandIn = 7,
                         LyingUnsupported = 8, HeadReversed = 9, InFurniture = 10, Floating = 11, CarriersOverlap = 12;

        /// <summary>What a showcase meets: per figure the most counted per sample on average (NaN: no limit — stacked and
        /// overflow are layouts by design). The answer's <c>verdict</c> reads the totals against them.</summary>
        public static readonly float[] Limits = { 0.5f, 1f, float.NaN, 0.1f, float.NaN, 0.1f, 1.5f, 0.2f, 0.1f, 0.1f, 0.5f, 0.1f, 0.1f };

        /// <summary>The figures over their <see cref="Limits"/> for <paramref name="totals"/> over <paramref name="samples"/>
        /// samples (empty: the view passes).</summary>
        public static List<string> Verdict(int[] totals, int samples)
        {
            var failed = new List<string>();
            if (samples <= 0) return failed;
            for (int k = 0; k < Figures.Length; k++)
                if (!float.IsNaN(Limits[k]) && totals[k] > Limits[k] * samples)
                    failed.Add($"{Figures[k]} {(totals[k] / (double)samples).ToString("0.##", CultureInfo.InvariantCulture)} a sample " +
                               $"(limit {Limits[k].ToString("0.##", CultureInfo.InvariantCulture)})");
            return failed;
        }

        /// <summary>A person more than this (m) above its floor is raised (floating unless something holds it).</summary>
        public const float RaisedAbove = 0.25f;
        /// <summary>A place holds a person up within <see cref="PlaceReach"/> on the floor and this (m) in height.</summary>
        public const float SupportRise = 0.4f;
        /// <summary>A person lies on a bay's own trolley within this (m, on the floor) of it.</summary>
        public const float TrolleyReach = 1f;
        /// <summary>A carrier stands on a carrier place within this (m, on the floor) of it.</summary>
        public const float CarrierReach = 0.5f;
        /// <summary>Two carriers closer than this (m, centre to centre on the floor) stand on one spot.</summary>
        public const float CarrierOverlap = 0.6f;
        /// <summary>The band above the floor (m) where furniture stops a standing person, and its map's cell (m).</summary>
        public const float FurnitureLow = 0.35f, FurnitureHigh = 1.3f, FurnitureCell = 0.2f;

        /// <summary>The objects a compact answer lists (the rest are counted).</summary>
        public const int ObjectsShown = 15;

        // ── a person as drawn ────────────────────────────────────────────────

        /// <summary>One person drawn at a sample.</summary>
        public sealed class Person
        {
            public GameObject View;
            public string Name, Holder;
            public bool Member, AtRest, Carried;
            public Vector3 Feet;
            public PersonAnimator.Pose Drawn;
            public bool ShouldLie, OnCarrier;
            /// <summary>Drawn by its container (a patient in an ambulance): where it stands is the container's.</summary>
            public bool InContainer;
            /// <summary>A member at work: the element, and its own node when it stands at one.</summary>
            public string WorksAt;
            public Vector3? Node;
            /// <summary>Of a team that does not travel: it stands where it was placed, by design of the model.</summary>
            public bool Stays;
            /// <summary>The element it is in (items), or those it works at (members).</summary>
            public readonly List<ViewStateCheck.ElementView> At = new List<ViewStateCheck.ElementView>();
        }

        /// <summary><paramref name="go"/> draws a person: it has a <see cref="PersonAnimator"/>, or a skinned look with the
        /// people rig (its <c>Root</c> bone) — the raw model without an animator.</summary>
        public static bool IsPerson(GameObject go)
        {
            if (go == null) return false;
            if (go.GetComponent<PersonAnimator>() != null) return true;
            var skin = go.GetComponentInChildren<SkinnedMeshRenderer>(false);
            if (skin == null) return false;
            // a vehicle with a driver in it (an ambulance) is no person: its body is far larger than the skinned figure
            float body = skin.bounds.size.sqrMagnitude;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(false))
                if (r.enabled && r.bounds.size.sqrMagnitude > 4f * body) return false;
            foreach (var t in go.GetComponentsInChildren<Transform>(false)) if (t.name == "Root") return true;
            return false;
        }

        /// <summary>The pose a person's view draws now: its clip (seated, lying) once its animator plays one, else what the
        /// view asks (riding a bed: lying) — a look without an animator stands.</summary>
        public static PersonAnimator.Pose DrawnPose(GameObject go)
        {
            var a = go != null ? go.GetComponent<PersonAnimator>() : null;
            if (a == null || a.controller == null) return PersonAnimator.Pose.Stand;
            switch (a.State)
            {
                case PersonAnimator.SitIdle: return PersonAnimator.Pose.Sit;
                case PersonAnimator.LieOnBed: return PersonAnimator.Pose.Lie;
                case null: return a.DrawnPose;
                default: return PersonAnimator.Pose.Stand;
            }
        }

        private static bool WalkClip(string clip)
            => clip == PersonAnimator.Walk || clip == PersonAnimator.CarryWalk || clip == PersonAnimator.PushWalk;

        // ── the places of an element ─────────────────────────────────────────

        /// <summary>What an element offers people: its places (seats, item sockets, its slot places), those a person lies
        /// at, and whether its own model is a stand-in.</summary>
        public sealed class ElementPlaces
        {
            public readonly List<Transform> Places = new List<Transform>();
            public readonly List<Transform> Lie = new List<Transform>();
            public readonly List<Transform> Seats = new List<Transform>();
            public string StandIn;
            /// <summary>Where a wheelchair stops beside each of its couches (<see cref="ServiceRule.Beside"/>).</summary>
            public readonly List<Vector3> Beside = new List<Vector3>();
        }

        /// <summary>The places of the element on <paramref name="go"/>: its occupant and carrier places
        /// (<see cref="ServicePlaces"/>; its own children and its shown model's), and, when its items have places of their
        /// own (<c>slotLabel</c>), each work node's place (or the node).</summary>
        public static ElementPlaces PlacesOf(GameObject go, ICollection<Transform> itemVisuals = null)
        {
            var p = new ElementPlaces();
            if (go == null) return p;
            foreach (var t in go.GetComponentsInChildren<Transform>(false))
            {
                if (t == go.transform || IsItemVisual(t, itemVisuals)) continue;
                if (!ServicePlaces.TryGet(t, out var place) || (place.Role != PlaceRole.Occupant && place.Role != PlaceRole.Carrier)) continue;
                p.Places.Add(t);
                if (place.Role != PlaceRole.Occupant) continue;
                if (place.Pose == PlacePose.Sit) p.Seats.Add(t);
                else if (place.Pose == PlacePose.Lie) p.Lie.Add(t);
            }
            var se = go.GetComponent<SElement>();
            var element = se != null ? se.GetElement() : null;
            // the places the service rule gives it: models under it or listed, bays at its slot work nodes (or the nodes)
            if (se != null)
                foreach (var u in ServiceRule.Of(se).Units)
                {
                    if (!p.Places.Contains(u.Point)) p.Places.Add(u.Point);
                    if (u.CarrierSpot) continue;
                    if (ServiceRule.StopsBeside(u)) p.Beside.Add(ServiceRule.Beside(ServiceRule.Of(se), u).position);
                    if (u.Pose == PlacePose.Lie && !p.Lie.Contains(u.Point)) p.Lie.Add(u.Point);
                    else if (u.Pose == PlacePose.Sit && !p.Seats.Contains(u.Point)) p.Seats.Add(u.Point);
                }
            p.StandIn = StandInOf(go);
            return p;
        }

        /// <summary>The seated staff places of the element on <paramref name="go"/> (a desk's, a consultation's chair).</summary>
        public static IEnumerable<Transform> StaffSeatsOf(GameObject go)
        {
            var se = go != null ? go.GetComponent<SElement>() : null;
            if (se == null) yield break;
            foreach (var t in ServiceRule.StaffPlacesOf(se))
                if (t != null && ServicePlaces.TryGet(t, out var place) && place.Pose == PlacePose.Sit) yield return t;
        }

        // an item's visual parented under its element (a person, a bed or wheelchair item) is no part of the element:
        // its sockets go with it
        private static bool IsItemVisual(Transform t, ICollection<Transform> itemVisuals)
        {
            for (var q = t; q != null; q = q.parent)
                if (q.GetComponent<PersonAnimator>() != null || (itemVisuals != null && itemVisuals.Contains(q))) return true;
            return false;
        }

        /// <summary>The stand-in model (<see cref="StandInModels"/>) the element on <paramref name="go"/> draws as its own,
        /// or null.</summary>
        public static string StandInOf(GameObject go)
        {
            foreach (var r in ModelLayout.OwnRenderers(go))
            {
                var mf = r.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                string path = AssetDatabase.GetAssetPath(mesh);
                if (string.IsNullOrEmpty(path)) continue;
                foreach (var m in StandInModels)
                    if (path.IndexOf("/" + m + "/", StringComparison.Ordinal) >= 0) return m;
            }
            return null;
        }

        // ── obstacles ────────────────────────────────────────────────────────

        /// <summary>Where people cannot stand: the walk grids' blocked cells, or a map of the building kits' walls.</summary>
        public sealed class Obstacles
        {
            public readonly List<WalkGrid> Grids = new List<WalkGrid>();
            /// <summary>The cells are the walk grids' (the elements' models block too), not walls only.</summary>
            public bool WalkGrid;
            public string Source = "none";

            public bool Blocked(Vector3 p)
            {
                foreach (var g in Grids)
                {
                    int ix = g.Cell(p.x, g.OriginX), iz = g.Cell(p.z, g.OriginZ);
                    if (g.Inside(ix, iz)) return !g.IsWalkable(ix, iz);
                }
                return false;
            }

            public int BlockedCells => Grids.Sum(g => { int n = 0; for (int z = 0; z < g.Depth; z++) for (int x = 0; x < g.Width; x++) if (!g.IsWalkable(x, z)) n++; return n; });
        }

        /// <summary>The obstacles of the active scene: its walk grids (baked) when it has any, else its walls.</summary>
        public static Obstacles ObstaclesOf(UnityEngine.SceneManagement.Scene scene)
        {
            var o = new Obstacles();
            foreach (var g in UnityCompat.FindAll<UnityWalkGrid>())
                if (g != null && g.isActiveAndEnabled && g.gameObject.scene == scene && g.rows != null && g.rows.Count > 0)
                {
                    Vector3 origin = g.Origin;
                    o.Grids.Add(SimuLean.Resources.WalkGrid.FromRows(origin.x, origin.z, g.cellSize, g.rows, origin.y));
                }
            if (o.Grids.Count > 0)
            {
                o.WalkGrid = true;
                o.Source = $"walk grid ({o.Grids.Count} grid{(o.Grids.Count == 1 ? "" : "s")}, {o.BlockedCells} blocked cells)";
                return o;
            }
            var walls = Walls(scene);
            if (walls.Count == 0) return o;
            var wallGrid = WallMap(walls);
            if (wallGrid == null) return o;
            o.Grids.Add(wallGrid);
            o.Source = $"building-kit walls ({walls.Select(w => w.group).Distinct().Count()} pieces, {o.BlockedCells} cells of " + WallCell.ToString("0.##", CultureInfo.InvariantCulture) + " m)";
            return o;
        }

        // the wall renderers of the scene: under a building-kit assembler, or a piece of a wall kit (WallKits) — not a door leaf
        private static List<(Renderer r, GameObject group)> Walls(UnityEngine.SceneManagement.Scene scene)
        {
            var list = new List<(Renderer, GameObject)>();
            var kitOf = new Dictionary<Mesh, bool>();
            var holds = new Dictionary<ModularAssetBehaviour, bool>();
            foreach (var r in UnityCompat.FindAll<Renderer>())
            {
                if (!(r is MeshRenderer) || !r.enabled || !r.gameObject.activeInHierarchy || r.gameObject.scene != scene) continue;
                if (UnderDoorLeaf(r.transform)) continue;
                var mf = r.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;   // draws nothing, blocks nothing
                var kit = r.GetComponentInParent<ModularAssetBehaviour>();
                // a kit with places for people (a strip of chairs) is furniture, not a wall
                if (kit != null && !(kit is UnityOverheadCrane)) { if (!HoldsPlaces(kit, holds)) list.Add((r, kit.gameObject)); continue; }
                if (!kitOf.TryGetValue(mesh, out bool wall))
                {
                    string path = AssetDatabase.GetAssetPath(mesh) ?? "";
                    wall = WallKits.Any(k => path.IndexOf("/" + k + "/", StringComparison.Ordinal) >= 0);
                    kitOf[mesh] = wall;
                }
                if (wall) list.Add((r, r.gameObject));
            }
            return list;
        }

        private static bool HoldsPlaces(ModularAssetBehaviour kit, Dictionary<ModularAssetBehaviour, bool> seen)
        {
            if (!seen.TryGetValue(kit, out bool has))
                seen[kit] = has = kit.GetComponentsInChildren<Transform>(true)
                    .Any(t => ServicePlaces.TryGet(t, out var p) && p.Role == PlaceRole.Occupant);
            return has;
        }

        private static bool UnderDoorLeaf(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (Array.IndexOf(DoorLeaves, p.name) >= 0 || p.GetComponent<UnityIndustrialDoor>() != null) return true;
            return false;
        }

        // the walls laid on a grid of WallCell over their extent, the band WallLow..WallHigh above their lowest point; a
        // room's inside stays open (every pocket is kept open)
        private static WalkGrid WallMap(List<(Renderer r, GameObject group)> walls)
        {
            Bounds all = walls[0].r.bounds;
            foreach (var (r, _) in walls) all.Encapsulate(r.bounds);
            int w = Mathf.CeilToInt(all.size.x / WallCell) + 2, d = Mathf.CeilToInt(all.size.z / WallCell) + 2;
            if ((long)w * d > 4_000_000) return null;   // larger than a building: no map
            float floor = all.min.y;
            var grid = new WalkGrid(all.min.x - WallCell, all.min.z - WallCell, WallCell, w, d, floor);
            var meshes = new Dictionary<Mesh, (Vector3[] v, int[] t)>();
            foreach (var group in walls.GroupBy(x => x.group))
            {
                var solid = new WalkGridSolid(grid, floor + WallLow, floor + WallHigh, 0);
                foreach (var (r, _) in group)
                {
                    var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                    if (!meshes.TryGetValue(mesh, out var data)) meshes[mesh] = data = (mesh.vertices, mesh.triangles);
                    Matrix4x4 m = r.localToWorldMatrix;
                    for (int i = 0; i + 2 < data.t.Length; i += 3)
                    {
                        Vector3 a = m.MultiplyPoint3x4(data.v[data.t[i]]), b = m.MultiplyPoint3x4(data.v[data.t[i + 1]]),
                                c = m.MultiplyPoint3x4(data.v[data.t[i + 2]]);
                        solid.AddTriangle(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
                    }
                }
                solid.Apply(EveryCell.Instance);
            }
            return grid;
        }

        /// <summary>
        /// Where furniture stands in <paramref name="scene"/>: the drawn meshes of the elements' and the placed models —
        /// not walls, door leaves, floors, zones, nodes, people, items or their carriers, nor what the library marks passable
        /// (a bay's curtain) — between <see cref="FurnitureLow"/> and <see cref="FurnitureHigh"/> above
        /// <paramref name="floor"/>, on cells of <see cref="FurnitureCell"/>; null when there is none.
        /// </summary>
        public static WalkGrid FurnitureOf(UnityEngine.SceneManagement.Scene scene, ICollection<Transform> itemVisuals, float floor)
        {
            var list = new List<Renderer>();
            var wallMesh = new Dictionary<Mesh, bool>();
            foreach (var r in UnityCompat.FindAll<Renderer>())
            {
                if (!(r is MeshRenderer) || !r.enabled || !r.gameObject.activeInHierarchy || r.gameObject.scene != scene) continue;
                var mf = r.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null || LowerLod(r.name) || LibraryPassages.Passable(r) || !Furnishing(r.transform, itemVisuals)) continue;
                if (!wallMesh.TryGetValue(mesh, out bool wall))
                {
                    string path = AssetDatabase.GetAssetPath(mesh) ?? "";
                    wallMesh[mesh] = wall = WallKits.Any(k => path.IndexOf("/" + k + "/", StringComparison.Ordinal) >= 0);
                }
                if (wall) continue;
                Bounds b = r.bounds;
                if (b.max.y < floor + FurnitureLow || b.min.y > floor + FurnitureHigh) continue;
                list.Add(r);
            }
            if (list.Count == 0) return null;
            Bounds all = list[0].bounds;
            foreach (var r in list) all.Encapsulate(r.bounds);
            int w = Mathf.CeilToInt(all.size.x / FurnitureCell) + 2, d = Mathf.CeilToInt(all.size.z / FurnitureCell) + 2;
            if ((long)w * d > 4_000_000) return null;
            var grid = new WalkGrid(all.min.x - FurnitureCell, all.min.z - FurnitureCell, FurnitureCell, w, d, floor);
            var solid = new WalkGridSolid(grid, floor + FurnitureLow, floor + FurnitureHigh, 0);
            var meshes = new Dictionary<Mesh, (Vector3[] v, int[] t)>();
            foreach (var r in list)
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                if (!meshes.TryGetValue(mesh, out var data)) meshes[mesh] = data = (mesh.vertices, mesh.triangles);
                Matrix4x4 m = r.localToWorldMatrix;
                for (int i = 0; i + 2 < data.t.Length; i += 3)
                {
                    Vector3 a = m.MultiplyPoint3x4(data.v[data.t[i]]), b = m.MultiplyPoint3x4(data.v[data.t[i + 1]]),
                            c = m.MultiplyPoint3x4(data.v[data.t[i + 2]]);
                    solid.AddTriangle(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
                }
            }
            solid.Apply(EveryCell.Instance);
            return grid;
        }

        // a level of detail past the first (its LOD0 is drawn in the same place)
        private static bool LowerLod(string name)
        {
            int i = name.LastIndexOf("_LOD", StringComparison.Ordinal);
            return i >= 0 && i + 4 < name.Length && name[i + 4] != '0';
        }

        // part of an element's or a placed model, not of something people walk on or through, nor of a person, an item or
        // its carrier
        private static bool Furnishing(Transform t, ICollection<Transform> itemVisuals)
        {
            string carrier = ItemCarrier.CarrierChild;
            for (var q = t; q != null; q = q.parent)
            {
                if (itemVisuals != null && itemVisuals.Contains(q)) return false;
                if (q.name.StartsWith(carrier, StringComparison.Ordinal) && (q.name.Length == carrier.Length || q.name[carrier.Length] == ' ')) return false;
                if (q.name == ItemCarrier.OwnCarrierPart || Array.IndexOf(DoorLeaves, q.name) >= 0) return false;
                foreach (var c in q.GetComponents<MonoBehaviour>())
                    if ((c is ModularAssetBehaviour && !(c is UnityOverheadCrane)) || c is PersonAnimator || c is UnityVehicleAnimator
                        || c is UnityResourceTeam || c is SimuLeanFloor || c is UnityFloorZone || c is UnityPathwayArrows || c is FloorPlanUnderlay
                        || c is UnityTransportNode || c is UnityTransportNetwork || c is UnityIndustrialDoor || c is UnityWalkGrid)
                        return false;
            }
            return true;
        }

        // a keep-open set that holds every cell: no pocket is filled (a room's inside is floor)
        private sealed class EveryCell : ICollection<int>
        {
            public static readonly EveryCell Instance = new EveryCell();
            public bool Contains(int item) => true;
            public int Count => int.MaxValue;
            public bool IsReadOnly => true;
            public void Add(int item) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public void CopyTo(int[] array, int arrayIndex) => throw new NotSupportedException();
            public bool Remove(int item) => throw new NotSupportedException();
            public IEnumerator<int> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        // ── the tally over samples ───────────────────────────────────────────

        /// <summary>
        /// The figures over a check's samples: per object (an element, or a team for its members) and overall, each the sum
        /// over the samples of the people counted (jumps: the moves seen between frames). The obstacles and each element's
        /// places are read once, at the first sample (the scene's layout does not move during a run).
        /// </summary>
        internal sealed class Tally
        {
            public int Samples { get; private set; }
            public int MostPeople, MostItems, MostMembers;
            /// <summary>The most people looked at in a sample (of the objects named), and the most not looked at because a label
            /// hides them, with where.</summary>
            public int MostChecked, MostHidden;
            public readonly SortedSet<string> HiddenAt = new SortedSet<string>(StringComparer.Ordinal);
            /// <summary>The most members seen working in a sample away from the element they work at (<see cref="StationReach"/>), how far, and
            /// which: "Agents at Desk 1"; <see cref="MostStaying"/>, those of teams that do not travel.</summary>
            public int MostAway, MostStaying;
            public float FarthestAway;
            public readonly SortedSet<string> Away = new SortedSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, int[]> ByObject = new Dictionary<string, int[]>(StringComparer.Ordinal);
            public readonly int[] Overall = new int[Figures.Length];
            public Obstacles Obstacles;
            /// <summary>Where furniture stands (<see cref="FurnitureOf"/>), read at the first sample; null: not measured.</summary>
            public WalkGrid Furniture;
            /// <summary>Frames watched for jumps and the model seconds they spanned.</summary>
            public int Frames;
            public double FrameSeconds;

            private readonly Dictionary<GameObject, ElementPlaces> places = new Dictionary<GameObject, ElementPlaces>();
            private List<Transform> allSeats;
            // the last sample's holder of each person's view, for a jump between samples
            private readonly Dictionary<GameObject, string> holderOf = new Dictionary<GameObject, string>();
            private readonly Dictionary<GameObject, (Vector3 at, double time)> drawn = new Dictionary<GameObject, (Vector3, double)>();
            private readonly Dictionary<GameObject, Renderer[]> renderersOf = new Dictionary<GameObject, Renderer[]>();
            // the scene's places and carrier views, read at the first sample (the layout does not move during a run)
            private bool sceneRead;
            private readonly List<Transform> lyingPlaces = new List<Transform>(), carrierPlaces = new List<Transform>(),
                                             allPlaces = new List<Transform>(), ownTrolleys = new List<Transform>();
            private readonly List<ItemCarrier> carrierViews = new List<ItemCarrier>();
            private readonly Dictionary<Transform, Renderer[]> carrierRenderers = new Dictionary<Transform, Renderer[]>();

            public ElementPlaces PlacesOf(ViewStateCheck.ElementView e)
            {
                if (e.Object == null) return new ElementPlaces();
                if (!places.TryGetValue(e.Object, out var p)) places[e.Object] = p = PeopleViewCheck.PlacesOf(e.Object, itemVisuals);
                return p;
            }

            // the item visuals of the sample being taken (none of them is a place of an element)
            private HashSet<Transform> itemVisuals;
            // the objects the check is limited to (null: all), for the jumps between samples too
            private ICollection<string> only;

            private void Count(string holder, int figure, int n = 1)
            {
                if (n <= 0) return;
                holder = string.IsNullOrEmpty(holder) ? "(none)" : holder;
                if (!ByObject.TryGetValue(holder, out var row)) ByObject[holder] = row = new int[Figures.Length];
                row[figure] += n;
                Overall[figure] += n;
            }

            /// <summary>One sample: the people of <paramref name="s"/> (of the objects in <paramref name="only"/> when
            /// given) counted.</summary>
            public void Take(ViewStateCheck.Snapshot s, ICollection<string> only, UnityEngine.SceneManagement.Scene? scene = null)
                => Take(PeopleOf(s), s, only, scene);

            /// <summary>One sample of <paramref name="people"/> as drawn (read from <paramref name="s"/> by the overload
            /// above; tests give them).</summary>
            internal void Take(List<Person> people, ViewStateCheck.Snapshot s, ICollection<string> only, UnityEngine.SceneManagement.Scene? scene = null)
            {
                Samples++;
                this.only = only;
                itemVisuals = new HashSet<Transform>(s.AllItems.Where(i => i.Visual != null).Select(i => i.Visual.transform));
                if (Obstacles == null) Obstacles = scene != null ? ObstaclesOf(scene.Value) : new Obstacles();
                if (allSeats == null) allSeats = s.Elements.SelectMany(e => PlacesOf(e).Seats.Concat(StaffSeatsOf(e.Object))).ToList();
                if (!sceneRead)
                {
                    sceneRead = true;
                    ReadScene();
                    if (Furniture == null && scene != null) Furniture = FurnitureOf(scene.Value, itemVisuals, s.DefaultGround);
                }
                holderOf.Clear();
                foreach (var p in people) if (p.View != null) holderOf[p.View] = p.Holder;
                MostPeople = Math.Max(MostPeople, people.Count);
                MostItems = Math.Max(MostItems, people.Count(p => !p.Member));
                MostMembers = Math.Max(MostMembers, people.Count(p => p.Member));
                bool Named(string holder, ViewStateCheck.ElementView e = null)
                    => only == null || only.Contains(holder) || (e != null && only.Contains(e.Name));
                MostChecked = Math.Max(MostChecked, people.Count(p => Named(p.Holder) || p.At.Any(e => Named(p.Holder, e))));
                int hidden = 0;
                foreach (var e in s.Elements)
                {
                    int n = e.LabelHides && Named(e.Name) ? e.Items.Count(i => !i.Shown && !i.DrawnByContainer && (i.Visual == null || IsPerson(i.Visual))) : 0;
                    if (n > 0) HiddenAt.Add(e.Name);
                    hidden += n;
                }
                MostHidden = Math.Max(MostHidden, hidden);
                int away = 0, staying = 0;
                foreach (var p in people)
                {
                    if (p.WorksAt == null || !p.AtRest || !(s.Elements.Find(e => e.Name == p.WorksAt) is ViewStateCheck.ElementView at) || at.Plan == null || !Named(p.Holder, at)) continue;
                    // its node may stand off the element on purpose
                    if (AtElement(p.Feet, at) || p.Node is Vector3 n && new Vector2(n.x - p.Feet.x, n.z - p.Feet.z).magnitude <= StationReach) continue;
                    float far = ViewStateCheck.DistanceOutside(at.Plan.Value, new Vector2(p.Feet.x, p.Feet.z));
                    if (far <= StationReach) continue;
                    if (p.Stays) staying++; else away++;
                    FarthestAway = Mathf.Max(FarthestAway, far);
                    Away.Add($"{p.Holder} at {p.WorksAt}");
                }
                MostAway = Math.Max(MostAway, away);
                MostStaying = Math.Max(MostStaying, staying);
                var ground = new LayoutCheck.Layout { DefaultGround = s.DefaultGround };
                ground.Floors.AddRange(s.Floors);

                // in an obstacle
                foreach (var p in people)
                {
                    if (!Named(p.Holder) || !Obstacles.Blocked(p.Feet)) continue;
                    if (Obstacles.WalkGrid && p.AtRest && p.At.Any(e => AtElement(p.Feet, e))) continue;
                    Count(p.Holder, InObstacle);
                }

                // piles: people at rest closer than PileDistance (a hash of cells PileDistance wide)
                var rest = people.Where(p => p.AtRest).ToList();
                var cells = new Dictionary<(int, int), List<int>>();
                for (int i = 0; i < rest.Count; i++)
                {
                    var key = (Mathf.FloorToInt(rest[i].Feet.x / PileDistance), Mathf.FloorToInt(rest[i].Feet.z / PileDistance));
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                    list.Add(i);
                }
                var piled = new HashSet<int>();
                for (int i = 0; i < rest.Count; i++)
                {
                    int cx = Mathf.FloorToInt(rest[i].Feet.x / PileDistance), cz = Mathf.FloorToInt(rest[i].Feet.z / PileDistance);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (!cells.TryGetValue((cx + dx, cz + dz), out var list)) continue;
                            foreach (int j in list)
                            {
                                if (j <= i) continue;
                                Vector3 d = rest[i].Feet - rest[j].Feet;
                                if (Mathf.Abs(d.y) > 1f || new Vector2(d.x, d.z).magnitude >= PileDistance) continue;
                                piled.Add(i);
                                piled.Add(j);
                            }
                        }
                }
                foreach (int i in piled) if (Named(rest[i].Holder)) Count(rest[i].Holder, Piles);

                // stacked items
                foreach (var (item, holder) in StackedItems(s, ground)) if (Named(holder)) Count(holder, Stacked);

                // off its place, and beyond the places
                foreach (var e in s.Elements)
                {
                    var pl = PlacesOf(e);
                    var inside = people.Where(p => !p.Member && !p.Carried && p.AtRest && p.Holder == e.Name).ToList();
                    if (pl.Places.Count == 0 || inside.Count == 0 || !Named(e.Name)) continue;
                    // the people beyond the places stand in front by design: overflow, not off their place
                    // ... and a person on a carrier takes no seat: the riders beyond the other places are overflow too
                    int riders = inside.Count(p => p.OnCarrier);
                    int forRiders = Math.Min(riders, pl.Places.Count - pl.Seats.Count);
                    int beyond = Math.Min(inside.Count, Math.Max(0, (inside.Count - riders) - (pl.Places.Count - forRiders)) + (riders - forRiders));
                    Count(e.Name, OffPlace, Math.Max(0, inside.Count(p => Nearest(pl.Places, p.Feet) > PlaceReach
                                                                                && !(p.OnCarrier && pl.Beside.Exists(b => new Vector2(b.x - p.Feet.x, b.z - p.Feet.z).magnitude <= PlaceReach))) - beyond));
                    Count(e.Name, Overflow, beyond);
                }

                // the pose
                foreach (var p in people)
                {
                    if (!Named(p.Holder)) continue;
                    // a person in a wheelchair stays seated in it at a couch: only its own carrier says it lies
                    bool lie = p.ShouldLie || (p.AtRest && !p.Member && !p.OnCarrier && p.At.Any(e => Nearest(PlacesOf(e).Lie, p.Feet) <= PlaceReach));
                    bool wrong = lie ? p.Drawn != PersonAnimator.Pose.Lie
                                     : p.Drawn == PersonAnimator.Pose.Sit && !p.OnCarrier && Nearest(allSeats, p.Feet) > PlaceReach;
                    if (wrong) Count(p.Holder, PoseMismatch);
                }

                // items drawn at a stand-in model
                foreach (var e in s.Elements)
                    if (Named(e.Name) && PlacesOf(e).StandIn != null) Count(e.Name, StandIn, e.Items.Count(i => i.Shown));

                // lying with nothing under it or its head against its place; standing in furniture; raised with no support
                foreach (var p in people)
                {
                    if (p.View == null || p.InContainer || !Named(p.Holder)) continue;
                    var carrier = p.OnCarrier ? ItemCarrier.Of(p.View) : null;
                    if (p.Drawn == PersonAnimator.Pose.Lie)
                    {
                        var lie = NearestOf(lyingPlaces, p.Feet, PlaceReach, SupportRise);
                        bool onTrolley = carrier == null && lie == null && Raised(p.Feet, ground) && NearestShown(ownTrolleys, p.Feet) <= TrolleyReach;
                        if (carrier == null && lie == null && !onTrolley) Count(p.Holder, LyingUnsupported);
                        if (p.AtRest)
                        {
                            Transform at = carrier != null ? NearestOf(carrierPlaces, carrier.position, CarrierReach, null) : lie;
                            Vector3 head = FlatDir(-(carrier != null ? carrier : p.View.transform).forward);
                            if (at != null && Vector3.Dot(head, ServiceRule.HeadOf(at)) < -0.5f) Count(p.Holder, HeadReversed);
                        }
                    }
                    else if (carrier == null && !p.Carried && Raised(p.Feet, ground) && NearestOf(allPlaces, p.Feet, PlaceReach, SupportRise) == null)
                        Count(p.Holder, Floating);
                    if (p.Drawn == PersonAnimator.Pose.Stand && carrier == null && !p.Carried && AmidFurniture(p.Feet)
                        && NearestOf(allPlaces, p.Feet, PlaceReach, null) == null)
                        Count(p.Holder, InFurniture);
                    // a wheelchair (what a person sits in) stands on the floor: only a carrier place holds it amid furniture
                    if (p.Drawn == PersonAnimator.Pose.Sit && carrier != null && !p.Carried && AmidFurniture(CentreOf(carrier))
                        && NearestOf(carrierPlaces, carrier.position, CarrierReach, null) == null)
                        Count(p.Holder, InFurniture);
                }

                // carriers on one spot: the people's, the parked ones, those walked back empty, the bays' own trolleys shown
                var shownCarriers = new List<(Transform t, string holder)>();
                foreach (var p in people)
                    if (p.OnCarrier && p.View != null && ItemCarrier.Of(p.View) is Transform c && c != null) shownCarriers.Add((c, p.Holder));
                foreach (var v in carrierViews)
                    if (v != null) foreach (var c in v.ParkedCarriers) shownCarriers.Add((c, v.name));
                foreach (var a in UnityVehicleAnimator.Active)
                    if (a != null && a.EmptyCarrier != null && a.EmptyCarrier.gameObject.activeInHierarchy) shownCarriers.Add((a.EmptyCarrier, a.name));
                foreach (var t in ownTrolleys)
                    if (t != null && t.gameObject.activeInHierarchy) shownCarriers.Add((t, t.parent != null ? t.parent.name : t.name));
                var centres = shownCarriers.Select(x => CentreOf(x.t)).ToList();
                var overlapping = new HashSet<int>();
                for (int i = 0; i < shownCarriers.Count; i++)
                    for (int j = i + 1; j < shownCarriers.Count; j++)
                    {
                        Vector3 d = centres[i] - centres[j];
                        if (Mathf.Abs(d.y) < 1f && new Vector2(d.x, d.z).magnitude < CarrierOverlap) { overlapping.Add(i); overlapping.Add(j); }
                    }
                foreach (int i in overlapping) if (Named(shownCarriers[i].holder)) Count(shownCarriers[i].holder, CarriersOverlap);
            }

            // the scene's places (lying, carrier, all), the bays' own trolleys beside their carrier places, the carrier views
            private void ReadScene()
            {
                foreach (var pl in ServicePlaces.InScene())
                {
                    if (pl.Point == null || ItemCarrier.NotAPlace(pl.Point) || IsItemVisual(pl.Point, itemVisuals)) continue;
                    allPlaces.Add(pl.Point);
                    if (pl.Role == PlaceRole.Carrier)
                    {
                        carrierPlaces.Add(pl.Point);
                        var part = pl.Point.parent != null ? pl.Point.parent.Find(ItemCarrier.OwnCarrierPart) : null;
                        if (part != null && !ownTrolleys.Contains(part)) ownTrolleys.Add(part);
                    }
                    else if (pl.Role == PlaceRole.Occupant && pl.Pose == PlacePose.Lie) lyingPlaces.Add(pl.Point);
                }
                carrierViews.AddRange(UnityCompat.FindAll<ItemCarrier>());
            }

            private bool AmidFurniture(Vector3 p)
            {
                if (Furniture == null) return false;
                // well inside: the feet's cell and its four neighbours (a person working at a table's edge is not in it)
                int ix = Furniture.Cell(p.x, Furniture.OriginX), iz = Furniture.Cell(p.z, Furniture.OriginZ);
                bool Solid(int x, int z) => Furniture.Inside(x, z) && !Furniture.IsWalkable(x, z);
                return Solid(ix, iz) && Solid(ix - 1, iz) && Solid(ix + 1, iz) && Solid(ix, iz - 1) && Solid(ix, iz + 1);
            }

            private static bool Raised(Vector3 feet, LayoutCheck.Layout ground) => feet.y - ground.GroundBelow(feet, feet.y) > RaisedAbove;

            // the nearest of the places within reach on the floor (and within rise in height, when given), or null
            private static Transform NearestOf(List<Transform> places, Vector3 p, float reach, float? rise)
            {
                Transform best = null;
                float bestD = reach;
                foreach (var t in places)
                {
                    if (t == null) continue;
                    Vector3 d = t.position - p;
                    if (rise.HasValue && Mathf.Abs(d.y) > rise.Value) continue;
                    float f = new Vector2(d.x, d.z).magnitude;
                    if (f <= bestD) { bestD = f; best = t; }
                }
                return best;
            }

            private static float NearestShown(List<Transform> parts, Vector3 p)
            {
                float best = float.PositiveInfinity;
                foreach (var t in parts)
                    if (t != null && t.gameObject.activeInHierarchy)
                        best = Mathf.Min(best, new Vector2(t.position.x - p.x, t.position.z - p.z).magnitude);
                return best;
            }

            // a carrier's middle: its renderers' box centre (its origin when it draws nothing)
            private Vector3 CentreOf(Transform t)
            {
                if (!carrierRenderers.TryGetValue(t, out var rs) || rs.Any(r => r == null))
                    carrierRenderers[t] = rs = t.GetComponentsInChildren<Renderer>(false);
                bool any = false;
                Bounds b = default;
                foreach (var r in rs)
                {
                    if (r == null || !r.enabled) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                return any ? b.center : t.position;
            }

            private static Vector3 FlatDir(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.zero; }

            // at its element: in its footprint (grown by ElementMargin) or at one of its places
            private bool AtElement(Vector3 feet, ViewStateCheck.ElementView e)
            {
                if (e.Plan != null && ViewStateCheck.DistanceOutside(e.Plan.Value, new Vector2(feet.x, feet.z)) <= ElementMargin) return true;
                if (Nearest(PlacesOf(e).Places, feet) <= PlaceReach) return true;
                // a member at one of the element's staff places (beside a bay's bed, inside the bay's footprint) is at it
                var se = e.Object != null ? e.Object.GetComponent<SElement>() : null;
                return se != null && Nearest(ServiceRule.StaffPlacesOf(se), feet) <= PlaceReach;
            }

            /// <summary>One frame of a span at model time <paramref name="time"/> (model seconds): each person shown is
            /// compared with where it was drawn the frame before.</summary>
            public void Frame(double time, IEnumerable<GameObject> views = null)
            {
                Frames++;
                var seen = new HashSet<GameObject>();
                double dt = double.NaN;
                foreach (var go in views ?? UnityCompat.FindAll<PersonAnimator>().Where(a => a != null).Select(a => a.gameObject))
                {
                    if (go == null || !go.activeInHierarchy) continue;
                    if (!Shown(go)) continue;
                    seen.Add(go);
                    Vector3 at = go.transform.position;
                    if (drawn.TryGetValue(go, out var before))
                    {
                        dt = time - before.time;
                        float d = new Vector2(at.x - before.at.x, at.z - before.at.z).magnitude;
                        if (d > JumpDistance || (d > JumpStep && (dt <= 0 || d / dt > JumpSpeed)))
                        {
                            holderOf.TryGetValue(go, out var holder);
                            if (only == null || (holder != null && only.Contains(holder)))
                                Count(holder ?? "(no holder at the last sample)", Jumps);
                        }
                    }
                    drawn[go] = (at, time);
                }
                if (!double.IsNaN(dt) && dt > 0) FrameSeconds += dt;
                // a person gone or hidden starts afresh when it is shown again
                foreach (var gone in drawn.Keys.Where(k => k == null || !seen.Contains(k)).ToList()) { drawn.Remove(gone); renderersOf.Remove(gone); }
            }

            private bool Shown(GameObject go)
            {
                if (!renderersOf.TryGetValue(go, out var rs) || rs.Any(r => r == null))
                    renderersOf[go] = rs = go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in rs) if (r.enabled && r.gameObject.activeInHierarchy) return true;
                return false;
            }

            // "pass" only when everybody was looked at
            private string VerdictText(List<string> failed)
            {
                string hidden = MostHidden == 0 ? "" : $"{MostHidden} not checked: hidden by a label (at {string.Join(", ", HiddenAt)})";
                if (MostAway + MostStaying > 0)
                    hidden += $"{(hidden.Length > 0 ? "; " : "")}{MostAway + MostStaying} drawn at work away from the station, up to {FarthestAway.ToString("0.#", CultureInfo.InvariantCulture)} m " +
                              $"({string.Join(", ", Away.Take(5))}{(Away.Count > 5 ? $" and {Away.Count - 5} more" : "")})" +
                              (MostStaying > 0 ? ": a team with travel = Abstract stays where it was placed; place it there, or let it walk (travel = Straight)" : "");
                if (failed.Count > 0) return "fail: " + string.Join("; ", failed) + (hidden.Length > 0 ? "; " + hidden : "");
                if (Samples == 0 || MostChecked == 0) return "nothing checked: " + (hidden.Length > 0 ? hidden : "nobody is drawn");
                return MostAway > 0 ? $"fail: {hidden}" : hidden.Length > 0 ? $"incomplete: {hidden}; the {MostChecked} seen pass" : "pass";
            }

            /// <summary>The answer: one line of what was seen, the totals and the objects with the most.</summary>
            public Dictionary<string, object> Answer(bool full)
            {
                string line = $"{Samples} sample{(Samples == 1 ? "" : "s")}, at most {MostPeople} people drawn ({MostItems} items, {MostMembers} members); " +
                              $"obstacles: {Obstacles?.Source ?? "none"}; each figure sums what is counted at every sample (people; stacked: any item)";
                if (Frames > 0)
                    line += $"; jumps over {Frames} frames (" +
                            (FrameSeconds > 0 ? (FrameSeconds / Frames).ToString("0.###", CultureInfo.InvariantCulture) + " model s a frame on average)" : "no model time)");
                var totals = new Dictionary<string, object>();
                for (int k = 0; k < Figures.Length; k++) totals[Figures[k]] = Overall[k];
                var failed = Verdict(Overall, Samples);
                var d = new Dictionary<string, object>
                {
                    ["seen"] = line, ["totals"] = totals,
                    ["verdict"] = VerdictText(failed),
                };
                var rows = ByObject.Where(kv => kv.Value.Sum() > 0).OrderByDescending(kv => kv.Value.Sum()).ThenBy(kv => kv.Key, StringComparer.Ordinal).ToList();
                if (rows.Count == 0) return d;
                var shown = full ? rows : rows.Take(ObjectsShown).ToList();
                var list = shown.Select(kv => full
                    ? (object)Enumerable.Range(0, Figures.Length).Where(k => kv.Value[k] > 0)
                                        .ToDictionary(k => Figures[k], k => (object)kv.Value[k])
                                        .Prepend(new KeyValuePair<string, object>("object", kv.Key)).ToDictionary(x => x.Key, x => x.Value)
                    : $"{kv.Key}: " + string.Join(", ", Enumerable.Range(0, Figures.Length).Where(k => kv.Value[k] > 0).Select(k => $"{Figures[k]} {kv.Value[k]}"))).ToList();
                if (shown.Count < rows.Count) list.Add($"… {rows.Count - shown.Count} more: detail=full lists them all.");
                d["byObject"] = list;
                return d;
            }
        }

        // ── reading a sample ─────────────────────────────────────────────────

        /// <summary>The people of a snapshot: the items drawn as people (in elements, or carried by a member) and the
        /// members drawn as people.</summary>
        internal static List<Person> PeopleOf(ViewStateCheck.Snapshot s)
        {
            var people = new List<Person>();
            var byName = s.Elements.Where(e => e.Name != null).GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First());
            foreach (var e in s.Elements)
                foreach (var i in e.Items)
                {
                    var p = ItemPerson(i, e.Name);
                    if (p == null) continue;
                    p.At.Add(e);
                    people.Add(p);
                }
            foreach (var t in s.Teams)
                foreach (var m in t.Members)
                {
                    if (m.View != null && m.View.activeInHierarchy && IsPerson(m.View))
                    {
                        var a = m.View.GetComponent<PersonAnimator>();
                        var p = new Person
                        {
                            View = m.View, Name = m.Name, Holder = t.Name, Member = true, Feet = m.View.transform.position,
                            AtRest = m.Route == null && (a == null || !WalkClip(a.State)), Drawn = DrawnPose(m.View), WorksAt = m.WorksAt, Node = m.Place, Stays = t.Travel == nameof(TeamTravel.Abstract),
                        };
                        foreach (var n in m.AtElements) if (byName.TryGetValue(n, out var e)) p.At.Add(e);
                        people.Add(p);
                    }
                    foreach (var c in m.Carried)
                    {
                        var p = ItemPerson(c, t.Name);
                        if (p == null) continue;
                        p.Carried = true;
                        p.AtRest = p.AtRest && m.Route == null;
                        people.Add(p);
                    }
                }
            return people;
        }

        private static Person ItemPerson(ViewStateCheck.ItemView i, string holder)
        {
            var go = i.Visual;
            if (go == null || !i.Shown || !IsPerson(go)) return null;
            var a = go.GetComponent<PersonAnimator>();
            var carrier = ItemCarrier.Of(go);
            bool onCarrier = carrier != null && carrier.gameObject.activeInHierarchy;
            return new Person
            {
                View = go, Name = i.Name, Holder = holder, Feet = go.transform.position,
                AtRest = a == null || (!a.Walking && !WalkClip(a.State)),
                Drawn = DrawnPose(go), OnCarrier = onCarrier, InContainer = i.Container != null || i.DrawnByContainer,
                ShouldLie = a != null && (a.Rides || (a.pose == PersonAnimator.Pose.Lie && !a.Walking)),   // on the way to its couch it walks
            };
        }

        /// <summary>Items drawn on top of another item that is not their container (nor a part of them), with no carrier of
        /// their own, their bottom above the floor: each with its holder.</summary>
        internal static IEnumerable<(ViewStateCheck.ItemView item, string holder)> StackedItems(ViewStateCheck.Snapshot s, LayoutCheck.Layout ground)
        {
            const float cell = 1f;
            var boxes = s.AllItems.Where(i => i.Shown && i.Box != null).ToList();
            // each box in the floor cells (1 m) it covers: an item compares only with those sharing a cell
            var cells = new Dictionary<(int, int), List<int>>();
            for (int k = 0; k < boxes.Count; k++)
            {
                var b = boxes[k].Box.Value;
                for (int x = Mathf.FloorToInt(b.min.x / cell); x <= Mathf.FloorToInt(b.max.x / cell); x++)
                    for (int z = Mathf.FloorToInt(b.min.z / cell); z <= Mathf.FloorToInt(b.max.z / cell); z++)
                    {
                        if (!cells.TryGetValue((x, z), out var list)) cells[(x, z)] = list = new List<int>();
                        list.Add(k);
                    }
            }
            float touch = LayoutCheck.Touch + 0.05f;
            for (int a = 0; a < boxes.Count; a++)
            {
                var item = boxes[a];
                var A = item.Box.Value;
                if (item.Container != null || item.DrawnByContainer || ItemCarrier.Of(item.Visual) != null) continue;
                if (A.min.y - ground.GroundBelow(A.center, A.min.y) <= LayoutCheck.FloatHeight) continue;
                if (OnAnother(a, A)) yield return (item, item.Holder);
            }

            bool OnAnother(int a, Bounds A)
            {
                for (int x = Mathf.FloorToInt(A.min.x / cell); x <= Mathf.FloorToInt(A.max.x / cell); x++)
                    for (int z = Mathf.FloorToInt(A.min.z / cell); z <= Mathf.FloorToInt(A.max.z / cell); z++)
                    {
                        if (!cells.TryGetValue((x, z), out var list)) continue;
                        foreach (int b in list)
                        {
                            if (b == a) continue;
                            var B = boxes[b].Box.Value;
                            if (B.max.x <= A.min.x || B.min.x >= A.max.x || B.max.z <= A.min.z || B.min.z >= A.max.z) continue;
                            if (Mathf.Abs(B.max.y - A.min.y) > touch || B.center.y >= A.center.y) continue;
                            if (boxes[a].PartOf(boxes[b]) || boxes[b].PartOf(boxes[a])) continue;
                            return true;
                        }
                    }
                return false;
            }
        }

        /// <summary>The distance on the floor (m) from <paramref name="p"/> to the nearest of <paramref name="places"/>
        /// (infinity when none).</summary>
        internal static float Nearest(IReadOnlyList<Transform> places, Vector3 p)
        {
            float best = float.PositiveInfinity;
            foreach (var t in places)
            {
                if (t == null) continue;
                Vector3 d = t.position - p;
                best = Mathf.Min(best, new Vector2(d.x, d.z).magnitude);
            }
            return best;
        }
    }
}
