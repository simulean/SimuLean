using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Transport;

namespace SimuLean.Testing
{
    // The automated container terminal showcase as a headless reference model: one ship call worked by six quay
    // cranes, lifting AGVs on a one-way apron, ten yard blocks with twin stacking cranes and a truck gate. Synthetic data
    // only. Time unit: seconds; distances in metres. World frame: +X from the sea to the land, +Z along the quay (quay
    // face at x 0, the ship at x < 0).
    public static partial class ReferenceModels
    {
        /// <summary>The horizon of <c>container_terminal</c> in the regression net (the call takes about 19 hours): the first
        /// two hours keep every piece working — the six cranes' sequences on their rail with the riding platforms, the AGVs
        /// under traffic with charging, the yard's look-ahead retrievals and rehandles on the twin cranes' rails, the gate's
        /// pickups and deliveries — while the suites that run every reference model stay fast. The whole call is
        /// <see cref="ContainerTerminal"/> with its default horizon, run on demand with and without dual cycling.</summary>
        public const double ContainerTerminalGateHorizon = 2 * 3600;

        // The crane split: the quay cranes' bays (first, last), four each (the last three), every crane working its bays in
        // the same direction (from the stern) and at the same pace, so neighbours stay a zone apart — at least three bays,
        // more than the 36 m the portals need: no crane ever waits for its neighbour's zone, nor stands with a leg over the
        // crossing at the bay its neighbour works.
        private static readonly (int first, int last)[] StsZones = { (1, 4), (5, 8), (9, 12), (13, 16), (17, 20), (21, 23) };


        private const int Bays = 23, Blocks = 10, MovesPerCrane = 250, CoversPerBay = 3;
        private const int Slots = 20, SeaSlots = 8, YardRows = 9, YardTiers = 4;

        /// <summary>
        /// The automated container terminal: one ship call of 3 000 moves (1 500 discharge + 1 500 load) at a 420 m quay.
        /// <b>Ship</b>: a storage laid out on the library's ContainerShip cell grid (23 bays 13.792 m apart with the funnel's
        /// and the deckhouse's slots, up to 19 deck rows and 17 hold rows, 9 deck tiers and 5–9 hold tiers as the hull
        /// allows, Lifo stacks), its waterline 4.5 m under the quay, three pontoon hatch covers per bay; it starts with its
        /// 1 500 import boxes and 69 covers from the table <c>Ship Bay Plan</c> (<c>contentsFrom</c>) and is worked by the
        /// table <c>Stowage Plan</c> (<c>workSequence</c>): per bay deck discharge, covers off (stacked on hatch rests in the
        /// hatch-cover lane on the quay under the crane), hold discharge, hold load, covers on, deck load, a lashing pause;
        /// each stack discharged from the top and loaded back from the bottom. <b>Six quay cranes</b> (team <c>STS</c>, 250 + 250 moves each; axes
        /// 3.67 / 1.5 / 0.75 m/s one after the other, load / unload 30 s) on one rail along the quay (36 m apart at the
        /// closest; each its zone of four bays, three for the last; legs that close the AGV lanes' level crossings over the
        /// land rail), each with two platforms riding on it (<c>ridesOn</c>, a hand-over place per bay of its zone; room for 3
        /// boxes out to the AGVs, 5 in from them),
        /// a look-ahead of 5 load boxes from the blocks and dual cycling when <paramref name="dualCycle"/>. <b>16 lifting
        /// AGVs</b> (14.5 m bodies 2 m apart; 5 m/s empty, 4 loaded, 5 s per 90° turn, load / unload 30 s) on one-way lanes
        /// (a hand-over lane along the quay under the cranes, two apron lanes behind the land rail, two lanes across the
        /// rail per bay, outside the legs of a crane working it, so an AGV stands aligned under the crane) under traffic with Avoid, re-routed round closed crossings and following a crane's riding
        /// platform, nearest vehicle first, parked between the blocks when idle, batteries of
        /// 150 kWh at 4 chargers (charge below 0.30 to 0.80, opportunity below 0.50). <b>Ten blocks</b> of 20 slots × 9 rows
        /// of stacks of 4 (lane grids with lane points), each two storages on one rail: the sea half (8 slots: this call's
        /// exports at the start, its imports as they come; three sea-side racks, each with an in bay and an out bay side by side,
        /// entered straight along the bay's axis) and the land
        /// half (12 slots: the boxes the trucks pick up and deliver, its stock published to a list), each with a transfer
        /// place clear of the stacks; twin stacking cranes (team <c>ASC nn</c>, gap 29 m, the sea crane's zone over the sea
        /// half, the land crane's over the land half); 65 % full at the start, in stacks of 1 to 4 of irregular heights, from
        /// the tables <c>Block nn Sea Stock</c> / <c>Block nn Land Stock</c>. <b>Gate</b>: 1 210 trucks by appointment over
        /// the day (peaks of 85 an hour), queuing in two visible lanes of four before the in-gate (the rest wait outside), half
        /// picking up an import (two lane combiners side by side pulling it from the land half's stock),
        /// half delivering an export (a lane separator unpacking it into the land half), each truck backed in with its chassis
        /// along the block under the land crane; 4 in-gate lanes (3.5 min on average), 2 out-gate lanes (1 min), the roads
        /// timed on their paths (driving past the lane and backing in), 10–20 min in the lane. Every box carries its shipping
        /// line (labels <c>line</c>, <c>reefer</c>: the view's colours, read by nothing in the model). Statistics through
        /// links and trackers; the KPIs read the results.
        /// </summary>
        /// <param name="horizon">The run's end in seconds (a day: the call ends inside it).</param>
        /// <param name="dualCycle">The quay cranes alternate a load and a discharge per cycle where their sequence allows it.</param>
        public static SimulationConfig ContainerTerminal(double horizon = 86400, bool dualCycle = false)
        {
            var c = New(1204, horizon);
            c.Network = new NetworkConfig { NodeCapacity = 1, SegmentCapacity = 1 };
            var crossings = TerminalApron(c.Network);

            // ── the ship: bays of deck and hold stacks, hatch covers and their park lanes ──
            var ship = El("Ship", "StorageSystem");
            var ss = ship.SettingsAs<StorageSystemSettings>();
            ss.LaneGrids = new List<StorageLaneGridSettings>();
            ss.Lanes = new List<StorageLaneSettings>();
            for (int b = 1; b <= Bays; b++)
            {
                string bb = Two(b);
                ss.LaneGrids.Add(new StorageLaneGridSettings
                {
                    Pattern = "B" + bb + "D{x:2}", X = DeckRowX(b), Y = DeckY, Z = BayZ(b), CountX = DeckRows(b), PitchX = RowPitch,
                    Capacity = DeckTiers, Access = AccessDiscipline.Lifo,
                });
                ss.LaneGrids.Add(new StorageLaneGridSettings
                {
                    Pattern = "B" + bb + "H{x:2}", X = HoldRowX(b), Y = HoldY(b), Z = BayZ(b), CountX = HoldRows(b), PitchX = RowPitch,
                    Capacity = HoldTiersAt(b), Access = AccessDiscipline.Lifo,
                });
                for (int n = 1; n <= CoversPerBay; n++)
                    ss.Lanes.Add(StorageLaneSettings.Of(CoverSeat(b, n), CoverX(b, n), CoverSeatY, BayZ(b), 1, AccessDiscipline.Lifo));
            }
            // a bay's covers stacked on hatch rests (2.25 m high) in the hatch-cover lane on the quay, under the crane working
            // the hold, turned to take their 13.1 m side across the quay
            for (int b = 1; b <= Bays; b++)
                ss.LaneGrids.Add(new StorageLaneGridSettings
                {
                    Pattern = CoverPark(b), X = CoverParkX, Y = HatchRestTop, Z = BayZ(b), Yaw = 90, Capacity = CoversPerBay,
                    Access = AccessDiscipline.Lifo,
                });
            ss.LanePoints = true;
            ss.ContentsFrom = "Ship Bay Plan";
            ss.WorkSequence = "Stowage Plan";
            ss.DualCycle = dualCycle;
            ss.LookAhead = 5;
            // a crane waiting for its next step waits at that step's bay (its AGVs' crossing in its own window)
            ss.ApproachBeforeStart = true;
            ss.LookAheadFrom = new List<string>();
            for (int j = 1; j <= Blocks; j++) ss.LookAheadFrom.Add(BlockName(j) + " Sea");
            ship.Set("location", "Ship Berth");
            ship.Set("transportBy.team", "STS");
            Add(c, ship);
            var plan = ShipPlan();
            c.Tables.Add(plan.bayPlan);
            c.Tables.Add(plan.stowage);

            // the quay cranes on one rail along the quay, each over the bays of its zone
            var sts = new ResourceTeamConfig
            {
                Id = "STS", Name = "STS", Travel = TravelKind.Axes, Units = ResourceUnits.Physical,
                AxisSpeed = new[] { 3.67, 1.5, 0.75 }, AxesSequential = true,
            };
            sts.Set("rail.axis", "Z");
            // the portals' bogies reach 17.45 m each side of a crane's centre: 36 m between neighbours (the spec's spacing)
            sts.Set("rail.gap", 36.0);
            sts.Set("rail.from", 20.0);
            sts.Set("rail.to", 400.0);
            // the cranes start spread over their zones (each its own draw), not all at their zones' first bays
            sts.Set("rail.startInZone", true);
            // the AGV lanes over the land rail close while a crane's leg stands over them: the StsCrane's legs stand 17.3 m
            // clear along the quay (nothing joins them below 10 m) and each leg's 8-wheel bogie set runs outward from its
            // inner face to 17.45 m from the crane's centre; widened by half an AGV's width (3 m) each side, so the AGVs
            // cross under a crane within 7.15 m of its centre
            sts.Set("rail.crossings", crossings);
            sts.Set("rail.legs", new[] { -18.95, -7.15, 7.15, 18.95 });
            for (int k = 1; k <= StsZones.Length; k++)
            {
                var z = StsZones[k - 1];
                string home = "home:" + Sts(k);
                // at its zone's first bay, where its sequence starts
                c.Network.Nodes.Add(NetworkNodeConfig.Of(home, StsX, 0, BayZ(z.first)));
                sts.Members.Add(new ResourceMemberConfig
                {
                    Name = Sts(k), HomeNode = home, LoadTime = 30, UnloadTime = 30,
                    ZoneFrom = Mm(BayZ(z.first) - BayPitch / 2), ZoneTo = Mm(BayZ(z.last) + BayPitch / 2),
                });

                // the platforms riding on the crane: discharges out to the AGVs, loads in from them (a place per bay)
                var places = new List<string>();
                for (int b = z.first; b <= z.last; b++) places.Add(HandOver(b));
                var platOut = Queue(Sts(k) + " Platform Out", 3);
                platOut.SettingsAs<QueueSettings>().RidesOn = Sts(k);
                platOut.SettingsAs<QueueSettings>().RideNodes = new List<string>(places);
                platOut.Set("transportBy.team", "AGV");
                platOut.Set("outputStrategy.strategyType", "BestScore");
                platOut.Set("outputStrategy.scoreExpression", "-out.content");
                platOut.Set("outputStrategy.whenBestFull", "Wait");
                Add(c, platOut);
                var platIn = Queue(Sts(k) + " Platform In", 5);
                platIn.SettingsAs<QueueSettings>().RidesOn = Sts(k);
                platIn.SettingsAs<QueueSettings>().RideNodes = places;
                platIn.Set("offerOrder", "AnyAccepted");
                platIn.Set("inputStrategy.strategyType", "Condition");
                platIn.Set("inputStrategy.condition", "item.crane == " + k.ToString(CultureInfo.InvariantCulture));
                Add(c, platIn);
                Connect(c, "Ship", platOut.Id);
                Connect(c, platIn.Id, "Ship");
            }
            c.ResourceTeams.Add(sts);

            // ── the yard: ten blocks, each with its racks, its twin stacking cranes and its truck lanes ──
            for (int j = 1; j <= Blocks; j++) TerminalBlock(c, j);
            c.Tables.AddRange(YardStock());

            // ── the AGVs ──
            var parking = new List<string>();
            for (int p = 1; p <= 12; p++) parking.Add("Parking " + Two(p));
            var chargers = new List<string> { "Charger 1", "Charger 2", "Charger 3", "Charger 4" };
            var agv = new ResourceTeamConfig
            {
                Id = "AGV", Name = "AGV", Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 5, SpeedLoaded = 4,
                TurnTime = 5, Bidirectional = true, Traffic = true, TrafficDeadlocks = TrafficDeadlocks.Avoid, Assignment = AssignmentMode.ResourceFirst,
                ResourceOrder = "|distance", ParkingNodes = parking, ParkWhenIdle = true, ReturnHome = false,
                // the bodies: 14.5 m long, 2 m apart nose to tail; either end leads (all-wheel steer): an AGV backs out of a
                // rack bay, a parking or charger spur
                VehicleLength = 14.5, VehicleGap = 2,
                // a route that meets a crossing a crane's legs close goes round it by another lane across the rail
                RerouteAtCrossings = true, RerouteRetry = 30, FollowRiders = true,
                Energy = new EnergySettings
                {
                    Capacity = 150, Initial = 0.55, UsePerHourIdle = 2, UsePerHourBusy = 15, ChargeRate = 200,
                    ChargeBelow = 0.30, ChargeTo = 0.80, OpportunityBelow = 0.50, ReleaseAbove = 0.40, Chargers = chargers,
                },
            };
            for (int i = 1; i <= 16; i++)
                agv.Members.Add(new ResourceMemberConfig
                {
                    Name = "AGV " + Two(i), LoadTime = 30, UnloadTime = 30, HomeNode = i <= 12 ? parking[i - 1] : chargers[i - 13],
                });
            c.ResourceTeams.Add(agv);

            // ── the gate: trucks by appointment, half picking up an import, half delivering an export ──
            TerminalGate(c);

            // ── the model's KPIs and their display records ──
            string Yard(string what)
            {
                var parts = new List<string>();
                for (int j = 1; j <= Blocks; j++)
                    foreach (string half in new[] { " Sea", " Land" }) parts.Add($"stat('{BlockName(j)}{half}', '{what}')");
                return "(" + string.Join(" + ", parts) + ")";
            }
            // the berth time: the ship's turn once its last step is done, the time so far before
            c.Kpis.Add("_berth_hours = max(1, stat('Ship', 'ship_turn') > 0 ? stat('Ship', 'ship_turn') : now()) / 3600");
            c.Kpis.Add("berth_moves_per_hour = stat('Ship', 'moves') / _berth_hours");
            c.Kpis.Add("moves_per_crane_hour = berth_moves_per_hour / 6");
            c.Kpis.Add("dual_cycle_share = stat('Ship', 'dual_cycles') / max(1, stat('Ship', 'moves'))");
            c.Kpis.Add("agv_utilization = team('AGV', 'utilization')");
            c.Kpis.Add("agv_empty_share = team('AGV', 'distance_empty') / max(1, team('AGV', 'distance'))");
            c.Kpis.Add($"yard_occupancy = {Yard("content_avg")} / {Blocks * Slots * YardRows * YardTiers}");
            c.Kpis.Add($"rehandles_per_100 = 100 * {Yard("relocations")} / max(1, {Yard("putaways")} + {Yard("retrievals")})");
            c.Kpis.Add("truck_turn_min = stat('Truck Exit', 'tis_avg') / 60");
            c.Kpis.Add("trucks_per_hour = stat('Truck Exit', 'input') / max(1, now()) * 3600");
            c.Kpis.Add("mean_charge = team('AGV', 'charge_avg')");
            c.KpiDisplay.AddRange(new[]
            {
                "moves_per_crane_hour: label=\"Moves per crane hour\" unit=/h format=N1 target=28 warn=22",
                "berth_moves_per_hour: label=\"Berth moves per hour\" unit=/h format=N0 target=170 warn=150",
                "Ship.ship_turn: label=\"Ship turn\" unit=s format=N0 better=lower target=86400 warn=108000",
                "Ship.moves: label=\"Container moves\" format=N0",
                "dual_cycle_share: label=\"Moves in a dual cycle\" format=P0",
                "team:STS.state:STARVED_VEHICLE: label=\"Quay cranes waiting for an AGV (share of the run)\" format=P1 better=lower",
                "agv_utilization: label=\"AGV utilisation\" format=P0 target=0.65 warn=0.55",
                "agv_empty_share: label=\"AGV distance driven empty\" format=P0 better=lower target=0.40 warn=0.50",
                "yard_occupancy: label=\"Yard occupancy\" format=P0",
                "rehandles_per_100: label=\"Rehandles per 100 yard moves\" format=N1 better=lower target=8 warn=15",
                "truck_turn_min: label=\"Truck turn time\" unit=min format=N0 better=lower target=45 warn=60",
                "traffic.deadlocks_resolved: label=\"Forced deadlock resolutions\" format=N0 target=0 warn=0.5 better=lower",
                "team:AGV.state:CHARGING: label=\"AGVs charging\" format=P0 better=lower",
                "mean_charge: label=\"Mean AGV charge\" format=P0 target=0.6 warn=0.35",
            });
            return c;
        }

        // ── geometry ─────────────────────────────────────────────────────────

        // The ship: the library's ContainerShip (Tools/Blender/specs/ContainerShip.json) moored starboard side to, its hull
        // on the berthing line (the fenders' face, x 0; its centreline at x −24.1, half its beam off), amidships at z 210,
        // its bow to +z and its design waterline on the sea, 4.5 m under the quay (the QuayKit's deck above water).
        // Every cell is the spec's grid: Cell_Origin_Hold / _Deck + (row − 1) · 2.540 across, (tier − 1) · 2.591 up and the
        // model bay's distance from bay 1 aft (13.792 per bay, the deckhouse's 12 m after bay 9 and the funnel's 10 m after
        // bay 17). The model counts its bays from the bow; the model's bays here count from the stern (bay b = model bay
        // 24 − b), so the quay cranes' zones run with the quay. Each bay has its own rows and hold tiers where the hull
        // narrows, three pontoon hatch covers across (the spec's cover layout) and nine deck tiers on them.
        private const double ShipX = -24.1, ShipZ = 210, Waterline = -4.5;
        private const double BayPitch = 13.792, RowPitch = 2.540, TierPitch = 2.591, CellZ = 157.312;
        private const double HoldOriginX = -20.32, TankTop = -12.4, DeckOriginX = -22.86, CoverTop = 17.9, CoamingTop = 17.0;
        // per model bay 1 … 23 (from the bow)
        private static readonly int[] HoldRowsOf = { 15, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 15 };
        private static readonly int[] HoldTiersOf = { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 7, 5 };
        private static readonly int[] DeckRowsOf = { 17, 17, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 19, 17, 17 };
        private const int MaxHoldRows = 17, MaxDeckRows = 19, HoldTiers = 9, DeckTiers = 9;

        private static int ModelBay(int b) => Bays + 1 - b;
        private static double ModelBayOffset(int m) => (m - 1) * BayPitch + (m > 9 ? 12 : 0) + (m > 17 ? 10 : 0);
        // a bay's position along the quay
        private static double BayZ(int b) => Mm(ShipZ + CellZ - ModelBayOffset(ModelBay(b)));
        private static int HoldRows(int b) => HoldRowsOf[ModelBay(b) - 1];
        private static int DeckRows(int b) => DeckRowsOf[ModelBay(b) - 1];
        private static int HoldTiersAt(int b) => HoldTiersOf[ModelBay(b) - 1];
        // the first row of a bay (rows 1 … of the bay = the spec's rows first … where the hull narrows), from the sea side
        private static double DeckRowX(int b) => Mm(ShipX + DeckOriginX + RowPitch * (MaxDeckRows - DeckRows(b)) / 2);
        private static double HoldRowX(int b) => Mm(ShipX + HoldOriginX + RowPitch * (MaxHoldRows - HoldRows(b)) / 2);
        private static double DeckY => Mm(Waterline + CoverTop);
        // a short hold loses its lowest tiers
        private static double HoldY(int b) => Mm(Waterline + TankTop + TierPitch * (HoldTiers - HoldTiersAt(b)));
        // the hatch covers across a bay (the spec's layout: the coaming's width split in three, 0.06 m apart), from the sea
        // side; each cover seated on the coaming
        private static double CoverX(int b, int n)
        {
            double total = 2 * (HoldRows(b) * RowPitch / 2 + 0.15 + 0.25) + 0.2, w = (total - (CoversPerBay - 1) * 0.06) / CoversPerBay;
            return Mm(ShipX - total / 2 + w / 2 + (n - 1) * (w + 0.06));
        }

        private static double CoverSeatY => Mm(Waterline + CoamingTop);

        // positions in millimetres
        private static double Mm(double v) => Math.Round(v, 3);

        // The quay: the berthing line at x 0, the quay cranes' rails at x 3.0 (sea) and 33.5 (land), the cranes' centre at
        // 18.25. Under the portal, from the sea: the hatch-cover lane (covers turned, 13.1 m across, x 3.7 to 16.8), the
        // AGVs' two hand-over lanes (x 19, 22.75) and pass lane (x 26.5), 3.75 m apart, under the portal trolley's travel (5.85
        // to 30.65), clear of the land rail's bogies (x 32.9).
        private const double StsX = 18.25, LandRailX = 33.5, CoverParkX = 10.25, HatchRestTop = 2.25;
        private const double PassX = 26.5;
        // a bay's hand-over place: the odd bays' on the lane nearest the sea, the even bays' on the next
        private static double HandOverX(int b) => b % 2 == 1 ? 19 : 22.75;
        // a block's centre along the quay and its slots across the yard (x: sea → land)
        private static double BlockZ(int j) => 61.5 + 33 * (j - 1);
        private static double SlotX(int s) => 96.25 + 12.5 * s;
        // the block's sea-side racks (an AGV under a rack ends 1 m short of the first stacks) and its land-side truck places:
        // a truck backed in with its chassis along the block under the land crane, its rear 1.5 m from the last stacks
        private const double RackX = 82, TruckX = 347.8, TruckLaneStep = 5;
        private static double PickupZ(int j) => BlockZ(j) - 3;
        private static double DeliveryZ(int j) => BlockZ(j) + 3;

        private static string Two(int n) => n.ToString("00", CultureInfo.InvariantCulture);
        private static string Sts(int k) => "STS " + k.ToString(CultureInfo.InvariantCulture);
        private static string BlockName(int j) => "Block " + Two(j);
        private static string Asc(int j) => "ASC " + Two(j);
        private static string HandOver(int b) => "Hand-over " + Two(b);
        private static string CoverSeat(int b, int n) => "C" + Two(b) + "_" + n.ToString(CultureInfo.InvariantCulture);
        private static string CoverPark(int b) => "P" + Two(b);
        private static string Rack(int j, int i) => "Rack " + Two(j) + "." + i.ToString(CultureInfo.InvariantCulture);
        private static string YardLane(string half, int slot, int r) => half + Two(slot + 1) + "R" + r.ToString(CultureInfo.InvariantCulture);

        // The AGV apron (one-way, node and track capacity 1): the hand-over lane along the quay under the cranes (x 19, +z, a
        // place per bay); behind the land rail the back lane (x 44, +z) and the apron lane (x 54, −z) with the racks' spurs
        // (x 82, two per rack, each through an approach point on its bay's axis), joined at z 6 and z 416 and linked both ways at every second bay. Per bay two lanes cross
        // the land rail straight, BayLane before and after the bay's line: outside the legs of a crane working the bay (its
        // AGVs never wait for it), and with a straight run along the quay of more than a body and its gap (16.5 m) into the
        // place and out of it, so an AGV stands aligned under the crane, its box along the bay as the spreader holds it. One
        // lane comes from the back lane onto the hand-over lane before the place, the other leaves it after the place for the
        // back lane; an AGV whose lanes a crane closes goes on along the hand-over lane to the next bay's. Parking in the gaps
        // between the blocks (two south of block 1) and 4 chargers south of block 1, each spur 18 m long (an
        // AGV parked there keeps its body, 14.5 m and the 2 m gap, off the lane); a spur within 7 m of another junction leaves
        // from it (a body never covers two junctions a few metres apart). Every track over the land rail has a node on the
        // rail line (x 33.5): the level crossings the quay cranes' legs close. Every spur ends in a dead end; a rack bay's spur
        // bends at its approach point, so validation counts that point as a junction with a two-way track to the apron lane
        // (Avoid is no longer certain there, and the forced resolutions count what it misses). Returns the level crossings.
        private static List<string> TerminalApron(NetworkConfig net)
        {
            const double apronX = 54, standX = 72, south = 6, north = 416;
            var crossings = new List<string>();
            var at = new Dictionary<string, (double x, double z)>();
            void Node(string id, double x, double z) { net.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z)); at[id] = (x, z); }
            void Way(string a, string b) => net.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, TrackType.TravelPath));
            void Spur(string a, string b) => net.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, true, TrackType.TravelPath));
            // a one-way track over the land rail: through a node on the rail line
            void Over(string a, string b, string crossing)
            {
                var (ax, az) = at[a];
                var (bx, bz) = at[b];
                Node(crossing, LandRailX, az + (bz - az) * (LandRailX - ax) / (bx - ax));
                crossings.Add(crossing);
                Way(a, crossing);
                Way(crossing, b);
            }

            Node("Ship Berth", ShipX, ShipZ);
            // three lanes along the quay (+z), each with its nodes in order: the pass lane, where the bays' lanes across the rail
            // join and leave it, and two hand-over lanes (the odd bays' places on one, the even bays' on the other), where an AGV
            // runs straight a body and its gap into a bay's place and out of it; per bay a lane over from the pass lane to its
            // hand-over lane and one back. A bay's stretch of hand-over lane holds no other bay's way in before its place: an
            // AGV reaches the place only by the bay's own lanes across the rail, which the crane working it never closes
            void Lane(double x, List<(string id, double z)> nodes)
            {
                nodes.Sort((p, q) => p.z.CompareTo(q.z));
                foreach (var n in nodes) Node(n.id, x, n.z);
                for (int i = 1; i < nodes.Count; i++) Way(nodes[i - 1].id, nodes[i].id);
            }
            var pass = new List<(string id, double z)>();
            var odd = new List<(string id, double z)>();
            var even = new List<(string id, double z)>();
            for (int b = 1; b <= Bays; b++)
            {
                pass.Add((QuayIn(b), BayZ(b) - BayLane));
                pass.Add((QuayOut(b), BayZ(b) + BayLane));
                var place = b % 2 == 1 ? odd : even;
                place.Add((PlaceIn(b), BayZ(b) - Straight));
                place.Add((HandOver(b), BayZ(b)));
                place.Add((PlaceOut(b), BayZ(b) + Straight));
            }
            Lane(PassX, pass);
            Lane(HandOverX(1), odd);
            Lane(HandOverX(2), even);
            for (int b = 1; b <= Bays; b++)
            {
                Way(QuayIn(b), PlaceIn(b));
                Way(PlaceOut(b), QuayOut(b));
            }

            // the apron lanes: the landward one southbound (x 54, the racks, parking and chargers off it), the seaward one
            // northbound (x 44, the bays' crossings off it); linked both ways at every second bay
            // parking in the gaps between the blocks, clear of the outer rack bays: one per block, two south of block 1
            var parkingZ = new List<double> { BlockZ(1) - ParkOff - 9, BlockZ(1) - ParkOff };
            for (int j = 1; j <= Blocks; j++) parkingZ.Add(BlockZ(j) + ParkOff);
            var apron = new List<(string id, double z)>();
            for (int p = 1; p <= 12; p++) apron.Add(("Apron P" + Two(p), parkingZ[p - 1]));
            for (int b = 1; b <= Bays; b++)
                if (Linked(b)) { apron.Add((ApronIn(b), BayZ(b) - BayLane)); apron.Add((ApronOut(b), BayZ(b) + BayLane)); }
            for (int j = 1; j <= Blocks; j++)
                for (int i = 1; i <= 3; i++)
                    foreach (bool input in new[] { true, false }) apron.Add((ApronRack(j, i, input), RackZ(j, i, input)));
            for (int ch = 1; ch <= 4; ch++) apron.Add(("Apron C" + ch.ToString(CultureInfo.InvariantCulture), ChargerZ(ch)));
            apron.Sort((x, y) => y.z.CompareTo(x.z));
            apron.Insert(0, ("Apron N", north));
            apron.Add(("Apron S", south));
            // a spur's junction within SpurMerge of a kept junction is that junction (a body's length never covers two of them
            // a few metres apart): the bay links' junctions first, then the racks', then the parking and chargers'
            var junction = new Dictionary<string, string>();
            var lane = new List<(string id, double z)>();
            int Rank(string id) => id.EndsWith(" In", StringComparison.Ordinal) || id.EndsWith(" Out", StringComparison.Ordinal) || id == "Apron N" || id == "Apron S" ? 0
                : id.StartsWith("Apron P", StringComparison.Ordinal) || id.StartsWith("Apron C", StringComparison.Ordinal) ? 2 : 1;
            foreach (int rank in new[] { 0, 1, 2 })
                foreach (var a in apron)
                {
                    if (Rank(a.id) != rank) continue;
                    var near = rank == 0 ? default : lane.Find(o => Math.Abs(o.z - a.z) < SpurMerge);
                    if (near.id != null) { junction[a.id] = near.id; continue; }
                    junction[a.id] = a.id;
                    lane.Add(a);
                }
            lane.Sort((x, y) => y.z.CompareTo(x.z));
            foreach (var a in lane) Node(a.id, apronX, a.z);
            for (int i = 1; i < lane.Count; i++) Way(lane[i - 1].id, lane[i].id);
            var back = new List<(string id, double z)> { ("Back S", south) };
            for (int b = 1; b <= Bays; b++) { back.Add((BackIn(b), BayZ(b) - BayLane)); back.Add((BackOut(b), BayZ(b) + BayLane)); }
            back.Add(("Back N", north));
            back.Sort((p, q) => p.z.CompareTo(q.z));
            foreach (var a in back) Node(a.id, BackX, a.z);
            for (int i = 1; i < back.Count; i++) Way(back[i - 1].id, back[i].id);
            Way("Apron S", "Back S");
            Way("Back N", "Apron N");
            // the level crossings: per bay a lane in and a lane out, straight across the land rail on either side of the
            // bay's line, outside the legs of a crane working that bay
            for (int b = 1; b <= Bays; b++)
            {
                if (Linked(b)) Way(ApronIn(b), BackIn(b));
                Over(BackIn(b), QuayIn(b), "Crossing " + Two(b) + " In");
                Over(QuayOut(b), BackOut(b), "Crossing " + Two(b) + " Out");
                if (Linked(b)) Way(BackOut(b), ApronOut(b));
            }
            for (int p = 1; p <= 12; p++)
            {
                Node("Parking " + Two(p), standX, parkingZ[p - 1]);
                Spur(junction["Apron P" + Two(p)], "Parking " + Two(p));
            }
            for (int ch = 1; ch <= 4; ch++)
            {
                string id = "Charger " + ch.ToString(CultureInfo.InvariantCulture);
                Node(id, standX, ChargerZ(ch));
                Spur(junction["Apron C" + ch.ToString(CultureInfo.InvariantCulture)], id);
            }
            // a rack bay's spur: from its junction to an approach point on the bay's axis, a body and its gap before the bay, then
            // straight in, so an AGV drives (and backs out) square to the rack and its box never turns under the arms
            for (int j = 1; j <= Blocks; j++)
                for (int i = 1; i <= 3; i++)
                    foreach (bool input in new[] { true, false })
                    {
                        string bay = RackBay(j, i, input), approach = Rack(j, i) + (input ? " In" : " Out") + " Approach";
                        Node(approach, RackX - Straight, RackZ(j, i, input));
                        Node(bay, RackX, RackZ(j, i, input));
                        Spur(junction[ApronRack(j, i, input)], approach);
                        Spur(approach, bay);
                    }
            return crossings;
        }

        private static double ChargerZ(int ch) => 6 + 6 * ch;

        // a rack's two bays side by side across the block, the In bay (imports set down for the stacking crane) on its −z side
        // and the Out bay (exports for the AGVs) on its +z side, each with its own arms: the racks 9 m apart, the bays
        // RackBayPitch apart (a rack's 4.4 m frame and a hair); parking in the gaps between the blocks, ParkOff from a block's
        // centre (clear of its outer rack bays)
        private const double RackBayPitch = 4.5, ParkOff = 16.5;
        private static double RackZ(int j, int i, bool input) => BlockZ(j) + 9 * (i - 2) + (input ? -1 : 1) * RackBayPitch / 2;
        private static string RackBay(int j, int i, bool input) => Rack(j, i) + (input ? " In Bay" : " Out Bay");
        private static string ApronRack(int j, int i, bool input) => "Apron " + Two(j) + "." + i.ToString(CultureInfo.InvariantCulture) + (input ? " In Spur" : " Out Spur");

        // a bay's two lanes across the land rail, 23 m each side of its line: past the legs of a crane working the bay (18.95 m)
        // and a body with its gap (16.5 m) of straight hand-over lane to the place; the lanes of bays three apart (41.4 m) stay
        // 4.6 m apart
        private const double BayLane = 23;
        private static string QuayIn(int b) => "Pass " + Two(b) + " In";
        private static string QuayOut(int b) => "Pass " + Two(b) + " Out";
        // the straight run into a bay's place and out of it: an AGV's body and its gap
        private const double Straight = 16.5;
        private static string PlaceIn(int b) => "Place " + Two(b) + " In";
        private static string PlaceOut(int b) => "Place " + Two(b) + " Out";
        private static string ApronIn(int b) => "Apron " + Two(b) + " In";
        private static string ApronOut(int b) => "Apron " + Two(b) + " Out";
        private static string BackIn(int b) => "Back " + Two(b) + " In";
        private static string BackOut(int b) => "Back " + Two(b) + " Out";
        private const double BackX = 44, SpurMerge = 7;
        // the two apron lanes are linked (both ways) at every LinkEvery-th bay
        private const int LinkEvery = 2;
        private static bool Linked(int b) => (b - 1) % LinkEvery == 0 || b == Bays;

        // A block: 20 slots × 9 rows of stacks of 4 (a point per stack) as two storages on one rail — the sea half (slots 1–8:
        // this call's boxes, its exports at the start and its imports as they come) fed and emptied through three sea-side
        // racks (an in bay and an out bay each), and the land half (slots 9–20: the boxes the trucks pick up and
        // deliver) publishing its stock to a list —, its twin stacking cranes and its two truck lanes (a pickup combiner
        // pair, a truck each, and a delivery separator) with their roads from the in-gate and to the out-gate.
        private static void TerminalBlock(SimulationConfig c, int j)
        {
            string bn = BlockName(j), team = Asc(j), jj = Two(j);
            string sea = bn + " Sea", land = bn + " Land";
            double zc = BlockZ(j);
            string pickAt = "Lane " + jj + " Pickup", dropAt = "Lane " + jj + " Delivery";
            // each half's location (the drop a put-away request to the rail team carries, where a retrieval is set down) is a
            // free transfer place in its own crane's zone: the sea half's between two racks, the land half's beside the
            // truck places; the truck lanes' points are where a truck's box stands (its LoadSocket): two places side by side
            // across the lane (the pickup's second 5 m towards the block's −z side, the delivery's 5 m towards +z)
            c.Network.Nodes.Add(NetworkNodeConfig.Of(sea + " Transfer", RackX, 0, zc + 4.5));
            c.Network.Nodes.Add(NetworkNodeConfig.Of(land + " Transfer", TruckX, 0, zc + 12));
            c.Network.Nodes.Add(NetworkNodeConfig.Of(pickAt, TruckX, 0, PickupZ(j)));
            c.Network.Nodes.Add(NetworkNodeConfig.Of(pickAt + " 2", TruckX, 0, PickupZ(j) - TruckLaneStep));
            c.Network.Nodes.Add(NetworkNodeConfig.Of(dropAt, TruckX, 0, DeliveryZ(j)));
            c.Network.Nodes.Add(NetworkNodeConfig.Of(dropAt + " 2", TruckX, 0, DeliveryZ(j) + TruckLaneStep));

            ElementConfig Half(string id, string prefix, int firstSlot, int slots)
            {
                var e = El(id, "StorageSystem");
                var s = e.SettingsAs<StorageSystemSettings>();
                s.LaneGrids = new List<StorageLaneGridSettings>
                {
                    new StorageLaneGridSettings
                    {
                        Pattern = prefix + "{x:2}R{z}", X = SlotX(firstSlot), Z = zc - 4 * 2.54, CountX = slots, CountZ = YardRows,
                        PitchX = 12.5, PitchZ = 2.54, Capacity = YardTiers, Access = AccessDiscipline.Lifo,
                    },
                };
                s.LanePoints = true;
                s.ContentsFrom = id + " Stock";
                s.LocationPolicy = "Score";
                s.RelocationPolicy = "ClosestSpot";
                e.Set("location", id + " Transfer");
                e.Set("transportBy.team", team);
                Add(c, e);
                return e;
            }
            // the sea half: an import goes on an empty stack or one of imports, never on an export still to load; the
            // nearest the sea first
            var seaHalf = Half(sea, "S", 0, SeaSlots);
            var sh = seaHalf.SettingsAs<StorageSystemSettings>();
            sh.PlacementScore = "(lane.count == 0 ? 0 : (top.kind == 'import' ? 5 : -100)) + lane.count - lane.x / 20";
            // an import goes from its rack straight to the stack its placement picks, and an export from its stack straight to
            // its rack: the sea crane sets each down where it goes
            sh.DeliverToLane = true;
            // the land half: a delivered export on an empty stack or one of exports, never on an import; the nearest the
            // land first; a truck takes the import on top of a stack where there is one, the nearest the land
            var landHalf = Half(land, "L", SeaSlots, Slots - SeaSlots);
            var ls = landHalf.SettingsAs<StorageSystemSettings>();
            ls.PlacementScore = "(lane.count == 0 ? 0 : (top.kind == 'import' ? -100 : 5)) + lane.count + lane.x / 20";
            ls.RetrievalScore = "(top.id == item.id ? 100 : 0) + lane.x / 10";
            ls.ScorePulls = true;
            // a delivered export goes straight to the stack its placement picks: the land crane sets it on that stack's top
            ls.DeliverToLane = true;
            string list = land + " Stock";
            c.Lists.Add(new ListConfig { Id = list, Name = list });
            c.Connections.Add(new ConnectionConfig(land, list, "PushToList"));

            // the twin stacking cranes: the sea crane's zone over the sea half, the land crane's over the land half
            var asc = new ResourceTeamConfig
            {
                Id = team, Name = team, Travel = TravelKind.Axes, Units = ResourceUnits.Physical, AxisSpeed = new[] { 3.33, 1.0, 1.5 },
                ResourceOrder = "|distance",
            };
            asc.Set("rail.axis", "X");
            asc.Set("rail.gap", 29.0);
            asc.Set("rail.from", RackX);
            asc.Set("rail.to", 352.0);
            asc.Set("rail.startInZone", true);
            foreach (var (side, x, from, to) in new[] { ("Sea", 100.0, RackX, 200.0), ("Land", 330.0, 190.0, 352.0) })
            {
                string home = "home:" + team + " " + side;
                c.Network.Nodes.Add(NetworkNodeConfig.Of(home, x, 0, zc));
                asc.Members.Add(new ResourceMemberConfig
                {
                    Name = team + " " + side, HomeNode = home, LoadTime = 30, UnloadTime = 30, ZoneFrom = from, ZoneTo = to,
                });
            }
            c.ResourceTeams.Add(asc);

            // the sea-side racks: an import is dropped at a rack of its block, an export picked up from one
            for (int i = 1; i <= 3; i++)
            {
                var rin = Queue(Rack(j, i) + " In", 1);
                rin.Set("location", RackBay(j, i, true));
                rin.Set("inputStrategy.strategyType", "Condition");
                rin.Set("inputStrategy.condition", "item.block == " + j.ToString(CultureInfo.InvariantCulture));
                rin.Set("transportBy.team", team);
                Add(c, rin);
                Connect(c, rin.Id, sea);
                for (int k = 1; k <= StsZones.Length; k++) Connect(c, Sts(k) + " Platform Out", rin.Id);
                var rout = Queue(Rack(j, i) + " Out", 1);
                rout.Set("location", RackBay(j, i, false));
                rout.Set("transportBy.team", "AGV");
                Add(c, rout);
                Connect(c, sea, rout.Id);
                for (int k = 1; k <= StsZones.Length; k++) Connect(c, rout.Id, Sts(k) + " Platform In");
            }

            // the truck lanes: a pickup takes an import pulled from the stock; a delivery's box is unpacked into the block
            foreach (string kind in new[] { "pickup", "delivery" })
            {
                var road = El("Road " + jj + " " + (kind == "pickup" ? "Pickup" : "Delivery"), "Delay");
                road.Set("delayStrategy.strategyType", "Constant");
                road.Set("delayStrategy.constantValue", TruckRoadIn(kind == "pickup" ? PickupZ(j) : DeliveryZ(j)));
                road.Set("inputStrategy.strategyType", "Condition");
                road.Set("inputStrategy.condition", $"item.kind == '{kind}' && item.block == {j.ToString(CultureInfo.InvariantCulture)}");
                Add(c, road);
                Connect(c, "In-Gate", road.Id);
            }
            // two trucks side by side, each a combiner of its own at its own place: the land crane sets each box on its own
            // truck; a truck backs into whichever is free
            foreach (string at in new[] { pickAt, pickAt + " 2" })
            {
                var pickup = El(at, "Combiner");
                pickup.Set("requirements", new[] { 1 });
                pickup.Set("batchMode", true);
                pickup.Set("capacity", 1);
                // in the lane: positioning, the driver to the safety booth and back, the hand-over confirmed, twist-locks
                pickup.SettingsAs<CombinerSettings>().DelayStrategy = SamplerSettings.Triangular(300, 600, 1200);
                pickup.Set("inputOrder", new List<string> { "Road " + jj + " Pickup", "" });
                pickup.Set("location", at);
                Add(c, pickup);
                Connect(c, "Road " + jj + " Pickup", at);
                c.Connections.Add(new ConnectionConfig(list, at, "PullFromList") { Query = "kind == import", Input = 1 });
            }
            var delivery = El(dropAt, "Separator");
            // two trucks side by side, each keeping its place; the land crane lifts each box off its own truck
            delivery.Settings = new SeparatorSettings
            {
                Capacity = 2, ProcessTime = SamplerSettings.Triangular(300, 600, 1200), SlotNodes = new List<string> { dropAt, dropAt + " 2" },
            };
            delivery.Set("location", dropAt);
            delivery.Set("transportBy.team", team);
            Add(c, delivery);
            Connect(c, "Road " + jj + " Delivery", dropAt);
            Connect(c, dropAt, land);
            var outRoad = El("Road " + jj + " Out", "Delay");
            outRoad.Set("delayStrategy.strategyType", "Constant");
            outRoad.Set("delayStrategy.constantValue", TruckRoadOut(zc));
            Add(c, outRoad);
            Connect(c, pickAt, outRoad.Id);
            Connect(c, pickAt + " 2", outRoad.Id);
            c.Connections.Add(new ConnectionConfig(dropAt, outRoad.Id, "PortOutput") { Port = Separator.PortEmpties });
            Connect(c, outRoad.Id, "Out-Gate");
        }

        // The truck roads (centre lines; 4 m/s forward, 1.5 m/s reversing, corners of 10 m radius): from the in-gate (x 430,
        // z 206) west to the two-way truck road along the yard's land end (x 388–408: southbound at x 393, northbound at
        // 403), past the lane by 16 m, then backing in through a quarter turn to the truck's place, its chassis along the
        // block; out forward to the road, on to the out-gate (x 430, z 221). The view draws the same paths.
        private const double GateX = 430, InGateZ = 206, OutGateZ = 221, Southbound = 393, Northbound = 403, PastLane = 16, Corner = 10;
        private const double TruckSpeed = 4, ReverseSpeed = 1.5;
        // a rounded quarter turn is shorter than its corner by (2 − π / 2) · r
        private static readonly double TurnSaving = (2 - Math.PI / 2) * Corner;

        private static double TruckRoadIn(double laneZ)
        {
            bool south = laneZ < InGateZ;
            double road = south ? Southbound : Northbound, stop = laneZ + (south ? -PastLane : PastLane);
            double forward = GateX - road + Math.Abs(stop - InGateZ) - TurnSaving;
            double back = PastLane + road - TruckX - TurnSaving;
            return Math.Round(forward / TruckSpeed + back / ReverseSpeed, 1);
        }

        private static double TruckRoadOut(double blockZ)
        {
            double along = Math.Abs(OutGateZ - blockZ);
            double length = GateX - TruckX + along - (along >= 2 * Corner ? 2 * TurnSaving : 0);
            return Math.Round(length / TruckSpeed, 1);
        }

        // The gate: delivery trucks are loaded with their box as they arrive (a zero-time combiner), wait at the pre-gate
        // (outside the terminal, unlimited) and then in its two visible lanes of four, pass one of 4 in-gate lanes (90–360 s, 3.5 min on average) to the road of their block, and leave through one of 2
        // out-gate lanes (30–120 s).
        private const double GateLaneLength = 4 * 16.5 + 3 * 3;

        private static void TerminalGate(SimulationConfig c)
        {
            c.Tables.AddRange(TruckAppointments());
            foreach (string id in new[] { "Pickup Trucks", "Delivery Trucks", "Delivery Boxes" })
            {
                var src = El(id, "Source");
                src.Set("mode", "Schedule");
                src.Set("dataTable", id);
                src.Set("createLabels", new List<string>());
                Add(c, src);
            }
            var loading = El("Truck Loading", "Combiner");
            loading.Set("requirements", new[] { 1 });
            loading.Set("batchMode", true);
            loading.Set("capacity", 10);
            loading.Set("inputOrder", new List<string> { "Delivery Trucks", "Delivery Boxes" });
            Add(c, loading);
            // the trucks waiting for the in-gate: the visible part on the access road, two lanes of four (a 16.5 m truck, 3 m
            // apart); the rest wait outside the terminal (the pre-gate, not drawn)
            Add(c, Queue("Pre-Gate", 1000));
            var lanes = El("Gate Lanes", "LengthLimitedQueue");
            lanes.Settings = new LengthLimitedQueueSettings { LaneLengths = new[] { GateLaneLength, GateLaneLength }, DefaultItemLength = 16.5, Gap = 3 };
            Add(c, lanes);
            // check-in: documents, the OCR portal, seal and damage inspection; check-out: the box checked against the order
            var inGate = Server("In-Gate", 4, "Constant", ("constantValue", 0.0));
            inGate.SettingsAs<MultiServerSettings>().DelayStrategy = SamplerSettings.Triangular(90, 180, 360);
            Add(c, inGate);
            var outGate = Server("Out-Gate", 2, "Constant", ("constantValue", 0.0));
            outGate.SettingsAs<MultiServerSettings>().DelayStrategy = SamplerSettings.Triangular(30, 60, 120);
            Add(c, outGate);
            Add(c, Sink("Truck Exit"));
            Connect(c, "Delivery Trucks", "Truck Loading");
            Connect(c, "Delivery Boxes", "Truck Loading");
            Connect(c, "Truck Loading", "Pre-Gate");
            Connect(c, "Pickup Trucks", "Pre-Gate");
            Connect(c, "Pre-Gate", "Gate Lanes");
            Connect(c, "Gate Lanes", "In-Gate");
            Connect(c, "Out-Gate", "Truck Exit");
        }

        // ── synthetic data ───────────────────────────────────────────────

        private static DataTableConfig Table(string name, params string[] columns)
        {
            var t = new DataTableConfig { Name = name, Source = DataSourceKind.Inline, Columns = new Dictionary<string, List<string>>() };
            foreach (string col in columns) t.Columns[col] = new List<string>();
            ColumnOrder.Add(t, columns);
            return t;
        }

        // a row in the order the table's columns were named (Table records it)
        private static void Row(DataTableConfig t, params object[] values)
        {
            ColumnOrder.TryGetValue(t, out string[] names);
            for (int i = 0; i < names.Length; i++) t.Columns[names[i]].Add(Convert.ToString(values[i], CultureInfo.InvariantCulture));
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataTableConfig, string[]> ColumnOrder =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DataTableConfig, string[]>();

        // the yard block of a crane's i-th import / export: each crane's boxes spread over the blocks behind it in
        // proportion, interleaved in time (a permutation of the crane's moves), 150 boxes per block
        private static int YardBlockOf(int crane, int i, int stride)
            => 1 + (MovesPerCrane * (crane - 1) + stride * i % MovesPerCrane) * Blocks / (MovesPerCrane * StsZones.Length);

        // The bay plan at the start (import boxes and hatch covers) and the cranes' work lists. Per crane 250 discharges and
        // 250 loads, spread over the bays of its zone, half on deck (stacks of up to 4) and half in the hold (up to 6);
        // a stack is discharged from the top, the stacks one after the other, and loaded back from the bottom.
        private static (DataTableConfig bayPlan, DataTableConfig stowage) ShipPlan()
        {
            var bayPlan = Table("Ship Bay Plan", "lane", "position", "type", "id", "kind", "block", "line", "reefer");
            var stowage = Table("Stowage Plan", "seq", "member", "kind", "id", "lane", "time");
            int seq = 0, imp = 0;
            void Step(int k, string kind, string id, string lane, string time = "")
                => Row(stowage, ++seq, Sts(k), kind, id, lane, time);
            for (int k = 1; k <= StsZones.Length; k++)
            {
                var z = StsZones[k - 1];
                int bays = z.last - z.first + 1, di = 0, li = 0;
                for (int b = z.first; b <= z.last; b++)
                {
                    int n = MovesPerCrane / bays + (b - z.first < MovesPerCrane % bays ? 1 : 0);
                    int deck = n / 2, hold = n - deck;
                    var deckStacks = Stacks(deck, 4, DeckRows(b));
                    var holdStacks = Stacks(hold, Math.Min(6, HoldTiersAt(b)), HoldRows(b));
                    // what is on board: the imports in their stacks, the covers on their seats
                    var deckIds = OnBoard(bayPlan, b, 'D', deckStacks, k, ref imp, ref di);
                    var holdIds = OnBoard(bayPlan, b, 'H', holdStacks, k, ref imp, ref di);
                    for (int h = 1; h <= CoversPerBay; h++) Row(bayPlan, CoverSeat(b, h), 1, "cover", HatchId(b, h), "cover", 0, "", "");
                    // the work: deck discharge, covers off, hold discharge, hold load, covers on, deck load, lashing (which
                    // also keeps the deck load and the next bay's deck discharge out of one dual-cycle stretch)
                    foreach (string id in deckIds) Step(k, "retrieve", id, "");
                    for (int h = 1; h <= CoversPerBay; h++) Step(k, "relocate", HatchId(b, h), CoverPark(b));
                    foreach (string id in holdIds) Step(k, "retrieve", id, "");
                    foreach (string lane in Loads(b, 'H', holdStacks)) Step(k, "store", ExportId(k, li++), lane);
                    // the covers back from the top of their stack on the quay
                    for (int h = CoversPerBay; h >= 1; h--) Step(k, "relocate", HatchId(b, h), CoverSeat(b, h));
                    foreach (string lane in Loads(b, 'D', deckStacks)) Step(k, "store", ExportId(k, li++), lane);
                    Step(k, "pause", "", "", "60");
                }
            }
            return (bayPlan, stowage);
        }

        private static string HatchId(int b, int h) => "HC" + Two(b) + "_" + h.ToString(CultureInfo.InvariantCulture);
        private static string ExportId(int crane, int i) => "E" + crane.ToString(CultureInfo.InvariantCulture) + (i + 1).ToString("000", CultureInfo.InvariantCulture);

        // The box's shipping line (labels `line` and `reefer`: the view's colours, nothing in the model reads them): eight
        // fictitious lines of different sizes and a leasing pool (LSE), and 1 box in 20 a reefer — each a fixed hash of
        // the box's id, so a box keeps its line wherever it is listed.
        private static readonly (string code, int share)[] Lines =
        {
            ("AZR", 18), ("BRV", 15), ("KST", 13), ("NRL", 12), ("OLX", 10), ("PYX", 9), ("QSL", 7), ("TMR", 6), ("LSE", 10),
        };

        private static uint IdHash(string id, uint salt)
        {
            uint h = 2166136261u ^ salt;
            foreach (char ch in id) h = unchecked((h ^ ch) * 16777619u);
            return unchecked(h ^ (h >> 15));
        }

        private static string LineOf(string id)
        {
            int pick = (int)(IdHash(id, 0) % 100u);
            foreach (var (code, share) in Lines)
            {
                if (pick < share) return code;
                pick -= share;
            }
            return Lines[0].code;
        }

        private static int ReeferOf(string id) => IdHash(id, 0x9E3779B9u) % 20u == 0 ? 1 : 0;

        // n boxes in stacks of up to `tiers`, spread over the rows from the middle out: the height of each stack used
        private static List<int> Stacks(int n, int tiers, int rows)
        {
            var heights = new List<int>();
            for (int left = n; left > 0; left -= tiers) heights.Add(Math.Min(tiers, left));
            if (heights.Count > rows) throw new InvalidOperationException("container_terminal: more stacks than rows in a bay");
            return heights;
        }

        // the row of the i-th stack of a bay: from the middle of the bay outwards
        private static int StackRow(int i, int rows) => (rows + 1) / 2 + (i % 2 == 0 ? i / 2 : -(i + 1) / 2);

        // writes the imports of a bay's deck or hold to the bay plan; their ids in discharge order (each stack from the top)
        private static List<string> OnBoard(DataTableConfig bayPlan, int b, char level, List<int> stacks, int crane, ref int imp, ref int di)
        {
            var ids = new List<string>();
            int rows = level == 'D' ? DeckRows(b) : HoldRows(b);
            for (int s = 0; s < stacks.Count; s++)
            {
                string lane = "B" + Two(b) + level + Two(StackRow(s, rows));
                var stack = new List<string>();
                for (int t = 1; t <= stacks[s]; t++)
                {
                    string id = "I" + (++imp).ToString("0000", CultureInfo.InvariantCulture);
                    Row(bayPlan, lane, t, "box", id, "import", YardBlockOf(crane, di++, 97), LineOf(id), ReeferOf(id));
                    stack.Add(id);
                }
                stack.Reverse();
                ids.AddRange(stack);
            }
            return ids;
        }

        // the lanes of a bay's loads in loading order: the emptied stacks again, each from the bottom
        private static List<string> Loads(int b, char level, List<int> stacks)
        {
            var lanes = new List<string>();
            int rows = level == 'D' ? DeckRows(b) : HoldRows(b);
            for (int s = 0; s < stacks.Count; s++)
                for (int t = 1; t <= stacks[s]; t++) lanes.Add("B" + Two(b) + level + Two(StackRow(s, rows)));
            return lanes;
        }

        // The yard at the start, per block (470 of its 720 places, 65 %), in stacks of 1 to 4 of irregular heights (each a
        // fixed hash of its block, slot and row; the sea half about half full, the land half about three quarters). The sea
        // half: the 150 exports of this ship, the stacks taken from the sea side in the order the boxes are due (the
        // crane's progress through its list), each stack with the first due on top. The land half: the other calls'
        // exports at the bottom of their stacks and their imports, which the trucks pick up, above them (never an export
        // on an import, as the half's placement keeps it) — 150 exports and 170 imports, some stacks of exports only and
        // some of imports only.
        private static List<DataTableConfig> YardStock()
        {
            var exports = new List<(int crane, int i)>[Blocks + 1];
            for (int j = 1; j <= Blocks; j++) exports[j] = new List<(int, int)>();
            for (int k = 1; k <= StsZones.Length; k++)
                for (int i = 0; i < MovesPerCrane; i++) exports[YardBlockOf(k, i, 53)].Add((k, i));
            var tables = new List<DataTableConfig>();
            int other = 0;
            const int seaStacks = SeaSlots * YardRows, landStacks = (Slots - SeaSlots) * YardRows, landExports = 150, landBoxes = 320;
            for (int j = 1; j <= Blocks; j++)
            {
                var sea = Table(BlockName(j) + " Sea Stock", "lane", "position", "id", "kind", "crane", "block", "line", "reefer");
                var due = exports[j];
                due.Sort((a, b) => a.i != b.i ? a.i.CompareTo(b.i) : a.crane.CompareTo(b.crane));
                // stack heights 0–4 (an empty stack now and then), the sea side's stacks first
                int[] seaHeights = StackHeights(due.Count, seaStacks, new[] { 10, 22, 30, 23, 15 }, "S" + Two(j));
                int n = 0;
                for (int stack = 0; stack < seaStacks; stack++)
                {
                    int height = seaHeights[stack], slot = stack / YardRows, r = stack % YardRows + 1;
                    for (int t = 0; t < height; t++, n++)
                    {
                        string id = ExportId(due[n].crane, due[n].i);
                        // the first due on top
                        Row(sea, YardLane("S", slot, r), height - t, id, "export", due[n].crane, j, LineOf(id), ReeferOf(id));
                    }
                }
                tables.Add(sea);

                var land = Table(BlockName(j) + " Land Stock", "lane", "position", "id", "kind", "crane", "block", "line", "reefer");
                int[] landHeights = StackHeights(landBoxes, landStacks, new[] { 0, 8, 22, 36, 34 }, "L" + Two(j));
                int[] exportsIn = ExportsAtTheBottom(landHeights, landExports, "E" + Two(j));
                var rows = new List<(string lane, int tier, bool export)>();
                for (int stack = 0; stack < landStacks; stack++)
                    for (int t = 1; t <= landHeights[stack]; t++)
                        rows.Add((YardLane("L", stack / YardRows, stack % YardRows + 1), t, t <= exportsIn[stack]));
                // the ids: the block's exports numbered first, then its imports
                foreach (bool isExport in new[] { true, false })
                    foreach (var row in rows)
                    {
                        if (row.export != isExport) continue;
                        string id = (isExport ? "O" : "M") + (++other).ToString("0000", CultureInfo.InvariantCulture);
                        Row(land, row.lane, row.tier, id, isExport ? "export_other" : "import", 0, j, LineOf(id), ReeferOf(id));
                    }
                tables.Add(land);
            }
            return tables;
        }

        // the heights of `stacks` stacks holding `boxes` boxes: each drawn from `weights` (of the heights 0 to 4) by a fixed
        // hash of its place, then evened out to the total — one more on a stack below 4, or one less on a stack above 1,
        // the stacks taken in a fixed shuffled order
        private static int[] StackHeights(int boxes, int stacks, int[] weights, string place)
        {
            if (boxes > stacks * YardTiers) throw new InvalidOperationException("container_terminal: more boxes than places in a block half");
            int total = 0;
            foreach (int w in weights) total += w;
            var heights = new int[stacks];
            int sum = 0;
            for (int s = 0; s < stacks; s++)
            {
                int pick = (int)(IdHash(place + "/" + s.ToString(CultureInfo.InvariantCulture), 0x51ED27u) % (uint)total), h = 0;
                while (pick >= weights[h]) pick -= weights[h++];
                heights[s] = h;
                sum += h;
            }
            var order = Shuffled(stacks, place);
            for (int k = 0; sum != boxes; k++)
            {
                int s = order[k % stacks];
                if (sum < boxes && heights[s] < YardTiers) { heights[s]++; sum++; }
                else if (sum > boxes && heights[s] > 1) { heights[s]--; sum--; }
            }
            return heights;
        }

        // how many of each stack's boxes are exports (at its bottom): each box an export with the share exports / boxes, by
        // a fixed hash, then evened out to the total one box at a time
        private static int[] ExportsAtTheBottom(int[] heights, int exports, string place)
        {
            int boxes = 0;
            foreach (int h in heights) boxes += h;
            var e = new int[heights.Length];
            int sum = 0;
            for (int s = 0; s < heights.Length; s++)
            {
                for (int t = 0; t < heights[s]; t++)
                {
                    string at = place + "/" + s.ToString(CultureInfo.InvariantCulture) + "/" + t.ToString(CultureInfo.InvariantCulture);
                    if (IdHash(at, 0xC0FFEEu) % (uint)boxes < (uint)exports) e[s]++;
                }
                sum += e[s];
            }
            var order = Shuffled(heights.Length, place);
            for (int k = 0; sum != exports; k++)
            {
                int s = order[k % heights.Length];
                if (sum < exports && e[s] < heights[s]) { e[s]++; sum++; }
                else if (sum > exports && e[s] > 0) { e[s]--; sum--; }
            }
            return e;
        }

        // 0 … n − 1 in a fixed order shuffled by the hash of `place` (Fisher–Yates)
        private static int[] Shuffled(int n, string place)
        {
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int k = (int)(IdHash(place + "#" + i.ToString(CultureInfo.InvariantCulture), 0x7F4A7C15u) % (uint)(i + 1));
                (order[i], order[k]) = (order[k], order[i]);
            }
            return order;
        }

        // The day's appointments (1 210 trucks): 20 an hour at night, 40 at 6 h, peaks of 85 at 7–10 h and 14–17 h, 60
        // around midday, 50 in the evening, 25 after 22 h; each truck at a fixed spread point of its hour (a hash of its
        // number: arrivals bunch as they do at a gate); pickups and deliveries in turn, the blocks in a fixed rotation. A
        // delivery truck's box arrives with it (its own table, the same times).
        private static readonly int[] TrucksPerHour =
        {
            20, 20, 20, 20, 20, 20, 40, 85, 85, 85, 60, 60, 60, 60, 85, 85, 85, 50, 50, 50, 50, 50, 25, 25,
        };

        private static List<DataTableConfig> TruckAppointments()
        {
            var pickups = Table("Pickup Trucks", "Time", "Name", "Q", "kind", "block");
            var deliveries = Table("Delivery Trucks", "Time", "Name", "Q", "kind", "block");
            var boxes = Table("Delivery Boxes", "Time", "Name", "Q", "kind", "block", "id", "line", "reefer");
            var trucks = new List<(double time, int n)>();
            int count = 0;
            for (int h = 0; h < 24; h++)
                for (int m = 0; m < TrucksPerHour[h]; m++, count++)
                {
                    uint hash = unchecked((uint)(count + 1) * 2654435761u);
                    trucks.Add((3600 * h + Math.Floor(3600.0 * hash / 4294967296.0), count));
                }
            trucks.Sort((a, b) => a.time != b.time ? a.time.CompareTo(b.time) : a.n.CompareTo(b.n));
            for (int i = 0; i < trucks.Count; i++)
            {
                double time = trucks[i].time;
                int block = 1 + 3 * (i / 2) % Blocks;
                if (i % 2 == 0) Row(pickups, time, "Truck", 1, "pickup", block);
                else
                {
                    Row(deliveries, time, "Truck", 1, "delivery", block);
                    string id = "X" + (i + 1).ToString("0000", CultureInfo.InvariantCulture);
                    Row(boxes, time, "Box", 1, "export_other", block, id, LineOf(id), ReeferOf(id));
                }
            }
            return new List<DataTableConfig> { pickups, deliveries, boxes };
        }
    }
}
