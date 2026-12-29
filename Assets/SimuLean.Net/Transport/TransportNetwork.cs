using System;
using System.Collections.Generic;

namespace SimuLean.Transport
{
    /// <summary>
    /// The transport network: nodes + typed tracks, shared by all transport
    /// modes. Provides shortest-path routing (Dijkstra) and total distance
    /// between any two nodes, optionally restricted to a set of track types
    /// (e.g. vehicles route over TravelPath tracks only): the shortest in distance, or the one
    /// that takes a vehicle of a given speed the least time where tracks have a speed limit.
    ///
    /// Deterministic: same network + same query → same path (ties broken by
    /// node-id ordinal). One search per origin and set of track types settles the
    /// whole shortest-path tree from it (a heap ordered by distance, then node-id
    /// ordinal — the order of a scan over the nodes sorted by id), so every route
    /// from that origin is read off the tree; routes are cached per
    /// (from, to, mode, speed). Every cache is invalidated on any topology edit; topology
    /// is expected to be static during a run.
    ///
    /// Engine-side and Unity-free: coordinates/lengths are resolved by the
    /// caller (Unity layer or config) before or while building the network.
    /// </summary>
    public class TransportNetwork
    {
        private readonly Dictionary<string, TransportNode> nodes
            = new Dictionary<string, TransportNode>();

        private readonly List<Track> tracks = new List<Track>();

        // adjacency: nodeId -> outgoing (neighborId, length, track)
        private readonly Dictionary<string, List<Adjacency>> adjacency
            = new Dictionary<string, List<Adjacency>>();

        // routes by (from, to, allowed track types, speed; 0: by distance): a tuple key, no string built per lookup
        private readonly Dictionary<(string, string, string, double), RouteResult> routeCache
            = new Dictionary<(string, string, string, double), RouteResult>();

        // the shortest-path trees by (origin, allowed track types, speed), over node indexes in id-ordinal order
        private readonly Dictionary<(string, string, double), Tree> trees = new Dictionary<(string, string, double), Tree>();
        private string[] ids;                         // node ids, ordinal order: index order = id order
        private Dictionary<string, int> indexOf;
        private Adjacency[][] adjacencyByIndex;
        private int[][] adjacencyTarget;              // the neighbour's index, beside adjacencyByIndex

        private sealed class Tree
        {
            public double[] Dist;                     // the length, or the time at the tree's speed
            public int[] Prev;                        // -1: the origin or unreached
            public Track[] By;                        // the track from Prev
        }

        private struct Adjacency
        {
            public string ToId;
            public double Length;
            public Track Track;
        }

        /// <summary>A resolved route: ordered nodes, the tracks between them and total length in meters.</summary>
        public class RouteResult
        {
            public IReadOnlyList<TransportNode> Nodes { get; }
            /// <summary>The track from each node to the next.</summary>
            public IReadOnlyList<Track> Tracks { get; }
            public double Distance { get; }

            public RouteResult(IReadOnlyList<TransportNode> nodesOnPath, IReadOnlyList<Track> tracks, double distance)
            {
                Nodes = nodesOnPath;
                Tracks = tracks;
                Distance = distance;
            }

            /// <summary>The time a vehicle of <paramref name="speed"/> takes over it, held back by the limits of its tracks.</summary>
            public double TimeAt(double speed)
            {
                if (!Slows(speed)) return Distance / speed;
                double time = 0;
                foreach (var t in Tracks) time += t.TimeAt(speed);
                return time;
            }

            /// <summary>When it passes each node, from the start (null: its speed is the same all the way).</summary>
            public double[] TimesAt(double speed)
            {
                if (!Slows(speed)) return null;
                var times = new double[Nodes.Count];
                for (int i = 1; i < times.Length; i++) times[i] = times[i - 1] + Tracks[i - 1].TimeAt(speed);
                return times;
            }

            private bool Slows(double speed)
            {
                foreach (var t in Tracks) if (t.MaxSpeed > 0 && t.MaxSpeed < speed) return true;
                return false;
            }
        }

        public IReadOnlyList<Track> Tracks => tracks;
        public IEnumerable<TransportNode> Nodes => nodes.Values;
        public int NodeCount => nodes.Count;

        /// <summary>The lowest speed limit of a track (+∞: none has one).</summary>
        public double LowestLimit { get; private set; } = double.PositiveInfinity;

        // the speed the ways are searched for: 0 (by distance) when no limit holds that speed back — the ways of least time are
        // then those of least distance, and a search in time would round, and break ties, otherwise
        private double SearchSpeed(double fastestAt) => fastestAt > LowestLimit ? fastestAt : 0;

        // ── building ─────────────────────────────────────────────────────────

        public TransportNode AddNode(string id, double x, double y, double z)
        {
            var node = new TransportNode(id, x, y, z);
            AddNode(node);
            return node;
        }

        public void AddNode(TransportNode node)
        {
            if (nodes.ContainsKey(node.Id))
                throw new ArgumentException($"Duplicate transport node id '{node.Id}'.");
            nodes[node.Id] = node;
            adjacency[node.Id] = new List<Adjacency>();
            Invalidate();
        }

        public TransportNode GetNode(string id)
        {
            TransportNode n;
            return nodes.TryGetValue(id, out n) ? n : null;
        }

        /// <summary>
        /// Adds a track. <paramref name="length"/> &lt; 0 means "auto": use the
        /// euclidean distance between the two nodes.
        /// </summary>
        public Track AddTrack(string fromId, string toId,
                              double length = -1,
                              bool bidirectional = true,
                              TrackType type = TrackType.TravelPath,
                              TrackProfile profile = null,
                              double maxSpeed = 0)
        {
            TransportNode from = GetNode(fromId);
            TransportNode to = GetNode(toId);
            if (from == null) throw new ArgumentException($"Unknown node '{fromId}'.");
            if (to == null) throw new ArgumentException($"Unknown node '{toId}'.");

            double resolved = length >= 0 ? length : from.DistanceTo(to);
            var track = new Track(fromId, toId, resolved, bidirectional, type, profile, maxSpeed);
            tracks.Add(track);
            if (track.MaxSpeed > 0) LowestLimit = Math.Min(LowestLimit, track.MaxSpeed);

            adjacency[fromId].Add(new Adjacency { ToId = toId, Length = resolved, Track = track });
            if (bidirectional)
                adjacency[toId].Add(new Adjacency { ToId = fromId, Length = resolved, Track = track });

            Invalidate();
            return track;
        }

        // ── routing ──────────────────────────────────────────────────────────

        /// <summary>
        /// Shortest route between two nodes over tracks whose type passes
        /// <paramref name="allowedTypes"/> (null = all types). Returns null if
        /// unreachable. Result is cached. With <paramref name="fastestAt"/> &gt; 0, the one that takes a vehicle of that
        /// speed the least time (the shortest when no limit holds it back).
        /// </summary>
        public RouteResult GetRoute(string fromId, string toId, TrackType[] allowedTypes = null, double fastestAt = 0)
        {
            if (!nodes.ContainsKey(fromId))
                throw new ArgumentException($"Unknown node '{fromId}'.");
            if (!nodes.ContainsKey(toId))
                throw new ArgumentException($"Unknown node '{toId}'.");

            fastestAt = SearchSpeed(fastestAt);
            var cacheKey = (fromId, toId, ModeKeyCached(allowedTypes), fastestAt);
            RouteResult cached;
            if (routeCache.TryGetValue(cacheKey, out cached))
                return cached;

            RouteResult result = Route(fromId, toId, allowedTypes, cacheKey.Item3, fastestAt);
            routeCache[cacheKey] = result;   // negative results cached too
            return result;
        }

        /// <summary>
        /// Total shortest-path distance in meters, or
        /// <see cref="double.PositiveInfinity"/> if unreachable.
        /// </summary>
        public double GetDistance(string fromId, string toId, TrackType[] allowedTypes = null)
        {
            RouteResult r = GetRoute(fromId, toId, allowedTypes);
            return r != null ? r.Distance : double.PositiveInfinity;
        }

        /// <summary>
        /// The track that goes from one node to the next: of several of the allowed types the shortest or, with
        /// <paramref name="fastestAt"/> &gt; 0, the one of least time at that speed (null: none). Its length is not
        /// <see cref="GetDistance"/>: another way between the two may be shorter than their track.
        /// </summary>
        public Track GetTrack(string fromId, string toId, TrackType[] allowedTypes = null, double fastestAt = 0)
        {
            fastestAt = SearchSpeed(fastestAt);
            Track best = null;
            double least = double.PositiveInfinity;
            if (fromId != null && adjacency.TryGetValue(fromId, out var ways))
                foreach (var w in ways)
                {
                    if (w.ToId != toId || !TypeAllowed(w.Track.Type, allowedTypes)) continue;
                    double cost = fastestAt > 0 ? w.Track.TimeAt(fastestAt) : w.Length;
                    if (best == null || cost < least) { best = w.Track; least = cost; }
                }
            return best;
        }

        /// <summary>
        /// The shortest-path distance read off the origin's shortest-path tree (searched once per origin and set of track
        /// types, as for <see cref="GetRoute"/>), without building the route: for callers that ask the distance from one
        /// origin to many nodes. <see cref="double.PositiveInfinity"/> if unreachable.
        /// </summary>
        public double GetTreeDistance(string fromId, string toId, TrackType[] allowedTypes = null)
        {
            if (!nodes.ContainsKey(fromId))
                throw new ArgumentException($"Unknown node '{fromId}'.");
            if (!nodes.ContainsKey(toId))
                throw new ArgumentException($"Unknown node '{toId}'.");
            return TreeOf(fromId, allowedTypes, ModeKeyCached(allowedTypes), 0).Dist[indexOf[toId]];
        }

        /// <summary>The node closest (euclidean) to a coordinate, or null on an empty network.
        /// Deterministic: ties broken by node-id ordinal.</summary>
        public TransportNode GetClosestNode(double x, double y, double z)
        {
            TransportNode best = null;
            double bestDist = double.PositiveInfinity;
            // iterate in deterministic id order (the sorted ids kept for the route searches)
            if (ids == null) BuildIndex();
            foreach (string id in ids)
            {
                TransportNode n = nodes[id];
                double dx = n.X - x, dy = n.Y - y, dz = n.Z - z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = n;
                }
            }
            return best;
        }

        // ── internals ────────────────────────────────────────────────────────

        // the key of the last track-type array asked for (callers pass the same arrays and never change them)
        private TrackType[] lastAllowed;
        private string lastKey;

        private string ModeKeyCached(TrackType[] allowedTypes)
        {
            if (allowedTypes != null && ReferenceEquals(allowedTypes, lastAllowed)) return lastKey;
            string k = ModeKey(allowedTypes);
            lastAllowed = allowedTypes; lastKey = k;
            return k;
        }
        private static string ModeKey(TrackType[] allowedTypes)
        {
            if (allowedTypes == null || allowedTypes.Length == 0)
                return "*";
            var copy = (TrackType[])allowedTypes.Clone();
            Array.Sort(copy);
            return string.Join(",", copy);
        }

        private IEnumerable<string> SortedNodeIds()
        {
            var ids = new List<string>(nodes.Keys);
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        private static bool TypeAllowed(TrackType type, TrackType[] allowedTypes)
        {
            if (allowedTypes == null || allowedTypes.Length == 0)
                return true;
            for (int i = 0; i < allowedTypes.Length; i++)
                if (allowedTypes[i] == type)
                    return true;
            return false;
        }

        private void Invalidate()
        {
            routeCache.Clear();
            trees.Clear();
            ids = null; indexOf = null; adjacencyByIndex = null; adjacencyTarget = null;
        }

        private void BuildIndex()
        {
            ids = new List<string>(SortedNodeIds()).ToArray();
            indexOf = new Dictionary<string, int>(ids.Length);
            for (int i = 0; i < ids.Length; i++) indexOf[ids[i]] = i;
            adjacencyByIndex = new Adjacency[ids.Length][];
            adjacencyTarget = new int[ids.Length][];
            for (int i = 0; i < ids.Length; i++)
            {
                var list = adjacency[ids[i]];
                adjacencyByIndex[i] = list.ToArray();
                adjacencyTarget[i] = new int[list.Count];
                for (int k = 0; k < list.Count; k++) adjacencyTarget[i][k] = indexOf[list[k].ToId];
            }
        }

        private RouteResult Route(string fromId, string toId, TrackType[] allowedTypes, string modeKey, double fastestAt)
        {
            var tree = TreeOf(fromId, allowedTypes, modeKey, fastestAt);
            int to = indexOf[toId], from = indexOf[fromId];
            if (double.IsPositiveInfinity(tree.Dist[to])) return null;   // unreachable
            var path = new List<TransportNode>();
            var along = new List<Track>();
            for (int walk = to; ; walk = tree.Prev[walk])
            {
                path.Add(nodes[ids[walk]]);
                if (walk == from) break;
                along.Add(tree.By[walk]);
            }
            path.Reverse();
            along.Reverse();
            double distance = tree.Dist[to];
            if (fastestAt > 0) { distance = 0; foreach (var t in along) distance += t.Length; }
            return new RouteResult(path, along, distance);
        }

        // the shortest-path tree from an origin, searched at the first ask
        private Tree TreeOf(string fromId, TrackType[] allowedTypes, string modeKey, double fastestAt)
        {
            if (ids == null) BuildIndex();
            if (!trees.TryGetValue((fromId, modeKey, fastestAt), out var tree))
                trees[(fromId, modeKey, fastestAt)] = tree = Search(indexOf[fromId], allowedTypes, fastestAt);
            return tree;
        }

        // Dijkstra from one origin over the whole network. The next node settled is the unsettled one of least distance,
        // ties to the lowest id ordinal (= lowest index): a heap of (distance, index) with stale entries skipped gives the
        // order of a scan over the sorted ids. A neighbour takes a strict improvement, or an equal one from a predecessor of
        // lower id. Settling further nodes never changes a settled node's predecessor, so each route read off the tree is
        // the one a search stopped at its target would find.
        private Tree Search(int from, TrackType[] allowedTypes, double fastestAt)
        {
            int n = ids.Length;
            var dist = new double[n];
            var prev = new int[n];
            var by = new Track[n];
            var settled = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = double.PositiveInfinity; prev[i] = -1; }
            dist[from] = 0;
            var heap = new MinHeap(n);
            heap.Push(0, from);
            while (heap.Count > 0)
            {
                heap.Pop(out double d, out int current);
                if (settled[current] || d > dist[current]) continue;   // stale entry
                settled[current] = true;
                var adj = adjacencyByIndex[current];
                var target = adjacencyTarget[current];
                for (int k = 0; k < adj.Length; k++)
                {
                    int to = target[k];
                    if (settled[to] || !TypeAllowed(adj[k].Track.Type, allowedTypes)) continue;
                    double candidate = d + (fastestAt > 0 ? adj[k].Track.TimeAt(fastestAt) : adj[k].Length);
                    double existing = dist[to];
                    if (candidate < existing)
                    {
                        dist[to] = candidate;
                        prev[to] = current;
                        by[to] = adj[k].Track;
                        heap.Push(candidate, to);
                    }
                    else if (candidate == existing && prev[to] >= 0 && current < prev[to])
                    { prev[to] = current; by[to] = adj[k].Track; }      // the same: the lower predecessor id
                }
            }
            return new Tree { Dist = dist, Prev = prev, By = by };
        }

        // A binary min-heap of (distance, node index), ordered by distance then index.
        private sealed class MinHeap
        {
            private double[] keys;
            private int[] values;
            public int Count { get; private set; }

            public MinHeap(int capacity) { keys = new double[Math.Max(4, capacity)]; values = new int[keys.Length]; }

            private bool Less(int a, int b) => keys[a] < keys[b] || (keys[a] == keys[b] && values[a] < values[b]);

            private void Swap(int a, int b)
            {
                double k = keys[a]; keys[a] = keys[b]; keys[b] = k;
                int v = values[a]; values[a] = values[b]; values[b] = v;
            }

            public void Push(double key, int value)
            {
                if (Count == keys.Length) { Array.Resize(ref keys, Count * 2); Array.Resize(ref values, Count * 2); }
                keys[Count] = key; values[Count] = value;
                for (int i = Count++; i > 0;)
                {
                    int parent = (i - 1) / 2;
                    if (!Less(i, parent)) break;
                    Swap(i, parent); i = parent;
                }
            }

            public void Pop(out double key, out int value)
            {
                key = keys[0]; value = values[0];
                keys[0] = keys[--Count]; values[0] = values[Count];
                for (int i = 0; ;)
                {
                    int l = 2 * i + 1, r = l + 1, least = i;
                    if (l < Count && Less(l, least)) least = l;
                    if (r < Count && Less(r, least)) least = r;
                    if (least == i) break;
                    Swap(i, least); i = least;
                }
            }
        }
    }
}
