using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The task network of an assembly station in a scene: its relations, dates and places are extracted and run, its tasks may
    /// come from a data table, and the view of its progress shows each piece as its task goes.</summary>
    public class TaskNetworkSceneTests
    {
        private static RandomProcessConfig Const(float v) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = v };

        private static UnityAssemblyStation Site(TestScene test, params AssemblyTaskConfig[] tasks)
        {
            var src = test.Make<UnitySource>("Src");
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = Const(1000f);
            var asm = test.Make<UnityAssemblyStation>("Site");
            asm.workerCount = 10;
            asm.tasks = tasks.ToList();
            src.nextElements = new List<SElement> { asm };
            asm.nextElements = new List<SElement> { test.Make<UnitySink>("Sink") };
            return asm;
        }

        private static AssemblyStation Build(SimulationConfig cfg, out SimClock clock, out HeadlessModelFactory factory)
        {
            clock = new SimClock(1);
            factory = new HeadlessModelFactory(clock);
            factory.BuildModel(cfg);
            return (AssemblyStation)factory.Find("Site");
        }

        [Test]
        public void RelationsDatesAndPlacesAreExtractedAndRun()
        {
            using (var test = new TestScene("Model"))
            {
                var node = test.Make<UnityTransportNode>("F1");
                Site(test,
                    new AssemblyTaskConfig { id = "a", duration = Const(10f), at = node },
                    new AssemblyTaskConfig { id = "b", duration = Const(5f), notBefore = 2, endNotBefore = 30,
                        relations = new List<TaskRelationRow> { new TaskRelationRow { task = "a", type = TaskRelationType.FinishToStart, lag = 3 } } });
                var cfg = SceneExtractor.Extract(test.Root).Config;
                var tasks = cfg.Elements.Single(e => e.Name == "Site").SettingsAs<AssemblyStationSettings>().Tasks;
                Assert.AreEqual(node.NodeId, tasks[0].At, "the place");
                Assert.AreEqual(2, tasks[1].NotBefore, "the earliest start");
                Assert.AreEqual(30, tasks[1].EndNotBefore, "the earliest end");
                Assert.AreEqual(3, tasks[1].Relations.Single().Lag, "the time between");

                tasks[0].At = null;   // (no network in this scene)
                var site = Build(cfg, out var clock, out var factory);
                double arrival = double.NaN;
                site.ItemEntered += (e, i) => { if (double.IsNaN(arrival)) arrival = clock.GetSimulationTime(); };
                factory.StartModel();
                clock.AdvanceClock(1500);
                var b = site.TaskRecords.Single(r => r.Id == "b");
                Assert.AreEqual(13, b.Started - site.TaskRecords.First().Started, 1e-6, "3 after the end of a");
            }
        }

        [Test]
        public void TheLoadsOfATaskAreExtractedConnectedAndRun()
        {
            using (var test = new TestScene("Model"))
            {
                var crane = test.Make<UnityResourceTeam>("crane");
                crane.travel = TeamTravel.Abstract;
                crane.members.Add(new ResourceMemberSpec { name = "Crane 1" });
                var asm = Site(test, new AssemblyTaskConfig { id = "a", duration = Const(10f),
                    loads = new List<TaskLoadRow> { new TaskLoadRow { team = crane, count = 5, time = Const(3f), priority = "2" } } });
                Assert.IsTrue(asm.TasksUseOwnTeams, "the Process block gives their terms");
                var cfg = SceneExtractor.Extract(test.Root).Config;
                var load = cfg.Elements.Single(e => e.Name == "Site").SettingsAs<AssemblyStationSettings>().Tasks[0].Loads.Single();
                Assert.AreEqual(cfg.ResourceTeams.Single().Id, load.Team, "the team by its id");
                Assert.AreEqual(5, load.Count);
                Assert.AreEqual(1, load.Members);
                Assert.AreEqual("2", load.Priority);

                var site = Build(cfg, out var clock, out var factory);
                factory.StartModel();
                clock.AdvanceClock(1500);
                var a = site.TaskRecords.Single();
                Assert.AreEqual(17, a.Ended - a.Started, 1e-6, "the pace of the crane: five loads of 3 and the last fifth of the work");

                var link = SceneConnections.All().Single(c => c.Kind == ConnectionKind.ProcessTeam && c.To == crane);
                Editor.ConnectionModel.Remove(link);
                Assert.IsTrue(asm.tasks[0].loads[0].team == null, "its connection taken away");
            }
        }

        [Test]
        public void TheTurnsOfItsTasksAreExtractedAndLookedFor()
        {
            using (var test = new TestScene("Model"))
            {
                var crew = test.Make<UnityResourceTeam>("crew");
                crew.travel = TeamTravel.Abstract;
                crew.members.Add(new ResourceMemberSpec { name = "Crew 1" });
                // the one with the long wait after it goes first: 12, and 21 the other way round
                AssemblyTaskConfig Task(string id, float time) => new AssemblyTaskConfig { id = id, duration = Const(time),
                    requirements = new List<ResourceRequirementSpec> { new ResourceRequirementSpec { team = crew, count = 1 } } };
                var b = Task("b", 2f);
                var c = new AssemblyTaskConfig { id = "c", duration = Const(10f), predecessors = "b" };
                var asm = Site(test, Task("a", 9f), b, c);
                double Ends()
                {
                    var site = Build(SceneExtractor.Extract(test.Root).Config, out var clock, out var factory);
                    factory.StartModel();
                    clock.AdvanceClock(1500);
                    return site.TaskRecords.Max(r => r.Ended) - site.TaskRecords.Min(r => r.Started);
                }
                Assert.AreEqual(21, Ends(), 1e-6, "in the order they ask");
                asm.taskRule = TaskRule.LongestPath;
                Assert.AreEqual(12, Ends(), 1e-6, "by the rule");
                asm.taskRule = TaskRule.Declared;
                asm.taskOrder = "b > a";
                Assert.AreEqual(12, Ends(), 1e-6, "by the order");
                asm.taskOrder = "";

                var config = SceneExtractor.Extract(test.Root).Config;
                var spec = new SimuLean.Optimization.ParameterSpec { name = "order", target = SimuLean.Optimization.ParameterTarget.Element, element = asm, key = "taskOrder" };
                Assert.IsNotNull(spec.Info(), "the inspector offers it");
                var p = spec.ToModelParameter(config);
                Assert.IsInstanceOf<SimuLean.Optimization.TaskOrderParameter>(p, "without orders to try, the best one is looked for");
                var objective = new SimuLean.Optimization.SimulationObjective(config, new List<SimuLean.Optimization.ModelParameter> { p },
                    new List<SimuLean.Optimization.ModelMetric> { new SimuLean.Optimization.ModelMetric("days", SimuLean.Optimization.MetricScope.Element, "Site", "stay_avg") }, "-days") { RunTime = 1500 };
                var found = SimuLean.Optimization.OptimizationEngine.Run(objective.BuildSpace(), objective, new SimuLean.Optimization.RandomSearch { Samples = 10 },
                                                                       new SimuLean.Optimization.OptimizationSettings { Seed = 1 });
                Assert.AreEqual(-12, found.BestEvaluation.Fitness, 1e-6, "the best end: " + found.BestEvaluation.Error);

                spec.texts = new List<string> { "a > b", "b > a" };
                Assert.IsInstanceOf<SimuLean.Optimization.TextSettingParameter>(spec.ToModelParameter(config), "with them, one of them");
            }
        }

        [Test]
        public void TasksComeFromADataTable()
        {
            using (var test = new TestScene("Model"))
            {
                var asm = Site(test);
                asm.tasksTable = test.Make<UnityDataTable>("Plan");
                asm.useTaskTimeFactor = true;
                asm.taskTimeFactor = Const(2f);
                asm.useWorksTimeFactor = true;
                asm.worksTimeFactor = Const(3f);
                asm.processBy = new ProcessResourceUse { preemption = SimuLean.Resources.PreemptMode.Resume };
                var settings = SceneExtractor.Extract(test.Root).Config.Elements.Single(e => e.Name == "Site").SettingsAs<AssemblyStationSettings>();
                Assert.AreEqual("Plan", settings.TasksTable);
                Assert.AreEqual(2, settings.TaskTimeFactor.ConstantValue, "the time factor of each task");
                Assert.AreEqual(3, settings.WorksTimeFactor.ConstantValue, "that of the works");
                Assert.AreEqual(SimuLean.Resources.PreemptMode.Resume, settings.ProcessBy.Preemption, "the Process block, for the teams of the table");
            }
        }

        [Test]
        public void TheTeamsOfATableAreFoundByTheirNameInTheScene()
        {
            using (var test = new TestScene("Model"))
            {
                var team = test.Make<UnityResourceTeam>("masons");
                team.travel = TeamTravel.Abstract;
                team.members.Add(new ResourceMemberSpec { name = "Mason 1" });
                var asm = Site(test);
                asm.tasksTable = test.Make<UnityDataTable>("Plan");
                var cfg = SceneExtractor.Extract(test.Root).Config;
                cfg.Tables.RemoveAll(t => t.Name == "Plan");
                cfg.Tables.Add(new DataTableConfig { Name = "Plan", Columns = new Dictionary<string, List<string>> {
                    ["task"] = new List<string> { "wall" }, ["duration"] = new List<string> { "10" }, ["resources"] = new List<string> { "masons:1" } } });
                Assert.AreNotEqual("masons", cfg.ResourceTeams.Single().Id, "a scene's id is not its name");
                var site = Build(cfg, out var clock, out var factory);
                factory.StartModel();
                clock.AdvanceClock(1500);
                Assert.AreEqual(10, site.TaskRecords.Single().Ended - site.TaskRecords.Single().Started, 1e-6);
            }
        }

    }
}
