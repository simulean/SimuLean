using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A view on an item's visual that shows the item's data (its labels): bound to the engine
    /// <see cref="Item"/> each time the item gets a visual (<see cref="Item.VisualAttached"/>). View only.</summary>
    public interface IItemView
    {
        void Bind(Item item);
    }

    /// <summary>An item view chosen by labels (<see cref="LookByLabel"/>): bound again when one of the labels it reads
    /// changes (<see cref="Item.LabelChanged"/>), so a reaction that sets the label changes the look.</summary>
    public interface ILabelItemView : IItemView
    {
        /// <summary>True when the view reads <paramref name="label"/>.</summary>
        bool Reads(string label);
    }

    /// <summary>
    /// Binds the item views (<see cref="IItemView"/>: <see cref="ItemLabelView"/>, <see cref="ParametricBlockLook"/>,
    /// <see cref="LookByLabel"/>…) of an item's visual to the item when the visual is assigned — by a source creating
    /// it, a station's output look, a combiner's new item, an erection dock's ship. Installed by the scene's
    /// clock; headless runs have no visuals and are not affected.
    /// </summary>
    public static class ItemViews
    {
        private static bool installed;

        public static void Install()
        {
            if (installed) return;
            Item.VisualAttached += OnVisual;
            Item.LookChanged += ItemLooks.Apply;   // a reaction's Set Item Look / Set Item Model (view only)
            Item.LabelChanged += OnLabel;          // a look by label, and a look's fill, follow their labels
            installed = true;
        }

        private static void OnVisual(Item item)
        {
            if (!(item.vItem is GameObject go) || go == null) return;
            Remember(item, go);
            Bind(item, go);
            Mobility.Apply(item, go);   // a person's carrier by its mobility label
        }

        // visual → item, so a click on an item's visual finds the item (weak: a destroyed visual or a finished item is not kept)
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameObject, Item> byVisual =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GameObject, Item>();

        /// <summary>Records that <paramref name="go"/> is <paramref name="item"/>'s visual (done for every visual assigned
        /// once <see cref="Install"/> ran).</summary>
        public static void Remember(Item item, GameObject go)
        {
            if (item == null || go == null) return;
            byVisual.Remove(go);
            byVisual.Add(go, item);
        }

        /// <summary>The item whose visual is <paramref name="go"/> or one of its parents (the nearest), or null; the object
        /// found is <paramref name="visual"/>. A visual an item no longer has (a look replaced) does not count.</summary>
        public static Item ItemOf(GameObject go, out GameObject visual)
        {
            for (var t = go != null ? go.transform : null; t != null; t = t.parent)
                if (byVisual.TryGetValue(t.gameObject, out var item) && item != null && ReferenceEquals(item.vItem, t.gameObject))
                {
                    visual = t.gameObject;
                    return item;
                }
            visual = null;
            return null;
        }

        private static readonly System.Collections.Generic.List<ILabelItemView> labelViews = new System.Collections.Generic.List<ILabelItemView>();

        // the views that read the label are bound again (only those, and without allocating: labels are written often)
        private static void OnLabel(Item item, string label)
        {
            if (!(item.vItem is GameObject go) || go == null) return;
            if (label == Mobility.Label) Mobility.Apply(item, go);   // a reaction moved the person onto a bed (or off it)
            if (item.Look?.Fill != null && item.Look.Fill.Reads(label)) ItemLooks.ShowFill(item);   // a fill follows its labels
            go.GetComponentsInChildren(true, labelViews);
            if (labelViews.Count == 0) return;
            var views = labelViews.ToArray();   // a bound view may build looks with views of their own
            labelViews.Clear();
            bool bound = false;
            foreach (var v in views)
                if (v is Object o && o != null && v.Reads(label) && ShowsItem(v, item)) { v.Bind(item); bound = true; }
            if (bound) ItemLooks.Apply(item, go);   // a model built anew keeps the colour a reaction gave the item
        }

        /// <summary>Binds every item view on <paramref name="go"/> (and its children) to <paramref name="item"/>, then shows the
        /// item's look (<see cref="ItemLooks"/>), so a new visual keeps the colour / scale a reaction gave the item.</summary>
        public static void Bind(Item item, GameObject go)
        {
            // no array per visual when it has no views (thousands of plain boxes at a storage's time 0); a copy when it has
            // some, since a view may bind visuals of its own (a look by label) while we go through them
            go.GetComponentsInChildren(true, itemViews);
            if (itemViews.Count > 0)
            {
                var views = itemViews.ToArray();
                itemViews.Clear();
                // a view may replace a look and so destroy the views under it (a look by label): skip those
                foreach (var v in views)
                    if (v is Object o && o != null && ShowsItem(v, item)) v.Bind(item);
            }
            ItemLooks.Apply(item, go);
        }

        // a view inside another item's visual carried by this one (a block of a launched ship) shows that other item
        private static bool ShowsItem(IItemView view, Item item)
        {
            var owner = view is Component c ? ItemOf(c.gameObject, out _) : null;
            return owner == null || ReferenceEquals(owner, item);
        }

        private static readonly System.Collections.Generic.List<IItemView> itemViews = new System.Collections.Generic.List<IItemView>();

        /// <summary>A label of the item as text: the label's value, <c>#id</c> the item's id, <c>#name</c> its name.</summary>
        public static string LabelText(Item item, string label)
        {
            if (item == null || string.IsNullOrEmpty(label)) return null;
            if (label == "#id") return item.GetId().ToString();
            if (label == "#name") return item.Name;
            return item.GetLabelText(label);
        }

        /// <summary>A numeric label, else <paramref name="fallback"/>.</summary>
        public static float Number(Item item, string label, float fallback)
        {
            var v = item?.GetLabelValue(label);
            return v.HasValue && v.Value > 0 ? (float)v.Value : fallback;
        }
    }
}
