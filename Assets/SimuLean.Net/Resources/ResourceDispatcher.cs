using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean.Resources
{
    /// <summary>
    /// The element that hands resources out: its members — any
    /// <see cref="TaskExecutor"/>s, operators, tools, vehicles — wait in a <see cref="Resources"/> list while free,
    /// and <see cref="ResourceRequest"/>s wait in a <see cref="Requests"/> list. Both are ordinary
    /// <see cref="SimList"/>s, so the priority rule is a pair of list orders (and user fields / formulas):
    /// <see cref="RequestOrder"/> decides which request is served first, <see cref="ResourceOrder"/> which free
    /// resource it gets. <b>No rule = FIFO if available</b>: requests in arrival order, resources in the order they
    /// became free (longest idle first).
    /// <para>Dispatching runs whenever a request arrives or a member becomes free: requests are tried in order;
    /// one is served only if <b>all</b> its requirements can be met at once (all-or-nothing: no partial holds, no
    /// deadlock); a request that cannot be served yet does not block the ones behind it. The two lists keep their
    /// statistics (request waiting time = time waiting for resources).</para>
    /// <para><see cref="Assignment"/> says who chooses: task first (the default, above), resource first (each free member,
    /// in member order, takes the best request by the request order read for it) or a batch (the free members and the waiting
    /// single-member requests matched at once by <see cref="AssignmentPolicy"/> over their costs). Requests for several
    /// members are served task first in every mode, before the single-member ones.</para>
    /// </summary>
    public sealed class ResourceDispatcher : IWarmupStatistics
    {
        private readonly List<TaskExecutor> members = new List<TaskExecutor>();
        private readonly Dictionary<TaskExecutor, ListEntry> listed = new Dictionary<TaskExecutor, ListEntry>();
        private bool dispatching, again, anyZeroRequest, anyPreemptive;

        public ResourceDispatcher(string name, SimClock clock)
        {
            Name = name;
            Clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Resources = new SimList(name + ".resources", clock);
            Requests = new SimList(name + ".requests", clock);
        }

        public string Name { get; }
        public SimClock Clock { get; }

        /// <summary>Free members (entries: the resources; fields <c>idleTime</c>, <c>utilization</c>, labels…).</summary>
        public SimList Resources { get; }

        /// <summary>Pending requests (entries: the requests; fields <c>priority</c>, <c>station</c>, <c>age</c>…).</summary>
        public SimList Requests { get; }

        /// <summary>Order of the requests (null = FIFO). E.g. <c>ListQuery.All.OrderBy("priority", true)</c>.</summary>
        public ListQuery RequestOrder { get; set; }

        /// <summary>A dispatch rule ordering the requests instead of <see cref="RequestOrder"/> (a request order
        /// <c>rule:Type</c>; null = none).</summary>
        public SimuLean.Rules.RuleRequestOrder RequestRule { get; set; }

        /// <summary>Order of the free resources for a request (null = FIFO = longest idle first).
        /// E.g. <c>OrderBy("utilization")</c> for the least used one.</summary>
        public ListQuery ResourceOrder { get; set; }

        public IReadOnlyList<TaskExecutor> Members => members;

        /// <summary>Who chooses: the request its member (task first, the default), the member its request (resource first) or
        /// both at once (batch).</summary>
        public AssignmentMode Assignment { get; set; }

        /// <summary>A batch's period (<see cref="AssignmentMode.Batch"/>): the single-member requests wait for the next multiple
        /// of it (from time 0) and are matched then, all at once; 0 (default) = at every dispatch.</summary>
        public double BatchPeriod { get; set; }

        /// <summary>How a batch is solved (default: the optimal assignment, <see cref="HungarianAssignment"/>).</summary>
        public IAssignmentPolicy AssignmentPolicy { get; set; } = HungarianAssignment.Instance;

        /// <summary>A rule scoring each pair of a batch in place of the distance (<c>assignmentRule</c>; null = the member's
        /// distance to the request's location).</summary>
        public SimuLean.Rules.RuleAssignment AssignmentRule { get; set; }

        /// <summary>The rail its members share (null: none): it orders their moves along it and, with
        /// <see cref="RailZone.AssignByZone"/>, offers a member only the requests inside its zone.</summary>
        public RailZone Rail { get; set; }

        /// <summary>Batches solved so far (with at least one pair to match).</summary>
        public int Batches { get; private set; }

        /// <summary>Requests served so far.</summary>
        public int Served { get; private set; }

        /// <summary>Some use of the team has a preemption mode (set when it is built): its members and stations report
        /// their preemption statistics.</summary>
        public bool Preemptive { get; set; }

        /// <summary>Requests served by taking members from tasks of lower priority.</summary>
        public int PreemptiveServes { get; private set; }

        /// <summary>The members kept with the items they delivered (<see cref="TransportRelease.WhenItemLeaves"/>): which
        /// member holds which item, and where — read-only for views and tests.</summary>
        public CarrierHolds Holds => holds ?? (holds = new CarrierHolds());
        private CarrierHolds holds;

        // The stations / elements using it (their preemption counters start and reset with it).
        private readonly List<StationResources> uses = new List<StationResources>();
        internal void AddUse(StationResources use) { if (!uses.Contains(use)) uses.Add(use); }

        public void Add(TaskExecutor resource)
        {
            if (resource == null || members.Contains(resource)) return;
            members.Add(resource);
            resource.BecameAvailable += OnBecameAvailable;
        }

        /// <summary>Empties both lists and lists the free members (call after the members' own Start).</summary>
        public void Start()
        {
            holds?.Clear();
            Resources.Reset();
            Requests.Reset();
            listed.Clear();
            Served = PreemptiveServes = Batches = 0;
            tickScheduled = false;
            generation++;   // a batch tick of an earlier run does nothing
            foreach (var u in uses) u.ResetStatistics(Clock.GetSimulationTime(), true);
            Rail?.Start();   // the members stand at their homes now
            foreach (var m in members) if (m.IsAvailable) List(m);
        }

        /// <summary>Warm-up: forgets the requests served so far (its two lists are reset with the model lists).</summary>
        public void ResetStatistics()
        {
            Served = PreemptiveServes = Batches = 0;
            foreach (var u in uses) u.ResetStatistics(Clock.GetSimulationTime(), false);
        }

        /// <summary>Queues <paramref name="request"/> and serves whatever can be served now (possibly this one).</summary>
        public ResourceRequest Request(ResourceRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.State != RequestState.Pending || request.Entry != null)
                throw new InvalidOperationException($"{request} was already made.");
            request.RequestTime = Clock.GetSimulationTime();
            request.Dispatcher = this;
            var requirements = request.Requirements;   // by index: a foreach over the interface boxes its enumerator
            for (int i = 0; i < requirements.Count; i++) if (requirements[i].Count <= 0) anyZeroRequest = true;
            if (request.Preempt != PreemptMode.None) anyPreemptive = Preemptive = true;
            request.Entry = Requests.PushValue(request);
            Dispatch();
            return request;
        }

        /// <summary>Withdraws a pending request. False if it was already served or cancelled.</summary>
        public bool Cancel(ResourceRequest request)
        {
            if (request == null || request.State != RequestState.Pending || request.Entry == null) return false;
            Requests.Remove(request.Entry);
            request.Entry = null;
            request.State = RequestState.Cancelled;
            return true;
        }

        private void OnBecameAvailable(Resource r)
        {
            if (r is TaskExecutor te && !listed.ContainsKey(te)) List(te);
            Dispatch();
        }

        private void List(TaskExecutor r) => listed[r] = Resources.PushValue(r);

        // ── dispatching ──────────────────────────────────────────────────────

        private void Dispatch()
        {
            if (dispatching) { again = true; return; }   // re-entered from a task callback: loop again below
            dispatching = true;
            try
            {
                do
                {
                    again = false;
                    // no free member: nothing can be served — unless a request may take one from lower work
                    if (Resources.Count == 0 && !anyZeroRequest && !anyPreemptive) break;
                    if (Assignment != AssignmentMode.TaskFirst)
                    {
                        if (DispatchByMember()) again = true;   // lists changed: start over
                        continue;
                    }
                    // the first request in order, found without sorting them all: usually it is the one served
                    List<ListEntry> ruled = RequestRule?.Ordered(Requests, Clock);
                    ListEntry first = null;
                    if (ruled != null ? ruled.Count > 0 && (first = ruled[0]) != null && TryServe(first)
                                      : Requests.TryPeek(RequestOrder, out first) && TryServe(first)) { again = true; continue; }
                    // else the others in order (the first already tried)
                    foreach (var reqEntry in ruled ?? Requests.Ordered(RequestOrder))
                    {
                        if (ReferenceEquals(reqEntry, first) || !TryServe(reqEntry)) continue;   // cannot be served yet
                        again = true;                   // lists changed: start over in order
                        break;
                    }
                } while (again);
            }
            finally { dispatching = false; }
        }

        // Serves one request now if its requester can start and every requirement has free members. A stopped station's
        // job cannot start: it does not take the resources away from the others meanwhile — it is served
        // when the station runs again (Retry on its Resumed).
        private bool TryServe(ListEntry reqEntry)
        {
            var request = (ResourceRequest)reqEntry.Value;
            if (WaitsForRequester(request)) return false;
            if (request.Joint != null) return request.Joint.TryServe();   // a part of a request over several teams
            var chosen = Choose(request);
            if (chosen == null) return request.Preempt != PreemptMode.None && TryPreempt(request, reqEntry);
            Serve(request, reqEntry, chosen);
            return true;
        }

        // ── resource first and batch ────────────────────────────────────

        // A request one member serves: the batch and the resource-first choice are about these; the others (several members, a
        // part of a request over several teams) need every free member in view and are served task first.
        private static bool IsSingle(ResourceRequest r)
            => r.Joint == null && r.Requirements.Count == 1 && r.Requirements[0].Count == 1;

        private List<ListEntry> OrderedRequests() => RequestRule?.Ordered(Requests, Clock) ?? Requests.Ordered(RequestOrder);

        // Serves one request in the resource-first or batch way; true when the lists changed.
        private bool DispatchByMember()
        {
            foreach (var m in members) m.MatchLocation = null;   // a member order's "distance" has no request to measure to
            foreach (var e in OrderedRequests())
                if (!IsSingle((ResourceRequest)e.Value) && TryServe(e)) return true;
            return Assignment == AssignmentMode.ResourceFirst ? ResourceFirst() : Batch();
        }

        // The member can serve the single-member request: its requirement's filter accepts it.
        private bool Accepts(ResourceRequest r, ListEntry memberEntry)
        {
            if (Rail != null && !Rail.Serves((TaskExecutor)memberEntry.Value, r)) return false;
            if (!r.Requirements[0].AcceptsFor((TaskExecutor)memberEntry.Value, r)) return false;
            var filter = r.Requirements[0].Query?.Filter(Resources);
            return filter == null || filter(memberEntry);
        }

        // Free members in member order: the first that some request accepts takes the best of those by the request order, read
        // for it (the request field "distance" is measured from it).
        private bool ResourceFirst()
        {
            var pending = Requests.Ordered(null);
            try
            {
                foreach (var me in Resources.Ordered(ResourceOrder))
                {
                    var m = (TaskExecutor)me.Value;
                    if (!m.IsAvailable) continue;
                    foreach (var e in pending) ((ResourceRequest)e.Value).MatchMember = m;
                    foreach (var e in OrderedRequests())
                    {
                        var r = (ResourceRequest)e.Value;
                        if (!IsSingle(r) || WaitsForRequester(r) || !Accepts(r, me)) continue;
                        Clear(pending);
                        Serve(r, e, new List<TaskExecutor>(1) { m });
                        return true;
                    }
                }
            }
            finally { Clear(pending); }
            return PreemptSingles();
        }

        private static void Clear(List<ListEntry> requests)
        {
            foreach (var e in requests) ((ResourceRequest)e.Value).MatchMember = null;
        }

        // No free member can serve the single-member requests left: one with a preemption mode may take a member from lower work.
        private bool PreemptSingles()
        {
            if (!anyPreemptive) return false;
            foreach (var e in OrderedRequests())
            {
                var r = (ResourceRequest)e.Value;
                if (IsSingle(r) && r.Preempt != PreemptMode.None && TryServe(e)) return true;
            }
            return false;
        }

        private bool tickScheduled, inTick;
        private int generation;

        // The batch: the free members (columns, in member order) and the first as many waiting single-member requests that one
        // of them can serve (rows, in request order — the batch decides who goes where, not which requests wait), matched at
        // once by the assignment policy. With a period, only at the period's ticks.
        private bool Batch()
        {
            if (BatchPeriod > 0 && !inTick)
            {
                if (Resources.Count > 0) { if (AnySingleWaiting()) ScheduleTick(); return false; }
                return PreemptSingles();   // nobody free: a request with a preemption mode need not wait for a tick
            }
            var free = new List<ListEntry>();
            foreach (var me in Resources.Ordered(ResourceOrder)) if (((TaskExecutor)me.Value).IsAvailable) free.Add(me);
            if (free.Count == 0) return PreemptSingles();
            var rows = new List<ListEntry>();
            var rowRequests = new List<ResourceRequest>();
            var costRows = new List<double[]>();
            SimuLean.Rules.ChoiceContext ctx = default;
            bool ruled = AssignmentRule != null;
            List<ListEntry> ordered = OrderedRequests();
            if (ruled)
            {
                var waiting = new List<ResourceRequest>(ordered.Count);
                foreach (var e in ordered) waiting.Add((ResourceRequest)e.Value);
                ctx = AssignmentRule.Begin(Clock, waiting, free.Count);
            }
            foreach (var e in ordered)
            {
                if (rows.Count == free.Count) break;
                var r = (ResourceRequest)e.Value;
                if (!IsSingle(r) || WaitsForRequester(r)) continue;
                var row = new double[free.Count];
                bool any = false;
                for (int j = 0; j < free.Count; j++)
                {
                    var m = (TaskExecutor)free[j].Value;
                    double c = !Accepts(r, free[j]) ? double.PositiveInfinity
                             : ruled ? AssignmentRule.Cost(in ctx, r, m, members.IndexOf(m), Clock)
                             : r.Location == null ? 0 : m.DistanceTo(r.Location);
                    if (double.IsNaN(c)) c = double.PositiveInfinity;
                    row[j] = c;
                    if (!double.IsInfinity(c)) any = true;
                }
                if (!any) continue;
                rows.Add(e); rowRequests.Add(r); costRows.Add(row);
            }
            if (rows.Count == 0) return PreemptSingles();
            var cost = new double[rows.Count, free.Count];
            for (int i = 0; i < rows.Count; i++) for (int j = 0; j < free.Count; j++) cost[i, j] = costRows[i][j];
            int[] match = (AssignmentPolicy ?? HungarianAssignment.Instance).Assign(cost);
            Batches++;
            bool served = false;
            for (int i = 0; i < rows.Count; i++)
            {
                int j = i < match.Length ? match[i] : -1;
                if (j < 0 || j >= free.Count || double.IsInfinity(cost[i, j])) continue;
                var r = rowRequests[i];
                var m = (TaskExecutor)free[j].Value;
                // an earlier pair's task may have changed the lists (a member freed at once, a request withdrawn)
                if (r.State != RequestState.Pending || r.Entry != rows[i] || !m.IsAvailable || !listed.ContainsKey(m)) continue;
                Serve(r, rows[i], new List<TaskExecutor>(1) { m });
                served = true;
            }
            return served || PreemptSingles();
        }

        private bool AnySingleWaiting()
        {
            foreach (var e in Requests.Ordered(null))
            {
                var r = (ResourceRequest)e.Value;
                if (IsSingle(r) && !WaitsForRequester(r)) return true;
            }
            return false;
        }

        // The next tick of the batch period (now, when now is one): a timetable of the team, not a member's work.
        private void ScheduleTick()
        {
            if (tickScheduled) return;
            double now = Clock.GetSimulationTime();
            double at = Math.Ceiling(now / BatchPeriod - 1e-9) * BatchPeriod;
            tickScheduled = true;
            Clock.ScheduleEvent(new BatchTick(this, generation), Math.Max(0, at - now));
        }

        private void Tick(int forGeneration)
        {
            if (forGeneration != generation) return;
            tickScheduled = false;
            inTick = true;
            try { Dispatch(); }
            finally { inTick = false; }
        }

        private sealed class BatchTick : IEvent
        {
            private readonly ResourceDispatcher d; private readonly int generation;
            public BatchTick(ResourceDispatcher d, int generation) { this.d = d; this.generation = generation; }
            public void Execute() => d.Tick(generation);
        }

        // ── joint requests over several teams ──────────────────────────

        // What this dispatcher would give the part now — free members, else (with a preemption mode) members taken from
        // lower work — without acting; false when it cannot be served now.
        internal bool Plan(ResourceRequest request, out List<TaskExecutor> chosen, out List<TaskExecutor> victims)
        {
            victims = null;
            chosen = null;
            if (WaitsForRequester(request)) return false;
            chosen = Choose(request);
            if (chosen != null) return true;
            if (request.Preempt == PreemptMode.None) return false;
            return PlanPreemption(request, out chosen, out victims);
        }

        // Serves a planned part: its victims give their work back, then it is served.
        internal void Commit(ResourceRequest request, List<TaskExecutor> chosen, List<TaskExecutor> victims)
        {
            if (victims != null)
            {
                PreemptiveServes++;
                foreach (var v in victims) v.Preempt(request.Preempt);
            }
            Serve(request, request.Entry, chosen);
        }

        // Holds dispatching while a joint request serves its parts (true = it was not dispatching: resume it after).
        internal bool Suspend()
        {
            if (dispatching) return false;
            dispatching = true;
            again = false;
            return true;
        }

        internal void ResumeDispatch()
        {
            dispatching = false;
            Dispatch();   // what was queued meanwhile (a victim's work asking again, a member freed)
        }

        // ── preemption ──────────────────────────────────────────────────

        // Probe entries of the members (not listed while busy), so a requirement's filter reads a busy member's fields.
        private readonly Dictionary<TaskExecutor, ListEntry> probes = new Dictionary<TaskExecutor, ListEntry>();

        // No free member meets the request: free ones first, then members taken from tasks of strictly lower priority —
        // the lowest priority first, ties the one that started its task last. All or nothing: only when the whole request
        // can then be served. Runs only for a request with a preemption mode, over this team's members.
        private bool TryPreempt(ResourceRequest request, ListEntry reqEntry)
        {
            if (!PlanPreemption(request, out var chosen, out var victims)) return false;
            PreemptiveServes++;
            foreach (var v in victims) v.Preempt(request.Preempt);   // their work asks again (dispatching re-entered: queued)
            Serve(request, reqEntry, chosen);
            return true;
        }

        // The members a preempting request would get (free ones first, then victims), without acting.
        private bool PlanPreemption(ResourceRequest request, out List<TaskExecutor> chosen, out List<TaskExecutor> victims)
        {
            chosen = new List<TaskExecutor>();
            choosing = chosen;
            choosingFor = request;
            victims = null;
            foreach (var m in members) m.MatchLocation = request.Location;
            var requirements = request.Requirements;
            for (int i = 0; i < requirements.Count; i++)
            {
                var req = requirements[i];
                choosingReq = req;
                ListQuery q = ChooseQuery(req.Query);
                var filter = req.Query?.Filter(Resources);
                for (int need = req.Count; need > 0; need--)
                {
                    if (Resources.TryPeek(q, out var e)) { chosen.Add((TaskExecutor)e.Value); continue; }
                    var victim = Victim(request, req, filter, chosen);
                    if (victim == null) return false;
                    chosen.Add(victim);
                    (victims ?? (victims = new List<TaskExecutor>())).Add(victim);
                }
            }
            return victims != null;   // (none: Choose would have served it)
        }

        private TaskExecutor Victim(ResourceRequest request, ResourceRequirement req, Func<ListEntry, bool> filter, List<TaskExecutor> chosen)
        {
            TaskExecutor best = null;
            foreach (var m in members)
            {
                if (chosen.Contains(m) || !m.CanBePreemptedFor(request.Priority, request.Preempt)) continue;
                if (Rail != null && !Rail.Serves(m, request)) continue;
                if (!req.AcceptsFor(m, request)) continue;
                if (filter != null && !filter(ProbeOf(m))) continue;
                if (best != null)
                {
                    double p = m.CurrentTask.Priority, bp = best.CurrentTask.Priority;
                    if (p > bp || (p == bp && !(m.CurrentTask.StartTime > best.CurrentTask.StartTime))) continue;
                }
                best = m;
            }
            return best;
        }

        private ListEntry ProbeOf(TaskExecutor m)
        {
            if (!probes.TryGetValue(m, out var e)) probes[m] = e = new ListEntry { Value = m };
            e.PushTime = m.IdleSince;
            return e;
        }

        /// <summary>The members whose fields meet <paramref name="query"/>'s conditions now, in member order (every member for
        /// a null query). Read through the same filter as a requirement's, so a group of members named by a condition (a
        /// downtime's <c>Team[shift == day]</c>) is the group a requirement with that condition would draw from.</summary>
        public List<TaskExecutor> MembersWhere(ListQuery query)
        {
            var filter = query?.Filter(Resources);
            var found = new List<TaskExecutor>();
            foreach (var m in members) if (filter == null || filter(ProbeOf(m))) found.Add(m);
            return found;
        }

        /// <summary>Serves what can be served now — e.g. after a requester's stop ended (a stopped station's process
        /// requests wait).</summary>
        public void Retry() => Dispatch();

        // A process (or setup) request of a stopped element (any active stop: off shift, failure, an AfterCurrent stop in
        // effect) waits; transport requests do not (the item may still be carried away), nor a repair crew's.
        private static bool WaitsForRequester(ResourceRequest request)
            => (request.TaskType == TaskType.Process || request.TaskType == TaskType.Setup)
               && !request.ServeWhileDown && request.Requester != null && request.Requester.IsDown;

        // All requirements at once, or null.
        private List<TaskExecutor> Choose(ResourceRequest request)
        {
            var chosen = new List<TaskExecutor>();
            choosing = chosen;
            choosingFor = request;
            foreach (var m in members) m.MatchLocation = request.Location;   // "distance" = to this request
            var requirements = request.Requirements;   // by index: a foreach over the interface boxes its enumerator
            for (int i = 0; i < requirements.Count; i++)
            {
                var req = requirements[i];
                choosingReq = req;
                ListQuery q = ChooseQuery(req.Query);
                // the best free member, then the next best (the chosen ones are filtered out): the first ones of the
                // stable order without sorting every free member for every request
                for (int need = req.Count; need > 0; need--)
                {
                    if (!Resources.TryPeek(q, out var e)) return null;
                    chosen.Add((TaskExecutor)e.Value);
                }
            }
            return chosen;
        }

        // The query of a requirement for Choose — its filter, then a free member not chosen yet for this request (read
        // from `choosing`, the request being chosen), then the resource order: built once per requirement query, not at
        // every dispatch; built again if ResourceOrder changes.
        private readonly Dictionary<ListQuery, ListQuery> chooseQueries = new Dictionary<ListQuery, ListQuery>();
        private ListQuery chooseAny, chooseOrder;
        private List<TaskExecutor> choosing;
        private ResourceRequest choosingFor;   // the request being chosen for (a rail's zones)
        private ResourceRequirement choosingReq;   // its requirement being met (its terms read the request)

        private ListQuery ChooseQuery(ListQuery query)
        {
            if (!ReferenceEquals(chooseOrder, ResourceOrder)) { chooseQueries.Clear(); chooseAny = null; chooseOrder = ResourceOrder; }
            if (query == null) return chooseAny ?? (chooseAny = ChooseQueryOf(ListQuery.All));
            if (!chooseQueries.TryGetValue(query, out var q)) chooseQueries[query] = q = ChooseQueryOf(query);
            return q;
        }

        private ListQuery ChooseQueryOf(ListQuery query)
            => query.Where(e => e.Value is TaskExecutor r && r.IsAvailable && !choosing.Contains(r)
                                && (Rail == null || Rail.Serves(r, choosingFor))
                                && (choosingReq == null || choosingReq.AcceptsFor(r, choosingFor))).Then(ResourceOrder);

        private void Serve(ResourceRequest request, ListEntry reqEntry, List<TaskExecutor> chosen)
        {
            Requests.Take(reqEntry);
            request.Entry = null;
            foreach (var r in chosen)
                if (listed.TryGetValue(r, out var e)) { Resources.Take(e); listed.Remove(r); }
            request.State = RequestState.Assigned;
            request.AssignTime = Clock.GetSimulationTime();
            request.Assigned = chosen;
            Served++;
            // a member on its own work that gives way (parking, an opportunity charge) ends it first: the requester plans
            // the task from where it is then
            foreach (var r in chosen) r.YieldForTask();
            request.OnAssigned(request, chosen);
            // A resource the requester gave no task goes back to the free list.
            foreach (var r in chosen)
                if (r.IsAvailable && !listed.ContainsKey(r)) List(r);
        }
    }
}
