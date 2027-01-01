using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Results;
using UnityEditor;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The practical Routing rules: its solution model gives the figures that its document prints, they agree with the calculation by hand, and what it
    /// concludes does not depend on the seed.</summary>
    [RequiresPack(SimuLeanPacks.Education)]
    [Timeout(600000)]
    public class Routing_RulesPracticalTests
    {
        private const string Pack = "Assets/SimuLean.Packs/Education/";
        private const string Solution = Pack + "Solutions/Routing_Rules/Routing_Rules.unity", Start = Pack + "Scenes/Routing_Rules_Start.unity";
        private static readonly string[] Ready = { "FirstAvailable", "RoundRobin", "ShortestQueue" }, Own = { "fewest people", "soonest free", "least work" };

        /// <summary>The runs of the solution's own experiment, by scenario.</summary>
        private static Dictionary<string, List<ResultRun>> Experiment(int seed = 1)
        {
            using (var iso = new IsolatedScene(Solution))
            {
                var experimenter = iso.Root.GetComponentsInChildren<Experimenter>(true).Single();
                var so = new SerializedObject(experimenter);
                Assert.AreEqual(1, so.FindProperty("randomSeed").intValue, "the seed of the statement");
                so.FindProperty("randomSeed").intValue = seed;
                so.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsNull(experimenter.Validate(), "the experiment is ready to run");
                var runs = experimenter.RunHeadlessNow();
                Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error), "every run ends");
                return runs.GroupBy(r => r.Scenario).ToDictionary(g => g.Key, g => g.ToList());
            }
        }

        private static double Mean(List<ResultRun> runs, string metric) => runs.Average(r => r.Metrics[metric]);

        /// <summary>The mean of the differences run by run, and half of its 95 % interval (20 runs).</summary>
        private static (double mean, double half) Difference(List<ResultRun> a, List<ResultRun> b, string metric)
        {
            var bySeed = b.ToDictionary(r => r.Seed, r => r.Metrics[metric]);
            var d = a.Select(r => r.Metrics[metric] - bySeed[r.Seed]).ToList();
            double mean = d.Average();
            return (mean, 2.093 * System.Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Count - 1) / d.Count));
        }

        [Test]
        public void TheRulesGiveTheFiguresOfTheDocument()
        {
            var by = Experiment();
            Assert.AreEqual(12, by.Count, "six rules on two days");
            void Gives(string scenario, double wait, double time, double bad)
            {
                Assert.AreEqual(wait, Mean(by[scenario], "wait"), 0.051, scenario);
                Assert.AreEqual(time, Mean(by[scenario], "time"), 0.051, scenario);
                Assert.AreEqual(bad, Mean(by[scenario], "time_95"), 0.51, scenario);
            }
            Gives("Quiet, FirstAvailable", 79.4, 146.9, 333);
            Gives("Quiet, RoundRobin", 5.2, 100.3, 243);
            Gives("Quiet, ShortestQueue", 4.9, 100.0, 242);
            Gives("Busy, FirstAvailable", 248.9, 334.5, 679);
            Gives("Busy, RoundRobin", 161.8, 252.9, 690);
            Gives("Busy, ShortestQueue", 66.5, 157.7, 405);
        }

        [Test]
        public void InTurnTheTraineeIsAsBusyAsTheCalculationSays()
        {
            // a round of the screen places 3 shoppers and, 6 times in 10, a basket at Till 4: 3.6 on average, so 1 of 3.6 goes to Till 3, with 87 s of work at a pace of 1.5
            double share = 1 / 3.6, work = 0.6 * 45 + 0.4 * 150;
            var by = Experiment();
            Assert.AreEqual(share * work * 1.5 / 90, Mean(by["Quiet, RoundRobin"], "till_3"), 0.015);
            Assert.Greater(share * work * 1.5 / 30, 1.2, "on a busy day it cannot do what comes in turn");
            Assert.Greater(Mean(by["Busy, RoundRobin"], "till_3"), 0.97, "so it never rests");
            Assert.Less(Mean(by["Busy, RoundRobin"], "till_4"), 0.4, "while another till is free most of the time");
        }

        [Test]
        public void WhatIsConcludedHoldsWithFiveSeeds([Values(1, 101, 201, 301, 401)] int seed)
        {
            var by = Experiment(seed);
            (double mean, double half) Against(string a, string b, string metric) => Difference(by[a], by[b], metric);

            var quiet = Against("Quiet, RoundRobin", "Quiet, ShortestQueue", "wait");
            var busy = Against("Busy, RoundRobin", "Busy, ShortestQueue", "wait");
            Assert.Less(quiet.mean + quiet.half, 2, "on a quiet day the rule in turn costs a second or two at most");
            Assert.Greater(busy.mean - busy.half, 60, "on a busy day, more than a minute");
            foreach (string day in new[] { "Quiet, ", "Busy, " })
            {
                var first = Against(day + "FirstAvailable", day + "RoundRobin", "wait");
                Assert.Greater(first.mean - first.half, 30, day + "the first lane with room is the worst by the mean wait");
                foreach (string rule in Own)
                    foreach (string metric in new[] { "wait", "time", "time_95" })
                    {
                        var own = Against(day + rule, day + "ShortestQueue", metric);
                        Assert.Less(own.mean, 0, $"{day}{rule}, {metric}");
                        if (metric != "wait") Assert.Less(own.mean + own.half, 0, $"{day}{rule}, {metric}: clearly better");
                    }
            }
            var bad = Against("Busy, RoundRobin", "Busy, FirstAvailable", "time_95");
            Assert.That(bad.mean, Is.InRange(5, 23), "by the bad case the rule in turn has no advantage left: it is a little worse, by what the document says");
        }

        [Test]
        public void TheStartModelRunsAndLeavesTheRuleAndTheLastTillToTheStudent()
        {
            using (var iso = new IsolatedScene(Start))
            {
                Assert.IsEmpty(iso.Root.GetComponentsInChildren<Experimenter>(true), "the experiment is the student's");
                var elements = iso.Root.GetComponentsInChildren<SElement>(true).ToDictionary(e => e.name);
                Assert.AreEqual(OutputStrategyType.FirstAvailable, elements["Entrance"].outputStrategy.strategyType);
                Assert.AreEqual("", elements["Entrance"].outputStrategy.scoreExpression);
                Assert.AreEqual(InputStrategyType.Default, elements["Lane 4"].inputStrategy.strategyType);
                var run = SceneStudy.Of(iso.Root).WithReplications(1).Metric("in", "Shoppers.output").Metric("out", "Exit.input").Metric("wait", "model.kpi:wait").Run().Runs.Single();
                Assert.IsNull(run.Error);
                Assert.Greater(run.Metrics["out"], 250, "some 320 shoppers on a quiet day");
                Assert.AreEqual(run.Metrics["in"], run.Metrics["out"], 10);
                Assert.Greater(run.Metrics["wait"], 0, "the indicator of the wait is ready");
            }
        }

        [Test]
        public void TheStatementGivesTheDataOfTheModel()
        {
            string statement = System.IO.File.ReadAllText(Pack + "Practicals/Routing_Rules/Statement.md");
            foreach (string rule in Ready) StringAssert.Contains("*" + ObjectNames.NicifyVariableName(rule) + "*", statement);
            using (var iso = new IsolatedScene(Start))
            {
                var kpis = iso.Root.GetComponentsInChildren<UnitySimClock>(true).Single().Kpis;
                foreach (string kpi in kpis) StringAssert.Contains("`kpi:" + kpi.Split('=')[0].Trim() + "`", statement);
                var paces = Enumerable.Range(1, 4).Select(i => iso.Root.GetComponentsInChildren<SElementProperties>(true).Single(p => p.name == "Lane " + i).Records().Single(r => r.Name == "pace").Value);
                StringAssert.Contains("| Pace | " + string.Join(" | ", paces.Select(p => p.ToString(System.Globalization.CultureInfo.InvariantCulture))) + " |", statement);
            }
        }
    }
}
