using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>A team that takes several loads per trip: its fields reach the model, and the loads are drawn on one another on
    /// the member, or each on its place of a vehicle that has them (a lift's carriage, an object of the scene).</summary>
    public class TeamRoundsTests : SceneTestFixture
    {
        [Test]
        public void ItsFieldsReachTheModel()
        {
            Test.Make<UnitySimClock>("Clock");
            var store = Test.Make<UnityQueue>("Store");
            var shop = Test.Make<UnitySink>("Shop");
            store.nextElements = new List<SElement> { shop };
            var team = Test.Make<UnityResourceTeam>("Vans");
            team.AddMembers(1);
            store.transportBy.team = team;
            var plain = SceneExtractor.Extract(Test.Root).Config;
            Assert.AreEqual(0, plain.ResourceTeams.Single().Capacity, "one load per trip unless it is said");
            Assert.AreEqual(RoundRule.None, plain.ResourceTeams.Single().Rounds);
            Assert.AreEqual(-1, plain.ResourceTeams.Single().MaxDetour, "nothing is collected on the way");

            team.capacity = 4;
            team.rounds = RoundRule.AnyPickUp;
            team.fillWait = 30;
            team.oneDrop = true;
            team.waitAtEachPickUp = true;
            team.dropOrder = DropOrder.LastLoadedFirst;
            team.maxDetour = 25;
            store.transportBy.loadSize = "item.kilos";
            store.transportBy.notBefore = "item.opens";
            var config = SceneExtractor.Extract(Test.Root).Config;
            var vans = config.ResourceTeams.Single();
            Assert.AreEqual(4, vans.Capacity);
            Assert.AreEqual(RoundRule.AnyPickUp, vans.Rounds);
            Assert.AreEqual(30, vans.FillWait);
            Assert.IsTrue(vans.OneDrop);
            Assert.IsTrue(vans.WaitAtEachPickUp);
            Assert.AreEqual(DropOrder.LastLoadedFirst, vans.DropOrder);
            Assert.AreEqual(25, vans.MaxDetour);
            var use = config.Elements.Single(e => e.Name == "Store").Settings.TransportBy;
            Assert.AreEqual("item.kilos", use.LoadSize);
            Assert.AreEqual("item.opens", use.NotBefore);
        }

        // P -> A (10 m) -> B (20 m) at 1 m/s, a time unit to load and to unload; two loads wait at P
        private static SimulationConfig TwoLoads()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200, Network = new NetworkConfig() };
            c.Network.Nodes.Add(NetworkNodeConfig.Of("P", 0, 0, 0));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("A", 10, 0, 0));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("B", 20, 0, 0));
            c.Network.Tracks.Add(NetworkTrackConfig.Of("P", "A", -1, true, TrackType.TravelPath));
            c.Network.Tracks.Add(NetworkTrackConfig.Of("A", "B", -1, true, TrackType.TravelPath));
            foreach (string place in new[] { "A", "B" })
            {
                var source = new ElementConfig("in" + place, "Source", "in" + place);
                source.Set("mode", "Schedule");
                source.Set("arrivalsTable", new Dictionary<string, List<string>>
                {
                    ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "order" }, ["Q"] = new List<string> { "1" },
                });
                c.Elements.Add(source);
                var rack = new ElementConfig("rack" + place, "Queue", "rack" + place);
                rack.Set("capacity", 10);
                rack.Set("location", "P");
                rack.Set("transportBy.team", "vans");
                c.Elements.Add(rack);
                var shop = new ElementConfig("shop" + place, "Sink", "shop" + place);
                shop.Set("location", place);
                c.Elements.Add(shop);
                c.Connections.Add(new ConnectionConfig("in" + place, "rack" + place, "General"));
                c.Connections.Add(new ConnectionConfig("rack" + place, "shop" + place, "General"));
            }
            var team = new ResourceTeamConfig { Id = "vans", Name = "vans", Travel = TravelKind.Network, Speed = 1, HomeNode = "P", Capacity = 2, Rounds = RoundRule.SamePickUp };
            team.Members.Add(new ResourceMemberConfig { Name = "Van", LoadTime = 1, UnloadTime = 1 });
            c.ResourceTeams.Add(team);
            return c;
        }

        private GameObject Box(string name, float height)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(Test.Root.transform, false);
            box.transform.localScale = new Vector3(0.4f, height, 0.4f);
            return box;
        }

        [Test]
        public void ItsLoadsStandOnOneAnotherAndComeDownAsTheyAreDelivered()
        {
            var clock = new SimClock(1);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(TwoLoads());
            f.StartModel();
            var member = f.Executors[0];
            var van = new GameObject("Van");
            van.transform.SetParent(Test.Root.transform, false);
            var deck = new GameObject("LoadSocket").transform;
            deck.SetParent(van.transform, false);
            deck.localPosition = new Vector3(0f, 0.5f, 0f);
            var view = van.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);

            GameObject low = Box("Low", 0.6f), high = Box("High", 0.3f);
            clock.AdvanceClock(1.75);   // the second one, half-way from the floor to its place
            Assert.AreEqual(1, member.Carried.Count, "the first is aboard");
            member.Carried[0].vItem = low;
            member.CurrentStep.Item.vItem = high;
            view.Animate(1.75, 1);
            Assert.AreEqual(0.5f + 0.6f * 0.5f / 0.7f + 0.15f, high.transform.position.y, 1e-4f, "it goes up");
            Assert.GreaterOrEqual(Vector3.ProjectOnPlane(high.transform.position - low.transform.position, Vector3.up).magnitude, 0.4f, "beside the first");

            clock.AdvanceClock(5);   // both aboard, on the way to A
            Assert.AreEqual(2, member.Carried.Count, "a round of two");
            view.Animate(5, 1);
            Assert.AreEqual(0.5f + 0.3f, low.transform.position.y, 1e-4f, "the first on the deck");
            Assert.AreEqual(0.5f + 0.6f + 0.15f, high.transform.position.y, 1e-4f, "the second on the first");
            Assert.IsTrue(view.DeckPose(high, out Vector3 at, out _));
            Assert.AreEqual(high.transform.position.y, at.y, 1e-4f, "a hand-over takes it from there");

            clock.AdvanceClock(20);   // the first is delivered
            Assert.AreEqual(1, member.Carried.Count);
            Assert.AreSame(high, member.Carried[0].vItem);
            view.Animate(20, 1);
            Assert.AreEqual(0.5f + 0.15f, high.transform.position.y, 1e-4f, "what is left comes down");
        }

        private Transform Child(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        private UnityTransportNode Node(string name, Vector3 at)
        {
            var node = Test.Make<UnityTransportNode>(name);
            node.transform.position = at;
            return node;
        }

        [Test]
        public void ALiftMovesTheCarriageOfItsModelWithEachLoadOnItsPlace()
        {
            // two loads go up together from the spur (0.85 m) to a level at 2.85 m, 1 m/s; loading and unloading take 1 s each
            var team = Test.Make<UnityResourceTeam>("Lift");
            var carriage = Child(Child(team.transform, "Model", new Vector3(5f, 0f, 2f)), "Carriage", new Vector3(0f, 0.95f, 0f));
            Child(carriage, "Place_1", new Vector3(-0.25f, 0f, 0f));
            Child(carriage, "Place_2", new Vector3(0.25f, 0f, 0f));
            team.travel = TeamTravel.Axes;
            team.units = ResourceUnits.Physical;
            team.axisSpeed = new Vector3(0f, 1f, 0f);
            team.capacity = 2;
            team.rounds = RoundRule.SamePickUp;
            team.oneDrop = true;
            team.homeNode = Node("IO", new Vector3(5f, 0.85f, 2f));
            team.members.Add(new ResourceMemberSpec { name = "Carriage 1", loadTime = 1f, unloadTime = 1f, view = carriage });

            var source = Test.Make<UnitySource>("Totes");
            source.mode = SourceMode.Schedule;
            var table = Test.Make<UnityDataTable>("Totes table");
            table.source = DataSourceKind.Inline;
            table.Rows = new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Tote" }, ["Q"] = new List<string> { "2" } };
            source.dataTable = table;
            var tote = Box("Tote", 0.3f);
            source.itemPrefab = tote;
            var spur = Test.Make<UnityQueue>("Spur");
            var level = Test.Make<UnityQueue>("Level");
            source.nextElements.Add(spur);
            spur.nextElements.Add(level);
            spur.location = team.homeNode;
            spur.transportBy.team = team;
            level.location = Node("Up", new Vector3(5f, 2.85f, 2f));

            var clock = new SimClock(1);
            SceneModelBuilder.Build(clock, new List<SElement>(), Test.Root).StartModel();
            team.OnRunStarted();   // the member views, as the clock spawns them in Play
            Assert.IsFalse(carriage.gameObject.activeSelf, "the scene's own gives way to the member's");
            var view = team.MemberViews.Single().GetComponent<UnityVehicleAnimator>();
            var member = view.Executor;
            Transform Drawn(string name) => view.GetComponentsInChildren<Transform>().Single(t => t.name == name);

            clock.AdvanceClock(3);   // both aboard, half the way up
            view.Animate(3, 1);
            Assert.AreEqual(2, member.Carried.Count, "a round of two");
            Assert.Less((Drawn("View").position - new Vector3(5f, 1.95f, 2f)).magnitude, 1e-3f, "it keeps its place relative to the home node");
            for (int k = 0; k < 2; k++)
            {
                Vector3 place = Drawn("Place_" + (k + 1)).position;
                var load = ((GameObject)member.Carried[k].vItem).transform;
                Assert.Less((load.position - place - Vector3.up * 0.15f).magnitude, 1e-3f, $"load {k + 1} stands on its place");
            }

            team.ClearViews();
            Assert.IsTrue(carriage.gameObject.activeSelf, "shown again after the run");
            Assert.AreEqual(0.95f, carriage.localPosition.y, 1e-5f, "never moved");
            Assert.AreEqual(1, team.transform.childCount, "nothing of the run is left");
        }

        [Test]
        public void AnObjectThatHoldsTheTeamIsNotMovedNorHidden()
        {
            var team = Test.Make<UnityResourceTeam>("Lift");
            var lift = new GameObject("Lift model").transform;
            lift.SetParent(Test.Root.transform, false);
            team.transform.SetParent(lift, false);
            team.travel = TeamTravel.Straight;
            team.homeNode = Node("Home", Vector3.zero);
            team.members.Add(new ResourceMemberSpec { name = "Carriage 1", view = lift });
            SceneModelBuilder.Build(new SimClock(1), new List<SElement>(), Test.Root).StartModel();
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("holds the team itself"));
            team.OnRunStarted();
            Assert.IsTrue(team.gameObject.activeInHierarchy, "the team goes on");
            team.ClearViews();
        }

        [Test]
        public void WhereItemsAreTakenFromReachesTheModel()
        {
            var buffer = Test.Make<UnityQueue>("Buffer");
            buffer.location = Node("In end", Vector3.zero);
            Assert.IsNull(SceneExtractor.Extract(Test.Root).Config.Elements.Single().Settings.PickupLocation, "where they are brought");
            buffer.pickupLocation = Node("Out end", Vector3.right);
            Assert.AreEqual(buffer.pickupLocation.NodeId, SceneExtractor.Extract(Test.Root).Config.Elements.Single().Settings.PickupLocation);
            Assert.AreEqual(2, SceneConnections.All().Count(c => c.Owner == buffer && c.Kind == ConnectionKind.Location), "both are shown");
        }
    }
}
