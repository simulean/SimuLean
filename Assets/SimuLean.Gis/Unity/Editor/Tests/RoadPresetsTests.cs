using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The Road Deliveries template: in the Library, placed it runs as it is, and its lorries go round by the motorway
    /// where that is faster than the shortest way.</summary>
    public class RoadPresetsTests
    {
        [RequiresPack(SimuLeanPacks.Roads)]
        [Test]
        public void RoadDeliveriesRunsAsPlacedAndItsLorriesTakeTheFastestWay()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var entry = SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == "Road Deliveries");
                Assert.IsNotNull(entry, "in the Library");
                Assert.AreEqual(SimuLeanPacks.Roads, entry.Pack);
                Assert.AreEqual("Templates", entry.Section);
                var root = RoadPresets.RoadDeliveries(new MenuCommand(test.Root), "Road Deliveries");
                var lorries = root.GetComponentInChildren<UnityResourceTeam>();
                Assert.IsNotNull(lorries.memberPrefab, "its members are lorries");

                (int[] Delivered, double South) Run(RouteCriterion by)
                {
                    lorries.routeBy = by;
                    var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
                    model.BuildModel(SceneExtractor.Extract(test.Root).Config);
                    model.StartModel();
                    model.Clock.AdvanceClock(8 * 3600);
                    var team = (NetworkTravel)model.Executors.First().TravelModel;
                    return (new[] { "North", "East", "South" }.Select(c => (int)model.Find("Customer " + c).GetStatsInputCount()).ToArray(), team.TimeOf("Depot", "South", true));
                }
                var (delivered, time) = Run(RouteCriterion.Time);
                Assert.GreaterOrEqual(delivered.Min(), 14, "48 orders in turn to three customers: " + string.Join(", ", delivered));
                // 1803 m at 70 km/h, 7000 m of motorway at the lorry's 22.2 m/s, 3202 m at 70
                Assert.AreEqual(1803 / (70 / 3.6) + 7000 / 22.2 + 3202 / (70 / 3.6), time, 0.1);
                // the shortest: 1803 m at 70 and 4925 m of street at 30
                Assert.AreEqual(1803 / (70 / 3.6) + 4925 / (30 / 3.6), Run(RouteCriterion.Distance).South, 0.2);
            }
        }

        [RequiresPack(SimuLeanPacks.Roads)]
        [Test]
        public void LorriesPlacedAfterARoadNetworkTravelOnItByTheFastestWay()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var roads = RoadPresets.RoadNetwork(new MenuCommand(test.Root), "Road Network");
                Assert.AreEqual(5000, roads.edges.Single().manualLength, "20 m of the scene at 1:250");
                Assert.IsTrue(EditorApplication.ExecuteMenuItem("GameObject/SimuLean/Roads/Resources/Lorries"));
                var lorries = UnityCompat.FindAny<UnityResourceTeam>();
                try
                {
                    Assert.AreSame(roads, lorries.network);
                    Assert.AreEqual(TeamTravel.Network, lorries.travel);
                    Assert.AreEqual(RouteCriterion.Time, lorries.routeBy);
                }
                finally { Object.DestroyImmediate(lorries.gameObject); }
            }
        }
    }
}
