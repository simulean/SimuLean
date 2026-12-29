using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Experimentation.Editor;
using SimuLean.Optimization;
using SimuLean.Results.Live;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Layouts in the Experimenter: each scenario runs its layout with its values, as that model run by itself; the scenario
    /// table carries the layout; layouts are compared by themselves; the results say which models they are of. On a model in a
    /// temporary folder.
    /// </summary>
    public class LayoutExperimentsTests
    {
        private const string Temp = "Assets/__LayoutExperimentsTest__";
        private const string Scene = Temp + "/Models/Line/Line.unity";
        private const string TwoBuffers = "[{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\",\"x\":14,\"z\":0},{\"op\":\"disconnect\",\"from\":\"Press\",\"to\":\"Out\"}," +
                                          "{\"op\":\"connect\",\"from\":\"Press\",\"to\":\"Extra\"},{\"op\":\"connect\",\"from\":\"Extra\",\"to\":\"Out\"}," +
                                          "{\"op\":\"set\",\"object\":\"Press\",\"key\":\"capacity\",\"value\":2}]";

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Temp + "/Models";
            SimuLeanCommands.Models("new", "Line", horizon: 200);
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"type\":\"Source\",\"name\":\"Parts\",\"x\":0,\"z\":0}," +
                                   "{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Buffer\",\"x\":4,\"z\":0}," +
                                   "{\"op\":\"add\",\"type\":\"UnityMultiServer\",\"name\":\"Press\",\"x\":8,\"z\":0}," +
                                   "{\"op\":\"add\",\"type\":\"UnitySink\",\"name\":\"Out\",\"x\":20,\"z\":0}," +
                                   "{\"op\":\"connect\",\"from\":\"Parts\",\"to\":\"Buffer\"},{\"op\":\"connect\",\"from\":\"Buffer\",\"to\":\"Press\"},{\"op\":\"connect\",\"from\":\"Press\",\"to\":\"Out\"}," +
                                   "{\"op\":\"set\",\"object\":\"Press\",\"key\":\"delayStrategy\",\"value\":\"Triangular~2~3~7\"}]");
            var experiment = new GameObject("Study").AddComponent<Experimenter>();
            var so = new SerializedObject(experiment);
            so.FindProperty("runTime").doubleValue = 200;
            so.FindProperty("randomSeed").intValue = 7;
            so.FindProperty("exportFormats").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            experiment.Metrics.Add(new MetricSpec { name = "out", scope = MetricScope.Element, element = Element("Out"), statistic = "input" });
            experiment.Metrics.Add(new MetricSpec { name = "wait", scope = MetricScope.Element, element = Element("Buffer"), statistic = "stay_avg" });
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
            SimuLeanCommands.Layout("save", "Two buffers", TwoBuffers);
        }

        [TearDown]
        public void TearDown()
        {
            LayoutComparison.Forget();
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
        }

        private static SElement Element(string name) => GameObject.Find(name).GetComponent<SElement>();
        private static Experimenter Exp => GameObject.Find("Study").GetComponent<Experimenter>();

        private static void Scenario(string name, string layout, params string[] values)
            => Exp.Scenarios.Add(new ExperimentScenario { scenarioName = name, layout = layout, replications = 2, parameterValues = values.ToList() });

        // the experiment is part of the scene: saved before its layouts are made, as its Run button asks
        private static void VaryTheBuffer()
        {
            Exp.Parameters.Add(new ParameterSpec { name = "places", target = ParameterTarget.Element, element = Element("Buffer"), key = "capacity" });
        }

        private static void Save()
        {
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
        }

        private static (Experimenter exp, Dictionary<string, SimuLean.Serialization.SimulationConfig> models) Made()
            => LayoutExperiments.ModelsFor(Exp, Exp.LayoutsRun, new List<string>());

        [Test]
        public void AScenarioRunsItsLayoutWithItsValuesAsThatModelByItself()
        {
            VaryTheBuffer();
            Scenario("Now", "", "3");
            Scenario("Later", "Two buffers", "3");
            Save();
            byte[] file = File.ReadAllBytes(Scene);
            var (exp, models) = Made();
            Assert.IsNull(exp.Validate(models));
            var together = exp.RunHeadlessNow(models).Select(r => (r.Scenario, r.Seed, Out: r.Metrics["out"], Wait: r.Metrics["wait"])).ToList();
            var set = exp.BuildResultSet();
            Assert.AreEqual(4, together.Count);
            CollectionAssert.AreEqual(new[] { "base", "Two buffers" }, set.Scenarios.Select(s => s.Parameters.First(p => p.Key == "layout").Value));
            Assert.AreEqual("3", set.Scenarios[1].Parameters.First(p => p.Key == "places").Value);
            CollectionAssert.AreEqual(file, File.ReadAllBytes(Scene), "the scene's file is not written");
            Assert.IsNull(GameObject.Find("Extra"), "and it is back at its base");

            // each half by itself: the scene, and the layout opened
            const string metrics = "out=Out.input;wait=Buffer.stay_avg";
            void Same(string scenario)
            {
                var alone = SceneStudy.Of();
                alone.RunTime = 200; alone.BaseSeed = 7; alone.Replications = 2;
                foreach (string m in metrics.Split(';')) alone.Metric(m.Split('=')[0], m.Split('=')[1]);
                alone.Factor("Buffer.capacity", "3").Scenario("A", "3");
                var runs = alone.Run().Runs;
                CollectionAssert.AreEqual(runs.Select(r => (r.Metrics["out"], r.Metrics["wait"])), together.Where(r => r.Scenario == scenario).Select(r => (r.Out, r.Wait)), scenario);
            }
            Same("Now");
            SimuLeanCommands.Layout("open", "Two buffers");
            Same("Later");
            Assert.AreNotEqual(together[0].Wait, together[2].Wait, "the two layouts differ");
        }

        [Test]
        public void AParameterOfWhatALayoutDoesNotHaveIsLeftOutThereAndSaid()
        {
            SimuLeanCommands.Layout("save", "No buffer", "[{\"op\":\"remove\",\"object\":\"Buffer\"},{\"op\":\"connect\",\"from\":\"Parts\",\"to\":\"Press\"}]");
            VaryTheBuffer();
            Scenario("Now", "", "3");
            Scenario("Direct", "No buffer", "3");
            Save();
            var (exp, models) = Made();
            var notes = new List<string>();
            Assert.IsNull(exp.Validate(models, notes));
            StringAssert.Contains("'Direct'", string.Join(" ", notes));
            StringAssert.Contains("places", string.Join(" ", notes));
            exp.RunHeadlessNow(models);
            Assert.AreEqual(Study.NotApplicable, exp.BuildResultSet().Scenarios[1].Parameters.First(p => p.Key == "places").Value);
        }

        [Test]
        public void AValueThatTakesBackWhatTheLayoutChangesIsSaid()
        {
            Exp.Parameters.Add(new ParameterSpec { name = "presses", target = ParameterTarget.Element, element = Element("Press"), key = "capacity" });
            Scenario("Now", "", "1");
            Scenario("Undone", "Two buffers", "1");
            Scenario("Kept", "Two buffers", "2");
            Save();
            var (exp, models) = Made();
            var notes = new List<string>();
            Assert.IsNull(exp.Validate(models, notes));
            Assert.AreEqual(1, notes.Count, string.Join(" | ", notes));
            StringAssert.Contains("'Undone'", notes[0]);
        }

        [Test]
        public void WithoutTheModelsOfItsLayoutsTheExperimentIsRefusedAndSaysHowToRunIt()
        {
            Scenario("Now", "");
            Scenario("Later", "Two buffers");
            StringAssert.Contains("Two buffers", Exp.Validate());
            StringAssert.Contains("simulean_run_start", Assert.Throws<InvalidOperationException>(() => Exp.RunHeadlessNow()).Message);
            Exp.Scenarios[1].layout = "Gone";
            Save();
            StringAssert.Contains("Gone", Assert.Throws<ArgumentException>(() => Made()).Message);
        }

        [Test]
        public void TheCommandsRunAnExperimentWithItsLayouts()
        {
            Scenario("Now", "");
            Scenario("Later", "Two buffers");
            Save();
            var answer = JObject.FromObject(SimuLeanCommands.RunHeadless(experimenter: "Study"));
            Assert.AreEqual(2, ((JArray)answer["scenarios"]).Count, answer.ToString());
            Assert.AreNotEqual(answer["scenarios"][0]["metrics"]["wait"].ToString(), answer["scenarios"][1]["metrics"]["wait"].ToString());
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
        }

        [Test]
        public void TheResultsOfAnExperimenterAreComparedWithALayoutByItsName()
        {
            Scenario("Now", "");
            Scenario("Later", "Two buffers");
            Save();
            var (exp, models) = Made();
            exp.RunHeadlessNow(models);
            ResultsOutput.Publish(exp.BuildResultSet(), ResultsOutput.ProjectRoot);
            JArray Read(string compareTo) => (JArray)JObject.FromObject(SimuLeanCommands.Results("read", compareTo: compareTo))["scenarios"];
            JToken Paired(JArray scenarios, string name) => scenarios.Single(s => (string)s["scenario"] == name)["paired"];
            foreach (var (layout, reference, other) in new[] { ("Two buffers", "Later", "Now"), ("base", "Now", "Later") })
            {
                var scenarios = Read(layout);
                Assert.IsNotNull(Paired(scenarios, other)?["metrics"]?["wait"], layout + ": " + scenarios);
                Assert.IsNull(Paired(scenarios, reference), "the scenario that runs it is the reference");
                Assert.AreEqual(scenarios.ToString(), Read(reference).ToString(), "the same as by the scenario's name");
            }
        }

        [Test]
        public void TheScenarioTableCarriesTheLayout()
        {
            var names = new[] { "places" };
            var rows = new[] { new ScenarioRow("Now", 2, new[] { "3" }), new ScenarioRow("Later", 2, new[] { "4" }) { Layout = "Two buffers" } };
            string text = ExperimentTable.ToTsv(names, rows);
            StringAssert.StartsWith("Scenario\tReplications\tLayout\tplaces", text);
            var read = ExperimentTable.ParsePaste(text, names, null, new[] { "Two buffers" });
            Assert.IsTrue(read.Ok, string.Join("; ", read.Errors));
            CollectionAssert.AreEqual(new[] { "", "Two buffers" }, read.Scenarios.Select(s => s.Layout));
            CollectionAssert.AreEqual(new[] { "4" }, read.Scenarios[1].Values);
            StringAssert.Contains("no layout 'Two buffers'", string.Join("; ", ExperimentTable.ParsePaste(text, names).Errors));
            StringAssert.StartsWith("Scenario\tReplications\tplaces", ExperimentTable.ToTsv(names, rows.Take(1)), "no column when no scenario has one");
            var merged = ExperimentTable.Merge(ExperimentTable.ParsePaste("Scenario\tplaces\nLater\t9\n", names), rows, names.Length);
            Assert.AreEqual("Two buffers", merged.Rows.First(r => r.Name == "Later").Layout, "a paste without the column leaves it");
        }

        [Test]
        public void AScenarioIsAddedForEachLayoutThatNoneRuns()
        {
            Scenario("Now", "");
            var so = new SerializedObject(Exp);
            var scenarios = so.FindProperty("scenarios");
            for (int i = 0; i < 2; i++) ExperimenterEditor.AddLayouts(scenarios, ExperimenterEditor.LayoutChoices(scenarios));
            so.ApplyModifiedPropertiesWithoutUndo();
            CollectionAssert.AreEqual(new[] { "", "Two buffers" }, Exp.Scenarios.Select(s => s.layout), "once each");
            Assert.AreEqual(2, Exp.Scenarios[1].replications);
        }

        [Test]
        public void LayoutsAreComparedWithTheMetricsOfAnExperimenterOrTheModelsKpis()
        {
            VaryTheBuffer();
            Scenario("Not run", "", "3");
            Save();
            var layouts = new[] { "base", "Two buffers" };
            StringAssert.Contains("no KPIs", Assert.Throws<ArgumentException>(() => LayoutComparison.StudyOf(layouts, null, 3, new List<string>())).Message);
            UnityCompat.FindAny<UnitySimClock>().Kpis.Add("shipped = stat('Out', 'input')");
            Save();
            foreach (bool withExperimenter in new[] { true, false })
            {
                var study = LayoutComparison.StudyOf(layouts, withExperimenter ? Exp : null, 3, new List<string>());
                study.Threads = 1;
                var set = study.Run();
                Assert.AreEqual(6, set.Runs.Count);
                Assert.IsTrue(set.Runs.All(r => r.Error == null), set.Runs[0].Error);
                LayoutComparison.Keep(set, layouts, new List<KpiDisplay>(), Scene);
                var table = LayoutComparison.Table;
                Assert.AreEqual("base", table.Base);
                CollectionAssert.AreEqual(layouts, table.Scenarios.Select(s => s.Name));
                Assert.Greater(table.Rows.Count, 0);
                if (!withExperimenter) continue;
                var cell = table.Rows.First(r => r.Metric == "wait").Cells[1];
                var by = set.Runs.ToLookup(r => r.Scenario, r => r.Metrics["wait"]);
                Assert.AreEqual(by["Two buffers"].Average() - by["base"].Average(), cell.Difference, 1e-9);
            }
            Assert.Throws<ArgumentException>(() => LayoutComparison.StudyOf(new[] { "base" }, null, 3, new List<string>()));
        }

        [Test]
        public void ResultsTellWhichOfTheirLayoutsHaveChangedSince()
        {
            Scenario("Now", "");
            Scenario("Later", "Two buffers");
            Save();
            var (exp, models) = Made();
            exp.RunHeadlessNow(models);
            var ran = exp.BuildResultSet().Metadata.Where(m => m.Key.StartsWith(Study.LayoutKey)).Select(m => (m.Key.Substring(Study.LayoutKey.Length), m.Value)).ToList();
            CollectionAssert.AreEqual(new[] { "base", "Two buffers" }, ran.Select(r => r.Item1));
            var changes = exp.BuildResultSet().Metadata.Where(m => m.Key.StartsWith(Study.LayoutChangesKey)).ToList();
            CollectionAssert.AreEqual(new[] { Study.LayoutChangesKey + "Two buffers" }, changes.Select(m => m.Key), "what the layout changes, and nothing of the base");
            StringAssert.Contains("Elements[Press].Settings.capacity: 1 -> 2", changes[0].Value);
            var said = LayoutExperiments.ChangedSince(ran, null);
            Assert.IsTrue(said.All(l => l.EndsWith("is as it was.")), string.Join(" | ", said));
            SimuLeanCommands.Layout("save", "Two buffers", "[{\"op\":\"set\",\"object\":\"Extra\",\"key\":\"capacity\",\"value\":2}]", append: true);
            said = LayoutExperiments.ChangedSince(ran, null);
            StringAssert.Contains("as it was", said[0]);
            StringAssert.Contains("has changed since", said[1]);
        }

        [Test]
        public void ResultsSayThatTheirLayoutsWereNotComparedAndCompareThemWhenAsked()
        {
            JObject Read(bool changedSince = false) => JObject.FromObject(SimuLeanCommands.Results("read", changedSince: changedSince));
            SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input");
            Assert.IsNull(Read()["layoutsSince"], "no layouts: nothing to say");
            SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input", layouts: "base;Two buffers");
            StringAssert.Contains("changedSince=true", Read()["layoutsSince"].ToString());
            string Said() => string.Join(" | ", Read(true)["layoutsSince"].Select(l => (string)l));
            Assert.AreEqual("'base' is as it was. | 'Two buffers' is as it was.", Said());
            SimuLeanCommands.Layout("save", "Two buffers", "[{\"op\":\"set\",\"object\":\"Extra\",\"key\":\"capacity\",\"value\":2}]", append: true);
            StringAssert.Contains("'Two buffers' has changed since", Said());
            // of a layout run while it was open too
            SimuLeanCommands.Layout("open", "Two buffers");
            SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input");
            SimuLeanCommands.Layout("base");
            Assert.AreEqual("'Two buffers' is as it was.", Said());
        }

        [Test]
        public void AStudyOfLayoutsTellsTheValuesThatEachChangesAndNotTheMoves()
        {
            SimuLeanCommands.Layout("save", "Moved", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":9,\"z\":4}]");
            string Warned(string layouts) => string.Join(" | ", JObject.FromObject(SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input", layouts: layouts))["warnings"].Select(w => (string)w));
            StringAssert.Contains("Layout 'Two buffers': it also changes values: Press.capacity 1 -> 2", Warned("base;Two buffers"));
            StringAssert.DoesNotContain("changes values", Warned("base;Moved"));
        }

        [Test]
        public void AComparisonSaysWhichPartOfTheSceneItsModelIs()
        {
            // a second model beside the first, and an experiment of the first only
            var root = new GameObject("First");
            foreach (string name in new[] { "Parts", "Buffer", "Press", "Out" }) Element(name).transform.SetParent(root.transform, true);
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"type\":\"Source\",\"name\":\"Other\",\"x\":0,\"z\":30},{\"op\":\"add\",\"type\":\"UnitySink\",\"name\":\"Away\",\"x\":4,\"z\":30}," +
                                   "{\"op\":\"connect\",\"from\":\"Other\",\"to\":\"Away\"}]");
            var so = new SerializedObject(Exp);
            so.FindProperty("modelRoot").objectReferenceValue = root;
            so.ApplyModifiedPropertiesWithoutUndo();
            Save();
            SimuLeanCommands.Layout("save", "Three", "[{\"op\":\"set\",\"object\":\"Press\",\"key\":\"capacity\",\"value\":3}]");
            var set = LayoutComparison.StudyOf(new[] { "base", "Three" }, Exp, 1, new List<string>()).Run();
            Assert.AreEqual("First", set.Metadata.Find(m => m.Key == Study.ModelRootKey).Value);
            var ran = set.Metadata.Where(m => m.Key.StartsWith(Study.LayoutKey)).Select(m => (m.Key.Substring(Study.LayoutKey.Length), m.Value)).ToList();
            var said = LayoutExperiments.ChangedSince(ran, "First");
            Assert.IsTrue(said.Count == 2 && said.All(l => l.EndsWith("is as it was.")), string.Join(" | ", said));
        }

        [Test]
        public void ALayoutIsNotMadeWhileAnExperimentRuns()
        {
            var running = typeof(Experimenter).GetField("running", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var exp = Exp;
            running.SetValue(exp, true);
            try
            {
                StringAssert.Contains("'Study' is running", Assert.Throws<InvalidOperationException>(() => LayoutExperiments.Models(new[] { "Two buffers" }, null, new List<string>())).Message);
                Assert.Throws<InvalidOperationException>(() => LayoutActions.AtTheBase());
                Assert.IsTrue(exp != null, "the scene was not opened again");
            }
            finally { running.SetValue(exp, false); }
            Assert.IsTrue(LayoutActions.AtTheBase());
        }
    }
}
