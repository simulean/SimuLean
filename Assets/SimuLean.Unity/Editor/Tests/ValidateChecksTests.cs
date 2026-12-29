using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What <c>simulean_validate</c> and the edit commands say of a scene: each check once where it is true, with the way out, and
    /// nothing where the model is right.
    /// </summary>
    public class ValidateChecksTests : SceneTestFixture
    {
        private const string Root = "ChecksModel";
        protected override string RootName => Root;

        private static JObject J(object answer) => JObject.FromObject(answer);
        private static List<string> Of(object answer, string part) => ((JArray)J(answer)[part] ?? new JArray()).Select(x => (string)x).ToList();
        private static List<string> Warnings(object answer) => Of(answer, "warnings");
        private static object Validate() => SimuLeanCommands.Validate(root: Root);
        private static string All(object answer) => J(answer).ToString();
        private static T Get<T>(string name) where T : Component => GameObject.Find(name).GetComponentInChildren<T>(true);

        private T Make<T>(string name, float x = 0, float z = 0) where T : Component
        {
            var made = Test.Make<T>(name);
            made.transform.position = new Vector3(x, 0f, z);
            return made;
        }

        // Arrivals → Rack → Shop → Out, every one with room between
        private (UnitySource arrivals, UnityQueue rack, UnityQueue shop, UnitySink exit) Line()
        {
            Make<UnitySimClock>("Clock").MaxTime = 500;
            var arrivals = Make<UnitySource>("Arrivals");
            arrivals.mode = SourceMode.InterArrival;
            arrivals.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 50 };
            var rack = Make<UnityQueue>("Rack", 10);
            var shop = Make<UnityQueue>("Shop", 20);
            var exit = Make<UnitySink>("Out", 30);
            rack.capacity = shop.capacity = 100;
            arrivals.nextElements = new List<SElement> { rack };
            rack.nextElements = new List<SElement> { shop };
            shop.nextElements = new List<SElement> { exit };
            return (arrivals, rack, shop, exit);
        }

        private UnityResourceTeam Team(string name, TeamTravel travel, float z = -10)
        {
            var team = Make<UnityResourceTeam>(name, 0, z);
            team.AddMembers(1);
            team.travel = travel;
            return team;
        }

        private UnityTransportNode Node(UnityTransportNetwork network, string name, float x, float z = 0)
        {
            var node = Make<UnityTransportNode>(name, x, z);
            node.transform.SetParent(network.transform, true);
            network.nodes.Add(node);
            return node;
        }

        // Depot and Hospital, 1 km apart on a map drawn at 1:100, their road in an asset
        private (UnityTransportNetwork network, UnityTransportNode depot, UnityTransportNode hospital) Roads()
        {
            var network = Make<UnityTransportNetwork>("Roads");
            var depot = Node(network, "Depot", 0, -5);
            var hospital = Node(network, "Hospital", 10, -5);
            network.roads = ScriptableObject.CreateInstance<NetworkAsset>();
            network.roads.nodes.Add(new NetworkAsset.Node { id = "bend", x = 5, z = -5 });
            network.roads.tracks.Add(new NetworkAsset.Track { from = "Depot", to = "bend", length = 500, bidirectional = true, profile = "road", maxSpeed = 20 });
            network.roads.tracks.Add(new NetworkAsset.Track { from = "bend", to = "Hospital", length = 500, bidirectional = true, profile = "road", maxSpeed = 25 });
            network.roads.profiles.Add(new NetworkAsset.Profile { id = "road", maxSpeed = 14 });
            return (network, depot, hospital);
        }

        private UnityResourceTeam Lorries(UnityTransportNode home, UnityQueue from, UnityQueue to, UnityTransportNode at)
        {
            var lorries = Team("Lorries", TeamTravel.Network);
            lorries.homeNode = home;
            from.transportBy.team = lorries;
            from.location = home;
            to.location = at;
            return lorries;
        }

        // ── travel ──────────────────────────────────────────────────────────

        [Test]
        public void MovingAnElementThatNoTeamServesSaysNothingOfWalks()
        {
            var (_, rack, shop, _) = Line();
            var crew = Team("Crew", TeamTravel.Straight);
            var bench = Make<UnityMultiServer>("Bench", 25);
            shop.nextElements = new List<SElement> { bench };
            bench.nextElements = new List<SElement> { Get<UnitySink>("Out") };
            float z = 5;
            string Moved(string name) => string.Join(" | ", Warnings(SimuLeanCommands.Apply($"[{{\"op\":\"move\",\"object\":\"{name}\",\"x\":0,\"z\":{++z}}}]")).Where(w => w.StartsWith("travel distances changed")));
            Assert.AreEqual("", Moved("Bench"), "nobody works at it nor brings to it");
            bench.processBy.team = crew;
            StringAssert.Contains("'Bench'", Moved("Bench"), "they work at it");
            Assert.AreEqual("", Moved("Shop"), "the one before a bench they work at");
            Assert.AreEqual("", Moved("Out"), "and the one after it");
            bench.processBy.team = null;
            rack.transportBy.team = crew;
            StringAssert.Contains("'Rack'", Moved("Rack"), "they collect there");
            StringAssert.Contains("'Shop'", Moved("Shop"), "they bring to it");
            Assert.AreEqual("", Moved("Bench"));
            rack.transportBy.team = null;
            var stops = Make<UnityDowntime>("Failures");
            stops.targets = new List<SElement> { bench };
            stops.repairBy.team = crew;
            StringAssert.Contains("'Bench'", Moved("Bench"), "they repair it");
        }

        private static string Moved(string name, float z) => string.Join(" | ", Warnings(SimuLeanCommands.Apply($"[{{\"op\":\"move\",\"object\":\"{name}\",\"x\":{(int)GameObject.Find(name).transform.position.x},\"z\":{z}}}]"))
            .Where(w => w.StartsWith("travel distances changed") || w.StartsWith("travel distances may change")));

        [Test]
        public void MovingAPlaceThatItemsWalkToOrFromOnAGridIsTold()
        {
            var (_, rack, shop, _) = Line();
            Team("Crew", TeamTravel.Straight);
            rack.walkBy.speed = 1f;
            rack.walkBy.route = WalkRoute.Matrix;
            Assert.AreEqual("", Moved("Shop", 1), "a matrix says its own distances");
            rack.walkBy.route = WalkRoute.Grid;
            StringAssert.Contains("'Shop'", Moved("Shop", 2), "they walk to it");
            StringAssert.Contains("the items that walk from 'Rack'", Moved("Rack", 3), "they walk from it");
            Assert.AreEqual("", Moved("Out", 4), "they do not walk on from the shop");
            Assert.AreEqual("", Moved("Arrivals", 5));
            var station = Make<UnityAssemblyStation>("Fit", 25, 20);
            rack.nextElements = new List<SElement>();
            station.materialSources = new List<SElement> { rack };
            StringAssert.Contains("'Fit'", Moved("Fit", 21), "the one that takes from it");
            rack.transportBy.team = Team("Porters", TeamTravel.Abstract);
            Assert.AreEqual("", Moved("Fit", 22), "a team without distances carries them instead");
        }

        [Test]
        public void ACrewGoesToWhereTheTeamItRepairsWorks()
        {
            var (_, rack, _, _) = Line();
            var lorries = Team("Lorries", TeamTravel.Network);
            rack.transportBy.team = lorries;
            var stops = Make<UnityDowntime>("Breakdowns");
            stops.teamTargets = new List<UnityResourceTeam> { lorries };
            Assert.AreEqual("", Moved("Rack", 1), "they are repaired by nobody");
            stops.repairBy.team = Team("Crew", TeamTravel.Straight);
            StringAssert.Contains("'Rack'", Moved("Rack", 2));
            StringAssert.Contains("'Shop'", Moved("Shop", 3));
            Assert.AreEqual("", Moved("Out", 4));
            stops.kind = UnityDowntime.DowntimeKind.Shift;
            Assert.AreEqual("", Moved("Rack", 5), "nobody repairs a shift");
        }

        [Test]
        public void ATeamNamedWithAnElementWithoutWorkAtItSendsNobodyThere()
        {
            var (_, rack, shop, exit) = Line();
            var crew = Team("Crew", TeamTravel.Straight);
            var study = Make<Experimenter>("Study");
            study.Metrics.Add(new MetricSpec { name = "a", element = exit });
            study.Metrics.Add(new MetricSpec { name = "b", scope = MetricScope.Team, team = crew });
            Assert.AreEqual("", Moved("Out", 1), "a study measures both");
            var rule = Make<UnityReaction>("Rule");
            rule.sources = new List<SElement> { exit };
            rule.actions.Add(new UnityReaction.ActionSpec { team = crew });
            Assert.AreEqual("", Moved("Out", 2), "a rule at one acts on the other");
            var fit = Make<UnityAssemblyStation>("Fit", 25, 20);
            fit.materialSources = new List<SElement> { shop };
            fit.nextElements = new List<SElement> { exit };
            fit.tasks.Add(new AssemblyTaskConfig { id = "weld", requirements = new List<ResourceRequirementSpec> { new ResourceRequirementSpec { team = crew } } });
            StringAssert.Contains("'Fit'", Moved("Fit", 21), "they do a task there");
            Assert.AreEqual("", Moved("Shop", 3), "the one that gives it its parts");
            Assert.AreEqual("", Moved("Out", 4), "the one after it");
            var line = Make<UnityPacedLine>("Belt", 60, 40);
            line.stations.Add(new LineStationDef { name = "Doors", feeders = new List<SElement> { rack }, operators = crew });
            Assert.AreEqual("", Moved("Belt", 41), "no work at that station");
            line.stations[0].hasWork = true;
            StringAssert.Contains("'Belt'", Moved("Belt", 42));
            Assert.AreEqual("", Moved("Rack", 5), "what feeds the line");
            var list = Make<UnitySimList>("Jobs");
            shop.sendTo = SElement.SendMode.List;
            shop.pushToList = list;
            Assert.AreEqual("", Moved("Shop", 6), "items of a list that nobody carries");
            var press = Make<UnityQueue>("Press", 25, 60);
            press.receiveFrom = SElement.ReceiveMode.List;
            press.pullFromList = list;
            shop.transportBy.team = crew;
            StringAssert.Contains("'Press'", Moved("Press", 61), "they bring to it what it takes from the list");
        }

        [Test]
        public void MovingAPlaceOfAnElementWhereATeamMayGoIsTold()
        {
            var (_, rack, _, _) = Line();
            var crew = Team("Crew", TeamTravel.Straight);
            var network = Make<UnityTransportNetwork>("Floor");
            var charger = Node(network, "Plug", 5, -5);
            var slot = Node(network, "Slot", 7, -5);
            var belt = Make<UnityLengthLimitedQueue>("Belt", 25);
            belt.slotNodes = new List<UnityTransportNode> { slot };
            rack.nextElements = new List<SElement> { belt };
            Assert.AreEqual("", Moved("Plug", -6));
            Assert.AreEqual("", Moved("Slot", -6), "nobody goes to the belt");
            crew.energy.chargers = new List<UnityTransportNode> { charger };
            StringAssert.StartsWith("travel distances may change: 'Plug'", Moved("Plug", -7));
            rack.transportBy.team = crew;
            StringAssert.StartsWith("travel distances may change: 'Slot'", Moved("Slot", -7));
        }

        [Test]
        public void EverySettingOfAnElementThatNamesATeamIsReadForWhereItGoes()
        {
            var unknown = UnityEditor.TypeCache.GetTypesDerivedFrom<SElement>().Where(t => !t.IsAbstract)
                .SelectMany(t => TravelEffects.TeamSettings(t).Select(f => (t, f))).Where(x => !TravelEffects.Knows(x.t, x.f)).Select(x => $"{x.t.Name}.{x.f}").ToList();
            CollectionAssert.IsEmpty(unknown);
        }

        // ── looks ───────────────────────────────────────────────────────────

        [Test]
        public void AnEmptyCarrierWithoutASizeIsMeasuredOnlyWhereItGoesItself()
        {
            var carriers = Make<UnitySource>("Carriers");
            var nothing = new GameObject("Nothing");
            nothing.transform.SetParent(Test.Root.transform, false);
            carriers.itemPrefab = nothing;
            var opener = Make<UnityLineSideUnpacker>("Opener", 5);
            var pieces = Make<UnityLengthLimitedQueue>("Piece Belt", 10);
            var empties = Make<UnityLengthLimitedQueue>("Empties Belt", 10, 5);
            pieces.laneLengths = new List<float> { 5 }; empties.laneLengths = new List<float> { 5 };
            carriers.nextElements = new List<SElement> { opener };
            opener.nextElements = new List<SElement> { pieces };
            opener.emptiesDestination = Make<UnitySink>("Away", 10, 10);
            string Told() => string.Join(" | ", ItemLookCheck.Warnings(Test.Root));
            Assert.AreEqual("", Told(), "only its pieces go by the belt");
            opener.emptiesDestination = empties;
            StringAssert.Contains("'Empties Belt' counts each as", Told());
            opener.emptiesDestination = null;
            StringAssert.Contains("'Piece Belt' counts each as", Told(), "after its pieces, by the same way");

            // packed as a part, it comes out where its carrier is opened
            opener.emptiesDestination = Get<UnitySink>("Away");
            var pallets = Make<UnitySource>("Pallets");
            var joiner = Make<UnityCombiner>("Joiner", 2);
            joiner.visualMode = UnityCombiner.VisualMode.Attach;
            pallets.nextElements = new List<SElement> { joiner };
            carriers.nextElements = new List<SElement> { joiner };
            joiner.inputOrder = new List<SElement> { pallets, carriers };
            joiner.nextElements = new List<SElement> { opener };
            StringAssert.Contains("'Piece Belt' counts each as", Told());
        }

        [Test]
        public void PartsDestroyedInACombinerAreToldOnlyWhereItsOwnProductIsOpened()
        {
            var joiner = Make<UnityCombiner>("Joiner");
            joiner.visualMode = UnityCombiner.VisualMode.MainOnly;
            var split = Make<UnitySeparator>("Slicer", 5);
            split.mode = SeparatorMode.Split;
            joiner.nextElements = new List<SElement> { split };
            string Told() => string.Join(" | ", ItemLookCheck.Warnings(Test.Root));
            Assert.AreEqual("", Told(), "it takes nothing out: it makes copies");
            split.mode = SeparatorMode.Unpack;
            StringAssert.Contains("'Slicer' takes them out again", Told());
        }

        // ── lists of edits ──────────────────────────────────────────────────

        [Test]
        public void ANameThatIsBackAtTheEndOfTheListIsNotOneThatRefersToNothing()
        {
            var (_, rack, shop, _) = Line();
            rack.exitLabels = new List<string> { "a = content('Shop')" };
            string Told(string ops) => string.Join(" | ", Warnings(SimuLeanCommands.Apply(ops)).Where(w => w.Contains("still names")));
            string again = "{\"op\":\"remove\",\"object\":\"Shop\"},{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"UnityQueue\",\"name\":\"Shop\",\"x\":20}";
            Assert.AreEqual("", Told($"[{again}]"), "another one of that name stands there");
            Assert.AreEqual("", Told("[{\"op\":\"remove\",\"object\":\"Shop\"},{\"op\":\"set\",\"object\":\"Rack\",\"key\":\"exitLabels\",\"value\":[\"a = 1\"]}]"), "the text no longer says it");
            Get<UnityQueue>("Rack").exitLabels = new List<string> { "a = content('Out')" };
            StringAssert.Contains("Rack.exitLabels[0] still names 'Out' in a text", Told("[{\"op\":\"remove\",\"object\":\"Out\"}]"));
        }

        // ── one line per cause ──────────────────────────────────────────────

        [Test]
        public void ElementsOnOneAnotherAreToldTogetherAndOthersPairByPair()
        {
            void Box(string name, float x, float z)
            {
                var body = Make<UnitySink>(name, x, z).gameObject;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(body.transform, false);
                cube.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            }
            for (int i = 1; i <= 6; i++) Box("Port " + i, 100, 100);   // fifteen pairs in one place
            Box("Left", 200, 100); Box("Right", 200.6f, 100);
            var told = Of(Validate(), "info").Where(t => t.Contains("overlap") || t.Contains("one place")).ToList();
            Assert.AreEqual(2, told.Count, string.Join("\n", told));
            string pile = told.Single(t => t.Contains("'Port 1'"));
            StringAssert.Contains("6 ", pile);
            StringAssert.Contains("x 100, z 100", pile);
            StringAssert.Contains("'Left'", told.Single(t => t != pile));
            Assert.AreEqual(1, told.Count(t => t.Contains("simulean_model section=layout")), "the advice once: " + string.Join("\n", told));
            // the answer gives what matters first
            var parts = J(Validate()).Properties().Select(p => p.Name).ToList();
            Assert.Less(parts.IndexOf("warnings"), parts.IndexOf("info"));
        }

        [Test]
        public void MembersOfTwoTeamsOnTheSamePlacesAreOneLine()
        {
            var one = Team("Cutters", TeamTravel.Abstract, 50); var two = Team("Welders", TeamTravel.Abstract, 50);
            foreach (var t in new[] { one, two })
            {
                t.AddMembers(2);
                t.memberPrefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                t.memberPrefab.transform.SetParent(Test.Root.transform);
                t.memberPrefab.transform.position = new Vector3(0, 0, -100);
            }
            TeamMemberPreviews.EnsureAll();
            var told = Of(Validate(), "info").Where(t => t.Contains("'Cutters'") && t.Contains("'Welders'")).ToList();
            Assert.AreEqual(1, told.Count, string.Join("\n", told));
            StringAssert.Contains("3", told[0]);
        }

        // ── the network ─────────────────────────────────────────────────────

        [Test]
        public void ALimitTypedForAClassWhoseTracksHaveTheirOwnIsTold()
        {
            var (_, rack, shop, _) = Line();
            var (network, depot, hospital) = Roads();
            Lorries(depot, rack, shop, hospital);
            List<string> Told() => Warnings(Validate()).Where(w => w.Contains("'road'")).ToList();
            CollectionAssert.IsEmpty(Told(), "the map's own class: its roads have limits, as they do");
            var typed = new UnityTransportNetwork.ProfileDefinition { id = "road", maxSpeed = 10 };
            network.profiles.Add(typed);
            Assert.AreEqual(1, Told().Count, All(Validate()));
            StringAssert.Contains("every track of the class 'road' (2) has a limit of its own", Told()[0]);
            StringAssert.Contains("speedFactor", Told()[0]);
            typed.maxSpeed = 0; typed.speedFactor = 0.8f;
            CollectionAssert.IsEmpty(Told(), "the factor multiplies theirs");
            typed.speedFactor = 80;
            StringAssert.Contains("limits of 72 to 90 km/h become 5760 to 7200", string.Join(" | ", Told()));
            typed.speedFactor = 1; typed.maxSpeed = 10;
            void Limit(int track, double own) { var t = network.roads.tracks[track]; t.maxSpeed = own; network.roads.tracks[track] = t; }
            Limit(0, 0);
            StringAssert.Contains("1 of the 2 tracks of the class 'road'", string.Join(" | ", Told()));
            Limit(1, 0);
            CollectionAssert.IsEmpty(Told(), "the class's limit is theirs");
            network.edges.Add(new UnityTransportNetwork.EdgeDefinition { nodeA = depot, nodeB = hospital, profile = "road", maxSpeed = 5 });
            CollectionAssert.IsEmpty(Told(), "a track drawn by hand is an exception to it");
        }

        [Test]
        public void VehiclesOneByOneOnTheRoadsOfAMapAreTold()
        {
            var (_, rack, shop, _) = Line();
            var (network, depot, hospital) = Roads();
            var lorries = Lorries(depot, rack, shop, hospital);
            lorries.AddMembers(1);
            lorries.members[1].homeNode = hospital;
            lorries.traffic = true;
            List<string> Told() => Warnings(Validate()).Where(w => w.Contains("segmentCapacity")).ToList();
            Assert.AreEqual(1, Told().Count, All(Validate()));
            StringAssert.Contains("'Lorries'", Told()[0]);
            network.segmentCapacity = 2;
            CollectionAssert.IsEmpty(Told());
            network.segmentCapacity = 1; lorries.traffic = false;
            CollectionAssert.IsEmpty(Told());
        }

        [Test]
        public void ARenamedPlaceOfTheRoadsSaysHowToKeepThem()
        {
            var (_, rack, shop, _) = Line();
            var (_, depot, hospital) = Roads();
            Lorries(depot, rack, shop, hospital);
            string Told(string ops) => string.Join(" | ", Warnings(SimuLeanCommands.Apply(ops)).Where(w => w.Contains("nodeId")));
            Assert.AreEqual("", Told("[{\"op\":\"rename\",\"object\":\"Hospital\",\"newName\":\"Clinic\"},{\"op\":\"set\",\"object\":\"Clinic\",\"key\":\"nodeId\",\"value\":\"Hospital\"}]"), "it kept them");
            Assert.IsTrue((bool)J(Validate())["ok"], All(Validate()));
            Assert.AreEqual("", Told("[{\"op\":\"rename\",\"object\":\"Clinic\",\"newName\":\"Ward\"}]"), "the roads go by its id");
            hospital.nodeId = "";
            hospital.name = "Hospital";
            string told = Told("[{\"op\":\"rename\",\"object\":\"Hospital\",\"newName\":\"Clinic\"}]");
            StringAssert.Contains("nodeId", told);
            StringAssert.Contains("'Hospital'", told);
            Assert.AreEqual("", hospital.nodeId, "it is said, not done");
            // and what validate says of it: the place, who needs it, the way out
            Assert.IsTrue((bool)J(Validate())["ok"], "the run stops only if a load goes there");
            var needed = Warnings(Validate()).Where(w => w.StartsWith("Team 'Lorries'")).ToList();
            Assert.AreEqual(1, needed.Count, All(Validate()));
            StringAssert.Contains("'Clinic'", needed[0]);
            StringAssert.Contains("'Shop'", needed[0]);
            StringAssert.Contains("nodeId", needed[0]);
            StringAssert.Contains("nodeId", string.Join(" | ", Warnings(Validate()).Where(w => w.Contains("not in the scene"))));
            Assert.AreEqual("", Told("[{\"op\":\"rename\",\"object\":\"Shop\",\"newName\":\"Store\"}]"), "an element is no place");
        }

        // ── places ──────────────────────────────────────────────────────────

        [Test]
        public void AMoveOfACraneFromOrToAnElementWithoutALocationIsTold()
        {
            var (_, rack, shop, _) = Line();
            var network = Make<UnityTransportNetwork>("Floor");
            var a = Node(network, "A", 10, 5); var b = Node(network, "B", 20, 5);
            var crane = Team("Crane", TeamTravel.Axes);
            crane.homeNode = a;
            rack.transportBy.team = crane;
            rack.location = a;
            var errors = Of(Validate(), "errors");
            CollectionAssert.IsEmpty(errors, "an item may never come to that");
            var told = Warnings(Validate()).Where(w => w.Contains("'Shop'")).ToList();
            Assert.AreEqual(1, told.Count, All(Validate()));
            StringAssert.Contains("location", told[0]);
            StringAssert.Contains("the run stops there", told[0]);
            shop.location = b;
            Assert.IsTrue((bool)J(Validate())["ok"], All(Validate()));
            // a team that goes to where the elements stand needs none
            rack.location = shop.location = null;
            crane.travel = TeamTravel.Straight;
            Assert.IsTrue((bool)J(Validate())["ok"], All(Validate()));
        }

        [Test]
        public void APinOfTheHudThatNamesNothingIsToldByTheCheck()
        {
            Line();
            var hud = Get<UnitySimClock>("Clock").gameObject.AddComponent<SimHud>();
            List<string> Told() => Warnings(Validate()).Where(w => w.Contains("HUD")).ToList();
            CollectionAssert.IsEmpty(Told());
            hud.profile.pinnedElements.Add("Shop");
            hud.profile.pinnedKpis.Add("Out.input");
            CollectionAssert.IsEmpty(Told(), "what the model has");
            hud.profile.pinnedElements.Add("Shopp");
            hud.profile.pinnedKpis.Add("Outt.input");
            Assert.AreEqual(2, Told().Count, All(Validate()));
            StringAssert.Contains("'Shopp'", string.Join(" | ", Told()));
            StringAssert.Contains("Outt", string.Join(" | ", Told()));
            StringAssert.Contains("pins= replaces them all", Told()[0]);
            StringAssert.Contains("element:<name>", Told()[0]);
        }

        [Test]
        public void APinWithANameThatTwoElementsHaveIsToldAndTheOthersToo()
        {
            var (_, _, shop, _) = Line();
            Make<UnitySimList>("Orders");
            var hud = Get<UnitySimClock>("Clock").gameObject.AddComponent<SimHud>();
            hud.profile.pinnedElements.AddRange(new[] { "Rack", "Orders" });
            List<string> Told() => Warnings(Validate()).Where(w => w.Contains("HUD")).ToList();
            CollectionAssert.IsEmpty(Told(), "an element and a list, which the queues' panel shows too");
            shop.name = "Rack";
            hud.profile.pinnedElements.Add("Nowhere");
            Assert.AreEqual(2, Told().Count, All(Validate()));
            StringAssert.Contains("'Rack'", Told()[0]);
            StringAssert.Contains("2 elements", Told()[0]);
            StringAssert.Contains("'Nowhere'", Told()[1]);
        }

        [Test]
        public void MoreAtOnceThanTheModelHasPlacesForIsANote()
        {
            var (_, _, shop, exit) = Line();
            var desk = Make<UnityMultiServer>("Desk", 25);
            shop.nextElements = new List<SElement> { desk };
            desk.nextElements = new List<SElement> { exit };
            desk.capacity = 3;
            List<string> Told() => Of(Validate(), "info").Where(w => w.Contains("at once")).ToList();
            CollectionAssert.IsEmpty(Told(), "a model without places lays its items out itself");
            var place = new GameObject(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0));
            place.transform.SetParent(desk.transform, false);
            Assert.AreEqual(1, Told().Count, All(Validate()));
            StringAssert.Contains("'Desk'", Told()[0]);
            StringAssert.Contains("simulean_repeat", Told()[0]);
            desk.capacity = 1;
            CollectionAssert.IsEmpty(Told());
        }

        [Test]
        public void AMemberAtTheStationItsTeamServesDoesNotOverlapIt()
        {
            var desk = Make<UnityMultiServer>("Desk", 0, 50);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(desk.transform, false);
            var clerks = Team("Clerks", TeamTravel.Abstract, 50);
            clerks.memberPrefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clerks.memberPrefab.transform.SetParent(Test.Root.transform);
            clerks.memberPrefab.transform.position = new Vector3(0, 0, -100);
            TeamMemberPreviews.EnsureAll();
            List<string> Told() => ModelLayout.Overlaps(Test.Root).Where(o => o.Contains("'Desk'") && o.Contains("'Clerks'")).ToList();
            Assert.AreEqual(1, Told().Count, "a team that has nothing to do with it");
            desk.processBy.team = clerks;
            CollectionAssert.IsEmpty(Told());
            desk.processBy.team = null;
            desk.transportBy.team = clerks;
            Assert.AreEqual(1, Told().Count, "who carries from it goes to it, not into it");
        }

        // ── the logic and the teams ─────────────────────────────────────────

        [Test]
        public void AConditionOnThePartsOfASorterNamesWhatTheModelHas()
        {
            var (_, rack, shop, exit) = Line();
            var sorter = Make<UnityCrossBeltSorter>("Ring", 30, 30);
            shop.nextElements = new List<SElement> { sorter };
            sorter.nextElements = new List<SElement> { exit };
            string part = sorter.PartNames().First();
            void Reads(string name) => rack.inputStrategy = new InputStrategyConfig { strategyType = InputStrategyType.Condition, condition = $"content('{name}') < 3" };
            string Told() => string.Join(" | ", Of(Validate(), "info").Concat(Warnings(Validate())).Where(t => t.Contains("'Rack'") && t.Contains("Ring")));
            Reads(part);
            Assert.AreEqual("", Told());
            Reads(part + "9x");
            StringAssert.Contains(part + "9x", All(Validate()));
        }

        [Test]
        public void StationsWithOneWayOutThatKeepsTheirMembersAreOneLine()
        {
            var (_, _, shop, exit) = Line();
            var back = Make<UnityQueue>("Return", 40);
            var lost = Make<UnitySink>("Lost", 40, 20);
            var gate = Make<UnityQueue>("Gate", 35, 20);   // a sink right after the station would free the members at once
            back.nextElements = new List<SElement> { exit };
            gate.nextElements = new List<SElement> { lost };
            var crew = Team("Crew", TeamTravel.Abstract);
            shop.nextElements = new List<SElement>();
            for (int i = 1; i <= 4; i++)
            {
                var desk = Make<UnityMultiServer>("Desk " + i, 25, 10 * i);
                shop.nextElements.Add(desk);
                desk.nextElements = new List<SElement> { back, gate };
                desk.processBy.team = crew;
                desk.processBy.release = ProcessRelease.AtElement;
                desk.processBy.releaseAt = back;
            }
            List<string> Told() => Warnings(Validate()).Where(w => w.Contains("release")).ToList();
            Assert.AreEqual(1, Told().Count, string.Join("\n", Told()));
            StringAssert.StartsWith("4 stations ('Desk 1'", Told()[0]);
            StringAssert.Contains("'Return'", Told()[0]);
            foreach (var desk in shop.nextElements) desk.nextElements = new List<SElement> { back };
            CollectionAssert.IsEmpty(Told(), "every way passes it");
        }

        // ── a planner's times ───────────────────────────────────────────────

        [Test]
        public void ALatencyLongerThanTheWaitIsNamedByTheRunOfTheScene()
        {
            var (arrivals, _, shop, exit) = Line();
            arrivals.interArrivalDistribution.constantValue = 5;
            var press = Make<UnityMultiServer>("Press", 25);
            press.capacity = 3;
            press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 4 };
            shop.nextElements = new List<SElement> { press };
            press.nextElements = new List<SElement> { exit };
            var crew = Team("Crew", TeamTravel.Abstract);
            crew.assignment = AssignmentMode.Batch;
            crew.batchPeriod = 1;
            crew.planner = nameof(SimuLean.Planning.OptimalAssignment);
            crew.longestWait = 30;
            crew.planLatency = 30;
            press.processBy.team = crew;
            string Told() => string.Join(" | ", Warnings(SimuLeanCommands.RunHeadless(horizon: 500, metrics: "out=Out.input", root: Root)).Where(w => w.Contains("by the team itself")));
            StringAssert.Contains("planLatency", Told());
            crew.planLatency = 0;
            StringAssert.DoesNotContain("planLatency", Told());
        }
    }
}
