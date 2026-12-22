using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using SimuLean.Storage;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A multi-level storage in a scene: a lane grid's levels, pitch up and properties, a listed lane's level and properties,
    /// the placement filter and the lane labels reach the model; the built lanes carry them, and every key is decided.
    /// </summary>
    public class MultiLevelStorageTests
    {
        [Test]
        public void TheLevelsPropertiesFilterAndLaneLabelsOfAStorageReachTheModel()
        {
            using (var test = new TestScene("Model"))
            {
                var store = test.Make<UnityStorageSystem>("Rack");
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = "L{y}S{x}", countX = 2, pitchX = 1f, countY = 3, pitchY = 0.5f, level = 1, properties = "aisle=2", capacity = 1,
                });
                var anchor = new GameObject("Spur").transform;
                anchor.SetParent(store.transform, false);
                store.lanes.Add(new StorageLaneDefinition { laneId = "Spur", anchor = anchor, capacity = 1, level = 4, properties = "side=R" });
                store.placementFilter = "lane.level == item.level";
                store.laneLabels = new List<string> { "level", "aisle" };

                var cfg = SceneExtractor.Extract(test.Root).Config;
                var s = cfg.Elements.Single(e => e.Type == "StorageSystem").SettingsAs<StorageSystemSettings>();
                var grid = s.LaneGrids.Single();
                Assert.AreEqual(3, grid.CountY);
                Assert.AreEqual(0.5, grid.PitchY, 1e-6);
                Assert.AreEqual(1, grid.Level);
                Assert.AreEqual("aisle=2", grid.Properties);
                var spur = s.Lanes.Single(l => l.Id == "Spur");
                Assert.AreEqual(4, spur.Level);
                Assert.AreEqual("side=R", spur.Properties);
                Assert.AreEqual("lane.level == item.level", s.PlacementFilter);
                CollectionAssert.AreEqual(new[] { "level", "aisle" }, s.LaneLabels);
                Assert.IsEmpty(SimuLean.Optimization.ModelParameterCatalog.Undecided(cfg), "every key decided");

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                var built = store.GetStorageSystem();
                Assert.AreEqual(7, built.Lanes.Count, "6 grid lanes and the listed one");
                var top = built.GetLane("L3S2");
                Assert.IsNotNull(top, "ids from {y} and {x}");
                Assert.AreEqual(3, top.Level);
                Assert.AreEqual(2, top.GetListNumber("aisle"), 1e-9);
                Assert.AreEqual("R", built.GetLane("Spur").GetListText("side"));
                CollectionAssert.AreEqual(new[] { "level", "aisle" }, built.LaneLabels);
                Assert.IsNotNull(built.PlacementFilter);
            }
        }

        [Test]
        public void TheTwoStageSwitchesOfAStorageAndALiftReachTheModel()
        {
            using (var test = new TestScene("Model"))
            {
                var store = test.Make<UnityStorageSystem>("Rack");
                store.laneGrids.Add(new StorageLaneGridDefinition { pattern = "L{y}S{x}", countX = 2, pitchX = 1f, countY = 2, pitchY = 0.5f, level = 1, capacity = 1 });
                store.inboundPerIoNode = true;
                store.reserveExit = true;
                var lift = test.Make<UnityMilkRun>("Lift");
                lift.tourMode = SimuLean.Resources.MilkRunTourMode.Dynamic;
                lift.oneStopPerTrip = true;

                var cfg = SceneExtractor.Extract(test.Root).Config;
                var storage = cfg.Elements.Single(e => e.Type == "StorageSystem");
                Assert.IsTrue(storage.SettingsAs<StorageSystemSettings>().InboundPerIoNode);
                Assert.IsTrue(storage.Settings.ReserveExit, "a storage has the reserve-exit setting");
                Assert.IsTrue(cfg.Elements.Single(e => e.Type == "MilkRun").SettingsAs<MilkRunSettings>().OneStopPerTrip);
                Assert.IsEmpty(SimuLean.Optimization.ModelParameterCatalog.Undecided(cfg), "every key decided");

                Object.DestroyImmediate(lift.gameObject);   // a lift without stops or a team is not a model to build
                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                var built = store.GetStorageSystem();
                Assert.IsTrue(built.InboundPerIoNode);
                Assert.IsTrue(built.ReserveExit);
            }
        }

        [Test]
        public void AStoragePublishingToAListKeepsItsOutputAndNamesItsCaller()
        {
            using (var test = new TestScene("Model"))
            {
                var stock = test.Make<UnitySimList>("Stock");
                var store = test.Make<UnityStorageSystem>("Rack");
                store.lanes = new List<StorageLaneDefinition> { new StorageLaneDefinition { laneId = "L", capacity = 4 } };
                var spur = test.Make<UnityQueue>("Spur");
                store.nextElements = new List<SElement> { spur };
                store.publishTo = stock;
                store.callerLabel = " dest ";
                var leg = test.Make<UnityQueue>("Leg");
                leg.receiveFrom = SElement.ReceiveMode.List;
                leg.pullFromList = stock;

                var cfg = SceneExtractor.Extract(test.Root).Config;
                var s = cfg.Elements.Single(e => e.Type == "StorageSystem").SettingsAs<StorageSystemSettings>();
                Assert.AreEqual(stock.ListName, s.PublishTo);
                Assert.AreEqual("dest", s.CallerLabel);
                Assert.IsTrue(cfg.Connections.Any(c => c.ConnectionType == "General" && c.TargetId != null), "its output stays a connection");
                Assert.IsFalse(cfg.Connections.Any(c => c.ConnectionType == "PushToList"), "it does not push to the list");
                Assert.IsEmpty(SimuLean.Optimization.ModelParameterCatalog.Undecided(cfg), "every key decided");

                var clock = new SimClock(1);
                SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                var built = store.GetStorageSystem();
                Assert.IsNotNull(built.PublishTo, "registered as the list's publisher");
                Assert.AreEqual("dest", built.CallerLabel);
                Assert.IsInstanceOf<GeneralLink>(built.GetOutput());
            }
        }
    }
}
