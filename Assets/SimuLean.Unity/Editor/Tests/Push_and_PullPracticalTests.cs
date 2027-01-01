using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Results;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The practical Push against pull: the solution model gives the figures of its document and the start model runs as the statement says.</summary>
    [Timeout(600000)]
    public class Push_and_PullPracticalTests
    {
        private const string Pack = "Assets/SimuLean.Packs/Education/";
        private const string Solved = Pack + "Solutions/Push_and_Pull/Push_and_Pull.unity";
        private const string Start = Pack + "Scenes/Push_and_Pull_Start.unity";

        private static Dictionary<string, List<ResultRun>> runs;

        /// <summary>The runs of the solution's experiment by scenario: one run of it serves every test.</summary>
        private static Dictionary<string, List<ResultRun>> Runs()
        {
            if (runs != null) return runs;
            using (var iso = new IsolatedScene(Solved))
            {
                var experimenter = iso.Root.scene.GetRootGameObjects()
                    .SelectMany(g => g.GetComponentsInChildren<SimuLean.Experimentation.Controller.Experimenter>(true)).Single();
                Assert.IsNull(experimenter.Validate(), "the experiment is ready to run");
                var all = experimenter.RunHeadlessNow();
                Assert.IsEmpty(all.Where(r => r.Error != null).Select(r => r.Error), "every run ends");
                return runs = all.GroupBy(r => r.Scenario).ToDictionary(g => g.Key, g => g.ToList());
            }
        }

        private static double Mean(string scenario, string metric) => Runs()[scenario].Average(r => r.Metrics[metric]);

        [OneTimeTearDown]
        public void Forget() => runs = null;

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TwentyFourPlacesServeAsWellAsTheForecastWithAQuarterOfTheStock()
        {
            Assert.AreEqual(20, Runs().Count, "four weeks by five ways of working");
            Assert.AreEqual(1.6, Mean("The week, push", "late"), 0.1);
            Assert.AreEqual(92.2, Mean("The week, push", "shelf"), 0.1);
            Assert.AreEqual(8.1, Mean("The week, shelf of 12", "late"), 0.1);
            Assert.AreEqual(1.0, Mean("The week, shelf of 24", "late"), 0.1);
            Assert.AreEqual(20.6, Mean("The week, shelf of 24", "shelf"), 0.1);
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void WithoutTheBreakdownTheSmallestShelfIsEnough()
        {
            Assert.AreEqual(13.7, Mean("The week, shelf of 6", "late"), 0.1);
            Assert.AreEqual(0.5, Mean("No breakdown, shelf of 6", "late"), 0.1);
            Assert.AreEqual(Mean("The week, push", "late"), Mean("No breakdown, push", "late"), 1e-9, "the stock of the forecast hides the breakdown");
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheOrderOfTheDaysDecidesWhichWayServesTheBusyDay()
        {
            Assert.AreEqual(1.4, Mean("Busy Thursday, push", "late"), 0.1);
            Assert.AreEqual(39.1, Mean("Busy Thursday, shelf of 24", "late"), 0.1);
            Assert.AreEqual(36.2, Mean("Busy Tuesday, push", "late"), 0.1);
            Assert.AreEqual(22.7, Mean("Busy Tuesday, shelf of 24", "late"), 0.1);
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheStartModelServesAWeekOfCustomers()
        {
            using (var iso = new IsolatedScene(Start))
            {
                var run = SceneStudy.Of(iso.Root).WithReplications(1).Metric("customers", "Customers.output").Metric("served", "Served.input")
                                    .Metric("made", "Varnish.output").Metric("late", "model.kpi:late").Run().Runs.Single();
                Assert.IsNull(run.Error);
                Assert.AreEqual(336, run.Metrics["customers"], 60, "eight hours a day at the pace of each day");
                Assert.AreEqual(run.Metrics["customers"], run.Metrics["served"], 3, "the forecast makes more than enough");
                Assert.AreEqual(478, run.Metrics["made"], 3, "a stool every 5 min, less those in the machines");
                Assert.That(run.Metrics["late"], Is.InRange(0, 100));
            }
        }
    }
}
