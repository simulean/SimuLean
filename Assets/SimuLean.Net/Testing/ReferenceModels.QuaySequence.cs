using System.Collections.Generic;
using System.Globalization;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// A crane serving a storage by a work sequence (a quay crane over a ship's two bays): its storage <c>ship</c> holds
        /// six discharge boxes (two rows of two in bay A, one each in bay B) and a hatch cover at the start; the crane
        /// <c>Q1</c> (straight travel 1 m/s, load / unload 2) works the table <c>plan</c> — bay A: discharge D5, D1, D6, D2
        /// (top first), the cover off (relocate to the park), a lashing pause, load L1, L2, the cover back; bay B: discharge
        /// D3, D4 and load L3, L4. Discharges go to the platform <c>platOut</c> (one
        /// place, riding on Q1: the place at its bay) and on to a slow vehicle (60 each), so the crane waits for it
        /// (STARVED_VEHICLE); the load boxes are asked for two ahead from the storage <c>yard</c> and come (30) to the platform
        /// <c>platIn</c> (riding too), which offers any of its boxes. <paramref name="dualCycle"/>: bay B's discharges and
        /// loads alternate (a discharge and a load per crane cycle).
        /// </summary>
        public static SimulationConfig QuayWorkSequence(bool dualCycle = true)
        {
            var c = New(1140, 2000);
            // bays along z (A at 0, B at 20); the ship's rows at x -10 / -12, the cover's seat at -6, its park on the apron at
            // 20; the platforms' places at x 10 (out) and 12 (in), one per bay
            c.Network = Points(("home", 0, 0, 0),
                               ("A1", -10, 0, 0), ("A2", -12, 0, 0), ("HA", -6, 0, 0), ("PA", 20, 0, 0),
                               ("B1", -10, 0, 20), ("B2", -12, 0, 20),
                               ("outA", 10, 0, 0), ("outB", 10, 0, 20), ("inA", 12, 0, 0), ("inB", 12, 0, 20),
                               ("yardIo", 40, 0, 0));
            var sts = new ResourceTeamConfig { Id = "STS", Name = "STS", Travel = TravelKind.Straight, Speed = 1, HomeNode = "home" };
            sts.Members.Add(new ResourceMemberConfig { Name = "Q1", LoadTime = 2, UnloadTime = 2 });
            c.ResourceTeams.Add(sts);

            // the ship: Lifo rows of two, the cover's seat and its park; boxes placed in the row their label names
            var ship = El("ship", "StorageSystem");
            var s = ship.SettingsAs<StorageSystemSettings>();
            s.Lanes = new List<StorageLaneSettings>
            {
                StorageLaneSettings.Of("A1", -10, 0, 0, 2, Storage.AccessDiscipline.Lifo, node: "A1"),
                StorageLaneSettings.Of("A2", -12, 0, 0, 2, Storage.AccessDiscipline.Lifo, node: "A2"),
                StorageLaneSettings.Of("HA", -6, 0, 0, 1, Storage.AccessDiscipline.Lifo, node: "HA"),
                StorageLaneSettings.Of("PA", 20, 0, 0, 1, Storage.AccessDiscipline.Lifo, node: "PA"),
                StorageLaneSettings.Of("B1", -10, 0, 20, 2, Storage.AccessDiscipline.Lifo, node: "B1"),
                StorageLaneSettings.Of("B2", -12, 0, 20, 2, Storage.AccessDiscipline.Lifo, node: "B2"),
            };
            ship.Set("locationPolicy", "Score");
            ship.Set("placementScore", "lane.id == slot ? 1 : 0");
            ship.Set("location", "home");
            ship.Set("transportBy.team", "STS");
            ship.Set("workSequence", "plan");
            ship.Set("dualCycle", dualCycle);
            ship.Set("lookAhead", 2);
            ship.SettingsAs<StorageSystemSettings>().LookAheadFrom = new List<string> { "yard" };
            Add(c, ship);
            c.Tables.Add(Plan());

            // what is on board at the start, and the export boxes in the yard
            Add(c, Boxes("onBoard", ("D1", "A1"), ("D5", "A1"), ("D2", "A2"), ("D6", "A2"), ("H1", "HA"), ("D3", "B1"), ("D4", "B2")));
            Add(c, Boxes("exports", ("L1", ""), ("L2", ""), ("L3", ""), ("L4", "")));
            var yard = StorageEl("yard", Storage.AccessDiscipline.Direct, ("Y1", 40, 4, "yardIo"));
            Add(c, Placed(yard, "yardIo"));
            Connect(c, "onBoard", "ship");
            Connect(c, "exports", "yard");

            // discharge: ship → platform (one place, riding on Q1) → a slow vehicle → out
            Add(c, Riding(Queue("platOut", 1), "outA", "outB"));
            Add(c, Server("vehicleOut", 1, "Constant", ("constantValue", 60.0)));
            Add(c, Sink("gateOut"));
            Connect(c, "ship", "platOut"); Connect(c, "platOut", "vehicleOut"); Connect(c, "vehicleOut", "gateOut");

            // load: yard → a vehicle (30) → platform (two places, riding on Q1, any box offered) → ship
            var vehicleIn = El("vehicleIn", "Delay");
            vehicleIn.Set("delayStrategy.strategyType", "Constant");
            vehicleIn.Set("delayStrategy.constantValue", 30.0);
            Add(c, vehicleIn);
            var platIn = Riding(Queue("platIn", 2), "inA", "inB");
            platIn.Set("offerOrder", "AnyAccepted");
            Add(c, platIn);
            Connect(c, "yard", "vehicleIn"); Connect(c, "vehicleIn", "platIn"); Connect(c, "platIn", "ship");
            return c;
        }

        private static ElementConfig Riding(ElementConfig e, params string[] places)
        {
            var s = e.SettingsAs<QueueSettings>();
            s.RidesOn = "Q1";
            s.RideNodes = new List<string>(places);
            return e;
        }

        // the crane's steps: member, kind, id, lane (seq = the row order)
        private static DataTableConfig Plan()
        {
            var rows = new[]
            {
                ("retrieve", "D5", ""), ("retrieve", "D1", ""), ("retrieve", "D6", ""), ("retrieve", "D2", ""),
                ("relocate", "H1", "PA"), ("pause", "", ""),
                ("store", "L1", "A1"), ("store", "L2", "A2"), ("relocate", "H1", "HA"),
                ("retrieve", "D3", ""), ("retrieve", "D4", ""), ("store", "L3", "B1"), ("store", "L4", "B2"),
            };
            var cols = new Dictionary<string, List<string>>
            {
                ["seq"] = new List<string>(), ["member"] = new List<string>(), ["kind"] = new List<string>(), ["id"] = new List<string>(),
                ["lane"] = new List<string>(), ["time"] = new List<string>(),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                cols["seq"].Add((i + 1).ToString(CultureInfo.InvariantCulture));
                cols["member"].Add("Q1");
                cols["kind"].Add(rows[i].Item1);
                cols["id"].Add(rows[i].Item2);
                cols["lane"].Add(rows[i].Item3);
                cols["time"].Add(rows[i].Item1 == "pause" ? "10" : "");
            }
            return new DataTableConfig { Name = "plan", Source = DataSourceKind.Inline, Columns = cols };
        }

        // boxes at time 0, each with its id and the lane it sits in (label slot)
        private static ElementConfig Boxes(string id, params (string box, string slot)[] boxes)
        {
            var table = new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(), ["id"] = new List<string>(),
                ["slot"] = new List<string>(),
            };
            foreach (var b in boxes)
            {
                table["Time"].Add("0");
                table["Name"].Add(b.box.StartsWith("H") ? "cover" : "box");
                table["Q"].Add("1");
                table["id"].Add(b.box);
                table["slot"].Add(b.slot);
            }
            var e = El(id, "Source");
            e.Set("mode", "Schedule");
            e.Set("arrivalsTable", table);
            return e;
        }
    }
}
