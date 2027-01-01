using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The tutorial of the input data does what it says: the files are read, the measures give the distribution, and the same line waits far longer with it than
    /// with the average.</summary>
    public class InputDataTourTests
    {
        private const string Folder = "Assets/__InputDataTourTest__";
        private Scene scene, before;
        private string prefs;

        [SetUp]
        public void SetUp()
        {
            prefs = Tour.Prefs;
            Tour.Prefs = "SimuLean.TourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            before = SceneManager.GetActiveScene();
            AssetDatabase.CreateFolder("Assets", "__InputDataTourTest__");
            bool beside = !string.IsNullOrEmpty(before.path);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, beside ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("Simulation Clock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);
            EditorSceneManager.SaveScene(scene, $"{Folder}/Tour_{Guid.NewGuid():N}.unity");
            Assume.That(UnityCompat.FindAny<SElement>() == null, "another open scene has elements: the tour looks at what is open");
            GuidedTour.LayBase(Lesson);
        }

        [TearDown]
        public void TearDown()
        {
            Lesson.Forget();
            Tour.Prefs = prefs;
            if (SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static Tour Lesson => GuidedTour.All.Single(t => t.Id == "InputData");
        private static Tour.Step Step(string name) => Lesson.Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static UnityMultiServer Machine => UnityCompat.FindAny<UnityMultiServer>();
        private static IEnumerable<string> Problems() => ModelProblems.Collect().Where(p => p.Severity != MessageType.Info).Select(p => p.ToString());

        private static void Do(params string[] steps)
        {
            foreach (string name in steps)
            {
                var step = Step(name);
                Assert.IsFalse(step.Done, name + ": not done before");
                step.Marks?.Invoke().ToList();
                step.Help();
                Assert.IsTrue(step.Done, name + ": done after. " + Missing(step));
            }
        }

        private static RunResults RunOnce()
        {
            var run = HeadlessSceneRun.Start();
            Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), "the run ends");
            Assert.IsNull(run.Error);
            return run.Results;
        }

        /// <summary>The whole lesson, by the help of its steps.</summary>
        [Test]
        public void WithTheMeasuresTheOrdersWaitFarLongerThanWithTheirAverage()
        {
            Assert.IsEmpty(Problems(), "the base");
            Do("A place for the orders", "Load the file", "The orders of that day");

            var run = RunOnce();
            double made = run.Find(ResultScope.Element, "Exit")[ResultMetrics.Input], first = run.Find(ResultScope.Element, "Queue")[ResultMetrics.StayAvg];
            Assert.AreEqual(96, made, "every order of the file leaves");

            Do("The distribution goes in");
            foreach (string name in new[] { "From the average to the measures", "Look at the measures" }) Assert.IsTrue(Step(name).Done, name + ": what it is for is done");
            Assert.AreEqual(96, RunOnce().Find(ResultScope.Element, "Exit")[ResultMetrics.Input], "also with the distribution: none is left out of the wait");
            Do("One beside the other");
            Assert.IsEmpty(Problems(), "the finished model");

            var experiment = UnityCompat.FindAny<Experimenter>();
            Assert.IsNull(experiment.Validate());
            var runs = experiment.RunHeadlessNow().ToList();
            Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error));
            List<double> Of(string scenario, string metric) => runs.Where(r => r.Scenario == scenario).Select(r => r.Metrics[metric]).ToList();
            var average = Of("The average", "wait");
            var measures = Of("The measures", "wait");
            double mean = measures.Average(), sd = Math.Sqrt(measures.Sum(v => (v - mean) * (v - mean)) / (measures.Count - 1)), half = 2.045 * sd / Math.Sqrt(measures.Count);
            TestContext.WriteLine($"single run {first:0.00}; wait: {average.Average():0.00} with the average, {mean:0.00} +- {half:0.00} with the measures; " +
                                  $"longest: {Of("The average", "longest_wait").Average():0.0} and {Of("The measures", "longest_wait").Average():0.0}; " + SamplerSpec.Format(Machine.delayStrategy.ToSettings()));
            Assert.AreEqual(30, average.Count);
            Assert.AreEqual(30, measures.Count);
            Assert.AreEqual(1, average.Distinct().Count(), "nothing is drawn with the average: the same in every run");
            Assert.AreEqual(first, average[0], 1e-9, "the run of the fourth step is the first scenario");
            Assert.Greater(mean, 10 * average[0], "as the last card says");
            Assert.Greater(mean - half, average[0], "beyond the interval");
        }

        /// <summary>What makes the comparison fair: the constant, the measures and the distribution have the same mean.</summary>
        [Test]
        public void TheDistributionHasTheMeanOfTheMeasuresWhichIsTheConstant()
        {
            double constant = Machine.delayStrategy.constantValue;
            var values = SimuLeanWindow.ValuesOf(UnityCompat.FindAll<UnityDataTable>().Single());
            Step("The distribution goes in").Help();
            var time = Machine.delayStrategy;

            Assert.AreEqual(60, values.Count);
            Assert.AreEqual(constant, values.Average(), 1e-9);
            Assert.AreEqual(RandomProcessType.LogNormal, time.strategyType);
            Assert.AreEqual(constant, Math.Exp(time.logNormalMu + time.logNormalSigma * time.logNormalSigma / 2), 0.03);
        }

        /// <summary>The type alone, chosen in the Inspector, keeps the numbers that it comes with.</summary>
        [Test]
        public void ADistributionThatDoesNotComeFromTheMeasuresIsNotDone()
        {
            Machine.delayStrategy.strategyType = RandomProcessType.LogNormal;
            Assert.IsFalse(Step("The distribution goes in").Done);
        }

        /// <summary>The window keeps what it has fitted while it is open: the second time, the step would be done before it begins.</summary>
        [Test]
        public void RepeatingItTakesTheFormerFitFromTheWindowAndNoOther()
        {
            Assume.That(UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>(), Is.Empty, "the window of whoever runs the tests stays as it is");
            var window = ScriptableObject.CreateInstance<SimuLeanWindow>();
            try
            {
                var table = UnityCompat.FindAll<UnityDataTable>().Single();
                window.ReadAndFit(table);
                Assert.IsTrue(Step("Look at the measures").Done);
                Lesson.Clean();
                Assert.IsFalse(Step("Look at the measures").Done);
                Assert.IsNull(SimuLeanWindow.TableInFit, "From is as it comes");

                table.tableName = "Mine";
                window.ReadAndFit(table);
                Lesson.Clean();
                Assert.AreEqual("Mine", SimuLeanWindow.TableInFit, "what the person fits stays");
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        /// <summary>The menu of the scenario offers both types.</summary>
        [Test]
        public void TheScenariosCanChooseTheConstantAndTheDistribution()
        {
            Step("The distribution goes in").Help();
            var offered = UnityCompat.FindAny<Experimenter>().Parameters[0].Info().Options;
            CollectionAssert.Contains(offered, "Constant");
            CollectionAssert.Contains(offered, "LogNormal");
        }

        [Test]
        public void ThePathOfTheFileMayBeWrittenInOtherWays()
        {
            Step("A place for the orders").Help();
            var table = UnityCompat.FindAll<UnityDataTable>().Single(t => t.TableName != "Measured Times");
            table.source = DataSourceKind.File;
            table.fileName = "SimuLean.Unity/Editor/Tour/Data/Orders.csv";   // from Assets
            Assert.IsFalse(Step("Load the file").Done, "not loaded yet");
            table.Load("");
            Assert.IsTrue(Step("Load the file").Done, Missing(Step("Load the file")));
        }
    }
}
