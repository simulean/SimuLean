using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean.Resources
{
    // The team's side of a planner (Planning): when it is asked, what it is given, and carrying out what it answers.
    public sealed partial class ResourceDispatcher
    {
        private void StartPlanning()
        {
            changes = 0;
            plannedAt = -1;
            waitTickAt = wakeAt = double.PositiveInfinity;
            waitTicks.Clear();
            wakes.Clear();
            if (Planning == null) return;
            if (Assignment != AssignmentMode.Batch || !(BatchPeriod >= 0))
                throw new InvalidOperationException($"Team '{Name}': the planner '{Planning.Name}' needs the assignment Batch (its period: the time between two plans, 0 = at every change).");
            if (AssignmentRule != null)
                throw new InvalidOperationException($"Team '{Name}' has both a planner ('{Planning.Name}') and an assignment rule: one decision, one who takes it.");
            Planning.Start(this);
        }

        // ── what may change a plan ───────────────────────────────────────────

        // A busy member stopped, or runs again: a planner that kept work for it (or for others meanwhile) may think again.
        private void MemberChanged()
        {
            if (Planning != null) PlanAgain();
        }

        // Something a plan depends on changed without a dispatch: a tick, when there is a free member and work that waits.
        private void PlanAgain()
        {
            changes++;
            if (!inTick && SomebodyToPlan && AnythingToPlan()) ScheduleTick();
        }

        // With a latency it is asked while all are busy, too: the plan would come late for the one that gets free.
        private bool SomebodyToPlan => Resources.Count > 0 || (Planning != null && Planning.Latency > 0);

        /// <summary>Work it will be asked for, told to a planner that looks ahead (one member's; a rail's zones read where it
        /// ends, which is not chosen yet).</summary>
        internal void Announce(AnnouncedWork work)
        {
            if (Planning == null || !Planning.LooksAhead || Rail != null || !IsSingle(work.Request)) return;
            work.Request.Dispatcher = this;
            Planning.Announce(work);
            PlanAgain();
        }

        /// <summary>Announced work that will not be asked for.</summary>
        internal void WithdrawAnnounced(object work)
        {
            if (Planning == null) return;
            Planning.Withdraw(work);
            foreach (var m in members) if (m.KeptFor == work) m.KeepNoMore();
            PlanAgain();
            Disarm();
        }

        private bool AnythingToPlan() => AnySingleWaiting() || (Planning != null && Planning.AnyAnnounced);

        // ── a planner decides the batch ──────────────────────────────────────

        private bool noPlan;          // it had none at this tick: the batch's own assignment serves the rest of it
        private bool byPlan;          // the request being served was given by the plan
        private double waitTickAt = double.PositiveInfinity;   // the next tick armed for a longest wait

        private bool Overdue(ResourceRequest r)
            => Clock.GetSimulationTime() - Planning.WaitingSince(r) >= Planning.LongestWait - 1e-9 * Math.Max(1, BatchPeriod);

        // Work left out too long first, by the batch's own assignment; then the plan, asked once for what there is to decide:
        // again within the tick only when something changed since (a member free at once, a request made by a task begun).
        private bool Planned(List<ListEntry> free)
        {
            if (noPlan) return Match(free, false) || PreemptSingles(true);
            if (Match(free, true)) { changes++; return true; }
            if (changes == plannedAt) return PreemptSingles(true);
            List<ResourceRequest> waiting = new List<ResourceRequest>(), held = new List<ResourceRequest>();
            foreach (var e in OrderedRequests())
            {
                var r = (ResourceRequest)e.Value;
                if (IsSingle(r)) (WaitsForRequester(r) ? held : waiting).Add(r);
            }
            if (waiting.Count == 0 && !Planning.AnyAnnounced) return PreemptSingles(true);
            plannedAt = changes;
            var members = new List<TaskExecutor>(free.Count);
            foreach (var me in free) members.Add((TaskExecutor)me.Value);
            var give = Planning.Ask(this, waiting, held, members, (r, m) => Accepts(r, listed.TryGetValue(m, out var le) ? le : ProbeOf(m)), AsksNow);
            if (give == null) { noPlan = true; return Match(free, false) || PreemptSingles(true); }
            bool served = false;
            foreach (var pair in give)
            {
                var r = pair.Key; var m = pair.Value;
                // an earlier pair's task may have changed the lists (a member freed at once, a request withdrawn)
                if (r.State != RequestState.Pending || r.Entry == null || !m.IsAvailable || !listed.ContainsKey(m)) continue;
                byPlan = true;
                try { Serve(r, r.Entry, new List<TaskExecutor>(1) { m }); }
                finally { byPlan = false; }
                served = true;
            }
            Planning.ChangeWays();
            if (served && Planning.Latency > 0) changes++;   // the question comes once what the plan before gave is under way
            return served || PreemptSingles(true);
        }

        // Once the tick has given what it had to give (a member that goes home is not free meanwhile): the members the plan keeps
        // for work that is not ready go where it starts; the ones it keeps no longer do as any free one.
        private void KeepMembers()
        {
            var kept = Planning.Kept;
            foreach (var m in members)
            {
                bool still = false;
                foreach (var k in kept) if (k.Member == m) { still = true; m.KeepFor(k.Work, k.Place, k.Way); break; }
                if (!still) m.KeepNoMore();
            }
        }

        // A tick when a member has waited for work that is not ready as long as it may; when a plan takes effect, and when the plan
        // wants to be asked again: at once, not at the next of the period (it counted the time to be there).
        private void ArmWaitEnd()
        {
            double due = double.PositiveInfinity, now = Clock.GetSimulationTime();
            foreach (var k in Planning.Kept) if (k.Member.KeptFor == k.Work) due = Math.Min(due, k.Until);   // still kept: not taken meanwhile
            double at = !(due > now) ? double.PositiveInfinity : BatchPeriod > 0 ? Math.Ceiling(due / BatchPeriod - 1e-9) * BatchPeriod : due;
            if (Planning.PlanDueAt > now) at = Math.Min(at, Planning.PlanDueAt);
            if (Planning.AskAgainAt > now) at = Math.Min(at, Planning.AskAgainAt);
            if (double.IsInfinity(at)) return;
            if (wakeAt > now && wakeAt <= at) return;
            wakeAt = at;
            Arm(wakes, TickKind.WaitEnd, at - now);
        }
        private double wakeAt = double.PositiveInfinity;

        // The planner is asked at the times of the period, or when its plan said; at others a plan takes effect and no more.
        private bool AsksNow
        {
            get
            {
                double now = Clock.GetSimulationTime();
                return !(BatchPeriod > 0) || now >= Planning.AskAgainAt || Math.Abs(now - Math.Round(now / BatchPeriod) * BatchPeriod) <= 1e-9 * Math.Max(1, now);
            }
        }

        // After a tick with a free member and work left out: one more tick when the first of it will have waited too long. None
        // for work already overdue (no free member may do it: a member freed later brings its own tick), so a model with
        // nothing left to happen still comes to a stop.
        private void ArmLongestWait()
        {
            if (Resources.Count == 0) return;
            double now = Clock.GetSimulationTime(), due = double.PositiveInfinity;
            foreach (var e in Requests.Ordered(null))
            {
                var r = (ResourceRequest)e.Value;
                if (IsSingle(r) && !WaitsForRequester(r) && !Overdue(r)) due = Math.Min(due, Planning.WaitingSince(r) + Planning.LongestWait);
            }
            if (double.IsInfinity(due)) return;
            double at = BatchPeriod > 0 ? Math.Ceiling(due / BatchPeriod - 1e-9) * BatchPeriod : due;
            if (!(at > now)) at = now + Math.Max(BatchPeriod, 1e-9 * Math.Max(1, now));   // this tick was too early by a rounding: a later one, never this again
            if (waitTickAt > now && waitTickAt <= at) return;   // armed already (its own tick arms the next)
            waitTickAt = at;
            waitArmedAt = now;
            Arm(waitTicks, TickKind.LongestWait, at - now);
        }
        private double waitArmedAt;

        // the ticks armed and not rung yet: an earlier one may be armed while a later one stands
        private readonly List<EventHandle> waitTicks = new List<EventHandle>(), wakes = new List<EventHandle>();

        private void Arm(List<EventHandle> ticks, TickKind kind, double delay)
        {
            double now = Clock.GetSimulationTime();
            ticks.RemoveAll(t => t.Time < now);
            ticks.Add(Clock.ScheduleEvent(new BatchTick(this, generation, kind), delay));
        }

        private static void Cancel(List<EventHandle> ticks, ref double next)
        {
            foreach (var t in ticks) t.Cancel();   // (one that rang already stays as it is)
            ticks.Clear();
            next = double.PositiveInfinity;
        }

        // What was armed for work goes with the last of it (given, withdrawn): a tick left behind would find nothing to do, and
        // keep a run that ends when nothing is left going until it rings. While work it was armed for waits it stays, also at the
        // very instant that work gets overdue.
        private void Disarm()
        {
            if (waitTicks.Count > 0 && !AnyToGetOverdue()) Cancel(waitTicks, ref waitTickAt);
            // (a plan that is to come takes effect: the members wait for it before they go home)
            bool planToCome = Planning.PlanDueAt >= Clock.GetSimulationTime() && !double.IsInfinity(Planning.PlanDueAt);
            if (wakes.Count > 0 && !planToCome && !AnythingToPlan() && Planning.Kept.Count == 0) Cancel(wakes, ref wakeAt);
        }

        private bool AnyToGetOverdue()
        {
            foreach (var e in Requests.Ordered(null))
            {
                var r = (ResourceRequest)e.Value;
                if (IsSingle(r) && !WaitsForRequester(r) && Planning.WaitingSince(r) + Planning.LongestWait > waitArmedAt) return true;
            }
            return false;
        }

        // Once a tick has given what it had to give: who is kept, and when to ask again.
        private void AfterPlannedTick()
        {
            if (Planning.LooksAhead) KeepMembers();
            if (!GivesWorkLater) foreach (var m in members) m.GoHomeOwed();
            ArmLongestWait();
            ArmWaitEnd();
            Disarm();
            if (Planning.Latency > 0 && !AsksNow) PlanAgain();   // what could not be asked now is, at the next time of the period
        }
    }
}
