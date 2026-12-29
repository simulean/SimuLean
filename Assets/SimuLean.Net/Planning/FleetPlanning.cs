using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SimuLean.Resources;
using SimuLean.Serialization;

namespace SimuLean.Planning
{
    /// <summary>
    /// A team's planner at work (<see cref="ResourceDispatcher.Planning"/>): the conversation with it. At each question it has the
    /// state of the team written down (<see cref="SnapshotTaker"/>), asks, checks the answer and has it carried out
    /// (<see cref="PlanGiver"/>). It decides nothing itself. The work it speaks of is in the <see cref="WorkBook"/>; a plan is
    /// kept only in a team whose plans take time (<see cref="PlanToCome"/>): else it is read once, at the tick it was asked
    /// for, and passed back with the next snapshot as a start.
    /// </summary>
    public sealed class FleetPlanning : IBatchPlanning
    {
        private readonly PlanCounts counts = new PlanCounts();
        private readonly WorkBook work;
        private readonly SnapshotTaker taker;
        private readonly PlanGiver giver;
        private readonly PlanToCome ahead;
        private SimClock clock;
        private PlannerRun run;
        private PlannerReads reads;

        /// <param name="name">The planner's name, for messages.</param>
        /// <param name="longestWait">A task left out for longer is given by the team's own batch, ahead of the plan.</param>
        /// <param name="latency">The time between a question and its plan taking effect.</param>
        /// <param name="announcementError">The error of the times announced: the standard deviation of a factor of mean 1 on the
        /// time to go, drawn once for each work.</param>
        public FleetPlanning(IFleetPlanner planner, string name, double longestWait, double latency = 0, double announcementError = 0)
        {
            if (!(latency >= 0) || double.IsInfinity(latency)) throw new ArgumentOutOfRangeException(nameof(latency), "the plan latency must be a finite time, 0 or more.");
            if (!(announcementError >= 0) || double.IsInfinity(announcementError)) throw new ArgumentOutOfRangeException(nameof(announcementError), "the announcement error must be a finite number, 0 or more.");
            Latency = latency;
            AnnouncementError = announcementError;
            Planner = planner ?? throw new ArgumentNullException(nameof(planner));
            Name = !string.IsNullOrEmpty(name) ? name : (planner as ExternalPlanner)?.Program.Name ?? planner.GetType().Name;
            if (!(longestWait > 0) || double.IsInfinity(longestWait))
                throw new ArgumentOutOfRangeException(nameof(longestWait), $"planner '{Name}': the longest wait must be a finite time above 0: a planner may leave a task out, and nothing may wait for ever.");
            LongestWait = longestWait;
            work = new WorkBook(longestWait, announcementError);
            taker = new SnapshotTaker(work);
            giver = new PlanGiver(work, counts, longestWait);
            ahead = new PlanToCome(work, counts);
        }

        /// <summary>The planner a team's settings ask for, null for none. Like the rest of what only a batch reads, it is kept
        /// without effect while a study runs another mode.</summary>
        public static FleetPlanning Of(ResourceTeamConfig config, ResourceDispatcher team)
        {
            if (config.Assignment != AssignmentMode.Batch || string.IsNullOrWhiteSpace(config.Planner)) return null;
            string name = config.Planner.Trim(), owner = "Resource team '" + team.Name + "'";
            if (!string.IsNullOrWhiteSpace(config.AssignmentRule))
                throw new ArgumentException($"{owner} has a planner ('{name}') and an assignmentRule ('{config.AssignmentRule.Trim()}'): only one can decide the batch. Leave one empty.");
            var units = ResourceBuild.InModelUnits(config, team.Clock.Context.Calendar.SecondsPerUnit);
            double longest = units.LongestWait;
            if (!(longest > 0) || double.IsInfinity(longest))
                throw new ArgumentException($"{owner}: the planner '{name}' needs a longestWait above 0: how long it may leave a task out before the team gives it by itself.");
            if (!(units.PlanLatency >= 0) || double.IsInfinity(units.PlanLatency)) throw new ArgumentException($"{owner}: planLatency must be a finite time, 0 or more.");
            if (!(config.AnnouncementError >= 0) || double.IsInfinity(config.AnnouncementError)) throw new ArgumentException($"{owner}: announcementError must be a finite number, 0 or more.");
            string of = (config.PlannerParametersOf ?? "").Trim();
            return new FleetPlanning(FleetPlanners.Create(name, config.PlannerParameters, owner, ofAnother: of.Length > 0 && of != name), name, longest, units.PlanLatency, config.AnnouncementError);
        }

        public IFleetPlanner Planner { get; }
        public string Name { get; }
        public double LongestWait { get; }
        public double Latency { get; }
        public double AnnouncementError { get; }

        /// <summary>The last plan, whole (null: none yet), and when it was made.</summary>
        public FleetPlan LastPlan { get; private set; }
        public double LastPlanTime { get; private set; } = double.NaN;
        private double noPlanAt = double.NaN;   // when the last answer was given, if it was that there is no plan

        // ── what is told of it ───────────────────────────────────────────────

        public int Plans => counts.Plans;
        public int NoPlans => counts.NoPlans;
        public int ServedOutside => counts.ServedOutside;
        public int Changed => counts.Changed;
        public int Dropped => counts.Dropped;
        public double PredictionError => counts.PredictionError;
        public int WaysTaken => counts.WaysTaken;
        public int WaysNotTaken => counts.WaysNotTaken;
        public double SolvingSeconds => counts.SolvingSeconds;
        public void ResetStatistics() { counts.Reset(); served = 0; }

        public ToldPlan Told(int steps = ToldPlan.StepsShown)
        {
            var plan = LastPlan;
            if (plan == null) return double.IsNaN(noPlanAt) ? null : new ToldPlan { NoPlanAt = noPlanAt };
            var told = new ToldPlan { MadeAt = LastPlanTime, Status = plan.Status.ToString(), TakesEffectAt = ahead.Awaited == plan ? PlanDueAt : double.NaN, NoPlanAt = noPlanAt };
            foreach (string member in plan.Members)
            {
                if (plan.TasksOf(member).Count == 0) continue;
                var m = new ToldMember { Name = member };
                foreach (string trip in plan.TripsOf(member))
                {
                    var left = new List<KnownWork>();
                    foreach (string id in plan.RoundOf(trip)?.Tasks ?? new[] { trip }) if (work.TryId(id, out var k) && StillFor(member, k)) left.Add(k);
                    if (left.Count == 0) continue;   // over since
                    if (m.Next.Count < steps) m.Next.Add(string.Join(" + ", left.ConvertAll(k => k.WhatItIs()))); else m.More++;
                }
                told.Members.Add(m);
            }
            return told;
        }

        // what the plan gave the member is still to be done, or that member has it (the team may have given it to another)
        private bool StillFor(string member, KnownWork k)
            => k.Announced != null ? !k.Withdrawn : k.IsOpen || k.IsUnderWay && taker.IdOf(k.Member) == member;

        public string Version => (Planner as ExternalPlanner)?.Hello?.PlannerVersion;
        public string SourceHash => Planner is ExternalPlanner e ? e.SourceHash : ClassHashes.GetOrAdd(Planner.GetType(), ClassHash);

        // once per class: finding its source reads the user's folder, and every run asks for it
        private static readonly ConcurrentDictionary<Type, string> ClassHashes = new ConcurrentDictionary<Type, string>();
        private static string ClassHash(Type t)
        {
            try { return SimuLean.Rules.ChoiceRules.SourceHash(t); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }   // only told: no run fails for it
        }

        // ── a run ────────────────────────────────────────────────────────────

        private string teamName;
        private int served;        // all the tasks given
        private ModelWarning outside;      // that the team gives many of them by itself: said once, counted after
        private ModelWarning alone;        // that a load left alone though another fitted beside it: the same
        private ResourceDispatcher team;
        // tasks given by the team itself from which it is told, and what share of all they are (one of so many): a few that
        // could not wait are what the longest wait is for
        private const int ManyOutside = 5, ShareOutside = 5, FewestServed = 10;

        public void Start(ResourceDispatcher team)
        {
            clock = team.Clock;
            this.team = team;
            teamName = team.Name;
            served = 0;
            outside = alone = null;
            work.Start(clock, team.Name);
            taker.Start();
            giver.Start();
            ahead.Start();
            LastPlan = null;
            LastPlanTime = noPlanAt = double.NaN;
            AskAgainAt = double.PositiveInfinity;
            counts.SolvingSeconds = 0;
            ResetStatistics();
            reads = PlannerReads.None;
            if (run == null)
            {
                var context = clock.Context;
                string key = "planner";
                run = new PlannerRun
                {
                    Team = team.Name, Context = context, Random = context.CreateRandomStream(team.Name, key),
                    Seed = SimContext.DeriveIntSeed(context.Seed, SimContext.StreamKey(team.Name, key)),
                };
            }
            run.SecondsPerUnit = clock.Context.Calendar.SecondsPerUnit;
            try { Planner.StartRun(run); }
            catch (Exception e) { throw new PlannerException("it failed at the start of the run: " + e.Message, clock.GetSimulationTime(), team.Name, Name, null, e); }
            reads = Planner is IPlannerReads r ? r.Reads : PlannerReads.None;
            if (Reads(PlannerReads.Traffic)) PlanTraffic.Keep(team.Members);
        }

        /// <summary>
        /// Takes what the planners of <paramref name="teams"/> need from outside this program, for one run that is about to
        /// start: all of it before any starts, and in one order for every run, so that two runs never wait for what the other
        /// holds. <paramref name="patience"/>: how long (s) it waits for other runs to give it back.
        /// </summary>
        public static void Reserve(IEnumerable<ResourceDispatcher> teams, double patience)
        {
            var external = new List<(string key, ResourceDispatcher team, FleetPlanning planning)>();
            foreach (var t in teams)
                if (t.Planning is FleetPlanning f && f.Planner is ExternalPlanner e) external.Add((e.Program.Key(), t, f));
            external.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            foreach (var (_, team, planning) in external)
                try { ((ExternalPlanner)planning.Planner).Reserve(team.Clock.Context, patience); }
                catch (Exception e) { throw new PlannerException("it cannot be used: " + e.Message, team.Clock.GetSimulationTime(), team.Name, planning.Name, null, e); }
        }

        public void EndRun() => (Planner as IRunEnd)?.EndRun();

        // ── what the team tells ──────────────────────────────────────────────

        private bool Reads(PlannerReads what) => (reads & what) != 0;
        public bool LooksAhead => Reads(PlannerReads.Announced) || Reads(PlannerReads.Blocked);
        public bool MakesRounds => Reads(PlannerReads.Rounds);
        public bool AnyAnnounced => Reads(PlannerReads.Announced) && work.AnyAnnounced;
        public void Announce(AnnouncedWork announced) { if (LooksAhead) work.Announce(announced); }
        public void Withdraw(object announced) => work.Withdraw(announced);

        /// <summary>A request was served (after its members got their tasks).</summary>
        public void Served(ResourceRequest r, IReadOnlyList<TaskExecutor> got, bool byPlan)
        {
            giver.NotLeftOut(r.Work);
            var k = work.Of(r);   // it may never have been told to the planner (given before it was asked)
            k.Member = got.Count > 0 ? got[0] : null;
            k.Task = k.Member?.CurrentTask;
            k.Delivered = false;
            k.OutsidePlan = !byPlan;
            served++;
            if (!MakesRounds && k.Member != null && team.AnotherWouldFit(r, k.Member))
            {
                alone ??= clock.Context.Warn($"[SimuLean] Resource team '{teamName}': its planner '{Name}' takes one load per trip, so the team's capacity " +
                                             $"({team.Capacity.ToString("0.###", CultureInfo.InvariantCulture)}) is not used: trips left with one load while another that fitted was waiting. " +
                                             "A planner that makes rounds (SavingsRounds, milp_rounds.py) or, without a planner, the team's rounds take several.");
                alone.Count();
            }
            if (byPlan) return;
            counts.ServedOutside++;
            if (outside != null) { outside.Count(); return; }
            if (counts.ServedOutside < ManyOutside || served < FewestServed || ShareOutside * counts.ServedOutside < served) return;
            string noPlan = counts.NoPlans > 0 ? $", or there was no plan (the planner gave none {counts.NoPlans} times)" : "";
            // a task asked for while a plan is being made waits for the end of that one and for the whole of the next
            // (its plan then comes when the team has given it, and drops it); more work than the members can do waits whatever a plan takes
            bool late = Latency >= LongestWait || 2 * Latency > LongestWait && 2 * counts.Dropped >= counts.ServedOutside;
            outside = clock.Context.Warn($"[SimuLean] Resource team '{teamName}': {counts.ServedOutside} of {served} tasks so far were given by the team itself, not by the plan of its planner " +
                                         $"'{Name}': they had waited for the longest wait (longestWait), which is {InBothUnits(LongestWait)}{noPlan}. The result says little about the planner. " +
                                         (late ? $"A plan takes effect {InBothUnits(Latency)} after it is asked for (planLatency), too late for them. Shorten planLatency, or set longestWait above {InBothUnits(2 * Latency)}: " +
                                                 "a task may wait for the plan being made and for the next one."
                                               : "Raise the longest wait if it was meant to be longer."));
            for (int i = 0; i < counts.ServedOutside; i++) outside.Count();
        }

        // in seconds, as a team in physical units takes it, and in the model's unit: one is easily typed for the other
        private string InBothUnits(double time)
        {
            string T(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            double unit = clock.Context.Calendar.SecondsPerUnit;
            return unit == 1 ? T(time) + " s" : $"{T(time * unit)} s = {T(time)} {SimuLean.Results.ResultMetrics.TimeUnitName(unit)}";
        }

        public void Ended(object done)
        {
            if (!work.TryWork(done, out var k)) return;
            if (k.Task?.Interruption is Round) k.Delivered = true;   // its member goes on with the others
            if (k.OutsidePlan || double.IsNaN(k.ExpectedEnd)) return;
            counts.Predicted(k.ExpectedEnd, clock.GetSimulationTime());
            k.ExpectedEnd = double.NaN;
        }

        // ── what the team asks ───────────────────────────────────────────────

        public double WaitingSince(ResourceRequest r) => work.WaitingSince(r);
        public bool LeftOut(ResourceRequest request) => giver.LeftOut(request);
        public IReadOnlyList<KeptMember> Kept => giver.Kept;
        public double PlanDueAt => ahead.DueAt;
        public double AskAgainAt { get; private set; } = double.PositiveInfinity;
        public PlannedWays WaysOf(ResourceRequest request) => giver.WaysOf(request);
        public IReadOnlyList<RoundStop> RoundOf(ResourceRequest request) => giver.RoundOf(request);
        public void ChangeWays() => giver.ChangeWays();

        public List<KeyValuePair<ResourceRequest, TaskExecutor>> Ask(ResourceDispatcher team, List<ResourceRequest> waiting,
            List<ResourceRequest> held, List<TaskExecutor> free, Func<ResourceRequest, TaskExecutor, bool> accepts, bool mayAsk)
        {
            double now = clock.GetSimulationTime();
            var at = taker.Take(team, now, reads, LastPlan, waiting, held, free, accepts);
            return Latency > 0 ? AskAhead(team, at, now, waiting.Count > 0, mayAsk) : AskNow(team, at, now);
        }

        // The plan is used at once, and not kept.
        private List<KeyValuePair<ResourceRequest, TaskExecutor>> AskNow(ResourceDispatcher team, TakenSnapshot at, double now)
        {
            var plan = Question(at.State, now, team);
            if (plan.Status == PlanStatus.NoPlan) { giver.GiveNothing(); return null; }
            giver.KeepChanges(plan, at, ahead.MoveOf);
            return giver.FirstOfEach(at, plan);
        }

        // The plan in force is followed, and the next one asked for once there is nothing more to give by it.
        private List<KeyValuePair<ResourceRequest, TaskExecutor>> AskAhead(ResourceDispatcher team, TakenSnapshot at, double now, bool anyWaiting, bool mayAsk)
        {
            var s = at.State;
            ahead.Remember(s.Closed);
            if (ahead.TakesEffect(now))
            {
                if (ahead.InForce == null) return null;   // no plan: this tick is the batch's
                giver.KeepChanges(ahead.InForce, at, ahead.MoveOf);
            }
            var give = giver.FirstOfEach(at, ahead.InForce ?? FleetPlan.None);
            if (give.Count > 0 || ahead.IsAwaited || !mayAsk) return give;   // asked again once they are given, or the plan is there
            if (!anyWaiting && s.Announced.Count == 0) return give;
            if (now >= AskAgainAt) ahead.AskAnyway();
            if (!ahead.Prepare(s, now + Latency, at.MemberOf, Reads(PlannerReads.Rounds))) return give;
            if (s.Tasks.Count + s.Announced.Count == 0) { ahead.Await(new FleetPlan()); return give; }   // nothing to ask
            ahead.TellClosed(s);
            var plan = Question(s, now, team);
            ahead.Await(plan);
            ahead.MoveOf.Clear();
            foreach (var c in plan.Reroutes) ahead.MoveOf[c.Key] = at.MemberOf[c.Key].CurrentLeg;
            return give;
        }

        // Asks the planner and checks its answer against the state it was given.
        private FleetPlan Question(FleetSnapshot snapshot, double now, ResourceDispatcher team)
        {
            counts.Plans++;
            foreach (var t in snapshot.Announced) work[t.Id].Told = true;
            foreach (var t in snapshot.Blocked) work[t.Id].Told = true;
            FleetPlan plan;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { plan = Planner.Plan(snapshot); }
            catch (Exception e) { throw new PlannerException("it failed: " + e.Message, now, team.Name, Name, PlanJson.Write(snapshot), e); }
            finally { counts.SolvingSeconds += watch.Elapsed.TotalSeconds; }
            string problem = PlanCheck.Problem(snapshot, plan);
            AskAgainAt = plan == null || plan.Status == PlanStatus.NoPlan || double.IsNaN(plan.AskAgainAt) ? double.PositiveInfinity : plan.AskAgainAt;
            if (problem != null) throw new PlannerException(problem, now, team.Name, Name, PlanJson.Write(snapshot));
            if (plan.Status == PlanStatus.NoPlan) { counts.NoPlans++; noPlanAt = now; return plan; }
            LastPlan = plan;
            noPlanAt = double.NaN;
            LastPlanTime = now;
            foreach (string m in plan.Members)
                foreach (string id in plan.TasksOf(m))
                {
                    var k = work[id];
                    if (k.PlannedFor != null && k.PlannedFor != m) counts.Changed++;
                    k.PlannedFor = m;
                }
            return plan;
        }
    }
}
