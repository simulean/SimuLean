using System;
using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Results;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The wait of the long-job status commands, optimisation and
    /// diagnosis through the MCP commands. Each test builds its model in a scene of its own, closed at the end.
    /// </summary>
    public class AgentJobsCommandsTests : SceneTestFixture
    {
        private const string Root = "JobsModel";
        protected override string RootName => Root;

        [SetUp]
        public void SetUp()
        {
            ResultsOutput.StoreOverride = System.IO.Path.GetFullPath($"Temp/simulean_store_test_{Guid.NewGuid():N}.db");
        }

        [TearDown]
        public void TearDown()
        {
            ResultsOutput.StoreOverride = null;
        }

        private static JObject J(object answer) => (JObject)answer;

        /// <summary>Source (every 1) → Queue → Multi-Server (<paramref name="service"/>) → Sink.</summary>
        private static void Line(string p, double service)
        {
            SimuLeanCommands.AddElement("UnitySource", p + "Src", 0, 0, 0, Root);
            SimuLeanCommands.AddElement("UnityQueue", p + "Buf", 2, 0, 0, Root);
            SimuLeanCommands.AddElement("UnityMultiServer", p + "Srv", 4, 0, 0, Root);
            SimuLeanCommands.AddElement("UnitySink", p + "Sink", 6, 0, 0, Root);
            SimuLeanCommands.Set(p + "Src", "mode", "InterArrival");
            SimuLeanCommands.Set(p + "Src", "interArrivalDistribution.strategyType", "Constant");
            SimuLeanCommands.Set(p + "Src", "interArrivalDistribution.constantValue", "1");
            SimuLeanCommands.Set(p + "Srv", "delayStrategy.strategyType", "Constant");
            SimuLeanCommands.Set(p + "Srv", "delayStrategy.constantValue", service.ToString(System.Globalization.CultureInfo.InvariantCulture));
            SimuLeanCommands.Connect(p + "Src", p + "Buf");
            SimuLeanCommands.Connect(p + "Buf", p + "Srv");
            SimuLeanCommands.Connect(p + "Srv", p + "Sink");
        }

        [Test]
        public void AStatusWithoutAJobOrWithoutWaitAnswersAtOnce()
        {
            var t = SimuLeanCommands.OptimizeStatus(false, 0);
            Assert.IsTrue(t.IsCompleted, "wait 0: the answer at once");
            var done = JobWait.Until(() => new JObject { ["status"] = "completed" }, 30);
            Assert.IsTrue(done.IsCompleted, "a job that is not going on: no wait whatever the wait asked");
            Assert.Throws<ArgumentException>(() => JobWait.Until(() => new JObject(), -1));
        }

        [UnityTest]
        public IEnumerator AWaitingStatusAnswersWhenTheJobEnds()
        {
            int ticks = 0;
            var task = JobWait.Until(() => new JObject { ["status"] = ++ticks < 4 ? "running" : "completed" }, 30);
            Assert.IsFalse(task.IsCompleted, "the job is going on: the call waits");
            double start = UnityEditor.EditorApplication.timeSinceStartup;
            while (!task.IsCompleted && UnityEditor.EditorApplication.timeSinceStartup - start < 10) yield return null;
            Assert.IsTrue(task.IsCompleted, "answered once the job ended, long before the wait was over");
            Assert.AreEqual("completed", (string)((JObject)task.Result)["status"]);
        }

        [UnityTest]
        public IEnumerator ARangeGivenFromHighToLowIsToldAsItIsSearched()
        {
            Line("H", 1.5);
            foreach (var (range, told) in new[] { ("3..1", true), ("1..3", false) })
            {
                var start = J(SimuLeanCommands.OptimizeStart("HSrv.capacity=" + range, "out=HSink.input", "out", "", "random",
                                                             "samples=1;batchSize=1", -1, -1, 1, 5, 1, 1, Root));
                Assert.AreEqual(told, start["warnings"].Any(w => ((string)w).Contains("searched as 1..3")), start.ToString());
                double t0 = UnityEditor.EditorApplication.timeSinceStartup;
                while ((string)J(SimuLeanCommands.OptimizeStatus(false, 0).Result)["status"] == "running"
                       && UnityEditor.EditorApplication.timeSinceStartup - t0 < 60) yield return null;
            }
        }

        [UnityTest]
        public IEnumerator AnOptimisationRunsFromTheCommandsAlone()
        {
            Line("O", 1.5);   // one server is a bottleneck: capacity 2 or 3 serves every arrival
            var start = J(SimuLeanCommands.OptimizeStart("OSrv.capacity=1..3", "out=OSink.input", "out", "", "random",
                                                         "samples=6;batchSize=3", -1, -1, 2, 30, 1, 1, Root));
            Assert.AreEqual("running", (string)start["status"], start.ToString());
            Assert.AreEqual("Random search", (string)start["algorithm"]["Algorithm"]);
            Assert.AreEqual(2, (int)start["replications"]);
            JObject status = null;
            double t0 = UnityEditor.EditorApplication.timeSinceStartup;
            while (UnityEditor.EditorApplication.timeSinceStartup - t0 < 60)
            {
                status = J(SimuLeanCommands.OptimizeStatus(false, 0).Result);
                if ((string)status["status"] != "running") break;
                yield return null;
            }
            Assert.AreEqual("completed", (string)status["status"], status.ToString());
            var best = status["best"];
            Assert.IsNotNull(best, status.ToString());
            Assert.Greater(int.Parse((string)best["values"]["OSrv.capacity"]), 1, "the bottleneck removed");
            Assert.AreEqual(2, (int)best["metrics"]["out"]["n"], "the best re-run for every replication");
            Assert.IsNotNull((double?)best["metrics"]["out"]["halfWidth"]);
        }

        /// <summary>The data rows of a CSV the run commands wrote, split on commas (the test models' names hold none).</summary>
        private static string[][] CsvRows(string projectFile, string header)
        {
            var lines = System.IO.File.ReadAllLines(System.IO.Path.GetFullPath(projectFile));
            Assert.AreEqual(header, lines[0], projectFile);
            return lines.Skip(1).Select(l => l.Split(',')).ToArray();
        }

        [Test]
        public void ARunWritesTheStateTimelineAndTheItemTraceToFiles()
        {
            Line("T", 1.5);
            SimuLeanCommands.AddTeam("TCrew", 1, "Abstract", 0, 0, 3, Root);
            SimuLeanCommands.Set("TSrv", "processBy.team", "TCrew");
            string folder = $"Temp/simulean_trace_test_{Guid.NewGuid():N}";
            try
            {
                var a = J(SimuLeanCommands.RunHeadless(20, 1, 1, "TSrv.capacity=1|2", "out=TSink.input", Root, "metrics",
                                                       file: folder + "/jobs.csv", timeline: folder + "/timeline.csv"));
                Assert.AreEqual(folder + "/timeline.csv", (string)a["files"]["timeline"], a.ToString());
                Assert.AreEqual(folder + "/jobs.csv", (string)a["files"]["trace"]);

                var timeline = CsvRows(folder + "/timeline.csv", "run,scenario,replication,scope,name,state,start,end");
                Assert.AreEqual(a["scenarios"].Sum(s => (int)s["timeline"]["rows"]), timeline.Length, "the answer counts the rows, never gives them");
                foreach (var sc in a["scenarios"])
                {
                    string name = (string)sc["scenario"];
                    Assert.Greater((int)sc["timeline"]["rows"], 0, name);
                    // the station's intervals cover the whole run back to back, from 0 to the horizon
                    var srv = timeline.Where(r => r[1] == name && r[3] == "element" && r[4] == "TSrv")
                                      .Select(r => (start: double.Parse(r[6], System.Globalization.CultureInfo.InvariantCulture),
                                                    end: double.Parse(r[7], System.Globalization.CultureInfo.InvariantCulture)))
                                      .OrderBy(x => x.start).ToList();
                    Assert.Greater(srv.Count, 0, name);
                    Assert.AreEqual(0, srv[0].start, 1e-9);
                    Assert.AreEqual(20, srv[srv.Count - 1].end, 1e-9, "to the horizon: the final stretch is in");
                    for (int i = 1; i < srv.Count; i++) Assert.AreEqual(srv[i - 1].end, srv[i].start, 1e-9, "back to back");
                    Assert.IsTrue(timeline.Any(r => r[1] == name && r[3] == "resource" && r[4].StartsWith("TCrew")), "the team member's states too");
                }

                var jobs = CsvRows(folder + "/jobs.csv", "run,scenario,replication,item,element,start,end");
                Assert.AreEqual(a["scenarios"].Sum(s => (int)s["trace"]["rows"]), jobs.Length);
                Assert.IsTrue(jobs.Any(r => r[4] == "TSrv"), "every item's stay in each element");
            }
            finally
            {
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
            }
        }

        [Test]
        public void ARunIsComparedWithARecordedHistory()
        {
            Line("H", 1.5);
            SimuLeanCommands.AddTeam("HCrew", 1, "Abstract", 0, 0, 3, Root);
            SimuLeanCommands.Set("HSrv", "processBy.team", "HCrew");
            string folder = $"Temp/simulean_history_test_{Guid.NewGuid():N}";
            try
            {
                // the run's own stays at the station, written as a history
                J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=HSink.input", Root, "metrics", file: folder + "/jobs.csv"));
                var stays = CsvRows(folder + "/jobs.csv", "run,scenario,replication,item,element,start,end").Where(r => r[4] == "HSrv").ToList();
                Assert.Greater(stays.Count, 2, "the station had jobs");
                var csv = new System.Collections.Generic.List<string> { "item,station,start,end" };
                csv.AddRange(stays.Select(r => $"{r[3]},HSrv,{r[5]},{r[6]}"));
                System.IO.File.WriteAllLines(System.IO.Path.GetFullPath(folder + "/history.csv"), csv);

                var a = J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=HSink.input", Root, "metrics", compare: folder + "/history.csv"));
                var cmp = a["scenarios"][0]["comparison"];
                Assert.IsNotNull(cmp, a.ToString());
                Assert.AreEqual(stays.Count, (int)cmp["observed"], a.ToString());
                Assert.AreEqual(stays.Count, (int)cmp["matched"], "every recorded job found at its station");
                Assert.AreEqual(1.0, (double)cmp["order"], 1e-9, "the same sequence");
                string perJob = (string)a["files"]["comparison"];
                StringAssert.EndsWith("history_comparison.csv", perJob);
                Assert.AreEqual(stays.Count + 1, System.IO.File.ReadAllLines(System.IO.Path.GetFullPath(perJob)).Length, "one row per recorded job");

                var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=HSink.input", Root, "metrics",
                                                                                           compare: folder + "/none.csv"));
                StringAssert.Contains("compare", e.Message, "a history that is not there is refused before the run");
            }
            finally
            {
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
                string perJob = "Temp/simulean_trace/history_comparison.csv";
                if (System.IO.File.Exists(perJob)) System.IO.File.Delete(perJob);
            }
        }

        [Test]
        public void TheFilesOfARunAreCheckedBeforeItRuns()
        {
            Line("F", 1);
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=FSink.input", Root, "metrics",
                                                                                       timeline: "../timeline.csv"));
            StringAssert.Contains("timeline", e.Message, "a file outside the project");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.RunStart(20, 1, 1, "", "out=FSink.input", Root, "metrics",
                                                                                file: "Temp/same.csv", timeline: "Temp/same.csv"));
            StringAssert.Contains("its own file", e.Message);
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.OptimizeStart("FSrv.capacity=1..3", "out=FSink.input", "out", "", "random",
                                                                                     "samples=2", -1, -1, 1, 10, 1, 1, Root,
                                                                                     timeline: System.IO.Path.GetFullPath("Temp/t.csv")));
            StringAssert.Contains("inside the project", e.Message);
        }

        [UnityTest]
        public IEnumerator TheBestCandidatesRerunWritesItsTimeline()
        {
            Line("B", 1.5);
            string file = $"Temp/simulean_trace_test_{Guid.NewGuid():N}/best_timeline.csv";
            try
            {
                var start = J(SimuLeanCommands.OptimizeStart("BSrv.capacity=1..2", "out=BSink.input", "out", "", "random",
                                                             "samples=2;batchSize=2", -1, -1, 1, 20, 1, 1, Root, timeline: file));
                Assert.AreEqual("running", (string)start["status"], start.ToString());
                JObject status = null;
                double t0 = UnityEditor.EditorApplication.timeSinceStartup;
                while (UnityEditor.EditorApplication.timeSinceStartup - t0 < 60)
                {
                    status = J(SimuLeanCommands.OptimizeStatus(false, 0).Result);
                    if ((string)status["status"] != "running") break;
                    yield return null;
                }
                Assert.AreEqual("completed", (string)status["status"], status.ToString());
                Assert.AreEqual(file, (string)status["files"]["timeline"]["file"], status.ToString());
                var rows = CsvRows(file, "run,scenario,replication,scope,name,state,start,end");
                Assert.AreEqual((int)status["files"]["timeline"]["rows"], rows.Length);
                Assert.IsTrue(rows.Any(r => r[4] == "BSrv"), "the best candidate's station");
            }
            finally
            {
                string folder = System.IO.Path.GetDirectoryName(file);
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
            }
        }

        [Test]
        public void AnOptimisationIsCheckedBeforeItStarts()
        {
            Line("V", 1);
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.OptimizeStart("VSrv.capacity=1..3", "out=VSnk.input", "", "", "", "",
                                                                                         -1, -1, -1, 10, -1, 1, Root));
            StringAssert.Contains("VSnk", e.Message, "the unknown element of a metric, before anything runs");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.OptimizeStart("VSrv.capacity=1..3", "out=VSink.input", "", "", "ants",
                                                                                     "", -1, -1, -1, 10, -1, 1, Root));
            StringAssert.Contains("Genetic", e.Message, "the algorithms there are");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.OptimizeStart("VSrv.capacity=1..3", "out=VSink.input", "", "", "genetic",
                                                                                     "population=4", -1, -1, -1, 10, -1, 1, Root));
            StringAssert.Contains("populationSize", e.Message, "the settings there are");
        }

        [Test]
        public void AnOptimisationWhoseRunsEndBeforeTheWarmUpIsTold()
        {
            Line("W", 1);
            var clock = Test.Make<UnitySimClock>("WClock");   // the only one of the scene
            try
            {
                void Warmup(double warmup, double end) { SimuLeanCommands.Set("WClock", "warmupTime", warmup.ToString(System.Globalization.CultureInfo.InvariantCulture)); SimuLeanCommands.Set("WClock", "maxTime", end.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                SimuLeanCommands.AddElement("Optimizer", "WOpt", 0, 0, 0, Root);
                var opt = GameObject.Find("WOpt").GetComponent<SimuLean.Optimization.Evaluator.Optimizer>();
                SimuLeanCommands.Set("WOpt", "algorithm", "RandomSearch");
                SimuLeanCommands.Set("WOpt", "algorithm.samples", "2");
                SimuLeanCommands.Set("WOpt", "runTime", "0");
                SimuLeanCommands.Set("WOpt", "fitness", "out");
                opt.Parameters.Add(new SimuLean.Optimization.ParameterSpec { name = "n", target = SimuLean.Optimization.ParameterTarget.Element, element = GameObject.Find("WSrv").GetComponent<SElement>(), key = "capacity", min = 1, max = 2 });
                opt.Metrics.Add(new SimuLean.Optimization.MetricSpec { name = "out", scope = SimuLean.Optimization.MetricScope.Element, element = GameObject.Find("WSink").GetComponent<SElement>(), statistic = "input" });

                foreach (bool own in new[] { false, true })   // the search given in the call, and that of an Optimizer
                {
                    string finished = null, read = null;
                    object warmup = null;
                    string Told(double horizon)
                    {
                        var start = J(own ? SimuLeanCommands.OptimizeStart("", "", "", "WOpt", "", "", -1, -1, 1, horizon, 1, 1, "")
                                          : SimuLeanCommands.OptimizeStart("WSrv.capacity=1..2", "out=WSink.input", "out", "", "random", "samples=2", -1, -1, 1, horizon, 1, 1, Root));
                        JObject done = null;
                        for (int k = 0; k < 600 && (string)(done = J(SimuLeanCommands.OptimizeStatus(false, 0).Result))["status"] == "running"; k++) System.Threading.Thread.Sleep(50);
                        Assert.AreEqual("completed", (string)done["status"], done.ToString());
                        finished = done["warnings"].ToString();
                        var set = J(SimuLeanCommands.Results(action: "read"));
                        read = set["warnings"].ToString();
                        warmup = (double)set["settings"]["warmup"];
                        return start["warnings"]?.ToString() ?? "";
                    }
                    Warmup(18, 36);
                    StringAssert.Contains("warm-up (18)", Told(12), $"shorter than the warm-up, own {own}");
                    StringAssert.Contains("warm-up (18)", finished, $"and with its figures, own {own}");
                    StringAssert.Contains("warm-up (18)", read, $"and in its result set, own {own}");
                    Assert.AreEqual(18.0, warmup, $"which names the model's warm-up, own {own}");
                    StringAssert.DoesNotContain("warm-up", Told(30), $"longer, own {own}");
                    StringAssert.DoesNotContain("warm-up", finished + read, $"nor afterwards, own {own}");
                    Assert.AreEqual(18.0, warmup, $"the warm-up it took out, own {own}");
                    StringAssert.DoesNotContain("warm-up", Told(-1), $"the model's, own {own}");
                    Warmup(50, 36);
                    StringAssert.Contains("warm-up (50)", Assert.Catch(() => Told(-1), $"the model never gets there, own {own}").Message);
                    StringAssert.DoesNotContain("warm-up", Told(60), $"it does with a horizon of its own, own {own}");
                }
                StringAssert.Contains("warm-up (50)", opt.Validate());
            }
            finally { Object.DestroyImmediate(clock.gameObject); }
        }

        [Test]
        public void SetSwitchesASerializeReferenceFieldByType()
        {
            SimuLeanCommands.AddElement("Optimizer", "Opt", 0, 0, 0, Root);
            SimuLeanCommands.Set("Opt", "algorithm", "RandomSearch");
            var opt = GameObject.Find("Opt").GetComponent<SimuLean.Optimization.Evaluator.Optimizer>();
            Assert.IsInstanceOf<SimuLean.Optimization.RandomSearchSettings>(opt.Algorithm);
            SimuLeanCommands.Set("Opt", "algorithm.samples", "12");
            Assert.AreEqual(12, ((SimuLean.Optimization.RandomSearchSettings)opt.Algorithm).samples);
            SimuLeanCommands.Set("Opt", "algorithm", "genetic");
            Assert.IsInstanceOf<SimuLean.Optimization.GeneticAlgorithmSettings>(opt.Algorithm);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("Opt", "algorithm", "Annealing"));
        }

        private static JObject Run(string set, string metrics, string scenarios = "", string where = "", string derived = "",
                                   double confidence = 0, int replications = 1)
            => J(SimuLeanCommands.RunHeadless(20, replications, 1, set, metrics, Root, "metrics", scenarios, where, derived, confidence));

        [Test]
        public void WhereKeepsOnlyTheCombinationsThatMeetIt()
        {
            Line("W", 1);
            var a = Run("WSrv.capacity=1|2|3;WBuf.capacity=1|2|3", "out=WSink.input", where: "WSrv_capacity + WBuf_capacity <= 3");
            Assert.AreEqual(3, a["scenarios"].Count(), "(1,1), (1,2), (2,1) of the 9: " + a);
            Assert.IsTrue(a["scenarios"].All(s => (double)s["parameters"]["WSrv.capacity"] + (double)s["parameters"]["WBuf.capacity"] <= 3));
            var e = Assert.Throws<ArgumentException>(() => Run("WSrv.capacity=1|2", "out=WSink.input", where: "capacity <= 1"));
            StringAssert.Contains("WSrv_capacity", e.Message, "an unknown name: the factor names given");
        }

        [Test]
        public void ExplicitScenariosRunWithTheirOwnReplications()
        {
            Line("X", 1);
            var a = Run("", "out=XSink.input",
                        scenarios: "[{\"name\": \"low\", \"XSrv.capacity\": 1}, {\"name\": \"high\", \"XSrv.capacity\": 3, \"replications\": 2}]");
            var names = a["scenarios"].Select(s => (string)s["scenario"]).ToArray();
            CollectionAssert.AreEqual(new[] { "low", "high" }, names);
            Assert.AreEqual(2, (int)a["scenarios"][1]["runs"]["ok"], "high's own replications");
            Assert.Throws<ArgumentException>(() => Run("", "out=XSink.input", scenarios: "[{\"name\": \"a\", \"XSrv.capacity\": 1}, {\"name\": \"b\"}]"),
                                             "a scenario without a value for a factor");
        }

        [Test]
        public void DerivedMetricsAndTheConfidenceLevel()
        {
            Line("Y", 0.5);
            SimuLeanCommands.Set("YSrv", "delayStrategy.strategyType", "Exponential");
            SimuLeanCommands.Set("YSrv", "delayStrategy.exponentialRate", "2");
            var a = Run("", "out=YSink.input", derived: "half=out/2", confidence: 0.9, replications: 3);
            var m = a["scenarios"][0]["metrics"];
            // the compact answer gives 6 significant digits (detail=full every digit)
            Assert.AreEqual((double)m["out"]["mean"] / 2, (double)m["half"]["mean"], 1e-5 * (double)m["out"]["mean"]);
            Assert.AreEqual(3, (int)m["half"]["n"]);
            Assert.AreEqual(0.9, (double)a["settings"]["confidence"], 1e-12);
            var e = Assert.Throws<ArgumentException>(() => Run("", "out=YSink.input", derived: "x=foo*2"));
            StringAssert.Contains("foo", e.Message);
        }

        [Test]
        public void AMetricHasTheNameItIsGivenAndAFormulaReadsItWithUnderscores()
        {
            Line("N", 0.5);
            var a = Run("", "Pick 1=NSink.input;Mean wait=NSrv.stay_avg", derived: "Half of it=Pick_1/2");
            var m = a["scenarios"][0]["metrics"];
            Assert.Greater((double)m["Mean wait"]["mean"], 0, m.ToString());
            Assert.AreEqual((double)m["Pick 1"]["mean"] / 2, (double)m["Half of it"]["mean"], 1e-4, m.ToString());
            var e = Assert.Catch(() => Run("", "Pick 1=NSink.input;Pick_1=NSrv.stay_avg"));
            StringAssert.Contains("change one of the two names", e.Message);
        }

        [UnityTest]
        public IEnumerator ASearchOfOneMetricLooksForItWhateverItsName()
        {
            Line("P", 1.5);
            var start = J(SimuLeanCommands.OptimizeStart("PSrv.capacity=1..3", "Pick 1=PSink.input", "", "", "random", "samples=2;batchSize=2", -1, -1, 1, 30, 1, 1, Root));
            Assert.AreEqual("Pick_1", (string)start["fitness"], start.ToString());
            JObject status = null;
            double t0 = UnityEditor.EditorApplication.timeSinceStartup;
            while (UnityEditor.EditorApplication.timeSinceStartup - t0 < 60)
            {
                status = J(SimuLeanCommands.OptimizeStatus(false, 0).Result);
                if ((string)status["status"] != "running") break;
                yield return null;
            }
            Assert.AreEqual("completed", (string)status["status"], status.ToString());
            Assert.Greater((double)status["best"]["metrics"]["Pick 1"]["mean"], 0, status.ToString());
        }

        [Test]
        public void AWildcardSplitsAMetricByLabelValue()
        {
            Line("Z", 0.5);
            SimuLeanCommands.Set("ZSrc", "createLabels[0]", "prio = 7");
            SimuLeanCommands.Set("ZSink", "tallies", "tis = age");
            SimuLeanCommands.Set("ZSink", "tallySplit", "prio");
            var a = Run("", "w=ZSink.tally:tis[*]:count");
            var m = a["scenarios"][0]["metrics"];
            Assert.IsNotNull(m["w"], "the unsplit total: " + m);
            Assert.IsNotNull(m["w[7]"], "one metric per label value: " + m);
            Assert.AreEqual((double)m["w"]["mean"], (double)m["w[7]"]["mean"], 1e-9, "one value: the split is the total");
        }

        [Test]
        public void AnExperimenterOfTheSceneRunsInOneCall()
        {
            Line("E", 0.5);
            SimuLeanCommands.AddElement("Experimenter", "Exp", 0, 0, 0, Root);
            var a = J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=ESink.input", Root, "metrics", experimenter: "Exp"));
            Assert.AreEqual(1, a["scenarios"].Count(), a.ToString());
            Assert.Greater((double)a["scenarios"][0]["metrics"]["out"]["mean"], 0);
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.RunHeadless(20, 1, 1, "ESrv.capacity=2", "out=ESink.input", Root,
                                                                                       "metrics", experimenter: "Exp"));
            StringAssert.Contains("experimenter", e.Message);
        }

        [Test]
        public void ADiagnosisTellsWhatEachElementHoldsAndWaitsFor()
        {
            Line("D", 2);   // arrivals every 1, service 2: the queue grows
            var d = J(SimuLeanCommands.Diagnose(10.5, 1, "", false, Root));
            Assert.AreEqual(10.5, (double)d["time"], 1e-9);
            Assert.IsFalse((bool)d["stalled"]);
            var buf = d["elements"].FirstOrDefault(x => (string)x["name"] == "DBuf");
            Assert.IsNotNull(buf, d.ToString());
            Assert.Greater((int)buf["items"], 2, "the queue holds the items the server could not take");
            StringAssert.Contains("DSrv", (string)buf["waitsFor"]);
            Assert.IsNull(d["elements"].FirstOrDefault(x => (string)x["name"] == "DSink"), "idle, empty elements are left out");
            var every = J(SimuLeanCommands.Diagnose(10.5, 1, "", true, Root));
            Assert.Greater(every["elements"].Count(), d["elements"].Count(), "all = every element");
            var faster = J(SimuLeanCommands.Diagnose(10.5, 1, "DSrv.capacity=3", false, Root));
            var fasterBuf = faster["elements"].FirstOrDefault(x => (string)x["name"] == "DBuf");
            Assert.IsTrue(fasterBuf == null || (int)fasterBuf["items"] < (int)buf["items"], "set: a what-if");
        }
    }
}
