using System.Collections.Generic;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// Vehicles re-routing round level crossings that a crane's legs close. Two one-way lanes run from <c>S</c> to
        /// <c>E</c>: A (through the crossing X1, 10 a track) and the longer B (through X2, 15 a track); vehicles go back by
        /// R. A crane on a rail along z (x = 20, the line both lanes cross) carries boxes between its points north (z 8) and
        /// south (z −8); its legs (−4 … −2 and 2 … 4 from where it stands) close X1 while it stands north, X2 while it
        /// stands south, and both while it moves. Three AGVs (5 long, gap 1, Avoid, node capacity 1) carry loads from S to E
        /// and re-route round the closed crossing (<c>rerouteAtCrossings</c>). One hour.
        /// </summary>
        public static SimulationConfig CrossingReroute()
        {
            var c = New(1210, 3600);
            c.Network = new NetworkConfig { NodeCapacity = 1 };
            void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            void Way(string a, string b, double length) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, length, false, Transport.TrackType.TravelPath));
            Node("S", 0, 0); Node("E", 40, 0);
            Node("A1", 10, 5); Node("X1", 20, 5); Node("A2", 30, 5);
            Node("B1", 10, -5); Node("X2", 20, -5); Node("B2", 30, -5);
            Node("R1", 40, 20); Node("R2", 20, 20); Node("R3", 0, 20);
            Way("S", "A1", 10); Way("A1", "X1", 10); Way("X1", "A2", 10); Way("A2", "E", 10);
            Way("S", "B1", 15); Way("B1", "X2", 15); Way("X2", "B2", 15); Way("B2", "E", 15);
            Way("E", "R1", 20); Way("R1", "R2", 20); Way("R2", "R3", 20); Way("R3", "S", 20);
            // the crane's points (no tracks): its home and the two ends of its work
            Node("CH", 20, 0); Node("CN", 20, 8); Node("CS", 20, -8);

            var agv = new ResourceTeamConfig
            {
                Id = "AGV", Name = "AGV", Travel = TravelKind.Network, Speed = 2, Traffic = true,
                TrafficDeadlocks = Resources.TrafficDeadlocks.Avoid, VehicleLength = 5, VehicleGap = 1, RerouteAtCrossings = true,
            };
            foreach (var (name, home) in new[] { ("agv1", "R1"), ("agv2", "R2"), ("agv3", "R3") })
                agv.Members.Add(new ResourceMemberConfig { Name = name, HomeNode = home, LoadTime = 3, UnloadTime = 3 });
            c.ResourceTeams.Add(agv);

            var crane = new ResourceTeamConfig { Id = "Crane", Name = "Crane", Travel = TravelKind.Axes, AxisSpeed = new double[] { 0, 0, 0.5 } };
            crane.Members.Add(new ResourceMemberConfig { Name = "rmg", HomeNode = "CH", LoadTime = 20, UnloadTime = 20 });
            crane.Set("rail.axis", "Z");
            crane.Set("rail.crossings", new List<string> { "X1", "X2" });
            crane.Set("rail.legs", new double[] { -4, -2, 2, 4 });
            c.ResourceTeams.Add(crane);

            // the AGVs' loads: S → E
            Add(c, Source("loads", 40));
            Add(c, Placed(Queue("pickUp", 1000), "S"));
            El(c, "pickUp").Set("transportBy.team", "AGV");
            Add(c, Placed(Queue("dropOff", 1000), "E"));
            Add(c, Sink("delivered"));
            Connect(c, "loads", "pickUp"); Connect(c, "pickUp", "dropOff"); Connect(c, "dropOff", "delivered");

            // the crane's boxes: north → south
            Add(c, Source("boxes", 120));
            Add(c, Placed(Queue("north", 1000), "CN"));
            El(c, "north").Set("transportBy.team", "Crane");
            Add(c, Placed(Queue("south", 1000), "CS"));
            Add(c, Sink("stacked"));
            Connect(c, "boxes", "north"); Connect(c, "north", "south"); Connect(c, "south", "stacked");
            return c;
        }

        private static ElementConfig El(SimulationConfig c, string id) => c.Elements.Find(e => e.Id == id);
    }
}
