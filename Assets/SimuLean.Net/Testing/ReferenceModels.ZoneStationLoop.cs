using System.Collections.Generic;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// A station loop guarded by a traffic zone. A one-way ring R0 … R7 (10 apart) with a loop off it: R2 → L1 → L2 (the
        /// bay) → L3 → R4; the loop is the zone <c>Loop</c> of capacity 1. Three AGVs 14.5 long with a gap of 2 (each holds
        /// the node behind it too; Avoid, node capacity 1) carry parts from the pick-up at R0 to the bay and park on spurs off
        /// the ring while free. One hour.
        /// </summary>
        public static SimulationConfig ZoneStationLoop()
        {
            var c = New(1230, 3600);
            c.Network = new NetworkConfig { NodeCapacity = 1 };
            void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            void Way(string a, string b) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, 10, false, Transport.TrackType.TravelPath));
            for (int i = 0; i < 8; i++) Node("R" + i, 10 * i, 0);
            for (int i = 0; i < 8; i++) Way("R" + i, "R" + (i + 1) % 8);
            Node("L1", 20, 10); Node("L2", 30, 10); Node("L3", 40, 10);
            Way("R2", "L1"); Way("L1", "L2"); Way("L2", "L3"); Way("L3", "R4");
            // parking spurs off the ring, longer than a vehicle: a free AGV waits there, out of the loop
            foreach (var (p, at) in new[] { ("P5", 5), ("P6", 6), ("P7", 7) })
            {
                Node(p, 10 * at, -20);
                c.Network.Tracks.Add(NetworkTrackConfig.Of(p, "R" + at, 20, true, Transport.TrackType.TravelPath));
            }
            c.Network.Zones.Add(NetworkZoneConfig.Of("Loop", 1, "L1", "L2", "L3"));

            var agv = new ResourceTeamConfig
            {
                Id = "AGV", Name = "AGV", Travel = TravelKind.Network, Speed = 2, Traffic = true,
                TrafficDeadlocks = Resources.TrafficDeadlocks.Avoid, VehicleLength = 14.5, VehicleGap = 2,
                ParkingNodes = new List<string> { "P5", "P6", "P7" }, ParkWhenIdle = true,
            };
            foreach (var name in new[] { "agv1", "agv2", "agv3" })
                agv.Members.Add(new ResourceMemberConfig { Name = name, LoadTime = 5, UnloadTime = 5 });
            c.ResourceTeams.Add(agv);

            Add(c, Source("parts", 25));
            var pick = Placed(Queue("pick", 1000), "R0");
            pick.Set("transportBy.team", "AGV");
            Add(c, pick);
            Add(c, Placed(Queue("bay", 1000), "L2"));
            Add(c, Sink("done"));
            Connect(c, "parts", "pick"); Connect(c, "pick", "bay"); Connect(c, "bay", "done");
            return c;
        }
    }
}
