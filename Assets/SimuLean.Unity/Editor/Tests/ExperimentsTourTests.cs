using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>The tutorial of the design of experiments: its steps, what its two experiments show, and that its card says the same as the Results tab.</summary>
    public class ExperimentsTourTests
    {
        private const string Folder = "Assets/__ExperimentsTourTest__";
        private Scene scene;
        private string prefs;

        [SetUp]
        public void SetUp()
        {
            prefs = Tour.Prefs;
            Tour.Prefs = "SimuLean.ExperimentsTourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            AssetDatabase.CreateFolder("Assets", "__ExperimentsTourTest__");
            bool beside = !string.IsNullOrEmpty(SceneManager.GetActiveScene().path);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, beside ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("Simulation Clock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);
            EditorSceneManager.SaveScene(scene, $"{Folder}/Tour_{Guid.NewGuid():N}.unity");
            Assume.That(UnityCompat.FindAny<SElement>() == null, "another open scene has elements: the tour looks at what is open");
            GuidedTour.LayBase(Lesson);
            EditorSceneManager.SaveScene(scene);
        }

        [TearDown]
        public void TearDown()
        {
            Lesson.Forget();
            Tour.Prefs = prefs;
            TourParts.Forget();
            if (SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static Tour Lesson => ExperimentsTour.Tour;
        private static Tour.Step Step(string name) => Lesson.Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static Experimenter Experimenter => UnityCompat.FindAll<Experimenter>().Single();

        private static ResultSet RunIt()
        {
            Assert.IsNull(Experimenter.Validate());
            Experimenter.RunHeadlessNow();
            Assert.IsEmpty(Experimenter.Results.Where(r => r.Error != null).Select(r => r.Error));
            return Experimenter.BuildResultSet();
        }

        // Every step in its order, by its help; the results of each experiment by the step's name.
        private Dictionary<string, ResultSet> Follow()
        {
            var results = new Dictionary<string, ResultSet>();
            for (int i = 0; i < Lesson.Steps.Length; i++)
            {
                var step = Lesson.Steps[i];
                if (step.Needs == Tour.Needs.Play) continue;
                if (step.Name == "Save it") EditorSceneManager.MarkSceneDirty(scene);
                TourParts.Began(Lesson.Id + "." + i);
                Assert.IsFalse(step.Done, step.Name + ": not done before");
                step.Marks?.Invoke().ToList();
                if (step.Needs == Tour.Needs.Experiment) { results[step.Name] = RunIt(); continue; }
                step.Help();
                Assert.IsTrue(step.Done, step.Name + ": done after. " + Missing(step));
            }
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString()), "the model has no errors");
            foreach (var step in Lesson.Steps.Where(s => s.Needs == Tour.Needs.Nothing && s.Name != "Save it")) Assert.IsTrue(step.Done, step.Name + ": still done at the end. " + Missing(step));
            return results;
        }

        // the mean of a scenario and the half-width of its interval, as the Results tab has them
        private static (double mean, double half) Time(ResultSet set, string scenario)
        {
            var s = SimuLean.Optimization.StudySpec.IntervalOf(set.Runs.Where(r => r.Scenario == scenario).Select(r => r.Metrics["time"]), set.Confidence);
            return (Convert.ToDouble(s["mean"]), Convert.ToDouble(s["halfWidth"]));
        }

        private static (string text, bool? good) InResults(ResultSet set, string scenario)
            => SimuLeanWindow.Compared(ResultMetrics.TisAvg, Time(set, scenario), Time(set, "As it is"), set.Runs.Count(r => r.Scenario == scenario));

        private static (double diff, double half) ByRun(ResultSet set, double mean, double spread)
        {
            var d = ExperimentsTour.FromAsItIs(set, mean, spread);
            Assert.IsNotNull(d);
            return (d.Value.diff, d.Value.half);
        }

        private static void Say(string when, ResultSet set)
        {
            foreach (string s in new[] { "As it is", "Faster", "Steadier", "Both" })
                TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} · {1}: {2:0.00} ± {3:0.00}{4}", when, s, Time(set, s).mean, Time(set, s).half, s == "As it is" ? "" : " · Results: " + InResults(set, s).text));
            var (f, fh) = ByRun(set, ExperimentsTour.Faster, ExperimentsTour.Spread);
            var (e, eh) = ByRun(set, ExperimentsTour.Mean, ExperimentsTour.Steadier);
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} · run by run: faster {1:0.00} ± {2:0.00}, steadier {3:0.00} ± {4:0.00}", when, f, fh, e, eh));
        }

        [Test]
        public void WithTwentyRunsOneDifferenceIsClearAndTheOtherIsNot()
        {
            var results = Follow();
            ResultSet few = results["A first look"], many = results["Now with twenty"];
            Say("3 runs", few);
            Say("20 runs", many);
            Assert.AreEqual(4 * ExperimentsTour.Few, few.Runs.Count);
            Assert.AreEqual(4 * ExperimentsTour.Many, many.Runs.Count);

            Assert.AreEqual("no clear difference", InResults(few, "Faster").text, "too few to tell by the averages");
            var fewFaster = ByRun(few, ExperimentsTour.Faster, ExperimentsTour.Spread);
            Assert.Less(fewFaster.half, -fewFaster.diff, "and clear run by run, as the card says");
            Assert.AreEqual(true, InResults(many, "Faster").good, "clear in the Results tab");
            Assert.AreEqual("no clear difference", InResults(many, "Steadier").text);

            var faster = ByRun(many, ExperimentsTour.Faster, ExperimentsTour.Spread);
            var steadier = ByRun(many, ExperimentsTour.Mean, ExperimentsTour.Steadier);
            Assert.That(faster.diff, Is.EqualTo(-4).Within(0.5), "about 4 s, as the last card says");
            Assert.That(Time(many, "As it is").mean, Is.EqualTo(13).Within(0.5), "of about 13");
            Assert.Less(faster.half, -faster.diff);
            Assert.Greater(steadier.half, Math.Abs(steadier.diff), "not clear, run by run either");
            Assert.That(steadier.diff - steadier.half, Is.InRange(-0.6, -0.4), "about half a second at most");
        }

        /// <summary>The last card says so: not clear is not the same as nothing.</summary>
        [Test]
        public void WithTwoHundredRunsTheSmallDifferenceShowsAndIsAThirdOfASecond()
        {
            Step("Every combination").Help();
            foreach (var s in Experimenter.Scenarios) s.replications = 200;
            var (diff, half) = ByRun(RunIt(), ExperimentsTour.Mean, ExperimentsTour.Steadier);
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture, "steadier {0:0.00} ± {1:0.00}", diff, half));
            Assert.That(diff, Is.EqualTo(-0.33).Within(0.05));
            Assert.Less(half, -diff);
        }

        /// <summary>What makes it right to subtract run by run: the runs of one number share their orders.</summary>
        [Test]
        public void TheRunsOfOneNumberGetTheSameOrdersInEveryScenario()
        {
            Step("Every combination").Help();
            Step("The same luck for all").Help();
            var set = RunIt();
            double[] Made(string scenario) => set.Runs.Where(r => r.Scenario == scenario).OrderBy(r => r.Seed).Select(r => r.Results.Find(ResultScope.Element, "Orders")[ResultMetrics.Output]).ToArray();
            foreach (string s in new[] { "Faster", "Steadier", "Both" }) CollectionAssert.AreEqual(Made("As it is"), Made(s), s);
            CollectionAssert.AllItemsAreUnique(Made("As it is"), "and each run has its own");
        }

        /// <summary>A parameter not chosen yet, a row just copied: the help makes of them what the step asks, and adds only what is missing.</summary>
        [Test]
        public void HelpGoesOnFromWhatThePersonHasBegun()
        {
            var e = Experimenter;
            e.Parameters.Add(new SimuLean.Optimization.ParameterSpec { target = SimuLean.Optimization.ParameterTarget.Element, element = UnityCompat.FindAny<UnityQueue>(), key = "capacity" });
            e.Scenarios[0].parameterValues.Add("100");
            Step("Two proposals, two factors").Help();
            Assert.AreEqual(2, e.Parameters.Count);
            CollectionAssert.AreEqual(new[] { "4", "1" }, e.Scenarios[0].parameterValues);

            e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Scenario 2", replications = 1, parameterValues = new List<string> { "4", "1" } });
            e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Mine", replications = 1, parameterValues = new List<string> { "4", "0.5" } });
            e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Slower", replications = 1, parameterValues = new List<string> { "4.5", "1" } });
            Step("Every combination").Help();
            Assert.IsTrue(Step("Every combination").Done);
            Assert.AreEqual("4.5", e.Scenarios.Single(s => s.scenarioName == "Slower").parameterValues[0], "a value that is not asked for stays");
            CollectionAssert.AreEquivalent(new[] { "As it is", "Faster", "Mine", "Slower", "Both" }, e.Scenarios.Select(s => s.scenarioName));
            Assert.IsNull(e.Validate());
        }

        /// <summary>The names the steps say are those the window shows.</summary>
        [Test]
        public void TheParametersAreOfferedWithTheNamesTheStepGives()
        {
            var offered = new SimuLean.Optimization.ParameterSpec { target = SimuLean.Optimization.ParameterTarget.Element, element = UnityCompat.FindAll<UnityMultiServer>().Single() }.Options().Select(o => o.Label).ToList();
            foreach (var (what, _) in Step("Two proposals, two factors").Parts()) CollectionAssert.Contains(offered, what);
        }
    }
}
