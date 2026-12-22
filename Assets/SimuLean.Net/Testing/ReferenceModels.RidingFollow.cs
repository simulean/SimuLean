using System.Collections.Generic;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// Vehicles following a platform that rides on a crane. A crane on a rail along x carries boxes from its riding
        /// platform <c>plat</c> (places P0 at x 0 and P1 at x 60, the one nearest the crane) to the block at x 60 and walks
        /// back home to x 0 after each: the platform is at P1 while it delivers, at P0 otherwise. Three AGVs (Avoid, node
        /// capacity 1) bring the boxes from the yard over a one-way loop with a branch to each place, following the platform
        /// (<c>followRiders</c>): one on its way re-plans to the new place at its next node. One hour.
        /// </summary>
        public static SimulationConfig RidingFollow()
        {
            var c = New(1220, 3600);
            c.Network = new NetworkConfig { NodeCapacity = 1 };
            void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            void Way(string a, string b) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, Transport.TrackType.TravelPath));
            Node("Y", 30, 40); Node("J", 30, 25);
            Node("A0", 0, 15); Node("A1", 60, 15); Node("P0", 0, 0); Node("P1", 60, 0);
            Node("B0", 0, -15); Node("B1", 60, -15); Node("K", 30, -25); Node("R", 90, 10);
            Way("Y", "J"); Way("J", "A0"); Way("J", "A1"); Way("A0", "A1");
            Way("A0", "P0"); Way("A1", "P1"); Way("P0", "B0"); Way("P1", "B1");
            Way("B0", "K"); Way("B1", "K"); Way("K", "R"); Way("R", "Y");
            // the crane's points (no tracks): home over P0, the block over P1
            Node("H", 0, 0); Node("BA", 60, 0);

            var agv = new ResourceTeamConfig
            {
                Id = "AGV", Name = "AGV", Travel = TravelKind.Network, Speed = 2, Traffic = true,
                TrafficDeadlocks = Resources.TrafficDeadlocks.Avoid, FollowRiders = true,
            };
            foreach (var (name, home) in new[] { ("agv1", "R"), ("agv2", "K"), ("agv3", "B1") })
                agv.Members.Add(new ResourceMemberConfig { Name = name, HomeNode = home, LoadTime = 3, UnloadTime = 3 });
            c.ResourceTeams.Add(agv);

            var crane = new ResourceTeamConfig
            {
                Id = "Crane", Name = "Crane", Travel = TravelKind.Axes, AxisSpeed = new double[] { 3, 0, 0 }, HomeNode = "H", ReturnHome = true,
            };
            crane.Members.Add(new ResourceMemberConfig { Name = "c1", LoadTime = 8, UnloadTime = 8 });
            c.ResourceTeams.Add(crane);

            Add(c, Source("boxes", 70));
            Add(c, Placed(Queue("yard", 1000), "Y"));
            El(c, "yard").Set("transportBy.team", "AGV");
            var plat = Queue("plat", 2);
            plat.Set("ridesOn", "c1");
            plat.SettingsAs<QueueSettings>().RideNodes = new List<string> { "P0", "P1" };
            plat.Set("transportBy.team", "Crane");
            Add(c, plat);
            Add(c, Placed(Queue("block", 1000), "BA"));
            Add(c, Sink("stacked"));
            Connect(c, "boxes", "yard"); Connect(c, "yard", "plat"); Connect(c, "plat", "block"); Connect(c, "block", "stacked");
            return c;
        }
    }
}
