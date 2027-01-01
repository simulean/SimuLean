using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The tutorial of the layouts: that the U makes more because the person walks less, and that the model the person began with stays as it was whatever
    /// they do on the way.</summary>
    public class LayoutsTourTests
    {
        private const string Folder = "Assets/__LayoutsTourTest__";
        private static readonly string[] Ways = { "Move them into a U", "Turn the two of the way back", "Save the layout" };
        private string prefs, tab;
        private Tour followed, seen;
        private bool windowBefore;
        private Func<string, string, string, string, string, int> ask;

        [SetUp]
        public void SetUp()
        {
            prefs = Tour.Prefs;
            followed = GuidedTour.Current;
            seen = GuidedTour.Seen;
            tab = SimuLeanWindow.LastTab;
            windowBefore = UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().Length > 0;
            ask = LayoutActions.Ask;
            LayoutActions.Ask = (title, text, _, _, _) => throw new AssertionException("asked: " + text);
            Tour.Prefs = "SimuLean.LayoutsTourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            AssetDatabase.CreateFolder("Assets", "__LayoutsTourTest__");
            SimuLeanModels.ModelsFolderOverride = Folder + "/Models";
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GuidedTour.MakeAnew(Lesson);
        }

        [TearDown]
        public void TearDown()
        {
            LayoutActions.Ask = ask;
            GuidedTour.Current = followed;
            GuidedTour.Seen = seen;
            // the one that Repeat opens
            if (!windowBefore) foreach (var w in UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>()) w.Close();
            SimuLeanWindow.LastTab = tab;
            Lesson.Forget();
            Tour.Prefs = prefs;
            TourParts.Forget();
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static Tour Lesson => LayoutsTour.Tour;
        private static Tour.Step Step(string name) => Lesson.Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static Vector3 Where(string name) => TourParts.The<SElement>(name).transform.position;
        private static void Do(string name) { Step(name).Help(); Assert.IsTrue(Step(name).Done, name + ": " + Missing(Step(name))); }
        private static void OpenAgain() => EditorSceneManager.OpenScene(SceneManager.GetActiveScene().path, OpenSceneMode.Single);

        private static (double mean, double half) Of(ResultSet set, string scenario, string metric)
        {
            var s = StudySpec.IntervalOf(set.Runs.Where(r => r.Scenario == scenario).Select(r => r.Metrics[metric]), set.Confidence);
            return (Convert.ToDouble(s["mean"]), Convert.ToDouble(s["halfWidth"]));
        }

        [Test]
        public void InTheUTheyMakeMoreBecauseTheyWalkLess()
        {
            Do("Both in one experiment");
            Do("Save it");
            var e = UnityCompat.FindAny<Experimenter>();
            var (found, models) = LayoutExperiments.ModelsFor(e, e.LayoutsRun, new List<string>());
            Assert.IsNull(found.Validate(models, new List<string>()));
            found.RunHeadlessNow(models);
            var set = found.BuildResultSet();
            Assert.IsEmpty(set.Runs.Where(r => r.Error != null).Select(r => r.Error));
            Assert.AreEqual(20, set.Runs.Count);

            string row = found.Scenarios[0].scenarioName, u = found.Scenarios[1].scenarioName;
            var (rowParts, rowHalf) = Of(set, row, LayoutsTour.Parts);
            var (uParts, uHalf) = Of(set, u, LayoutsTour.Parts);
            var (rowWalk, rowWalkHalf) = Of(set, row, LayoutsTour.Walking);
            var (uWalk, uWalkHalf) = Of(set, u, LayoutsTour.Walking);
            double Team(string scenario, string what) => set.Runs.Where(r => r.Scenario == scenario).Average(r => r.Results.Find(ResultScope.Team, "Operators")[what]);
            double rowLap = Team(row, ResultMetrics.Distance) / rowParts, uLap = Team(u, ResultMetrics.Distance) / uParts;
            TestContext.WriteLine(FormattableString.Invariant($"parts {rowParts:0.0} ± {rowHalf:0.0} -> {uParts:0.0} ± {uHalf:0.0}; walking {rowWalk:0.000} ± {rowWalkHalf:0.000} -> {uWalk:0.000} ± {uWalkHalf:0.000}; working {Team(row, LayoutsTour.Works):0.000} -> {Team(u, LayoutsTour.Works):0.000}; m per part {rowLap:0.0} -> {uLap:0.0}"));
            Assert.Greater(uParts - uHalf, rowParts + rowHalf, "a clear difference");
            Assert.Less(uWalk + uWalkHalf, rowWalk - rowWalkHalf);
            Assert.That(rowParts, Is.EqualTo(65).Within(2), "as the last card says");
            Assert.That(uParts, Is.EqualTo(80).Within(2), "as the last card says");
            Assert.That(rowLap, Is.EqualTo(36).Within(1.5), "a lap, from where people stand at each machine");
            Assert.That(uLap, Is.EqualTo(24).Within(1.5), "they stand where the moved and turned machines have their front");
        }

        [Test]
        public void TheModelBegunWithIsNotTouchedByTheLayout()
        {
            string file = SceneManager.GetActiveScene().path;
            byte[] before = File.ReadAllBytes(file);
            Do("A layout of its own");
            foreach (string name in Ways) Do(name);
            Assert.That(Where("Mill").z, Is.LessThan(-5));
            Assert.IsFalse(Step("Back to the base").Done);
            Do("Back to the base");
            Assert.AreEqual(12, Where("Mill").x, 1e-3);
            Assert.AreEqual(0, Where("Mill").z, 1e-3);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        /// <summary>Unity was closed, or another model opened, before the layout was saved: the step asks for the layout first and its help goes on from there.</summary>
        [Test]
        public void WhoLeavesWithTheLayoutOpenGoesOnWithIt([ValueSource(nameof(Ways))] string at)
        {
            Do("A layout of its own");
            foreach (string name in Ways.TakeWhile(n => n != at)) Do(name);
            OpenAgain();
            Assert.IsNull(LayoutActions.OpenName);
            var step = Step(at);
            Assert.IsFalse(step.Done);
            Assert.IsFalse(step.Parts()[0].done, "to open it is the first thing");
            CollectionAssert.IsNotEmpty(step.Marks());
            step.Help();
            Assert.AreEqual("U-line", LayoutActions.OpenName);
            Do("Save the layout");
            Assert.AreEqual(1, LayoutFiles.Names(SceneManager.GetActiveScene().path).Count(), "the same one");
        }

        /// <summary>Whoever goes past the step that makes the layout has none to open: they are asked to make it, and pointed at the button.</summary>
        [Test]
        public void WithNoLayoutTheStepsAskForOne([ValueSource(nameof(Ways))] string at)
        {
            var step = Step(at);
            Assert.IsNull(LayoutActions.OpenName);
            StringAssert.Contains("+ New", step.Parts()[0].what);
            GuidedTourTests.WithTheWindow(window =>   // the open one, if there is one: the marks are those of that
            {
                window.Take(SimuLeanWindow.TabIndex("Model"));
                CollectionAssert.AreEqual(new[] { SimuLeanWindow.LayoutMark("+ New") }, step.Marks());
                Do("A layout of its own");
                OpenAgain();
                StringAssert.Contains("Open", step.Parts()[0].what);
                CollectionAssert.AreEqual(new[] { SimuLeanWindow.LayoutMark("Open", "U-line") }, step.Marks());
            });
        }

        [Test]
        public void ALayoutOfAnyNameIsTheOneOfTheLesson()
        {
            LayoutActions.New("My idea");
            Assert.IsTrue(Step("A layout of its own").Done);
            foreach (string name in Ways) Do(name);
            Do("Back to the base");
            Do("Both in one experiment");
            CollectionAssert.AreEqual(new[] { Study.BaseLayout, "My idea" }, UnityCompat.FindAny<Experimenter>().Scenarios.Select(s => s.LayoutName));
        }

        /// <summary>The marks are 3 m wide: whoever drags a machine by eye has it placed.</summary>
        [Test]
        public void NearItsMarkIsEnough()
        {
            Do("A layout of its own");
            Do("Move them into a U");
            var mill = TourParts.The<SElement>("Mill").transform;
            mill.position += new Vector3(1.2f, 0, -1.2f);
            Assert.IsTrue(Step("Move them into a U").Done);
            mill.position += new Vector3(1, 0, 0);
            Assert.IsFalse(Step("Move them into a U").Done);
        }

        [Test]
        public void RepeatingWithALayoutOpenAsksAndBeginsInARow()
        {
            string first = SceneManager.GetActiveScene().path;
            Do("A layout of its own");
            Do("Move them into a U");
            int asked = 0;
            LayoutActions.Ask = (_, _, _, _, _) => { asked++; return 1; };   // stay
            GuidedTour.Repeat(Lesson);
            Assert.AreEqual(1, asked, "the layout is not saved");
            Assert.AreEqual(first, SceneManager.GetActiveScene().path, "who stays has nothing changed");
            Assert.AreEqual("U-line", LayoutActions.OpenName);
            LayoutActions.Ask = (_, _, _, _, _) => { asked++; return 0; };   // save the layout
            GuidedTour.Repeat(Lesson);
            Assert.AreEqual(2, asked);
            Assert.AreSame(Lesson, GuidedTour.Current);
            Assert.AreNotEqual(first, SceneManager.GetActiveScene().path);
            Assert.IsNull(LayoutActions.OpenName);
            Assert.IsEmpty(LayoutActions.Rows, "the layouts of the model before are not of this one");
            Assert.AreEqual(0, Where("Mill").z, 1e-3);
            CollectionAssert.AreEqual(new[] { "U-line" }, LayoutFiles.Names(first));
        }

        /// <summary>To stay in the layout is an answer: the help does not go over it.</summary>
        [Test]
        public void WhoCancelsStaysInTheLayout()
        {
            Do("A layout of its own");
            Do("Move them into a U");
            LayoutActions.Ask = (_, _, _, _, _) => 1;
            Step("Back to the base").Help();
            Step("Both in one experiment").Help();
            Assert.AreEqual("U-line", LayoutActions.OpenName);
            Assert.Less(Where("Mill").z, -5);
            Assert.AreEqual(1, UnityCompat.FindAny<Experimenter>().Scenarios.Count);
        }

        [Test]
        public void TheFinishedModelShowsTheBaseAndHasTheLayout()
        {
            GuidedTour.MakeFinished(Lesson);
            Assert.IsNull(LayoutActions.OpenName);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(0, Where("Mill").z, 1e-3);
            LayoutActions.Open("U-line");
            Assert.IsTrue(Step("Save the layout").Done, Missing(Step("Save the layout")));
        }
    }
}
