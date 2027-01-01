using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The tutorials do what they say: each step that works on the model, done by <i>Do it for me</i>, is not done before and is done after, and at the
    /// end there is a model without errors whose runs show what the last card says.</summary>
    public class GuidedTourTests
    {
        private const string Folder = "Assets/__GuidedTourTest__";
        private static Scene scene => SceneManager.GetActiveScene();   // asked each time: a layout opens the scene again
        private string prefs;
        private Tour followed, seen;

        private bool windowBefore;

        [SetUp]
        public void SetUp()
        {
            windowBefore = UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().Length > 0;
            prefs = Tour.Prefs;
            followed = GuidedTour.Current;
            seen = GuidedTour.Seen;
            Tour.Prefs = "SimuLean.TourTest.";   // the progress of whoever runs the tests stays as it is
            TourParts.Forget();
            AssetDatabase.CreateFolder("Assets", "__GuidedTourTest__");
            SimuLeanModels.ModelsFolderOverride = Folder + "/Models";   // what a tutorial saves beside its model
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);   // alone: a layout is refused with another scene beside it
            var clock = UnityCompat.FindAny<UnitySimClock>();   // the editor with windows sets a new scene up by itself: two clocks, and the length would be on either
            if (clock == null) clock = new GameObject("SimClock").AddComponent<UnitySimClock>();
            clock.UseFixedSeed(1);   // as a new model has: the runs take its length
            EditorSceneManager.SaveScene(scene, $"{Folder}/Tour_{Guid.NewGuid():N}.unity");   // a name of its own: the last run is known by its model
        }

        [TearDown]
        public void TearDown()
        {
            // the one that a tutorial opens when it begins
            if (!windowBefore) foreach (var w in UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>()) w.Close();
            GuidedTour.Playing = GuidedTour.InPlay;
            GuidedTour.Seen = null;
            GuidedTour.Leave();
            foreach (var tour in GuidedTour.All) tour.Forget();
            Tour.Prefs = prefs;
            GuidedTour.Current = followed;
            GuidedTour.Seen = seen;
            TourParts.Forget();
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static Tour The(string id) => GuidedTour.All.Single(t => t.Id == id);
        private static Tour.Step Step(string tour, string name) => The(tour).Steps.Single(s => s.Name == name);
        private static string Missing(Tour.Step step) => string.Join(", ", step.Parts().Where(p => !p.done).Select(p => p.what));
        private static IEnumerable<string> Errors() => ModelProblems.Collect().Where(p => p.Severity == MessageType.Error).Select(p => p.ToString());

        /// <summary>What came out of the steps that run the model, by the step's name.</summary>
        private sealed class Outcome
        {
            public readonly Dictionary<string, RunResults> Runs = new Dictionary<string, RunResults>();
            public readonly Dictionary<string, List<ResultRun>> Experiments = new Dictionary<string, List<ResultRun>>();
            public double Of(string step, string element, string metric) => Runs[step].Find(ResultScope.Element, element)[metric];
            public double Mean(string step, string scenario, string metric) => Experiments[step].Where(r => r.Scenario == scenario).Average(r => r.Metrics[metric]);
        }

        // Every step in its order, by its help; those of the windows and of Play need a person before the screen.
        private Outcome Follow(string id)
        {
            var tour = The(id);
            var outcome = new Outcome();
            GuidedTour.LayBase(tour);
            EditorSceneManager.SaveScene(scene);
            for (int i = 0; i < tour.Steps.Length; i++)
            {
                var step = tour.Steps[i];
                if (step.Needs == Tour.Needs.Windows || step.Needs == Tour.Needs.Play) continue;
                if (step.Needs == Tour.Needs.Saving) EditorSceneManager.MarkSceneDirty(scene);
                TourParts.Began(tour.Id + "." + i);
                Assert.IsFalse(step.Done, step.Name + ": not done before");
                step.Marks?.Invoke().ToList();
                if (step.Needs == Tour.Needs.Run)
                {
                    Assert.IsFalse(step.Parts()[0].done, step.Name + ": a run made before the step does not count");
                    var run = HeadlessSceneRun.Start();
                    Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), step.Name + ": the run ends");
                    Assert.IsNull(run.Error, step.Name);
                    Assert.IsTrue(step.Parts()[0].done, step.Name + ": the run is seen");
                    outcome.Runs[step.Name] = run.Results;
                }
                else if (step.Needs == Tour.Needs.Experiment)
                {
                    var (experiment, models) = Ready();
                    Assert.IsNull(experiment.Validate(models, new List<string>()), step.Name);
                    outcome.Experiments[step.Name] = experiment.RunHeadlessNow(models).ToList();
                    Assert.IsEmpty(outcome.Experiments[step.Name].Where(r => r.Error != null).Select(r => r.Error), step.Name);
                }
                else
                {
                    step.Help();
                    Assert.IsTrue(step.Done, step.Name + ": done after. " + Missing(step));
                }
            }
            Assert.IsEmpty(Errors(), "the model has no errors");
            foreach (var step in tour.Steps.Where(s => s.Needs == Tour.Needs.Nothing && !s.InLayout)) Assert.IsTrue(step.Done, step.Name + ": still done at the end. " + Missing(step));
            return outcome;
        }

        // the experiment of the open model with the layouts it runs, as Run All makes them
        private static (Experimenter experiment, Dictionary<string, SimulationConfig> models) Ready()
        {
            var experiment = UnityCompat.FindAny<Experimenter>();
            return LayoutExperiments.ModelsFor(experiment, experiment.LayoutsRun, new List<string>());
        }

        [Test]
        public void TheFirstModelRunsAndItsExperimentAnswers()
        {
            var outcome = Follow("FirstModel");
            double one = outcome.Mean("The answer", "One server", "wait"), two = outcome.Mean("The answer", "Two servers", "wait");
            TestContext.WriteLine($"wait: {one:0.0} with one server, {two:0.0} with two");
            Assert.That(one, Is.InRange(3, 15), "8 s in the long run (arrivals every 5 s at random, 4 s of work)");
            Assert.Less(two, one / 3, "far shorter, as the last card says");
        }

        [Test]
        public void TenLongRunsAgreeWithTheTheoryAndTheShortOnesSayLittle()
        {
            var outcome = Follow("SingleServer");
            (double mean, double half) Wait(string step)
            {
                var waits = outcome.Experiments[step].Select(r => r.Metrics["wait"]).ToList();
                double mean = waits.Average();
                return (mean, 2.262 * Math.Sqrt(waits.Sum(w => (w - mean) * (w - mean)) / (waits.Count - 1) / waits.Count));   // Student's t, 9 degrees of freedom
            }
            double day = outcome.Of("One day against the formula", "Queue", ResultMetrics.StayAvg);
            var shorter = Wait("Ten days");
            var longer = Wait("Ten long runs");
            TestContext.WriteLine($"wait: one day {day:0.0}, ten days {shorter.mean:0.00} ± {shorter.half:0.00}, ten long runs {longer.mean:0.00} ± {longer.half:0.00}");
            Assert.Greater(Math.Abs(day - 4), 0.5, "one day is not an answer");
            Assert.Greater(shorter.half, 0.75, "ten days: a wide interval");
            Assert.Less(longer.half, 0.4);
            Assert.That(4, Is.InRange(longer.mean - longer.half, longer.mean + longer.half), "the theory is inside");
        }

        [Test]
        public void WithTheRuleTheUrgentOrdersTakeFarLessAndTheOthersALittleMore()
        {
            var outcome = Follow("Decisions");
            double Time(string step, string kind) => outcome.Mean(step, "As it is", kind + "_orders");
            double urgent = Time("How long does each take?", "urgent"), normal = Time("How long does each take?", "normal"), urgentAfter = Time("And now?", "urgent"), normalAfter = Time("And now?", "normal");
            TestContext.WriteLine($"urgent {urgent:0.0} -> {urgentAfter:0.0}, normal {normal:0.0} -> {normalAfter:0.0}");
            Assert.That(urgent, Is.EqualTo(normal).Within(15).Percent, "about the same without the rule");
            Assert.Less(urgentAfter, urgent / 2);
            Assert.Greater(normalAfter, normal);
            Assert.Less(normalAfter, normal * 1.5);
        }

        [Test]
        public void WithTheTwoReactionsTheBufferHoldsEightAndAsManyPartsComeOut()
        {
            var outcome = Follow("Reactions");
            const string Without = "First, without a rule", With = "The same run, with the rule";
            double full = outcome.Of(Without, "Buffer", ResultMetrics.ContentMax), made = outcome.Of(Without, "Exit", ResultMetrics.Input);
            double held = outcome.Of(With, "Buffer", ResultMetrics.ContentMax), madeWith = outcome.Of(With, "Exit", ResultMetrics.Input);
            TestContext.WriteLine($"buffer max {full} -> {held}, made {made} -> {madeWith}");
            Assert.AreEqual(100, full, "it fills up");
            Assert.AreEqual(8, held);
            Assert.That(madeWith, Is.EqualTo(made).Within(1).Percent);
        }

        [Test]
        public void WithTheListTheUrgentPartsHardlyWaitAndTheAssemblyIsFed()
        {
            var outcome = Follow("Lists");
            double urgent = outcome.Of("Who waits", "Urgent Buffer", ResultMetrics.StayAvg), normal = outcome.Of("Who waits", "Normal Buffer", ResultMetrics.StayAvg);
            double assembled = outcome.Of("Who waits", "Exit", ResultMetrics.Input);
            TestContext.WriteLine($"stay: urgent {urgent:0.0}, normal {normal:0.0}; assembled {assembled}");
            Assert.Less(urgent, 3);
            Assert.Greater(normal, urgent * 3);
            Assert.Greater(assembled, 300, "about one assembly every 8 s in an hour");
        }

        [Test]
        public void TwoOperatorsAreFarBetterThanOneAndTheThirdAddsNothing()
        {
            var outcome = Follow("SharedResources");
            double Wait(string scenario) => outcome.Mean("How many are enough", scenario, "wait");
            double one = Wait("One operator"), two = Wait("Two operators"), three = Wait("Three operators");
            TestContext.WriteLine($"wait: {one:0.0} with one, {two:0.0} with two, {three:0.0} with three");
            Assert.Greater(one, 20 * two, "the parts pile up");
            Assert.That(three, Is.EqualTo(two).Within(1).Or.EqualTo(two).Within(15).Percent, "the third has nothing left to do");
        }

        /// <summary>The engine against queueing theory (docs/guide/validation.md): λ = 0.8 and μ = 1 per minute, so Wq = 4, Lq = 3.2, W = 5 and the server busy 0.8 of the time.</summary>
        [Test]
        public void TheSingleServerMatchesQueueingTheory()
        {
            GuidedTour.LayFinished(The("SingleServer"));
            var experiment = UnityCompat.FindAny<Experimenter>();
            experiment.Scenarios.Single().replications = 5;
            foreach (var (name, element, statistic) in new[] { ("Lq", "Queue", ResultMetrics.ContentAvg), ("W", "Exit", "tally:time_in_system:mean"), ("rho", "Server", ResultMetrics.Utilization) })
                experiment.Metrics.Add(new MetricSpec { name = name, scope = MetricScope.Element, element = TourParts.The<SElement>(element), statistic = statistic });
            var runs = experiment.RunHeadlessNow().ToList();
            Assert.AreEqual(5, runs.Count);
            Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error));
            double Mean(string metric) => runs.Average(r => r.Metrics[metric]);
            Assert.AreEqual(4.0, Mean("wait"), 0.4, "Wq");
            Assert.AreEqual(3.2, Mean("Lq"), 0.35, "Lq");
            Assert.AreEqual(5.0, Mean("W"), 0.4, "W");
            Assert.AreEqual(0.8, Mean("rho"), 0.02, "utilisation");
        }

        [Test]
        public void TheSecondVehicleKeepsUpAndTheThirdSavesLittle()
        {
            var outcome = Follow("Vehicles");
            double Wait(string scenario) => outcome.Mean("The answer", scenario, "wait");
            double one = Wait("One vehicle"), two = Wait("Two vehicles"), three = Wait("Three vehicles");
            TestContext.WriteLine($"wait: {one:0.0} with one, {two:0.0} with two, {three:0.0} with three");
            Assert.Greater(one, 10 * two, "the pallets pile up");
            Assert.Less(three, two);
            Assert.Less(two - three, (one - two) / 10, "little more");
        }

        [Test]
        [RequiresPack(SimuLeanPacks.Roads)]
        public void ByTheFastestWayTheyDriveMoreAndTheOrdersWaitLess()
        {
            var outcome = Follow("Roads");
            double Of(string scenario, string metric) => outcome.Mean("Metres against minutes", scenario, metric);
            double shortWait = Of("The shortest way", "wait"), fastWait = Of("The fastest way", "wait"), shortMetres = Of("The shortest way", "metres"), fastMetres = Of("The fastest way", "metres");
            TestContext.WriteLine($"wait {shortWait:0.0} -> {fastWait:0.0} min, metres {shortMetres:0} -> {fastMetres:0}");
            Assert.Greater(shortWait, 2 * fastWait);
            Assert.Greater(fastMetres, shortMetres * 1.1);
        }

        [Test]
        public void WithThePlannerHardlyAnyOrderIsLate()
        {
            var outcome = Follow("Planner");
            double Of(string scenario, string metric) => outcome.Mean("Which is better?", scenario, metric);
            TestContext.WriteLine($"late {Of("The rule", "late"):0.0} -> {Of("The planner", "late"):0.0} orders, metres {Of("The rule", "metres"):0} -> {Of("The planner", "metres"):0}");
            Assert.Greater(Of("The rule", "late"), 100, "of some 1200 orders");
            Assert.Less(Of("The planner", "late"), Of("The rule", "late") / 5);
            Assert.Less(Of("The planner", "metres"), Of("The rule", "metres"));
        }

        // the steps of a finished model that are not done in it
        private static IEnumerable<string> Undone(Tour tour)
            => tour.Steps.Where(s => s.Needs == Tour.Needs.Nothing && !s.InLayout && !s.Done).Select(s => s.Name + ": " + Missing(s));

        private static IEnumerable<string> Ids() => GuidedTour.All.Where(t => !t.LacksPack).Select(t => t.Id);

        [TestCaseSource(nameof(Ids))]
        public void TheFinishedModelHasNoErrorsAndRuns(string id)
        {
            var tour = The(id);
            GuidedTour.LayFinished(tour);
            EditorSceneManager.SaveScene(scene);
            Assert.IsEmpty(Undone(tour));
            Assert.IsEmpty(Errors());
            Assert.IsNull(Selection.activeObject, "nothing is selected: the person begins by looking");

            var run = HeadlessSceneRun.Start();
            Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)), "the run ends");
            Assert.IsNull(run.Error);
            foreach (var exit in UnityCompat.FindAll<UnitySink>()) Assert.Greater(run.Results.Find(ResultScope.Element, exit.name)[ResultMetrics.Input], 0, exit.name);
            Assert.LessOrEqual(UnityCompat.FindAll<Experimenter>().Length, 1);
            if (UnityCompat.FindAny<Experimenter>() == null) return;
            var (experiment, models) = Ready();
            Assert.IsNull(experiment.Validate(models, new List<string>()), "its experiment is ready to run");
        }

        /// <summary>It is a model of its own: whoever is half-way through the tutorial finds it as they left it.</summary>
        [Test]
        public void SeeingItFinishedLeavesTheProgressAsItWas()
        {
            var tour = The("Reactions");
            tour.ScenePath = scene.path;
            tour.At = 3;
            var made = GuidedTour.MakeFinished(tour);
            tour.FinishedModel = made.ScenePath;
            Assert.AreEqual(made.ScenePath, SceneManager.GetActiveScene().path, "it opens");
            Assert.AreEqual("Signals_and_Reactions_Finished", made.Name);
            Assert.AreEqual(tour.About, made.Description, "its card says what it is");
            Assert.IsTrue(made.FromTutorial, "kept apart from the person's own");
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty, "saved with all its steps");
            Assert.IsEmpty(Undone(tour));
            Assert.AreEqual(3, tour.At);
            Assert.IsTrue(tour.Unfinished);
            Assert.IsFalse(tour.Finished);

            AssetDatabase.DeleteAsset(made.Folder);
            Assert.IsEmpty(tour.FinishedModel, "deleted: the next time it is made again");
        }

        [Test]
        public void TheLogicOfTheReactionsShowsTheirSignalAndWhatTheirActionsWrite()
        {
            GuidedTour.LayFinished(The("Reactions"));
            var answer = (JObject)SimuLeanCommands.Model("", true, "", "logic");
            var reactions = (JArray)answer["reactions"];
            Assert.IsNotNull(reactions, "the reactions: " + answer);
            foreach (var r in reactions)
            {
                var decisions = (JArray)r["decisions"];
                Assert.AreEqual(1, decisions.Count, $"reaction {r["name"]}: one decision");
                var d = decisions[0];
                StringAssert.StartsWith("When ", (string)d["say"], $"reaction {r["name"]}: its signal first");
                Assert.AreEqual("signal", ((string)d["settings"][0]).Split(' ')[0], $"reaction {r["name"]}: its raw settings");
                if (d["settings"].Any(x => ((string)x).StartsWith("actions[")))
                    Assert.IsTrue(d["writes"] != null || (bool?)d["viewOnly"] == true, $"reaction {r["name"]}: what it writes");
            }
        }

        [Test]
        public void TheModelOfTheListsIsExtractedWholeAndEveryListAndAssemblyWorks()
        {
            GuidedTour.LayFinished(The("Lists"));
            var cfg = SceneExtractor.Extract().Config;
            var clock = new SimClock(1);
            var factory = new HeadlessModelFactory(clock);
            Dictionary<string, Element> elements = factory.BuildModel(cfg);
            factory.StartModel();
            clock.AdvanceClock(2000);

            Assert.AreEqual(cfg.Elements.Count, elements.Count, "every extracted element is built");
            var combiners = elements.Values.OfType<Combiner>().ToList();
            Assert.IsNotEmpty(combiners, "it has a combiner");
            foreach (var c in combiners) Assert.Greater(c.GetStatsOutputCount(), 0, $"{c.Name} produced units headless");
            foreach (var s in elements.Values.OfType<Sink>()) Assert.Greater(s.GetStatsInputCount(), 0, $"{s.Name} received items headless");
            Assert.AreEqual(2, factory.Lists.Count);
            foreach (var l in factory.Lists) Assert.Greater(l.Value.Pulled, 0, $"list {l.Key} was pulled from");
        }

        /// <summary>Whoever stays in the Connect tool cannot select the machine of the next step: the tour waits until it is left.</summary>
        [Test]
        public void ConnectingEndsOnceTheToolIsLeft()
        {
            foreach (string name in new[] { "Where the parts come in", "Where they wait, are worked and leave", "The way they go" }) Step("FirstModel", name).Help();
            var step = Step("FirstModel", "The way they go");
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
            Step("FirstModel", "Where the parts come in").Help();
            Step("FirstModel", "Where they wait, are worked and leave").Help();

            Assert.AreEqual(1, UnityCompat.FindAll<UnityQueue>().Length);
            Assert.AreEqual(4, UnityCompat.FindAll<SElement>().Length);
        }

        /// <summary>The step does not end while its text is being written: the card with the rest of it would go.</summary>
        [Test]
        public void ALabelHalfWrittenIsNotDone()
        {
            GuidedTour.LayBase(The("Decisions"));
            var step = Step("Decisions", "Two kinds of order");
            var orders = UnityCompat.FindAll<UnitySource>().Single();
            orders.createLabels.Add("family = pick");
            Assert.IsFalse(step.Done);
            orders.createLabels[0] = "family=pick(0.5, \"A\", 0.5, \"B\")";
            Assert.IsTrue(step.Done, "spaces and the kind of quotes do not count");
        }

        /// <summary>The second reaction is begun by hand and its signal not chosen yet: the help goes on with it instead of adding a third.</summary>
        [Test]
        public void HelpFinishesTheReactionThatThePersonHasBegun()
        {
            GuidedTour.LayBase(The("Reactions"));
            foreach (string name in new[] { "Something that listens", "When it is full", "Stop the supply" }) Step("Reactions", name).Help();
            ReactionsSection.Create(UnityCompat.FindAny<UnityQueue>());
            Step("Reactions", "When it is drained").Help();

            Assert.IsTrue(Step("Reactions", "When it is drained").Done);
            Assert.AreEqual(2, UnityCompat.FindAll<UnityReaction>().Length);
        }

        /// <summary>A reaction's name is its id in the model: two of one element made with <i>+ Reaction</i> would not run with the same one.</summary>
        [Test]
        public void TwoReactionsOfOneElementHaveDifferentNames()
        {
            var queue = SimuLeanWindow.PlaceFromLibrary("Queue", Vector3.zero).GetComponent<UnityQueue>();
            Assert.AreNotEqual(ReactionsSection.Create(queue).name, ReactionsSection.Create(queue).name);
        }

        [Test]
        public void EachTourKeepsItsOwnProgress()
        {
            Tour one = The("Decisions"), other = The("Lists");
            one.ScenePath = scene.path;
            one.At = 3;
            Assert.IsTrue(one.Unfinished);
            Assert.AreEqual($"step 4 of {one.Steps.Length}", one.Progress);
            Assert.IsFalse(other.EverStarted || other.Unfinished);

            one.At = one.Steps.Length;
            one.Finished = true;
            Assert.IsFalse(one.Unfinished);
            Assert.AreEqual("done", one.Progress);
            Assert.IsFalse(other.Finished);
        }

        // the tutorial followed at one of its steps, its model in this scene
        private Tour Follow(string id, string step, string path = null)
        {
            var tour = The(id);
            tour.ScenePath = path ?? scene.path;
            tour.At = Array.FindIndex(tour.Steps, s => s.Name == step);
            GuidedTour.Current = tour;
            return tour;
        }

        private string AnotherScene(string name)
        {
            string path = $"{Folder}/{name}.unity";
            Assert.IsTrue(AssetDatabase.CopyAsset(scene.path, path));
            return path;
        }

        /// <summary>Unity discards what is changed in Play: a step ticked with it would be done with nothing in the model.</summary>
        [Test]
        public void AStepThatChangesTheModelIsNeitherDoneNorHelpedInPlay()
        {
            var tour = The("Reactions");
            GuidedTour.LayBase(tour);
            tour.ScenePath = scene.path;
            int at = tour.At = Array.FindIndex(tour.Steps, s => s.Needs == Tour.Needs.Nothing);
            GuidedTour.Current = tour;
            GuidedTour.Playing = () => true;
            GuidedTour.Help();
            Assert.IsFalse(tour.Steps[at].Done, "the help does nothing in Play");

            tour.Steps[at].Help();
            Assert.IsTrue(tour.Steps[at].Done, Missing(tour.Steps[at]));
            GuidedTour.Look();
            Assert.AreEqual(at, tour.At, "not in Play");
            GuidedTour.Playing = () => false;
            GuidedTour.Look();
            Assert.AreEqual(at + 1, tour.At, "once it has stopped");
        }

        [Test]
        public void PlayingAnotherSceneDoesNotAdvanceTheTutorial([Values] bool here)
        {
            var tour = Follow("FirstModel", "Watch it work", here ? null : AnotherScene("Mine"));
            int at = tour.At;
            GuidedTour.Playing = () => true;
            TourParts.Began(tour.Id + "." + at);
            GuidedTour.Look();
            TourParts.Played = 1000;
            GuidedTour.Look();
            GuidedTour.Next();
            Assert.AreEqual(here ? at + 1 : at, tour.At);
        }

        /// <summary>Nothing that is done proves that something has been seen: the person says so. What there was to see is said then, and again after Play has reloaded all.</summary>
        [Test]
        public void AStepThatAsksToLookWaitsForNextAndThenSaysWhatThereWasToSee()
        {
            var tour = Follow("FirstModel", "Watch it work");
            int at = tour.At;
            GuidedTour.Look();
            GuidedTour.Next();
            Assert.AreEqual(at, tour.At, "not before it has been played");
            TourParts.Played = 1000;
            GuidedTour.Look();
            Assert.AreEqual(at, tour.At, "it does not go on by itself");
            Assert.IsNull(tour.Found(at));
            GuidedTour.Next();
            Assert.AreEqual(at + 1, tour.At);
            StringAssert.StartsWith("Yes, at times", tour.Found(at));
            GuidedTour.Next();
            Assert.AreEqual(at + 1, tour.At, "one press, one step");
        }

        /// <summary>With the windows arranged from before, the first step passed before anybody read it, and the tutorial seemed to begin at the second.</summary>
        [Test]
        public void AFirstStepThatIsAlreadyDoneIsReadUntilNext()
        {
            var tour = Follow("FirstModel", "Your windows");
            var step = tour.Steps[0];
            var parts = step.Parts;
            bool done = true;
            try
            {
                step.Parts = () => new[] { ("The windows", done) };
                GuidedTour.Leave();
                GuidedTour.Current = tour;
                GuidedTour.GoOn(tour);
                GuidedTour.Look();
                GuidedTour.Look();
                Assert.AreEqual(0, tour.At, "it does not pass by itself");
                done = false;
                GuidedTour.Look();
                done = true;
                GuidedTour.Look();
                Assert.AreEqual(0, tour.At, "nor when a window was covered for a moment");
                GuidedTour.Next();
                Assert.AreEqual(1, tour.At);

                // one that is done afterwards goes on by itself, as any other
                tour.At = 0;
                done = false;
                GuidedTour.GoOn(tour);
                GuidedTour.Look();
                var help = step.Help;
                step.Help = () => done = true;
                try { GuidedTour.Help(); } finally { step.Help = help; }
                GuidedTour.Look();
                Assert.AreEqual(1, tour.At);
            }
            finally { step.Parts = parts; }
        }

        [Test]
        public void TheCardOfAStepDoneBeforehandSaysSoAndOffersOnlyNext()
        {
            var tour = The("FirstModel");
            var step = tour.Steps[0];
            var parts = step.Parts;
            var card = new TourCard(() => { }, () => { }, () => { });
            try
            {
                step.Parts = () => new[] { ("The windows", true) };
                card.Show(tour, 0, already: true);
                CollectionAssert.IsSubsetOf(new[] { "Next" }, Names(card));
                CollectionAssert.DoesNotContain(Names(card), "Skip");
                CollectionAssert.DoesNotContain(Names(card), "Do it for me");
                Assert.IsTrue(UQueryExtensions.Query<Label>(card).ToList().Any(l => l.text.StartsWith("You already have this")));
            }
            finally { step.Parts = parts; }

            List<string> Names(VisualElement of) => UQueryExtensions.Query<Button>(of).ToList().Select(b => b.text).ToList();
        }

        /// <summary>The steps that are their own proof go on by themselves; those that show something ask for one thing to find in it.</summary>
        [Test]
        public void OnlyTheStepsThatShowSomethingEndWithNextAndTheyAskForSomethingToFind()
        {
            foreach (var tour in GuidedTour.All)
                foreach (var step in tour.Steps)
                {
                    bool shows = step.Needs == Tour.Needs.Run || step.Needs == Tour.Needs.Experiment || step.Needs == Tour.Needs.Play;
                    if (shows) Assert.IsTrue(step.Look, $"{tour.Title}: {step.Name}");
                    if (step.Needs == Tour.Needs.Saving) Assert.IsFalse(step.Look, $"{tour.Title}: {step.Name}");
                    // one that also changes the model waits for Next only when it asks what has come of it, and says so then
                    bool asks = step.Needs == Tour.Needs.Nothing && step.Look;
                    if (asks) Assert.IsNotNull(step.Answer, $"{tour.Title}: {step.Name}: what there was to see");
                    if (shows || asks) StringAssert.IsMatch(@"\?|[Cc]ompare|look", step.Text, $"{tour.Title}: {step.Name}");
                }
        }

        [Test]
        public void ThePastStepsAreReadWithoutChangingTheModelNorTheProgress()
        {
            var tour = Follow("FirstModel", "The way they go");
            int at = tour.At;
            GuidedTour.Look();
            Assert.AreEqual(-1, GuidedTour.Reading, "the present one");
            EditorSceneManager.SaveScene(scene);
            GuidedTour.Read(-1);
            GuidedTour.Look();
            Assert.AreEqual(at - 1, GuidedTour.Reading);
            for (int i = 0; i < 20; i++) GuidedTour.Read(-1);
            Assert.AreEqual(0, GuidedTour.Reading, "no further than the first");
            GuidedTour.Look();
            Assert.AreEqual(at, tour.At);
            Assert.IsFalse(scene.isDirty);
            Assert.IsFalse(GuidedTour.IsMarked("Source"), "nothing is asked for");
            for (int i = 0; i < 20; i++) GuidedTour.Read(1);
            Assert.AreEqual(-1, GuidedTour.Reading, "forward again, the present one and no further");
            Assert.AreEqual(at, tour.At);
        }

        /// <summary>Where a tutorial first speaks of the clock, it says where it is: whoever begins there has not done the first one.</summary>
        [Test]
        public void EachTourSaysWhereTheSimulationClockIsTheFirstTime()
        {
            foreach (var tour in GuidedTour.All)
                if (tour.Steps.FirstOrDefault(s => s.Text.Contains("SimClock")) is Tour.Step first) StringAssert.Contains("Hierarchy", first.Text, tour.Title);
            // as its row is named in a model that SimuLean sets up
            foreach (var step in GuidedTour.All.SelectMany(t => t.Steps)) StringAssert.DoesNotContain("Simulation Clock", step.Text, step.Name);
        }

        [Test]
        public void AnObjectToClickHasAFrameInTheHierarchyUntilItIsSelected()
        {
            var step = Step("Lists", "Who waits");
            var clock = UnityCompat.FindAny<UnitySimClock>().gameObject;
            Selection.activeGameObject = null;
            CollectionAssert.Contains(GuidedTour.MarksOf(step), GuidedTour.RowOf(clock));
            Selection.activeGameObject = clock;
            CollectionAssert.DoesNotContain(GuidedTour.MarksOf(step), GuidedTour.RowOf(clock));
            CollectionAssert.Contains(GuidedTour.MarksOf(step), "Run Headless");
            Selection.activeGameObject = null;
        }

        /// <summary>With one scenario the button says Run, not Run All.</summary>
        [Test]
        public void TheRunButtonIsNamedAsTheWindowNamesIt([Values("SingleServer", "Decisions")] string id)
        {
            GuidedTour.LayFinished(The(id));
            Assert.AreEqual(1, UnityCompat.FindAny<Experimenter>().Scenarios.Count);
            foreach (string text in The(id).Steps.Select(s => s.Text).Append(The(id).About)) StringAssert.DoesNotContain("Run All", text);
        }

        /// <summary>The scenarios are ticked one by one, and the help goes on from what there is.</summary>
        [Test]
        public void EachPieceOfAnExperimentIsTickedAsItIsMade()
        {
            foreach (string name in new[] { "Where the parts come in", "Where they wait, are worked and leave" }) Step("FirstModel", name).Help();
            var step = Step("FirstModel", "A question for an experiment");
            int Ticked() => step.Parts().Count(p => p.done);
            Assert.AreEqual(0, Ticked());
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            Assert.AreEqual(1, Ticked());
            e.Parameters.Add(new ParameterSpec { target = ParameterTarget.Element, element = UnityCompat.FindAny<UnityMultiServer>(), key = "capacity" });
            Assert.AreEqual(2, Ticked());
            e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Mine", replications = 10, parameterValues = new List<string> { "1" } });
            Assert.AreEqual(4, Ticked(), "the first scenario, and its runs");
            e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = "Scenario 2", replications = 1, parameterValues = new List<string> { "1" } });
            Assert.AreEqual(3, Ticked(), "a copy is not the second, and it is short of runs");
            step.Help();
            Assert.IsTrue(step.Done, Missing(step));
            CollectionAssert.AreEqual(new[] { "Mine", "Two servers" }, e.Scenarios.Select(s => s.scenarioName));
            Assert.AreEqual(1, e.Parameters.Count);
        }

        [Test]
        public void TheRowThatIsBegunIsTheOneToWriteAndOtherwiseTheButtonThatAddsOne()
        {
            Assert.AreEqual("+ Scenario", TourParts.OneMore("Scenario", new[] { 1, 2 }, _ => true));
            Assert.AreEqual("Scenario 2", TourParts.OneMore("Scenario", new[] { 1, 2 }, x => x == 1));
        }

        /// <summary>A value of the person's own is theirs, and the frame does not ask them to write over it either.</summary>
        [Test]
        public void TheHelpOfAnExperimentKeepsAScenarioOfThePersons()
        {
            foreach (string name in new[] { "Where the parts come in", "Where they wait, are worked and leave" }) Step("FirstModel", name).Help();
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            e.Parameters.Add(new ParameterSpec { target = ParameterTarget.Element, element = UnityCompat.FindAny<UnityMultiServer>(), key = "capacity" });
            foreach (var (name, value) in new[] { ("One", "1"), ("Four, to see", "4"), ("Scenario 3", "") })
                e.Scenarios.Add(new SimuLean.Experimentation.Core.ExperimentScenario { scenarioName = name, replications = 1, parameterValues = new List<string> { value } });
            Assert.AreEqual("Scenario 3", TourParts.NextScenario(e), "the empty one");
            var step = Step("FirstModel", "A question for an experiment");
            step.Help();
            Assert.IsTrue(step.Done, Missing(step));
            CollectionAssert.AreEqual(new[] { ("One", "1"), ("Four, to see", "4"), ("Two servers", "2") }, e.Scenarios.Select(s => (s.scenarioName, s.parameterValues[0])));
            Assert.AreEqual("+ Scenario", TourParts.NextScenario(e), "none to write over");
        }

        // The SimuLean window on a page, for as long as the test lasts; it is not drawn.
        internal static void WithTheWindow(Action<SimuLeanWindow> does)
        {
            var open = UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().FirstOrDefault();
            string last = SimuLeanWindow.LastTab;
            var w = open != null ? open : ScriptableObject.CreateInstance<SimuLeanWindow>();
            try { does(w); }
            finally
            {
                if (SimuLeanWindow.TabIndex(last) >= 0) w.Take(SimuLeanWindow.TabIndex(last));
                if (open == null) UnityEngine.Object.DestroyImmediate(w);
                SimuLeanWindow.LastTab = last;
            }
        }

        [Test]
        public void TheFrameLeadsToThePageByItsSection() => WithTheWindow(w =>
        {
            string Next(string at, string page) { w.Take(SimuLeanWindow.TabIndex(at)); return TourParts.InPage(page, "control").Single(); }
            Assert.AreEqual("Build", Next("Results", "Model"));
            Assert.AreEqual("Page/Model", Next("Library", "Model"));
            Assert.AreEqual("control", Next("Model", "Model"));
            Assert.AreEqual("Data", Next("Library", "Fit"));
            Assert.AreEqual("Page/Fit", Next("Data", "Fit"));
            Assert.AreEqual("Page/Library", Next("Model", "Library"));
        });

        /// <summary>A frame that no control draws leaves the person without the help it promises. Whatever page is in sight, what a step points at is a section, a page or
        /// an entry of the SimuLean window, or a name with which an editor calls GuidedTour.Frame. The controls inside the Experiments window are not reached here.</summary>
        [Test]
        public void EveryFrameThatAStepAsksForIsDrawnBySomeControl([ValueSource(nameof(Ids))] string id)
        {
            var tour = The(id);
            var asked = new HashSet<string>();
            WithTheWindow(w =>
            {
                void Ask(Tour.Step step)
                {
                    foreach (string page in SimuLeanWindow.AllTabs) { w.Take(SimuLeanWindow.TabIndex(page)); asked.UnionWith(step.Marks?.Invoke() ?? new string[0]); }
                }
                GuidedTour.LayBase(tour);
                EditorSceneManager.SaveScene(scene);
                foreach (var step in tour.Steps)
                {
                    Ask(step);
                    if (step.Needs != Tour.Needs.Nothing) continue;
                    step.Help();
                    Ask(step);
                }
            });
            CollectionAssert.IsNotEmpty(asked);
            Assert.IsEmpty(asked.Where(a => !Drawn.Value(a)), "no control draws them");
        }

        private static readonly Lazy<Func<string, bool>> Drawn = new Lazy<Func<string, bool>>(() =>
        {
            var names = new HashSet<string>(SimuLeanWindow.SectionTexts.Concat(SimuLeanWindow.AllTabs.Select(SimuLeanWindow.PageMark)));
            names.UnionWith(SimuLeanWindow.CollectEntries().Select(e => e.Pack == SimuLeanPacks.Core ? e.Name : e.Pack + "/" + e.Name));
            names.UnionWith(SimuLeanWindow.CollectTools().Select(t => "Create " + t.info.DisplayName));
            var sections = new HashSet<string>();
            var beginnings = new List<string>();   // "Scenario " + its number
            foreach (string file in System.IO.Directory.GetFiles("Assets", "*.cs", System.IO.SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).Where(f => f.Contains("/Editor/") && !f.Contains("/Editor/Tour/") && !f.Contains("/Tests/")))
                foreach (string line in System.IO.File.ReadLines(file).Where(l => l.Contains("GuidedTour.Frame(") || l.Contains("SimuLeanGUI.Section(")))
                {
                    foreach (Match m in Regex.Matches(line, "Key\\(\"([^\"]+)\"\\)")) sections.Add(m.Groups[1].Value);
                    foreach (Match m in Regex.Matches(line, "(?:Section\\(|, )\"([^\"]+)\"( \\+)?")) if (m.Groups[2].Success) beginnings.Add(m.Groups[1].Value); else names.Add(m.Groups[1].Value);
                    if (line.Contains("LayoutMark(")) beginnings.Add("Layouts/");
                }
            var elements = new HashSet<string>(TypeCache.GetTypesDerivedFrom<SElement>().Select(t => t.Name));
            return what => names.Contains(what) || beginnings.Any(what.StartsWith) || what.Split('.') is string[] key && key.Length == 2 && elements.Contains(key[0]) && sections.Contains(key[1]);
        });

        /// <summary>To press Run All: the tab of the SimuLean window or what opens the experiment only while its window is not in sight.</summary>
        [Test]
        public void TheFrameLeadsToRunAll()
        {
            GuidedTour.LayFinished(The("Vehicles"));
            var marks = Step("Vehicles", "The answer").Marks().ToList();
            Assert.AreEqual(1, marks.Count, "one thing at a time: " + string.Join(", ", marks));
            var showing = SimuLean.Experimentation.Editor.ExperimenterWindow.Showing;
            CollectionAssert.Contains(showing == null ? new[] { "Experiments", "Set up Experimenter" } : showing.Value.part == "Experimenter" ? new[] { "Run All" } : new[] { "Experiments/Experimenter" }, marks[0]);
        }

        [Test]
        public void RepeatingMakesAnotherModelAndLeavesNothingOfTheTimeBefore()
        {
            var tour = The("Reactions");
            GuidedTour.MakeAnew(tour);
            string first = tour.ScenePath;
            Assert.IsTrue(SimuLeanModels.ModelOfScene(first).FromTutorial, "kept apart from the person's own");
            Assert.IsTrue(tour.Unfinished);
            Step("Reactions", "Something that listens").Help();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            tour.At = 4;
            tour.Finished = true;
            tour.Keep(0, "It fills up.");
            GuidedTour.Mark(new[] { "UnityQueue.Reactions" });
            SessionState.SetBool("SimuLean.Section.UnityQueue.Reactions", true);
            SessionState.SetBool("SimuLean.Section.UnityQueue.Flow", true);

            GuidedTour.MakeAnew(tour);
            Assert.AreNotEqual(first, tour.ScenePath);
            Assert.AreEqual(tour.ScenePath, SceneManager.GetActiveScene().path, "the new one is open");
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(first), "the one before is still there");
            Assert.AreEqual(0, tour.At);
            Assert.IsTrue(tour.Finished, "it has been done");
            Assert.IsNull(tour.Found(0));
            Assert.IsFalse(Step("Reactions", "Something that listens").Done);
            Assert.IsFalse(SessionState.GetBool("SimuLean.Section.UnityQueue.Reactions", false), "the section that the tutorial had opened");
            Assert.IsTrue(SessionState.GetBool("SimuLean.Section.UnityQueue.Flow", false), "one that the person opened");
            SessionState.EraseBool("SimuLean.Section.UnityQueue.Flow");
        }

        [Test]
        public void TheListOffersToRepeatWhatIsBegunOrDone()
        {
            var tour = The("Decisions");
            string[] Offered() => SimuLeanWindow.TourButtons(tour).Select(b => b.name).ToArray();
            CollectionAssert.AreEqual(new[] { "Start", "See it finished" }, Offered());
            tour.ScenePath = scene.path;
            CollectionAssert.AreEqual(new[] { "Go on", "Repeat", "See it finished" }, Offered());
            tour.Finished = true;
            CollectionAssert.AreEqual(new[] { "Go on", "Repeat", "See it finished" }, Offered(), "done once, and being repeated");
            tour.At = tour.Steps.Length;
            CollectionAssert.AreEqual(new[] { "Repeat", "See it finished" }, Offered());
        }

        [Test]
        public void LeavingTheCardOfAFinishedModelKeepsTheTutorialBeingFollowed()
        {
            var tour = Follow("FirstModel", "Save it", AnotherScene("Mine"));
            var finished = The("Reactions");
            finished.FinishedModel = scene.path;
            GuidedTour.Seen = finished;
            GuidedTour.Leave();
            Assert.IsNull(GuidedTour.Seen, "its card does not come back");
            Assert.AreSame(tour, GuidedTour.Current);
            GuidedTour.Leave();
            Assert.IsNull(GuidedTour.Current);
        }

        [Test]
        public void NoTutorialNorFinishedModelIsOpenedInPlay()
        {
            GuidedTour.Playing = () => true;
            GuidedTour.Start(The("FirstModel"));
            GuidedTour.SeeFinished(The("FirstModel"));
            Assert.IsFalse(The("FirstModel").EverStarted);
            Assert.IsNull(GuidedTour.Current);
            Assert.IsFalse(AssetDatabase.IsValidFolder(Folder + "/Models"), "nothing is made");
        }

        [Test]
        public void ARenamedOrMovedModelKeepsItsPlace()
        {
            var tour = The("Decisions");
            tour.ScenePath = AnotherScene("Mine");
            tour.FinishedModel = AnotherScene("Finished");
            tour.At = 3;
            Assert.IsEmpty(AssetDatabase.RenameAsset(Folder + "/Mine.unity", "Renamed"));
            AssetDatabase.CreateFolder(Folder, "Moved");
            Assert.IsEmpty(AssetDatabase.MoveAsset(Folder + "/Finished.unity", Folder + "/Moved/Finished.unity"));
            Assert.AreEqual(Folder + "/Renamed.unity", tour.ScenePath);
            Assert.AreEqual(Folder + "/Moved/Finished.unity", tour.FinishedModel);
            Assert.IsTrue(tour.Unfinished);
        }

        [Test]
        public void ATutorialLeftAtItsFirstStepGoesOnInItsModel()
        {
            var tour = The("Decisions");
            Assert.IsFalse(tour.Unfinished, "not begun");
            tour.ScenePath = scene.path;
            tour.At = 0;
            Assert.IsTrue(tour.Unfinished);
            Assert.AreEqual($"step 1 of {tour.Steps.Length}", tour.Progress);
        }

        [Test]
        public void EveryTourSaysWhatToDoInAFewWordsAndHasHelp()
        {
            CollectionAssert.AllItemsAreUnique(GuidedTour.All.Select(t => t.Id));
            CollectionAssert.AllItemsAreUnique(GuidedTour.All.Select(t => t.Title));
            CollectionAssert.IsOrdered(GuidedTour.All.Select(t => t.Level), "from less to more");
            foreach (var tour in GuidedTour.All)
            {
                Assert.That(tour.Steps.Length, Is.InRange(6, 11), tour.Title);
                Assert.LessOrEqual(tour.Learn.Length, 100, tour.Title);
                Assert.That(tour.About.Length, Is.InRange(80, 240), tour.Title);
                Assert.IsNotEmpty(tour.EndTitle, tour.Title);
                Assert.IsNotEmpty(tour.EndText, tour.Title);
                Assert.IsNotEmpty(tour.EndOffer, tour.Title);
                foreach (var step in tour.Steps)
                {
                    Assert.IsNotNull(step.Help, $"{tour.Title}: {step.Name}");
                    Assert.LessOrEqual(step.Text.Length, 240, $"{tour.Title}: {step.Name}");
                }
                CollectionAssert.AllItemsAreUnique(tour.Steps.Select(s => s.Name), tour.Title);
            }
        }

        [Test]
        public void EveryTourIsInTheMenuInTheOrderOfTheList()
        {
            var entries = TypeCache.GetMethodsWithAttribute<MenuItem>().SelectMany(m => m.GetCustomAttributes<MenuItem>())
                .Where(i => !i.validate && i.menuItem.StartsWith(GuidedTour.Menu)).OrderBy(i => i.priority).Select(i => i.menuItem.Substring(GuidedTour.Menu.Length)).ToList();
            CollectionAssert.AreEqual(GuidedTour.All.Select(t => t.Title), entries);
        }
    }
}
