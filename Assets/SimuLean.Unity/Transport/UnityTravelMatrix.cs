using System;
using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A distance matrix between locations (transport nodes) for teams with <b>Matrix</b> travel — operators walking,
    /// forklifts on a known layout. Entries can be typed or filled from the nodes'
    /// straight-line distances or from routes on the network; a missing pair uses the reverse one when symmetric.
    /// Exported as a <c>TravelMatrixConfig</c>; later baked from NavMesh.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Transport, "Travel Matrix", Order = 2,
        Description = "Distances between locations for resources that travel by matrix (operators walking, forklifts)")]
    [AddComponentMenu("SimuLean/Travel Matrix")]
    public class UnityTravelMatrix : MonoBehaviour
    {
        [Serializable]
        public class Entry
        {
            public UnityTransportNode from;
            public UnityTransportNode to;
            [Min(0)] public float distance;
        }

        [Tooltip("A missing pair uses the reverse one.")]
        public bool symmetric = true;

        [Tooltip("Locations the fill buttons connect (all pairs).")]
        public List<UnityTransportNode> nodes = new List<UnityTransportNode>();

        [Tooltip("The distances between pairs of locations (from, to, distance in m); with Symmetric a pair also serves the way back.")]
        public List<Entry> entries = new List<Entry>();

        /// <summary>Where the distances come from.</summary>
        public enum FilledBy
        {
            /// <summary>Typed, or filled before the source was kept: nothing says when they are old.</summary>
            Typed,
            StraightLine,
            Network,
            WalkGrid,
        }

        [Tooltip("What the last fill measured (set by the fill buttons).")]
        [HideInInspector] public FilledBy filledBy = FilledBy.Typed;
        [HideInInspector] public UnityTransportNetwork filledFromNetwork;
        [HideInInspector] public UnityWalkGrid filledFromGrid;
        [Tooltip("Where the nodes stood, and what the source was, at the last fill.")]
        [HideInInspector] public string filledAt = "";
        [Tooltip("The distances as the last fill left them: with one corrected by hand since, they are typed.")]
        [HideInInspector] public string filledWith = "";

        /// <summary>What the distances measure now: the last fill, or <see cref="FilledBy.Typed"/> when any was changed by hand
        /// since — filling again would lose it.</summary>
        public FilledBy Source => filledBy != FilledBy.Typed && filledWith == EntriesKey() ? filledBy : FilledBy.Typed;

        /// <summary>True when the nodes, the tracks or the grid the distances were filled from have changed since, or that grid
        /// is itself older than the scene; false when they were typed. A run uses the distances as they are.</summary>
        public bool OlderThanScene()
            => Source != FilledBy.Typed
               && (filledAt != SourceKey() || (filledBy == FilledBy.WalkGrid && filledFromGrid != null && filledFromGrid.OlderThanScene()));

        /// <summary>Fills again from the same source; false when the distances were typed or the source is gone.</summary>
        public bool Refill()
        {
            switch (Source)
            {
                case FilledBy.StraightLine: FillStraightLine(); return true;
                case FilledBy.Network when filledFromNetwork != null: FillFromNetwork(filledFromNetwork); return true;
                case FilledBy.WalkGrid when filledFromGrid != null: FillFromWalkGrid(filledFromGrid); return true;
                default: return false;
            }
        }

        // the source as text, by names and places: the same in every session
        private string SourceKey()
        {
            var sb = new System.Text.StringBuilder();
            void Place(Vector3 p) => sb.Append(Mathf.RoundToInt(p.x * 1000f)).Append(',').Append(Mathf.RoundToInt(p.y * 1000f)).Append(',').Append(Mathf.RoundToInt(p.z * 1000f)).Append(';');
            foreach (var n in nodes) if (n != null) { sb.Append(n.NodeId).Append('@'); Place(n.transform.position); }
            if (filledBy == FilledBy.Network && filledFromNetwork != null && filledFromNetwork.edges != null)
                foreach (var e in filledFromNetwork.edges)
                    if (e?.nodeA != null && e.nodeB != null)
                    {
                        sb.Append(e.nodeA.NodeId).Append(e.bidirectional ? "<>" : ">").Append(e.nodeB.NodeId).Append(':').Append(Mathf.RoundToInt(e.manualLength * 1000f)).Append('@');
                        Place(e.nodeA.transform.position); Place(e.nodeB.transform.position);
                    }
            if (filledBy == FilledBy.Network && filledFromNetwork != null && filledFromNetwork.roads != null)
            {
                // the roads kept as an asset are part of the network too, placed by the network's object
                var roads = filledFromNetwork.roads;
                foreach (var n in roads.nodes) { sb.Append(n.id).Append('@'); Place(filledFromNetwork.transform.TransformPoint(new Vector3((float)n.x, (float)n.y, (float)n.z))); }
                foreach (var t in roads.tracks)
                    sb.Append(t.from).Append(t.bidirectional ? "<>" : ">").Append(t.to).Append(':').Append(System.Math.Round(t.length * 1000.0).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            }
            if (filledBy == FilledBy.WalkGrid && filledFromGrid != null && filledFromGrid.rows != null)
            {
                Place(filledFromGrid.Origin);
                foreach (string r in filledFromGrid.rows) sb.Append(r).Append('/');
            }
            return Hash128.Compute(sb.ToString()).ToString();
        }

        private void Filled(FilledBy by, UnityTransportNetwork network, UnityWalkGrid grid)
        {
            filledBy = by; filledFromNetwork = network; filledFromGrid = grid;
            filledAt = SourceKey();
            filledWith = EntriesKey();
        }

        private string EntriesKey()
        {
            var sb = new System.Text.StringBuilder(symmetric ? "both ways;" : "one way;");
            foreach (var e in entries)
                if (e?.from != null && e.to != null)
                    sb.Append(e.from.NodeId).Append('>').Append(e.to.NodeId).Append('=').Append(e.distance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            return Hash128.Compute(sb.ToString()).ToString();
        }

        /// <summary>The matrix as engine data.</summary>
        public DistanceMatrix Build()
        {
            var m = new DistanceMatrix(symmetric);
            foreach (var e in entries)
                if (e?.from != null && e.to != null) m.Set(e.from.NodeId, e.to.NodeId, e.distance.AsTyped());
            return m;
        }

        public SimuLean.Serialization.TravelMatrixConfig ToConfig(string id)
        {
            var mc = new SimuLean.Serialization.TravelMatrixConfig { Id = id, Symmetric = symmetric };
            foreach (var e in entries)
                if (e?.from != null && e.to != null)
                    mc.Entries.Add(SimuLean.Serialization.TravelMatrixEntryConfig.Of(e.from.NodeId, e.to.NodeId, e.distance.AsTyped()));
            return mc;
        }

        /// <summary>Fills every pair of <see cref="nodes"/> with the straight-line distance (editor helper).</summary>
        [SimuLeanAction("Fill every pair with the straight-line distance between the points")]
        public void FillStraightLine()
        {
            Fill((a, b) => Vector3.Distance(a.transform.position, b.transform.position));
            Filled(FilledBy.StraightLine, null, null);
        }

        /// <summary>Fills every pair of <see cref="nodes"/> with the shortest route on <paramref name="network"/>
        /// (unreachable pairs are left out).</summary>
        public void FillFromNetwork(UnityTransportNetwork network)
        {
            var net = network.GetOrBuildNetwork();
            network.InvalidateBuild();   // edit time: do not keep a stale build
            Fill((a, b) => (float)net.GetDistance(a.NodeId, b.NodeId));
            Filled(FilledBy.Network, network, null);
        }

        /// <summary>Fills every pair of <see cref="nodes"/> with the walking distance on <paramref name="grid"/>
        /// (the engine's A*, around obstacles; unreachable pairs are left out) — a fixed layout's grid as a matrix.</summary>
        public void FillFromWalkGrid(UnityWalkGrid grid)
        {
            var points = new SimuLean.Transport.TransportNetwork();
            foreach (var n in nodes)
                if (n != null && points.GetNode(n.NodeId) == null)
                    points.AddNode(n.NodeId, n.transform.position.x, n.transform.position.y, n.transform.position.z);
            var travel = new GridTravel(grid.Build(), points, 1);
            Fill((a, b) => (float)travel.Distance(a.NodeId, b.NodeId));
            Filled(FilledBy.WalkGrid, null, grid);
        }

        private void Fill(Func<UnityTransportNode, UnityTransportNode, float> distance)
        {
            entries.Clear();
            for (int i = 0; i < nodes.Count; i++)
                for (int j = symmetric ? i + 1 : 0; j < nodes.Count; j++)
                {
                    if (i == j || nodes[i] == null || nodes[j] == null) continue;
                    float d = distance(nodes[i], nodes[j]);
                    if (float.IsInfinity(d) || float.IsNaN(d)) continue;
                    entries.Add(new Entry { from = nodes[i], to = nodes[j], distance = d });
                }
        }
    }
}
