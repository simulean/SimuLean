using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Gis;
using SimuLean.Gis.Editor;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>The roads of a small invented island, read from a map file, and lorries that take the shortest way or the fastest.</summary>
    internal static class RoadsTour
    {
        private const string Title = "Roads from a Map", Depot = "Depot";
        private const string Maps = "Assets/SimuLean.Unity/Editor/Tour/Maps", Map = "Island.geojson";
        private static readonly string[] Shops = { "East Shop", "South Shop", "Town Shop" };

        internal static readonly Tour Tour = new Tour
        {
            Id = "Roads",
            Title = Title,
            Learn = "Bring in the roads of a map, send lorries over them, and compare the shortest way with the fastest.",
            Level = Tour.Difficulty.Advanced,
            Minutes = 10,
            Pack = SimuLeanPacks.Roads,
            Model = "Roads_from_a_Map",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Lorries take orders from a depot to three shops, on the roads of an invented island read from a map file. In the Experiments tab, Run All compares the shortest way with the fastest.",
            Clean = () => RoadImportWindow.StartIn = null,
            EndTitle = "The shortest way is not the fastest",
            EndText = "Through the town there are fewer kilometres, at 30 an hour. Round it the lorries drive more and come back sooner, so the orders wait less. Which is better depends on what a kilometre costs you and what a late order does.\n\n" +
                      "With a file of your own region it is the same: the guide Road Networks, in Assets/Docs, says how to get one.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 12)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            if (The<UnitySimClock>() is UnitySimClock clock) clock.TimeUnitSeconds = 60;
            RunFor(8 * 60);
            var orders = LaySource("Orders", -34, -7, 10);
            var stock = Lay<UnityQueue>("Queue", "Stock", -28, -7);
            stock.outputStrategy.strategyType = OutputStrategyType.RoundRobin;
            Chain(orders, stock);
            foreach (var (shop, x, z) in new[] { (Shops[0], 31, 8), (Shops[1], 26, -17), (Shops[2], 1, -15) }) Join(stock, Lay<UnitySink>("Sink", shop, x, z));
        }

        private static UnityQueue Stock => The<UnityQueue>("Stock");
        private static UnityTransportNetwork Roads => UnityCompat.FindAll<UnityTransportNetwork>().FirstOrDefault(n => n.roads != null);
        private static UnityTransportNode Place(string name) => UnityCompat.FindAll<UnityTransportNode>().FirstOrDefault(n => n.NodeId == name);
        private static UnityResourceTeam Lorries => The<UnityResourceTeam>();
        private static bool At(SElement element, string place) => element != null && element.location != null && element.location == Place(place);

        private static bool AtHome => Lorries != null && Lorries.homeNode != null && Lorries.homeNode == Place(Depot);
        private static bool Carry => Lorries != null && Stock != null && Stock.transportBy.team == Lorries;

        private static void Import()
        {
            var files = new[] { Path.GetFullPath(Maps + "/" + Map) };
            var answers = new RoadAnswers();
            var survey = RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume();
            RoadImporter.Import(null, files, survey, RoadImporter.AssetPathFor(files[0], SceneManager.GetActiveScene().path));
        }

        private static TourStudy study;   // made when the steps ask for it, which is before the fields below the tutorial have their value
        private static TourStudy Study => study ??= new TourStudy
        {
            Ready = () => Lorries != null && Stock != null,
            Parameter = "the lorries' Route By",
            IsParameter = p => p.target == ParameterTarget.Team && p.team != null && p.key == "routeBy",
            NewParameter = () => new ParameterSpec { name = "way", target = ParameterTarget.Team, team = Lorries, key = "routeBy" },
            Scenarios = new[] { ("The shortest way", RouteCriterion.Distance.ToString(), "Distance"), ("The fastest way", RouteCriterion.Time.ToString(), "Time") },
            Metrics = new (string, System.Func<MetricSpec, bool>, System.Func<MetricSpec>)[]
            {
                ("Stock, stay_avg (the average wait)", m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg,
                 () => new MetricSpec { name = "wait", scope = MetricScope.Element, element = Stock, statistic = ResultMetrics.StayAvg }),
                ("the lorries, distance", m => m.scope == MetricScope.Team && m.team != null && m.statistic == ResultMetrics.Distance,
                 () => new MetricSpec { name = "metres", scope = MetricScope.Team, team = Lorries, statistic = ResultMetrics.Distance }),
            },
        };

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "The roads of an island",
                Text = "In the Library (Build), press From a file ▸ Roads from a Map…. In the window that opens, Add a File: Island.geojson, an invented map. Then press Import: every road comes with its length and its speed limit.",
                Enter = () => { SimuLeanWindow.ShowElements(); RoadImportWindow.StartIn = Path.GetFullPath(Maps); },
                Parts = () => new[] { ("The roads, in the scene", Roads != null) },
                Marks = () => InPage("Library", "From a file").Concat(new[] { "Add a File…", "Import" }),
                Help = () => { if (Roads == null) Import(); },
            },
            new Tour.Step
            {
                Name = "Each one in its place",
                Text = "The map has four places: the depot and the shops. Click Roads in the Hierarchy and, at the end of the Inspector, press Place Elements On Closest Node: each element takes the place beside it.",
                Enter = () => Unfold(Roads),
                Parts = () => new[] { ("Stock, at the Depot", At(Stock, Depot)), ("The three shops, at theirs", Shops.All(s => At(The<UnitySink>(s), s))) },
                Marks = () => new[] { "Place Elements On Closest Node" },
                Pick = () => new[] { Roads },
                Help = () => { if (Roads != null) Roads.PlaceElementsOnClosestNode(); },
            },
            new Tour.Step
            {
                Name = "Two lorries",
                Text = "The Library now shows Map Lorries, of the Roads pack: if it says it is hidden, press Show beside it. Drag it into the scene, near the depot. In its Inspector, Add 1 member: two lorries.",
                Enter = () => SimuLeanWindow.ShowEntry("Map Lorries"),
                Parts = () => new[] { ("Map Lorries, on the Network", Lorries != null && Lorries.travel == TeamTravel.Network && Lorries.network == Roads), ("Two members", Lorries != null && Lorries.members.Count == 2) },
                Marks = () => Lorries == null ? InPage("Library", SimuLeanPacks.Roads + "/Map Lorries") : new[] { "Team.Members", "Add members" },
                Help = () =>
                {
                    if (Lorries == null) SimuLeanWindow.PlaceFromLibrary("Map Lorries", new Vector3(-28, 0, -12), SimuLeanPacks.Roads);
                    Edit(Lorries, t =>
                    {
                        t.travel = TeamTravel.Network;
                        t.network = Roads;
                        if (t.members.Count > 2) t.members.RemoveRange(2, t.members.Count - 2);
                        else if (t.members.Count < 2) t.AddMembers(2 - t.members.Count);
                    });
                },
            },
            new Tour.Step
            {
                Name = "What they carry, and from where",
                Text = "With Connect (Shift+C), drag from the lorries to the point of the Depot: their home. Then from Stock to the lorries, for its transport. Stock sends one order to each shop in turn.",
                Parts = () => new[] { ("Lorries → Depot, their home node", AtHome), ("Stock → Lorries, for the transport", Carry), ConnectLeft(AtHome && Carry) },
                Marks = () => ConnectMark(AtHome && Carry),
                Help = () => { Join(Lorries, Place(Depot), ConnectionKind.HomeNode); Join(Stock, Lorries, ConnectionKind.TransportTeam); LeaveConnect(); },
            },
            Save("Ctrl+S saves the model. The roads are kept beside it: the map file is not needed any more."),
            Watch("Watch which way they go", "Press Play ▶, at the top of Unity. The way through the town is the shortest. Do the lorries take it, or do they go round by the main road? A second here is a minute.", 60,
                  "They go round it: their Route By says Time, and that way is the faster one."),
            Study.Step("The shortest or the fastest?", "In the Experiments tab press Create Experimenter, and fill these in from its tabs. Route By is a setting of the lorries, under Travel: Distance or Time."),
            Experiment("Metres against minutes", "Press Run All, then open the Results tab. Compare the metres driven and how long an order waits for a lorry. Which way would you choose?", Study.Make,
                       () => With("Wait — {0}. Driven — {1}.", Study.Compare(0, "min"), Study.Compare(1, "m"))),
        };
    }
}
