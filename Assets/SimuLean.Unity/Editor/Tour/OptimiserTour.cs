using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Optimization.Evaluator;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>A cost to make as low as possible, a search for it, and its best tried on days that the search has not seen. The model brings the line and an
    /// experiment with a sensible guess and the dearest option; the search runs few days first, and its choice does not hold.</summary>
    internal static class OptimiserTour
    {
        private const string Title = "Optimisation";
        private const string Fitness = "100 * (cutting + finishing) + 5 * places + 10 * lost";
        private const int Candidates = 200, FewDays = 5, MoreDays = 20, CheckDays = 30, OtherDays = 1001;
        internal const string Guess = "A sensible guess", Dearest = "All of everything", First = "Found with 5 days", Second = "Found with 20 days";

        // what may change: its name, the element whose capacity it is and the most of it (the least is 1)
        private static readonly (string name, string element, int most)[] Levers = { ("cutting", "Cutting", 6), ("finishing", "Finishing", 6), ("places", "Waiting", 30) };

        // what each search finds with the settings of the steps, for a model finished without running it
        internal static readonly string[] FirstBest = { "2", "3", "28" }, SecondBest = { "2", "4", "15" };

        internal static readonly Tour Tour = new Tour
        {
            Id = "Optimiser",
            Title = Title,
            Learn = "Put a price on machines and lost orders, search for the best, and check it on other days.",
            Level = Tour.Difficulty.Advanced,
            Minutes = 10,
            Model = "Optimisation",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "A workshop where an order that finds no place is lost. An Optimizer looks for the cheapest number of machines and places; in the Experiments tab, Run All compares what it found with a sensible guess, on other days.",
            EndTitle = "The best, and one that was only lucky",
            EndText = "On days it had not seen, the guess costs about 880 a day and all of everything 1350. The first search promised 704, but costs about 760: its 5 days were kind to 3 finishing machines. " +
                      "With 20 days it chose 4, and they cost about 680.\n\n" +
                      "A search picks lucky runs too: always check its best on days that it has not seen, which are other seeds. To see which algorithm suits a problem, use Compare with…, in Objective.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 14)] private static void Start() => GuidedTour.Start(Tour);

        // ── the model it starts from ─────────────────────────────────────────

        private static void Lay()
        {
            var orders = LaySource("Orders", -9, 0, 60);
            var waiting = Lay<UnityQueue>("Queue", "Waiting", -5, 0);
            waiting.capacity = 10;
            UnityMultiServer cutting = LayMachines("Cutting", 0, 80, 2), finishing = LayMachines("Finishing", 5, 160, 3);
            Chain(orders, waiting, cutting, finishing, Lay<UnitySink>("Sink", "Exit", 10, 0));
            // the second way out: only what finds no place in the first
            Join(orders, Lay<UnitySink>("Sink", "Lost", -5, -4));
            RunFor(8 * 3600);
            MakeExperiment();
        }

        private static UnityMultiServer LayMachines(string name, float x, double time, int count)
        {
            var machines = LayMachine(name, x, 0, time);
            machines.capacity = count;
            machines.delayStrategy.strategyType = RandomProcessType.Exponential;
            machines.delayStrategy.exponentialRate = 1 / time;
            return machines;
        }

        private static void MakeExperiment()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            foreach (var lever in Levers) e.Parameters.Add(Parameter(lever));
            e.Metrics.Add(LostOrders());
            e.Scenarios.Add(Scenario(Guess, "2", "3", "10"));
            e.Scenarios.Add(Scenario(Dearest, Levers.Select(l => l.most.ToString(CultureInfo.InvariantCulture)).ToArray()));
            Set(e, "randomSeed", p => p.intValue = OtherDays);   // the search runs the seeds from 1 on
        }

        private static ParameterSpec Parameter((string name, string element, int most) lever)
            => new ParameterSpec { name = lever.name, target = ParameterTarget.Element, element = The<SElement>(lever.element), key = "capacity", min = 1, max = lever.most };

        private static MetricSpec LostOrders() => new MetricSpec { name = "lost", scope = MetricScope.Element, element = The<UnitySink>("Lost"), statistic = ResultMetrics.Input };

        private static ExperimentScenario Scenario(string name, params string[] values) => new ExperimentScenario { scenarioName = name, replications = CheckDays, parameterValues = values.ToList() };

        // ── what there is ────────────────────────────────────────────────────

        private static Optimizer Search => The<Optimizer>();
        private static Experimenter Comparison => The<Experimenter>();

        // the settings that a component keeps to itself, as its form reads and writes them
        private static SerializedProperty Setting(Component of, string field) => of == null ? null : new SerializedObject(of).FindProperty(field);

        private static void Set(Component of, string field, Action<SerializedProperty> write)
        {
            if (!(Setting(of, field) is SerializedProperty p)) return;
            write(p);
            p.serializedObject.ApplyModifiedProperties();
            Selection.activeGameObject = of.gameObject;
        }

        private static bool Varies(ParameterSpec p, (string name, string element, int most) lever)
            => p.target == ParameterTarget.Element && p.element != null && p.element.name == lever.element && p.key == "capacity" && p.name.Trim() == lever.name;

        private static bool Ranged((string name, string element, int most) lever) => Search != null && Search.Parameters.Any(p => Varies(p, lever) && p.min == 1 && p.max == lever.most);
        private static bool Measures => Search != null && Search.Metrics.Any(m => m.name.Trim() == "lost" && m.element is UnitySink s && s.name == "Lost" && m.statistic == ResultMetrics.Input);
        private static bool Runs(int days) => Setting(Search, "replications")?.intValue >= days;

        /// <summary>The last search of this model, if it ran each candidate at least so many times; null when there is none.</summary>
        private static ResultSet Found(int days)
            => new[] { Search?.LastSet, ResultsOutput.Last }.FirstOrDefault(s => s != null && s.Source == "optimization" && s.Model == UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                                                                                && OfThisModel(s) && s.Scenarios.Count > 0 && About(s, "replications") >= days);

        private static double About(ResultSet set, string key)
            => double.TryParse(set.Metadata.Find(m => m.Key == key).Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        /// <summary>The values of a scenario, in the order of the Experimenter's parameters, whatever the order they come in; a parameter without one keeps that of the first scenario.</summary>
        internal static List<string> InOrder(IEnumerable<KeyValuePair<string, string>> values)
        {
            var given = values.ToList();
            if (Comparison == null) return given.Select(v => v.Value).ToList();
            var usual = Comparison.Scenarios.FirstOrDefault()?.parameterValues;
            return Comparison.Parameters.Select((p, i) => given.Any(v => Named(v.Key, p)) ? given.First(v => Named(v.Key, p)).Value : usual != null && i < usual.Count ? usual[i] : "").ToList();
        }

        private static bool Named(string name, ParameterSpec p) => name.Trim() == p.name.Trim() || name.Trim() == p.Label.Trim();

        // the values of the levers, as the steps give them
        private static IEnumerable<KeyValuePair<string, string>> OfLevers(string[] values) => Levers.Select((l, i) => new KeyValuePair<string, string>(l.name, values[i]));

        private static List<string> BestOf(ResultSet search) => search == null ? null : InOrder(search.Scenarios[0].Parameters);

        // the scenarios there are once the values found are among them
        private static bool Added(int days, int scenarios)
        {
            if (Comparison == null || Comparison.Scenarios.Count < scenarios) return false;
            var best = BestOf(Found(days));
            return best == null || Comparison.Scenarios.Any(s => s.parameterValues.SequenceEqual(best));
        }

        private static IEnumerable<string> NextRow(int days, int scenarios)
            => WayToTheRest<Experimenter>((Added(days, scenarios), "Scenarios", Comparison == null || Comparison.Scenarios.Count < scenarios ? "+ Scenario" : "Scenario " + Comparison.Scenarios.Count));

        /// <summary>What a scenario costs a day by the last experiment, and the half-width of its interval; NaN when it has not run.</summary>
        internal static (double mean, double half) Cost(Experimenter e, ExperimentScenario s)
        {
            var lost = e.IsRunning ? new List<double>() : e.Results.Where(r => r.Scenario == s.scenarioName && r.Error == null && r.Metrics.ContainsKey("lost")).Select(r => r.Metrics["lost"]).ToList();
            var v = Levers.Select(l => s.parameterValues.ElementAtOrDefault(e.Parameters.FindIndex(p => Named(l.name, p))))
                          .Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN).ToList();
            if (lost.Count == 0 || v.Any(double.IsNaN)) return (double.NaN, double.NaN);
            var orders = StatSummary.Of(lost);
            return (100 * (v[0] + v[1]) + 5 * v[2] + 10 * orders.Mean, 10 * orders.HalfWidth);
        }

        private static IEnumerable<(string, bool)> Costs()
            => Comparison == null ? new (string, bool)[0] : Comparison.Scenarios.Select(s => (s.scenarioName, cost: Cost(Comparison, s))).Where(s => !double.IsNaN(s.cost.mean))
                .Select(s => ($"{s.scenarioName}: {s.cost.mean:0}{(double.IsNaN(s.cost.half) ? "" : $" ± {s.cost.half:0}")} a day", true));

        // ── the steps ────────────────────────────────────────────────────────

        private static void SetRanges()
        {
            if (Search == null) SimuLeanWindow.CreateTool<Optimizer>("Optimizer");
            Edit(Search, o =>
            {
                foreach (var lever in Levers)
                {
                    var p = o.Parameters.Find(x => Varies(x, lever));
                    if (p == null) o.Parameters.Add(p = Parameter(lever));
                    p.min = 1;
                    p.max = lever.most;
                }
                if (!Measures) { o.Metrics.RemoveAll(m => m.name.Trim() == "lost"); o.Metrics.Add(LostOrders()); }
            });
        }

        private static void Add(int days, string name, string[] unknown)
        {
            if (Comparison == null) MakeExperiment();
            Edit(Comparison, e => e.Scenarios.Add(Scenario(ExperimentName(e, name), (BestOf(Found(days)) ?? InOrder(OfLevers(unknown))).ToArray())));
        }

        private static string ExperimentName(Experimenter e, string name) => e.Scenarios.Any(s => s.scenarioName == name) ? name + " (2)" : name;

        // what the search says that its best costs a day
        private static double Promised(int days) => Found(days) is ResultSet found ? About(found, "best_fitness") : double.NaN;

        private static string Best(ResultSet found) => $"It found {string.Join(", ", found.Scenarios[0].Parameters.Select(p => $"{p.Key} {p.Value}"))}: {About(found, "best_fitness"):0} a day";

        /// <summary>What the best of a search costs on the other days, beside what the search said of it; null until both are there.</summary>
        private static string Kept(int days)
        {
            var best = BestOf(Found(days));
            var tried = best == null ? null : Comparison?.Scenarios.FirstOrDefault(s => s.parameterValues.SequenceEqual(best));
            if (tried == null || double.IsNaN(Promised(days)) || !(Cost(Comparison, tried).mean is double cost) || double.IsNaN(cost)) return null;
            return string.Format(CultureInfo.InvariantCulture, "The search with {0} days said {1:0} a day; on the other days it costs {2:0}.", days, Promised(days), cost);
        }

        private static Tour.Step RunSearch(string name, string text, int days) => new Tour.Step
        {
            Name = name,
            Look = true,
            Answer = () => Found(days) is ResultSet found ? Best(found) : null,
            Text = text,
            Needs = Tour.Needs.Experiment,
            Parts = () =>
            {
                var found = Search != null && !Search.IsRunning ? Found(days) : null;
                return new[] { (found == null ? "The search has run" : Best(found), found != null),
                               ("Its results, in the Results tab of the SimuLean window", found != null && SimuLeanWindow.IsShowing("Results")) };
            },
            Marks = () => Search != null && Search.IsRunning ? new string[0] : Found(days) != null ? new[] { "Results" } : WayTo<Optimizer>(null, "Run Optimization"),
            Help = () =>
            {
                if (Search == null || Search.IsRunning) return;
                if (Found(days) is ResultSet found) SimuLeanWindow.OpenResults(found);
                else Search.StartOptimization();
            },
        };

        private static Tour.Step RunComparison(string name, string text, int days)
        {
            var step = Experiment(name, text, MakeExperiment, () => Kept(days));
            var parts = step.Parts;
            step.Parts = () => { var now = parts(); return now[0].done ? now.Concat(Costs()).ToArray() : now; };
            return step;
        }

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "What may change",
                Text = "An order with no place in Waiting is lost. How many machines and places are worth paying for? In the Experiments tab press Create Optimizer, then Take those of 'Experimenter', and set the ranges.",
                Parts = () => new[] { ("An Optimizer that measures the lost orders", Measures) }.Concat(Levers.Select(l => ($"{l.name}: 1 to {l.most}", Ranged(l)))).ToArray(),
                Marks = () => WayToTheRest<Optimizer>((Levers.All(Ranged), "Parameters", Search == null || Search.Parameters.Count == 0 ? "Take those of" : OneMore("Parameter", Search.Parameters, p => Levers.Any(l => Varies(p, l) && p.min == 1 && p.max == l.most))),
                                                       (Measures, "Objective", "+ Metric")),
                Help = SetRanges,
            },
            new Tour.Step
            {
                Name = "What is best",
                Text = "A machine costs 100 a day, a place 5 and a lost order 10. In the Objective tab, write the text below in Fitness. It is one number that adds what you pay and what you lose: the lower, the better.",
                Parts = () => new[] { ("Goal: Minimise", Search != null && Search.Minimise), (Fitness, Same(Setting(Search, "fitness")?.stringValue, Fitness)) },
                Marks = () => WayToTheRest<Optimizer>((false, "Objective", "Fitness")),
                Help = () => { Set(Search, "minimise", p => p.boolValue = true); Set(Search, "fitness", p => p.stringValue = Fitness); },
            },
            new Tour.Step
            {
                Name = "How far to look",
                Text = "There are 1080 combinations; let it try 200 at most. In Objective set Max Evaluations and, in Runs, Replications: each one gets 5 runs, each a day of 8 hours. A day begins empty, so there is no warm-up.",
                Parts = () => new[] { ($"Max Evaluations: {Candidates}", Setting(Search, "maxEvaluations")?.intValue == Candidates), ($"Replications: {FewDays}", Runs(FewDays)) },
                Marks = () => WayToTheRest<Optimizer>((Setting(Search, "maxEvaluations")?.intValue == Candidates, "Objective", "Max Evaluations"), (Runs(FewDays), "Runs", "Replications")),
                Help = () => { Set(Search, "maxEvaluations", p => p.intValue = Candidates); if (!Runs(FewDays)) Set(Search, "replications", p => p.intValue = FewDays); },
            },
            RunSearch("The search", "Press Run Optimization, then open the Results tab. The genetic algorithm mixes good candidates to make better ones. What does the best one cost a day?", FewDays),
            new Tour.Step
            {
                Name = "Would you trust it?",
                Text = "Is it good, or lucky? At the top of the Experiments window choose Experimenter and open its Scenarios tab. Press + Scenario and write in the new row the values found.",
                Parts = () => new[] { ($"A scenario with {string.Join(", ", BestOf(Found(FewDays)) ?? InOrder(OfLevers(FirstBest)))}", Added(FewDays, 3)) },
                Marks = () => NextRow(FewDays, 3),
                Help = () => { if (!Added(FewDays, 3)) Add(FewDays, First, FirstBest); },
            },
            RunComparison("On other days", "The search chose its best by 5 days, and it may only have been lucky on them. So try it on 30 other days, which it has not seen: press Run All, and open the Results tab. Does it still cost what the search said? The card adds it up.", FewDays),
            new Tour.Step
            {
                Name = "More days for each candidate",
                Text = "It still beats the guess, but it was partly luck: 5 days were too few to choose by. Go back to Optimizer and, in Runs, set Replications to 20.",
                Parts = () => new[] { ($"Replications: {MoreDays}", Runs(MoreDays)) }.Concat(Costs()).ToArray(),
                Marks = () => WayToTheRest<Optimizer>((Runs(MoreDays), "Runs", "Replications")),
                Help = () => Set(Search, "replications", p => p.intValue = MoreDays),
            },
            RunSearch("Search again", "Press Run Optimization once more. It takes a little longer: four times as many days. Does it choose the same machines?", MoreDays),
            new Tour.Step
            {
                Name = "The new best, beside the others",
                Text = "In the Experimenter, open Scenarios, press + Scenario again and write the new values. Give each scenario a name that you will know in the results.",
                Parts = () => new[] { ($"A scenario with {string.Join(", ", BestOf(Found(MoreDays)) ?? InOrder(OfLevers(SecondBest)))}", Added(MoreDays, 4)) },
                Marks = () => NextRow(MoreDays, 4),
                Help = () => { if (!Added(MoreDays, 4)) Add(MoreDays, Second, SecondBest); },
            },
            RunComparison("The answer", "Press Run All again: four ways to run the workshop, on the same 30 days. The card adds up what each one costs; the Results tab shows the orders that each one loses. Which would you choose?", MoreDays),
            Save("Ctrl+S saves the model with its search and its experiment."),
        };
    }
}
