using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Signals;
using SimuLean.Storage;
using SimuLean.Transport;
using SimuLean.Intralogistics;

namespace SimuLean.Testing
{
    // The e-commerce fulfilment centre showcase as a headless reference model: a four-aisle shuttle AS/RS feeding a tote
    // loop with six goods-to-person stations, two put walls and four single-line benches, a cross-belt sorter into cages,
    // decanting fed by pallet trucks from the receiving doors, cage pushers to the dispatch doors. Synthetic data only
    // (fixed seeds). Time unit: seconds; distances in metres. World frame: +X along the tote loop's out-leg (west → east),
    // +Z from the docks (z 0) to the AS/RS front (north).
    public static partial class ReferenceModels
    {
        /// <summary>The horizon of <c>fulfilment_centre</c> in the regression net (no warm-up): two and a half hours keep
        /// every piece working — calls through the AS/RS output and its lifts, the six stations with both put places, the put
        /// walls and benches, the sorter, the first full cages pushed to their staging slots and trailers, decanting with its
        /// pallet trucks — while the suites that run every reference model stay fast. The design point (5 h, 1 h warm-up) and
        /// the late-wave day run on demand.</summary>
        public const double FulfilmentCentreGateHorizon = 2.5 * 3600;

        /// <summary>
        /// The e-commerce fulfilment centre at its design point (560 orders / h, 1 150 lines / h; 55 % single-line orders).
        /// <b>Orders</b>: waves every 30 min (280 orders at the design point; with <paramref name="day"/> the 06:00–22:00
        /// profile with cut-offs at 14:00, 18:00 and 21:30, each cut-off's last two waves released 75 / 60 min before it)
        /// from three schedule tables — batch headers, multi-line and single-line orders — over 600 SKUs (A 1–90: 65 % of the
        /// lines, B 91–240: 25 %, C 241–600: 10 %), lines grouped into batch totes of ≤ 12 units per (wall or bench, station).
        /// <b>AS/RS</b>: four aisles of 2 × 12 levels × 80 lanes, two totes deep (13 800 totes of one SKU each at the start,
        /// ABC-zoned, the label records of the tables <c>ASRS a Stock</c>), a level-bound shuttle per level (team
        /// <c>Shuttles a</c>, <c>level</c> property), an in- and an out-buffer of two places per level, double-load in- and
        /// out-lifts (dynamic milk runs, one level per trip) between the spurs and the buffers; the stock published to
        /// <c>ToteStock</c>, calls and pulls delivered through the storage's output with the caller stamped (<c>dest</c>).
        /// <b>Tote loop</b>: a racetrack of pop-up transfer modules (Transfers: one tote at a time, 0.8 s through, 1.5 s
        /// sideways with the lift, the run first at a merge; corners of 1.2 s), in-diverts into the spurs, the decant U, the
        /// put-wall and bench legs, six stations on the return leg each with a source leg of six (diverted into on its count;
        /// a full leg sends the tote round, counted per destination after the divert) and two batch legs; a cap of 140 totes
        /// on the loop for the spur and decant merges; 90 batch totes in a pool.
        /// <b>Stations</b>: goods-to-person, two batch totes open (PUT places 0 / 1, the batch's <c>side</c>), one-tote index
        /// lanes of 1.7 s into each work position, ten source totes called ahead; put walls of 70 cells (a complete
        /// order keeps its cell until it leaves <c>Done</c>, packed by cut-off), single benches of 40 open orders, both
        /// picking the pieces of the batch totes, their returned totes routed by the station. <b>Carton line</b>: Transfer
        /// junctions (0.6 s through, 1.2 s from a bench) and the V merge. <b>Sorter</b>: a cross-belt loop of 57.4 m, 82
        /// carriers 0.70 apart at 1.5 m/s, 22 chutes into cages of 48 (a chute takes nothing while its full cage waits for the pusher), the reject
        /// chute after three rounds or no destination, rework back to the induction. <b>Receiving</b>: a base-stock
        /// replenisher per door (15 pallets at the start, a truckload of 15 in the pipeline, unloading 07:00–15:00), two
        /// pallet trucks under traffic to two slot lanes of 15 per door (one fills while the other empties) and to the
        /// line-side unpacker; decanting puts a case's units into an emptied tote. <b>Dispatch</b>: a pusher per sorter side
        /// to two slot lanes of 8 cages per door and the trailer; with <paramref name="day"/> loading windows before each
        /// cut-off and every cage released 15 min before it.
        /// </summary>
        public static SimulationConfig FulfilmentCentre(double horizon = 5 * 3600, double warmup = 3600, bool day = false)
            => new FulfilmentCentreBuilder(horizon, warmup, day).Build();

        private sealed class FulfilmentCentreBuilder
        {
            private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
            private const int Stations = 6, Benches = 4, Chutes = 22, Skus = 600, Aisles = 4, Levels = 12, LaneRows = 80;
            private const double ToteLen = 0.6, ToteGap = 0.15, Mod = 0.8, SourceLeg = 4.88;
            private const string Ctl = "PoolQ";   // holds the loop counter (loop, loopmax, loopsum, loopn)

            // geometry (design layout + the scene errata), metres
            private static readonly double[] AisleX = { 6.6, 10.2, 13.8, 17.4 }, DoorsIn = { 28, 32, 36, 40 }, DoorsOut = { 52, 56, 60, 64 },
                                             WallX = { 32.5, 43.2 }, BenchX = { 52.6, 56.2, 59.8, 63.4 }, StationX = { 58.8, 53.2, 47.6, 42.0, 36.4, 30.8 };
            private const double LiftZ = 43.9, BufferZ = 42.125, LOutZ = 48.7, LRetZ = 50.1, LoopWX = 3.6, LoopEX = 67.0, PreSourceZ = 45.2,
                                 UWX = 25.0, UEX = 26.4, UEnd = 42.0, UXZ = 35.3, UYZ = 36.7,
                                 TmEnd = 49.549, VTop = 41.62, MergeZ = 38.326, TsStart = 53.036, Incline = 3.06, IndArch = 0.36,
                                 SorterW = 53.125 - 0.0107, SorterE = 61.125 + 0.0107, Carrier = 0.85, ChuteRun = 2.0, CageDepth = 0.8,
                                 InductionZ = 32.43, SorterZ1 = 17.5, EastStraightStart = 27.53, RingLength = 57.40, PushZ = 10.85;
            private static readonly string[] WallName = { "A", "B" };

            private readonly double horizon, warmup;
            private readonly bool day;
            private readonly double putLeg = LOutZ - PreSourceZ - 0.28;   // the put walls' / benches' legs from the out-leg
            private readonly SimulationConfig c;
            private readonly List<string> onLegs = new List<string>(), offLegs = new List<string>();   // the racetrack's merge / divert legs

            public FulfilmentCentreBuilder(double horizon, double warmup, bool day)
            {
                this.horizon = horizon;
                this.warmup = day ? 0 : warmup;
                this.day = day;
                c = New(101, horizon);
            }

            private static string N(double v) => v.ToString("0.###", Inv);
            private static string I(int v) => v.ToString(Inv);
            private static string Sku(int j) => "S" + j.ToString("0000", Inv);
            private static char ClassOf(int j) => j <= 90 ? 'A' : j <= 240 ? 'B' : 'C';

            public SimulationConfig Build()
            {
                c.WarmupTime = warmup;
                c.StartDateTime = "2026-01-05 06:00";   // a Monday; t = 0 at 06:00 (the unloading windows read the calendar)
                c.Network = new NetworkConfig { NodeCapacity = 1, SegmentCapacity = 1 };
                var orders = day ? Orders(DayWaves(), 7002) : Orders(StationaryWaves(), 7001);

                c.Tables.Add(new DataTableConfig { Name = "PickLines", Source = DataSourceKind.Inline, Columns = orders.PickLines });
                var batches = El("Batches", "Source");
                batches.Set("mode", "Schedule"); batches.Set("arrivalsTable", orders.Batches);
                Route(batches, "item.station - 1");
                Add(c, batches);
                var multi = El("MultiOrders", "Source");
                multi.Set("mode", "Schedule"); multi.Set("arrivalsTable", orders.Multi);
                Route(multi, "item.wall - 1");
                Add(c, multi);
                var singles = El("SingleOrders", "Source");
                singles.Set("mode", "Schedule"); singles.Set("arrivalsTable", orders.Single);
                Route(singles, "item.bench - 1");
                Add(c, singles);

                AsRs();
                StationsAndPacking();
                Loop();
                Receiving();
                CartonLineAndSorter();
                Dispatch();
                Kpis();
                return c;
            }

            // ── elements ─────────────────────────────────────────────────────

            private ElementConfig Lane(string id, double length, double speed, int maxItems = 0, double itemLen = ToteLen, double gap = ToteGap)
            {
                var e = El(id, "LengthLimitedQueue");
                var s = e.SettingsAs<LengthLimitedQueueSettings>();
                s.LaneLengths = new[] { Math.Max(length, itemLen) };
                s.Gap = gap; s.DefaultItemLength = itemLen; s.LengthLabel = "tlen"; s.Speed = speed;
                s.MaxItems = maxItems > 0 ? maxItems : (int)Math.Max(1, Math.Floor((Math.Max(length, itemLen) + gap) / (itemLen + gap)));
                s.AcceptOversizeOnEmptyLane = true; s.MoveUpAtSpeed = true;
                Add(c, e);
                return e;
            }

            // a station's index lane: one tote, which takes the given time to move into the work position
            private const double SwapLen = 0.85;
            private ElementConfig Swap(string id, double time) => Lane(id, SwapLen, SwapLen / time, 1);

            // a pop-up transfer module: one tote at a time, its time from the legs it takes (a lift where the heading turns);
            // the headings and legs are laid once its connections are known (LayTransfer)
            private ElementConfig TransferModule(string id, double liftTime, double speed = 1.0)
            {
                var e = El(id, "Transfer");
                var s = e.SettingsAs<TransferSettings>();
                s.Speed = speed;
                s.LiftTime = SamplerSettings.Constant(liftTime);
                Add(c, e);
                return e;
            }

            // a Transfer's headings and legs per connection: a side input / output turns 90° (the lift) and takes its own leg
            private ElementConfig LayTransfer(string id, Func<string, bool> sideIn, Func<string, bool> sideOut, double leg, double sideLeg,
                                              out List<string> ins, out List<string> outs)
            {
                var e = c.Elements.First(x => x.Id == id);
                var s = e.SettingsAs<TransferSettings>();
                ins = c.Connections.Where(x => x.TargetId == id).Select(x => x.SourceId).ToList();
                outs = c.Connections.Where(x => x.SourceId == id).Select(x => x.TargetId).ToList();
                s.InputHeadings = ins.Select(f => sideIn(f) ? 90.0 : 0.0).ToArray();
                s.InputLegs = ins.Select(f => sideIn(f) ? sideLeg : leg).ToArray();
                s.OutputHeadings = outs.Select(t => sideOut(t) ? 90.0 : 0.0).ToArray();
                s.OutputLegs = outs.Select(t => sideOut(t) ? sideLeg : leg).ToArray();
                return e;
            }

            private ElementConfig Delay(string id, string time, int capacity)
            {
                var e = El(id, "Delay");
                var s = e.SettingsAs<DelaySettings>();
                s.DelayStrategy = SamplerSettings.Parse(time);
                s.Capacity = capacity;
                Add(c, e);
                return e;
            }

            private static void Admit(ElementConfig e, string condition)
            {
                e.Set("inputStrategy.strategyType", "Condition");
                e.Set("inputStrategy.condition", condition);
            }

            private static void Route(ElementConfig e, string expression)
            {
                e.Set("outputStrategy.strategyType", "Expression");
                e.Set("outputStrategy.routingExpression", expression);
            }

            private static void Prop(ElementConfig e, string name, double value)
            {
                var s = e.Settings;
                if (s.Properties == null) s.Properties = new List<PropertySettings>();
                s.Properties.Add(new PropertySettings { Name = name, Kind = PropertyValueKind.Number, Value = value });
            }

            private void Node(string id, double x, double y, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, y, z));
            private void Spur(string a, string b) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, true, TrackType.TravelPath));
            private void Way(string a, string b) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, TrackType.TravelPath));

            private ReactionConfig Reaction(string id, SignalKind signal, IEnumerable<string> sources, string condition, params ReactionActionSettings[] actions)
            {
                var r = new ReactionConfig(id, sources.ToArray());
                r.Settings.Signal = signal; r.Settings.Condition = condition; r.Settings.Actions = actions.ToList();
                c.Reactions.Add(r);
                return r;
            }

            private static ReactionActionSettings SetProp(string target, string name, string value, string onlyIf = null)
                => new ReactionActionSettings { Kind = ReactionActionKind.SetElementProperty, Target = target, Name = name, Value = value, OnlyIf = onlyIf };

            private static string Sum(string what, IEnumerable<string> els) => "(" + string.Join(" + ", els.Select(e => $"stat('{e}', '{what}')")) + ")";

            private static string StockSum(int first, int last)
            {
                var sb = new StringBuilder("(");
                for (int j = first; j <= last; j++) { if (j > first) sb.Append(" + "); sb.Append("(item.stock_").Append(Sku(j)).Append(" ?? 0)"); }
                return sb.Append(')').ToString();
            }

            // ── AS/RS: per aisle a storage of 24 × 80 lanes two deep, a shuttle per level, level buffers, two lifts ──

            private static double LevelY(int n) => 0.80 + 0.45 * (n - 1);

            // a lift's trip between the spur (0.85) and a level: 4 m/s, 5 m/s² (trapezoid, or triangle when short)
            private static double LiftTime(int n)
            {
                double d = Math.Abs(LevelY(n) - 0.85), v = 4, a = 5;
                return d < v * v / a ? 2 * Math.Sqrt(d / a) : d / v + v / a;
            }

            private void AsRs()
            {
                c.Lists.Add(new ListConfig { Id = "ToteStock", Name = "ToteStock" });
                var stock = InitialStock(501);
                for (int a = 1; a <= Aisles; a++)
                {
                    string A = I(a);
                    double ax = AisleX[a - 1];
                    Node("IO " + A, ax, 0.85, LiftZ);
                    c.Tables.Add(stock[a - 1]);
                    var st = El("ASRS " + A, "StorageSystem");
                    var ss = st.SettingsAs<StorageSystemSettings>();
                    ss.LaneGrids = new List<StorageLaneGridSettings>();
                    foreach (char side in new[] { 'W', 'E' })
                        ss.LaneGrids.Add(new StorageLaneGridSettings
                        {
                            Pattern = side + "{y:2}_{z:2}", X = ax + (side == 'W' ? -1.07 : 1.07), Y = LevelY(1), Z = 1.95,
                            CountX = 1, CountY = Levels, PitchY = 0.45, CountZ = LaneRows, PitchZ = 0.5, Level = 1,
                            Capacity = 2, Access = AccessDiscipline.Lifo,
                        });
                    ss.LanePoints = true;
                    ss.LocationPolicy = "Score"; ss.RelocationPolicy = "Score";
                    ss.PlacementScore = "item.class == 'A' ? 100 - lane.distance + (lane.count == 1 && top.class == 'C' ? 5 : 0) : " +
                                        "(item.class == 'B' ? 60 - abs(lane.distance - 15) : 20 + lane.distance - 10 * lane.count)";
                    ss.RetrievalScore = "(top.id == item.id ? 100 : 0) + lane.z / 10";
                    ss.ScorePulls = true;
                    ss.PlacementFilter = "lane.level == item.level";
                    ss.LaneLabels = new List<string> { "level" };
                    ss.IoNodes = new List<StorageIoNodeSettings>();
                    ss.IoSideLabel = "level";
                    ss.PutAwayByTransport = true; ss.InboundCapacity = 1; ss.InboundPerIoNode = true;
                    ss.PublishTo = "ToteStock";
                    ss.ContentsFrom = $"ASRS {A} Stock";
                    ss.ReserveExit = true;
                    st.Set("location", "IO " + A);
                    st.Set("transportBy.team", "Shuttles " + A);
                    st.Set("transportBy.requirements", new List<RequirementSettings> { RequirementSettings.Of(1, "level == lane.level") });
                    Route(st, "item.level - 1");
                    var team = new ResourceTeamConfig
                    {
                        Id = "Shuttles " + A, Name = "Shuttles " + A, Travel = TravelKind.Axes, Units = ResourceUnits.Physical,
                        AxisSpeed = new[] { 20.0, 20.0, 4.0 }, AxisAccel = new[] { 0.0, 0.0, 2.0 },
                    };
                    var inPickups = new List<MilkRunPickupSettings> { MilkRunPickupSettings.Of("IO", "InSpur " + A) };
                    var inFlows = new List<MilkRunFlowSettings>();
                    var outPickups = new List<MilkRunPickupSettings>();
                    var outFlows = new List<MilkRunFlowSettings>();
                    var stops = new List<MilkRunStopSettings>();
                    var inLegs = new List<MilkRunLegSettings>();
                    var outLegs = new List<MilkRunLegSettings>();
                    for (int n = 1; n <= Levels; n++)
                    {
                        string L = I(n), ib = $"IB {A}.{L}", ob = $"OB {A}.{L}";
                        Node(ib, ax - 1.10, LevelY(n), BufferZ);
                        Node(ob, ax + 1.10, LevelY(n), BufferZ);
                        ss.IoNodes.Add(StorageIoNodeSettings.Of(ib, L));
                        var ibq = Queue(ib, 2); ibq.Set("location", ib); Add(c, ibq);
                        var obq = Queue(ob, 2); obq.Set("location", ob); Add(c, obq);
                        Connect(c, ib, "ASRS " + A);
                        team.Members.Add(new ResourceMemberConfig
                        {
                            Name = $"Shuttle {A}.{L}", HomeNode = ib, LoadTime = 3.5, UnloadTime = 3.5, Properties = new List<string> { "level = " + L },
                        });
                        stops.Add(MilkRunStopSettings.Of("L" + L, "", null));
                        inFlows.Add(MilkRunFlowSettings.Of("up " + L, "InSpur " + A, "L" + L, ib, 0, null, null, "item.level == " + L));
                        outPickups.Add(MilkRunPickupSettings.Of("L" + L, ob));
                        outFlows.Add(MilkRunFlowSettings.Of("down " + L, ob, "OUT", "OutSpur " + A));
                        inLegs.Add(MilkRunLegSettings.Of("IO", "L" + L, SamplerSettings.Constant(Math.Round(LiftTime(n), 3))));
                        outLegs.Add(MilkRunLegSettings.Of("OUT", "L" + L, SamplerSettings.Constant(Math.Round(LiftTime(n), 3))));
                    }
                    Add(c, st);
                    c.ResourceTeams.Add(team);
                    for (int n = 1; n <= Levels; n++) Connect(c, "ASRS " + A, $"OB {A}.{I(n)}");

                    // the spurs between the loop and the lifts; a tote off the out-spur is a source tote of this aisle
                    double spur = LOutZ - LiftZ - 0.45 - 0.28;
                    Lane("InSpur " + A, spur, 0.6, 5);
                    var outSpur = Lane("OutSpur " + A, spur, 0.6, 5);
                    outSpur.Set("exitLabels", new List<string> { "tl = now()", "kind = 'src'", "aisle = " + A });
                    Add(c, Lift("InLift " + A, "Lift In " + A, "IO", stops, inPickups, inFlows, inLegs));
                    Add(c, Lift("OutLift " + A, "Lift Out " + A, "OUT", stops, outPickups, outFlows, outLegs));
                    foreach (string t in new[] { "Lift In " + A, "Lift Out " + A })
                    {
                        var lift = new ResourceTeamConfig { Id = t, Name = t };
                        lift.Members.Add(new ResourceMemberConfig { Name = t + " car", LoadTime = 1.5, UnloadTime = 1.5 });
                        c.ResourceTeams.Add(lift);
                    }
                }
            }

            // a double-load lift: a dynamic milk run between its depot (the spur) and the level stops, one level per trip
            private static ElementConfig Lift(string id, string team, string depot, List<MilkRunStopSettings> stops, List<MilkRunPickupSettings> pickups,
                                              List<MilkRunFlowSettings> flows, List<MilkRunLegSettings> legs)
            {
                var mr = El(id, "MilkRun");
                mr.Set("transportBy.team", team);
                mr.Set("tourMode", "Dynamic");
                mr.Set("capacity", 2);
                mr.Set("policy", "FillThenDeliver");
                mr.Set("fillTimeout", 0.0);
                mr.Set("originAccess", "Any");
                mr.Set("oneStopPerTrip", true);
                mr.Set("depotName", depot);
                mr.Set("stops", stops.Select(s => MilkRunStopSettings.Of(s.Name, "", null)).ToList());
                mr.Set("pickups", pickups);
                mr.Set("flows", flows);
                mr.Set("symmetricLegs", true);
                mr.Set("legs", legs);
                return mr;
            }

            // ── G2P stations, put walls, benches ─────────────────────────────

            private void StationsAndPacking()
            {
                string emptyExpr = StockSum(1, Skus) + " == 0 ? 1 : 0";
                for (int k = 1; k <= Stations; k++)
                {
                    string K = I(k);
                    // the source leg: six totes and the pre-place, called ahead by the station
                    var srcIn = Lane("SrcIn " + K, SourceLeg, 0.6, 6);
                    srcIn.Set("tallies", new List<string> { "loopt = now() - item.tl", "laps = item.laps ?? 0" });
                    c.Connections.Add(new ConnectionConfig("ToteStock", "SrcIn " + K, "PullFromList") { Query = "" });
                    Swap("SrcSwap " + K, 1.7);
                    Connect(c, "SrcIn " + K, "SrcSwap " + K);
                    var srcOut = Lane("SrcOut " + K, 3.52, 0.6, 5);
                    srcOut.Set("exitLabels", new List<string> { "dest = ''", "laps = 0", "passedU = 0", "empty = " + emptyExpr });

                    Add(c, Queue("BatchHdr " + K, 1000));
                    Connect(c, "Batches", "BatchHdr " + K);
                    for (int side = 0; side < 2; side++)
                    {
                        string P = K + "AB"[side];
                        Lane("BatchIn " + P, 3.52, 0.6, 3);
                        var comb = El("Batch " + P, "Combiner");
                        comb.Set("requirements", new[] { 1 }); comb.Set("batchMode", true); comb.Set("capacity", 1);
                        comb.Set("delayStrategy.strategyType", "Constant"); comb.Set("delayStrategy.constantValue", 0.0);
                        comb.Set("inputOrder", new List<string> { "BatchHdr " + K, "BatchIn " + P });
                        comb.Set("exitLabels", new List<string> { "side = " + I(side) });
                        Add(c, comb);
                        Connect(c, "BatchHdr " + K, "Batch " + P);
                        Connect(c, "BatchIn " + P, "Batch " + P);
                        Swap("BatchSwap " + P, 1.7);
                        Connect(c, "Batch " + P, "BatchSwap " + P);
                        Lane("BatchOut " + P, 3.52, 0.6, 5);
                    }

                    var ps = El("G2P " + K, "PickingStation");
                    var p = ps.SettingsAs<PickingStationSettings>();
                    p.StockCapacity = 1; p.ReturnLeftovers = true; p.SourceContainers = true; p.UseContainerLabels = false;
                    p.PickTable = "PickLines"; p.KeyColumn = "key"; p.SkuColumn = "sku"; p.QtyColumn = "qty"; p.ContainerKeyLabel = "bid";
                    p.LineTime = SamplerSettings.Triangular(6, 7, 8); p.DelayStrategy = SamplerSettings.Constant(0);
                    p.OpenOrders = 2; p.CellLabel = "side";
                    p.CallAhead = 10; p.CallOrdersAhead = 0; p.CallFrom = "ToteStock"; p.CallTo = "SrcIn " + K;
                    p.WaitingOrders = "BatchHdr " + K;
                    Route(ps, "item.side");
                    Add(c, ps);
                    Connect(c, $"BatchSwap {K}A", "G2P " + K);
                    Connect(c, $"BatchSwap {K}B", "G2P " + K);
                    c.Connections.Add(new ConnectionConfig("SrcSwap " + K, "G2P " + K, "StockInput"));
                    c.Connections.Add(new ConnectionConfig("G2P " + K, "SrcOut " + K, "ReturnsOutput"));
                    Connect(c, "G2P " + K, $"BatchOut {K}A");
                    Connect(c, "G2P " + K, $"BatchOut {K}B");
                }

                for (int w = 1; w <= 2; w++)
                {
                    string W = WallName[w - 1];
                    Add(c, Queue("MOQ " + W, 100000));
                    Connect(c, "MultiOrders", "MOQ " + W);
                    Lane("WallIn " + W, putLeg, 0.6, 3);
                    Swap("WallSwap " + W, 1.7);
                    Connect(c, "WallIn " + W, "WallSwap " + W);
                    var pw = El("PutWall " + W, "PickingStation");
                    var p = pw.SettingsAs<PickingStationSettings>();
                    p.StockCapacity = 1; p.ReturnLeftovers = true; p.SourceContainers = true; p.UseContainerLabels = false; p.SubItemStock = true;
                    p.PickTable = "PickLines"; p.KeyColumn = "key"; p.SkuColumn = "sku"; p.QtyColumn = "qty"; p.ContainerKeyLabel = "oid";
                    p.LineTime = SamplerSettings.Uniform(5, 6); p.DelayStrategy = SamplerSettings.Constant(0);
                    p.OpenOrders = 70; p.OpenOrderRule = OpenOrderRule.OldestOrder; p.HoldCellUntil = "Done " + W;
                    Add(c, pw);
                    Connect(c, "MOQ " + W, "PutWall " + W);
                    c.Connections.Add(new ConnectionConfig("WallSwap " + W, "PutWall " + W, "StockInput"));
                    ReturnPath(pw, "Wall" + W);
                    var done = Queue("Done " + W, 100000);
                    done.SettingsAs<QueueSettings>().OfferSort = "cutoff";
                    Add(c, done);
                    Connect(c, "PutWall " + W, "Done " + W);
                    var pack = Server("Pack " + W, 2, "Triangular", ("triangularMin", 40.0), ("triangularMode", 48.0), ("triangularMax", 60.0));
                    pack.Set("exitLabels", new List<string> { "rounds = 0" });
                    Add(c, pack);
                    Connect(c, "Done " + W, "Pack " + W);
                }
                for (int b = 1; b <= Benches; b++)
                {
                    string B = I(b);
                    var soq = Queue("SOQ " + B, 100000);
                    soq.SettingsAs<QueueSettings>().OfferSort = "cutoff";
                    Add(c, soq);
                    Connect(c, "SingleOrders", "SOQ " + B);
                    Lane("BenchIn " + B, putLeg, 0.6, 3);
                    Swap("BenchSwap " + B, 1.7);
                    Connect(c, "BenchIn " + B, "BenchSwap " + B);
                    var sb = El("Single " + B, "PickingStation");
                    var p = sb.SettingsAs<PickingStationSettings>();
                    p.StockCapacity = 1; p.ReturnLeftovers = true; p.SourceContainers = true; p.UseContainerLabels = false; p.SubItemStock = true;
                    p.PickTable = "PickLines"; p.KeyColumn = "key"; p.SkuColumn = "sku"; p.QtyColumn = "qty"; p.ContainerKeyLabel = "oid";
                    p.LineTime = SamplerSettings.Constant(4); p.DelayStrategy = SamplerSettings.Constant(27);   // pack 24 s + carry 3 s
                    p.OpenOrders = 40; p.OpenOrderRule = OpenOrderRule.OldestOrder;
                    sb.Set("exitLabels", new List<string> { "rounds = 0" });
                    Add(c, sb);
                    Connect(c, "SOQ " + B, "Single " + B);
                    c.Connections.Add(new ConnectionConfig("BenchSwap " + B, "Single " + B, "StockInput"));
                    ReturnPath(sb, "Bench" + B);
                }
                Add(c, Sink("HeadersDone"));
                Add(c, Sink("PiecesDone"));
            }

            // A wall's / bench's returned batch tote, routed by the station: pieces left (more than the pool tote inside) →
            // back to the loop for another round; else the separator: the pool tote back to the loop, the header out.
            private void ReturnPath(ElementConfig station, string tag)
            {
                station.Set("returnsStrategy.strategyType", "Expression");
                station.Set("returnsStrategy.routingExpression", "item.content > 1 ? 0 : 1");
                Lane(tag + "Out", putLeg, 0.6, 5);
                var sep = El(tag + "Sep", "Separator");
                sep.Settings = new SeparatorSettings { ProcessTime = SamplerSettings.Constant(0) };
                Route(sep, "(item.kind ?? '') == 'empty' ? 0 : 1");
                Add(c, sep);
                c.Connections.Add(new ConnectionConfig(station.Id, tag + "Out", "ReturnsOutput"));
                c.Connections.Add(new ConnectionConfig(station.Id, tag + "Sep", "ReturnsOutput"));
                Connect(c, tag + "Sep", tag + "Out");
                Connect(c, tag + "Sep", "PiecesDone");
                c.Connections.Add(new ConnectionConfig(tag + "Sep", "HeadersDone", "PortOutput") { Port = Separator.PortEmpties });
            }

            // ── the tote loop: pop-up transfer modules (Transfers), corners, lanes between them ──

            private enum ModuleKind { Divert, Merge, Corner }

            private sealed class Module
            {
                public ModuleKind Kind; public string Id; public double S;
                public string Leg;            // divert: the leg its side output feeds; merge: the leg feeding its side input
                public string Want;           // divert: the condition to take the side
                public string RecircDest;     // divert: a tote for its leg that goes through is sent round (counted downstream)
                public string Cap;            // merge: extra admission from the side (the loop cap)
                public readonly List<string> ExtraIn = new List<string>();
            }

            // a module's times at 1 m/s: through 0.4 + 0.4 = 0.8 s, sideways 0.4 + lift 0.82 + 0.28 = 1.5 s; a corner
            // 0.4 + lift 0.52 + 0.28 = 1.2 s
            private const double ModLeg = 0.4, ModSideLeg = 0.28, CornerLift = 0.52;
            private readonly List<Module> modules = new List<Module>();
            private readonly List<(string element, string dest)> recircCounts = new List<(string, string)>();

            private List<string> Line(string prefix, List<Module> items, List<string> feeders, double endS = double.NaN,
                                      List<string> finalTargets = null, bool counted = true)
            {
                var outs = new List<string>(feeders);
                double lastS = double.NaN;
                string recircDest = null;
                // the element after a divert's through exit counts the totes sent round past their leg
                void Feed(List<string> from, string to)
                {
                    foreach (string f in from) Connect(c, f, to);
                    if (recircDest != null) CountRecirc(to, recircDest);
                    recircDest = null;
                }
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    TransferModule(it.Id, it.Kind == ModuleKind.Corner ? CornerLift : Transfer.DefaultLiftTime);
                    modules.Add(it);
                    if (it.Kind == ModuleKind.Divert)
                    {
                        Connect(c, it.Id, it.Leg);
                        if (counted) offLegs.Add(it.Leg);
                    }
                    else if (it.Kind == ModuleKind.Merge)
                    {
                        Connect(c, it.Leg, it.Id);
                        if (counted) onLegs.Add(it.Leg);
                    }
                    foreach (string x in it.ExtraIn) Connect(c, x, it.Id);
                    double gap = i == 0 ? 0 : it.S - lastS - Mod;
                    if (gap < 0.05) Feed(outs, it.Id);
                    else
                    {
                        string lane = $"{prefix} {items[i - 1].Id} >";
                        Zone(Lane(lane, gap, 1.0));
                        Feed(outs, lane);
                        Connect(c, lane, it.Id);
                    }
                    outs = new List<string> { it.Id };
                    recircDest = it.RecircDest;
                    lastS = it.S;
                }
                if (!double.IsNaN(endS) && finalTargets != null)
                {
                    string lane = $"{prefix} {items[items.Count - 1].Id} >";
                    Zone(Lane(lane, endS - lastS - Mod / 2, 1.0));
                    Feed(outs, lane);
                    foreach (string ft in finalTargets) Connect(c, lane, ft);
                    return new List<string> { lane };
                }
                return outs;
            }

            // a lane between two Transfers that holds one item: the module before sets its item off while the one on the
            // lane runs off (admitWhileLeaving), as a moving belt frees its room
            private static void Zone(ElementConfig lane)
            {
                var s = (LengthLimitedQueueSettings)lane.Settings;
                if (s.MaxItems == 1) s.AdmitWhileLeaving = true;
            }

            // a tote for this divert's leg that enters here went round: one more lap, counted per destination
            private void CountRecirc(string element, string dest)
            {
                var e = c.Elements.First(x => x.Id == element);
                e.Set("entryLabels", new List<string> { $"laps = (item.laps ?? 0) + ((item.dest ?? '') == '{dest}' ? 1 : 0)" });
                e.Set("tallies", new List<string> { "recirc = 1" });
                e.Set("tallySplit", "dest");
                recircCounts.Add((element, dest));
            }

            // every module's headings, legs, routing and admission, once the loop's connections are made: a divert routes a
            // tote as it enters (side while it wants it and its leg has room), a merge takes the run first and the side under
            // its cap
            private void LayModules()
            {
                foreach (var m in modules)
                {
                    var e = LayTransfer(m.Id, f => m.Kind == ModuleKind.Merge && f == m.Leg,
                                        t => m.Kind == ModuleKind.Corner || (m.Kind == ModuleKind.Divert && t == m.Leg),
                                        ModLeg, ModSideLeg, out var ins, out var outs);
                    if (m.Kind == ModuleKind.Divert)
                    {
                        int side = outs.IndexOf(m.Leg);
                        Route(e, $"({m.Want}) && {LegHasRoom(m.Leg)} ? {I(side)} : {I(1 - side)}");
                    }
                    else if (m.Kind == ModuleKind.Merge)
                    {
                        if (m.Cap != null) Admit(e, $"origin.name != '{m.Leg}' || {m.Cap}");
                        e.Set("inputStrategy.priority", ins.Where(f => f != m.Leg).ToList());
                    }
                }
            }

            // a divert takes the side only while its leg has room by its count (the entry of a lane reads full while a tote
            // is still clearing it, so free() would send the second of a lift's pair round)
            private string LegHasRoom(string leg)
            {
                var e = c.Elements.FirstOrDefault(x => x.Id == leg);
                var s = e?.Settings as LengthLimitedQueueSettings;
                return s != null && s.MaxItems > 0 ? $"content('{leg}') < {I(s.MaxItems)}" : $"free('{leg}') > 0";
            }

            private void Loop()
            {
                string capCond = $"(get('{Ctl}', 'loop') ?? 0) < 140";
                // the U (decanting) legs exist before the loop is built: the U divert feeds D-W, the U merge takes D-E
                for (int d = 1; d <= 4; d++)
                {
                    string D = I(d);
                    var decIn = Lane("DecIn " + D, 2.3, 0.6, 2);
                    decIn.Set("pullsInTransit", 2);
                    c.Connections.Add(new ConnectionConfig("ToteStock", "DecIn " + D, "PullFromList") { Query = "empty == 1" });
                    Swap("DecSwap " + D, 1.0);
                    Connect(c, "DecIn " + D, "DecSwap " + D);
                    Lane("DecOut " + D, 2.3, 0.6, 2);
                }
                Lane("D-W", LOutZ - UXZ - 0.56, 0.6);
                var de = Lane("D-E", LOutZ - UYZ - 0.56, 0.6);
                de.Set("exitLabels", new List<string> { "passedU = 1" });

                // the racetrack: L-out (+X), E-conn, L-ret (−X), W-conn; arc s from the W-conn's L-out corner
                var loop = new List<Module> { new Module { Kind = ModuleKind.Corner, Id = "W Corner Out", S = 0 } };
                for (int a = 1; a <= Aisles; a++)
                {
                    double ax = AisleX[a - 1];
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = "InDiv " + I(a), S = ax - 1.1 - LoopWX, Leg = "InSpur " + I(a),
                        Want = $"(item.kind ?? '') == 'src' && (item.dest ?? '') == '' && item.aisle == {I(a)} && ((item.empty ?? 0) == 0 || (item.passedU ?? 0) == 1)" });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = "OutMrg " + I(a), S = ax + 1.1 - LoopWX, Leg = "OutSpur " + I(a), Cap = capCond });
                }
                loop.Add(new Module { Kind = ModuleKind.Divert, Id = "U Div", S = UWX - LoopWX, Leg = "D-W",
                    Want = "(item.empty ?? 0) == 1 && ((item.passedU ?? 0) == 0 || (item.dest ?? '') != '')" });
                loop.Add(new Module { Kind = ModuleKind.Merge, Id = "U Mrg", S = UEX - LoopWX, Leg = "D-E" });
                for (int w = 1; w <= 2; w++)
                {
                    string W = WallName[w - 1]; double xw = WallX[w - 1];
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = "WallDiv " + W, S = xw - 0.4 - LoopWX, Leg = "WallIn " + W,
                        Want = $"(item.kind ?? '') == 'batch' && item.bdest == {I(10 + w)}" });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = "WallMrg " + W, S = xw + 0.4 - LoopWX, Leg = "Wall" + W + "Out" });
                }
                for (int b = 1; b <= Benches; b++)
                {
                    string B = I(b); double xb = BenchX[b - 1];
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = "BenchDiv " + B, S = xb - 0.4 - LoopWX, Leg = "BenchIn " + B,
                        Want = $"(item.kind ?? '') == 'batch' && item.bdest == {I(20 + b)}" });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = "BenchMrg " + B, S = xb + 0.4 - LoopWX, Leg = "Bench" + B + "Out" });
                }
                double sE = LoopEX - LoopWX, sR = sE + (LRetZ - LOutZ);
                loop.Add(new Module { Kind = ModuleKind.Corner, Id = "E Corner In", S = sE });
                var eOut = new Module { Kind = ModuleKind.Corner, Id = "E Corner Out", S = sR };
                eOut.ExtraIn.Add(Ctl);
                loop.Add(eOut);
                for (int k = 1; k <= Stations; k++)
                {
                    string K = I(k); double xs = StationX[k - 1];
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = $"G{K} InA", S = sR + LoopEX - (xs + 2.0), Leg = $"BatchIn {K}A", Want = "(item.kind ?? '') == 'empty'" });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = $"G{K} OutA", S = sR + LoopEX - (xs + 1.2), Leg = $"BatchOut {K}A" });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = $"G{K} SrcOut", S = sR + LoopEX - (xs + 0.4), Leg = "SrcOut " + K });
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = $"G{K} SrcIn", S = sR + LoopEX - (xs - 0.4), Leg = "SrcIn " + K,
                        Want = $"(item.dest ?? '') == 'SrcIn {K}'", RecircDest = "SrcIn " + K });
                    loop.Add(new Module { Kind = ModuleKind.Merge, Id = $"G{K} OutB", S = sR + LoopEX - (xs - 1.2), Leg = $"BatchOut {K}B" });
                    loop.Add(new Module { Kind = ModuleKind.Divert, Id = $"G{K} InB", S = sR + LoopEX - (xs - 2.0), Leg = $"BatchIn {K}B", Want = "(item.kind ?? '') == 'empty'" });
                }
                double sW = sR + (LoopEX - LoopWX);
                loop.Add(new Module { Kind = ModuleKind.Corner, Id = "W Corner In", S = sW });
                Line("Loop", loop, new List<string>(), sW + (LRetZ - LOutZ), new List<string> { "W Corner Out" });

                // the U: D-W → corner → D-X (+X, decant out / in legs) → corner → D-conn → corner → D-Y (−X) → corner → D-E;
                // totes in the U are off the racetrack (not counted), the decant merges still wait for the cap
                var u = new List<Module> { new Module { Kind = ModuleKind.Corner, Id = "U Corner 1", S = 0 } };
                for (int d = 1; d <= 4; d++)
                {
                    string D = I(d); double xd = DoorsIn[d - 1];
                    u.Add(new Module { Kind = ModuleKind.Merge, Id = "DecMrg " + D, S = xd + 0.4 - UWX, Leg = "DecOut " + D, Cap = capCond });
                    u.Add(new Module { Kind = ModuleKind.Divert, Id = "DecDiv " + D, S = xd + 1.2 - UWX, Leg = "DecIn " + D,
                        Want = $"(item.empty ?? 0) == 1 && ((item.dest ?? '') == '' || item.dest == 'DecIn {D}')" });
                }
                u.Add(new Module { Kind = ModuleKind.Corner, Id = "U Corner 2", S = UEnd - UWX });
                u.Add(new Module { Kind = ModuleKind.Corner, Id = "U Corner 3", S = UEnd - UWX + (UYZ - UXZ) });
                u.Add(new Module { Kind = ModuleKind.Corner, Id = "U Corner 4", S = UEnd - UWX + (UYZ - UXZ) + (UEnd - UEX) });
                Line("U", u, new List<string> { "D-W" }, counted: false);
                Connect(c, "U Corner 4", "D-E");

                LayModules();

                // the pool of batch totes, put on the loop at the E-conn at the start
                var pool = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(), ["kind"] = new List<string>() };
                for (int i = 0; i < 15 * Stations; i++)
                {
                    pool["Time"].Add(N(i * 3.0)); pool["Name"].Add("Tote"); pool["Q"].Add("1"); pool["kind"].Add("empty");
                }
                var poolSrc = El("PoolSource", "Source");
                poolSrc.Set("mode", "Schedule"); poolSrc.Set("arrivalsTable", pool);
                Add(c, poolSrc);
                var poolQ = Queue(Ctl, 1000);
                foreach (string pn in new[] { "loop", "loopmax", "loopsum", "loopn" }) Prop(poolQ, pn, 0);
                Add(c, poolQ);
                Connect(c, "PoolSource", Ctl);

                // the loop counter: +1 as a tote leaves a merge's leg onto the racetrack (or the pool), −1 as one enters a
                // divert's leg off it; sampled every 10 s
                onLegs.Add(Ctl);
                Reaction("LoopOn", SignalKind.ItemExited, onLegs, null, SetProp(Ctl, "loop", $"(get('{Ctl}', 'loop') ?? 0) + 1"));
                Reaction("LoopOff", SignalKind.ItemEntered, offLegs, null, SetProp(Ctl, "loop", $"(get('{Ctl}', 'loop') ?? 0) - 1"));
                var sample = Reaction("LoopSample", SignalKind.Every, new string[0], null,
                    SetProp(Ctl, "loopmax", $"max(get('{Ctl}', 'loopmax') ?? 0, get('{Ctl}', 'loop') ?? 0)", $"now() >= {N(warmup)}"),
                    SetProp(Ctl, "loopsum", $"(get('{Ctl}', 'loopsum') ?? 0) + (get('{Ctl}', 'loop') ?? 0)", $"now() >= {N(warmup)}"),
                    SetProp(Ctl, "loopn", $"(get('{Ctl}', 'loopn') ?? 0) + 1", $"now() >= {N(warmup)}"));
                sample.Settings.Period = 10;
            }

            // ── receiving: a replenisher per door, pallet trucks to the slot lanes and the unpacker; decanting ──

            private void Receiving()
            {
                TruckNetwork();
                var observe = Enumerable.Range(1, Stations).Select(k => "G2P " + I(k)).ToList();
                var sizes = new SplitMix(503);
                string classA = StockSum(1, 90), classB = StockSum(91, 240);
                for (int d = 1; d <= 4; d++)
                {
                    string D = I(d);
                    // the door's supply: 15 SKUs (10 A, 4 B, 1 C), one pallet each staged at the start (unloaded before the
                    // shift) and one in the pipeline; the reorder point (demand in the lead time + a day of safety) less the
                    // AS/RS's stock of the SKU
                    var rs = new ReplenisherSettings
                    {
                        TruckloadSize = 15, LeadTime = SamplerSettings.Constant(4 * 3600), UnloadingWindows = "Mon-Sun 07:00-15:00",
                        Observe = observe, InitialStockTarget = "StageIn " + D, LoadType = "Pallet", PieceType = "Case",
                    };
                    var skus = Enumerable.Range(1 + (d - 1) * 10, 10).Concat(Enumerable.Range(91 + (d - 1) * 4, 4)).Concat(new[] { 241 + (d - 1) });
                    foreach (int j in skus)
                    {
                        char cls = ClassOf(j);
                        int units = cls == 'A' ? 10 + sizes.Next(7) : cls == 'B' ? 6 + sizes.Next(5) : 3 + sizes.Next(4);
                        rs.Skus.Add(new ReplenisherSkuSettings
                        {
                            Sku = Sku(j), PiecesPerLoad = 24 + sizes.Next(9), UnitsPerPiece = units, InitialLoads = 1, InitialOnOrder = 1,
                            ReorderPoint = Math.Max(0, (int)Math.Ceiling(UnitsPerHour(j) * 20) - (int)Math.Round(stockUnits[j])),
                        });
                    }
                    var supply = El("Supply " + D, "BaseStockReplenisher");
                    supply.Settings = rs;
                    Add(c, supply);
                    var trailer = Queue("TrailerIn " + D, 1000);
                    trailer.Set("location", "TrIn " + D);
                    trailer.Set("transportBy.team", "Pallet trucks");
                    Add(c, trailer);
                    Connect(c, "Supply " + D, "TrailerIn " + D);

                    // two slot lanes of 15 pallets: filled from the tail, the head leaves first; one fills while the other empties
                    var stage = El("StageIn " + D, "LengthLimitedQueue");
                    var ls = stage.SettingsAs<LengthLimitedQueueSettings>();
                    ls.LaneLengths = new[] { 20.0, 20.0 }; ls.DefaultItemLength = 1.2; ls.Gap = 0.1; ls.Speed = 0;
                    ls.SlotLane = true; ls.SlotAccess = SlotLaneAccess.Tail; ls.AcceptOversizeOnEmptyLane = true;
                    ls.SlotNodes = new List<string>();
                    foreach (char l in "ab") for (int s = 0; s < 15; s++) ls.SlotNodes.Add($"In {D}{l}.{I(s)}");
                    stage.Set("location", $"In {D}a.0");
                    stage.Set("transportBy.team", "Pallet trucks");
                    Add(c, stage);
                    Connect(c, "TrailerIn " + D, "StageIn " + D);

                    var unpack = El("Unpack " + D, "LineSideUnpacker");
                    unpack.Settings = new LineSideUnpackerSettings { Capacity = 1, PieceTime = SamplerSettings.Constant(0) };
                    unpack.Set("location", "Table " + D);
                    Add(c, unpack);
                    Connect(c, "StageIn " + D, "Unpack " + D);
                    var eo = Delay("EmptyOut " + D, "Constant~0", 1);
                    eo.Set("location", "Table " + D);
                    eo.Set("transportBy.team", "Pallet trucks");
                    c.Connections.Add(new ConnectionConfig("Unpack " + D, "EmptyOut " + D, "PortOutput") { Port = Separator.PortEmpties });
                    Connect(c, "EmptyOut " + D, "EmptyPallets");

                    // decanting: a case's units into an emptied tote, which leaves as a source tote of the next aisle and level
                    var dec = El("Decant " + D, "Combiner");
                    dec.Set("requirements", new[] { 1 }); dec.Set("batchMode", false); dec.Set("capacity", 1);
                    dec.Set("stockFromComponents", true);
                    dec.Set("delayStrategy.strategyType", "Uniform"); dec.Set("delayStrategy.uniformMin", 40.0); dec.Set("delayStrategy.uniformMax", 60.0);
                    dec.Set("inputOrder", new List<string> { "DecSwap " + D, "Unpack " + D });
                    dec.Set("exitLabels", new List<string>
                    {
                        "kind = 'src'", "empty = 0", "passedU = 0", "dest = ''",
                        $"class = {classA} > 0 ? 'A' : ({classB} > 0 ? 'B' : 'C')",
                        $"aisle = stat('Decant {D}', 'output') % 4 + 1", $"level = floor(stat('Decant {D}', 'output') / 4) % 12 + 1",
                    });
                    Add(c, dec);
                    Connect(c, "DecSwap " + D, "Decant " + D);
                    Connect(c, "Unpack " + D, "Decant " + D);
                    Connect(c, "Decant " + D, "DecOut " + D);
                }
                var empties = Queue("EmptyPallets", 1000);
                empties.Set("location", "EmptyStack");
                Add(c, empties);
                var trucks = new ResourceTeamConfig
                {
                    Id = "Pallet trucks", Name = "Pallet trucks", Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 1.2,
                    TurnTime = 2, Bidirectional = true, Traffic = true, TrafficDeadlocks = TrafficDeadlocks.Avoid,
                    ParkingNodes = new List<string> { "PT1", "PT2" }, ParkWhenIdle = true, ResourceOrder = "|distance",
                };
                trucks.Members.Add(new ResourceMemberConfig { Name = "Pallet truck 1", HomeNode = "PT1", LoadTime = 8, UnloadTime = 8 });
                trucks.Members.Add(new ResourceMemberConfig { Name = "Pallet truck 2", HomeNode = "PT2", LoadTime = 8, UnloadTime = 8 });
                c.ResourceTeams.Add(trucks);
            }

            // pallet-truck network: one-way loop TA-S east, T-east north, TA-N west, T-west south; two-way spurs to the doors,
            // the decant tables, the parking spots and the staging lanes — a lane's slots 14..1 from its tail (south), its head
            // slot 0 from the north aisle (the slots are not a through path between the aisles)
            private void TruckNetwork()
            {
                const double cs = 4.5, cn = 27.5, cw = 25.4, ce = 46.6, tail = 6.0, head = 26.0;
                var south = new List<(double x, string id)> { (cw, "TA-S W"), (ce, "TA-S E") };
                var north = new List<(double x, string id)> { (ce, "TA-N E"), (cw, "TA-N W") };
                for (int d = 1; d <= 4; d++)
                {
                    double xd = DoorsIn[d - 1]; string D = I(d);
                    south.Add((xd, "S Door " + D)); Node("TrIn " + D, xd, 0, -0.6);
                    foreach (char l in "ab")
                    {
                        double x = xd + (l == 'a' ? -0.55 : 0.55); string Lx = D + l;
                        south.Add((x, "S Lane " + Lx)); Node("StageTail " + Lx, x, 0, tail);
                        north.Add((x, "N Lane " + Lx)); Node("StageHead " + Lx, x, 0, head);
                        for (int s = 0; s < 15; s++) Node($"In {Lx}.{I(s)}", x, 0, 25.35 - 1.3 * s);
                        Spur("S Lane " + Lx, "StageTail " + Lx);
                        Spur("StageTail " + Lx, $"In {Lx}.14");
                        for (int s = 14; s > 1; s--) Spur($"In {Lx}.{I(s)}", $"In {Lx}.{I(s - 1)}");
                        Spur("N Lane " + Lx, "StageHead " + Lx);
                        Spur("StageHead " + Lx, $"In {Lx}.0");
                    }
                    north.Add((xd - 0.7, "N Table " + D)); Node("Table " + D, xd - 0.7, 0, 29.2);
                    Spur("S Door " + D, "TrIn " + D);
                    Spur("N Table " + D, "Table " + D);
                }
                south.Add((43.0, "S PT1")); south.Add((45.0, "S PT2"));
                Node("PT1", 43.0, 0, 7.2); Node("PT2", 45.0, 0, 7.2);
                north.Add((44.0, "N Stack")); Node("EmptyStack", 44.0, 0, 24.6);
                south = south.OrderBy(v => v.x).ToList();
                north = north.OrderByDescending(v => v.x).ToList();
                foreach (var (x, id) in south) Node(id, x, 0, cs);
                foreach (var (x, id) in north) Node(id, x, 0, cn);
                for (int i = 0; i + 1 < south.Count; i++) Way(south[i].id, south[i + 1].id);
                Way("TA-S E", "TA-N E");
                for (int i = 0; i + 1 < north.Count; i++) Way(north[i].id, north[i + 1].id);
                Way("TA-N W", "TA-S W");
                Spur("S PT1", "PT1"); Spur("S PT2", "PT2"); Spur("N Stack", "EmptyStack");
            }

            // ── the carton line (multi benches' drops on T, single benches' on T-S, the V merge, incline) and the sorter ──

            private sealed class Junction
            {
                public string Id; public double S; public string MergeFrom;
            }

            // a junction at 1 m/s: through 0.3 + 0.3 = 0.6 s, a carton dropped from the side 0.3 + lift 0.6 + 0.3 = 1.2 s
            private const double JunctionLeg = 0.3, JunctionLift = 0.6;

            private void Chain(string prefix, List<Junction> nodes, double speed, double itemLen, double gap)
            {
                foreach (var n in nodes) TransferModule(n.Id, JunctionLift);
                for (int i = 0; i + 1 < nodes.Count; i++)
                {
                    Junction a = nodes[i], b = nodes[i + 1];
                    double d = b.S - a.S - Mod;
                    if (d < 0.1) { Connect(c, a.Id, b.Id); continue; }
                    string seg = prefix + " " + a.Id + " >";
                    Zone(Lane(seg, d, speed, 0, itemLen, gap));
                    Connect(c, a.Id, seg);
                    Connect(c, seg, b.Id);
                }
                foreach (var n in nodes) Connect(c, n.MergeFrom, n.Id);
                junctions.AddRange(nodes);
            }

            private readonly List<Junction> junctions = new List<Junction>();

            private void CartonLineAndSorter()
            {
                const double cl = 0.45, cg = 0.25, cs = 0.8;
                var tm = new List<Junction>();
                var drops = new List<(double x, string w)>();
                for (int w = 1; w <= 2; w++) foreach (double off in new[] { -1.5, 1.5 }) drops.Add((WallX[w - 1] + off, WallName[w - 1]));
                foreach (var (x, w) in drops.OrderBy(v => v.x)) tm.Add(new Junction { Id = $"TM {w} {N(x)}", S = x - 30.0, MergeFrom = "Pack " + w });
                Chain("TM", tm, cs, cl, cg);
                double merge45 = 1.38 * Math.PI / 4 + 1.6;
                Lane("TM > V", (TmEnd - 30.0) - tm.Last().S - Mod / 2 + merge45, cs, 0, cl, cg);
                Connect(c, tm.Last().Id, "TM > V");
                var ts = new List<Junction>();
                for (int b = Benches; b >= 1; b--) ts.Add(new Junction { Id = "TS Bench " + I(b), S = 66.1 - (BenchX[b - 1] + 1.0), MergeFrom = "Single " + I(b) });
                Chain("TS", ts, cs, cl, cg);
                Lane("TS > V", (66.1 - TsStart) - ts.Last().S - Mod / 2 + 1.38 * Math.PI / 2 + (VTop - MergeZ - Mod / 2), cs, 0, cl, cg);
                Connect(c, ts.Last().Id, "TS > V");
                // the V merge: T-S straight through (0.5 + 0.5 = 1.0 s), T-M in at 45° on a longer path (0.7 + 0.5 = 1.2 s, no
                // lift under 60°), T-M first
                var jv = TransferModule("J V Merge", 0);
                var jvs = jv.SettingsAs<TransferSettings>();
                jvs.InputHeadings = new[] { 45.0, 0.0 }; jvs.InputLegs = new[] { 0.7, 0.5 };
                jvs.OutputHeadings = new[] { 0.0 }; jvs.OutputLegs = new[] { 0.5 };
                jv.Set("inputStrategy.priority", new List<string> { "TM > V" });
                jv.Set("inputStrategy.priorityLimit", 1);
                Connect(c, "TM > V", "J V Merge");
                Connect(c, "TS > V", "J V Merge");
                Lane("Incline", Incline, cs, 0, cl, cg);
                Connect(c, "J V Merge", "Incline");
                // the junctions' legs once every one is connected (the last of each chain feeds the lane to the V merge)
                foreach (var n in junctions) LayTransfer(n.Id, f => f == n.MergeFrom, t => false, JunctionLeg, JunctionLeg, out _, out _);
                Lane("Scan > Induction", IndArch + 1.0 * Math.PI / 6 + 1.82, cs, 0, cl, cg);
                Connect(c, "Incline", "Scan > Induction");

                // the cross-belt sorter: chutes W1..W12 on the west straight, reject chute E1 and E3..E12 on the east one
                // (E2 is the overflow, not modelled)
                var spec = new CrossBeltSorterSpec
                {
                    Name = "Sorter", RingLength = RingLength, CarrierPitch = 0.70, Speed = 1.5, Phase = 0.12, MaxRounds = 3,
                    ChuteCapacity = 3, ChuteTime = 2.5, RejectName = "Reject", RejectPosition = EastStraightStart + (19.8 - SorterZ1),
                };
                for (int i = 0; i < 12; i++) spec.Chutes.Add(new SorterOutlet(InductionZ - (31.2 - 1.2 * i), "Chute " + I(i + 1), I(i + 1)));
                for (int i = 2; i < 12; i++) spec.Chutes.Add(new SorterOutlet(EastStraightStart + (19.8 + 1.2 * i - SorterZ1), "Chute " + I(11 + i), I(11 + i)));
                var sorter = CrossBeltSorter.AddTo(c, spec);
                Connect(c, "Scan > Induction", sorter.Induction);
                for (int k = 1; k <= Chutes; k++)
                {
                    var ch = c.Elements.First(e => e.Id == "Chute " + I(k));
                    // a no-read is read on its second pass; a chute takes nothing while its full cage waits for the pusher
                    ch.Set("inputStrategy.condition", ch.SettingsAs<DelaySettings>().InputStrategy.Condition +
                        $" && item.nodest == 0 && (item.noread == 0 || item.rounds >= 2) && content('CageWait {I(k)}') == 0");
                    Connect(c, "Chute " + I(k), "Chuted");
                }
                var rework = Server("Rework", 1, "Uniform", ("uniformMin", 60.0), ("uniformMax", 120.0));
                rework.Set("exitLabels", new List<string> { "nodest = 0", "noread = 0", "rounds = 0" });
                Add(c, rework);
                Connect(c, "Reject", "Rework");
                Connect(c, "Rework", sorter.Induction);
                lastRing = sorter.Ring[sorter.Ring.Count - 1];

                // chuted parcels: lateness against the same-day cut-offs and the order cycle time
                var chuted = Delay("Chuted", "Constant~0", 0);
                chuted.Set("tallies", new List<string>
                {
                    "sameday = item.cutoff < 100000000 ? 1 : 0",
                    "late15 = item.cutoff < 100000000 && now() > item.cutoff - 900 ? 1 : 0",
                    "late = item.cutoff < 100000000 && now() > item.cutoff ? 1 : 0",
                    "c1 = item.cutoff == 28800 ? 1 : 0", "l1 = item.cutoff == 28800 && now() > 27900 ? 1 : 0",
                    "c2 = item.cutoff == 43200 ? 1 : 0", "l2 = item.cutoff == 43200 && now() > 42300 ? 1 : 0",
                    "c3 = item.cutoff == 55800 ? 1 : 0", "l3 = item.cutoff == 55800 && now() > 54900 ? 1 : 0",
                    "cycle = item.age",
                });
                Route(chuted, "item.route - 1");
            }

            private string lastRing;

            // ── dispatch: cages (48) held at the chute until the side's pusher takes the full cage; slot lanes; trailers ──

            private void Dispatch()
            {
                PusherNetwork();
                int DoorOf(int k) => k <= 6 ? 1 : k <= 12 ? 2 : k <= 17 ? 3 : 4;
                for (int k = 1; k <= Chutes; k++)
                {
                    string K = I(k);
                    var cage = El("Cage " + K, "Stacker");
                    var st = cage.SettingsAs<StackerSettings>();
                    st.PositionCount = 1; st.Capacity = 48; st.ReleasePartialWhenBlocked = false;
                    Add(c, cage);
                    Connect(c, "Chuted", "Cage " + K);
                    var wait = Queue("CageWait " + K, 1);
                    wait.Set("location", "Cage " + K + " N");
                    wait.Set("transportBy.team", k <= 12 ? "Pusher W" : "Pusher E");
                    Add(c, wait);
                    Connect(c, "Cage " + K, "CageWait " + K);
                    Connect(c, "CageWait " + K, "StageOut " + I(DoorOf(k)));
                }
                for (int d = 1; d <= 4; d++)
                {
                    string D = I(d);
                    // two slot lanes of 8 cages along the door axis, reached sideways from the push aisle; the oldest leaves first
                    var stage = El("StageOut " + D, "LengthLimitedQueue");
                    var ls = stage.SettingsAs<LengthLimitedQueueSettings>();
                    ls.LaneLengths = new[] { 6.64, 6.64 }; ls.DefaultItemLength = 0.8; ls.Gap = 0.03; ls.Speed = 0;
                    ls.SlotLane = true; ls.SlotAccess = SlotLaneAccess.Side; ls.AcceptOversizeOnEmptyLane = true;
                    ls.SlotNodes = new List<string>();
                    for (int l = 0; l < 2; l++) for (int s = 0; s < 8; s++) ls.SlotNodes.Add($"C {D}.{I(s)}");
                    stage.Set("location", $"C {D}.0");
                    stage.Set("transportBy.team", d <= 2 ? "Pusher W" : "Pusher E");
                    Add(c, stage);
                    var trailer = Sink("Trailer " + D);
                    trailer.Set("location", "TrOut " + D);
                    if (day)
                    {
                        // loading windows 13:00–14:00, 17:00–18:00, 20:45–21:30: a cage is sent to the trailer only in a window;
                        // one taken from its slot in a window (its pusher sent before the end) is loaded even if it arrives
                        // after it — its pusher would otherwise wait at the trailer, cage in hand, for the next window
                        stage.Set("exitLabels", new List<string> { "loaded = now()" });
                        string Window(string t, double grace) => string.Join(" || ", new[] { (25200, 28800), (39600, 43200), (53100, 55800) }
                            .Select(w => $"({t} >= {I(w.Item1)} && {t} < {N(w.Item2 + grace)})"));
                        Admit(trailer, $"(item.loaded ?? -1) < 0 ? ({Window("now()", 0)}) : ({Window("item.loaded", 600)})");
                    }
                    Add(c, trailer);
                    Connect(c, "StageOut " + D, "Trailer " + D);
                }
                if (day)
                {
                    var windows = Reaction("Loading windows", SignalKind.AtTimes, new string[0], null,
                        Enumerable.Range(1, 4).Select(d => new ReactionActionSettings { Kind = ReactionActionKind.Retry, Target = "Trailer " + I(d) }).ToArray());
                    windows.Settings.AtTimes = new[] { 25200.0, 39600.0, 53100.0 };
                    // every cage released 15 min before each cut-off, full or not
                    var release = Reaction("Cut-off release", SignalKind.AtTimes, new string[0], null,
                        Enumerable.Range(1, Chutes).Select(k => new ReactionActionSettings { Kind = ReactionActionKind.Release, Target = "Cage " + I(k), Value = "" }).ToArray());
                    release.Settings.AtTimes = new[] { 27900.0, 42300.0, 54900.0 };
                }
                foreach (string side in new[] { "W", "E" })
                {
                    var team = new ResourceTeamConfig
                    {
                        Id = "Pusher " + side, Name = "Pusher " + side, Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 1.0,
                        Bidirectional = true, Traffic = true, TrafficDeadlocks = TrafficDeadlocks.Resolve,
                        ParkingNodes = new List<string> { "P" + side }, ParkWhenIdle = true,
                    };
                    team.Members.Add(new ResourceMemberConfig { Name = "Pusher " + side, HomeNode = "P" + side, LoadTime = 10, UnloadTime = 10 });
                    c.ResourceTeams.Add(team);
                }
            }

            // cage-pusher networks, one per sorter side, two-way: the cage aisle with a spur to each cage front; the push aisle
            // with the parking spot and, per door, its staging slots on the door axis down to the trailer
            private void PusherNetwork()
            {
                double wCage = SorterW - Carrier / 2 - ChuteRun - CageDepth, eCage = SorterE + Carrier / 2 + ChuteRun + CageDepth;
                double wAisle = wCage - 0.75, eAisle = eCage + 0.75, zone = (DoorsOut[1] + DoorsOut[2]) / 2;
                foreach (string side in new[] { "W", "E" })
                {
                    bool west = side == "W";
                    double ax = west ? wAisle : eAisle;
                    var aisle = new List<(double z, string id)> { (PushZ, side + " Corner") };
                    var cages = west ? Enumerable.Range(0, 12).Select(i => (31.2 - 1.2 * i, i + 1)).ToList()
                                     : Enumerable.Range(2, 10).Select(i => (19.8 + 1.2 * i, 11 + i)).ToList();
                    foreach (var (zc, k) in cages)
                    {
                        aisle.Add((zc, side + " Aisle " + I(k)));
                        Node("Cage " + I(k) + " N", west ? wCage : eCage, 0, zc);
                    }
                    aisle = aisle.OrderBy(v => v.z).ToList();
                    foreach (var (z, id) in aisle) if (id != side + " Corner") Node(id, ax, 0, z);
                    for (int i = 0; i + 1 < aisle.Count; i++) Spur(aisle[i].id, aisle[i + 1].id);
                    foreach (var (zc, k) in cages) Spur(side + " Aisle " + I(k), "Cage " + I(k) + " N");
                    var pa = new List<(double x, string id)> { (ax, side + " Corner"), (west ? zone - 0.1 : zone + 0.1, side + " Zone End") };
                    double park = west ? wAisle + 0.15 : eAisle + 1.1;
                    pa.Add((park, side + " Park Node"));
                    Node("P" + side, park, 0, 8.4);
                    foreach (int d in west ? new[] { 1, 2 } : new[] { 3, 4 })
                    {
                        double xd = DoorsOut[d - 1]; string D = I(d);
                        pa.Add((xd, side + " Lane " + D));
                        Node("TrOut " + D, xd, 0, -0.6);
                        for (int s = 0; s < 8; s++) Node($"C {D}.{I(s)}", xd, 0, 3.175 + 0.83 * s);
                        Spur(side + " Lane " + D, $"C {D}.7");
                        for (int s = 7; s > 0; s--) Spur($"C {D}.{I(s)}", $"C {D}.{I(s - 1)}");
                        Spur($"C {D}.0", "TrOut " + D);
                    }
                    pa = pa.OrderBy(v => v.x).ToList();
                    foreach (var (x, id) in pa) Node(id, x, 0, PushZ);
                    for (int i = 0; i + 1 < pa.Count; i++) Spur(pa[i].id, pa[i + 1].id);
                    Spur(side + " Park Node", "P" + side);
                }
            }

            // ── KPIs (statistics of the two sources only) ────────────────────

            private void Kpis()
            {
                var g2p = Enumerable.Range(1, Stations).Select(k => "G2P " + I(k)).ToList();
                var benches = Enumerable.Range(1, Benches).Select(b => "Single " + I(b)).ToList();
                var aisles = Enumerable.Range(1, Aisles).Select(a => "ASRS " + I(a)).ToList();
                string Teams(string prefix) => "(" + string.Join(" + ", Enumerable.Range(1, Aisles).Select(a => $"team('{prefix} {I(a)}', 'utilization')")) + ") / " + I(Aisles);
                c.Kpis.Add($"_obs_h = max(1, now() - {N(warmup)}) / 3600");
                c.Kpis.Add($"orders_h = ({Sum("output", new[] { "Pack A", "Pack B" })} + {Sum("output", benches)}) / _obs_h");
                c.Kpis.Add($"lines_h = {Sum("pick_lines", g2p)} / _obs_h");
                c.Kpis.Add($"lines_station_h = lines_h / {I(Stations)}");
                c.Kpis.Add($"g2p_util = {Sum("utilization", g2p)} / {I(Stations)}");
                c.Kpis.Add($"lines_per_presentation = {Sum("pick_lines", g2p)} / max(1, {Sum("source_containers", g2p)})");
                c.Kpis.Add($"moves_aisle_h = ({Sum("retrievals", aisles)} + {Sum("putaways", aisles)}) / {I(Aisles)} / _obs_h");
                c.Kpis.Add($"outlift_util = {Teams("Lift Out")}");
                c.Kpis.Add($"inlift_util = {Teams("Lift In")}");
                c.Kpis.Add($"shuttle_util = {Teams("Shuttles")}");
                c.Kpis.Add("puts_putter_h = (stat('PutWall A', 'pick_lines') + stat('PutWall B', 'pick_lines')) / 2 / _obs_h");
                c.Kpis.Add("consolidation = stat('PutWall A', 'content_avg') + stat('PutWall B', 'content_avg')");
                c.Kpis.Add($"pack_single_util = {Sum("utilization", benches)} / {I(Benches)}");
                c.Kpis.Add("pack_multi_util = (stat('Pack A', 'utilization') + stat('Pack B', 'utilization')) / 2");
                c.Kpis.Add("sorter_h = stat('Chuted', 'input') / _obs_h");
                c.Kpis.Add($"recirculation = stat('{lastRing}', 'input') / max(1, stat('Scan > Induction', 'output'))");
                c.Kpis.Add("reject = stat('Reject', 'input') / max(1, stat('Scan > Induction', 'output'))");
                // a source tote sent round past its station (its full source leg): counted after the divert's through exit
                string recirc = "(" + string.Join(" + ", recircCounts.Select(r => $"(stat('{r.element}', 'tally:recirc[{r.dest}]:count') ?? 0)")) + ")";
                var srcIns = Enumerable.Range(1, Stations).Select(k => "SrcIn " + I(k)).ToList();
                c.Kpis.Add($"tote_recirc = {recirc} / max(1, {recirc} + {Sum("input", srcIns)})");
                c.Kpis.Add($"loop_max = get('{Ctl}', 'loopmax') ?? 0");
                c.Kpis.Add($"loop_avg = (get('{Ctl}', 'loopsum') ?? 0) / max(1, get('{Ctl}', 'loopn') ?? 0)");
                c.Kpis.Add("truck_util = team('Pallet trucks', 'utilization')");
                c.Kpis.Add("pusher_util = (team('Pusher W', 'utilization') + team('Pusher E', 'utilization')) / 2");
                c.Kpis.Add($"decant_h = {Sum("output", Enumerable.Range(1, 4).Select(d => "Decant " + I(d)))} / _obs_h");
                c.Kpis.Add($"dispatched_cages = {Sum("input", Enumerable.Range(1, 4).Select(d => "Trailer " + I(d)))}");
            }

            // ── synthetic data (fixed seeds) ─────────────────────────────────

            // SplitMix64: the data's own generator, independent of the model's streams
            private sealed class SplitMix
            {
                private ulong state;
                public SplitMix(ulong seed) { state = seed; }
                private ulong Next64()
                {
                    state += 0x9E3779B97F4A7C15UL;
                    ulong z = state;
                    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                    return z ^ (z >> 31);
                }
                public double NextDouble() => (Next64() >> 11) * (1.0 / 9007199254740992.0);
                public int Next(int n) => (int)(NextDouble() * n);
            }

            private sealed class Wave { public int Index; public double Time; public int Orders; public double Cutoff; }

            private sealed class OrderTables
            {
                public readonly Dictionary<string, List<string>> Batches = Table("bid", "station", "bdest", "kind");
                public readonly Dictionary<string, List<string>> Multi = Table("oid", "wall", "bench", "route", "cutoff", "noread", "nodest", "rounds", "kind");
                public readonly Dictionary<string, List<string>> Single = Table("oid", "wall", "bench", "route", "cutoff", "noread", "nodest", "rounds", "kind");
                public readonly Dictionary<string, List<string>> PickLines = new Dictionary<string, List<string>>
                { ["key"] = new List<string>(), ["sku"] = new List<string>(), ["qty"] = new List<string>() };

                private static Dictionary<string, List<string>> Table(params string[] columns)
                {
                    var t = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
                    foreach (string col in columns) t[col] = new List<string>();
                    return t;
                }
            }

            private List<Wave> StationaryWaves()
            {
                var list = new List<Wave>();
                int i = 1;
                for (double t = 0; t < horizon - 1; t += 1800) list.Add(new Wave { Index = i++, Time = t, Orders = 280, Cutoff = 1e9 });
                return list;
            }

            // the day 06:00–22:00 (t = 0 at 06:00): wave sizes by the hour's profile, cut-offs 14:00 / 18:00 / 21:30 (later
            // releases: the next day's); each same-day cut-off's last two waves released 75 / 60 min before it
            private static List<Wave> DayWaves()
            {
                var list = new List<Wave>();
                for (int i = 0; i < 32; i++)
                {
                    double t = i * 1800, h = 6 + t / 3600.0;
                    double f = h < 8 ? 0.6 : h < 10 ? 0.85 : h < 12 ? 1.0 : h < 14 ? 0.85 : h < 18 ? 0.75 : h < 21 ? 0.8 : 0.5;
                    double cutoff = h <= 13.0 ? 8 * 3600 : h <= 17.0 ? 12 * 3600 : h <= 20.5 ? 15.5 * 3600 : 1e9;
                    list.Add(new Wave { Time = t, Orders = (int)Math.Round(280 * f), Cutoff = cutoff });
                }
                foreach (double cut in new[] { 8 * 3600.0, 12 * 3600.0, 15.5 * 3600 })
                {
                    var last = list.Where(x => x.Cutoff == cut).OrderBy(x => x.Time).ToList();
                    last[last.Count - 2].Time = cut - 4500; last[last.Count - 1].Time = cut - 3600;
                }
                list = list.OrderBy(x => x.Time).ToList();
                for (int i = 0; i < list.Count; i++) list[i].Index = i + 1;
                return list;
            }

            private static int DrawSku(SplitMix r)
            {
                double u = r.NextDouble();
                return u < 0.65 ? 1 + r.Next(90) : u < 0.90 ? 91 + r.Next(150) : 241 + r.Next(360);
            }

            private static int DrawUnits(SplitMix r) { double u = r.NextDouble(); return u < 0.80 ? 1 : u < 0.95 ? 2 : 3; }
            private static int DrawLines(SplitMix r) { double u = r.NextDouble(); return u < 0.25 ? 2 : u < 0.55 ? 3 : u < 0.80 ? 4 : u < 0.95 ? 5 : 6; }

            // Orders and batches per wave: multi-line orders alternate between the walls, their lines spread round robin over
            // the stations; single-line orders alternate between the benches; per (wall / bench, station) the lines go into
            // batch totes of ≤ 12 units, each station's totes interleaved over the destinations. Each cut-off's routes
            // alternate between the sorter's west (1–12) and east (13–22) chutes.
            private OrderTables Orders(List<Wave> waves, ulong seed)
            {
                var r = new SplitMix(seed);
                var t = new OrderTables();
                var sideCount = new Dictionary<double, int>();
                int oid = 0, bid = 0, wallPtr = 0, benchPtr = 0;
                var stationPtr = new int[3];
                foreach (var wave in waves)
                {
                    var groups = new Dictionary<(int dest, int st), List<(int sku, int units)>>();
                    void AddLine(int dest, int st, int sku, int u)
                    {
                        if (!groups.TryGetValue((dest, st), out var l)) groups[(dest, st)] = l = new List<(int, int)>();
                        l.Add((sku, u));
                    }
                    void AddOrder(Dictionary<string, List<string>> tab, string o, int wall, int bench)
                    {
                        tab["Time"].Add(N(wave.Time)); tab["Name"].Add("Order"); tab["Q"].Add("1");
                        tab["oid"].Add(o); tab["wall"].Add(I(wall)); tab["bench"].Add(I(bench));
                        int nth = sideCount.TryGetValue(wave.Cutoff, out int sc) ? sc : 0;
                        sideCount[wave.Cutoff] = nth + 1;
                        tab["route"].Add(I(nth % 2 == 0 ? 1 + r.Next(12) : 13 + r.Next(Chutes - 12)));
                        tab["cutoff"].Add(wave.Cutoff.ToString("R", Inv));
                        tab["noread"].Add(r.NextDouble() < 0.01 ? "1" : "0");
                        tab["nodest"].Add(r.NextDouble() < 0.005 ? "1" : "0");
                        tab["rounds"].Add("0"); tab["kind"].Add("order");
                    }
                    int singles = (int)Math.Round(wave.Orders * 0.55), multis = wave.Orders - singles;
                    for (int i = 0; i < multis; i++)
                    {
                        string o = "O" + I(++oid);
                        int wall = 1 + (wallPtr++ % 2), n = DrawLines(r);
                        var lines = new List<(int sku, int units)>();
                        for (int j = 0; j < n; j++)
                        {
                            int st = 1 + (stationPtr[wall]++ % Stations), sku = DrawSku(r), u = DrawUnits(r);
                            AddLine(10 + wall, st, sku, u);
                            lines.Add((sku, u));
                        }
                        AddPicks(t, o, lines);
                        AddOrder(t.Multi, o, wall, 0);
                    }
                    for (int i = 0; i < singles; i++)
                    {
                        string o = "O" + I(++oid);
                        int bench = 1 + (benchPtr++ % Benches), st = 1 + (stationPtr[0]++ % Stations), sku = DrawSku(r), u = DrawUnits(r);
                        AddLine(20 + bench, st, sku, u);
                        AddPicks(t, o, new List<(int, int)> { (sku, u) });
                        AddOrder(t.Single, o, 0, bench);
                    }
                    var destOrder = new[] { 11, 12, 21, 22, 23, 24 };
                    for (int st = 1; st <= Stations; st++)
                    {
                        var queues = new List<Queue<(int dest, List<(int sku, int units)> tote)>>();
                        foreach (int dest in destOrder)
                        {
                            var q = new Queue<(int, List<(int, int)>)>();
                            if (groups.TryGetValue((dest, st), out var lines))
                            {
                                var tote = new List<(int, int)>(); int units = 0;
                                foreach (var ln in lines)
                                {
                                    if (units + ln.units > 12 && tote.Count > 0) { q.Enqueue((dest, tote)); tote = new List<(int, int)>(); units = 0; }
                                    tote.Add(ln); units += ln.units;
                                }
                                if (tote.Count > 0) q.Enqueue((dest, tote));
                            }
                            queues.Add(q);
                        }
                        for (bool any = true; any;)
                        {
                            any = false;
                            foreach (var q in queues)
                            {
                                if (q.Count == 0) continue;
                                any = true;
                                var (dest, tote) = q.Dequeue();
                                string b = "B" + I(++bid);
                                var tb = t.Batches;
                                tb["Time"].Add(N(wave.Time)); tb["Name"].Add("Batch"); tb["Q"].Add("1");
                                tb["bid"].Add(b); tb["station"].Add(I(st)); tb["bdest"].Add(I(dest)); tb["kind"].Add("batch");
                                AddPicks(t, b, tote);
                            }
                        }
                    }
                }
                return t;
            }

            // a pick list's lines, one per SKU (units added up)
            private static void AddPicks(OrderTables t, string key, List<(int sku, int units)> lines)
            {
                var bySku = new SortedDictionary<int, int>();
                foreach (var (sku, units) in lines) bySku[sku] = bySku.TryGetValue(sku, out int q) ? q + units : units;
                foreach (var kv in bySku) { t.PickLines["key"].Add(key); t.PickLines["sku"].Add(Sku(kv.Key)); t.PickLines["qty"].Add(I(kv.Value)); }
            }

            // the stock units of each SKU in the AS/RS at the start (the replenishers' reorder points take them off)
            private readonly double[] stockUnits = new double[Skus + 1];

            // the demand rate of a SKU at the design point (units per hour): 1 150 lines × the class's share of lines over
            // its SKUs × 1.25 units per line
            private static double UnitsPerHour(int j)
            {
                char cls = ClassOf(j);
                double share = cls == 'A' ? 0.65 / 90 : cls == 'B' ? 0.25 / 150 : 0.10 / 360;
                return 1150 * share * 1.25;
            }

            // The initial stock: 13 800 totes (90 % of the places), one SKU each with 1–24 pieces left; A 45 % of the totes, B
            // 33 %, C 22 %; each SKU's totes spread round robin over the aisles; per aisle A first, then B, C (shuffled within
            // a class), into the lanes nearest the lifts first, every level, one or two totes a lane.
            private List<DataTableConfig> InitialStock(ulong seed)
            {
                var r = new SplitMix(seed);
                var totes = new List<(int sku, int qty)>();
                void Spread(int first, int count, int total)
                {
                    for (int i = 0; i < total; i++) totes.Add((first + (i % count), 1 + r.Next(24)));
                }
                Spread(1, 90, 6210); Spread(91, 150, 4554); Spread(241, 360, 3036);
                var perAisle = Enumerable.Range(0, Aisles).Select(_ => new List<(int sku, int qty)>()).ToList();
                var seen = new Dictionary<int, int>();
                foreach (var tt in totes)
                {
                    int n = seen.TryGetValue(tt.sku, out int c0) ? c0 : 0;
                    seen[tt.sku] = n + 1;
                    perAisle[(tt.sku + n) % Aisles].Add(tt);
                    stockUnits[tt.sku] += tt.qty;
                }
                var tables = new List<DataTableConfig>();
                for (int a = 1; a <= Aisles; a++)
                {
                    var ordered = new List<(int sku, int qty)>();
                    foreach (char cls in "ABC")
                    {
                        var group = perAisle[a - 1].Where(x => ClassOf(x.sku) == cls).ToList();
                        Shuffle(group, r);
                        ordered.AddRange(group);
                    }
                    var lanes = new List<(string id, int row, int level)>();
                    foreach (char side in new[] { 'W', 'E' })
                        for (int n = 1; n <= Levels; n++)
                            for (int zi = 1; zi <= LaneRows; zi++)
                                lanes.Add((side + n.ToString("00", Inv) + "_" + zi.ToString("00", Inv), zi, n));
                    lanes = lanes.OrderByDescending(l => l.row).ThenBy(l => l.level).ToList();
                    var order = Enumerable.Range(0, lanes.Count).ToList();
                    Shuffle(order, r);
                    var single = new HashSet<int>(order.Take(Math.Max(0, 2 * lanes.Count - ordered.Count)));
                    var t = new DataTableConfig
                    {
                        Name = $"ASRS {I(a)} Stock", Source = DataSourceKind.Inline,
                        Columns = new Dictionary<string, List<string>> { ["lane"] = new List<string>(), ["position"] = new List<string>(), ["labels"] = new List<string>() },
                    };
                    int k = 0;
                    for (int li = 0; li < lanes.Count && k < ordered.Count; li++)
                        for (int p = 1; p <= (single.Contains(li) ? 1 : 2) && k < ordered.Count; p++)
                        {
                            var tt = ordered[k++];
                            t.Columns["lane"].Add(lanes[li].id);
                            t.Columns["position"].Add(I(p));
                            t.Columns["labels"].Add($"stock_{Sku(tt.sku)}={I(tt.qty)}; class={ClassOf(tt.sku)}; empty=0");
                        }
                    tables.Add(t);
                }
                return tables;
            }

            private static void Shuffle<T>(List<T> list, SplitMix r)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = r.Next(i + 1);
                    (list[i], list[j]) = (list[j], list[i]);
                }
            }
        }
    }
}
