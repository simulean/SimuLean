using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Results;
using SimuLean.Results.Live;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The run settings menu (opened from the clock): speed, horizon, warm-up, and a headless run of the scene whose
    // results the panels show.
    public partial class SimHud
    {
        private HeadlessSceneRun headless;
        private SimulationConfig headlessConfig;
        private bool showingHeadless, pausedForHeadless;
        private Label headlessStatus;
        private string exportedTo = "", exportFailure = "", headlessFailure = "";

        private static readonly (string name, double seconds)[] Units = { ("s", 1), ("min", 60), ("h", 3600), ("d", 86400) };

        private double UnitSeconds => simClock != null && simClock.TimeUnitSeconds > 0 ? simClock.TimeUnitSeconds : 1;
        private bool Dated => !string.IsNullOrWhiteSpace(simClock.StartDateTime) && SimCalendar.TryParseDate(simClock.StartDateTime, out _);

        /// <summary>True while a headless run is going on or its results are shown in the panels.</summary>
        public bool HeadlessActive => (headless != null && headless.IsRunning) || showingHeadless;

        /// <summary>Opens the run settings menu (what a click on the clock does).</summary>
        public void OpenRunSettings() => OpenMenu(BuildRunMenu);

        /// <summary>Starts a headless run of the scene; its results replace the live ones in the panels when it ends.</summary>
        public void RunHeadless() => StartHeadless();

        private void BuildRunMenu(VisualElement m)
        {
            // ── speed ──
            m.Add(Text("Speed", "sl-menu__title"));
            var speedValue = Text("×" + FormatScale(simClock.TimeScale), "sl-strong");
            var slider = new Slider(-1, 5) { value = (float)Math.Log10(Math.Max(0.1, simClock.TimeScale)) };
            slider.AddToClassList("sl-slider");
            slider.RegisterValueChangedCallback(e =>
            {
                double v = Nice(Math.Pow(10, e.newValue));
                simClock.TimeScale = v;
                speedValue.text = "×" + FormatScale(v);
            });
            var speedRow = new VisualElement();
            speedRow.AddToClassList("sl-menu__row");
            speedRow.Add(slider);
            speedRow.Add(speedValue);
            m.Add(speedRow);
            m.Add(Text("Model time per real second; the ×N buttons in the bar are presets.", "sl-dim"));

            // ── horizon ──
            m.Add(Text("Run length", "sl-menu__title"));
            if (Dated)
            {
                simClock.TryGetModelStart(out DateTime start);
                DateTime end = start.AddSeconds(simClock.MaxTime * UnitSeconds);
                var endField = new TextField { value = end.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
                endField.AddToClassList("sl-field");
                endField.style.width = 150;
                var applyEnd = ButtonLabel("Apply", () =>
                {
                    if (SimCalendar.TryParseDate(endField.value, out DateTime e) && e > start)
                    { SetRunLength((e - start).TotalSeconds / UnitSeconds); RefreshMenus(); }
                    else endField.value = end.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                });
                m.Add(MenuRow("Ends at", Row(endField, applyEnd)));
                m.Add(Text("Starts " + start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " +
                           DurationText(simClock.MaxTime), "sl-dim"));
            }
            else m.Add(MenuRow("Length", DurationEditor(simClock.MaxTime, v => { SetRunLength(v); RefreshMenus(); })));
            if (simClock.SimOn) m.Add(Text("Applies now: a length shorter than the time reached ends the run there.", "sl-dim"));

            // ── warm-up ──
            m.Add(Text("Warm-up", "sl-menu__title"));
            m.Add(MenuRow("Length", DurationEditor(simClock.WarmupTime, v => { simClock.WarmupTime = Math.Max(0, v); RefreshMenus(); })));
            m.Add(Text(simClock.SimStarted || simClock.SimOn
                ? "Statistics of this run were reset at its own warm-up: a change applies from the next run."
                : "Statistics are reset at the end of the warm-up (0 = none).", "sl-dim"));

            // ── headless ──
            m.Add(Text("Headless run", "sl-menu__title"));
            m.Add(Text("Runs the scene's model to the end on a worker thread, without the 3D view (much faster); the panels then " +
                       "show its results. The scene does not move meanwhile.", "sl-dim"));
            var actions = new VisualElement();
            actions.AddToClassList("sl-menu__row");
            if (headless != null && headless.IsRunning) actions.Add(ButtonLabel("Cancel", () => { headless.Cancel(); RefreshMenus(); }));
            else actions.Add(ButtonLabel("Run headless", StartHeadless, "sl-ghost"));
            if (showingHeadless)
            {
                actions.Add(ButtonLabel("Export (Excel)", ExportHeadless, tooltip: "Write the run's results to the project's results folder"));
                actions.Add(ButtonLabel("Back to live", BackToLive));
            }
            m.Add(actions);
            headlessStatus = Text(HeadlessText(), "sl-dim");
            m.Add(headlessStatus);
        }

        // a length shorter than the time a run has reached ends it there: the clock never moves back
        private void SetRunLength(double modelTime)
        {
            double reached = (simClock.SimOn || simClock.SimStarted) && simClock.clock != null ? simClock.clock.GetSimulationTime() : 0;
            simClock.MaxTime = Math.Max(Math.Max(0, modelTime), reached);
        }

        private VisualElement Row(params VisualElement[] items)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            foreach (var i in items) r.Add(i);
            return r;
        }

        // a duration typed as a number and a unit, converted to model time units
        private VisualElement DurationEditor(double modelTime, Action<double> apply)
        {
            double seconds = modelTime * UnitSeconds;
            int unit = 0;
            for (int i = Units.Length - 1; i >= 0; i--)
                if (seconds >= Units[i].seconds && Math.Abs(seconds / Units[i].seconds - Math.Round(seconds / Units[i].seconds, 2)) < 1e-9) { unit = i; break; }
            var field = new TextField { value = (seconds / Units[unit].seconds).ToString("0.##", CultureInfo.InvariantCulture) };
            field.AddToClassList("sl-field");
            field.style.width = 70;
            int chosen = unit;
            var units = new VisualElement();
            units.AddToClassList("sl-group");
            var labels = new List<Label>();
            for (int i = 0; i < Units.Length; i++)
            {
                int index = i;
                var b = ButtonLabel(Units[i].name, () => { chosen = index; for (int k = 0; k < labels.Count; k++) labels[k].EnableInClassList("sl-btn--on", k == index); });
                b.EnableInClassList("sl-btn--on", i == unit);
                labels.Add(b);
                units.Add(b);
            }
            var applyButton = ButtonLabel("Apply", () =>
            {
                if (double.TryParse(field.value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0)
                    apply(v * Units[chosen].seconds / UnitSeconds);
            });
            return Row(field, units, applyButton);
        }

        private string DurationText(double modelTime)
        {
            double s = modelTime * UnitSeconds;
            return s >= 86400 ? (s / 86400).ToString("0.##", CultureInfo.InvariantCulture) + " d"
                 : s >= 3600 ? (s / 3600).ToString("0.##", CultureInfo.InvariantCulture) + " h"
                 : s >= 60 ? (s / 60).ToString("0.##", CultureInfo.InvariantCulture) + " min" : s.ToString("0.##", CultureInfo.InvariantCulture) + " s";
        }

        // 1, 2, 5 × 10^n: speeds people can read
        private static double Nice(double v)
        {
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double m = v / p;
            return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p;
        }

        // ── headless run ─────────────────────────────────────────────────────

        private void StartHeadless()
        {
            if ((headless != null && headless.IsRunning) || ComparisonRunning) return;
            try
            {
                headlessConfig = simClock.ExtractWithSelection();   // the model as the next run would build it (the user's selection)
                if (simClock.SimOn && !simClock.SimPaused) { simClock.PauseSim(); pausedForHeadless = true; }
                headless = HeadlessSceneRun.Start(headlessConfig, simClock.SeriesInterval, false);
                showingHeadless = false;
                exportedTo = exportFailure = ""; headlessFailure = "";
            }
            catch (Exception e) { headless = null; headlessFailure = "Not started: " + e.Message; Debug.LogWarning("[SimuLean HUD] Headless run not started: " + e.Message); }
            RefreshMenus();
        }

        // each frame: progress while it runs, its results in the panels when it ends
        private void UpdateHeadless()
        {
            if (headless == null) return;
            if (headlessStatus != null) headlessStatus.text = HeadlessText();
            if (headless.IsRunning || showingHeadless) return;
            if (headless.State == HeadlessSceneRun.RunState.Finished && headless.Results != null)
            {
                List<KpiDisplay> displays = null;
                try { displays = KpiDisplay.ParseAll(headlessConfig.KpiDisplay); } catch (FormatException) { }
                var q = SimuLean.Headless.HudQueries.FromConfig(headlessConfig);
                q.TopStations = Math.Max(profile.topStations, ListedRows); q.TopQueues = Math.Max(profile.topQueues, ListedRows);
                q.MaxTiles = profile.StripTiles;
                q.PinnedKpis = new List<string>(profile.pinnedKpis);
                q.PinnedElements = new HashSet<string>(profile.pinnedElements);
                Show(LiveSummary.From(headless.Results, displays, q));
                showingHeadless = true;
            }
            else   // failed or cancelled: back to the live run, the reason kept for the status line
            {
                headlessFailure = headless.State == HeadlessSceneRun.RunState.Failed ? "Failed: " + headless.Error?.Message : "Cancelled";
                headless = null;
                ResumeAfterHeadless();
            }
            RefreshMenus();
        }

        private string HeadlessText()
        {
            if (headless == null) return headlessFailure;
            switch (headless.State)
            {
                case HeadlessSceneRun.RunState.Running:
                    return $"Running in the {headless.RanIn} · " + (headless.Progress * 100).ToString("0", CultureInfo.InvariantCulture) + $" % · ×{FormatScale(headless.EffectiveSpeed)} real time";
                case HeadlessSceneRun.RunState.Finished:
                    return "Done in " + headless.WallSeconds.ToString("0.0", CultureInfo.InvariantCulture) + $" s ({headless.RanIn}) · seed {headless.Results?.Info.Seed}" +
                           (exportedTo.Length > 0 ? " · exported to " + exportedTo : exportFailure.Length > 0 ? " · not exported: " + exportFailure : "");
                case HeadlessSceneRun.RunState.Failed: return "Failed: " + headless.Error?.Message;
                default: return "Cancelled";
            }
        }

        private void ExportHeadless()
        {
            if (headless?.ResultSet == null) return;
            try
            {
                var files = ResultsOutput.Export(headless.ResultSet, ResultFormats.Excel, ResultsOutput.ProjectRoot);
                exportedTo = files.Count > 0 ? files[0] : "";
                exportFailure = "";
            }
            catch (Exception e) { exportedTo = ""; exportFailure = e.Message; Debug.LogWarning("[SimuLean HUD] Export failed: " + e.Message); }
            RefreshMenus();
        }

        private void BackToLive()
        {
            showingHeadless = false;
            headless = null;
            ResumeAfterHeadless();
            nextRefresh = 0;
            if (simClock.Model == null) BindEmpty();
            RefreshMenus();
        }

        /// <summary>The live run starts again (Run, Restart): the panels go back to it.</summary>
        private void EndHeadlessView()
        {
            if (headless != null && headless.IsRunning) headless.Cancel();
            headless = null;
            showingHeadless = false;
            pausedForHeadless = false;
            nextRefresh = 0;
        }

        private void ResumeAfterHeadless()
        {
            if (pausedForHeadless && simClock.SimPaused) simClock.ResumeSim();
            pausedForHeadless = false;
        }
    }
}
