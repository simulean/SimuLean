using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The look of a ship block, sub-block or panel built from the item's labels: the model of
    /// its <c>kind</c> (flat / curved… — <see cref="variants"/>, the first is the default) scaled to its
    /// <c>length</c> × <c>breadth</c> × <c>depth</c> (m, within <see cref="minScale"/>…<see cref="maxScale"/> of the
    /// model's own size: its meshes', or the variant's <see cref="Variant.nominalSize"/>), so one item prefab fits every block of the breakdown. A block whose own labels lack them takes
    /// its sub-blocks' (the largest of each). The model is built as the child <c>Look</c> (length along the item's
    /// local X, breadth along Z, the base on the pivot). Bound to its item by <see cref="ItemViews"/>. View only.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Parametric Block Look")]
    public class ParametricBlockLook : MonoBehaviour, ILabelItemView
    {
        [Serializable]
        public class Variant
        {
            [Tooltip("The kind labels this model stands for, comma separated (e.g. flat, panel, double bottom).")]
            public string kinds = "";
            [Tooltip("The stage labels at which it is drawn so, comma separated (e.g. plain, outfitted). Empty = at any stage " +
                     "without a model of its own.")]
            public string stages = "";
            public GameObject model;
            [Tooltip("The item size (length, depth, breadth, m) at which the model is drawn as it is. 0 on an axis = the "
                     + "size of its meshes, fittings included: give it when lugs, pipes or timbers stand out of the piece.")]
            public Vector3 nominalSize = Vector3.zero;
            [Tooltip("A larger item is drawn with several of the model side by side, each near its own size, instead of one " +
                     "stretched (plating with its stiffeners). Needs the whole nominal size.")]
            public bool tile;
            [Tooltip("Another model of the same size drawn with it (a panel's webs over its plating).")]
            public GameObject over;
            [Tooltip("This model's own colours for the values of the coat label (a white deckhouse on a blue hull). Those it lacks are the item's.")]
            public List<Coat> coats = new List<Coat>();
        }

        [Serializable]
        public class Coat
        {
            [Tooltip("The value of the coat label it stands for.")]
            public string value = "";
            [Tooltip("What the model's own colours are multiplied by; over 1 where the paint is lighter than the primer.")]
            [ColorUsage(false, true)] public Color tint = Color.white;
        }

        public List<Variant> variants = new List<Variant>();
        [Tooltip("The label that says how the block is painted, and the colour of each of its values. No match = as the model is.")]
        public string coatLabel = "coat";
        public List<Coat> coats = new List<Coat> { new Coat { value = "painted", tint = new Color(0.35f, 0.85f, 1.7f) } };
        public string kindLabel = "kind", stageLabel = "stage", lengthLabel = "length", breadthLabel = "breadth", depthLabel = "depth";
        [Tooltip("Size when the item has no dimensions (length, depth, breadth in m).")]
        public Vector3 defaultSize = new Vector3(12f, 3f, 16f);
        [Min(0.01f)] public float minScale = 0.2f;
        [Min(0.01f)] public float maxScale = 5f;

        private GameObject look;
        private Variant lookVariant;
        private Vector2Int lookTiles;

        /// <summary>The look built (null before the first bind).</summary>
        public GameObject Look => look;

        public bool Reads(string label) =>
            string.Equals(label, kindLabel, StringComparison.Ordinal) || string.Equals(label, stageLabel, StringComparison.Ordinal)
            || string.Equals(label, coatLabel, StringComparison.Ordinal);

        public void Bind(Item item)
        {
            var variant = Pick(KindOf(item), item?.GetLabelText(stageLabel) ?? "");
            if (variant?.model == null) return;
            Vector3 size = SizeOf(item);
            Vector3 whole = variant.nominalSize;
            bool tiled = variant.tile && whole.x > 0 && whole.y > 0 && whole.z > 0;
            var tiles = tiled ? new Vector2Int(Copies(size.x, whole.x), Copies(size.z, whole.z)) : Vector2Int.one;
            if (look == null || lookVariant != variant || lookTiles != tiles)
            {
                if (look != null) Remove(look);
                look = Build(variant, tiles);
                look.name = "Look";
                look.transform.localPosition = Vector3.zero;
                look.transform.localRotation = Quaternion.identity;
                lookVariant = variant;
                lookTiles = tiles;
            }
            look.transform.localScale = Vector3.one;
            Vector3 nominal = NominalOf(variant);
            nominal = new Vector3(nominal.x * tiles.x, nominal.y, nominal.z * tiles.y);
            look.transform.localScale = new Vector3(Fit(size.x, nominal.x), Fit(size.y, nominal.y), Fit(size.z, nominal.z));
            Paint(item?.GetLabelText(coatLabel));
        }

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private void Paint(string value)
        {
            var coat = string.IsNullOrEmpty(value) ? null : CoatFor(lookVariant.coats, value) ?? CoatFor(coats, value);
            MaterialPropertyBlock block = null;
            if (coat != null)
            {
                block = new MaterialPropertyBlock();
                block.SetColor(BaseColor, coat.tint);
            }
            foreach (var r in look.GetComponentsInChildren<Renderer>(true)) r.SetPropertyBlock(block);   // null = the model's own
        }

        private static Coat CoatFor(List<Coat> of, string value) =>
            of?.Find(c => c != null && string.Equals(c.value, value, StringComparison.OrdinalIgnoreCase));

        private const int MaxTiles = 12;

        private static int Copies(float want, float have) => Mathf.Clamp(Mathf.RoundToInt(want / have), 1, MaxTiles);

        // the model alone, or a frame with its copies side by side at their own size and the model drawn over them
        private GameObject Build(Variant v, Vector2Int tiles)
        {
            if (tiles == Vector2Int.one && v.over == null) return Instantiate(v.model, transform, false);
            var frame = new GameObject("Look");
            frame.transform.SetParent(transform, false);
            for (int i = 0; i < tiles.x; i++)
                for (int j = 0; j < tiles.y; j++)
                {
                    var at = new Vector3((i - (tiles.x - 1) / 2f) * v.nominalSize.x, 0f, (j - (tiles.y - 1) / 2f) * v.nominalSize.z);
                    Set(v.model, frame.transform, at);
                }
            if (v.over != null) Set(v.over, frame.transform, Vector3.zero);
            return frame;
        }

        private static void Set(GameObject model, Transform frame, Vector3 at)
        {
            var copy = Instantiate(model, frame, false);
            copy.transform.localPosition = at;
            copy.transform.localRotation = Quaternion.identity;
        }

        private float Fit(float want, float have) => have > 1e-4f ? Mathf.Clamp(want / have, minScale, maxScale) : 1f;

        private string KindOf(Item item)
        {
            string k = item?.GetLabelText(kindLabel);
            if (string.IsNullOrEmpty(k) && item?.GetSubItems() != null)
                foreach (var s in item.GetSubItems())
                {
                    k = s.GetLabelText(kindLabel);
                    if (!string.IsNullOrEmpty(k)) break;
                }
            return k ?? "";
        }

        private Vector3 SizeOf(Item item)
        {
            float l = ItemViews.Number(item, lengthLabel, 0), d = ItemViews.Number(item, depthLabel, 0), b = ItemViews.Number(item, breadthLabel, 0);
            if ((l <= 0 || d <= 0 || b <= 0) && item?.GetSubItems() != null)
                foreach (var s in item.GetSubItems())
                {
                    l = Mathf.Max(l, ItemViews.Number(s, lengthLabel, 0));
                    d = Mathf.Max(d, ItemViews.Number(s, depthLabel, 0));
                    b = Mathf.Max(b, ItemViews.Number(s, breadthLabel, 0));
                }
            return new Vector3(l > 0 ? l : defaultSize.x, d > 0 ? d : defaultSize.y, b > 0 ? b : defaultSize.z);
        }

        // the kind's model at this stage, else its model for any stage, else the first of the list
        private Variant Pick(string kind, string stage)
        {
            Variant any = null;
            foreach (var v in variants)
            {
                if (!Has(v.kinds, kind)) continue;
                if (Has(v.stages, stage)) return v;
                if (any == null && string.IsNullOrWhiteSpace(v.stages)) any = v;
            }
            return any ?? (variants.Count > 0 ? variants[0] : null);
        }

        private static bool Has(string list, string word)
        {
            foreach (var w in (list ?? "").Split(','))
                if (w.Trim().Length > 0 && string.Equals(w.Trim(), word, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // the size the item's labels are compared with: the one given, axis by axis, else the meshes'
        private Vector3 NominalOf(Variant v)
        {
            Vector3 given = v.nominalSize;
            if (given.x > 0 && given.y > 0 && given.z > 0) return given;
            Vector3 drawn = LocalSize(look);
            return new Vector3(given.x > 0 ? given.x : drawn.x, given.y > 0 ? given.y : drawn.y, given.z > 0 ? given.z : drawn.z);
        }

        // the model's size in this item's frame (its meshes' bounds, at scale 1)
        private Vector3 LocalSize(GameObject go)
        {
            bool any = false;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var b = mf.sharedMesh.bounds;
                var m = transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = m.MultiplyPoint3x4(new Vector3(i % 2 == 0 ? b.min.x : b.max.x, (i / 2) % 2 == 0 ? b.min.y : b.max.y,
                                                           i < 4 ? b.min.z : b.max.z));
                    if (!any) { min = max = c; any = true; }
                    else { min = Vector3.Min(min, c); max = Vector3.Max(max, c); }
                }
            }
            return any ? max - min : Vector3.one;
        }

        private static void Remove(GameObject go)
        {
            UnityCompat.DestroyObject(go, hideNow: true);
        }
    }
}
