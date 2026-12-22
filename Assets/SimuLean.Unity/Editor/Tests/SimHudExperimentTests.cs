using System.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The runtime HUD's Experiment workspace: its tab only for a model with records, its columns at every screen size,
    /// one card per scenario and one row per lever, the selection edited and applied to the clock (never mid-run), the
    /// comparison of the ticked scenarios and its table.
    /// </summary>
    public class SimHudExperimentTests : SceneTestFixture
    {
        private const string Root = "HudExperimentModel";
        protected override string RootName => Root;

        private UnitySimClock clock;
        private SimHud hud;

        [SetUp]
        public void SetUp()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("X", Root));
            // the scene's clock (the test scene keeps it from one test to the next: its records are cleared), a HUD of its own
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            clock = UnityCompat.FindInScene<UnitySimClock>(scene);
            if (clock == null) clock = new GameObject("Clock").AddComponent<UnitySimClock>();
            Clear();
            hudHost = new GameObject("hud test");
            hud = hudHost.AddComponent<SimHud>();
            hud.simClock = clock;
        }

        private GameObject hudHost;

        [TearDown]
        public void TearDown()
        {
            Clear();
            if (hudHost != null) Object.DestroyImmediate(hudHost);
        }

        private void Clear()
        {
            clock.Levers.Clear();
            clock.Scenarios.Clear();
            clock.ExperimentReplications = 0;
            clock.Selection = null;
        }

        private VisualElement Build() => hud.BuildInto(new VisualElement());

        private void Records(int scenarios, int levers)
        {
            clock.Levers.Clear();
            clock.Levers.Add("XBuf.capacity: label=\"Buffer places\" unit=places min=1 max=8 group=Line");
            for (int i = 1; i < levers; i++) clock.Levers.Add($"XBuf.k{i}: min=1 max=2");   // rows with a problem: greyed, still drawn
            clock.Scenarios.Clear();
            for (int i = 0; i < scenarios; i++)
                clock.Scenarios.Add(new ScenarioRecord { name = "s" + i, title = "Scenario " + i, description = "Buffer of " + (i % 8 + 1),
                                                         isBase = i == 0, values = { "XBuf.capacity=" + (i % 8 + 1) } });
        }

        [TestCase(1280f)]
        [TestCase(1920f)]
        [TestCase(3840f)]
        public void TheColumnsFitEveryScreen(float width)
        {
            var c = HudLayout.ExperimentColumns(width);
            float inner = width - 2 * HudLayout.WorkspaceMargin;
            if (width < HudLayout.ExperimentSideBySide) { Assert.IsTrue(c.Stacked, "stacked on a narrow screen"); return; }
            Assert.IsFalse(c.Stacked);
            Assert.GreaterOrEqual(c.Levers, HudLayout.MinLeverColumn, "room for a parameter's field and slider");
            Assert.LessOrEqual(c.Scenarios + c.Levers + c.Compare + 2 * HudLayout.ColumnGap, inner + 0.5f, "no column overlaps another");
        }

        [Test]
        public void AModelWithoutRecordsKeepsTheTabsGreyed()
        {
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Experiment);
            Assert.AreEqual(HudWorkspace.Run, hud.Workspace, "no records: the workspace does not open");
            var tab = root.Query<Label>().ToList().First(l => l.text == "Experiment");
            Assert.IsTrue(tab.ClassListContains("sl-tab--later"));
            StringAssert.Contains("no scenarios or parameters", tab.tooltip);
        }

        [TestCase(3, 1)]
        [TestCase(12, 30)]
        public void TheWorkspaceDrawsACardPerScenarioAndARowPerLever(int scenarios, int levers)
        {
            Records(scenarios, levers);
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Experiment);
            Assert.AreEqual(HudWorkspace.Experiment, hud.Workspace);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("experiment").style.display.value);
            Assert.AreEqual(DisplayStyle.None, root.Q("kpis").style.display.value, "the live panels hide");
            Assert.AreEqual(scenarios, root.Query(className: "sl-scenario").ToList().Count, "a base record: no 'model as built' card");
            Assert.AreEqual(levers, root.Query(className: "sl-lever").ToList().Count);
            Assert.AreEqual(levers - 1, root.Query(className: "sl-lever").ToList().Count(r => r.ClassListContains("sl-locked")), "a lever with a problem is greyed");
            var tab = root.Query<Label>().ToList().First(l => l.text == "Experiment");
            Assert.IsFalse(tab.ClassListContains("sl-tab--later"), "the tab is live");
        }

        [Test]
        public void TheModelAsBuiltComesFirstWithoutABase()
        {
            Records(2, 1);
            clock.Scenarios[0].isBase = false;
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Experiment);
            var cards = root.Query(className: "sl-scenario").ToList();
            Assert.AreEqual(3, cards.Count);
            Assert.AreEqual("scenario-" + ScenarioComparison.AsBuilt, cards[0].name);
            Assert.IsTrue(cards[0].ClassListContains("sl-src--sel"), "the model as built is chosen");
        }

        [Test]
        public void TheSelectionIsAppliedToTheNextRunNeverMidRun()
        {
            Records(3, 1);
            Build();
            hud.ShowWorkspace(HudWorkspace.Experiment);
            var s = hud.Experiment;
            s.ChooseScenario("s2");
            s.SetLever("XBuf.capacity", "7");
            Assert.AreEqual("Scenario 2 · 1 change", s.Describe());
            Assert.IsNull(clock.Selection, "nothing applied yet");
            hud.ApplyExperiment();
            Assert.IsNotNull(clock.Selection);
            Assert.AreEqual("s2", clock.Selection.Scenario);
            Assert.IsFalse(s.Pending);
            Assert.IsFalse(clock.SimStarted, "before the first run: applied without starting it");

            // the run, the HUD's headless run and Data read the model with the selection
            var config = clock.ExtractWithSelection();
            Assert.AreEqual(7, config.Elements.Find(e => e.Name == "XBuf").Get<int>("capacity"));
            var built = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false);
            built.BuildModel(config);
            Assert.AreEqual(7, built.Config.Elements.Find(e => e.Name == "XBuf").Get<int>("capacity"), "the model builds with the lever's value");
        }

        [Test]
        public void ALeverChangeIsMarkedAndCanBeReset()
        {
            Records(3, 1);
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Experiment);
            hud.Experiment.SetLever("XBuf.capacity", "5");
            hud.ShowWorkspace(HudWorkspace.Experiment);
            var row = root.Q("lever-XBuf.capacity");
            Assert.IsTrue(row.Query<Label>().ToList().Any(l => l.text == "●"), "changed: marked");
            Assert.AreEqual("5", row.Q<TextField>().value);
            StringAssert.Contains("1 change", ((Label)root.Q(className: "sl-expws__status")).text);
            hud.Experiment.ResetLever("XBuf.capacity");
            Assert.AreEqual("1", hud.Experiment.Value("XBuf.capacity"), "back to the base scenario's value");
        }

        // a short horizon and one KPI to compare; the clock's own put back after
        private System.IDisposable ShortComparableModel()
        {
            var displays = clock.KpiDisplay.ToList();
            double horizon = clock.MaxTime;
            var seedMode = clock.SeedMode;
            int seed = clock.Seed;
            clock.KpiDisplay.Clear();
            clock.KpiDisplay.Add("XSink.input: label=Out better=higher");
            clock.MaxTime = 200;
            clock.UseFixedSeed(7);
            return new Restore(() =>
            {
                clock.KpiDisplay.Clear(); clock.KpiDisplay.AddRange(displays);
                clock.MaxTime = horizon;
                if (seedMode == SeedMode.Fixed) clock.UseFixedSeed(seed); else clock.UseRandomSeedEachRun();
            });
        }

        private sealed class Restore : System.IDisposable
        {
            private readonly System.Action undo;
            public Restore(System.Action undo) { this.undo = undo; }
            public void Dispose() => undo();
        }

        [Test]
        public void AComparisonRunsTheTickedScenariosAndFillsTheResults()
        {
            using (ShortComparableModel())
            {
                Records(3, 1);
                var root = Build();
                hud.ShowWorkspace(HudWorkspace.Experiment);
                hud.CompareReplications = 3;
                StringAssert.Contains("3 scenarios × 3 = 9 runs", ((Label)root.Q("compare-size")).text);
                hud.Experiment.Compared.Remove("s2");
                hud.ShowWorkspace(HudWorkspace.Experiment);
                StringAssert.Contains("2 scenarios × 3 = 6 runs", ((Label)root.Q("compare-size")).text, "an unticked scenario is left out");

                hud.StartComparison();
                Assert.IsTrue(hud.ComparisonRunning || hud.WaitComparison(0), "started");
                Assert.IsTrue(hud.ExperimentLocked || !hud.ComparisonRunning, "the workspace is locked while it runs");
                Assert.IsTrue(hud.WaitComparison(60000), "the comparison ends");
                hud.UpdateComparison();

                Assert.IsTrue(hud.ResultsAvailable);
                Assert.AreEqual(HudWorkspace.Results, hud.Workspace, "its table is shown when it ends");
                var t = hud.Comparison;
                CollectionAssert.AreEqual(new[] { "s0", "s1" }, t.Scenarios.Select(s => s.Name).ToArray(), "the base first, then the ticked ones");
                Assert.AreEqual(3, t.Replications);
                Assert.AreEqual(1, t.Rows.Count);
                Assert.AreEqual("Out", t.Rows[0].Label);
                Assert.AreEqual(2, t.Rows[0].Cells.Count);
                Assert.IsTrue(t.Rows[0].Cells.All(c => c.N == 3 && !double.IsNaN(c.Mean)), "every scenario has its mean over 3 runs");
                Assert.AreEqual(3, t.Rows[0].Cells[1].Pairs, "the differences are paired by seed");
                Assert.AreEqual("7", hud.ComparisonResults.Metadata.First(kv => kv.Key == "base_seed").Value, "the clock's fixed seed is the base seed");
                Assert.IsNotNull(root.Q("cmp-" + t.Rows[0].Metric), "a row per KPI in the Results workspace");
            }
        }

        [Test]
        public void TheCurrentSettingsAreComparedWhenTheyChangeSomething()
        {
            using (ShortComparableModel())
            {
                Records(2, 1);
                Build();
                hud.ShowWorkspace(HudWorkspace.Experiment);
                hud.Experiment.Compared.Remove("s1");
                hud.Experiment.SetLever("XBuf.capacity", "6");
                hud.CompareReplications = 2;
                hud.StartComparison();
                Assert.IsTrue(hud.WaitComparison(60000));
                hud.UpdateComparison();
                CollectionAssert.AreEqual(new[] { "s0", ScenarioComparison.Current }, hud.Comparison.Scenarios.Select(s => s.Name).ToArray());
                Assert.AreEqual("Current settings", hud.Comparison.Scenarios[1].Title);
            }
        }

        [Test]
        public void ACancelledComparisonKeepsItsFinishedRuns()
        {
            using (ShortComparableModel())
            {
                Records(3, 1);
                Build();
                hud.ShowWorkspace(HudWorkspace.Experiment);
                hud.ComparisonThreads = 1;
                hud.CompareReplications = 100;
                hud.StartComparison();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (hud.ComparisonRunning && hud.ComparisonProgress.done < 1 && watch.ElapsedMilliseconds < 60000) System.Threading.Thread.Yield();
                hud.CancelComparison();
                Assert.IsTrue(hud.WaitComparison(60000));
                hud.UpdateComparison();
                var set = hud.ComparisonResults;
                Assert.IsNotNull(set, "the finished runs are kept");
                Assert.Greater(set.Runs.Count, 0);
                Assert.Less(set.Runs.Count, 300, "the runs not started are not made");
                Assert.IsTrue(set.Metadata.Any(kv => kv.Key == "cancelled"), "marked cancelled");
                Assert.IsTrue(hud.ResultsAvailable, "a cancelled comparison still shows what it ran");
            }
        }

        [Test]
        public void ASliderSnapsToTheLeversStep()
        {
            Assert.AreEqual(3, SimHud.Snap(3.4, 1, 8, 1));
            Assert.AreEqual(8, SimHud.Snap(9, 1, 8, 1), "within the range");
            Assert.AreEqual(1.5, SimHud.Snap(1.6, 1, 3, 0.5));
            Assert.AreEqual(2.3, SimHud.Snap(2.3456, 0, 10, double.NaN), 1e-12, "a continuous lever: a hundredth of its span's order (0.1 for 0–10)");
        }
    }
}
