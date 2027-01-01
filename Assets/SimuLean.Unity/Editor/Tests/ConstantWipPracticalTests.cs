using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Results;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The practical Constant work in progress: the solution model gives the figures its document prints, agrees with the
    /// calculation by hand and with Little's law, and its answer is the one of the rule in the statement.
    /// </summary>
    [Timeout(600000)]
    public class ConstantWipPracticalTests
    {
        private const string Scene = "Assets/SimuLean.Packs/Education/Solutions/Constant_WIP/Constant_WIP.unity";
        private const double Day = 1440, Alone = 86, Limit = Day / 13;

        private Dictionary<string, List<ResultRun>> by;

        // one run of the experiment for all the tests: only when the pack is there
        private Dictionary<string, List<ResultRun>> By => by ??= Run(1);

        private static Dictionary<string, List<ResultRun>> Run(int seed)
        {
            using (var iso = new IsolatedScene(Scene))
            {
                var experimenter = iso.Root.GetComponentsInChildren<Experimenter>(true).Single();
                using (var so = new UnityEditor.SerializedObject(experimenter))
                {
                    so.FindProperty("randomSeed").intValue = seed;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.IsNull(experimenter.Validate(), "the experiment is ready to run");
                var runs = experimenter.RunHeadlessNow();
                Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error), "every run ends");
                return runs.GroupBy(r => r.Scenario).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Seed).ToList());
            }
        }

        private static string Name(int trolleys) => trolleys == 1 ? "1 trolley" : trolleys + " trolleys";
        private static double Mean(List<ResultRun> runs, string metric) => runs.Average(r => r.Metrics[metric]);

        /// <summary>Loads a day: the experiment counts five days.</summary>
        private double Loads(string scenario) => Mean(By[scenario], "loads") / 5;
        private double Time(string scenario) => Mean(By[scenario], "time_in");

        /// <summary>The mean of the loads a day that <paramref name="b"/> does over <paramref name="a"/>, run by run, and half of its 95 % interval.</summary>
        private static (double mean, double half) Adds(Dictionary<string, List<ResultRun>> of, string a, string b)
        {
            var d = of[a].Zip(of[b], (x, y) => { Assert.AreEqual(x.Seed, y.Seed); return (y.Metrics["loads"] - x.Metrics["loads"]) / 5; }).ToList();
            double mean = d.Average(), deviation = System.Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Count - 1));
            return (mean, 2.093 * deviation / System.Math.Sqrt(d.Count));
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [TestCase(1, 16.8, 86.0)]
        [TestCase(6, 91.8, 94.1)]
        [TestCase(7, 101.7, 99.1)]
        [TestCase(8, 107.5, 107.1)]
        [TestCase(9, 110.0, 117.8)]
        [TestCase(10, 110.8, 130.0)]
        [TestCase(16, 111.0, 207.5)]
        [TestCase(20, 111.0, 259.2)]
        [TestCase(30, 111.0, 386.2)]
        public void TheCurveIsTheOneOfTheSolution(int trolleys, double loads, double time)
        {
            Assert.AreEqual(loads, Loads(Name(trolleys)), 0.051, "loads a day");
            Assert.AreEqual(time, Time(Name(trolleys)), 0.051, "minutes in the laundry");
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheModelAgreesWithTheCalculationByHand()
        {
            Assert.AreEqual(Day / Alone, Loads("1 trolley"), 0.15, "one trolley never waits");
            Assert.AreEqual(Alone, Time("1 trolley"), 0.6);
            Assert.AreEqual(Limit, Loads("16 trolleys"), 0.7, "the dryers set the limit");
            var gap = new[] { 1, 2, 4, 6, 7, 8, 9, 10, 12, 16, 20 }.ToDictionary(n => n, n => System.Math.Min(n * Day / Alone, Limit) - Loads(Name(n)));
            Assert.AreEqual(7, gap.OrderByDescending(g => g.Value).First().Key, "furthest from the two lines where they cross");
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void ThereAreAsManyLoadsInsideAsTrolleys()
        {
            foreach (int n in new[] { 1, 2, 4, 6, 7, 8, 9, 10, 12, 16, 20 })
            {
                Assert.AreEqual(n, Loads(Name(n)) / Day * Time(Name(n)), 0.02 * n, "Little's law");
                Assert.AreEqual(1, Mean(By[Name(n)], "in_use"), 0.005, "every trolley has a load");
            }
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheExtraTimeIsSpentBeforeTheDryers()
        {
            double More(string metric) => Mean(By["16 trolleys"], metric) - Mean(By["9 trolleys"], metric);
            Assert.AreEqual(88.7, More("dry_wait"), 0.1);
            Assert.Less(More("wash_wait") + More("fold_wait"), 2);
        }

        /// <summary>The rule of the statement, 1.5 loads a day for each trolley, with the whole interval on one side.</summary>
        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void NineTrolleysAreTheAnswerWithFiveSeeds([Values(1, 101, 201, 301, 401)] int seed)
        {
            var of = seed == 1 ? By : Run(seed);
            var ninth = Adds(of, "8 trolleys", "9 trolleys");
            var tenth = Adds(of, "9 trolleys", "10 trolleys");
            Assert.Greater(ninth.mean - ninth.half, 1.5, "the ninth is worth having");
            Assert.Less(tenth.mean + tenth.half, 1.5, "the tenth is not");
            CollectionAssert.AreEqual(of["16 trolleys"].Select(r => r.Metrics["loads"]), of["20 trolleys"].Select(r => r.Metrics["loads"]), "four more add no load in any run");
            Assert.Less(Adds(of, "9 trolleys", "9 trolleys, a fifth washer").mean, 0.5, "the washers are not the limit");
            Assert.Greater(Adds(of, "9 trolleys", "9 trolleys, a third dryer").mean, 12, "the dryers are");
        }

        /// <summary>The start model is the laundry of the solution without what the practical asks for: it runs as it is, and
        /// it takes no trolley, measures no time in the laundry and holds no experiment.</summary>
        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheStartModelLeavesTheTrolleysTheTimeAndTheExperimentToTheStudent()
        {
            string[] Steps(IsolatedScene iso) => iso.Root.GetComponentsInChildren<SElement>(true)
                .Select(e => $"{e.name} {e.transform.position} {(e as UnityMultiServer)?.capacity} {string.Join(",", e.nextElements.Select(n => n.name))}").OrderBy(s => s).ToArray();
            string[] solution;
            using (var iso = new IsolatedScene(Scene)) solution = Steps(iso);
            using (var iso = new IsolatedScene("Assets/SimuLean.Packs/Education/Scenes/Constant_WIP_Start.unity"))
            {
                CollectionAssert.AreEqual(solution, Steps(iso), "the same laundry");
                Assert.IsEmpty(iso.Root.GetComponentsInChildren<UnityResourceTeam>(true));
                Assert.IsEmpty(iso.Root.GetComponentsInChildren<Experimenter>(true));
                Assert.IsEmpty(iso.Root.GetComponentInChildren<UnitySimClock>(true).Kpis);
                var run = SceneStudy.Of(iso.Root).WithReplications(1).Metric("loads", "Clean.input").Metric("waiting", "Dry Queue.content_avg").Run().Runs.Single();
                Assert.IsNull(run.Error);
                Assert.AreEqual(5 * Limit, run.Metrics["loads"], 15, "the dryers never lack work");
                Assert.Greater(run.Metrics["waiting"], 25, "nothing limits the loads inside");
            }
        }

        /// <summary>The line that a student copies to the clock is the one of the solution.</summary>
        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheStatementGivesTheFormulaOfTheTimeInTheLaundry()
        {
            string statement = File.ReadAllText("Assets/SimuLean.Packs/Education/Practicals/Constant_WIP/Statement.md");
            using (var iso = new IsolatedScene(Scene))
                StringAssert.Contains("`" + iso.Root.GetComponentInChildren<UnitySimClock>(true).Kpis.Single() + "`", statement);
        }
    }
}
