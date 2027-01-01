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
    [Timeout(600000)]   // ms: a scene runs its whole day in some: two minutes, more on a slow or busy computer (Unity's own limit is 180 s)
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
            => RunChecked(path, horizon, seed, replications, true, metrics);

        /// <summary>The same; with <paramref name="everyRun"/> false a station or a sink may stay empty in some run, not in all of them
        /// (destinations drawn at random: one of many may get nothing in a day).</summary>
        private static List<ResultRun> RunChecked(string path, double horizon, int seed, int replications, bool everyRun, params (string name, string metric)[] metrics)
            => RunChecked(path, horizon, seed, replications, everyRun, new string[0], metrics);

        /// <summary>The same; the stations and sinks <paramref name="unused"/> get nothing in this horizon, by design.</summary>
        private static List<ResultRun> RunChecked(string path, double horizon, int seed, int replications, bool everyRun, string[] unused, params (string name, string metric)[] metrics)
        {
            using (var iso = new IsolatedScene(path))
            {
                var study = SceneStudy.Of(iso.Root).WithSeed(seed).WithReplications(replications).WithRunTime(horizon);
                SimulationConfig cfg = study.Model;
                var checks = new List<(string name, string metric, string what)>();
                int i = 0;
                foreach (var e in cfg.Elements)
                {
                    if (unused.Contains(e.Name)) continue;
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
                    if (!everyRun) continue;
                    Assert.IsEmpty(checks.Where(c => !(r.Metrics[c.name] > 0)).Select(c => c.what), $"seed {r.Seed}: did not happen");
                }
                foreach (var c in checks)
                    Assert.Greater(runs.Sum(r => r.Metrics[c.name]), 0, c.what);
                return runs;
            }
        }

        private static double Mean(List<ResultRun> runs, string metric) => runs.Average(r => r.Metrics[metric]);

        [RequiresPack(SimuLeanPacks.Roads)]
        [Test]
        public void OrdersWaitForALorryOnTheImportedRoadsAsTheCardSays()
        {
            const string Scene = "Assets/SimuLean.Packs/Roads/Scenes/Road_Map.unity";
            var runs = RunChecked(Scene, 480, 1, 1000, ("wait", "Depot Stock.stay_avg"), ("busy", "team:Lorries.utilization"));
            Assert.AreEqual(12.2, Mean(runs, "wait"), 0.05, "an order's wait for a lorry, min (card)");
            Assert.AreEqual(0.84, Mean(runs, "busy"), 0.005, "the lorries' day (card)");
        }

        [RequiresPack(SimuLeanPacks.Roads)]
        [Test]
        public void LorriesCarryTheOrdersBetweenTheCitiesOfEuropeAsTheCardSays()
        {
            const string Scene = "Assets/SimuLean.Packs/Roads/Scenes/Europe_Stores.unity";
            var runs = RunChecked(Scene, 720, 1, 20, ("wait", "team:Lorries.request_wait_avg"), ("busy", "team:Lorries.utilization"),
                                  ("late", "team:Lorries.late_done"), ("due", "team:Lorries.due_done"), ("empty", "team:Lorries.distance_empty"), ("served", "team:Lorries.served"));
            Assert.AreEqual(9.4, Mean(runs, "wait"), 0.05, "an order's wait for a lorry, h (card)");
            Assert.AreEqual(0.88, Mean(runs, "busy"), 0.005, "the lorries' time at work (card)");
            Assert.AreEqual(21.8, runs.Average(r => 100 * r.Metrics["late"] / r.Metrics["due"]), 0.05, "orders after their two days, % (card)");
            Assert.AreEqual(829, runs.Average(r => r.Metrics["empty"] / r.Metrics["served"] / 1000), 0.5, "km without a load per order (card)");
        }

        [RequiresPack(SimuLeanPacks.Roads)]
        [Test]
        public void ThePlannerMakesTheRoundsOfTheShopsAsTheCardSays()
        {
            const string Scene = "Assets/SimuLean.Packs/Roads/Scenes/Shop_Rounds.unity";
            var runs = RunChecked(Scene, 1440, 1, 200, false, ("late", "model.kpi:late_orders"), ("km", "model.kpi:km"), ("work", "model.kpi:lorries_at_work"),
                                  ("loads", "team:Lorries.round_loads_avg"), ("outside", "team:Lorries.served_outside_plan"));
            Assert.AreEqual(0.5, 100 * Mean(runs, "late"), 0.05, "orders after their time, % (card)");
            Assert.AreEqual(883, Mean(runs, "km"), 0.5, "km a day (card)");
            Assert.AreEqual(3.0, Mean(runs, "work"), 0.05, "lorries at work (card)");
            Assert.AreEqual(2.6, Mean(runs, "loads"), 0.05, "orders a round (card)");
            Assert.AreEqual(0, Mean(runs, "outside"), "every order leaves by a plan");
        }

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
        [Test]
        public void TheFulfilmentCentreServesItsOrdersThroughItsLifts()
        {
            // the shift of the card; the lifts are teams that make rounds of up to two totes for one level
            var run = RunChecked(Showcases + "Fulfilment_Centre.unity", 18000, 201, 1, true,
                                 new[] { "PiecesDone", "Departed" },   // a tote with pieces left goes round again; no trailer leaves before 13:45
                                 ("orders", "model.kpi:orders_h"), ("up", "team:Lift In 1.rounds"), ("down", "team:Lift Out 1.rounds"),
                                 ("lift", "model.kpi:outlift_util"))[0];
            Assert.AreEqual(560, run.Metrics["orders"], 40, "orders an hour (card)");
            Assert.AreEqual(1100, run.Metrics["up"], 150, "rounds of an in-lift");
            Assert.AreEqual(1100, run.Metrics["down"], 150, "rounds of an out-lift");
            Assert.AreEqual(0.44, run.Metrics["lift"], 0.05, "the out-lifts at work");
        }

        [RequiresPack(SimuLeanPacks.Showcases)]
        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheAirportSendsEveryBagOfItsDayToItsFlight()
        {
            // the parties and the transfers are data; the store's lifts are teams that make rounds of up to two bags for one level
            // eight of the twelve desks of an island are open in the base; behind a closed one no bag is unloaded
            var closed = Enumerable.Range(0, 3).SelectMany(island => Enumerable.Range(8, 4).SelectMany(desk => new[] { $"Desk{island}_{desk}", $"Drop{island}_{desk}" }));
            // a train or a runner goes to the first stand with room, so the last ones stay without; no image waits past its limit;
            // the one flight of the second carousel has a single position
            var quiet = closed.Concat(new[] { "Dropped", "Couple10", "StandS3", "Gone S3", "HandedS1", "HandedS2", "HandedS3",
                                              "ByRunner S1", "ByRunner S2", "ByRunner S3" }).ToArray();
            var run = RunChecked(Showcases + "Airport_Baggage.unity", 1500, 1, 1, true, quiet,
                                 ("bags", "Cases.output"), ("transfers", "TransferCases.output"), ("stored", "Store.input"), ("back", "FromStore.input"),
                                 ("up", "team:InLift.served"), ("down", "team:OutLift.served"),
                                 ("runner", "model.kpi:by_runner"), ("missed", "model.kpi:missed"))[0];
            Assert.AreEqual(8223, run.Metrics["bags"], "bags checked in (card)");
            Assert.AreEqual(2020, run.Metrics["transfers"], "bags of transfers (card)");
            Assert.AreEqual(2504, run.Metrics["stored"], 100, "early bags in the store (card)");
            Assert.AreEqual(run.Metrics["stored"], run.Metrics["back"], "every stored bag comes out");
            Assert.AreEqual(run.Metrics["stored"], run.Metrics["up"], "up by a lift");
            Assert.AreEqual(run.Metrics["stored"], run.Metrics["down"], "and down by the other");
            Assert.AreEqual(16, run.Metrics["runner"], 10, "late bags by runner (card)");
            Assert.AreEqual(0, run.Metrics["missed"], "bags missed (card)");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheYardOfTheFourTemplatesBuildsItsShip()
        {
            // the times are data (no randomness): 24 sub-blocks, 16 of them panels of the line, 12 blocks, one ship
            var run = RunChecked("Assets/SimuLean.Packs/Shipbuilding/Scenes/Block_Process.unity", 433, 1, 1,
                                 ("ships", "Launch.input"), ("panels", "Web Mounting.output"), ("blocks", "Painting.output"),
                                 ("makespan", "model.makespan"), ("slipway", "Slipway.utilization"), ("wait", "Block Yard.stay_avg"),
                                 ("steel", "model.kpi:steel_erected"), ("starved", "model.kpi:slipway_wait"))[0];
            Assert.AreEqual(1387, run.Metrics["steel"], 1e-6, "the hull's steel, t (card)");
            Assert.AreEqual(38.7, run.Metrics["starved"], 0.05, "the slipway's wait for blocks, h (card)");
            Assert.AreEqual(1, run.Metrics["ships"], "ships launched (card)");
            Assert.AreEqual(34, run.Metrics["panels"], "panels of the line (card)");
            Assert.AreEqual(24, run.Metrics["blocks"], "blocks painted (card)");
            Assert.AreEqual(432.0, run.Metrics["makespan"], 0.05, "the ship's launch, h (card)");
            Assert.AreEqual(0.76, run.Metrics["slipway"], 0.005, "the slipway's time erecting (card)");
            Assert.AreEqual(8.05, run.Metrics["wait"], 0.05, "a block's wait before the slipway, h (card)");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheYardsChartsShowEachBlockAndTheErectionCurve()
        {
            using (var iso = new IsolatedScene("Assets/SimuLean.Packs/Shipbuilding/Scenes/Block_Process.unity"))
            {
                var charts = iso.Scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<UnityDashboard>(true)).Single().charts;
                var study = SceneStudy.Of(iso.Root).WithSeed(1).WithReplications(1).WithRunTime(433);
                study.RecordTimeline = true;
                study.SeriesInterval = 2;
                var set = study.Run();
                var blocks = charts.Single(c => c.spec.Kind == SimuLean.Results.Charts.ChartKind.JobGantt).Build(set, "");
                Assert.IsNull(blocks.Message);
                CollectionAssert.AreEqual(Enumerable.Range(1, 24).Select(i => $"Block {i}"), blocks.Categories, "a row per block, by its number");
                var steel = charts.Single(c => c.spec.Kind == SimuLean.Results.Charts.ChartKind.Line).Build(set, "");
                Assert.IsNull(steel.Message);
                var points = steel.Series.Single().Points;
                Assert.AreEqual(1387, points.Last().y, 1e-6, "the whole hull at the end");
                Assert.IsTrue(points.Zip(points.Skip(1), (a, b) => b.y >= a.y).All(up => up), "the curve only grows");
            }
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheSlipwayErectsItsTwelveBlocksAndLaunchesTheShip()
        {
            var run = RunChecked("Assets/SimuLean.Packs/Shipbuilding/Scenes/Block_Erection.unity", 1000, 1, 1,
                                 ("blocks", "Blocks.output"), ("ships", "Launch.input"), ("makespan", "model.makespan"),
                                 ("wait", "Block Yard.stay_avg"), ("most", "Block Yard.content_max"))[0];
            Assert.AreEqual(12, run.Metrics["blocks"], "blocks (card)");
            Assert.AreEqual(1, run.Metrics["ships"], "ships launched (card)");
            Assert.AreEqual(198.56, run.Metrics["makespan"], 0.1, "the hull's time on the slipway, h (card)");
            Assert.AreEqual(21.46, run.Metrics["wait"], 0.1, "a block's wait in the yard, h (card)");
            Assert.AreEqual(3, run.Metrics["most"], "the most blocks in the yard (card)");
        }

        [RequiresPack(SimuLeanPacks.Showcases)]
        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void AutomotivePlantBodiesRollAlongBodyInTheColourBankSortsFromAStockAndItsTeamsReachTheirPlaces()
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
                CollectionAssert.IsEmpty(OldGeometry.Of(iso.Root.scene), "its walk grid was baked with the plant as it stands");
                CollectionAssert.IsEmpty(WalkGridReach.ProblemsIn(iso.Root), "its teams reach every place they serve");
            }
            var run = RunChecked(Showcases + "Automotive_Plant.unity", 7200, 1, 1, ("ride", "Body In.stay_min"), ("pq", "Paint Queue.content_avg"),
                                 ("l0", "Paint Queue.lane_entries:0"), ("l3", "Paint Queue.lane_entries:3"))[0];
            Assert.GreaterOrEqual(run.Metrics["ride"], 59.9, "every body rides the 30 m conveyor at 0.5 m/s (about 60 s), never in zero time");
            Assert.Greater(run.Metrics["pq"], 3, "the colour bank holds a stock");
            Assert.Greater(run.Metrics["l3"], 0.5 * run.Metrics["l0"], "the nearest lane is used about as much as the farthest");
        }
    }
}
