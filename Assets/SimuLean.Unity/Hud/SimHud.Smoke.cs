using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SimuLean.Unity
{
    // The unattended check of a player build (or of Play), asked for on the command line:
    // <c>Model.exe -simulean-smoke [seconds] -logFile run.log</c>. The live run goes on for the given real seconds
    // (default 10) with the HUD bound to it, then the HUD's headless run runs, its results are shown and exported, and
    // the application quits: exit code 0 when the export file exists, 1 otherwise (each step logged "[SimuLean smoke]").
    // With <c>-simulean-smoke-shot folder</c> it first captures the Data workspace (and Experiment, for a model with
    // records) as PNG files there: how its texts wrap in a player, where UI Toolkit has no ICU line-breaking data.
    // It drives the same methods as the HUD's buttons and adds nothing to the scene.
    public partial class SimHud
    {
        private enum SmokeStep { Off, Live, Headless, Shots, Done }

        private SmokeStep smokeStep = SmokeStep.Off;
        private float smokeLiveSeconds, smokeStepStart;
        private string smokeShots, smokeExport;
        private int smokeShot;
        private const float SmokeTimeoutSeconds = 600, SmokeBindSeconds = 60;

        private void ReadSmokeArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.FindIndex(args, a => string.Equals(a, "-simulean-smoke", StringComparison.OrdinalIgnoreCase));
            if (i < 0 || ForVideo || smokeStep != SmokeStep.Off) return;   // once per application, a re-enabled HUD goes on
            smokeLiveSeconds = i + 1 < args.Length && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s >= 0 ? s : 10;
            int k = Array.FindIndex(args, a => string.Equals(a, "-simulean-smoke-shot", StringComparison.OrdinalIgnoreCase));
            smokeShots = k >= 0 && k + 1 < args.Length ? args[k + 1] : null;
            smokeStep = SmokeStep.Live;
            smokeStepStart = Time.unscaledTime;
            Debug.Log($"[SimuLean smoke] start: live run for {smokeLiveSeconds:0.#} s, then the HUD's headless run and its export; root {ResultsOutput.ProjectRoot}");
            if (simClock == null) EndSmoke(false, "the HUD has no clock");   // Update would never drive the check
        }

        private void UpdateSmoke()
        {
            if (smokeStep == SmokeStep.Off || smokeStep == SmokeStep.Done) return;
            float elapsed = Time.unscaledTime - smokeStepStart;
            switch (smokeStep)
            {
                case SmokeStep.Live:
                    if (elapsed < smokeLiveSeconds) return;
                    // the HUD binds its summary a few frames after the model: wait for both, up to a minute
                    if ((simClock.Model == null || Summary == null) && elapsed < smokeLiveSeconds + SmokeBindSeconds) return;
                    Debug.Log($"[SimuLean smoke] live: model {(simClock.Model != null ? "built" : "NOT built")}, sim time {simClock.ViewTime:0.##}, " +
                              $"HUD summary {(Summary != null ? "bound" : "NOT bound")}");
                    if (simClock.Model == null || Summary == null) { EndSmoke(false, "the live run or the HUD did not start"); return; }
                    StartHeadless();
                    if (headless == null) { EndSmoke(false, "the headless run did not start"); return; }
                    smokeStep = SmokeStep.Headless;
                    smokeStepStart = Time.unscaledTime;
                    return;
                case SmokeStep.Headless:
                    if (headless == null) { EndSmoke(false, "headless run: " + headlessFailure); return; }
                    if (headless.IsRunning || !showingHeadless)
                    {
                        if (elapsed > SmokeTimeoutSeconds) EndSmoke(false, "the headless run did not end in time");
                        return;
                    }
                    Debug.Log($"[SimuLean smoke] headless: {HeadlessText()}");
                    ExportHeadless();
                    smokeExport = exportedTo;
                    if (smokeShots == null) { EndSmokeWithExport(); return; }
                    Directory.CreateDirectory(smokeShots);
                    smokeShot = 0;
                    smokeStep = SmokeStep.Shots;
                    smokeStepStart = Time.unscaledTime;
                    ShowWorkspace(HudWorkspace.Data);
                    return;
                case SmokeStep.Shots:
                    // each step a second apart: the layout settles before a capture, a capture is written before the next
                    if (elapsed < 1f) return;
                    smokeStepStart = Time.unscaledTime;
                    switch (smokeShot++)
                    {
                        case 0: SmokeCapture("data"); return;
                        case 1: if (HasExperiment) ShowWorkspace(HudWorkspace.Experiment); else smokeShot = 3; return;
                        case 2: SmokeCapture("experiment"); return;
                        default: ShowWorkspace(HudWorkspace.Run); EndSmokeWithExport(); return;
                    }
            }
        }

        private void SmokeCapture(string name)
        {
            string file = Path.Combine(smokeShots, "smoke_" + name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log("[SimuLean smoke] captured " + file);
        }

        private void EndSmokeWithExport()
        {
            bool exported = !string.IsNullOrEmpty(smokeExport) && File.Exists(smokeExport);
            EndSmoke(exported, exported ? "exported to " + smokeExport : "no export file");
        }

        private void EndSmoke(bool passed, string detail)
        {
            smokeStep = SmokeStep.Done;
            if (passed) Debug.Log("[SimuLean smoke] PASSED: " + detail);
            else Debug.LogError("[SimuLean smoke] FAILED: " + detail);
            if (Application.isEditor) return;
            Application.Quit(passed ? 0 : 1);
        }
    }
}
