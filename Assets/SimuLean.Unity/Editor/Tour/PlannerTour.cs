using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using UnityEditor;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>The same orders carried by a simple rule and by a planner that makes the rounds, and the place where a planner of one's own goes.</summary>
    internal static class PlannerTour
    {
        private const string Title = "Connect a Planner", Planner = nameof(SavingsRounds);
        private const int Stations = 6, Room = 4, LongestWait = 600;

        internal static readonly Tour Tour = new Tour
        {
            Id = "Planner",
            Title = Title,
            Learn = "Let a planner decide the rounds of the vehicles, and compare it with a simple rule.",
            Level = Tour.Difficulty.Advanced,
            Minutes = 10,
            Model = "Connect_a_Planner",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Two vehicles take orders to six stations, up to four in each round. A planner decides which go together and in what order. In the Experiments tab, Run All compares it with the rule of the team.",
            EndTitle = "A planner has to earn its place",
            EndText = "The orders, the vehicles and the random numbers are the same: what changed is who decides. By the rule, which takes what waits in its turn, one order in four came late. The planner looks at where each one goes and when it is due: hardly any did, with fewer metres.\n\n" +
                      "Yours is judged the same way: connect it, run both and compare. How to write one is in the guide Planners, in Assets/Docs.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 13)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            var orders = LaySource("New Orders", -20, 0, 12, $"station = floor(uniform(0, {Stations}))", "due = now() + 150");
            var waiting = Lay<UnityQueue>("Queue", "Orders", -16, 0);
            waiting.outputStrategy.strategyType = OutputStrategyType.Expression;
            waiting.outputStrategy.routingExpression = "item.station";
            waiting.transportBy.dueTime = "due";
            Join(orders, waiting);

            var network = LayNetwork("Aisles");
            var depot = waiting.location = LayNode(network, "Depot", -13, 0);
            UnityTransportNode last = depot;
            for (int aisle = 0; aisle < Stations / 2; aisle++)
            {
                float x = -4 + 8 * aisle;
                var corner = LayNode(network, "Aisle " + (aisle + 1), x, 0);
                Join(last, corner, ConnectionKind.NetworkEdge);
                last = corner;
                foreach (int side in new[] { 1, -1 })
                {
                    int number = 2 * aisle + (side > 0 ? 1 : 2);
                    var station = Lay<UnitySink>("Sink", "Station " + number, x, 10 * side);
                    station.location = LayNode(network, "At " + number, x, 7 * side);
                    Join(corner, station.location, ConnectionKind.NetworkEdge);
                    Join(waiting, station);
                }
            }

            var fleet = Lay<UnityResourceTeam>("AGV Fleet", "Vehicles", -13, -4);
            fleet.AddMembers(1);
            fleet.travel = TeamTravel.Network;
            fleet.network = network;
            fleet.homeNode = depot;
            waiting.transportBy.team = fleet;
            RunFor(4 * 3600);
        }

        private static UnityResourceTeam Fleet => The<UnityResourceTeam>("Vehicles");
        private static bool Batch => Fleet != null && Fleet.assignment == AssignmentMode.Batch;

        private static TourStudy study;   // made when the steps ask for it, which is before the fields below the tutorial have their value
        private static TourStudy Study => study ??= new TourStudy
        {
            Ready = () => Fleet != null,
            Parameter = "the Vehicles' Assignment",
            IsParameter = p => p.target == ParameterTarget.Team && p.team != null && p.key == "assignment",
            NewParameter = () => new ParameterSpec { name = "assignment", target = ParameterTarget.Team, team = Fleet, key = "assignment" },
            Scenarios = new[] { ("The rule", AssignmentMode.TaskFirst.ToString(), "Task First"), ("The planner", AssignmentMode.Batch.ToString(), "Batch") },
            Metrics = new (string, System.Func<MetricSpec, bool>, System.Func<MetricSpec>)[]
            {
                ("Vehicles, late_done (orders late)", m => Of(m, ResultMetrics.LateDone),
                 () => new MetricSpec { name = "late", scope = MetricScope.Team, team = Fleet, statistic = ResultMetrics.LateDone }),
                ("Vehicles, distance", m => Of(m, ResultMetrics.Distance),
                 () => new MetricSpec { name = "metres", scope = MetricScope.Team, team = Fleet, statistic = ResultMetrics.Distance }),
            },
        };

        private static bool Of(MetricSpec m, string statistic) => m.scope == MetricScope.Team && m.team != null && m.statistic == statistic;

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "Several orders in a round",
                Text = "Each order goes to one of six stations and is due 150 seconds after it comes. A vehicle takes one at a time. Click Vehicles and, under Requests, set Capacity to 4 and Rounds to Same Pick Up.",
                Enter = () => Unfold(Fleet),
                Parts = () => new[] { ("Capacity: 4", Fleet != null && Fleet.capacity == Room), ("Rounds: Same Pick Up", Fleet != null && Fleet.rounds == RoundRule.SamePickUp) },
                Marks = () => Left(("Team.Requests", false), ("Capacity", Fleet != null && Fleet.capacity == Room), ("Rounds", Fleet != null && Fleet.rounds == RoundRule.SamePickUp)),
                Pick = () => new[] { Fleet },
                Help = () => Edit(Fleet, t => { t.capacity = Room; t.rounds = RoundRule.SamePickUp; }),
            },
            Watch("Watch the rule", "Press Play ▶, at the top of Unity. The first vehicle that is free takes the orders that wait, up to four. Does it look at where they go? The bar at the top sets the speed.", 300,
                  "No: stations that are far apart go in the same round."),
            new Tour.Step
            {
                Name = "Decide together",
                Text = "That rule never looks at who else could go, nor at what is due. In the Inspector of Vehicles, set Assignment to Batch: now all the orders and all the vehicles are decided at once.",
                Enter = () => Unfold(Fleet),
                Parts = () => new[] { ("Assignment: Batch", Batch) },
                Marks = () => new[] { "Team.Requests", "Assignment" },
                Pick = () => new[] { Fleet },
                Help = () => Edit(Fleet, t => t.assignment = AssignmentMode.Batch),
            },
            new Tour.Step
            {
                Name = "Connect the planner",
                Text = "Below, write SavingsRounds in Planner and press Enter, or pick it with the arrow: it comes with SimuLean. It makes the rounds from now on, not the team. Set Longest Wait to 600: past that, the team gives it by itself.",
                Enter = () => Unfold(Fleet),
                Parts = () => new[] { ("Planner: " + Planner, Fleet != null && Fleet.planner.Trim() == Planner), ("Longest Wait: 600", Fleet != null && Fleet.longestWait == LongestWait) },
                Marks = () => Left(("Team.Requests", false), ("Planner", Fleet != null && Fleet.planner.Trim() == Planner), ("Longest Wait", Fleet != null && Fleet.longestWait == LongestWait)),
                Pick = () => new[] { Fleet },
                Help = () => Edit(Fleet, t => { t.planner = Planner; t.longestWait = LongestWait; }),
            },
            Save("Ctrl+S saves the model with its planner."),
            Watch("Watch the planner", "Press Play ▶ again and click Vehicles: at the end of its Inspector is the last plan, who goes where and in what order. Do the rounds look different?", 300,
                  "Orders that lie on the same way travel together now."),
            Study.Step("The rule or the planner?", "In the Experiments tab press Create Experimenter, and fill these in from its tabs. With Task First the planner is not asked: the rule of the team decides."),
            Experiment("Which is better?", "Press Run All, then open the Results tab. Compare how many orders come late and how many metres are driven. Do the intervals overlap?", Study.Make,
                       () => With("Late orders — {0}. Driven — {1}.", Study.Compare(0, ""), Study.Compare(1, "m"))),
            new Tour.Step
            {
                Name = "A planner of your own",
                Text = "Open the Settings tab, at Planners. With Python on the computer, Create an Example in Python writes one that works. In C#, it is a class in Assets/SimuLean.UserLogic. Its name goes where you wrote SavingsRounds.",
                Needs = Tour.Needs.Windows,
                Parts = () => new[] { ("The Settings tab, at Planners", SimuLeanWindow.IsShowing("Settings")) },
                Marks = () => new[] { "Settings" },
                Look = true,
                Help = () => SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Settings")),
            },
        };
    }
}
