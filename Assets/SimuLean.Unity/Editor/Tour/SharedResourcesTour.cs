using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>A team that two machines share, a setup that the team does, and an experiment with its size.</summary>
    internal static class SharedResourcesTour
    {
        private const string Title = "Shared Resources";

        internal static readonly Tour Tour = new Tour
        {
            Id = "SharedResources",
            Title = Title,
            Learn = "Share a team between two machines, and find out how many people it needs.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Shared_Resources",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "One operator attends a lathe and a mill, and prepares the mill before each part. Press Play to watch the parts pile up; in the Experiments tab, Run All compares one, two and three operators.",
            EndTitle = "Two are enough",
            EndText = "One operator cannot attend both machines and the parts pile up. With two the wait almost disappears; the third has nothing left to do, because two machines never need more than two people at once.\n\n" +
                      "Teams also carry parts, work shifts and have skills.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 6)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            Chain(LaySource("Parts", -9, 0, 8), Lay<UnityQueue>("Queue", "Queue 1", -6, 0), LayMachine("Lathe", -2, 0, 4),
                  Lay<UnityQueue>("Queue", "Queue 2", 2, 0), LayMachine("Mill", 6, 0, 4), Lay<UnitySink>("Sink", "Exit", 10, 0));
            RunFor(3600);
        }

        private static UnityResourceTeam Team => The<UnityResourceTeam>();
        private static UnityMultiServer Machine(string name) => The<UnityMultiServer>(name);
        private static bool WorkAt(string machine) => Team != null && Machine(machine) is UnityMultiServer m && m.processBy.team == Team;
        private static bool Nearest => Team != null && Team.resourceOrder.orderBy == "distance" && !Team.resourceOrder.descending;

        private static TourStudy study;   // made when the steps ask for it, which is before the fields below the tutorial have their value
        private static TourStudy Study => study ??= new TourStudy
        {
            Ready = () => Team != null && The<UnityQueue>("Queue 1") != null,
            Parameter = "the Operators' Members",
            IsParameter = p => p.target == ParameterTarget.Team && p.team != null && p.key == ModelParameterCatalog.TeamMembers,
            NewParameter = () => new ParameterSpec { name = "operators", target = ParameterTarget.Team, team = Team, key = ModelParameterCatalog.TeamMembers },
            Scenarios = new[] { ("One operator", "1", "1 member"), ("Two operators", "2", "2 members"), ("Three operators", "3", "3 members") },
            Metrics = new (string, System.Func<MetricSpec, bool>, System.Func<MetricSpec>)[]
            {
                ("Queue 1's average stay", m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg,
                 () => new MetricSpec { name = "wait", scope = MetricScope.Element, element = The<UnityQueue>("Queue 1"), statistic = ResultMetrics.StayAvg }),
            },
        };

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "Someone to do the work",
                Text = "The two machines work by themselves. In the Library (Build), under Resources, drag Operators into the scene, in front of them. It is a team, with one person for now.",
                Enter = SimuLeanWindow.ShowResources,
                Parts = () => new[] { ("A team of Operators", Team != null) },
                Marks = () => InPage("Library", "Operators"),
                Help = () => { if (Team == null) SimuLeanWindow.PlaceFromLibrary("Operators", new Vector3(2, 0, -4)); },
            },
            new Tour.Step
            {
                Name = "They attend both machines",
                Text = "Press Connect in the bar of the scene (Shift+C), drag from the Operators to the Lathe and choose the process. Then the same with the Mill: they share the team.",
                Parts = () => { bool lathe = WorkAt("Lathe"), mill = WorkAt("Mill"); return new[] { ("Operators → Lathe, for its process", lathe), ("Operators → Mill, for its process", mill), ConnectLeft(lathe && mill) }; },
                Marks = () => ConnectMark(WorkAt("Lathe") && WorkAt("Mill")),
                Help = () => { foreach (string m in new[] { "Lathe", "Mill" }) Join(Machine(m), Team, ConnectionKind.ProcessTeam); LeaveConnect(); },
            },
            new Tour.Step
            {
                Name = "Whoever is nearest goes",
                Text = "They walk, and that takes time. Click Operators and, in Requests, set Resource Order to order by distance. Otherwise the one who has been idle longest goes, however far away.",
                Enter = () => Unfold(Team),
                Parts = () => new[] { ("Resource Order: distance", Nearest) },
                Marks = () => new[] { "Team.Requests", "Resource Order" },
                Pick = () => new[] { Team },
                Help = () => Edit(Team, t => { t.resourceOrder.orderBy = "distance"; t.resourceOrder.descending = false; }),
            },
            new Tour.Step
            {
                Name = "The Mill has to be prepared",
                Text = "Before each part the Mill needs 2 seconds of setup. Click the Mill, unfold Setup in the Inspector, set When to Each Item and Setup Time to 2, and press Enter.",
                Enter = () => Unfold(Machine("Mill")),
                Parts = () =>
                {
                    var setup = Machine("Mill")?.setup;
                    bool each = setup != null && setup.when == SetupWhen.EachItem;
                    return new[] { ("When: Each Item", each), ("Setup Time: 2", each && setup.time.strategyType == RandomProcessType.Constant && setup.time.constantValue == 2) };
                },
                Marks = () => new[] { "UnityMultiServer.Setup", "Setup Time" },
                Pick = () => new[] { Machine("Mill") },
                Help = () => Edit(Machine("Mill"), m => { m.setup.when = SetupWhen.EachItem; m.setup.time.strategyType = RandomProcessType.Constant; m.setup.time.constantValue = 2; }),
            },
            new Tour.Step
            {
                Name = "The same people prepare it",
                Text = "The machine would do that alone. In the same section, drag Operators from the Hierarchy to Setup By (team): the setup needs a person too, and there is one for everything.",
                Enter = () => Unfold(Machine("Mill")),
                Parts = () => new[] { ("Setup By: Operators", Team != null && Machine("Mill")?.setup.setupBy.team == Team) },
                Marks = () => new[] { "UnityMultiServer.Setup", "Setup By" },
                Pick = () => new Component[] { Machine("Mill"), Team },
                Help = () => Edit(Machine("Mill"), m => m.setup.setupBy.team = Team),
            },
            Save("Ctrl+S saves the model with its team."),
            Watch("Watch one person do it all", "Press Play ▶, at the top of Unity. The operator goes from one machine to the other. In which of the two queues do the parts pile up? The bar at the top sets the speed.", 60,
                  "In Queue 1, before the Lathe: one person cannot keep up."),
            Study.Step("One, two or three?", "In the Experiments tab press Create Experimenter, and fill these in from its tabs: Parameters, Scenarios and Metrics."),
            Experiment("How many are enough", "Press Run All in the Experiments window, then open the Results tab and compare the three. Is the third operator worth it?", Study.Make, () => Study.Compare(0, SimuLeanGUI.TimeUnit)),
        };
    }
}
