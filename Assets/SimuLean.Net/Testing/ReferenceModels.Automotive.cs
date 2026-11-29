using System.Collections.Generic;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    // The automotive plant showcase as a headless reference model: body shop → paint → resequencing bank → paced
    // final assembly with sequenced supply. Time unit: seconds.
    public static partial class ReferenceModels
    {
        /// <summary>
        /// An automotive plant, one 8-hour shift after a 1-hour warm-up. Orders every 58 s carry their planned sequence
        /// (<c>seq</c>), colour and trim and ride a skid conveyor to the body shop. Body shop: eight welding cells in series, two bodies between each two (breakdowns, a
        /// maintenance crew). Paint:
        /// pretreatment, a colour-grouping queue (blocks of up to 10), the booth (a colour change is a setup by matrix), the oven, inspection —
        /// about 5 % go to sanding and back to paint; skid conveyors (lanes with a length and a speed) and one-body turntables join
        /// weld 8 to the BIW buffer, the booth to the oven, inspection to the store and to sanding, sanding back to paint, and the
        /// store to the line buffer; a lane takes the finished cars out to the yard. A six-lane resequencing bank restores the sequence and keeps colours
        /// together. Final assembly: a 20-position paced line (takt 60: the body supply after breakdowns and repaints, so the
        /// bank stays bounded) with work at four stations, each by its own operator and each fitting one kit per vehicle from
        /// its line-side rack; the powertrain married at position 8 and the seats fitted at 12, both called off when the body
        /// enters the line and put back in vehicle order by a small resequencing buffer (the suppliers' times overtake each
        /// other); a cross transfer takes the colour bank's lane fronts to the booth. Kit supply: trucks bring bins of kits for
        /// the four stations (24 bins every 24 min, called off only while the inbound rack has room for a load), a forklift
        /// takes them to the pickers' station, pickers carry each to its location in the supermarket, two tugger trains (one
        /// leaving every 6 minutes) load them there and bring them to the line-side racks, where each bin is split into its
        /// four kits. The model's KPIs: jobs per hour, the line's availability, performance, quality and OEE,
        /// the bank's sequence adherence and the work in progress.
        /// </summary>
        public static SimulationConfig AutomotivePlant()
        {
            var c = New(4401, 8 * 3600 + 3600);
            c.WarmupTime = 3600;
            var orders = El("orders", "Source");
            orders.Set("mode", "InterArrival");
            orders.Set("interArrivalDistribution.strategyType", "Constant");
            orders.Set("interArrivalDistribution.constantValue", 58.0);
            orders.Set("exitLabels", new List<string>
            {
                "seq = id + 1",
                "colour = pick(30, 'white', 20, 'black', 20, 'silver', 15, 'red', 15, 'blue')",
                "trim = pick(60, 'standard', 40, 'premium')",
                "repaint = 0",   // a repaint (sanding's conveyor sets 1) meets the paint queue's turntable from the side
            });
            Add(c, orders);

            // body shop
            // the released orders' bodies ride a skid conveyor from the release point to weld 1's entry: 30 m at 0.5 m/s
            // holds five a skid gap apart, and a body takes about a minute to reach the cell (the weld cells' own speed)
            Add(c, SkidConveyor("body_in", 29.99, 0.5));
            string prev = "body_in";
            Connect(c, "orders", "body_in");
            for (int i = 1; i <= 8; i++)
            {
                string cell = "weld" + i;
                Add(c, Server(cell, 1, "Triangular", ("triangularMin", 42.0), ("triangularMode", 46.0), ("triangularMax", 52.0)));
                Connect(c, prev, cell);
                prev = cell;
                if (i == 8) continue;
                Add(c, SkidConveyor(cell + "_out", 12, 0.5));   // the skid conveyor between two cells holds two bodies
                Connect(c, cell, cell + "_out");
                prev = cell + "_out";
            }
            // skid conveyors and turntables join the areas: each straight run a conveyor (its length and speed: how many
            // bodies it holds a skid gap apart and how long they take), each turn a one-body turntable that blocks the conveyor
            // before it while it holds a body: 28 s when it rolls the body off onto a conveyor or a turntable itself (roll on,
            // turn, roll off), 12 s when the next element takes the body from its deck (the dip tank, the oven, the paint queue)
            Chain(c, prev, "biw_conveyor_1", 16.57, 0.2129, "biw_turntable_1", "biw_conveyor_2", 10.87, 0.2257);
            Add(c, Queue("biw_buffer", 12));
            Connect(c, "biw_conveyor_2", "biw_buffer");
            Add(c, Turntable("biw_turntable_2"));
            Connect(c, "biw_buffer", "biw_turntable_2");

            // paint
            var pre = El("pretreatment", "Delay");
            pre.Set("delayStrategy.strategyType", "Constant");
            pre.Set("delayStrategy.constantValue", 600.0);
            pre.Set("capacity", 15);   // the bodies the dip tank's path holds a skid gap apart; the BIW buffer takes the rest
            Add(c, pre);
            // the colour bank before the booth: four skid lanes of four bodies; a body joins the lane ending in its colour and
            // the booth takes the lane fronts in colour runs of up to ten (a front waits at most 600 s), a new run only from a
            // stock of six
            var pq = El("paint_queue", "ResequencingBuffer");
            pq.Set("lanes", 4); pq.Set("laneCapacity", 4);
            pq.Set("laneRule", "SameGroupTail"); pq.Set("sequenceLabel", "seq"); pq.Set("groupLabel", "colour");
            pq.Set("releaseRule", "GroupRuns"); pq.Set("maxRun", 10); pq.Set("maxWait", 600.0);
            pq.Set("laneTravelTime", 42.0);   // a body rolls down its lane (3 pitches of 6 m and the transfer, at 0.5 m/s) before it can go
            // a selectivity bank keeps a stock to sort from: a new colour run starts only once it holds six bodies (the booth is
            // faster than the arrivals, so without it the bank stays nearly empty and every body goes on alone); the run of the
            // last colour goes on below it, and a body that needs an empty lane takes the one empty the longest
            pq.Set("minStock", 6); pq.Set("spreadEmptyLanes", true);
            Add(c, pq);
            var booth = Server("paint_booth", 1, "Triangular", ("triangularMin", 38.0), ("triangularMode", 42.0), ("triangularMax", 48.0));
            booth.Set("setup.when", "LabelChange"); booth.Set("setup.label", "colour"); booth.Set("setup.setupFirst", false);
            booth.Set("setup.time", "Constant~20"); booth.Set("setup.matrix", "colour_changes");
            Add(c, booth);
            c.Tables.Add(new DataTableConfig
            {
                Name = "colour_changes",
                Columns = new Dictionary<string, List<string>>
                {
                    ["from"] = new List<string> { "*", "white", "black" },
                    ["to"] = new List<string> { "*", "*", "*" },
                    ["time"] = new List<string> { "20", "12", "40" },   // from a light colour quicker, from black longer
                },
            });
            var oven = El("oven", "Delay");
            oven.Set("delayStrategy.strategyType", "Constant");
            oven.Set("delayStrategy.constantValue", 900.0);
            Add(c, oven);
            var insp = Server("paint_inspection", 1, "Constant", ("constantValue", 30.0));
            insp.Set("entryLabels", new List<string> { "defect = pick(95, 0, 5, 1)" });
            Add(c, insp);
            // the turntable at the inspection's exit sends a defective body to sanding (output 1), the rest to the store;
            // a body that cannot go on waits on it, so the inspection and the oven behind it wait too
            var inspTable = RollOffTurntable("inspection_turntable");
            inspTable.Set("outputStrategy.strategyType", "Expression");
            inspTable.Set("outputStrategy.routingExpression", "item.defect == 1 ? 1 : 0");
            Add(c, inspTable);
            Add(c, Server("sanding", 1, "Triangular", ("triangularMin", 240.0), ("triangularMode", 300.0), ("triangularMax", 420.0)));
            // the dip tank's bodies ride its exit conveyor to a turntable, where the repaints join them, before the paint queue
            Add(c, SkidConveyor("dip_exit_conveyor", 9.15, 0.25));
            Add(c, Turntable("paint_queue_turntable"));
            Connect(c, "biw_turntable_2", "pretreatment"); Connect(c, "pretreatment", "dip_exit_conveyor");
            Connect(c, "dip_exit_conveyor", "paint_queue_turntable");
            // the lane fronts are not in line with the booth: a cross transfer in front of them (one body, 24 s) takes the front
            // the bank releases across to the booth's axis
            Add(c, Server("booth_transfer", 1, "Constant", ("constantValue", 24.0)));
            Connect(c, "paint_queue_turntable", "paint_queue"); Connect(c, "paint_queue", "booth_transfer");
            Connect(c, "booth_transfer", "paint_booth");
            Chain(c, "paint_booth", "oven_conveyor_1", 19.2, 0.1565, "oven_turntable_1", "oven_conveyor_2", 8.55, 0.2571);
            Add(c, Turntable("oven_turntable_2"));
            Connect(c, "oven_conveyor_2", "oven_turntable_2"); Connect(c, "oven_turntable_2", "oven"); Connect(c, "oven", "paint_inspection");

            // resequencing bank (inspection output 0) and repaint loop (output 1)
            var bank = El("bank", "ResequencingBuffer");
            bank.Set("lanes", 6); bank.Set("laneCapacity", 8);
            bank.Set("laneRule", "SameGroupTail"); bank.Set("sequenceLabel", "seq"); bank.Set("groupLabel", "colour");
            bank.Set("maxWait", 900.0);
            Add(c, bank);
            Connect(c, "paint_inspection", "inspection_turntable");
            // output 0: round two turntables to the store's infeed lane (one body) and the store turntable at its end, in the
            // crane's aisle: it turns the body (it comes in across the aisle) along the aisle, as the compartments hold it, and
            // the store crane takes it from there into its compartment; the same crane takes the released bodies out to the outfeed
            Add(c, RollOffTurntable("bank_turntable_1"));
            Connect(c, "inspection_turntable", "bank_turntable_1");
            // the two bank turntables are closer than a body is long: the first rolls each body straight across to the second
            Add(c, RollOffTurntable("bank_turntable_2"));
            Add(c, SkidConveyor("store_infeed", 7.32, 0.4));
            Connect(c, "bank_turntable_1", "bank_turntable_2"); Connect(c, "bank_turntable_2", "store_infeed");
            var infeed = c.Elements.Find(x => x.Id == "store_infeed");
            infeed.SettingsAs<LengthLimitedQueueSettings>().MaxItems = 1;
            var storeTable = Turntable("store_turntable");
            storeTable.Set("transportBy.team", "store_crane");
            storeTable.Set("transportBy.travelTime", "Constant~10");
            Add(c, storeTable);
            bank.Set("transportBy.team", "store_crane");
            bank.Set("transportBy.travelTime", "Constant~10");
            Connect(c, "store_infeed", "store_turntable"); Connect(c, "store_turntable", "bank");
            // output 1: one body waits for sanding on its conveyor; repaints go back along the hall to the paint queue's turntable
            Add(c, SkidConveyor("sanding_conveyor", 6.15, 0.128));
            Connect(c, "inspection_turntable", "sanding_conveyor"); Connect(c, "sanding_conveyor", "sanding");
            Chain(c, "sanding", "repaint_conveyor_1", 15.55, 0.3377, "repaint_turntable_1", "repaint_conveyor_2", 68.55, 0.3377);
            c.Elements.Find(x => x.Id == "repaint_conveyor_1").Set("entryLabels", new List<string> { "repaint = 1" });
            Add(c, RollOffTurntable("repaint_turntable_2"));
            Add(c, SkidConveyor("repaint_conveyor_3", 5.05, 0.3377));
            Connect(c, "repaint_conveyor_2", "repaint_turntable_2"); Connect(c, "repaint_turntable_2", "repaint_conveyor_3");
            Connect(c, "repaint_conveyor_3", "paint_queue_turntable");

            // final assembly
            // the line buffer: three bodies accumulating on a conveyor that ends a pitch before the line's first
            var lineBuffer = SkidConveyor("line_buffer", 16.95, 0.5);
            lineBuffer.SettingsAs<LengthLimitedQueueSettings>().MaxItems = 3;
            Add(c, lineBuffer);
            Add(c, SkidConveyor("store_outfeed", 4.05, 0.135));   // the store's outfeed conveyor to the line buffer (30 s)
            Connect(c, "bank", "store_outfeed"); Connect(c, "store_outfeed", "line_buffer");
            var work = SamplerSettings.Triangular(40, 47, 58);
            var line = El("line", "PacedLine");
            line.Settings = new PacedLineSettings
            {
                Positions = 20, Takt = SamplerSettings.Constant(Takt), SequenceLabel = "vehicle",
                Stations = new List<LineStationSettings>
                {
                    WorkStation("trim", 2, work), WorkStation("wiring", 5, work),
                    new LineStationSettings
                    {
                        Name = "marriage", Position = 8, MatchLabel = "vehicle", PortCapacity = 3, CallOffPosition = 0,
                        Family = new CallOffFamilySettings { Name = "powertrain", OrderType = "Powertrain" },
                    },
                    WorkStation("glazing", 10, work),
                    new LineStationSettings
                    {
                        Name = "seats", Position = 12, MatchLabel = "vehicle", PortCapacity = 3, CallOffPosition = 0,
                        Family = new CallOffFamilySettings { Name = "seats", OrderType = "SeatSet" },
                    },
                    WorkStation("wheels", 16, work),
                },
            };
            Add(c, line);
            Connect(c, "line_buffer", "line");
            Add(c, Server("powertrain_line", 7, "Triangular", ("triangularMin", 250.0), ("triangularMode", 290.0), ("triangularMax", 360.0)));
            var seats = El("seat_supplier", "Delay");
            seats.Set("delayStrategy.strategyType", "Triangular");
            seats.Set("delayStrategy.triangularMin", 420.0); seats.Set("delayStrategy.triangularMode", 500.0); seats.Set("delayStrategy.triangularMax", 700.0);
            Add(c, seats);
            // the suppliers' times overtake each other: a resequencing buffer puts the parts back in vehicle order
            Add(c, PartSequencer("powertrain_sequencer", 4));
            Add(c, PartSequencer("seat_sequencer", 5));
            Connect(c, "powertrain_line", "powertrain_sequencer");
            Connect(c, "seat_supplier", "seat_sequencer");
            PortConnect(c, "line", "powertrain_line", "PortOutput", "marriage" + PacedLine.CallOffSuffix);
            PortConnect(c, "powertrain_sequencer", "line", "PortInput", "marriage");
            PortConnect(c, "line", "seat_supplier", "PortOutput", "seats" + PacedLine.CallOffSuffix);
            PortConnect(c, "seat_sequencer", "line", "PortInput", "seats");
            Add(c, Sink("shipping"));
            // finished cars are driven out to the yard (a lane of five cars, 20 s) and wait at the car carrier
            var yardDrive = El("yard_drive", "LengthLimitedQueue");
            yardDrive.Settings = new LengthLimitedQueueSettings
            {
                LaneLengths = new[] { 28.5 }, Speed = 1.425, DefaultItemLength = 4.5, Gap = 1.0, LengthLabel = "", MaxItems = 5, MoveUpAtSpeed = true,
            };
            Add(c, yardDrive);
            Add(c, Queue("yard", 10));
            Connect(c, "line", "yard_drive"); Connect(c, "yard_drive", "yard"); Connect(c, "yard", "shipping");

            // kit supply: trucks of bins (one kit family per working station, by the label part) → the forklift stores them
            // in the inbound pallet rack → the pickers' station pulls them from its stock list (the forklift brings each) →
            // supermarket → tugger train (fixed legs) → line-side racks, each bin split into its kits
            var trucks = El("inbound_trucks", "Source");
            trucks.Set("mode", "InterArrival");
            trucks.Set("interArrivalDistribution.strategyType", "Constant");
            trucks.Set("interArrivalDistribution.constantValue", 1440.0);
            trucks.Set("itemsPerArrival", 24);
            trucks.Set("exitLabels", new List<string> { "part = id % 4" });
            trucks.Set("arrivalsOnStop", "Pause");
            Add(c, trucks);
            // a truck is called off only while the inbound rack has room for its load: the rack at 22 bins holds the trucks,
            // back at 21 they come again (supply follows the line's consumption instead of piling up at the dock)
            var hold = new ReactionConfig("truck_call_off_hold", "inbound_buffer");
            hold.Set("condition", "element.content >= 22");
            hold.Set("timing", "Immediate");
            hold.AddAction("Stop", target: "inbound_trucks", group: "stock");
            c.Reactions.Add(hold);
            var callOff = new ReactionConfig("truck_call_off", "inbound_buffer");
            callOff.Set("signal", "ItemExited");
            callOff.Set("condition", "element.content <= 21");
            callOff.Set("timing", "Immediate");
            callOff.AddAction("Resume", target: "inbound_trucks", group: "stock");
            c.Reactions.Add(callOff);
            var dock = Queue("receiving_dock", 24);
            dock.Set("transportBy.team", "receiving_forklifts");
            dock.Set("transportBy.travelTime", "Constant~12");
            Add(c, dock);
            // the scene's pallet rack: 5 bays x 3 positions x 3 levels, in its order (bay, position, level)
            var rackLanes = new List<(string, double, int, string)>();
            for (int b = 0; b < 5; b++)
                for (int s = 0; s < 3; s++)
                    for (int l = 0; l < 3; l++)
                        rackLanes.Add(($"B{b}_S{s}_L{l}", b * 2.8 + (s + 0.5) * 0.9, 1, null));
            var inbound = StorageEl("inbound_buffer", SimuLean.Storage.AccessDiscipline.Direct, rackLanes.ToArray());
            inbound.Set("transportBy.team", "receiving_forklifts");
            inbound.Set("transportBy.travelTime", "Constant~12");
            Add(c, inbound);
            c.Lists.Add(new ListConfig { Id = "inbound_stock", Name = "inbound_stock" });
            Push(c, "inbound_buffer", "inbound_stock");
            var picking = Server("supermarket_picking", 2, "Constant", ("constantValue", 30.0));
            // a picker carries each bin from the station to its location in the supermarket
            picking.Set("transportBy.team", "pickers");
            picking.Set("transportBy.travelTime", "Constant~7");
            Add(c, picking);
            Pull(c, "inbound_stock", "supermarket_picking", "");
            // the supermarket: shelving of 40 one-bin locations (2 bays x 4 positions x 5 levels) the pickers fill, each bin
            // passed on to the trains from its location (the train loads it there)
            var marketLanes = new List<(string, double, int, string)>();
            for (int b = 0; b < 2; b++)
                for (int s = 0; s < 4; s++)
                    for (int l = 0; l < 5; l++) marketLanes.Add(($"B{b}_S{s}_L{l}", b * 1.95 + (s + 0.5) * 0.45, 1, null));
            var market = StorageEl("supermarket", SimuLean.Storage.AccessDiscipline.Direct, marketLanes.ToArray());
            market.Set("releaseAfterDwell", true);
            market.Set("deliverToLane", true);
            Add(c, market);
            Connect(c, "inbound_trucks", "receiving_dock"); Connect(c, "receiving_dock", "inbound_buffer");
            Connect(c, "supermarket_picking", "supermarket");
            string[] kitStations = { "wheels", "glazing", "wiring", "trim" };   // the train's stop order
            int[] kitPart = { 3, 2, 1, 0 };
            var flows = new List<MilkRunFlowSettings>();
            var stops = new List<MilkRunStopSettings>();
            for (int i = 0; i < kitStations.Length; i++)
            {
                string st = kitStations[i], rack = st + "_rack";
                var r = El(rack, "Separator");
                r.Settings = new SeparatorSettings { Mode = SeparatorMode.Split, Capacity = 2, SplitQuantity = SamplerSettings.Constant(4) };
                Add(c, r);
                PortConnect(c, rack, "line", "PortInput", st);
                stops.Add(MilkRunStopSettings.Of(st + "_stop", "", null));
                flows.Add(MilkRunFlowSettings.Of(st + "_kits", "supermarket", st + "_stop", rack, 2, filter: "part == " + kitPart[i]));
            }
            var train = El("tugger_train", "MilkRun");
            train.Set("transportBy.team", "tuggers");
            train.Set("transportBy.loadTime", "Constant~15");
            train.Set("transportBy.unloadTime", "Constant~15");
            train.Set("capacity", 8);
            train.Set("trains", 2);   // two trains leaving in turn every 6 minutes
            train.Set("departure", "Schedule");
            train.Set("departureInterval", 360.0);
            train.Set("stops", stops);
            train.Set("flows", flows);
            train.Set("legs", new List<MilkRunLegSettings>
            {
                MilkRunLegSettings.Of("Depot", "wheels_stop", SamplerSettings.Constant(30)),
                MilkRunLegSettings.Of("wheels_stop", "glazing_stop", SamplerSettings.Constant(40)),
                MilkRunLegSettings.Of("glazing_stop", "wiring_stop", SamplerSettings.Constant(35)),
                MilkRunLegSettings.Of("wiring_stop", "trim_stop", SamplerSettings.Constant(25)),
                MilkRunLegSettings.Of("trim_stop", "Depot", SamplerSettings.Constant(70)),
            });
            Add(c, train);

            // resources: one operator for each working station of the line, and the maintenance crew
            foreach (string station in new[] { "trim", "wiring", "glazing", "wheels" })
            {
                var crew = new ResourceTeamConfig { Id = station + "_operators", Name = station + "_operators" };
                crew.Members.Add(new ResourceMemberConfig { Name = station + "_operator" });
                c.ResourceTeams.Add(crew);
            }
            Team(c, "receiving_forklifts", "", "", ("forklift1", new string[0]));
            Team(c, "pickers", "", "", ("picker1", new string[0]), ("picker2", new string[0]));
            Team(c, "tuggers", "", "", ("tugger1", new string[0]), ("tugger2", new string[0]));
            var crane = new ResourceTeamConfig { Id = "store_crane", Name = "store_crane" };
            crane.Members.Add(new ResourceMemberConfig { Name = "crane1", LoadTime = 6, UnloadTime = 6 });
            c.ResourceTeams.Add(crane);
            c.Elements.Find(x => x.Id == "supermarket_picking").Set("processBy.team", "pickers");
            var maintenance = new ResourceTeamConfig { Id = "maintenance", Name = "maintenance" };
            for (int i = 1; i <= 2; i++) maintenance.Members.Add(new ResourceMemberConfig { Name = "technician" + i });
            c.ResourceTeams.Add(maintenance);
            var weldFail = new DowntimeConfig("weld_failures", "MtbfMttr", "weld1", "weld2", "weld3", "weld4", "weld5", "weld6", "weld7", "weld8");
            weldFail.Set("timeToFailure", "ExponentialMean~5400");
            weldFail.Set("timeToRepair", "ExponentialMean~240");
            weldFail.Set("repairBy.team", "maintenance");
            c.Downtimes.Add(weldFail);
            var lineFail = new DowntimeConfig("line_failures", "MtbfMttr", "line");
            lineFail.Set("timeToFailure", "ExponentialMean~7200");
            lineFail.Set("timeToRepair", "ExponentialMean~300");
            lineFail.Set("repairBy.team", "maintenance");
            c.Downtimes.Add(lineFail);

            // the model's KPIs: arithmetic over the statistics (observed from the warm-up)
            c.Kpis.Add("_observed = now() - 3600");
            c.Kpis.Add("jobs_per_hour = stat('shipping', 'input') / _observed * 3600");
            c.Kpis.Add("availability = 1 - stat('line', 'state:BREAKDOWN') - stat('line', 'state:WAITING_FOR_REPAIR')");
            // the takt read from the line itself: a study varying it keeps the KPI right
            c.Kpis.Add("performance = stat('line', 'index_count') * param('line', 'takt.constantValue') / (_observed * availability)");
            c.Kpis.Add("quality = 1 - stat('sanding', 'input') / max(1, stat('paint_inspection', 'output'))");
            c.Kpis.Add("oee = availability * performance * quality");
            c.Kpis.Add("sequence_adherence = stat('bank', 'sequence_adherence')");
            c.Kpis.Add("wip = stat('body_in', 'content_avg') + stat('biw_buffer', 'content_avg') + stat('pretreatment', 'content_avg') " +
                       "+ stat('paint_queue', 'content_avg') + stat('oven', 'content_avg') + stat('bank', 'content_avg') + stat('line', 'content_avg')");
            return c;
        }

        // the final line's takt (s)
        private const int Takt = 60;

        // a working station of the line: its own operator does its work on each vehicle, which takes one kit from the
        // station's line-side rack (eight kits at line side)
        private static LineStationSettings WorkStation(string name, int position, SamplerSettings work) => new LineStationSettings
        {
            Name = name, Position = position, FitsParts = true, PortCapacity = 8, WorkTime = work,
            Family = new CallOffFamilySettings { Name = name },
            ProcessBy = new TaskUseSettings { Team = name + "_operators" },
        };

        // a skid conveyor: one lane of the given length (m) at the given speed (m/s), bodies 4.9 m long a skid gap (6 m)
        // apart: the length sets how many it holds, length / speed the time each takes
        private static ElementConfig SkidConveyor(string id, double length, double speed)
        {
            var e = El(id, "LengthLimitedQueue");
            e.Settings = new LengthLimitedQueueSettings
            {
                LaneLengths = new[] { length }, Speed = speed, DefaultItemLength = 4.9, Gap = 1.1, LengthLabel = "",
                MoveUpAtSpeed = true,   // a body standing in the accumulation rolls up at the speed when the one ahead leaves
            };
            return e;
        }

        // a skid turntable: one body, turned in 12 s; a body that cannot leave keeps the table
        private static ElementConfig Turntable(string id) => Server(id, 1, "Constant", ("constantValue", 12.0));

        // a skid turntable that rolls its body off onto the next conveyor or turntable within its own time: 28 s to roll the
        // body on, turn it and roll it off, so the table frees only once the body has left it (never turned under it)
        private static ElementConfig RollOffTurntable(string id) => Server(id, 1, "Constant", ("constantValue", 28.0));

        // from an element: a conveyor, a turntable and the conveyor after it
        private static void Chain(SimulationConfig c, string from, string conveyor1, double length1, double speed1, string turntable,
                                  string conveyor2, double length2, double speed2)
        {
            Add(c, SkidConveyor(conveyor1, length1, speed1));
            Add(c, RollOffTurntable(turntable));
            Add(c, SkidConveyor(conveyor2, length2, speed2));
            Connect(c, from, conveyor1); Connect(c, conveyor1, turntable); Connect(c, turntable, conveyor2);
        }

        // puts a supplier's parts back in vehicle order (lanes of three, no time limit)
        private static ElementConfig PartSequencer(string id, int lanes)
        {
            var e = El(id, "ResequencingBuffer");
            e.Set("lanes", lanes); e.Set("laneCapacity", 3);
            e.Set("laneRule", "SequenceFit"); e.Set("sequenceLabel", "vehicle");
            e.Set("maxWait", 0.0);
            return e;
        }
    }
}
