using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Resources;
using SimuLean.Storage;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Extensibility hook of <see cref="ElementInspector"/> for items (a load, a pod, a container): rows a model adds for
    /// the items it knows. Implemented by a contributor found as an <see cref="IElementInspectorContributor"/> is (the
    /// panel's list, <see cref="ElementInspector.RegisterContributor"/>); <b>read-only</b>, like them.
    /// </summary>
    public interface IItemInspectorContributor
    {
        /// <summary>True if this contributor has something to add for <paramref name="item"/>.</summary>
        bool SupportsItem(Item item);

        /// <summary>Adds rows to the item's KPIs, after the generic ones (where it is, who carries it, its labels).</summary>
        void AddItemKpis(Item item, ElementInspectorContext context, List<InspectorRow> rows);
    }

    /// <summary>
    /// The inspector's view of an item clicked in the scene: where it is (a storage's lane, on its way, in an element), who
    /// carries it, its age and its labels (e.g. a pod's stock per SKU and face), then what the
    /// <see cref="IItemInspectorContributor"/>s add. <b>Read-only</b>: it reads the item, the storages' records and the
    /// carriers' loads.
    /// </summary>
    public static class ItemInspectorReport
    {
        public static InspectorView Build(Item item, ElementInspectorContext c, IEnumerable<IElementInspectorContributor> contributors = null)
        {
            var elements = c.Clock != null ? c.Clock.Context.Elements : null;
            var carrier = CarrierOf(item, elements, c.Owner);
            var stored = StoredIn(item, elements, out StoredItem record);
            // the engine's record first: an item that waits to be loaded is in its element still, wherever its visual hangs
            Element at = carrier == null && stored == null ? HolderOf(item, elements) ?? PlaceOf(c.Owner) : null;

            string place = at != null ? ElementInspectorReport.NameOf(at) : null;

            string visual = c.Owner != null ? ElementInspectorReport.SceneName(c.Owner) : null;
            string state = carrier != null ? "Carried" : stored != null ? (record.LaneId != null ? "Stored" : "On its way to a lane")
                         : at != null ? "In " + place : "Moving";
            var v = new InspectorView
            {
                Title = Title(item),
                Subtitle = "Item" + (visual != null && visual != item.Name && visual != "Item" ? " · " + visual : ""),
                StateText = state,
                StateColor = carrier != null ? InspectorPalette.Travel : stored != null ? InspectorPalette.Idle : InspectorPalette.Content,
            };

            var k = v.Kpis;
            k.Add(InspectorRow.H("Now"));
            if (stored != null)
                k.Add(new InspectorRow("Where", stored.Name, record.LaneId != null
                    ? "lane " + record.LaneId + (record.DepthIndex > 0 ? " · depth " + record.DepthIndex : "") + " · since " + c.Instant(record.StoredTime)
                    : "on its way to a lane"));
            else if (at != null) k.Add(new InspectorRow("Where", place));
            if (carrier != null) k.Add(new InspectorRow("Carried by", carrier.Name, ElementInspectorReport.TypeName(carrier, c)));
            // an order that its team's planner keeps waits for that and not for room; when its destination opens is told beside it
            if (carrier == null)
                foreach (var w in RequestWait.OfPlannedTeams(c.Clock?.Context, r => ReferenceEquals(r.Item, item)))
                {
                    if (TeamInspectorReport.KeptRow(w.Key, w.Value) is InspectorRow kept) { k.Add(kept); v.StateText += " · " + kept.Label.ToLowerInvariant(); }
                    if (TeamInspectorReport.OpensRow(w.Value, c) is InspectorRow opens) k.Add(opens);
                    break;
                }
            k.Add(new InspectorRow("Age", c.Duration(c.Now - item.GetCreationTime()), "created " + c.Instant(item.GetCreationTime())));

            if (item.HasProperties && item.Labels.Count > 0) LabelRows(item.Labels, StockPrefixes(elements), k);

            if (contributors != null)
                foreach (var ctb in contributors)
                    if (ctb is IItemInspectorContributor ic && ic.SupportsItem(item)) ic.AddItemKpis(item, c, k);

            var d = v.Detail;
            d.Add(InspectorRow.H("Item"));
            d.Add(new InspectorRow("Type", item.Name ?? "–"));
            d.Add(new InspectorRow("Id", item.GetId().ToString(CultureInfo.InvariantCulture)));
            d.Add(new InspectorRow("Priority", item.priority.ToString(CultureInfo.InvariantCulture)));
            var parts = item.GetSubItems();
            if (parts != null && parts.Count > 0) d.Add(new InspectorRow("Parts", parts.Count.ToString(CultureInfo.InvariantCulture)));
            if (c.Owner != null) d.Add(new InspectorRow("Scene object", visual));
            return v;
        }

        /// <summary>The item's title: its type and id ("Pod #12").</summary>
        public static string Title(Item item) => (string.IsNullOrEmpty(item.Name) ? "Item" : item.Name) + " #" + item.GetId().ToString(CultureInfo.InvariantCulture);

        /// <summary>The member that has <paramref name="item"/> on it (its carried loads), among <paramref name="elements"/>;
        /// else the element whose view the item's <paramref name="visual"/> rides on, when that is a member.</summary>
        public static TaskExecutor CarrierOf(Item item, IEnumerable<Element> elements, GameObject visual = null)
        {
            if (elements != null)
                foreach (var e in elements)
                    if (e is TaskExecutor x)
                        foreach (var it in x.Carried) if (ReferenceEquals(it, item)) return x;
            var parent = visual != null ? visual.transform.parent : null;
            return parent != null ? ElementPicking.FindElement(parent.gameObject, out _) as TaskExecutor : null;
        }

        /// <summary>The storage that has a record of <paramref name="item"/> (in a lane or on its way to one), or null.</summary>
        public static StorageSystem StoredIn(Item item, IEnumerable<Element> elements, out StoredItem record)
        {
            record = null;
            if (elements == null) return null;
            foreach (var e in elements)
                if (e is StorageSystem s)
                    foreach (var r in s.StoredItems)
                        if (ReferenceEquals(r.Item, item)) { record = r; return s; }
            return null;
        }

        /// <summary>The element that has <paramref name="item"/> in it by the engine's record of entries and exits, or null
        /// (it is on its way). Of several, the one it entered last: a Combiner's input keeps the record of a part that has
        /// gone on. An element's port is that element.</summary>
        public static Element HolderOf(Item item, IEnumerable<Element> elements)
        {
            if (elements == null) return null;
            Element holder = null;
            double since = double.NegativeInfinity;
            foreach (var e in elements)
            {
                if (e is Resource || e.StatsCollector == null || !e.StatsCollector.EnteredAt(item, out double entered)) continue;
                if (entered < since || entered == since && holder.PortOf == null) continue;   // of one instant, the port was before
                holder = e;
                since = entered;
            }
            while (holder?.PortOf != null) holder = holder.PortOf;
            return holder;
        }

        // the element whose view the item's visual is under (a station, a conveyor), if any
        private static Element PlaceOf(GameObject visual)
        {
            var parent = visual != null ? visual.transform.parent : null;
            return parent != null ? ElementPicking.FindElement(parent.gameObject, out _) : null;
        }

        /// <summary>
        /// An item's labels as rows: the stock a picking station reads (labels <c>&lt;prefix&gt;&lt;SKU&gt;</c>, see
        /// <see cref="PickingStation.StockLabelPrefix"/>) under <i>Stock</i>, one row per SKU the item holds — a negative
        /// stock is the data's "not held here" (a pod's fill table writes −1 for a SKU it has no face for), so it is left out,
        /// while a held SKU at 0 shows 0 — then the other labels under <i>Labels</i>, as they are.
        /// </summary>
        public static void LabelRows(IReadOnlyDictionary<string, object> labels, ICollection<string> stockPrefixes, List<InspectorRow> k)
        {
            if (labels == null || labels.Count == 0) return;
            var keys = new List<string>(labels.Keys);
            keys.Sort(System.StringComparer.Ordinal);
            var stock = new List<InspectorRow>();
            var other = new List<InspectorRow>();
            foreach (string key in keys)
            {
                string sku = StockSku(key, stockPrefixes);
                if (sku == null) { other.Add(new InspectorRow(key, LabelText(labels[key]))); continue; }
                if (TryNumber(labels[key], out double n) && n < 0) continue;   // not held here
                stock.Add(new InspectorRow(sku, LabelText(labels[key])));
            }
            if (stock.Count > 0) { k.Add(InspectorRow.H("Stock")); k.AddRange(stock); }
            if (other.Count > 0) { k.Add(InspectorRow.H("Labels")); k.AddRange(other); }
        }

        /// <summary>The SKU a stock label is for (<paramref name="key"/> without its prefix), or null when it is no stock label.</summary>
        public static string StockSku(string key, IEnumerable<string> prefixes)
        {
            if (string.IsNullOrEmpty(key) || prefixes == null) return null;
            foreach (string p in prefixes)
                if (!string.IsNullOrEmpty(p) && key.Length > p.Length && key.StartsWith(p, System.StringComparison.Ordinal)) return key.Substring(p.Length);
            return null;
        }

        /// <summary>The stock-label prefixes of the model's picking stations (the default one when it has none).</summary>
        public static List<string> StockPrefixes(IEnumerable<Element> elements)
        {
            var list = new List<string>();
            if (elements != null)
                foreach (var e in elements)
                    if (e is PickingStation ps && !string.IsNullOrEmpty(ps.StockLabelPrefix) && !list.Contains(ps.StockLabelPrefix)) list.Add(ps.StockLabelPrefix);
            if (list.Count == 0) list.Add(PickingStation.DefaultStockLabelPrefix);
            return list;
        }

        private static bool TryNumber(object value, out double n)
        {
            n = 0;
            if (value is string || !(value is System.IConvertible c)) return false;
            try { n = c.ToDouble(CultureInfo.InvariantCulture); return true; }
            catch (System.Exception) { return false; }
        }

        /// <summary>A label's value as text: numbers in the invariant culture, lists joined with " · ", an entity by its name.</summary>
        public static string LabelText(object value)
        {
            switch (value)
            {
                case null: return "–";
                case string s: return s;
                case double x: return ElementInspectorContext.N(x, x == System.Math.Floor(x) ? "N0" : "G6");
                case SimEntity en: return en.Name;
                case IEnumerable list:
                    var parts = new List<string>();
                    foreach (var o in list) parts.Add(LabelText(o));
                    return string.Join(" · ", parts);
                default: return System.Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }
    }
}
