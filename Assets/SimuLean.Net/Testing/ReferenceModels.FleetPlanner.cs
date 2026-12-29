using SimuLean.Resources;
using SimuLean.Serialization;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// A planner that decides the work of a team. Loads appear at three pick-up points of a line of six (20 m apart) and go
        /// to a common dock; three vehicles carry them, in batches of 5 s decided by the planner <c>OptimalAssignment</c> (the
        /// batch written as a planner, so nothing outside the engine is needed). The longest wait is short for the load: some
        /// tasks wait longer for a free vehicle and the team gives them itself, so the planner's counts move. Two of the
        /// points give their loads 75 s to be at the dock, which some miss. One hour.
        /// </summary>
        public static SimulationConfig FleetPlanner()
        {
            var c = New(1213, 3600);
            c.Network = new NetworkConfig();
            for (int i = 0; i < 6; i++) c.Network.Nodes.Add(NetworkNodeConfig.Of("p" + i, 20 * i, 0, 0));
            for (int i = 0; i < 5; i++) c.Network.Tracks.Add(NetworkTrackConfig.Of("p" + i, "p" + (i + 1), 20, true, Transport.TrackType.TravelPath));

            var fleet = new ResourceTeamConfig
            {
                Id = "Fleet", Name = "Fleet", Travel = TravelKind.Network, Speed = 1.5, Assignment = AssignmentMode.Batch, BatchPeriod = 5,
                Planner = "OptimalAssignment", LongestWait = 40,
            };
            foreach (string home in new[] { "p0", "p2", "p5" })
                fleet.Members.Add(new ResourceMemberConfig { Name = "v" + (fleet.Members.Count + 1), HomeNode = home, LoadTime = 4, UnloadTime = 6 });
            c.ResourceTeams.Add(fleet);

            Add(c, Placed(Queue("dock", 1000), "p3"));
            Add(c, Sink("shipped"));
            foreach (var (name, node, gap) in new[] { ("near", "p2", 90.0), ("left", "p0", 110.0), ("right", "p5", 130.0) })
            {
                Add(c, Source("from " + name, gap));
                Add(c, Placed(Queue(name, 1000), node));
                El(c, name).Set("transportBy.team", "Fleet");
                if (name != "right") El(c, name).Set("transportBy.dueTime", "now() + 75");
                Connect(c, "from " + name, name); Connect(c, name, "dock");
            }
            Connect(c, "dock", "shipped");
            return c;
        }
    }
}
