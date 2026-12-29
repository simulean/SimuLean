using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>Labels on entry / exit and probability routing go from the scene to the engine.</summary>
    public class LabelsAndRoutingSceneTests
    {
        [Test]
        public void AStationsLabelsAndWeightsAreExtractedAndBuilt()
        {
            var go = new GameObject("HomeTest");
            try
            {
                var st = go.AddComponent<UnityMultiServer>();
                st.entryLabels = new List<string> { "reps = (reps ?? 0) + 1", " " };
                st.exitLabels = new List<string> { "t_out = now()" };
                st.outputStrategy.strategyType = OutputStrategyType.Probability;
                st.outputStrategy.weights = new List<float> { 0.9f, 0.1f };

                var config = SceneExtractor.ExtractElement(st);
                CollectionAssert.AreEqual(new[] { "reps = (reps ?? 0) + 1", " " }, config.Get<List<string>>("entryLabels"));
                CollectionAssert.AreEqual(new[] { "t_out = now()" }, config.Get<List<string>>("exitLabels"));
                Assert.AreEqual("Probability", config.Get<string>("outputStrategy.strategyType"));
                var weights = config.Get<double[]>("outputStrategy.weights");
                Assert.AreEqual(0.9, weights[0], 0.0, "0.9f is exported as 0.9");
                Assert.AreEqual(0.1, weights[1], 0.0);

                var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                model.BuildModel(new SimulationConfig { Elements = { config } });
                var built = model.Find("HomeTest");
                Assert.AreEqual(new[] { "reps" }, built.EntryLabels.Names);
                Assert.AreEqual(new[] { "t_out" }, built.ExitLabels.Names);
                Assert.IsInstanceOf<ProbabilityRoutingStrategy>(built.GetOutputStrategy());
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ARoutingTowardTheItemsDestinationIsSetInTheSceneAndBuilt()
        {
            var go = new GameObject("Junction");
            try
            {
                var q = go.AddComponent<UnityQueue>();
                q.outputStrategy.strategyType = OutputStrategyType.TowardDestination;
                q.outputStrategy.destinationLabel = "dock";
                q.outputStrategy.loadWeight = 0.1f;
                var config = SceneExtractor.ExtractElement(q);
                Assert.AreEqual(0.1, config.Get<double>("outputStrategy.loadWeight"), 0.0, "0.1f is exported as 0.1");

                TowardDestinationStrategy Built(ElementConfig c)
                {
                    var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                    model.BuildModel(new SimulationConfig
                    {
                        Elements = { c, new ElementConfig("near", "Sink", "near"), new ElementConfig("round", "Sink", "round") },
                        Connections = { new ConnectionConfig(c.Id, "near"), new ConnectionConfig(c.Id, "round") },
                    });
                    return model.Find("Junction").GetOutputStrategy() as TowardDestinationStrategy;
                }
                var waits = Built(config);
                Assert.IsNotNull(waits);
                Assert.AreEqual("dock", waits.DestinationLabel);
                Assert.AreEqual(0.1, waits.LoadWeight, 0.0);
                Assert.AreEqual(-1, waits.FallbackOutput);
                Assert.IsFalse(waits.RequireRoom);

                q.outputStrategy.requireRoom = true;
                q.outputStrategy.fallbackOutput = 1;
                var recirculates = Built(SceneExtractor.ExtractElement(q));
                Assert.IsTrue(recirculates.RequireRoom);
                Assert.AreEqual(1, recirculates.FallbackOutput);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void EveryRoutingOfTheEngineIsOfferedInTheScene()
        {
            var engine = typeof(SimulationConfig).Assembly.GetType("SimuLean.Serialization.HeadlessOutputStrategyType", throwOnError: true);
            CollectionAssert.AreEquivalent(System.Enum.GetNames(engine), System.Enum.GetNames(typeof(OutputStrategyType)));
        }

        [Test]
        public void ASourcesCreationLabelsAreRecordsExtractedAndBuilt()
        {
            var go = new GameObject("Orders");
            try
            {
                var src = go.AddComponent<UnitySource>();
                src.mode = SourceMode.InterArrival;
                src.createLabels = new List<string> { "sku = '007'", " ", "n = 007" };
                var config = SceneExtractor.ExtractElement(src);
                CollectionAssert.AreEqual(new[] { "sku = '007'", "n = 007" }, config.Get<List<string>>("createLabels"));

                var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                model.BuildModel(new SimulationConfig { Elements = { config } });
                var built = (InterArrivalSource)model.Find("Orders");
                Assert.AreEqual(new[] { "sku", "n" }, built.CreateLabels.Names);

                src.createLabels = new List<string> { "sku = 'A-07" };   // a bad record (unclosed text) fails the build naming the source
                var bad = SceneExtractor.ExtractElement(src);
                var ex = Assert.Catch(() => new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false)
                    .BuildModel(new SimulationConfig { Elements = { bad } }));
                StringAssert.Contains("Orders", ex.Message);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ACombinersEntryLabelsAndItemStatisticsAreExtractedAndBuilt()
        {
            // A Combiner has no admission (HasInput false), yet its items enter it: what is set on entry must reach the run.
            var go = new GameObject("Theatre");
            try
            {
                var cb = go.AddComponent<UnityCombiner>();
                cb.entryLabels = new List<string> { "t_in = now()" };
                cb.tallies = new List<string> { "ontime = 1" };
                cb.tallySplit = "seq";

                var config = SceneExtractor.ExtractElement(cb);
                CollectionAssert.AreEqual(new[] { "t_in = now()" }, config.Get<List<string>>("entryLabels"));
                CollectionAssert.AreEqual(new[] { "ontime = 1" }, config.Get<List<string>>("tallies"));
                Assert.AreEqual("seq", config.Get<string>("tallySplit"));

                var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                model.BuildModel(new SimulationConfig { Elements = { config } });
                Assert.AreEqual(new[] { "t_in" }, model.Find("Theatre").EntryLabels.Names);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void WithoutLabelsNothingIsExtracted()
        {
            var go = new GameObject("Plain");
            try
            {
                var config = SceneExtractor.ExtractElement(go.AddComponent<UnityQueue>());
                Assert.IsFalse(config.Has("entryLabels"));
                Assert.IsFalse(config.Has("exitLabels"));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
