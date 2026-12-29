using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using SimuLean.Transport;

namespace SimuLean.Unity
{
    /// <summary>
    /// Scene-authored transport network. Holds node references and typed
    /// edges; builds the core (Unity-free) <see cref="TransportNetwork"/> on
    /// demand, reading world positions once at build time.
    ///
    /// Visualization: edges are drawn as gizmo lines with direction arrows,
    /// color-coded per track type; <see cref="showNetwork"/> hides the whole
    /// overlay when the network is not being edited.
    /// </summary>
    [SimuLean.Unity.SimuLeanTool(SimuLean.Unity.SimuLeanToolCategories.Transport, "Transport Network", Order = 0, Description = "Nodes and tracks used by transport systems")]
    public class UnityTransportNetwork : MonoBehaviour
    {
        [Serializable]
        public class EdgeDefinition
        {
            [Tooltip("One end of the track.")]
            public UnityTransportNode nodeA;
            [Tooltip("The other end of the track.")]
            public UnityTransportNode nodeB;
            [Tooltip("Travelled both ways (else only from A to B).")]
            public bool bidirectional = true;
            [Tooltip("Kind of track (travel path, conveyor…).")]
            public TrackType trackType = TrackType.TravelPath;

            [Tooltip("Length in meters. < 0 = auto (euclidean distance between the nodes).")]
            public float manualLength = -1f;

            [Tooltip("Traffic: vehicles the track holds at once (either direction). 0 = the network's Segment Capacity.")]
            [Min(0)] public int capacity;

            [Tooltip("The track's class: the id of one of the network's Profiles (empty = none).")]
            public string profile;

            [Tooltip("Highest speed of a vehicle on the track, in m/s (0 = its profile's, or no limit).")]
            [Min(0f)] public float maxSpeed;
        }

        /// <summary>A class of tracks: a kind of road, a slow zone.</summary>
        [Serializable]
        public class ProfileDefinition
        {
            [Tooltip("Its name, which the tracks give as their Profile and a study as network:<name>.maxSpeed or .speedFactor.")]
            public string id = "Slow zone";
            [Tooltip("Highest speed of a vehicle on its tracks, in m/s (0 = no limit). A track's own Max Speed goes first.")]
            [Min(0f)] public float maxSpeed;
            [Tooltip("Multiplies the speed limits of its tracks, also a track's own (0.8 = a fifth slower).")]
            [Min(0.01f)] public float speedFactor = 1f;
        }

        [Tooltip("Nodes of the network. Empty = auto-collect UnityTransportNode components in children.")]
        public List<UnityTransportNode> nodes = new List<UnityTransportNode>();

        [Tooltip("The tracks between the nodes.")]
        public List<EdgeDefinition> edges = new List<EdgeDefinition>();

        [Tooltip("Classes of tracks with a speed limit in common (kinds of road, slow zones). A track names its class in Profile.")]
        public List<ProfileDefinition> profiles = new List<ProfileDefinition>();

        [Tooltip("Roads kept as an asset (made by SimuLean window ▸ Build ▸ From a file ▸ Roads from a Map…): its nodes and tracks are added to those " +
                 "above, and its places are nodes of the scene. A profile above with the name of one of its classes goes first.")]
        public NetworkAsset roads;

        [Header("Visualization")]
        [Tooltip("Show/hide the whole network overlay (nodes are drawn by their own component).")]
        public bool showNetwork = true;

        [Header("Traffic")]
        [Tooltip("Vehicles a track holds at once, for teams with Traffic (either direction: they cannot pass). A track's own " +
                 "Capacity goes first.")]
        [Min(1)] public int segmentCapacity = 1;
        [Tooltip("Vehicles that can stand on a node at once, for teams with Traffic. 0 (default) = nodes are not reserved: a " +
                 "vehicle only reserves tracks. With 1 or more a vehicle holds the node it stands on (idle, parked and working " +
                 "members too) and reserves the next track and its end node together. A node's own Capacity goes first.")]
        [Min(0)] public int nodeCapacity;
        [Tooltip("For teams with Traffic avoiding deadlocks: how long a vehicle standing with no end the traffic can see (held " +
                 "under a load, waiting for a signal) is waited for; then a vehicle held back for it goes in and one queued for " +
                 "its node is let through, both counted. In the model's time units; 0 (default) = waited for for good.")]
        [Min(0)] public float trafficPatience;

        /// <summary>A traffic zone (<c>zones[i]</c>): a group of nodes holding at most a number of vehicles.</summary>
        [Serializable]
        public class ZoneDefinition
        {
            [Tooltip("Its name (unique; not a node's; no '.' or ':'). Results: traffic.zone:<id>:<statistic>.")]
            public string id = "Zone";
            [Tooltip("Its nodes: a station's loop, a lane link.")]
            public List<UnityTransportNode> nodes = new List<UnityTransportNode>();
            [Tooltip("Vehicles in it at once. A vehicle enters only when there is room and holds the zone until its tail has " +
                     "left the last of its nodes.")]
            [Min(1)] public int capacity = 1;
        }

        [Tooltip("Traffic zones (teams with Traffic): groups of nodes that hold at most a number of vehicles at once; deadlock " +
                 "avoidance takes each as one resource. Their nodes are reserved.")]
        public List<ZoneDefinition> zones = new List<ZoneDefinition>();

        /// <summary>The traffic control of the current run (built by the model with this network's segment capacity; null
        /// outside a run or without teams under traffic control).</summary>
        public SimuLean.Resources.TrafficControl Traffic { get; set; }

        [Tooltip("Arrow head size in meters.")]
        public float arrowSize = 0.4f;

        [Header("Editing defaults (used by the scene editor)")]
        [Tooltip("Track type assigned to newly drawn edges.")]
        public TrackType newEdgeType = TrackType.TravelPath;

        [Tooltip("Whether newly drawn edges are bidirectional.")]
        public bool newEdgeBidirectional = true;

        [Tooltip("Layer mask for placing nodes with Shift+Click (raycast target). 0 = fall back to the network's Y plane.")]
        public LayerMask groundMask = ~0;

        [Header("Auto-generation")]
        [Tooltip("Anchor transforms (e.g. your SElements) the MST generator connects.")]
        public List<Transform> anchorPoints = new List<Transform>();

        private TransportNetwork builtNetwork;

        // ── build ────────────────────────────────────────────────────────────

        /// <summary>
        /// Builds (once per play session) the core network from the scene
        /// definition. World positions are read here and never again.
        /// </summary>
        public TransportNetwork GetOrBuildNetwork()
        {
            if (builtNetwork != null)
                return builtNetwork;

            if (edges.Exists(e => e.nodeA == null || e.nodeB == null))
                Debug.LogWarning($"[{name}] Edge with missing node reference skipped.");
            builtNetwork = SimuLean.Serialization.TransportStorageConfigCodec.BuildNetwork(ToConfig()) ?? new TransportNetwork();
            return builtNetwork;
        }

        /// <summary>Discards the built network (next GetOrBuildNetwork rebuilds).</summary>
        public void InvalidateBuild() => builtNetwork = null;

        /// <summary>The nodes of the scene: those listed, else its children.</summary>
        public IReadOnlyList<UnityTransportNode> SceneNodes() => EffectiveNodes();

        private List<UnityTransportNode> EffectiveNodes()
        {
            if (nodes != null && nodes.Count > 0)
                return nodes;
            return new List<UnityTransportNode>(GetComponentsInChildren<UnityTransportNode>());
        }

        // ── editor tools ─────────────────────────────────────────────────────

        [ContextMenu("Collect Child Nodes")]
        public void CollectChildNodes()
        {
            nodes = new List<UnityTransportNode>(GetComponentsInChildren<UnityTransportNode>());
            Debug.Log($"[{name}] Collected {nodes.Count} transport nodes.");
        }

        /// <summary>
        /// Explicit editor tool (NOT a runtime default): places every model element (<see cref="SElement"/>) that
        /// has no <c>location</c> on the closest network node. Results are ordinary editable references.
        /// </summary>
        [ContextMenu("Place Elements On Closest Node")]
        public void PlaceElementsOnClosestNode()
        {
            List<UnityTransportNode> all = EffectiveNodes();
            if (all.Count == 0)
            {
                Debug.LogWarning($"[{name}] No nodes to place elements on.");
                return;
            }

            int assigned = 0;
            foreach (SElement el in UnityCompat.FindAll<SElement>())
            {
                if (el.location != null)
                    continue;   // never override an explicit assignment

                UnityTransportNode closest = null;
                float best = float.PositiveInfinity;
                foreach (UnityTransportNode n in all)
                {
                    float d = (n.transform.position - el.transform.position).sqrMagnitude;
                    if (d < best) { best = d; closest = n; }
                }
#if UNITY_EDITOR
                UnityEditor.Undo.RecordObject(el, "Place element on node");
#endif
                el.location = closest;
                assigned++;
                Debug.Log($"[{name}] {el.name} → node '{closest.NodeId}' ({Mathf.Sqrt(best):F1} m). Review and adjust if needed.");
            }
            Debug.Log($"[{name}] Place-on-closest done: {assigned} element(s) placed.");
        }

        /// <summary>The network as model data (nodes and tracks) for headless runs.</summary>
        /// <param name="warnings">Gets what a run on it should say (<see cref="SimuLean.Serialization.SimulationConfig.Warnings"/>).</param>
        public SimuLean.Serialization.NetworkConfig ToConfig(List<string> warnings = null)
        {
            var cfg = new SimuLean.Serialization.NetworkConfig { SegmentCapacity = segmentCapacity, NodeCapacity = Mathf.Max(0, nodeCapacity), TrafficPatience = Mathf.Max(0f, trafficPatience).AsTyped() };
            foreach (UnityTransportNode n in EffectiveNodes())
            {
                Vector3 p = n.transform.position;
                var node = SimuLean.Serialization.NetworkNodeConfig.Of(n.NodeId, p.x, p.y, p.z);
                node.Capacity = Mathf.Max(0, n.capacity);
                cfg.Nodes.Add(node);
            }
            foreach (EdgeDefinition e in edges)
                if (e.nodeA != null && e.nodeB != null)
                {
                    var track = SimuLean.Serialization.NetworkTrackConfig.Of(
                        e.nodeA.NodeId, e.nodeB.NodeId, e.manualLength >= 0 ? e.manualLength.AsTyped() : -1, e.bidirectional, e.trackType);
                    track.Capacity = Mathf.Max(0, e.capacity);
                    track.Profile = string.IsNullOrWhiteSpace(e.profile) ? null : e.profile.Trim();
                    track.MaxSpeed = Mathf.Max(0f, e.maxSpeed).AsTyped();
                    cfg.Tracks.Add(track);
                }
            foreach (ProfileDefinition p in profiles ?? new List<ProfileDefinition>())
                if (p != null && !string.IsNullOrWhiteSpace(p.id))
                    cfg.Profiles.Add(new SimuLean.Serialization.NetworkProfileConfig { Id = p.id.Trim(), MaxSpeed = Mathf.Max(0f, p.maxSpeed).AsTyped(), SpeedFactor = p.speedFactor.AsTyped() });
            if (roads != null)
            {
                var missing = roads.AddTo(cfg, transform);
                if (missing.Count > 0)
                    warnings?.Add($"Network '{name}': the roads lead to places that are not in the scene: {string.Join(", ", missing.Distinct())}. Give a renamed one that id (simulean_set object=<place> key=nodeId value=<id>); import the map again to have back a deleted one.");
                if (!string.IsNullOrEmpty(roads.warning)) warnings?.Add($"Network '{name}', from the import of its roads: {roads.warning}");
            }
            // a limit typed here for a class whose tracks bring their own; when only some do, it is told of the roads of a map (on a network
            // drawn by hand it is a limit with its exceptions)
            foreach (ProfileDefinition p in profiles ?? new List<ProfileDefinition>())
                if (p != null && p.maxSpeed > 0 && !string.IsNullOrWhiteSpace(p.id) && cfg.Tracks.Exists(t => t.Profile?.Trim() == p.id.Trim())
                    && (SimuLean.Serialization.NetworkCheck.Unused(cfg, p.id.Trim(), "maxSpeed")
                        ?? (roads == null || !roads.tracks.Exists(t => t.maxSpeed > 0 && t.profile?.Trim() == p.id.Trim()) ? null : SimuLean.Serialization.NetworkCheck.PartlyUsed(cfg, p.id.Trim(), "maxSpeed"))) is string why)
                    warnings?.Add($"Network '{name}': the limit typed for the class '{p.id.Trim()}' ({(p.maxSpeed * 3.6f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} km/h): {why}.");
            foreach (ZoneDefinition z in zones ?? new List<ZoneDefinition>())
            {
                if (z == null || string.IsNullOrWhiteSpace(z.id)) continue;
                var zc = new SimuLean.Serialization.NetworkZoneConfig { Id = z.id.Trim(), Capacity = Mathf.Max(1, z.capacity) };
                foreach (var n in z.nodes) if (n != null) zc.Nodes.Add(n.NodeId);
                cfg.Zones.Add(zc);
            }
            return cfg;
        }

        // ── gizmos ───────────────────────────────────────────────────────────

        private void OnDrawGizmos()
        {
            if (!showNetwork || edges == null)
                return;

            foreach (EdgeDefinition e in edges)
            {
                if (e.nodeA == null || e.nodeB == null)
                    continue;

                Vector3 a = e.nodeA.transform.position;
                Vector3 b = e.nodeB.transform.position;

                Gizmos.color = ColorFor(e.trackType);
                Gizmos.DrawLine(a, b);

                // direction arrows: one per direction at 1/3 and 2/3 of the edge
                DrawArrow(a, b, 0.55f);
                if (e.bidirectional)
                    DrawArrow(b, a, 0.55f);
            }
        }

        private static Color ColorFor(TrackType type)
        {
            switch (type)
            {
                case TrackType.Conveyor: return new Color(1f, 0.6f, 0.1f);   // orange
                case TrackType.Crane: return new Color(0.8f, 0.2f, 0.9f);    // purple
                default: return new Color(0.2f, 0.9f, 0.3f);                 // green
            }
        }

        private void DrawArrow(Vector3 from, Vector3 to, float positionAlong)
        {
            Vector3 dir = (to - from).normalized;
            if (dir == Vector3.zero)
                return;

            Vector3 tip = Vector3.Lerp(from, to, positionAlong);
            Vector3 right = Quaternion.LookRotation(dir) * Quaternion.Euler(0, 155, 0) * Vector3.forward;
            Vector3 left = Quaternion.LookRotation(dir) * Quaternion.Euler(0, -155, 0) * Vector3.forward;
            Gizmos.DrawLine(tip, tip + right * arrowSize);
            Gizmos.DrawLine(tip, tip + left * arrowSize);
        }
    }
}
