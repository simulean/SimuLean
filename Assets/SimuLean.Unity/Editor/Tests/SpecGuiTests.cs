using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Optimization.Editor;
using SimuLean.Results;
using UnityEditor;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The popups of the experiment and the search write back what they show, each time they are drawn: a saved value that is not in their list has to be
    /// shown and kept.</summary>
    public class SpecGuiTests : SceneTestFixture
    {
        protected override string RootName => "SpecGuiModel";

        [Test]
        public void AStatisticThatIsNotInTheListIsKept()
        {
            var options = SpecGUI.Statistics(MetricScope.Model, "kpi:profit", null, out int selected);
            Assert.AreEqual("kpi:profit", options[selected].value);
            StringAssert.Contains("not offered", options[selected].label);

            options = SpecGUI.Statistics(MetricScope.Element, "tally:lateness:mean", null, out selected);
            Assert.AreEqual("tally:lateness:mean", options[selected].value);
        }

        [Test]
        public void TheKpisOfTheModelAreOfferedInItsScopeAlone()
        {
            var kpis = new List<string> { "profit = stat('Exit', 'input') * 2", "", "half written", " oee =1" };
            var options = SpecGUI.Statistics(MetricScope.Model, "kpi:profit", kpis, out int selected);
            Assert.AreEqual(("kpi:profit", "kpi:profit"), options[selected]);
            CollectionAssert.AreEqual(new[] { "kpi:profit", "kpi:oee" }, options.Select(o => o.value).Where(v => v.StartsWith("kpi:")));
            Assert.IsFalse(SpecGUI.Statistics(MetricScope.Element, "", kpis, out _).Any(o => o.value.StartsWith("kpi:")));
        }

        [Test]
        public void ANewMetricBeginsWithTheFirstStatisticAndAStateIsKnownByItsPrefix()
        {
            SpecGUI.Statistics(MetricScope.Element, "", null, out int selected);
            Assert.AreEqual(0, selected);
            var options = SpecGUI.Statistics(MetricScope.Element, "state:BLOCKED", null, out selected);
            Assert.AreEqual("state:", options[selected].value);
            Assert.IsFalse(options.Any(o => o.value == "state:BLOCKED"));
        }

        [Test]
        public void AnOptionThatIsNotOfferedNowIsKeptAndAnEmptyOneIsTheCurrentSetting()
        {
            var rule = new ParameterInfo { Kind = VariableKind.Choice, Options = new List<string> { "FIFO", "SPT" }, Current = 1 };
            var options = SpecGUI.Choices(rule, "EDD", out int selected);
            Assert.AreEqual("EDD", options[selected].value);
            Assert.AreEqual(3, options.Count);
            options = SpecGUI.Choices(rule, "", out selected);
            Assert.AreEqual("SPT", options[selected].value);
            Assert.AreEqual(2, options.Count);
        }

        [Test]
        public void TheItemStatisticsOfAnElementAreOfferedAndOneOfASplitValueIsKept()
        {
            var tallies = new List<string> { "win = item.win", "", "half written" };
            var options = SpecGUI.Statistics(MetricScope.Element, "tally:win:mean", null, out int selected, tallies);
            Assert.AreEqual(("tally:win:mean", "tally:win:mean"), options[selected]);
            Assert.AreEqual(ResultMetrics.TallyStatistics.Count, options.Count(o => o.value.StartsWith("tally:")));

            options = SpecGUI.Statistics(MetricScope.Element, "tally:win[A]:mean", null, out selected, tallies);
            Assert.AreEqual(("tally:win[A]:mean", "tally:win[A]:mean"), options[selected]);

            options = SpecGUI.Statistics(MetricScope.Element, "tally:lost:mean", null, out selected, tallies);
            Assert.AreEqual("tally:lost:mean", options[selected].value);
            StringAssert.Contains("not offered", options[selected].label);
        }

        [Test]
        public void AStatisticThatIsNotInTheListIsKeptInEveryScope()
        {
            foreach (MetricScope scope in System.Enum.GetValues(typeof(MetricScope)))
            {
                var options = SpecGUI.Statistics(scope, "written:by:a:command", null, out int selected);
                Assert.AreEqual("written:by:a:command", options[selected].value, scope.ToString());
            }
        }

        [Test]
        public void ATextThatIsNotAYesNorANoIsNotTurnedIntoANo()
        {
            var info = new ParameterInfo { Kind = VariableKind.Binary, Current = 1 };
            Assert.AreEqual(true, SpecGUI.YesNo(info, ""), "the current setting");
            Assert.AreEqual(true, SpecGUI.YesNo(info, " True "));
            Assert.AreEqual(false, SpecGUI.YesNo(info, "0"));
            Assert.IsNull(SpecGUI.YesNo(info, "yes"));
        }

        [Test]
        public void ABuiltInFieldOfAListThatIsNotInItsPopupIsKept()
        {
            var options = ListFieldSpecDrawer.BuiltIns("item.weight", out int selected);
            Assert.AreEqual(("item.weight", "item.weight"), options[selected]);
            options = ListFieldSpecDrawer.BuiltIns("wrong", out selected);
            Assert.AreEqual("wrong", options[selected].value);
            ListFieldSpecDrawer.BuiltIns("", out selected);
            Assert.AreEqual(0, selected);
        }

        [Test]
        public void ADecimalCommaTypedInAScenarioIsAPoint()
        {
            Assert.AreEqual("3.6", SpecGUI.Typed(new ParameterInfo { Kind = VariableKind.Real }, "3,6"));
            Assert.AreEqual("1,5", SpecGUI.Typed(new ParameterInfo { Kind = VariableKind.Real, Length = 2 }, "1,5"), "two values");
            Assert.AreEqual("3,6", SpecGUI.Typed(null, "3,6"), "of a kind not known");
        }

        [Test]
        public void AKpiOfTheModelIsAMetricOfAnExperiment()
        {
            var source = Test.Make<UnitySource>("Src");
            source.mode = SourceMode.InterArrival;
            source.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 2 };
            var exit = Test.Make<UnitySink>("Exit");
            source.nextElements = new List<SElement> { exit };
            Test.Make<UnitySimClock>("Clock").Kpis.Add("income = 3 * stat('Exit', 'input')");
            var experimenter = Test.Make<Experimenter>("Exp");
            var so = new SerializedObject(experimenter);
            so.FindProperty("modelRoot").objectReferenceValue = Test.Root;
            so.FindProperty("runTime").doubleValue = 100;
            so.FindProperty("exportFormats").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            experimenter.Metrics.Add(new MetricSpec { name = "income", scope = MetricScope.Model, statistic = "kpi:income" });
            experimenter.Metrics.Add(new MetricSpec { name = "out", scope = MetricScope.Element, element = exit, statistic = ResultMetrics.Input });
            experimenter.Scenarios.Add(new ExperimentScenario { scenarioName = "one", replications = 1 });

            Assert.IsNull(experimenter.Validate());
            var run = experimenter.RunHeadlessNow().Single();
            Assert.IsNull(run.Error);
            Assert.Greater(run.Metrics["out"], 0);
            Assert.AreEqual(3 * run.Metrics["out"], run.Metrics["income"], 1e-9);
        }
    }
}
