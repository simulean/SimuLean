using System;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The guided tour does what it says: each of its steps that works on the model, done by <i>Do it for me</i>, is not done before and is done after,
    /// and at the end there is a model that runs and an experiment that answers.</summary>
    public class GuidedTourTests
    {
        private const string Folder = "Assets/__GuidedTourTest__";
        private Scene scene, before;

        [SetUp]
        public void SetUp()
        {
            before = SceneManager.GetActiveScene();
            AssetDatabase.CreateFolder("Assets", "__GuidedTourTest__");
            bool beside = !string.IsNullOrEmpty(before.path);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, beside ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            new GameObject("Simulation Clock").AddComponent<UnitySimClock>();   // as a new model has: the runs take its length
            EditorSceneManager.SaveScene(scene, Folder + "/Tour_Test.unity");
            Assume.That(UnityCompat.FindAny<SElement>() == null, "another open scene has elements: the tour looks at what is open");
        }

        [TearDown]
        public void TearDown()
        {
            if (SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static void DoIt(string name)
        {
            var step = GuidedTour.Steps.Single(s => s.Name == name);
            Assert.IsFalse(step.Done, name + ": not done before");
            step.Help();
            Assert.IsTrue(step.Done, name + ": done after. " + string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what)));
        }

        [Test]
        public void DoingEachStepMakesAModelThatRunsAndAnExperimentThatAnswers()
        {
            DoIt("Where the parts come in");
            DoIt("Where they wait, are worked and leave");
            DoIt("The way they go");
            DoIt("How long the machine takes");
            DoIt("Save it");
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString()), "the model has no errors");

            var run = HeadlessSceneRun.Start();
            Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), "the run ends");
            var results = GuidedTour.Steps.Single(s => s.Name == "The results of a run");
            Assert.IsTrue(results.Parts()[0].done, "the run of this model is seen");

            DoIt("A question for an experiment");
            var experiment = UnityCompat.FindAny<Experimenter>();
            Assert.IsNull(experiment.Validate());
            var waits = experiment.RunHeadlessNow().GroupBy(r => r.Scenario).ToDictionary(g => g.Key, g => g.Average(r => r.Metrics["wait"]));
            Assert.That(waits["One server"], Is.InRange(3, 15), "8 s in the long run (arrivals every 5 s at random, 4 s of work)");
            Assert.Less(waits["Two servers"], waits["One server"] / 3, "far shorter, as the last card says");
        }

        /// <summary>Whoever stays in the Connect tool cannot select the machine of the next step: the tour waits until it is left.</summary>
        [Test]
        public void ConnectingEndsOnceTheToolIsLeft()
        {
            foreach (string name in new[] { "Where the parts come in", "Where they wait, are worked and leave", "The way they go" }) GuidedTour.Steps.Single(s => s.Name == name).Help();
            var step = GuidedTour.Steps.Single(s => s.Name == "The way they go");
            Assert.IsTrue(step.Done);

            SimuLeanConnectTool.Activate();
            Assert.IsFalse(step.Done, "still in Connect");
            step.Help();
            Assert.IsTrue(step.Done, "left");
        }

        /// <summary>A person may do the steps in another order, or only part of one: what is missing is added, what is there is left.</summary>
        [Test]
        public void HelpAddsOnlyWhatIsMissing()
        {
            SimuLeanWindow.PlaceFromLibrary("Queue", new Vector3(20, 0, 0));
            GuidedTour.Steps.Single(s => s.Name == "Where the parts come in").Help();
            GuidedTour.Steps.Single(s => s.Name == "Where they wait, are worked and leave").Help();

            Assert.AreEqual(1, UnityCompat.FindAll<UnityQueue>().Length);
            Assert.AreEqual(4, UnityCompat.FindAll<SElement>().Length);
        }

        [Test]
        public void EveryStepSaysWhatToDoInAFewWordsAndHasHelp()
        {
            foreach (var step in GuidedTour.Steps)
            {
                Assert.IsNotNull(step.Help, step.Name);
                Assert.LessOrEqual(step.Text.Length, 240, step.Name);
            }
            CollectionAssert.AllItemsAreUnique(GuidedTour.Steps.Select(s => s.Name));
        }
    }
}
