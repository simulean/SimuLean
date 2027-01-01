using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using SimuLean.Optimization;
using SimuLean.Optimization.Evaluator;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The scene's parameters / metrics (<see cref="ParameterSpec"/>, <see cref="MetricSpec"/>) become a
    /// <see cref="SimulationObjective"/> over the extracted model, which any algorithm optimises; the Optimizer
    /// component validates its set-up.
    /// </summary>
    public class OptimizerSceneTests
    {
        /// <summary>A saved key the current options do not offer is kept (the inspector replaced it with
        /// the first option); a new parameter takes the first option.</summary>
        [Test]
        public void ASavedKeyNotOfferedNowIsKept()
        {
            var options = new List<ParameterInfo> { new ParameterInfo { Key = "capacity" }, new ParameterInfo { Key = "normalMean" } };
            Assert.AreEqual(1, SimuLean.Optimization.Editor.SpecGUI.SelectedOption("normalMean", options));
            Assert.AreEqual(-1, SimuLean.Optimization.Editor.SpecGUI.SelectedOption("delayStrategy.uniformMin", options), "kept, shown as not offered");
            Assert.AreEqual(0, SimuLean.Optimization.Editor.SpecGUI.SelectedOption("", options), "a new parameter: the first option");
        }

        /// <summary>When every candidate failed (a metric typo), the result set keeps the history and the
        /// candidates' errors instead of failing on the re-run of a "best" that never ran.</summary>
        [Test]
        public void AFailedBestStillGivesTheResultSet()
        {
            var config = SimuLean.Testing.ReferenceModels.MultiServer3();
            var objective = new SimulationObjective(config,
                new ModelParameter[] { ConfigParameter.Of(config, ParameterScope.Element, "ms", "capacity", 1, 3) },
                new[] { new ModelMetric("out", MetricScope.Element, "no_such_element", "input") }, "out") { RunTime = 100 };
            var r = OptimizationEngine.Run(objective.BuildSpace(), objective, new RandomSearch { Samples = 3 }, new OptimizationSettings { Seed = 1 });
            Assert.IsNotNull(r.BestEvaluation?.Error, "every candidate failed");
            SimuLean.Results.ResultSet set = null;
            Assert.DoesNotThrow(() => set = Optimizer.BuildResultSet(r, objective, "out", null, System.DateTime.Now));
            Assert.AreEqual(0, set.Runs.Count, "no re-run of a failed best");
            Assert.IsTrue(set.Extra.Exists(t => t.Name == "history"), "the history is kept");
        }

        /// <summary>A search that minimises finds the least, and shows the fitness as it was written, not as the algorithm saw it.</summary>
        [Test]
        public void ASearchThatMinimisesKeepsTheFitnessAsWritten()
        {
            var config = SimuLean.Testing.ReferenceModels.MultiServer3();
            SimulationObjective Objective(string fitness) => new SimulationObjective(config,
                new ModelParameter[] { ConfigParameter.Of(config, ParameterScope.Element, "ms", "capacity", 1, 3) },
                new[] { new ModelMetric("load", MetricScope.Element, "ms", "utilization") }, fitness) { RunTime = 100 };
            var objective = Objective("-(load)");
            var r = OptimizationEngine.Run(objective.BuildSpace(), objective, new EveryCombination(), new OptimizationSettings { Seed = 1 });
            var set = Optimizer.BuildResultSet(r, objective, "load", null, System.DateTime.Now, minimise: true);
            Assert.IsTrue(StudySpec.Minimises(set));
            Assert.AreEqual(3, set.Candidates.Count);
            foreach (var c in set.Candidates) Assert.AreEqual(c.Metrics["load"], c.Fitness, 1e-12, "as written");
            double least = System.Linq.Enumerable.Min(set.Candidates, c => c.Fitness);
            Assert.Less(least, System.Linq.Enumerable.Max(set.Candidates, c => c.Fitness), "the candidates differ");
            Assert.AreEqual(least, double.Parse(set.Metadata.Find(m => m.Key == "best_fitness").Value, System.Globalization.CultureInfo.InvariantCulture), 1e-12);
            var first = (Dictionary<string, object>)((List<object>)StudySpec.OptimizationExtras(set, 3, true)["candidates"])[0];
            Assert.AreEqual(least, System.Convert.ToDouble(first["fitness"]), 1e-12, "the best comes first");
        }

        /// <summary>A comparison is published as the best search with a row for each algorithm, the best first, as the fitness was written.</summary>
        [Test]
        public void AComparisonOfAlgorithmsGivesTheBestSearchAndARowForEach()
        {
            var config = SimuLean.Testing.ReferenceModels.MultiServer3();
            var objective = new SimulationObjective(config,
                new ModelParameter[] { ConfigParameter.Of(config, ParameterScope.Element, "ms", "capacity", 1, 9) },
                new[] { new ModelMetric("load", MetricScope.Element, "ms", "utilization") }, "-(load)") { RunTime = 100 };
            var setup = new Optimizer.Setup
            {
                Objective = objective, Space = objective.BuildSpace(), Fitness = "load", Minimise = true, SearchesOfEach = 2,
                Algorithm = new RandomSearchSettings { samples = 3 }, Settings = new OptimizationSettings { Seed = 1 },
                CompareWith = { new EveryCombinationSettings(), new RandomSearchSettings { samples = 200, batchSize = 1 } },
            };
            CollectionAssert.AreEqual(new[] { "Random search", "Every combination", "Random search (2)" }, setup.Rivals().ConvertAll(r => r.Name));
            StringAssert.Contains("3 algorithms in 5 searches of up to 3 candidates", setup.Notes()[0]);
            var (result, set, error) = setup.Run(null, default);
            Assert.IsNull(error);
            Assert.AreEqual(3, result.Evaluations, "what the shortest plans");
            var rows = set.Extra.Find(t => t.Name == AlgorithmComparison.SummaryTable).Rows;
            Assert.AreEqual(3, rows.Count);
            double best = double.Parse(set.Metadata.Find(m => m.Key == "best_fitness").Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(best, System.Linq.Enumerable.Min(rows, r => (double)r[3]), 1e-12, "the least of all is the best");
            Assert.LessOrEqual((double)rows[0][2], (double)rows[2][2], "the best on average first");
            Assert.Greater(best, 0, "as written");
            Assert.AreEqual(3, ((List<object>)StudySpec.OptimizationExtras(set, 1, false)["algorithms"]).Count);
        }

        /// <summary>The algorithms added in the form are the ones it is compared with, each with its own settings.</summary>
        [Test]
        public void AnAlgorithmIsAddedToTheComparisonWithItsOwnSettings()
        {
            var go = new GameObject("Search");
            try
            {
                var opt = go.AddComponent<Optimizer>();
                var so = new SerializedObject(opt);
                SimuLean.Optimization.Editor.OptimizerEditor.AddRival(so, typeof(TabuSearchSettings));
                SimuLean.Optimization.Editor.OptimizerEditor.AddRival(so, typeof(TabuSearchSettings));
                Assert.AreEqual(2, opt.CompareWith.Count);
                Assert.AreNotSame(opt.CompareWith[0], opt.CompareWith[1]);
                Assert.IsInstanceOf<TabuSearchSettings>(opt.CompareWith[1]);
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>A new search looks for the lowest; one saved before there was a goal has no such field, and goes on looking for the highest.</summary>
        [Test]
        public void ANewSearchMinimisesAndOneSavedWithoutAGoalMaximises()
        {
            const string Saved = "Assets/__SavedSearchTest__.prefab";
            var go = new GameObject("Search");
            try
            {
                Assert.IsTrue(go.AddComponent<Optimizer>().Minimise);
                PrefabUtility.SaveAsPrefabAsset(go, Saved);
                string text = System.IO.File.ReadAllText(Saved);
                StringAssert.Contains("  minimise: 1", text);
                System.IO.File.WriteAllText(Saved, System.Text.RegularExpressions.Regex.Replace(text, @"  minimise: 1\r?\n", ""));
                AssetDatabase.ImportAsset(Saved, ImportAssetOptions.ForceUpdate);
                Assert.IsFalse(AssetDatabase.LoadAssetAtPath<GameObject>(Saved).GetComponent<Optimizer>().Minimise);
            }
            finally { Object.DestroyImmediate(go); AssetDatabase.DeleteAsset(Saved); }
        }

        /// <summary>What is missing is said together, not one thing for each press of the button.</summary>
        [Test]
        public void ValidateSaysAllThatIsMissingAtOnce()
        {
            var go = new GameObject("Search");
            try
            {
                var opt = go.AddComponent<Optimizer>();
                string problem = opt.Validate();
                StringAssert.Contains("parameter", problem);
                StringAssert.Contains("metric", problem);
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>A search starts from the experiment's parameters and metrics, each number with a range around its present
        /// value, and an experiment from a search's; what a list has already is left alone, and the two stay apart.</summary>
        [Test]
        public void ASearchAndAnExperimentStartFromEachOther()
        {
            var made = new List<GameObject>();
            T Make<T>(string n) where T : Component { made.Add(new GameObject(n)); return made[made.Count - 1].AddComponent<T>(); }
            try
            {
                var station = Make<UnityMultiServer>("Station");
                station.capacity = 40;
                var experiment = Make<SimuLean.Experimentation.Controller.Experimenter>("Experiment");
                experiment.Parameters.Add(new ParameterSpec { name = "slots", element = station, key = "capacity" });
                experiment.Metrics.Add(new MetricSpec { name = "busy", scope = MetricScope.Element, element = station, statistic = "utilization" });
                var search = Make<Optimizer>("Search");
                search.Metrics.Add(new MetricSpec { name = "mine", scope = MetricScope.Element, element = station, statistic = "input" });

                SimuLean.Experimentation.Editor.ExperimenterWindow.TakeFrom(experiment, search);
                Assert.AreEqual(1, search.Parameters.Count);
                var taken = search.Parameters[0];
                Assert.AreEqual("slots", taken.name);
                Assert.AreSame(station, taken.element);
                Assert.AreEqual("mine", new SerializedObject(search).FindProperty("fitness").stringValue, "what it looks for: the first metric there is");
                Assert.AreEqual((taken.Info().Min, taken.Info().Max), (taken.min, taken.max), "around the present value");
                Assert.AreEqual("mine", search.Metrics[0].name, "a list with something in it is left alone");
                taken.name = "other";
                Assert.AreEqual("slots", experiment.Parameters[0].name, "a copy");

                var second = Make<SimuLean.Experimentation.Controller.Experimenter>("Second");
                SimuLean.Experimentation.Editor.ExperimenterWindow.TakeFrom(search, second);
                Assert.AreEqual("other", second.Parameters[0].name);
                Assert.AreEqual("mine", second.Metrics[0].name);
            }
            finally { foreach (var go in made) Object.DestroyImmediate(go); }
        }

        [Test]
        public void ASearchThatTakesAMetricWithSpacesLooksForItsWord()
        {
            var made = new List<GameObject>();
            try
            {
                var experiment = new GameObject("Experiment"); made.Add(experiment);
                var search = new GameObject("Search"); made.Add(search);
                experiment.AddComponent<SimuLean.Experimentation.Controller.Experimenter>().Metrics.Add(new MetricSpec { name = "Mean wait", scope = MetricScope.Model, statistic = "end_time" });
                var optimizer = search.AddComponent<Optimizer>();
                SimuLean.Experimentation.Editor.ExperimenterWindow.TakeFrom(experiment.GetComponent<SimuLean.Experimentation.Controller.Experimenter>(), optimizer);
                Assert.AreEqual("Mean wait", optimizer.Metrics[0].name);
                Assert.AreEqual("Mean_wait", new SerializedObject(optimizer).FindProperty("fitness").stringValue);
            }
            finally { foreach (var go in made) Object.DestroyImmediate(go); }
        }

        /// <summary>A search whose candidates all have the same fitness found nothing, and is told so.</summary>
        [Test]
        public void ASearchThatTellsNothingApartIsKnown()
        {
            var config = SimuLean.Testing.ReferenceModels.MultiServer3();
            OptimizationResult Search(string fitness)
            {
                var objective = new SimulationObjective(config,
                    new ModelParameter[] { ConfigParameter.Of(config, ParameterScope.Element, "ms", "capacity", 1, 3) },
                    new[] { new ModelMetric("busy", MetricScope.Element, "ms", "utilization") }, fitness) { RunTime = 200 };
                return OptimizationEngine.Run(objective.BuildSpace(), objective, new EveryCombination(), new OptimizationSettings { Seed = 1 });
            }
            var alike = Search("0 * busy");
            Assert.AreEqual(3, alike.Candidates.Count, "each combination once");
            Assert.IsTrue(Optimizer.AllAlike(alike));
            Assert.IsFalse(Optimizer.AllAlike(Search("busy")));
        }

        [Test]
        public void SceneSpecsBecomeAnOptimisationProblem()
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var scene = !string.IsNullOrEmpty(active.path) ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            var root = new GameObject("Model");
            try
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                T Make<T>(string n) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(root.transform);
                    return go.AddComponent<T>();
                }
                var src = Make<UnitySource>("Src");
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1.0 };
                var server = Make<UnityMultiServer>("Server");
                server.capacity = 1;
                server.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Uniform, uniformMin = 1.0, uniformMax = 3.0 };
                var sink = Make<UnitySink>("Sink");
                src.nextElements = new List<SElement> { server };
                server.nextElements = new List<SElement> { sink };

                var servers = new ParameterSpec { name = "servers", target = ParameterTarget.Element, element = server, key = "capacity", min = 1, max = 4 };
                Assert.IsNotNull(servers.Info(), "the catalog offers the server count");
                Assert.AreEqual(VariableKind.Integer, servers.Info().Kind);
                var throughput = new MetricSpec { name = "throughput", scope = MetricScope.Element, element = sink, statistic = "input" };

                var config = SceneExtractor.Extract(root).Config;
                var objective = new SimulationObjective(config, new List<ModelParameter> { servers.ToModelParameter(config) },
                    new List<ModelMetric> { throughput.ToModelMetric() }, "throughput - 60 * servers") { RunTime = 500, BaseSeed = 3 };
                var space = objective.BuildSpace();

                // exhaustive reference
                double bestExhaustive = double.MinValue; double bestServers = 0;
                for (int k = 1; k <= 4; k++)
                {
                    var c = new Candidate(space); c.SetNumber(0, k);
                    double f = objective.Evaluate(c).Fitness;
                    if (f > bestExhaustive) { bestExhaustive = f; bestServers = k; }
                }
                var result = OptimizationEngine.Run(space, objective, new RandomSearch { Samples = 40, BatchSize = 8 },
                    new OptimizationSettings { Seed = 5, Parallelism = 2 });
                Assert.AreEqual(bestServers, result.Best.Number(0), "the optimiser finds the exhaustive optimum");
                Assert.AreEqual(bestExhaustive, result.BestEvaluation.Fitness, 1e-9);
                Assert.AreEqual(1, config.Elements.Find(e => e.Name == "Server").Get<int>("capacity", 0), "the scene's model is not changed");

                // the component validates its set-up
                var opt = root.AddComponent<Optimizer>();
                var so = new SerializedObject(opt);
                so.FindProperty("modelRoot").objectReferenceValue = root;
                so.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsNotNull(opt.Validate(), "no parameter yet");
                opt.Parameters.Add(servers);
                opt.Metrics.Add(throughput);
                StringAssert.Contains("fitness", opt.Validate(), "nothing to look for yet");
                so.Update();
                so.FindProperty("fitness").stringValue = "throughput";
                so.ApplyModifiedPropertiesWithoutUndo();
                var notes = new List<string>();
                Assert.IsNull(opt.Validate(notes));
                Assert.IsTrue(notes.Exists(n => n.Contains("4 candidates")), "how many it will try: " + string.Join(" | ", notes));
                so.Update();
                so.FindProperty("algorithm").managedReferenceValue = new EveryCombinationSettings();
                so.FindProperty("maxEvaluations").intValue = 2;
                so.ApplyModifiedPropertiesWithoutUndo();
                notes.Clear();
                Assert.IsNull(opt.Validate(notes));
                Assert.IsTrue(notes.Exists(n => n.Contains("Only the first 2 of 4")), "what the limit leaves out: " + string.Join(" | ", notes));
                opt.Parameters.Add(new ParameterSpec { target = ParameterTarget.Element, element = sink, key = "capacity" });
                StringAssert.Contains("has no parameter", opt.Validate());

                // the type of a distribution among those given, with the keys of the types
                opt.Parameters.RemoveAt(1);
                opt.Parameters.Add(new ParameterSpec { name = "type", target = ParameterTarget.Element, element = server, key = "delayStrategy.strategyType", texts = new List<string> { "Uniform", "Constant" } });
                StringAssert.Contains("Constant needs constantValue", opt.Validate());
                opt.Parameters.Add(new ParameterSpec { name = "time", target = ParameterTarget.Element, element = server, key = "delayStrategy.constantValue", min = 1, max = 3 });
                Assert.IsNull(opt.Validate());
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (scene != active) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
