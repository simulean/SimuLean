using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Transport;

namespace SimuLean.Resources
{
    /// <summary>
    /// A travel model that drives the move itself after it starts: the plan is open-ended and the
    /// executor calls <see cref="Begin"/> once the leg exists; the model ends it with <see cref="TaskExecutor.Arrive"/>.
    /// </summary>
    public interface IDrivenTravel
    {
        void Begin(TaskExecutor executor, TravelLeg leg);

        /// <summary>The executor's empty move was interrupted (preemption): it ends at the next node of its route — the end
        /// of the segment it is on (then <see cref="TaskExecutor.Arrive"/>), or, when it waits at a node for the next
        /// segment, there and now (returns true; the leg's <see cref="TravelLeg.To"/> is that node).</summary>
        bool EndAtNextNode(TaskExecutor executor, TravelLeg leg);

        /// <summary>The executor's move, begun in this very instant, is not to be made: true when it stands where it started and
        /// holds nothing of the way; false when it can no longer (another took its place): it ends at the next node.</summary>
        bool TakeBack(TaskExecutor executor, TravelLeg leg);
    }

    /// <summary>What a team's vehicles do about deadlocks (a cycle of vehicles each waiting for what the next one holds).</summary>
    public enum TrafficDeadlocks
    {
        /// <summary>Drive on; a deadlock is found when its last vehicle starts waiting and that vehicle is let through
        /// (counted as resolved).</summary>
        Resolve,
        /// <summary>A vehicle enters a track and node only when that closes no cycle of vehicles each needing what the next
        /// one holds, and the traffic can still be played forward to rest along the routes it knows (a banker's check);
        /// else it waits where it is. See <see cref="TrafficControl"/> for what that guarantees. A deadlock that still
        /// forms is resolved and counted.</summary>
        Avoid,
    }

    /// <summary>The traffic statistics of one track of the network (<see cref="TrafficControl.SegmentStatistics"/>).</summary>
    public sealed class TrafficSegmentStatistics
    {
        /// <summary>The two nodes of the track (in id order: a track counts both directions).</summary>
        public string From, To;
        /// <summary>Vehicles it holds at once.</summary>
        public int Capacity;
        /// <summary>Vehicles that entered it.</summary>
        public int Traversals;
        /// <summary>Waits (longer than zero) of vehicles about to enter it, and the time they waited in all.</summary>
        public int Waits;
        public double WaitTotal;
        /// <summary>Time-weighted mean of the vehicles on it.</summary>
        public double OccupancyAvg;
    }

    /// <summary>What closes a <see cref="LevelCrossing"/> — a member of a rail team whose legs come over it: told when a
    /// crossing it asked to close is clear of vehicles.</summary>
    public interface ICrossingUser
    {
        void CrossingClear(LevelCrossing crossing);

        /// <summary>The crossings it waits for to clear before it can move on (added to <paramref name="into"/>): true when it
        /// waits for some — it will not move by itself until the vehicles on them have gone; false when it is not waiting
        /// for a crossing (it stands at work or moves: it will open what it closes by itself).</summary>
        bool AwaitsCrossings(List<LevelCrossing> into);
    }

    /// <summary>A rail user that says when it stands with no end in sight: no move of its own, no timed step.</summary>
    internal interface IRailStander { bool Stands { get; } }

    /// <summary>
    /// <b>A level crossing</b>: a node of the vehicles' network where their lanes cross a rail (a quay crane's land rail, a
    /// yard gantry's, a railway). Something on the rail that comes over the node — a crane's leg — <b>closes</b> it
    /// (<see cref="TrafficControl.Close"/>): no vehicle enters it while it is closed, and the vehicles that would wait in
    /// <see cref="ResourceStates.CROSSING_WAIT"/>. A rail user may close it only when no vehicle holds it; asking while one
    /// does lowers the barrier (no vehicle enters any more) and the user is told when the last one has cleared it
    /// (<see cref="ICrossingUser.CrossingClear"/>). It opens when its last user leaves it (<see cref="TrafficControl.Open"/>).
    /// <para>The node is reserved by the traffic (its own capacity, else the network's, else 1), and a vehicle never stops
    /// on it: it enters a crossing only with the way past it reserved up to where its body and gap are clear of it (keep
    /// clear), so the rail waits only for vehicles driving off.</para>
    /// </summary>
    public sealed class LevelCrossing
    {
        internal LevelCrossing(TrafficControl traffic, string node) { Traffic = traffic; Node = node; }

        /// <summary>The traffic it belongs to.</summary>
        public TrafficControl Traffic { get; }

        /// <summary>Its node of the network.</summary>
        public string Node { get; }

        // the rail users closing it, those waiting for it to clear (the barrier is down), the vehicles waiting for it to open
        internal readonly List<ICrossingUser> Closers = new List<ICrossingUser>();
        internal readonly List<ICrossingUser> Pending = new List<ICrossingUser>();
        internal readonly List<TrafficMover> Waiting = new List<TrafficMover>();
        internal TrafficControl.NodeSpot Spot;
        internal bool ClearScheduled;
        internal bool WarnedBody;   // said once a run

        /// <summary>No vehicle may enter it: a rail user closes it or waits for it to clear.</summary>
        public bool IsClosed => Closers.Count > 0 || Pending.Count > 0;

        /// <summary>The user closes it now (not only waits for it to clear).</summary>
        public bool IsClosedBy(ICrossingUser user) => Closers.Contains(user);

        /// <summary>Vehicles holding it now (driving across it, or with their body over it).</summary>
        public int Vehicles => Spot != null ? Spot.Holders.Count : 0;

        /// <summary>Vehicles waiting for it to open now.</summary>
        public int VehiclesWaiting => Waiting.Count;
    }

    /// <summary>
    /// Traffic on a <see cref="TransportNetwork"/>, shared by every team travelling on it under traffic control; one per
    /// model run (<see cref="Reset"/> at start).
    /// <para><b>Tracks.</b> A track (either direction — two vehicles cannot pass on it) holds at most its capacity
    /// (<see cref="Track.Capacity"/>, else <see cref="SegmentCapacity"/>) of vehicles. A vehicle reserves the next track
    /// before entering it and enters a released one in arrival order.</para>
    /// <para><b>Nodes</b> (when reserved: <see cref="NodeCapacity"/> &gt; 0, or a node with its own
    /// <see cref="TransportNode.Capacity"/>). A vehicle holds the node it stands on — also while it is idle, parked,
    /// loading or held — and reserves the next track and the node at its end together; it gives its node up as it drives
    /// off and the track as it arrives. Members stand on their home nodes from the start, however many share one. A
    /// vehicle stopped by a node on which only idle vehicles stand drives past them (<see cref="IdlePasses"/>): give
    /// such a team parking nodes off the routes. Where nodes are not reserved a vehicle keeps the track it came by while
    /// it waits at the node.</para>
    /// <para><b>Deadlocks</b> (a cycle of vehicles each waiting for what the next one holds — e.g. two vehicles
    /// meeting head-on) are detected when a vehicle starts waiting, by following the wait chain; the vehicle closing
    /// the cycle is let through (the track / node goes over its capacity for it) and the event is counted
    /// (<see cref="DeadlocksResolved"/>).</para>
    /// <para><b>Avoidance</b> (a team with <see cref="TrafficDeadlocks.Avoid"/>, on reserved nodes; without them it
    /// does nothing). An entry is made only when (1) it closes no cycle of next steps now and (2) the state after it
    /// has a <i>certificate</i>: played forward — standing vehicles where they are, each moving vehicle along the route
    /// it has, as far as there is room and (1) lets it — the traffic comes to rest with no cycle in its wait graph: a
    /// stuck vehicle → the holders of its next node; one that could step on but would close a cycle → the holders of
    /// what it needs after; a standing one → the holders of the ways out it may take (its only way out, every one-way
    /// way out, a dead end at its side, and out of a dead end the ways on from the junction); an idle one needs
    /// nothing. Four schedules are tried (the fleet's order and the reverse; every vehicle as far as it can, and no
    /// vehicle joining a queue whose head cannot go on); one that rests is enough. With no certificate the vehicle is
    /// held back when it is in the knot found; when the knot is among other vehicles (routes that meet head-on, a
    /// floor too full to schedule) its entry is made and counted (<see cref="UncertifiedEntries"/>). A vehicle held
    /// back asks again when a vehicle of its knot or the node it wants changes, and after a bounded number of changes;
    /// a freed node is offered to it first. One held back by vehicles none of which will move by itself goes in,
    /// counted too. A vehicle whose task holds it idle (it waits for a charger) is idle for the traffic, and one that
    /// has not moved since it stood idle is still driven past. A standing vehicle on a step with no end in sight is
    /// waited for — for good, unless <see cref="Patience"/> says how long; <see cref="LongestWait"/> shows such a wait.
    /// <b>Guarantee:</b> with every node reserved, every team avoiding, no vehicle leaving the node it stood on by a
    /// two-way track to another junction (<see cref="NodesOutsideAvoidance"/>) and no move cut short, a wait cycle — a
    /// forced resolution — forms only after an uncertified entry. (Take the last entry among the cycle's vehicles: it
    /// was certified, yet from that state none of them moves in any schedule — each needs the next one's node, and a
    /// standing one's possible ways out include the one it takes.) What it does not promise: that every entry can be
    /// certified — where a standing vehicle goes next is not known until it has its route, and the schedules tried are
    /// four, not all.</para>
    /// <para><b>Bodies</b> (<see cref="SetBody"/>; on reserved nodes). A vehicle with a length and a gap holds, besides its
    /// node, every node behind it within its reach (length + gap) and gives each up as its tail clears it. The look-ahead
    /// plays the bodies too (and a standing vehicle's free way out of a short spur). The guarantee above holds as it is:
    /// a vehicle in a wait cycle stands, so does its body, and what it needs is held — point or body — by the next one.</para>
    /// <para><b>Level crossings</b> (<see cref="DeclareCrossing"/>, <see cref="LevelCrossing"/>). A rail user closes a
    /// crossing (<see cref="Close"/>; vehicles wait in <see cref="ResourceStates.CROSSING_WAIT"/>) only when no vehicle
    /// holds it; a vehicle enters one only with the way past it reserved to where its body is clear (keep clear), so the
    /// rail waits only for vehicles driving off and no wait cycle runs through a crossing.</para>
    /// <para><b>Zones</b> (<see cref="DeclareZone"/>). A group of nodes holding at most a number of working vehicles, one
    /// resource for the avoidance; the guarantee above holds with them. A two-way track inside a zone of capacity 1 is no
    /// head-on risk. A zone needs a place to wait off the through lane: queued on a node the vehicle inside needs to come
    /// out, the vehicles wait in cycles the look-ahead cannot see coming.</para>
    /// <para>Its counters are statistics: the warm-up discards them (<see cref="ResetStatistics"/>), like the elements'.</para>
    /// </summary>
    public sealed class TrafficControl : IWarmupStatistics
    {
        private readonly TransportNetwork network;
        // a track by its two node ids in ordinal order (either direction); read when a route is first driven, never per step
        private readonly Dictionary<(string, string), Segment> segments = new Dictionary<(string, string), Segment>();
        private readonly Dictionary<string, NodeSpot> nodes = new Dictionary<string, NodeSpot>(StringComparer.Ordinal);
        // a route's tracks and nodes, resolved once: by the network's route and by the id list a leg carries
        private readonly Dictionary<TransportNetwork.RouteResult, TrafficPath> paths = new Dictionary<TransportNetwork.RouteResult, TrafficPath>();
        private readonly Dictionary<IReadOnlyList<string>, TrafficPath> pathsByIds = new Dictionary<IReadOnlyList<string>, TrafficPath>(ReferenceComparer.Instance);
        private readonly Dictionary<TaskExecutor, TrafficAgent> agents = new Dictionary<TaskExecutor, TrafficAgent>();
        private readonly List<TaskExecutor> members = new List<TaskExecutor>();
        // the vehicles in the order the control met them (the order of every pass over them: a run repeats itself)
        private readonly List<TrafficAgent> fleet = new List<TrafficAgent>();
        // the cycle checks' buffers, reused (they never run inside themselves)
        private readonly HashSet<TrafficAgent> seen = new HashSet<TrafficAgent>();
        private readonly Stack<TrafficAgent> stack = new Stack<TrafficAgent>();
        // the avoidance check's buffers: the vehicles of the state played forward, the search path, the knot found
        private readonly List<TrafficAgent> playing = new List<TrafficAgent>();
        private readonly List<TrafficAgent> trail = new List<TrafficAgent>();
        private readonly List<TrafficAgent> knot = new List<TrafficAgent>();
        private readonly List<TrafficAgent> tried = new List<TrafficAgent>();
        // the knot of the last check that found none of the ways forward at rest, and the change count then
        private readonly List<TrafficAgent> lastKnot = new List<TrafficAgent>();
        private long lastKnotVersion;
        private int playStamp, markStamp, graphStamp;
        private bool knotRecorded, knotHasStander;
        private NodeSpot drainHead;
        private bool entryCloses;
        // counts every change of what a vehicle holds or does: what a held-back vehicle last saw
        private long version;
        private int reinsertAt = -1;
        private bool releasing, stuckCheckPending;
        // the look-ahead of a floor with no body and no crossing: one node per step, as many vehicles as a node holds
        private bool plain;
        // The moves in progress (a finished one leaves).
        private readonly HashSet<TrafficMover> movers = new HashSet<TrafficMover>();
        // vehicles held back by the look-ahead (Avoid), in arrival order: tried again whenever something moves
        private readonly List<TrafficMover> refused = new List<TrafficMover>();
        private Dictionary<(string, string), int> trackCapacity;
        // a node → the neighbours a vehicle can drive to from it, and those it can come from
        private Dictionary<string, List<string>> waysOut, waysIn;
        private Dictionary<(string, string), double> wayLength;
        private bool retrying, retryAgain;
        private SimClock clock;
        private double statsFrom;
        // the level crossings by node (declared at build, kept over runs) and the vehicles' reach (length + gap) by member
        private readonly Dictionary<string, LevelCrossing> crossings = new Dictionary<string, LevelCrossing>(StringComparer.Ordinal);
        private readonly Dictionary<TaskExecutor, double> reaches = new Dictionary<TaskExecutor, double>();
        // the nodes a body covers (the avoidance check's buffer)
        private readonly List<NodeSpot> bodyBuffer = new List<NodeSpot>(), freePath = new List<NodeSpot>();
        private readonly List<double> bodyClear = new List<double>();
        private readonly List<int> triedFrom = new List<int>();
        internal const double Eps = 1e-9;

        public TrafficControl(int segmentCapacity = 1) : this(null, segmentCapacity) { }

        /// <param name="network">The network (its tracks' and nodes' own capacities, its dead ends); null: every track has
        /// <paramref name="segmentCapacity"/> and no node is reserved.</param>
        /// <param name="nodeCapacity">Vehicles on a node at once; 0 = nodes are not reserved.</param>
        public TrafficControl(TransportNetwork network, int segmentCapacity = 1, int nodeCapacity = 0)
        {
            this.network = network;
            SegmentCapacity = Math.Max(1, segmentCapacity);
            NodeCapacity = Math.Max(0, nodeCapacity);
            if (NodeCapacity > 0) ReservesNodes = true;
            else if (network != null)
                foreach (var n in network.Nodes) if (n.Capacity > 0) { ReservesNodes = true; break; }
        }

        public int SegmentCapacity { get; }

        /// <summary>Vehicles on a node at once (0 = nodes are not reserved, but for those with a capacity of their own).</summary>
        public int NodeCapacity { get; }

        /// <summary>True when some node is reserved (see <see cref="NodeCapacity"/>; a level crossing is).</summary>
        public bool ReservesNodes { get; private set; }

        // ── traffic zones ────────────────────────────────────────────────────

        private readonly List<ZoneSpot> zones = new List<ZoneSpot>();

        /// <summary>Declares a traffic zone (at build, before the run): its nodes hold at most <paramref name="capacity"/>
        /// vehicles at once — a vehicle enters only when there is room, and holds the zone until its tail has left the last
        /// of its nodes. The nodes are reserved from now on. Ids are unique; a node may be in several zones.</summary>
        public void DeclareZone(string id, IEnumerable<string> nodeIds, int capacity)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A traffic zone needs an id.");
            if (capacity < 1) throw new ArgumentException($"Traffic zone '{id}': its capacity must be 1 or more (got {capacity}).");
            if (zones.Exists(z => z.Id == id)) throw new ArgumentException($"Traffic zone '{id}' is declared twice.");
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in nodeIds ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                if (network != null && network.GetNode(n.Trim()) == null)
                    throw new ArgumentException($"Traffic zone '{id}': '{n.Trim()}' is not a node of the network.");
                set.Add(n.Trim());
            }
            if (set.Count == 0) throw new ArgumentException($"Traffic zone '{id}' has no nodes.");
            zones.Add(new ZoneSpot { Id = id, Index = zones.Count, NodeIds = set, Capacity = capacity });
            ReservesNodes = true;
            nodes.Clear(); paths.Clear(); pathsByIds.Clear();
        }

        /// <summary>The ids of the traffic zones, in the order declared.</summary>
        public IEnumerable<string> ZoneIds { get { foreach (var z in zones) yield return z.Id; } }

        /// <summary>Vehicles in a zone now.</summary>
        public int ZoneOccupancy(string id) { var z = zones.Find(x => x.Id == id); return z != null ? z.Holders.Count : 0; }

        /// <summary>The statistics of each zone since the start or the warm-up, up to <paramref name="now"/>: vehicles that
        /// entered, waits at its edge, time waited, the time-weighted mean and the most vehicles in it at once.</summary>
        public List<(string id, int capacity, int entries, int waits, double waitTotal, double occupancyAvg, int occupancyMax)> ZoneStatistics(double now)
        {
            var list = new List<(string, int, int, int, double, double, int)>();
            double observed = now - statsFrom;
            foreach (var z in zones)
            {
                double area = z.Area + z.Holders.Count * Math.Max(0, now - z.Last);
                list.Add((z.Id, z.Capacity, z.Entries, z.Waits, z.WaitTotal, observed > 0 ? area / observed : 0, z.MaxIn));
            }
            return list;
        }

        // a vehicle came onto a node of zones: it is in each it was not in yet
        private void EnterZones(NodeSpot n, TrafficAgent a)
        {
            if (n.Zones == null) return;
            if (a.ZoneHeld == null || a.ZoneHeld.Length < zones.Count) Array.Resize(ref a.ZoneHeld, zones.Count);
            foreach (var z in n.Zones)
                if (a.ZoneHeld[z.Index]++ == 0 && !z.Holders.Contains(a))
                {
                    AccountZone(z);
                    z.Holders.Add(a);
                    z.Entries++;
                    if (z.Holders.Count > z.MaxIn) z.MaxIn = z.Holders.Count;
                }
        }

        // a vehicle gave a node of zones up: it leaves each of which it holds no node any more
        private void LeaveZones(NodeSpot n, TrafficAgent a)
        {
            if (n.Zones == null || a.ZoneHeld == null) return;
            foreach (var z in n.Zones)
            {
                if (a.ZoneHeld[z.Index] <= 0 || --a.ZoneHeld[z.Index] > 0) continue;
                AccountZone(z);
                Leave(z, a);
            }
        }

        private void AccountZone(ZoneSpot z)
        {
            double now = Now;
            z.Area += z.Holders.Count * (now - z.Last);
            z.Last = now;
        }

        // the first zone of m's step (its nodes after the one it stands on, up to `to`) that has no room for it (it is not
        // in it, and it is full of vehicles not all idle)
        private ZoneSpot ZoneBlock(TrafficMover m, int to)
        {
            var a = m.Agent;
            for (int k = m.Index + 1; k <= to; k++)
            {
                var n = m.Path.Nodes[k];
                if (n?.Zones == null) continue;
                foreach (var z in n.Zones)
                    if (!HasRoom(z, a) && !OnlyIdleIn(z)) return z;
            }
            return null;
        }

        // A zone in which only idle vehicles are: those at its edge drive in past them.
        private void PassIdle(ZoneSpot z)
        {
            if (z.Waiting.Count == 0 || !OnlyIdleIn(z)) return;
            foreach (var w in z.Waiting.ToArray())
            {
                if (w.WaitingOn != z || !OnlyIdleIn(z)) continue;
                z.Waiting.Remove(w);
                w.WaitingOn = null;
                if (Acquire(w)) w.Entered();
            }
        }

        private static bool OnlyIdleIn(ZoneSpot z)
        {
            if (z.Holders.Count == 0) return false;
            foreach (var h in z.Holders) if (!h.IsIdle) return false;
            return true;
        }

        // m waits at a zone's edge: queued for it (oldest first), its wait counted on the zone
        private void QueueForZone(TrafficMover m, ZoneSpot z)
        {
            m.WaitingOn = z;
            if (m.Avoids) WatchPatience(m);
            if (trialStep) { z.Waiting.Add(m); return; }   // (a way only tried: its wait is not counted)
            int at = z.Waiting.Count;
            if (m.WasHeldBack) { at = 0; while (at < z.Waiting.Count && z.Waiting[at].WasHeldBack) at++; }
            z.Waiting.Insert(at, m);
            if (m.ZoneWaitOn != z) { CloseZoneWait(m); m.ZoneWaitOn = z; m.ZoneWaitSince = Now; z.Waits++; }
        }

        // a step on another way, only tried (re-routing, re-targeting): a zone it would queue for counts no wait
        private bool trialStep;

        // its wait at a zone's edge is over (it went in, queues elsewhere, or its move ended): the time counts on the zone
        internal void CloseZoneWait(TrafficMover m)
        {
            var z = m.ZoneWaitOn;
            if (z == null || m.WaitingOn == z) return;
            z.WaitTotal += Math.Max(0, Now - m.ZoneWaitSince);
            m.ZoneWaitOn = null;
        }

        // ── level crossings ──────────────────────────────────────────────────

        /// <summary>Declares <paramref name="node"/> a level crossing (once; the same one again for the same node): the node
        /// is reserved from now on. At build, before the run starts.</summary>
        public LevelCrossing DeclareCrossing(string node)
        {
            if (string.IsNullOrWhiteSpace(node)) throw new ArgumentException("A level crossing needs a node of the network.", nameof(node));
            if (network != null && network.GetNode(node) == null)
                throw new ArgumentException($"Level crossing '{node}' is not a node of the network.", nameof(node));
            if (crossings.TryGetValue(node, out var c)) return c;
            crossings[node] = c = new LevelCrossing(this, node);
            ReservesNodes = true;
            nodes.Remove(node);            // (resolved again as a crossing)
            paths.Clear(); pathsByIds.Clear();
            return c;
        }

        /// <summary>The level crossings declared, in no particular order.</summary>
        public IEnumerable<LevelCrossing> Crossings => crossings.Values;

        /// <summary>The level crossing at a node (null: none).</summary>
        public LevelCrossing CrossingAt(string node) => node != null && crossings.TryGetValue(node, out var c) ? c : null;

        /// <summary><paramref name="user"/> closes the crossing: true when it is closed now (no vehicle holds it); false when
        /// vehicles still do — the barrier is down (no vehicle enters any more) and the user is told when it is clear.</summary>
        public bool Close(LevelCrossing crossing, ICrossingUser user)
        {
            if (crossing == null || user == null) return true;
            if (crossing.Closers.Contains(user)) return true;
            bool was = crossing.IsClosed;
            bool closed = true;
            if (crossing.Vehicles == 0)
            {
                crossing.Pending.Remove(user);
                crossing.Closers.Add(user);
            }
            else
            {
                if (!crossing.Pending.Contains(user)) crossing.Pending.Add(user);
                closed = false;
            }
            if (!was) CrossingsChanged();
            if (!closed) LookForKnots();
            return closed;
        }

        /// <summary><paramref name="user"/> leaves the crossing (or no longer waits for it): when nobody closes it any more,
        /// the vehicles waiting for it go, in the order they came.</summary>
        public void Open(LevelCrossing crossing, ICrossingUser user)
        {
            if (crossing == null) return;
            bool was = crossing.IsClosed;
            crossing.Closers.Remove(user);
            crossing.Pending.Remove(user);
            if (was && crossing.IsClosed) LookForKnots();   // the others that close it may all wait for vehicles
            if (!was || crossing.IsClosed) return;
            CrossingsChanged();
            var waiting = crossing.Waiting.ToArray();
            crossing.Waiting.Clear();
            foreach (var m in waiting)
            {
                if (m.AtCrossing != crossing) continue;
                m.AtCrossing = null;
                if (Acquire(m)) m.Entered();
            }
            version++;
            Changed();
        }

        // ── re-routing around closed crossings ──────────────────────────────

        // counts the crossings' changes (one closed or opened): a vehicle re-plans once per change and node
        private long crossingVersion;
        private bool rerouteCheckPending;

        /// <summary>Re-routes made (a vehicle took another way around a closed crossing), since the start or the warm-up.</summary>
        public int Reroutes { get; private set; }

        // A crossing closed or opened: the waiting vehicles of re-routing teams look again, once the events of this instant
        // are over (a way may have opened, or another closed).
        private void CrossingsChanged()
        {
            crossingVersion++;
            if (rerouteCheckPending || clock == null) return;
            foreach (var a in fleet)
                if (a.Mover != null && a.Mover.Reroutes && a.Mover.IsWaiting && !a.Mover.Refused)
                {
                    rerouteCheckPending = true;
                    clock.ScheduleEvent(new RerouteCheck(this), 0);
                    return;
                }
        }

        private sealed class RerouteCheck : IEvent
        {
            private readonly TrafficControl traffic;
            public RerouteCheck(TrafficControl traffic) { this.traffic = traffic; }
            public void Execute() { traffic.rerouteCheckPending = false; traffic.RetryAtCrossings(); }
        }

        // The vehicles of re-routing teams waiting at a closed crossing ask again (a re-route, or the crossing open now); those
        // queued at a branch whose route meets a closed crossing take another way when they can go on it now, else keep
        // their place in the queue. In the fleet's order (a run repeats itself).
        private void RetryAtCrossings()
        {
            var atCrossing = new List<TrafficMover>();
            foreach (var c in crossings.Values) foreach (var m in c.Waiting) if (m.Reroutes) atCrossing.Add(m);
            foreach (var m in atCrossing) RetryAtCrossing(m);
            foreach (var a in fleet.ToArray())
            {
                var m = a.Mover;
                if (m == null || !m.Reroutes || m.WaitingOn == null || m.Refused || !AnyClosed() || !RerouteDue(m)) continue;
                var spot = m.WaitingOn;
                int at = spot.Waiting.IndexOf(m);
                spot.Waiting.Remove(m);
                m.WaitingOn = null;
                if (TryReroute(m)) { m.Entered(); continue; }
                m.WaitingOn = spot;
                spot.Waiting.Insert(Math.Max(0, Math.Min(at, spot.Waiting.Count)), m);
            }
        }

        /// <summary>A vehicle waiting at a closed crossing asks again (a re-routing team's retry): it goes, re-routed or not, or
        /// waits again.</summary>
        internal void RetryAtCrossing(TrafficMover m)
        {
            if (m.AtCrossing == null) return;
            m.AtCrossing.Waiting.Remove(m);
            m.AtCrossing = null;
            if (Acquire(m)) m.Entered();
        }

        private bool AnyClosed()
        {
            foreach (var c in crossings.Values) if (c.IsClosed) return true;
            return false;
        }

        // closed to this vehicle: it does not hold it already
        private static bool ClosedFor(LevelCrossing c, TrafficAgent a) => c != null && c.IsClosed && !(c.Spot != null && c.Spot.Holders.Contains(a));

        // Should m look for another way now? Its next step meets a closed crossing, or it stands at a branch (several ways
        // out) and its route meets one further on — once per node and change of the crossings.
        private bool RerouteDue(TrafficMover m)
        {
            if (m.RerouteVersion == crossingVersion && m.RerouteIndex == m.Index) return false;
            if (m.EndIndex < m.Path.Ids.Count - 1) return false;   // a move cut short: it ends at its next node
            int end = m.EndIndex;
            bool meets = false;
            for (int k = m.Index + 1; k <= end && !meets; k++) meets = ClosedFor(CrossingAt(m.Path.Ids[k]), m.Agent);
            if (!meets) return false;
            var here = NodeOf(m.Path.Ids[m.Index]);
            bool branch = network != null && (here == null ? WaysFrom(m.Path.Ids[m.Index]) > 1 : OutsOf(here).Length > 1);
            bool blocked = ClosedCrossing(m, StepTarget(m)) != null;
            if (!branch && !blocked) return false;
            m.RerouteVersion = crossingVersion;
            m.RerouteIndex = m.Index;
            return true;
        }

        private int WaysFrom(string id)
        {
            EnsureWays();
            return waysOut.TryGetValue(id, out var to) ? to.Count : 0;
        }

        // m takes the shortest way from its node to its destination that passes no closed crossing — kept only if it makes
        // its first step on it now (an entry like any other: certified for an avoiding team); else it keeps its route.
        private bool TryReroute(TrafficMover m)
        {
            var path = m.Path;
            string here = path.Ids[m.Index], dest = path.Ids[path.Ids.Count - 1];
            var way = RouteAvoidingClosed(here, dest, m);
            if (way == null) return false;
            var ids = new List<string>(m.Index + way.Count);
            for (int i = 0; i < m.Index; i++) ids.Add(path.Ids[i]);
            ids.AddRange(way);
            // the way it already has: nothing to change
            if (ids.Count == path.Ids.Count)
            {
                bool same = true;
                for (int i = 0; i < ids.Count && same; i++) same = ids[i] == path.Ids[i];
                if (same) return false;
            }
            var newPath = BuildPath(ids, m.Model.Network, m.Loaded);
            bool heldBack = m.WasHeldBack;
            int backoff = m.Backoff, stepTo = m.StepTo;
            double distance = m.LegDistance;
            m.SwapPath(newPath);
            bool wasTrial = trialStep;
            trialStep = true;
            bool got;
            try { got = AcquireStep(m); }
            finally { trialStep = wasTrial; }
            if (got)
            {
                Reroutes++;
                m.Rerouted(path);
                return true;
            }
            StopWaiting(m);   // (queued or held back on the new way: it keeps its own)
            m.WasHeldBack = heldBack;
            m.Backoff = backoff;
            m.StepTo = stepTo;
            m.SwapPath(path, distance);
            return false;
        }

        // The shortest way — the fastest, for a team that goes by time — from `from` to `to` over the vehicles' tracks (one-way
        // ones one way) that passes no crossing closed to the vehicle (null: none). Ties go to the node met first (a run repeats
        // itself).
        private List<string> RouteAvoidingClosed(string from, string to, TrafficMover m)
        {
            EnsureWays();
            var a = m.Agent;
            var travel = m.Model.Network;
            // (by the metres when no limit holds it back, as the network's own search: the two add up differently in the last digit)
            var byTime = travel.RouteBy == RouteCriterion.Time && travel.SpeedWhen(m.Loaded) > travel.Network.LowestLimit ? travel : null;
            var dist = new Dictionary<string, double>(StringComparer.Ordinal) { [from] = 0 };
            var prev = new Dictionary<string, string>(StringComparer.Ordinal);
            var done = new HashSet<string>(StringComparer.Ordinal);
            var open = new SortedSet<(double d, long seq, string id)>();
            long seq = 0;
            open.Add((0, seq++, from));
            while (open.Count > 0)
            {
                var cur = open.Min;
                open.Remove(cur);
                if (!done.Add(cur.id)) continue;
                if (cur.id == to) break;
                if (!waysOut.TryGetValue(cur.id, out var next)) continue;
                foreach (var n in next)
                {
                    if (done.Contains(n) || ClosedFor(CrossingAt(n), a)) continue;
                    double d = cur.d + (byTime?.StepTime(cur.id, n, m.Loaded) ?? wayLength[(cur.id, n)]);
                    if (dist.TryGetValue(n, out double old) && old <= d) continue;
                    dist[n] = d;
                    prev[n] = cur.id;
                    open.Add((d, seq++, n));
                }
            }
            if (!done.Contains(to)) return null;
            var way = new List<string>();
            for (string s = to; s != null; s = s == from ? null : prev[s]) way.Add(s);
            way.Reverse();
            return way;
        }

        // The last vehicle left a crossing whose barrier is down: the users waiting for it close it and are told — once the
        // events of this instant are over.
        private void CrossingFreed(LevelCrossing c)
        {
            if (c.Pending.Count == 0 || c.ClearScheduled || clock == null) return;
            c.ClearScheduled = true;
            clock.ScheduleEvent(new CrossingClearEvent(c), 0);
        }

        private sealed class CrossingClearEvent : IEvent
        {
            private readonly LevelCrossing c;
            public CrossingClearEvent(LevelCrossing c) { this.c = c; }
            public void Execute()
            {
                c.ClearScheduled = false;
                if (c.Pending.Count == 0 || c.Vehicles > 0) return;
                var users = c.Pending.ToArray();
                c.Pending.Clear();
                c.Closers.AddRange(users);
                foreach (var u in users) u.CrossingClear(c);
            }
        }

        // the first crossing among the nodes of m's step (after the node it stands on, up to `to`) that is closed to it
        private static NodeSpot ClosedCrossing(TrafficMover m, int to)
        {
            for (int k = m.Index + 1; k <= to; k++)
            {
                var n = m.Path.Nodes[k];
                if (n?.Crossing != null && n.Crossing.IsClosed && !n.Holders.Contains(m.Agent)) return n;
            }
            return null;
        }

        // m waits for a closed crossing to open (never let through by force, never driven past)
        private void WaitAtCrossing(TrafficMover m, NodeSpot n)
        {
            m.AtCrossing = n.Crossing;
            if (!n.Crossing.Waiting.Contains(m)) n.Crossing.Waiting.Add(m);
            if (m.Reroutes && m.Model.RerouteRetry > 0 && clock != null) m.LookLater(clock.ScheduleEvent(new RerouteRetry(this, m, m.WaitSerial), m.Model.RerouteRetry));
            LookForKnots();
        }

        // Nobody is let through a closed crossing: a cycle of waits that closes there, or with the rail that begins to wait, is
        // opened by one of the vehicles in it that wait for a track, a node or a zone — once the events of this instant are over.
        private void LookForKnots()
        {
            if (lookScheduled || clock == null) return;
            if (!fleet.Exists(a => a.Mover?.WaitingOn != null)) return;
            lookScheduled = true;
            clock.ScheduleEvent(new KnotLook(this), 0);
        }

        private bool lookScheduled;

        private sealed class KnotLook : IEvent
        {
            private readonly TrafficControl traffic;
            public KnotLook(TrafficControl traffic) { this.traffic = traffic; }
            public void Execute() { traffic.lookScheduled = false; traffic.OpenKnot(); }
        }

        private void OpenKnot()
        {
            if (!fleet.Exists(a => a.Mover?.AtCrossing != null)) return;
            foreach (var a in fleet.ToArray())
            {
                var m = a.Mover;
                var spot = m?.WaitingOn;
                if (spot == null || !InKnot(m)) continue;
                int at = spot.Waiting.IndexOf(m);
                var zone = m.ZoneWaitOn;
                double since = m.ZoneWaitSince;
                spot.Waiting.Remove(m);
                m.WaitingOn = null;
                if (Acquire(m)) { m.Entered(); Changed(); LookForKnots(); return; }
                if (zone != null && m.ZoneWaitOn == zone) { zone.Waits--; zone.WaitTotal -= Math.Max(0, Now - since); m.ZoneWaitSince = since; }   // the same wait goes on
                if (m.WaitingOn == spot && spot.Waiting.Remove(m)) spot.Waiting.Insert(Math.Max(0, Math.Min(at, spot.Waiting.Count)), m);   // (its place in the queue)
            }
        }

        // the waits that start at m's come back to it
        private bool InKnot(TrafficMover m)
        {
            seen.Clear();
            stack.Clear();
            PushStep(m, m.Agent, null);
            return ComesBack(m);
        }

        // A re-routing vehicle still waiting at a closed crossing after its retry time looks for another way again.
        private sealed class RerouteRetry : IEvent
        {
            private readonly TrafficControl traffic; private readonly TrafficMover m; private readonly int wait;
            public RerouteRetry(TrafficControl traffic, TrafficMover m, int wait) { this.traffic = traffic; this.m = m; this.wait = wait; }
            public void Execute()
            {
                if (m.AtCrossing == null || m.WaitSerial != wait || traffic.retrying) return;
                m.RerouteVersion = -1;
                traffic.RetryAtCrossing(m);
                if (m.AtCrossing != null) traffic.LeaveLockedCrossing(m);
            }
        }

        // m waits at a crossing whose rail users stand on it with no end in sight (a crane that waits for the load m brings), and no
        // vehicle of the floor moves by itself: nothing opens it any more. m takes its way round it, although no schedule rests
        // with that entry: counted, as that of one held back by vehicles none of which will move.
        private void LeaveLockedCrossing(TrafficMover m)
        {
            var c = m.AtCrossing;
            if (retrying || AllUsers(c).Exists(u => !(u is IRailStander s && s.Stands))) return;
            foreach (var a in fleet)
                if (a.Mover != null ? !a.Mover.IsWaiting : !a.IsIdle && (a.Executor.IsDown || !double.IsNaN(a.Executor.StepEndTime))) return;
            int at = c.Waiting.IndexOf(m), resolved = DeadlocksResolved;
            c.Waiting.Remove(m);
            m.AtCrossing = null;
            releasing = true;
            bool went;
            try { went = TryReroute(m); }
            finally { releasing = false; }
            if (!went)
            {
                m.AtCrossing = c;
                c.Waiting.Insert(Math.Max(0, Math.Min(at, c.Waiting.Count)), m);
                return;
            }
            if (m.Avoids && DeadlocksResolved == resolved) UncertifiedEntries++;
            m.Entered();
            Changed();
        }

        // ── vehicle bodies ───────────────────────────────────────────────────

        /// <summary>A member's body: its <paramref name="length"/> behind its point and the <paramref name="gap"/> it keeps to
        /// the vehicle behind (in the network's distance units; 0 and 0: a point, the default). A vehicle with a body holds,
        /// besides the node it stands on or drives to, every node behind it within its length plus the gap, and gives each up
        /// as its tail (and the gap) clears it. Only where nodes are reserved.</summary>
        public void SetBody(TaskExecutor member, double length, double gap)
        {
            if (member == null) return;
            if (double.IsNaN(length) || length < 0 || double.IsInfinity(length)) throw new ArgumentException($"Vehicle '{member.Name}': its length must be 0 or more.");
            if (double.IsNaN(gap) || gap < 0 || double.IsInfinity(gap)) throw new ArgumentException($"Vehicle '{member.Name}': its gap must be 0 or more.");
            double reach = length + gap;
            if (reach > 0) reaches[member] = reach; else reaches.Remove(member);
            if (agents.TryGetValue(member, out var a)) a.Reach = reach;
        }

        /// <summary>How far behind its point a vehicle holds the nodes it passed (its length plus its gap; 0: a point).</summary>
        public double ReachOf(TaskExecutor member) => member != null && reaches.TryGetValue(member, out double r) ? r : 0;

        /// <summary>The nodes a vehicle holds now: the one it stands on or drives to, those its body covers, those reserved
        /// ahead of it across a crossing (ids; empty where nodes are not reserved).</summary>
        public List<string> NodesHeldBy(TaskExecutor member)
        {
            var list = new List<string>();
            if (member == null || !agents.TryGetValue(member, out _)) return list;
            foreach (var n in nodes.Values)
                if (n != null && n.Holders.Exists(h => h.Executor == member)) list.Add(n.Id);
            list.Sort(string.CompareOrdinal);
            return list;
        }

        // The node a vehicle drove off stays held until its tail and gap clear it (at `clearAt` on its odometer).
        internal void Behind(TrafficAgent a, NodeSpot node, double clearAt) => a.Tail.Add(new TailSpot { Node = node, ClearAt = clearAt });

        // The vehicle's body has cleared the nodes behind it up to `odometer`: it gives them up.
        internal void ReleaseTail(TrafficAgent a, double odometer)
        {
            List<NodeSpot> gone = null;
            for (int i = 0; i < a.Tail.Count;)
            {
                var e = a.Tail[i];
                if (e.ClearAt > odometer) { i++; continue; }
                a.Tail.RemoveAt(i);
                (gone ?? (gone = new List<NodeSpot>())).Add(e.Node);
            }
            if (gone == null) return;
            foreach (var n in gone)
                if (n != a.Node && !a.Tail.Exists(t => t.Node == n) && !(a.Mover != null && a.Mover.HoldsAhead(n))) Leave(n, a);
        }

        // every node the body covers is given up (the vehicle was put somewhere else)
        private void DropTail(TrafficAgent a)
        {
            if (a.Tail.Count == 0) return;
            var tail = a.Tail.ToArray();
            a.Tail.Clear();
            foreach (var e in tail) if (e.Node != a.Node && !(a.Mover != null && a.Mover.HoldsAhead(e.Node))) Leave(e.Node, a);
        }

        /// <summary>
        /// The node a step of m reaches — the next one; or, when the step enters a level crossing or the body still covers
        /// one, the first node past every crossing on the way where its body and gap are clear of them (keep clear: it never
        /// stops on a crossing), or the end of its move.
        /// </summary>
        internal int StepTarget(TrafficMover m)
        {
            if (crossings.Count == 0 && zones.Count == 0) return m.Index + 1;
            var a = m.Agent;
            return Target(a, m.Path, m.Index, m.EndIndex, a.Odo, ClearOf(a, m.Path, m.Index, m.Index, a.Odo), false);
        }

        // The odometer reading by which the body, its point at node `at` of the path (its odometer `baseOdo` at node `from`),
        // is clear of every crossing it covers (−∞: it covers none).
        private static double ClearOf(TrafficAgent a, TrafficPath p, int at, int from, double baseOdo)
        {
            double need = double.NegativeInfinity;
            p.NeedCum();
            double odoAt = baseOdo + p.Cum[at] - p.Cum[from];
            if (p.Nodes[at]?.Crossing != null) need = odoAt + a.Reach;
            for (int j = from; j < at; j++)
                if (p.Nodes[j]?.Crossing != null) need = Math.Max(need, baseOdo + p.Cum[j] - p.Cum[from] + a.Reach);
            foreach (var e in a.Tail) if (e.Node.Crossing != null) need = Math.Max(need, e.ClearAt);
            return need;
        }

        // The first node after `at` (odometer `odoAt` there) that is no crossing and lies at or beyond `need`, the crossings
        // passed on the way adding their own clearance; the end of the move at the latest.
        // A vehicle with a body coming into a traffic zone goes in until its tail has cleared the node it came from (its body
        // inside the zone, nothing left behind on the way in), or as deep as the zone goes on its route (play: in the play).
        private int Target(TrafficAgent a, TrafficPath p, int at, int end, double odoAt, double need, bool play)
        {
            p.NeedCum();
            ZoneSpot entering = null;
            if (zones.Count > 0 && a.Reach > 0 && at + 1 <= end && p.Nodes[at + 1]?.Zones != null)
                foreach (var z in p.Nodes[at + 1].Zones) if (!IsIn(a, z, play)) { entering = z; break; }
            double zoneNeed = entering != null ? odoAt + a.Reach : double.NegativeInfinity;
            for (int k = at + 1; k < end; k++)
            {
                double odo = odoAt + p.Cum[k] - p.Cum[at];
                if (p.Nodes[k]?.Crossing != null) { need = Math.Max(need, odo + a.Reach); continue; }
                if (entering != null && k > at + 1 && Array.IndexOf(p.Nodes[k]?.Zones ?? NoZones, entering) < 0)
                {
                    // out of the zone again before the body was all in (a zone shorter than the vehicle): it drives through
                    entering = null; zoneNeed = double.NegativeInfinity;
                }
                double needNow = Math.Max(need, zoneNeed);
                if (double.IsNegativeInfinity(needNow) || odo >= needNow - Eps) return k;
            }
            return Math.Max(at + 1, end);
        }

        private static readonly ZoneSpot[] NoZones = new ZoneSpot[0];

        // a is in the zone (holds a node of it), now or in the play
        private static bool IsIn(TrafficAgent a, ZoneSpot z, bool play)
            => play ? a.PlayZone != null && a.PlayZone[z.Index] > 0
                    : a.ZoneHeld != null && z.Index < a.ZoneHeld.Length && a.ZoneHeld[z.Index] > 0;

        /// <summary>Times a vehicle had to wait for a track or a node (waits of zero length — one freed at that same
        /// instant — not counted), and the total time waited.</summary>
        public int Waits { get; internal set; }
        public double TotalWait { get; internal set; }
        public int DeadlocksResolved { get; private set; }

        /// <summary>Times a vehicle drove past idle vehicles standing on a node of its route (the node went over its
        /// capacity for it).</summary>
        public int IdlePasses { get; private set; }

        /// <summary>Entries a vehicle of an avoiding team made without a certificate (see the class remarks): the state had
        /// none already, or nothing could move otherwise. While it is 0 no deadlock forms among avoiding teams within the
        /// guarantee's conditions.</summary>
        public int UncertifiedEntries { get; private set; }

        /// <summary>The time after which a standing vehicle whose step has no end the traffic can see (one held under a
        /// load, one waiting for a signal) is no longer waited for by the vehicles of avoiding teams: one held back
        /// because of it goes in uncertified, one queued for its node is let through by force — both counted. A
        /// station that holds a vehicle longer than this while others wait for its node is passed too. In the model's
        /// time units; 0 (the default): such a vehicle is waited for for good, and the wait shows in
        /// <see cref="LongestWait"/>.</summary>
        public double Patience { get; set; }

        // the longest wait ended since the statistics started
        private double longestWait;

        /// <summary>The longest a vehicle has waited for a track or a node up to <paramref name="now"/>, waits under way
        /// included: a floor that makes no progress shows here whatever else is counted.</summary>
        public double LongestWait(double now)
        {
            double longest = longestWait;
            foreach (var a in fleet)
                if (a.Mover != null && a.Mover.IsWaiting) longest = Math.Max(longest, now - a.Mover.WaitSince);
            return longest;
        }

        /// <summary>The vehicles that have waited for a track, a node or a crossing since <paramref name="since"/> or before, and
        /// still do: what each has waited for, where it stands and since when. Not one off duty, nor one on its way to park.</summary>
        internal List<(TaskExecutor vehicle, string at, string next, double since)> WaitingSince(double since)
        {
            var list = new List<(TaskExecutor, string, string, double)>();
            foreach (var a in fleet)
                if (a.Mover != null && a.Mover.IsWaiting && a.Mover.WaitBegan <= since && !a.Executor.IsDown && !a.Executor.GoesToPark)
                    list.Add((a.Executor, a.Mover.Path.Ids[a.Mover.Index], a.Mover.Path.Ids[a.Mover.Index + 1], a.Mover.WaitBegan));
            return list;
        }

        internal void Waited(double time) { if (time > longestWait) longestWait = time; }

        /// <summary>Moves in progress under this control.</summary>
        public int ActiveMoves => movers.Count;

        // ── what a vehicle holds ─────────────────────────────────────────────

        /// <summary>A track or a node: who is on it and who waits for it.</summary>
        internal abstract class Spot
        {
            public int Capacity;
            public readonly List<TrafficAgent> Holders = new List<TrafficAgent>();
            public readonly List<TrafficMover> Waiting = new List<TrafficMover>();
        }

        internal sealed class Segment : Spot
        {
            public string From, To;
            public int Traversals, Waits;
            public double WaitTotal;
            public double Area, Last;   // ∫ holders dt up to Last
            // the waits of the last vehicles that asked for it, each way (null: none, or not kept)
            public RecentWaits Forth, Back;
        }

        /// <summary>How long the last vehicles that asked for a track in one direction waited for it. Apart from the
        /// statistics: the warm-up does not forget it.</summary>
        internal sealed class RecentWaits
        {
            /// <summary>How many vehicles are remembered.</summary>
            public const int Kept = 10;
            private readonly double[] waits = new double[Kept];
            private int count, next;
            public double LastAt { get; private set; }

            public void Add(double wait, double now)
            {
                waits[next] = wait;
                next = (next + 1) % Kept;
                if (count < Kept) count++;
                LastAt = now;
            }

            public int Count => count;
            public double Total { get { double sum = 0; for (int i = 0; i < count; i++) sum += waits[i]; return sum; } }
        }

        internal sealed class NodeSpot : Spot
        {
            public string Id;
            // what a vehicle standing on it may need next (null until asked for)
            public NodeSpot[] MayNeed;
            // the state played forward by the avoidance check (valid while PlayStamp is the check's): the vehicles on it,
            // and how many of them take a place (an idle one is driven past)
            public int PlayStamp, PlayCount;
            public readonly List<TrafficAgent> Playing = new List<TrafficAgent>();
            // the ways out of it: the track and the node at its end (null until asked for; a node not reserved is null), and
            // the length of each (the shortest track of the vehicles' type)
            public (Segment seg, NodeSpot node)[] Outs;
            public double[] OutLengths;
            // a dead end: one neighbour, the way in and the way out (known with Outs)
            public bool DeadEnd;
            // the level crossing at it (null: none), the traffic zones it is in (null: none)
            public LevelCrossing Crossing;
            public ZoneSpot[] Zones;
        }

        /// <summary>A traffic zone: a group of nodes holding at most <see cref="Spot.Capacity"/> vehicles; a vehicle is in it
        /// while any node it holds (its point or its body) is one of them.</summary>
        internal sealed class ZoneSpot : Spot
        {
            public string Id;
            public int Index;
            public HashSet<string> NodeIds;
            // statistics: vehicles that came in, waits at its edge and their time, the time-weighted mean of the vehicles in it
            public int Entries, Waits, MaxIn;
            public double WaitTotal, Area, Last;
            // the state the look-ahead plays (valid while PlayStamp is the check's): the vehicles in it, those taking a place
            public int PlayStamp, PlayCount;
            public readonly List<TrafficAgent> Playing = new List<TrafficAgent>();
        }

        private sealed class ReferenceComparer : IEqualityComparer<IReadOnlyList<string>>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public bool Equals(IReadOnlyList<string> a, IReadOnlyList<string> b) => ReferenceEquals(a, b);
            public int GetHashCode(IReadOnlyList<string> o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private static (string, string) Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

        // The track between two nodes (either direction), created on first use.
        private Segment SegmentOf(string a, string b)
        {
            var key = Key(a, b);
            if (!segments.TryGetValue(key, out var s))
            {
                segments[key] = s = new Segment { From = key.Item1, To = key.Item2, Capacity = CapacityOfTrack(key), Last = Now };
            }
            return s;
        }

        // a track's own capacity (the largest of the tracks joining the two nodes), else the network's
        private int CapacityOfTrack((string, string) key)
        {
            if (network == null) return SegmentCapacity;
            if (trackCapacity == null)
            {
                trackCapacity = new Dictionary<(string, string), int>();
                foreach (var t in network.Tracks)
                {
                    if (t.Capacity <= 0) continue;
                    var k = Key(t.FromId, t.ToId);
                    if (!trackCapacity.TryGetValue(k, out int c) || t.Capacity > c) trackCapacity[k] = t.Capacity;
                }
            }
            return trackCapacity.TryGetValue(key, out int own) ? own : SegmentCapacity;
        }

        // The node as something to reserve (null: it is not reserved), created on first use.
        internal NodeSpot NodeOf(string id)
        {
            if (!ReservesNodes || id == null) return null;
            if (nodes.TryGetValue(id, out var n)) return n;
            var node = network?.GetNode(id);
            crossings.TryGetValue(id, out var crossing);
            List<ZoneSpot> inZones = null;
            foreach (var z in zones) if (z.NodeIds.Contains(id)) (inZones ?? (inZones = new List<ZoneSpot>())).Add(z);
            int capacity = node != null && node.Capacity > 0 ? node.Capacity : NodeCapacity > 0 ? NodeCapacity : crossing != null || inZones != null ? 1 : 0;
            n = capacity > 0 ? new NodeSpot { Id = id, Capacity = capacity, Crossing = crossing, Zones = inZones?.ToArray() } : null;
            if (crossing != null) crossing.Spot = n;
            nodes[id] = n;
            return n;
        }

        private static readonly (Segment, NodeSpot)[] NoWays = new (Segment, NodeSpot)[0];

        // The ways out of a node (over the vehicles' tracks), resolved on first use.
        private (Segment seg, NodeSpot node)[] OutsOf(NodeSpot n)
        {
            if (n.Outs != null) return n.Outs;
            if (network == null) return n.Outs = NoWays;
            EnsureWays();
            if (!waysOut.TryGetValue(n.Id, out var to)) return n.Outs = NoWays;
            var outs = new (Segment, NodeSpot)[to.Count];
            n.OutLengths = new double[to.Count];
            for (int i = 0; i < outs.Length; i++) { outs[i] = (SegmentOf(n.Id, to[i]), NodeOf(to[i])); n.OutLengths[i] = wayLength[(n.Id, to[i])]; }
            n.DeadEnd = to.Count == 1 && (!waysIn.TryGetValue(n.Id, out var from) || from.TrueForAll(f => f == to[0]));
            return n.Outs = outs;
        }

        // the ways a vehicle can drive between two nodes (over the vehicles' tracks), with their lengths, built once
        private void EnsureWays()
        {
            if (waysOut == null)
            {
                waysOut = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                waysIn = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                wayLength = new Dictionary<(string, string), double>();
                void Way(string from, string to, double length)
                {
                    if (!wayLength.TryGetValue((from, to), out double l) || length < l) wayLength[(from, to)] = length;
                    if (!waysOut.TryGetValue(from, out var list)) waysOut[from] = list = new List<string>();
                    if (!list.Contains(to)) list.Add(to);
                    if (!waysIn.TryGetValue(to, out list)) waysIn[to] = list = new List<string>();
                    if (!list.Contains(from)) list.Add(from);
                }
                foreach (var t in network.Tracks)
                {
                    if (t.Type != TrackType.TravelPath) continue;
                    Way(t.FromId, t.ToId, t.Length);
                    if (t.Bidirectional) Way(t.ToId, t.FromId, t.Length);
                }
            }
        }

        // A dead end: a node with one neighbour, its way in and its way out (a spur).
        private bool IsDeadEnd(NodeSpot n)
        {
            if (n == null) return false;
            OutsOf(n);
            return n.DeadEnd;
        }

        // The only way out of a node (false: several ways, or none).
        private bool Exit(NodeSpot n, out Segment seg, out NodeSpot node)
        {
            seg = null; node = null;
            if (n == null) return false;
            var outs = OutsOf(n);
            if (outs.Length != 1) return false;
            seg = outs[0].seg; node = outs[0].node;
            return true;
        }

        // ── what is told of it (only read) ───────────────────────────────────

        /// <summary>A track, either direction (null: nobody has driven it yet), and the vehicles it holds at once.</summary>
        internal Spot TrackSpot(string a, string b, out int capacity)
        {
            var key = Key(a, b);
            capacity = CapacityOfTrack(key);
            return segments.TryGetValue(key, out var s) ? s : null;
        }

        /// <summary>The waits for each track are kept as they end (a planner reads them); off, nothing is.</summary>
        internal bool KeepsWaits { get; set; }

        // a vehicle waited this long for the track from a to b: it entered it, or gave it up
        internal void WaitedFor(string a, string b, double wait)
        {
            var s = SegmentOf(a, b);
            var waits = s.From == a ? s.Forth ?? (s.Forth = new RecentWaits()) : s.Back ?? (s.Back = new RecentWaits());
            waits.Add(wait, Now);
        }

        /// <summary>How long vehicles wait lately for the track from <paramref name="a"/> to <paramref name="b"/>: the mean over the
        /// last that asked for it, with one that waits now and has waited longer than that; and when that was last known (NaN:
        /// nobody asked for it, or it is not kept).</summary>
        internal double RecentWait(string a, string b, out double at)
        {
            at = double.NaN;
            if (!KeepsWaits || !segments.TryGetValue(Key(a, b), out var s)) return double.NaN;
            var waits = s.From == a ? s.Forth : s.Back;
            int n = waits?.Count ?? 0;
            double total = n > 0 ? waits.Total : 0, mean = n > 0 ? total / n : double.NaN;
            if (n > 0) at = waits.LastAt;
            foreach (var v in fleet)
            {
                var m = v.Mover;
                if (m == null || !m.IsWaiting || m.Segment != s || m.Path.Ids[m.Index] != a) continue;
                double wait = Now - m.AskedAt;
                if (n > 0 && wait <= mean) continue;   // how long it will be is not known yet: it says nothing until then
                total += wait;
                n++;
                at = Now;
            }
            return n > 0 ? total / n : double.NaN;
        }

        internal IReadOnlyList<ZoneSpot> Zones => zones;

        /// <summary>The vehicles it knows: the members of its teams, then any other that has driven on it.</summary>
        internal IEnumerable<TaskExecutor> Vehicles
        {
            get
            {
                foreach (var m in members) yield return m;
                foreach (var a in fleet) if (!members.Contains(a.Executor)) yield return a.Executor;
            }
        }

        /// <summary>The move a vehicle makes (null: it stands).</summary>
        internal TrafficMover MoverOf(TaskExecutor v) => agents.TryGetValue(v, out var a) ? a.Mover : null;

        /// <summary>Vehicles on a track now (either direction).</summary>
        public int Occupancy(string a, string b) => segments.TryGetValue(Key(a, b), out var s) ? s.Holders.Count : 0;

        /// <summary>Vehicles holding a node now (0 for a node that is not reserved).</summary>
        public int NodeOccupancy(string id) => id != null && nodes.TryGetValue(id, out var n) && n != null ? n.Holders.Count : 0;

        /// <summary>Vehicles held back by the look-ahead now (<see cref="TrafficDeadlocks.Avoid"/>).</summary>
        public int HeldBack => refused.Count;

        // ── routes ───────────────────────────────────────────────────────────

        /// <summary>A route's tracks and nodes, with each track's length on the route's track types — resolved once per
        /// route; the headings and the turn at each node only when a team that takes time to turn drives it.</summary>
        internal sealed class TrafficPath
        {
            public IReadOnlyList<string> Ids;
            public Segment[] Segments;     // [i]: Ids[i] → Ids[i + 1]
            public NodeSpot[] Nodes;       // [i]: Ids[i] (null: not reserved)
            public double[] Lengths;
            public double[] Limits;        // each track's speed limit (0: none)
            public double[] DirX, DirZ;    // a track's heading on the floor (NaN: straight up or down); null until asked for
            public double[] TurnDegrees;   // [i]: at Ids[i], between the tracks before and after it (0 at the first node)
            public double[] Cum;           // [i]: the length from Ids[0] to Ids[i]; null until asked for (bodies, crossings)

            /// <summary>Works out the lengths from the route's start (once).</summary>
            public void NeedCum()
            {
                if (Cum != null) return;
                var cum = new double[Ids.Count];
                for (int i = 1; i < cum.Length; i++) cum[i] = cum[i - 1] + Lengths[i - 1];
                Cum = cum;
            }

            /// <summary>Works out the headings and turns (once), from the nodes' coordinates.</summary>
            public void NeedHeadings(TransportNetwork network)
            {
                if (DirX != null) return;
                int tracks = Segments.Length;
                var dirX = new double[tracks]; DirZ = new double[tracks]; TurnDegrees = new double[Ids.Count];
                for (int i = 0; i < tracks; i++)
                {
                    var a = network.GetNode(Ids[i]); var b = network.GetNode(Ids[i + 1]);
                    double dx = a != null && b != null ? b.X - a.X : 0, dz = a != null && b != null ? b.Z - a.Z : 0;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    dirX[i] = d > 1e-9 ? dx / d : double.NaN;
                    DirZ[i] = d > 1e-9 ? dz / d : double.NaN;
                    if (i > 0) TurnDegrees[i] = Degrees(dirX[i - 1], DirZ[i - 1], dirX[i], DirZ[i]);
                }
                DirX = dirX;
            }
        }

        internal TrafficPath PathOf(TransportNetwork.RouteResult route, NetworkTravel travel)
        {
            if (paths.TryGetValue(route, out var p)) return p;
            var ids = new List<string>(route.Nodes.Count);
            foreach (var n in route.Nodes) ids.Add(n.Id);
            paths[route] = pathsByIds[ids] = p = BuildPath(ids, travel, i => route.Tracks[i]);
            return p;
        }

        internal TrafficPath PathOf(IReadOnlyList<string> ids, NetworkTravel travel, bool loaded)
        {
            if (ids == null) return null;
            if (pathsByIds.TryGetValue(ids, out var p)) return p;
            return BuildPath(ids, travel, loaded);   // (a way made for one move is not kept)
        }

        // on the track types the vehicle's routes are planned on (any type: a shorter conveyor / crane track between the same
        // two nodes gave a shorter segment than the planned leg)
        private TrafficPath BuildPath(IReadOnlyList<string> ids, NetworkTravel travel, bool loaded)
            => BuildPath(ids, travel, i => travel.StepTrack(ids[i], ids[i + 1], loaded));

        private TrafficPath BuildPath(IReadOnlyList<string> ids, NetworkTravel travel, Func<int, Track> trackOf)
        {
            int n = ids.Count, tracks = Math.Max(0, n - 1);
            var p = new TrafficPath { Ids = ids, Segments = new Segment[tracks], Nodes = new NodeSpot[n], Lengths = new double[tracks], Limits = new double[tracks] };
            for (int i = 0; i < n; i++) p.Nodes[i] = NodeOf(ids[i]);
            for (int i = 0; i < tracks; i++)
            {
                p.Segments[i] = SegmentOf(ids[i], ids[i + 1]);
                var track = trackOf(i);
                p.Lengths[i] = track?.Length ?? travel.Distance(ids[i], ids[i + 1]);
                p.Limits[i] = track?.MaxSpeed ?? 0;
            }
            return p;
        }

        /// <summary>The angle between two headings on the floor, 0–180 (0 when either is unknown).</summary>
        internal static double Degrees(double ax, double az, double bx, double bz)
        {
            if (double.IsNaN(ax) || double.IsNaN(bx)) return 0;
            double dot = Math.Max(-1, Math.Min(1, ax * bx + az * bz));
            double degrees = Math.Acos(dot) * 180.0 / Math.PI;
            return degrees < 1e-6 ? 0 : degrees;
        }

        // ── vehicles ─────────────────────────────────────────────────────────

        /// <summary>A member of a team under this control: it stands on its home node from the start of the run (a vehicle
        /// the control does not know takes its node at its first move).</summary>
        public void AddMember(TaskExecutor member)
        {
            if (member == null || members.Contains(member)) return;
            members.Add(member);
            if (clock == null) clock = member.GetSimClock();
        }

        internal TrafficAgent AgentOf(TaskExecutor executor)
        {
            if (agents.TryGetValue(executor, out var a)) return a;
            agents[executor] = a = new TrafficAgent(executor) { Free = executor.CurrentTask == null, Still = executor.CurrentTask == null, Reach = ReachOf(executor) };
            fleet.Add(a);
            if (clock == null) clock = executor.GetSimClock();
            // an idle vehicle on a node lets the others by, and its way out is no longer a known next step
            if (ReservesNodes) { executor.BecameAvailable += OnAvailable; executor.RestsStopped += OnAvailable; executor.StateChanged += OnState; executor.TaskStarted += OnTask; }
            return a;
        }

        // The vehicle stands on this node now, whoever else does (the start of a run, or a place it reached outside a
        // driven move).
        internal void Stand(TrafficAgent a, NodeSpot node)
        {
            if (a.Node == node) return;
            var old = a.Node;
            a.Node = node;
            a.Still = false;   // (it is no longer where it stood idle)
            Touch(a);
            if (node != null && !node.Holders.Contains(a)) { node.Holders.Add(a); EnterZones(node, a); }
            if (old != null) Leave(old, a);
            DropTail(a);   // (its body is where it stands now)
        }

        // The vehicle that just drove off `node` stands on it again; false when others fill it now.
        internal bool HoldAgain(TrafficAgent a, NodeSpot node)
        {
            if (!HasRoom(node, a) || node?.Crossing != null && node.Crossing.IsClosed && !node.Holders.Contains(a)) return false;
            if (node?.Zones != null) foreach (var z in node.Zones) if (!HasRoom(z, a)) return false;
            a.Node = node;
            Hold(node, a);
            return true;
        }

        // It stands with its body over a level crossing: what drives on the rail waits for it as long as it stays.
        internal void WarnOnCrossing(TrafficAgent a, string at)
        {
            if (crossings.Count == 0 || clock == null) return;
            foreach (var t in a.Tail)
                if (t.Node?.Crossing is LevelCrossing c && !c.WarnedBody)
                {
                    c.WarnedBody = true;
                    clock.Context.Warn($"Vehicle '{a.Executor.Name}' stands at '{at}' with its body over the level crossing '{c.Node}': the crossing cannot close until it leaves. " +
                                       "Put the place farther from the crossing than the vehicle's length and gap.");
                }
        }

        // It gives up the node ahead that it does not drive to after all (its body may cover it still).
        internal void GiveBack(TrafficAgent a, NodeSpot node)
        {
            if (node != null && node != a.Node && !a.Tail.Exists(t => t.Node == node)) Leave(node, a);
        }

        internal void Register(TrafficMover m) { movers.Add(m); Touch(m.Agent); }
        internal void Unregister(TrafficMover m) { movers.Remove(m); Touch(m.Agent); }

        internal TrafficMover MoverOf(TaskExecutor executor, TravelLeg leg)
        {
            foreach (var m in movers) if (m.Moves(executor, leg)) return m;
            return null;
        }

        private double Now => clock != null ? clock.GetSimulationTime() : 0;

        // a track's time-weighted occupancy, up to now (before its holders change)
        private void Account(Spot spot)
        {
            if (!(spot is Segment s)) return;
            double now = Now;
            s.Area += s.Holders.Count * (now - s.Last);
            s.Last = now;
        }

        private void Hold(Spot spot, TrafficAgent a)
        {
            if (spot == null || spot.Holders.Contains(a)) return;
            Account(spot);
            spot.Holders.Add(a);
            if (spot is NodeSpot n && n.Zones != null) EnterZones(n, a);
            Touch(a);
        }

        private static bool HasRoom(Spot spot, TrafficAgent a)
            => spot == null || spot.Holders.Count < spot.Capacity || spot.Holders.Contains(a);

        /// <summary>
        /// <paramref name="m"/> asks for the next track of its route and the node at its end: true when it holds them now
        /// (there was room; or it drives past idle vehicles; or its wait would close a deadlock and it is let through),
        /// false when it waits — in the queue of the track / node that is full, or held back by its team's avoidance.
        /// </summary>
        internal bool Acquire(TrafficMover m)
        {
            if (m.ReservedTo > m.Index) return true;   // a step across a crossing: the way is its own already
            CloseZoneWait(m);
            if (TryChange(m)) return true;
            return AcquireBody(m);
        }

        private bool AcquireBody(TrafficMover m)
        {
            if (crossings.Count == 0 && zones.Count == 0) { m.StepTo = m.Index + 1; return AcquireNext(m); }
            bool got = AcquireStep(m);
            if (!got) m.Rewait();
            return got;
        }

        // ── following a riding element ───────────────────────────────────────

        /// <summary>Moves sent on their way to another place (the riding element they were bound for moved), since the start
        /// or the warm-up.</summary>
        public int Retargets { get; private set; }

        // m is to go somewhere else, or by another way: true when it makes its first step there now.
        private bool TryChange(TrafficMover m) => m.PendingTarget != null && TryRetarget(m) || m.PendingWay != null && TryWay(m);

        // m's destination is now m.PendingTarget: it takes the shortest way there from its node (through no closed
        // crossing) — kept only if it makes its first step on it at once, as a re-route (a certified entry for an avoiding
        // team); else it keeps its way for now and tries again at its next node or when it asks again.
        private bool TryRetarget(TrafficMover m)
        {
            string target = m.PendingTarget;
            var path = m.Path;
            if (m.EndIndex < path.Ids.Count - 1 || path.Ids[path.Ids.Count - 1] == target) { m.PendingTarget = null; return false; }
            var way = RouteAvoidingClosed(path.Ids[m.Index], target, m);
            if (way == null) return false;   // no way there now: it tries again at its next node
            if (way.Count < 2) { m.PendingTarget = null; return false; }   // it stands there: it drives on from where it arrives
            string to = m.LegTo;
            m.PendingTarget = null;
            m.LegTo = target;
            if (TryPath(m, way))
            {
                Retargets++;
                m.Retargeted(path);
                return true;
            }
            m.LegTo = to;
            m.PendingTarget = target;
            return false;
        }

        // The way its planner chose for m while it moves: taken from its node on, if that is on it and it makes the first step
        // at once; else it keeps its own and tries again at its next node or when it asks again. Forgotten when m is off it, or
        // bound for another place.
        private bool TryWay(TrafficMover m)
        {
            var path = m.Path;
            var way = m.PendingWay;
            int last = path.Ids.Count - 1, at = way.IndexOf(path.Ids[m.Index]);
            if (m.EndIndex < last || at < 0 || way[way.Count - 1] != path.Ids[last]) { m.WayDone(false); return false; }
            bool same = way.Count - at == path.Ids.Count - m.Index;
            for (int i = at; i < way.Count && same; i++) same = way[i] == path.Ids[m.Index + i - at];
            if (same) { m.ForgetWay(); return false; }   // the one it has
            onlyFree = true;
            bool took;
            try { took = TryPath(m, way.GetRange(at, way.Count - at)); }
            finally { onlyFree = false; }
            if (!took) return false;
            m.WayChanged(path);
            return true;
        }

        // a way chosen by a planner is being tried, and its own may be free: no step is forced to end a deadlock or let through
        // without a certificate, and no third way is looked for round a closed crossing
        private bool onlyFree;

        // m goes from its node by `way`, kept only if it makes its first step on it now (certified for an avoiding team); else
        // all is put back as it was.
        private bool TryPath(TrafficMover m, List<string> way)
        {
            var path = m.Path;
            var ids = new List<string>(m.Index + way.Count);
            for (int i = 0; i < m.Index; i++) ids.Add(path.Ids[i]);
            ids.AddRange(way);
            var newPath = BuildPath(ids, m.Model.Network, m.Loaded);
            bool heldBack = m.WasHeldBack;
            int backoff = m.Backoff, looked = m.RerouteIndex, stepTo = m.StepTo;
            long lookedAt = m.RerouteVersion;
            double distance = m.LegDistance;
            m.SwapPath(newPath);
            bool wasTrial = trialStep;
            trialStep = true;
            bool got;
            try { got = AcquireBody(m); }
            finally { trialStep = wasTrial; }
            if (got) return true;
            StopWaiting(m);   // (queued or held back on the new way: it keeps its own for now)
            m.WasHeldBack = heldBack;
            m.Backoff = backoff;
            m.RerouteIndex = looked;   // (on its own way it may still look for one round a closed crossing)
            m.RerouteVersion = lookedAt;
            m.StepTo = stepTo;   // (put back in a queue it is not asked again: a cycle of waits is found by its own step)
            m.SwapPath(path, distance);
            return false;
        }

        // A waiting vehicle given another destination or way looks at once (moving, it does at its next node).
        internal void ChangeWaiting(TrafficMover m)
        {
            if (!m.IsWaiting) return;
            if (m.AtCrossing != null) { RetryAtCrossing(m); return; }
            if (m.Refused)
            {
                int i = refused.IndexOf(m);
                if (retrying || i < 0) { m.RetryAt = 0; return; }
                retrying = true;
                try { AskAgain(i); }
                finally { retrying = false; }
                Changed();
                return;
            }
            var spot = m.WaitingOn;
            if (spot == null) return;
            int at = spot.Waiting.IndexOf(m);
            spot.Waiting.Remove(m);
            m.WaitingOn = null;
            if (TryChange(m)) { m.Entered(); Changed(); return; }
            m.WaitingOn = spot;
            spot.Waiting.Insert(Math.Max(0, Math.Min(at, spot.Waiting.Count)), m);
            m.Rewait();   // (what it waits for is what it was)
        }

        // A step where crossings may be: a closed one on the way stops it; one entered (or one its body covers) makes it
        // reserve the way past them at once.
        private bool AcquireStep(TrafficMover m)
        {
            if (m.Reroutes && !onlyFree && AnyClosed() && RerouteDue(m) && TryReroute(m)) return true;
            int to = StepTarget(m);
            m.StepTo = to;
            var closed = ClosedCrossing(m, to);
            if (closed != null) { WaitAtCrossing(m, closed); return false; }
            m.AtCrossing = null;
            if (zones.Count > 0)
            {
                // a zone of the step without room: a full spot like a track or a node (a cycle through it is resolved)
                var zone = ZoneBlock(m, to);
                if (zone != null)
                {
                    if (ClosesCycle(m, zone, null))
                    {
                        if (onlyFree) return false;
                        DeadlocksResolved++;
                        if (to <= m.Index + 1) { Hold(m.Segment, m.Agent); Hold(m.NextNode, m.Agent); m.ReservedTo = -1; }
                        else HoldThrough(m, to);
                        return true;
                    }
                    QueueForZone(m, zone);
                    return false;
                }
            }
            if (to <= m.Index + 1) return AcquireNext(m);
            var a = m.Agent;
            Spot first = null;
            for (int k = m.Index; k < to && first == null; k++)
            {
                var seg = m.Path.Segments[k];
                if (!HasRoom(seg, a)) { first = seg; break; }
                var node = m.Path.Nodes[k + 1];
                if (!HasRoom(node, a) && !OnlyIdle(node)) first = node;
            }
            if (first == null)
            {
                if (m.Avoids && (!releasing || onlyFree) && !SafeEntry(m))
                {
                    HoldBack(m);
                    return false;
                }
                HoldThrough(m, to);
                return true;
            }
            if (ClosesCycle(m, first, null))
            {
                if (onlyFree) return false;
                DeadlocksResolved++;
                HoldThrough(m, to);
                return true;
            }
            m.WaitingOn = first;
            if (m.Avoids) WatchPatience(m);
            int at = first.Waiting.Count;
            if (m.WasHeldBack) { at = 0; while (at < first.Waiting.Count && first.Waiting[at].WasHeldBack) at++; }
            first.Waiting.Insert(at, m);
            return false;
        }

        // m holds every track and node of its step up to `to` (driving past idle vehicles where only such stand).
        private void HoldThrough(TrafficMover m, int to)
        {
            var a = m.Agent;
            for (int k = m.Index; k < to; k++)
            {
                var node = m.Path.Nodes[k + 1];
                if (!HasRoom(node, a) && OnlyIdle(node))
                {
                    IdlePasses++;
                    foreach (var h in node.Holders) h.Still = true;
                }
                Hold(m.Path.Segments[k], a); Hold(node, a);
            }
            m.ReservedTo = to;
        }

        // The next track and the node at its end.
        private bool AcquireNext(TrafficMover m)
        {
            var a = m.Agent;
            Segment seg = m.Segment;
            NodeSpot node = m.NextNode;
            bool segRoom = HasRoom(seg, a), nodeRoom = HasRoom(node, a);
            // (a vehicle with a task again that has not moved since it stood idle is still driven past by an avoiding one:
            // its entry was made when the node was free to it)
            bool past = segRoom && !nodeRoom && (OnlyIdle(node) || (m.Avoids && OnlyStill(node)));
            if (segRoom && (nodeRoom || past))
            {
                if (m.Avoids && (!releasing || onlyFree) && !SafeEntry(m))
                {
                    HoldBack(m);
                    return false;
                }
                if (past)
                {
                    IdlePasses++;
                    foreach (var h in node.Holders) h.Still = true;   // driven past: so they stay until they move
                }
                Hold(seg, a); Hold(node, a);
                return true;
            }
            // A cycle of waits through this track / node back to m: let m through rather than lock everybody.
            if (ClosesCycle(m, segRoom ? null : seg, nodeRoom ? null : node))
            {
                if (onlyFree) return false;
                DeadlocksResolved++;
                Hold(seg, a); Hold(node, a);
                return true;
            }
            Spot full = segRoom ? (Spot)node : seg;
            m.WaitingOn = full;
            if (m.Avoids) WatchPatience(m);
            // one that was held back at this node has waited longer than those queued since
            int at = full.Waiting.Count;
            if (m.WasHeldBack) { at = 0; while (at < full.Waiting.Count && full.Waiting[at].WasHeldBack) at++; }
            full.Waiting.Insert(at, m);
            return false;
        }

        // m is held back by the avoidance: in arrival order (one asked again keeps its place), with what it waits for.
        private void HoldBack(TrafficMover m)
        {
            if (!m.WasHeldBack) WatchPatience(m);
            m.Refused = m.WasHeldBack = true;
            if (reinsertAt >= 0 && reinsertAt <= refused.Count) refused.Insert(reinsertAt, m); else refused.Add(m);
            m.SeenVersion = version;
            m.Backoff = Math.Min(64, Math.Max(8, m.Backoff * 2));
            m.RetryAt = version + m.Backoff;
            m.ClosesCycle = entryCloses;
            m.Knot.Clear();
            m.Knot.AddRange(knot);
        }

        // every vehicle on the (full) node is idle: none of them will make room by itself
        private static bool OnlyIdle(NodeSpot node)
        {
            if (node == null || node.Holders.Count == 0) return false;
            foreach (var h in node.Holders) if (!h.IsIdle) return false;
            return true;
        }

        // every vehicle on the (full) node is idle, or waits there without having moved since it was
        private static bool OnlyStill(NodeSpot node)
        {
            if (node == null || node.Holders.Count == 0) return false;
            foreach (var h in node.Holders) if (!h.IsIdle && !(h.Still && h.Mover != null && h.Mover.IsWaiting)) return false;
            return true;
        }

        // m stops waiting (its move ends at the node where it waits, or another way it tried is not free: the looks at its
        // patience stay then, for it goes on waiting on its own).
        internal void StopWaiting(TrafficMover m)
        {
            m.WaitingOn?.Waiting.Remove(m);
            m.WaitingOn = null;
            m.AtCrossing?.Waiting.Remove(m);
            m.AtCrossing = null;
            if (m.Refused) { refused.Remove(m); m.Refused = false; }
        }

        internal void Leave(Spot spot, TrafficAgent a)
        {
            if (spot == null) return;
            Account(spot);
            bool held = spot.Holders.Remove(a);
            Touch(a);
            if (held && spot is NodeSpot zoned && zoned.Zones != null) LeaveZones(zoned, a);
            Offer(spot);
            while (spot.Waiting.Count > 0 && spot.Holders.Count < spot.Capacity)
            {
                var next = spot.Waiting[0];
                spot.Waiting.RemoveAt(0);
                next.WaitingOn = null;
                if (Acquire(next)) next.Entered();   // else it waits for the other of its track and node, or is held back
            }
            if (spot is ZoneSpot zone) PassIdle(zone);   // still full, but of idle vehicles only
            if (spot is NodeSpot node)
            {
                PassIdle(node);   // still full, but of idle vehicles only
                if (node.Crossing != null && node.Holders.Count == 0) CrossingFreed(node.Crossing);
            }
            Changed();
        }

        // The vehicles queued for a node on which only idle vehicles stand drive past them; one whose track is taken
        // queues for the track instead (it passes when the track is free).
        private void PassIdle(NodeSpot node)
        {
            if (node.Waiting.Count == 0 || !OnlyIdle(node)) return;
            foreach (var m in node.Waiting.ToArray())
            {
                if (m.WaitingOn != node || !OnlyIdle(node)) continue;
                node.Waiting.Remove(m);
                if (!HasRoom(m.Segment, m.Agent)) { m.WaitingOn = m.Segment; m.Segment.Waiting.Add(m); continue; }
                m.WaitingOn = null;
                if (Acquire(m)) m.Entered();
            }
        }

        // A freed track / node goes first to the vehicles held back in front of it — they were there before anyone
        // queued for it since — oldest first.
        private void Offer(Spot spot)
        {
            if (refused.Count == 0) return;
            if (retrying)
            {
                foreach (var m in refused) if (m.Segment == spot || m.NextNode == spot) m.RetryAt = 0;
                retryAgain = true;
                return;
            }
            retrying = true;
            try
            {
                for (int i = 0; i < refused.Count && spot.Holders.Count < spot.Capacity; i++)
                {
                    var m = refused[i];
                    if (m.Segment != spot && m.NextNode != spot) continue;
                    if (AskAgain(i)) i = -1;                                   // the order may have changed: from the oldest again
                    else if (i >= refused.Count || refused[i] != m) i--;        // it queues for something full now
                }
            }
            finally { retrying = false; }
        }

        // The vehicle at this place among those held back asks again: true when it went in.
        private bool AskAgain(int i)
        {
            var m = refused[i];
            refused.RemoveAt(i);
            m.Refused = false;
            reinsertAt = i;
            bool entered;
            try { entered = Acquire(m); }
            finally { reinsertAt = -1; }
            if (entered) m.Entered();
            return entered;
        }

        /// <summary>Something moved: the vehicles held back by the avoidance ask again, in arrival order — those whose
        /// knot or wanted track / node changed, the others after a bounded number of changes.</summary>
        internal void Changed()
        {
            if (refused.Count == 0) return;
            if (retrying) { retryAgain = true; return; }
            retrying = true;
            try
            {
                do
                {
                    retryAgain = false;
                    for (int i = 0; i < refused.Count; i++)
                    {
                        var m = refused[i];
                        if (!Due(m)) continue;
                        if (AskAgain(i)) { retryAgain = true; break; }   // the order may have changed under it: from the first again
                        if (i >= refused.Count || refused[i] != m) i--;
                    }
                }
                while (retryAgain);
            }
            finally { retrying = false; }
            // Looked at once the events of this instant are over (another vehicle may be about to set off): is one of
            // them held back by vehicles none of which will move by itself?
            if (refused.Count > 0 && !stuckCheckPending && clock != null)
            {
                stuckCheckPending = true;
                clock.ScheduleEvent(new StuckCheck(this), 0);
            }
        }

        // Is asking again worth it? The answer depends on the whole traffic: these are the changes that most likely
        // matter, and the bound keeps a vehicle from waiting on a guess.
        private bool Due(TrafficMover m)
        {
            if (m.SeenVersion == version) return false;   // nothing changed since it was held back
            if (version >= m.RetryAt) return true;
            if (!HasRoom(m.Segment, m.Agent) || !(HasRoom(m.NextNode, m.Agent) || OnlyStill(m.NextNode))) return true;   // full now: it queues there
            foreach (var a in m.Knot) if (a.Stamp > m.SeenVersion) return true;
            return false;
        }

        private sealed class StuckCheck : IEvent
        {
            private readonly TrafficControl traffic;
            public StuckCheck(TrafficControl traffic) { this.traffic = traffic; }
            public void Execute() => traffic.Unstick();
        }

        private sealed class PatienceCheck : IEvent
        {
            private readonly TrafficControl traffic; private readonly TrafficMover mover; private readonly int wait, look;
            public PatienceCheck(TrafficControl traffic, TrafficMover mover, int look)
            { this.traffic = traffic; this.mover = mover; wait = mover.WaitSerial; this.look = look; }
            public void Execute() { if (mover.IsWaiting && mover.WaitSerial == wait) traffic.PatienceOver(mover, look); }
        }

        // m, of an avoiding team, starts to wait: its wait is looked at when the patience may have run out — and three
        // times more, each twice as late, never for ever (a clock with nothing else left must come to rest).
        private void WatchPatience(TrafficMover m, int look = 0)
        {
            if (!(Patience > 0) || !ReservesNodes || clock == null || look > 3) return;
            m.LookLater(clock.ScheduleEvent(new PatienceCheck(this, m, look), Patience * (1 << look) * 1.000001));
        }

        // m still waits: when it waits for vehicles none of which will move by itself — a standing one whose step has no
        // end counts once it has stood for the patience — it goes in: held back, uncertified (Unstick); queued for a
        // track / node on which only such vehicles stand, by force. Both are counted.
        private void PatienceOver(TrafficMover m, int look)
        {
            if (retrying) { WatchPatience(m, look); return; }
            if (m.Refused) Unstick();
            else if (m.WaitingOn != null && OnlyStanding(m.WaitingOn) && Stuck(m)
                     && (crossings.Count == 0 || ClosedCrossing(m, m.StepTo) == null))
            {
                m.WaitingOn.Waiting.Remove(m);
                m.WaitingOn = null;
                DeadlocksResolved++;
                if (crossings.Count > 0 && m.StepTo > m.Index + 1) HoldThrough(m, m.StepTo);
                else { Hold(m.Segment, m.Agent); Hold(m.NextNode, m.Agent); }
                m.Entered();
                return;
            }
            if (m.IsWaiting) WatchPatience(m, look + 1);
        }

        private static bool OnlyStanding(Spot spot)
        {
            foreach (var h in spot.Holders) if (h.Mover != null) return false;
            return spot.Holders.Count > 0;
        }

        // Will none of the vehicles m waits for — held back, or queued for a full track / node — move by itself? Followed through what each waits for — the
        // holders of the track / node it queues for, the knot of one held back: a vehicle driving or at work, or one
        // with room in front of it, will.
        private bool Stuck(TrafficMover m)
        {
            seen.Clear();
            stack.Clear();
            if (m.Refused) { foreach (var a in m.Knot) if (a != m.Agent) stack.Push(a); }
            else
            {
                PushStep(m, m.Agent, m.Agent);
                if (stack.Count == 0) return false;   // room now: its turn comes
            }
            bool stuck = true;
            while (stuck && stack.Count > 0)
            {
                var a = stack.Pop();
                if (!seen.Add(a)) continue;
                var w = a.Mover;
                // standing: an idle one stays; one on a timed step will move; one on a step with no end in sight (held)
                // is waited for until it has stood for the patience
                if (w == null)
                {
                    stuck = a.IsIdle || (double.IsNaN(a.Executor.StepEndTime) && Patience > 0 && Now - a.Since > Patience);
                    continue;
                }
                if (!w.IsWaiting) { stuck = false; continue; }
                if (w.Refused) { foreach (var k in w.Knot) if (k != m.Agent) stack.Push(k); continue; }
                // at a closed crossing: the rail opens it by itself, unless what closes it waits for vehicles in turn
                if (w.AtCrossing != null) { if (!PushRailWaits(w.AtCrossing, m.Agent)) stuck = false; continue; }
                if (!PushStep(w, a, m.Agent)) { stuck = false; continue; }
            }
            seen.Clear();
            stack.Clear();
            return stuck;
        }

        // A vehicle held back by vehicles none of which will move by itself asks again; if it still cannot go, it goes in
        // without a certificate — counted (the oldest such; first one whose entry closes no cycle now). A deadlock that
        // follows is resolved and counted.
        private void Unstick()
        {
            stuckCheckPending = false;
            if (retrying) return;
            for (bool again = true; again && refused.Count > 0;)
            {
                again = false;
                int pick = -1;
                retrying = true;
                try
                {
                    for (int i = 0; i < refused.Count; i++)
                    {
                        var m = refused[i];
                        if (!Stuck(m)) continue;
                        if (m.SeenVersion != version)
                        {
                            if (AskAgain(i)) { again = true; break; }
                            if (i >= refused.Count || refused[i] != m) { i--; continue; }
                            if (!Stuck(m)) continue;
                        }
                        if (pick < 0) pick = i;
                        if (!m.ClosesCycle) { pick = i; break; }
                    }
                    if (!again && pick >= 0)
                    {
                        var m = refused[pick];
                        refused.RemoveAt(pick);
                        m.Refused = false;
                        releasing = true;
                        bool went;
                        try { went = Acquire(m); }
                        finally { releasing = false; }
                        if (went) { UncertifiedEntries++; m.Entered(); }
                        again = true;
                    }
                }
                finally { retrying = false; }
                if (again) Changed();
            }
        }

        // A member became free: the vehicles waiting for the node it stands on may drive past it, and those held back
        // because of it ask again.
        private void OnAvailable(Resource resource)
        {
            if (!(resource is TaskExecutor ex) || !agents.TryGetValue(ex, out var a)) return;
            a.Free = ex.CurrentTask == null && a.Mover == null;   // (its team may have given it its next task already)
            NowIdle(a);
        }

        // A member's task holds it idle (it waits for a charger): it is driven past like a free one.
        private void OnState(Element element, ElementState old, ElementState state)
        {
            // (with no task it is the team's to say when it is free: OnAvailable)
            if (state != ElementState.IDLE || !(element is TaskExecutor ex) || ex.CurrentTask == null || !agents.TryGetValue(ex, out var a) || !a.IsIdle) return;
            NowIdle(a);
        }

        // A task that begins by holding its member (its own charge, waiting for a charger) changes no state when the
        // member was idle already: looked at once the task has started.
        private void OnTask(TaskExecutor ex, TaskSequence task)
        {
            if (clock == null || task == null || task.Steps.Count == 0 || task.Steps[0].Kind != StepKind.Hold || task.Steps[0].HoldState != ElementState.IDLE) return;
            if (agents.TryGetValue(ex, out var a)) clock.ScheduleEvent(new IdleLook(this, a), 0);
        }

        private sealed class IdleLook : IEvent
        {
            private readonly TrafficControl traffic; private readonly TrafficAgent agent;
            public IdleLook(TrafficControl traffic, TrafficAgent agent) { this.traffic = traffic; this.agent = agent; }
            public void Execute() { if (agent.IsIdle) traffic.NowIdle(agent); }
        }

        private void NowIdle(TrafficAgent a)
        {
            if (a.IsIdle) a.Still = true;
            Touch(a);
            if (a.Node != null) PassIdle(a.Node);
            if (a.Tail.Count > 0) foreach (var t in a.Tail.ToArray()) PassIdle(t.Node);   // (and those under its body)
            foreach (var z in zones) if (z.Holders.Contains(a)) PassIdle(z);
            Changed();
        }

        // ── cycles ───────────────────────────────────────────────────────────

        // Does m waiting for these (full) spots close a cycle? (one of their holders waits — transitively — for something
        // m holds)
        private bool ClosesCycle(TrafficMover m, Spot a, Spot b)
        {
            seen.Clear();
            stack.Clear();
            Push(a, null); Push(b, null);
            return ComesBack(m);
        }

        private bool ComesBack(TrafficMover m)
        {
            bool found = false;
            while (stack.Count > 0)
            {
                var h = stack.Pop();
                if (h == m.Agent) { found = true; break; }
                if (!seen.Add(h)) continue;
                var w = h.Mover;
                if (w == null || !w.IsWaiting) continue;
                // (one held back queues for nothing: it asks again by itself, and goes in when nothing else can move)
                if (w.Refused) continue;
                // one at a closed crossing waits for the rail, and through it for the vehicles the rail waits for
                if (w.AtCrossing != null) { PushRailWaits(w.AtCrossing, null); continue; }
                PushStep(w, h, null);
            }
            seen.Clear();
            stack.Clear();
            return found;
        }

        // The holders of the full tracks and nodes of the step w waits to make — its next track and node, or every one of a
        // step across a crossing (it may queue for a node past the crossing) — go on the search stack: false when none is
        // full for a (its turn comes).
        private bool PushStep(TrafficMover w, TrafficAgent a, TrafficAgent but)
        {
            int to = Math.Min(Math.Max(w.StepTo, w.Index + 1), w.Path.Segments.Length);
            bool any = false;
            for (int k = w.Index; k < to; k++)
            {
                var seg = w.Path.Segments[k];
                var node = w.Path.Nodes[k + 1];
                if (IsFullFor(seg, a)) { any = true; Push(seg, but); }
                if (IsFullFor(node, a)) { any = true; Push(node, but); }
                if (node?.Zones != null)
                    foreach (var z in node.Zones) if (IsFullFor(z, a)) { any = true; Push(z, but); }
            }
            return any;
        }

        // The vehicles a closed crossing waits for: the holders of the crossings its rail users wait to clear before they move
        // (a crane whose move waits for a vehicle's body on another crossing). True when every user waits so and some vehicle
        // was pushed; false when a user will move by itself (at work, moving, standing free).
        private readonly List<LevelCrossing> railAwaits = new List<LevelCrossing>();
        private bool PushRailWaits(LevelCrossing c, TrafficAgent but)
        {
            bool any = false;
            foreach (var u in AllUsers(c))
            {
                railAwaits.Clear();
                if (!u.AwaitsCrossings(railAwaits)) return false;
                foreach (var w in railAwaits)
                    if (w.Spot != null && w.Spot.Holders.Count > 0) { any = true; Push(w.Spot, but); }
            }
            return any;
        }

        private static List<ICrossingUser> AllUsers(LevelCrossing c)
        {
            var list = new List<ICrossingUser>(c.Closers);
            foreach (var u in c.Pending) if (!list.Contains(u)) list.Add(u);
            return list;
        }

        private void Push(Spot spot, TrafficAgent but)
        {
            if (spot == null) return;
            foreach (var h in spot.Holders) if (h != but) stack.Push(h);
        }

        private static bool IsFullFor(Spot spot, TrafficAgent a)
            => spot != null && spot.Holders.Count >= spot.Capacity && !spot.Holders.Contains(a);

        // ── avoidance ────────────────────────────────────────────────────────

        internal void Touch(TrafficAgent a) { a.Stamp = ++version; a.Since = Now; }

        /// <summary>
        /// May m enter its next track and node? (see the class remarks.) No when the entry closes a cycle of next steps
        /// now, or when no way of playing the traffic forward from it comes to rest without a knot. The vehicles of the
        /// knot found are left in <see cref="knot"/> for the vehicle held back.
        /// </summary>
        private bool SafeEntry(TrafficMover m)
        {
            if (!ReservesNodes) return true;   // nothing a vehicle keeps while it waits is known here
            plain = crossings.Count == 0 && reaches.Count == 0 && zones.Count == 0;
            knot.Clear();
            knotRecorded = true;
            Set(m);
            entryCloses = Knots(m.Agent);
            bool rests = false;
            if (!entryCloses && !KnotStands(m.Agent))
            {
                rests = Rests(m);
                // (a knot with m in it is one of a state that never was: m is held back)
                lastKnot.Clear();
                if (!rests && !knot.Contains(m.Agent)) { lastKnot.AddRange(knot); lastKnotVersion = version; }
            }
            else if (!entryCloses) { knot.Clear(); knot.AddRange(lastKnot); }
            knotRecorded = false;
            if (rests || entryCloses || knot.Contains(m.Agent)) return rests;
            // The knot found is among other vehicles — it is in the traffic whether m enters or not (routes that meet
            // head-on, a floor too full to schedule): its entry closes no cycle and is made, uncertified.
            UncertifiedEntries++;
            return true;
        }

        // The knot the last check found is still there: none of its vehicles has moved since (and not long ago), and the
        // vehicle asking is not one of them — the traffic need not be played forward again to find it.
        private bool KnotStands(TrafficAgent asking)
        {
            if (lastKnot.Count == 0 || version - lastKnotVersion > 64) return false;
            foreach (var a in lastKnot) if (a == asking || a.Stamp > lastKnotVersion) return false;
            return true;
        }

        // Does the traffic, m entered, come to rest without a knot? Played forward in the fleet's order and in the
        // reverse, each time with no vehicle joining a queue whose head cannot go on, then with every vehicle simply as
        // far as it can: any of these is a schedule the traffic can follow, and one is enough.
        private bool Rests(TrafficMover m)
        {
            for (int order = 0; order < 2; order++)
            {
                if (order > 0) Set(m);
                if (ComesToRest(false, order)) return true;
                Set(m);
                if (ComesToRest(true, order)) return true;
            }
            return false;
        }

        // The state to play forward: every vehicle on the node it stands on or drives to (m: on the node its step reaches),
        // its body on the nodes behind it, the moving ones with the rest of their route.
        private void Set(TrafficMover m)
        {
            playStamp++;
            playing.Clear();
            foreach (var a in fleet)
            {
                var w = a.Mover;
                a.PlayPath = null;
                a.PlayHead = null;
                if (!plain) a.PlayWaitsFor.Clear();
                if (zones.Count > 0) { if (a.PlayZone == null || a.PlayZone.Length < zones.Count) a.PlayZone = new int[zones.Count]; else Array.Clear(a.PlayZone, 0, a.PlayZone.Length); }
                a.PlayNode = a.Node;
                a.PlayIdle = w == null && a.IsIdle;
                if (a.PlayIdle) a.Still = true;   // entries are certified on its standing idle: it is driven past until it moves
                else if (w != null && w != m && a.Still && w.IsWaiting) a.PlayIdle = true;   // (with a task again, not moved yet)
                if (w != null && w.Path != null && w.Path.Nodes.Length > 0)
                {
                    int end = w.EndIndex;
                    // (one reserved across a crossing drives to the end of it without waiting)
                    int at = w == m ? w.StepTo : w.AtNode ? w.Index : w.Index + 1;
                    at = Math.Min(end, Math.Max(at, w.ReservedTo));
                    a.PlayPath = w.Path;
                    a.PlayAt = at;
                    a.PlayEnd = end;
                    a.PlayNode = w.Path.Nodes[at];
                    a.PlayBase = Math.Min(w.OdoIndex, at);
                    a.PlayBaseOdo = a.Odo;
                }
                if (a.PlayNode == null && a.PlayPath == null && a.Tail.Count == 0) continue;   // on no reserved node, going nowhere
                PutAll(a);
                playing.Add(a);
            }
        }

        private void Put(NodeSpot node, TrafficAgent a)
        {
            if (node == null) return;
            if (node.PlayStamp != playStamp) { node.PlayStamp = playStamp; node.PlayCount = 0; node.Playing.Clear(); }
            node.Playing.Add(a);
            if (!a.PlayIdle) node.PlayCount++;
            if (node.Zones != null)
                foreach (var z in node.Zones)
                {
                    if (a.PlayZone[z.Index]++ > 0) continue;   // in it already
                    if (z.PlayStamp != playStamp) { z.PlayStamp = playStamp; z.PlayCount = 0; z.Playing.Clear(); }
                    z.Playing.Add(a);
                    if (!a.PlayIdle) z.PlayCount++;
                }
        }

        private void Take(NodeSpot node, TrafficAgent a)
        {
            if (node == null || node.PlayStamp != playStamp) return;
            if (!node.Playing.Remove(a)) return;
            if (!a.PlayIdle) node.PlayCount--;
            if (node.Zones != null)
                foreach (var z in node.Zones)
                {
                    if (a.PlayZone[z.Index] <= 0 || --a.PlayZone[z.Index] > 0 || z.PlayStamp != playStamp) continue;
                    if (z.Playing.Remove(a) && !a.PlayIdle) z.PlayCount--;
                }
        }

        // a can come into the zone in the play: it is in it already, or there is room
        private bool ZoneRoomFor(ZoneSpot z, TrafficAgent a)
            => z.PlayStamp != playStamp || a.PlayZone[z.Index] > 0 || z.PlayCount < z.Capacity;

        // the zone keeps a out in the play: a is not in it and as many vehicles are in it as it holds (an idle one counts)
        private bool ZoneTakenFor(ZoneSpot z, TrafficAgent a)
            => z.PlayStamp == playStamp && a.PlayZone[z.Index] == 0 && z.Playing.Count >= z.Capacity;

        // the vehicle on its node in the play, and its body on the nodes behind it
        private void PutAll(TrafficAgent a)
        {
            Put(a.PlayNode, a);
            if (plain || !(a.Reach > 0)) return;
            BodyAt(a, a.PlayAt, bodyBuffer);
            foreach (var n in bodyBuffer) Put(n, a);
        }

        private void TakeAll(TrafficAgent a)
        {
            Take(a.PlayNode, a);
            if (plain || !(a.Reach > 0)) return;
            BodyAt(a, a.PlayAt, bodyBuffer);
            foreach (var n in bodyBuffer) Take(n, a);
        }

        // The nodes a's body covers behind its point, at node `at` of its route in the play (or where it stands), each once
        // and its own node left out: those of the route it passed within its reach, and those it held before. Standing (in
        // the play), less what its free run clears.
        private void BodyAt(TrafficAgent a, int at, List<NodeSpot> into)
        {
            into.Clear();
            bodyClear.Clear();
            var p = a.PlayPath;
            NodeSpot front = p != null ? p.Nodes[at] : a.PlayNode;
            double odo = a.Odo;
            if (p != null)
            {
                p.NeedCum();
                odo = a.PlayBaseOdo + p.Cum[at] - p.Cum[a.PlayBase];
                for (int j = at - 1; j >= a.PlayBase; j--)
                {
                    if (p.Cum[at] - p.Cum[j] >= a.Reach - Eps) break;
                    var n = p.Nodes[j];
                    if (n != null && n != front && !into.Contains(n)) { into.Add(n); bodyClear.Add(odo - (p.Cum[at] - p.Cum[j]) + a.Reach); }
                }
            }
            foreach (var e in a.Tail)
            {
                if (!(e.ClearAt > odo + Eps) || e.Node == front) continue;
                int k = into.IndexOf(e.Node);
                if (k < 0) { into.Add(e.Node); bodyClear.Add(e.ClearAt); }
                else if (e.ClearAt > bodyClear[k]) bodyClear[k] = e.ClearAt;
            }
            if (p == null || at >= a.PlayEnd) FreeRun(front, odo, into);
        }

        // A vehicle standing on `front` whose only way out leads onto a node its own body covers (out of a spur shorter than
        // it) gets there without waiting for anyone, whenever it leaves, and its body clears behind it on the way: what it
        // can keep while it waits for something is only what the body still covers there, and the nodes of that way.
        private void FreeRun(NodeSpot front, double odo, List<NodeSpot> body)
        {
            if (front == null || body.Count == 0) return;
            double run = 0;
            var at = front;
            freePath.Clear();
            while (freePath.Count < 8 && Exit(at, out _, out var next) && next != null && next != front && body.Contains(next) && !freePath.Contains(next))
            {
                run += at.OutLengths[0];
                freePath.Add(next);
                at = next;
            }
            if (freePath.Count == 0) return;
            for (int i = body.Count - 1; i >= 0; i--)
                if (!freePath.Contains(body[i]) && !(bodyClear[i] > odo + run + Eps)) { body.RemoveAt(i); bodyClear.RemoveAt(i); }
        }

        // a can drive onto the node: there is room besides a itself (idle ones on it are driven past), and it is no
        // crossing closed to it
        private bool RoomFor(NodeSpot node, TrafficAgent a)
        {
            if (plain) return Room(node);
            if (node == null) return true;
            if (node.Crossing != null && node.Crossing.IsClosed && !node.Holders.Contains(a)) return false;
            if (node.Zones != null) foreach (var z in node.Zones) if (!ZoneRoomFor(z, a)) return false;
            if (node.PlayStamp != playStamp) return true;
            int count = node.PlayCount;
            if (a.Reach > 0 && !a.PlayIdle && node.Playing.Contains(a)) count--;   // (its own body is no obstacle)
            return count < node.Capacity;
        }

        // a vehicle can drive onto the node (idle ones on it are driven past)
        private bool Room(NodeSpot node) => node == null || node.PlayStamp != playStamp || node.PlayCount < node.Capacity;

        // as many vehicles stand on it as it holds (an idle one counts)
        private bool Taken(NodeSpot node) => node != null && node.PlayStamp == playStamp && node.Playing.Count >= node.Capacity;

        // Where a's next step in the play ends: the next node, or past a crossing (keep clear).
        private int PlayTarget(TrafficAgent a, int at)
        {
            if (crossings.Count == 0 && zones.Count == 0) return at + 1;
            var p = a.PlayPath;
            p.NeedCum();
            double odo = a.PlayBaseOdo + p.Cum[at] - p.Cum[a.PlayBase];
            return Target(a, p, at, a.PlayEnd, odo, ClearOf(a, p, at, a.PlayBase, a.PlayBaseOdo), true);
        }

        // a can make its next step in the play (to `to`): every node of it has room for a
        private bool CanStep(TrafficAgent a, out int to)
        {
            if (plain) { to = a.PlayAt + 1; return Room(a.PlayPath.Nodes[to]); }
            to = PlayTarget(a, a.PlayAt);
            for (int k = a.PlayAt + 1; k <= to; k++) if (!RoomFor(a.PlayPath.Nodes[k], a)) return false;
            return !playThrough || ThroughZones(a, to);
        }

        // The careful play lets a vehicle into a zone only when it can drive on through it (or to the end of its move inside
        // it): one that went in and stood there waiting for the node past it would keep the whole zone, and the vehicles
        // queued for the zone with it — a wait the greedy schedules then cannot order.
        private bool playThrough;
        private bool ThroughZones(TrafficAgent a, int to)
        {
            var p = a.PlayPath;
            for (int k = a.PlayAt + 1; k <= to; k++)
            {
                var zs = p.Nodes[k]?.Zones;
                if (zs == null) continue;
                foreach (var z in zs)
                {
                    if (IsIn(a, z, true) || Array.IndexOf(p.Nodes[to]?.Zones ?? NoZones, z) < 0) continue;
                    for (int j = to + 1; j <= a.PlayEnd; j++)
                    {
                        var n = p.Nodes[j];
                        if (!RoomFor(n, a)) return false;
                        if (n == null || n.Zones == null || Array.IndexOf(n.Zones, z) < 0) break;   // out of it
                    }
                }
            }
            return true;
        }

        // the first node of a's next step without room for it
        private NodeSpot Block(TrafficAgent a)
        {
            int to = PlayTarget(a, a.PlayAt);
            for (int k = a.PlayAt + 1; k <= to; k++) if (!RoomFor(a.PlayPath.Nodes[k], a)) return a.PlayPath.Nodes[k];
            return null;
        }

        // a step tried in the play is taken back (one that stood still stands still again)
        private void Back(TrafficAgent a, int from, bool still)
        {
            Step(a, from);
            if (!still) return;
            TakeAll(a);
            a.PlayIdle = true;
            PutAll(a);
        }

        private void Step(TrafficAgent a, int to)
        {
            if (plain)
            {
                Take(a.PlayNode, a);
                a.PlayIdle = false;   // (one that stood still takes its place once it moves)
                a.PlayAt = to;
                a.PlayNode = a.PlayPath.Nodes[to];
                Put(a.PlayNode, a);
                return;
            }
            TakeAll(a);
            a.PlayIdle = false;
            a.PlayAt = to;
            a.PlayNode = a.PlayPath.Nodes[to];
            PutAll(a);
        }

        // Plays the state forward — each moving vehicle, in the fleet's order and again while any moved, as far along its
        // route as there is room and the step closes no cycle — and looks for a knot in the wait graph of the state it
        // ends in: true when there is none.
        private bool ComesToRest(bool careful, int order)
        {
            int count = playing.Count;
            bool recorded = knotRecorded;
            knotRecorded = false;
            playThrough = careful && zones.Count > 0;
            bool moved;
            do
            {
                moved = false;
                for (int i = 0; i < count; i++)
                {
                    var a = playing[order == 0 ? i : count - 1 - i];
                    int to = 0;
                    while (a.PlayMoves && (plain ? Room(a.PlayPath.Nodes[to = a.PlayAt + 1]) : CanStep(a, out to)))
                    {
                        bool still = a.PlayIdle;
                        int from = a.PlayAt;
                        Step(a, to);
                        a.PlayHead = null;
                        if (Knots(a)) { Back(a, from, still); break; }
                        if (careful && !Drains(a)) { Back(a, from, still); a.PlayHead = drainHead; break; }
                        moved = true;
                    }
                }
            }
            while (moved);
            playThrough = false;
            knotRecorded = recorded;
            graphStamp++;
            trail.Clear();
            if (knotRecorded) knot.Clear();
            foreach (var a in playing)
                if (a.Grey != graphStamp && Knotted(a, null)) return false;
            return true;
        }

        // Does u, where it is in the played state, wait — through the vehicles each waiting for the next — for itself?
        private bool Knots(TrafficAgent u)
        {
            markStamp++;
            u.Mark = markStamp;
            knotHasStander = false;
            return LeadsTo(u, u, null, false);
        }

        // Can the queue u stands in move on? Its head — the first vehicle ahead with room in front — is tried one step on,
        // and again while that leaves it behind another queue (a bounded number of times): false when such a step closes
        // a cycle, i.e. u would wait behind a vehicle that cannot take the room in front of it (two rings sharing the
        // free node, each full of vehicles bound for the other).
        private bool Drains(TrafficAgent u)
        {
            tried.Clear();
            if (!plain) u.PlayWaitsFor.Clear();
            triedFrom.Clear();
            bool drains = true, behindStander = false;
            var a = u;
            for (int n = 0; n < 8; n++)
            {
                int guard = playing.Count;
                while (a != null && a.PlayMoves && !CanStep(a, out _) && guard-- > 0)
                {
                    TrafficAgent ahead = null;
                    var block = plain ? a.PlayPath.Nodes[a.PlayAt + 1] : Block(a);
                    if (block != null && block.PlayStamp == playStamp)
                        foreach (var g in block.Playing) if (g != a && !g.PlayIdle) { ahead = g; break; }
                    a = ahead;
                }
                if (a == null || guard < 0 || !a.PlayMoves) break;
                int from = a.PlayAt;
                Step(a, plain ? from + 1 : PlayTarget(a, from));
                tried.Add(a);
                triedFrom.Add(from);
                if (Knots(a))
                {
                    drains = false; behindStander = knotHasStander; drainHead = a.PlayMoves ? a.PlayPath.Nodes[a.PlayAt + 1] : null;
                    // with bodies, the vehicles that knot would hold may wait for u where it stays: u waits for them
                    if (reaches.Count > 0)
                    {
                        u.PlayWaitsFor.Clear();
                        foreach (var g in playing) if (g != u && g.Mark == markStamp) u.PlayWaitsFor.Add(g);
                    }
                    break;
                }
                if (!a.PlayMoves || CanStep(a, out _)) break;
            }
            for (int i = tried.Count - 1; i >= 0; i--) Step(tried[i], triedFrom[i]);
            // Behind a standing vehicle the queue waits for that one to go — unless u, where it is, would be in its way:
            // with every vehicle of the queue taken to need what comes after the room in front of it, u waits for itself.
            if (behindStander)
            {
                markStamp++;
                u.Mark = markStamp;
                drains = !LeadsTo(u, u, null, true);
            }
            return drains;
        }

        // One of the vehicles a waits for is the target, or waits for it in turn. (from: the vehicle the search came by.)
        private bool LeadsTo(TrafficAgent a, TrafficAgent target, TrafficAgent from, bool atRest)
        {
            if (plain)
            {
                NodeSpot one = null;
                NodeSpot[] many = NeedsPlain(a, atRest, ref one);
                int count = many != null ? many.Length : one != null ? 1 : 0;
                for (int i = 0; i < count; i++)
                {
                    var node = many != null ? many[i] : one;
                    if (node == a.PlayNode || !Taken(node)) continue;
                    foreach (var g in node.Playing)
                    {
                        if (g == a || (g.PlayIdle && g.PlayMoves)) continue;   // (one still standing where it idled is driven past)
                        bool hit = g == target;
                        if (!hit && g.Mark != markStamp) { g.Mark = markStamp; hit = LeadsTo(g, target, a, atRest); }
                        if (!hit) continue;
                        if (!a.PlayMoves && !a.PlayIdle) knotHasStander = true;
                        if (knotRecorded) knot.Add(a);
                        return true;
                    }
                }
                return false;
            }
            var need = Needs(a, atRest);
            for (int i = 0; i < need.Count; i++)
            {
                var node = need[i];
                if (node == null || node == a.PlayNode) continue;
                if (Taken(node) && WaitsFor(a, node.Playing, target, atRest)) return true;
                // a zone it would come into that is full: it waits for the vehicles in the zone
                if (node.Zones != null)
                    foreach (var z in node.Zones)
                        if (ZoneTakenFor(z, a) && WaitsFor(a, z.Playing, target, atRest)) return true;
            }
            return false;
        }

        // One of these vehicles a waits for is the target, or waits for it in turn.
        private bool WaitsFor(TrafficAgent a, List<TrafficAgent> holders, TrafficAgent target, bool atRest)
        {
            foreach (var g in holders)
            {
                if (g == a || (g.PlayIdle && g.PlayMoves)) continue;   // (one still standing where it idled is driven past)
                bool hit = g == target;
                if (!hit && g.Mark != markStamp) { g.Mark = markStamp; hit = LeadsTo(g, target, a, atRest); }
                if (!hit) continue;
                if (!a.PlayMoves && !a.PlayIdle) knotHasStander = true;
                if (knotRecorded) knot.Add(a);
                return true;
            }
            return false;
        }

        // What a vehicle needs next in the played state: nodes Lo to Hi of its route, or a list of nodes.
        private struct Need
        {
            public NodeSpot[] Many, Route;
            public int Lo, Hi;
            public int Count => Many != null ? Many.Length : Route != null ? Hi - Lo + 1 : 0;
            public NodeSpot this[int i] => Many != null ? Many[i] : Route[Lo + i];
        }

        // What a needs next on a plain floor: the next node of its route when that is taken — or, in the state come to rest
        // (atRest), when it could enter it and did not, what it needs after; standing, the nodes it may leave by.
        private NodeSpot[] NeedsPlain(TrafficAgent a, bool atRest, ref NodeSpot one)
        {
            if (a.PlayIdle && !a.PlayMoves) return NoNodes;   // it needs nothing, and may stay for good
            if (!a.PlayMoves) return MayNeed(a.PlayNode);
            var next = a.PlayPath.Nodes[a.PlayAt + 1];
            if (!atRest || !Room(next)) { one = next; return null; }
            if (a.PlayAt + 1 >= a.PlayEnd) return MayNeed(next);
            one = a.PlayPath.Nodes[a.PlayAt + 2];
            return null;
        }

        // What a needs next in the played state: the nodes of its next step when it cannot make it — or, in the state come
        // to rest (atRest), when it could make it and did not, what it needs after; standing, the nodes it may leave by.
        private Need Needs(TrafficAgent a, bool atRest)
        {
            if (a.PlayIdle && !a.PlayMoves) return new Need { Many = NoNodes };   // it needs nothing, and may stay for good
            if (!a.PlayMoves) return new Need { Many = MayNeed(a.PlayNode) };
            var p = a.PlayPath;
            bool can = CanStep(a, out int to);
            if (!atRest || !can) return new Need { Route = p.Nodes, Lo = a.PlayAt + 1, Hi = to };
            if (to >= a.PlayEnd) return new Need { Many = MayNeed(p.Nodes[to]) };
            return new Need { Route = p.Nodes, Lo = to + 1, Hi = PlayTarget(a, to) };
        }

        // A cycle in the wait graph of the state come to rest, through a or the vehicles it waits for.
        private bool Knotted(TrafficAgent a, TrafficAgent from)
        {
            a.Grey = graphStamp;
            trail.Add(a);
            if (a.PlayHead != null && a.PlayMoves && CanStep(a, out _))
            {
                // kept out of a queue: it waits for whoever stands in the way of the queue's head once that has moved on
                if (a.PlayHead.PlayStamp == playStamp)
                    foreach (var g in a.PlayHead.Playing)
                        if (g != a && Reaches(g, a)) return true;
                if (!plain) foreach (var g in a.PlayWaitsFor) if (Reaches(g, a)) return true;
            }
            else if (plain)
            {
                NodeSpot one = null;
                NodeSpot[] many = NeedsPlain(a, true, ref one);
                int count = many != null ? many.Length : one != null ? 1 : 0;
                for (int i = 0; i < count; i++)
                {
                    var node = many != null ? many[i] : one;
                    if (node == a.PlayNode) continue;
                    // the next node of a stuck vehicle is full for it; any other need counts when a vehicle stands there
                    if (!(a.PlayMoves && node == a.PlayPath.Nodes[a.PlayAt + 1] ? !Room(node) : Taken(node))) continue;
                    foreach (var g in node.Playing)
                    {
                        if (g == a || (g.PlayIdle && g.PlayMoves)) continue;
                        if (Reaches(g, a)) return true;
                    }
                }
            }
            else
            {
                var need = Needs(a, true);
                int stepTo = a.PlayMoves ? (plain ? a.PlayAt + 1 : PlayTarget(a, a.PlayAt)) : -1;
                for (int i = 0; i < need.Count; i++)
                {
                    var node = need[i];
                    if (node == null || node == a.PlayNode) continue;
                    // a node of the step a stuck vehicle cannot make is full for it; any other need counts when a vehicle
                    // stands there
                    bool inStep = InStep(a, node, stepTo);
                    if (node.Zones != null)
                        foreach (var z in node.Zones)
                        {
                            // a zone it would come into without room: it waits for the vehicles in it
                            if (!(inStep ? !ZoneRoomFor(z, a) : ZoneTakenFor(z, a))) continue;
                            foreach (var g in z.Playing)
                            {
                                if (g == a || (g.PlayIdle && g.PlayMoves)) continue;
                                if (Reaches(g, a)) return true;
                            }
                        }
                    if (!(inStep ? !RoomFor(node, a) : Taken(node))) continue;
                    if (node.PlayStamp != playStamp) continue;
                    foreach (var g in node.Playing)
                    {
                        if (g == a || (g.PlayIdle && g.PlayMoves)) continue;
                        if (Reaches(g, a)) return true;
                    }
                }
            }
            a.Black = graphStamp;
            trail.RemoveAt(trail.Count - 1);
            return false;
        }

        // the node is one of a's next step (a moving, its step ending at `stepTo`)
        private static bool InStep(TrafficAgent a, NodeSpot node, int stepTo)
        {
            for (int k = a.PlayAt + 1; k <= stepTo; k++) if (a.PlayPath.Nodes[k] == node) return true;
            return false;
        }

        // a waits for g: true when g is on the search path (a cycle: the knot is kept for the vehicle held back) or
        // leads to one.
        private bool Reaches(TrafficAgent g, TrafficAgent a)
        {
            if (g.Black == graphStamp) return false;
            if (g.Grey != graphStamp) return Knotted(g, a);
            if (knotRecorded)
                for (int k = trail.IndexOf(g); k >= 0 && k < trail.Count; k++)
                {
                    knot.Add(trail[k]);
                }
            return true;
        }

        private static readonly NodeSpot[] NoNodes = new NodeSpot[0];

        // The nodes a vehicle standing on n may need next — where it goes is not known until it has a route: its only
        // way out; of several, those it cannot be met on (one-way tracks) and the dead ends at its side; out of a dead
        // end, also any way on from the junction. (A two-way track to another junction is not guessed.)
        private NodeSpot[] MayNeed(NodeSpot n)
        {
            if (n == null) return NoNodes;
            if (n.MayNeed != null) return n.MayNeed;
            var outs = OutsOf(n);
            var list = new List<NodeSpot>();
            void Add(NodeSpot node) { if (node != null && node != n && !list.Contains(node)) list.Add(node); }
            if (outs.Length == 1)
            {
                Add(outs[0].node);
                if (n.DeadEnd && outs[0].node != null)
                    foreach (var (_, next) in OutsOf(outs[0].node)) if (!IsDeadEnd(next)) Add(next);   // (into another dead end: seen when it asks)
            }
            else
                foreach (var (_, next) in outs)
                    if (next != null && (IsDeadEnd(next) || !waysOut.TryGetValue(next.Id, out var back) || !back.Contains(n.Id))) Add(next);
            return n.MayNeed = list.Count == 0 ? NoNodes : list.ToArray();
        }

        /// <summary>The nodes with several ways out of which one is a two-way track to another junction: where a vehicle
        /// that stood on one of them goes next is not covered by the avoidance (it may meet another head-on). A two-way
        /// track inside a traffic zone of capacity 1 is not counted: one working vehicle at a time drives on it.</summary>
        public List<string> NodesOutsideAvoidance()
        {
            var list = new List<string>();
            if (network == null || !ReservesNodes) return list;
            foreach (var node in network.Nodes)
            {
                var n = NodeOf(node.Id);
                if (n == null) continue;
                var outs = OutsOf(n);
                if (outs.Length < 2) continue;
                var may = MayNeed(n);
                foreach (var (_, next) in outs)
                    if (next == null || Array.IndexOf(may, next) < 0 && !InOneLaneZone(n, next)) { list.Add(n.Id); break; }
            }
            return list;
        }

        // both nodes lie in one traffic zone of capacity 1
        private static bool InOneLaneZone(NodeSpot a, NodeSpot b)
        {
            if (a.Zones == null || b.Zones == null) return false;
            foreach (var z in a.Zones) if (z.Capacity == 1 && Array.IndexOf(b.Zones, z) >= 0) return true;
            return false;
        }

        /// <summary>The vehicles that wait now, one per line: where each stands, what it asks for, whether it queues for a
        /// full track / node or is held back by the avoidance (then the vehicles of its knot) — and the standing ones that
        /// are not idle. For the diagnosis of a floor that makes no progress.</summary>
        public string DescribeWaits()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var a in fleet)
            {
                var w = a.Mover;
                if (w == null)
                {
                    if (!a.IsIdle) sb.Append(a.Executor.Name).Append(" stands at ").Append(a.Node?.Id).Append(" (").Append(a.Executor.CurrentState).Append(a.Executor.CurrentTask == null ? ", no task" : ", task " + a.Executor.CurrentTask.Name + " step " + a.Executor.CurrentTask.CurrentStep).Append(")\n");
                    continue;
                }
                if (!w.IsWaiting) continue;
                sb.Append(a.Executor.Name).Append(" at ").Append(a.Node?.Id).Append(w.Refused ? " held back from " : w.AtCrossing != null ? " waits at the closed crossing " + w.AtCrossing.Node + " for " : " queues for ").Append(w.NextNode?.Id ?? w.Path.Ids[w.Index + 1]);
                sb.Append(" (route");
                for (int i = w.Index + 2; i <= w.EndIndex && i < w.Index + 6; i++) sb.Append(' ').Append(w.Path.Ids[i]);
                sb.Append(w.EndIndex > w.Index + 5 ? " … " + w.Path.Ids[w.EndIndex] + ")" : ")");
                if (w.Refused)
                {
                    sb.Append(w.ClosesCycle ? " closes a cycle with" : " no schedule rests; knot");
                    foreach (var k in w.Knot) sb.Append(' ').Append(k.Executor.Name);
                }
                else if (w.WaitingOn != null) foreach (var h in w.WaitingOn.Holders) sb.Append(" <- ").Append(h.Executor.Name);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // ── run ──────────────────────────────────────────────────────────────

        /// <summary>Empties every track and node and forgets the moves (new run); the members stand on their home nodes.</summary>
        public void Reset()
        {
            foreach (var m in new List<TrafficMover>(movers)) m.Cancel();
            movers.Clear();
            refused.Clear();
            fleet.Clear();
            lastKnot.Clear();
            stuckCheckPending = false;
            foreach (var a in agents.Keys) { a.BecameAvailable -= OnAvailable; a.RestsStopped -= OnAvailable; a.StateChanged -= OnState; a.TaskStarted -= OnTask; }
            agents.Clear();
            segments.Clear();
            nodes.Clear();
            paths.Clear();
            pathsByIds.Clear();
            trackCapacity = null;
            waysOut = waysIn = null;
            wayLength = null;
            crossingVersion = 0;
            rerouteCheckPending = lookScheduled = false;
            foreach (var z in zones) { z.Holders.Clear(); z.Waiting.Clear(); z.PlayStamp = 0; z.Playing.Clear(); }
            foreach (var c in crossings.Values)
            {
                c.Closers.Clear(); c.Pending.Clear(); c.Waiting.Clear();
                c.Spot = null; c.ClearScheduled = false; c.WarnedBody = false;
            }
            ResetStatistics();
            if (ReservesNodes)
                foreach (var member in members)
                {
                    var home = NodeOf(member.HomeNode);
                    if (home == null) continue;
                    var agent = AgentOf(member);
                    agent.Free = true;   // a run starts with every member free
                    Stand(agent, home);
                    agent.Still = true;
                }
        }

        /// <summary>Forgets the waits, the deadlocks and the tracks' statistics counted so far; the vehicles and what
        /// they hold carry on. A wait under way counts from now (its part before the warm-up is not observed).</summary>
        public void ResetStatistics()
        {
            Waits = 0; TotalWait = 0; DeadlocksResolved = 0; IdlePasses = 0; UncertifiedEntries = 0; Reroutes = 0; Retargets = 0;
            longestWait = 0;
            statsFrom = Now;
            foreach (var z in zones)
            {
                z.Entries = z.Waits = 0; z.WaitTotal = z.Area = 0;
                z.MaxIn = z.Holders.Count; z.Last = statsFrom;
            }
            foreach (var s in segments.Values)
            {
                s.Traversals = s.Waits = 0;
                s.WaitTotal = s.Area = 0;
                s.Last = statsFrom;
            }
            foreach (var m in movers)
            {
                m.RestartWait();
                if (m.ZoneWaitOn != null) m.ZoneWaitSince = statsFrom;   // (its zone wait too)
            }
        }

        /// <summary>The statistics of every track a vehicle entered or waited for since the start (or the warm-up), by
        /// its two node ids: traversals, waits, time waited and the time-weighted mean of the vehicles on it up to
        /// <paramref name="now"/>.</summary>
        public List<TrafficSegmentStatistics> SegmentStatistics(double now)
        {
            var list = new List<TrafficSegmentStatistics>();
            double observed = now - statsFrom;
            foreach (var s in segments.Values)
            {
                double area = s.Area + s.Holders.Count * Math.Max(0, now - s.Last);
                if (s.Traversals == 0 && s.Waits == 0 && !(area > 0)) continue;
                list.Add(new TrafficSegmentStatistics
                {
                    From = s.From, To = s.To, Capacity = s.Capacity, Traversals = s.Traversals, Waits = s.Waits,
                    WaitTotal = s.WaitTotal, OccupancyAvg = observed > 0 ? area / observed : 0,
                });
            }
            list.Sort((x, y) =>
            {
                int c = string.CompareOrdinal(x.From, y.From);
                return c != 0 ? c : string.CompareOrdinal(x.To, y.To);
            });
            return list;
        }
    }

    /// <summary>A vehicle under traffic control, for the whole run: the node it holds and the move it is making.</summary>
    internal sealed class TrafficAgent
    {
        public readonly TaskExecutor Executor;
        public TrafficControl.NodeSpot Node;   // the node it stands on or drives to (null: not reserved)
        public TrafficMover Mover;
        // its heading on the floor after its last track (NaN: none yet)
        public double HeadingX = double.NaN, HeadingZ = double.NaN;

        public TrafficAgent(TaskExecutor executor) { Executor = executor; }

        // it said it was free (and has not driven since): a member between two tasks, with none for an instant, is not idle
        public bool Free;

        /// <summary>Standing with nothing to do: it may stay where it is for good. Also one whose task holds it idle
        /// until something outside the traffic happens (it waits for a charger): when that will be is not the
        /// traffic's to know, and the vehicle it waits for may be one waiting behind it.</summary>
        public bool IsIdle => Mover == null && (Executor.CurrentTask == null ? Free : HoldsIdle);

        // its task is on a hold step and its state is idle
        private bool HoldsIdle
            => Executor.CurrentState == ElementState.IDLE && Executor.CurrentStep != null && Executor.CurrentStep.Kind == StepKind.Hold;

        // it stood idle (free, or held idle by its task) and has not moved since — it may have a route again and wait for
        // its first track: entries were made on its standing there, so it is driven past until it moves
        public bool Still;

        // the last change of what it holds or does (TrafficControl's count of changes), and its time
        public long Stamp;
        public double Since;

        // In the state the avoidance check plays forward: its route and where it is on it (PlayPath null, or PlayAt =
        // PlayEnd: it stands), the node it is on, whether it is idle.
        public TrafficControl.TrafficPath PlayPath;
        public int PlayAt, PlayEnd;
        public TrafficControl.NodeSpot PlayNode;
        public bool PlayIdle;
        // kept out of a queue in the play: the node the queue's head, one step on, could not go on to
        public TrafficControl.NodeSpot PlayHead;
        public int Mark, Grey, Black;
        // in the play: the node of its route, and its odometer there, from which its body is counted
        public int PlayBase;
        public double PlayBaseOdo;
        // kept out of a queue in the play (vehicles with bodies about): the vehicles of the knot its step would have formed
        public readonly List<TrafficAgent> PlayWaitsFor = new List<TrafficAgent>();

        public bool PlayMoves => PlayPath != null && PlayAt < PlayEnd;

        // its body: how far behind its point it holds the nodes it passed (length + gap; 0: a point), the distance its point
        // has driven up to its node (Node), and the nodes behind it the body still covers, each with the reading at which
        // it is clear
        public double Reach;
        public double Odo;
        // nodes of each traffic zone it holds (by zone index; null: none yet), and in the play
        public int[] ZoneHeld, PlayZone;
        public int PlayZoneStamp;
        public readonly List<TailSpot> Tail = new List<TailSpot>();
    }

    /// <summary>A node behind a vehicle its body (and gap) still covers, and the odometer reading at which it is clear.</summary>
    internal struct TailSpot
    {
        public TrafficControl.NodeSpot Node;
        public double ClearAt;
    }

    /// <summary>
    /// <see cref="NetworkTravel"/> under <see cref="TrafficControl"/>: the vehicle travels the route segment by
    /// segment at the network speed (<see cref="NetworkTravel.SpeedLoaded"/> while it carries something) or the track's limit,
    /// turning on
    /// the spot where its heading changes (<see cref="TurnTime"/>) and waiting at a node (state
    /// <see cref="ResourceStates.TRAFFIC_WAIT"/>) while the next track or node is full. The leg exposes the current
    /// segment and its times for views. Stops pause a segment's travel.
    /// </summary>
    public sealed class TrafficNetworkTravel : ITravelModel, IDrivenTravel, ITravelTimes
    {
        public TrafficNetworkTravel(NetworkTravel network, TrafficControl traffic)
        {
            Network = network ?? throw new ArgumentNullException(nameof(network));
            Traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
        }

        public NetworkTravel Network { get; }
        public TrafficControl Traffic { get; }

        /// <summary>What its vehicles do about deadlocks (default: resolve them as they form).</summary>
        public TrafficDeadlocks Deadlocks { get; set; } = TrafficDeadlocks.Resolve;

        /// <summary>Time to turn 90° on the spot at a node where the heading changes (in proportion for other angles);
        /// 0 = turning takes no time.</summary>
        public double TurnTime { get; set; }

        /// <summary>Its vehicles drive either end first: a turn takes the smaller angle between the track and either end of the
        /// vehicle (at most 90°), so a reversal — backing out of a dead end — takes no turn. Off: the front leads.</summary>
        public bool Bidirectional { get; set; }

        /// <summary>A vehicle whose route meets a closed level crossing — at its next step, or further on when it stands at a
        /// branch — takes the shortest way round that passes none, when it can make its first step on it now; else it
        /// keeps its route, waits at the crossing and looks again when a crossing opens or closes. Off by default.</summary>
        public bool Reroute { get; set; }

        /// <summary>With <see cref="Reroute"/>: a vehicle still waiting at a closed crossing after this time looks for another
        /// way again even if no crossing changed (0, the default: only when one changes).</summary>
        public double RerouteRetry { get; set; }

        public double Distance(string from, string to) => Network.Distance(from, to);

        /// <summary>The time of the shortest route driven alone: no waits for other vehicles, no turns on the spot.</summary>
        public double TimeOf(string from, string to, bool loaded) => Network.TimeOf(from, to, loaded);

        public bool SameTimesAs(ITravelModel other)
            => ReferenceEquals(other, this) || (other is TrafficNetworkTravel t && t.Traffic == Traffic && Network.SameTimesAs(t.Network));

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            var route = Network.RouteOf(executor, from, to);
            return new TravelPlan { Route = Traffic.PathOf(route, Network).Ids, Distance = route.Distance, Duration = double.NaN };
        }

        /// <summary>The move from <paramref name="from"/> to <paramref name="to"/> along <paramref name="way"/> (null: it does not go
        /// from the one to the other, or not by tracks of its vehicles).</summary>
        internal TravelPlan? PlanAlong(IReadOnlyList<string> way, string from, string to, bool loaded)
        {
            // (a plan that took time may have been made when it was further back on that way: it goes on from where it is)
            int at = 0;
            while (at < way.Count && way[at] != from) at++;
            if (at >= way.Count - 1 || way[way.Count - 1] != to) return null;
            double length = 0;
            for (int i = at + 1; i < way.Count; i++)
            {
                var track = Network.StepTrack(way[i - 1], way[i], loaded);
                if (track == null) return null;
                length += track.Length;
            }
            return new TravelPlan { Route = new List<string>(way).GetRange(at, way.Count - at), Distance = length, Duration = double.NaN };
        }

        public void Begin(TaskExecutor executor, TravelLeg leg)
        {
            var m = new TrafficMover(this, executor, leg);
            Traffic.Register(m);
            m.Next();
        }

        public bool EndAtNextNode(TaskExecutor executor, TravelLeg leg)
        {
            var m = Traffic.MoverOf(executor, leg);
            return m != null && m.EndAtNextNode();
        }

        public bool TakeBack(TaskExecutor executor, TravelLeg leg)
        {
            var m = Traffic.MoverOf(executor, leg);
            return m != null && m.TakeBack();
        }

        /// <summary>The move is now bound for <paramref name="node"/> (the riding element it goes to moved): it re-plans at its
        /// next node — at once when it waits at one.</summary>
        internal void Retarget(TaskExecutor executor, TravelLeg leg, string node)
        {
            var m = Traffic.MoverOf(executor, leg);
            if (m == null) return;
            // (back to where it goes already: an earlier new place is forgotten)
            m.PendingTarget = node == m.LegTo ? null : node;
            if (m.PendingTarget != null) Traffic.ChangeWaiting(m);
        }
    }

    /// <summary>One vehicle's move under traffic control (segment by segment).</summary>
    internal sealed class TrafficMover
    {
        private readonly TrafficNetworkTravel model;
        private readonly TaskExecutor executor;
        private readonly TravelLeg leg;
        private int index;              // segment being travelled / waited for: route[index] → route[index + 1]
        private int endIndex = -1;      // ≥ 0: the move ends at route[endIndex] (an interrupted move, at its next node)
        // the track it is on — or, where nodes are not reserved, the one it came by, kept while it waits at the node
        private TrafficControl.Segment holding;
        private WorkHandle work;
        private double waitSince = double.NaN;
        private bool cancelled;

        internal readonly TrafficAgent Agent;
        internal TrafficControl.TrafficPath Path;
        internal TrafficNetworkTravel Model => model;
        internal bool Reroutes => model.Reroute;
        // the zone at whose edge it waits (its wait counted there when it ends) and since when
        internal TrafficControl.ZoneSpot ZoneWaitOn;
        internal double ZoneWaitSince;
        // the crossings' change count and the node at which it last looked for another way
        internal long RerouteVersion = -1;
        internal int RerouteIndex = -1;

        // Its route from here on is another (re-routed, or put back): the nodes behind it stay as they were.
        internal void SwapPath(TrafficControl.TrafficPath path, double distance = double.NaN)
        {
            Path = path;
            leg.Route = path.Ids;
            if (!double.IsNaN(distance)) { leg.Distance = distance; return; }   // put back as it was
            path.NeedCum();
            double driven = Agent.Odo, onWay = path.Cum[path.Ids.Count - 1] - path.Cum[OdoIndex];
            leg.Distance = driven - startOdo + onWay;
        }

        internal double LegDistance => leg.Distance;
        internal bool Loaded => executor.Carried.Count > 0;

        // a re-route made: counted on its executor
        internal void Rerouted(TrafficControl.TrafficPath before)
        {
            executor.Reroutes++;
            GaveUp(before);
        }

        // its new destination, taken at its next node (null: none)
        internal string PendingTarget;
        internal void Retargeted(TrafficControl.TrafficPath before)
        {
            executor.Retargets++;
            GaveUp(before);
        }

        // the way its planner chose for the rest of the move (null: none), and who is told whether it was taken
        internal List<string> PendingWay { get; private set; }
        private Action<bool> wayDone;

        /// <summary>From its next node on it is to go by <paramref name="way"/> — from the one it waits at, at once.</summary>
        internal void ChangeWay(IReadOnlyList<string> way, Action<bool> done)
        {
            if (PendingWay != null)
            {
                if (way.SequenceEqual(PendingWay)) return;   // told again: it is trying already
                WayDone(false);
            }
            PendingWay = new List<string>(way);
            wayDone = done;
            model.Traffic.ChangeWaiting(this);
        }

        internal void ForgetWay() { PendingWay = null; wayDone = null; }

        internal void WayDone(bool taken)
        {
            if (PendingWay == null) return;
            var done = wayDone;
            ForgetWay();
            done?.Invoke(taken);
        }

        internal void WayChanged(TrafficControl.TrafficPath before)
        {
            GaveUp(before);
            WayDone(true);
        }

        // since when it asks for its next track
        internal double AskedAt { get; private set; }

        // it no longer asks for the next track of the way it had: what it waited was for that one
        private void GaveUp(TrafficControl.TrafficPath before)
        {
            double now = executor.GetSimClock().GetSimulationTime();
            if (!(now > AskedAt) || before.Ids[index + 1] == Path.Ids[index + 1]) return;
            if (model.Traffic.KeepsWaits) model.Traffic.WaitedFor(before.Ids[index], before.Ids[index + 1], now - AskedAt);
            AskedAt = now;
        }
        internal string LegTo { get => leg.To; set => leg.To = value; }

        // its odometer when the move began (the distance of the leg is what it drives from there)
        private readonly double startOdo;
        private double startHeadingX = double.NaN, startHeadingZ = double.NaN;   // before its first turn (NaN: its team keeps none)
        internal int Index => index;

        /// <summary>The full track or node whose queue it is in (null: not queued).</summary>
        internal TrafficControl.Spot WaitingOn;
        /// <summary>Held back by its team's avoidance: there is room, but entering now could end in a deadlock.</summary>
        internal bool Refused;
        /// <summary>Held back at this node at some point of this wait (it has waited longer than those queued since).</summary>
        internal bool WasHeldBack;
        // while held back: the change count it last asked at, when it asks again at the latest, the vehicles of the knot
        // that stopped it and whether one of them is at work (it will move by itself)
        internal long SeenVersion, RetryAt;
        internal int Backoff;
        internal bool ClosesCycle;
        // counts its waits (a look at its patience is for one wait)
        internal int WaitSerial;
        // the looks at the wait under way that are to come: they go with it (left behind, they would keep a run that ends when
        // nothing is left going)
        private List<EventHandle> looks;
        internal void LookLater(EventHandle look) => (looks ?? (looks = new List<EventHandle>(1))).Add(look);
        internal void LookNoMore()
        {
            if (looks == null || looks.Count == 0) return;
            foreach (var l in looks) l.Cancel();   // (one that is over already stays as it is)
            looks.Clear();
        }
        internal readonly List<TrafficAgent> Knot = new List<TrafficAgent>();
        /// <summary>The closed level crossing it waits for (null: none).</summary>
        internal LevelCrossing AtCrossing;
        /// <summary>The node of its route its step reaches (the next one, or past a crossing), and the last one it holds
        /// already (a step across a crossing: it drives there without asking again; -1: none).</summary>
        internal int StepTo, ReservedTo = -1;
        /// <summary>The node of its route its agent's odometer is read at.</summary>
        internal int OdoIndex;
        // it waits now (since Next), and whether in the crossing state
        private bool inWait;
        private int waitKind;
        // the moments its body clears nodes behind it during the track it travels
        private List<WorkHandle> releases;
        /// <summary>The node of its route its move ends at.</summary>
        internal int EndIndex => endIndex >= 0 ? Math.Min(endIndex, Path.Ids.Count - 1) : Path.Ids.Count - 1;
        internal bool IsWaiting => WaitingOn != null || Refused || AtCrossing != null;

        /// <summary>The node is one it holds ahead of where it is (a step across a crossing).</summary>
        internal bool HoldsAhead(TrafficControl.NodeSpot node)
        {
            for (int k = index + 1; k <= ReservedTo && k < Path.Nodes.Length; k++) if (Path.Nodes[k] == node) return true;
            return false;
        }

        // still waiting, now for a closed crossing or for room (or the other way round): the state follows
        internal void Rewait()
        {
            if (!inWait || cancelled) return;
            int kind = WaitKind;
            if (kind == waitKind) return;
            waitKind = kind;
            executor.TrafficWaiting(true, kind == 1, kind == 2);
        }

        // what it waits for: room (0), a closed crossing (1), room in a traffic zone (2)
        private int WaitKind => AtCrossing != null ? 1 : WaitingOn is TrafficControl.ZoneSpot ? 2 : 0;
        /// <summary>Standing on node <see cref="Index"/> of its route (waiting, or arrived and about to ask for its next
        /// track); false while it turns towards or travels the track to the next node.</summary>
        internal bool AtNode { get; private set; } = true;
        internal bool Avoids => model.Deadlocks == TrafficDeadlocks.Avoid;

        /// <summary>The track it travels or asks for, and the node at its end (null: not reserved).</summary>
        internal TrafficControl.Segment Segment => Path.Segments[index];
        internal TrafficControl.NodeSpot NextNode => Path.Nodes[index + 1];

        /// <summary>True when its move ends at node <paramref name="i"/> of its route.</summary>
        internal bool EndsAt(int i) => i >= Path.Ids.Count - 1 || (endIndex >= 0 && i >= endIndex);

        internal TrafficMover(TrafficNetworkTravel model, TaskExecutor executor, TravelLeg leg)
        {
            this.model = model; this.executor = executor; this.leg = leg;
            Path = model.Traffic.PathOf(leg.Route, model.Network, Loaded);
            Agent = model.Traffic.AgentOf(executor);
            Agent.Mover = this;
            Agent.Free = false;
            if (Path != null && Path.Nodes.Length > 0) model.Traffic.Stand(Agent, Path.Nodes[0]);   // where its move starts
            startOdo = Agent.Odo;
        }

        internal bool Moves(TaskExecutor ex, TravelLeg l) => !cancelled && executor == ex && leg == l;

        /// <summary>Where it ends when it is cut short on its way: the next node; past a crossing it is on or enters, the end of that step.</summary>
        internal int StopsAt => Math.Min(Math.Max(index + 1, ReservedTo), Path.Ids.Count - 1);

        /// <summary>When it would be there.</summary>
        internal double StopsWhen()
        {
            double at = leg.SegmentEndTime, speed = model.Network.SpeedOf(executor);
            for (int i = index + 1; i < StopsAt; i++) at += Path.Lengths[i] / (Path.Limits[i] > 0 && Path.Limits[i] < speed ? Path.Limits[i] : speed) + TurnAt(i);
            return at;
        }

        private double TurnAt(int i)
        {
            if (!(model.TurnTime > 0)) return 0;
            Path.NeedHeadings(model.Network.Network);
            double degrees = Path.TurnDegrees[i];
            return model.TurnTime * (model.Bidirectional && degrees > 90 ? 180 - degrees : degrees) / 90.0;
        }

        // The move ends at the next node (StopsAt), or at the node where it waits now (true).
        internal bool EndAtNextNode()
        {
            if (Path == null) return false;
            WayDone(false);
            if (IsWaiting)
            {
                CountWait();
                if (model.Traffic.KeepsWaits) model.Traffic.WaitedFor(Path.Ids[index], Path.Ids[index + 1], executor.GetSimClock().GetSimulationTime() - AskedAt);
                model.Traffic.StopWaiting(this);
                LookNoMore();
                model.Traffic.CloseZoneWait(this);   // (its move ends where it waited)
                Agent.Mover = null;
                model.Traffic.Leave(holding, Agent);
                holding = null;
                model.Traffic.Unregister(this);
                cancelled = true;
                leg.To = Path.Ids[index];
                model.Traffic.Changed();
                return true;
            }
            endIndex = StopsAt;
            leg.To = Path.Ids[endIndex];
            if (ReservedTo > endIndex) ReleaseAhead(endIndex);
            model.Traffic.Touch(Agent);
            model.Traffic.Changed();   // its next step is no longer its route's
            return false;
        }

        // The move began in this instant: it has not left the node it stood on, and gives up the first track and the node at its end.
        // False when it waits, is across a crossing's step or on from the first node already, or another took its place there.
        internal bool TakeBack()
        {
            if (cancelled || Path == null || index != 0 || AtNode || IsWaiting || ReservedTo > 1) return false;
            var from = Path.Nodes[0];
            bool left = Agent.Node != from || OdoIndex > 0;
            if (left && !model.Traffic.HoldAgain(Agent, from)) return false;
            WayDone(false);
            Cancel();
            Segment.Traversals--;
            if (left)
            {
                Agent.Odo = startOdo;
                OdoIndex = 0;
                if (Agent.Tail.Count > 0 && Agent.Tail[Agent.Tail.Count - 1].Node == from) Agent.Tail.RemoveAt(Agent.Tail.Count - 1);
            }
            if (model.TurnTime > 0) { Agent.HeadingX = startHeadingX; Agent.HeadingZ = startHeadingZ; }
            Agent.Mover = null;
            model.Traffic.Unregister(this);
            model.Traffic.GiveBack(Agent, NextNode);
            model.Traffic.Leave(holding, Agent);
            holding = null;
            leg.To = Path.Ids[0];
            model.Traffic.Changed();
            return true;
        }

        // It gives up what it reserved beyond node `end` of its route (its move ends there now).
        private void ReleaseAhead(int end)
        {
            int to = ReservedTo;
            ReservedTo = end;
            for (int k = end; k < to && k < Path.Segments.Length; k++)
            {
                if (k > index) model.Traffic.Leave(Path.Segments[k], Agent);
                var n = Path.Nodes[k + 1];
                if (n != null && n != Agent.Node && !HoldsAhead(n) && !Agent.Tail.Exists(t => t.Node == n)) model.Traffic.Leave(n, Agent);
            }
        }

        internal void Next()
        {
            if (cancelled) return;
            if (Path == null || EndsAt(index))
            {
                WayDone(false);
                Agent.Mover = null;
                model.Traffic.Leave(holding, Agent);
                holding = null;
                model.Traffic.Unregister(this);
                model.Traffic.WarnOnCrossing(Agent, Path.Ids[Path.Ids.Count - 1]);
                model.Traffic.Changed();   // it stands now: its next step is no longer its route's
                executor.Arrive();
                return;
            }
            AskedAt = executor.GetSimClock().GetSimulationTime();
            if (model.Traffic.Acquire(this)) { Go(); return; }
            waitSince = WaitBegan = executor.GetSimClock().GetSimulationTime();
            inWait = true;
            waitKind = WaitKind;
            executor.TrafficWaiting(true, waitKind == 1, waitKind == 2);
            model.Traffic.Changed();   // one vehicle less on the move: those held back because it moved ask again
        }

        internal void Entered()
        {
            if (cancelled) return;
            model.Traffic.CloseZoneWait(this);
            CountWait();
            executor.TrafficWaiting(false);
            inWait = false;
            WasHeldBack = false;
            WaitSerial++;
            LookNoMore();
            Backoff = 0;
            Go();
        }

        // its wait is over: it goes on, or its move ends there
        private void CountWait()
        {
            if (!inWait) return;
            double waited = executor.GetSimClock().GetSimulationTime() - waitSince;
            if (!(waited > 0)) return;
            model.Traffic.TotalWait += waited; model.Traffic.Waits++;
            model.Traffic.Waited(waited);
            Segment.WaitTotal += waited; Segment.Waits++;
        }

        private void Go()
        {
            var segment = Segment;
            AtNode = false;
            Agent.Still = false;
            if (holding != null && holding != segment) model.Traffic.Leave(holding, Agent);
            holding = segment;
            segment.Traversals++;
            double speed = model.Network.SpeedOf(executor), limit = Path.Limits[index];
            double d = Path.Lengths[index] / (limit > 0 && limit < speed ? limit : speed);
            double turn = TurnTime();
            double now = executor.GetSimClock().GetSimulationTime();
            if (model.Traffic.KeepsWaits) model.Traffic.WaitedFor(Path.Ids[index], Path.Ids[index + 1], now - AskedAt);
            leg.SegmentIndex = index;
            leg.SegmentTurnTime = turn;
            leg.SegmentStartTime = now + turn;
            leg.SegmentEndTime = now + turn + d;
            if (turn > 0) { work = executor.ScheduleWork(new Turned(this, d), turn); return; }   // on its node until it has turned
            DriveOff(d);
        }

        // The time to turn from its heading to the track's (the first track of a move: from where its last move left it);
        // its heading is then the track's. Only a team that takes time to turn keeps headings.
        private double TurnTime()
        {
            if (!(model.TurnTime > 0)) return 0;
            Path.NeedHeadings(model.Network.Network);
            if (index == 0) { startHeadingX = Agent.HeadingX; startHeadingZ = Agent.HeadingZ; }
            double degrees = index > 0 ? Path.TurnDegrees[index]
                           : TrafficControl.Degrees(Agent.HeadingX, Agent.HeadingZ, Path.DirX[0], Path.DirZ[0]);
            if (!double.IsNaN(Path.DirX[index])) { Agent.HeadingX = Path.DirX[index]; Agent.HeadingZ = Path.DirZ[index]; }
            // either end leads: the vehicle's axis turns by the smaller angle (its heading, kept as the track's, is only an axis)
            if (model.Bidirectional && degrees > 90) degrees = 180 - degrees;
            return model.TurnTime * degrees / 90.0;
        }

        // It leaves its node (the next one is its own already) and travels the track.
        private void DriveOff(double duration)
        {
            var from = Agent.Node;
            Agent.Node = NextNode;
            work = executor.ScheduleWork(new Step(this), duration);
            double fromOdo = Agent.Odo, length = Path.Lengths[index];
            Agent.Odo = fromOdo + length;
            OdoIndex = index + 1;
            if (Agent.Reach > 0)
            {
                // its body keeps the node it leaves until its tail and gap clear it; each node behind it is given up then
                if (from != null && from != Agent.Node) model.Traffic.Behind(Agent, from, fromOdo + Agent.Reach);
                ScheduleReleases(fromOdo, length, duration);
                return;
            }
            // after its own arrival is on the calendar: a follower let onto the node arrives behind it, not before
            if (from != null && from != Agent.Node) model.Traffic.Leave(from, Agent);
        }

        // The nodes its tail clears while it travels the track: at once those already clear, the others when the track's
        // travelled length reaches them (paused with its work).
        private void ScheduleReleases(double fromOdo, double length, double duration)
        {
            releases?.Clear();
            bool moving = length > 0 && duration > 0;
            bool now = false;
            double last = double.NaN;
            foreach (var e in Agent.Tail)
            {
                if (e.ClearAt <= fromOdo + TrafficControl.Eps || !moving) { now = true; continue; }
                if (e.ClearAt >= Agent.Odo - TrafficControl.Eps || e.ClearAt == last) continue;   // (on its arrival)
                last = e.ClearAt;
                (releases ?? (releases = new List<WorkHandle>())).Add(
                    executor.ScheduleWork(new Release(this, e.ClearAt), duration * (e.ClearAt - fromOdo) / length));
            }
            if (now) model.Traffic.ReleaseTail(Agent, moving ? fromOdo + TrafficControl.Eps : Agent.Odo - TrafficControl.Eps);
        }

        internal void Cancel()
        {
            cancelled = true;
            work?.Cancel();
            if (releases != null) foreach (var r in releases) r.Cancel();
        }

        private sealed class Release : IEvent
        {
            private readonly TrafficMover m; private readonly double at;
            public Release(TrafficMover m, double at) { this.m = m; this.at = at; }
            public void Execute() { if (!m.cancelled) m.model.Traffic.ReleaseTail(m.Agent, at + TrafficControl.Eps); }
        }

        // the warm-up: a wait under way is measured from now
        /// <summary>When it started to wait (meaningful while <see cref="IsWaiting"/>).</summary>
        internal double WaitSince => waitSince;
        /// <summary>The same, whatever the warm-up.</summary>
        internal double WaitBegan { get; private set; }

        internal void RestartWait() { if (IsWaiting) waitSince = executor.GetSimClock().GetSimulationTime(); }

        private sealed class Turned : IEvent
        {
            private readonly TrafficMover m; private readonly double duration;
            public Turned(TrafficMover m, double duration) { this.m = m; this.duration = duration; }
            public void Execute() { m.work = null; m.DriveOff(duration); }
        }

        private sealed class Step : IEvent
        {
            private readonly TrafficMover m;
            public Step(TrafficMover m) { this.m = m; }
            public void Execute()
            {
                m.work = null;
                m.index++;
                m.AtNode = true;
                // on a reserved node it stands on the node, off the track it came by
                if (m.Path.Nodes[m.index] != null)
                {
                    var came = m.holding;
                    m.holding = null;
                    m.model.Traffic.Leave(came, m.Agent);
                }
                // its body has cleared what lies its reach behind it
                if (m.Agent.Reach > 0) m.model.Traffic.ReleaseTail(m.Agent, m.Agent.Odo + TrafficControl.Eps);
                m.Next();
            }
        }
    }
}
