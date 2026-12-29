using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using UnityEngine;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A team with a planner in a scene: its fields reach the model, the scene's run is the headless one, and a planner that
    /// fails (at the build, in a run, in an experiment) ends what was running with one error that says why.
    /// </summary>
    public class TeamPlannerSceneTests : SceneTestFixture
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        // generic, so that the list of planners a user chooses from does not find it
        private sealed class Fails<T> : IFleetPlanner
        {
            public void StartRun(PlannerRun run) { }
            public FleetPlan Plan(FleetSnapshot snapshot) => throw new InvalidOperationException("no more ideas");
        }

        private UnityResourceTeam crew;

        private UnitySimClock Model(string planner)
        {
            var clock = Test.Make<UnitySimClock>("Clock");
            clock.MaxTime = 500;
            clock.UseFixedSeed(5);
            clock.EscapeQuits = false;
            clock.RunAsFastAsPossible = true;
            var src = Test.Make<UnitySource>("Arrivals");
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 6.0 };
            var buffer = Test.Make<UnityQueue>("Buffer");
            buffer.capacity = 1000;
            var press = Test.Make<UnityMultiServer>("Press");
            press.capacity = 3;
            press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 / 10.0 };
            crew = Test.Make<UnityResourceTeam>("Crew");
            crew.travel = TeamTravel.Abstract;
            crew.AddMembers(2);
            crew.assignment = AssignmentMode.Batch;
            crew.batchPeriod = 2;
            crew.planner = planner;
            crew.longestWait = 1000;
            press.processBy.team = crew;
            var sink = Test.Make<UnitySink>("Out");
            src.nextElements = new List<SElement> { buffer };
            buffer.nextElements = new List<SElement> { press };
            press.nextElements = new List<SElement> { sink };
            return clock;
        }

        private SimuLean.Optimization.StudyCheck Checked(string factor = null, params string[] levels)
        {
            var study = new SimuLean.Optimization.Study(SceneExtractor.ExtractForRun(Test.Root).Config) { Threads = 1 }.WithRunTime(100).Metric("out", "Out.input");
            if (factor != null) study.Factor(factor, levels);
            return study.Check();
        }

        private static string All(SimuLean.Optimization.StudyCheck c) => string.Join(" | ", c.Errors.Concat(c.Warnings).Concat(c.Info));

        [Test]
        public void APlannerThatTheAssignmentNeverAsksIsToldByTheCheckOfTheScene()
        {
            Model("SavingsRounds");
            const string Said = "names the planner 'SavingsRounds', which is never asked: its assignment is TaskFirst";
            StringAssert.DoesNotContain("never asked", All(Checked()));
            string Unused() => SceneExtractor.Extract(Test.Root).Config.ResourceTeams.Single().PlannerParametersOf;
            Assert.AreEqual("", Unused(), "a planner that is used is written as before");
            crew.assignment = AssignmentMode.TaskFirst;
            var c = Checked();
            Assert.IsTrue(c.Ok, All(c));
            Assert.AreEqual(1, c.Warnings.Count(w => w.Contains(Said)), All(c));
            StringAssert.DoesNotContain("never asked", All(Checked("team:Crew.assignment", "TaskFirst", "Batch")), "the study varies what it needs");
            StringAssert.DoesNotContain("never asked", All(Checked("team:Crew.planner", "", "OptimalAssignment")));
            // the way out: the planner cleared, whatever is left of it
            crew.plannerParameters = new List<RuleParameterValue> { new RuleParameterValue { name = "LateWeight", value = "2" } };
            Assert.AreEqual(1, Checked().Warnings.Count(w => w.Contains(Said)), "with parameters too");
            crew.planner = "";
            StringAssert.DoesNotContain("never asked", All(Checked()));
            Assert.AreEqual("", Unused());
        }

        [Test]
        public void ThePlannerThatIsNotUsedChangesNeitherTheRunNorWhatAStudyOffers()
        {
            Model(nameof(OptimalAssignment));
            crew.assignment = AssignmentMode.TaskFirst;
            string[] Of(out double made)
            {
                var config = SceneExtractor.Extract(Test.Root).Config;
                made = new SimuLean.Optimization.Study(config) { Threads = 1 }.WithRunTime(500).Metric("out", "Out.input").Run().Runs.Single().Metrics["out"];
                return SimuLean.Optimization.ModelParameterCatalog.For(config, SimuLean.Optimization.ParameterScope.Team, "Crew").Select(k => $"{k.Key}={k.Current}{k.CurrentText}").ToArray();
            }
            var named = Of(out double with);
            // the batch of a study over the scene as it was: without the planner
            var batch = new SimuLean.Optimization.Study(SceneExtractor.Extract(Test.Root).Config) { Threads = 1 }.WithRunTime(500).Factor("team:Crew.assignment", "Batch").Metric("plans", "team:Crew.plans").Metric("out", "Out.input").Run().Runs.Single();
            Assert.IsNull(batch.Error);
            crew.planner = "";
            CollectionAssert.AreEqual(Of(out double without), named);
            Assert.AreEqual(without, with);
            Assert.AreEqual(new SimuLean.Optimization.Study(SceneExtractor.Extract(Test.Root).Config) { Threads = 1 }.WithRunTime(500).Factor("team:Crew.assignment", "Batch").Metric("out", "Out.input").Run().Runs.Single().Metrics["out"],
                            batch.Metrics["out"]);
        }

        [Test]
        public void SettingsOfATeamWithoutUseAreToldFromTheSceneToo()
        {
            Model("SavingsRounds");
            Assert.AreEqual(1, Checked().Warnings.Count(w => w.Contains("Team 'Crew'") && w.Contains("has no capacity")), All(Checked()));
            crew.capacity = 3;
            crew.announcementError = 0.2f;
            Assert.AreEqual(1, Checked().Info.Count(w => w.Contains("does not look ahead") && w.Contains("announcementError")), All(Checked()));
            crew.planner = "";
            crew.planLatency = 5;
            Assert.AreEqual(1, Checked().Info.Count(w => w.Contains("has no planner") && w.Contains("planLatency and announcementError")), All(Checked()));
            crew.assignment = AssignmentMode.TaskFirst;
            Assert.AreEqual(1, Checked().Info.Count(w => w.Contains("has no planner") && w.Contains("planLatency and announcementError")), All(Checked()));
        }

        [Test]
        public void AReactionToAnItemReadyOfAStationIsRefusedFromTheScene()
        {
            Model("");
            var r = Test.Make<UnityReaction>("Ready");
            r.sources.Add(UnityCompat.FindAll<UnityMultiServer>().Single());
            r.signal = SimuLean.Signals.SignalKind.ItemReady;
            r.actions.Add(new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.SetItemLabel, name = "ready", value = "1" });
            var c = Checked();
            Assert.IsFalse(c.Ok);
            StringAssert.Contains("'Press' does not raise ItemReady", All(c));
        }

        [Test]
        public void WhatOnlyTheEndOfARunTellsComesFromTheSceneToo()
        {
            Model("");
            crew.assignment = AssignmentMode.TaskFirst;
            crew.travel = TeamTravel.Straight;
            var buffer = UnityCompat.FindAll<UnityQueue>().Single();
            var press = UnityCompat.FindAll<UnityMultiServer>().Single();
            press.transform.position = new Vector3(400, 0, 0);
            press.processBy.team = null;
            buffer.transportBy.team = crew;
            string Told(double until) => string.Join(" | ", new SimuLean.Optimization.Study(SceneExtractor.ExtractForRun(Test.Root).Config) { Threads = 1 }.WithRunTime(until).Metric("out", "Out.input")
                                                                 .Run().Runs.Single().Results.Info.Warnings.Select(w => w.Text));
            buffer.transportBy.dueTime = "now() + 1";
            StringAssert.Contains("before it could be done", Told(5000));
            buffer.transportBy.dueTime = "";
            StringAssert.Contains("a trip counts when it ends", Told(200));
            buffer.transportBy.notBefore = "10000";
            StringAssert.Contains("places that open after the end of the run", Told(1000));
            buffer.transportBy.notBefore = "";
            StringAssert.DoesNotContain("open after", Told(1000));
        }

        private static void Frame(UnitySimClock clock) => typeof(UnitySimClock).GetMethod("Update", Private).Invoke(clock, null);

        [Test]
        public void ItsFieldsReachTheModelAndTheSceneRunsAsTheHeadlessModel()
        {
            var clock = Model(nameof(OptimalAssignment));
            crew.plannerParameters = new List<RuleParameterValue> { new RuleParameterValue { name = "Weight", value = "0.5" } };
            var team = SceneExtractor.Extract(Test.Root).Config.ResourceTeams.Single();
            Assert.AreEqual(nameof(OptimalAssignment), team.Planner);
            Assert.AreEqual(1000, team.LongestWait);
            Assert.AreEqual(0.5, team.PlannerParameters.Single(p => p.Name == "Weight").Value);
            crew.assignment = AssignmentMode.TaskFirst;
            team = SceneExtractor.Extract(Test.Root).Config.ResourceTeams.Single();
            Assert.AreEqual("", team.Planner, "only a batch has one");
            Assert.AreEqual(1000, team.LongestWait, "a study that turns the planner on finds its settings");
            Assert.AreEqual(2, team.BatchPeriod);
            Assert.AreEqual(nameof(OptimalAssignment), team.PlannerParametersOf);
            Assert.AreEqual(0.5, team.PlannerParameters.Single(p => p.Name == "Weight").Value);
            crew.plannerParameters.Clear();
            crew.assignment = AssignmentMode.Batch;

            var config = HeadlessSceneRun.Extract();
            config.MaxSimulationTime = 500;
            config.UseFixedSeed = true;
            config.Seed = 5;
            var headless = HeadlessSceneRun.Start(config);
            Assert.IsTrue(headless.Completion.Wait(TimeSpan.FromSeconds(60)));
            Assert.IsNull(headless.Error);

            clock.RunSimulation();
            for (int i = 0; i < 100000 && (clock.Model == null || clock.Model.Clock.GetSimulationTime() < 500); i++) Frame(clock);
            var planning = (FleetPlanning)clock.Model.Teams.Values.Single().Planning;
            Assert.Greater(planning.Plans, 10, "the planner was asked");
            double made = clock.CaptureLive().Find(ResultScope.Element, "Out")[ResultMetrics.Input];
            Assert.Greater(made, 30);
            Assert.AreEqual(headless.Results.Find(ResultScope.Element, "Out")[ResultMetrics.Input], made);
        }

        [Test]
        public void OneThisComputerDoesNotHaveEndsTheRunAndAnExperimentSaysSo()
        {
            var clock = Model("milp_of_somebody_else");
            string told = null;
            clock.SimEvents.OnSimFailed += p => told = p;
            clock.RunSimulation();
            LogAssert.Expect(LogType.Error, new Regex("cannot be built.*Crew.*milp_of_somebody_else"));
            Frame(clock);
            Frame(clock);   // no second error
            Assert.IsFalse(clock.SimOn);
            StringAssert.Contains("on this machine", told);

            var experimenter = Experiment();
            var run = experimenter.RunHeadlessNow().Single();
            StringAssert.Contains("milp_of_somebody_else", run.Error);
        }

        [Test]
        public void OneThatFailsInARunEndsItOnceAndEndsTheExperimentInTheScene()
        {
            var clock = Model(nameof(OptimalAssignment));
            clock.FrameBudgetMs = 0.0001f;   // one slice per frame: the first one does not reach the end
            var experimenter = Experiment();
            // an experiment in the scene needs Play mode to start: it is put as it stands during its first run
            void Set(string field, object value) => typeof(Experimenter).GetField(field, Private).SetValue(experimenter, value);
            Set("headlessMode", false);
            Set("running", true);
            Set("sceneRuns", new List<(ExperimentScenario, int)> { (new ExperimentScenario { scenarioName = "Base" }, 1) });
            clock.SimEvents.OnSimFailed += (Action<string>)Delegate.CreateDelegate(typeof(Action<string>), experimenter,
                typeof(Experimenter).GetMethod("SceneRunFailed", Private));

            clock.RunSimulation();
            Frame(clock);
            Assert.IsTrue(clock.SimStarted);
            var dispatcher = clock.Model.Teams.Values.Single();
            var failing = new FleetPlanning(new Fails<int>(), "mine", 1000);
            failing.Start(dispatcher);
            dispatcher.Planning = failing;
            LogAssert.Expect(LogType.Error, new Regex("The run ends: .*mine.*no more ideas"));
            LogAssert.Expect(LogType.Error, new Regex("Experimenter.*Base.*replication 1.*no more ideas"));
            for (int i = 0; i < 100000 && clock.SimOn; i++) Frame(clock);
            Assert.IsFalse(clock.SimOn, "the run is over");
            Frame(clock);   // no second error
            Assert.IsFalse(experimenter.IsRunning, "and the experiment with it");
        }

        [Test]
        public void TheCommandsListThePlannersAndSayAtTheEditWhatTheBuildWouldRefuse()
        {
            Model("");
            string Told(string key, string value) => JObject.FromObject(SimuLeanCommands.Set("Crew", key, value)).ToString();
            StringAssert.DoesNotContain("still needs", Told("planner", nameof(OptimalAssignment)));
            Assert.AreEqual(nameof(OptimalAssignment), crew.planner);
            StringAssert.Contains("has no Weight", Told("plannerParameters", "Weight = 0.5"));
            var path = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("Crew", "plannerParameters.Weight", "0.5"));
            StringAssert.Contains("key=plannerParameters value='Weight = 10'", path.Message, "the path is a study factor's form");
            StringAssert.Contains("team:<Team>.plannerParameters.Weight", path.Message);
            crew.plannerParameters.Clear();
            StringAssert.Contains("no planner 'milp_of_somebody_else'", Told("planner", "milp_of_somebody_else"));
            Told("planner", nameof(OptimalAssignment));
            StringAssert.Contains("still needs longestWait above 0", Told("longestWait", "0"));
            Told("longestWait", "1000");
            StringAssert.DoesNotContain("still needs", Told("batchPeriod", "0"));   // asked at every change
            Told("batchPeriod", "2");
            StringAssert.Contains("leave one empty", Told("assignmentRule", "SomeRule"));
            crew.assignmentRule = "";

            var all = JObject.FromObject(SimuLeanCommands.RuleShow());
            Assert.IsTrue(all.SelectToken("planners").Any(p => (string)p["name"] == nameof(OptimalAssignment) && (string)p["kind"] == "class"), all.ToString());
            var one = JObject.FromObject(SimuLeanCommands.RuleShow(nameof(OptimalAssignment)));
            Assert.AreEqual(false, (bool)one["looksAhead"], one.ToString());
            Assert.AreEqual("Absences, Rounds", (string)JObject.FromObject(SimuLeanCommands.RuleShow(nameof(SavingsRounds)))["reads"]);
            CollectionAssert.AreEqual(new[] { "Crew" }, one.SelectToken("usedBy").Select(u => (string)u), one.ToString());
        }

        [Test]
        public void APlannerSaysWhatItIsForAndWhatTheTeamNeeds()
        {
            var all = JObject.FromObject(SimuLeanCommands.RuleShow());
            StringAssert.Contains("several loads per trip", (string)all.SelectToken("planners").Single(p => (string)p["name"] == nameof(SavingsRounds))["why"]);
            var rounds = JObject.FromObject(SimuLeanCommands.RuleShow(nameof(SavingsRounds)));
            StringAssert.Contains("several loads per trip", (string)rounds["why"], rounds.ToString());
            StringAssert.Contains("capacity", (string)rounds["needs"], rounds.ToString());
            var batch = JObject.FromObject(SimuLeanCommands.RuleShow(nameof(OptimalAssignment)));
            StringAssert.Contains("compare", (string)batch["why"], batch.ToString());
            Assert.IsNull(batch["needs"], "one load per trip: nothing to ask of the team");
        }

        // The full path of a Python 3 of this computer, or null.
        internal static string Python()
        {
            foreach (string name in new[] { "python", "python3" })
                try
                {
                    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(name, "-c \"import sys; print(sys.executable if sys.version_info >= (3, 8) else '')\"")
                        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true }))
                    {
                        string path = p.StandardOutput.ReadToEnd().Trim();
                        if (p.WaitForExit(10000) && p.ExitCode == 0 && File.Exists(path)) return path;
                    }
                }
                catch (System.ComponentModel.Win32Exception) { }
            return null;
        }

        [Test]
        public void APlannerMadeFromTheExampleOfTheWindowIsRegisteredTriedAndChosen()
        {
            string python = Python();
            if (python == null) Assert.Ignore("no Python 3 on this computer");
            var registered = typeof(PlannerRegistry).GetField("FileInstead", BindingFlags.Static | BindingFlags.NonPublic);
            string folder = Path.Combine(Path.GetTempPath(), "simulean-window-" + Guid.NewGuid().ToString("N")), script = Path.Combine(folder, "my first ñ.py");
            Directory.CreateDirectory(folder);
            registered.SetValue(null, Path.Combine(folder, "planners.json"));   // never the user's own list
            try
            {
                PlannerExample.Create(script);
                Assert.IsTrue(File.Exists(Path.Combine(folder, PlannerExample.Package)), "with the package it needs");
                new PlannerForm(new PlannerProgram { Executable = python + " " }, "") { Program = { Name = " mine" }, Arguments = $" {script} \r\n\n" }.Save();
                var (text, good) = SimuLeanWindow.Told(PlannerRegistry.Try(PlannerRegistry.Find("mine")));
                Assert.IsTrue(good, text);
                StringAssert.Contains("weight = 0.5", text);

                Model("");
                StringAssert.DoesNotContain("no planner", JObject.FromObject(SimuLeanCommands.Set("Crew", "planner", "mine")).ToString());
                crew.plannerParameters = new List<RuleParameterValue> { new RuleParameterValue { name = "weight", value = "2" } };
                var config = HeadlessSceneRun.Extract();
                config.MaxSimulationTime = 300;
                config.UseFixedSeed = true;
                config.Seed = 5;
                var run = HeadlessSceneRun.Start(config);
                Assert.IsTrue(run.Completion.Wait(TimeSpan.FromSeconds(60)));
                Assert.IsNull(run.Error);
                Assert.AreEqual("mine", run.Results.Info.Planners.Single().Planner);
                Assert.Greater(run.Results.Find(ResultScope.Team, "Crew")[ResultMetrics.Plans], 5);

                PlannerRegistry.Remove("mine");
                (text, good) = SimuLeanWindow.Told(PlannerRegistry.Try(new PlannerProgram { Name = "gone", Executable = Path.Combine(folder, "gone.exe") }));
                Assert.IsFalse(good);
                StringAssert.Contains("not on this machine", text);
                Assert.Throws<IOException>(() => PlannerExample.Create(Path.Combine(folder, PlannerExample.Package)), "it would replace the package");
            }
            finally
            {
                registered.SetValue(null, null);
                ExternalPlanner.CloseUnused();
                try { Directory.Delete(folder, true); }
                catch (IOException) { }   // still in use when a run did not end: what failed is told above
            }
        }

        [Test]
        public void EditingARegisteredPlannerChangesOnlyWhatWasWritten()
        {
            var registered = typeof(PlannerRegistry).GetField("FileInstead", BindingFlags.Static | BindingFlags.NonPublic);
            string folder = Path.Combine(Path.GetTempPath(), "simulean-window-" + Guid.NewGuid().ToString("N")), exe = Path.Combine(folder, "solver.exe");
            Directory.CreateDirectory(folder);
            File.WriteAllText(exe, "");
            registered.SetValue(null, Path.Combine(folder, "planners.json"));
            try
            {
                foreach (var arguments in new[] { new[] { "a.py", "--gap", "0.1" }, new[] { "-c", "import p\np.main()" }, new[] { "--licence", "" }, new[] { " x " }, new string[0] })
                {
                    PlannerRegistry.Add(new PlannerProgram { Name = "one", Executable = exe, Folder = folder, Arguments = arguments.ToList(), MaxProcesses = 1 });
                    var form = new PlannerForm(PlannerRegistry.Find("one"), "one");
                    form.Program.AnswerSeconds = 7;
                    form.Save();
                    var now = PlannerRegistry.Load().Single();
                    CollectionAssert.AreEqual(arguments, now.Arguments);
                    Assert.AreEqual((folder, 1, 7.0), (now.Folder, now.MaxProcesses, now.AnswerSeconds));
                }
                var renamed = new PlannerForm(PlannerRegistry.Find("one"), "one");
                renamed.Program.Name = "two";
                renamed.Arguments = "b.py\n--fast";
                renamed.Program.Folder = " ";
                renamed.Save();
                var only = PlannerRegistry.Load().Single();
                Assert.AreEqual("two", only.Name);
                CollectionAssert.AreEqual(new[] { "b.py", "--fast" }, only.Arguments);
                Assert.IsNull(only.Folder);

                renamed = new PlannerForm(only, "two");
                renamed.Program.Executable = "python";
                Assert.Throws<ArgumentException>(renamed.Save);
                Assert.AreEqual(exe, PlannerRegistry.Load().Single().Executable, "what is refused changes nothing");
            }
            finally
            {
                registered.SetValue(null, null);
                Directory.Delete(folder, true);
            }
        }

        private sealed class Leaves<T> : IFleetPlanner
        {
            public void StartRun(PlannerRun run) { }
            public FleetPlan Plan(FleetSnapshot snapshot) => new FleetPlan();
        }

        private sealed class HasNone<T> : IFleetPlanner
        {
            public void StartRun(PlannerRun run) { }
            public FleetPlan Plan(FleetSnapshot snapshot) => new FleetPlan { Status = PlanStatus.NoPlan };
        }

        // everything to the first free member
        private sealed class GivesAll<T> : IFleetPlanner
        {
            public void StartRun(PlannerRun run) { }
            public FleetPlan Plan(FleetSnapshot s)
            {
                var plan = new FleetPlan();
                var free = s.Members.FirstOrDefault(m => m.State == PlanMemberState.Free);
                if (free != null) foreach (var t in s.Tasks) if (t.Eligible.Contains(free.Id)) plan.Give(free.Id, t.Id);
                return plan;
            }
        }

        private ElementInspectorContext RunWith(IFleetPlanner planner, string name, double until, out ResourceDispatcher team)
        {
            // a test runs several models, one at a time
            while (Test.Root.transform.childCount > 0) UnityEngine.Object.DestroyImmediate(Test.Root.transform.GetChild(0).gameObject);
            Model(planner != null ? nameof(OptimalAssignment) : "");
            var clock = new SimClock(5);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            model.BuildModel(SceneExtractor.Extract(Test.Root).Config);
            team = model.Teams.Values.Single();
            if (planner != null) team.Planning = new FleetPlanning(planner, name, 1000);
            model.StartModel();
            clock.AdvanceClock(until);
            return new ElementInspectorContext { Clock = clock, Now = until };
        }

        [Test]
        public void TheTeamsDrawerNamesItsPlannerAndShowsWhatEachMemberDoesNext()
        {
            var context = RunWith(new GivesAll<int>(), "all to one", 300, out var team);
            int events = context.Clock.PendingEventCount;
            var rows = TeamInspectorReport.Build(team, context).Kpis;
            Assert.AreEqual(1, rows.Count(r => r.Header && r.Label == "Plan"));
            Assert.AreEqual("all to one", rows.Single(r => r.Label == "Planner").Value);
            Assert.AreEqual(context.Instant(((FleetPlanning)team.Planning).LastPlanTime), rows.Single(r => r.Label == "Last plan").Value, "when it was made");
            var plan = team.Planning.Told();
            Assert.IsNotEmpty(plan.Members);
            var after = rows.Skip(rows.FindIndex(r => r.Label == "Last plan") + 1).TakeWhile(r => !r.Header).Where(r => r.Label != "Kept for later").ToList();
            Assert.Less(rows.FindIndex(r => r.Header && r.Label == "Plan"), rows.FindIndex(r => r.Header && r.Label == "Totals"), "in sight without scrolling");
            CollectionAssert.AreEqual(plan.Members.Select(m => m.Name), after.Select(r => r.Label), "a row for each member of the plan");
            Assert.AreEqual(plan.Members[0].Next.Count > 0 ? plan.Members[0].Next[0] : "nothing left of it", after[0].Value);
            Assert.AreEqual(events, context.Clock.PendingEventCount, "looking schedules nothing");

            var none = RunWith(new HasNone<int>(), "none", 300, out var unplanned);
            var said = TeamInspectorReport.Build(unplanned, none).Kpis;
            Assert.AreEqual("no plan", said.Single(r => r.Label == "Last answer").Value, "the planner answered that it had none");
            Assert.AreEqual("none yet", said.Single(r => r.Label == "Last plan").Value);

            var plain = RunWith(null, null, 300, out var without);
            Assert.IsFalse(TeamInspectorReport.Build(without, plain).Kpis.Any(r => r.Label == "Plan" || r.Label == "Planner"), "a team without a planner: nothing");
        }

        [Test]
        public void AnItemThatThePlannerKeepsSaysSoInItsDrawer()
        {
            var context = RunWith(new Leaves<int>(), "later", 100, out var team);
            var request = team.Requests.Entries.Select(e => (SimuLean.Resources.ResourceRequest)e.Value).First(r => r.Item != null);
            var view = ItemInspectorReport.Build(request.Item, context);
            var row = view.Kpis.Single(r => r.Label == "Kept for later");
            Assert.AreEqual("by the planner later of Crew", row.Value);
            int kept = team.Requests.Entries.Count(e => SimuLean.Resources.RequestWait.KeptBy(team, (SimuLean.Resources.ResourceRequest)e.Value) != null);
            Assert.AreEqual(kept.ToString(), TeamInspectorReport.Build(team, context).Kpis.Single(r => r.Label == "Kept for later").Value, "and the team's how many");
            Assert.IsNull(row.Note, "no opening time");
            StringAssert.EndsWith("kept for later", view.StateText);
            request.NotBefore = 450;
            view = ItemInspectorReport.Build(request.Item, context);
            Assert.AreEqual(context.Instant(450), view.Kpis.Single(r => r.Label == "Destination opens").Value, "beside it, when its destination opens");
            StringAssert.EndsWith("kept for later", view.StateText);

            // one that nobody keeps: the instant is told, and not as why it waits
            var busy = RunWith(new GivesAll<int>(), "all to one", 300, out var given);
            var waits = given.Requests.Entries.Select(e => (SimuLean.Resources.ResourceRequest)e.Value).First(r => r.Item != null && SimuLean.Resources.RequestWait.KeptBy(given, r) == null);
            string state = ItemInspectorReport.Build(waits.Item, busy).StateText;
            Assert.IsFalse(ItemInspectorReport.Build(waits.Item, busy).Kpis.Any(r => r.Label == "Destination opens"), "it is open");
            waits.NotBefore = 450;
            view = ItemInspectorReport.Build(waits.Item, busy);
            Assert.AreEqual(busy.Instant(450), view.Kpis.Single(r => r.Label == "Destination opens").Value);
            Assert.AreEqual(state, view.StateText, "its state is the same");

            var plain = RunWith(null, null, 100, out var without);
            foreach (var r in without.Requests.Entries.Select(e => (SimuLean.Resources.ResourceRequest)e.Value).Where(r => r.Item != null))
                Assert.IsFalse(ItemInspectorReport.Build(r.Item, plain).Kpis.Any(k => k.Label == "Kept for later"), "a team without a planner: nothing");
        }

        private Experimenter Experiment()
        {
            var e = Test.Make<Experimenter>("Experiment");
            void Set(string field, object value) => typeof(Experimenter).GetField(field, Private).SetValue(e, value);
            Set("modelRoot", Test.Root);
            Set("runTime", 100.0);
            Set("scenarios", new List<ExperimentScenario> { new ExperimentScenario { scenarioName = "Base" } });
            return e;
        }
    }
}
