using System;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Drives a scene run's clock to a model time, a frame at a time: the paced loop (double-precision anchors; the legacy
    /// float timer stalled at tiny speeds) at a speed that covers the remaining gap in about a second, never past it in a
    /// frame. The clock's driving settings (speed, frame budget, maximum speed) are kept from the first step and given back
    /// by <see cref="Restore"/>; once the user changes the speed (<see cref="UserSpeed"/>) the approach keeps the user's
    /// speed instead of setting its own, down to the gap's speed in its last real second. Shared by the <see cref="SimRecorder"/> (to its start date) and the editor's checks of the
    /// views at a model time. It only sets the clock's speed: no event scheduled, nothing in the model changed.
    /// </summary>
    public sealed class ClockApproach
    {
        /// <summary>Real seconds without progress after which the approach gives up (a paused run, a run that did not start).</summary>
        public const float Timeout = 30f;

        /// <summary>A target this close (model time) is reached.</summary>
        public const double Tolerance = 1e-3;

        public enum Step { Going, Reached, Failed }

        /// <summary>True while an approach drives a clock (a <see cref="SimSpeedProfile"/> waits).</summary>
        public static bool Driving => driving > 0;
        private static int driving;

        /// <summary>Why the last step failed (null when it did not).</summary>
        public string Error { get; private set; }

        /// <summary>The clock's speed before the approach changed it (valid once <see cref="Save"/> ran).</summary>
        public double SavedTimeScale { get; private set; }

        private bool saved, going;
        private float savedFrameBudget;
        private bool savedFastAsPossible;
        private double lastTime = double.NaN;
        private float stalledFor;

        /// <summary>One frame towards <paramref name="target"/>: <see cref="Step.Reached"/> once the clock is within
        /// <see cref="Tolerance"/> of it, <see cref="Step.Failed"/> (with <see cref="Error"/>) when it is after the run's end,
        /// the run ended first, or the clock did not move for <see cref="Timeout"/> real seconds. <paramref name="what"/>
        /// names the target in the error ("the start date"). Called after the clock's frame (a component's
        /// <c>LateUpdate</c>), the speed is set every frame; with <paramref name="ramp"/> — called before it, e.g. from an
        /// editor tick, when setting the speed every frame would re-anchor the paced loop just before it advances and
        /// barely move the clock — the speed set covers the gap in a real second and is set again once half of it is
        /// covered (a frame longer than half a second may pass the target a little: the moment reached is the clock's).</summary>
        public Step Toward(UnitySimClock sim, double target, string what, float unscaledDeltaTime, bool ramp = false)
        {
            double now = sim.clock.GetSimulationTime();
            double gap = target - now;
            if (gap <= Tolerance) { Stop(); return Step.Reached; }
            if (target > sim.MaxTime + 1e-9) return Fail($"{what} (t = {target:0.##}) is after the end of the run (t = {sim.MaxTime:0.##})");
            if (sim.SimStarted && !sim.SimOn) return Fail($"the run ended before {what}");
            stalledFor = !double.IsNaN(lastTime) && now <= lastTime ? stalledFor + unscaledDeltaTime : 0f;
            lastTime = now;
            if (stalledFor > Timeout)
                return Fail(sim.SimStarted ? $"the run does not advance (paused?) before {what}" : "the run did not start (Auto Start On Play off?)");
            // a speed set by neither this approach nor another one: the user changed it (the HUD's buttons and slider, the
            // + / − keys). The user's speed wins, so the controls apply at once: the approach goes on to its moment at that
            // speed and gives it back (Restore, the take's speed). Only within a real second of the moment does it set the
            // gap's speed again, lower than the user's, so a frame still never passes the moment.
            double current = sim.TimeScale;
            if (going && !double.IsNaN(lastSet) && !Same(current, lastSet) && !Same(current, lastDriven))
            {
                UserSpeed = true;
                SavedTimeScale = current;
                lastSet = current;
                rampGap = double.NaN;
            }
            if (UserSpeed && gap >= SavedTimeScale) return Step.Going;
            if (ramp && going && !double.IsNaN(rampGap) && gap > rampGap * 0.5) return Step.Going;
            Drive(sim, gap);
            rampGap = gap;
            return Step.Going;
        }

        // the gap when the ramp's speed was last set
        private double rampGap = double.NaN;

        // the speed this approach set last (NaN: none yet), and the one any approach set last (two may drive one clock: an
        // editor check of the views while a Recorder approaches its start)
        private double lastSet = double.NaN;
        private static double lastDriven = double.NaN;

        private static bool Same(double a, double b) => !double.IsNaN(b) && Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Abs(b));

        /// <summary>True once the user changed the clock's speed during the approach: the approach keeps it (until within a
        /// real second of its moment), and <see cref="SavedTimeScale"/> becomes the user's speed (given back by
        /// <see cref="Restore"/>, a take's speed).</summary>
        public bool UserSpeed { get; private set; }

        /// <summary>Runs the clock at <paramref name="speed"/> (model time per real second) on the paced loop, its driving
        /// settings kept for <see cref="Restore"/>.</summary>
        public void Drive(UnitySimClock sim, double speed)
        {
            Save(sim);
            if (!going) { going = true; driving++; }
            sim.RunAsFastAsPossible = false;
            if (sim.FrameBudgetMs <= 0) sim.FrameBudgetMs = 40f;
            sim.TimeScale = Math.Max(1e-6, speed);
            lastSet = lastDriven = sim.TimeScale;
        }

        /// <summary>The run's model time now advances: the stall timer restarts (a run resumed after a pause).</summary>
        public void Resume()
        {
            lastTime = double.NaN;
            stalledFor = 0f;
        }

        /// <summary>Keeps the clock's driving settings (once: later calls keep the first ones) for <see cref="Restore"/>.</summary>
        public void Save(UnitySimClock sim)
        {
            if (saved || sim == null) return;
            saved = true;
            UserSpeed = false;
            SavedTimeScale = sim.TimeScale;
            savedFrameBudget = sim.FrameBudgetMs;
            savedFastAsPossible = sim.RunAsFastAsPossible;
        }

        /// <summary>Gives the clock its driving settings back (nothing when none were kept).</summary>
        public void Restore(UnitySimClock sim)
        {
            Stop();
            if (!saved || sim == null) return;
            saved = false;
            sim.RunAsFastAsPossible = savedFastAsPossible;
            sim.FrameBudgetMs = savedFrameBudget;
            sim.TimeScale = SavedTimeScale;
        }

        /// <summary>The approach is over (its target reached, its caller goes on): it no longer counts as
        /// <see cref="Driving"/>. The kept settings stay for <see cref="Restore"/>.</summary>
        public void Release() => Stop();

        private Step Fail(string why)
        {
            Error = why;
            Stop();
            return Step.Failed;
        }

        private void Stop()
        {
            rampGap = double.NaN;
            lastSet = double.NaN;
            UserSpeed = false;
            if (!going) return;
            going = false;
            driving = Math.Max(0, driving - 1);
        }
    }
}
