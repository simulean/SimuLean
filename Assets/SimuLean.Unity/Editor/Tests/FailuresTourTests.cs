using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The tutorial of failures and shifts: followed by its help, its runs and its experiment show what its last card says.</summary>
    public class FailuresTourTests
    {
        private const string Folder = "Assets/__FailuresTourTest__";
        private const int AllWeek = 7 * 24 * 6;   // one part every ten minutes
        private Scene scene, before;
        private string prefs;

        private static Tour Tour => GuidedTour.All.Single(t => t.Id == "Failures");
        private static Tour.Step Step(string name) => Tour.Steps.Single(s => s.Name == name);
        private static UnityDowntime Downtime(string name) => UnityCompat.FindAll<UnityDowntime>().Single(d => d.name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));

        [SetUp]
        public void SetUp()
        {
            prefs = Editor.Tour.Prefs;
            Editor.Tour.Prefs = "SimuLean.TourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            before = SceneManager.GetActiveScene();
            AssetDatabase.CreateFolder("Assets", "__FailuresTourTest__");
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, string.IsNullOrEmpty(before.path) ? NewSceneMode.Single : NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("Simulation Clock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);   // as a new model has
            EditorSceneManager.SaveScene(scene, $"{Folder}/Tour_{Guid.NewGuid():N}.unity");
            Assume.That(UnityCompat.FindAny<SElement>() == null, "another open scene has elements: the tour looks at what is open");
            GuidedTour.LayBase(Tour);
        }

        [TearDown]
        public void TearDown()
        {
            Tour.Forget();
            Editor.Tour.Prefs = prefs;
            TourParts.Forget();
            if (SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static RunResults RunNow()
        {
            var run = HeadlessSceneRun.Start();
            Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), "the run ends");
            Assert.IsNull(run.Error);
            return run.Results;
        }

        private static double Of(RunResults results, string element, string metric) => results.Find(ResultScope.Element, element)[metric];

        // every step in its order; the runs and the experiment are made, Play needs a person
        private Dictionary<string, RunResults> Follow(out List<ResultRun> experiment)
        {
            var runs = new Dictionary<string, RunResults>();
            experiment = null;
            EditorSceneManager.SaveScene(scene);
            for (int i = 0; i < Tour.Steps.Length; i++)
            {
                var step = Tour.Steps[i];
                if (step.Needs == Tour.Needs.Play) continue;
                if (step.Name == "Save it") EditorSceneManager.MarkSceneDirty(scene);
                TourParts.Began(Tour.Id + "." + i);
                Assert.IsFalse(step.Done, step.Name + ": not done before");
                step.Marks?.Invoke().ToList();
                if (step.Needs == Tour.Needs.Run)
                {
                    runs[step.Name] = RunNow();
                    Assert.IsTrue(step.Parts()[0].done, step.Name + ": the run is seen");
                }
                else if (step.Needs == Tour.Needs.Experiment)
                {
                    var e = UnityCompat.FindAll<Experimenter>().Single();
                    Assert.IsNull(e.Validate());
                    experiment = e.RunHeadlessNow().ToList();
                    Assert.IsEmpty(experiment.Where(r => r.Error != null).Select(r => r.Error));
                }
                else
                {
                    step.Help();
                    Assert.IsTrue(step.Done, step.Name + ": done after. " + Missing(step));
                }
            }
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString()), "the model has no errors");
            foreach (var step in Tour.Steps.Where(s => s.Needs == Tour.Needs.Nothing && s.Name != "Save it")) Assert.IsTrue(step.Done, step.Name + ": still done at the end. " + Missing(step));
            return runs;
        }

        [Test]
        public void TheLossesOfFailuresAndShiftMultiplyAndABufferGivesPartOfThemBack()
        {
            var runs = Follow(out var experiment);

            var free = runs["A week without stops"];
            var failing = runs["What the failures cost"];
            double down = Of(failing, "Cutter", ResultMetrics.StatePrefix + "BREAKDOWN");
            TestContext.WriteLine($"one week: {Of(free, "Exit", ResultMetrics.Input)} parts without stops, {Of(failing, "Exit", ResultMetrics.Input)} with failures, down {down:0.000} of the time");
            Assert.That(Of(free, "Exit", ResultMetrics.Input), Is.EqualTo(AllWeek).Within(1).Percent);
            Assert.Less(Of(failing, "Exit", ResultMetrics.Input), Of(free, "Exit", ResultMetrics.Input));
            Assert.That(down, Is.InRange(0.1, 0.3));

            double Half(string scenario, out double mean)
            {
                var parts = experiment.Where(r => r.Scenario == scenario).Select(r => r.Metrics["parts"]).ToList();
                Assert.AreEqual(10, parts.Count, scenario);
                double m = mean = parts.Average();
                double half = 2.262 * Math.Sqrt(parts.Sum(v => (v - m) * (v - m)) / 9 / 10);
                TestContext.WriteLine($"{scenario}: {m:0.0} ± {half:0.0} parts a week, {m / AllWeek:0.000} of what it can make");
                return half;
            }
            Half("No stops", out double none);
            Half("Failures only", out double failures);
            Half("Shift only", out double shift);
            double bothHalf = Half("Both", out double both), bufferHalf = Half("Both with a buffer", out double buffer);

            Assert.That(failures / none, Is.EqualTo(0.80).Within(0.04));
            Assert.That(shift / none, Is.EqualTo(0.67).Within(0.01));
            Assert.That(both / none, Is.EqualTo(failures / none * (shift / none)).Within(0.02), "the availabilities multiply");
            Assert.Greater(buffer - bufferHalf, both + bothHalf, "the buffer's gain is larger than the chance of the failures");
            Assert.Less(buffer, shift, "no more than the Packer alone");
            Assert.Greater(buffer, 0.94 * shift, "close to it, as the last card says");
        }

        /// <summary>The person may have placed the Downtime and not named it yet: the help finishes it instead of adding another.</summary>
        [Test]
        public void HelpFinishesTheDowntimeThatThePersonHasPlaced()
        {
            SimuLeanWindow.PlaceFromLibrary("Downtime", new Vector3(0, 0, 5));
            Step("Something that breaks down").Help();
            Assert.IsTrue(Step("Something that breaks down").Done, Missing(Step("Something that breaks down")));
            Assert.AreEqual(1, UnityCompat.FindAll<UnityDowntime>().Length);

            SimuLeanWindow.PlaceFromLibrary("Downtime", new Vector3(4, 0, 5));
            Step("The Packer goes home").Help();
            Assert.IsTrue(Step("The Packer goes home").Done, Missing(Step("The Packer goes home")));
            Assert.AreEqual(2, UnityCompat.FindAll<UnityDowntime>().Length);
            Assert.AreEqual("Cutter", Downtime("Failures").targets.Single().name);
            Assert.AreEqual("Packer", Downtime("Shift").targets.Single().name);
        }

        /// <summary>Whoever watches the day has to see both stops: the Cutter fails while the Packer works, and the Packer goes home.</summary>
        [Test]
        public void TheDayThatIsWatchedHasAFailureAndTheNight()
        {
            foreach (string name in new[] { "Something that breaks down", "How often, and for how long", "The Packer goes home", "Its working hours" }) Step(name).Help();
            UnityCompat.FindAny<UnitySimClock>().MaxTime = 16 * 60;
            var day = RunNow();
            Assert.Greater(Of(day, "Cutter", ResultMetrics.StatePrefix + "BREAKDOWN"), 0.02, "it fails before 22:00");
            UnityCompat.FindAny<UnitySimClock>().MaxTime = 24 * 60;
            Assert.That(Of(RunNow(), "Packer", ResultMetrics.StatePrefix + "OFF_SHIFT"), Is.EqualTo(8 / 24.0).Within(0.01));
        }

        /// <summary>The cases are known by their values, whatever the person calls them, and each is ticked as it is written: the runs are apart.</summary>
        [Test]
        public void ACaseIsTickedByItsValuesAndTheRunsApart()
        {
            foreach (string name in new[] { "Something that breaks down", "The Packer goes home", "Five cases to compare" }) Step(name).Help();
            var step = Step("Five cases to compare");
            var scenarios = UnityCompat.FindAny<Experimenter>().Scenarios;
            foreach (var s in scenarios) s.scenarioName = "Case " + scenarios.IndexOf(s);
            Assert.IsTrue(step.Done, Missing(step));
            scenarios[3].replications = 1;
            CollectionAssert.AreEqual(new[] { "Runs of each scenario: 10" }, step.Parts().Where(p => !p.done).Select(p => p.what));
            scenarios[3].replications = 10;
            scenarios[1].parameterValues[2] = "7";
            StringAssert.StartsWith("Failures only", Missing(step), "only the one that is not right");
        }

        [Test]
        public void OnlyTheTimeThatIsMissingHasAFrame()
        {
            Step("Something that breaks down").Help();
            var step = Step("How often, and for how long");
            CollectionAssert.IsSubsetOf(new[] { "Downtime.timeToFailure", "Downtime.timeToRepair" }, GuidedTour.MarksOf(step));
            var time = Downtime("Failures").timeToFailure;
            time.strategyType = RandomProcessType.Exponential;
            time.exponentialRate = 0.005;
            CollectionAssert.DoesNotContain(GuidedTour.MarksOf(step), "Downtime.timeToFailure");
            CollectionAssert.Contains(GuidedTour.MarksOf(step), "Downtime.timeToRepair");
        }

        /// <summary>The names the step says are those the window shows.</summary>
        [Test]
        public void TheParametersAreOfferedWithTheNamesTheStepGives()
        {
            foreach (string name in new[] { "Something that breaks down", "The Packer goes home", "What changes in each case" }) Step(name).Help();
            var said = Step("What changes in each case").Parts().Select(p => p.what).ToList();
            foreach (var p in UnityCompat.FindAny<Experimenter>().Parameters) CollectionAssert.Contains(said, $"{p.target} {p.Owner}: {p.Info().Label}");
        }

        /// <summary>A row that + Scenario has just added is made one of the cases, one that is right but short of runs gets them, and one with other values is the person's.</summary>
        [Test]
        public void HelpGoesOnFromTheRowsThatThePersonHasBegun()
        {
            foreach (string name in new[] { "Something that breaks down", "The Packer goes home", "What changes in each case" }) Step(name).Help();
            var scenarios = UnityCompat.FindAny<Experimenter>().Scenarios;
            foreach (var values in new[] { new[] { "false", "false", "1" }, new[] { "true", "true", "7" }, new[] { "true", "true", "7" } })
                scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Mine " + values[2], replications = 1, parameterValues = values.ToList() });
            Step("Five cases to compare").Help();
            Assert.IsTrue(Step("Five cases to compare").Done, Missing(Step("Five cases to compare")));
            CollectionAssert.AreEqual(new[] { "Mine 1", "Mine 7", "Failures only", "Shift only", "Both", "Both with a buffer" }, scenarios.Select(s => s.scenarioName));
        }
    }
}
