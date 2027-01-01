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
    /// <summary>The tutorial of the setups: its steps, and that its cards say what its runs and its experiment give.</summary>
    public class SetupsTourTests
    {
        private const string Folder = "Assets/__SetupsTourTest__";
        private const string InOrder = "In order", NoLimit = "No limit", Tight = "At most 2", Chosen = "At most 10";
        private static readonly string[] BeforeTheExperiment = { "A change of colour takes time", "Keep to one colour", "Group, but with a limit", "What tells the rules apart", "Four rules" };
        private Scene scene;
        private string prefs;

        private static Tour Lesson => SetupsTour.Tour;
        private static Tour.Step Step(string name) => Lesson.Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static Experimenter Experimenter => UnityCompat.FindAll<Experimenter>().Single();
        private static UnityQueue Waiting => UnityCompat.FindAll<UnityQueue>().Single();

        [SetUp]
        public void SetUp()
        {
            prefs = Tour.Prefs;
            Tour.Prefs = "SimuLean.SetupsTourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            AssetDatabase.CreateFolder("Assets", "__SetupsTourTest__");
            bool beside = !string.IsNullOrEmpty(SceneManager.GetActiveScene().path);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, beside ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("Simulation Clock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);   // as a new model has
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

        private static RunResults RunNow()
        {
            var run = HeadlessSceneRun.Start();
            Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), "the run ends");
            Assert.IsNull(run.Error);
            return run.Results;
        }

        private static List<ResultRun> RunTheRules()
        {
            Assert.IsNull(Experimenter.Validate());
            var runs = Experimenter.RunHeadlessNow().ToList();
            Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error));
            return runs;
        }

        private static double Of(RunResults results, string element, string metric) => results.Find(ResultScope.Element, element)[metric];
        private static string Slowest(string colour) => ResultMetrics.Tally("time", ResultMetrics.TallyMax, colour);

        // the mean of a rule and the half-width of its interval, as the Results tab has them
        private static (double mean, double half) Interval(IEnumerable<ResultRun> runs, string rule, string metric)
        {
            var s = SimuLean.Optimization.StudySpec.IntervalOf(runs.Where(r => r.Scenario == rule).Select(r => r.Metrics[metric]), 0.95);
            return (Convert.ToDouble(s["mean"]), Convert.ToDouble(s["halfWidth"]));
        }

        private static void ClearlyMore((double mean, double half) more, (double mean, double half) less, string what)
            => Assert.Greater(more.mean - more.half, less.mean + less.half, what);

        /// <summary>Every step in its order, by its help, and what the cards say of each run.</summary>
        [Test]
        public void GroupingMakesMoreOrdersButBlueAndBlackWaitAndTheLimitBalancesThem()
        {
            var runs = new Dictionary<string, RunResults>();
            List<ResultRun> experiment = null;
            for (int i = 0; i < Lesson.Steps.Length; i++)
            {
                var step = Lesson.Steps[i];
                if (step.Needs == Tour.Needs.Play) continue;
                if (step.Needs == Tour.Needs.Saving) EditorSceneManager.MarkSceneDirty(scene);
                TourParts.Began(Lesson.Id + "." + i);
                Assert.IsFalse(step.Done, step.Name + ": not done before");
                step.Marks?.Invoke().ToList();
                if (step.Needs == Tour.Needs.Run)
                {
                    runs[step.Name] = RunNow();
                    Assert.IsTrue(step.Parts()[0].done, step.Name + ": the run is seen");
                    string said = step.Answer();
                    TestContext.WriteLine(step.Name + ": " + said);
                    Assert.IsNotNull(said, step.Name);
                }
                else if (step.Needs == Tour.Needs.Experiment) experiment = RunTheRules();
                else
                {
                    step.Help();
                    Assert.IsTrue(step.Done, step.Name + ": done after. " + Missing(step));
                }
            }
            Assert.IsEmpty(ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString()), "the model has no errors");

            RunResults ordered = runs["A day in numbers"], grouped = runs["Who gains, and who waits?"];
            Assert.Greater(Of(grouped, "Exit", ResultMetrics.Input), 1.2 * Of(ordered, "Exit", ResultMetrics.Input));
            foreach (string colour in new[] { "blue", "black" }) Assert.Greater(Of(grouped, "Exit", Slowest(colour)), 3 * Of(grouped, "Exit", Slowest("yellow")), colour + " waits for the yellow");

            Assert.AreEqual(SetupsTour.Rules.Length * SetupsTour.Days, experiment.Count);
            foreach (var rule in SetupsTour.Rules)
                TestContext.WriteLine(rule.name + ": " + string.Join(" · ", new[] { SetupsTour.Out, SetupsTour.Longest, SetupsTour.Changing }.Select(m =>
                    string.Format(CultureInfo.InvariantCulture, "{0} {1:0.000} ± {2:0.000}", m, Interval(experiment, rule.name, m).mean, Interval(experiment, rule.name, m).half))));
        }

        /// <summary>What the last card says does not depend on the twenty days that the experiment begins with.</summary>
        [Test]
        public void TheRulesCompareTheSameWithOtherDays([Values(1, 101, 201, 301, 401)] int seed)
        {
            foreach (string name in BeforeTheExperiment) Step(name).Help();
            SetSeed(seed);
            var runs = RunTheRules();
            (double, double) Orders(string rule) => Interval(runs, rule, SetupsTour.Out);
            (double, double) Waits(string rule) => Interval(runs, rule, SetupsTour.Longest);
            ClearlyMore(Orders(NoLimit), Orders(InOrder), "grouping makes more orders");
            ClearlyMore(Orders(Chosen), Orders(Tight), "too low a limit brings the changes back");
            ClearlyMore(Orders(Tight), Orders(InOrder), "and is better than none of it");
            ClearlyMore(Waits(NoLimit), Waits(Chosen), "without a limit the longest wait is longer");
            ClearlyMore(Waits(InOrder), Waits(Chosen), "and in order of arrival too");
            Assert.Greater(Orders(NoLimit).Item1, Orders(Chosen).Item1, "the limit costs some orders");
        }

        /// <summary>The figures written in the last card are those of many days: the twenty that the experiment begins with happen to give more.</summary>
        [Test]
        public void TheFiguresOfTheLastCardAreThoseOfManyDays()
        {
            foreach (string name in BeforeTheExperiment) Step(name).Help();
            var runs = new List<ResultRun>();
            foreach (int seed in Enumerable.Range(0, 15).Select(i => 1 + 100 * i)) { SetSeed(seed); runs.AddRange(RunTheRules()); }
            double Mean(string rule, string metric) => runs.Where(r => r.Scenario == rule).Average(r => r.Metrics[metric]);
            double Said(string pattern) => double.Parse(System.Text.RegularExpressions.Regex.Match(Lesson.EndText, pattern).Groups[1].Value, CultureInfo.InvariantCulture) / 100;
            double shorter = 1 - Mean(Chosen, SetupsTour.Longest) / Mean(NoLimit, SetupsTour.Longest), changing = Mean(InOrder, SetupsTour.Changing);
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture, "300 days: the longest wait {0:0.0 %} shorter, {1:0.0 %} of the day in changes", shorter, changing));
            Assert.That(Said(@"some (\d+) % shorter"), Is.EqualTo(shorter).Within(0.03));
            Assert.That(Said(@"(\d+) % of the day"), Is.EqualTo(changing).Within(0.03));
        }

        /// <summary>A row that keeps the name it was given does not hide which rule it is.</summary>
        [Test]
        public void TheLastCardSaysTheRuleOfARowThatIsNotNamed()
        {
            foreach (string name in BeforeTheExperiment) Step(name).Help();
            var scenarios = Experimenter.Scenarios;
            for (int i = 1; i < scenarios.Count; i++) scenarios[i].scenarioName = $"Scenario {i + 1}";
            RunTheRules();
            ResultsOutput.Publish(Experimenter.BuildResultSet(), ResultsOutput.ProjectRoot);
            var lines = Lesson.Steps.Last().Answer().Split('\n');
            CollectionAssert.AreEqual(SetupsTour.Rules.Select(r => r.name), lines.Select(l => l.Split(':')[0]));
        }

        /// <summary>The table is in another group of the Hierarchy than the machine: its row would stay hidden.</summary>
        [Test]
        public void TheTableIsShownOnceThePressIsSelectedAndOnlyOnce()
        {
            var shown = new List<string>();
            var ping = GuidedTour.Ping;
            GuidedTour.Ping = go => shown.Add(go.name);
            try
            {
                var step = Step("A change of colour takes time");
                GuidedTour.Reveal(step);
                Selection.activeGameObject = UnityCompat.FindAll<UnityMultiServer>().Single().gameObject;
                for (int i = 0; i < 3; i++) GuidedTour.Reveal(step);
                CollectionAssert.AreEqual(new[] { "Press", "Colour changes" }, shown);
            }
            finally { GuidedTour.Ping = ping; Selection.activeObject = null; }
        }

        private static void SetSeed(int seed)
        {
            var so = new SerializedObject(Experimenter);
            so.FindProperty("randomSeed").intValue = seed;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>By hand, for a press that always has an order waiting: a change from one colour to another comes as often as the product of their shares, so an
        /// order takes its work and, on average, 2.23 minutes of changes: some 92 in a day.</summary>
        [Test]
        public void InOrderOfArrivalThePressMakesWhatTheShareOfTheColoursGives()
        {
            double Share(string colour) => SetupsTour.Colours.Single(c => c.name == colour).share;
            double change = SetupsTour.Changes.Sum(c => Share(c.from) * Share(c.to) * c.time);
            Assert.AreEqual(2.23, change, 0.005);
            foreach (string name in BeforeTheExperiment) Step(name).Help();
            var runs = RunTheRules();
            double expected = SetupsTour.Day / (SetupsTour.Work + change);
            var (made, half) = Interval(runs, InOrder, SetupsTour.Out);
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture, "by hand {0:0.0}, simulated {1:0.0} ± {2:0.0}", expected, made, half));
            Assert.That(expected, Is.InRange(made - half, made + half));
            Assert.That(Interval(runs, InOrder, SetupsTour.Changing).mean, Is.EqualTo(change / (SetupsTour.Work + change)).Within(0.03));
        }

        /// <summary>The rules are known by their values, whatever the person calls them; without grouping the limit does not count.</summary>
        [Test]
        public void ARuleIsTickedByItsValuesAndTheRunsApart()
        {
            foreach (string name in BeforeTheExperiment) Step(name).Help();
            var step = Step("Four rules");
            var scenarios = Experimenter.Scenarios;
            foreach (var s in scenarios) s.scenarioName = "Rule " + scenarios.IndexOf(s);
            scenarios[0].parameterValues[1] = "10";
            Assert.IsTrue(step.Done, Missing(step));
            scenarios[3].replications = 1;
            CollectionAssert.AreEqual(new[] { "Runs of each scenario: 20" }, step.Parts().Where(p => !p.done).Select(p => p.what));
            scenarios[3].replications = 20;
            scenarios[2].parameterValues[1] = "3";
            Assert.AreEqual("At most 2: on, 2", Missing(step), "only the one that is not right");
            step.Help();
            Assert.IsTrue(step.Done, Missing(step));
            Assert.AreEqual(5, scenarios.Count, "the one that is the person's own stays");
        }

        [Test]
        public void OnlyWhatIsMissingHasAFrame()
        {
            var step = Step("A change of colour takes time");
            CollectionAssert.IsSubsetOf(new[] { "UnityMultiServer.Setup", "Setup.When", "Setup.Label", "Setup Matrix" }, GuidedTour.MarksOf(step));
            UnityCompat.FindAll<UnityMultiServer>().Single().setup.when = SimuLean.SetupWhen.LabelChange;
            CollectionAssert.DoesNotContain(GuidedTour.MarksOf(step), "Setup.When");
            CollectionAssert.Contains(GuidedTour.MarksOf(step), "Setup.Label");

            var limit = Step("Group, but with a limit");
            CollectionAssert.Contains(GuidedTour.MarksOf(limit), "Group by setup");
            Waiting.groupBySetup = true;
            CollectionAssert.Contains(GuidedTour.MarksOf(limit), "Most in a row");
            CollectionAssert.DoesNotContain(GuidedTour.MarksOf(limit), "Group by setup");
        }

        /// <summary>The names the step says are those the window shows.</summary>
        [Test]
        public void TheParametersAreOfferedWithTheNamesTheStepGives()
        {
            var offered = new SimuLean.Optimization.ParameterSpec { target = SimuLean.Optimization.ParameterTarget.Element, element = Waiting }.Options().Select(o => o.Label).ToList();
            foreach (var (what, _) in Step("What tells the rules apart").Parts()) CollectionAssert.Contains(offered, what);
        }
    }
}
