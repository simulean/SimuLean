using System;
using System.Collections.Generic;
using SimuLean.Transport;

namespace SimuLean.Resources
{
    /// <summary>The axis of the model a <see cref="RailZone"/> runs along.</summary>
    public enum RailAxis { X, Y, Z }

    /// <summary>
    /// <b>A rail shared by the members of one team</b> (two stacking cranes on one block, the quay cranes along one ship):
    /// the members stand along one axis in a fixed order and never pass or come closer than <see cref="Gap"/>.
    /// <para>Each member <b>holds an interval</b> of the rail: its position while it stands, the stretch it sweeps
    /// (from where it is to where it goes) while it moves. A move along the rail asks for its stretch
    /// (<see cref="Enter"/>, from the member's travel step); when that stretch, with the gap, overlaps what a neighbour
    /// holds, the member waits in <see cref="ResourceStates.ZONE_WAIT"/> (busy: it is on a task). Waiting moves are
    /// served oldest first, and a younger move never takes rail an older waiting one needs (no starvation).</para>
    /// <para>A neighbour in the way <b>gives way</b> when it can: a free member drives aside to the nearest point that
    /// clears the stretch (its own work, not a task); a member that waits for a younger move of its own is moved aside
    /// first (or simply goes on its own move when that already clears the stretch). A member at work (moving, loading,
    /// processing) or stopped is waited for. Pushes chain along the rail, all or nothing.</para>
    /// <para>With <see cref="AssignByZone"/> a member is offered only the requests whose pick-up (and drop, when the
    /// requester knows it: <see cref="ResourceRequest.DropLocation"/>) lie inside its zone (<see cref="SetZone"/>; no zone =
    /// the whole rail). Positions are the coordinates of the members' points along <see cref="Axis"/> (the model's points,
    /// read live), so the team travels by <see cref="AxisTravel"/> or <see cref="StraightTravel"/>.</para>
    /// <para><b>Level crossings</b> (<see cref="AddCrossing"/>): nodes of the vehicles' network where a lane crosses the
    /// rail. Each member stands on legs (<see cref="SetLegs"/>: spans along the axis from its position); a leg over a
    /// crossing closes it to the vehicles (<see cref="TrafficControl.Close"/>). A move whose sweep would bring a leg over a
    /// crossing a vehicle holds waits in <see cref="ResourceStates.CROSSING_WAIT"/> — the barrier is down meanwhile, no
    /// vehicle enters it — and keeps its stretch from younger moves; it goes once the crossing is clear. A crossing opens
    /// when no leg is over it any more.</para>
    /// <para><b>Lanes</b> (<see cref="SetLane"/>, off by default): members on different lanes run on separate tracks of the
    /// same geometry (the level shuttles of one aisle, one per level): the order, the gap, waiting and giving way hold only
    /// among the members of one lane, so members of different lanes pass each other freely. Without lanes every member is
    /// on one track.</para>
    /// </summary>
    public sealed class RailZone
    {
        private const double Eps = 1e-9;

        private readonly TransportNetwork points;
        private readonly List<Member> members = new List<Member>();        // in rail order once started
        private readonly Dictionary<TaskExecutor, Member> byExecutor = new Dictionary<TaskExecutor, Member>();
        private readonly List<Claim> claims = new List<Claim>();
        private readonly List<Member> toGo = new List<Member>();
        private readonly List<Member> order = new List<Member>();
        private readonly List<List<Member>> lanes = new List<List<Member>>();   // the members of each lane, in rail order
        private long seq;
        private bool processing, again;
        // the level crossings with their position along the axis, the members' leg spans (pairs from, to), a buffer
        private readonly List<(LevelCrossing crossing, double at)> crossings = new List<(LevelCrossing, double)>();
        private double[] legs;
        private readonly List<LevelCrossing> covered = new List<LevelCrossing>(), standing = new List<LevelCrossing>();

        public RailZone(string name, TransportNetwork points, RailAxis axis, double gap, double from = double.NaN, double to = double.NaN)
        {
            Name = name;
            this.points = points ?? throw new ArgumentNullException(nameof(points));
            if (double.IsNaN(gap) || gap < 0 || double.IsInfinity(gap)) throw new ArgumentException("A rail's gap must be 0 or more.", nameof(gap));
            Axis = axis;
            Gap = gap;
            if (!double.IsNaN(from) && !double.IsNaN(to) && !(from < to))
                throw new ArgumentException($"A rail's ends must be in order (from {from} < to {to}).");
            From = from;
            To = to;
        }

        /// <summary>The team's name (messages).</summary>
        public string Name { get; }

        /// <summary>The axis the members move along.</summary>
        public RailAxis Axis { get; }

        /// <summary>The smallest distance between two neighbours' positions (their bodies and the safety distance).</summary>
        public double Gap { get; }

        /// <summary>The rail's ends along the axis (NaN = open): a move whose target leaves no room for the members on
        /// either side of it fails.</summary>
        public double From { get; }
        public double To { get; }

        /// <summary>A node of the vehicles' network where a lane crosses the rail (its position along the axis is the
        /// node's): the members' legs close it while they are over it.</summary>
        public void AddCrossing(LevelCrossing crossing)
        {
            if (crossing == null) throw new ArgumentNullException(nameof(crossing));
            foreach (var c in crossings) if (c.crossing == crossing) return;
            crossings.Add((crossing, Coordinate(crossing.Node)));
        }

        /// <summary>The level crossings of the rail, in the order added.</summary>
        public IReadOnlyList<LevelCrossing> Crossings
        {
            get { var list = new List<LevelCrossing>(crossings.Count); foreach (var c in crossings) list.Add(c.crossing); return list; }
        }

        /// <summary>The members' legs: pairs (from, to) of offsets along the axis from a member's position (a quay crane's
        /// two land legs: −9, −7, 7, 9). Null / empty: no legs, nothing is closed.</summary>
        public void SetLegs(double[] spans) => legs = CheckLegs(spans, "the team");

        /// <summary>One member's own legs (null: the team's).</summary>
        public void SetLegs(TaskExecutor executor, double[] spans) => Of(executor).Legs = CheckLegs(spans, "'" + executor?.Name + "'");

        /// <summary>A member's legs (pairs from, to; null: none).</summary>
        public double[] LegsOf(TaskExecutor executor) => Of(executor).Legs ?? legs;

        private double[] CheckLegs(double[] spans, string whose)
        {
            if (spans == null || spans.Length == 0) return null;
            if (spans.Length % 2 != 0)
                throw new ArgumentException($"Rail of team '{Name}': the legs of {whose} are pairs from, to (got {spans.Length} numbers).");
            for (int k = 0; k < spans.Length; k += 2)
                if (double.IsNaN(spans[k]) || double.IsNaN(spans[k + 1]) || double.IsInfinity(spans[k]) || double.IsInfinity(spans[k + 1]) || spans[k] > spans[k + 1])
                    throw new ArgumentException($"Rail of team '{Name}': leg {k / 2 + 1} of {whose} must run from a number to one not below it (got {spans[k]}, {spans[k + 1]}).");
            return (double[])spans.Clone();
        }

        /// <summary>The level crossings a member's legs are over now (or it waits to bring them over).</summary>
        public IReadOnlyList<LevelCrossing> CrossingsOf(TaskExecutor executor) => Of(executor).Crossings;

        /// <summary>Offer a member only the requests inside its zone (default on).</summary>
        public bool AssignByZone { get; set; } = true;

        /// <summary>At each run's start every member stands at a point drawn uniformly in its zone (no zone = the whole
        /// rail), within the rail's ends and <see cref="Gap"/> from its neighbours in rail order, each from its own stream
        /// (<see cref="SetStartDraw"/>), instead of at its home. Off by default: nothing is drawn.</summary>
        public bool StartInZone { get; set; }

        /// <summary>A member's own draw of its start point (<see cref="StartInZone"/>): a number in [0, 1) per run, from the
        /// member's stream.</summary>
        public void SetStartDraw(TaskExecutor executor, Func<double> draw) => Of(executor).StartDraw = draw;

        /// <summary>Moves that had to wait for their stretch of rail (since start).</summary>
        public int Waits { get; private set; }

        /// <summary>Moves made to give way to another member (since start).</summary>
        public int Yields { get; private set; }

        /// <summary>The members in rail order (by position along the axis; fixed once the run starts). With lanes, every lane's
        /// members mixed in that order: neighbours here may be on different lanes, closer than the gap.</summary>
        public IReadOnlyList<TaskExecutor> Order
        {
            get
            {
                var list = new List<TaskExecutor>(members.Count);
                foreach (var m in members) list.Add(m.Executor);
                return list;
            }
        }

        /// <summary>Adds a member and its two give-way points (nodes of <paramref name="points"/> without tracks, moved by the
        /// rail to where the member is sent aside; the one it stands on is never moved).</summary>
        public void Add(TaskExecutor executor, string giveWayA, string giveWayB, double zoneFrom = double.NaN, double zoneTo = double.NaN)
        {
            if (executor == null) throw new ArgumentNullException(nameof(executor));
            if (byExecutor.ContainsKey(executor)) return;
            var m = new Member { Executor = executor, GiveWayA = giveWayA, GiveWayB = giveWayB, Zone = this, Peers = members };
            members.Add(m);
            byExecutor[executor] = m;
            SetZone(executor, zoneFrom, zoneTo);
        }

        /// <summary>The stretch of rail a member serves (<see cref="AssignByZone"/>); NaN / an empty range = the whole rail. A
        /// sequence may shift the zones while the run goes on.</summary>
        public void SetZone(TaskExecutor executor, double from, double to)
        {
            var m = Of(executor);
            bool set = !double.IsNaN(from) && !double.IsNaN(to) && to > from;
            m.ZoneFrom = set ? from : double.NaN;
            m.ZoneTo = set ? to : double.NaN;
        }

        /// <summary>The lane a member runs on (null, the default: the one shared track). Members on different lanes never
        /// block, wait for or push each other; those on one lane keep their order and the gap. Set before the run starts.</summary>
        public void SetLane(TaskExecutor executor, string lane) => Of(executor).Lane = string.IsNullOrEmpty(lane) ? null : lane;

        /// <summary>A member's lane (null: the shared track).</summary>
        public string LaneOf(TaskExecutor executor) => Of(executor).Lane;

        /// <summary>A member's zone (NaN, NaN = the whole rail).</summary>
        public (double from, double to) ZoneOf(TaskExecutor executor) { var m = Of(executor); return (m.ZoneFrom, m.ZoneTo); }

        /// <summary>The interval of rail a member holds now: its position while it stands, its sweep while it moves.</summary>
        public (double lo, double hi) HoldOf(TaskExecutor executor) { var m = Of(executor); return (m.Lo, m.Hi); }

        /// <summary>The position of a point along the rail's axis.</summary>
        public double Coordinate(string node)
        {
            var n = node != null ? points.GetNode(node) : null;
            if (n == null) throw new InvalidOperationException($"Rail of team '{Name}': '{node}' is not a point of the model.");
            return Axis == RailAxis.X ? n.X : Axis == RailAxis.Y ? n.Y : n.Z;
        }

        private bool TryCoordinate(string node, out double c)
        {
            var n = node != null ? points.GetNode(node) : null;
            c = n == null ? double.NaN : Axis == RailAxis.X ? n.X : Axis == RailAxis.Y ? n.Y : n.Z;
            return n != null;
        }

        private Member Of(TaskExecutor executor)
        {
            if (executor == null || !byExecutor.TryGetValue(executor, out var m))
                throw new ArgumentException($"'{executor?.Name}' is not on the rail of team '{Name}'.");
            return m;
        }

        // ── run ──────────────────────────────────────────────────────────

        /// <summary>A run starts (after the members started, at their homes): the rail order by position; members closer than
        /// the gap, or outside the rail's ends, fail.</summary>
        public void Start()
        {
            seq = 0;
            Waits = Yields = 0;
            toGo.Clear();
            claims.Clear();
            if (StartInZone) PlaceInZones();
            int k = 0;
            foreach (var m in members)
            {
                m.Lo = m.Hi = Coordinate(m.Executor.Location ?? m.Executor.HomeNode);
                m.Moving = false;
                m.Ticket = null;
                m.AddOrder = k++;
                m.Zone = this;
                m.Crossings.Clear();
                if (crossings.Count > 0) Cover(m, m.Lo, m.Hi);   // the legs it stands on close their crossings
            }
            members.Sort((a, b) => a.Lo != b.Lo ? a.Lo.CompareTo(b.Lo) : a.AddOrder.CompareTo(b.AddOrder));
            Split(members, lanes);
            foreach (var lane in lanes)
                for (int i = 0; i < lane.Count; i++)
                {
                    lane[i].Rank = i;
                    lane[i].Peers = lane;
                    if (i > 0 && lane[i - 1].Hi + Gap > lane[i].Lo + Eps)
                        throw new InvalidOperationException($"Rail of team '{Name}': '{lane[i - 1].Executor.Name}' and '{lane[i].Executor.Name}' " +
                                                            $"start {lane[i].Lo - lane[i - 1].Hi:0.###} apart along {Axis}, closer than the rail's gap " +
                                                            $"{Gap}: give them homes at least the gap apart.");
                    double p = lane[i].Lo;
                    if ((!double.IsNaN(From) && p < From + i * Gap - Eps) || (!double.IsNaN(To) && p > To - (lane.Count - 1 - i) * Gap + Eps))
                        throw new InvalidOperationException($"Rail of team '{Name}': '{lane[i].Executor.Name}' starts at {p:0.###}, without room for the " +
                                                            $"members on either side within the rail's ends ({From} to {To}, gap {Gap}).");
                }
        }

        // The members of `sorted` by lane, each lane in the order of `sorted`; without lanes the one list itself.
        private static void Split(List<Member> sorted, List<List<Member>> into)
        {
            into.Clear();
            bool laned = false;
            foreach (var m in sorted) if (m.Lane != null) { laned = true; break; }
            if (!laned) { into.Add(sorted); return; }
            var byLane = new Dictionary<string, List<Member>>(StringComparer.Ordinal);
            foreach (var m in sorted)
            {
                string key = m.Lane ?? "";
                if (!byLane.TryGetValue(key, out var list)) { byLane[key] = list = new List<Member>(); into.Add(list); }
                list.Add(m);
            }
        }

        // StartInZone: the members, in rail order by their homes, each at a point drawn uniformly in what its zone leaves it —
        // above its left neighbour's point plus the gap and with room for the members to its right (their zones and the rail's
        // end, the gap between each) —, standing on one of its give-way points moved there; each lane on its own
        private void PlaceInZones()
        {
            var all = new List<Member>(members);
            foreach (var m in all) m.Lo = Coordinate(m.Executor.Location ?? m.Executor.HomeNode);
            all.Sort((a, b) => a.Lo != b.Lo ? a.Lo.CompareTo(b.Lo) : a.AddOrder.CompareTo(b.AddOrder));
            var byLane = new List<List<Member>>();
            Split(all, byLane);
            foreach (var lane in byLane) PlaceInZones(lane);
        }

        private void PlaceInZones(List<Member> byHome)
        {
            int n = byHome.Count;
            var lo = new double[n];
            var hi = new double[n];
            var home = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var m = byHome[i];
                bool zoned = !double.IsNaN(m.ZoneFrom);
                lo[i] = zoned ? m.ZoneFrom : From;
                hi[i] = zoned ? m.ZoneTo : To;
                if (!double.IsNaN(From)) lo[i] = double.IsNaN(lo[i]) ? From + i * Gap : Math.Max(lo[i], From + i * Gap);
                if (!double.IsNaN(To)) hi[i] = double.IsNaN(hi[i]) ? To - (n - 1 - i) * Gap : Math.Min(hi[i], To - (n - 1 - i) * Gap);
                // nothing to draw in (an open side and no zone, or no draw): it keeps its home, which bounds its neighbours
                if (double.IsNaN(lo[i]) || double.IsNaN(hi[i]) || m.StartDraw == null) { lo[i] = hi[i] = m.Lo; home[i] = true; }
            }
            // the room the members to the right leave each one
            for (int i = n - 2; i >= 0; i--)
                if (!double.IsNaN(hi[i + 1])) hi[i] = double.IsNaN(hi[i]) ? hi[i + 1] - Gap : Math.Min(hi[i], hi[i + 1] - Gap);
            double left = double.NaN;
            for (int i = 0; i < n; i++)
            {
                var m = byHome[i];
                if (home[i])
                {
                    left = m.Lo;   // at its home (Start checks the gap to its left neighbour)
                    continue;
                }
                double a = double.IsNaN(left) ? lo[i] : Math.Max(lo[i], left + Gap);
                double b = hi[i];
                if (a > b + Eps)
                    throw new InvalidOperationException($"Rail of team '{Name}': '{m.Executor.Name}' has no room to start in its zone " +
                                                        $"({a:0.###} to {b:0.###} along {Axis} with the gap {Gap} to its neighbours and the rail's ends).");
                double p = a + m.StartDraw() * Math.Max(0, b - a);
                MovePoint(m.GiveWayA, m, p);
                m.Executor.Location = m.GiveWayA;
                left = p;
            }
        }

        /// <summary>A member's travel step asks for the stretch to <paramref name="to"/>: the node to travel to now (the
        /// target, or a point aside it is sent to first), or null — it waits (ZONE_WAIT) and is told by
        /// <see cref="TaskExecutor"/> when it may go.</summary>
        internal string Enter(TaskExecutor executor, string to)
        {
            var m = Of(executor);
            var t = m.Ticket;
            if (t == null || (t.To != to && (t.Then == null || t.Then.To != to)))
            {
                double c = Coordinate(to);
                if (!m.Moving && Math.Abs(c - m.Lo) <= Eps && m.Hi - m.Lo <= Eps) { m.Ticket = null; return to; }   // no move along the rail
                Reachable(m, c, to);
                t = m.Ticket = new Ticket { To = to, Coord = c, Age = Now, Seq = ++seq };
            }
            // ready to wait from now on: an older move may send it aside while the rail is looked at
            t.Waiting = true;
            if (t.Granted == null) Process();
            t = m.Ticket;
            if (t.Granted == null)
            {
                t.Waiting = true;
                if (!t.Counted) { t.Counted = true; Waits++; }
                return null;
            }
            string go = t.Granted;
            if (t.Then != null) { var leg = t.Then; leg.Waiting = false; m.Ticket = leg; }   // sent aside first: its own leg waits for later
            else m.Ticket = null;
            return go;
        }

        /// <summary>A member arrived where its move went (or ended a move it was given): it holds its position now.</summary>
        internal void Arrived(TaskExecutor executor)
        {
            var m = Of(executor);
            m.Moving = false;
            m.Lo = m.Hi = Coordinate(executor.Location);
            Uncover(m);
            Process();
        }

        /// <summary>A member's waiting move is gone (its task was interrupted): it gives its claim up.</summary>
        internal void Cancel(TaskExecutor executor)
        {
            var m = Of(executor);
            if (m.Ticket != null && m.Ticket.Granted != null && m.Moving)
            {
                m.Moving = false;   // granted, never started
                m.Lo = m.Hi = Coordinate(executor.Location);
            }
            m.Ticket = null;
            Uncover(m);
            Process();
        }

        /// <summary>A member is free: it may give way now (before its team offers it new work).</summary>
        internal void Freed(TaskExecutor executor) { if (byExecutor.ContainsKey(executor)) Process(); }

        /// <summary>A member's stop ended: its waiting move may go now.</summary>
        internal void Resumed(TaskExecutor executor) { if (byExecutor.ContainsKey(executor)) Process(); }

        /// <summary>The member may serve the request (<see cref="AssignByZone"/>): its pick-up and its known drop lie in the
        /// member's zone. Points that are not on the model's points are not checked.</summary>
        public bool Serves(TaskExecutor executor, ResourceRequest request)
        {
            if (!AssignByZone || request == null || executor == null || !byExecutor.TryGetValue(executor, out var m)) return true;
            if (double.IsNaN(m.ZoneFrom)) return true;
            return InZone(m, request.Location) && InZone(m, request.DropLocation);
        }

        private bool InZone(Member m, string node)
            => node == null || !TryCoordinate(node, out double c) || (c >= m.ZoneFrom - Eps && c <= m.ZoneTo + Eps);

        private double Now => members.Count > 0 ? members[0].Executor.GetSimClock().GetSimulationTime() : 0;

        // a target that leaves no room for the members on either side within the rail's ends can never be reached
        private void Reachable(Member m, double c, string to)
        {
            int left = m.Rank, right = m.Peers.Count - 1 - m.Rank;
            if ((!double.IsNaN(From) && c < From + left * Gap - Eps) || (!double.IsNaN(To) && c > To - right * Gap + Eps))
                throw new InvalidOperationException($"Rail of team '{Name}': '{m.Executor.Name}' cannot reach '{to}' ({c:0.###} along {Axis}): " +
                                                    $"{left} member(s) stay on one side and {right} on the other, {Gap} apart, within the rail's ends " +
                                                    $"({From} to {To}). Keep its work inside its zone (members[i].zoneFrom / zoneTo, rail.assignByZone).");
        }

        // ── the waiting moves ────────────────────────────────────────────

        // Serves the waiting moves, oldest first: a move whose stretch is free goes; one whose neighbours can give way sends
        // them aside (it goes when they are clear); one blocked by a member at work waits — and keeps its stretch from every
        // younger move meanwhile.
        private void Process()
        {
            if (processing) { again = true; return; }
            processing = true;
            try
            {
                do
                {
                    again = false;
                    claims.Clear();
                    order.Clear();
                    foreach (var m in members)
                        if (m.Ticket != null && m.Ticket.Granted == null && !m.Moving && !m.Executor.IsWorkPaused) order.Add(m);
                    order.Sort((a, b) => Compare(a.Ticket, b.Ticket));
                    foreach (var m in order)
                    {
                        var t = m.Ticket;
                        if (t == null || t.Granted != null || m.Moving) continue;
                        t.AtCrossing = false;
                        double lo = Math.Min(m.Lo, t.Coord), hi = Math.Max(m.Hi, t.Coord);
                        // (blocked by a neighbour: a barrier it lowered earlier goes up again until it can go)
                        if (Claimed(m, lo, hi, t)) { claims.Add(new Claim(m, lo, hi, t)); if (crossings.Count > 0) Uncover(m); continue; }
                        var pushes = Plan(m, lo, hi, t);
                        if (pushes == null) { claims.Add(new Claim(m, lo, hi, t)); if (crossings.Count > 0) Uncover(m); continue; }
                        if (pushes.Count == 0)
                        {
                            // its legs come over level crossings: closed first (it waits while a vehicle is on one)
                            if (crossings.Count > 0 && !Cover(m, lo, hi)) { t.AtCrossing = true; claims.Add(new Claim(m, lo, hi, t)); continue; }
                            m.Lo = lo; m.Hi = hi; m.Moving = true;
                            t.Granted = t.To;
                            if (t.Waiting) toGo.Add(m);
                            continue;
                        }
                        claims.Add(new Claim(m, lo, hi, t));
                        foreach (var (o, at) in pushes) GiveWay(o, at, t);
                        again = true;   // the rail changed: look again in order
                        break;
                    }
                } while (again);
            }
            finally { processing = false; }
            // a waiting move shows why it waits: a neighbour (ZONE_WAIT) or a crossing (CROSSING_WAIT)
            if (crossings.Count > 0)
                foreach (var m in members)
                    if (m.Ticket != null && m.Ticket.Granted == null && m.Ticket.Waiting) m.Executor.RailWaitState(StateOf(m.Ticket));
            while (toGo.Count > 0)
            {
                var m = toGo[0];
                toGo.RemoveAt(0);
                if (m.Ticket != null && m.Ticket.Granted != null && m.Ticket.Waiting) { m.Ticket.Waiting = false; m.Executor.RailGo(); }
            }
        }

        /// <summary>The state of a member whose move waits: for a level crossing, else for its stretch of rail.</summary>
        internal ElementState WaitStateOf(TaskExecutor executor)
        {
            var t = Of(executor).Ticket;
            return t != null ? StateOf(t) : ResourceStates.ZONE_WAIT;
        }

        private static ElementState StateOf(Ticket t) => t.AtCrossing ? ResourceStates.CROSSING_WAIT : ResourceStates.ZONE_WAIT;

        // The member's legs over [lo, hi] (its position, or the sweep of a move) close the crossings they come over: true when
        // every one is closed now; false while a vehicle is still on one (its barrier is down meanwhile).
        // All or nothing: while a vehicle still holds one of them, only that one's barrier goes down and the others stay open
        // (closed now, they could stop the very vehicles the crane waits for); closures this waiting move took earlier and
        // its legs are not over where it stands open again.
        private bool Cover(Member m, double lo, double hi)
        {
            Covered(m, lo, hi, covered);
            bool busy = false;
            foreach (var c in covered) if (!c.IsClosedBy(m) && c.Vehicles > 0) { busy = true; break; }
            if (busy)
            {
                foreach (var c in covered)
                {
                    if (c.IsClosedBy(m) || c.Vehicles == 0) continue;
                    if (!m.Crossings.Contains(c)) m.Crossings.Add(c);
                    c.Traffic.Close(c, m);   // its barrier: no vehicle enters it any more
                }
                Covered(m, m.Lo, m.Hi, standing);
                for (int i = m.Crossings.Count - 1; i >= 0; i--)
                {
                    var c = m.Crossings[i];
                    if (!c.IsClosedBy(m) || standing.Contains(c)) continue;
                    m.Crossings.RemoveAt(i);
                    c.Traffic.Open(c, m);
                }
                return false;
            }
            foreach (var c in covered)
            {
                if (!m.Crossings.Contains(c)) m.Crossings.Add(c);
                c.Traffic.Close(c, m);
            }
            return true;
        }

        // The crossings no leg of the member is over any more (where it stands now) open to the vehicles.
        private void Uncover(Member m)
        {
            if (m.Crossings.Count == 0) return;
            Covered(m, m.Lo, m.Hi, covered);
            for (int i = m.Crossings.Count - 1; i >= 0; i--)
            {
                var c = m.Crossings[i];
                if (covered.Contains(c)) continue;
                m.Crossings.RemoveAt(i);
                c.Traffic.Open(c, m);
            }
        }

        // the crossings a leg of the member is over with the member anywhere in [lo, hi]
        private void Covered(Member m, double lo, double hi, List<LevelCrossing> into)
        {
            into.Clear();
            var spans = m.Legs ?? legs;
            if (spans == null) return;
            foreach (var (c, at) in crossings)
                for (int k = 0; k + 1 < spans.Length; k += 2)
                    if (at >= lo + spans[k] - Eps && at <= hi + spans[k + 1] + Eps) { into.Add(c); break; }
        }

        private static int Compare(Ticket a, Ticket b)
        {
            int c = a.Age.CompareTo(b.Age);
            if (c != 0) return c;
            c = a.Seq.CompareTo(b.Seq);
            if (c != 0) return c;
            return (b.GivingWay ? 1 : 0).CompareTo(a.GivingWay ? 1 : 0);   // a move giving way before the one it clears
        }

        // strictly older: a move giving way shares the age of the one it clears and is not older than it
        private static bool Older(Ticket a, Ticket b) => a.Age < b.Age || (a.Age == b.Age && a.Seq < b.Seq);

        // The stretch overlaps (with the gap) one an older waiting move of its lane needs.
        private bool Claimed(Member m, double lo, double hi, Ticket t)
        {
            foreach (var c in claims)
            {
                if (c.Member == m || c.Member.Peers != m.Peers || !Older(c.Ticket, t)) continue;
                if (c.Member.Rank < m.Rank ? c.Hi + Gap > lo + Eps : hi + Gap > c.Lo + Eps) return true;
            }
            return false;
        }

        // The neighbours on its lane to send aside for the stretch [lo, hi] (empty: it is free), or null when one in the way
        // cannot give way now. Each goes to the nearest point that clears it (or on its own waiting move when that clears it).
        private List<(Member, double)> Plan(Member m, double lo, double hi, Ticket t)
        {
            var pushes = new List<(Member, double)>();
            var peers = m.Peers;
            double need = lo;
            for (int k = m.Rank - 1; k >= 0; k--)
            {
                var o = peers[k];
                double limit = need - Gap;
                if (o.Hi <= limit + Eps) break;
                if (!CanGiveWay(o, t)) return null;
                double at = o.Ticket != null && o.Ticket.Coord <= limit + Eps ? o.Ticket.Coord : limit;
                pushes.Add((o, at));
                need = at;
            }
            need = hi;
            for (int k = m.Rank + 1; k < peers.Count; k++)
            {
                var o = peers[k];
                double limit = need + Gap;
                if (o.Lo >= limit - Eps) break;
                if (!CanGiveWay(o, t)) return null;
                double at = o.Ticket != null && o.Ticket.Coord >= limit - Eps ? o.Ticket.Coord : limit;
                pushes.Add((o, at));
                need = at;
            }
            return pushes;
        }

        // Standing free (no task), or waiting for a younger move (its own, or one aside for a younger move); never while it
        // moves, works or is stopped.
        private static bool CanGiveWay(Member o, Ticket by)
        {
            var ex = o.Executor;
            if (o.Moving || ex.IsDown || ex.IsWorkPaused) return false;
            var ot = o.Ticket;
            if (ot == null) return ex.CurrentTask == null && ex.IsAvailable;
            return ot.Waiting && Older(by, ot);
        }

        private bool IsAside(Member o, Ticket t) => t.GivingWay && (t.Then != null || t.To == o.GiveWayA || t.To == o.GiveWayB);

        private void GiveWay(Member o, double at, Ticket by)
        {
            var ot = o.Ticket;
            if (ot != null && IsAside(o, ot))
            {
                // already waiting to move aside for a younger move: aside to where the older one needs it, with its age
                if (Math.Abs(ot.Coord - at) > Eps) MovePoint(ot.To, o, at);
                ot.Coord = at; ot.Age = by.Age; ot.Seq = by.Seq;
                return;
            }
            Yields++;
            if (ot != null && Math.Abs(ot.Coord - at) <= Eps)
            {
                // its own waiting move clears the stretch: it goes first, with the age of the move it clears
                ot.Age = by.Age; ot.Seq = by.Seq; ot.GivingWay = true;
                return;
            }
            string node = GiveWayPoint(o, at);
            var aside = new Ticket { To = node, Coord = at, Age = by.Age, Seq = by.Seq, GivingWay = true, Counted = true };
            if (ot != null)
            {
                // waiting for its own move: aside first, then its own move as it was
                aside.Then = ot;
                aside.Waiting = true;
                o.Ticket = aside;
                return;
            }
            o.Ticket = aside;
            o.Executor.RailGiveWay(node);   // a free member: its own work, a drive aside (enters the rail at once)
        }

        // One of the member's two give-way points, not the one it stands on, moved to `at` along the axis (the other
        // coordinates: where it stands).
        private string GiveWayPoint(Member o, double at)
        {
            string id = o.Executor.Location == o.GiveWayA ? o.GiveWayB : o.GiveWayA;
            MovePoint(id, o, at);
            return id;
        }

        private void MovePoint(string id, Member o, double at)
        {
            var node = points.GetNode(id) ?? throw new InvalidOperationException($"Rail of team '{Name}': give-way point '{id}' is missing.");
            var here = points.GetNode(o.Executor.Location);
            double x = here?.X ?? node.X, y = here?.Y ?? node.Y, z = here?.Z ?? node.Z;
            if (Axis == RailAxis.X) x = at; else if (Axis == RailAxis.Y) y = at; else z = at;
            node.MoveTo(x, y, z);
        }

        /// <summary>Each member's held stretch and waiting move, in rail order (diagnostics).</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var m in members)
            {
                sb.Append(m.Executor.Name);
                if (m.Lane != null) sb.Append(" (lane ").Append(m.Lane).Append(')');
                sb.Append(" [").Append(m.Lo.ToString("0.###")).Append(", ").Append(m.Hi.ToString("0.###")).Append(']');
                if (m.Moving) sb.Append(" moving");
                var t = m.Ticket;
                if (t != null)
                    sb.Append(" → ").Append(t.Coord.ToString("0.###")).Append(" (asked ").Append(t.Age.ToString("0.###"))
                      .Append(t.Waiting ? ", waiting" : "").Append(t.GivingWay ? ", giving way" : "").Append(t.Then != null ? ", then its own" : "")
                      .Append(t.Granted != null ? ", granted" : "").Append(t.AtCrossing ? ", at a crossing" : "").Append(')');
                sb.Append(" ").Append(m.Executor.CurrentState).Append("; ");
            }
            return sb.ToString();
        }

        private sealed class Member : ICrossingUser, IRailStander
        {
            // (one that waits for its stretch of rail stands only while all the rail does: a neighbour that moves on frees it)
            public bool Stands => AtRest && (Ticket == null || Zone == null || !Zone.members.Exists(o => !o.AtRest));
            private bool AtRest => !Moving && !Executor.IsDown && double.IsNaN(Executor.StepEndTime);
            public TaskExecutor Executor;
            public RailZone Zone;
            public double[] Legs;                                                    // its own legs (null: the team's)
            public readonly List<LevelCrossing> Crossings = new List<LevelCrossing>();   // closed by its legs, or asked for
            public void CrossingClear(LevelCrossing crossing) => Zone?.Process();
            public bool AwaitsCrossings(List<LevelCrossing> into)
            {
                if (Ticket == null || !Ticket.AtCrossing || Ticket.Granted != null) return false;
                bool any = false;
                foreach (var c in Crossings) if (c.Pending.Contains(this)) { into.Add(c); any = true; }
                return any;
            }
            public string GiveWayA, GiveWayB;
            public double ZoneFrom = double.NaN, ZoneTo = double.NaN;
            public double Lo, Hi;        // the interval it holds
            public bool Moving;          // granted a move, not arrived
            public Ticket Ticket;        // its move asking for rail (null: none)
            public int Rank, AddOrder;   // Rank: its place in its lane (Peers)
            public string Lane;          // its lane (null: the shared track)
            public List<Member> Peers;   // the members of its lane in rail order, itself among them (split at Start)
            public Func<double> StartDraw;   // its start point's draw in [0, 1) (StartInZone)
        }

        private sealed class Ticket
        {
            public string To;            // the node of the move
            public double Coord;         // its position along the axis
            public double Age;           // when it asked (a move giving way: the age of the one it clears)
            public long Seq;
            public bool Waiting;         // its executor waits (ZONE_WAIT) to be told
            public bool Counted;         // counted in Waits
            public bool GivingWay;       // a move to clear another's stretch
            public bool AtCrossing;      // waits for a level crossing to clear (its stretch is free)
            public string Granted;       // the node it may go to now
            public Ticket Then;          // sent aside first: its own move, after
        }

        private readonly struct Claim
        {
            public readonly Member Member;
            public readonly double Lo, Hi;
            public readonly Ticket Ticket;
            public Claim(Member m, double lo, double hi, Ticket t) { Member = m; Lo = lo; Hi = hi; Ticket = t; }
        }
    }
}
