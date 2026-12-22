using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Results;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The results of the example scenes that no other test checks by name each scene runs headless with a
    /// fixed seed (<see cref="SceneStudy"/>, as the SimuLean window does), without errors, deadlock or stall, every station
    /// processes items and every sink receives some; the numbers of the scene's card (seeded, or exact when every time is
    /// constant) are checked too.
    /// </summary>
    public class ExampleResultTests
    {
        private const string Healthcare = "Assets/SimuLean.Packs/Healthcare/Scenes/";
        private const string Showcases = "Assets/SimuLean.Packs/Showcases/Scenes/";

        // the element types that process items (a station); sources, queues, storage and transport are not checked
        private static readonly HashSet<string> Stations = new HashSet<string>
            { "MultiServer", "Combiner", "Separator", "PickingStation", "LineSideUnpacker", "ErectionDock" };

        /// <summary>Runs <paramref name="path"/> headless for <paramref name="horizon"/> (seeds <paramref name="seed"/>..),
        /// checks the smoke conditions on every run and returns the runs with the <paramref name="metrics"/> asked.</summary>
        private static List<ResultRun> RunChecked(string path, double horizon, int seed, int replications, params (string name, string metric)[] metrics)
        {
            using (var iso = new IsolatedScene(path))
            {
                var study = SceneStudy.Of(iso.Root).WithSeed(seed).WithReplications(replications).WithRunTime(horizon);
                SimulationConfig cfg = study.Model;
                var checks = new List<(string name, string metric, string what)>();
                int i = 0;
                foreach (var e in cfg.Elements)
                {
                    if (Stations.Contains(e.Type)) checks.Add(("station" + i++, e.Name + ".output", $"station {e.Name} processed items"));
                    else if (e.Type == "Sink") checks.Add(("sink" + i++, e.Name + ".input", $"sink {e.Name} received items"));
                }
                Assert.IsNotEmpty(checks, "the scene has stations and sinks");
                foreach (var c in checks) study.Metric(c.name, c.metric);
                study.Metric("deadlocked", "model.deadlocked").Metric("stalled", "model.stalled");
                foreach (var m in metrics) study.Metric(m.name, m.metric);

                var runs = study.Run().Runs;
                Assert.AreEqual(replications, runs.Count, "every replication ran");
                foreach (var r in runs)
                {
                    Assert.IsNull(r.Error, $"seed {r.Seed}: {r.Error}");
                    Assert.AreEqual(0, r.Metrics["deadlocked"], $"seed {r.Seed}: no deadlock");
                    Assert.AreEqual(0, r.Metrics["stalled"], $"seed {r.Seed}: no stall");
                    foreach (var c in checks)
                        Assert.Greater(r.Metrics[c.name], 0, $"seed {r.Seed}: {c.what}");
                }
                return runs;
            }
        }

        private static double Mean(List<ResultRun> runs, string metric) => runs.Average(r => r.Metrics[metric]);

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void TheWalkInClinicDischargesItsPatients()
        {
            // constant times: 156 patients in, 140 discharged in 1000 s (the two boxes are the bottleneck)
            var run = RunChecked(Healthcare + "Walk_In_Clinic.unity", 1000, 1, 1, ("in", "Arrivals.output"), ("out", "Discharge.input"))[0];
            Assert.AreEqual(156, run.Metrics["in"], "patients in (card)");
            Assert.AreEqual(140, run.Metrics["out"], "patients discharged (card)");
        }

        [RequiresPack(SimuLeanPacks.Showcases)]
        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheShipyardWorkshopBuildsItsBlock()
        {
            // the work orders' times are data (no randomness): 39 plates, 13 panels, 7 parts, 3 sub-blocks, one block
            var run = RunChecked(Showcases + "Shipyard_Block_Workshop.unity", 1000, 1, 1,
                                 ("plates", "Cut Plates.input"), ("panels", "Panel Park.input"), ("parts", "Part Park.input"),
                                 ("sub", "Sub-Block Park.input"), ("blocks", "Exit to Painting.input"), ("makespan", "model.makespan"))[0];
            Assert.AreEqual(39, run.Metrics["plates"], "plates cut (card)");
            Assert.AreEqual(13, run.Metrics["panels"], "panels (card)");
            Assert.AreEqual(7, run.Metrics["parts"], "parts (card)");
            Assert.AreEqual(3, run.Metrics["sub"], "sub-blocks (card)");
            Assert.AreEqual(1, run.Metrics["blocks"], "blocks finished (card)");
            Assert.AreEqual(390.62, run.Metrics["makespan"], 0.01, "the block's lead time, h (card)");
        }

        [RequiresPack(SimuLeanPacks.Showcases)]
        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void AutomotivePlantBodiesRollAlongBodyInAndTheColourBankSortsFromAStock()
        {
            using (var iso = new IsolatedScene(Showcases + "Automotive_Plant.unity"))
            {
                var cfg = SceneStudy.Of(iso.Root).Model;
                var bodyIn = cfg.Elements.Single(e => e.Name == "Body In");
                var lane = bodyIn.SettingsAs<LengthLimitedQueueSettings>();
                Assert.AreEqual("LengthLimitedQueue", bodyIn.Type, "Body In is a skid conveyor, not a plain queue");
                Assert.Greater(lane.Speed, 0, "it has a speed: a body takes time to reach Weld 1");
                Assert.IsTrue(lane.MoveUpAtSpeed, "its bodies roll up at the speed, as on the other rails");
                Assert.IsTrue(cfg.Connections.Any(c => c.SourceId == cfg.Elements.Single(e => e.Name == "Order Release").Id && c.TargetId == bodyIn.Id)
                              && cfg.Connections.Any(c => c.SourceId == bodyIn.Id && c.TargetId == cfg.Elements.Single(e => e.Name == "Weld 1").Id),
                              "Order Release → Body In → Weld 1");
                var bank = cfg.Elements.Single(e => e.Name == "Paint Queue").SettingsAs<ResequencingBufferSettings>();
                Assert.AreEqual(ResequencingReleaseRule.GroupRuns, bank.ReleaseRule, "the colour bank sorts by colour runs");
                Assert.Greater(bank.MinStock, 0, "it keeps a stock to sort from");
                Assert.IsTrue(bank.SpreadEmptyLanes, "an empty-lane choice spreads over the lanes");
            }
            var run = RunChecked(Showcases + "Automotive_Plant.unity", 7200, 1, 1, ("ride", "Body In.stay_min"), ("pq", "Paint Queue.content_avg"),
                                 ("l0", "Paint Queue.lane_entries:0"), ("l3", "Paint Queue.lane_entries:3"))[0];
            Assert.GreaterOrEqual(run.Metrics["ride"], 59.9, "every body rides the 30 m conveyor at 0.5 m/s (about 60 s), never in zero time");
            Assert.Greater(run.Metrics["pq"], 3, "the colour bank holds a stock");
            Assert.Greater(run.Metrics["l3"], 0.5 * run.Metrics["l0"], "the nearest lane is used about as much as the farthest");
        }
    }
}
