using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>One press, orders of three colours and a table with the time of each change. The same work in order of arrival, grouped by colour and grouped with a
    /// limit: the rules are told apart by two measures, the orders that come out and the longest wait, and none of the three is the best in both.</summary>
    internal static class SetupsTour
    {
        private const string Title = "Setups and Sequencing";
        private const string Press = "Press", Waiting = "Waiting", Exit = "Exit", Table = "Colour changes", Colour = "colour";
        private const string Groups = "groupBySetup", Limit = "groupLimit";
        internal const string Out = "orders", Longest = "longest_wait", Changing = "changing";
        internal const double Work = 3, Every = 3.2, Day = 480;
        internal const int Chosen = 10, Tight = 2, Days = 20;

        /// <summary>The colours from the lightest to the darkest, and how many of the orders have each.</summary>
        internal static readonly (string name, double share, Color look)[] Colours =
        {
            ("yellow", 0.75, new Color(1f, 0.8f, 0.12f)), ("blue", 0.15, new Color(0.2f, 0.5f, 0.95f)), ("black", 0.1, new Color(0.1f, 0.1f, 0.12f)),
        };

        /// <summary>The minutes of each change: a darker colour covers the one before, and a lighter one needs the press clean.</summary>
        internal static readonly (string from, string to, double time)[] Changes =
        {
            ("yellow", "blue", 3), ("yellow", "black", 4), ("blue", "black", 3), ("blue", "yellow", 6), ("black", "blue", 8), ("black", "yellow", 10),
        };

        internal static readonly Tour Tour = new Tour
        {
            Id = "Setups",
            Title = Title,
            Learn = "Decide in which order a machine takes its work, when each change of colour costs time.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 12,
            Model = "Setups_and_Sequencing",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "A press makes orders of three colours, and each change takes its time. Waiting groups them by colour, at most 10 ahead of the oldest. In the Experiments tab, Run All compares four rules by the orders made and the longest wait.",
            EndTitle = "The order of the work is a decision",
            EndText = "Nobody works faster and no change is shorter. In order of arrival, the changes take 40 % of the day. With no limit most orders come out, but the blue and the black wait. With at most 10, a few orders less, and the longest wait is some 30 % shorter.\n\n" +
                      "By the output alone you would choose no limit. And a wait counts when the order leaves the queue: those still there at the end of the day are not in it.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 7)] private static void Start() => GuidedTour.Start(Tour);

        private static string Text(double x) => x.ToString(CultureInfo.InvariantCulture);

        private static void Lay()
        {
            var orders = LaySource("Orders", -10, 0, Every, $"{Colour} = pick({string.Join(", ", Colours.Select(c => $"{Text(c.share)}, '{c.name}'"))})");
            var waiting = Lay<UnityQueue>("Queue", Waiting, -4, 0);
            waiting.capacity = 200;   // more than come in a day: none is turned away
            var press = LayMachine(Press, 2, 0, Work);
            press.setup.setupFirst = false;   // it begins the day with the colour of the first order
            var exit = Lay<UnitySink>("Sink", Exit, 7, 0);
            exit.tallies = new List<string> { "time = age" };
            exit.tallySplit = Colour;
            Chain(orders, waiting, press, exit);

            var table = Lay<UnityDataTable>("Data Table", Table, 2, -4);
            table.Rows = new Dictionary<string, List<string>>
            {
                ["from"] = Changes.Select(c => c.from).ToList(), ["to"] = Changes.Select(c => c.to).ToList(), ["time"] = Changes.Select(c => Text(c.time)).ToList(),
            };

            var look = new GameObject("Look by colour").AddComponent<UnityReaction>();
            look.sources.Add(orders);
            look.signal = SimuLean.Signals.SignalKind.ItemExited;
            foreach (var (name, _, c) in Colours)
                look.actions.Add(new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.SetItemLook, onlyIf = $"item.{Colour} == '{name}'", color = c });
            if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(look.gameObject);

            if (The<UnitySimClock>() is UnitySimClock clock) { clock.TimeUnitSeconds = 60; clock.TimeScale = 4; }
            RunFor(Day);
            MakeExperimenter();
        }

        // creating one and measuring with it is in First Model: this one comes with its metrics
        private static Experimenter MakeExperimenter()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            void Measure(string name, SElement element, string statistic) => e.Metrics.Add(new MetricSpec { name = name, scope = MetricScope.Element, element = element, statistic = statistic });
            Measure(Out, The<UnitySink>(Exit), ResultMetrics.Input);
            Measure(Longest, Queue, ResultMetrics.StayMax);
            Measure(Changing, Machine, ResultMetrics.StatePrefix + "SETUP");
            return e;
        }

        private static UnityMultiServer Machine => The<UnityMultiServer>(Press);
        private static UnityQueue Queue => The<UnityQueue>(Waiting);
        private static UnityDataTable Times => The<UnityDataTable>(Table);

        private static bool OnChange => Machine is UnityMultiServer m && m.setup.when == SetupWhen.LabelChange;
        private static bool ByColour => OnChange && (Machine.setup.label ?? "").Trim() == Colour;
        private static bool ByTable => OnChange && Times != null && Machine.setup.matrix == Times;
        private static bool Grouped => Queue is UnityQueue q && q.groupBySetup;
        private static bool Limited => Grouped && Queue.groupLimit == Chosen;

        // ── the experiment ───────────────────────────────────────────────────

        /// <summary>The rules: whether they group and, if they do, the limit (0, none).</summary>
        internal static readonly (string name, bool groups, int limit)[] Rules = { ("In order", false, 0), ("No limit", true, 0), ("At most 2", true, Tight), ("At most 10", true, Chosen) };

        private static bool IsGrouping(ParameterSpec p) => p.target == ParameterTarget.Element && p.element != null && p.element == Queue && p.key == Groups;
        private static bool IsLimit(ParameterSpec p) => p.target == ParameterTarget.Element && p.element != null && p.element == Queue && p.key == Limit;
        private static bool Varies(Func<ParameterSpec, bool> which) => The<Experimenter>() is Experimenter e && e.Parameters.Any(which);

        private static bool IsRule(Experimenter e, ExperimentScenario s, (string name, bool groups, int limit) rule)
        {
            string groups = ValueOf(e, s, IsGrouping), limit = ValueOf(e, s, IsLimit);
            if (groups == null || limit == null) return false;
            bool on = groups == "1" || string.Equals(groups, "true", StringComparison.OrdinalIgnoreCase);
            // without grouping the limit does nothing
            return on == rule.groups && (!on || double.TryParse(limit, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && n == rule.limit);
        }

        private static bool Has(Experimenter e, (string name, bool groups, int limit) rule) => e != null && e.Scenarios.Any(s => IsRule(e, s, rule));

        private static void SetParameters()
        {
            if (Queue == null) return;
            ParameterSpec Of(string name, string key) => new ParameterSpec { name = name, target = ParameterTarget.Element, element = Queue, key = key };
            Vary(The<Experimenter>() ?? MakeExperimenter(), (IsGrouping, Of("grouping", Groups), Queue.groupBySetup ? "true" : "false"), (IsLimit, Of("limit", Limit), Queue.groupLimit.ToString()));
        }

        private static void SetRules()
        {
            SetParameters();
            Edit(The<Experimenter>(), e =>
            {
                foreach (var rule in Rules)
                {
                    if (Has(e, rule)) continue;
                    var row = RowToWrite(e);
                    if (row == null) e.Scenarios.Add(row = new ExperimentScenario());
                    row.scenarioName = e.Scenarios.Any(s => s != row && s.scenarioName == rule.name) ? rule.name + " 2" : rule.name;
                    row.parameterValues = e.Parameters.Select(p => IsGrouping(p) ? (rule.groups ? "true" : "false") : rule.limit.ToString()).ToList();
                }
                foreach (var s in e.Scenarios) s.replications = Mathf.Max(s.replications, Days);
            });
        }

        // a line for each rule, with both measures in it: that is what the card has room for. It says the rule by its values: a row may have been left as "Scenario 2"
        private static string Compare()
        {
            var made = Figures(m => m.name == Out, "");
            var waits = Figures(m => m.name == Longest, SimuLeanGUI.TimeUnit).ToDictionary(f => f.scenario, f => f.figure);
            return made.Count == 0 ? null : string.Join("\n", made.Where(f => waits.ContainsKey(f.scenario)).Select(f => $"{RuleOf(f.scenario)}: {f.figure} orders, {waits[f.scenario]}"));
        }

        private static string RuleOf(string scenario)
            => The<Experimenter>() is Experimenter e && e.Scenarios.FirstOrDefault(s => s.scenarioName == scenario) is ExperimentScenario row ? Rules.FirstOrDefault(r => IsRule(e, row, r)).name ?? scenario : scenario;

        // ── the steps ────────────────────────────────────────────────────────

        private static (string, string) Slowest(string colour) => (Exit, ResultMetrics.Tally("time", ResultMetrics.TallyMax, colour));

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "A change of colour takes time",
                Text = "The Press makes orders of three colours. Click it, unfold Setup, set When to Label Change and write colour in Label. Then drag Colour changes, the minutes of each change, from the group Data of the Hierarchy to Setup Matrix.",
                Enter = () => Unfold(Machine),
                Parts = () => new[] { ("When: Label Change", OnChange), ("Label: " + Colour, ByColour), ("Setup Matrix: " + Table, ByTable) },
                Marks = () => Left(("UnityMultiServer.Setup", ByTable && ByColour), ("Setup.When", OnChange), ("Setup.Label", ByColour), ("Setup Matrix", ByTable)),
                Pick = () => new Component[] { Machine, ByTable ? null : Times },
                Answer = () => "From yellow to black it takes 4 minutes, and from black to yellow 10: the press has to be clean.",
                Help = () => Edit(Machine, m => { m.setup.when = SetupWhen.LabelChange; m.setup.label = Colour; m.setup.matrix = Times; }),
            },
            Watch("In order of arrival", "Press Play ▶, at the top of Unity. Each order takes 3 minutes, and they are made as they come. Click the Press to see its state. How often does it stop to change, and what happens to the line? The bar at the top sets the speed.", 90,
                  "On average it changes every two or three orders, and a change takes almost as long as two of them. Most days, a line forms.", "It has run for an hour and a half", 10),
            Run("A day in numbers", "In the Hierarchy click SimClock, press Run Headless and open the Results tab. How many orders reach the Exit? How much of the day is the Press in SETUP? In Statistics by object set Statistic to stay_max: how long did one order wait?",
                () => Say("{0} orders, of some 150 that come. The Press spends {1} of the day changing, and one order has waited {2} minutes.", (Exit, ResultMetrics.Input), (Press, ResultMetrics.StatePrefix + "SETUP"), (Waiting, ResultMetrics.StayMax))),
            new Tour.Step
            {
                Name = "Keep to one colour",
                Text = "Fewer changes: click Waiting, open More and tick Group by setup. While an order of the colour that the Press has is waiting, it goes ahead of the others.",
                Enter = () => Unfold(Queue),
                Parts = () => new[] { ("Group by setup", Grouped) },
                Marks = () => new[] { "UnityQueue.More", "Group by setup" },
                Pick = () => new[] { Queue },
                Help = () => Edit(Queue, q => q.groupBySetup = true),
            },
            Run("Who gains, and who waits?", "Run it again: SimClock, Run Headless, Results tab. Many more orders come out. In Statistics by object set Statistic to tally:time[yellow]:max, the longest time of a yellow order. Then look at the same for black.",
                () => Say("{0} orders now. The longest time: yellow {1} minutes, blue {2}, black {3}. Most orders are yellow, and the Press leaves them only when none is waiting: the blue and the black wait for that.", (Exit, ResultMetrics.Input), Slowest("yellow"), Slowest("blue"), Slowest("black"))),
            new Tour.Step
            {
                Name = "Group, but with a limit",
                Text = "Click Waiting and, under Group by setup, set Most in a row to 10 and press Enter. Once ten orders have gone ahead of the oldest, the oldest goes, whatever its colour.",
                Enter = () => Unfold(Queue),
                Parts = () => new[] { ("Most in a row: " + Chosen, Limited) },
                Marks = () => Grouped ? new[] { "UnityQueue.More", "Most in a row" } : new[] { "UnityQueue.More", "Group by setup" },
                Pick = () => new[] { Queue },
                Help = () => Edit(Queue, q => { q.groupBySetup = true; q.groupLimit = Chosen; }),
            },
            new Tour.Step
            {
                Name = "What tells the rules apart",
                Text = "Is 10 a good limit? Ask an experiment. In the Experiments tab press Set up… and, in Parameters, + Parameter for each of the two below: drag Waiting from the Hierarchy to Element and choose it in What.",
                Parts = () => new[] { ("Group items by the receiver's setup", Varies(IsGrouping)), ("Most items in a row ahead of the oldest (0 = no limit)", Varies(IsLimit)) },
                Marks = () => WayToTheRest<Experimenter>((Varies(IsGrouping) && Varies(IsLimit), "Parameters", OneMore("Parameter", The<Experimenter>()?.Parameters, p => IsGrouping(p) || IsLimit(p)))),
                Pick = () => new[] { Queue },
                Help = SetParameters,
            },
            new Tour.Step
            {
                Name = "Four rules",
                Text = "In the Scenarios tab, + Scenario adds a row: name it, tick whether it groups and write the limit, where 0 is none. Make the four below. Under the table, set Runs of each scenario to 20 and press Enter: twenty different days.",
                Parts = () => { var e = The<Experimenter>(); return Rules.Select(r => ($"{r.name}: {(r.groups ? "on" : "off")}, {r.limit}", Has(e, r))).Append(($"{RunsOfEach}: {Days}", RunsEach(e, Days))).ToArray(); },
                Marks = () =>
                {
                    var e = The<Experimenter>();
                    return WayToTheRest<Experimenter>((Rules.All(r => Has(e, r)), "Scenarios", NextScenario(e)), (RunsEach(e, Days), "Scenarios", RunsOfEach));
                },
                Help = SetRules,
            },
            Save("Ctrl+S saves the model with its rule and its experiment."),
            Experiment("Which one would you choose?", "Press Run All in the Experiments window, then open the Results tab. Which rule gives the most orders? And the shortest of the longest waits? Look at the ± before you say that one is better than another.", SetRules, Compare),
        };
    }
}
