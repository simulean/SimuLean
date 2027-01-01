using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Editor;
using SimuLean.Optimization.Evaluator;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The tutorial of the Optimizer, followed by its help with its searches and its experiments run: the first best costs more on other days than the
    /// search said, the second holds, and both are cheaper than a sensible guess.</summary>
    public class OptimiserTourTests
    {
        private const string Folder = "Assets/__OptimiserTourTest__";
        private Scene scene, before;
        private string prefs;

        [SetUp]
        public void SetUp()
        {
            prefs = Tour.Prefs;
            Tour.Prefs = "SimuLean.TourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            before = SceneManager.GetActiveScene();
            AssetDatabase.CreateFolder("Assets", "__OptimiserTourTest__");
            bool beside = !string.IsNullOrEmpty(before.path);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, beside ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("Simulation Clock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);   // as a new model has: the runs take its length
            EditorSceneManager.SaveScene(scene, $"{Folder}/Tour_{Guid.NewGuid():N}.unity");   // a name of its own: the last search is known by its model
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

        private static Tour Lesson => OptimiserTour.Tour;
        private static Tour.Step Step(string name) => Lesson.Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static Optimizer Search => UnityCompat.FindAny<Optimizer>();
        private static Experimenter Comparison => UnityCompat.FindAny<Experimenter>();
        private static double Cost(string scenario) => OptimiserTour.Cost(Comparison, Comparison.Scenarios.Single(s => s.scenarioName == scenario)).mean;

        [UnityTest, Timeout(600000)]
        public IEnumerator TheFirstBestWasLuckyTheSecondHoldsAndBothBeatTheGuess()
        {
            double firstSaid = 0, secondSaid = 0, firstCosts = 0;
            for (int i = 0; i < Lesson.Steps.Length; i++)
            {
                var step = Lesson.Steps[i];
                if (step.Needs == Tour.Needs.Saving) EditorSceneManager.MarkSceneDirty(scene);
                TourParts.Began(Lesson.Id + "." + i);
                Assert.IsFalse(step.Done, step.Name + ": not done before");
                step.Marks?.Invoke().ToList();
                if (step.Needs == Tour.Needs.Nothing || step.Needs == Tour.Needs.Saving)
                {
                    step.Help();
                    Assert.IsTrue(step.Done, step.Name + ": done after. " + Missing(step));
                    continue;
                }
                Assert.IsFalse(step.Parts()[0].done, step.Name + ": what ran before the step does not count");
                step.Help();
                double limit = EditorApplication.timeSinceStartup + 120;
                while ((Search.IsRunning || Comparison.IsRunning) && EditorApplication.timeSinceStartup < limit) yield return null;
                Assert.IsTrue(step.Parts()[0].done, $"{step.Name}: it has run. {Search.Status} / {Comparison.Status}");
                TestContext.WriteLine($"{step.Name}: {string.Join("; ", step.Parts().Select(p => p.what))}");
                if (step.Name == "The search") { firstSaid = Search.BestFitness; TestContext.WriteLine(Search.Status); CollectionAssert.AreEqual(OptimiserTour.FirstBest, Values(Search)); }
                if (step.Name == "Search again") { secondSaid = Search.BestFitness; TestContext.WriteLine(Search.Status); CollectionAssert.AreEqual(OptimiserTour.SecondBest, Values(Search)); }
                if (step.Name == "On other days") firstCosts = Cost(OptimiserTour.First);
            }
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString()), "the model has no errors");
            foreach (var step in Lesson.Steps.Where(s => s.Needs == Tour.Needs.Nothing)) Assert.IsTrue(step.Done, step.Name + ": still done at the end. " + Missing(step));

            double guess = Cost(OptimiserTour.Guess), dearest = Cost(OptimiserTour.Dearest), first = Cost(OptimiserTour.First), second = Cost(OptimiserTour.Second);
            TestContext.WriteLine($"guess {guess:0}, dearest {dearest:0}, first {first:0} (said {firstSaid:0}), second {second:0} (said {secondSaid:0})");
            Assert.AreEqual(firstCosts, first, 1e-9, "the same days in both experiments");
            // the figures of the last card
            Assert.AreEqual(880, guess, 10);
            Assert.AreEqual(1350, dearest, 1);
            Assert.AreEqual(704, firstSaid, 1);
            Assert.AreEqual(760, first, 10);
            Assert.AreEqual(680, second, 10);
            Assert.LessOrEqual(second, secondSaid, "what it promised holds");
        }

        private static string[] Values(Optimizer search) => search.BestValues.Select(v => v.Split('=')[1].Trim()).ToArray();

        /// <summary>The model finished without running anything has the searches' answers in its experiment.</summary>
        [Test]
        public void FinishedWithoutRunningItIsComplete()
        {
            foreach (var step in Lesson.Steps.Where(s => s.Needs == Tour.Needs.Nothing)) step.Help();
            foreach (var step in Lesson.Steps.Where(s => s.Needs == Tour.Needs.Nothing)) Assert.IsTrue(step.Done, step.Name + ". " + Missing(step));
            Assert.IsNull(Search.Validate());
            Assert.IsNull(Comparison.Validate());
            CollectionAssert.AreEqual(OptimiserTour.SecondBest, Comparison.Scenarios.Single(s => s.scenarioName == OptimiserTour.Second).parameterValues);
        }

        [Test]
        public void TheValuesFoundGoToTheirParametersWhateverTheirOrder()
        {
            Comparison.Parameters.Reverse();
            foreach (var s in Comparison.Scenarios) s.parameterValues.Reverse();
            var found = new Dictionary<string, string> { ["finishing"] = "3", ["cutting"] = "2", ["places"] = "28" };
            CollectionAssert.AreEqual(new[] { "28", "3", "2" }, OptimiserTour.InOrder(found));

            var step = Step("Would you trust it?");
            step.Help();
            Assert.IsTrue(step.Done, Missing(step));
            CollectionAssert.AreEqual(OptimiserTour.FirstBest.Reverse(), Comparison.Scenarios.Single(s => s.scenarioName == OptimiserTour.First).parameterValues);
        }

        /// <summary>The way the card asks for: the button of the window brings the names and the metric, and only the ranges are left.</summary>
        [Test]
        public void TakingThoseOfTheExperimenterLeavesOnlyTheRanges()
        {
            var search = SimuLeanWindow.CreateTool<Optimizer>("Optimizer");
            ExperimenterWindow.TakeFrom(Comparison, search);
            var step = Step("What may change");
            Assert.IsTrue(step.Parts()[0].done, "it measures the lost orders");
            int parameters = search.Parameters.Count;
            step.Help();
            Assert.IsTrue(step.Done, Missing(step));
            Assert.AreEqual(parameters, search.Parameters.Count, "none is added");
            Assert.AreEqual(1, search.Metrics.Count);
            Assert.IsFalse(Step("What is best").Done, "the fitness is still to be written");
        }
    }
}
