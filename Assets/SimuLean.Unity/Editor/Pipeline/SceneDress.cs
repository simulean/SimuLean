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
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Dresses the scene around the model by kits, from parameters (<c>simulean_place_model action=dress</c>): the floor
    /// fitted to the model plus a margin (the scene's own <see cref="SimuLeanFloor"/>, resized), an industrial hall around it
    /// built by the building kit (<see cref="IndustrialHall"/>: walls, frames, doors where the sources and exits are), columns
    /// under the runways of an overhead crane that has none, floor markings (an area zone per group or flow stage, the main
    /// walkway's lines), the packs' decoration by role (<see cref="SimuLeanDecorAttribute"/>, for the elements of the rule's
    /// pack: <see cref="PackOf"/>) and a sun.
    /// <para>Everything it makes stands under one root group (<see cref="SimuLeanDressing.RootName"/>), a group per kit, each
    /// object carrying a <see cref="SimuLeanDressing"/> marker with its place in the plan (a key and the elements it is
    /// placed for), the plan it was made from and the parts it was made of. Each call plans the whole dressing from the
    /// layout, then keeps what is already as planned, removes what is not and makes the rest — so dressing twice changes
    /// nothing and dressing after <c>simulean_move action=arrange</c> follows the model; <c>clear=true</c> removes only marked
    /// objects (an object placed by hand under one is moved out first) and puts the floors back. One undo step (every object
    /// made is registered as it is created, so a failure reverts it all); <c>preview=true</c> answers the plan and changes
    /// nothing. Afterwards the layout is checked (<see cref="LayoutCheck"/>, plus the building pieces it made against the
    /// model and the floor) and only the problems the dressing leaves are answered.</para>
    /// </summary>
    internal static class SceneDress
    {
        public enum Kit { Floor, Building, Cranes, Markings, Decor, Lighting }

        /// <summary>The kits made when none is named: the building and the light are asked for (walls hide the model from
        /// the views outside it; a scene usually has its light).</summary>
        public static readonly Kit[] DefaultKits = { Kit.Floor, Kit.Cranes, Kit.Markings, Kit.Decor };

        /// <summary>The kits placed for elements, the only ones that dress a part (<c>objects=</c>).</summary>
        public static readonly Kit[] PartKits = { Kit.Markings, Kit.Decor };

        /// <summary>The space (m) left round the model by the floor, and between the model and the hall's walls.</summary>
        public const float DefaultMargin = 3f;

        /// <summary>The least room (m) between the model and the walls: the columns stand inside them.</summary>
        public const float MinWallClearance = 1.5f;

        /// <summary>The main walkway's width (m) in front of the model.</summary>
        public const float Walkway = 2f;

        /// <summary>The area zones' border (m) round the footprints they mark.</summary>
        public const float ZonePad = 0.3f;

        /// <summary>Names listed in a kit's line before "… n more" (<c>detail=full</c> all).</summary>
        public const int MaxNamed = 4;

        /// <summary>A kit group's key in its marker (the objects made carry their place in the plan).</summary>
        public const string GroupKey = "group";

        private const string TapeAsset = "AssemblyLineKit/FloorTape_1m";

        private static readonly Color[] ZoneColors =
        {
            new Color(0.36f, 0.66f, 0.80f, 0.20f), new Color(0.55f, 0.75f, 0.40f, 0.20f),
            new Color(0.90f, 0.70f, 0.30f, 0.20f), new Color(0.70f, 0.55f, 0.85f, 0.20f),
        };

        public static string Name(Kit kit) => kit.ToString().ToLowerInvariant();

        private static string GroupName(Kit kit)
            => kit == Kit.Building ? "Building" : kit == Kit.Cranes ? "Crane supports" : kit == Kit.Markings ? "Floor markings"
             : kit == Kit.Decor ? "Decoration" : kit == Kit.Lighting ? "Lighting" : "Floor";

        // ── roles and the packs' rules ───────────────────────────────────────

        /// <summary>The roles an element can have for the decoration rules, with their meaning.</summary>
        public static readonly IReadOnlyList<(string role, string meaning)> Roles = new[]
        {
            ("manual-station", "a station whose process takes a member of a team of people (operators, welders, nurses…)"),
            ("rack", "a storage rack (bays along its X, its access face in front, −Z)"),
            ("people-queue", "a queue of people — its items come from a source of people — not laid out on seats"),
        };

        /// <summary>A decoration rule (<see cref="SimuLeanDecorAttribute"/>) and the class of the pack that declares it.</summary>
        internal sealed class Rule
        {
            public SimuLeanDecorAttribute Data;
            public Type DeclaredOn;
        }

        /// <summary>Every pack's decoration rules, Core's first, then by pack and declaration.</summary>
        internal static List<Rule> Rules()
        {
            var list = new List<Rule>();
            foreach (var t in TypeCache.GetTypesWithAttribute<SimuLeanDecorAttribute>())
                foreach (SimuLeanDecorAttribute a in t.GetCustomAttributes(typeof(SimuLeanDecorAttribute), false))
                    list.Add(new Rule { Data = a, DeclaredOn = t });
            return list.OrderBy(r => r.Data.Pack == SimuLeanPacks.Core ? 0 : 1).ThenBy(r => r.Data.Pack, StringComparer.Ordinal)
                       .ThenBy(r => r.Data.Role, StringComparer.Ordinal).ToList();
        }

        private static bool IsPerson(GameObject prefab) => prefab != null && prefab.GetComponentInChildren<OperatorAppearance>(true) != null;

        private static SimuLeanElementAttribute AttributeOf(SElement e)
            => Attribute.GetCustomAttribute(e.GetType(), typeof(SimuLeanElementAttribute)) as SimuLeanElementAttribute;

        private static string ModuleOf(SElement e) => AttributeOf(e)?.Module ?? "";

        /// <summary>The roles of <paramref name="e"/> (<see cref="Roles"/>); <paramref name="feeds"/> = what feeds each element.</summary>
        internal static List<string> RolesOf(SElement e, IReadOnlyDictionary<SElement, List<SElement>> feeds)
        {
            var roles = new List<string>();
            string module = ModuleOf(e);
            bool station = module != SimuLeanModules.Sources && module != SimuLeanModules.Sinks && module != SimuLeanModules.Buffers
                           && module != SimuLeanModules.Storage && !(e is UnityQueue);
            if (station && e.processBy != null && e.processBy.team != null && IsPerson(e.processBy.team.memberPrefab)) roles.Add("manual-station");
            if (e is UnityStorageRack) roles.Add("rack");
            if (e is UnityQueue q && q.layoutMode != QueueLayoutMode.Seats && SourcesOf(e, feeds).Any(s => IsPerson(s.itemPrefab))) roles.Add("people-queue");
            return roles;
        }

        // the sources upstream of the element (through its feeders, a few steps back)
        private static List<UnitySource> SourcesOf(SElement e, IReadOnlyDictionary<SElement, List<SElement>> feeds)
        {
            var found = new List<UnitySource>();
            var seen = new HashSet<SElement> { e };
            var front = new List<SElement> { e };
            for (int depth = 0; depth < 12 && front.Count > 0; depth++)
            {
                var next = new List<SElement>();
                foreach (var x in front)
                {
                    if (!feeds.TryGetValue(x, out var from)) continue;
                    foreach (var f in from)
                    {
                        if (!seen.Add(f)) continue;
                        if (f is UnitySource s) found.Add(s);
                        next.Add(f);
                    }
                }
                front = next;
            }
            return found;
        }

        // ── the sector of an element ─────────────────────────────────────────

        /// <summary>The library model folders the sector packs use (a preset's icon or model, an element's model) → that pack,
        /// when one pack uses it more than any other.</summary>
        internal static Dictionary<string, string> FolderPacks()
        {
            // every entry votes for the folders of its icon, its model and its prefab's meshes — Core's too, so the default
            // looks of the Core elements (a queue's pad, a source's station) say no sector even when a sector preset reuses them
            var votes = new Dictionary<string, Dictionary<string, int>>();
            void Vote(string folder, string pack)
            {
                if (folder == null) return;
                if (!votes.TryGetValue(folder, out var v)) votes[folder] = v = new Dictionary<string, int>();
                v[pack] = v.TryGetValue(pack, out int n) ? n + 1 : 1;
            }
            foreach (var e in SimuLeanWindow.CollectEntries())
            {
                string pack = string.IsNullOrEmpty(e.Pack) ? SimuLeanPacks.Core : e.Pack;
                foreach (var path in new[] { e.IconPath, e.Model }) Vote(FolderOf(path), pack);
                var prefab = e.HasPrefab ? AssetDatabase.LoadAssetAtPath<GameObject>(e.PrefabPath) : null;
                if (prefab != null)
                    foreach (var folder in prefab.GetComponentsInChildren<Renderer>(false).Select(MeshOf).Where(m => m != null)
                                                 .Select(m => FolderOf(AssetDatabase.GetAssetPath(m))).Distinct())
                        Vote(folder, pack);
            }
            var result = new Dictionary<string, string>();
            foreach (var kv in votes)
            {
                var top = kv.Value.OrderByDescending(x => x.Value).ToList();
                if (top[0].Key != SimuLeanPacks.Core && (top.Count == 1 || top[0].Value > top[1].Value)) result[kv.Key] = top[0].Key;
            }
            return result;
        }

        // the library folder (under Art/Models) of an asset path, or of a path relative to it
        private static string FolderOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string p = path.Replace('\\', '/');
            if (p.StartsWith(LibraryPresets.Models, StringComparison.Ordinal)) p = p.Substring(LibraryPresets.Models.Length);
            else if (p.StartsWith("Assets/", StringComparison.Ordinal)) return null;
            int slash = p.IndexOf('/');
            return slash > 0 ? p.Substring(0, slash) : null;
        }

        private static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer s) return s.sharedMesh;
            var f = r.GetComponent<MeshFilter>();
            return f != null ? f.sharedMesh : null;
        }

        // the pack most of these renderers' meshes come from (ties: none)
        private static string PackOfRenderers(IEnumerable<Renderer> renderers, Dictionary<string, string> folders)
        {
            var votes = new Dictionary<string, int>();
            foreach (var r in renderers)
            {
                var mesh = MeshOf(r);
                if (mesh == null) continue;
                var folder = FolderOf(AssetDatabase.GetAssetPath(mesh));
                if (folder != null && folders.TryGetValue(folder, out var pack)) votes[pack] = votes.TryGetValue(pack, out int n) ? n + 1 : 1;
            }
            var top = votes.OrderByDescending(x => x.Value).ToList();
            return top.Count == 0 || (top.Count > 1 && top[0].Value == top[1].Value) ? null : top[0].Key;
        }

        // a prefab's pack: its own meshes, else those of the look its people wear
        private static string PackOfPrefab(GameObject prefab, Dictionary<string, string> folders)
        {
            if (prefab == null) return null;
            var pack = PackOfRenderers(prefab.GetComponentsInChildren<Renderer>(true), folders);
            if (pack != null) return pack;
            var look = prefab.GetComponentInChildren<OperatorAppearance>(true)?.CurrentLook;
            if (look == null) return null;
            return PackOfRenderers(new[] { look.male, look.female }.Where(g => g != null).SelectMany(g => g.GetComponentsInChildren<Renderer>(true)), folders);
        }

        /// <summary>
        /// The sector pack an element belongs to, for the decoration rules (a rule applies to an element of its own pack, a
        /// Core rule to every element): its type's pack when that is a sector's (<see cref="SimuLeanElementAttribute.Pack"/>,
        /// or its module's); else the pack of the library models it shows (its own renderers' model folders, as the sector
        /// packs' presets use them: <see cref="FolderPacks"/>); else that of the people of the team its process takes (their
        /// member previews, else the member prefab and its look); else that of the items it receives (the sources upstream: a
        /// queue of patients); null when none says (a Core element of no sector — the scene's main pack then decides).
        /// </summary>
        internal static string PackOf(SElement e, IReadOnlyDictionary<SElement, List<SElement>> feeds, Dictionary<string, string> folders)
        {
            var a = AttributeOf(e);
            string typePack = a == null ? SimuLeanPacks.Core : !string.IsNullOrEmpty(a.Pack) ? a.Pack : SimuLeanPacks.OfModule(a.Module);
            if (typePack != SimuLeanPacks.Core) return typePack;
            var pack = PackOfRenderers(ModelLayout.OwnRenderers(e.gameObject), folders);
            if (pack != null) return pack;
            var team = e.processBy?.team;
            if (team != null)
            {
                var preview = team.transform.Find(TeamMemberPreviews.Child);
                pack = preview != null ? PackOfRenderers(preview.GetComponentsInChildren<Renderer>(true), folders) : null;
                if (pack == null) pack = PackOfPrefab(team.memberPrefab, folders);
                if (pack != null) return pack;
            }
            foreach (var s in SourcesOf(e, feeds))
                if ((pack = PackOfPrefab(s.itemPrefab, folders)) != null) return pack;
            return null;
        }

        /// <summary>The scene's main pack: the one more than half of the elements with a sector belong to; null when none.</summary>
        private static string MainPack(IEnumerable<string> packs)
        {
            var known = packs.Where(p => p != null).ToList();
            var top = known.GroupBy(p => p).OrderByDescending(g => g.Count()).FirstOrDefault();
            return top != null && top.Count() * 2 > known.Count ? top.Key : null;
        }

        // ── generated objects ────────────────────────────────────────────────

        /// <summary>The scene's dressing root (<see cref="SimuLeanDressing.RootName"/>), or null.</summary>
        internal static SimuLeanDressing RootOf(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (var go in scene.GetRootGameObjects())
            {
                var m = go.GetComponent<SimuLeanDressing>();
                if (m != null && string.IsNullOrEmpty(m.kit)) return m;
            }
            return null;
        }

        /// <summary>The active components <typeparamref name="T"/> of <paramref name="scene"/>, the teams' edit-time member
        /// previews included (they are not saved, and the object search leaves them out).</summary>
        internal static IEnumerable<T> InScene<T>(Scene scene) where T : Component
        {
            if (!scene.IsValid() || !scene.isLoaded) yield break;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<T>(false))
                    if (c != null) yield return c;
        }

        private static bool IsObjectMark(SimuLeanDressing m) => m != null && !string.IsNullOrEmpty(m.kit) && m.key != GroupKey;

        /// <summary>The objects the dressing made in <paramref name="scene"/>: those carrying its marker (not the groups).</summary>
        internal static HashSet<GameObject> Marked(Scene scene)
        {
            var set = new HashSet<GameObject>();
            var root = RootOf(scene);
            if (root == null) return set;
            foreach (var m in root.GetComponentsInChildren<SimuLeanDressing>(true))
                if (IsObjectMark(m)) set.Add(m.gameObject);
            return set;
        }

        // part of the object marked by m: recorded when it was made, a kit component's own pieces, or an unsaved visual
        private static bool IsOwned(Transform t, SimuLeanDressing m)
        {
            if (t == m.transform || m.parts.Contains(t) || (t.hideFlags & HideFlags.DontSave) != 0) return true;
            for (var a = t; a != null && a != m.transform; a = a.parent)
                if (a.name == ModularKit.GeneratedName && a.parent != null && a.parent.GetComponent<ModularAssetBehaviour>() != null
                    && m.parts.Contains(a.parent)) return true;
            return false;
        }

        /// <summary>Whether the dressing made <paramref name="go"/>: it carries the marker, or is one of the parts of the
        /// marked object it stands under. An object placed by hand — under a generated one too — is not.</summary>
        internal static bool IsGenerated(GameObject go)
        {
            if (go == null) return false;
            var m = go.GetComponentInParent<SimuLeanDressing>(true);
            if (m == null) return false;
            if (m.gameObject == go) return !string.IsNullOrEmpty(m.kit);
            return IsObjectMark(m) && IsOwned(go.transform, m);
        }

        // the objects placed by hand under a marked object (the top-most ones)
        private static List<Transform> Foreign(SimuLeanDressing m)
        {
            var list = new List<Transform>();
            void Walk(Transform t)
            {
                foreach (Transform c in t)
                {
                    if (IsOwned(c, m)) Walk(c);
                    else list.Add(c);
                }
            }
            Walk(m.transform);
            return list;
        }

        // removes a marked object; what was placed by hand under it goes to the scene root first, with a note
        private static void Remove(SimuLeanDressing m, List<string> notes)
        {
            foreach (var t in Foreign(m))
            {
                Undo.SetTransformParent(t, null, "Dress scene");
                notes.Add($"'{t.name}' stood under the dressing's '{m.name}': moved to the scene root and kept.");
            }
            Undo.DestroyObjectImmediate(m.gameObject);
        }

        // ── the plan ─────────────────────────────────────────────────────────

        /// <summary>One object the dressing makes: its kit, its key (its place in the plan, with the elements it is placed
        /// for), name, where it stands, what it shows (an answer's row) and how it is made.</summary>
        private sealed class Entry
        {
            public Kit Kit;
            public string Key, Name, What, Role, Pack;
            public Vector3 At;
            public float Yaw;
            public string Extra = "";
            public readonly List<GameObject> Anchors = new List<GameObject>();
            public Footprint? Plan;
            /// <summary>Columns it stands on the floor (a hall's, a crane's): their places, for the preview's check.</summary>
            public readonly List<Vector3> Columns = new List<Vector3>();
            public Func<GameObject> Make;

            public string Signature => string.Join("|", Key, Name, What, F3(At.x), F3(At.y), F3(At.z), F1(Yaw), Extra);
        }

        private sealed class FloorPlan
        {
            public SimuLeanFloor Floor;
            public bool Create;
            public Vector2 Size, Center, OldSize, OldCenter;
            public bool Changes;
            public string Line;
        }

        private sealed class Plan
        {
            public readonly List<Entry> Entries = new List<Entry>();
            public FloorPlan Floor;
            public readonly Dictionary<Kit, string> Lines = new Dictionary<Kit, string>();
            public readonly List<string> Notes = new List<string>();
        }

        private static string F3(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        private static string F1(float v) => Mathf.Repeat(v, 360f).ToString("0.#", CultureInfo.InvariantCulture);
        private static string M(float v) => LayoutCheck.M(v);
        private static string At(Vector2 p) => $"({M(p.x)}, {M(p.y)})";

        // the first names (all with full), then how many more
        private static string Named(List<string> names, bool full)
            => full || names.Count <= MaxNamed ? string.Join(", ", names)
             : string.Join(", ", names.Take(MaxNamed)) + $", … {names.Count - MaxNamed} more (detail=full lists them)";

        // the outermost elements of the model (a rack's lanes, a cell's stations belong to their holder), not the dressing's
        private static List<SElement> TopElements(Scene scene)
            => UnityCompat.FindAllInHierarchyOrder<SElement>()
                          .Where(e => e != null && e.gameObject.activeInHierarchy && e.gameObject.scene == scene && !IsGenerated(e.gameObject)
                                      && (e.transform.parent == null || e.transform.parent.GetComponentInParent<SElement>() == null))
                          .ToList();

        private static Bounds? Union(Bounds? a, Bounds b)
        {
            if (a == null) return b;
            var x = a.Value;
            x.Encapsulate(b);
            return x;
        }

        private static Bounds BoxOf(Footprint f)
        {
            var (x0, x1) = f.Along(Vector2.right);
            var (z0, z1) = f.Along(Vector2.up);
            var b = new Bounds();
            b.SetMinMax(new Vector3(x0, f.MinY, z0), new Vector3(x1, f.MaxY, z1));
            return b;
        }

        private static Bounds? RenderBounds(GameObject go)
        {
            Bounds? b = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) b = Union(b, r.bounds);
            return b;
        }

        /// <summary>The model's extent: its elements, team members (cranes and their runways too), transport nodes, lists,
        /// downtimes, reactions and the floor zones placed by hand — not the decoration nor anything the dressing made.</summary>
        private static Bounds? ModelExtent(LayoutCheck.Layout layout)
        {
            Bounds? all = null;
            foreach (var i in layout.Items)
            {
                if (IsGenerated(i.Object)) continue;
                switch (i.Kind)
                {
                    case ItemKind.Element:
                        all = Union(all, i.Box ?? new Bounds(i.Position, Vector3.zero));
                        break;
                    case ItemKind.Team:
                        foreach (var m in i.Members) all = Union(all, m.Box);
                        if (i.Members.Count == 0) all = Union(all, new Bounds(i.Position, Vector3.zero));
                        break;
                    case ItemKind.Node:
                        all = Union(all, new Bounds(i.Position, Vector3.zero));
                        break;
                    case ItemKind.Tool:
                        if (i.Type == "FloorZone" && i.Box != null) all = Union(all, i.Box.Value);
                        else if (i.Type == "List" || i.Type == "Downtime" || i.Type == "Reaction") all = Union(all, new Bounds(i.Position, Vector3.zero));
                        break;
                }
            }
            return all;
        }

        /// <summary>A library model's footprint when its pivot stands at <paramref name="pivot"/> turned <paramref name="yaw"/>
        /// (it keeps the import's root rotation and scale, as <c>simulean_place_model</c> places it): its LOD0 meshes' box.</summary>
        private static Footprint AssetPlan(GameObject asset, Vector3 pivot, float yaw, Vector3 scale)
        {
            var lb = ModularKit.LocalBounds(asset);
            var ra = asset.transform.localRotation;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? lb.min.x : lb.max.x, (i & 2) == 0 ? lb.min.y : lb.max.y, (i & 4) == 0 ? lb.min.z : lb.max.z);
                var v = ra * Vector3.Scale(scale, c);
                u0 = Mathf.Min(u0, v.x); u1 = Mathf.Max(u1, v.x); v0 = Mathf.Min(v0, v.z); v1 = Mathf.Max(v1, v.z);
                y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
            }
            var off = Quaternion.Euler(0f, yaw, 0f) * new Vector3((u0 + u1) * 0.5f, 0f, (v0 + v1) * 0.5f);
            return new Footprint(new Vector2(pivot.x + off.x, pivot.z + off.z), yaw, new Vector2((u1 - u0) * 0.5f, (v1 - v0) * 0.5f),
                                 pivot.y + y0, pivot.y + y1);
        }

        // a new object, recorded for the undo at once: an error while it is built reverts it with the rest
        private static GameObject Created(GameObject go)
        {
            Undo.RegisterCreatedObjectUndo(go, "Dress scene");
            return go;
        }

        private static GameObject Instance(GameObject asset, string name, Vector3 at, float yaw, Vector3 scale)
        {
            var go = Created((GameObject)PrefabUtility.InstantiatePrefab(asset, SceneManager.GetActiveScene()));
            go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f) * asset.transform.localRotation);
            go.transform.localScale = scale;
            go.name = name;
            return go;
        }

        /// <summary>The floor an area stands on: of the scene's floors under its centre, the highest not above its bottom (a
        /// mezzanine over the ground under what stands on it), else the lowest under it, else the nearest on the plan.</summary>
        private static SimuLeanFloor FloorUnder(List<SimuLeanFloor> floors, Vector3 center, float bottom)
        {
            var under = floors.Select(f => (f, b: f.GetComponent<Renderer>().bounds))
                              .Where(x => center.x >= x.b.min.x && center.x <= x.b.max.x && center.z >= x.b.min.z && center.z <= x.b.max.z).ToList();
            var below = under.Where(x => x.b.max.y <= bottom + LayoutCheck.FloatHeight).OrderByDescending(x => x.b.max.y).ToList();
            if (below.Count > 0) return below[0].f;
            if (under.Count > 0) return under.OrderBy(x => x.b.max.y).First().f;
            return floors.OrderBy(f =>
            {
                var b = f.GetComponent<Renderer>().bounds;
                return new Vector2(Mathf.Max(0f, Mathf.Abs(center.x - b.center.x) - b.extents.x), Mathf.Max(0f, Mathf.Abs(center.z - b.center.z) - b.extents.z)).sqrMagnitude;
            }).FirstOrDefault();
        }

        private static Plan MakePlan(Scene scene, HashSet<Kit> kits, float margin, float? height, List<GameObject> scope, bool full,
                                     bool roofBeams = true, HallPlan hallPlan = null)
        {
            var plan = new Plan();
            var layout = LayoutCheck.Of(scene: scene);
            var extent = ModelExtent(layout);
            if (extent == null) throw new ArgumentException("Nothing to dress: the open scene has no element, team or list.");
            var floors = InScene<SimuLeanFloor>(scene).Where(f => !IsGenerated(f.gameObject) && f.GetComponent<Renderer>() != null).ToList();
            bool laysFloor = kits.Contains(Kit.Floor) && floors.Count == 0 && !SceneFloor.HasGround(scene);
            // the ground the dressing stands on: the floor under the model, or the one it lays (at its height), so a second
            // call reads the same ground
            var floorUnder = floors.Count > 0 ? FloorUnder(floors, extent.Value.center, extent.Value.min.y) : null;
            float ground = floorUnder != null ? floorUnder.GetComponent<Renderer>().bounds.max.y
                         : laysFloor ? SceneFloor.Level
                         : LayoutCheck.GroundUnder(layout.Floors, layout.DefaultGround, extent.Value.center);
            var tops = TopElements(scene);
            bool InScope(GameObject g) => scope == null || scope.Any(s => g == s || g.transform.IsChildOf(s.transform));
            var feeds = new Dictionary<SElement, List<SElement>>();
            foreach (var c in SceneConnections.All())
                if (c.IsValid && c.Kind == ConnectionKind.Flow && c.From is SElement a && c.To is SElement b)
                {
                    if (!feeds.TryGetValue(b, out var l)) feeds[b] = l = new List<SElement>();
                    l.Add(a);
                }

            // ── decoration by role: the packs' rules, each for the elements of its pack ──
            if (kits.Contains(Kit.Decor))
            {
                var rules = Rules();
                var folders = FolderPacks();
                var own = tops.ToDictionary(e => e, e => PackOf(e, feeds, folders));
                string main = MainPack(own.Values);
                var counts = new Dictionary<string, (int n, string pack, string model)>();
                var missing = new HashSet<SimuLeanDecorAttribute>();
                foreach (var e in tops)
                {
                    if (!InScope(e.gameObject)) continue;
                    string pack = own[e] ?? main ?? SimuLeanPacks.Core;
                    var roles = RolesOf(e, feeds);
                    foreach (var rule in rules.Where(r => roles.Contains(r.Data.Role) && (r.Data.Pack == SimuLeanPacks.Core || r.Data.Pack == pack)))
                    {
                        var d = rule.Data;
                        var asset = SimuLeanCommands.ModelAsset(d.Asset);
                        if (asset == null)
                        {
                            if (missing.Add(d)) plan.Notes.Add($"The {d.Pack} rule for '{d.Role}' names no library model '{d.Asset}': skipped.");
                            continue;
                        }
                        var side = LayoutArrange.ParseSide(d.Side);
                        int align = LayoutArrange.ParseAlign(d.Align, side);
                        float yaw = e.transform.eulerAngles.y + d.RotY;
                        var scale = asset.transform.localScale;
                        var np = LayoutArrange.NearPlan(e.gameObject);
                        float bottom = ModelLayout.BoundsOf(e.gameObject)?.min.y ?? e.transform.position.y;
                        var gp = AssetPlan(asset, Vector3.zero, yaw, scale);
                        var (sideLength, size) = LayoutArrange.Along(np, gp, side);
                        int count = d.Fill ? Mathf.Max(1, Mathf.FloorToInt((sideLength + 1e-3f) / Mathf.Max(0.05f, size))) : Mathf.Max(1, d.Count);
                        string stem = $"{e.name} {(string.IsNullOrEmpty(d.Name) ? asset.name : d.Name)}";
                        for (int k = 0; k < count; k++)
                        {
                            var p = LayoutArrange.Beside(gp, Vector2.zero, np, side, d.Gap, align, k, count, size);
                            var at = new Vector3(p.x, bottom - gp.MinY, p.y);
                            var entry = new Entry
                            {
                                Kit = Kit.Decor, Key = $"{d.Role}:{d.Pack}:{d.Asset}:{k}", Name = count > 1 ? $"{stem} {k + 1}" : stem,
                                What = asset.name, Role = d.Role, Pack = d.Pack, At = at, Yaw = yaw, Plan = AssetPlan(asset, at, yaw, scale),
                            };
                            entry.Anchors.Add(e.gameObject);
                            entry.Make = () => Instance(asset, entry.Name, at, yaw, scale);
                            plan.Entries.Add(entry);
                        }
                        counts[d.Role] = counts.TryGetValue(d.Role, out var c0) ? (c0.n + count, c0.pack, c0.model) : (count, d.Pack, asset.name);
                    }
                }
                int made = plan.Entries.Count(x => x.Kit == Kit.Decor);
                plan.Lines[Kit.Decor] = made == 0
                    ? "nothing: no element has a role its pack decorates (" + string.Join(", ", Roles.Select(r => r.role)) + ")"
                    : $"{made} {(made == 1 ? "object" : "objects")} — " +
                      string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value.n} × {kv.Value.model} ({kv.Value.pack})"));
                if (main != null) plan.Lines[Kit.Decor] += $"; the scene's main pack: {main}";
            }

            // ── floor markings: an area zone per group (or flow stage), the main walkway's lines ──
            if (kits.Contains(Kit.Markings))
            {
                var bodies = tops.Select(e => (e, plan: ModelLayout.FootprintOf(e.gameObject))).Where(x => x.plan != null).ToList();
                var parents = bodies.Select(b => b.e.transform.parent).Distinct().ToList();
                bool byGroup = parents.Count >= 2 && parents.All(p => p != null);
                var areas = new List<(string label, List<SElement> members)>();
                if (byGroup)
                    foreach (var p in parents) areas.Add((p.name, bodies.Where(b => b.e.transform.parent == p).Select(b => b.e).ToList()));
                else
                {
                    var stages = layout.Items.Where(i => i.Kind == ItemKind.Element && i.Stage >= 0).GroupBy(i => i.Object).ToDictionary(g => g.Key, g => g.First().Stage);
                    foreach (var g in bodies.GroupBy(b => stages.TryGetValue(b.e.gameObject, out int s) ? s : 0).OrderBy(g => g.Key))
                    {
                        var names = g.Select(b => b.e.name).ToList();
                        areas.Add((names.Count <= 2 ? string.Join(", ", names) : $"{names[0]}, {names[1]} +{names.Count - 2}", g.Select(b => b.e).ToList()));
                    }
                }
                int zones = 0;
                for (int k = 0; k < areas.Count; k++)
                {
                    var (label, members) = areas[k];
                    if (!members.Any(m => InScope(m.gameObject))) continue;
                    Bounds? box = null;
                    foreach (var m in members) box = Union(box, BoxOf(ModelLayout.FootprintOf(m.gameObject).Value));
                    var b = box.Value;
                    var size = new Vector2(b.size.x + 2f * ZonePad, b.size.z + 2f * ZonePad);
                    var at = new Vector3(b.center.x, ground, b.center.z);
                    var color = ZoneColors[k % ZoneColors.Length];
                    var entry = new Entry
                    {
                        Kit = Kit.Markings, Key = "area", Name = $"Area {label}", What = "zone", At = at, Extra = $"{F3(size.x)}x{F3(size.y)}",
                        Plan = new Footprint(new Vector2(at.x, at.z), 0f, size * 0.5f, ground, ground),
                    };
                    entry.Anchors.AddRange(members.Select(m => m.gameObject));
                    entry.Make = () =>
                    {
                        var go = Created(new GameObject(entry.Name));
                        go.transform.position = at;
                        var z = go.AddComponent<UnityFloorZone>();
                        z.size = size;
                        z.color = color;
                        z.label = label;
                        z.Rebuild();
                        return go;
                    };
                    plan.Entries.Add(entry);
                    zones++;
                }
                // the walkway in front of the model (−Z, where the fronts face), past its teams
                int lines = 0;
                var tape = SimuLeanCommands.ModelAsset(TapeAsset);
                if (scope == null && tape != null)
                {
                    float front = float.MaxValue, x0 = float.MaxValue, x1 = float.MinValue;
                    void Take(Footprint f)
                    {
                        var (a0, a1) = f.Along(Vector2.right);
                        var (z0, _) = f.Along(Vector2.up);
                        front = Mathf.Min(front, z0); x0 = Mathf.Min(x0, a0); x1 = Mathf.Max(x1, a1);
                    }
                    foreach (var b in bodies) Take(b.plan.Value);
                    foreach (var t in layout.Of(ItemKind.Team).Where(t => !t.Carried && !IsGenerated(t.Object)))
                        foreach (var m in t.Members) Take(m.Plan);
                    if (front < float.MaxValue)
                    {
                        float length = x1 - x0 + 1f;
                        foreach (var (z, n) in new[] { (front - 0.5f, "front"), (front - 0.5f - Walkway, "far") })
                        {
                            plan.Entries.Add(TapeEntry(tape, "walkway:" + n, $"Walkway line {n}", new Vector3((x0 + x1) * 0.5f, ground, z), length));
                            lines++;
                        }
                    }
                }
                plan.Lines[Kit.Markings] = $"{zones} area {(zones == 1 ? "zone" : "zones")} ({(byGroup ? "one per group" : "one per flow stage")})" +
                                           (lines > 0 ? $", the walkway in front ({M(Walkway)} m between two lines)" : "");
            }

            // the model with what is placed for it
            var modelBox = extent.Value;
            foreach (var e in plan.Entries) if (e.Plan != null) modelBox.Encapsulate(BoxOf(e.Plan.Value));

            // ── cranes: columns under runways that have none ──
            if (kits.Contains(Kit.Cranes))
            {
                var userBrackets = InScene<UnitySteelColumn>(scene)
                    .Where(c => c.bracket && !IsGenerated(c.gameObject))
                    .Select(c => { var p = c.transform.position + c.transform.forward * UnitySteelColumn.BracketReach; return (new Vector2(p.x, p.z), c.transform.position.y + c.railHeight); })
                    .ToList();
                var said = new List<string>();
                int own = 0, hall = 0, made = 0;
                foreach (var crane in InScene<UnityOverheadCrane>(scene).Where(c => !IsGenerated(c.gameObject)))
                {
                    var team = crane.GetComponentInParent<UnityResourceTeam>();
                    // a team's crane by its place among the team's members (its preview is not saved), else the crane itself
                    int index = team != null ? team.GetComponentsInChildren<UnityOverheadCrane>(true).ToList().IndexOf(crane) : 0;
                    string who = team != null ? (team.GetComponentsInChildren<UnityOverheadCrane>(true).Length > 1 ? $"{team.name} {index + 1}" : team.name) : crane.name;
                    if (!crane.buildRunways) continue;
                    if (crane.buildColumns) { own++; continue; }
                    bool carried = new[] { 1, -1 }.All(sx =>
                    {
                        Vector3 a = crane.transform.TransformPoint(new Vector3(sx * crane.span * 0.5f, 0f, -crane.runwayLength * 0.5f));
                        Vector3 b = crane.transform.TransformPoint(new Vector3(sx * crane.span * 0.5f, 0f, crane.runwayLength * 0.5f));
                        return LayoutCheck.FloatingStretch(new Vector2(a.x, a.z), new Vector2(b.x, b.z), crane.transform.position.y + crane.railHeight, userBrackets) == null;
                    });
                    if (carried) { hall++; continue; }
                    var entry = CraneColumns(crane, who, team != null ? team.gameObject : crane.gameObject, index);
                    plan.Entries.Add(entry);
                    said.Add($"'{who}'");
                    made++;
                }
                var legs = layout.Of(ItemKind.Team).Where(t => t.Carried && !t.Members.Any(m => m.Object.GetComponentInChildren<UnityOverheadCrane>(true) != null))
                                 .Select(t => $"'{t.Name}'").ToList();
                var parts = new List<string>();
                if (made > 0) parts.Add($"columns made under the runways of {made} {(made == 1 ? "crane" : "cranes")} ({Named(said, full)})");
                if (own > 0) parts.Add($"{own} {(own == 1 ? "crane stands" : "cranes stand")} on {(own == 1 ? "its" : "their")} own columns");
                if (hall > 0) parts.Add($"{hall} on the building's columns");
                if (legs.Count > 0) parts.Add($"{legs.Count} {(legs.Count == 1 ? "team" : "teams")} on {(legs.Count == 1 ? "its" : "their")} own legs ({Named(legs, full)})");
                plan.Lines[Kit.Cranes] = parts.Count == 0 ? "no crane in the model" : string.Join("; ", parts);
                foreach (var e in plan.Entries.Where(x => x.Kit == Kit.Cranes)) modelBox.Encapsulate(BoxOf(e.Plan.Value));
            }

            // ── the hall round it, by the building kit ──
            Bounds? hallBox = null;
            if (kits.Contains(Kit.Building))
            {
                var ownWalls = InScene<UnityModularWall>(scene).Where(w => !IsGenerated(w.gameObject)).ToList();
                if (ownWalls.Count > 0)
                    plan.Lines[Kit.Building] = $"none made: the scene has a building of its own ({ownWalls.Count} {(ownWalls.Count == 1 ? "wall" : "walls")})";
                else
                {
                    var entry = HallEntry(modelBox, Mathf.Max(margin, MinWallClearance), height, ground, tops, full, out string line, out hallBox, roofBeams, hallPlan);
                    plan.Entries.Add(entry);
                    plan.Lines[Kit.Building] = line;
                }
            }

            // ── the floor: under the hall made now, else under the model, any building standing and the dressing kept ──
            if (kits.Contains(Kit.Floor))
            {
                var area = hallBox ?? modelBox;
                if (hallBox == null)
                {
                    if (layout.Building != null) area.Encapsulate(layout.Building.Value);
                    var root = RootOf(scene);
                    if (root != null)
                        foreach (var m in root.GetComponentsInChildren<SimuLeanDressing>(true))
                            if (IsObjectMark(m) && !kits.Contains(KitOf(m)) && RenderBounds(m.gameObject) is Bounds b) area.Encapsulate(b);
                }
                var fp = new FloorPlan { Floor = floors.Count > 0 ? FloorUnder(floors, area.center, extent.Value.min.y) : null };
                float cell = fp.Floor != null ? Mathf.Max(1f, fp.Floor.gridCell) : 5f;
                fp.Size = SceneFloor.Rounded(new Vector2(area.size.x + 2f * margin, area.size.z + 2f * margin), cell);
                fp.Center = new Vector2((float)Math.Round(area.center.x, 2), (float)Math.Round(area.center.z, 2));
                string round = hallBox != null || layout.Building != null ? "hall" : "model";
                if (fp.Floor != null)
                {
                    (fp.OldSize, fp.OldCenter) = SceneFloor.Extent(fp.Floor);
                    fp.Changes = (fp.OldSize - fp.Size).magnitude > 0.01f || (fp.OldCenter - fp.Center).magnitude > 0.01f;
                    fp.Line = $"{M(fp.Size.x)} × {M(fp.Size.y)} m centred at {At(fp.Center)}, {M(margin)} m round the {round}" +
                              (fp.Changes ? $" (was {M(fp.OldSize.x)} × {M(fp.OldSize.y)} m)" : " (as it was)");
                }
                else if (!laysFloor)
                {
                    fp = null;
                    plan.Lines[Kit.Floor] = "left as it is: the scene's ground is not a SimuLean floor";
                }
                else
                {
                    fp.Create = fp.Changes = true;
                    fp.Line = $"{M(fp.Size.x)} × {M(fp.Size.y)} m centred at {At(fp.Center)}, {M(margin)} m round the {round} (laid: the scene had none)";
                }
                if (fp != null) { plan.Floor = fp; plan.Lines[Kit.Floor] = fp.Line; }
            }

            // ── a sun ──
            if (kits.Contains(Kit.Lighting))
            {
                var sun = InScene<Light>(scene).FirstOrDefault(l => l.type == LightType.Directional && l.enabled && !IsGenerated(l.gameObject));
                if (sun != null) plan.Lines[Kit.Lighting] = $"none made: the scene has its own sun ('{sun.name}')";
                else
                {
                    var entry = new Entry { Kit = Kit.Lighting, Key = "sun", Name = "Sun", What = "directional light", At = Vector3.zero, Yaw = -30f, Extra = "50" };
                    entry.Make = () =>
                    {
                        var go = Created(new GameObject(entry.Name));
                        go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                        var l = go.AddComponent<Light>();
                        l.type = LightType.Directional;
                        l.color = new Color(1f, 0.96f, 0.90f);
                        l.intensity = 1.2f;
                        l.shadows = LightShadows.Soft;
                        return go;
                    };
                    plan.Entries.Add(entry);
                    plan.Lines[Kit.Lighting] = "a sun (a soft directional light from the south-west, 50° high)";
                }
            }

            UniqueNames(plan, scene);
            return plan;
        }

        private static Kit KitOf(SimuLeanDressing m)
            => Enum.GetValues(typeof(Kit)).Cast<Kit>().FirstOrDefault(k => Name(k) == m.kit);

        // every object made gets a name no other object of the dressing, nor any object of the scene, carries (" 2", " 3"…
        // in plan order): an agent names them in its commands
        private static void UniqueNames(Plan plan, Scene scene)
        {
            var taken = new HashSet<string>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (!IsGenerated(t.gameObject) && (t.hideFlags & HideFlags.DontSave) == 0) taken.Add(t.name);
            foreach (var e in plan.Entries)
            {
                string name = e.Name;
                for (int n = 2; taken.Contains(name); n++) name = $"{e.Name} ({n})";
                e.Name = name;
                taken.Add(name);
            }
        }

        // a floor tape stretched along X over `length` m, its middle at `at`
        private static Entry TapeEntry(GameObject tape, string key, string name, Vector3 at, float length)
        {
            var lb = ModularKit.LocalBounds(tape);
            var ra = tape.transform.localRotation;
            // the root axis the tape runs along (the longer one on the floor), turned onto the world's X
            var sizeV = ra * Vector3.Scale(tape.transform.localScale, lb.size);
            bool alongZ = Mathf.Abs(sizeV.z) > Mathf.Abs(sizeV.x);
            float yaw = alongZ ? 90f : 0f;
            var scale = tape.transform.localScale;
            float native = Mathf.Max(0.01f, Mathf.Abs(alongZ ? sizeV.z : sizeV.x));
            for (int i = 0; i < 3; i++)
            {
                var axis = ra * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward);
                if (Mathf.Abs(alongZ ? axis.z : axis.x) > 0.9f) scale[i] *= length / native;
            }
            var plan0 = AssetPlan(tape, Vector3.zero, yaw, scale);
            var pivot = new Vector3(at.x - plan0.Center.x, at.y - plan0.MinY + 0.001f, at.z - plan0.Center.y);
            var entry = new Entry
            {
                Kit = Kit.Markings, Key = key, Name = name, What = tape.name, At = pivot, Yaw = yaw, Extra = F3(length),
                Plan = AssetPlan(tape, pivot, yaw, scale),
            };
            entry.Make = () => Instance(tape, entry.Name, pivot, yaw, scale);
            return entry;
        }

        // the building kit's columns under an overhead crane's runways: its own layout (UnityOverheadCrane.BuildColumns),
        // each a UnitySteelColumn with its bracket under the rail
        private static Entry CraneColumns(UnityOverheadCrane crane, string who, GameObject anchor, int index)
        {
            float usable = Mathf.Max(0f, crane.runwayLength - 1f);
            int bays = Mathf.Max(1, Mathf.CeilToInt(usable / UnityOverheadCrane.MaxColumnSpacing - 1e-3f));
            var t = crane.transform;
            float rail = crane.railHeight, height = rail + UnityOverheadCrane.ColumnAboveRail;
            var places = new List<(Vector3 at, float yaw)>();
            foreach (int sx in new[] { 1, -1 })
                for (int i = 0; i <= bays; i++)
                {
                    var local = new Vector3(sx * (crane.span * 0.5f + UnitySteelColumn.BracketReach), 0f, -usable * 0.5f + usable * i / bays);
                    places.Add((t.TransformPoint(local), t.eulerAngles.y + (sx > 0 ? -90f : 90f)));
                }
            Bounds box = new Bounds(places[0].at, Vector3.zero);
            foreach (var p in places) box.Encapsulate(p.at + Vector3.up * height);
            var entry = new Entry
            {
                Kit = Kit.Cranes, Key = $"crane:{index}", Name = $"{who} runway columns", What = "steel columns", At = t.position, Yaw = t.eulerAngles.y,
                Extra = $"{places.Count}|{F3(crane.span)}|{F3(crane.runwayLength)}|{F3(rail)}",
                Plan = new Footprint(new Vector2(box.center.x, box.center.z), 0f, new Vector2(box.extents.x, box.extents.z), box.min.y, box.max.y),
            };
            entry.Anchors.Add(anchor);
            entry.Columns.AddRange(places.Select(p => p.at));
            entry.Make = () =>
            {
                var group = Created(new GameObject(entry.Name));
                group.transform.position = t.position;
                int k = 0;
                foreach (var (at, yaw) in places)
                {
                    var go = new GameObject($"Column_{k++}");
                    go.transform.SetParent(group.transform, false);
                    go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
                    var c = go.AddComponent<UnitySteelColumn>();
                    c.height = height;
                    c.railHeight = rail;
                    c.bracket = true;
                    c.guard = false;
                    c.Rebuild();
                }
                return group;
            };
            return entry;
        }

        /// <summary>A hall given instead of fitted to the model (<c>hall=</c>, <c>origin=</c>, <c>doors=</c>): its inside size
        /// along X and Z (null = fitted round the model), its south-west inside corner (null = centred on the model) and its
        /// doors (null = one at each source and exit; empty = none) — each on a wall at a world coordinate along it (Z on
        /// the west / east walls, X on the south / north ones), the door's centre, sectional (4 m) or personnel (2 m).</summary>
        internal sealed class HallPlan
        {
            public Vector2? Size, Origin;
            public List<(IndustrialHall.Wall wall, float at, bool sectional)> Doors;
        }

        /// <summary>The <see cref="HallPlan"/> of the arguments (null when none is given).</summary>
        internal static HallPlan ParseHall(string hall, string origin, string doors)
        {
            bool h = SimuLeanCommands.IsGiven(hall), o = SimuLeanCommands.IsGiven(origin), d = SimuLeanCommands.IsGiven(doors);
            if (!h && !o && !d) return null;
            if (o && !h) throw new ArgumentException("origin= places a hall of a given size: give hall='X,Z' (its inside size in metres) too.");
            Vector2 Pair(string text, string arg, string form)
            {
                var parts = text.Split(new[] { ',', ';', 'x', '×' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
                float a = float.NaN, b = float.NaN;
                if (parts.Count != 2 || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a)
                    || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) || float.IsNaN(a) || float.IsNaN(b))
                    throw new ArgumentException($"{arg}: '{text}' — {form}.");
                return new Vector2(a, b);
            }
            var plan = new HallPlan();
            if (h)
            {
                var s = Pair(hall, "hall", "the hall's inside size 'X,Z' in metres, e.g. '40,30'");
                if (s.x < LayoutCheck.MinBuilding || s.y < LayoutCheck.MinBuilding || s.x > 400f || s.y > 400f)
                    throw new ArgumentException($"hall: '{hall}' — each side from {LayoutCheck.MinBuilding} to 400 m (rounded up to the kit's {UnityModularWall.Cell} m cells).");
                plan.Size = s;
            }
            if (o) plan.Origin = Pair(origin, "origin", "the hall's south-west inside corner 'x,z' (world, metres)");
            if (d)
            {
                plan.Doors = new List<(IndustrialHall.Wall, float, bool)>();
                if (!string.Equals(doors.Trim(), "none", StringComparison.OrdinalIgnoreCase))
                    foreach (string raw in doors.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                    {
                        var f = raw.Split(':').Select(x => x.Trim()).ToList();
                        if (f.Count < 2 || f.Count > 3 || !Enum.TryParse(f[0], true, out IndustrialHall.Wall wall) || !Enum.IsDefined(typeof(IndustrialHall.Wall), wall)
                            || !float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float at))
                            throw new ArgumentException($"doors: '{raw}' — 'wall:position[:type]', wall south, east, north or west, position the door's " +
                                                        "centre along it (world X on south / north, Z on east / west), type sectional (4 m, default) or personnel (2 m); " +
                                                        "';' between doors, none = no door. Doors snap to the wall's 2 m cells and keep a cell apart: " +
                                                        "sectional doors 6 m apart at the closest.");
                        string type = f.Count == 3 ? f[2].ToLowerInvariant() : "sectional";
                        if (type != "sectional" && type != "personnel" && type != "dock")
                            throw new ArgumentException($"doors: '{raw}' — type sectional (or dock: a 4 m sectional door) or personnel.");
                        plan.Doors.Add((wall, at, type != "personnel"));
                    }
            }
            return plan;
        }

        // the cell a door centred at world `at` along `wall` starts at (from the wall's start, counter-clockwise)
        private static int DoorCell(IndustrialHall.Spec spec, Vector3 centre, IndustrialHall.Wall wall, float at, bool sectional)
        {
            float along = wall == IndustrialHall.Wall.South ? at - (centre.x - spec.Width / 2f)
                        : wall == IndustrialHall.Wall.North ? (centre.x + spec.Width / 2f) - at
                        : wall == IndustrialHall.Wall.East ? at - (centre.z - spec.Depth / 2f)
                        : (centre.z + spec.Depth / 2f) - at;
            float half = (sectional ? 2 : 1) * UnityModularWall.Cell / 2f;
            return Mathf.RoundToInt((along - half) / UnityModularWall.Cell);
        }

        // the hall round `box` (`clear` m to its walls) — or of the size, place and doors given — with doors where the sources
        // and the exits are, clear of the columns
        private static Entry HallEntry(Bounds box, float clear, float? height, float ground, List<SElement> tops, bool full,
                                       out string line, out Bounds? hallBox, bool roofBeams = true, HallPlan given = null)
        {
            var spec = new IndustrialHall.Spec
            {
                RoofBeams = roofBeams,
                Width = Mathf.Ceil((given?.Size?.x ?? box.size.x + 2f * clear) / UnityModularWall.Cell - 1e-3f) * UnityModularWall.Cell,
                Depth = Mathf.Ceil((given?.Size?.y ?? box.size.z + 2f * clear) / UnityModularWall.Cell - 1e-3f) * UnityModularWall.Cell,
            };
            spec.Rows = IndustrialHall.RowsFor(height ?? Mathf.Max(8.18f, box.max.y - ground + 1.5f));
            var centre = given?.Origin is Vector2 corner
                ? new Vector3((float)Math.Round(corner.x + spec.Width / 2f, 2), ground, (float)Math.Round(corner.y + spec.Depth / 2f, 2))
                : new Vector3((float)Math.Round(box.center.x, 2), ground, (float)Math.Round(box.center.z, 2));
            var taken = new Dictionary<IndustrialHall.Wall, HashSet<int>>();
            var doors = new List<string>();
            var noDoor = new List<string>();
            // the doors given: each where it was asked, on the kit's cells, or the dressing is refused with why
            foreach (var (wall, at, sectional) in given?.Doors ?? new List<(IndustrialHall.Wall, float, bool)>())
            {
                string said = $"{wall.ToString().ToLowerInvariant()}:{M(at)}";
                int n = spec.Cells(wall), width = sectional ? 2 : 1;
                int cell = DoorCell(spec, centre, wall, at, sectional);
                if (cell < 1 || cell + width > n - 1)
                    throw new ArgumentException($"doors: '{said}' is not on the {wall.ToString().ToLowerInvariant()} wall clear of its corners " +
                                                $"(the wall runs {WallSpan(spec, centre, wall)}; a door needs a 2 m cell to each corner).");
                if (!taken.TryGetValue(wall, out var cells)) taken[wall] = cells = new HashSet<int>();
                if (Enumerable.Range(cell - 1, width + 2).Any(cells.Contains))
                    throw new ArgumentException($"doors: '{said}' meets another door of that wall. The kit's walls are {UnityModularWall.Cell} m " +
                                                $"cells: a sectional door takes two ({2 * UnityModularWall.Cell} m), a personnel door one, and doors keep a " +
                                                $"cell apart, so sectional doors are {3 * UnityModularWall.Cell} m apart at the closest (centre to centre; a " +
                                                $"personnel door beside a sectional one {2.5f * UnityModularWall.Cell} m); positions snap to the cells.");
                if (!IndustrialHall.DoorClear(spec, wall, cell, sectional) && !IndustrialHall.MakeRoom(spec, wall, cell, sectional))
                    throw new ArgumentException($"doors: '{said}' — a corner column of the hall stands there and cannot move: shift the door or resize the hall.");
                for (int k = 0; k < width; k++) cells.Add(cell + k);
                spec.Doors.Add(new IndustrialHall.Door { Wall = wall, Cell = cell, Sectional = sectional });
                doors.Add($"{said} ({(sectional ? "sectional" : "personnel")})");
            }
            // else a sectional door in the wall nearest each source and exit, on its 2 m cells, clear of the corners, the
            // columns and the other doors
            foreach (var e in given?.Doors != null ? new List<SElement>() : tops)
            {
                string module = ModuleOf(e);
                if (module != SimuLeanModules.Sources && module != SimuLeanModules.Sinks) continue;
                var f = ModelLayout.FootprintOf(e.gameObject);
                var p = f?.Center ?? new Vector2(e.transform.position.x, e.transform.position.z);
                var q = new Vector3(p.x - centre.x, 0f, p.y - centre.z);
                IndustrialHall.Wall best = IndustrialHall.Wall.South;
                float bestD = float.MaxValue, along = 0f;
                foreach (IndustrialHall.Wall w in Enum.GetValues(typeof(IndustrialHall.Wall)))
                {
                    var (start, dir, _) = IndustrialHall.Line(spec, w);
                    var rel = q - start;
                    float d = Mathf.Abs(rel.x * dir.z - rel.z * dir.x);
                    if (d < bestD) { bestD = d; best = w; along = Vector3.Dot(rel, dir); }
                }
                int n = spec.Cells(best);
                if (!taken.TryGetValue(best, out var cells)) taken[best] = cells = new HashSet<int>();
                int want = Mathf.Clamp(Mathf.RoundToInt(along / UnityModularWall.Cell - 1f), 1, Mathf.Max(1, n - 3));
                int cell = -1;
                for (int k = 0; k < n && cell < 0; k++)
                    foreach (int c in new[] { want + k, want - k })
                        if (c >= 1 && c <= n - 3 && !cells.Contains(c) && !cells.Contains(c + 1) && !cells.Contains(c - 1) && !cells.Contains(c + 2)
                            && (IndustrialHall.DoorClear(spec, best, c, true) || IndustrialHall.MakeRoom(spec, best, c, true)))
                        { cell = c; break; }
                if (cell < 0) { noDoor.Add($"'{e.name}'"); continue; }
                cells.Add(cell);
                cells.Add(cell + 1);
                spec.Doors.Add(new IndustrialHall.Door { Wall = best, Cell = cell, Sectional = true });
                doors.Add($"'{e.name}' ({best.ToString().ToLowerInvariant()} wall)");
            }
            var (frames, gables) = IndustrialHall.ColumnLines(spec);
            spec.Frames = frames;   // as the doors left them: the hall is built with these
            spec.Gables = gables;
            int columns = 2 * frames.Length + 2 * gables.Length;
            line = $"a hall of {M(spec.Width)} × {M(spec.Depth)} × {M(spec.WallHeight)} m" +
                   (given?.Size != null || given?.Origin != null ? $" (as given: from {M(centre.x - spec.Width / 2f)}, {M(centre.z - spec.Depth / 2f)} " +
                                                                  $"to {M(centre.x + spec.Width / 2f)}, {M(centre.z + spec.Depth / 2f)})" : "") +
                   $", {spec.Doors.Count} {(spec.Doors.Count == 1 ? "door" : "doors")}" +
                   (doors.Count > 0 ? $" ({Named(doors, full)})" : "") +
                   (noDoor.Count > 0 ? $", no room for a door for {Named(noDoor, full)}" : "") +
                   $", {columns} columns along the walls, {(spec.RoofBeams ? $"{frames.Length} roof beams" : "no roof beams")} (a {M(spec.Depth)} m span, no column inside)";
            var hb = new Bounds(centre + Vector3.up * spec.WallHeight * 0.5f, new Vector3(spec.Width + 0.6f, spec.WallHeight, spec.Depth + 0.6f));
            hallBox = hb;
            var entry = new Entry
            {
                Kit = Kit.Building, Key = "hall", Name = "Hall", What = "industrial hall", At = centre,
                Extra = $"{F3(spec.Width)}x{F3(spec.Depth)}x{spec.Rows}|" + string.Join(";", spec.Doors.Select(d => $"{d.Wall}{d.Cell}")) +
                        "|" + string.Join(",", frames.Select(F3)) + "|" + string.Join(",", gables.Select(F3)) +
                        (spec.RoofBeams ? "" : "|no beams"),   // part of the plan: switching the beams rebuilds the hall
                Plan = new Footprint(new Vector2(centre.x, centre.z), 0f, new Vector2(hb.extents.x, hb.extents.z), ground, ground + spec.WallHeight),
            };
            float zs = spec.Depth / 2f - IndustrialHall.ColumnInset, xg = spec.Width / 2f - IndustrialHall.ColumnInset;
            foreach (var x in frames) { entry.Columns.Add(centre + new Vector3(x, 0f, -zs)); entry.Columns.Add(centre + new Vector3(x, 0f, zs)); }
            foreach (var z in gables) { entry.Columns.Add(centre + new Vector3(-xg, 0f, z)); entry.Columns.Add(centre + new Vector3(xg, 0f, z)); }
            entry.Make = () =>
            {
                var root = Created(new GameObject(entry.Name));
                root.transform.position = centre;
                IndustrialHall.Build(root, spec);
                return root;
            };
            return entry;
        }

        // where a wall runs, in world coordinates along it
        private static string WallSpan(IndustrialHall.Spec spec, Vector3 centre, IndustrialHall.Wall wall)
            => wall == IndustrialHall.Wall.South || wall == IndustrialHall.Wall.North
                ? $"x {M(centre.x - spec.Width / 2f)} to {M(centre.x + spec.Width / 2f)}"
                : $"z {M(centre.z - spec.Depth / 2f)} to {M(centre.z + spec.Depth / 2f)}";

        // ── the command ──────────────────────────────────────────────────────

        internal static HashSet<Kit> ParseKits(string kits, bool part)
        {
            string text = (kits ?? "").Trim().ToLowerInvariant();
            if (text.Length == 0) return new HashSet<Kit>(part ? PartKits : DefaultKits);
            var set = new HashSet<Kit>();
            foreach (var raw in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "all") { foreach (Kit k in Enum.GetValues(typeof(Kit))) set.Add(k); continue; }
                if (raw == "default") { set.UnionWith(DefaultKits); continue; }
                var found = Enum.GetValues(typeof(Kit)).Cast<Kit>().Where(k => Name(k) == raw).ToList();
                if (found.Count == 0)
                    throw new ArgumentException($"kits: '{raw}' is not a kit — floor, building, cranes, markings, decor, lighting (all; default: " +
                                                $"{string.Join(",", DefaultKits.Select(Name))}).");
                set.Add(found[0]);
            }
            return set;
        }

        private static bool SameAnchors(List<GameObject> a, List<GameObject> b)
            => a.Count == b.Count && a.Zip(b, (x, y) => x == y).All(s => s);

        /// <summary>
        /// Dresses the active scene (or clears its dressing) and answers what each kit makes, the counts, the problems left and
        /// the notes; <paramref name="preview"/>: the same answer, the scene untouched.
        /// </summary>
        internal static Dictionary<string, object> Dress(string kitsText, string marginText, string heightText, string objects, bool clear,
                                                       bool preview, bool full, bool roofBeams = true, HallPlan hallPlan = null)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("action=dress dresses the scene as edited: in Play the run's items and member views stand in it. " +
                                                    "Stop Play and ask again.");
            var scope = string.IsNullOrWhiteSpace(objects) ? null
                      : SimuLeanCommands.NameList(objects).Select(SimuLeanCommands.FindObject).ToList();
            var kits = ParseKits(kitsText, scope != null);
            if (scope != null && kits.Any(k => !PartKits.Contains(k)) && !clear)
                throw new ArgumentException($"objects= dresses a part with the kits placed for its elements ({string.Join(", ", PartKits.Select(Name))}); " +
                                            $"{string.Join(", ", kits.Where(k => !PartKits.Contains(k)).Select(Name))} dress the whole model: leave objects= out for them.");
            bool marginGiven = SimuLeanCommands.IsGiven(marginText), heightGiven = SimuLeanCommands.IsGiven(heightText);
            float margin = marginGiven ? LayoutArrange.Number(marginText, "margin") : DefaultMargin;
            if (margin < 0f) throw new ArgumentException($"margin: {marginText} — metres round the model, 0 or more.");
            if (marginGiven && !kits.Contains(Kit.Floor) && !kits.Contains(Kit.Building))
                throw new ArgumentException("margin= is the room the floor and the hall leave round the model: give kits=floor or kits=building too.");
            float? height = null;
            if (heightGiven)
            {
                if (!kits.Contains(Kit.Building)) throw new ArgumentException("height= is the hall's (its walls, m): give kits=building too.");
                float h = LayoutArrange.Number(heightText, "height");
                if (h < 4f || h > 25f) throw new ArgumentException($"height: {heightText} — the hall's walls, from 4 to 25 m.");
                height = h;
            }
            if (clear && (marginGiven || heightGiven)) throw new ArgumentException("clear=true removes the dressing: margin= and height= make one.");
            if (hallPlan != null && (clear || !kits.Contains(Kit.Building)))
                throw new ArgumentException("hall= / origin= / doors= shape the building kit's hall: give kits=building too (not with clear=true).");

            var scene = SceneManager.GetActiveScene();
            var root = RootOf(scene);
            bool InScope(SimuLeanDressing m) => scope == null || m.anchors.Any(a => a != null && scope.Any(s => a == s.gameObject || a.transform.IsChildOf(s.transform)));
            List<SimuLeanDressing> Existing(Kit k)
            {
                if (root == null) return new List<SimuLeanDressing>();
                var group = KitGroup(root, k);
                if (group == null) return new List<SimuLeanDressing>();
                return group.transform.Cast<Transform>().Select(t => t.GetComponent<SimuLeanDressing>())
                            .Where(m => IsObjectMark(m) && m.kit == Name(k)).ToList();
            }

            var answer = new Dictionary<string, object>();
            var notes = new List<string>();

            if (clear)
            {
                var remove = kits.SelectMany(k => Existing(k).Where(InScope).Select(m => (k, m))).ToList();
                bool floorBack = kits.Contains(Kit.Floor) && scope == null && root != null && root.floors.Count > 0;
                var rows = remove.Select(r => $"{r.m.name} ({Name(r.k)})").ToList();
                string what = $"{remove.Count} {(remove.Count == 1 ? "object" : "objects")}" +
                              (remove.Count > 0 ? " (" + string.Join(", ", remove.GroupBy(r => r.k).Select(g => $"{Name(g.Key)} {g.Count()}")) + ")" : "") +
                              (floorBack ? $"; {root.floors.Count} {(root.floors.Count == 1 ? "floor" : "floors")} put back as {(root.floors.Count == 1 ? "it was" : "they were")}" : "");
                if (!preview && (remove.Count > 0 || floorBack))
                {
                    Undo.IncrementCurrentGroup();
                    int group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Clear dressing");
                    foreach (var (_, m) in remove) Remove(m, notes);
                    if (floorBack) RestoreFloors(root);
                    foreach (Kit k in Enum.GetValues(typeof(Kit)))
                    {
                        var g = KitGroup(root, k);
                        if (g != null && g.transform.childCount == 0) Undo.DestroyObjectImmediate(g);
                    }
                    if (root.transform.childCount == 0 && root.floors.Count == 0) Undo.DestroyObjectImmediate(root.gameObject);
                    Undo.CollapseUndoOperations(group);
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                answer["cleared"] = (preview ? "Preview, nothing changed: would remove " : "Removed ") + what +
                                    (remove.Count == 0 && !floorBack ? " — the scene has no dressing of those kits" : "") +
                                    "; objects placed by hand are never removed.";
                if (full && rows.Count > 0) answer["objects"] = rows;
                if (notes.Count > 0) answer["notes"] = notes;
                return answer;
            }

            var plan = MakePlan(scene, kits, margin, height, scope, full, roofBeams, hallPlan);
            notes.AddRange(plan.Notes);

            // what is already as planned stays (matched by its place in the plan: kit, key and anchors — not by name), the
            // rest of the kits' objects (of the part) goes, the missing is made
            var keep = new List<SimuLeanDressing>();
            var drop = new List<SimuLeanDressing>();
            var make = new List<Entry>();
            foreach (var k in kits)
            {
                var wanted = plan.Entries.Where(e => e.Kit == k).ToList();
                var matched = new HashSet<Entry>();
                foreach (var m in Existing(k).Where(InScope))
                {
                    var e = wanted.FirstOrDefault(w => !matched.Contains(w) && w.Key == m.key && SameAnchors(w.Anchors, m.anchors));
                    // the same plan, and still where it was made (an object moved by hand is made again)
                    if (e != null && e.Signature == m.signature && m.name == e.Name && (m.transform.position - e.At).magnitude < 0.005f)
                    {
                        matched.Add(e);
                        keep.Add(m);
                    }
                    else drop.Add(m);
                }
                make.AddRange(wanted.Where(e => !matched.Contains(e)));
            }
            var fp = plan.Floor;
            bool floorChanges = fp != null && fp.Changes;
            int changes = make.Count + drop.Count + (floorChanges ? 1 : 0);

            if (!preview && changes > 0)
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Dress scene");
                try
                {
                    if (root == null)
                    {
                        var go = Created(new GameObject(SimuLeanDressing.RootName));
                        SceneManager.MoveGameObjectToScene(go, scene);
                        root = go.AddComponent<SimuLeanDressing>();
                    }
                    foreach (var m in drop) Remove(m, notes);
                    foreach (var e in make)
                    {
                        var g = KitGroup(root, e.Kit) ?? NewKitGroup(root, e.Kit);
                        var go = e.Make();
                        go.transform.SetParent(g.transform, true);
                        var mark = go.AddComponent<SimuLeanDressing>();
                        mark.kit = Name(e.Kit);
                        mark.key = e.Key;
                        mark.anchors = new List<GameObject>(e.Anchors);
                        mark.signature = e.Signature;
                        mark.parts = OwnParts(go);
                    }
                    if (floorChanges) ApplyFloor(root, fp, scene);
                    foreach (var k in kits)   // a kit with nothing left to show
                    {
                        var g = KitGroup(root, k);
                        if (g != null && g.transform.childCount == 0) Undo.DestroyObjectImmediate(g);
                    }
                }
                catch
                {
                    TeamMemberPreviews.Revert(group);
                    throw;
                }
                Undo.CollapseUndoOperations(group);
                EditorSceneManager.MarkSceneDirty(scene);
            }

            // the answer: one line, a line per kit, the problems the dressing leaves
            int made = make.Count, removed = drop.Count, kept = keep.Count;
            string kitNames = string.Join(", ", Enum.GetValues(typeof(Kit)).Cast<Kit>().Where(kits.Contains).Select(Name));
            var problems = preview ? PlannedProblems(plan) : LeftProblems(scene, kits);
            string head = changes == 0
                ? $"Dressed already: {kitNames} as planned — nothing changed ({kept} {(kept == 1 ? "object" : "objects")} kept)"
                : (preview ? "Preview, nothing changed: would make " : "Dressed: made ") +
                  $"{made}, {(preview ? "remove" : "removed")} {removed}, {(preview ? "keep" : "kept")} {kept} " +
                  $"({kitNames}{(floorChanges ? (fp.Create ? "; the floor laid" : "; the floor fitted") : "")})";
            answer["dressed"] = head + $"; {(problems.Count == 0 ? "no problems" : $"{problems.Count} {(problems.Count == 1 ? "problem" : "problems")}")} left.";
            answer["kits"] = Enum.GetValues(typeof(Kit)).Cast<Kit>().Where(k => plan.Lines.ContainsKey(k)).ToDictionary(Name, k => (object)plan.Lines[k]);
            if (problems.Count > 0) answer["problems"] = LayoutArrange.Capped(problems, LayoutArrange.MaxProblems, "simulean_model section=layout problems=only");
            if (preview && problems.Count == 0 && (kits.Contains(Kit.Decor) || kits.Contains(Kit.Building) || kits.Contains(Kit.Cranes)))
                notes.Add("The preview checks the planned decoration and columns against the model's footprints; the whole layout is checked when it is made.");
            if (notes.Count > 0) answer["notes"] = LayoutArrange.Capped(notes, LayoutArrange.MaxRows, "detail=full");
            if (full)
                answer["objects"] = plan.Entries.Select(e =>
                {
                    var c = e.Plan?.Center ?? new Vector2(e.At.x, e.At.z);   // where it stands (a tape's middle, not its pivot)
                    return $"{e.Name} ({Name(e.Kit)}{(e.Role != null ? ", " + e.Role : "")}): {M(c.x)}, {M(c.y)}" +
                           (e.Kit == Kit.Decor || e.What == "FloorTape_1m" ? $" — {e.What}" : "");
                }).ToList();
            return answer;
        }

        // the transforms an object was made of: all but the unsaved visuals and the kit components' own pieces (rebuilt
        // with them)
        private static List<Transform> OwnParts(GameObject go)
        {
            var list = new List<Transform>();
            void Walk(Transform t)
            {
                if ((t.hideFlags & HideFlags.DontSave) != 0) return;
                list.Add(t);
                if (t.name == ModularKit.GeneratedName && t.parent != null && t.parent.GetComponent<ModularAssetBehaviour>() != null) return;
                foreach (Transform c in t) Walk(c);
            }
            Walk(go.transform);
            // the kit pieces' containers are owned through their component (IsOwned), not listed
            list.RemoveAll(t => t.name == ModularKit.GeneratedName && t.parent != null && t.parent.GetComponent<ModularAssetBehaviour>() != null);
            return list;
        }

        private static GameObject KitGroup(SimuLeanDressing root, Kit kit)
        {
            foreach (Transform t in root.transform)
            {
                var m = t.GetComponent<SimuLeanDressing>();
                if (m != null && m.kit == Name(kit) && m.key == GroupKey) return t.gameObject;
            }
            return null;
        }

        private static GameObject NewKitGroup(SimuLeanDressing root, Kit kit)
        {
            var g = Created(new GameObject(GroupName(kit)));
            g.transform.SetParent(root.transform, false);
            var m = g.AddComponent<SimuLeanDressing>();
            m.kit = Name(kit);
            m.key = GroupKey;
            return g;
        }

        private static void ApplyFloor(SimuLeanDressing root, FloorPlan fp, Scene scene)
        {
            Undo.RecordObject(root, "Dress scene");
            if (fp.Create)
            {
                var floor = SceneFloor.Create(scene, fp.Size, new Vector3(fp.Center.x, 0f, fp.Center.y));
                root.floors.Add(new SimuLeanDressing.FloorRecord { floor = floor, created = true });
                return;
            }
            // one record per floor: its size before the dressing first fitted it
            if (!root.floors.Any(r => r.floor == fp.Floor))
                root.floors.Add(new SimuLeanDressing.FloorRecord
                {
                    floor = fp.Floor, position = fp.Floor.transform.position, scale = fp.Floor.transform.localScale,
                });
            Undo.RecordObject(fp.Floor.transform, "Dress scene");
            SceneFloor.Resize(fp.Floor, fp.Size, fp.Center);
        }

        private static void RestoreFloors(SimuLeanDressing root)
        {
            Undo.RecordObject(root, "Clear dressing");
            foreach (var r in root.floors)
            {
                if (r.floor == null) continue;
                if (r.created) Undo.DestroyObjectImmediate(r.floor.gameObject);
                else
                {
                    Undo.RecordObject(r.floor.transform, "Clear dressing");
                    r.floor.transform.position = r.position;
                    r.floor.transform.localScale = r.scale;
                }
            }
            root.floors.Clear();
        }

        // the bodies that stand on the floor as the model (elements, the members of teams that are not cranes) and the
        // decoration placed by hand: what a piece of the dressing must not stand in
        private static List<(string name, Bounds box, Footprint plan)> ModelBodies(LayoutCheck.Layout layout, bool handDecor, bool model = true)
        {
            var list = new List<(string, Bounds, Footprint)>();
            foreach (var i in layout.Items)
            {
                if (IsGenerated(i.Object)) continue;
                if (model && i.Kind == ItemKind.Element && i.AsBody is LayoutCheck.Body b) list.Add((i.Name, b.Box, b.Plan));
                else if (model && i.Kind == ItemKind.Team && !i.Carried) foreach (var m in i.Members) list.Add((i.Name, m.Box, m.Plan));
                else if (handDecor && i.Kind == ItemKind.Decor && !i.Carried && i.Box != null && i.Plan != null) list.Add((i.Name, i.Box.Value, i.Plan.Value));
            }
            return list;
        }

        private static bool StandsIn(Footprint p, float y0, float y1, (string name, Bounds box, Footprint plan) body, out (float depth, float first, float second) o)
        {
            o = default;
            if (Mathf.Min(y1, body.box.max.y) - Mathf.Max(y0, body.box.min.y) <= LayoutCheck.Touch) return false;
            o = LayoutCheck.PlanOverlap(p, body.plan);
            return o.depth > LayoutCheck.Touch;
        }

        // the problems the dressing leaves: those about what it made, objects outside its hall or off the fitted floor, the
        // runways — and the building pieces it made (walls, columns) standing in the model, in a prop placed by hand or off
        // the floor
        private static List<string> LeftProblems(Scene scene, HashSet<Kit> kits)
        {
            var marked = Marked(scene);
            var layout = LayoutCheck.Of(scene: scene);
            bool hall = marked.Any(g => g.GetComponentInChildren<UnityModularWall>(true) != null);
            bool Made(GameObject s) => s != null && marked.Any(m => s.transform.IsChildOf(m.transform));
            var list = LayoutCheck.Check(layout)
                .Where(p => p.Concerns(marked)
                            || (p.Kind == LayoutCheck.ProblemKind.BuildingInElement && p.Sources.Any(Made))
                            || p.Kind == LayoutCheck.ProblemKind.UnsupportedRunway
                            || (hall && p.Kind == LayoutCheck.ProblemKind.OutsideBuilding)
                            || (kits.Contains(Kit.Floor) && p.Kind == LayoutCheck.ProblemKind.OffFloor))
                .Select(p => p.Text).ToList();
            // the model's elements and members are the layout check's (BuildingInElement, above); here the props placed by hand
            var bodies = ModelBodies(layout, handDecor: true, model: false);
            foreach (var g in marked)
            {
                var m = g.GetComponent<SimuLeanDressing>();
                foreach (var piece in g.GetComponentsInChildren<ModularAssetBehaviour>(true))
                {
                    if (!(piece is UnityModularWall || piece is UnitySteelColumn) || !IsOwned(piece.transform, m)) continue;
                    var fp = ModelLayout.FootprintOf(piece.gameObject);
                    if (fp == null) continue;
                    string what = piece is UnityModularWall ? "wall" : "column";
                    foreach (var body in bodies)
                        if (StandsIn(fp.Value, fp.Value.MinY, fp.Value.MaxY, body, out var o))
                            list.Add($"The dressing's {what} '{piece.name}' of '{g.name}' stands in '{body.name}' ({M(o.first)} × {M(o.second)} m on the floor).");
                    if (layout.Floors.Count > 0)
                    {
                        int inside = fp.Value.Corners(LayoutCheck.Touch).Count(c => layout.Floors.Any(f => c.x >= f.min.x && c.x <= f.max.x && c.y >= f.min.z && c.y <= f.max.z));
                        if (inside < 4)
                            list.Add($"The dressing's {what} '{piece.name}' of '{g.name}' stands {(inside == 0 ? "off" : "partly off")} the floor.");
                    }
                }
            }
            return list;
        }

        // a preview's problems: the planned decoration and columns on the model's footprints (and the decoration in itself)
        private static List<string> PlannedProblems(Plan plan)
        {
            var list = new List<string>();
            var bodies = ModelBodies(LayoutCheck.Of(), handDecor: false);
            var decor = plan.Entries.Where(e => e.Kit == Kit.Decor && e.Plan != null).ToList();
            foreach (var d in decor)
                foreach (var body in bodies)
                    if (StandsIn(d.Plan.Value, d.Plan.Value.MinY, d.Plan.Value.MaxY, body, out var o))
                    {
                        list.Add($"Decoration '{d.Name}' would stand inside '{body.name}' ({M(o.first)} × {M(o.second)} m on the floor).");
                        break;
                    }
            for (int a = 0; a < decor.Count; a++)
                for (int b = a + 1; b < decor.Count; b++)
                {
                    var o = LayoutCheck.PlanOverlap(decor[a].Plan.Value, decor[b].Plan.Value);
                    if (o.depth > LayoutCheck.Touch)
                        list.Add($"Decorations '{decor[a].Name}' and '{decor[b].Name}' would stand in each other ({M(o.first)} × {M(o.second)} m on the floor).");
                }
            foreach (var e in plan.Entries.Where(e => e.Columns.Count > 0))
                foreach (var c in e.Columns)
                {
                    var col = new Footprint(new Vector2(c.x, c.z), 0f, new Vector2(0.15f, 0.15f), c.y, c.y + 2f);
                    foreach (var body in bodies)
                        if (StandsIn(col, col.MinY, col.MaxY, body, out _))
                            list.Add($"A column of '{e.Name}' would stand in '{body.name}' at ({M(c.x)}, {M(c.z)}).");
                }
            return list;
        }
    }
}
