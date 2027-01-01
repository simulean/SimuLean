using System.Linq;
using NUnit.Framework;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A chart asset builds its chart from the shown results or from stored sets (compared when several), and an
    /// engine image becomes a Unity texture the right way up.
    /// </summary>
    public class ChartDefinitionTests
    {
        private static ResultSet Set(string name, double value)
        {
            var set = new ResultSet { Name = name, Model = "m" };
            set.MetricNames.Add("out");
            set.Scenarios.Add(new ResultScenario { Name = "A" });
            for (int r = 1; r <= 2; r++)
            {
                var run = new ResultRun { Scenario = "A", Replication = r };
                run.Metrics["out"] = value + r;
                set.Runs.Add(run);
            }
            return set;
        }

        [Test]
        public void EveryQuestionStartsWithAChartOfItsKindAndSaysWhatIsMissing()
        {
            foreach (var q in ChartQuestions.All)
            {
                var spec = ChartQuestions.Start(q, null);
                Assert.AreSame(q, ChartQuestions.Of(spec.Kind, spec.GroupBy), q.Name);
                if (q.Needs != null) Assert.IsNotEmpty(ChartQuestions.Lack(q, new System.Collections.Generic.Dictionary<string, SimuLean.Data.ResultTable>()), q.Name);
            }
            Assert.AreEqual("A;C", ChartQuestions.Toggled("A;B;C", "B"));
            Assert.AreEqual("A;B", ChartQuestions.Toggled("A", "B"));
            Assert.AreEqual("B;Mill 1", ChartQuestions.Toggled("Mill*;B", "Mill 1"), "a pattern that has it already would hide the choice");
        }

        [Test]
        public void ASavedChartIsRenamedAndNeverOverAnother()
        {
            const string folder = "Assets/SimuLeanChartRenameTest";
            UnityEditor.AssetDatabase.CreateFolder("Assets", "SimuLeanChartRenameTest");
            try
            {
                ChartDefinition Make(string name) { var d = ScriptableObject.CreateInstance<ChartDefinition>(); UnityEditor.AssetDatabase.CreateAsset(d, $"{folder}/{name}.asset"); return d; }
                ChartDefinition one = Make("One"), two = Make("Two");
                string id = UnityEditor.AssetDatabase.AssetPathToGUID($"{folder}/One.asset");
                Assert.IsNotNull(SimuLeanWindow.RenameChart(one, "Two"));
                Assert.IsNotNull(SimuLeanWindow.RenameChart(one, "  "));
                Assert.AreEqual("One", one.name);
                Assert.IsNull(SimuLeanWindow.RenameChart(one, "Waits / day"));
                Assert.AreEqual(id, UnityEditor.AssetDatabase.AssetPathToGUID(UnityEditor.AssetDatabase.GetAssetPath(one)), "what refers to it finds it");
                Assert.AreNotEqual("One", one.name);
                Assert.AreEqual("Two", two.name);
            }
            finally { UnityEditor.AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void WhatTheMenusOfferIsNeverAnEmptyChart()
        {
            var set = Set("one", 10);
            set.MetricNames.Add("none");
            set.Scenarios[0].Parameters.Add(new System.Collections.Generic.KeyValuePair<string, string>("Buf.capacity", "5"));
            set.Scenarios[0].Parameters.Add(new System.Collections.Generic.KeyValuePair<string, string>("Buf.rule", "Fifo"));   // a text cannot be an axis
            foreach (var run in set.Runs) run.Metrics["none"] = double.NaN;
            var tables = ChartDefinition.Tables(set).ToDictionary(t => t.Key, t => t.Value);
            var results = tables["results"] = new SimuLean.Data.ResultTable("results", "run", "scenario", "replication", "scope", "name", "type", "group", "metric", "value");
            foreach (var run in set.Runs)
                foreach (var (name, metric, value) in new[] { ("Mill", ResultMetrics.Utilization, 0.5), ("Mill", ResultMetrics.Output, 3.0), ("Buf", ResultMetrics.ContentAvg, 2.0), ("Buf", ResultMetrics.Input, 0.0) })
                    results.Add(run.Id, run.Scenario, run.Replication, "element", name, "", "", metric, value);
            int tried = 0;
            foreach (var q in ChartQuestions.All)
            {
                if (ChartQuestions.Lack(q, tables) != null) continue;
                foreach (var (value, _) in ChartQuestions.Values(tables, q.Kind))
                    foreach (string left in new[] { "", "Mill", "Buf", "Gone" })
                    {
                        var spec = ChartQuestions.Start(q, tables);
                        spec.Y = new ChartValue(value.Source, value.Name, value.Scope, left);
                        spec.Scenarios = left == "Gone" ? "Gone" : "";
                        ChartQuestions.Settle(spec, tables);
                        var data = ChartBuilder.Build(spec, tables);
                        Assert.IsTrue(!data.IsEmpty && string.IsNullOrEmpty(data.Message), $"{q.Name}, {value.Label}, {left}: {data.Message}");
                        tried++;
                    }
            }
            Assert.Greater(tried, 20);
            var names = ChartQuestions.Values(tables, ChartKind.Scatter).Select(v => v.value.Name).ToList();
            CollectionAssert.DoesNotContain(names, "none");
            CollectionAssert.DoesNotContain(names, "Buf.rule");
        }

        [Test]
        public void EveryQuestionAndValueOfARealModelDrawsSomethingWhateverWasChosenBefore()
        {
            using (var iso = new IsolatedScene(IsolatedScene.FixtureFolder + "/05_Workshop.unity"))
                foreach (bool full in new[] { true, false })
                {
                    var study = SceneStudy.Of(iso.Root).WithReplications(full ? 2 : 1).WithSeed(1);
                    study.RunTime = 600;
                    if (full) { study.SeriesInterval = 100; study.RecordTimeline = true; }
                    var set = study.Run();
                    Assert.IsTrue(set.Runs.All(r => r.Error == null), set.Runs.Find(r => r.Error != null)?.Error);
                    var tables = ChartDefinition.Tables(set);
                    var asked = ChartQuestions.All.Where(q => ChartQuestions.Lack(q, tables) == null).ToList();
                    Assert.Greater(asked.Count, full ? 6 : 1);
                    var empty = new System.Collections.Generic.List<string>();
                    foreach (var q in asked)
                    {
                        var start = ChartBuilder.Build(ChartQuestions.Start(q, tables), tables);
                        if (start.IsEmpty || !string.IsNullOrEmpty(start.Message)) empty.Add(q.Name + " to begin with: " + start.Message);
                        if (q.Kind == ChartKind.States || q.Kind == ChartKind.Gantt || q.Kind == ChartKind.JobGantt || q.Kind == ChartKind.TaskGantt) continue;
                        foreach (var (value, _) in ChartQuestions.Values(tables, q.Kind))
                            foreach (string left in new[] { "Source A", "Machinists", "" })
                            {
                                var spec = ChartQuestions.Start(q, tables);
                                spec.Y = new ChartValue(value.Source, value.Name, value.Scope, left);
                                ChartQuestions.Settle(spec, tables);
                                var data = ChartBuilder.Build(spec, tables);
                                if (data.IsEmpty || !string.IsNullOrEmpty(data.Message)) empty.Add($"{q.Name}, {value.Scope}.{value.Name} after '{left}': {data.Message}");
                            }
                    }
                    Assert.IsEmpty(empty, string.Join("\n", empty.Take(10)));
                }
        }

        [Test]
        public void ANewChartShowsTheMetricOfTheResults()
        {
            var tables = ChartDefinition.Tables(Set("one", 10));
            var data = ChartBuilder.Build(ChartQuestions.Start(ChartQuestions.All[0], tables), tables);
            Assert.IsFalse(data.IsEmpty, data.Message);
        }

        [Test]
        public void AChartAssetFromShownResultsAndFromStoredSets()
        {
            var def = ScriptableObject.CreateInstance<ChartDefinition>();
            ResultsOutput.StoreOverride = System.IO.Path.GetFullPath($"Temp/simulean_chart_test_{System.Guid.NewGuid():N}.db");
            try
            {
                def.spec = new ChartQuery { Kind = ChartKind.Bar, Y = new ChartValue(ChartSource.Metric, "out") };
                var shown = def.Build(Set("one", 10), ResultsOutput.ProjectRoot);
                Assert.IsFalse(shown.IsEmpty, shown.Message);
                Assert.AreEqual(11.5, shown.Series[0].Values[0], 1e-9, "the mean of the shown runs");
                Assert.IsTrue(def.Build((ResultSet)null, ResultsOutput.ProjectRoot).IsEmpty, "no results: a message");

                var store = ResultsOutput.Store(ResultsOutput.ProjectRoot);
                int a = store.Save(Set("one", 10)), b = store.Save(Set("two", 20));
                def.source = ChartDataSource.StoredSets;
                Assert.IsTrue(def.Build((ResultSet)null, ResultsOutput.ProjectRoot).IsEmpty, "no set chosen: a message");
                def.storedSets.Add(a);
                def.storedSets.Add(b);
                var compared = def.Build((ResultSet)null, ResultsOutput.ProjectRoot);
                CollectionAssert.AreEqual(new[] { "one · A", "two · A" }, compared.Categories, "two stored sets side by side");
                Assert.AreEqual(21.5, compared.Series[0].Values[1], 1e-9);
            }
            finally
            {
                ResultsOutput.StoreOverride = null;
                Object.DestroyImmediate(def);
            }
        }

        [Test]
        public void AChartImageBecomesATextureTheRightWayUp()
        {
            var img = new ChartImage(4, 3, 0xFFFFFF);
            img.FillRect(0, 0, 4, 1, 0xFF0000);   // the top row red
            var tex = ChartTextures.ToTexture(img);
            try
            {
                Assert.AreEqual(new Color32(255, 0, 0, 255), (Color32)tex.GetPixel(0, 2), "Unity's top row (y = height − 1) is the image's first");
                Assert.AreEqual(new Color32(255, 255, 255, 255), (Color32)tex.GetPixel(0, 0));
            }
            finally { Object.DestroyImmediate(tex); }
        }
    }
}
