using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Transport;

namespace SimuLean.Testing
{
    // The AMR goods-to-person warehouse showcase (Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse.unity) as a headless reference
    // model: the scene's structure and parameters, written in code. Time unit: seconds; distances in metres.
    public static partial class ReferenceModels
    {
        /// <summary>The horizon of <c>amr_warehouse</c> in the regression net (the scene runs 8 h): one hour after the
        /// 15-minute warm-up keeps the whole structure and every statistic of the loop (calls, the put wall, held carriers,
        /// charging, replenishment, traffic) while the suites that run every reference model stay fast. The full shift
        /// is <see cref="AmrWarehouse"/> with its default horizon, run on demand.</summary>
        public const double AmrWarehouseGateHorizon = 900 + 3600;

        /// <summary>
        /// The AMR goods-to-person warehouse: 36 shelf-lifting robots bring 120 pods from 144 single-pod floor cells over a
        /// one-way grid (22 × 14 nodes at 1.5 m: highways and service lanes on both station sides, aisles, cross aisles) to 6
        /// picking stations, each a put wall of 8 open orders (lines of 9 s). Each station calls (callAhead 2, callOrdersAhead 1)
        /// the pod holding the SKU of an open line from the storage's stock list, the storage scoring the nearest one; the same robot stays HELD under the pod
        /// (transportBy.release = WhenItemLeaves) through two approach cells and the bay, then takes it to one of 2
        /// replenishment stations when a SKU is under 3 pieces, or back to the nearest free cell through the station's
        /// return cell. Orders: 600 / h, each SKU family a line with probability 0.3, a face per line; each order tote leaves
        /// on a take-away conveyor to 4 packing benches (20 s) and 4 outbound docks. Cartons arrive at 4 inbound docks and are
        /// decanted into the pods at the replenishment stations. Fleet: nearest free robot, network travel with traffic
        /// (node capacity 1, Avoid), 1.5 / 1.2 m/s, 1.5 s per 90° turn, batteries (52 %/h busy, 10 %/h idle, 300 %/h at 8
        /// chargers; charge below 0.40 to 0.85, no opportunity charging), no driving to parking when idle. The model's KPIs and display
        /// records are the scene's. Differences from the scene, all of placement only: the people's teams (pickers,
        /// packers, replenishers, the inbound crew) walk between points at the elements' positions, where the scene
        /// takes its station models' staff sockets; the items' sizes are not taken from 3D models (the take-away lanes
        /// use their default item length).
        /// </summary>
        /// <param name="horizon">The run's end in seconds (the scene's: 8 h, 28 800, warm-up included).</param>
        public static SimulationConfig AmrWarehouse(double horizon = 28800)
        {
            var c = New(1, horizon);
            c.WarmupTime = 900;
            AmrNetwork(c);

            // ── pods and their storage ──────────────────────────────────────
            // the pods stand in their cells at time 0 (the storage's initial contents): no supply, no fill moves
            c.Tables.Add(InitialPods());
            var storage = El("Pod Storage", "StorageSystem");
            var ss = storage.SettingsAs<StorageSystemSettings>();
            ss.Lanes = new List<StorageLaneSettings>();
            foreach (int r in new[] { 1, 2, 4, 5, 7, 8, 10, 11 })
                foreach (int k in StorageColumns())
                    ss.Lanes.Add(StorageLaneSettings.Of("C" + k + "_" + r, 1.5 * k, 0, 1.5 * r, 1, AccessDiscipline.Direct, SkuConstraint.Mixed, AmrNode(k, r)));
            ss.InboundCapacity = 1;
            ss.DeliverToLane = true;
            ss.LocationPolicy = "Score";
            ss.PlacementScore = "-lane.distance";
            ss.RetrievalScore = "-lane.distance";
            ss.ScorePulls = true;
            ss.RefX = 15.75; ss.RefY = 0; ss.RefZ = 9.0;
            ss.ContentsFrom = InitialPodsTable;
            storage.Set("location", AmrNode(0, 0));
            Fleet(storage, true);
            Add(c, storage);
            c.Lists.Add(new ListConfig { Id = "Pod Stock", Name = "Pod Stock", DefaultOrderBy = "pushTime", DefaultDescending = true });
            c.Connections.Add(new ConnectionConfig("Pod Storage", "Pod Stock", "PushToList"));

            // ── orders ──────────────────────────────────────────────────────
            var release = El("Order Release", "Source");
            release.Set("mode", "InterArrival");
            release.Set("itemsPerArrival", 1);
            release.Set("interArrivalDistribution.strategyType", "Exponential");
            release.Set("interArrivalDistribution.exponentialRate", 1.0 / 18);
            release.Set("demandFactor", 3.0);   // 200 orders / h × 3 = 600 orders / h
            var labels = new List<string> { "order = 1" };
            foreach (char s in Skus) labels.Add("pick_" + s + " = pick(0.3, 1, 0.7, 0)");
            foreach (char s in Skus) labels.Add("face_" + s + " = pick(0.25, 1, 0.25, 2, 0.25, 3, 0.25, 4)");
            release.Set("createLabels", labels);
            release.Set("outputStrategy.strategyType", "RoundRobin");
            Add(c, release);

            // ── the replenishment stations (north): queue cell, bay, exit cell ──
            const string lowStock = "(item.stock_A >= 0 && item.stock_A < 3) || (item.stock_B >= 0 && item.stock_B < 3) || " +
                                    "(item.stock_C >= 0 && item.stock_C < 3) || (item.stock_D >= 0 && item.stock_D < 3) || " +
                                    "(item.stock_E >= 0 && item.stock_E < 3) || (item.stock_F >= 0 && item.stock_F < 3) || " +
                                    "(item.stock_G >= 0 && item.stock_G < 3) || (item.stock_H >= 0 && item.stock_H < 3)";
            for (int j = 1; j <= 2; j++)
            {
                int qc = j == 1 ? 2 : 5;
                var q = Queue("Replen " + j + " Queue", 1);
                q.Set("location", AmrNode(qc, 15));
                q.Set("inputStrategy.strategyType", "Condition");
                q.Set("inputStrategy.condition", lowStock);
                Fleet(q, true);
                Add(c, q);
                var decant = Queue("Decant " + j, 6);
                decant.Set("location", "Decant " + j + " Drop");
                Add(c, decant);
                var bay = El("Replen " + j, "Combiner");
                bay.Set("requirements", new[] { 1 });
                bay.Set("capacity", 1);
                bay.Set("location", AmrNode(qc, 16));
                bay.Set("delayStrategy.strategyType", "Constant");
                bay.Set("delayStrategy.constantValue", 40.0);
                var refill = new List<string>();
                foreach (char s in Skus) refill.Add($"stock_{s} = if(item.stock_{s} >= 0, 20, -1)");
                bay.Set("exitLabels", refill);
                bay.Set("inputOrder", new List<string> { "Replen " + j + " Queue", "Decant " + j });
                bay.Set("processBy.team", "Replenisher " + j);
                Fleet(bay, true);
                Add(c, bay);
                var exit = Queue("Replen " + j + " Exit", 1);
                exit.Set("location", AmrNode(qc + 1, 16));
                Fleet(exit, false);
                Add(c, exit);
                Connect(c, "Replen " + j + " Queue", "Replen " + j);
                Connect(c, "Decant " + j, "Replen " + j);
                Connect(c, "Replen " + j, "Replen " + j + " Exit");
                Connect(c, "Replen " + j + " Exit", "Pod Storage");
                AmrPersonTeam(c, "Replenisher " + j, 1, qc == 2 ? 3.0 : 7.5, 25.3);
            }

            // ── the picking stations (south): two approach cells, the bay, an exit cell and a return cell each ──
            var orderQueues = new List<string>();
            for (int k = 1; k <= 6; k++)
            {
                int qc = 3 * k - 1, ec = qc - 1;
                string st = "Pick " + k;
                var approach2 = Queue(st + " Approach 2", 1);   // the first cell: where the called pods go
                approach2.Set("location", AmrNode(qc, -2));
                Fleet(approach2, true);
                Add(c, approach2);
                var approach = Queue(st + " Approach", 1);      // the cell before the bay
                approach.Set("location", AmrNode(qc, -3));
                approach.Set("tallies", new List<string> { "stay_in = 0" });
                Fleet(approach, true);
                Add(c, approach);
                var orders = Queue(st + " Orders", 1000);
                Add(c, orders);
                orderQueues.Add(orders.Id);
                var ps = El(st, "PickingStation");
                ps.Set("stockCapacity", 1);
                ps.Set("returnLeftovers", true);
                ps.Set("sourceContainers", true);
                ps.Set("stockLabelPrefix", "stock_");
                ps.Set("faceLabel", "face");
                ps.Set("faceLabelPrefix", "face_");
                ps.Set("faces", 4);
                ps.Set("faceTurnTime", 1.0);
                ps.Set("faceTurnBaseTime", 1.0);
                ps.Set("lineTime.strategyType", "Constant");
                ps.Set("lineTime.constantValue", 9.0);
                ps.Set("transportOrders", false);
                ps.Set("callAhead", 2);
                ps.Set("openOrders", 8);              // a put wall of 8 orders open at once
                ps.Set("openOrderRule", "OldestOrder");
                ps.Set("callFrom", "Pod Stock");
                ps.Set("callTo", st + " Approach 2");
                ps.Set("waitingOrders", st + " Orders");
                ps.Set("delayStrategy.strategyType", "Constant");
                ps.Set("delayStrategy.constantValue", 6.0);
                ps.Set("useContainerLabels", true);
                ps.Set("labelPrefix", "pick_");
                ps.Set("containerKeyLabel", "order_id");
                ps.Set("location", AmrNode(qc, -4));
                ps.Set("processBy.team", "Picker " + k);
                Fleet(ps, true);
                Add(c, ps);
                var exit = Queue(st + " Exit", 1);
                exit.Set("location", AmrNode(ec, -4));
                Fleet(exit, true);
                Add(c, exit);
                var back = Queue(st + " Return", 1);
                back.Set("location", AmrNode(ec, -3));
                Fleet(back, false);
                Add(c, back);
                var takeAway = El("Take-away " + k, "LengthLimitedQueue");
                var lane = takeAway.SettingsAs<LengthLimitedQueueSettings>();
                lane.LaneLengths = new[] { k == 6 ? 10.5 : 4.5 };
                lane.Gap = 0.2; lane.DefaultItemLength = 0.65; lane.LengthLabel = "length"; lane.MaxItems = 0;
                lane.AcceptOversizeOnEmptyLane = true; lane.Speed = 0.5;
                if (k == 6) takeAway.Set("outputStrategy.strategyType", "ShortestQueue");
                Add(c, takeAway);

                c.Connections.Add(new ConnectionConfig("Pod Stock", st + " Approach 2", "PullFromList") { Query = "" });
                Connect(c, st + " Approach 2", st + " Approach");
                c.Connections.Add(new ConnectionConfig(st + " Approach", st, "StockInput"));
                Connect(c, st + " Orders", st);
                Connect(c, st, "Take-away " + k);
                c.Connections.Add(new ConnectionConfig(st, st + " Exit", "ReturnsOutput"));
                Connect(c, st + " Exit", "Replen 1 Queue");
                Connect(c, st + " Exit", "Replen 2 Queue");
                Connect(c, st + " Exit", st + " Return");
                Connect(c, st + " Return", "Pod Storage");
                if (k > 1) Connect(c, "Take-away " + (k - 1), "Take-away " + k);
                AmrPersonTeam(c, "Picker " + k, 1, 1.5 * qc, -7.3);
            }
            foreach (string q in orderQueues) Connect(c, "Order Release", q);

            // ── packing and the outbound docks ──────────────────────────────
            var benches = new[] { (39.3, -9.8), (42.3, -9.8), (39.3, -7.4), (42.3, -7.4) };
            for (int b = 1; b <= 4; b++)
            {
                var pack = Server("Pack " + b, 1, "Constant", ("constantValue", 20.0));
                pack.Set("outputStrategy.strategyType", "RoundRobin");
                pack.Set("processBy.team", "Packers");
                AmrPoint(c, pack, benches[b - 1].Item1, benches[b - 1].Item2);
                Add(c, pack);
                Connect(c, "Take-away 6", "Pack " + b);
            }
            var docks = new[] { -9.0, -5.3, -1.6, 2.1 };
            for (int d = 1; d <= 4; d++)
            {
                Add(c, Sink("Outbound Dock " + d));
                for (int b = 1; b <= 4; b++) Connect(c, "Pack " + b, "Outbound Dock " + d);
            }
            AmrPersonTeam(c, "Packers", 4, 40.8, -11.0);

            // ── inbound: cartons every 45–75 min at each of 4 docks, staged, then decanted ──
            var staging = Queue("Inbound Staging", 1000);
            staging.Set("outputStrategy.strategyType", "ShortestQueue");
            staging.Set("transportBy.team", "Inbound Crew");
            staging.Set("location", "Inbound Pickup");
            Add(c, staging);
            Connect(c, "Inbound Staging", "Decant 1");
            Connect(c, "Inbound Staging", "Decant 2");
            for (int d = 1; d <= 4; d++)
            {
                var dock = El("Inbound Dock " + d, "Source");
                dock.Set("mode", "InterArrival");
                dock.Set("itemsPerArrival", 10);
                dock.Set("interArrivalDistribution.strategyType", "Uniform");
                dock.Set("interArrivalDistribution.uniformMin", 2700.0);
                dock.Set("interArrivalDistribution.uniformMax", 4500.0);
                dock.Set("createLabels", new List<string> { "kind = 'carton'" });
                dock.Set("demandFactor", 1.0);
                Add(c, dock);
                Connect(c, "Inbound Dock " + d, "Inbound Staging");
            }
            var crew = new ResourceTeamConfig { Id = "Inbound Crew", Name = "Inbound Crew", Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 1.0, HomeNode = "Inbound Pickup" };
            crew.Members.Add(new ResourceMemberConfig { Name = "Inbound Crew_1" });
            c.ResourceTeams.Add(crew);

            // ── the fleet ───────────────────────────────────────────────────
            var parking = new List<string>();
            for (int r = 1; r <= 11; r++) parking.Add(AmrNode(-1, r));
            for (int r = 1; r <= 11; r++) parking.Add(AmrNode(22, r));
            foreach (int k in new[] { 0, 7, 8, 13, 14, 19, 20, 21 }) parking.Add(AmrNode(k, 14));
            var fleet = new ResourceTeamConfig
            {
                Id = "Fleet", Name = "Fleet", ResourceOrder = "|distance", Travel = TravelKind.Network, Units = ResourceUnits.Physical,
                Speed = 1.5, SpeedLoaded = 1.2, Traffic = true, TrafficDeadlocks = TrafficDeadlocks.Avoid, TurnTime = 1.5,
                ParkingNodes = parking, ParkWhenIdle = false, ReturnHome = false,
                Energy = new EnergySettings
                {
                    Capacity = 100, Initial = 0.9, UsePerHourIdle = 10, UsePerHourBusy = 52, ChargeRate = 300,
                    ChargeBelow = 0.40, ChargeTo = 0.85, OpportunityBelow = 0, ReleaseAbove = 0.35, Chargers = AmrChargers(),
                },
            };
            // 30 robots start on the parking spurs, the last 6 on chargers
            var startOnCharger = new[] { AmrNode(9, 14), AmrNode(10, 14), AmrNode(11, 14), AmrNode(12, 14), AmrNode(15, 14), AmrNode(16, 14) };
            for (int i = 1; i <= 36; i++)
                fleet.Members.Add(new ResourceMemberConfig
                {
                    Name = "Fleet_" + i, LoadTime = 4, UnloadTime = 4, HomeNode = i > 30 ? startOnCharger[i - 31] : null,
                });
            c.ResourceTeams.Add(fleet);

            // ── the model's KPIs and their display records (the scene's) ──────────
            string Sum(string what, params string[] elements)
            {
                var parts = new List<string>();
                foreach (string e in elements) parts.Add($"stat('{e}', '{what}')");
                return "(" + string.Join(" + ", parts) + ")";
            }
            var picks = new[] { "Pick 1", "Pick 2", "Pick 3", "Pick 4", "Pick 5", "Pick 6" };
            var cells = new List<string>();
            foreach (string p in picks) { cells.Add(p + " Approach"); cells.Add(p + " Approach 2"); }
            c.Kpis.Add("_observed = max(1, now() - 900)");
            c.Kpis.Add($"lines_per_hour = {Sum("pick_lines", picks)} / _observed * 3600");
            c.Kpis.Add($"orders_per_hour = {Sum("input", "Outbound Dock 1", "Outbound Dock 2", "Outbound Dock 3", "Outbound Dock 4")} / _observed * 3600");
            c.Kpis.Add("lines_per_station_hour = lines_per_hour / 6");
            c.Kpis.Add($"pick_utilization = {Sum("utilization", picks)} / 6");
            c.Kpis.Add($"pod_queue_wait = {Sum("stay_avg", cells.ToArray())} / 6");
            c.Kpis.Add("fleet_busy = team('Fleet', 'utilization')");
            c.Kpis.Add("empty_m_per_task = team('Fleet', 'distance_empty') / max(1, team('Fleet', 'tasks'))");
            c.Kpis.Add("empty_trips_per_hour = team('Fleet', 'empty_trips') / _observed * 3600");
            c.Kpis.Add($"presentations_per_line = {Sum("source_containers", picks)} / max(1, {Sum("pick_lines", picks)})");
            c.Kpis.Add($"face_turns_per_hour = {Sum("face_turns", picks)} / _observed * 3600");
            c.Kpis.Add("storage_occupancy = stat('Pod Storage', 'occupancy')");
            c.Kpis.Add("mean_charge = team('Fleet', 'charge_avg')");
            c.Kpis.Add("robots_charging = team('Fleet', 'charging_avg')");
            c.Kpis.Add($"requests_per_visit = team('Fleet', 'served') / max(1, {Sum("source_containers", picks)})");
            c.Kpis.Add($"lines_per_presentation = {Sum("lines_per_presentation", picks)} / 6");
            c.Kpis.Add($"station_content = {Sum("content_avg", picks)} / 6");
            c.KpiDisplay.AddRange(new[]
            {
                "lines_per_hour: label=\"Lines picked per hour\" unit=/h format=N0 target=1650 warn=1400",
                "orders_per_hour: label=\"Orders per hour\" unit=/h format=N0 target=690 warn=580",
                "lines_per_station_hour: label=\"Lines per station hour\" unit=/h format=N0 target=275 warn=230",
                "pick_utilization: label=\"Pick station utilisation\" format=P0 target=0.88 warn=0.75",
                "pod_queue_wait: label=\"Pod wait in the approach cells\" unit=s format=N0 better=lower target=25 warn=60",
                "traffic.deadlocks_resolved: label=\"Forced deadlock resolutions\" format=N0 target=0 warn=0.5 better=lower",
                "traffic.uncertified_entries: label=\"Uncertified traffic entries\" format=N0 target=0 warn=0.5 better=lower",
                "team:Fleet.state:HELD: label=\"Fleet held under pods\" format=P0",
                "team:Fleet.state:TRAVELING_LOADED: label=\"Fleet driving loaded\" format=P0",
                "team:Fleet.state:TRAVELING_EMPTY: label=\"Fleet driving empty\" format=P0",
                "team:Fleet.state:TRAFFIC_WAIT: label=\"Fleet waiting for traffic\" format=P1 better=lower target=0.05 warn=0.10",
                "team:Fleet.state:CHARGING: label=\"Fleet charging\" format=P0 target=0.10 warn=0.15 better=lower",
                "team:Fleet.state:IDLE: label=\"Fleet idle\" format=P0",
                "mean_charge: label=\"Mean charge\" format=P0 target=0.60 warn=0.35",
                "robots_charging: label=\"Robots charging\" format=N1 target=3.5 warn=6 better=lower",
                "empty_m_per_task: label=\"Empty distance per task\" unit=m format=N1 better=lower",
                "storage_occupancy: label=\"Storage occupancy\" format=P0",
                "presentations_per_line: label=\"Pod presentations per line\" format=N2 better=lower",
                "lines_per_presentation: label=\"Lines per pod presentation\" format=N2",
                "requests_per_visit: label=\"Fleet requests per station pod visit\" format=N2 target=1 warn=1.1 better=lower",
                "face_turns_per_hour: label=\"Face turns per hour\" unit=/h format=N0",
                "station_content: label=\"Open orders + pod at a station\" format=N1",
            });
            return c;
        }

        private static readonly char[] Skus = { 'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H' };

        // the storage blocks' columns (6 each, the cross aisles between them)
        private static IEnumerable<int> StorageColumns()
        {
            for (int k = 1; k <= 20; k++) if (k != 7 && k != 14) yield return k;
        }

        // node (c, r) of the grid: N_c_r, a negative row as m<r> (the scene's names); x = 1.5 c, z = 1.5 r
        private static string AmrNode(int k, int r) => "N_" + k.ToString(CultureInfo.InvariantCulture) + "_" + (r < 0 ? "m" + (-r) : r.ToString(CultureInfo.InvariantCulture));

        private static List<string> AmrChargers()
        {
            var list = new List<string>();
            foreach (int k in new[] { 9, 10, 11, 12, 15, 16, 17, 18 }) list.Add(AmrNode(k, 14));
            return list;
        }

        // The one-way grid: highway east (r 0) and service lane west (r −1) on the stations' side, highway west (r 12) and
        // service lane east (r 13) on the north; aisles r 3 W, 6 E, 9 W; cross aisles c 0 S, 7 N, 14 S, 21 N; a U loop per
        // station off its service lane (two approach cells, the bay, three cells back); two-way spurs to the storage cells,
        // the chargers and the parking places. Node and track capacity 1 (traffic: one robot per node and per track).
        private static void AmrNetwork(SimulationConfig c)
        {
            var net = new NetworkConfig { SegmentCapacity = 1, NodeCapacity = 1 };
            var known = new HashSet<string>();
            void Node(int k, int r)
            {
                string id = AmrNode(k, r);
                if (known.Add(id)) net.Nodes.Add(NetworkNodeConfig.Of(id, 1.5 * k, 0, 1.5 * r));
            }
            void Track(int k1, int r1, int k2, int r2, bool twoWay)
            {
                Node(k1, r1); Node(k2, r2);
                net.Tracks.Add(NetworkTrackConfig.Of(AmrNode(k1, r1), AmrNode(k2, r2), -1, twoWay, TrackType.TravelPath));
            }
            void Way(int k1, int r1, int k2, int r2) => Track(k1, r1, k2, r2, false);
            // the lanes along x (east = +x)
            foreach (var (r, east) in new[] { (0, true), (-1, false), (12, false), (13, true), (3, false), (6, true), (9, false) })
                for (int k = 0; k < 21; k++) { if (east) Way(k, r, k + 1, r); else Way(k + 1, r, k, r); }
            // the cross aisles
            Way(0, -1, 0, 0);
            for (int r = 11; r >= 0; r--) Way(0, r + 1, 0, r);
            Way(0, 12, 0, 13);
            for (int r = 0; r <= 12; r++) Way(7, r, 7, r + 1);
            Way(14, 0, 14, -1);
            for (int r = 12; r >= 0; r--) Way(14, r + 1, 14, r);
            Way(21, 0, 21, -1);
            for (int r = 0; r <= 11; r++) Way(21, r, 21, r + 1);
            Way(21, 13, 21, 12);
            // the picking stations' U loops: down the queue column to the bay, back up the next column west
            for (int s = 1; s <= 6; s++)
            {
                int qc = 3 * s - 1, ec = qc - 1;
                Way(qc, -1, qc, -2); Way(qc, -2, qc, -3); Way(qc, -3, qc, -4);
                Way(qc, -4, ec, -4); Way(ec, -4, ec, -3); Way(ec, -3, ec, -2); Way(ec, -2, ec, -1);
            }
            // the replenishment stations' U loops off the north service lane
            foreach (int qc in new[] { 2, 5 })
            {
                int ec = qc + 1;
                Way(qc, 13, qc, 14); Way(qc, 14, qc, 15); Way(qc, 15, qc, 16);
                Way(qc, 16, ec, 16); Way(ec, 16, ec, 15); Way(ec, 15, ec, 14); Way(ec, 14, ec, 13);
            }
            // each loop straight to and from the highway (Pick 5's entry is the cross aisle c 14)
            foreach (int qc in new[] { 2, 5, 8, 11, 17 }) Way(qc, 0, qc, -1);
            foreach (int ec in new[] { 1, 4, 7, 10, 13, 16 }) Way(ec, -1, ec, 0);
            Way(2, 12, 2, 13); Way(3, 13, 3, 12); Way(5, 12, 5, 13); Way(6, 13, 6, 12);
            // two-way spurs: the storage cells off their aisle or highway, the chargers, the parking places
            var aisleOf = new Dictionary<int, int> { [1] = 0, [2] = 3, [4] = 3, [5] = 6, [7] = 6, [8] = 9, [10] = 9, [11] = 12 };
            foreach (var kv in aisleOf)
                foreach (int k in StorageColumns()) Track(k, kv.Value, k, kv.Key, true);
            foreach (int k in new[] { 9, 10, 11, 12, 15, 16, 17, 18 }) Track(k, 13, k, 14, true);
            for (int r = 1; r <= 11; r++) Track(0, r, -1, r, true);
            for (int r = 1; r <= 11; r++) Track(21, r, 22, r, true);
            foreach (int k in new[] { 0, 7, 8, 13, 14, 19, 20, 21 }) Track(k, 13, k, 14, true);
            // the inbound crew's own way, apart from the robots': up the dock side, round the fence's corner and along the
            // wall behind the replenishment stations, so the cartons are set down from outside the robot field
            var walk = new[] { ("Inbound Pickup", -3.9, 23.4), ("Crew Way 1", -3.9, 26.0), ("Crew Way 2", -1.2, 26.0), ("Crew Way 3", -1.2, 28.2),
                               ("Decant 1 Drop", 1.05, 28.2), ("Decant 2 Drop", 9.45, 28.2) };
            foreach (var (id, x, z) in walk) net.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            for (int i = 1; i < walk.Length; i++)
                net.Tracks.Add(NetworkTrackConfig.Of(walk[i - 1].Item1, walk[i].Item1, -1, true, TrackType.TravelPath));
            c.Network = net;
        }

        // An element off the network where a person works at it: a point of its own (straight travel), as the scene's
        // extraction adds one ("pos:" + the element).
        private static void AmrPoint(SimulationConfig c, ElementConfig e, double x, double z)
        {
            string id = "pos:" + e.Id;
            c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            e.Set("location", id);
        }

        // A team of people walking in straight lines (1.2 m/s unless given), starting at its own point.
        private static void AmrPersonTeam(SimulationConfig c, string name, int members, double x, double z, double speed = 1.2)
        {
            string home = "home:" + name;
            c.Network.Nodes.Add(NetworkNodeConfig.Of(home, x, 0, z));
            var t = new ResourceTeamConfig { Id = name, Name = name, Travel = TravelKind.Straight, Units = ResourceUnits.Physical, Speed = speed, HomeNode = home };
            for (int i = 1; i <= members; i++) t.Members.Add(new ResourceMemberConfig { Name = name + "_" + i });
            c.ResourceTeams.Add(t);
        }

        // carried by the fleet; WhenItemLeaves: the robot stays under the pod while it is here and carries it on
        private static void Fleet(ElementConfig e, bool staysWithLoad)
        {
            e.Set("transportBy.team", "Fleet");
            if (staysWithLoad) e.Set("transportBy.release", "WhenItemLeaves");
        }

        /// <summary>The data table of the pods' initial places (<c>contentsFrom</c> of the pod storage).</summary>
        public const string InitialPodsTable = "Pod Storage contents";

        // The pods at time 0 (Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse/initial_pods.csv): one pod a row — its cell (lane), its
        // type, the stock of the 8 SKU families (−1 = the pod does not hold it) and the face it is stored with. The 90 full
        // pods, then the 30 sparse ones, take the cells nearest the storage's reference point (15.75, 9) in that order, the
        // cells' own order breaking ties; 24 cells stay free for the returns.
        private static DataTableConfig InitialPods()
        {
            var cells = new List<(string id, double d, int order)>();
            foreach (int r in new[] { 1, 2, 4, 5, 7, 8, 10, 11 })
                foreach (int k in StorageColumns())
                {
                    double dx = 1.5 * k - 15.75, dz = 1.5 * r - 9.0;
                    cells.Add(("C" + k + "_" + r, Math.Sqrt(dx * dx + dz * dz), cells.Count));
                }
            cells.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.order.CompareTo(b.order));
            var cols = new Dictionary<string, List<string>> { ["lane"] = new List<string>(), ["type"] = new List<string>() };
            foreach (char s in Skus) cols["stock_" + s] = new List<string>();
            cols["face"] = new List<string>();
            int i = 0;
            foreach (string row in PodFill.Concat(PodFillSparse))
            {
                var v = row.Split(' ');
                cols["lane"].Add(cells[i++].id); cols["type"].Add("POD");
                for (int j = 0; j < Skus.Length; j++) cols["stock_" + Skus[j]].Add(v[j]);
                cols["face"].Add(v[Skus.Length]);
            }
            return new DataTableConfig { Name = InitialPodsTable, Source = DataSourceKind.Inline, Columns = cols };
        }

        // the full pods: stock_A … stock_H, face
        private static readonly string[] PodFill =
        {
            "6 -1 -1 6 -1 -1 6 -1 1", "-1 18 -1 -1 18 -1 -1 18 2", "20 -1 15 -1 -1 15 -1 -1 3", "-1 -1 14 -1 9 -1 -1 9 1", "11 -1 -1 11 -1 6 -1 -1 2", "-1 8 -1 -1 8 -1 18 -1 3",
            "17 -1 -1 17 -1 -1 17 -1 1", "-1 14 -1 -1 14 -1 -1 14 2", "16 -1 11 -1 -1 11 -1 -1 3", "-1 -1 10 -1 20 -1 -1 20 1", "7 -1 -1 7 -1 17 -1 -1 2", "-1 19 -1 -1 19 -1 14 -1 3",
            "13 -1 -1 13 -1 -1 13 -1 1", "-1 10 -1 -1 10 -1 -1 10 2", "12 -1 7 -1 -1 7 -1 -1 3", "-1 -1 6 -1 16 -1 -1 16 1", "18 -1 -1 18 -1 13 -1 -1 2", "-1 15 -1 -1 15 -1 10 -1 3",
            "9 -1 -1 9 -1 -1 9 -1 1", "-1 6 -1 -1 6 -1 -1 6 2", "8 -1 18 -1 -1 18 -1 -1 3", "-1 -1 17 -1 12 -1 -1 12 1", "14 -1 -1 14 -1 9 -1 -1 2", "-1 11 -1 -1 11 -1 6 -1 3",
            "20 -1 -1 20 -1 -1 20 -1 1", "-1 17 -1 -1 17 -1 -1 17 2", "19 -1 14 -1 -1 14 -1 -1 3", "-1 -1 13 -1 8 -1 -1 8 1", "10 -1 -1 10 -1 20 -1 -1 2", "-1 7 -1 -1 7 -1 17 -1 3",
            "16 -1 -1 16 -1 -1 16 -1 1", "-1 13 -1 -1 13 -1 -1 13 2", "15 -1 10 -1 -1 10 -1 -1 3", "-1 -1 9 -1 19 -1 -1 19 1", "6 -1 -1 6 -1 16 -1 -1 2", "-1 18 -1 -1 18 -1 13 -1 3",
            "12 -1 -1 12 -1 -1 12 -1 1", "-1 9 -1 -1 9 -1 -1 9 2", "11 -1 6 -1 -1 6 -1 -1 3", "-1 -1 20 -1 15 -1 -1 15 1", "17 -1 -1 17 -1 12 -1 -1 2", "-1 14 -1 -1 14 -1 9 -1 3",
            "8 -1 -1 8 -1 -1 8 -1 1", "-1 20 -1 -1 20 -1 -1 20 2", "7 -1 17 -1 -1 17 -1 -1 3", "-1 -1 16 -1 11 -1 -1 11 1", "13 -1 -1 13 -1 8 -1 -1 2", "-1 10 -1 -1 10 -1 20 -1 3",
            "19 -1 -1 19 -1 -1 19 -1 1", "-1 16 -1 -1 16 -1 -1 16 2", "18 -1 13 -1 -1 13 -1 -1 3", "-1 -1 12 -1 7 -1 -1 7 1", "9 -1 -1 9 -1 19 -1 -1 2", "-1 6 -1 -1 6 -1 16 -1 3",
            "15 -1 -1 15 -1 -1 15 -1 1", "-1 12 -1 -1 12 -1 -1 12 2", "14 -1 9 -1 -1 9 -1 -1 3", "-1 -1 8 -1 18 -1 -1 18 1", "20 -1 -1 20 -1 15 -1 -1 2", "-1 17 -1 -1 17 -1 12 -1 3",
            "11 -1 -1 11 -1 -1 11 -1 1", "-1 8 -1 -1 8 -1 -1 8 2", "10 -1 20 -1 -1 20 -1 -1 3", "-1 -1 19 -1 14 -1 -1 14 1", "16 -1 -1 16 -1 11 -1 -1 2", "-1 13 -1 -1 13 -1 8 -1 3",
            "7 -1 -1 7 -1 -1 7 -1 1", "-1 19 -1 -1 19 -1 -1 19 2", "6 -1 16 -1 -1 16 -1 -1 3", "-1 -1 15 -1 10 -1 -1 10 1", "12 -1 -1 12 -1 7 -1 -1 2", "-1 9 -1 -1 9 -1 19 -1 3",
            "18 -1 -1 18 -1 -1 18 -1 1", "-1 15 -1 -1 15 -1 -1 15 2", "17 -1 12 -1 -1 12 -1 -1 3", "-1 -1 11 -1 6 -1 -1 6 1", "8 -1 -1 8 -1 18 -1 -1 2", "-1 20 -1 -1 20 -1 15 -1 3",
            "14 -1 -1 14 -1 -1 14 -1 1", "-1 11 -1 -1 11 -1 -1 11 2", "13 -1 8 -1 -1 8 -1 -1 3", "-1 -1 7 -1 17 -1 -1 17 1", "19 -1 -1 19 -1 14 -1 -1 2", "-1 16 -1 -1 16 -1 11 -1 3",
            "10 -1 -1 10 -1 -1 10 -1 1", "-1 7 -1 -1 7 -1 -1 7 2", "9 -1 19 -1 -1 19 -1 -1 3", "-1 -1 18 -1 13 -1 -1 13 1", "15 -1 -1 15 -1 10 -1 -1 2", "-1 12 -1 -1 12 -1 7 -1 3",
        };

        // the sparse pods
        private static readonly string[] PodFillSparse =
        {
            "-1 17 -1 12 -1 -1 12 -1 4", "-1 -1 20 -1 -1 20 -1 15 4", "-1 13 -1 8 -1 -1 8 -1 4", "-1 -1 16 -1 -1 16 -1 11 4", "-1 9 -1 19 -1 -1 19 -1 4", "-1 -1 12 -1 -1 12 -1 7 4",
            "-1 20 -1 15 -1 -1 15 -1 4", "-1 -1 8 -1 -1 8 -1 18 4", "-1 16 -1 11 -1 -1 11 -1 4", "-1 -1 19 -1 -1 19 -1 14 4", "-1 12 -1 7 -1 -1 7 -1 4", "-1 -1 15 -1 -1 15 -1 10 4",
            "-1 8 -1 18 -1 -1 18 -1 4", "-1 -1 11 -1 -1 11 -1 6 4", "-1 19 -1 14 -1 -1 14 -1 4", "-1 -1 7 -1 -1 7 -1 17 4", "-1 15 -1 10 -1 -1 10 -1 4", "-1 -1 18 -1 -1 18 -1 13 4",
            "-1 11 -1 6 -1 -1 6 -1 4", "-1 -1 14 -1 -1 14 -1 9 4", "-1 7 -1 17 -1 -1 17 -1 4", "-1 -1 10 -1 -1 10 -1 20 4", "-1 18 -1 13 -1 -1 13 -1 4", "-1 -1 6 -1 -1 6 -1 16 4",
            "-1 14 -1 9 -1 -1 9 -1 4", "-1 -1 17 -1 -1 17 -1 12 4", "-1 10 -1 20 -1 -1 20 -1 4", "-1 -1 13 -1 -1 13 -1 8 4", "-1 6 -1 16 -1 -1 16 -1 4", "-1 -1 9 -1 -1 9 -1 19 4",
        };
    }
}
