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

        [Tooltip("Its level in a multi-level rack (lane.level: a member bound to a level serves it; 0 = none).")]
        [Min(0)] public int level;

        [Tooltip("Named values of the lane, e.g. aisle=2, side=L (read as lane.aisle in scores, team conditions and lane labels).")]
        public string properties = "";
    }

    /// <summary>A block of lanes laid out by count and pitch (a container block's stacks, a ship's bay): the engine's
    /// <c>laneGrids[i]</c>, placed in the storage's own frame.</summary>
    [Serializable]
    public class StorageLaneGridDefinition
    {
        [Tooltip("The lane id pattern: {x} / {z} / {y} = the lane's column / row / level from 1, {x:2} zero-padded (e.g. B07D{x:2}, " +
                 "S{x:2}R{z}, A1L{y:2}S{x:2}; {y} is needed with more than one level, the default {x}_{z} then adds _{y}). " +
                 "Ids must be unique in the storage.")]
        public string pattern = "{x}_{z}";
        [Tooltip("The first lane's position, in this storage's frame (m).")]
        public Vector3 origin = Vector3.zero;
        [Tooltip("Lanes along the grid's x and z.")]
        [Min(1)] public int countX = 1, countZ = 1;
        [Tooltip("Distance between neighbouring lanes along the grid's x and z (m).")]
        public float pitchX, pitchZ;
        [Tooltip("Levels of lanes stacked up the grid (a multi-level rack), Pitch Y apart.")]
        [Min(1)] public int countY = 1;
        [Tooltip("Height between neighbouring levels (m).")]
        public float pitchY;
        [Tooltip("The level of the grid's lowest lanes (lane.level; the levels above count up).")]
        [Min(0)] public int level = 1;
        [Tooltip("Named values every lane of the grid takes, e.g. aisle=2 (read as lane.aisle).")]
        public string properties = "";
        [Tooltip("The grid's turn about the vertical in this storage's frame (degrees; 0 = along its X and Z).")]
        public float yaw;
        [Tooltip("The loads each lane holds (a stack's tiers).")]
        [Min(1)] public int capacity = 1;
        [Tooltip("Which load can be taken out: Direct = any; Fifo / Lifo = a lane's first / last in (a stack is Lifo).")]
        public AccessDiscipline access = AccessDiscipline.Direct;
        [Tooltip("Whether a lane mixes SKUs.")]
        public SkuConstraint sku = SkuConstraint.Mixed;
        [Tooltip("Where each place of a lane is drawn, from the lane's position in the grid's frame (m; turned with the storage " +
                 "and the grid's yaw): place 1 holds the load stored first (a Lifo lane's rear or bottom), place 2 the next... " +
                 "A double-deep lane: its rear and front places side by side along its depth, e.g. (-0.31, 0, 0), (0.31, 0, 0). " +
                 "Loads past the list stand Item Stack Separation above the last place. Empty (default) = stacked up by Item " +
                 "Stack Separation. View only.")]
        public List<Vector3> placeOffsets = new List<Vector3>();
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
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Storage, "Storage System", Description = "Storage with lanes you place yourself (any layout), location / relocation policies, optional transport; the Storage Rack builds the lanes and the rack for you", Order = 5, Icon = "ASRS/Rack_Bay.fbx")]
    public class UnityStorageSystem : SElement, IVElement, IPickVolume, IStagePlaces, IItemRestPlace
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

        [Tooltip("Blocks of lanes laid out by count and pitch (a container block's stacks, a ship's bays), added to the lanes " +
                 "above: no Transform per lane. Their loads are drawn at the lanes' positions.")]
        public List<StorageLaneGridDefinition> laneGrids = new List<StorageLaneGridDefinition>();

        [Tooltip("Every lane without a Transport Node gets its own point of the network at its position, so an axes or " +
                 "straight crane goes to each lane (thousands of stacks, no node to place).")]
        public bool lanePoints;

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
        [Tooltip("Inbound Capacity counts at each I/O node instead of at the storage: a level's in-buffer waits for its own " +
                 "shuttle, not for the others'.")]
        public bool inboundPerIoNode;
        [Tooltip("A retrieval starts only when a place is reserved at the element its routing sends it to (e.g. the out-buffer " +
                 "of its level), and its carrier takes it to that element's location. Behind a plain connection.")]
        public bool reserveExit;
        [Tooltip("A list its stock is published to while it keeps its Next Elements: what a pull or a call takes is retrieved " +
                 "and delivered through them (to its reserved exit with Reserve Exit), its caller's name in Caller Label. Empty: " +
                 "published only when it sends to a list (Send To = List).")]
        public UnitySimList publishTo;
        [Tooltip("The load label that receives the name of the element that pulled or called it (Publish To), read by the " +
                 "routing on its way. Empty: none.")]
        public string callerLabel = SimuLean.Storage.StorageSystem.DefaultCallerLabel;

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
        [Tooltip("A lane is a candidate for a load (its put-away, a blocker moved aside) only when this holds (not 0); same reads " +
                 "as the scores. Example: lane.level == item.level keeps each load on its level. Empty = every lane that takes it.")]
        [SimuLeanExpression("storageScore")]
        public string placementFilter = "";
        [Tooltip("Lane fields written on a load as labels when it is placed (level, a lane property such as aisle): its later " +
                 "routing, team conditions and the placement filter read them. Not a name the load has itself (id, type, a size label).")]
        public List<string> laneLabels = new List<string>();
        [Tooltip("A pull of the published stock (a list this storage pushes to) takes, among the loads its query matches, the one " +
                 "whose lane scores highest by the Retrieval Score from the puller's location — e.g. -lane.distance: the pod nearest " +
                 "the requesting station. Ties keep the list's order. Off: the list's order chooses.")]
        public bool scorePulls = false;

        [Header("Work sequence")]
        [Tooltip("The data table of its work sequence (a ship's discharge / load list per quay crane): columns member, kind " +
                 "(retrieve, store, relocate, pause), seq, id, lane, time. Each member of the Transport team works its own steps " +
                 "in order and waits STARVED_VEHICLE when its platform is full or its next load is not there. Empty = none.")]
        public string workSequence = "";
        [Tooltip("The load label a step's id names.")]
        public string sequenceLabel = "id";
        [Tooltip("Dual cycling: after a retrieve a member takes a store whose load is already there, so its trip back carries " +
                 "a load (a discharge and a load in one crane cycle). Off: each member works its steps strictly in order.")]
        public bool dualCycle = false;
        [Tooltip("A member whose next sequence step must wait before it starts (its platform full, its load not there yet) " +
                 "travels empty to where that step starts and waits there (STARVED_VEHICLE). Off: it waits where it is.")]
        public bool approachBeforeStart = false;
        [Tooltip("Each member's next store loads asked for ahead from the storages below (0 = none).")]
        [Min(0)] public int lookAhead = 0;
        [Tooltip("The storages a look-ahead retrieves the store loads from (a terminal's yard blocks); their outputs carry them on.")]
        public List<UnityStorageSystem> lookAheadFrom = new List<UnityStorageSystem>();

        [Tooltip("SKU → lane assignments consumed by the DedicatedBySku policy.")]
        public List<SkuLaneMapping> dedicatedSkuMappings = new List<SkuLaneMapping>();

        [Tooltip("Reference point for distance-based policies (e.g. the inbound dock). " +
                 "Empty = this transform.")]
        public Transform referencePoint;

        [Header("Initial contents")]
        [Tooltip("A data table of the model with the stock at time 0, one row per load: its lane (column below), its position " +
                 "in the lane (1 = stored first: the bottom tier, the far end of a deep lane; no column = the row order) and " +
                 "its item type; every other column is a label of the load. Empty = the storage starts empty. The loads enter " +
                 "through a link, so input and content count them from time 0. Read when each run starts; a study varies it " +
                 "as data:<table>. A table that does not fit the lanes (an unknown lane, a position past the lane's places, " +
                 "too many loads) fails the build, naming the rows.")]
        public UnityDataTable contentsFrom;
        [Tooltip("Column of the contents table with the load's lane id.")]
        public string contentsLaneColumn = StorageContents.DefaultLaneColumn;
        [Tooltip("Column of the contents table with the load's position in its lane, 1 = stored first (optional: without it, " +
                 "the row order).")]
        public string contentsPositionColumn = StorageContents.DefaultPositionColumn;
        [Tooltip("Column of the contents table with the load's item type (optional: without it, \"" + StorageContents.DefaultType + "\").")]
        public string contentsTypeColumn = StorageContents.DefaultTypeColumn;
        [Tooltip("Column of the contents table with label records of the load, name=value separated by ';' (optional): " +
                 "labels each load has its own of — a tote's stock of its one SKU among hundreds — in one column.")]
        public string contentsLabelsColumn = StorageContents.DefaultLabelsColumn;
        [Tooltip("The look of the initial loads (instantiated per load). Empty = a box of the size below, coloured by item type.")]
        public GameObject initialItemPrefab;
        [Tooltip("Size of the box of an initial load without a prefab (across, height, along), in metres.")]
        public Vector3 initialItemSize = new Vector3(1f, 1f, 1f);

        [Header("Visualization")]
        [Tooltip("Vertical spacing of stored item GameObjects above their lane anchor.")]
        public float itemStackSeparation = 0.4f;
        [Tooltip("A stored unit stands with its lane anchor's heading (a field of cells turned per cell gives the pods their " +
                 "headings at the start), unless it has a heading of its own — a container a carrier that keeps its load's " +
                 "heading has lifted keeps the heading it arrives with. Off (default): a unit keeps the rotation it arrived with.")]
        public bool laneHeading;
        [Tooltip("Draw the loads resting in its lanes GPU-instanced, a few draws per mesh, material and colour instead of one " +
                 "renderer each (thousands of stored totes): same model, colour, place and LOD; a load is an ordinary object " +
                 "again while it moves (a shuttle, a crane). Off (default): one renderer per stored load.")]
        public bool instanceStoredLoads;

        private StorageSystem theSystem;
        private InstancedRestingLoads restingLoads;

        /// <summary>The instanced drawing of its resting loads (<see cref="instanceStoredLoads"/>), or null when off or before a run.</summary>
        public InstancedRestingLoads RestingLoads => restingLoads;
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
            public int Level;          // its level in a multi-level rack (0 = none)
            public string Properties;  // its named values (name=value, …)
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
                        SlotSize = SlotSizeOf(def, def.anchor),
                        Level = Mathf.Max(0, def.level),
                        Properties = def.properties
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

            if (resolved.Count == 0 && (laneGrids == null || laneGrids.Count == 0))
                Debug.LogWarning($"[{name}] UnityStorageSystem has no lanes (empty list, no child Transforms and no lane grids).");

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
            StopListening();
            theSystem = (StorageSystem)built;
            theSystem.LaneContentsChanged += MarkLane;
            listening = true;
            LanesVisited = 0;
            DestroyUnusedInitialViews();
            initialViewsMade = false;
            theSystem.InitialItemCreated += (st, item) =>
            {
                if (item.vItem != null) return;
                GameObject go = initialItemPrefab != null ? InitialView()
                              : UnitLoadVisuals.Box(item.Name, initialItemSize, UnitLoadVisuals.ColorOf(item.Name) * 0.6f);
                go.SetActive(true);
                go.transform.SetPositionAndRotation(transform.position, transform.rotation);
                item.vItem = go;
            };
            laneAnchors.Clear();
            LayOutEveryLaneAgain();
            gridOfLane = null;
            restingLoads?.Clear();
            // a load that moved on its own (lifted, its look replaced): its lane is laid out again at the next event
            restingLoads = instanceStoredLoads
                ? new InstancedRestingLoads((item, lane) => { if (lane is StorageLane l) { laidOut.Remove(l); MarkLane(l); } })
                : null;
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
            laneAtNode = null;
            ItemRestPlaces.Register(this);
        }

        // ── the views of its stock at time 0 ──

        // made in one batch at the run's first initial load: thousands of loads at time 0 (a yard's containers, a tote
        // store) cost several times more as one Instantiate each than as one batch (Object.InstantiateAsync with a count)
        private readonly Queue<GameObject> initialViews = new Queue<GameObject>();
        private bool initialViewsMade;

        private GameObject InitialView()
        {
            if (!initialViewsMade)
            {
                initialViewsMade = true;
                int count = theSystem.InitialContents.Count;
                if (count > 1)
                {
                    var batch = InstantiateAsync(initialItemPrefab, count, transform.position, transform.rotation);
                    batch.WaitForCompletion();
                    if (batch.Result != null) foreach (GameObject go in batch.Result) if (go != null) initialViews.Enqueue(go);
                }
            }
            while (initialViews.Count > 0)
            {
                GameObject go = initialViews.Dequeue();
                if (go != null) return go;
            }
            return Instantiate(initialItemPrefab);
        }

        // the views of loads the storage refused at the start (a lane that does not take them): never shown
        private void DestroyUnusedInitialViews()
        {
            while (initialViews.Count > 0)
            {
                GameObject go = initialViews.Dequeue();
                if (go != null) UnityCompat.DestroyObject(go);
            }
        }

        public override void OnRunStarted()
        {
            base.OnRunStarted();
            DestroyUnusedInitialViews();
        }

        private void OnDisable()
        {
            ElementPicking.Unregister(this);
            ItemRestPlaces.Unregister(this);
            if (restingLoads != null) { restingLoads.Clear(); LayOutEveryLaneAgain(); }   // the loads draw themselves again
        }

        // the resting loads checked once a frame (one that moved draws itself) and their LODs picked; drawn as cameras render
        private void LateUpdate()
        {
            if (restingLoads != null && restingLoads.Loads > 0) restingLoads.Frame(Camera.main);
        }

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
            DestroyUnusedInitialViews();
            restingLoads?.Clear();
            foreach (StoredItem stored in theSystem.StoredItems)   // in lanes and on their way (put-aways, relocations)
                if (stored.Item != null && stored.Item.vItem is GameObject go)
                    UnityCompat.DestroyObject(go);
            foreach (Item waiting in theSystem.OutboundItems)   // retrieved, waiting for the output: no longer stored
                if (waiting?.vItem is GameObject go && go != null)
                    UnityCompat.DestroyObject(go);
            LayOutEveryLaneAgain();
            StopListening();   // the run is over: the model no longer holds this view
            ItemRestPlaces.Unregister(this);   // the run is over: its lanes answer no more (bound again by the next run)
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
        void IStagePlaces.PlaceItems(Item item) { LayOutEveryLaneAgain(); RepositionStoredItems(); }

        void IVElement.ReportState(string msg) { }
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item theItem) => RepositionStoredItems();
        void IVElement.UnloadItem(Item theItem) => RepositionStoredItems();

        // each lane's units as last laid out (a lane whose units are the same, in the same order, is not laid out again)
        private readonly Dictionary<StorageLane, List<Item>> laidOut = new Dictionary<StorageLane, List<Item>>();

        // the lanes to lay out at the next event: those whose contents changed (the storage tells, LaneContentsChanged),
        // those not laid out completely (a unit on its carrier) and those whose resting load moved on its own. A storage of
        // thousands of lanes changes one or two per event, and its stock at time 0 one per load: an event lays out those
        // lanes only, not every lane (loads × lanes at the start)
        private readonly List<StorageLane> dirtyLanes = new List<StorageLane>();
        private readonly HashSet<StorageLane> dirtySet = new HashSet<StorageLane>();
        private readonly List<StorageLane> layingOut = new List<StorageLane>();
        private bool layOutEveryLane = true;

        /// <summary>Lanes visited by the layout of its stored loads since the run was bound (laid out or found unchanged): a
        /// measure of the view's work, read by tests (it grows with the events, not with events × lanes).</summary>
        public int LanesVisited { get; private set; }

        private void MarkLane(StorageLane lane)
        {
            if (lane != null && dirtySet.Add(lane)) dirtyLanes.Add(lane);
        }

        // told of the lanes that change while bound to a run; not listening (its views cleared), every event lays out every
        // lane, as a view that is not told must
        private bool listening;

        private void StopListening()
        {
            if (theSystem != null) theSystem.LaneContentsChanged -= MarkLane;
            listening = false;
        }

        private void OnDestroy() { StopListening(); DestroyUnusedInitialViews(); }

        // every lane is laid out again at the next event (a new run, the views cleared, the visual stage letting a load go)
        private void LayOutEveryLaneAgain()
        {
            laidOut.Clear();
            dirtyLanes.Clear();
            dirtySet.Clear();
            layOutEveryLane = true;
        }

        private void RepositionStoredItems()
        {
            if (theSystem == null)
                return;

            // taken out first: a lane laid out incompletely is marked again, for the next event
            layingOut.Clear();
            if (layOutEveryLane || !listening) layingOut.AddRange(theSystem.Lanes);
            else layingOut.AddRange(dirtyLanes);
            layOutEveryLane = false;
            dirtyLanes.Clear();
            dirtySet.Clear();
            for (int l = 0; l < layingOut.Count; l++) LayOutLane(layingOut[l]);
            layingOut.Clear();
        }

        private void LayOutLane(StorageLane lane)
        {
            LanesVisited++;
            var contents = lane.Contents;
            if (!laidOut.TryGetValue(lane, out var last)) laidOut[lane] = last = new List<Item>(contents.Count);
            else if (Same(last, contents)) return;
            // a lane of a grid has no Transform: its loads are drawn at its own position
            bool anchored = laneAnchors.TryGetValue(lane.LaneId, out Transform anchor) && anchor != null;

            // the loads that left this lane draw themselves again (one moved on to a lane laid out before keeps its place)
            if (restingLoads != null)
            {
                leftContents = contents;
                restingLoads.ReleaseWhere(lane, leftLane ??= item => !Contains(leftContents, item));
                leftContents = null;
            }

            bool complete = true;
            for (int depth = 0; depth < contents.Count; depth++)
            {
                // a unit a member carries or holds is drawn on that member, not in its lane
                // (and one a visual reaction draws, by the visual stage): its lane is laid out again at the next event
                Item item = contents[depth].Item;
                if (!(item?.vItem is GameObject go)) continue;
                if (UnityVehicleAnimator.DrawsOnCarrier(item) || VisualStage.Drives(item, this))
                {
                    complete = false;
                    restingLoads?.Release(item);
                    continue;
                }
                if (anchored) PlaceStoredItem(go, lane, anchor, depth, contents.Count);
                else PlaceAtCoordinate(go, lane, depth, contents.Count);
                restingLoads?.Rest(item, go, lane);
            }
            last.Clear();
            if (complete) for (int depth = 0; depth < contents.Count; depth++) last.Add(contents[depth].Item);
            else { laidOut.Remove(lane); MarkLane(lane); }
        }

        private IReadOnlyList<StoredItem> leftContents;   // the lane being laid out, read by leftLane (no delegate per lane)
        private Predicate<Item> leftLane;

        private static bool Contains(IReadOnlyList<StoredItem> contents, Item item)
        {
            for (int i = 0; i < contents.Count; i++) if (ReferenceEquals(contents[i].Item, item)) return true;
            return false;
        }

        private static bool Same(List<Item> last, IReadOnlyList<StoredItem> contents)
        {
            if (last.Count != contents.Count) return false;
            for (int i = 0; i < last.Count; i++) if (!ReferenceEquals(last[i], contents[i].Item)) return false;
            return true;
        }

        /// <summary>The tier (0 = on the lane's base) the unit at <paramref name="depthIndex"/> of a lane of
        /// <paramref name="count"/> units is drawn at: a Lifo lane's access face (index 0, the newest) on top of its stack,
        /// a Fifo / Direct lane in its order.</summary>
        public static int TierOf(StorageLane lane, int depthIndex, int count)
            => lane != null && lane.AccessDiscipline == AccessDiscipline.Lifo ? count - 1 - depthIndex : depthIndex;

        // a lane of a grid (no Transform): stacked on its own position, along this storage's heading
        private void PlaceAtCoordinate(GameObject view, StorageLane lane, int depthIndex, int count)
        {
            view.transform.position = CoordinatePosition(lane, TierOf(lane, depthIndex, count));
            if (ItemHeading.TryGet(view, out float yaw)) view.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            else view.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        }

        private Vector3 CoordinatePosition(StorageLane lane, int tier)
        {
            var c = lane.Coordinate;
            var at = new Vector3((float)c.X, (float)c.Y, (float)c.Z);
            var grid = PlacesOf(lane);
            if (grid == null) return at + new Vector3(0f, itemStackSeparation * tier, 0f);
            int last = grid.placeOffsets.Count - 1;
            Vector3 offset = Quaternion.Euler(0f, transform.eulerAngles.y + grid.yaw, 0f) * grid.placeOffsets[Mathf.Min(tier, last)];
            return at + offset + new Vector3(0f, itemStackSeparation * Mathf.Max(0, tier - last), 0f);
        }

        /// <summary>Where the load on <paramref name="tier"/> (0 = stored first, <see cref="TierOf"/>) of a lane of a grid
        /// stands (its pivot): the grid's <see cref="StorageLaneGridDefinition.placeOffsets"/> from the lane's position, else
        /// stacked up by <see cref="itemStackSeparation"/>. Read-only.</summary>
        public Vector3 GridPlace(StorageLane lane, int tier) => CoordinatePosition(lane, tier);

        // the grid of each lane whose grid gives place offsets (built once a run; empty when none does)
        private Dictionary<string, StorageLaneGridDefinition> gridOfLane;

        private StorageLaneGridDefinition PlacesOf(StorageLane lane)
        {
            if (gridOfLane == null)
            {
                gridOfLane = new Dictionary<string, StorageLaneGridDefinition>();
                if (laneGrids != null)
                    foreach (var g in laneGrids)
                    {
                        if (g?.placeOffsets == null || g.placeOffsets.Count == 0) continue;
                        try
                        {
                            foreach (var l in SimuLean.Serialization.LaneGrid.Expand(new List<SimuLean.Serialization.StorageLaneGridSettings> { GridSettings(g) }, name))
                                gridOfLane[l.LaneId] = g;
                        }
                        catch (FormatException) { }   // a grid the build refuses has no lanes to draw
                    }
            }
            return gridOfLane.Count > 0 && lane != null && gridOfLane.TryGetValue(lane.LaneId, out var grid) ? grid : null;
        }

        /// <summary>A lane grid in the model's frame (what the extractor writes): its first lane where it stands in the scene,
        /// turned with the storage.</summary>
        public SimuLean.Serialization.StorageLaneGridSettings GridSettings(StorageLaneGridDefinition g)
        {
            Vector3 first = transform.TransformPoint(g.origin);
            return new SimuLean.Serialization.StorageLaneGridSettings
            {
                Pattern = string.IsNullOrWhiteSpace(g.pattern) ? "{x}_{z}" : g.pattern.Trim(),
                X = first.x, Y = first.y, Z = first.z,
                CountX = Mathf.Max(1, g.countX), CountZ = Mathf.Max(1, g.countZ), PitchX = g.pitchX.AsTyped(), PitchZ = g.pitchZ.AsTyped(),
                CountY = Mathf.Max(1, g.countY), PitchY = g.pitchY.AsTyped(), Level = Mathf.Max(0, g.level),
                Properties = string.IsNullOrWhiteSpace(g.properties) ? null : g.properties.Trim(),
                Yaw = transform.eulerAngles.y + g.yaw, Capacity = Mathf.Max(1, g.capacity), Access = g.access, Sku = g.sku,
            };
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
        /// of a lane sits visually. Default: stacked above the lane anchor, a Lifo lane's face on top
        /// (<see cref="TierOf"/>). Rack/floor subclasses override this to place items in their exact
        /// storage position (the "location view").
        /// </summary>
        protected virtual Vector3 GetStoredItemPosition(StorageLane lane, Transform anchor,
                                                        int depthIndex, int count)
            => anchor.position + new Vector3(0f, itemStackSeparation * (TierOf(lane, depthIndex, count) + 1), 0f);

        // ── where a load set down at a lane's point will rest (IItemRestPlace: a crane lowers it onto the stack) ──

        private Dictionary<string, StorageLane> laneAtNode;   // a point → its lane; null where several lanes share it

        /// <summary>Where a load set down at <paramref name="node"/> will be drawn: the next place of the lane whose point it
        /// is (a Lifo lane: on top of its stack; Fifo / Direct: after its units), or its own place when it is already in
        /// the lane. False for a point that is not one lane's (no lane, or several sharing it) or that is this storage's own
        /// location (a load set down there waits at the inbound point, not in the lane).</summary>
        public bool RestOf(Item item, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (theSystem == null || item == null || node == null) return false;
            if (laneAtNode == null)
            {
                laneAtNode = new Dictionary<string, StorageLane>();
                foreach (StorageLane l in theSystem.Lanes)
                {
                    if (l.NodeId == null) continue;
                    laneAtNode[l.NodeId] = laneAtNode.ContainsKey(l.NodeId) ? null : l;
                }
            }
            if (node == theSystem.Location || !laneAtNode.TryGetValue(node, out StorageLane lane) || lane == null) return false;

            var contents = lane.Contents;
            int count = contents.Count, depth = -1;
            for (int i = 0; i < count; i++) if (ReferenceEquals(contents[i].Item, item)) { depth = i; break; }
            if (depth < 0)
            {
                // not in the lane yet: where it will be once stored
                depth = lane.AccessDiscipline == AccessDiscipline.Lifo ? 0 : count;
                count++;
            }
            pivot = laneAnchors.TryGetValue(lane.LaneId, out Transform anchor) && anchor != null
                ? RestPositionOf(item.vItem as GameObject, lane, anchor, depth, count)
                : CoordinatePosition(lane, TierOf(lane, depth, count));
            return true;
        }

        /// <summary>Where <see cref="PlaceStoredItem"/> will put the view's pivot at <paramref name="depthIndex"/> of
        /// <paramref name="count"/> (asked before it is stored). Default: <see cref="GetStoredItemPosition"/>; a subclass
        /// whose placement differs (resting a unit on its support) overrides it with the same rule.</summary>
        protected virtual Vector3 RestPositionOf(GameObject view, StorageLane lane, Transform anchor, int depthIndex, int count)
            => GetStoredItemPosition(lane, anchor, depthIndex, count);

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
