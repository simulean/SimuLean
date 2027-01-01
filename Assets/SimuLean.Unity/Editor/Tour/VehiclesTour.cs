using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>Pallets that vehicles carry over tracks drawn by the person, and an experiment with the size of the fleet.</summary>
    internal static class VehiclesTour
    {
        private const string Title = "Vehicles and Network";
        private const string Dock = "Dock", Crossing = "Crossing", North = "North", South = "South";
        private static readonly (string from, string to)[] Tracks = { (Dock, Crossing), (Crossing, North), (Crossing, South) };

        internal static readonly Tour Tour = new Tour
        {
            Id = "Vehicles",
            Title = Title,
            Learn = "Draw the tracks of a small warehouse, put vehicles on them, and find out how many it needs.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Vehicles_and_Network",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "A vehicle takes pallets from the dock to two stores, along the tracks of a network. Press Play to watch it fall behind; in the Experiments tab, Run All compares one, two and three vehicles.",
            EndTitle = "Enough, and no more",
            EndText = "One vehicle cannot keep up and the pallets pile up at the dock. With the second one a pallet waits about half a minute, and the third takes only some seconds off that: an experiment tells it before anybody buys one.\n\n" +
                      "Tracks can also be one-way, have a speed limit or let one vehicle through at a time (Traffic, in the team).",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 9)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            var goods = LaySource("Lorries", -16, 0, 30);
            var waiting = Lay<UnityQueue>("Queue", "Pallets", -12, 0);
            UnitySink north = Lay<UnitySink>("Sink", "Store North", 12, 6), south = Lay<UnitySink>("Sink", "Store South", 12, -6);
            waiting.outputStrategy.strategyType = OutputStrategyType.RoundRobin;
            Chain(goods, waiting, north);
            Join(waiting, south);

            var network = LayNetwork("Tracks");
            waiting.location = LayNode(network, Dock, -9, 0);
            LayNode(network, Crossing, 2, 0);
            north.location = LayNode(network, North, 9, 6);
            south.location = LayNode(network, South, 9, -6);
            RunFor(3600);
        }

        private static UnityQueue Waiting => The<UnityQueue>("Pallets");
        private static UnityTransportNetwork Network => The<UnityTransportNetwork>();
        private static UnityTransportNode Place(string name) => The<UnityTransportNode>(name);
        private static UnityResourceTeam Fleet => The<UnityResourceTeam>();
        private static bool AtHome => Fleet != null && Fleet.homeNode != null && Fleet.homeNode == Place(Dock);
        private static bool Carries => Fleet != null && Waiting != null && Waiting.transportBy.team == Fleet;
        private static bool OnNetwork => Fleet != null && Fleet.travel == TeamTravel.Network;
        private static bool OnTracks => Fleet != null && Fleet.network != null && Fleet.network == Network;
        private static bool Drawn((string from, string to) track) => Joined(Place(track.from), Place(track.to), ConnectionKind.NetworkEdge) || Joined(Place(track.to), Place(track.from), ConnectionKind.NetworkEdge);

        private static TourStudy study;   // made when the steps ask for it, which is before the fields below the tutorial have their value
        private static TourStudy Study => study ??= new TourStudy
        {
            Ready = () => Fleet != null && Waiting != null,
            Parameter = "the fleet's Members",
            IsParameter = p => p.target == ParameterTarget.Team && p.team != null && p.key == ModelParameterCatalog.TeamMembers,
            NewParameter = () => new ParameterSpec { name = "vehicles", target = ParameterTarget.Team, team = Fleet, key = ModelParameterCatalog.TeamMembers },
            Scenarios = new[] { ("One vehicle", "1", "1 member"), ("Two vehicles", "2", "2 members"), ("Three vehicles", "3", "3 members") },
            Metrics = new (string, System.Func<MetricSpec, bool>, System.Func<MetricSpec>)[]
            {
                ("Pallets, stay_avg (the average wait)", m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg,
                 () => new MetricSpec { name = "wait", scope = MetricScope.Element, element = Waiting, statistic = ResultMetrics.StayAvg }),
            },
        };

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "Draw the tracks",
                Text = "The round points are places of a network: the dock, a crossing and one in front of each store. Press Connect in the bar of the scene (Shift+C) and drag from point to point: these are the ways of the vehicles.",
                Parts = () => Tracks.Select(t => ($"{t.from} → {t.to}", Drawn(t))).Append(ConnectLeft(Tracks.All(Drawn))).ToArray(),
                Marks = () => ConnectMark(Tracks.All(Drawn)),
                Help = () => { foreach (var t in Tracks) if (!Drawn(t)) Join(Place(t.from), Place(t.to), ConnectionKind.NetworkEdge); LeaveConnect(); },
            },
            new Tour.Step
            {
                Name = "A team of vehicles",
                Text = "Vehicles are a team, as people are. In the Library (Build), under Resources, drag AGV Fleet into the scene, near the dock. It has one vehicle for now.",
                Enter = () => SimuLeanWindow.ShowEntry("AGV Fleet"),
                Parts = () => new[] { ("An AGV Fleet", Fleet != null) },
                Marks = () => InPage("Library", "AGV Fleet"),
                Help = () => { if (Fleet == null) SimuLeanWindow.PlaceFromLibrary("AGV Fleet", new Vector3(-9, 0, -4)); },
            },
            new Tour.Step
            {
                Name = "They keep to the tracks",
                Text = "It would drive straight across everything. In its Inspector, under Travel, set Travel to Network and drag Tracks, in the group Transport of the Hierarchy, to Network.",
                Enter = () => Unfold(Fleet),
                Parts = () => new[] { ("Travel: Network", OnNetwork), ("Network: Tracks", OnTracks) },
                Marks = () => Left(("Team.Travel", false), ("Travel", OnNetwork), ("Network", OnTracks)),
                Pick = () => new Component[] { Fleet, OnTracks ? null : Network },
                Help = () => Edit(Fleet, t => { t.travel = TeamTravel.Network; t.network = Network; }),
            },
            new Tour.Step
            {
                Name = "They carry the pallets",
                Text = "Two lines with Connect. From the fleet to the Dock point: its home, where it starts. From the Pallets to the fleet, for its transport: the pallets do not go by themselves any more.",
                Parts = () => new[] { ("Fleet → Dock, its home node", AtHome), ("Pallets → Fleet, for the transport", Carries), ConnectLeft(AtHome && Carries) },
                Marks = () => ConnectMark(AtHome && Carries),
                Help = () => { Join(Fleet, Place(Dock), ConnectionKind.HomeNode); Join(Waiting, Fleet, ConnectionKind.TransportTeam); LeaveConnect(); },
            },
            Save("Ctrl+S saves the model with its network."),
            Watch("Watch one vehicle", "Press Play ▶, at the top of Unity. The vehicle takes a pallet to one store, then one to the other. What does it carry on its way back to the dock? The bar at the top sets the speed.", 120,
                  "Nothing: half of its way is empty, and more pallets arrive meanwhile."),
            Study.Step("How many vehicles?", "In the Experiments tab press Create Experimenter, and fill these in from its tabs: Parameters, Scenarios and Metrics."),
            Experiment("The answer", "Press Run All in the Experiments window, then open the Results tab. How long does a pallet wait with one, two and three vehicles? Is the third worth its price?", Study.Make, () => Study.Compare(0, SimuLeanGUI.TimeUnit)),
        };
    }
}
