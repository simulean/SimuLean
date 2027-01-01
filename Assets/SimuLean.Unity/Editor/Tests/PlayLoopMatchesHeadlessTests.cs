using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SimuLean.Results;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The scene's Play loop gives the headless run's results: the same scene and seed, run once by the clock's own
    /// frame loop (the components bound as the elements' views, the clock advanced slice by slice) and once headless,
    /// produce the same statistics for every object. A view that moved an item, drew a random number or scheduled an
    /// event, or an extraction that differed between the two paths, would show here.
    /// </summary>
    public class PlayLoopMatchesHeadlessTests
    {
        private const double MaxTime = 20000;
        private const int Seed = 11;

        [Test]
        public void PlayLoopGivesTheHeadlessResults()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                T Make<T>(string n) where T : Component => test.Make<T>(n);

                var clock = Make<UnitySimClock>("Clock");
                clock.MaxTime = MaxTime;
                clock.UseFixedSeed(Seed);
                clock.EscapeQuits = false;
                clock.RunAsFastAsPossible = true;
                clock.FrameBudgetMs = 0.0001f;   // one slice per frame: the run crosses many frames

                var src = Make<UnitySource>("Arrivals");
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 6.0 };
                var buffer = Make<UnityQueue>("Buffer");
                buffer.capacity = 5;
                var press = Make<UnityMultiServer>("Press");
                press.capacity = 2;
                press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 10.0 };
                var crew = Make<UnityResourceTeam>("Crew");
                crew.travel = TeamTravel.Abstract;
                crew.members = new List<ResourceMemberSpec> { new ResourceMemberSpec { name = "op1" }, new ResourceMemberSpec { name = "op2" } };
                press.processBy.team = crew;
                press.processBy.requirements = new List<ResourceRequirementSpec> { new ResourceRequirementSpec { count = 1 } };
                var sink = Make<UnitySink>("Out");
                src.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };

                // headless: the scene extracted as Run Headless does, same seed and horizon
                var config = HeadlessSceneRun.Extract();
                config.MaxSimulationTime = MaxTime;
                config.UseFixedSeed = true;
                config.Seed = Seed;
                var headless = HeadlessSceneRun.Start(config);
                Assert.IsTrue(headless.Completion.Wait(System.TimeSpan.FromSeconds(60)), "the headless run ends within 60 s");
                Assert.AreEqual(HeadlessSceneRun.RunState.Finished, headless.State, headless.Error?.ToString());

                // Play: the clock's own frame loop, frame after frame until the horizon
                MethodInfo update = typeof(UnitySimClock).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(update, "the clock's frame loop");
                clock.RunSimulation();
                int frames = 0;
                do { update.Invoke(clock, null); frames++; }
                while (clock.Model == null || clock.Model.Clock.GetSimulationTime() < MaxTime && frames < 100000);
                Assert.AreEqual(MaxTime, clock.Model.Clock.GetSimulationTime(), 1e-9, "the Play loop reached the horizon");
                Assert.Greater(frames, 10, "the Play loop ran over many frames");
                RunResults play = clock.CaptureLive();

                AssertSameResults(headless.Results, play);
                Assert.Greater(play.Find(ResultScope.Element, "Out")[ResultMetrics.Input], 1000, "the model did work");

                // what a dashboard captures: the same statistics, with only the part of the timeline its charts draw
                var bars = new SimuLean.Results.Charts.ChartQuery { Kind = SimuLean.Results.Charts.ChartKind.Bar };
                var states = new SimuLean.Results.Charts.ChartQuery { Kind = SimuLean.Results.Charts.ChartKind.Gantt, Last = MaxTime / 100 };
                RunResults forBars = clock.CaptureFor(new[] { bars }), forStates = clock.CaptureFor(new[] { bars, states }), whole = clock.CaptureLive(true);
                AssertSameResults(play, forBars);
                Assert.AreEqual(0, forBars.Timeline.Count, "no chart draws the timeline");
                Assert.AreEqual(whole.Timeline.FindAll(t => t.End > MaxTime * 0.99).Count, forStates.Timeline.Count, "the last hundredth of the run");
                Assert.That(forStates.Timeline.Count, Is.GreaterThan(0).And.LessThan(whole.Timeline.Count / 10));
            }
        }

        /// <summary>Whoever corrects what the model did not run for, in the same Play, gets the figures of the corrected model: nothing of the failed one is left.</summary>
        [Test]
        public void AModelCorrectedAfterItDidNotRunGivesTheResultsOfOneThatWasRight([Values] SeedMode mode)
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var clock = test.Make<UnitySimClock>("Clock");
                clock.MaxTime = 500;
                clock.UseFixedSeed(Seed);
                clock.EscapeQuits = false;
                clock.RunAsFastAsPossible = true;
                var src = test.Make<UnitySource>("Arrivals");
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 6.0 };
                var buffer = test.Make<UnityQueue>("Buffer");
                buffer.capacity = 5;
                var press = test.Make<UnityMultiServer>("Press");
                press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 7.0 };
                var sink = test.Make<UnitySink>("Out");
                sink.tallies = new List<string> { "waiting = item.waiting" };
                src.nextElements = new List<SElement> { buffer };
                buffer.nextElements = new List<SElement> { press };
                press.nextElements = new List<SElement> { sink };

                MethodInfo update = typeof(UnitySimClock).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
                clock.SeedMode = mode;
                int told = 0;
                clock.SimEvents.OnSimFailed += _ => told++;
                press.exitLabels = new List<string> { "waiting = content('Bufer')" };
                for (int time = 1; time <= 2; time++)
                {
                    UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, new System.Text.RegularExpressions.Regex("cannot be built.*"));
                    clock.RunSimulation();
                    update.Invoke(clock, null);
                    StringAssert.Contains("Bufer", clock.FailedBecause);
                    Assert.IsFalse(clock.SimOn);
                    Assert.AreEqual(mode, clock.SeedMode);
                    Assert.AreEqual(time, told, "whoever listens to the clock goes on hearing it");
                }

                press.exitLabels = new List<string> { "waiting = content('Buffer')" };
                clock.RunSimulation();
                int frames = 0;
                do { update.Invoke(clock, null); frames++; }
                while ((clock.Model == null || clock.Model.Clock.GetSimulationTime() < clock.MaxTime) && frames < 100000);
                Assert.IsNull(clock.FailedBecause);
                RunResults play = clock.CaptureLive();
                Assert.Greater(play.Find(ResultScope.Element, "Out")[ResultMetrics.Tally("waiting", ResultMetrics.TallyMax)], 0, "what waits is read from the queue that runs");

                var config = HeadlessSceneRun.Extract();
                config.MaxSimulationTime = clock.MaxTime;
                config.UseFixedSeed = true;
                config.Seed = clock.LastRunSeed;
                var headless = HeadlessSceneRun.Start(config);
                Assert.IsTrue(headless.Completion.Wait(System.TimeSpan.FromSeconds(60)), "the headless run ends within 60 s");
                AssertSameResults(headless.Results, play);
            }
        }

        [Test]
        public void ASpeedChangeAfterTheClockAdvancedNeitherJumpsNorFreezes()
        {
            // a frame of its own (time 10 s, deltaTime 0.02 s): the editor ticks no frame while idle or in the background
            var fixedFrame = typeof(UnitySimClock).Assembly.GetType("SimuLean.Unity.FrameClock")
                .GetField("Fixed", BindingFlags.Static | BindingFlags.NonPublic);
            fixedFrame.SetValue(null, ((float, float, int)?)(10f, 0.02f, 5));
            try
            {
                using (var test = new TestScene("Model", activate: true))
                {
                    var clock = test.Make<UnitySimClock>("Clock");
                    clock.MaxTime = 1e6;
                    clock.UseFixedSeed(3);
                    clock.EscapeQuits = false;
                    clock.TimeScale = 1;
                    var src = test.Make<UnitySource>("Arrivals");
                    src.mode = SourceMode.InterArrival;
                    src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 0.01f };
                    var sink = test.Make<UnitySink>("Out");
                    src.nextElements = new List<SElement> { sink };

                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    typeof(UnitySimClock).GetMethod("Start", flags).Invoke(clock, null);   // its timer
                    var update = typeof(UnitySimClock).GetMethod("Update", flags);
                    clock.RunSimulation();
                    update.Invoke(clock, null);   // the run built and advanced in this frame
                    double before = clock.Model.Clock.GetSimulationTime();

                    // set after the clock's Update in the same frame (a Recorder shot, the HUD): the loop's next target in
                    // this frame is the clock's time — not ahead (a jump when speeding up) nor behind (a freeze when slowing)
                    foreach (double speed in new[] { 20.0, 0.5, 1.0 })
                    {
                        clock.TimeScale = speed;
                        var timer = typeof(UnitySimClock).GetField("timer", flags).GetValue(clock);
                        float past = (float)timer.GetType().GetProperty("PastTime").GetValue(timer);
                        double target = (10.0 - past + 0.02) * speed;
                        Assert.AreEqual(before, target, 1e-3 * System.Math.Max(1.0, speed), $"speed {speed}: the next target is the clock's time");
                    }
                    Assert.Greater(before, 0.0, "the clock advanced in this frame");
                }
            }
            finally { fixedFrame.SetValue(null, null); }
        }

        private static void AssertSameResults(RunResults expected, RunResults actual)
        {
            var failures = new List<string>();
            var actualByKey = actual.Objects.ToDictionary(o => (o.Scope, o.Name));
            foreach (var e in expected.Objects)
            {
                if (!actualByKey.TryGetValue((e.Scope, e.Name), out var a)) { failures.Add($"{e.Scope} '{e.Name}' missing in Play"); continue; }
                foreach (var m in e.Metrics)
                {
                    if (!a.TryGet(m.Key, out double v)) failures.Add($"{e.Scope} '{e.Name}': no '{m.Key}' in Play");
                    else if (!SameValue(m.Value, v)) failures.Add($"{e.Scope} '{e.Name}' {m.Key}: headless {m.Value} vs Play {v}");
                }
            }
            foreach (var a in actual.Objects)
                if (!expected.Objects.Any(e => e.Scope == a.Scope && e.Name == a.Name)) failures.Add($"{a.Scope} '{a.Name}' only in Play");
            Assert.IsEmpty(failures, string.Join("\n", failures.Take(30)));
        }

        private static bool SameValue(double x, double y)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return double.IsNaN(x) && double.IsNaN(y);
            return System.Math.Abs(x - y) <= 1e-9 * System.Math.Max(1, System.Math.Max(System.Math.Abs(x), System.Math.Abs(y)));
        }
    }
}
