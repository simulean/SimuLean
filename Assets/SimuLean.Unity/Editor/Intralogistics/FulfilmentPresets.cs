using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Collections;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Signals;
using SimuLean.Storage;
using SimuLean.Intralogistics;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Intralogistics
{
    /// <summary>
    /// The Intralogistics pack's fulfilment-centre presets (GameObject → SimuLean → Intralogistics, the window's Presets): the
    /// pieces of a tote-based e-commerce fulfilment centre built only from existing elements and settings — a shuttle AS/RS
    /// aisle (one shuttle per level, level buffers, double-load lifts, called totes leaving through its output), a tote spur
    /// module (pop-up transfers onto and off a spur), a goods-to-person station with two put places, a put wall with its
    /// packing benches, a single-line packing bench, a decant station, a cross-belt sorter
    /// (<see cref="CrossBeltSorter"/>), a dispatch dock (roll cages released at the cut-offs, cage staging in slot lanes,
    /// the trailer at its leveller) and the waves that release the work. Each preset is a group whose elements are wired
    /// inside it; what joins it to the others (the conveyor loop, the orders, the stock list a station calls from) is the
    /// scene's. Model frame: flow along local +X, front on −Z. Times are seconds and speeds m/s, converted to the scene
    /// clock's unit; values are the realistic ones of a mid-size fulfilment centre (synthetic, no site's data).
    /// </summary>
    public static class FulfilmentPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Intralogistics + "/";

        // the pack's models (library model ids)
        public const string ToteModel = "WarehouseLoadUnits/SmallLoadCarrier_600x400x280.fbx";
        public const string AsrsKit = "ToteShuttleAsrs/";
        public const string ConveyorKit = "ConveyorKit/";
        public const string SorterKit = "CrossBeltSorter/";
        public const string G2PModel = "G2PStation/G2PStation.fbx", PutWallModel = "PutWall/PutWall.fbx";
        public const string BenchModel = "PackingBench/PackingBench.fbx", SingleBenchModel = "PackingBenchSingle/PackingBenchSingle.fbx";
        public const string DecantModel = "DecantStation/DecantStation.fbx", LiftTableModel = "PalletLiftTable/PalletLiftTable.fbx";
        public const string LevellerModel = "DockLeveller/DockLeveller.fbx", TrailerModel = "TruckTrailer/SemiTrailer_DoorsOpen.fbx";
        public const string CageModel = "LoadUnits/RollCage.fbx", PusherModel = "Operator/CagePusher.fbx";
        public const string CartonModel = "WarehouseLoadUnits/CardboardCarton_400x300x250.fbx";
        public const string OrderModel = "WarehouseLoadUnits/CardboardCarton_300x200x200.fbx", BagModel = "SmallCarton/SmallCarton.fbx";

        // ------------------------------------------------------------------ reference values (seconds, metres, m/s)

        /// <summary>Shuttle AS/RS aisle: levels, tote positions per rack side, the level pitch and the first level's height
        /// (tote base), the position pitch along the aisle and the front tote's centre off the aisle's centre line.</summary>
        public const int AsrsLevels = 12, AsrsPositions = 80;
        public const float LevelPitch = 0.45f, FirstLevel = 0.80f, PositionPitch = 0.50f, FrontDepth = 0.76f;
        /// <summary>Where the racking starts along the aisle (x), the level buffers' downstream place (x) and their offset
        /// from the aisle (z), the lifts' place (x) and the spurs' length.</summary>
        public const float RackStart = 2.0f, BufferX = 1.25f, BufferSide = 1.10f, LiftX = -0.6f, SpurLength = 4.0f;
        /// <summary>Tote transfer height (lift I/O, conveyors' roller top).</summary>
        public const float RollerTop = 0.85f;
        /// <summary>Shuttle: speed along the aisle (with its acceleration, a single cycle of about 22 s), arms in / out.</summary>
        public const float ShuttleSpeed = 3.0f, ArmSpeed = 1.0f, ShuttleTransfer = 4.0f;
        /// <summary>Lift: vertical speed, the settling time of a move and a tote's roll on / off the carriage.</summary>
        public const float LiftSpeed = 4.0f, LiftSettle = 1.0f, LiftTransfer = 1.5f;

        /// <summary>Tote conveyors: loop and spur speeds, a tote's zone (0.60 tote + 0.15) and the spur leg.</summary>
        public const float LoopSpeed = 1.0f, SpurSpeed = 0.6f, ToteLength = 0.60f, ToteGap = 0.15f, LegLength = 4.5f;
        /// <summary>The pop-up transfer module's length and the half width of a tote lane between its frames.</summary>
        public const float ModuleLength = 0.80f, LaneHalfWidth = 0.28f;
        /// <summary>A swap from a pre-place to a place 0.8 m along (goods-to-person, put wall, benches).</summary>
        public const float SwapTime = 1.7f;

        /// <summary>Goods-to-person: the triangular line time (min, mode, max).</summary>
        public static readonly float[] G2PLineTime = { 6f, 7f, 8f };
        /// <summary>Put wall: cells (14 × 5) and the uniform line time; the packing benches' triangular time.</summary>
        public const int PutWallCells = 70;
        public static readonly float[] PutLineTime = { 5f, 6f }, PackTime = { 40f, 48f, 60f };
        /// <summary>Single-line bench: a line and the order's packing.</summary>
        public const float SingleLineTime = 4f, SingleOrderTime = 24f;
        /// <summary>Decant: the uniform time per case (min, max).</summary>
        public static readonly float[] DecantTime = { 40f, 60f };

        /// <summary>Cross-belt sorter (the kit's): carrier pitch, speed, the loop's straights and curve radius, the chute
        /// pitch, chutes per straight and the induction's point on the first straight.</summary>
        public const float CarrierPitch = 0.70f, SorterSpeed = 1.5f, StraightLength = 16.10f, CurveRadius = 4.0107f, DeckHeight = 1.50f;
        public const float ChutePitch = 1.20f, InductionAt = 1.05f, FirstChuteAt = 2.45f;
        public const int ChutesPerStraight = 11;
        public static float SorterLoop => 2f * StraightLength + 2f * Mathf.PI * CurveRadius;

        /// <summary>Dispatch: routes (roll cages), parcels per cage, cages per trailer, the cut-offs and departures (clock times of the day).</summary>
        public const int Routes = 4, CageCapacity = 48, TrailerCages = 44;
        public static readonly double[] CutOffs = { 13.75 * 3600, 17.75 * 3600, 21.25 * 3600 };
        public static readonly double[] Departures = { 14.0 * 3600, 18.0 * 3600, 21.5 * 3600 };
        /// <summary>Cage staging: lanes, slots per lane, a cage's length and the gap between two.</summary>
        public const int StagingLanes = 2, StagingSlots = 7;
        public const float CageLength = 0.80f, CageGap = 0.03f;

        /// <summary>Waves: the first and last wave (hour of the day) and the orders per wave and route.</summary>
        public const int FirstWave = 7, LastWave = 19, MultiPerRoute = 10, SinglePerRoute = 8, BatchesPerSide = 6;

        // ------------------------------------------------------------------ the presets

        [SimuLeanPresetIcon(AsrsKit + "ToteShuttle.fbx")]
        [SimuLeanPresetDescription("Shuttle AS/RS aisle: 2 × 80 double-deep positions × 12 levels, a shuttle per level (3 m/s), " +
                                   "level buffers, double-load in / out lifts; called totes leave through its output.")]
        [MenuItem(Menu + SimuLeanRoles.Storage + "/Shuttle AS-RS Aisle", false, 50)]
        private static void AsrsMenu(MenuCommand cmd) => ShuttleAsrsAisle(cmd, "Shuttle AS-RS Aisle");

        [SimuLeanPresetIcon(ConveyorKit + "ConveyorKit_PopUpTransfer.fbx")]
        [SimuLeanPresetDescription("Tote spur module: a 1 m/s tote lane with a pop-up divert Transfer onto a 0.6 m/s in-spur (totes " +
                                   "whose dest names it) and a pop-up merge Transfer from the out-spur, the lane first.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Tote Spur Module", false, 51)]
        private static void SpurMenu(MenuCommand cmd) => ToteSpurModule(cmd, "Tote Spur Module");

        [SimuLeanPresetIcon(G2PModel)]
        [SimuLeanPresetDescription("Goods-to-person station: source totes swapped to PICK, batch totes on two PUT places by their " +
                                   "side label, lines 6-7-8 s, one leg in and out per place.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Tote Picking Station", false, 52)]
        private static void G2PMenu(MenuCommand cmd) => G2PStation(cmd, "Tote Picking Station");

        [SimuLeanPresetIcon(PutWallModel)]
        [SimuLeanPresetDescription("Put wall of 70 cells (lines 5–6 s, cell lights) fed by batch totes, complete orders held in " +
                                   "their cells until two packers carry them to two benches (40-48-60 s).")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Put Wall + Packing Benches", false, 53)]
        private static void PutWallMenu(MenuCommand cmd) => PutWall(cmd, "Put Wall");

        [SimuLeanPresetIcon(SingleBenchModel)]
        [SimuLeanPresetDescription("Single-line packing bench: batch totes swapped to its pick place, one order at a time (4 s a " +
                                   "line + 24 s to pack), the operator carries each bag to the outfeed.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Single Bench", false, 54)]
        private static void SingleBenchMenu(MenuCommand cmd) => SingleBench(cmd, "Single Bench");

        [SimuLeanPresetIcon(DecantModel)]
        [SimuLeanPresetDescription("Decant station: a pallet on the lift table unpacked one case at a time, each decanted into an " +
                                   "empty tote (40–60 s) that gets the case's stock; empty pallets stacked.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Decant Station", false, 55)]
        private static void DecantMenu(MenuCommand cmd) => DecantStation(cmd, "Decant Station");

        [SimuLeanPresetIcon(SorterKit + "CrossBeltSorter_Straight.fbx")]
        [SimuLeanPresetDescription("Cross-belt sorter: a 57.4 m loop of 82 carriers at 1.5 m/s, an induction, 22 chutes by the " +
                                   "parcels' route and a reject chute after 3 rounds; the carriers drawn moving.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Cross-Belt Sorter", false, 56)]
        private static void SorterMenu(MenuCommand cmd) => CrossBeltSorterPreset(cmd, "Cross-Belt Sorter");

        [SimuLeanPresetIcon(LevellerModel)]
        [SimuLeanPresetDescription("Dispatch dock: a roll cage per route released at the cut-offs, 2 staging lanes of 7 cages, " +
                                   "2 cage pushers, the trailer at its leveller leaving at the departures.")]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Dispatch Dock", false, 57)]
        private static void DockMenu(MenuCommand cmd) => DispatchDock(cmd, "Dispatch Dock");

        [SimuLeanPresetIcon(ToteModel)]
        [SimuLeanPresetDescription("Fulfilment waves: hourly waves 07–19 h of batches, multi-line and single-line orders with " +
                                   "their pick lines, route and cut-off, each waiting in its own queue.")]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Fulfilment Waves", false, 58)]
        private static void WavesMenu(MenuCommand cmd) => FulfilmentWaves(cmd, "Fulfilment Waves");

        // ================================================================== Shuttle AS/RS aisle

        /// <summary>
        /// One aisle of a shuttle AS/RS for totes, along +X from its lifts: a Storage System of two rack sides
        /// (<paramref name="positions"/> double-deep Lifo lanes per level along the aisle, <paramref name="levels"/> levels
        /// <see cref="LevelPitch"/> apart; lanes <c>A|B L&lt;level&gt;P&lt;position&gt;</c>, each lane's point where its
        /// shuttle stops), a shuttle per level (one Resource Team on Axes, members with <c>level = k</c>, the storage's
        /// requirement <c>level == lane.level</c>), per level an in-buffer (its I/O node: <c>inboundPerIoNode</c>) and an
        /// out-buffer (<c>reserveExit</c>, routing <c>item.level - 1</c>), and two double-load lifts (Dynamic Milk Runs,
        /// <c>oneStopPerTrip</c>) between the spurs and the buffers. A tote arriving on the in-spur without a level gets one in
        /// rotation; placed, it keeps the lane's level (<c>laneLabels</c>, <c>placementFilter</c>). The stored totes are
        /// published to the aisle's stock list (<c>publishTo</c>): a station that calls one (or a lane that pulls one)
        /// gets it through the out-buffer, the out-lift and the out-spur with its caller's name in <c>dest</c>.
        /// </summary>
        public static GameObject ShuttleAsrsAisle(MenuCommand cmd, string name, int levels = AsrsLevels, int positions = AsrsPositions)
        {
            levels = Math.Max(1, levels);
            positions = Math.Max(4, positions - positions % 4);   // whole rack bays of 4 positions
            var root = Root(cmd, name);
            var names = new Names();
            var points = Child(root.transform, "Points");

            var stock = new GameObject(names.Of(name + " Stock"));
            stock.transform.SetParent(root.transform, false);
            var list = stock.AddComponent<UnitySimList>();

            // the per-level points: where a level's shuttle takes a tote from its in-buffer and sets one on its out-buffer
            var inNodes = new UnityTransportNode[levels];
            var outNodes = new UnityTransportNode[levels];
            for (int k = 0; k < levels; k++)
            {
                float y = LevelHeight(k + 1);
                inNodes[k] = Node(points, names.Of($"{name} In L{k + 1:00}"), new Vector3(BufferX, y, 0f));
                outNodes[k] = Node(points, names.Of($"{name} Out L{k + 1:00}"), new Vector3(BufferX, y, 0f));
            }

            // a shuttle per level
            var shuttles = NewTeam(root.transform, names.Of(name + " Shuttles"), TeamTravel.Axes, Load(AsrsKit + "ToteShuttle.fbx"));
            shuttles.axisSpeed = new Vector3(ShuttleSpeed, ArmSpeed, ArmSpeed);   // a Physical team: m/s and s, converted at build
            shuttles.loadKeepsHeading = true;
            for (int k = 0; k < levels; k++)
                shuttles.members.Add(new ResourceMemberSpec
                {
                    name = $"{shuttles.TeamName}_L{k + 1:00}", properties = new List<string> { $"level = {k + 1}" },
                    homeNode = inNodes[k], loadTime = ShuttleTransfer, unloadTime = ShuttleTransfer,
                });

            // the racks
            var store = NewElement<UnityStorageSystem>(root.transform, names.Of(name + " Racks"), Vector3.zero);
            store.lanesParent = Child(store.transform, "Lanes");   // the grids are the lanes, not its children
            store.laneGrids.Clear();
            foreach (var (side, z) in new[] { ("A", FrontDepth), ("B", -FrontDepth) })
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = side + "L{y:2}P{x:2}", origin = new Vector3(RackStart + PositionPitch / 2f, FirstLevel, z),
                    countX = positions, pitchX = PositionPitch, countZ = 1, countY = levels, pitchY = LevelPitch, level = 1,
                    capacity = 2, access = AccessDiscipline.Lifo, properties = "side=" + (side == "A" ? "1" : "2"),
                });
            store.lanePoints = true;
            store.itemStackSeparation = 0f;   // the front tote of a double-deep lane drawn in its place
            store.location = inNodes[0];
            store.ioNodes = inNodes.Select((n, k) => new StorageIoNodeDefinition { node = n, side = (k + 1).ToString(CultureInfo.InvariantCulture) }).ToList();
            store.ioSideLabel = "level";
            store.inboundPerIoNode = true;
            store.inboundCapacity = 1;
            store.putAwayByTransport = true;
            store.placementFilter = "lane.level == item.level";
            store.laneLabels = new List<string> { "level" };
            store.locationPolicy = StoragePolicyKind.Score;
            store.placementScore = "-lane.distance";   // nearest its level's buffers
            store.retrievalScore = "-lane.distance";
            store.transportBy.team = shuttles;
            store.transportBy.requirements = new List<ResourceRequirementSpec>
                { new ResourceRequirementSpec { count = 1, query = ListQuerySpec.Decode("level == lane.level"), label = "its level's shuttle" } };
            store.reserveExit = true;
            store.outputStrategy.strategyType = OutputStrategyType.Expression;
            store.outputStrategy.routingExpression = "item.level - 1";
            store.publishTo = list;

            // the level buffers
            var inBuffers = new UnityQueue[levels];
            var outBuffers = new UnityQueue[levels];
            for (int k = 0; k < levels; k++)
            {
                float y = LevelHeight(k + 1);
                inBuffers[k] = Buffer(root.transform, names.Of($"{name} In Buffer L{k + 1:00}"), new Vector3(BufferX, y, BufferSide), 0f, inNodes[k]);
                inBuffers[k].nextElements.Add(store);
                outBuffers[k] = Buffer(root.transform, names.Of($"{name} Out Buffer L{k + 1:00}"), new Vector3(BufferX - PositionPitch * 1.5f, y, -BufferSide), 180f, outNodes[k]);
                store.nextElements.Add(outBuffers[k]);
            }

            // the spurs and the lifts
            var inSpur = NewElement<UnityQueue>(root.transform, names.Of(name + " In Spur"), new Vector3(LiftX - 1.0f, 0f, BufferSide));
            inSpur.capacity = (int)(SpurLength / (ToteLength + ToteGap));
            inSpur.entryLabels = new List<string>
                { $"level = (item.level ?? 0) > 0 ? item.level : stat('{inSpur.name}', 'input') % {levels} + 1" };
            var outSpur = NewElement<UnityQueue>(root.transform, names.Of(name + " Out Spur"), new Vector3(LiftX - 1.0f, 0f, -BufferSide));
            outSpur.capacity = inSpur.capacity;
            var inLift = Lift(root.transform, names, name + " In Lift", levels, new Vector3(LiftX, 0f, BufferSide));
            inLift.depotPickups.Add(inSpur);
            var outLift = Lift(root.transform, names, name + " Out Lift", levels, new Vector3(LiftX, 0f, -BufferSide));
            for (int k = 0; k < levels; k++)
            {
                string stop = LevelStop(k + 1);
                inLift.flows.Add(new UnityMilkRun.FlowSpec
                    { name = "Up " + stop, origin = inSpur, stop = stop, destination = inBuffers[k], filter = $"item.level == {k + 1}" });
                outLift.stops[k].pickups.Add(outBuffers[k]);
                outLift.flows.Add(new UnityMilkRun.FlowSpec { name = "Down " + stop, origin = outBuffers[k], stop = outLift.depotName, destination = outSpur });
            }

            AsrsStructure(Child(root.transform, "Structure"), levels, positions);
            Done(root);
            return root;
        }

        /// <summary>The height of a level's tote base (and its shuttle's deck).</summary>
        public static float LevelHeight(int level) => FirstLevel + LevelPitch * (level - 1);

        /// <summary>A lift stop's name: the level it serves.</summary>
        public static string LevelStop(int level) => "L" + level.ToString("00", CultureInfo.InvariantCulture);

        // a double-load lift: a Dynamic Milk Run of capacity 2, one level per trip, its I/O at the spur (the depot) and a stop per
        // level, its legs the vertical travel; its carriage a team of one
        private static UnityMilkRun Lift(Transform root, Names names, string name, int levels, Vector3 at)
        {
            var team = NewTeam(root, names.Of(name + " Carriage"), TeamTravel.Abstract, null);
            team.members.Add(new ResourceMemberSpec { name = team.TeamName + "_1", loadTime = LiftTransfer, unloadTime = LiftTransfer });
            var lift = NewElement<UnityMilkRun>(root, names.Of(name), at);
            lift.transportBy.team = team;
            lift.tourMode = MilkRunTourMode.Dynamic;
            lift.capacity = 2;
            lift.policy = MilkRunDynamicPolicy.FillThenDeliver;
            lift.fillTimeout = 0f;
            lift.originAccess = MilkRunOriginAccess.Any;
            lift.oneStopPerTrip = true;
            lift.carrierView = MilkRunCarrierView.OnBoard;
            lift.vehicleView = MilkRunVehicleView.ModelPart;   // the model's Carriage rises and falls; the totes on its places
            lift.vehiclePart = "Carriage";
            lift.vehicleVerticalOnly = true;
            lift.depotName = "IO";
            lift.symmetricLegs = true;
            var heights = new List<(string stop, float h)> { (lift.depotName, RollerTop) };
            for (int k = 1; k <= levels; k++)
            {
                lift.stops.Add(new UnityMilkRun.StopSpec { name = LevelStop(k) });
                heights.Add((LevelStop(k), LevelHeight(k)));
            }
            for (int i = 0; i < heights.Count; i++)
                for (int j = i + 1; j < heights.Count; j++)
                    lift.legs.Add(new UnityMilkRun.LegSpec
                    {
                        from = heights[i].stop, to = heights[j].stop,
                        time = Constant(Mathf.Abs(heights[i].h - heights[j].h) / LiftSpeed + LiftSettle),
                    });
            Model(lift.transform, AsrsKit + "ToteLift.fbx", Vector3.zero, 0f);
            return lift;
        }

        // a level buffer of two totes on its roller conveyor (the LevelBuffer model; its downstream place at the element)
        private static UnityQueue Buffer(Transform root, string name, Vector3 at, float yaw, UnityTransportNode node)
        {
            var q = NewElement<UnityQueue>(root, name, at, yaw);
            q.capacity = 2;
            q.location = node;
            var model = Model(q.transform, AsrsKit + "LevelBuffer.fbx", Vector3.zero, 0f);
            if (model != null) q.itemPosition = FindDeep(model.transform, "Place_2");
            return q;
        }

        // the kit's racking (static): a bay per 4 positions on both sides, the rails, the lift zone and the row ends
        private static void AsrsStructure(Transform parent, int levels, int positions)
        {
            int bays = positions / 4;
            Model(parent, AsrsKit + "LiftZone_Bay.fbx", new Vector3(RackStart - 1.75f, 0f, 0f), 90f);
            for (int b = 0; b < bays; b++)
            {
                float x = RackStart + 2f * b;
                // the kit's aisle runs along its Z: turned a quarter so it runs along +X; side B faces the aisle from −Z
                Model(parent, AsrsKit + "ToteRack_Bay.fbx", new Vector3(x, 0f, -(FrontDepth - 0.31f)), 90f);
                Model(parent, AsrsKit + "ToteRack_Bay.fbx", new Vector3(x + 2f, 0f, FrontDepth - 0.31f), -90f);
                Model(parent, AsrsKit + "Aisle_Rails.fbx", new Vector3(x, 0f, 0f), 90f);
            }
            float end = RackStart + 2f * bays;
            Model(parent, AsrsKit + "ToteRack_End.fbx", new Vector3(end, 0f, -(FrontDepth - 0.31f)), 90f);
            Model(parent, AsrsKit + "ToteRack_End.fbx", new Vector3(end, 0f, FrontDepth - 0.31f), -90f);
        }

        // ================================================================== Tote spur module

        /// <summary>
        /// A tote lane with a spur: the lane in (1 m/s) ends at a pop-up divert — a Transfer (0.80 × 0.56 m, one tote at a
        /// time, a lift for the side move) — onto the in-spur (0.6 m/s, +Z) for a tote whose <c>dest</c> names it while it
        /// has room (its count, never <c>free</c>); the out-spur comes back through a pop-up merge Transfer that takes the lane
        /// first (its input priority). Each lane ends on its Transfer's port. Routing reads the in-spur's name: renamed, update
        /// the divert's expression.
        /// </summary>
        public static GameObject ToteSpurModule(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            float divertX = ModuleLength / 2f, mergeAt = 2f * ModuleLength, mergeX = mergeAt + ModuleLength / 2f;
            int laneMax = (int)(3f / (ToteLength + ToteGap)), legMax = (int)(LegLength / (ToteLength + ToteGap));

            var laneIn = ToteLane(root.transform, names.Of(name + " Lane In"), new Vector3(0f, 0f, 0f), 0f, 3f, LoopSpeed, laneMax);
            var divert = Module(root.transform, names.Of(name + " Divert"), new Vector3(divertX, 0f, 0f));
            var laneMid = ToteLane(root.transform, names.Of(name + " Lane Mid"), new Vector3(mergeAt, 0f, 0f), 0f, mergeAt - ModuleLength, LoopSpeed, 1);
            var merge = Module(root.transform, names.Of(name + " Merge"), new Vector3(mergeX, 0f, 0f));
            var laneOut = ToteLane(root.transform, names.Of(name + " Lane Out"), new Vector3(mergeAt + ModuleLength + 3f, 0f, 0f), 0f, 3f, LoopSpeed, laneMax);
            // the spur legs, along +Z from the divert's left side (in) and back to the merge's (out)
            var spurIn = ToteLane(root.transform, names.Of(name + " Spur In"), new Vector3(divertX, 0f, LaneHalfWidth + LegLength), -90f, LegLength, SpurSpeed, legMax);
            var spurOut = ToteLane(root.transform, names.Of(name + " Spur Out"), new Vector3(mergeX, 0f, LaneHalfWidth), 90f, LegLength, SpurSpeed, legMax);

            laneIn.nextElements.Add(divert);
            divert.nextElements.AddRange(new SElement[] { laneMid, spurIn });
            divert.ports = new List<TransferPort>
            {
                new TransferPort { element = laneIn, output = false, heading = 0f, width = 2f * LaneHalfWidth },
                new TransferPort { element = laneMid, output = true, heading = 0f, width = 2f * LaneHalfWidth },
                new TransferPort { element = spurIn, output = true, heading = -90f, width = 2f * LaneHalfWidth },   // out to the left, +Z
            };
            divert.outputStrategy.strategyType = OutputStrategyType.Expression;
            // one tote at a time on the module: the spur's count is all that holds a place on it
            divert.outputStrategy.routingExpression = $"item.dest == '{spurIn.name}' && content('{spurIn.name}') < {legMax} ? 1 : 0";
            laneMid.nextElements.Add(merge);
            spurOut.nextElements.Add(merge);
            merge.nextElements.Add(laneOut);
            merge.ports = new List<TransferPort>
            {
                new TransferPort { element = laneMid, output = false, heading = 0f, width = 2f * LaneHalfWidth },
                new TransferPort { element = spurOut, output = false, heading = 90f, width = 2f * LaneHalfWidth },   // in from the left, travelling −Z
                new TransferPort { element = laneOut, output = true, heading = 0f, width = 2f * LaneHalfWidth },
            };
            merge.inputStrategy.priority = new List<SElement> { laneMid };   // the lane first: the spur merges into its gaps
            divert.RebuildBody();
            merge.RebuildBody();
            Done(root);
            return root;
        }

        // a pop-up transfer module (the kit's 0.80 × 0.56 m) centred at `at`, its run along +X at the roller top, the lane's speed
        private static UnityTransfer Module(Transform root, string name, Vector3 at)
        {
            var t = NewElement<UnityTransfer>(root, name, at);
            t.moduleLength = ModuleLength;
            t.moduleWidth = 2f * LaneHalfWidth;
            t.bedHeight = RollerTop;
            t.speed = Speed(LoopSpeed);
            t.liftTime = Constant(global::SimuLean.Transfer.DefaultLiftTime);
            return t;
        }

        // a transfer's Delay: one tote for its time, drawn along its path (entry, the path's inner points, exit)
        private static void Transfer(UnityDelay d, float seconds, List<Vector3> path, Vector3 entry, Vector3 exit)
        {
            d.capacity = 1;
            d.delayStrategy = Constant(seconds);
            d.itemView = DelayItemView.Conveyor;
            if (path.Count >= 2) { entry = path[0]; exit = path[path.Count - 1]; }
            Socket(d.transform, "Way_In", entry);
            Socket(d.transform, "Way_Out", exit);
            d.conveyor.waypoints = path.Count > 2 ? path.GetRange(1, path.Count - 2) : new List<Vector3>();
        }

        // a tote conveyor: a Length-Limited Lane at a speed with a tote's zone (count limit), its rollers along it; at = its exit
        private static UnityLengthLimitedQueue ToteLane(Transform root, string name, Vector3 at, float yaw, float length, float speed, int maxItems)
        {
            var lane = NewElement<UnityLengthLimitedQueue>(root, name, at, yaw);
            lane.laneLengths = new List<float> { length };
            lane.speed = Speed(speed);
            lane.defaultItemLength = ToteLength;
            lane.gap = ToteGap;
            lane.maxItems = Math.Max(1, maxItems);
            lane.itemHeight = RollerTop;
            var rollers = new GameObject("Rollers");
            rollers.transform.SetParent(lane.transform, false);
            var r = rollers.AddComponent<UnityRollerConveyor>();
            r.width = 2f * LaneHalfWidth;
            r.bedHeight = RollerTop;
            r.FitTo(length, 0f);
            return lane;
        }

        // ================================================================== G2P station

        /// <summary>
        /// A goods-to-person station over six tote legs: the source totes come up the source in-leg to <c>PreSource</c> and a
        /// swap (a Delay of 1.7 s with <c>reserveExit</c>) brings each to PICK (<c>SourceSocket</c>) once the stock port has room;
        /// the batch totes come up their legs to <c>PreBatchA</c> / <c>PreBatchB</c> and a swap each brings them to PUT A
        /// (<c>StockSocket_0</c>) / PUT B (<c>StockSocket_1</c>) — the cell their <c>side</c> label (0 / 1) names
        /// (<c>cellLabel</c>). The Picking Station (source-container mode, one source at a time, two open orders, lines
        /// triangular 6-7-8 s) sends a source back down its out-leg and each complete batch down its side's out-leg
        /// (routing <c>item.side</c>). Calls: set <c>callAhead</c> (10), <c>callFrom</c> (the storage's stock list),
        /// <c>callTo</c> and <c>waitingOrders</c> when it is wired to a storage.
        /// </summary>
        public static GameObject G2PStation(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            var station = Station<UnityPickingStation>(root.transform, names.Of(name + " Picking"), Vector3.zero, ("G2P station", G2PModel));
            var model = station.GetComponent<StationModel>().Instance;
            Vector3 Place(string socket, float x) => SocketAt(model, socket, root.transform, new Vector3(x, RollerTop, 0f));
            Vector3 preA = Place("PreBatchA", 2.0f), putA = Place("StockSocket_0", 1.2f), pick = Place("SourceSocket", 0.4f),
                    preSource = Place("PreSource", -0.4f), putB = Place("StockSocket_1", -1.2f), preB = Place("PreBatchB", -2.0f);

            station.sourceContainers = true;
            station.faces = 1;
            station.stockCapacity = 1;
            station.openOrders = 2;
            station.cellLabel = "side";
            station.cellLights = true;
            station.lineTime = Triangular(G2PLineTime);
            station.delayStrategy = Constant(0);
            station.transportOrders = false;
            station.returnLeftovers = true;
            station.callAhead = 0;
            station.callOrdersAhead = 0;

            int legMax = (int)(LegLength / (ToteLength + ToteGap));
            // the source: in-leg to PreSource, the swap to PICK, out-leg from PICK
            var sourceIn = Leg(root.transform, names.Of(name + " Source In"), preSource, true, legMax + 1);
            var sourceSwap = Swap(root.transform, names.Of(name + " Source Swap"), preSource, pick);
            sourceIn.nextElements.Add(sourceSwap);
            station.stockSources.Add(sourceSwap);
            var sourceOut = Leg(root.transform, names.Of(name + " Source Out"), pick, false, legMax);
            station.returnsDestinations.Add(sourceOut);
            // the batches: in-leg to the pre-place, the swap to its PUT place, out-leg from it
            station.outputStrategy.strategyType = OutputStrategyType.Expression;
            station.outputStrategy.routingExpression = "item.side";
            foreach (var (side, pre, put) in new[] { ("A", preA, putA), ("B", preB, putB) })
            {
                var batchIn = Leg(root.transform, names.Of($"{name} Batch In {side}"), pre, true, 4);
                var swap = Swap(root.transform, names.Of($"{name} Batch Swap {side}"), pre, put);
                batchIn.nextElements.Add(swap);
                swap.nextElements.Add(station);
                station.nextElements.Add(Leg(root.transform, names.Of($"{name} Batch Out {side}"), put, false, 4));
            }
            Done(root);
            return root;
        }

        // a station leg along Z behind the front row: in = from +Z to its end at the place (flow −Z), out = from the place to +Z
        private static UnityLengthLimitedQueue Leg(Transform root, string name, Vector3 place, bool towardsFront, int maxItems)
        {
            var floor = new Vector3(place.x, 0f, place.z);
            return towardsFront
                ? ToteLane(root, name, floor, 90f, LegLength, SpurSpeed, maxItems)
                : ToteLane(root, name, floor + new Vector3(0f, 0f, LegLength), -90f, LegLength, SpurSpeed, maxItems);
        }

        // a swap: a Delay of one tote for 1.7 s from a pre-place to the place 0.8 m along, starting only when the next element
        // has a place reserved for it (reserveExit)
        private static UnityDelay Swap(Transform root, string name, Vector3 from, Vector3 to, float yaw = 0f)
        {
            var d = NewElement<UnityDelay>(root, name, new Vector3(from.x, 0f, from.z), yaw);
            d.reserveExit = true;
            Transfer(d, SwapTime, new List<Vector3>(), d.transform.InverseTransformPoint(root.TransformPoint(from)),
                     d.transform.InverseTransformPoint(root.TransformPoint(to)));
            return d;
        }

        // ================================================================== Put wall + packing benches

        /// <summary>
        /// A put wall (the <c>PutWall</c> model, 14 × 5 cells) as a Picking Station whose sources are the batch totes
        /// (<c>subItemStock</c>: their pieces count as stock), swapped from the in-leg's pre-place to the pick place in front of
        /// the wall (1.7 s, <c>reserveExit</c>), with 70 open orders (lines uniform 5–6 s, oldest order first) and
        /// <c>cellLights</c> on. A complete order leaves at once into the hidden queue <c>Done</c> and keeps its cell — still
        /// drawn there, its complete light on — until a packer collects it (<c>holdCellUntil</c>); two packers carry the orders
        /// to the two multi-line benches behind the wall (a Multi-Server of 2, triangular 40-48-60 s, the packers'), and
        /// each carton slides off the bench (push-off, 2 s) to the carton line, the scene's. The orders come to the wall's
        /// order queue (from the waves).
        /// </summary>
        public static GameObject PutWall(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            var wall = Station<UnityPickingStation>(root.transform, names.Of(name), Vector3.zero, ("Put wall", PutWallModel));
            const float presentZ = -1.85f;
            var pre = new Vector3(-0.4f, RollerTop, presentZ);
            var pick = new Vector3(0.4f, RollerTop, presentZ);
            var pickPlace = Socket(root.transform, name + " Pick Place", pick);
            wall.itemPosition = pickPlace;
            wall.sourceContainers = true;
            wall.subItemStock = true;
            wall.stockCapacity = 1;
            wall.openOrders = PutWallCells;
            wall.openOrderRule = OpenOrderRule.OldestOrder;
            wall.lineTime = Uniform(PutLineTime[0], PutLineTime[1]);
            wall.delayStrategy = Constant(0);
            wall.transportOrders = false;
            wall.returnLeftovers = true;
            wall.cellLights = true;

            // the batch totes: in-leg along +X in front of the wall, the swap to the pick place, the out-leg on along +X
            var batchIn = ToteLane(root.transform, names.Of(name + " Batch In"), new Vector3(pre.x, 0f, presentZ), 0f, 3.2f, SpurSpeed, 4);
            var swap = Swap(root.transform, names.Of(name + " Swap"), pre, pick);
            batchIn.nextElements.Add(swap);
            wall.stockSources.Add(swap);
            wall.returnsDestinations.Add(ToteLane(root.transform, names.Of(name + " Batch Out"), new Vector3(pick.x + 3.2f, 0f, presentZ), 0f, 3.2f, SpurSpeed, 4));

            // the orders: waiting (hidden) in front of the wall, complete ones held in their cells until a packer collects them
            var orders = HiddenQueue(root.transform, names.Of(name + " Orders"), new Vector3(-4f, 0f, 0f), 10000);
            orders.nextElements.Add(wall);
            var done = HiddenQueue(root.transform, names.Of(name + " Done"), new Vector3(0f, 0f, 0.6f), PutWallCells);
            wall.nextElements.Add(done);
            wall.holdCellUntil = done;

            // the packers and their benches behind the wall (+Z), each carton pushed off onto the line behind the benches
            var packers = OperatorTeam(root.transform, names.Of(name + " Packers"), 2, new Vector3(0f, 0f, 1.5f));
            done.transportBy.team = packers;
            var pack = NewElement<UnityMultiServer>(root.transform, names.Of(name + " Pack"), new Vector3(0f, 0f, 2.4f));
            pack.capacity = 2;
            pack.delayStrategy = Triangular(PackTime);
            pack.processBy.team = packers;
            Model(pack.transform, BenchModel, new Vector3(-1.5f, 0f, 0f), 0f);
            Model(pack.transform, BenchModel, new Vector3(1.5f, 0f, 0f), 0f);
            done.nextElements.Add(pack);
            var pushOff = NewElement<UnityDelay>(root.transform, names.Of(name + " Push-Off"), new Vector3(0f, 0f, 3.5f));
            pushOff.capacity = 2;
            pushOff.delayStrategy = Constant(2);
            pack.nextElements.Add(pushOff);
            ItemModelOnExit(root.transform, names.Of(name + " Carton"), pack, CartonModel);
            Done(root);
            return root;
        }

        // ================================================================== Single bench

        /// <summary>
        /// A single-line packing bench (<c>PackingBenchSingle</c>): batch totes come up the leg on its left and a swap brings
        /// each to the pick place (1.7 s, <c>reserveExit</c>); a Picking Station of one open order picks the order's line from
        /// the batch tote (<c>subItemStock</c>, 4 s) and packs it (24 s); the bag waits on the worktop until the bench's
        /// operator carries it to the outfeed behind (the T-S line's, the scene's). The orders wait (hidden) at the bench.
        /// </summary>
        public static GameObject SingleBench(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            var bench = Station<UnityPickingStation>(root.transform, names.Of(name), Vector3.zero, ("Single-line bench", SingleBenchModel));
            var pre = new Vector3(-1.3f, RollerTop, -0.4f);
            var pick = new Vector3(-1.3f, RollerTop, 0.4f);
            bench.itemPosition = Socket(root.transform, name + " Pick Place", pick);
            bench.sourceContainers = true;
            bench.subItemStock = true;
            bench.stockCapacity = 1;
            bench.openOrders = 1;
            bench.lineTime = Constant(SingleLineTime);
            bench.delayStrategy = Constant(SingleOrderTime);
            bench.transportOrders = false;
            bench.returnLeftovers = true;

            // the batch totes along +Z on the bench's left: in-leg, swap, out-leg
            var batchIn = ToteLane(root.transform, names.Of(name + " Batch In"), new Vector3(pre.x, 0f, pre.z), -90f, 3.2f, SpurSpeed, 4);
            var swap = Swap(root.transform, names.Of(name + " Swap"), pre, pick, -90f);   // the swap runs along +Z
            batchIn.nextElements.Add(swap);
            bench.stockSources.Add(swap);
            bench.returnsDestinations.Add(ToteLane(root.transform, names.Of(name + " Batch Out"), new Vector3(pick.x, 0f, pick.z + 3.2f), -90f, 3.2f, SpurSpeed, 4));

            var orders = HiddenQueue(root.transform, names.Of(name + " Orders"), new Vector3(1.5f, 0f, 0f), 10000);
            orders.nextElements.Add(bench);
            var operators = OperatorTeam(root.transform, names.Of(name + " Operator"), 1, new Vector3(-0.8f, 0f, -0.75f));
            var bag = NewElement<UnityQueue>(root.transform, names.Of(name + " Bag"), new Vector3(-0.45f, 0f, 0f));
            bag.capacity = 1;
            bag.transportBy.team = operators;
            bench.nextElements.Add(bag);
            var outfeed = NewElement<UnityQueue>(root.transform, names.Of(name + " Outfeed"), new Vector3(0f, 0f, 1.4f));
            outfeed.capacity = 6;
            bag.nextElements.Add(outfeed);
            ItemModelOnExit(root.transform, names.Of(name + " Bag Look"), bench, BagModel);
            Done(root);
            return root;
        }

        // ================================================================== Decant station

        /// <summary>
        /// A decant station (<c>DecantStation</c> model) with its pallet place on a lift table (<c>PalletLiftTable</c>, a
        /// Line-Side Unpacker handing out one case per pull; the empty pallet to a stack) and the decanter who carries each
        /// case to the case bed: a Combiner with the empty tote as its main input (swapped from the pre-place to the fill
        /// place, 1.0 s, <c>reserveExit</c>) and one case as its component, uniform 40–60 s, the case vanishing into the
        /// tote (<c>MainOnly</c>), which gets the case's units on its <c>stock_&lt;sku&gt;</c> (<c>stockFromComponents</c>)
        /// and leaves down the out-leg. The pallets come to the pallet place (from staging, the scene's).
        /// </summary>
        public static GameObject DecantStation(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            var decant = Station<UnityCombiner>(root.transform, names.Of(name), Vector3.zero, ("Decant station", DecantModel));
            var model = decant.GetComponent<StationModel>().Instance;
            Vector3 fill = SocketAt(model, "ToteSocket", root.transform, new Vector3(0.40f, RollerTop, -0.25f));
            Vector3 pre = SocketAt(model, "PreTote", root.transform, new Vector3(1.20f, RollerTop, -0.25f));
            decant.requirements = new[] { 1 };
            decant.stockFromComponents = true;
            decant.delayStrategy = Uniform(DecantTime[0], DecantTime[1]);
            decant.visualMode = UnityCombiner.VisualMode.MainOnly;
            if (model != null) decant.itemPosition = FindDeep(model.transform, "ToteSocket");

            // the empty totes: in-leg from +Z to the pre-place, the swap −X to the fill place; the full tote out to +Z
            var toteIn = Leg(root.transform, names.Of(name + " Tote In"), pre, true, 3);
            var swap = NewElement<UnityDelay>(root.transform, names.Of(name + " Tote Swap"), new Vector3(pre.x, 0f, pre.z), 180f);
            swap.reserveExit = true;
            Transfer(swap, 1.0f, new List<Vector3>(), new Vector3(0f, RollerTop, 0f), new Vector3(pre.x - fill.x, RollerTop, 0f));
            toteIn.nextElements.Add(swap);
            swap.nextElements.Add(decant);
            decant.nextElements.Add(Leg(root.transform, names.Of(name + " Tote Out"), fill, false, 3));

            // the pallet on its lift table in front (−Z), unpacked one case at a time; the decanter carries the case
            var decanter = OperatorTeam(root.transform, names.Of(name + " Decanter"), 1, new Vector3(-0.15f, 0f, -0.85f));
            var pallet = NewElement<UnityLineSideUnpacker>(root.transform, names.Of(name + " Pallet Place"), new Vector3(-0.15f, 0f, -2.25f));
            pallet.capacity = 1;
            pallet.transportBy.team = decanter;
            Model(pallet.transform, LiftTableModel, Vector3.zero, 0f);
            pallet.nextElements.Add(decant);
            var empties = NewElement<UnityQueue>(root.transform, names.Of(name + " Empty Pallets"), new Vector3(-2.2f, 0f, -2.25f));
            empties.capacity = 15;
            empties.layoutMode = QueueLayoutMode.Stack;
            pallet.emptiesDestination = empties;
            decant.inputOrder = new List<SElement> { swap, pallet };
            Done(root);
            return root;
        }

        // ================================================================== Cross-belt sorter

        /// <summary>
        /// A cross-belt sorter built by <see cref="CrossBeltSorter.AddTo"/> (one build path): its ring lanes (Length-Limited
        /// Lanes with carriers: pitch 0.70 m, 1.5 m/s, cut at the induction and the chutes), its 22 chutes (Delays of 3, 2.5 s,
        /// admitting <c>item.route == k</c>) and the reject chute (after 3 rounds or no destination), laid on the kit's loop —
        /// two straights of 7 + 1 pieces and two curves, 57.4 m, 82 carriers — with the induction on the first straight. Each
        /// piece's carriers move with the ring (<see cref="CarrierChainView"/> bound to the induction lane); a parcel rides
        /// the straights with its carrier (the lanes over a curve do not draw theirs: a lane is drawn straight) and slides down
        /// its chute's path. Feed the induction; connect each chute on (its roll cage).
        /// </summary>
        public static GameObject CrossBeltSorterPreset(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            float loop = SorterLoop, halfTurn = Mathf.PI * CurveRadius;
            // ring positions from the induction (0); the loop's own coordinate s from the first straight's start
            float RingAt(float s) => Mod(s - InductionAt, loop);
            var spec = new CrossBeltSorterSpec
            {
                Name = names.OfGroup(name + " Ring", p => Enumerable.Range(0, 100).Select(i => $"{p}_Ring{i:00}")), RingLength = loop, CarrierPitch = CarrierPitch, Speed = Speed(SorterSpeed), Phase = 0,
                ChuteTime = Seconds(2.5), RejectTime = Seconds(2.5),
            };
            var chuteAt = new List<float>();
            for (int k = 0; k < ChutesPerStraight; k++) chuteAt.Add(FirstChuteAt + ChutePitch * k);
            for (int k = 0; k < ChutesPerStraight; k++) chuteAt.Add(StraightLength + halfTurn + FirstChuteAt - InductionAt + ChutePitch * k);
            for (int k = 0; k < chuteAt.Count; k++)
                spec.Chutes.Add(new SorterOutlet(RingAt(chuteAt[k]), names.Of($"{name} Chute {k + 1:00}"), (k + 1).ToString(CultureInfo.InvariantCulture)));
            float rejectAt = 2f * StraightLength + halfTurn - 1.0f;
            spec.RejectPosition = RingAt(rejectAt);
            spec.RejectName = names.Of(name + " Reject");
            var cfg = new SimulationConfig();
            var layout = CrossBeltSorter.AddTo(cfg, spec);

            // the elements as the engine built them, each where its exit (a lane) or its point (a chute) is on the loop
            var built = new Dictionary<string, SElement>();
            foreach (var e in cfg.Elements)
            {
                if (e.Type == "LengthLimitedQueue")
                {
                    var s = e.SettingsAs<LengthLimitedQueueSettings>();
                    int i = layout.Ring.IndexOf(e.Id);
                    float start = i == 0 ? 0f : (float)SortedPoints(layout, cfg)[i - 1];
                    float length = (float)s.LaneLengths[0];
                    var (exit, heading) = OnLoop(InductionAt + start + length, loop);
                    var lane = NewElement<UnityLengthLimitedQueue>(root.transform, e.Id, exit, heading);
                    lane.laneLengths = new List<float> { length };
                    lane.speed = (float)s.Speed;
                    lane.entryPitch = (float)s.EntryPitch;
                    lane.entryPhase = (float)s.EntryPhase;
                    lane.gap = (float)s.Gap;
                    lane.defaultItemLength = CarrierPitch;
                    lane.itemHeight = DeckHeight;
                    lane.entryLabels = e.Get<List<string>>("entryLabels", null) ?? new List<string>();
                    // a lane over a curve would be drawn as a straight line off the loop: its parcels are not drawn
                    if (CrossesCurve(InductionAt + start, length, loop))
                    {
                        var label = lane.gameObject.AddComponent<UnityElementLabel>();
                        label.text = "";
                        label.hideItems = true;
                    }
                    built[e.Id] = lane;
                }
                else if (e.Type == "Delay")
                {
                    var s = e.SettingsAs<DelaySettings>();
                    float at = e.Id == layout.RejectChute ? rejectAt : chuteAt[layout.Chutes.IndexOf(e.Id)];
                    var (point, heading) = OnLoop(at, loop);
                    // the chute out of the loop: on its right, the kit's chute leaving along its own +X
                    var chute = NewElement<UnityDelay>(root.transform, e.Id, point, heading + 90f);
                    chute.capacity = s.Capacity;
                    chute.delayStrategy = Constant(0);
                    chute.delayStrategy.constantValue = s.DelayStrategy?.ConstantValue ?? Seconds(2.5);
                    chute.inputStrategy.strategyType = InputStrategyType.Condition;
                    chute.inputStrategy.condition = e.Get<string>("inputStrategy.condition", "");
                    chute.itemView = DelayItemView.Conveyor;
                    Model(chute.transform, SorterKit + "CrossBeltSorter_Chute.fbx", Vector3.zero, 0f);
                    built[e.Id] = chute;
                }
            }
            foreach (var e in cfg.Elements)
                if (built.TryGetValue(e.Id, out var se))
                    foreach (string p in e.Get<List<string>>("inputStrategy.priority", null) ?? new List<string>())
                        if (built.TryGetValue(p, out var first)) se.inputStrategy.priority.Add(first);
            foreach (var c in cfg.Connections)
                if (built.TryGetValue(c.SourceId, out var from) && built.TryGetValue(c.TargetId, out var to)) from.nextElements.Add(to);

            // the induction: the parcels ride its scan arch, curve and synchronising belt onto a free carrier
            var induction = NewElement<UnityDelay>(root.transform, names.Of(name + " Induction"), Vector3.zero);
            induction.capacity = 2;
            induction.delayStrategy = Constant(2.7f / 1.2f);
            induction.itemView = DelayItemView.Conveyor;
            var inductionModel = Model(induction.transform, SorterKit + "CrossBeltSorter_Induction.fbx", Vector3.zero, 0f);
            var join = inductionModel != null ? FindDeep(inductionModel.transform, "Path_4") : null;
            Vector3 joinAt = join != null ? induction.transform.InverseTransformPoint(join.position) : Vector3.zero;
            induction.transform.localPosition = new Vector3(InductionAt, 0f, -CarrierPitch / 2f) - new Vector3(joinAt.x, 0f, joinAt.z);
            induction.nextElements.Add(built[layout.Induction]);

            // the kit's pieces round the loop, each moving its carriers with the ring
            var ring = (UnityLengthLimitedQueue)built[layout.Induction];
            var kit = Child(root.transform, "Loop");
            float sAt = 0f;
            foreach (bool second in new[] { false, true })
            {
                for (int k = 0; k < 8; k++)
                {
                    bool filler = k == 7;
                    float len = filler ? 1.40f : 2.10f;
                    var (p, h) = OnLoop(sAt, loop);
                    var piece = Model(kit, SorterKit + (filler ? "CrossBeltSorter_Filler.fbx" : "CrossBeltSorter_Straight.fbx"), new Vector3(p.x, 0f, p.z), h);
                    Chain(piece, ring, RingAt(sAt), CarrierChainView.Shape.Straight);
                    sAt += len;
                }
                var (cp, ch) = OnLoop(sAt, loop);
                var curve = Model(kit, SorterKit + "CrossBeltSorter_Curve.fbx", new Vector3(cp.x, 0f, cp.z), ch);
                Chain(curve, ring, RingAt(sAt), CarrierChainView.Shape.Curve);
                sAt += halfTurn;
            }
            Done(root);
            return root;
        }

        // the ring's cut points in order (chutes and reject), from the engine's layout
        private static List<double> SortedPoints(CrossBeltSorterLayout layout, SimulationConfig cfg)
        {
            var pts = new List<double>();
            double at = 0;
            foreach (string lane in layout.Ring)
            {
                var s = cfg.Elements.First(e => e.Id == lane).SettingsAs<LengthLimitedQueueSettings>();
                at += s.LaneLengths[0];
                pts.Add(at);
            }
            return pts;
        }

        // a point of the loop at s (from the first straight's start) and the heading of travel there (yaw, degrees): the first
        // straight along +X, a left half-turn, the second straight along −X, a left half-turn back
        private static (Vector3 point, float yaw) OnLoop(float s, float loop)
        {
            s = Mod(s, loop);
            float half = Mathf.PI * CurveRadius, w = 2f * CurveRadius;
            if (s <= StraightLength) return (new Vector3(s, 0f, 0f), 0f);
            s -= StraightLength;
            if (s <= half)
            {
                float a = s / CurveRadius;   // turned left by a about (L, 0, R)
                return (new Vector3(StraightLength + CurveRadius * Mathf.Sin(a), 0f, CurveRadius - CurveRadius * Mathf.Cos(a)), -a * Mathf.Rad2Deg);
            }
            s -= half;
            if (s <= StraightLength) return (new Vector3(StraightLength - s, 0f, w), 180f);
            s -= StraightLength;
            float b = s / CurveRadius;
            return (new Vector3(-CurveRadius * Mathf.Sin(b), 0f, CurveRadius + CurveRadius * Mathf.Cos(b)), 180f - b * Mathf.Rad2Deg);
        }

        private static bool CrossesCurve(float from, float length, float loop)
        {
            float half = Mathf.PI * CurveRadius;
            float[] curves = { StraightLength, 2f * StraightLength + half };
            foreach (float c in curves)
                for (float s = 0f; s < length + 0.5f; s += 0.5f)
                {
                    float at = Mod(from + Mathf.Min(s, length), loop);   // its end point too
                    if (at > c + 1e-3f && at < c + half - 1e-3f) return true;
                }
            return false;
        }

        private static void Chain(GameObject piece, UnityLengthLimitedQueue ring, float ringPosition, CarrierChainView.Shape shape)
        {
            if (piece == null) return;
            var view = piece.AddComponent<CarrierChainView>();
            view.ring = ring;
            view.ringPosition = ringPosition;
            view.shape = shape;
            view.pitch = CarrierPitch;
            view.speed = Speed(SorterSpeed);
            view.radius = CurveRadius;
            view.curveCentre = new Vector3(0f, DeckHeight, CurveRadius);
        }

        private static float Mod(float x, float m) => ((x % m) + m) % m;

        // ================================================================== Dispatch dock

        /// <summary>
        /// A dispatch dock: a Stacker of a roll cage per route (<c>ByKey</c> on <c>route</c>, 48 parcels a cage, stacked from
        /// the cage's floor 0.174 m up, a partial cage released when blocked) released at the cut-offs by an <c>AtTimes</c>
        /// reaction (13:45, 17:45, 21:15); the cage pushers (2, 1.0 m/s, the <c>CagePusher</c> look) push each released cage
        /// into a free slot of the staging lanes (2 slot lanes of 7 cages reached from the side: <c>slotLane</c>,
        /// <c>Side</c>, a node per slot) and from there onto the trailer at the leveller; the trailer (a gated Queue on its
        /// deck) leaves at the departures (14:00, 18:00, 21:30: a reaction releases its cages to the departed sink). Feed the
        /// cages from the sorter's chutes.
        /// </summary>
        public static GameObject DispatchDock(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            var points = Child(root.transform, "Points");
            var pushers = NewTeam(root.transform, names.Of(name + " Cage Pushers"), TeamTravel.Straight, Load(PusherModel));
            pushers.speed = 1.0f;
            pushers.units = ResourceUnits.Physical;
            pushers.AddMembers(2);
            foreach (var m in pushers.members) { m.loadTime = 5f; m.unloadTime = 5f; }   // Physical: seconds

            // a roll cage per route along +X, the parcels stacking in it
            var cages = NewElement<UnityStacker>(root.transform, names.Of(name + " Cages"), Vector3.zero);
            cages.positionCount = Routes;
            cages.capacity = CageCapacity;
            cages.selectionRule = StackSelectionRule.ByKey;
            cages.keyLabel = "route";
            cages.releasePartialWhenBlocked = true;
            cages.stackType = "RollCage";
            cages.stackBaseHeight = 0.174f;
            cages.positionAnchors.Clear();
            for (int k = 0; k < Routes; k++)
            {
                var at = new Vector3(1.2f * k, 0f, 0f);
                var cage = Model(cages.transform, CageModel, at, 0f);
                cages.positionAnchors.Add(cage != null ? cage.transform : Socket(cages.transform, $"Cage {k + 1}", at));
                cages.positionNodes.Add(Node(points, names.Of($"{name} Cage {k + 1}"), at + new Vector3(0f, 0f, -1.2f)));
            }
            cages.transportBy.team = pushers;
            Reaction(root.transform, names.Of(name + " Cut-offs"), CutOffs, cages, "");

            // the staging lanes: slot lanes of cages along +X, reached from the walkway on their −Z side
            var staging = NewElement<UnityLengthLimitedQueue>(root.transform, names.Of(name + " Staging"), new Vector3(10f, 0f, 3f));
            float laneLength = StagingSlots * (CageLength + CageGap) - CageGap;
            staging.laneLengths = Enumerable.Repeat(laneLength, StagingLanes).ToList();
            staging.speed = 0f;
            staging.slotLane = true;
            staging.slotAccess = SlotLaneAccess.Side;
            staging.defaultItemLength = CageLength;
            staging.gap = CageGap;
            staging.laneSpacing = 0.9f;
            staging.itemHeight = 0f;
            for (int lane = 0; lane < StagingLanes; lane++)
                for (int slot = 0; slot < StagingSlots; slot++)
                    staging.slotNodes.Add(Node(points, names.Of($"{name} Slot {lane + 1}.{slot + 1}"),
                        new Vector3(10f - CageLength / 2f - slot * (CageLength + CageGap), 0f, 3f - lane * 0.9f - 0.45f)));   // on the walkway beside its lane
            var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/SimuLean.Unity/Art/Floor/LaneMarking.mat");
            for (int lane = 0; lane < StagingLanes; lane++)   // a marking per lane, in lane order
            {
                var marking = new GameObject("Marking " + (lane + 1));
                marking.transform.SetParent(staging.transform, false);
                var paint = marking.AddComponent<UnityLaneMarking>();
                if (material != null) marking.GetComponent<MeshRenderer>().sharedMaterial = material;
                paint.FitTo(laneLength, lane * staging.laneSpacing);
            }
            cages.nextElements.Add(staging);
            staging.transportBy.team = pushers;

            // the dock: the leveller at the door (+X out of the building) and the trailer on the yard 1.20 m below
            const float door = 12f;
            Model(root.transform, LevellerModel, new Vector3(door, 0f, 3f), 0f);
            var trailerModel = Model(root.transform, TrailerModel, new Vector3(door + 2.6f + 6.93f, -1.20f, 3f), 90f);
            var trailer = HiddenQueue(root.transform, names.Of(name + " Trailer"), new Vector3(door + 3.5f, 0f, 3f), TrailerCages);
            trailer.GetComponent<UnityElementLabel>().hideItems = false;
            trailer.GetComponent<UnityElementLabel>().text = "{n} cages loaded";
            trailer.gated = true;
            if (trailerModel != null) trailer.itemPosition = FindDeep(trailerModel.transform, "Deck");
            trailer.location = Node(points, names.Of(name + " Door"), new Vector3(door + 1.5f, 0f, 3f));
            staging.nextElements.Add(trailer);
            var departed = NewElement<UnitySink>(root.transform, names.Of(name + " Departed"), new Vector3(door + 18f, 0f, 3f));
            trailer.nextElements.Add(departed);
            Reaction(root.transform, names.Of(name + " Departures"), Departures, trailer, TrailerCages.ToString(CultureInfo.InvariantCulture));
            Done(root);
            return root;
        }

        // a clock reaction releasing an element (a Stacker's open cages, a gated queue's items) at the given times of the day
        private static void Reaction(Transform root, string name, double[] times, SElement target, string value)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var r = go.AddComponent<UnityReaction>();
            r.signal = SignalKind.AtTimes;
            r.atTimes = times.Select(t => (double)Seconds(t)).ToArray();
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.Release, target = target, value = value });
        }

        // ================================================================== Fulfilment waves

        /// <summary>
        /// The work of a fulfilment day as three sources on schedules, each with its inline table and its own hidden queue
        /// (unlimited): hourly waves from 07:00 to 19:00 of batch totes (<c>Batches</c>: 6 per side of one goods-to-person
        /// station, <c>station</c>, <c>side</c> 0 / 1, their pick lines <c>pick_&lt;SKU&gt;</c>), multi-line orders
        /// (<c>Multi-Line Orders</c>: 10 per route, the put wall <c>wall</c> A / B, two lines) and single-line orders
        /// (<c>Single-Line Orders</c>: 8 per route, the <c>bench</c>, one line), each order with its <c>route</c> (1–4) and
        /// <c>cutoff</c> (the first cut-off 90 min after its wave, else the next day's first). SKUs and routes as the other
        /// presets'. Route the queues on to the stations, the walls and the benches.
        /// </summary>
        public static GameObject FulfilmentWaves(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var names = new Names();
            string[] skus = IntralogisticsPresets.Skus;
            var batches = new Table();
            var multi = new Table();
            var single = new Table();
            for (int hour = FirstWave; hour <= LastWave; hour++)
            {
                double t = hour * 3600.0;
                int w = hour - FirstWave;
                double cutoff = CutOffs.FirstOrDefault(c => c >= t + 5400.0);
                if (cutoff <= 0) cutoff = 86400.0 + CutOffs[0];
                for (int side = 0; side < 2; side++)
                    batches.Add(t, "BATCH", BatchesPerSide, ("station", "1"), ("side", Num(side)), Lines(skus, w + side, 2, 3));
                for (int route = 1; route <= Routes; route++)
                {
                    multi.Add(t, "ORDER", MultiPerRoute, ("wall", route % 2 == 1 ? "A" : "B"), ("route", Num(route)), ("cutoff", Num(Seconds(cutoff))),
                              Lines(skus, w + route, 2, 1));
                    single.Add(t, "SINGLE", SinglePerRoute, ("bench", Num((route - 1) % 4 + 1)), ("route", Num(route)), ("cutoff", Num(Seconds(cutoff))),
                               Lines(skus, w + route, 1, 1));
                }
            }
            WaveSource(root.transform, names, name, "Batches", batches, ToteModel, new Vector3(0f, 0f, 0f));
            WaveSource(root.transform, names, name, "Multi-Line Orders", multi, OrderModel, new Vector3(0f, 0f, -3f));
            WaveSource(root.transform, names, name, "Single-Line Orders", single, BagModel, new Vector3(0f, 0f, -6f));
            Done(root);
            return root;
        }

        private static void WaveSource(Transform root, Names names, string preset, string kind, Table table, string model, Vector3 at)
        {
            var src = NewElement<UnitySource>(root, names.Of(preset + " " + kind), at);
            src.mode = SourceMode.Schedule;
            src.createLabels = new List<string>();
            var item = Load(model);
            if (item != null) src.itemPrefab = item;
            var holder = new GameObject(FreeTableName(src.name + " table"));
            holder.transform.SetParent(src.transform, false);
            var data = holder.AddComponent<UnityDataTable>();
            data.source = DataSourceKind.Inline;
            data.Rows = table.Columns;
            src.dataTable = data;
            var waiting = HiddenQueue(root, names.Of(preset + " " + kind + " Waiting"), at + new Vector3(2f, 0f, 0f), 100000);
            src.nextElements.Add(waiting);
        }

        // a table of schedule rows: Time, Name, Q and the label columns (every row has every column)
        private sealed class Table
        {
            public readonly Dictionary<string, List<string>> Columns = new Dictionary<string, List<string>>();
            private int rows;

            public void Add(double time, string kind, int q, params object[] labels)
            {
                Set("Time", Num(Seconds(time)));
                Set("Name", kind);
                Set("Q", Num(q));
                foreach (var l in labels)
                {
                    if (l is ValueTuple<string, string> one) Set(one.Item1, one.Item2);
                    else if (l is IEnumerable<(string, string)> many) foreach (var (k, v) in many) Set(k, v);
                }
                rows++;
                foreach (var c in Columns.Values) while (c.Count < rows) c.Add("0");
            }

            private void Set(string column, string value)
            {
                if (!Columns.TryGetValue(column, out var list)) Columns[column] = list = Enumerable.Repeat("0", rows).ToList();
                list.Add(value);
            }
        }

        // an order's pick lines: `lines` SKUs in rotation from `first`, `qty` each; the other SKUs 0
        private static List<(string, string)> Lines(string[] skus, int first, int lines, int qty)
        {
            var l = new List<(string, string)>();
            for (int i = 0; i < skus.Length; i++)
            {
                bool picked = ((i - first) % skus.Length + skus.Length) % skus.Length < lines;
                l.Add(("pick_" + skus[i], picked ? Num(qty) : "0"));
            }
            return l;
        }

        // ================================================================== helpers

        // the names a preset gives: unique among the elements, teams, nodes and lists of the open scenes and its own
        private sealed class Names
        {
            private readonly HashSet<string> taken;

            public Names()
            {
                taken = new HashSet<string>(UnityCompat.FindAll<SElement>(true).Where(e => e != null).Select(e => e.name));
                taken.UnionWith(UnityCompat.FindAll<UnityResourceTeam>(true).Where(t => t != null).Select(t => t.TeamName));
                taken.UnionWith(UnityCompat.FindAll<UnityTransportNode>(true).Where(n => n != null).Select(n => n.NodeId));
                taken.UnionWith(UnityCompat.FindAll<UnitySimList>(true).Where(l => l != null).Select(l => l.ListName));
                taken.UnionWith(UnityCompat.FindAll<UnityReaction>(true).Where(r => r != null).Select(r => r.name));
            }

            /// <summary>A prefix none of whose names (<paramref name="members"/> of it) is taken: names an engine helper
            /// derives from one prefix (a sorter's <c>&lt;prefix&gt;_RingNN</c>) are unique only when every one of them is free.</summary>
            public string OfGroup(string wanted, Func<string, IEnumerable<string>> members)
            {
                string n = wanted;
                for (int k = 2; taken.Contains(n) || members(n).Any(taken.Contains); k++) n = $"{wanted} {k}";
                taken.Add(n);
                taken.UnionWith(members(n));
                return n;
            }

            public string Of(string wanted)
            {
                string n = wanted;
                for (int k = 2; taken.Contains(n); k++) n = $"{wanted} {k}";
                taken.Add(n);
                return n;
            }
        }

        private static GameObject Root(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            return root;   // registered for undo once complete (Done)
        }

        // the preset is complete: one undo step, and selected (the window's Place takes the selection as the created object)
        private static void Done(GameObject root)
        {
            Undo.RegisterCreatedObjectUndo(root, "Create " + root.name);
            Selection.activeObject = root;
        }

        private static T NewElement<T>(Transform parent, string name, Vector3 at, float yaw = 0f) where T : SElement
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return LibraryPresets.AddElement<T>(go);
        }

        // an element on its station model, with the state view
        private static T Station<T>(Transform parent, string name, Vector3 at, (string label, string path) model) where T : SElement
        {
            var element = NewElement<T>(parent, name, at);
            LibraryPresets.AddModel(element.gameObject, model);
            element.gameObject.AddComponent<MachineStateView>();
            return element;
        }

        private static UnityResourceTeam NewTeam(Transform parent, string name, TeamTravel travel, GameObject look)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var team = go.AddComponent<UnityResourceTeam>();
            team.travel = travel;
            team.units = ResourceUnits.Physical;
            team.memberPrefab = look;
            return team;
        }

        // a team of operators walking at their kind's speed (the operator look), standing at `at` when free
        private static UnityResourceTeam OperatorTeam(Transform parent, string name, int members, Vector3 at)
        {
            var kind = LibraryPresets.KindOf("operator");
            var team = NewTeam(parent, name, TeamTravel.Straight, null);
            team.transform.localPosition = at;
            LibraryPresets.ApplyLook(team, kind);
            team.speed = kind != null ? kind.Speed : 1.2f;
            team.AddMembers(members);
            return team;
        }

        // a queue whose items are counted, not drawn (orders waiting, complete orders held in their cells)
        private static UnityQueue HiddenQueue(Transform parent, string name, Vector3 at, int capacity)
        {
            var q = NewElement<UnityQueue>(parent, name, at);
            q.capacity = capacity;
            var label = q.gameObject.AddComponent<UnityElementLabel>();
            label.text = "{n} waiting";
            label.hideItems = true;
            return q;
        }

        // the look of what leaves an element (a carton off the bench, a bag): a view-only reaction
        private static void ItemModelOnExit(Transform root, string name, SElement source, string model)
        {
            var asset = Load(model);
            if (asset == null) return;
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var r = go.AddComponent<UnityReaction>();
            r.signal = SignalKind.ItemExited;
            r.sources.Add(source);
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemModel, model = asset });
        }

        private static UnityTransportNode Node(Transform parent, string id, Vector3 at)
        {
            var go = new GameObject(id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            return go.AddComponent<UnityTransportNode>();
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static Transform Socket(Transform parent, string name, Vector3 at)
        {
            var t = Child(parent, name);
            t.localPosition = at;
            return t;
        }

        // a static model of the library under the parent (null, with a warning, when the library does not have it)
        private static GameObject Model(Transform parent, string path, Vector3 at, float yaw)
        {
            var asset = LibraryModels.LoadOrWarn(path, "fulfilment presets");
            if (asset == null)
            {
                return null;
            }
            var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            model.transform.SetParent(parent, false);
            model.transform.localPosition = at;
            model.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * asset.transform.localRotation;
            model.transform.localScale = asset.transform.localScale;
            return model;
        }

        // a socket of a station model in the frame of `frame`, else the fallback
        private static Vector3 SocketAt(Transform model, string socket, Transform frame, Vector3 fallback)
        {
            var t = model != null ? FindDeep(model, socket) : null;
            return t != null ? frame.InverseTransformPoint(t.position) : fallback;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static GameObject Load(string path) => LibraryModels.Load(path);

        // a data table name no table of the open scenes has (tables are found by name)
        private static string FreeTableName(string wanted)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<UnityDataTable>(true).Where(t => t != null).Select(t => t.TableName));
            if (!taken.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        private static double UnitSeconds()
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            return clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
        }

        // seconds in the scene clock's unit; a speed in m/s as metres per clock unit
        private static float Seconds(double seconds) => (float)(seconds / UnitSeconds());
        private static float Speed(double metresPerSecond) => (float)(metresPerSecond * UnitSeconds());

        private static RandomProcessConfig Constant(double seconds)
            => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = Seconds(seconds) };

        private static RandomProcessConfig Uniform(double min, double max)
            => new RandomProcessConfig { strategyType = RandomProcessType.Uniform, uniformMin = Seconds(min), uniformMax = Seconds(max) };

        private static RandomProcessConfig Triangular(float[] t)
            => new RandomProcessConfig
            {
                strategyType = RandomProcessType.Triangular, triangularMin = Seconds(t[0]), triangularMode = Seconds(t[1]), triangularMax = Seconds(t[2]),
            };

        private static string Num(double x) => x.ToString("R", CultureInfo.InvariantCulture);
    }
}
