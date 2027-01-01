using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Stochastics.Fitting;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>Data from files: the orders of a day that a source reads, and measured times to which a distribution is fitted. It ends with the same line run with the
    /// average of the measures and with the distribution.</summary>
    internal static class InputDataTour
    {
        private const string Title = "Input Data";
        private const string Folder = "Assets/SimuLean.Unity/Editor/Tour/Data/";
        private const string OrdersFile = Folder + "Orders.csv", MeasuresFile = Folder + "Process_Times.csv";
        private const string Measures = "Measured Times", Time = "delayStrategy";
        private const string ByAverage = "The average", ByMeasures = "The measures";
        private const double Average = 4.4;   // of the 60 measures in the file
        private const int Runs = 30;

        internal static readonly Tour Tour = new Tour
        {
            Id = "InputData",
            Title = Title,
            Learn = "Read the orders from a file, fit a distribution to measured times, and see what the average hides.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Input_Data",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "The orders of a day, read from a file, and a machine whose time comes from 60 measures. In the Experiments tab, Run All compares it with the same line working at the average time: see how long the orders wait.",
            Clean = () => SimuLeanWindow.ForgetFit(Measures),
            EndTitle = "The average hides the wait",
            EndText = "The orders and the average time are the same, but with the measures they wait more than ten times as long: a long part delays all those behind it, and the short ones do not make up for it.\n\n" +
                      "The orders here are those of one day, which starts empty, so there is no warm-up. To plan for any day, vary the orders too. Try it with your own files.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 10)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            Chain(LaySource("Orders", -6, 0, 5), Lay<UnityQueue>("Queue", "Queue", -2, 0), LayMachine("Machine", 2, 0, Average), Lay<UnitySink>("Sink", "Exit", 6, 0));
            if (The<UnitySimClock>() is UnitySimClock clock) clock.TimeUnitSeconds = 60;
            RunFor(600);   // the last order comes at minute 479: there is time for all to leave, and none is left out of the wait

            var measures = Lay<UnityDataTable>("Data Table", Measures, 2, -4);
            measures.tableName = Measures;
            Load(measures, MeasuresFile);
            MakeExperiment();
        }

        private static UnityMultiServer Machine => The<UnityMultiServer>("Machine");
        private static UnityDataTable MeasuresTable => UnityCompat.FindAll<UnityDataTable>().FirstOrDefault(t => t.TableName == Measures);
        private static UnityDataTable OrdersTable => UnityCompat.FindAll<UnityDataTable>().Where(t => t.TableName != Measures).OrderBy(t => t.transform.GetSiblingIndex()).FirstOrDefault();

        private static void Load(UnityDataTable table, string file)
        {
            table.source = DataSourceKind.File;
            table.fileName = file;
            table.Load(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot));
        }

        // however its path is written
        private static bool Reads(UnityDataTable table, string file)
            => table != null && table.source == DataSourceKind.File && table.ResolveFile() is string path
               && string.Equals(path, System.IO.Path.GetFullPath(System.IO.Path.Combine(ResultsOutput.ProjectRoot, file)), StringComparison.OrdinalIgnoreCase);

        private static int Rows(UnityDataTable table) => table != null && table.Rows.TryGetValue("Time", out var times) ? times.Count : 0;

        // ── the fit ──────────────────────────────────────────────────────────

        // the last fit and the values it is of: the card asks several times a second
        private static List<double> fittedValues;
        private static List<FittedDistribution> fits = new List<FittedDistribution>();

        // those that the window shows in green, the best first
        private static List<FittedDistribution> GoodFits()
        {
            var values = SimuLeanWindow.ValuesOf(MeasuresTable) ?? new List<double>();
            if (fittedValues != null && fittedValues.SequenceEqual(values)) return fits;
            fits = values.Count > 1 ? DistributionFitter.FitAll(new FitSample(values)).Where(r => r.Verdict == FitVerdict.Good).Select(r => r.Distribution).ToList() : new List<FittedDistribution>();
            fittedValues = values;
            return fits;
        }

        /// <summary>The Machine takes its time from one of the good fits: a type chosen by hand, with the numbers that it comes with, says nothing of the measures.</summary>
        private static bool Fitted => Machine is UnityMultiServer m && m.delayStrategy.strategyType != RandomProcessType.Constant
                                      && SamplerSpec.Format(m.delayStrategy.ToSettings()) is string now && GoodFits().Any(d => d.ToSpec() == now);

        private static void InsertBest()
        {
            if (Machine == null || !(GoodFits().FirstOrDefault() is FittedDistribution best) || !Enum.TryParse(best.Family, out RandomProcessType type)) return;
            var machine = new SerializedObject(Machine);
            var time = machine.FindProperty(Time);
            time.FindPropertyRelative("strategyType").enumValueIndex = (int)type;
            var fields = RandomProcessConfigDrawer.Parameters(type);
            for (int i = 0; i < fields.Length; i++) time.FindPropertyRelative(fields[i].field).doubleValue = best.Parameters[i];
            machine.ApplyModifiedProperties();
            Selection.activeGameObject = Machine.gameObject;
        }

        // ── the experiment ───────────────────────────────────────────────────

        private static void MakeExperiment()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            e.Parameters.Add(new ParameterSpec { name = "process time", target = ParameterTarget.Element, element = Machine, key = Time + ".strategyType" });
            e.Parameters.Add(new ParameterSpec { name = "average", target = ParameterTarget.Element, element = Machine, key = Time + ".constantValue" });
            foreach (var (name, statistic) in new[] { ("wait", ResultMetrics.StayAvg), ("longest_wait", ResultMetrics.StayMax) })
                e.Metrics.Add(new MetricSpec { name = name, scope = MetricScope.Element, element = The<UnityQueue>("Queue"), statistic = statistic });
            e.Scenarios.Add(Scenario(ByAverage, nameof(RandomProcessType.Constant)));
        }

        private static ExperimentScenario Scenario(string name, string type) => new ExperimentScenario
        {
            scenarioName = name, replications = Runs,
            parameterValues = new List<string> { type, Average.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        };

        private static bool Runs30(ExperimentScenario s) => s != null && s.replications >= Runs;
        private static ExperimentScenario OfType(string type) => The<Experimenter>()?.Scenarios.FirstOrDefault(s => s.parameterValues.Count > 0 && s.parameterValues[0] == type);
        private static ExperimentScenario WithAverage => OfType(nameof(RandomProcessType.Constant));
        private static ExperimentScenario WithMeasures => Machine != null && Fitted ? OfType(Machine.delayStrategy.strategyType.ToString()) : null;

        private static void AddScenario()
        {
            if (!Fitted) InsertBest();
            if (!There<Experimenter>()) MakeExperiment();
            Edit(The<Experimenter>(), e =>
            {
                if (WithAverage == null) e.Scenarios.Insert(0, Scenario(ByAverage, nameof(RandomProcessType.Constant)));
                if (WithMeasures == null) e.Scenarios.Add(Scenario(ByMeasures, Machine.delayStrategy.strategyType.ToString()));
                foreach (var s in new[] { WithAverage, WithMeasures }) s.replications = Mathf.Max(s.replications, Runs);
            });
        }

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "A place for the orders",
                Text = "The orders of a day are in a file, but the model makes them up at random. In the Library (Build), under Tools, drag Data Table into the scene: a model reads its data from there.",
                Enter = SimuLeanWindow.ShowData,
                Parts = () => new[] { ("A second Data Table: " + Measures + " was there", OrdersTable != null) },
                Marks = () => InPage("Library", "Data Table"),
                Help = () => { if (OrdersTable == null) SimuLeanWindow.PlaceFromLibrary("Data Table", new Vector3(-6, 0, -4)); },
            },
            new Tour.Step
            {
                Name = "Load the file",
                Text = "Click the new Data Table and set Source to File. Copy the line below into File and press Load the file; an Excel file goes the same way. Each row is an order, with its Time in minutes.",
                Enter = () => Unfold(OrdersTable),
                Parts = () => new[] { ("Source: File", OrdersTable != null && OrdersTable.source == DataSourceKind.File), (OrdersFile, Reads(OrdersTable, OrdersFile)), ("Loaded: 96 orders", Rows(OrdersTable) == 96) },
                Marks = () => Left(("Table.Source", OrdersTable != null && OrdersTable.source == DataSourceKind.File), ("Table.File", Reads(OrdersTable, OrdersFile)), ("Load the file", Rows(OrdersTable) == 96)),
                Pick = () => new[] { OrdersTable },
                Help = () => { if (OrdersTable == null) SimuLeanWindow.PlaceFromLibrary("Data Table", new Vector3(-6, 0, -4)); Edit(OrdersTable, t => Load(t, OrdersFile)); },
            },
            new Tour.Step
            {
                Name = "The orders of that day",
                Text = "Click Orders and, in Parameters, set Mode to Schedule. Then drag the new Data Table from the Hierarchy to Data table. Each order now comes at its time in the file.",
                Enter = () => Unfold(The<UnitySource>("Orders")),
                Parts = () =>
                {
                    var orders = The<UnitySource>("Orders");
                    bool listed = orders != null && orders.mode == SourceMode.Schedule;
                    return new[] { ("Mode: Schedule", listed), ("Data table: the one with the orders", listed && orders.dataTable != null && orders.dataTable == OrdersTable) };
                },
                Marks = () => Left(("UnitySource.Parameters", false), ("Mode", The<UnitySource>("Orders")?.mode == SourceMode.Schedule), ("Data table", OrdersTable != null && The<UnitySource>("Orders")?.dataTable == OrdersTable)),
                Pick = () => new Component[] { The<UnitySource>("Orders"), OrdersTable },
                Help = () => Edit(The<UnitySource>("Orders"), s => { s.mode = SourceMode.Schedule; s.dataTable = OrdersTable; }),
            },
            Run("First, with the average", "An order comes about every 5 minutes, and the Machine takes 4.4: the average of 60 measured parts. In the Hierarchy click SimClock, press Run Headless and open the Results tab. How long do they stay in the Queue?",
                () => Say("{0} min on average: hardly any has to wait.", ("Queue", ResultMetrics.StayAvg))),
            new Tour.Step
            {
                Name = "From the average to the measures",
                Text = "No part takes just the average. Click the Machine and, in the Inspector, right-click the words Process time and choose Fit from data… It opens Data ▸ Fit for that time.",
                Needs = Tour.Needs.Windows,
                Enter = () => Unfold(Machine),
                Parts = () => new[] { ("Data ▸ Fit, open for the Machine's Process time", Fitted || SimuLeanWindow.FitsInto(Machine, Time)) },
                Marks = () => new[] { "UnityMultiServer.Parameters", "Process time" },
                Pick = () => new[] { Machine },
                Help = () => SimuLeanWindow.OpenFit(Machine, Time),
            },
            new Tour.Step
            {
                Name = "Look at the measures",
                Text = "In From choose Data table; in Table, " + Measures + "; and press Fit this column. The bars are the 60 measures, and the line is the distribution chosen in the list. Do most of them take about the average, 4.4?",
                Needs = Tour.Needs.Windows,
                Parts = () => new[] { ("The 60 measures, in Fit", Fitted || SimuLeanWindow.HasInFit(MeasuresTable)) },
                Look = true,
                Answer = () => "Most take less than 4.4, and a few far longer: up to 12.",
                Marks = () => InPage("Fit", SimuLeanWindow.TableInFit == null ? "From" : SimuLeanWindow.TableInFit != Measures ? "Table" : "Fit this column"),
                Help = () => SimuLeanWindow.FitTable(MeasuresTable, Machine, Time),
            },
            new Tour.Step
            {
                Name = "The distribution goes in",
                Text = "The best fit comes first; green means that the measures do not rule it out. Leave the first one chosen and press Insert. The Machine will draw a time from it for each part.",
                Parts = () => new[] { ("Process time: one of the green ones, inserted", Fitted) },
                Marks = () => InPage("Fit", "Insert"),
                Help = InsertBest,
            },
            Save("Ctrl+S saves the model with its data."),
            new Tour.Step
            {
                Name = "One beside the other",
                Text = "The model brings an experiment with the average. In the Experiments tab press Set up… and, in Scenarios, + Scenario: it copies the first. Name it The measures and change its process time to the one inserted.",
                Parts = () => new[] { ("A scenario with Constant, 30 runs", Runs30(WithAverage)), ($"Another with {(Fitted ? Machine.delayStrategy.strategyType.ToString() : "the distribution")}, 30 runs", Runs30(WithMeasures)) },
                Marks = () => WayToTheRest<Experimenter>((Runs30(WithAverage) && Runs30(WithMeasures), "Scenarios", OneMore("Scenario", The<Experimenter>()?.Scenarios, s => s == WithAverage || s == WithMeasures))),
                Help = AddScenario,
            },
            Experiment("What the average hid", "Press Run All, then open the Results tab and compare the wait of the two. The orders are always the same. With the average every run gives the same result; with the measures it changes, so it has an interval.", AddScenario, () => Compared(m => m.name == "wait", "min")),
        };
    }
}
