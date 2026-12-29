using System.Collections.Generic;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// A store that sends totes to eight stations with two vehicles of four places on a one-way aisle of 160 m, twice: the team
        /// <c>Single</c> takes one tote per trip and <c>Rounds</c> what waits at the store while it fits (<c>rounds = SamePickUp</c>).
        /// A tote every 50 s on average, one in four of double size; it is due 10 min after it comes, and the last station takes it
        /// only from 4 min after. A trip round the aisle takes 133 s and 13 more to load and unload: with one tote each the
        /// two vehicles take a tote every 73 s at best and the store fills up; with rounds they keep up. Four hours, the first 20 min not counted.
        /// </summary>
        public static SimulationConfig StoreRounds()
        {
            var c = New(1223, 14400);
            c.WarmupTime = 1200;
            var n = c.Network = new NetworkConfig();
            // the store at the corner (0, 0), four stations on each side of the aisle, 70 x 10 m
            var ring = new List<string>();
            void Node(string id, double x, double z) { n.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z)); ring.Add(id); }
            Node("Store", 0, 0);
            for (int i = 1; i <= 4; i++) Node("P" + i, 14 * i, 0);
            Node("East", 70, 0); Node("Turn", 70, 10);
            for (int i = 5; i <= 8; i++) Node("P" + i, 14 * (9 - i), 10);
            Node("West", 0, 10);
            for (int i = 0; i < ring.Count; i++) n.Tracks.Add(NetworkTrackConfig.Of(ring[i], ring[(i + 1) % ring.Count], -1, false, TrackType.TravelPath));

            foreach (var (team, rounds) in new[] { ("Single", RoundRule.None), ("Rounds", RoundRule.SamePickUp) })
            {
                var amrs = new ResourceTeamConfig { Id = team, Name = team, Travel = TravelKind.Network, Speed = 1.2, HomeNode = "Store", Capacity = 4, Rounds = rounds };
                for (int i = 1; i <= 2; i++) amrs.Members.Add(new ResourceMemberConfig { Name = team + " " + i, HomeNode = "Store", LoadTime = 5, UnloadTime = 8 });
                c.ResourceTeams.Add(amrs);

                var orders = El(team + " orders", "Source");
                orders.Set("mode", "InterArrival");
                orders.Set("interArrivalDistribution.strategyType", "Exponential");
                orders.Set("interArrivalDistribution.exponentialRate", 1 / 50.0);
                orders.Set("exitLabels", new List<string> { "station = floor(uniform(0, 8))", "places = pick(0.75, 1, 0.25, 2)", "due = now() + 600" });
                Add(c, orders);
                string store = team + " store";
                Add(c, Placed(Queue(store, 1000), "Store"));
                var s = El(c, store);
                s.Set("outputStrategy.strategyType", "Expression");
                s.Set("outputStrategy.routingExpression", "item.station");
                s.Set("offerOrder", "AnyAccepted");   // one that waits for room at its station does not hold the others
                s.Set("transportBy.team", team);
                s.Set("transportBy.loadSize", "item.places");
                s.Set("transportBy.dueTime", "item.due");
                s.Set("transportBy.notBefore", "if(item.station == 7, item.due - 360, 0)");
                Connect(c, team + " orders", store);
                Add(c, Sink(team + " done"));
                for (int i = 1; i <= 8; i++)
                {
                    string station = team + " station " + i;
                    Add(c, Placed(Server(station, 2, "Exponential", ("exponentialRate", 1 / 120.0)), "P" + i));
                    Connect(c, store, station);
                    Connect(c, station, team + " done");
                }
            }
            return c;
        }
    }
}
