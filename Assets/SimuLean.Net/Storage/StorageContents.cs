using System;
using System.Collections.Generic;

namespace SimuLean.Storage
{
    /// <summary>
    /// One load of a storage's stock at time 0 (<see cref="StorageSystem.SetInitialContents"/>): the lane it is in, its
    /// item type and labels. Loads of one lane are stored in list order, so the first is the deepest of a Lifo lane (the
    /// bottom tier of a stack) and the first out of a Fifo one.
    /// </summary>
    public sealed class InitialLoad
    {
        /// <summary>The id of its lane.</summary>
        public string LaneId;
        /// <summary>Its item type (<c>sku</c> in the stock list).</summary>
        public string Type = StorageContents.DefaultType;
        /// <summary>Its labels (name, value: a number when the text is one).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Labels = Array.Empty<KeyValuePair<string, string>>();
        /// <summary>Its position in the lane, 1 = stored first (0 = given by the order of the list).</summary>
        public int Position;
        /// <summary>Its row in the contents table, from 1 (0 = not from a table): named by the checks.</summary>
        public int Row;

        internal string Where => Row > 0 ? $"row {Row}" : $"load in lane '{LaneId}'";
    }

    /// <summary>
    /// A storage's stock at time 0, read from a data table of the model (key <c>contentsFrom</c>, parsed by
    /// <see cref="SimuLean.Serialization.StorageContentsTable"/>): one row per load — its
    /// lane (<see cref="DefaultLaneColumn"/>), its position in the lane (<see cref="DefaultPositionColumn"/>, optional: 1 =
    /// stored first; without the column, the row order), its item type (<see cref="DefaultTypeColumn"/>, optional:
    /// <see cref="DefaultType"/>) and label records (<see cref="DefaultLabelsColumn"/>, optional: <c>name=value; name=value</c>,
    /// for labels each load has its own of, such as a tote's stock of its one SKU among hundreds — one column instead of a
    /// column per SKU); every other column is a label of the load (an empty cell sets none). A ship's bay plan (a lane per
    /// bay and row, the tier as the position) or a yard's stock are such tables.
    /// </summary>
    public static class StorageContents
    {
        /// <summary>Default column names, and the item type of a table without a type column.</summary>
        public const string DefaultLaneColumn = "lane", DefaultPositionColumn = "position", DefaultTypeColumn = "type",
                            DefaultLabelsColumn = "labels", DefaultType = "Item";


        /// <summary>The problems of <paramref name="loads"/> in <paramref name="storage"/>'s lanes (empty = it fits): an unknown
        /// lane, a position beyond the lane's places or taken twice, more loads than places, two types in a single-SKU lane, a
        /// load larger than its lane's position (physical dimensions). Positions with gaps are not a problem: the loads are
        /// packed in their order.</summary>
        public static List<string> Check(StorageSystem storage, IReadOnlyList<InitialLoad> loads)
        {
            var problems = new List<string>();
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            var taken = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            var skuOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (InitialLoad load in loads)
            {
                StorageLane lane = storage.GetLane(load.LaneId);
                if (lane == null)
                {
                    problems.Add($"{load.Where}: no lane '{load.LaneId}' (lanes: {LaneList(storage)})");
                    continue;
                }
                count[lane.LaneId] = (count.TryGetValue(lane.LaneId, out int n) ? n : 0) + 1;
                if (load.Position > 0)
                {
                    if (load.Position > lane.Capacity)
                        problems.Add($"{load.Where}: position {load.Position} in lane '{lane.LaneId}', which has {lane.Capacity} place(s)");
                    if (!taken.TryGetValue(lane.LaneId, out var set)) taken[lane.LaneId] = set = new HashSet<int>();
                    if (!set.Add(load.Position))
                        problems.Add($"{load.Where}: position {load.Position} in lane '{lane.LaneId}' is taken by an earlier row");
                }
                if (lane.SkuConstraint == SkuConstraint.SingleSku)
                {
                    if (!skuOf.TryGetValue(lane.LaneId, out string sku)) skuOf[lane.LaneId] = load.Type;
                    else if (sku != load.Type)
                        problems.Add($"{load.Where}: type '{load.Type}' in single-SKU lane '{lane.LaneId}', which holds '{sku}'");
                }
                if (storage.PhysicalDimensions && !storage.Fits(lane, Probe(load)))
                    problems.Add($"{load.Where}: the load's size labels exceed a position of lane '{lane.LaneId}'");
            }
            foreach (var kv in count)
            {
                int capacity = storage.GetLane(kv.Key).Capacity;
                if (kv.Value > capacity) problems.Add($"lane '{kv.Key}': {kv.Value} loads, {capacity} place(s)");
            }
            return problems;
        }

        /// <summary>The load as an item (type and labels), created at <paramref name="time"/> with id <paramref name="id"/>.</summary>
        public static Item ToItem(InitialLoad load, double time, int id)
        {
            var item = new Item(time);
            item.SetId(load.Type, id, 0);
            foreach (var kv in load.Labels) item.SetLabelValue(kv.Key, kv.Value);
            return item;
        }

        private static Item Probe(InitialLoad load) => ToItem(load, 0, 0);

        private static string LaneList(StorageSystem storage)
        {
            var ids = new List<string>();
            foreach (StorageLane l in storage.Lanes)
            {
                if (ids.Count == 8) { ids.Add($"… {storage.Lanes.Count} in all"); break; }
                ids.Add(l.LaneId);
            }
            return ids.Count == 0 ? "none" : string.Join(", ", ids);
        }
    }
}
