using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The Experiment workspace: the model's named scenarios and its levers (the experiment records), the selection the user
    // edits and applies to the live run (UnitySimClock.Selection), never mid-run: before the first Run or by Apply and
    // restart. Numbers are read and written in the invariant culture (a player runs in the OS culture).
    public partial class SimHud
    {
        private VisualElement experimentLayer, experimentScenarios, experimentLevers;
        private Label experimentTab, resultsTab, experimentStatus;
        private ExperimentSession experiment;
        private string experimentFailure = "";
        private bool confirmRestart;

        /// <summary>The Experiment workspace's state (the records, the selection being edited and the one applied), or null
        /// when the scene could not be read. Built from the scene the first time it is needed.</summary>
        public ExperimentSession Experiment => EnsureExperiment();

        /// <summary>True when the model offers scenarios or levers (the Experiment and Results tabs are live).</summary>
        public bool HasExperiment => EnsureExperiment()?.HasRecords == true;

        /// <summary>True while the selection cannot change: a comparison or the HUD's headless run is going on.</summary>
        public bool ExperimentLocked => (headless != null && headless.IsRunning) || ComparisonRunning;

        private ExperimentSession EnsureExperiment()
        {
            if (experiment != null || experimentFailure.Length > 0) return experiment;
            try { experiment = new ExperimentSession(HeadlessSceneRun.Extract()); }
            catch (Exception e)
            {
                experimentFailure = e.Message;
                Debug.LogWarning("[SimuLean HUD] The experiment records could not be read: " + e.Message);
            }
            return experiment;
        }

        // the Experiment and Results tabs: live when the model has records, greyed (and collapsed first) otherwise
        private void BuildExperimentTabs(VisualElement tabs)
        {
            experimentTab = ButtonLabel("Experiment", () => { if (HasExperiment) ShowWorkspace(HudWorkspace.Experiment); }, "sl-tab");
            resultsTab = ButtonLabel("Results", () => { if (ResultsAvailable) ShowWorkspace(HudWorkspace.Results); }, "sl-tab");
            tabs.Add(experimentTab);
            tabs.Add(resultsTab);
            // greyed until the first frame reads the scene's records (not while the tree is built: Play's start stays light)
            foreach (var t in new[] { experimentTab, resultsTab }) t.AddToClassList("sl-tab--later");
            laterTabs.Clear();
            laterTabs.Add(experimentTab); laterTabs.Add(resultsTab);
            experimentTabsRead = false;
        }

        private bool experimentTabsRead;

        // the first frame: the tabs from the scene's records
        private void UpdateExperimentTabs()
        {
            if (experimentTabsRead || experimentTab == null) return;
            experimentTabsRead = true;
            RefreshExperimentTabs();
            CollapseTopBar(TopBarLevel);
        }

        private IEnumerable<string> LiveExperimentTabs()
        {
            if (experimentTab != null && !laterTabs.Contains(experimentTab)) yield return "Experiment";
            if (resultsTab != null && !laterTabs.Contains(resultsTab)) yield return "Results";
        }

        private void RefreshExperimentTabs()
        {
            if (experimentTab == null) return;
            experimentTabsRead = true;
            bool exp = HasExperiment, res = ResultsAvailable;
            experimentTab.EnableInClassList("sl-tab--later", !exp);
            experimentTab.tooltip = exp ? "Try the model's scenarios and parameters, and compare them"
                                        : "This model exposes no scenarios or parameters.";
            resultsTab.EnableInClassList("sl-tab--later", !res);
            resultsTab.tooltip = res ? "The comparison of scenarios: means with confidence intervals, differences against the base"
                                     : exp ? "Run a comparison from Experiment." : "This model exposes no scenarios or parameters.";
            laterTabs.Clear();
            if (!exp) laterTabs.Add(experimentTab);
            if (!res) laterTabs.Add(resultsTab);
            // a live tab is never collapsed (the top bar hides only the greyed ones)
            if (exp) Show(experimentTab, true);
            if (res) Show(resultsTab, true);
        }

        private void BuildExperimentWorkspace()
        {
            experimentLayer = new VisualElement { name = "experiment" };
            experimentLayer.AddToClassList("sl-layer");
            experimentLayer.AddToClassList("sl-dimlayer");
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "experiment-scroll" };
            scroll.AddToClassList("sl-expws");
            var grid = new VisualElement { name = "experiment-grid", pickingMode = PickingMode.Ignore };
            grid.AddToClassList("sl-expws__grid");
            experimentScenarios = Box("experiment-scenarios"); experimentScenarios.AddToClassList("sl-expws__scenarios");
            experimentLevers = Box("experiment-levers"); experimentLevers.AddToClassList("sl-expws__levers");
            grid.Add(experimentScenarios); grid.Add(experimentLevers);
            BuildCompareColumn(grid);
            scroll.Add(grid);
            experimentLayer.Add(scroll);
            root.Insert(root.IndexOf(topBar), experimentLayer);
            experimentLayer.style.display = DisplayStyle.None;
        }

        // the columns side by side on a wide screen, stacked on a narrow one (HudLayout.ExperimentColumns)
        private void LayOutExperiment()
        {
            var grid = experimentLayer?.Q("experiment-grid");
            if (grid == null) return;
            var cols = HudLayout.ExperimentColumns(Screen.width > 0 ? Screen.width : 1920);
            grid.EnableInClassList("sl-expws__grid--stacked", cols.Stacked);
            experimentScenarios.style.width = cols.Stacked ? StyleKeyword.Auto : cols.Scenarios;
            if (compareColumn != null) compareColumn.style.width = cols.Stacked ? StyleKeyword.Auto : cols.Compare;
        }

        private void BindExperiment()
        {
            LayOutExperiment();
            BindScenarios();
            BindLevers();
            BindCompare();
        }

        // ── scenarios ────────────────────────────────────────────────────────

        private void BindScenarios()
        {
            experimentScenarios.Clear();
            var s = Experiment;
            if (s == null) { experimentScenarios.Add(Text("The model could not be read: " + experimentFailure, "sl-empty")); return; }
            int n = s.Report.Scenarios.Count;
            experimentScenarios.Add(Header("Scenarios", n == 1 ? "1 scenario" : $"{n} scenarios"));
            bool locked = ExperimentLocked;
            if (s.BaseRecord == null)
                experimentScenarios.Add(ScenarioCard(ScenarioComparison.AsBuilt, "Model as built", "The model as the scene has it: the base of the comparison.",
                                                     true, s.RunsAsBuilt, null, locked));
            foreach (var st in s.Report.Scenarios)
            {
                var sc = st.Scenario;
                bool chosen = !s.RunsAsBuilt && s.ChosenScenario == sc;
                experimentScenarios.Add(ScenarioCard(sc.Name, string.IsNullOrWhiteSpace(sc.Title) ? sc.Name : sc.Title, sc.Description ?? "",
                                                     sc.Base, chosen, st.Ok ? null : string.Join(" ", st.Errors), locked));
            }
            if (n == 0) experimentScenarios.Add(Text("The model has no named scenarios: change its parameters.", "sl-empty"));
        }

        private VisualElement ScenarioCard(string name, string title, string description, bool isBase, bool chosen, string problem, bool locked)
        {
            var card = new VisualElement { name = "scenario-" + name, tooltip = problem ?? "" };
            card.AddToClassList("sl-src");
            card.AddToClassList("sl-scenario");
            card.EnableInClassList("sl-src--sel", chosen);
            card.EnableInClassList("sl-locked", problem != null || locked);
            if (problem == null && !locked)
                card.RegisterCallback<ClickEvent>(_ => { Experiment.ChooseScenario(name); confirmRestart = false; BindExperiment(); });
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("sl-src__head");
            head.Add(Text(chosen ? "◉" : "○", "sl-scenario__radio"));
            head.Add(Text(title, "sl-strong", "sl-scenario__title"));
            if (isBase) head.Add(Text("base", "sl-kind"));
            card.Add(head);
            if (description.Length > 0) card.Add(Text(description, "sl-src__origin"));
            if (problem != null) card.Add(Text("⚠ " + problem, "sl-src__warn"));
            else
            {
                var compare = new Toggle("Compare") { value = Experiment.Compared.Contains(name) };
                compare.AddToClassList("sl-check");
                compare.SetEnabled(!locked);
                // the toggle's click must not choose the scenario too
                compare.RegisterCallback<ClickEvent>(e => e.StopPropagation());
                compare.RegisterValueChangedCallback(e =>
                {
                    if (e.newValue) Experiment.Compared.Add(name); else Experiment.Compared.Remove(name);
                    BindCompare();
                });
                card.Add(compare);
            }
            return card;
        }

        // ── levers ───────────────────────────────────────────────────────────

        private void BindLevers()
        {
            experimentLevers.Clear();
            var s = Experiment;
            if (s == null) return;
            experimentLevers.Add(Header("Parameters", s.Report.Levers.Count == 1 ? "1 parameter" : $"{s.Report.Levers.Count} parameters"));
            experimentStatus = Text("", "sl-strong", "sl-expws__status");
            experimentLevers.Add(experimentStatus);
            experimentLevers.Add(ApplyRow());
            bool locked = ExperimentLocked;
            if (s.Report.Levers.Count == 0) experimentLevers.Add(Text("The model has no parameters to change: choose a scenario.", "sl-empty"));
            foreach (var group in s.Report.Levers.GroupBy(l => l.Lever?.Group ?? ""))
            {
                if (group.Key.Length > 0) experimentLevers.Add(Text(group.Key, "sl-menu__title"));
                foreach (var lever in group) experimentLevers.Add(LeverRow(lever, locked));
            }
            BindExperimentStatus();
        }

        private void BindExperimentStatus()
        {
            var s = Experiment;
            if (experimentStatus == null || s == null) return;
            experimentStatus.text = "Current: " + s.Describe();
        }

        private VisualElement ApplyRow()
        {
            var s = Experiment;
            var row = new VisualElement { name = "experiment-apply" };
            row.AddToClassList("sl-menu__row");
            bool started = simClock != null && (simClock.SimStarted || simClock.SimOn);
            bool locked = ExperimentLocked;
            string label = !started ? "Apply" : confirmRestart ? "Discard this run and restart?" : "Apply and restart";
            var apply = ButtonLabel(label, ApplyExperiment, "sl-btn",
                                    started ? "Rebuilds the model with this selection and starts the run again (the run going on is discarded)"
                                            : "The next Run builds the model with this selection");
            apply.AddToClassList("sl-primary");
            apply.name = "experiment-apply-button";
            bool can = !locked && s.Pending;
            apply.EnableInClassList("sl-locked", !can);
            row.Add(apply);
            var discard = ButtonLabel("Discard changes", () => { if (ExperimentLocked) return; Experiment.Discard(); confirmRestart = false; BindExperiment(); }, "sl-ghost");
            discard.EnableInClassList("sl-locked", locked || !s.Pending);
            row.Add(discard);
            string note = locked ? (ComparisonRunning ? "Locked while the comparison runs." : "Locked while the headless run goes on.")
                        : s.Pending ? (started ? "Pending: applies when the run restarts." : "Applies when the model runs.")
                        : "The live run uses this selection.";
            var noteLabel = Text(note, "sl-dim");
            noteLabel.name = "experiment-note";
            var box = new VisualElement();
            box.Add(row);
            box.Add(noteLabel);
            return box;
        }

        /// <summary>Applies the edited selection to the live run: before the first Run, the next Run builds with it; after,
        /// the run going on is discarded and started again (a second click confirms). Nothing changes mid-run.</summary>
        public void ApplyExperiment()
        {
            var s = Experiment;
            if (s == null || ExperimentLocked || !s.Pending || simClock == null) return;
            bool started = simClock.SimStarted || simClock.SimOn;
            if (started && !confirmRestart) { confirmRestart = true; BindLevers(); return; }
            confirmRestart = false;
            simClock.Selection = s.Apply();
            if (started)
            {
                if (HeadlessActive) BackToLive();
                simClock.StopSimulation();
                simClock.RunSimulation();
            }
            BindExperiment();
        }

        private VisualElement LeverRow(LeverStatus lever, bool locked)
        {
            var s = Experiment;
            string path = lever.Lever?.Path ?? lever.Record;
            var row = new VisualElement { name = "lever-" + path };
            row.AddToClassList("sl-lever");
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("sl-lever__head");
            var label = Text(lever.Lever?.Label ?? path, "sl-lever__label");
            head.Add(label);
            row.Add(head);
            if (!lever.Ok)
            {
                row.AddToClassList("sl-locked");
                row.tooltip = string.Join(" ", lever.Errors);
                row.Add(Text("⚠ " + string.Join(" ", lever.Errors), "sl-src__warn"));
                return row;
            }
            bool changed = s.Changed(path);
            if (changed)
            {
                head.Add(Text("●", "sl-lever__changed"));
                var reset = ButtonLabel("↺", () => { if (ExperimentLocked) return; s.ResetLever(path); BindLevers(); }, "sl-ghost",
                                        "Back to the scenario's value (" + s.ScenarioValue(path) + ")");
                reset.AddToClassList("sl-lever__reset");
                head.Add(reset);
            }
            var problemLabel = Text("", "sl-src__warn");
            problemLabel.style.display = DisplayStyle.None;
            void Set(string value)
            {
                if (ExperimentLocked) { BindLevers(); return; }
                try { s.SetLever(path, value); confirmRestart = false; BindLevers(); }
                catch (ArgumentException e) { problemLabel.text = "⚠ " + e.Message; problemLabel.style.display = DisplayStyle.Flex; }
            }
            var control = new VisualElement();
            control.AddToClassList("sl-lever__control");
            string value = s.Value(path) ?? "";
            switch (lever.Kind)
            {
                case LeverKind.Number: AddNumberControl(control, lever, value, Set); break;
                case LeverKind.Choice:
                case LeverKind.DataSet: AddChoiceControl(control, lever, value, Set); break;
                default:
                    control.Add(Text(TableLeverText(lever), "sl-dim"));
                    control.Add(ButtonLabel("Open Data", () => ShowWorkspace(HudWorkspace.Data), "sl-ghost"));
                    break;
            }
            if (lever.Kind == LeverKind.Number && lever.Lever.Unit.Length > 0) control.Add(Text(lever.Lever.Unit, "sl-dim", "sl-lever__unit"));
            control.SetEnabled(!locked);
            row.Add(control);
            string scenarioValue = s.ScenarioValue(path), baseValue = s.BaseValue(path);
            row.Add(Text(changed ? $"Scenario: {scenarioValue}" + (baseValue != scenarioValue ? $" · model: {baseValue}" : "")
                                 : baseValue != null && baseValue != value ? $"Model: {baseValue}" : "", "sl-lever__base"));
            row.Add(problemLabel);
            return row;
        }

        private string TableLeverText(LeverStatus lever)
        {
            string table = lever.Lever.Path.Substring("data:".Length).Trim();
            return Experiment.Draft.Tables.TryGetValue(table, out var t) ? t.Origin : "Bundled with the model: load or replace it in Data.";
        }

        // a number: a field (invariant culture) and, with a range, a slider moving by the lever's step
        private void AddNumberControl(VisualElement control, LeverStatus lever, string value, Action<string> set)
        {
            var field = new TextField { value = value };
            field.AddToClassList("sl-field");
            field.style.width = 80;
            field.RegisterCallback<FocusOutEvent>(_ => { if (field.value != value) set(field.value); });
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { set(field.value); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            control.Add(field);
            double min = lever.Lever.Min, max = lever.Lever.Max, step = lever.Step;
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v);
            var slider = new Slider((float)min, (float)max) { value = (float)Math.Max(min, Math.Min(max, v)) };
            slider.AddToClassList("sl-slider");
            slider.AddToClassList("sl-lever__slider");
            // the value is set when the drag ends (a release on the slider or anywhere after a capture), once
            string committed = value;
            void Commit()
            {
                string snapped = LeverRecord.Fmt(Snap(slider.value, min, max, step));
                if (snapped == committed) return;
                committed = snapped;
                set(snapped);
            }
            slider.RegisterCallback<PointerUpEvent>(_ => Commit(), TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerCaptureOutEvent>(_ => Commit(), TrickleDown.TrickleDown);
            slider.RegisterValueChangedCallback(e => field.SetValueWithoutNotify(LeverRecord.Fmt(Snap(e.newValue, min, max, step))));
            control.Add(slider);
        }

        /// <summary>A slider's value on the lever's grid: min + k × step (a continuous lever: a hundredth of its span's order), within
        /// [min, max].</summary>
        public static double Snap(double v, double min, double max, double step)
        {
            if (double.IsNaN(step) || step <= 0)
            {
                double span = max - min;
                double unit = span > 0 ? Math.Pow(10, Math.Floor(Math.Log10(span)) - 2) : 1;
                v = Math.Round(v / unit) * unit;
            }
            else v = min + Math.Round((v - min) / step) * step;
            v = Math.Round(v, 10);
            return Math.Max(min, Math.Min(max, v));
        }

        // a choice or a data set: buttons side by side (up to four short options), else a drop-down
        private void AddChoiceControl(VisualElement control, LeverStatus lever, string value, Action<string> set)
        {
            var options = lever.Options.ToList();
            if (options.Count <= 4 && options.Sum(o => o.Length) <= 40)
            {
                var group = new VisualElement();
                group.AddToClassList("sl-group");
                foreach (string o in options)
                {
                    string option = o;
                    var b = ButtonLabel(OptionText(option), () => set(option));
                    b.EnableInClassList("sl-btn--on", string.Equals(option, value, StringComparison.OrdinalIgnoreCase));
                    group.Add(b);
                }
                control.Add(group);
                return;
            }
            int now = options.FindIndex(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase));
            // a value that is not among the options is what would run: the first option in its place would say another
            if (now < 0) { now = options.Count; options.Add(value); }
            var drop = new DropdownField(options, now);
            drop.AddToClassList("sl-field");
            drop.style.width = 220;
            drop.RegisterValueChangedCallback(e => set(e.newValue));
            control.Add(drop);
        }

        private static string OptionText(string option) => option == "true" ? "Yes" : option == "false" ? "No" : option;
    }
}
