using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Testing;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The out-of-editor runner from the editor the same study run in the editor (Unity's Mono) and
    /// in the runner (.NET, <see cref="ExternalRunner"/>) gives the same result set — every run's metrics, every object's
    /// statistics and the time series. Measured: the event sequences are the same (every statistic bit for bit);
    /// a value derived by floating-point arithmetic may differ in its last bit (one time-series point of operator_pool,
    /// 1 ulp), so a relative difference up to 1e-12 is accepted. Inconclusive when this machine has no runner yet (it is
    /// built on first use when the project has the runner's sources and a .NET 10 SDK); SimuLeanTestRunner builds it
    /// before a run that includes these tests, and reports a runner that cannot be built as a failure.
    /// </summary>
    public class ExternalRunnerTests
    {
        // the EditMode runner waits for the build before it starts; a batch run has nothing else to do meanwhile
        [OneTimeSetUp]
        public void WaitForTheRunnerInABatchRun()
        {
            if (Application.isBatchMode) ExternalRunner.EnsureBuilt().Wait(System.TimeSpan.FromMinutes(4));
        }

        static IEnumerable<string> Models() => new[] { "basic_line", "operator_pool", "downtime_mtbf", "transport", "storage_stock_list_pull", "shuttle_line" };

        static ExternalRunner.Executor Runner()
        {
            var executor = ExternalRunner.Prepare(force: true);
            if (executor.RunnerPath == null) Assert.Inconclusive("No runner on this machine yet: " + executor.Note);
            return executor;
        }

        [Test]
        public void TheRunnersLineOffersToGetItOnlyWhenItIsMissing()
        {
            foreach (ExternalRunner.RunnerState state in System.Enum.GetValues(typeof(ExternalRunner.RunnerState)))
            {
                Assert.IsNotEmpty(RunnerGUI.Text(state, null, null, out string button), state.ToString());
                Assert.AreEqual(state == ExternalRunner.RunnerState.CanDownload ? "Download"
                                : state == ExternalRunner.RunnerState.CanBuild ? "Build" : null, button, state.ToString());
            }
            StringAssert.Contains("the last attempt failed", RunnerGUI.Text(ExternalRunner.RunnerState.CanDownload, "HTTP 404", null, out _));
            StringAssert.Contains("12 MB", RunnerGUI.Text(ExternalRunner.RunnerState.Preparing, null, "Downloading — 12 MB of 40 MB", out _));
        }

        // the runner gets ready beside the editor's thread: also between a window's layout and its repaint
        private sealed class LineWindow : EditorWindow
        {
            public Exception Error;
            public int Repaints;

            private void OnGUI()
            {
                bool layout = Event.current.type == EventType.Layout;
                if (Event.current.type == EventType.Repaint) Repaints++;
                try { RunnerGUI.Draw(layout ? ExternalRunner.RunnerState.Preparing : ExternalRunner.RunnerState.CanBuild, null, "being built"); }
                catch (Exception e) when (!(e is ExitGUIException)) { Error = e; }
            }
        }

        [Test]
        public void TheRunnersLineStandsAChangeOfStateInTheMiddleOfItsDrawing()
        {
            var w = ScriptableObject.CreateInstance<LineWindow>();
            try
            {
                w.ShowPopup();
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object view = typeof(EditorWindow).GetField("m_Parent", any)?.GetValue(w);
                var repaint = view?.GetType().GetMethod("RepaintImmediately", any, null, Type.EmptyTypes, null);
                if (repaint == null) Assert.Inconclusive("this Unity has no immediate repaint of a window");
                repaint.Invoke(view, null);
                if (w.Repaints == 0) Assert.Inconclusive("nothing is drawn in this run");
                Assert.IsNull(w.Error);
            }
            finally { w.Close(); }
        }

        [Test]
        public void AskingForTheRunnersStateStartsNothing()
        {
            bool before = ExternalRunner.Preparing(out _, out _, out _);
            var state = ExternalRunner.State(out _);
            for (int i = 0; i < 600 && state == ExternalRunner.RunnerState.Checking; i++)
            {
                System.Threading.Thread.Sleep(50);
                state = ExternalRunner.State(out _);
            }
            Assert.AreNotEqual(ExternalRunner.RunnerState.Checking, state, "the look at the runner ends");
            if (!before) Assert.IsFalse(ExternalRunner.Preparing(out _, out _, out _), "the look downloads and builds nothing");
        }

        [Test]
        public void TheLayoutsOfAStudyRunOutsideAsInTheEditor()
        {
            // the second layout has a buffer more, at the end
            var second = ReferenceModels.MultiServer3();
            var buffer = second.Clone().Elements.First(e => e.Name == "q");
            buffer.Id = buffer.Name = "q2";
            second.Elements.Add(buffer);
            string station = second.Elements.First(e => e.Name == "ms").Id;
            foreach (var c in second.Connections.Where(c => c.SourceId == station)) c.SourceId = "q2";
            second.Connections.Add(new SimuLean.Serialization.ConnectionConfig { SourceId = station, TargetId = "q2", ConnectionType = "General" });
            var study = new Study(ReferenceModels.MultiServer3()) { Threads = 2, RunTime = 400 }.WithReplications(3).WithSeed(11).Layout("Two buffers", second);
            study.Metric("out", "ms.output").Metric("wait", "q.stay_avg").Metric("late", "q2.stay_avg").Factor(Study.LayoutFactor, Study.BaseLayout, "Two buffers");
            var executor = Runner();
            var inEditor = study.Run();
            var outside = executor.Run(study);
            Assert.AreEqual("runner", executor.RanIn, executor.Note);
            Assert.AreEqual(6, outside.Runs.Count);
            for (int i = 0; i < 6; i++)
            {
                var a = inEditor.Runs[i].Metrics;
                var b = outside.Runs[i].Metrics;
                CollectionAssert.AreEquivalent(a.Keys, b.Keys, "a layout without the buffer has no number for it");
                foreach (var kv in a) Assert.IsTrue(Same(kv.Value, b[kv.Key]), $"{inEditor.Runs[i].Id} {kv.Key}: {kv.Value:R} / {b[kv.Key]:R}");
            }
            Assert.IsFalse(outside.Runs[0].Metrics.ContainsKey("late"));
            Assert.IsTrue(outside.Runs[3].Metrics.ContainsKey("late"));
        }

        [TestCaseSource(nameof(Models))]
        public void TheRunnerGivesTheEditorsResultsBitForBit(string name)
        {
            var model = ReferenceModels.All().First(m => m.Key == name).Value;
            var study = new Study(model) { Threads = 2, SeriesInterval = model.MaxSimulationTime / 20 }.WithReplications(3).WithSeed(11);
            study.Metric("end", "model.end_time");
            var batch = study.Batch();
            var inEditor = batch.Run();
            var executor = Runner();
            var outside = executor.Run(StudyBatch.Deserialize(StudyBatch.Serialize(batch)));
            Assert.AreEqual("runner", executor.RanIn, executor.Note);

            Assert.AreEqual(inEditor.Runs.Count, outside.Runs.Count, "runs");
            var differences = new List<string>();
            for (int i = 0; i < inEditor.Runs.Count; i++)
            {
                var a = inEditor.Runs[i];
                var b = outside.Runs[i];
                Assert.AreEqual(a.Id, b.Id, "the same runs in the same order");
                foreach (var kv in a.Metrics)
                    if (!b.Metrics.TryGetValue(kv.Key, out double v) || !Same(kv.Value, v)) differences.Add($"{a.Id} {kv.Key}: {kv.Value:R} / {v:R}");
                foreach (var o in a.Results.Objects)
                {
                    var p = b.Results.Find(o.Scope, o.Id);
                    if (p == null) { differences.Add($"{a.Id} {o.Scope}:{o.Id} missing"); continue; }
                    foreach (var st in o.Metrics)
                        if (!p.TryGet(st.Key, out double v) || !Same(st.Value, v)) differences.Add($"{a.Id} {o.Name}.{st.Key}: {st.Value:R} / {v:R}");
                }
                for (int s = 0; s < a.Results.Series.Count; s++)
                {
                    var sa = a.Results.Series[s];
                    var sb = b.Results.Series[s];
                    if (sa.Name != sb.Name || sa.Metric != sb.Metric || sa.Values.Count != sb.Values.Count) { differences.Add($"{a.Id} series {sa.Name}.{sa.Metric}"); continue; }
                    for (int k = 0; k < sa.Values.Count; k++)
                        if (!Same(sa.Times[k], sb.Times[k]) || !Same(sa.Values[k], sb.Values[k]))
                            differences.Add($"{a.Id} series {sa.Name}.{sa.Metric}[{k}]: {sa.Values[k]:R} / {sb.Values[k]:R}");
                }
            }
            Assert.IsEmpty(differences, $"{differences.Count} values differ between the editor and the runner:\n" + string.Join("\n", differences.Take(20)));
        }

        [Test]
        public void NonAsciiNamesComeBackFromTheRunnerIntact()
        {
            var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
            const string name = "Café · → ×";
            model.Elements.Last().Name = name;   // connections go by id: a new name is enough
            var study = new Study(model) { Threads = 1 }.WithReplications(1).WithSeed(1);
            study.Metric("end", "model.end_time");
            var executor = Runner();
            var outside = executor.Run(StudyBatch.Deserialize(StudyBatch.Serialize(study.Batch())));
            Assert.AreEqual("runner", executor.RanIn, executor.Note);
            CollectionAssert.Contains(outside.Runs[0].Results.Objects.Select(o => o.Name).ToList(), name,
                                      "the runner's console code page must not garble the names on their way back");
        }

        // bit for bit (NaN = NaN), or a last-bit difference of floating-point arithmetic (Mono / CoreCLR)
        private static bool Same(double a, double b) => a.Equals(b) || System.Math.Abs(a - b) <= 1e-12 * System.Math.Max(System.Math.Abs(a), System.Math.Abs(b));

        [Test]
        public void AnOptimisationThroughTheRunnerMakesTheSameSearch()
        {
            SimulationObjective Objective() => new SimulationObjective(ReferenceModels.ResourceSharedTeam(),
                new ModelParameter[] { ConfigParameter.Of(ReferenceModels.ResourceSharedTeam(), ParameterScope.Team, "team", ModelParameterCatalog.TeamMembers, 1, 6) },
                new[] { new ModelMetric("done", MetricScope.Element, "sink", "input"), new ModelMetric("ops", MetricScope.Team, "team", "members") },
                "done - 100 * ops") { Replications = 2, RunTime = 800 };
            OptimizationSettings Settings() => new OptimizationSettings { MaxEvaluations = 16, Parallelism = 2, Seed = 3 };
            var classic = OptimizationEngine.Run(Objective().BuildSpace(), Objective(), new GeneticOptimizer { PopulationSize = 6, Generations = 3 }, Settings());
            var executor = Runner();
            var objective = Objective();
            var outside = OptimizationEngine.Run(objective.BuildSpace(), new BatchedObjective(objective, (b, t) => executor.Run(b, t)),
                                                new GeneticOptimizer { PopulationSize = 6, Generations = 3 }, Settings());
            Assert.AreEqual("runner", executor.RanIn, executor.Note);
            Assert.AreEqual(classic.Candidates.Count, outside.Candidates.Count, "evaluations");
            for (int i = 0; i < classic.Candidates.Count; i++)
            {
                var a = classic.Candidates[i];
                var b = outside.Candidates[i];
                CollectionAssert.AreEqual(a.Values, b.Values, $"candidate {i}: the same search");
                Assert.IsTrue(Same(a.Evaluation.Fitness, b.Evaluation.Fitness), $"candidate {i}: fitness {a.Evaluation.Fitness:R} / {b.Evaluation.Fitness:R}");
            }
        }

        [Test]
        public void TheClocksRunHeadlessGivesTheSameRunOutside()
        {
            var config = ReferenceModels.All().First(m => m.Key == "operator_pool").Value.Clone();
            config.UseFixedSeed = true;
            config.Seed = 21;
            var executor = Runner();
            var inEditor = HeadlessSceneRun.Start(config, 50, true, new ExternalRunner.Executor());
            var outside = HeadlessSceneRun.Start(config, 50, true, executor);
            Assert.IsTrue(System.Threading.Tasks.Task.WaitAll(new[] { inEditor.Completion, outside.Completion }, System.TimeSpan.FromSeconds(60)),
                          "both runs end within 60 s");
            Assert.AreEqual(HeadlessSceneRun.RunState.Finished, inEditor.State, inEditor.Error?.Message);
            Assert.AreEqual(HeadlessSceneRun.RunState.Finished, outside.State, outside.Error?.Message);
            Assert.AreEqual("editor", inEditor.RanIn);
            StringAssert.StartsWith("runner", outside.RanIn);
            foreach (var o in inEditor.Results.Objects)
            {
                var p = outside.Results.Find(o.Scope, o.Id);
                Assert.IsNotNull(p, o.Id);
                foreach (var st in o.Metrics)
                    Assert.IsTrue(p.TryGet(st.Key, out double v) && Same(st.Value, v), $"{o.Name}.{st.Key}: {st.Value:R} / {v:R}");
            }
            Assert.AreEqual(inEditor.Results.Series.Count, outside.Results.Series.Count, "series");
            Assert.AreEqual(inEditor.Results.Timeline.Count, outside.Results.Timeline.Count, "timeline");
            Assert.AreEqual(21, outside.Results.Info.Seed, "the model's seed");
        }

        [Test]
        public void TheRunnerAnswersWithTheEditorsEngine()
        {
            // the runner found may be the one built here (Library/SimuLeanRunner/<fingerprint>/) or the release's shipped
            // one (SimuLeanRunner/<rid>/): either way it reports the editor's engine
            var executor = Runner();
            string engine = ExternalRunner.VersionOf(executor.RunnerPath, out string error);
            Assert.AreEqual(ExternalRunner.Fingerprint(ResultsOutput.ProjectRoot), engine, "the runner of this engine version: " + (error ?? executor.RunnerPath));
        }
    }
}
