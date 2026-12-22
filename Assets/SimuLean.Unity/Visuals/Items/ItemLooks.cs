using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Shows an item's <see cref="ItemLook"/> (a reaction's <c>SetItemLook</c> / <c>SetItemModel</c>) on its visual: a model
    /// replaces the visual (<see cref="ItemVisuals.ReplaceLook"/>, as a station's output look; the visuals of the items it
    /// carries move to the new one), models added inside are built as its children (centred, on its inner floor — its
    /// <c>LoadSocket</c> — or on the pieces already inside, fitted or scaled), the colour tints
    /// its renderers through a <see cref="MaterialPropertyBlock"/> (<c>_BaseColor</c> / <c>_Color</c>; the materials stay
    /// shared), the scale multiplies the visual's own scale. Applied when the look changes (<see cref="Item.LookChanged"/>)
    /// and again on a new visual (<see cref="Item.VisualAttached"/>), both through <see cref="ItemViews"/>. Read-only: it
    /// reads the item and touches only its visual; the visuals of the items it carries (a combiner's parts, a pallet's load)
    /// and label texts keep their look.
    /// </summary>
    public static class ItemLooks
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColor = Shader.PropertyToID("_Color");
        private static MaterialPropertyBlock block;

        // a visual's own scale, before any look scaled it (weak: a destroyed visual leaves nothing behind)
        private sealed class OwnScale { public Vector3 Value; }
        private static readonly ConditionalWeakTable<GameObject, OwnScale> ownScales = new ConditionalWeakTable<GameObject, OwnScale>();

        /// <summary>Applies the item's look to its visual (nothing when it has none).</summary>
        public static void Apply(Item item)
        {
            if (item?.Look != null && item.vItem is GameObject go && go != null) Apply(item, go);
        }

        /// <summary>Applies <paramref name="item"/>'s look to <paramref name="go"/>.</summary>
        public static void Apply(Item item, GameObject go)
        {
            var look = item?.Look;
            if (look == null || go == null) return;
            // a model swap gives the item a new visual, which gets the rest of the look when it attaches (ItemViews)
            if (look.Model != null && item != replacing && ReferenceEquals(item.vItem, go) && !Shows(go, look.Model)
                && ShowModel(item, go, look)) return;
            if (look.Contents.Count > 0 && ReferenceEquals(item.vItem, go)) ShowContents(item, go, look.Contents);
            if (look.Variant != null) ShowVariant(item, go, look.Variant);
            if (look.Color != null) Tint(item, go, look.Color.Value);
            if (!double.IsNaN(look.Scale))
            {
                var own = ownScales.GetValue(go, g => new OwnScale { Value = g.transform.localScale });
                go.transform.localScale = own.Value * (float)look.Scale;
            }
            // after the scale: the fill's margin is measured at the visual's final size
            if (look.Fill != null && ReferenceEquals(item.vItem, go)) ShowFill(item, go, look.Fill);
        }

        // ── Set Item Model: the models a reaction names, by name ───────────────

        private static readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> unknown = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>Makes <paramref name="prefab"/> the model an item look names by the prefab's name (the reactions whose
        /// Set Item Model uses it register it when they are bound to the run).</summary>
        public static void RegisterModel(GameObject prefab)
        {
            if (prefab != null) models[prefab.name] = prefab;
        }

        /// <summary>The model registered under <paramref name="name"/>, or null (a warning, once per name).</summary>
        public static GameObject FindModel(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (models.TryGetValue(name, out var prefab) && prefab != null) return prefab;
            if (unknown.Add(name))
                Debug.LogWarning($"[SimuLean] Set Item Model: no model '{name}' — give the reaction's action the model " +
                                 "(a library model by name: actions[i].model); the item keeps its look.");
            return null;
        }

        // the reaction model a visual shows (weak: a destroyed visual leaves nothing behind)
        private sealed class ShownModel { public string Name; }
        private static readonly ConditionalWeakTable<GameObject, ShownModel> shownModels = new ConditionalWeakTable<GameObject, ShownModel>();
        private static Item replacing;

        private static bool Shows(GameObject go, string model)
            => shownModels.TryGetValue(go, out var s) && string.Equals(s.Name, model, System.StringComparison.OrdinalIgnoreCase);

        /// <summary>The model a reaction gave this visual (Set Item Model, Replace), or null.</summary>
        public static string ModelOf(GameObject go) => go != null && shownModels.TryGetValue(go, out var s) ? s.Name : null;

        // the item's visual becomes the model (ItemVisuals.ReplaceLook, as a station's output look); the visuals of the
        // items it carries move to the new one; false when the model is unknown
        private static bool ShowModel(Item item, GameObject go, ItemLook look)
        {
            var prefab = FindModel(look.Model);
            if (prefab == null) return false;
            Vector3 own = ownScales.TryGetValue(go, out var os) ? os.Value : go.transform.localScale;
            var carried = new HashSet<Transform>();
            Carried(item, carried, 0);
            var moved = new List<Transform>();
            foreach (var t in carried)
                if (t != null && t != go.transform && t.IsChildOf(go.transform)) moved.Add(t);
            foreach (var t in moved) t.SetParent(null, true);
            GameObject shown;
            replacing = item;   // the new visual gets the rest of the look when it attaches, not the model again
            try { shown = ItemVisuals.ReplaceLook(item, prefab, prefab.name + item.GetId()); }
            finally { replacing = null; }
            shownModels.Remove(shown);
            shownModels.Add(shown, new ShownModel { Name = look.Model });
            foreach (var t in moved) if (t != null) t.SetParent(shown.transform, true);
            if (look.KeepScale)
            {
                var s = ownScales.GetValue(shown, g => new OwnScale());
                s.Value = own;
                shown.transform.localScale = double.IsNaN(look.Scale) ? own : own * (float)look.Scale;
            }
            return true;
        }

        // ── Set Item Model, Add Inside: models shown inside the item ──────────

        /// <summary>Space left on each side when a model is fitted inside an item (metres).</summary>
        public const float FitMargin = 0.02f;

        // what a visual shows inside: its own box and floor (measured before the first piece), the pieces, where the next rests
        private sealed class Inside
        {
            public Bounds Own;
            public float Floor, Top;
            public bool Walled;
            public readonly List<GameObject> Pieces = new List<GameObject>();
            public int Shown;
        }
        private static readonly ConditionalWeakTable<GameObject, Inside> insides = new ConditionalWeakTable<GameObject, Inside>();

        /// <summary>The models shown inside <paramref name="go"/> (Set Item Model, Add Inside), in the order they were added.</summary>
        public static IReadOnlyList<GameObject> ContentsOf(GameObject go)
            => go != null && insides.TryGetValue(go, out var inside) ? inside.Pieces : (IReadOnlyList<GameObject>)new GameObject[0];

        // the contents not yet shown on this visual: each centred on its footprint, resting on its floor or the last piece
        private static void ShowContents(Item item, GameObject go, IReadOnlyList<ItemContentModel> contents)
        {
            if (!insides.TryGetValue(go, out var inside))
            {
                var skip = new HashSet<Transform>();
                Carried(item, skip, 0);
                if (!LocalBounds(go.transform, go, skip, out var own)) return;
                inside = new Inside { Own = own };
                var socket = ItemVisuals.LoadSocket(go);
                inside.Floor = socket != null ? go.transform.InverseTransformPoint(socket.position).y : own.max.y;
                inside.Walled = socket != null && own.max.y - inside.Floor > 0.01f;
                inside.Top = inside.Floor;
                insides.Add(go, inside);
            }
            for (; inside.Shown < contents.Count; inside.Shown++)
            {
                var c = contents[inside.Shown];
                var prefab = FindModel(c.Model);
                if (prefab == null) continue;
                var piece = Object.Instantiate(prefab, go.transform, false);
                piece.SetActive(true);
                piece.name = "Content " + prefab.name;
                piece.transform.localPosition = Vector3.zero;
                if (!LocalBounds(go.transform, piece, null, out var b) || b.size.x <= 0 || b.size.z <= 0)
                {
                    inside.Pieces.Add(piece);
                    continue;
                }
                Vector3 g = go.transform.lossyScale;
                float f;
                if (c.Fitted)
                {
                    float mx = FitMargin / Mathf.Max(1e-6f, Mathf.Abs(g.x)), mz = FitMargin / Mathf.Max(1e-6f, Mathf.Abs(g.z));
                    f = Mathf.Min(Mathf.Max(0f, inside.Own.size.x - 2 * mx) / b.size.x, Mathf.Max(0f, inside.Own.size.z - 2 * mz) / b.size.z);
                    float room = inside.Own.max.y - inside.Top;
                    if (inside.Walled && room > 0.01f && b.size.y > 0) f = Mathf.Min(f, room / b.size.y);
                    if (!(f > 0)) f = 1f;
                }
                else f = (float)c.Scale / Mathf.Max(1e-6f, (Mathf.Abs(g.x) + Mathf.Abs(g.y) + Mathf.Abs(g.z)) / 3f);
                piece.transform.localScale *= f;   // about its pivot, at the visual's origin: its box scales by f
                piece.transform.localPosition = new Vector3(inside.Own.center.x - b.center.x * f, inside.Top - b.min.y * f,
                                                            inside.Own.center.z - b.center.z * f);
                inside.Top += b.size.y * f;
                inside.Pieces.Add(piece);
            }
        }

        // ── Set Item Look, fill: the content counted in labels, as a fill level ──

        /// <summary>Colour of the fill drawn inside an item (cardboard: the units decanted into a tote).</summary>
        public static readonly Color FillColor = new Color(0.72f, 0.55f, 0.36f);

        // the fill box of a visual and the inside it fills (measured once, the fill and the carried items left out)
        private sealed class FillView { public Transform Box; public Bounds Inside; }
        private static readonly ConditionalWeakTable<GameObject, FillView> fills = new ConditionalWeakTable<GameObject, FillView>();

        /// <summary>The fill box drawn inside <paramref name="go"/> (Set Item Look, fill label), or null.</summary>
        public static Transform FillOf(GameObject go) => go != null && fills.TryGetValue(go, out var f) ? f.Box : null;

        /// <summary>Shows the item's fill (<see cref="ItemLook.Fill"/>) on its visual again: called when one of the labels it
        /// reads changes (<see cref="ItemViews"/>).</summary>
        public static void ShowFill(Item item)
        {
            if (item?.Look?.Fill != null && item.vItem is GameObject go && go != null) ShowFill(item, go, item.Look.Fill);
        }

        // a box on the item's inner floor (its ContentSocket / LoadSocket, else its bottom) over its footprint less a margin,
        // as high as the fill's share of the inside; hidden when empty. An open item (a pallet: its socket on top) has no
        // inside: the fill stands on its top, full at the footprint's shorter side.
        private static void ShowFill(Item item, GameObject go, ItemFill fill)
        {
            if (!fills.TryGetValue(go, out var view))
            {
                var skip = new HashSet<Transform>();
                Carried(item, skip, 0);
                Pieces(go, skip);
                if (!LocalBounds(go.transform, go, skip, out var own)) return;
                var socket = OwnSocket(go, "ContentSocket", skip) ?? OwnSocket(go, "LoadSocket", skip);
                float floor = socket != null ? go.transform.InverseTransformPoint(socket.position).y : own.min.y;
                float top = own.max.y;
                if (top - floor < 0.01f) { floor = top; top = floor + Mathf.Min(own.size.x, own.size.z); }
                Vector3 g = go.transform.lossyScale;
                float mx = FitMargin / Mathf.Max(1e-6f, Mathf.Abs(g.x)), mz = FitMargin / Mathf.Max(1e-6f, Mathf.Abs(g.z));
                var inside = new Bounds();
                inside.SetMinMax(new Vector3(own.min.x + mx, floor, own.min.z + mz), new Vector3(own.max.x - mx, top, own.max.z - mz));
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Fill";
                var col = box.GetComponent<Collider>();
                if (col != null) UnityCompat.DestroyObject(col);
                box.transform.SetParent(go.transform, false);
                var r = box.GetComponent<Renderer>();
                if (r != null)
                {
                    if (block == null) block = new MaterialPropertyBlock();
                    r.GetPropertyBlock(block);
                    block.SetColor(BaseColor, FillColor);
                    block.SetColor(LegacyColor, FillColor);
                    r.SetPropertyBlock(block);
                }
                view = new FillView { Box = box.transform, Inside = inside };
                fills.Add(go, view);
            }
            if (view.Box == null) return;
            float f = (float)fill.FractionOf(item);
            var b = view.Inside;
            float h = Mathf.Max(0f, b.size.y) * f;
            view.Box.gameObject.SetActive(f > 0 && b.size.x > 0 && b.size.z > 0);
            view.Box.localScale = new Vector3(Mathf.Max(0f, b.size.x), h, Mathf.Max(0f, b.size.z));
            view.Box.localPosition = new Vector3(b.center.x, b.min.y + h * 0.5f, b.center.z);
            view.Box.localRotation = Quaternion.identity;
        }

        // the visual's own socket of that name: breadth-first (its own before a deeper one), never one of the items it
        // carries or the models shown inside it
        private static Transform OwnSocket(GameObject go, string name, HashSet<Transform> skip)
        {
            var queue = new Queue<Transform>();
            queue.Enqueue(go.transform);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (t != go.transform && t.name == name) return t;
                foreach (Transform c in t) if (!skip.Contains(c)) queue.Enqueue(c);
            }
            return null;
        }

        // the box of root's meshes in frame's local axes (LOD0 and the rest alike; transforms under skip left out)
        private static bool LocalBounds(Transform frame, GameObject root, HashSet<Transform> skip, out Bounds b)
        {
            b = default;
            bool any = false;
            var toFrame = frame.worldToLocalMatrix;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.GetComponent<TextMesh>() != null) continue;
                if (skip != null && UnderCarried(mf.transform, root.transform, skip)) continue;
                var m = toFrame * mf.transform.localToWorldMatrix;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            return any;
        }

        // a renderer's own materials, before any variant replaced them (weak: a destroyed renderer leaves nothing behind)
        private sealed class OwnMaterials { public Material[] Value; }
        private static readonly ConditionalWeakTable<Renderer, OwnMaterials> ownMaterials = new ConditionalWeakTable<Renderer, OwnMaterials>();

        // each of the visual's renderers (not the items it carries) shows its material's variant, or its own material
        private static void ShowVariant(Item item, GameObject go, string variant)
        {
            var carried = new HashSet<Transform>();
            Carried(item, carried, 0);
            Pieces(go, carried);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer || r.GetComponent<TextMesh>() != null
                    || UnderCarried(r.transform, go.transform, carried)) continue;
                var own = ownMaterials.GetValue(r, x => new OwnMaterials { Value = x.sharedMaterials }).Value;
                var shown = new Material[own.Length];
                for (int i = 0; i < own.Length; i++) shown[i] = ItemMaterials.Find(own[i], variant) ?? own[i];
                r.sharedMaterials = shown;
            }
        }

        /// <summary>The colour shown on a renderer (its property block's <c>_BaseColor</c>), or null when none is set.</summary>
        public static Color? TintOf(Renderer r)
        {
            if (r == null || !r.HasPropertyBlock()) return null;
            if (block == null) block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            return block.isEmpty ? (Color?)null : block.GetColor(BaseColor);
        }

        private static void Tint(Item item, GameObject go, LookColor c)
        {
            var color = new Color((float)c.R, (float)c.G, (float)c.B, (float)c.A);
            var carried = new HashSet<Transform>();
            Carried(item, carried, 0);
            Pieces(go, carried);
            if (block == null) block = new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponent<TextMesh>() != null || UnderCarried(r.transform, go.transform, carried)) continue;
                r.GetPropertyBlock(block);
                block.SetColor(BaseColor, color);
                block.SetColor(LegacyColor, color);
                r.SetPropertyBlock(block);
            }
        }

        // the visuals of the items it carries (its sub-items, at any depth)
        private static void Carried(Item item, HashSet<Transform> into, int depth)
        {
            if (item?.subItems == null || depth > 16) return;
            foreach (var sub in item.subItems)
            {
                if (sub?.vItem is GameObject g && g != null) into.Add(g.transform);
                Carried(sub, into, depth + 1);
            }
        }

        // the models shown inside the visual and its fill keep their own look (a carton in a tinted tote)
        private static void Pieces(GameObject go, HashSet<Transform> into)
        {
            if (fills.TryGetValue(go, out var fill) && fill.Box != null) into.Add(fill.Box);
            if (!insides.TryGetValue(go, out var inside)) return;
            foreach (var p in inside.Pieces) if (p != null) into.Add(p.transform);
        }

        private static bool UnderCarried(Transform t, Transform root, HashSet<Transform> carried)
        {
            if (carried.Count == 0) return false;
            for (; t != null && t != root; t = t.parent)
                if (carried.Contains(t)) return true;
            return false;
        }
    }
}
