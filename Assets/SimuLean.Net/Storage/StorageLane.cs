using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean.Storage
{
    /// <summary>
    /// How units inside a lane can be reached.
    /// </summary>
    public enum AccessDiscipline
    {
        /// <summary>Every position is directly accessible (selective racking). No blockers ever.</summary>
        Direct,

        /// <summary>Single access face; last unit in is first out (multi-deep, drive-in,
        /// push-back, floor block). Retrieving a deeper unit requires relocating the
        /// units in front of it.</summary>
        Lifo,

        /// <summary>Separate input and output faces; first unit in is first out
        /// (gravity flow rack).</summary>
        Fifo
    }

    /// <summary>
    /// Which SKU mixes a lane tolerates.
    /// </summary>
    public enum SkuConstraint
    {
        /// <summary>The lane holds one SKU at a time (empty lanes accept any SKU).</summary>
        SingleSku,

        /// <summary>Any SKU mix is allowed.</summary>
        Mixed
    }

    /// <summary>
    /// An abstract 3D position used for travel-time / closest-spot computations.
    /// Engine-side and Unity-free; the Unity wrapper populates it from Transforms,
    /// headless runs read it from config.
    /// </summary>
    public struct Coordinate
    {
        public double X;
        public double Y;
        public double Z;

        public Coordinate(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>Euclidean distance to another coordinate.</summary>
        public double DistanceTo(Coordinate other)
        {
            double dx = X - other.X, dy = Y - other.Y, dz = Z - other.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    /// <summary>An I/O point of a storage: a network node and its side tag (a load's side label picks it).</summary>
    public sealed class StorageIoNode
    {
        public StorageIoNode(string node, string side) { Node = node; Side = side; }

        /// <summary>The node.</summary>
        public string Node { get; }

        /// <summary>Its side tag (null = none).</summary>
        public string Side { get; }
    }

    /// <summary>
    /// The single parametric lane model: every industry storage
    /// type is this class with different parameters — see
    /// <see cref="StoragePresets"/>. A lane holds an ordered list of
    /// <see cref="StoredItem"/> records where index 0 is the accessible face
    /// for <see cref="AccessDiscipline.Lifo"/> lanes (and the retrieval face
    /// for <see cref="AccessDiscipline.Fifo"/> lanes); for
    /// <see cref="AccessDiscipline.Direct"/> lanes every position is accessible.
    /// </summary>
    public class StorageLane : IListFieldSource
    {
        private readonly List<StoredItem> slots = new List<StoredItem>();
        private Dictionary<string, string> properties;

        /// <summary>Its level in a multi-level rack (1 = the lowest of its grid; 0 = none given): a lane grid's
        /// <c>level</c> plus its row along Y. Read as <c>lane.level</c> by lane scores, a storage move's requirements and
        /// <see cref="StorageSystem.LaneLabels"/>; an AS/RS whose shuttles serve one level each binds them by it.</summary>
        public int Level { get; set; }

        /// <summary>Its own named values (an aisle, a side, a zone): text, or numbers written as text. Read as
        /// <c>lane.name</c> beside the built-in fields.</summary>
        public IReadOnlyDictionary<string, string> Properties
            => properties ?? (IReadOnlyDictionary<string, string>)EmptyProperties;

        private static readonly Dictionary<string, string> EmptyProperties = new Dictionary<string, string>();

        /// <summary>Sets one of its <see cref="Properties"/>; a name a built-in field or a lane score already reads
        /// (<see cref="Fields"/>, <c>distance</c>, a name with ':' as <c>to:NODE</c>) is refused, so every reader sees the same value.</summary>
        public void SetProperty(string name, string value)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A lane property needs a name.", nameof(name));
            name = name.Trim();
            foreach (string f in Fields)
                if (f == name) throw new ArgumentException($"A lane property cannot be called '{name}': it is a built-in lane field.", nameof(name));
            if (name == "distance") throw new ArgumentException("A lane property cannot be called 'distance': lane scores read it.", nameof(name));
            if (name.IndexOf(':') >= 0) throw new ArgumentException($"A lane property cannot be called '{name}': a ':' is how lane scores read distances (to:NODE).", nameof(name));
            (properties ?? (properties = new Dictionary<string, string>(StringComparer.Ordinal)))[name] = value ?? "";
        }

        /// <summary>The built-in fields a lane gives besides its properties (<see cref="GetListNumber"/> / <see cref="GetListText"/>).</summary>
        public static readonly IReadOnlyList<string> Fields = new[] { "id", "node", "level", "x", "y", "z", "count", "free", "capacity", "reserved" };

        /// <summary>True when <paramref name="field"/> is a built-in lane field or a property one of <paramref name="lanes"/> has.</summary>
        public static bool HasField(IEnumerable<StorageLane> lanes, string field)
        {
            foreach (string f in Fields) if (f == field) return true;
            if (lanes != null) foreach (var lane in lanes) if (lane.Properties.ContainsKey(field)) return true;
            return false;
        }

        /// <summary>A built-in field or a property as a number (NaN = none, or not a number).</summary>
        public double GetListNumber(string field)
        {
            switch (field)
            {
                case "level": return Level;
                case "x": return Coordinate.X;
                case "y": return Coordinate.Y;
                case "z": return Coordinate.Z;
                case "count": return Count;
                case "free": return FreeCapacity;
                case "capacity": return Capacity;
                case "reserved": return Reserved;
            }
            return properties != null && field != null && properties.TryGetValue(field, out string v)
                   && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d)
                ? d : double.NaN;
        }

        /// <summary>A built-in field or a property as text (null = none): <c>id</c>, <c>node</c>, a number field in invariant text.</summary>
        public string GetListText(string field)
        {
            if (field == "id") return LaneId;
            if (field == "node") return Owner != null ? Owner.NodeOf(this) : NodeId;   // as lane scores read it
            if (properties != null && field != null && properties.TryGetValue(field, out string v)) return v;
            double n = GetListNumber(field);
            return double.IsNaN(n) ? null : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Lane properties written as <c>name=value</c> pairs separated by commas or semicolons
        /// (<c>aisle=2, side=L</c>); fails on a pair without a name or a '='.</summary>
        public static List<KeyValuePair<string, string>> ParseProperties(string text, string owner = null)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string part in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                int eq = p.IndexOf('=');
                if (eq <= 0)
                    throw new FormatException($"{owner ?? "Lane"}: the property '{p}' in '{text}' is not written name=value.");
                string name = p.Substring(0, eq).Trim();
                if (name == "distance" || ((IList<string>)Fields).Contains(name))
                    throw new FormatException($"{owner ?? "Lane"}: a lane property cannot be called '{name}' (a built-in lane field: " +
                                              $"{string.Join(", ", Fields)}, distance).");
                if (name.IndexOf(':') >= 0)
                    throw new FormatException($"{owner ?? "Lane"}: a lane property cannot be called '{name}' (a ':' is how lane scores read distances, to:NODE).");
                list.Add(new KeyValuePair<string, string>(name, p.Substring(eq + 1).Trim()));
            }
            return list;
        }

        /// <summary>Unique lane id within its <see cref="StorageSystem"/>.</summary>
        public string LaneId { get; }

        /// <summary>Abstract position of the lane (closest-spot policies, travel estimation).</summary>
        public Coordinate Coordinate { get; set; }

        /// <summary>Maximum number of units the lane can hold.</summary>
        public int Capacity { get; }

        /// <summary>Access discipline of the lane.</summary>
        public AccessDiscipline AccessDiscipline { get; }

        /// <summary>SKU mixing rule of the lane.</summary>
        public SkuConstraint SkuConstraint { get; }

        /// <summary>Optional transport-network node id serving this lane.
        /// Null → moves from/to this lane are instantaneous.</summary>
        public string NodeId { get; set; }

        /// <summary>Clear room of one position of the lane: across the lane, above the support and along the
        /// lane, in model units (metres); 0 = no limit. Checked only by a storage with
        /// <see cref="StorageSystem.PhysicalDimensions"/> on.</summary>
        public double SlotWidth { get; set; }
        public double SlotHeight { get; set; }
        public double SlotLength { get; set; }

        public StorageLane(string laneId, Coordinate coordinate, int capacity,
                           AccessDiscipline accessDiscipline, SkuConstraint skuConstraint,
                           string nodeId = null)
        {
            if (string.IsNullOrEmpty(laneId))
                throw new ArgumentException("Lane id required.", nameof(laneId));
            if (capacity <= 0)
                throw new ArgumentException("Capacity must be > 0.", nameof(capacity));

            LaneId = laneId;
            Coordinate = coordinate;
            Capacity = capacity;
            AccessDiscipline = accessDiscipline;
            SkuConstraint = skuConstraint;
            NodeId = nodeId;
        }

        /// <summary>Units currently in the lane.</summary>
        public int Count => slots.Count;

        /// <summary>Free positions remaining.</summary>
        public int FreeCapacity => Capacity - slots.Count - Reserved;

        /// <summary>Places promised to blockers on their way here (a retrieval's planned relocations): not free for
        /// anyone else until they arrive.</summary>
        public int Reserved { get; private set; }

        /// <summary>The SKU a reservation pins on an empty single-SKU lane (null = none).</summary>
        internal string ReservedSku { get; private set; }

        /// <summary>Retrievals in progress from this lane: no put-away goes in while it is being emptied (an item placed
        /// at the face would land in front of the target).</summary>
        public int RetrievalsInProgress { get; internal set; }

        internal void Reserve(Item item)
        {
            if (Reserved == 0 && slots.Count == 0 && SkuConstraint == SkuConstraint.SingleSku) ReservedSku = item.Name;
            Reserved++;
        }

        // A reserved place given back without a load placed in it (a retrieved load that waited in its lane left).
        internal void Unreserve()
        {
            if (Reserved > 0 && --Reserved == 0) ReservedSku = null;
        }

        // A reserved place is taken by the item it was kept for.
        internal void PlaceReserved(StoredItem record)
        {
            if (Reserved > 0 && --Reserved == 0) ReservedSku = null;
            Place(record);
        }

        /// <summary>Ordered contents; index 0 = accessible/retrieval face. Live view — do not mutate.</summary>
        public IReadOnlyList<StoredItem> Contents => slots;

        /// <summary>
        /// True when the lane has a free position and the item satisfies the
        /// SKU constraint (SingleSku: lane empty or same <c>Name</c>).
        /// </summary>
        public bool CanAccept(Item item)
        {
            if (item == null || FreeCapacity <= 0 || RetrievalsInProgress > 0)
                return false;

            if (SkuConstraint == SkuConstraint.SingleSku)
            {
                string sku = slots.Count > 0 ? slots[0].Item.Name : ReservedSku;
                if (sku != null) return sku == item.Name;
            }

            return true;
        }

        /// <summary>
        /// Stores an item at the accessible face (Lifo: push front; Fifo/Direct:
        /// append) and returns its new record. Throws if the lane cannot accept it.
        /// </summary>
        public StoredItem Store(Item item, double time)
        {
            if (!CanAccept(item))
                throw new InvalidOperationException($"Lane '{LaneId}' cannot accept item {item?.GetId()}.");

            var record = new StoredItem
            {
                Item = item,
                StoredTime = time
            };
            Place(record);
            return record;
        }

        /// <summary>
        /// Inserts an existing record at the accessible face (used for
        /// relocations, preserving the record's original StoredTime) and
        /// updates its LaneId/DepthIndex.
        /// </summary>
        internal void Place(StoredItem record)
        {
            if (FreeCapacity <= 0)
                throw new InvalidOperationException($"Lane '{LaneId}' is full.");

            if (AccessDiscipline == AccessDiscipline.Lifo)
                slots.Insert(0, record);    // newest at the access face
            else
                slots.Add(record);          // Fifo: input at back; Direct: any order

            record.LaneId = LaneId;
            Reindex();
            Placed?.Invoke(record.Item, this);
            ContentsChanged?.Invoke(this);
        }

        /// <summary>Told whenever the lane's contents change (a load placed or removed, the lane emptied): its storage
        /// passes it on to its view (<see cref="StorageSystem.LaneContentsChanged"/>), which lays out only that lane.</summary>
        internal Action<StorageLane> ContentsChanged;

        /// <summary>The storage it belongs to (its <c>node</c> falls back to the storage's location).</summary>
        internal StorageSystem Owner;

        /// <summary>Told of every load placed in the lane (its storage writes the lane's fields on it:
        /// <see cref="StorageSystem.LaneLabels"/>).</summary>
        internal Action<Item, StorageLane> Placed;

        /// <summary>
        /// The units that must be relocated before <paramref name="target"/>
        /// can be retrieved, ordered from the face inward (relocate index 0
        /// first). Direct lanes never have blockers; Lifo/Fifo lanes return the
        /// units between the retrieval face and the target.
        /// </summary>
        public List<StoredItem> GetBlockers(StoredItem target)
        {
            int index = slots.IndexOf(target);
            if (index < 0)
                throw new ArgumentException($"Item is not in lane '{LaneId}'.", nameof(target));

            var blockers = new List<StoredItem>();
            if (AccessDiscipline == AccessDiscipline.Direct)
                return blockers;

            for (int i = 0; i < index; i++)
                blockers.Add(slots[i]);
            return blockers;
        }

        /// <summary>Removes a record from the lane (reference match). Returns true if found.</summary>
        public bool Remove(StoredItem record)
        {
            int index = slots.IndexOf(record);
            if (index < 0)
                return false;
            slots.RemoveAt(index);
            record.LaneId = null;      // on its way: in no lane
            Reindex();
            ContentsChanged?.Invoke(this);
            return true;
        }

        /// <summary>Removes and returns the record at a depth position.</summary>
        public StoredItem RemoveAt(int index)
        {
            StoredItem record = slots[index];
            slots.RemoveAt(index);
            record.LaneId = null;
            Reindex();
            ContentsChanged?.Invoke(this);
            return record;
        }

        /// <summary>Empties the lane (model reset).</summary>
        public void Clear()
        {
            bool had = slots.Count > 0;
            slots.Clear();
            Reserved = 0;
            ReservedSku = null;
            RetrievalsInProgress = 0;
            if (had) ContentsChanged?.Invoke(this);   // told once the lane is wholly reset
        }

        private void Reindex()
        {
            for (int i = 0; i < slots.Count; i++)
                slots[i].DepthIndex = i;
        }
    }
}
