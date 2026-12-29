using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Resources;
using SimuLean.Stochastics.Distributions;

namespace SimuLean.Planning
{
    /// <summary>A task as the planner knows it: the same work through all its requests.</summary>
    internal sealed class KnownWork
    {
        public string Id;
        public ResourceRequest Request;        // its last request
        public double Since;                   // waiting since (over the requests it gave up)
        public TaskExecutor Member;            // who has it, or had it last
        public TaskSequence Task;
        public bool OutsidePlan;
        public bool Delivered;                 // in a round that goes on
        public AnnouncedWork Announced;        // not asked for yet (null: it has been)
        public string PlannedFor;              // the member the last plan gave it to
        public double ExpectedEnd = double.NaN;   // told when the plan gave it
        public double AnnouncedAt, Error = 1;  // when it was first announced, and the factor its time to go is told with
        public bool Told, Withdrawn;           // the planner has seen it; it will not be asked for
        public double LateSince = double.NaN;  // announced, and past its time since
        public double LastWait = double.NaN;   // no member waits for it after this time
        public Dictionary<TaskExecutor, double> WaitEnds;   // until when each member kept for it may wait

        /// <summary>Not asked for yet, and its time is known now.</summary>
        public bool IsAnnounced => Announced != null && !Withdrawn && !Announced.Blocked && !double.IsNaN(Announced.ReadyIn());

        /// <summary>Still to be done: announced, or waiting for a member.</summary>
        public bool IsOpen => Announced != null || Request?.State == RequestState.Pending;

        /// <summary>In the hands of its member.</summary>
        public bool IsUnderWay => Task != null && !Delivered && Member.CurrentTask == Task;

        /// <summary>It in words, for whoever shows a plan: <c>T4 Part #12: inA → out</c>.</summary>
        public string WhatItIs()
        {
            var r = Request ?? Announced?.Request;
            if (r == null) return Id;
            string text = Id + " " + (r.Item != null ? (string.IsNullOrEmpty(r.Item.Name) ? "Item" : r.Item.Name) + " #" + r.Item.GetId().ToString(CultureInfo.InvariantCulture) : r.TaskType.ToString());
            string from = r.Requester?.Name, to = r.Destination?.Name;
            if (from != null || to != null) text += ": " + (to == null ? from : from == null ? "→ " + to : from + " → " + to);
            return text + (IsUnderWay ? " (under way)" : Announced != null ? " (not ready yet)" : "");
        }
    }

    /// <summary>The work of a team as its planner knows it: what waits, what is announced, who has what and what is over. Each
    /// piece keeps its id through all its requests.</summary>
    internal sealed class WorkBook
    {
        private readonly Dictionary<object, KnownWork> known = new Dictionary<object, KnownWork>();
        private readonly List<KnownWork> order = new List<KnownWork>();   // as they were first seen: what is told does not depend on a hash
        private readonly Dictionary<string, KnownWork> byId = new Dictionary<string, KnownWork>(StringComparer.Ordinal);
        private readonly double longestWait, announcementError;
        private int nextTask;
        private SimClock clock;
        private string team;
        private NormalDistribution errors;   // of the announced times: a stream of the team's own, made only when there are any

        public WorkBook(double longestWait, double announcementError)
        {
            this.longestWait = longestWait;
            this.announcementError = announcementError;
        }

        public void Start(SimClock clock, string team)
        {
            this.clock = clock;
            this.team = team;
            known.Clear();
            order.Clear();
            byId.Clear();
            nextTask = 0;
            errors = null;
        }

        /// <summary>All of it, in the order it was first seen.</summary>
        public IReadOnlyList<KnownWork> InOrder => order;
        public KnownWork this[string id] => byId[id];
        public bool TryId(string id, out KnownWork k) => byId.TryGetValue(id, out k);
        public bool TryWork(object work, out KnownWork k) => known.TryGetValue(work, out k);
        public bool AnyAnnounced => order.Exists(k => k.IsAnnounced);

        /// <summary>Since when the work of a waiting request has waited: over its earlier requests when it gave them up.</summary>
        public double WaitingSince(ResourceRequest r) => known.TryGetValue(r.Work, out var k) && k.Request != null ? SinceOf(k, r) : r.RequestTime;

        private static double SinceOf(KnownWork k, ResourceRequest r)
            => ReferenceEquals(k.Request, r) || k.Request.State == RequestState.Cancelled ? k.Since : r.RequestTime;

        /// <summary>The work of a request brought up to date with it (new work gets its id here).</summary>
        public KnownWork Of(ResourceRequest r)
        {
            if (!known.TryGetValue(r.Work, out var k))
            {
                known[r.Work] = k = NewWork();
                k.Request = r;
                k.Since = r.RequestTime;
            }
            k.Since = k.Announced != null ? r.RequestTime : SinceOf(k, r);   // announced work waits from when it is asked for
            k.Announced = null;
            k.WaitEnds = null;
            k.Request = r;
            return k;
        }

        private KnownWork NewWork()
        {
            var k = new KnownWork { Id = "T" + (++nextTask).ToString(CultureInfo.InvariantCulture) };
            order.Add(k);
            byId[k.Id] = k;
            return k;
        }

        // ── work that is not ready yet ───────────────────────────────────────

        public void Announce(AnnouncedWork work)
        {
            if (!known.TryGetValue(work.Request.Work, out var k))
            {
                known[work.Request.Work] = k = NewWork();
                k.AnnouncedAt = clock.GetSimulationTime();
                if (announcementError > 0) k.Error = Math.Max(0, 1 + announcementError * (errors ?? (errors = Errors())).Sample());
            }
            else if (k.Announced == null) return;   // asked for already
            k.Announced = work;
        }

        private NormalDistribution Errors() => clock.Context.AssignRandomStream(new NormalDistribution(0, 1), team, "announcements");

        public void Withdraw(object work)
        {
            if (known.TryGetValue(work, out var k) && k.Announced != null) k.Withdrawn = true;
        }

        /// <summary>How long until announced work is ready, as it is told: off by its error, which shrinks as the time comes
        /// nearer.</summary>
        public static double ToldIn(KnownWork k, double left, double now)
            => k.Error == 1 ? Math.Max(0, left) : Math.Max(0, k.AnnouncedAt + (now + left - k.AnnouncedAt) * k.Error - now);

        // Announced, long past its time, and its load neither in work where it would leave from nor on its way there: nobody
        // will ask for it. (A time that is not known now, as when its station or carrier is stopped, is not a late one.)
        private bool Forgotten(KnownWork k)
        {
            if (k.Announced.Blocked) return false;   // it is there
            double left = k.Announced.ReadyIn(), now = clock.GetSimulationTime();
            if (left > 0 || k.Announced.IsComing()) { k.LateSince = double.NaN; return false; }
            if (double.IsNaN(k.LateSince)) k.LateSince = now;
            return now - k.LateSince > longestWait;
        }

        // ── who has what ─────────────────────────────────────────────────────

        /// <summary>Brings what is known up to date with the requests that wait (<paramref name="held"/>: those whose requester is
        /// stopped): fills in what each member has in hand and what is over since the last time, and forgets the latter.</summary>
        public void Follow(List<ResourceRequest> waiting, List<ResourceRequest> held, Dictionary<TaskExecutor, List<string>> inHand, List<ClosedTask> closed)
        {
            foreach (var list in new[] { waiting, held })
                foreach (var r in list)
                {
                    var k = Of(r);
                    k.Member = null;
                    k.Task = null;
                    k.OutsidePlan = false;
                }
            List<KnownWork> over = null;
            foreach (var k in order)
            {
                if (k.Announced != null)
                {
                    if (!k.Withdrawn && !Forgotten(k)) continue;
                    if (k.Told) closed.Add(new ClosedTask { Id = k.Id, How = "withdrawn" });
                    (over ?? (over = new List<KnownWork>())).Add(k);
                    continue;
                }
                if (k.Request.State == RequestState.Pending) continue;   // waits (or its station is stopped: not offered now)
                if (k.IsUnderWay)
                {
                    if (!inHand.TryGetValue(k.Member, out var has)) inHand[k.Member] = has = new List<string>(1);
                    has.Add(k.Id);
                    continue;
                }
                bool cancelled = k.Request.State == RequestState.Cancelled || (k.Task != null && (k.Task.WasInterrupted || k.Task.Withdrawn));
                closed.Add(new ClosedTask { Id = k.Id, How = cancelled ? "cancelled" : "done", OutsidePlan = k.OutsidePlan });
                (over ?? (over = new List<KnownWork>())).Add(k);
            }
            if (over == null) return;
            foreach (var k in over) { known.Remove((k.Request ?? k.Announced?.Request).Work); order.Remove(k); byId.Remove(k.Id); }
        }
    }
}
