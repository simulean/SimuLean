using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// At a high speed a frame's advance keeps to its budget, whatever the drive: the real-time loop at the HUD slider's top
    /// (no frame budget set) and the paced loop (maximum speed) cut the advance into slices sized from the model's measured
    /// cost and stop when the budget is spent, so Unity never stalls for seconds; up to the visual detail's threshold the
    /// real-time loop still catches up with the wall clock in full.
    /// </summary>
    public class ClockFrameBudgetTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

        // a model whose events are dense: 100 arrivals per model second, a long horizon
        private static UnitySimClock DenseModel(TestScene test)
        {
            var clock = test.Make<UnitySimClock>("Clock");
            clock.MaxTime = 1e7;
            clock.UseFixedSeed(5);
            clock.EscapeQuits = false;
            var src = test.Make<UnitySource>("Arrivals");
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 0.01f };
            var sink = test.Make<UnitySink>("Out");
            src.nextElements = new List<SElement> { sink };
            typeof(UnitySimClock).GetMethod("Start", Flags).Invoke(clock, null);   // its timer
            return clock;
        }

        private static double Frame(UnitySimClock clock)
        {
            var watch = Stopwatch.StartNew();
            typeof(UnitySimClock).GetMethod("Update", Flags).Invoke(clock, null);
            return watch.Elapsed.TotalSeconds;
        }

        private static object Timer(UnitySimClock clock) => typeof(UnitySimClock).GetField("timer", Flags).GetValue(clock);

        private static double NextRealTimeTarget(UnitySimClock clock)
        {
            float past = (float)Timer(clock).GetType().GetProperty("PastTime").GetValue(Timer(clock));
            return (Time.time - past + Time.deltaTime) * clock.TimeScale;
        }

        // the wall clock as if the run had started this long ago: the real-time loop's target is that far ahead
        private static void StartedAgo(UnitySimClock clock, float seconds)
            => Timer(clock).GetType().GetProperty("PastTime").SetValue(Timer(clock), Time.time - seconds);

        [Test]
        public void TheSliderTopKeepsAFrameToItsBudgetAndDropsTheLag()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var clock = DenseModel(test);
                clock.TimeScale = 100000;
                clock.RunSimulation();
                StartedAgo(clock, 10f);   // a target 10 s × 100 000 ahead: 10⁸ arrivals, minutes without a budget
                double seconds = Frame(clock);   // the run built and advanced in this frame
                double reached = clock.Model.Clock.GetSimulationTime();

                Assert.Less(seconds, 1.0, "a frame at ×100 000 stays near its 40 ms budget (the model built in it too)");
                Assert.Greater(reached, 0, "the frame made progress");
                Assert.Less(reached, 1e5, "the frame stopped far short of its target");
                // the timer is a float near Time.time: one step of it is many model seconds at ×100 000
                double tolerance = 1.0 + 4 * 1.2e-7 * System.Math.Max(1.0, Time.time) * clock.TimeScale;
                Assert.AreEqual(reached, NextRealTimeTarget(clock), tolerance, "the lag is dropped: the next target starts where the frame stopped");
            }
        }

        [Test]
        public void BelowTheVisualDetailThresholdTheRealTimeLoopCatchesUpInFull()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var clock = DenseModel(test);
                clock.TimeScale = 20;
                clock.RunSimulation();
                StartedAgo(clock, 10f);   // 200 model seconds behind: 20 000 arrivals, more than a budget's worth
                double target = NextRealTimeTarget(clock);
                Frame(clock);
                Assert.AreEqual(target, clock.Model.Clock.GetSimulationTime(), 1e-6, "the clock reached the wall clock × speed");
            }
        }

        [Test]
        public void MaximumSpeedCutsItsAdvanceIntoSlicesWithinTheBudget()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var clock = DenseModel(test);
                clock.RunAsFastAsPossible = true;
                clock.FrameBudgetMs = 20f;
                clock.RunSimulation();
                Frame(clock);
                double before = clock.Model.Clock.GetSimulationTime();
                double worst = 0;
                for (int i = 0; i < 10; i++) worst = System.Math.Max(worst, Frame(clock));

                Assert.Less(worst, 0.3, "every frame stays near its 20 ms budget");
                Assert.Greater(clock.Model.Clock.GetSimulationTime(), before, "the frames made progress");
            }
        }
    }
}
