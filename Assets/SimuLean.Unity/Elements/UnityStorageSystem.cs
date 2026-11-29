using System;
using System.Collections.Generic;
using UnityEngine;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Storage;

namespace SimuLean.Unity
{
    /// <summary>Industry lane types (StoragePresets) + Custom for free combination.</summary>
    public enum StorageLaneKind { Selective, MultiDeep, DriveIn, PushBack, FloorBlock, FlowRack, Custom }

    /// <summary>Put-away slotting policies selectable in the Inspector.</summary>
    public enum StoragePolicyKind { FirstAvailable, ClosestSpot, Random, DedicatedBySku, Score }

    /// <summary>Relocation policy for blockers; SameAsLocation reuses the put-away policy.</summary>
    public enum RelocationPolicyKind { SameAsLocation, FirstAvailable, ClosestSpot, Random, DedicatedBySku, Score }

    /// <summary>An I/O point of the storage system: a node and its side tag.</summary>
    [Serializable]
    public class StorageIoNodeDefinition
    {
        [Tooltip("The Transport Node where loads come in and go out.")]
        public UnityTransportNode node;
        [Tooltip("Its side tag: a load whose side label has this value comes in and goes out here (empty = none).")]
        public string side = "";
    }

    /// <summary>One lane of the storage system, authored in the Inspector.</summary>
    [Serializable]
    public class StorageLaneDefinition
    {
        [Tooltip("Unique lane id. Empty = the anchor's name (or an auto index).")]
        public string laneId = "";

        [Tooltip("Transform giving the lane's position (closest-spot policies, visuals). " +
                 "Empty = this component's transform.")]
        public Transform anchor;

        [Tooltip("Lane type: access discipline and capacity defaults (selective, drive-in, push-back, floor stack…).")]
        public StorageLaneKind kind = StorageLaneKind.Selective;

        [Tooltip("Positions in the lane (depth for LIFO/FIFO lanes).")]
        [Min(1)] public int capacity = 1;

        [Tooltip("Custom kind only: access discipline.")]
        public AccessDiscipline customAccess = AccessDiscipline.Direct;

        [Tooltip("Custom kind only: SKU mixing rule.")]
        public SkuConstraint customSkuConstraint = SkuConstraint.Mixed;

        [Tooltip("Optional transport-network node serving this lane (timed moves). " +
                 "Empty = moves from/to this lane are instantaneous.")]
        public UnityTransportNode node;

        [Tooltip("Clear room of one position: across (X), height (Y) and along the lane (Z), in metres; 0 = no limit. " +
                 "Checked when the storage's Physical Dimensions is on.")]
        public Vector3 slotSize = Vector3.zero;
    }

    /// <summary>One SKU → lane assignment for the DedicatedBySku policy.</summary>
    [Serializable]
    public class SkuLaneMapping
    {
        [Tooltip("SKU the lane is dedicated to (empty = any).")]
        public string sku;
        [Tooltip("Lane id in the model (empty = generated).")]
        public string laneId;
    }

    /// <summary>
    /// Unity wrapper for the core <see cref="StorageSystem"/>.
    ///
    /// Lanes come from the Inspector list; when the list is empty, one lane
    /// per direct child of <see cref="lanesParent"/> (or of this transform) is
    /// generated with the default kind/capacity — child position = lane
    /// coordinate, child name = lane id.
    ///
    /// Put-away arrives through upstream elements' nextElements (standard
    /// link). Retrievals are programmatic: call
    /// <see cref="RequestRetrievalBySku"/> (or use
    /// <see cref="StorageSystem.RequestRetrieval"/> directly); retrieved items
    /// leave through this element's nextElements link.
    ///
    /// <para><b>Publish the stock to a list</b>: set <i>Send To</i> = List and pick the list. Every stored
    /// unit is listed there (fields: its labels, e.g. <c>sku</c>, and the list built-ins); an element that pulls from the
    /// list with a query (e.g. a pick face, <c>sku == X</c>) gets the unit through a retrieval — blockers re-homed,
    /// moves by the Transport team of this storage, delivered at the puller's location — and the list shows the stock
    /// statistics (content, waits, pending pulls = stock-outs).</para>
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Storage, "Storage System", Description = "Storage with lanes you place yourself (any layout), location / relocation policies, optional transport; the Storage Rack builds the lanes and the rack for you", Order = 5, Icon = "Assets/SimuLean.Unity/Art/Models/ASRS/Rack_Bay.fbx")]
    public class UnityStorageSystem : SElement, IVElement, IPickVolume, IStagePlaces
    {
        [Header("Lanes")]
        [Tooltip("Explicit lane definitions. Empty = auto-generate one lane per child Transform.")]
        public List<StorageLaneDefinition> lanes = new List<StorageLaneDefinition>();

        [Tooltip("Parent whose direct children become lanes when the list above is empty. " +
                 "Empty = this transform.")]
        public Transform lanesParent;

        [Tooltip("Lane kind for auto-generated lanes.")]
        public StorageLaneKind defaultKind = StorageLaneKind.Selective;

        [Tooltip("Capacity for auto-generated lanes.")]
        [Min(1)] public int defaultCapacity = 1;

        [Tooltip("Slot room of auto-generated lanes (across, height, along; 0 = no limit).")]
        public Vector3 defaultSlotSize = Vector3.zero;

        [Header("Physical dimensions")]
        [Tooltip("Check each load's size (its labels below) against the room of a lane's position, as an option: " +
                 "a pallet taller than the level's clear height is not stored there. Off: positions only.")]
        public bool physicalDimensions = false;
        [Tooltip("Numeric labels of a load's size: along the lane, across it, its height (empty = not checked; a load " +
                 "without the label is not checked on that side).")]
        public string lengthLabel = StorageSystem.DefaultLengthLabel;
        [Tooltip("Numeric label of a load's width, across the lane (empty = not checked).")]
        public string widthLabel = StorageSystem.DefaultWidthLabel;
        [Tooltip("Numeric label of a load's height (empty = not checked).")]
        public string heightLabel = StorageSystem.DefaultHeightLabel;

        [Header("Put-away")]
        [Tooltip("With a Transport team: the team carries each load from this storage's location to its lane (a stacker " +
                 "crane, a forklift); the load waits there meanwhile. Off: put-away is instant, the team only moves " +
                 "retrievals and relocations.")]
        public bool putAwayByTransport = true;
        [Tooltip("Loads that may wait at the inbound point (the storage's location) for the team; the next one stays upstream.")]
        [Min(1)] public int inboundCapacity = 1;

        [Tooltip("I/O points (none = this storage's location): carriers drop loads there, the team's put-away starts there " +
                 "and retrievals are delivered there. A load uses the first point whose side is its side label, else the first.")]
        public List<StorageIoNodeDefinition> ioNodes = new List<StorageIoNodeDefinition>();
        [Tooltip("Text label of a load naming the side of its I/O point.")]
        public string ioSideLabel = StorageSystem.DefaultIoSideLabel;
        [Tooltip("Carriers bring each load straight to the node of the lane chosen when they set off (its place reserved), and " +
                 "collect retrieved loads in their lane: a lane of capacity 1 on its own node is a single-load cell.")]
        public bool deliverToLane = false;
        [Tooltip("Where a team moving between free points (Straight or Grid) stands to reach a lane without a node of its own: " +
                 "this far from the lane along this storage's Z — negative in front of it (its −Z face), positive behind it (its " +
                 "+Z face). 0 (default) = at the lane itself (a stacker crane reaching into its slot); a person or a forklift picks " +
                 "from the aisle, in front of the shelf.")]
        public float laneAccessOffset = 0f;

        [Header("Release")]
        [Tooltip("Pass-through, with a minimum dwell time: each load is released to the output connection once it has " +
                 "stayed the time below (retrieved by the Transport team if there is one), one at a time. Off: a store — a " +
                 "load leaves only when it is pulled or retrieved (connected to a sink, the storage fills up).")]
        public bool releaseAfterDwell = false;
        [Tooltip("Time a load stays at least before it is released, in model time units.")]
        [Min(0f)] public float minimumDwellTime = 0f;

        [Header("Policies")]
        [Tooltip("Which free lane a load is put in: FirstAvailable (the first lane with room, in lane order), ClosestSpot (the " +
                 "nearest to the load's I/O node), Random, DedicatedBySku (the lanes kept for its SKU, then the first available) " +
                 "or Score (the highest placement score below).")]
        public StoragePolicyKind locationPolicy = StoragePolicyKind.FirstAvailable;

        [Tooltip("Where blocking items are moved when a retrieval needs to dig (same as the location policy by default).")]
        public RelocationPolicyKind relocationPolicy = RelocationPolicyKind.SameAsLocation;

        [Tooltip("Score policy: the score of a candidate lane for a load, the highest wins (ties: the first lane). Reads the " +
                 "load (its labels), the lane (lane.free, lane.count, lane.distance = from the load's I/O node, lane['to:NODE']) " +
                 "and the load at its face (top.x). Example: -lane.distance (nearest first).")]
        [SimuLeanExpression("storageScore")]
        public string placementScore = "";

        [Tooltip("A programmatic retrieval takes the matching load whose lane scores highest (same reads; lane.distance = from " +
                 "where the load is delivered). Empty = the stock's order (FIFO or the query's).")]
        [SimuLeanExpression("storageScore")]
        public string retrievalScore = "";
        [Tooltip("A pull of the published stock (a list this storage pushes to) takes, among the loads its query matches, the one " +
                 "whose lane scores highest by the Retrieval Score from the puller's location — e.g. -lane.distance: the pod nearest " +
                 "the requesting station. Ties keep the list's order. Off: the list's order chooses.")]
        public bool scorePulls = false;

        [Tooltip("SKU → lane assignments consumed by the DedicatedBySku policy.")]
        public List<SkuLaneMapping> dedicatedSkuMappings = new List<SkuLaneMapping>();

        [Tooltip("Reference point for distance-based policies (e.g. the inbound dock). " +
                 "Empty = this transform.")]
        public Transform referencePoint;

        [Header("Visualization")]
        [Tooltip("Vertical spacing of stored item GameObjects above their lane anchor.")]
        public float itemStackSeparation = 0.4f;
        [Tooltip("A stored unit stands with its lane anchor's heading (a field of cells turned per cell gives the pods their " +
                 "headings at the start), unless it has a heading of its own — a container a carrier that keeps its load's " +
                 "heading has lifted keeps the heading it arrives with. Off (default): a unit keeps the rotation it arrived with.")]
        public bool laneHeading;

        private StorageSystem theSystem;
        private readonly Dictionary<string, Transform> laneAnchors = new Dictionary<string, Transform>();

        /// <summary>A lane after resolving ids/anchors/presets — shared by
        /// InitializeSim and the serialization handler so both see identical lanes.</summary>
        public struct ResolvedLane
        {
            public string LaneId;
            public Vector3 Position;
            public int Capacity;
            public AccessDiscipline Access;
            public SkuConstraint Sku;
            public string NodeId;      // null = no transport binding
            public Transform Anchor;   // may be null (headless extraction keeps Position only)
            public Vector3 SlotSize;   // clear room of a position (across, height, along); 0 = no limit
        }

        // ── lane resolution ──────────────────────────────────────────────────

        /// <summary>
        /// Its moves are timed by a team travelling between free points (Straight or Grid): a lane without a node then gets the point
        /// at its own position (<see cref="AutoLaneNodeId"/>, added by the extractor), so the crane / forklift goes to each
        /// lane — an AS/RS crane to the slot's height — without nodes to place.
        /// </summary>
        public bool AutoLaneNodes => transportBy != null && transportBy.IsUsed && transportBy.EffectiveTeam != null
                                     && ExtractionRules.UsesAutoPoints(transportBy.EffectiveTeam.travel);

        /// <summary>Where the automatic point of <paramref name="lane"/> stands (<see cref="AutoLaneNodes"/>): the lane's
        /// position moved <see cref="laneAccessOffset"/> along this storage's Z (to the aisle it is reached from).</summary>
        public Vector3 AutoLanePoint(ResolvedLane lane)
            => lane.Position + Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * new Vector3(0f, 0f, laneAccessOffset);

        /// <summary>The automatic point of lane <paramref name="laneId"/> (<see cref="AutoLaneNodes"/>).</summary>
        public string AutoLaneNodeId(string laneId) => AutoLanePrefix + name + "_" + UnityCompat.ObjectId(this) + ":" + laneId;

        /// <summary>The prefix of every automatic lane point's id (<see cref="AutoLaneNodeId"/>).</summary>
        public const string AutoLanePrefix = "lane:";

        /// <summary>Resolves the effective lane set (Inspector list, or one lane
        /// per direct child of lanesParent). Duplicate ids get a numeric suffix.</summary>
        public List<ResolvedLane> ResolveLanes()
        {
            var resolved = new List<ResolvedLane>();
            var usedIds = new HashSet<string>();

            if (lanes != null && lanes.Count > 0)
            {
                for (int i = 0; i < lanes.Count; i++)
                {
                    StorageLaneDefinition def = lanes[i];
                    if (def == null) continue;

                    Transform anchor = def.anchor != null ? def.anchor : transform;
                    string id = !string.IsNullOrEmpty(def.laneId) ? def.laneId
                              : def.anchor != null ? def.anchor.name
                              : $"{name}_lane{i}";

                    AccessDiscipline access;
                    SkuConstraint sku;
                    MapKind(def.kind, def.customAccess, def.customSkuConstraint, out access, out sku);

                    resolved.Add(new ResolvedLane
                    {
                        LaneId = UniqueId(id, usedIds),
                        Position = anchor.position,
                        Capacity = Mathf.Max(1, def.capacity),
                        Access = access,
                        Sku = sku,
                        NodeId = def.node != null ? def.node.NodeId : AutoLaneNodes ? AutoLaneNodeId(id) : null,
                        Anchor = anchor,
                        SlotSize = SlotSizeOf(def, def.anchor)
                    });
                }
            }
            else
            {
                Transform parent = lanesParent != null ? lanesParent : transform;
                AccessDiscipline access;
                SkuConstraint sku;
                MapKind(defaultKind, AccessDiscipline.Direct, SkuConstraint.Mixed, out access, out sku);

                foreach (Transform child in parent)
                {
                    resolved.Add(new ResolvedLane
                    {
                        LaneId = UniqueId(child.name, usedIds),
                        Position = child.position,
                        Capacity = Mathf.Max(1, defaultCapacity),
                        Access = access,
                        Sku = sku,
                        NodeId = AutoLaneNodes ? AutoLaneNodeId(child.name) : null,
                        Anchor = child,
                        SlotSize = defaultSlotSize
                    });
                }
            }

            if (resolved.Count == 0)
                Debug.LogWarning($"[{name}] UnityStorageSystem has no lanes (empty list and no child Transforms).");

            return resolved;
        }

        /// <summary>Clear room of a listed lane's position (its <see cref="StorageLaneDefinition.slotSize"/>; a rack: from its
        /// layout).</summary>
        protected virtual Vector3 SlotSizeOf(StorageLaneDefinition def, Transform anchor) => def.slotSize;

        private static void MapKind(StorageLaneKind kind,
                                    AccessDiscipline customAccess, SkuConstraint customSku,
                                    out AccessDiscipline access, out SkuConstraint sku)
        {
            switch (kind)
            {
                case StorageLaneKind.Selective:  access = AccessDiscipline.Direct; sku = SkuConstraint.Mixed;     break;
                case StorageLaneKind.MultiDeep:  access = AccessDiscipline.Lifo;   sku = SkuConstraint.SingleSku; break;
                case StorageLaneKind.DriveIn:    access = AccessDiscipline.Lifo;   sku = SkuConstraint.SingleSku; break;
                case StorageLaneKind.PushBack:   access = AccessDiscipline.Lifo;   sku = SkuConstraint.SingleSku; break;
                case StorageLaneKind.FloorBlock: access = AccessDiscipline.Lifo;   sku = SkuConstraint.Mixed;     break;
                case StorageLaneKind.FlowRack:   access = AccessDiscipline.Fifo;   sku = SkuConstraint.SingleSku; break;
                default:                         access = customAccess;            sku = customSku;               break;
            }
        }

        private string UniqueId(string id, HashSet<string> used)
        {
            string candidate = id;
            int n = 1;
            while (!used.Add(candidate))
            {
                candidate = $"{id}_{n++}";
                Debug.LogWarning($"[{name}] Duplicate lane id '{id}' — renamed to '{candidate}'.");
            }
            return candidate;
        }

        // ── policy building (shared shape with the headless handler) ────────

        /// <summary>"sku=laneId" pairs for the serialization handler.</summary>
        public List<SimuLean.Serialization.SkuLaneSettings> GetDedicatedSkuPairs()
        {
            var pairs = new List<SimuLean.Serialization.SkuLaneSettings>();
            foreach (SkuLaneMapping m in dedicatedSkuMappings)
                if (m != null && !string.IsNullOrEmpty(m.sku) && !string.IsNullOrEmpty(m.laneId))
                    pairs.Add(SimuLean.Serialization.SkuLaneSettings.Of(m.sku, m.laneId));
            return pairs;
        }

        /// <summary>Maps the relocation enum onto the shared policy enum;
        /// false for SameAsLocation (no explicit relocation policy).</summary>
        public static bool TryMapRelocation(RelocationPolicyKind kind, out StoragePolicyKind mapped)
        {
            switch (kind)
            {
                case RelocationPolicyKind.FirstAvailable: mapped = StoragePolicyKind.FirstAvailable; return true;
                case RelocationPolicyKind.ClosestSpot:    mapped = StoragePolicyKind.ClosestSpot;    return true;
                case RelocationPolicyKind.Random:         mapped = StoragePolicyKind.Random;         return true;
                case RelocationPolicyKind.DedicatedBySku: mapped = StoragePolicyKind.DedicatedBySku; return true;
                case RelocationPolicyKind.Score:          mapped = StoragePolicyKind.Score;          return true;
                default:                                  mapped = StoragePolicyKind.FirstAvailable; return false;
            }
        }

        // ── lifecycle ────────────────────────────────────────────────────────

        protected override void OnBound(Element built)
        {
            theSystem = (StorageSystem)built;
            laneAnchors.Clear();
            laidOut.Clear();
            var resolved = ResolveLanes();
            bool outside = false;   // a lane's anchor not under this object (else its own renderers are clicked)
            foreach (ResolvedLane lane in resolved)
                if (lane.Anchor != null)
                {
                    laneAnchors[lane.LaneId] = lane.Anchor;
                    outside |= !lane.Anchor.IsChildOf(transform);
                }
            cells = Cells(resolved);
            if (outside) ElementPicking.Register(this); else ElementPicking.Unregister(this);
        }

        private void OnDisable() => ElementPicking.Unregister(this);

        // ── picking: lanes elsewhere in the scene (a network's nodes) have no renderer of this storage to click ──

        private List<(Vector3 centre, Quaternion rotation, Vector3 half)> cells;

        /// <summary>Thickness of a lane's pick slab on the floor (m): loads and carriers on the lane are nearer and win.</summary>
        public const float CellPickHeight = 0.25f;

        /// <summary>True when <paramref name="ray"/> crosses one of its lanes' floor cells (the lane's slot size, else 90 % of
        /// the spacing of the lanes, 0.5–4 m): a click on an empty cell selects the storage (<see cref="IPickVolume"/>).</summary>
        public bool Raycast(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            if (cells == null) cells = Cells(ResolveLanes());
            bool hit = false;
            foreach (var (centre, rotation, half) in cells)
            {
                var inv = Quaternion.Inverse(rotation);
                var local = new Ray(inv * (ray.origin - centre), inv * ray.direction);
                if (new Bounds(Vector3.zero, half * 2f).IntersectRay(local, out float d) && d < distance) { distance = d; hit = true; }
            }
            return hit;
        }

        GameObject IPickVolume.PickTarget => gameObject;

        private static List<(Vector3, Quaternion, Vector3)> Cells(List<ResolvedLane> lanes)
        {
            float spacing = float.MaxValue;
            for (int i = 0; i < lanes.Count; i++)
                for (int j = i + 1; j < lanes.Count; j++)
                {
                    Vector3 a = lanes[i].Position, b = lanes[j].Position;
                    float dxz = new Vector2(a.x - b.x, a.z - b.z).magnitude;
                    if (dxz > 0.05f) spacing = Mathf.Min(spacing, dxz);
                }
            float side = spacing < float.MaxValue ? Mathf.Clamp(spacing * 0.9f, 0.5f, 4f) : 1f;
            var list = new List<(Vector3, Quaternion, Vector3)>();
            foreach (var lane in lanes)
            {
                if (lane.Anchor == null) continue;
                Vector3 size = lane.SlotSize;
                float across = size.x > 0 ? size.x : side, along = size.z > 0 ? size.z : side;
                var rotation = Quaternion.Euler(0f, lane.Anchor.eulerAngles.y, 0f);
                list.Add((lane.Position + Vector3.up * (CellPickHeight * 0.5f), rotation, new Vector3(across, CellPickHeight, along) * 0.5f));
            }
            return list;
        }

        public override void ClearViews()
        {
            foreach (StoredItem stored in theSystem.StoredItems)   // in lanes and on their way (put-aways, relocations)
                if (stored.Item != null && stored.Item.vItem is GameObject go)
                    UnityCompat.DestroyObject(go);
            foreach (Item waiting in theSystem.OutboundItems)   // retrieved, waiting for the output: no longer stored
                if (waiting?.vItem is GameObject go && go != null)
                    UnityCompat.DestroyObject(go);
            laidOut.Clear();
        }

        public StorageSystem GetStorageSystem() => theSystem;

        // ── convenience API ──────────────────────────────────────────────────

        /// <summary>Retrieves the oldest stored unit of a SKU (FIFO). Returns
        /// false when none is stored or a blocker cannot be re-homed.</summary>
        public bool RequestRetrievalBySku(string sku)
        {
            if (theSystem == null) return false;
            // one query per SKU, reused (a query is immutable; the storage system reuses its free-stock query for it)
            if (sku == null || !skuQueries.TryGetValue(sku, out ListQuery query))
            {
                query = ListQuery.All.Where("sku", ListOp.Equal, sku);
                if (sku != null) skuQueries[sku] = query;
            }
            return theSystem.RequestRetrieval(query, null);
        }

        private readonly Dictionary<string, ListQuery> skuQueries = new Dictionary<string, ListQuery>();

        // ── VElement (stack stored items above their lane anchor) ───────────

        // the visual stage lets one of its items go (or asks where it would draw it): its items laid out now, every lane
        void IStagePlaces.PlaceItems(Item item) { laidOut.Clear(); RepositionStoredItems(); }

        void IVElement.ReportState(string msg) { }
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item theItem) => RepositionStoredItems();
        void IVElement.UnloadItem(Item theItem) => RepositionStoredItems();

        // each lane's units as last laid out (a lane whose units are the same, in the same order, is not laid out again: a
        // storage of many lanes changes one or two per event)
        private readonly Dictionary<StorageLane, List<Item>> laidOut = new Dictionary<StorageLane, List<Item>>();

        private void RepositionStoredItems()
        {
            if (theSystem == null)
                return;

            var lanesNow = theSystem.Lanes;
            for (int l = 0; l < lanesNow.Count; l++)
            {
                StorageLane lane = lanesNow[l];
                Transform anchor;
                if (!laneAnchors.TryGetValue(lane.LaneId, out anchor) || anchor == null)
                    continue;
                var contents = lane.Contents;
                if (!laidOut.TryGetValue(lane, out var last)) laidOut[lane] = last = new List<Item>(contents.Count);
                else if (Same(last, contents)) continue;

                bool complete = true;
                for (int depth = 0; depth < contents.Count; depth++)
                {
                    // a unit a member carries or holds is drawn on that member, not in its lane
                    // (and one a visual reaction draws, by the visual stage): its lane is laid out again at the next event
                    Item item = contents[depth].Item;
                    if (!(item?.vItem is GameObject go)) continue;
                    if (UnityVehicleAnimator.DrawsOnCarrier(item) || VisualStage.Drives(item, this)) { complete = false; continue; }
                    PlaceStoredItem(go, lane, anchor, depth, contents.Count);
                }
                last.Clear();
                if (complete) for (int depth = 0; depth < contents.Count; depth++) last.Add(contents[depth].Item);
                else laidOut.Remove(lane);
            }
        }

        private static bool Same(List<Item> last, IReadOnlyList<StoredItem> contents)
        {
            if (last.Count != contents.Count) return false;
            for (int i = 0; i < last.Count; i++) if (!ReferenceEquals(last[i], contents[i].Item)) return false;
            return true;
        }

        /// <summary>
        /// Moves the view of a stored unit to its place. Default: <see cref="GetStoredItemPosition"/>; subclasses
        /// may also orient it or rest it on its support (e.g. <see cref="UnityStorageRack"/>: on the beams, along a
        /// flow-rack slope).
        /// </summary>
        protected virtual void PlaceStoredItem(GameObject view, StorageLane lane, Transform anchor, int depthIndex, int count)
        {
            view.transform.position = GetStoredItemPosition(lane, anchor, depthIndex, count);
            if (ItemHeading.TryGet(view, out float yaw)) view.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            else if (laneHeading) view.transform.rotation = Quaternion.Euler(0f, anchor.eulerAngles.y, 0f);
        }

        /// <summary>
        /// Where the unit at <paramref name="depthIndex"/> (0 = accessible face)
        /// of a lane sits visually. Default: stacked above the lane anchor.
        /// Rack/floor subclasses override this to place items in their exact
        /// storage position (the "location view").
        /// </summary>
        protected virtual Vector3 GetStoredItemPosition(StorageLane lane, Transform anchor,
                                                        int depthIndex, int count)
            => anchor.position + new Vector3(0f, itemStackSeparation * (depthIndex + 1), 0f);

        // ── gizmos: lanes + transport bindings ───────────────────────────────

        private void OnDrawGizmosSelected()
        {
            foreach (ResolvedLane lane in ResolveLanes())
            {
                Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.7f);
                Gizmos.DrawWireCube(lane.Position, new Vector3(0.6f, 0.2f, 0.6f));
            }

            if (location != null)
            {
                Gizmos.color = new Color(1f, 0.9f, 0.2f, 0.8f);
                Gizmos.DrawLine(transform.position, location.transform.position);
            }
        }
    }
}
