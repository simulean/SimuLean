using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean.Resources
{
    /// <summary>
    /// One kind of resource a request needs: <see cref="Count"/> resources matching <see cref="Query"/> (a filter
    /// over the dispatcher's resource list — e.g. <c>skill == welding</c>; null = any). Several requirements in one
    /// request cover "an operator and a tool".
    /// <para><see cref="Team"/>: the team this requirement takes its members from —
    /// null = the use's team (<see cref="StationResources.Dispatcher"/>). A station's use may so need a crane of one team
    /// and a driver of another; <see cref="StationResources.Order"/> says whether they are taken all at once or in order.</para>
    /// </summary>
    public sealed class ResourceRequirement
    {
        public ResourceRequirement(int count = 1, ListQuery query = null, string label = null, ResourceDispatcher team = null)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), "A requirement needs at least one resource.");
            Count = count; Query = query; Label = label; Team = team;
        }

        public int Count { get; }
        public ListQuery Query { get; }

        /// <summary>The member conditions of <see cref="Query"/> as written (null when built from a query, not a text): the
        /// build checks them against the fields of the team the members come from.</summary>
        public string QueryText { get; internal set; }

        /// <summary>The team its members come from; null = the use's team.</summary>
        public ResourceDispatcher Team { get; }

        /// <summary>Optional description (e.g. the required skill) shown in lists and reports.</summary>
        public string Label { get; }

        private List<RequestTerm> terms;

        /// <summary>Conditions that compare a member's field with a field of the request being served
        /// (<c>level == lane.level</c>: a shuttle serves only the moves of its own level).</summary>
        public IReadOnlyList<RequestTerm> RequestTerms => terms ?? (IReadOnlyList<RequestTerm>)Array.Empty<RequestTerm>();

        /// <summary>Adds a condition on the member against the request (see <see cref="RequestTerms"/>); returns itself.</summary>
        public ResourceRequirement WithRequestTerm(RequestTerm term)
        {
            if (term != null) (terms ?? (terms = new List<RequestTerm>())).Add(term);
            return this;
        }

        /// <summary>A requirement for one member with the same query, label and request terms (a member asked for again
        /// after one is lost or taken over); any member for a null <paramref name="need"/>.</summary>
        public static ResourceRequirement OneOf(ResourceRequirement need)
        {
            var one = new ResourceRequirement(1, need?.Query, need?.Label);
            if (need?.terms != null) foreach (var t in need.terms) one.WithRequestTerm(t);
            return one;
        }

        /// <summary>True when <paramref name="member"/> meets every request term for <paramref name="request"/> (always without
        /// terms or without a request).</summary>
        public bool AcceptsFor(Resource member, ResourceRequest request)
        {
            if (terms == null || request == null || member == null) return true;
            foreach (var t in terms) if (!t.Holds(member, request)) return false;
            return true;
        }
    }

    /// <summary>
    /// One condition of a requirement that reads the request it serves: the member's <see cref="MemberField"/> compared by
    /// <see cref="Op"/> with the request's rooted field <see cref="RequestField"/> (<c>lane.level</c>, <c>item.aisle</c>,
    /// <c>origin.zone</c>, <c>destination.name</c>). Written in a requirement's query as an unquoted rooted name on the right
    /// (<c>level == lane.level</c>); a quoted value stays a constant. Numbers compare as numbers, anything else as text; a
    /// missing value on either side never holds; a request without the root (no lane, no load) is not bound by it.
    /// </summary>
    public sealed class RequestTerm
    {
        public RequestTerm(string memberField, ListOp op, string requestField)
        {
            MemberField = memberField ?? throw new ArgumentNullException(nameof(memberField));
            Op = op;
            RequestField = requestField ?? throw new ArgumentNullException(nameof(requestField));
        }

        public string MemberField { get; }
        public ListOp Op { get; }
        public string RequestField { get; }

        /// <summary>True when the member's field compares as asked with the request's; true as well for a request without
        /// the root (a storage's output carried by the same team has no lane: any member may take it).</summary>
        public bool Holds(Resource member, ResourceRequest request)
        {
            if (!request.HasRoot(RequestField)) return true;
            double a = member.GetListNumber(MemberField), b = request.GetListNumber(RequestField);
            if (!double.IsNaN(a) && !double.IsNaN(b)) return Compare(a.CompareTo(b));
            string ta = member.GetListText(MemberField), tb = request.GetListText(RequestField);
            if (ta == null && !double.IsNaN(a)) ta = a.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (tb == null && !double.IsNaN(b)) tb = b.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (ta == null || tb == null) return false;
            return Compare(string.CompareOrdinal(ta, tb));
        }

        private bool Compare(int c)
        {
            switch (Op)
            {
                case ListOp.NotEqual: return c != 0;
                case ListOp.Less: return c < 0;
                case ListOp.LessOrEqual: return c <= 0;
                case ListOp.Greater: return c > 0;
                case ListOp.GreaterOrEqual: return c >= 0;
                default: return c == 0;
            }
        }

        public override string ToString() => $"{MemberField} {ListQuerySpec.OpText(Op)} {RequestField}";
    }

    /// <summary>
    /// What the work of a request is expected to be, told by the requester to whoever plans the team's work ahead
    /// (<see cref="ResourceRequest.Estimate"/>). Asked while the request waits: it must change nothing and draw nothing.
    /// NaN = unknown.
    /// </summary>
    public interface IWorkEstimate
    {
        /// <summary>Where the work leaves the member (null = not known).</summary>
        string EndPlace { get; }
        /// <summary>The expected time to load, of the loaded move and to unload; null = the member's own.</summary>
        double? Load { get; }
        double? Travel { get; }
        double? Unload { get; }
        /// <summary>The expected time of work that is not a transport.</summary>
        double Work { get; }
    }

    public enum RequestState { Pending, Assigned, Cancelled }

    /// <summary>
    /// A request for resources made to a <see cref="ResourceDispatcher"/> by an element (a station, a transport
    /// request). It waits in the dispatcher's request list until <b>all</b> its requirements can be met at once;
    /// then <see cref="OnAssigned"/> receives the resources and must give each a task
    /// (<see cref="TaskExecutor.Execute"/>) — resources left without a task go back to the dispatcher. The
    /// resources are released when their tasks end (the task type decides where: transport at the unload,
    /// setup / process at their end, or after a <c>Hold</c>).
    /// <para>List fields (for request-order rules): <c>priority</c>, <c>requestTime</c>, <c>count</c> (resources
    /// needed), text <c>station</c> (requester name), <c>taskType</c>, <c>skill</c> (the first requirement's
    /// label), <c>oldestItemTime</c> (the time of the oldest item the request works for, <see cref="OldestItemTime"/>),
    /// <c>dueTime</c> (<see cref="DueTime"/>), <c>distance</c> (from the member being matched to <see cref="Location"/> — a team whose <c>assignment</c> is
    /// ResourceFirst orders its requests for each free member; 0 when no member is being matched);
    /// plus <c>age</c> from the list, and user fields of the list. Roots: <c>origin.x</c> (the requesting element),
    /// <c>item.x</c> (the load the request is for, <see cref="Item"/>: its labels and built-ins), <c>destination.x</c>
    /// (where that load goes, <see cref="Destination"/>: its properties and built-ins — <c>destination.content</c> orders a
    /// fleet's deliveries by how full each destination is) and <c>lane.x</c> (the storage lane a storage's move works at,
    /// <see cref="Lane"/>); a root the request does not have reads as missing. A requirement may compare a member's field with
    /// one of these (<see cref="RequestTerm"/>: <c>level == lane.level</c>).</para>
    /// </summary>
    public sealed class ResourceRequest : IItemFields
    {
        private readonly List<ResourceRequirement> requirements = new List<ResourceRequirement>();

        public ResourceRequest(Element requester, TaskType taskType, Action<ResourceRequest, IReadOnlyList<TaskExecutor>> onAssigned,
                               params ResourceRequirement[] requirements)
        {
            Requester = requester;
            TaskType = taskType;
            OnAssigned = onAssigned ?? throw new ArgumentNullException(nameof(onAssigned));
            if (requirements == null || requirements.Length == 0) this.requirements.Add(new ResourceRequirement());
            else this.requirements.AddRange(requirements);
        }

        // The requirements copied once from a station's list (not copied to an array first).
        internal ResourceRequest(Element requester, TaskType taskType, Action<ResourceRequest, IReadOnlyList<TaskExecutor>> onAssigned,
                                 IReadOnlyList<ResourceRequirement> requirements)
        {
            Requester = requester;
            TaskType = taskType;
            OnAssigned = onAssigned ?? throw new ArgumentNullException(nameof(onAssigned));
            if (requirements == null || requirements.Count == 0) this.requirements.Add(new ResourceRequirement());
            else this.requirements.AddRange(requirements);
        }

        public Element Requester { get; }
        public TaskType TaskType { get; }
        public IReadOnlyList<ResourceRequirement> Requirements => requirements;
        public Action<ResourceRequest, IReadOnlyList<TaskExecutor>> OnAssigned { get; }

        /// <summary>Higher first when the request order ranks by priority (default 1). With a preemption mode it also
        /// decides which tasks it may take a member from: those of strictly lower priority.</summary>
        public double Priority { get; set; } = 1;

        /// <summary>Its turn among those of equal priority, for a request order that reads it (<c>turn</c>): the lowest first. 0 = it
        /// takes none (it goes before those that do). It never takes a member from a task.</summary>
        public int Turn { get; set; }

        /// <summary>What it does when no member that meets its requirements is free (default
        /// <see cref="PreemptMode.None"/>: wait).</summary>
        public PreemptMode Preempt { get; set; }

        /// <summary>Where the work starts (e.g. the pick-up location); the resources' <c>distance</c> field is
        /// measured to it. Null = nowhere in particular.</summary>
        public string Location { get; set; }

        /// <summary>The time of the oldest item this request works for, set by the requester before it asks (e.g. a
        /// sequencing station: the call-off time of its lot's oldest order). NaN (default) = the <see cref="RequestTime"/>.
        /// List field <c>oldestItemTime</c>: a request order <c>|oldestItemTime</c> serves the work whose oldest item has
        /// waited longest first.</summary>
        public double OldestItemTime { get; set; } = double.NaN;

        /// <summary>When its work should have ended (absolute model time; NaN = it has no due time). List field <c>dueTime</c>
        /// (+∞ without one): the request order <c>|dueTime</c> serves what is due first.</summary>
        public double DueTime { get; set; } = double.NaN;

        /// <summary>The place its load goes to takes it from then on (absolute model time; NaN = at any time).</summary>
        public double NotBefore { get; set; } = double.NaN;

        /// <summary>How much of its member's capacity its load takes (<see cref="ResourceDispatcher.Capacity"/>).</summary>
        public double Size { get; set; } = 1;

        /// <summary>The load this request is for (a carrier's item, a station's job item); null = none. Field root
        /// <c>item.x</c>.</summary>
        public Item Item { get; set; }

        /// <summary>Where that load goes (a carrier's destination); null = none. Field root <c>destination.x</c>.</summary>
        public Element Destination { get; set; }

        /// <summary>The storage lane a storage's move works at (a put-away's lane, the lane a retrieval or a relocation digs);
        /// null = none. Field root <c>lane.x</c>: <c>lane.level</c>, <c>lane.id</c>, the lane's properties (<c>lane.aisle</c>).</summary>
        public IListFieldSource Lane { get; set; }

        /// <summary>Where the work ends, when the requester knows it when it asks (a storage's move: the lane or the point it
        /// delivers to); null = not known yet. A rail team with zones offers the request only to members whose zone holds it
        /// (<see cref="RailZone.Serves"/>).</summary>
        public string DropLocation { get; set; }

        /// <summary>The work it asks for: the same object when the same work asks again with another request (its member was
        /// taken away, its wait was given up); the request itself when the requester says nothing. A planner knows the
        /// work by it.</summary>
        public object Work { get => work ?? this; set => work = value; }
        private object work;

        /// <summary>What its work is expected to take (null = the requester does not say).</summary>
        public IWorkEstimate Estimate { get; set; }

        /// <summary>Served while its requester is stopped (a repair crew comes because the element is down). Other
        /// process requests of a stopped element wait for its resume.</summary>
        public bool ServeWhileDown { get; set; }

        /// <summary>Whether it is for work that its requester has in hand and that goes on under a stop, asked each time (null =
        /// it is not): that work must be served, or neither it nor a stop that waits for it would ever end.</summary>
        internal Func<bool> ForWorkInHand { get; set; }

        public RequestState State { get; internal set; } = RequestState.Pending;
        public double RequestTime { get; internal set; } = double.NaN;
        public double AssignTime { get; internal set; } = double.NaN;

        /// <summary>The resources it got (empty until assigned).</summary>
        public IReadOnlyList<TaskExecutor> Assigned { get; internal set; } = Array.Empty<TaskExecutor>();

        internal ListEntry Entry;

        /// <summary>The member a dispatcher is matching it with (its <c>distance</c> field is measured from it); null otherwise.</summary>
        internal TaskExecutor MatchMember;

        /// <summary>The dispatcher it was made to (set by <see cref="ResourceDispatcher.Request"/>).</summary>
        public ResourceDispatcher Dispatcher { get; internal set; }

        /// <summary>One part of a request over several teams served all at once: the dispatcher serves it only when
        /// every part can be served now.</summary>
        internal JointRequest Joint;

        public int TotalCount
        {
            get { int n = 0; foreach (var r in requirements) n += r.Count; return n; }
        }

        public double GetListNumber(string field)
        {
            if (TryRoot(field, out var v)) return v.Missing || v.IsText ? double.NaN : v.Number;
            switch (field)
            {
                case "priority": return Priority;
                case "turn": return Turn;
                case "requestTime": return RequestTime;
                case "count": return TotalCount;
                case "oldestItemTime": return double.IsNaN(OldestItemTime) ? RequestTime : OldestItemTime;
                case "dueTime": return double.IsNaN(DueTime) ? double.PositiveInfinity : DueTime;
                case "distance": return MatchMember == null || Location == null ? 0 : MatchMember.DistanceTo(Location);
            }
            return double.NaN;
        }

        public string GetListText(string field)
        {
            // origin.x / item.x / destination.x: the requesting element, its load, where the load goes
            if (TryRoot(field, out var v)) return v.Missing ? null : v.ToString();
            switch (field)
            {
                case "location": return Location;
                case "taskType": return TaskType.ToString();
                case "skill": return requirements.Count > 0 ? requirements[0].Label : null;
            }
            return null;
        }

        /// <summary>True when the request has what the rooted <paramref name="field"/> reads: its requester, its load, its
        /// destination or its lane (a request term on a root it lacks does not apply to it).</summary>
        internal bool HasRoot(string field)
        {
            if (field == null) return false;
            if (field.StartsWith("origin.", StringComparison.Ordinal)) return Requester != null;
            if (field.StartsWith("item.", StringComparison.Ordinal)) return Item != null;
            if (field.StartsWith("destination.", StringComparison.Ordinal)) return Destination != null;
            if (field.StartsWith("lane.", StringComparison.Ordinal)) return Lane != null;
            return false;
        }

        // a rooted field: origin.x (the requester), item.x (its load), destination.x (where the load goes), lane.x (the lane a
        // storage's move works at); a root the request does not have reads as missing
        private bool TryRoot(string field, out SimuLean.Expressions.ExprValue value)
        {
            value = default;
            if (field == null) return false;
            if (field.StartsWith("origin.", StringComparison.Ordinal))
                value = SimuLean.Expressions.EntityScope.OfElement(Requester, field.Substring(7));
            else if (field.StartsWith("item.", StringComparison.Ordinal))
                value = Item == null ? SimuLean.Expressions.ExprValue.None
                      : SimuLean.Expressions.EntityScope.OfItem(Item, field.Substring(5), Dispatcher?.Clock?.GetSimulationTime() ?? RequestTime);
            else if (field.StartsWith("destination.", StringComparison.Ordinal))
                value = Destination == null ? SimuLean.Expressions.ExprValue.None
                      : SimuLean.Expressions.EntityScope.OfElement(Destination, field.Substring(12));
            else if (field.StartsWith("lane.", StringComparison.Ordinal))
                value = OfLane(field.Substring(5));
            else return false;
            return true;
        }

        // a field of the lane the move works at: a number when it has one, else its text
        private SimuLean.Expressions.ExprValue OfLane(string name)
        {
            if (Lane == null) return SimuLean.Expressions.ExprValue.None;
            double n = Lane.GetListNumber(name);
            if (!double.IsNaN(n)) return SimuLean.Expressions.ExprValue.Of(n);
            string t = Lane.GetListText(name);
            return t == null ? SimuLean.Expressions.ExprValue.None : SimuLean.Expressions.ExprValue.Of(t);
        }

        public override string ToString() => $"{TaskType} request from {Requester?.Name ?? "?"} ({TotalCount} resources, {State})";
    }

    /// <summary>
    /// A request whose requirements come from several teams, served <b>all at once</b>: one part per team,
    /// each pending in its own dispatcher's list (so each team's request waits count it). A dispatcher that could serve its
    /// part asks the joint request, which plans every part (free members, or members taken from lower work when the parts
    /// have a preemption mode) and serves them all only when every part can be served now — all or nothing across teams.
    /// </summary>
    internal sealed class JointRequest
    {
        internal readonly List<ResourceRequest> Parts = new List<ResourceRequest>();
        /// <summary>True while the parts are being posted: none is served before all are pending.</summary>
        internal bool Posting;

        private readonly List<List<TaskExecutor>> chosen = new List<List<TaskExecutor>>();
        private readonly List<List<TaskExecutor>> victims = new List<List<TaskExecutor>>();

        internal bool TryServe()
        {
            if (Posting) return false;
            foreach (var p in Parts) if (p.State != RequestState.Pending || p.Entry == null) return false;
            chosen.Clear(); victims.Clear();
            foreach (var p in Parts)
            {
                if (!p.Dispatcher.Plan(p, out var c, out var v)) return false;
                chosen.Add(c); victims.Add(v);
            }
            // serve every part; the dispatchers do not dispatch meanwhile (a victim asking again is queued)
            var held = new List<ResourceDispatcher>();
            foreach (var p in Parts) if (p.Dispatcher.Suspend()) held.Add(p.Dispatcher);
            try
            {
                for (int i = 0; i < Parts.Count; i++) Parts[i].Dispatcher.Commit(Parts[i], chosen[i], victims[i]);
            }
            finally { foreach (var d in held) d.ResumeDispatch(); }
            return true;
        }
    }
}
