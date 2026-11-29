using System;
using System.Collections.Generic;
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
        // The moves in progress (a finished one leaves).
        private readonly HashSet<TrafficMover> movers = new HashSet<TrafficMover>();
        // vehicles held back by the look-ahead (Avoid), in arrival order: tried again whenever something moves
        private readonly List<TrafficMover> refused = new List<TrafficMover>();
        private Dictionary<(string, string), int> trackCapacity;
        // a node → the neighbours a vehicle can drive to from it, and those it can come from
        private Dictionary<string, List<string>> waysOut, waysIn;
        private bool retrying, retryAgain;
        private SimClock clock;
        private double statsFrom;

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

        /// <summary>True when some node is reserved (see <see cref="NodeCapacity"/>).</summary>
        public bool ReservesNodes { get; }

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
            // the ways out of it: the track and the node at its end (null until asked for; a node not reserved is null)
            public (Segment seg, NodeSpot node)[] Outs;
            // a dead end: one neighbour, the way in and the way out (known with Outs)
            public bool DeadEnd;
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
        private NodeSpot NodeOf(string id)
        {
            if (!ReservesNodes || id == null) return null;
            if (nodes.TryGetValue(id, out var n)) return n;
            var node = network?.GetNode(id);
            int capacity = node != null && node.Capacity > 0 ? node.Capacity : NodeCapacity;
            n = capacity > 0 ? new NodeSpot { Id = id, Capacity = capacity } : null;
            nodes[id] = n;
            return n;
        }

        private static readonly (Segment, NodeSpot)[] NoWays = new (Segment, NodeSpot)[0];

        // The ways out of a node (over the vehicles' tracks), resolved on first use.
        private (Segment seg, NodeSpot node)[] OutsOf(NodeSpot n)
        {
            if (n.Outs != null) return n.Outs;
            if (network == null) return n.Outs = NoWays;
            if (waysOut == null)
            {
                waysOut = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                waysIn = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                void Way(string from, string to)
                {
                    if (!waysOut.TryGetValue(from, out var list)) waysOut[from] = list = new List<string>();
                    if (!list.Contains(to)) list.Add(to);
                    if (!waysIn.TryGetValue(to, out list)) waysIn[to] = list = new List<string>();
                    if (!list.Contains(from)) list.Add(from);
                }
                foreach (var t in network.Tracks)
                {
                    if (t.Type != TrackType.TravelPath) continue;
                    Way(t.FromId, t.ToId);
                    if (t.Bidirectional) Way(t.ToId, t.FromId);
                }
            }
            if (!waysOut.TryGetValue(n.Id, out var to)) return n.Outs = NoWays;
            var outs = new (Segment, NodeSpot)[to.Count];
            for (int i = 0; i < outs.Length; i++) outs[i] = (SegmentOf(n.Id, to[i]), NodeOf(to[i]));
            n.DeadEnd = to.Count == 1 && (!waysIn.TryGetValue(n.Id, out var from) || from.TrueForAll(f => f == to[0]));
            return n.Outs = outs;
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
            public double[] DirX, DirZ;    // a track's heading on the floor (NaN: straight up or down); null until asked for
            public double[] TurnDegrees;   // [i]: at Ids[i], between the tracks before and after it (0 at the first node)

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
            paths[route] = p = Build(ids, travel);
            return p;
        }

        internal TrafficPath PathOf(IReadOnlyList<string> ids, NetworkTravel travel)
        {
            if (ids == null) return null;
            if (pathsByIds.TryGetValue(ids, out var p)) return p;
            return Build(ids, travel);
        }

        private TrafficPath Build(IReadOnlyList<string> ids, NetworkTravel travel)
        {
            int n = ids.Count, tracks = Math.Max(0, n - 1);
            var p = new TrafficPath { Ids = ids, Segments = new Segment[tracks], Nodes = new NodeSpot[n], Lengths = new double[tracks] };
            for (int i = 0; i < n; i++) p.Nodes[i] = NodeOf(ids[i]);
            for (int i = 0; i < tracks; i++)
            {
                p.Segments[i] = SegmentOf(ids[i], ids[i + 1]);
                // on the track types the route was planned on (any type: a shorter conveyor / crane track between the same
                // two nodes gave a shorter segment than the planned leg)
                p.Lengths[i] = travel.Distance(ids[i], ids[i + 1]);
            }
            pathsByIds[ids] = p;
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
            agents[executor] = a = new TrafficAgent(executor) { Free = executor.CurrentTask == null, Still = executor.CurrentTask == null };
            fleet.Add(a);
            if (clock == null) clock = executor.GetSimClock();
            // an idle vehicle on a node lets the others by, and its way out is no longer a known next step
            if (ReservesNodes) { executor.BecameAvailable += OnAvailable; executor.StateChanged += OnState; executor.TaskStarted += OnTask; }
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
            if (node != null && !node.Holders.Contains(a)) node.Holders.Add(a);
            if (old != null) Leave(old, a);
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
            var a = m.Agent;
            Segment seg = m.Segment;
            NodeSpot node = m.NextNode;
            bool segRoom = HasRoom(seg, a), nodeRoom = HasRoom(node, a);
            // (a vehicle with a task again that has not moved since it stood idle is still driven past by an avoiding one:
            // its entry was made when the node was free to it)
            bool past = segRoom && !nodeRoom && (OnlyIdle(node) || (m.Avoids && OnlyStill(node)));
            if (segRoom && (nodeRoom || past))
            {
                if (m.Avoids && !releasing && !SafeEntry(m))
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

        // m stops waiting (its move ends at the node where it waits).
        internal void StopWaiting(TrafficMover m)
        {
            m.WaitingOn?.Waiting.Remove(m);
            m.WaitingOn = null;
            if (m.Refused) { refused.Remove(m); m.Refused = false; }
        }

        internal void Leave(Spot spot, TrafficAgent a)
        {
            if (spot == null) return;
            Account(spot);
            spot.Holders.Remove(a);
            Touch(a);
            Offer(spot);
            while (spot.Waiting.Count > 0 && spot.Holders.Count < spot.Capacity)
            {
                var next = spot.Waiting[0];
                spot.Waiting.RemoveAt(0);
                next.WaitingOn = null;
                if (Acquire(next)) next.Entered();   // else it waits for the other of its track and node, or is held back
            }
            if (spot is NodeSpot node) PassIdle(node);   // still full, but of idle vehicles only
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
            clock.ScheduleEvent(new PatienceCheck(this, m, look), Patience * (1 << look) * 1.000001);
        }

        // m still waits: when it waits for vehicles none of which will move by itself — a standing one whose step has no
        // end counts once it has stood for the patience — it goes in: held back, uncertified (Unstick); queued for a
        // track / node on which only such vehicles stand, by force. Both are counted.
        private void PatienceOver(TrafficMover m, int look)
        {
            if (retrying) { WatchPatience(m, look); return; }
            if (m.Refused) Unstick();
            else if (m.WaitingOn != null && OnlyStanding(m.WaitingOn) && Stuck(m))
            {
                m.WaitingOn.Waiting.Remove(m);
                m.WaitingOn = null;
                DeadlocksResolved++;
                Hold(m.Segment, m.Agent); Hold(m.NextNode, m.Agent);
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
                if (IsFullFor(m.Segment, m.Agent)) Push(m.Segment, m.Agent);
                if (IsFullFor(m.NextNode, m.Agent)) Push(m.NextNode, m.Agent);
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
                if (!IsFullFor(w.Segment, a) && !IsFullFor(w.NextNode, a)) { stuck = false; continue; }
                if (IsFullFor(w.Segment, a)) Push(w.Segment, m.Agent);
                if (IsFullFor(w.NextNode, a)) Push(w.NextNode, m.Agent);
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
                if (IsFullFor(w.Segment, h)) Push(w.Segment, null);
                if (IsFullFor(w.NextNode, h)) Push(w.NextNode, null);
            }
            seen.Clear();
            stack.Clear();
            return found;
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

        // The state to play forward: every vehicle on the node it stands on or drives to (m: on the node it asks for), the
        // moving ones with the rest of their route.
        private void Set(TrafficMover m)
        {
            playStamp++;
            playing.Clear();
            foreach (var a in fleet)
            {
                var w = a.Mover;
                a.PlayPath = null;
                a.PlayHead = null;
                a.PlayNode = a.Node;
                a.PlayIdle = w == null && a.IsIdle;
                if (a.PlayIdle) a.Still = true;   // entries are certified on its standing idle: it is driven past until it moves
                else if (w != null && w != m && a.Still && w.IsWaiting) a.PlayIdle = true;   // (with a task again, not moved yet)
                if (w != null && w.Path != null && w.Path.Nodes.Length > 0)
                {
                    int end = w.EndIndex;
                    int at = Math.Min(end, w.AtNode && w != m ? w.Index : w.Index + 1);
                    a.PlayPath = w.Path;
                    a.PlayAt = at;
                    a.PlayEnd = end;
                    a.PlayNode = w.Path.Nodes[at];
                }
                if (a.PlayNode == null && a.PlayPath == null) continue;   // on no reserved node, going nowhere
                Put(a.PlayNode, a);
                playing.Add(a);
            }
        }

        private void Put(NodeSpot node, TrafficAgent a)
        {
            if (node == null) return;
            if (node.PlayStamp != playStamp) { node.PlayStamp = playStamp; node.PlayCount = 0; node.Playing.Clear(); }
            node.Playing.Add(a);
            if (!a.PlayIdle) node.PlayCount++;
        }

        private void Take(NodeSpot node, TrafficAgent a)
        {
            if (node == null || node.PlayStamp != playStamp) return;
            if (node.Playing.Remove(a) && !a.PlayIdle) node.PlayCount--;
        }

        // a vehicle can drive onto the node (idle ones on it are driven past)
        private bool Room(NodeSpot node) => node == null || node.PlayStamp != playStamp || node.PlayCount < node.Capacity;

        // as many vehicles stand on it as it holds (an idle one counts)
        private bool Taken(NodeSpot node) => node != null && node.PlayStamp == playStamp && node.Playing.Count >= node.Capacity;

        // a step tried in the play is taken back (one that stood still stands still again)
        private void Back(TrafficAgent a, bool still)
        {
            Step(a, a.PlayAt - 1);
            if (!still) return;
            Take(a.PlayNode, a);
            a.PlayIdle = true;
            Put(a.PlayNode, a);
        }

        private void Step(TrafficAgent a, int to)
        {
            Take(a.PlayNode, a);
            a.PlayIdle = false;   // (one that stood still takes its place once it moves)
            a.PlayAt = to;
            a.PlayNode = a.PlayPath.Nodes[to];
            Put(a.PlayNode, a);
        }

        // Plays the state forward — each moving vehicle, in the fleet's order and again while any moved, as far along its
        // route as there is room and the step closes no cycle — and looks for a knot in the wait graph of the state it
        // ends in: true when there is none.
        private bool ComesToRest(bool careful, int order)
        {
            int count = playing.Count;
            bool recorded = knotRecorded;
            knotRecorded = false;
            bool moved;
            do
            {
                moved = false;
                for (int i = 0; i < count; i++)
                {
                    var a = playing[order == 0 ? i : count - 1 - i];
                    while (a.PlayMoves && Room(a.PlayPath.Nodes[a.PlayAt + 1]))
                    {
                        bool still = a.PlayIdle;
                        Step(a, a.PlayAt + 1);
                        a.PlayHead = null;
                        if (Knots(a)) { Back(a, still); break; }
                        if (careful && !Drains(a)) { Back(a, still); a.PlayHead = drainHead; break; }
                        moved = true;
                    }
                }
            }
            while (moved);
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

        // Can the queue u stands in move on? Its head — the first vehicle ahead with room in front — is tried one node on,
        // and again while that leaves it behind another queue (a bounded number of times): false when such a step closes
        // a cycle, i.e. u would wait behind a vehicle that cannot take the room in front of it (two rings sharing the
        // free node, each full of vehicles bound for the other).
        private bool Drains(TrafficAgent u)
        {
            tried.Clear();
            bool drains = true, behindStander = false;
            var a = u;
            for (int n = 0; n < 8; n++)
            {
                int guard = playing.Count;
                while (a != null && a.PlayMoves && !Room(a.PlayPath.Nodes[a.PlayAt + 1]) && guard-- > 0)
                {
                    TrafficAgent ahead = null;
                    foreach (var g in a.PlayPath.Nodes[a.PlayAt + 1].Playing) if (g != a && !g.PlayIdle) { ahead = g; break; }
                    a = ahead;
                }
                if (a == null || guard < 0 || !a.PlayMoves) break;
                Step(a, a.PlayAt + 1);
                tried.Add(a);
                if (Knots(a)) { drains = false; behindStander = knotHasStander; drainHead = a.PlayMoves ? a.PlayPath.Nodes[a.PlayAt + 1] : null; break; }
                if (!a.PlayMoves || Room(a.PlayPath.Nodes[a.PlayAt + 1])) break;
            }
            for (int i = tried.Count - 1; i >= 0; i--) Step(tried[i], tried[i].PlayAt - 1);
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
            NodeSpot one = null;
            NodeSpot[] many = Needs(a, atRest, ref one);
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

        // What a needs next in the played state: the next node of its route when that is taken — or, in the state come to
        // rest (atRest), when it could enter it and did not, what it needs after; standing, the nodes it may leave by.
        private NodeSpot[] Needs(TrafficAgent a, bool atRest, ref NodeSpot one)
        {
            if (a.PlayIdle && !a.PlayMoves) return NoNodes;   // it needs nothing, and may stay for good
            if (!a.PlayMoves) return MayNeed(a.PlayNode);
            var next = a.PlayPath.Nodes[a.PlayAt + 1];
            if (!atRest || !Room(next)) { one = next; return null; }
            if (a.PlayAt + 1 >= a.PlayEnd) return MayNeed(next);
            one = a.PlayPath.Nodes[a.PlayAt + 2];
            return null;
        }

        // A cycle in the wait graph of the state come to rest, through a or the vehicles it waits for.
        private bool Knotted(TrafficAgent a, TrafficAgent from)
        {
            a.Grey = graphStamp;
            trail.Add(a);
            if (a.PlayHead != null && a.PlayMoves && Room(a.PlayPath.Nodes[a.PlayAt + 1]))
            {
                // kept out of a queue: it waits for whoever stands in the way of the queue's head once that has moved on
                if (a.PlayHead.PlayStamp == playStamp)
                    foreach (var g in a.PlayHead.Playing)
                        if (g != a && Reaches(g, a)) return true;
            }
            else
            {
                NodeSpot one = null;
                NodeSpot[] many = Needs(a, true, ref one);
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
            a.Black = graphStamp;
            trail.RemoveAt(trail.Count - 1);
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
        /// that stood on one of them goes next is not covered by the avoidance (it may meet another head-on).</summary>
        public List<string> NodesOutsideAvoidance()
        {
            var list = new List<string>();
            if (network == null || !ReservesNodes) return list;
            foreach (var node in network.Nodes)
            {
                var n = NodeOf(node.Id);
                if (n == null) continue;
                var outs = OutsOf(n);
                if (outs.Length > 1 && MayNeed(n).Length < outs.Length) list.Add(n.Id);
            }
            return list;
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
                sb.Append(a.Executor.Name).Append(" at ").Append(a.Node?.Id).Append(w.Refused ? " held back from " : " queues for ").Append(w.NextNode?.Id ?? w.Path.Ids[w.Index + 1]);
                sb.Append(" (route");
                for (int i = w.Index + 2; i <= w.EndIndex && i < w.Index + 6; i++) sb.Append(' ').Append(w.Path.Ids[i]);
                sb.Append(w.EndIndex > w.Index + 5 ? " … " + w.Path.Ids[w.EndIndex] + ")" : ")");
                if (w.Refused)
                {
                    sb.Append(w.ClosesCycle ? " closes a cycle with" : " no schedule rests; knot");
                    foreach (var k in w.Knot) sb.Append(' ').Append(k.Executor.Name);
                }
                else foreach (var h in w.WaitingOn.Holders) sb.Append(" <- ").Append(h.Executor.Name);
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
            foreach (var a in agents.Keys) { a.BecameAvailable -= OnAvailable; a.StateChanged -= OnState; a.TaskStarted -= OnTask; }
            agents.Clear();
            segments.Clear();
            nodes.Clear();
            paths.Clear();
            pathsByIds.Clear();
            trackCapacity = null;
            waysOut = waysIn = null;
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
            Waits = 0; TotalWait = 0; DeadlocksResolved = 0; IdlePasses = 0; UncertifiedEntries = 0;
            longestWait = 0;
            statsFrom = Now;
            foreach (var s in segments.Values)
            {
                s.Traversals = s.Waits = 0;
                s.WaitTotal = s.Area = 0;
                s.Last = statsFrom;
            }
            foreach (var m in movers) m.RestartWait();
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

        public bool PlayMoves => PlayPath != null && PlayAt < PlayEnd;
    }

    /// <summary>
    /// <see cref="NetworkTravel"/> under <see cref="TrafficControl"/>: the vehicle travels the route segment by
    /// segment at the network speed (<see cref="NetworkTravel.SpeedLoaded"/> while it carries something), turning on
    /// the spot where its heading changes (<see cref="TurnTime"/>) and waiting at a node (state
    /// <see cref="ResourceStates.TRAFFIC_WAIT"/>) while the next track or node is full. The leg exposes the current
    /// segment and its times for views. Stops pause a segment's travel.
    /// </summary>
    public sealed class TrafficNetworkTravel : ITravelModel, IDrivenTravel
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

        public double Distance(string from, string to) => Network.Distance(from, to);

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            var route = Network.RouteOf(executor, from, to);
            return new TravelPlan { Route = Traffic.PathOf(route, Network).Ids, Distance = route.Distance, Duration = double.NaN };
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
        internal readonly TrafficControl.TrafficPath Path;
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
        internal readonly List<TrafficAgent> Knot = new List<TrafficAgent>();
        /// <summary>The node of its route its move ends at.</summary>
        internal int EndIndex => endIndex >= 0 ? Math.Min(endIndex, Path.Ids.Count - 1) : Path.Ids.Count - 1;
        internal bool IsWaiting => WaitingOn != null || Refused;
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
            Path = model.Traffic.PathOf(leg.Route, model.Network);
            Agent = model.Traffic.AgentOf(executor);
            Agent.Mover = this;
            Agent.Free = false;
            if (Path != null && Path.Nodes.Length > 0) model.Traffic.Stand(Agent, Path.Nodes[0]);   // where its move starts
        }

        internal bool Moves(TaskExecutor ex, TravelLeg l) => !cancelled && executor == ex && leg == l;

        // The move ends at the next node: the end of the segment it travels, or the node where it waits now (true).
        internal bool EndAtNextNode()
        {
            if (Path == null) return false;
            if (IsWaiting)
            {
                model.Traffic.StopWaiting(this);
                Agent.Mover = null;
                model.Traffic.Leave(holding, Agent);
                holding = null;
                model.Traffic.Unregister(this);
                cancelled = true;
                leg.To = Path.Ids[index];
                model.Traffic.Changed();
                return true;
            }
            endIndex = Math.Min(index + 1, Path.Ids.Count - 1);
            leg.To = Path.Ids[endIndex];
            model.Traffic.Touch(Agent);
            model.Traffic.Changed();   // its next step is no longer its route's
            return false;
        }

        internal void Next()
        {
            if (cancelled) return;
            if (Path == null || EndsAt(index))
            {
                Agent.Mover = null;
                model.Traffic.Leave(holding, Agent);
                holding = null;
                model.Traffic.Unregister(this);
                model.Traffic.Changed();   // it stands now: its next step is no longer its route's
                executor.Arrive();
                return;
            }
            if (model.Traffic.Acquire(this)) { Go(); return; }
            waitSince = executor.GetSimClock().GetSimulationTime();
            executor.TrafficWaiting(true);
            model.Traffic.Changed();   // one vehicle less on the move: those held back because it moved ask again
        }

        internal void Entered()
        {
            if (cancelled) return;
            double waited = executor.GetSimClock().GetSimulationTime() - waitSince;
            if (waited > 0)
            {
                model.Traffic.TotalWait += waited; model.Traffic.Waits++;
                model.Traffic.Waited(waited);
                Segment.WaitTotal += waited; Segment.Waits++;
            }
            executor.TrafficWaiting(false);
            WasHeldBack = false;
            WaitSerial++;
            Backoff = 0;
            Go();
        }

        private void Go()
        {
            var segment = Segment;
            AtNode = false;
            Agent.Still = false;
            if (holding != null && holding != segment) model.Traffic.Leave(holding, Agent);
            holding = segment;
            segment.Traversals++;
            double d = Path.Lengths[index] / model.Network.SpeedOf(executor);
            double turn = TurnTime();
            double now = executor.GetSimClock().GetSimulationTime();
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
            double degrees = index > 0 ? Path.TurnDegrees[index]
                           : TrafficControl.Degrees(Agent.HeadingX, Agent.HeadingZ, Path.DirX[0], Path.DirZ[0]);
            if (!double.IsNaN(Path.DirX[index])) { Agent.HeadingX = Path.DirX[index]; Agent.HeadingZ = Path.DirZ[index]; }
            return model.TurnTime * degrees / 90.0;
        }

        // It leaves its node (the next one is its own already) and travels the track.
        private void DriveOff(double duration)
        {
            var from = Agent.Node;
            Agent.Node = NextNode;
            work = executor.ScheduleWork(new Step(this), duration);
            // after its own arrival is on the calendar: a follower let onto the node arrives behind it, not before
            if (from != null && from != Agent.Node) model.Traffic.Leave(from, Agent);
        }

        internal void Cancel() { cancelled = true; work?.Cancel(); }

        // the warm-up: a wait under way is measured from now
        /// <summary>When it started to wait (meaningful while <see cref="IsWaiting"/>).</summary>
        internal double WaitSince => waitSince;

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
                m.Next();
            }
        }
    }
}
