using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>A machine that breaks down, the next one that works in shifts, and an experiment that tells what each costs, what both cost together and
    /// what a buffer between them gives back. The model counts in minutes and lasts a week.</summary>
    internal static class FailuresTour
    {
        private const string Title = "Failures and Shifts";
        private const string FailuresName = "Failures", ShiftName = "Shift", Hours = "Mon-Sun 06:00-22:00";
        private const double FailureRate = 0.005, RepairRate = 0.02;   // 200 min working, 50 min of repair: 80 % of the time available
        private const int OneDay = 24 * 60;

        internal static readonly Tour Tour = new Tour
        {
            Id = "Failures",
            Title = Title,
            Learn = "Stop a line with failures and a shift, see what each costs, and protect it with a buffer.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 12,
            Model = "Failures_and_Shifts",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "The Cutter breaks down, the Packer works in shifts, and there is one place between them. Press Play to watch each stop the other; in the Experiments tab, Run All compares five cases, one with a larger buffer.",
            EndTitle = "The availabilities multiply",
            EndText = "The Cutter is available 80 % of the time and the Packer 67 %. Together, with no room between them, the line gives 0.80 × 0.67 = 53 %: each stops the other. " +
                      "With room for 40 parts it comes close to the 67 % of the Packer alone, and no machine works better than before.\n\n" +
                      "Look at the ± too: failures are random, so one week is not enough to compare. A Downtime can also be a periodic stop, a timetable, or wait for a repair crew.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 11)] private static void Start() => GuidedTour.Start(Tour);

        // The supply is never short and the two machines take the same time: only the stops can take parts away.
        private static void Lay()
        {
            var buffer = Lay<UnityQueue>("Queue", "Buffer", 2, 0);
            buffer.capacity = 1;
            Chain(LaySource("Supply", -10, 0, 5), Lay<UnityQueue>("Queue", "Raw Parts", -6, 0), LayMachine("Cutter", -2, 0, 10),
                  buffer, LayMachine("Packer", 6, 0, 10), Lay<UnitySink>("Sink", "Exit", 10, 0));
            RunFor(7 * OneDay);
            if (The<UnitySimClock>() is UnitySimClock clock)
            {
                clock.StartDateTime = "2026-01-05 06:00";   // a Monday
                clock.TimeUnitSeconds = 60;
                clock.TimeScale = 60;
            }
            MakeExperimenter();
        }

        private static Experimenter MakeExperimenter()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            e.Metrics.Add(new MetricSpec { name = "parts", scope = MetricScope.Element, element = The<UnitySink>("Exit"), statistic = ResultMetrics.Input });
            return e;
        }

        // ── the two downtimes ────────────────────────────────────────────────

        // by their names or, until they have them, in the order they were made
        private static UnityDowntime Failures => The<UnityDowntime>(FailuresName) ?? InOrder.FirstOrDefault(d => d.name != ShiftName);
        private static UnityDowntime Shift => The<UnityDowntime>(ShiftName) ?? InOrder.FirstOrDefault(d => d != Failures);
        private static IEnumerable<UnityDowntime> InOrder => UnityCompat.FindAll<UnityDowntime>().OrderBy(d => d.transform.GetSiblingIndex());

        private static bool Stops(UnityDowntime downtime, string machine) => Joined(downtime, The<UnityMultiServer>(machine), ConnectionKind.DowntimeTarget);

        private static (string, bool)[] PartsOf(UnityDowntime downtime, string name, string machine)
        {
            bool stops = Stops(downtime, machine);
            return new[] { ("A Downtime", downtime != null), ("Its name: " + name, downtime != null && downtime.name == name), ($"{name} → {machine}", stops), ConnectLeft(stops) };
        }

        private static void Make(UnityDowntime downtime, string name, string machine, float x)
        {
            if (downtime == null) downtime = Lay<UnityDowntime>("Downtime", name, x, 3);
            Edit(downtime, d => { if (d.name != name) { Undo.RecordObject(d.gameObject, "Tutorial"); d.name = name; } });
            Join(downtime, The<UnityMultiServer>(machine), ConnectionKind.DowntimeTarget);
            LeaveConnect();
        }

        private static bool Random(RandomProcessConfig time, double rate) => time.strategyType == RandomProcessType.Exponential && System.Math.Abs(time.exponentialRate - rate) < 1e-9;
        private static void Set(RandomProcessConfig time, double rate) { time.strategyType = RandomProcessType.Exponential; time.exponentialRate = rate; }

        // ── the experiment ───────────────────────────────────────────────────

        private const int Weeks = 10;
        private static readonly (string name, bool failures, bool shift, int buffer)[] Cases =
        {
            ("No stops", false, false, 1), ("Failures only", true, false, 1), ("Shift only", false, true, 1), ("Both", true, true, 1), ("Both with a buffer", true, true, 40),
        };

        private static bool SwitchesFailures(ParameterSpec p) => p.target == ParameterTarget.Downtime && p.downtime != null && p.downtime == Failures && p.key == DowntimeKeys.Enabled;
        private static bool SwitchesShift(ParameterSpec p) => p.target == ParameterTarget.Downtime && p.downtime != null && p.downtime == Shift && p.key == DowntimeKeys.Enabled;
        private static bool SizesBuffer(ParameterSpec p) => p.target == ParameterTarget.Element && p.element is UnityQueue q && q.name == "Buffer" && p.key == "capacity";
        private static bool Counts(Experimenter e) => e.Metrics.Any(m => m.element is UnitySink && m.statistic == ResultMetrics.Input);

        private static bool AllThree(Experimenter e) => e != null && e.Parameters.Any(SwitchesFailures) && e.Parameters.Any(SwitchesShift) && e.Parameters.Any(SizesBuffer);

        private static bool IsCase(Experimenter e, ExperimentScenario x, (string name, bool failures, bool shift, int buffer) one)
        {
            if (!AllThree(e) || x.parameterValues.Count != e.Parameters.Count) return false;
            string Of(System.Predicate<ParameterSpec> which) => x.parameterValues[e.Parameters.FindIndex(which)]?.Trim();
            bool On(string v) => v == "1" || string.Equals(v, "true", System.StringComparison.OrdinalIgnoreCase);
            return On(Of(SwitchesFailures)) == one.failures && On(Of(SwitchesShift)) == one.shift && Of(SizesBuffer) == one.buffer.ToString();
        }

        private static ExperimentScenario First(Experimenter e, (string name, bool failures, bool shift, int buffer) one) => e?.Scenarios.FirstOrDefault(x => IsCase(e, x, one));
        private static bool Has(Experimenter e, (string name, bool failures, bool shift, int buffer) one) => First(e, one) != null;

        private static string Said((string name, bool failures, bool shift, int buffer) c)
            => $"{c.name}: {(c.failures ? "on" : "off")}, {(c.shift ? "on" : "off")}, {c.buffer}";

        private static Experimenter SetParameters()
        {
            var buffer = The<UnityQueue>("Buffer");
            if (Failures == null || Shift == null || buffer == null) return null;
            var e = The<Experimenter>();
            if (e == null) e = MakeExperimenter();
            Vary(e, (SwitchesFailures, new ParameterSpec { name = "failures", target = ParameterTarget.Downtime, downtime = Failures, key = DowntimeKeys.Enabled }, "true"),
                    (SwitchesShift, new ParameterSpec { name = "shift", target = ParameterTarget.Downtime, downtime = Shift, key = DowntimeKeys.Enabled }, "true"),
                    (SizesBuffer, new ParameterSpec { name = "buffer", target = ParameterTarget.Element, element = buffer, key = "capacity" }, "1"));
            return e;
        }

        private static void SetCases()
        {
            if (!(SetParameters() is Experimenter e)) return;
            Edit(e, x =>
            {
                if (!Counts(x)) x.Metrics.Add(new MetricSpec { name = "parts", scope = MetricScope.Element, element = The<UnitySink>("Exit"), statistic = ResultMetrics.Input });
                foreach (var c in Cases)
                {
                    var row = x.Scenarios.Find(s => IsCase(x, s, c));
                    if (row == null)
                    {
                        row = RowToWrite(x);
                        if (row == null) x.Scenarios.Add(row = new ExperimentScenario());
                        row.scenarioName = x.Scenarios.Any(s => s != row && s.scenarioName == c.name) ? c.name + " 2" : c.name;
                        row.parameterValues = x.Parameters.Select(p => SwitchesFailures(p) ? (c.failures ? "true" : "false") : SwitchesShift(p) ? (c.shift ? "true" : "false") : c.buffer.ToString()).ToList();
                    }
                }
                foreach (var row in x.Scenarios) row.replications = Mathf.Max(row.replications, Weeks);
            });
        }

        // ── the steps ────────────────────────────────────────────────────────

        private static Tour.Step[] MakeSteps() => new[]
        {
            Run("A week without stops", "Here a unit of time is a minute, and each machine takes 10 per part. In the Hierarchy click SimClock, press Run Headless and open the Results tab. How many parts reach the Exit in a week?",
                () => Say("{0} parts in a week.", ("Exit", ResultMetrics.Input))),
            new Tour.Step
            {
                Name = "Something that breaks down",
                Text = "Real machines fail. In the Library (Build), under Tools, drag a Downtime into the scene and name it Failures at the top of the Inspector. Then press Connect (Shift+C) and drag from it to the Cutter.",
                Enter = SimuLeanWindow.ShowDowntimes,
                Parts = () => PartsOf(Failures, FailuresName, "Cutter"),
                Marks = () => Failures == null ? InPage("Library", "Downtime") : ConnectMark(Stops(Failures, "Cutter")),
                Pick = () => Failures != null && Failures.name != FailuresName ? new[] { Failures } : null,
                Help = () => Make(Failures, FailuresName, "Cutter", -2),
            },
            new Tour.Step
            {
                Name = "How often, and for how long",
                Text = "Click Failures and set both times to Exponential. Write the rates below, 1 divided by the mean, and press Enter. It works 200 minutes on average and takes 50 to repair: available 80 % of the time.",
                Enter = () => Unfold(Failures),
                Parts = () => new[] { ("Time To Failure: Exponential, rate 0.005", Failures != null && Random(Failures.timeToFailure, FailureRate)),
                                      ("Time To Repair: Exponential, rate 0.02", Failures != null && Random(Failures.timeToRepair, RepairRate)) },
                Marks = () => Left(("Downtime.timeToFailure", Failures != null && Random(Failures.timeToFailure, FailureRate)), ("Downtime.timeToRepair", Failures != null && Random(Failures.timeToRepair, RepairRate))),
                Pick = () => new[] { Failures },
                Help = () => Edit(Failures, d => { Set(d.timeToFailure, FailureRate); Set(d.timeToRepair, RepairRate); }),
            },
            Run("What the failures cost", "Run it again: SimClock, Run Headless, Results tab. In the time per state of the Cutter, BREAKDOWN is new. How many parts reach the Exit now?",
                () => Say("{0} parts now, and the Cutter was broken down {1} of the time.", ("Exit", ResultMetrics.Input), ("Cutter", ResultMetrics.StatePrefix + "BREAKDOWN"))),
            new Tour.Step
            {
                Name = "The Packer goes home",
                Text = "The Cutter runs day and night, but someone attends the Packer. Drag a second Downtime from the Library, name it Shift, and connect it to the Packer.",
                Enter = SimuLeanWindow.ShowDowntimes,
                Parts = () => PartsOf(Shift, ShiftName, "Packer"),
                Marks = () => Shift == null ? InPage("Library", "Downtime") : ConnectMark(Stops(Shift, "Packer")),
                Pick = () => Shift != null && Shift.name != ShiftName ? new[] { Shift } : null,
                Help = () => Make(Shift, ShiftName, "Packer", 6),
            },
            new Tour.Step
            {
                Name = "Its working hours",
                Text = "Click Shift. Its Kind, Mtbf Mttr, is for random failures: set it to Shift and write the Shift Pattern below, the hours it works. That is 16 of 24, 67 % of the time. The model starts on a Monday at 06:00.",
                Enter = () => Unfold(Shift),
                Parts = () =>
                {
                    bool kind = Shift != null && Shift.kind == UnityDowntime.DowntimeKind.Shift;
                    return new[] { ("Kind: Shift", kind), (Hours, kind && Same(Shift.shiftPattern, Hours)) };
                },
                Marks = () => Left(("Downtime.kind", Shift != null && Shift.kind == UnityDowntime.DowntimeKind.Shift), ("Downtime.shiftPattern", Shift != null && Same(Shift.shiftPattern, Hours))),
                Pick = () => new[] { Shift },
                Help = () => Edit(Shift, d => { d.kind = UnityDowntime.DowntimeKind.Shift; d.shiftPattern = Hours; }),
            },
            Save("Ctrl+S saves the model with its two kinds of stop."),
            Watch("Watch a day", "Press Play ▶, at the top of Unity: an hour goes by each second. When the Cutter fails, the Packer soon has nothing to do. And what happens to the Cutter when the Packer goes home, at 22:00? Click it to see its state.", OneDay,
                  "It soon stops too: the one place between them is full, and it has nowhere to leave its part.", "A whole day has gone by", 240),
            new Tour.Step
            {
                Name = "What changes in each case",
                Text = "In the Experiments tab press Set up… and open Parameters. + Parameter adds one: change Element to Downtime at the top of its box, choose Failures and, in What, Enabled. Do the same for Shift. The third goes back to Element.",
                Parts = () =>
                {
                    var e = The<Experimenter>();
                    bool Any(System.Func<ParameterSpec, bool> which) => e != null && e.Parameters.Any(which);
                    return new[] { ("Downtime Failures: Enabled", Any(SwitchesFailures)), ("Downtime Shift: Enabled", Any(SwitchesShift)), ("Element Buffer: Capacity", Any(SizesBuffer)) };
                },
                Marks = () => WayToTheRest<Experimenter>((AllThree(The<Experimenter>()), "Parameters", OneMore("Parameter", The<Experimenter>()?.Parameters, p => SwitchesFailures(p) || SwitchesShift(p) || SizesBuffer(p)))),
                Help = () => SetParameters(),
            },
            new Tour.Step
            {
                Name = "Five cases to compare",
                Text = "In the Scenarios tab, + Scenario adds a row. Make the five below: first whether there are failures, then whether there is a shift, then the places of the Buffer. Below the table, set Runs of each scenario to 10 and press Enter.",
                Parts = () => { var e = The<Experimenter>(); return Cases.Select(c => (Said(c), Has(e, c))).Append(($"{RunsOfEach}: {Weeks}", RunsEach(e, Weeks))).ToArray(); },
                Marks = () =>
                {
                    var e = The<Experimenter>();
                    return WayToTheRest<Experimenter>((Cases.All(c => Has(e, c)), "Scenarios", NextScenario(e)), (RunsEach(e, Weeks), "Scenarios", RunsOfEach));
                },
                Help = SetCases,
            },
            Experiment("What the stops really cost", "Press Run All in the Experiments window: ten different weeks of each case. In the Results tab compare the parts. Is Both the worse of the two, or worse than either? And with the buffer?", SetCases, () => Compared(m => m.element is UnitySink && m.statistic == ResultMetrics.Input, "")),
        };
    }
}
