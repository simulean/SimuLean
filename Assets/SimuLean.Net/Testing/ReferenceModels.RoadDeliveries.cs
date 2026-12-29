using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// Deliveries by road, on the network of the template <i>Road Deliveries</i>: a motorway (90 km/h), main roads (70) and
        /// streets (30), in a model in minutes. One depot serves three customers in turn with two teams, each with an order of its own every 9.6 min:
        /// <c>Fast</c> takes the fastest way and <c>Short</c> the shortest, at 80 km/h where the road lets them. To the south they
        /// differ: 12 005 m by the motorway in 9.54 min, or 6 728 m by a street in 11.40. The approach to the east has a limit of its
        /// own (50), and the road to the town is slowed to 35 by the factor of its class. A round of the three takes
        /// a lorry 84.7 min, or 88.4 by the shortest way, and the orders leave it 86.4: one team keeps up and the other falls behind. Eight hours.
        /// </summary>
        public static SimulationConfig RoadDeliveries()
        {
            var c = New(1214, 480);
            c.TimeUnitSeconds = 60;
            var n = c.Network = new NetworkConfig();
            foreach (var (id, x, z) in new[] { ("Depot", -20, -6), ("West", -14, -2), ("Junction", 14, -2), ("Town", 0, 6), ("North", 4, 11), ("East", 20, 3), ("South", 4, -10) })
                n.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
            n.Profiles.Add(NetworkProfileConfig.Of("motorway", 25));                        // 90 km/h: above the lorries' own 80
            n.Profiles.Add(NetworkProfileConfig.Of("main", 70 / 3.6));
            n.Profiles.Add(NetworkProfileConfig.Of("street", 30 / 3.6));
            n.Profiles.Add(new NetworkProfileConfig { Id = "works", MaxSpeed = 70 / 3.6, SpeedFactor = 0.5 });
            void Road(string from, string to, double length, string profile, double limit = 0)
                => n.Tracks.Add(new NetworkTrackConfig { From = from, To = to, Length = length, Type = TrackType.TravelPath, Profile = profile, MaxSpeed = limit });
            Road("Depot", "West", 1803, "main");
            Road("West", "Junction", 7000, "motorway");
            Road("West", "Town", 4031, "works");
            Road("Town", "Junction", 4031, "main");
            Road("Town", "North", 1601, "street");
            Road("Junction", "East", 1953, "main", 50 / 3.6);
            Road("Junction", "South", 3202, "main");
            Road("West", "South", 4925, "street");

            foreach (var (team, by) in new[] { ("Fast", RouteCriterion.Time), ("Short", RouteCriterion.Distance) })
            {
                var lorries = new ResourceTeamConfig { Id = team, Name = team, Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 80 / 3.6, HomeNode = "Depot", ReturnHome = true, RouteBy = by };
                for (int i = 1; i <= 3; i++) lorries.Members.Add(new ResourceMemberConfig { Name = team + " " + i, HomeNode = "Depot", LoadTime = 180, UnloadTime = 300 });
                c.ResourceTeams.Add(lorries);

                string stock = team + " stock";
                var orders = El(team + " orders", "Source");
                orders.Set("mode", "InterArrival");
                orders.Set("interArrivalDistribution.strategyType", "Constant");
                orders.Set("interArrivalDistribution.constantValue", 9.6);
                Add(c, orders);
                Add(c, Placed(Queue(stock, 1000), "Depot"));
                El(c, stock).Set("transportBy.team", team);
                El(c, stock).Set("outputStrategy.strategyType", "RoundRobin");
                Connect(c, team + " orders", stock);
                foreach (string to in new[] { "North", "East", "South" })
                {
                    Add(c, Placed(Sink(team + " " + to), to));
                    Connect(c, stock, team + " " + to);
                }
            }
            return c;
        }
    }
}
