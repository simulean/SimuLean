using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Unity
{
    /// <summary>
    /// Draws the loads resting in a place (a storage's lanes) as GPU-instanced meshes instead of one renderer each: thousands
    /// of stored totes cost a few draws per mesh, material and colour. A load handed over with <see cref="Rest"/> keeps its
    /// object (picking, the inspector, labels and the item's views still find it), but its mesh renderers stop drawing
    /// (<see cref="Renderer.forceRenderingOff"/>, their <c>enabled</c> state untouched) and their meshes are drawn instanced
    /// at the same matrices, with the same materials (an instancing copy, taken once, when a URP / Standard material has it off;
    /// another shader without it on keeps drawing itself), the colour of their
    /// property block (<c>_BaseColor</c> / <c>_Color</c>, how item looks and loads are tinted) and the LOD its
    /// <see cref="LODGroup"/> would show to the main camera. Renderers that are not a mesh with a filter (a label's text, a
    /// skinned mesh) keep drawing themselves, and so do the loads of a material whose instanced draw fails.
    /// <para>The draws are issued for every camera as it renders (<see cref="RenderPipelineManager.beginCameraRendering"/>,
    /// <see cref="Camera.onPreCull"/> without a render pipeline), so a paused editor, the Scene view and a capture see them.</para>
    /// <para>The load becomes an ordinary object again (<see cref="Release"/>) when it leaves the place, and on its own when
    /// <see cref="Frame"/> finds its object moved (a carrier lifting it, a visual stage), destroyed, replaced as the item's
    /// visual or inactive, or one of its drawn parts moved, disabled or destroyed; a new look (<see cref="Item.LookChanged"/>,
    /// or a label read by a look-by-label view) is captured again. View only: it reads the objects and never touches the
    /// model.</para>
    /// </summary>
    public sealed class InstancedRestingLoads
    {
        /// <summary>Instances per draw call at most.</summary>
        public const int MaxPerDraw = 1023;

        /// <summary>Loads whose drawn parts (not only the object) are checked for a change each frame, in turn.</summary>
        public const int PartChecksPerFrame = 2048;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColor = Shader.PropertyToID("_Color");

        // which instancer draws a load now: a load handed straight from one place to another is taken over
        private static readonly Dictionary<Item, InstancedRestingLoads> holders = new Dictionary<Item, InstancedRestingLoads>();

        private readonly struct BatchKey : IEquatable<BatchKey>
        {
            public readonly Mesh Mesh;
            public readonly int Submesh;
            public readonly Material Material;
            public readonly Color Color;
            public readonly bool HasColor;
            public readonly ShadowCastingMode Shadows;
            public readonly bool Receive;
            public readonly int Layer;
            public readonly uint RenderingLayers;

            public BatchKey(Mesh mesh, int submesh, Material material, Color? color, Renderer r)
            {
                Mesh = mesh; Submesh = submesh; Material = material;
                HasColor = color.HasValue; Color = color ?? default;
                Shadows = r.shadowCastingMode; Receive = r.receiveShadows; Layer = r.gameObject.layer;
                RenderingLayers = r.renderingLayerMask;
            }

            public bool Equals(BatchKey o) => ReferenceEquals(Mesh, o.Mesh) && Submesh == o.Submesh && ReferenceEquals(Material, o.Material)
                                              && HasColor == o.HasColor && (!HasColor || Color.Equals(o.Color)) && Shadows == o.Shadows
                                              && Receive == o.Receive && Layer == o.Layer && RenderingLayers == o.RenderingLayers;
            public override bool Equals(object obj) => obj is BatchKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Mesh != null ? Mesh.GetHashCode() : 0;
                    h = h * 31 + Submesh;
                    h = h * 31 + (Material != null ? Material.GetHashCode() : 0);
                    h = h * 31 + (HasColor ? Color.GetHashCode() : 1);
                    return h * 31 + Layer;
                }
            }
        }

        private sealed class Batch
        {
            public BatchKey Key;
            public readonly List<Matrix4x4> Matrices = new List<Matrix4x4>();
            public readonly List<Part> Owners = new List<Part>();
            public Bounds Bounds;
            public bool HasBounds;
            public MaterialPropertyBlock Props;
            public int Refs;                  // parts captured with this key, drawn or not (none: the batch goes)
        }

        private sealed class Part
        {
            public Entry Entry;
            public Renderer Renderer;
            public Batch Batch;
            public Matrix4x4 Matrix;
            public Bounds Bounds;
            public int Index = -1;   // its place in the batch, -1 = not drawn now
        }

        // the renderers of one LODGroup by level (or, for those in no group, one level always shown)
        private sealed class Group
        {
            public LODGroup Source;           // null = the renderers in no group
            public float[] Transitions;
            public List<Part>[] Lods;
            public Vector3 Center;
            public float Size;
            public int Shown = -2;            // the level drawn now; -1 = culled, -2 = none yet
        }

        private sealed class Entry
        {
            public Item Item;
            public GameObject Go;
            public Transform Root;
            public object Owner;
            public Matrix4x4 RootMatrix;
            public readonly List<Group> Groups = new List<Group>();
            public readonly List<Renderer> Hidden = new List<Renderer>();
            public bool Dirty, Broken, LabelViews;
            public int Slot;
            public readonly List<Item> Carried = new List<Item>();   // its sub-items, drawn as its parts
        }

        private readonly Dictionary<Item, Entry> byItem = new Dictionary<Item, Entry>();
        private readonly Dictionary<Item, Entry> byCarried = new Dictionary<Item, Entry>();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly Dictionary<object, List<Entry>> byOwner = new Dictionary<object, List<Entry>>();
        private readonly Dictionary<BatchKey, Batch> batchByKey = new Dictionary<BatchKey, Batch>();
        private readonly List<Batch> batches = new List<Batch>();
        private readonly Dictionary<Material, Material> instancing = new Dictionary<Material, Material>();
        private readonly HashSet<Material> unsupported = new HashSet<Material>();
        private readonly HashSet<Material> warned = new HashSet<Material>();
        private readonly List<Entry> released = new List<Entry>();
        private readonly Action<Item, object> onReleased;
        private bool listening, selectAll = true;
        private int partCursor;
        private Vector3 camPos;
        private Quaternion camRot;
        private float camFov, camOrtho;
        private bool camOrthographic;
        private Camera lastCamera;

        /// <param name="onReleased">Told when <see cref="Frame"/> turns a load back into an ordinary object on its own (it
        /// moved, its visual changed): the load and the owner it rested with, so the place lays it out again.</param>
        public InstancedRestingLoads(Action<Item, object> onReleased = null) => this.onReleased = onReleased;

        /// <summary>Loads drawn instanced now.</summary>
        public int Loads => entries.Count;

        /// <summary>Instances drawn now, over every mesh / material / colour.</summary>
        public int Instances
        {
            get { int n = 0; foreach (var b in batches) n += b.Matrices.Count; return n; }
        }

        /// <summary>Draw calls a camera issues now (batches with instances, split at <see cref="MaxPerDraw"/>).</summary>
        public int DrawCalls
        {
            get { int n = 0; foreach (var b in batches) n += (b.Matrices.Count + MaxPerDraw - 1) / MaxPerDraw; return n; }
        }

        /// <summary>True when <paramref name="item"/> rests here, drawn instanced.</summary>
        public bool Holds(Item item) => item != null && byItem.ContainsKey(item);

        /// <summary>The colours <paramref name="item"/>'s instances are drawn with (null = the material's own colour), one
        /// per drawn mesh part; empty when it is not held.</summary>
        public List<Color?> ColorsOf(Item item)
        {
            var list = new List<Color?>();
            if (item == null || !byItem.TryGetValue(item, out var e)) return list;
            foreach (var g in e.Groups)
                if (g.Shown >= 0)
                    foreach (var p in g.Lods[g.Shown])
                        list.Add(p.Batch.Key.HasColor ? p.Batch.Key.Color : (Color?)null);
            return list;
        }

        // ── resting and leaving ───────────────────────────────────────────────

        /// <summary>The load <paramref name="item"/> (its object <paramref name="go"/>) rests in place for
        /// <paramref name="owner"/> (a lane): it is drawn instanced from now on at the pose it has. Called again after the
        /// place moved it (a stack re-laid out) to follow it. False when it has no mesh to instance (it keeps drawing).</summary>
        public bool Rest(Item item, GameObject go, object owner)
        {
            if (item == null || go == null || !go.activeInHierarchy) { Release(item); return false; }
            if (byItem.TryGetValue(item, out var e))
            {
                if (!ReferenceEquals(e.Go, go) || e.Dirty || e.Broken) Release(item);
                else
                {
                    SetOwner(e, owner);
                    if (e.Root.localToWorldMatrix != e.RootMatrix) Follow(e);
                    // placed again where it was (a place writes the pose anyway): its parts did not move
                    e.Root.hasChanged = false;
                    foreach (var r in e.Hidden) if (r != null) r.transform.hasChanged = false;
                    return true;
                }
            }
            // handed straight over from another place that still draws it: that one lets it go first
            if (holders.TryGetValue(item, out var other) && other != this) other.Release(item);
            e = new Entry { Item = item, Go = go, Root = go.transform };
            if (!Capture(e)) return false;
            e.Slot = entries.Count;
            entries.Add(e);
            byItem[item] = e;
            holders[item] = this;
            SetOwner(e, owner);
            selectAll = true;
            Listen(true);
            return true;
        }

        /// <summary>The load is no longer drawn here: its renderers draw again.</summary>
        public void Release(Item item)
        {
            if (item != null && byItem.TryGetValue(item, out var e)) Drop(e);
        }

        private static readonly List<Entry> owned = new List<Entry>();

        /// <summary>Releases the loads resting for <paramref name="owner"/> (a lane) that <paramref name="gone"/> says have
        /// left it; a load moved on to another owner in the same layout keeps its new place.</summary>
        public void ReleaseWhere(object owner, Predicate<Item> gone)
        {
            if (owner == null || !byOwner.TryGetValue(owner, out var list) || list.Count == 0) return;
            owned.Clear();
            owned.AddRange(list);
            foreach (var e in owned) if (gone(e.Item)) Drop(e);
            owned.Clear();
        }

        /// <summary>Every load draws as an ordinary object again; the instancing material copies are destroyed.</summary>
        public void Clear()
        {
            for (int i = entries.Count - 1; i >= 0; i--) Drop(entries[i]);
            foreach (var m in instancing.Values) if (m != null) UnityCompat.DestroyObject(m);
            instancing.Clear();
            unsupported.Clear();
            batchByKey.Clear();
            batches.Clear();
            byOwner.Clear();
            byCarried.Clear();
            warned.Clear();
            Listen(false);
        }

        // ── each frame ────────────────────────────────────────────────────────

        /// <summary>Turns back into ordinary objects the loads that moved, were destroyed or replaced (and captures again
        /// those whose look changed), and picks each load's LOD for <paramref name="camera"/> (null = the most detailed).
        /// Call once a frame after the frame's moves; the draws themselves are issued as each camera renders.</summary>
        public void Frame(Camera camera)
        {
            Validate();
            Select(camera);
        }

        private void Validate()
        {
            released.Clear();
            int n = entries.Count, deep = Mathf.Min(n, PartChecksPerFrame);
            if (partCursor >= n) partCursor = 0;
            int deepFrom = partCursor, deepTo = partCursor + deep;   // the loads whose parts are checked this frame (wrapping)
            partCursor = n > 0 ? deepTo % n : 0;
            for (int i = 0; i < n; i++)
            {
                var e = entries[i];
                bool deepCheck = (i >= deepFrom && i < deepTo) || i < deepTo - n;
                if (e.Broken || e.Go == null || !ReferenceEquals(e.Item.vItem, e.Go) || e.Root.hasChanged || !e.Go.activeInHierarchy
                    || (deepCheck && PartsChanged(e)))
                    released.Add(e);
                else if (e.Dirty) released.Add(e);
            }
            foreach (var e in released)
            {
                bool recapture = e.Dirty && !e.Broken && e.Go != null && ReferenceEquals(e.Item.vItem, e.Go) && !e.Root.hasChanged
                                 && e.Go.activeInHierarchy;
                object owner = e.Owner;
                Drop(e);
                // a new look in place: captured again at once; otherwise its place lays it out again at the next event
                if (!(recapture && Rest(e.Item, e.Go, owner))) onReleased?.Invoke(e.Item, owner);
            }
            released.Clear();
        }

        // a drawn part moved (a carried piece taken out), was disabled or destroyed
        private static bool PartsChanged(Entry e)
        {
            foreach (var r in e.Hidden)
                if (r == null || !r.enabled || r.transform.hasChanged || !r.forceRenderingOff) return true;
            return false;
        }

        private void Select(Camera camera)
        {
            bool moved = camera != lastCamera;
            if (camera != null && !moved)
                moved = camera.transform.position != camPos || camera.transform.rotation != camRot || camera.fieldOfView != camFov
                        || camera.orthographic != camOrthographic || camera.orthographicSize != camOrtho;
            if (!moved && !selectAll) return;
            lastCamera = camera;
            if (camera != null)
            {
                camPos = camera.transform.position; camRot = camera.transform.rotation; camFov = camera.fieldOfView;
                camOrthographic = camera.orthographic; camOrtho = camera.orthographicSize;
            }
            selectAll = false;
            float bias = QualitySettings.lodBias, halfTan = Mathf.Tan(0.5f * Mathf.Deg2Rad * camFov);
            int maxLevel = QualitySettings.maximumLODLevel;
            foreach (var e in entries)
                foreach (var g in e.Groups)
                    Show(g, g.Source == null ? 0
                            : camera == null ? Mathf.Min(maxLevel, g.Lods.Length - 1)
                            : LevelOf(g, camera, camPos, bias, halfTan, maxLevel));
        }

        // the level an LODGroup shows to the camera: the first whose transition its screen height reaches, -1 = culled
        private static int LevelOf(Group g, Camera camera, Vector3 eye, float bias, float halfTan, int maxLevel)
        {
            float relative = camera.orthographic
                ? g.Size / (2f * Mathf.Max(1e-4f, camera.orthographicSize))
                : g.Size / (2f * Mathf.Max(1e-4f, Vector3.Distance(eye, g.Center)) * Mathf.Max(1e-4f, halfTan));
            relative *= bias;
            for (int i = Mathf.Min(maxLevel, g.Lods.Length - 1); i < g.Lods.Length; i++)
                if (relative >= g.Transitions[i]) return i;
            return -1;
        }

        // ── drawing, per camera as it renders ─────────────────────────────────

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera) => DrawFor(camera);

        private void OnPreCull(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline == null) DrawFor(camera);
        }

        private void DrawFor(Camera camera)
        {
            if (camera == null || camera.cameraType == CameraType.Preview || entries.Count == 0) return;
            for (int i = 0; i < batches.Count; i++)
            {
                var b = batches[i];
                int count = b.Matrices.Count;
                if (count == 0 || b.Key.Mesh == null || b.Key.Material == null) continue;
                var rp = new RenderParams(b.Key.Material)
                {
                    camera = camera,
                    worldBounds = b.Bounds,
                    shadowCastingMode = b.Key.Shadows,
                    receiveShadows = b.Key.Receive,
                    layer = b.Key.Layer,
                    renderingLayerMask = b.Key.RenderingLayers,
                    matProps = b.Props,
                };
                try
                {
                    for (int start = 0; start < count; start += MaxPerDraw)
                        Graphics.RenderMeshInstanced(rp, b.Key.Mesh, b.Key.Submesh, b.Matrices, Mathf.Min(MaxPerDraw, count - start), start);
                }
                catch (Exception ex)
                {
                    // this material cannot be drawn instanced: its loads draw themselves from the next frame on
                    unsupported.Add(b.Key.Material);
                    foreach (var kv in instancing) if (kv.Value == b.Key.Material) unsupported.Add(kv.Key);
                    foreach (var e in entries)
                        foreach (var g in e.Groups)
                            foreach (var lod in g.Lods)
                                foreach (var p in lod)
                                    if (p.Batch.Key.Material == b.Key.Material) e.Broken = true;
                    if (warned.Add(b.Key.Material))
                        SimLog.Warning($"Instanced stored loads: material '{b.Key.Material.name}' cannot be drawn instanced ({ex.Message}); its loads draw themselves.");
                }
            }
        }

        // ── capture ───────────────────────────────────────────────────────────

        private static readonly List<LODGroup> lodGroups = new List<LODGroup>();
        private static readonly List<MeshRenderer> meshRenderers = new List<MeshRenderer>();
        private static readonly List<Material> materials = new List<Material>();
        private static readonly List<Material> drawn = new List<Material>();

        private bool Capture(Entry e)
        {
            var taken = new HashSet<Renderer>();
            e.Go.GetComponentsInChildren(false, lodGroups);
            foreach (var lg in lodGroups)
            {
                if (lg == null || !lg.enabled) continue;   // a disabled group draws all its renderers: they count as ungrouped
                var lods = lg.GetLODs();
                if (lods.Length == 0) continue;
                var g = new Group { Source = lg, Transitions = new float[lods.Length], Lods = new List<Part>[lods.Length] };
                bool any = false;
                for (int i = 0; i < lods.Length; i++)
                {
                    g.Transitions[i] = lods[i].screenRelativeTransitionHeight;
                    g.Lods[i] = new List<Part>();
                    if (lods[i].renderers == null) continue;
                    foreach (var r in lods[i].renderers)
                        if (r is MeshRenderer mr && !taken.Contains(r) && r.transform.IsChildOf(e.Root) && AddParts(e, mr, g.Lods[i]))
                        { any = true; taken.Add(r); }
                        else if (r is MeshRenderer again && taken.Contains(again)) AddParts(e, again, g.Lods[i]);   // in two levels
                }
                if (any) { Place(g); e.Groups.Add(g); }
                else ForgetParts(g);
            }
            lodGroups.Clear();
            var loose = new Group { Transitions = new[] { 0f }, Lods = new[] { new List<Part>() } };
            e.Go.GetComponentsInChildren(false, meshRenderers);
            foreach (var mr in meshRenderers)
                if (!taken.Contains(mr) && !InSomeGroup(mr, e.Root)) AddParts(e, mr, loose.Lods[0]);
            meshRenderers.Clear();
            if (loose.Lods[0].Count > 0) e.Groups.Add(loose);
            if (e.Groups.Count == 0) return false;

            var hidden = new HashSet<Renderer>();
            foreach (var g in e.Groups)
                foreach (var lod in g.Lods)
                    foreach (var p in lod)
                        if (hidden.Add(p.Renderer)) e.Hidden.Add(p.Renderer);
            foreach (var r in e.Hidden)
            {
                r.forceRenderingOff = true;
                r.transform.hasChanged = false;
            }
            e.RootMatrix = e.Root.localToWorldMatrix;
            e.Root.hasChanged = false;
            e.LabelViews = e.Go.GetComponentInChildren<ILabelItemView>(true) != null;
            e.Carried.Clear();
            CarriedOf(e.Item, e.Carried, 0);
            foreach (var sub in e.Carried) byCarried[sub] = e;
            return true;
        }

        // the items a load carries, at any depth (a pallet's cartons): a new look of one is a new look of the load
        private static void CarriedOf(Item item, List<Item> into, int depth)
        {
            if (item?.subItems == null || depth > 16) return;
            foreach (var sub in item.subItems)
            {
                if (sub == null) continue;
                into.Add(sub);
                CarriedOf(sub, into, depth + 1);
            }
        }

        // a renderer listed in an enabled LODGroup of the load but not taken (not drawable): it keeps its own drawing
        private static bool InSomeGroup(Renderer r, Transform root)
        {
            for (var t = r.transform; t != null; t = t.parent)
            {
                var lg = t.GetComponent<LODGroup>();
                if (lg != null && lg.enabled)
                    foreach (var lod in lg.GetLODs())
                        if (lod.renderers != null && Array.IndexOf(lod.renderers, r) >= 0) return true;
                if (t == root) break;
            }
            return false;
        }

        // the parts of one renderer (a part per material); none when one of its materials cannot be drawn instanced
        private bool AddParts(Entry e, MeshRenderer r, List<Part> into)
        {
            if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) return false;
            var filter = r.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || mesh.subMeshCount == 0) return false;
            r.GetSharedMaterials(materials);
            drawn.Clear();
            foreach (var source in materials)
            {
                if (source == null) { drawn.Add(null); continue; }
                var m = Instancing(source);
                if (m == null) { materials.Clear(); drawn.Clear(); return false; }
                drawn.Add(m);
            }
            materials.Clear();
            Color? color = ColorOf(r);
            var matrix = r.localToWorldMatrix;
            var bounds = r.bounds;
            bool any = false;
            for (int s = 0; s < drawn.Count; s++)
            {
                if (drawn[s] == null) continue;
                var key = new BatchKey(mesh, Mathf.Min(s, mesh.subMeshCount - 1), drawn[s], color, r);
                var batch = BatchOf(key);
                batch.Refs++;
                into.Add(new Part { Entry = e, Renderer = r, Batch = batch, Matrix = matrix, Bounds = bounds });
                any = true;
            }
            drawn.Clear();
            return any;
        }

        private static MaterialPropertyBlock read;

        // the colour a property block gives the renderer (an item look's or a load's tint), or null
        private static Color? ColorOf(Renderer r)
        {
            if (!r.HasPropertyBlock()) return null;
            if (read == null) read = new MaterialPropertyBlock();
            r.GetPropertyBlock(read);
            if (read.isEmpty) return null;
            if (read.HasColor(BaseColor)) return read.GetColor(BaseColor);
            if (read.HasColor(LegacyColor)) return read.GetColor(LegacyColor);
            return null;
        }

        // the material drawn instanced (itself, or a copy with instancing on, a snapshot of it); null when it cannot be
        private Material Instancing(Material m)
        {
            if (m == null || m.shader == null || unsupported.Contains(m)) return null;
            if (m.enableInstancing) return m;
            // instancing turned on only for shaders known to have its variants (a custom shader may not: it draws itself)
            if (!InstancingShader(m.shader.name)) { unsupported.Add(m); return null; }
            if (!instancing.TryGetValue(m, out var copy) || copy == null)
                instancing[m] = copy = new Material(m) { name = m.name + " (instanced)", enableInstancing = true, hideFlags = HideFlags.DontSave };
            return copy;
        }

        private static bool InstancingShader(string name)
            => name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal) || name == "Standard"
               || name == "Standard (Specular setup)";

        private Batch BatchOf(BatchKey key)
        {
            if (batchByKey.TryGetValue(key, out var b)) return b;
            b = new Batch { Key = key };
            if (key.HasColor)
            {
                b.Props = new MaterialPropertyBlock();
                b.Props.SetColor(BaseColor, key.Color);
                b.Props.SetColor(LegacyColor, key.Color);
            }
            batchByKey[key] = b;
            batches.Add(b);
            return b;
        }

        // the parts captured for a group that is not kept: their batches forget them
        private void ForgetParts(Group g)
        {
            foreach (var lod in g.Lods)
                if (lod != null)
                    foreach (var p in lod) Unref(p.Batch);
        }

        private void Unref(Batch b)
        {
            if (--b.Refs > 0) return;
            if (batchByKey.TryGetValue(b.Key, out var cur) && ReferenceEquals(cur, b)) batchByKey.Remove(b.Key);
            batches.Remove(b);
        }

        private static void Place(Group g)
        {
            var lg = g.Source;
            g.Center = lg.transform.TransformPoint(lg.localReferencePoint);
            Vector3 s = lg.transform.lossyScale;
            g.Size = lg.size * Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
        }

        // the place moved the load: its parts follow (same meshes and materials)
        private void Follow(Entry e)
        {
            foreach (var g in e.Groups)
            {
                if (g.Source != null) Place(g);
                foreach (var lod in g.Lods)
                    foreach (var p in lod)
                    {
                        if (p.Renderer == null) continue;
                        p.Matrix = p.Renderer.localToWorldMatrix;
                        p.Bounds = p.Renderer.bounds;
                        if (p.Index >= 0)
                        {
                            p.Batch.Matrices[p.Index] = p.Matrix;
                            p.Batch.Bounds.Encapsulate(p.Bounds);
                        }
                    }
            }
            foreach (var r in e.Hidden) if (r != null) r.transform.hasChanged = false;
            e.RootMatrix = e.Root.localToWorldMatrix;
            selectAll = true;
        }

        // ── batches ───────────────────────────────────────────────────────────

        private static void Show(Group g, int level)
        {
            if (g.Shown == level) return;
            if (g.Shown >= 0) foreach (var p in g.Lods[g.Shown]) Remove(p);
            g.Shown = level;
            if (level >= 0) foreach (var p in g.Lods[level]) Add(p);
        }

        private static void Add(Part p)
        {
            if (p.Index >= 0) return;
            var b = p.Batch;
            p.Index = b.Matrices.Count;
            b.Matrices.Add(p.Matrix);
            b.Owners.Add(p);
            if (b.HasBounds) b.Bounds.Encapsulate(p.Bounds);
            else { b.Bounds = p.Bounds; b.HasBounds = true; }
        }

        private static void Remove(Part p)
        {
            if (p.Index < 0) return;
            var b = p.Batch;
            int i = p.Index, last = b.Matrices.Count - 1;
            if (i != last)
            {
                b.Matrices[i] = b.Matrices[last];
                b.Owners[i] = b.Owners[last];
                b.Owners[i].Index = i;
            }
            b.Matrices.RemoveAt(last);
            b.Owners.RemoveAt(last);
            p.Index = -1;
            if (b.Matrices.Count == 0) b.HasBounds = false;
        }

        private void Drop(Entry e)
        {
            foreach (var g in e.Groups)
            {
                Show(g, -2);
                ForgetParts(g);
            }
            foreach (var r in e.Hidden) if (r != null) r.forceRenderingOff = false;
            int i = e.Slot, last = entries.Count - 1;
            if (i >= 0 && i <= last && ReferenceEquals(entries[i], e))
            {
                if (i != last) { entries[i] = entries[last]; entries[i].Slot = i; }
                entries.RemoveAt(last);
            }
            e.Slot = -1;
            SetOwner(e, null);
            foreach (var sub in e.Carried)
                if (byCarried.TryGetValue(sub, out var by) && ReferenceEquals(by, e)) byCarried.Remove(sub);
            e.Carried.Clear();
            if (byItem.TryGetValue(e.Item, out var cur) && ReferenceEquals(cur, e)) byItem.Remove(e.Item);
            if (holders.TryGetValue(e.Item, out var h) && h == this) holders.Remove(e.Item);
        }

        private void SetOwner(Entry e, object owner)
        {
            if (Equals(e.Owner, owner)) return;
            if (e.Owner != null && byOwner.TryGetValue(e.Owner, out var was)) was.Remove(e);
            e.Owner = owner;
            if (owner == null) return;
            if (!byOwner.TryGetValue(owner, out var list)) byOwner[owner] = list = new List<Entry>();
            list.Add(e);
        }

        // ── a new look (or a label a look-by-label view reads): captured again at the next frame ────────────

        private void Listen(bool on)
        {
            if (on == listening) return;
            listening = on;
            if (on)
            {
                Item.LookChanged += OnLook;
                Item.LabelChanged += OnLabel;
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                Camera.onPreCull += OnPreCull;
            }
            else
            {
                Item.LookChanged -= OnLook;
                Item.LabelChanged -= OnLabel;
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                Camera.onPreCull -= OnPreCull;
            }
        }

        private Entry EntryShowing(Item item)
            => item == null ? null : byItem.TryGetValue(item, out var e) ? e : byCarried.TryGetValue(item, out e) ? e : null;

        private void OnLook(Item item)
        {
            var e = EntryShowing(item);
            if (e != null) e.Dirty = true;
        }

        private void OnLabel(Item item, string label)
        {
            var e = EntryShowing(item);
            if (e != null && e.LabelViews) e.Dirty = true;
        }
    }
}
