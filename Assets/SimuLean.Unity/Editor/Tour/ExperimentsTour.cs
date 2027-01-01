using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEngine.SceneManagement;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>Two factors, the four scenarios of their combinations and enough runs to tell a difference from luck: one of the two proposals makes a clear one, the
    /// other does not. The card gives the differences run by run, which the runs allow because they share their random numbers.</summary>
    internal static class ExperimentsTour
    {
        private const string Title = "Design of Experiments";
        private const string MeanKey = "delayStrategy.normalMean", SpreadKey = "delayStrategy.normalStdDev";
        private const string Metric = "time";
        internal const double Mean = 4, Spread = 1, Faster = 3.6, Steadier = 0.5;
        internal const int Few = 3, Many = 20;

        internal static readonly Tour Tour = new Tour
        {
            Id = "Experiments",
            Title = Title,
            Learn = "Compare two proposals, alone and together, and tell a real difference from luck.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Design_of_Experiments",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Two proposals for a painting line, alone and together. In the Experiments tab, Run All runs each case 20 times, and each run starts empty. The model has the faster painting, 3.6 s: the case \"As it is\" puts back the 4 of before.",
            EndTitle = "Is it real, and does it matter?",
            EndText = "Painting faster takes about 4 of the 13 seconds off each order. Painting more evenly makes a difference too small to tell from luck. That does not prove it does nothing: " +
                      "with 200 runs it does show, and it is a third of a second. Ask first whether a difference is real, then whether it matters.\n\n" +
                      "The layouts of a model are compared in the same way: the tutorial Layouts does it.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 3)] private static void Start() => GuidedTour.Start(Tour);

        private static UnityMultiServer Painting => The<UnityMultiServer>("Painting");

        private static void Lay()
        {
            var painting = LayMachine("Painting", 2, 0, Mean);
            painting.delayStrategy.strategyType = RandomProcessType.Normal;
            painting.delayStrategy.normalMean = Mean;
            painting.delayStrategy.normalStdDev = Spread;
            Chain(LaySource("Orders", -6, 0, 5), Lay<UnityQueue>("Queue", "Waiting", -2, 0), painting, Lay<UnitySink>("Sink", "Exit", 6, 0));
            RunFor(3600);
            MakeExperimenter();
        }

        // creating one and measuring with it is in First Model: this one comes with its metric and the scenario to compare with
        private static Experimenter MakeExperimenter()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            e.Metrics.Add(new MetricSpec { name = Metric, scope = MetricScope.Element, element = The<UnitySink>("Exit"), statistic = ResultMetrics.TisAvg });
            e.Scenarios.Add(new ExperimentScenario { scenarioName = "As it is", replications = 1 });
            return e;
        }

        // ── the design ───────────────────────────────────────────────────────

        private static readonly (string name, double mean, double spread)[] Combinations =
            { ("As it is", Mean, Spread), ("Faster", Faster, Spread), ("Steadier", Mean, Steadier), ("Both", Faster, Steadier) };

        private static string Text(double x) => x.ToString(CultureInfo.InvariantCulture);
        private static int IndexOf(Experimenter e, string key) => e == null ? -1 : e.Parameters.FindIndex(p => p.target == ParameterTarget.Element && p.element != null && p.element == Painting && p.key == key);

        private static bool Has(Experimenter e, ExperimentScenario s, string key, double value)
        {
            int i = IndexOf(e, key);
            return i >= 0 && i < s.parameterValues.Count && double.TryParse(s.parameterValues[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && Math.Abs(x - value) < 1e-9;
        }

        private static ExperimentScenario Of(Experimenter e, double mean, double spread) => e?.Scenarios.FirstOrDefault(s => Has(e, s, MeanKey, mean) && Has(e, s, SpreadKey, spread));
        private static bool RunsEach(int count) => TourParts.RunsEach(The<Experimenter>(), count);

        private static void SetFactors() => Vary(The<Experimenter>() ?? MakeExperimenter(), Factor("mean_time", MeanKey, Mean), Factor("std_dev", SpreadKey, Spread));

        private static (Func<ParameterSpec, bool>, ParameterSpec, string) Factor(string name, string key, double now)
        {
            var spec = new ParameterSpec { name = name, target = ParameterTarget.Element, element = Painting, key = key };
            return (p => p.target == spec.target && p.element == spec.element && p.key == key, spec, Text(now));
        }

        private static void SetScenarios()
        {
            SetFactors();
            Edit(The<Experimenter>(), e =>
            {
                foreach (var (name, mean, spread) in Combinations)
                {
                    if (Of(e, mean, spread) != null) continue;
                    var row = RowToWrite(e);
                    if (row == null) e.Scenarios.Add(row = new ExperimentScenario { replications = e.Scenarios.Count > 0 ? e.Scenarios[0].replications : 1 });
                    row.scenarioName = e.Scenarios.Any(s => s != row && s.scenarioName == name) ? name + " 2" : name;
                    row.parameterValues = e.Parameters.Select(p => Text(p.key == MeanKey ? mean : spread)).ToList();
                }
            });
        }

        private static void SetRuns(int count) => Edit(The<Experimenter>(), e => { foreach (var s in e.Scenarios) s.replications = count; });

        private static void MakeAll(int runs) { SetScenarios(); SetRuns(runs); }

        // ── what came out ────────────────────────────────────────────────────

        /// <summary>The mean difference of a combination from the model as it is, each run less the one of the same seed, and the half-width of its interval; null
        /// when the last results are not of this experiment.</summary>
        internal static (string name, double diff, double half)? FromAsItIs(ResultSet set, double mean, double spread)
        {
            var e = The<Experimenter>();
            string name = Of(e, mean, spread)?.scenarioName, reference = Of(e, Mean, Spread)?.scenarioName;
            if (set == null || name == null || reference == null || set.Source != "experiment" || set.Model != SceneManager.GetActiveScene().name) return null;
            var bySeed = new Dictionary<int, ResultRun>();
            foreach (var r in set.Runs.Where(r => r.Scenario == reference && r.Error == null)) bySeed[r.Seed] = r;
            var paired = StudySpec.PairedOf(set.Runs.Where(r => r.Scenario == name), bySeed, Metric, set.Confidence);
            return paired["diff"] is double diff && paired["halfWidth"] is double half ? (name, diff, half) : ((string, double, double)?)null;
        }

        // the lines of the card with the differences: there is nothing to do in them
        private static IEnumerable<(string, bool)> Differences() => Combinations.Skip(1).Take(2).Select(c => FromAsItIs(ResultsOutput.Last, c.mean, c.spread)).Where(d => d != null)
            .Select(d => (string.Format(CultureInfo.InvariantCulture, "{0}, run by run: {1:+0.0;-0.0;0.0} ± {2:0.0} s", d.Value.name, d.Value.diff, d.Value.half) +
                          (Math.Abs(d.Value.diff) > d.Value.half ? ", clear" : ", not clear"), true));

        private static Tour.Step[] MakeSteps() => new[]
        {
            Watch("Orders that wait", "Orders come at random, one every 5 s on average, and Painting takes 4 s, more or less. Press Play ▶, at the top of Unity. Do any have to wait, although Painting is faster than they come?", 30,
                  "Yes, at times: they wait while others are painted. What would shorten their time?"),
            new Tour.Step
            {
                Name = "Two proposals, two factors",
                Text = "Paint faster, or more evenly. In the Experiments tab press Set up… and, in Parameters, + Parameter for each. Drag Painting from the Hierarchy to Element, and choose in What the two below.",
                Parts = () => new[] { ("Service time — Normal mean", IndexOf(The<Experimenter>(), MeanKey) >= 0), ("Service time — Normal std dev", IndexOf(The<Experimenter>(), SpreadKey) >= 0) },
                Marks = () => WayToTheRest<Experimenter>((IndexOf(The<Experimenter>(), MeanKey) >= 0 && IndexOf(The<Experimenter>(), SpreadKey) >= 0, "Parameters",
                                                          OneMore("Parameter", The<Experimenter>()?.Parameters, p => p.element != null && p.element == Painting && (p.key == MeanKey || p.key == SpreadKey)))),
                Pick = () => new[] { Painting },
                Help = SetFactors,
            },
            new Tour.Step
            {
                Name = "Every combination",
                Text = "In the Scenarios tab, + Scenario adds a row: name it and write its values, decimals with a point. Try each proposal alone and both together: two changes may add up, or one may make the other useless.",
                Parts = () => Combinations.Select(c => ($"{c.name}: mean {Text(c.mean)}, std dev {Text(c.spread)}", Of(The<Experimenter>(), c.mean, c.spread) != null)).ToArray(),
                Marks = () =>
                {
                    var e = The<Experimenter>();
                    return WayToTheRest<Experimenter>((Combinations.All(c => Of(e, c.mean, c.spread) != null), "Scenarios", NextScenario(e)));
                },
                Help = SetScenarios,
            },
            new Tour.Step
            {
                Name = "The same luck for all",
                Text = "Below the table, set Runs of each scenario to 3 and press Enter. The first run of every scenario has the same seed, and so the same orders at the same times; the second, another. Luck then weighs much less in the comparison.",
                Parts = () => new[] { ($"{RunsOfEach}: {Few}", RunsEach(Few)) },
                Marks = () => WayToTheRest<Experimenter>((RunsEach(Few), "Scenarios", RunsOfEach)),
                Help = () => MakeAll(Few),
            },
            Experiment("A first look", "Press Run All in the Experiments window: four scenarios, three runs of each. Then open the Results tab. In which do the orders take the least?", () => MakeAll(Few), () => Compared(m => m.name == Metric, "s")),
            new Tour.Step
            {
                Name = "Two ways to compare",
                Text = "In Results, show Faster against As it is: no clear difference between the two averages. The card subtracts run by run, which removes the luck they share, so it sees more with few runs. For both to agree, set Runs of each scenario to 20.",
                Parts = () => Differences().Append(($"{RunsOfEach}: {Many}", RunsEach(Many))).ToArray(),
                Marks = () => WayToTheRest<Experimenter>((RunsEach(Many), "Scenarios", RunsOfEach)),
                Help = () => MakeAll(Many),
            },
            Experiment("Now with twenty", "Press Run All again and open the Results tab. Compare Faster with As it is, and then Steadier with As it is.", () => MakeAll(Many), () => Compared(m => m.name == Metric, "s")),
            new Tour.Step
            {
                Name = "Keep what is worth it",
                Text = "Faster is clearly better. Steadier is not: by the run-by-run interval, it helps by half a second at most. Make only the first change: click Painting and, in the Inspector, set the mean of its Process time to 3.6.",
                Enter = () => Unfold(Painting),
                Parts = () => Differences().Append(("Painting: mean 3.6", Painting != null && Math.Abs(Painting.delayStrategy.normalMean - Faster) < 1e-9)).ToArray(),
                Marks = () => new[] { "UnityMultiServer.Parameters", "Process time" },
                Pick = () => new[] { Painting },
                Help = () => Edit(Painting, p => p.delayStrategy.normalMean = Faster),
            },
            Save("Ctrl+S saves the model with its experiment."),
        };
    }
}
