using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Results.Live;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace SimuLean.Unity
{
    // The comparison of the ticked scenarios (the Experiment workspace's right column) and its table (the Results
    // workspace): a study of the scene as extracted now, run off the main thread with common random numbers (replication
    // r uses the same seed in every scenario), the live run paused meanwhile. Nothing in the worker touches Unity: the
    // main thread reads its progress each frame and builds the table when it ends.
    public partial class SimHud
    {
        private VisualElement compareColumn, resultsLayer, resultsBox;
        private Label compareProgress;
        private Task<ResultSet> comparison;
        private CancellationTokenSource comparisonCancel;
        private int comparisonDone, comparisonTotal;
        private readonly Stopwatch comparisonWatch = new Stopwatch();
        private bool pausedForComparison;
        private int compareReplications;   // 0 = the model's (its record, else the default)
        private string comparisonFailure = "", comparisonExportedTo = "", comparisonNotExported = "";
        private ComparisonRun comparisonRun, pendingRun;   // the last one ended (its table stays until the next ends), the one running

        // what a comparison was run with, for the table's header
        private sealed class ComparisonRun
        {
            public SimulationConfig Model;
            public int Replications, BaseSeed;
            public double Horizon, WarmUp, WallSeconds;
            public ResultSet Set;
            public ScenarioComparison Table;
            public bool Cancelled;
        }

        /// <summary>True while a comparison runs (the Experiment workspace is locked, the live run paused).</summary>
        public bool ComparisonRunning => comparison != null && !comparison.IsCompleted;

        /// <summary>True once a comparison has ended: the Results workspace shows its table.</summary>
        public bool ResultsAvailable => comparisonRun?.Table != null;

        /// <summary>The last comparison's table (null before any).</summary>
        public ScenarioComparison Comparison => comparisonRun?.Table;

        /// <summary>The last comparison's result set (null before any).</summary>
        public ResultSet ComparisonResults => comparisonRun?.Set;

        /// <summary>Runs at once in a comparison (0 = <see cref="Study.DefaultThreads"/>, leaving cores for the interface).</summary>
        public int ComparisonThreads { get; set; }

        /// <summary>The replications of the next comparison (the model's until set; 2 to <see cref="ExperimentCheck.MaxReplications"/>).</summary>
        public int CompareReplications
        {
            get => compareReplications > 0 ? compareReplications : Math.Max(2, Experiment?.Report.Replications ?? ScenarioConfig.DefaultReplications);
            set
            {
                compareReplications = Math.Max(2, Math.Min(ExperimentCheck.MaxReplications, value));
                BindCompare();
            }
        }

        // ── the compare column ───────────────────────────────────────────────

        private void BuildCompareColumn(VisualElement grid)
        {
            compareColumn = Box("experiment-compare");
            compareColumn.AddToClassList("sl-expws__compare");
            grid.Add(compareColumn);
        }

        private void BindCompare()
        {
            if (compareColumn == null) return;
            compareColumn.Clear();
            compareProgress = null;
            var s = Experiment;
            if (s == null) return;
            var names = ComparedScenarios(s, out bool withCurrent);
            int scenarios = 1 + names.Count + (withCurrent ? 1 : 0);
            int reps = CompareReplications;
            compareColumn.Add(Header("Compare", scenarios == 1 ? "1 scenario" : $"{scenarios} scenarios"));
            bool running = ComparisonRunning, headlessGoing = headless != null && headless.IsRunning;

            var repRow = new VisualElement();
            repRow.AddToClassList("sl-menu__row");
            repRow.Add(Text("Replications", "sl-dim"));
            var field = new TextField { name = "compare-replications", value = reps.ToString(CultureInfo.InvariantCulture), isDelayed = true };
            field.AddToClassList("sl-field");
            field.SetEnabled(!running);
            field.RegisterValueChangedCallback(e =>
            {
                if (int.TryParse(e.newValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) CompareReplications = n;
                else BindCompare();
            });
            repRow.Add(field);
            compareColumn.Add(repRow);

            var size = Text($"{scenarios} {(scenarios == 1 ? "scenario" : "scenarios")} × {reps} = {scenarios * reps} runs", "sl-strong");
            size.name = "compare-size";
            compareColumn.Add(size);
            compareColumn.Add(Text("Base: " + BaseTitle(s) + (withCurrent ? " · plus the current settings" : ""), "sl-dim"));
            compareColumn.Add(Text($"Horizon {DurationText(simClock != null ? simClock.MaxTime : 0)} · warm-up {DurationText(simClock != null ? simClock.WarmupTime : 0)} (Run settings)", "sl-dim"));
            compareColumn.Add(Text(simClock != null && simClock.SeedMode == SeedMode.Fixed
                                       ? $"Base seed {simClock.Seed} (the clock's): the same numbers every time"
                                       : "Base seed: a new one each comparison (shown in its results)", "sl-dim"));
            compareColumn.Add(Text("Replication r uses the same seed in every scenario, so the differences are paired.", "sl-dim"));

            var row = new VisualElement();
            row.AddToClassList("sl-menu__row");
            if (running)
            {
                row.Add(ButtonLabel("Cancel", CancelComparison, "sl-btn", "Stops after the runs in flight; the finished runs are kept"));
            }
            else
            {
                var go = ButtonLabel("Compare", StartComparison, "sl-btn", "Runs every ticked scenario headless, the live run paused meanwhile");
                go.AddToClassList("sl-primary");
                go.name = "compare-button";
                go.EnableInClassList("sl-locked", headlessGoing || scenarios < 2);
                row.Add(go);
                if (ResultsAvailable) row.Add(ButtonLabel("Show results", () => ShowWorkspace(HudWorkspace.Results), "sl-ghost"));
            }
            compareColumn.Add(row);
            compareProgress = Text(ComparisonText(), "sl-dim");
            compareProgress.name = "compare-progress";
            compareColumn.Add(compareProgress);
            if (!running && scenarios < 2) compareColumn.Add(Text("Tick a scenario, or change a parameter, to compare it with the base.", "sl-empty"));
            if (headlessGoing) compareColumn.Add(Text("Locked while the headless run goes on.", "sl-dim"));
        }

        // the ticked records other than the base; the current settings when the draft changes something
        private static List<string> ComparedScenarios(ExperimentSession s, out bool withCurrent)
        {
            var baseRecord = s.BaseRecord;
            var names = s.Report.Scenarios.Where(x => x.Ok && x.Scenario != baseRecord && s.Compared.Contains(x.Scenario.Name))
                                         .Select(x => x.Scenario.Name).ToList();
            withCurrent = s.Changes > 0 || s.Draft.Tables.Count > 0;
            return names;
        }

        private static string BaseTitle(ExperimentSession s)
        {
            var b = s.BaseRecord;
            return b == null ? "Model as built" : string.IsNullOrWhiteSpace(b.Title) ? b.Name : b.Title;
        }

        /// <summary>Starts a comparison of the ticked scenarios (and the current settings when they change something):
        /// the study is built and its size checked here, its runs go on off the main thread.</summary>
        public void StartComparison()
        {
            var s = Experiment;
            if (s == null || simClock == null || ComparisonRunning || (headless != null && headless.IsRunning)) return;
            comparisonFailure = "";
            try
            {
                var names = ComparedScenarios(s, out bool withCurrent);
                if (names.Count == 0 && !withCurrent) throw new ArgumentException("Tick a scenario, or change a parameter, to compare it with the base.");
                var model = HeadlessSceneRun.Extract(oneRun: false);
                int baseSeed = simClock.SeedMode == SeedMode.Fixed ? simClock.Seed : SimContext.NewRandomSeed();
                var study = ScenarioComparison.StudyFor(model, names, CompareReplications, baseSeed, withCurrent ? s.Draft.Clone() : null);
                study.Threads = ComparisonThreads > 0 ? ComparisonThreads : Study.DefaultThreads;
                var batch = study.Batch();
                pendingRun = new ComparisonRun
                {
                    Model = model, Replications = study.Replications, BaseSeed = baseSeed,
                    Horizon = model.MaxSimulationTime, WarmUp = model.WarmupTime,
                };
                comparisonDone = 0;
                comparisonTotal = (int)Math.Min(int.MaxValue, study.RunCount);
                comparisonCancel = new CancellationTokenSource();
                var token = comparisonCancel.Token;
                if (simClock.SimOn && !simClock.SimPaused) { simClock.PauseSim(); pausedForComparison = true; }
                comparisonWatch.Restart();
                comparison = Task.Run(() => batch.Run(token, (done, total) =>
                {
                    Interlocked.Exchange(ref comparisonDone, done);
                    Interlocked.Exchange(ref comparisonTotal, total);
                }));
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException || e is StudyTooLargeException)
            {
                comparisonFailure = e.Message;
            }
            RefreshExperimentTabs();
            if (workspace == HudWorkspace.Experiment) BindExperiment();
        }

        /// <summary>Cancels the comparison: the runs in flight finish, the finished ones are kept (marked cancelled).</summary>
        public void CancelComparison()
        {
            if (ComparisonRunning) comparisonCancel?.Cancel();
        }

        /// <summary>Each frame: the progress while the comparison runs, its table when it ends (then the Results workspace).</summary>
        public void UpdateComparison()
        {
            if (comparison == null) return;
            if (!comparison.IsCompleted)
            {
                // the live run stays paused while the comparison runs
                if (simClock != null && simClock.SimOn && !simClock.SimPaused) { simClock.PauseSim(); pausedForComparison = true; }
                if (compareProgress != null) compareProgress.text = ComparisonText();
                return;
            }
            var task = comparison;
            comparison = null;
            comparisonWatch.Stop();
            comparisonCancel?.Dispose();
            comparisonCancel = null;
            var run = pendingRun;
            pendingRun = null;
            try
            {
                if (task.Status == TaskStatus.RanToCompletion && task.Result != null && run != null) Finish(run, task.Result);
                else comparisonFailure = "Comparison failed: " + (task.Exception?.GetBaseException().Message ?? "no result");
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException)
            {
                comparisonFailure = "The comparison's table could not be built: " + e.Message;
            }
            // the live run goes on whatever happened to the comparison
            if (pausedForComparison && simClock != null && simClock.SimPaused) simClock.ResumeSim();
            pausedForComparison = false;
            RefreshExperimentTabs();
            if (ResultsAvailable && comparisonFailure.Length == 0) ShowWorkspace(HudWorkspace.Results);
            else if (workspace == HudWorkspace.Experiment) BindExperiment();
        }

        // the table of an ended comparison; it replaces the previous one
        private void Finish(ComparisonRun run, ResultSet set)
        {
            run.Set = set;
            run.WallSeconds = comparisonWatch.Elapsed.TotalSeconds;
            run.Cancelled = run.Set.Metadata.Any(kv => kv.Key == "cancelled");
            List<KpiDisplay> displays = null;
            try { displays = KpiDisplay.ParseAll(run.Model.KpiDisplay); } catch (FormatException) { }
            var titles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var sc in run.Model.Scenarios ?? new List<ScenarioConfig>())
                if (sc != null && !string.IsNullOrWhiteSpace(sc.Name) && !string.IsNullOrWhiteSpace(sc.Title)) titles[sc.Name] = sc.Title;
            string baseName = (run.Model.Scenarios ?? new List<ScenarioConfig>()).FirstOrDefault(x => x != null && x.Base)?.Name ?? ScenarioComparison.AsBuilt;
            run.Table = ScenarioComparison.Of(run.Set, baseName, displays, titles);
            comparisonRun = run;
            comparisonExportedTo = comparisonNotExported = "";
        }

        /// <summary>Blocks until the comparison's runs end (tests and batch use; the interface polls instead).</summary>
        public bool WaitComparison(int milliseconds)
        {
            var task = comparison;
            if (task == null) return true;
            try { return task.Wait(milliseconds); }
            catch (AggregateException) { return true; }
        }

        /// <summary>The comparison's progress: runs done of all, the time left.</summary>
        public (int done, int total) ComparisonProgress => (Volatile.Read(ref comparisonDone), Volatile.Read(ref comparisonTotal));

        private string ComparisonText()
        {
            if (ComparisonRunning)
            {
                var (done, total) = ComparisonProgress;
                string eta = "";
                if (done > 0 && total > done)
                    eta = " · about " + Seconds(comparisonWatch.Elapsed.TotalSeconds / done * (total - done)) + " left";
                return $"Run {done} / {total}{eta}" + (comparisonCancel != null && comparisonCancel.IsCancellationRequested ? " · cancelling…" : "");
            }
            if (comparisonFailure.Length > 0) return comparisonFailure;
            var r = comparisonRun;
            if (r?.Set == null) return "";
            return $"Done: {r.Set.Runs.Count} runs in {Seconds(r.WallSeconds)}" + (r.Cancelled ? " (cancelled)" : "");
        }

        private static string Seconds(double s)
            => s >= 3600 ? (s / 3600).ToString("0.#", CultureInfo.InvariantCulture) + " h"
             : s >= 60 ? (s / 60).ToString("0.#", CultureInfo.InvariantCulture) + " min"
             : s.ToString("0.#", CultureInfo.InvariantCulture) + " s";

        // ── the Results workspace ────────────────────────────────────────────

        private void BuildResultsWorkspace()
        {
            resultsLayer = new VisualElement { name = "results" };
            resultsLayer.AddToClassList("sl-layer");
            resultsLayer.AddToClassList("sl-dimlayer");
            var scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal) { name = "results-scroll" };
            scroll.AddToClassList("sl-expws");
            resultsBox = Box("results-table");
            resultsBox.AddToClassList("sl-sect");
            scroll.Add(resultsBox);
            resultsLayer.Add(scroll);
            root.Insert(root.IndexOf(topBar), resultsLayer);
            resultsLayer.style.display = DisplayStyle.None;
        }

        private void BindResults()
        {
            if (resultsBox == null) return;
            resultsBox.Clear();
            var r = comparisonRun;
            if (r?.Table == null) { resultsBox.Add(Text("Run a comparison from Experiment.", "sl-empty")); return; }
            var t = r.Table;
            resultsBox.Add(Header("Comparison", $"{t.Scenarios.Count} scenarios"));
            resultsBox.Add(Text($"{r.Replications} replications · base seed {r.BaseSeed} · horizon {DurationText(r.Horizon)} · warm-up {DurationText(r.WarmUp)} · " +
                                $"ran in {Seconds(r.WallSeconds)}" + (r.Cancelled ? " · cancelled: the finished runs only" : ""), "sl-dim"));
            resultsBox.Add(Text($"Mean ± half-width of the {(t.Confidence * 100).ToString("0", CultureInfo.InvariantCulture)} % interval; " +
                                "Δ: the paired difference with the base (same seeds).", "sl-dim"));

            var head = new VisualElement();
            head.AddToClassList("sl-cmp");
            head.AddToClassList("sl-cmp--head");
            head.Add(Text("KPI", "sl-cmp__kpi", "sl-dim"));
            foreach (var sc in t.Scenarios)
            {
                var cell = new VisualElement();
                cell.AddToClassList("sl-cmp__cell");
                cell.Add(Text(sc.Title + (sc.IsBase ? " (base)" : ""), "sl-strong"));
                string runs = sc.FailedRuns > 0 ? $"{sc.Runs - sc.FailedRuns} of {sc.Runs} runs · {sc.FailedRuns} failed" : $"{sc.Runs} runs";
                var note = Text(runs, sc.FailedRuns > 0 ? "sl-cmp__worse" : "sl-cmp__diff");
                if (sc.FailedRuns > 0) note.tooltip = sc.FirstError;
                cell.Add(note);
                head.Add(cell);
            }
            resultsBox.Add(head);

            foreach (var row in t.Rows)
            {
                var line = new VisualElement { name = "cmp-" + row.Metric };
                line.AddToClassList("sl-cmp");
                line.Add(Text(row.Label + (row.Unit.Length > 0 ? $" ({row.Unit})" : ""), "sl-cmp__kpi"));
                foreach (var c in row.Cells)
                {
                    var cell = new VisualElement();
                    cell.AddToClassList("sl-cmp__cell");
                    var mean = Text(c.Text.Length > 0 ? c.Text : "–");
                    mean.EnableInClassList("sl-cmp__better", c.Status == KpiStatus.Good);
                    mean.EnableInClassList("sl-cmp__worse", c.Status == KpiStatus.Bad);
                    cell.Add(mean);
                    if (c.DifferenceText.Length > 0)
                    {
                        string arrow = c.Verdict == ComparisonVerdict.Better ? "▲ " : c.Verdict == ComparisonVerdict.Worse ? "▼ " : "";
                        var diff = Text(arrow + "Δ " + c.DifferenceText + VerdictText(c.Verdict), "sl-cmp__diff");
                        diff.EnableInClassList("sl-cmp__better", c.Verdict == ComparisonVerdict.Better);
                        diff.EnableInClassList("sl-cmp__worse", c.Verdict == ComparisonVerdict.Worse);
                        cell.Add(diff);
                    }
                    line.Add(cell);
                }
                resultsBox.Add(line);
            }

            var actions = new VisualElement();
            actions.AddToClassList("sl-menu__row");
            actions.Add(ButtonLabel("Export Excel", () => ExportComparison(ResultFormats.Excel), "sl-btn"));
            actions.Add(ButtonLabel("Export CSV", () => ExportComparison(ResultFormats.Csv), "sl-btn"));
            actions.Add(ButtonLabel("Open results folder", () => OpenFolder(ResultsOutput.Folder(ResultsOutput.ProjectRoot)), "sl-ghost"));
            actions.Add(ButtonLabel("Back to Experiment", () => ShowWorkspace(HudWorkspace.Experiment), "sl-ghost"));
            resultsBox.Add(actions);
            if (comparisonNotExported.Length > 0) resultsBox.Add(Text("Not exported: " + comparisonNotExported, "sl-dim"));
            if (comparisonExportedTo.Length > 0) resultsBox.Add(Text("Exported to " + comparisonExportedTo, "sl-dim"));
        }

        private static string VerdictText(ComparisonVerdict v)
            => v == ComparisonVerdict.Better ? " · better" : v == ComparisonVerdict.Worse ? " · worse"
             : v == ComparisonVerdict.NoClearDifference ? " · no clear difference" : "";

        private void ExportComparison(ResultFormats format)
        {
            var set = comparisonRun?.Set;
            if (set == null) return;
            try
            {
                var files = ResultsOutput.Export(set, format, ResultsOutput.ProjectRoot);
                comparisonExportedTo = files.Count > 0 ? files[0] : "";
                comparisonNotExported = "";
            }
            catch (Exception e) { comparisonExportedTo = ""; comparisonNotExported = e.Message; Debug.LogWarning("[SimuLean HUD] Export failed: " + e.Message); }
            BindResults();
        }
    }
}
