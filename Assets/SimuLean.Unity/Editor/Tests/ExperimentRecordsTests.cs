using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The experiment records a scene keeps on its clock — levers, named scenarios, a comparison's replications — set
    /// through <c>simulean_hud</c>, extracted into the model's config, checked in its answer and by <c>simulean_validate</c>.
    /// </summary>
    public class ExperimentRecordsTests : SceneTestFixture
    {
        private const string Root = "ExperimentModel";
        protected override string RootName => Root;

        private UnitySimClock clock;

        private static JObject J(object answer) => (JObject)answer;

        [SetUp]
        public void SetUp()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("X", Root));
            // the clock the command finds: the scene's HUD's (a new scene is set up with one), else one added here
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var hud = UnityCompat.FindInScene<SimHud>(scene);
            clock = hud != null && hud.simClock != null ? hud.simClock : UnityCompat.FindInScene<UnitySimClock>(scene);
            if (clock == null) clock = new GameObject("Clock").AddComponent<UnitySimClock>();
            if (hud == null) clock.gameObject.AddComponent<SimHud>().simClock = clock;
            addedClock = hud == null ? clock.gameObject : null;
        }

        private GameObject addedClock;

        // the test scene keeps its clock from one test to the next: no record is left on it; a clock this fixture added
        // is removed, or it stays in the open scene after the test
        [TearDown]
        public void ClearRecords()
        {
            clock.Levers.Clear();
            clock.Scenarios.Clear();
            clock.ExperimentReplications = 0;
            if (addedClock != null) UnityEngine.Object.DestroyImmediate(addedClock);
            addedClock = null;
        }

        private const string Scenarios = @"[{""name"": ""today"", ""title"": ""Today"", ""description"": ""As it is"", ""base"": true, ""XBuf.capacity"": 4},
                                            {""name"": ""small"", ""title"": ""Small buffer"", ""description"": ""One place"", ""XBuf.capacity"": 1}]";

        [Test]
        public void HudSetsTheRecordsOnTheClockAndChecksThemInItsAnswer()
        {
            var a = J(SimuLeanCommands.Hud(display: "XSink.input: label=Out better=higher",
                                           levers: "XBuf.capacity: label=\"Buffer; places\" unit=places min=1 max=6 group=Line",
                                           scenarios: Scenarios, replications: 4));
            Assert.AreEqual(1, clock.Levers.Count, "a ';' inside quotes does not split a record");
            StringAssert.Contains("Buffer; places", clock.Levers[0]);
            Assert.AreEqual(2, clock.Scenarios.Count);
            Assert.IsTrue(clock.Scenarios[0].isBase);
            CollectionAssert.AreEqual(new[] { "XBuf.capacity=1" }, clock.Scenarios[1].values);
            Assert.AreEqual(4, clock.ExperimentReplications);

            var experiment = a["experiment"];
            Assert.AreEqual("Number", (string)experiment["levers"][0]["kind"], a.ToString());
            Assert.AreEqual(0, experiment["levers"][0]["errors"].Count(), a.ToString());
            Assert.AreEqual(0, experiment["scenarios"].Sum(s => s["errors"].Count()), a.ToString());
            Assert.AreEqual(8, (long)experiment["comparison"]["runs"], "base + one scenario, 4 replications each: " + a);
            CollectionAssert.AreEqual(new[] { "XSink_input" }, experiment["comparison"]["metrics"].Select(m => (string)m).ToArray());
        }

        [Test]
        public void HudAppendsReplacesClearsAndUndoes()
        {
            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=1 max=6", scenarios: Scenarios);
            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=2 max=8", append: true);
            Assert.AreEqual(1, clock.Levers.Count, "append replaces the lever of the same path");
            StringAssert.Contains("max=8", clock.Levers[0]);
            SimuLeanCommands.Hud(scenarios: @"[{""name"": ""small"", ""title"": ""Tiny"", ""XBuf.capacity"": 1}]", append: true);
            Assert.AreEqual(2, clock.Scenarios.Count, "append replaces the scenario of the same name");
            Assert.AreEqual("Tiny", clock.Scenarios[1].title);

            UnityEditor.Undo.IncrementCurrentGroup();   // each command of the MCP is a step of its own; within one test, close it
            SimuLeanCommands.Hud(scenarios: "-");
            Assert.AreEqual(0, clock.Scenarios.Count, "'-' clears");
            UnityEditor.Undo.PerformUndo();
            Assert.AreEqual(2, clock.Scenarios.Count, "one undo step puts them back");
        }

        [Test]
        public void HudRefusesAMalformedRecordAndChangesNothing()
        {
            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=1 max=6");
            Assert.Throws<FormatException>(() => SimuLeanCommands.Hud(levers: "XBuf.capacity: min=6 max=1"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Hud(scenarios: "[{\"title\": \"no name\"}]"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Hud(replications: 101));
            Assert.AreEqual(1, clock.Levers.Count);
            StringAssert.Contains("max=6", clock.Levers[0], "nothing changed");
        }

        [Test]
        public void TheRecordsAreExtractedIntoTheConfig()
        {
            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=1 max=6", scenarios: Scenarios, replications: 5);
            var config = SceneExtractor.Extract(null).Config;
            CollectionAssert.AreEqual(new[] { "XBuf.capacity: min=1 max=6" }, config.Levers);
            Assert.AreEqual(new[] { "today", "small" }, config.Scenarios.Select(s => s.Name).ToArray());
            Assert.AreEqual("Small buffer", config.Scenarios[1].Title);
            Assert.IsTrue(config.Scenarios[0].Base);
            CollectionAssert.AreEqual(new[] { "XBuf.capacity=4" }, config.Scenarios[0].Values);
            Assert.AreEqual(5, config.ExperimentReplications);
        }

        [Test]
        public void ValidateReportsTheRecordProblems()
        {
            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=1 max=6;XBuf.nope: min=1 max=2",
                                 scenarios: @"[{""name"": ""big"", ""title"": ""Big"", ""XBuf.capacity"": 9}]");
            var check = J(SimuLeanCommands.Validate(root: Root));
            var errors = check["errors"].Select(e => (string)e).ToList();
            Assert.IsFalse((bool)check["ok"]);
            Assert.IsTrue(errors.Any(e => e.Contains("Lever 'XBuf.nope'")), string.Join("\n", errors));
            Assert.IsTrue(errors.Any(e => e.Contains("Scenario 'big'") && e.Contains("outside")), string.Join("\n", errors));

            SimuLeanCommands.Hud(levers: "XBuf.capacity: min=1 max=9");
            check = J(SimuLeanCommands.Validate(root: Root));
            Assert.IsTrue((bool)check["ok"], check.ToString());
        }
    }
}
