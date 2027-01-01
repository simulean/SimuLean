using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>Labels on the items, a routing that reads them and a queue that lets some go first. The model has two lines and an experiment that measures how long each kind of order takes.</summary>
    internal static class DecisionsTour
    {
        private const string Title = "Decisions";
        private const string Family = "family = pick(0.5, 'A', 0.5, 'B')", Urgent = "urgent = pick(0.2, 1, 0.8, 0)";
        private const string Route = "item.family == 'A' ? 0 : 1", First = "urgent desc";

        internal static readonly Tour Tour = new Tour
        {
            Id = "Decisions",
            Title = Title,
            Learn = "Label the items, send each kind its own way, and let the urgent ones go first.",
            Level = Tour.Difficulty.Basic,
            Minutes = 10,
            Model = "Decisions",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Orders of two families go each to its own line, and the urgent ones pass the others in the queues. Press Play to watch it; in the Experiments tab, Run measures how long each kind takes.",
            EndTitle = "The urgent go first",
            EndText = "A label says what an item is, and the routing and the queue read it. The urgent orders now take far less time, and the others pay for it with a little more: no machine works faster.\n\n" +
                      "Labels also set process times, admission and statistics. To see all the decisions of a model in one place, open SimuLean ▸ Model Map.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 2)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            var orders = LaySource("Orders", -7, 0, 2.5);
            UnityQueue queueA = Lay<UnityQueue>("Queue", "Queue A", -2, 2), queueB = Lay<UnityQueue>("Queue", "Queue B", -2, -2);
            UnityMultiServer machineA = LayMachine("Machine A", 2, 2, 4.5), machineB = LayMachine("Machine B", 2, -2, 4.5);
            var exit = Lay<UnitySink>("Sink", "Exit", 7, 0);
            exit.tallies = new List<string> { "time = age" };
            exit.tallySplit = "urgent";
            Chain(orders, queueA, machineA, exit);
            Chain(queueB, machineB, exit);
            RunFor(3600);

            // the kinds told apart by their colour, once they have their label
            var colours = new GameObject("Colour by family").AddComponent<UnityReaction>();
            colours.sources.Add(orders);
            colours.signal = SimuLean.Signals.SignalKind.ItemExited;
            foreach (var (family, colour) in new[] { ("A", new Color(0.18f, 0.44f, 0.84f)), ("B", new Color(0.95f, 0.55f, 0.12f)) })
                colours.actions.Add(new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.SetItemLook, onlyIf = $"item.family == '{family}'", color = colour });
            if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(colours.gameObject);

            MakeExperiment();
        }

        private static void MakeExperiment()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            foreach (var (name, urgent) in new[] { ("urgent_orders", "1"), ("normal_orders", "0") })
                e.Metrics.Add(new MetricSpec { name = name, scope = MetricScope.Element, element = The<UnitySink>("Exit"), statistic = ResultMetrics.Tally("time", "mean", urgent) });
            e.Scenarios.Add(new ExperimentScenario { scenarioName = "As it is", replications = 10 });
        }

        // the whole text: while it is being written the step goes on
        private static bool Labelled(string text) => The<UnitySource>("Orders") is UnitySource s && s.createLabels.Any(l => Same(l, text));

        private static void Label(string text) => Edit(The<UnitySource>("Orders"), s =>
        {
            s.createLabels.RemoveAll(l => string.IsNullOrWhiteSpace(l) || l.Split('=')[0].Trim() == text.Split('=')[0].Trim());
            s.createLabels.Add(text);
        });

        private static bool UrgentFirst(string queue) => Same(The<UnityQueue>(queue)?.offerSort, First);

        private static string Took(string sentence) => With(sentence, Measured(m => m.name == "urgent_orders", SimuLeanGUI.TimeUnit), Measured(m => m.name == "normal_orders", SimuLeanGUI.TimeUnit));

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "Two kinds of order",
                Text = "All the orders go through one line; the other has no work. Say first what each order is: click Orders and, in the Inspector, unfold Item labels, press + and write the text below. Half are A, half are B.",
                Enter = () => Unfold(The<UnitySource>("Orders")),
                Parts = () => new[] { (Family, Labelled(Family)) },
                Marks = () => new[] { "Item labels" },
                Pick = () => new[] { The<UnitySource>("Orders") },
                Help = () => Label(Family),
            },
            new Tour.Step
            {
                Name = "A way to the other line",
                Text = "Press Connect in the bar of the scene (Shift+C) and drag from Orders to Queue B. It is their second way out: the ways are numbered 0, 1… in the order they are connected.",
                Parts = () => { bool there = Joined(The<UnitySource>("Orders"), The<UnityQueue>("Queue B")); return new[] { ("Orders → Queue B", there), ConnectLeft(there) }; },
                Marks = () => ConnectMark(Joined(The<UnitySource>("Orders"), The<UnityQueue>("Queue B"))),
                Help = () => { Join(The<UnitySource>("Orders"), The<UnityQueue>("Queue B")); LeaveConnect(); },
            },
            new Tour.Step
            {
                Name = "Each kind to its line",
                Text = "Click Orders, unfold Flow and set Routing to Expression. The text below says: if the family is A, way 0; if not, way 1.",
                Enter = () => Unfold(The<UnitySource>("Orders")),
                Parts = () =>
                {
                    var routing = The<UnitySource>("Orders")?.outputStrategy;
                    bool chosen = routing != null && routing.strategyType == OutputStrategyType.Expression;
                    return new[] { ("Routing: Expression", chosen), (Route, chosen && Same(routing.routingExpression, Route)) };
                },
                Marks = () => new[] { "UnitySource.Flow", "Routing" },
                Pick = () => new[] { The<UnitySource>("Orders") },
                Help = () => Edit(The<UnitySource>("Orders"), s => { s.outputStrategy.strategyType = OutputStrategyType.Expression; s.outputStrategy.routingExpression = Route; }),
            },
            Watch("Watch them part", "Press Play ▶, at the top of Unity. The blue orders are A and the orange ones B. Which of them go to Queue B? The bar at the top sets the speed.", 30,
                  "The orange ones, B. The blue ones, A, go to Queue A."),
            new Tour.Step
            {
                Name = "Some cannot wait",
                Text = "One order in five is urgent. That is another label: click Orders, press + in Item labels and write this one below the first.",
                Enter = () => Unfold(The<UnitySource>("Orders")),
                Parts = () => new[] { (Urgent, Labelled(Urgent)) },
                Marks = () => new[] { "Item labels" },
                Pick = () => new[] { The<UnitySource>("Orders") },
                Help = () => Label(Urgent),
            },
            Experiment("How long does each take?", "The model brings an Experimenter that measures the time from arrival to exit. In the Experiments tab press Set up… and then Run, and open the Results tab. Do the urgent orders take less than the others?", MakeExperiment,
                       () => Took("Urgent {0}, normal {1}: about the same.")),
            new Tour.Step
            {
                Name = "The urgent go first",
                Text = "Click Queue A and write the text below in Offer by: the highest urgent leaves first and, among equals, the oldest. Do the same in Queue B.",
                Enter = () => Unfold(The<UnityQueue>("Queue A"), The<UnityQueue>("Queue B")),
                Parts = () => new[] { ("Queue A: " + First, UrgentFirst("Queue A")), ("Queue B: " + First, UrgentFirst("Queue B")) },
                Marks = () => new[] { "Offer by" },
                Pick = () => Left((The<UnityQueue>("Queue A"), UrgentFirst("Queue A")), (The<UnityQueue>("Queue B"), UrgentFirst("Queue B"))),
                Help = () => { foreach (string queue in new[] { "Queue B", "Queue A" }) Edit(The<UnityQueue>(queue), q => q.offerSort = First); },
            },
            Save("Ctrl+S saves the model with its rules."),
            Experiment("And now?", "Run the experiment again and open the Results tab. Compare the urgent orders with the normal ones, and with what they took before.", MakeExperiment,
                       () => Took("Urgent {0}, normal {1}: some wait less and the others a little more.")),
        };
    }
}
