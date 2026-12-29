using System.Collections.Generic;
using SimuLean.Transport;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The floor markings of a transport network, seen in a run as in the editor: a small 2D-code-like sticker on every
    /// node, a chevron on every one-way track pointing the way it is driven, and optionally a tinted lane under each track
    /// (by its type, capacity or profile). Which nodes and tracks are drawn is chosen by id patterns and track types. Built as
    /// three batched meshes (stickers, chevrons, lanes: one renderer each, whatever the network's size) when enabled — in
    /// the editor and on load — and on <i>Rebuild</i>; never saved (only the fields are), no per-frame cost. Decoration
    /// only: it reads the network's nodes and tracks, nothing in the model.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Network Floor Markings",
        Description = "The transport network painted on the floor: a code sticker per node, a chevron per one-way track, lanes " +
                      "tinted by type or capacity.", Order = 43)]
    [AddComponentMenu("SimuLean/Network Floor Markings")]
    [ExecuteAlways]
    public sealed class UnityNetworkMarkings : MonoBehaviour
    {
        public enum LaneTint { None, ByTrackType, ByCapacity, ByProfile }

        [Tooltip("The network drawn (empty = the scene's).")]
        public UnityTransportNetwork network;

        [Header("Nodes")]
        [Tooltip("A sticker on each node (a 2D-code-like square, as the floor codes robots read).")]
        public bool drawNodes = true;
        [Tooltip("Side of a node's sticker (m).")]
        [Min(0.02f)] public float nodeSize = 0.10f;
        [Tooltip("The sticker's colour (its light part; the pattern stays dark).")]
        public Color nodeColor = new Color(0.95f, 0.95f, 0.92f, 1f);
        [Tooltip("The nodes that get a sticker, by id: * any text, ? one character, | alternatives (empty = all).")]
        public string nodeFilter = "";

        [Header("Tracks")]
        [Tooltip("A chevron on each one-way track, pointing the way it is driven.")]
        public bool drawChevrons = true;
        [Tooltip("Two-way tracks too: a pair of opposite chevrons, each on its own side.")]
        public bool twoWayChevrons;
        [Tooltip("Length and width of a chevron (m).")]
        [Min(0.05f)] public float chevronSize = 0.35f;
        [Tooltip("Distance between a track's chevrons (m); 0 = one in the middle of each track.")]
        [Min(0f)] public float chevronSpacing;
        public Color chevronColor = new Color(0.98f, 0.80f, 0.10f, 0.95f);
        [Tooltip("The tracks drawn, by node id: a track is drawn when both its nodes match (* any text, ? one character, | " +
                 "alternatives; empty = all).")]
        public string trackFilter = "";
        [Tooltip("The track types drawn (empty = all).")]
        public List<TrackType> trackTypes = new List<TrackType>();

        [Header("Lanes")]
        [Tooltip("A tinted strip under each drawn track: by its type (TravelPath, Conveyor, Crane) by its capacity (1, 2, 3, 4 " +
                 "or more vehicles) or by its profile (the kind of road, in the network's order), in the Lane Colors' order.")]
        public LaneTint laneTint = LaneTint.None;
        [Tooltip("Width of a lane (m).")]
        [Min(0.05f)] public float laneWidth = 0.9f;
        [Tooltip("The lanes' colours, by type order, capacity or profile (the last one for anything beyond).")]
        public List<Color> laneColors = new List<Color>
        {
            new Color(0.25f, 0.55f, 0.85f, 0.22f), new Color(0.95f, 0.55f, 0.15f, 0.22f),
            new Color(0.65f, 0.30f, 0.80f, 0.22f), new Color(0.30f, 0.70f, 0.35f, 0.22f),
        };

        [Tooltip("Height of the markings above the nodes (m).")]
        [Min(0f)] public float height = 0.004f;

        public const string VisualChild = "NetworkMarkingsVisual";

        /// <summary>What the last build drew.</summary>
        public int StickerCount { get; private set; }
        public int ChevronCount { get; private set; }
        public int LaneCount { get; private set; }

        private readonly List<Mesh> meshes = new List<Mesh>();

        /// <summary>The network drawn: the one set, else the scene's.</summary>
        public UnityTransportNetwork Network => network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();

        private void OnEnable() => Rebuild();
        private void OnDisable() => Clear();

#if UNITY_EDITOR
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () => { if (this != null && isActiveAndEnabled) Rebuild(); };
        }
#endif

        /// <summary>Rebuilds the markings from the network as it is now (after nodes or tracks changed).</summary>
        [SimuLeanAction("Rebuild the floor markings after the network's nodes or tracks changed")]
        public void Rebuild()
        {
            Clear();
            var net = Network;
            if (net == null) return;
            Build(net.ToConfig());
        }

        /// <summary>Builds the markings of <paramref name="config"/> (world coordinates) under the visual child.</summary>
        public void Build(SimuLean.Serialization.NetworkConfig config)
        {
            Clear();
            var material = NetworkMarkingMesh.SharedMaterial;
            if (config == null || material == null) return;
            var visual = new GameObject(VisualChild) { hideFlags = HideFlags.HideAndDontSave };
            visual.transform.SetParent(transform, false);
            var frame = visual.transform;

            var points = new List<Vector3>();
            if (drawNodes)
                foreach (var n in config.Nodes)
                    if (n != null && NetworkMarkingMesh.Matches(nodeFilter, n.Id))
                        points.Add(frame.InverseTransformPoint(new Vector3((float)n.X, (float)n.Y, (float)n.Z)));
            var tracks = new List<MarkingTrack>();
            foreach (var t in NetworkMarkingMesh.Tracks(config))
            {
                if (!NetworkMarkingMesh.Matches(trackFilter, t.From) || !NetworkMarkingMesh.Matches(trackFilter, t.To)) continue;
                if (trackTypes != null && trackTypes.Count > 0 && !trackTypes.Contains(t.Type)) continue;
                var local = t;
                local.A = frame.InverseTransformPoint(t.A);
                local.B = frame.InverseTransformPoint(t.B);
                tracks.Add(local);
            }
            float s = Scale(frame);

            StickerCount = points.Count;
            if (points.Count > 0)
                Add(frame, "Stickers", NetworkMarkingMesh.Stickers(points, nodeSize / s, (height + 0.002f) / s, nodeColor), NetworkMarkingMesh.StickerMaterial);

            var places = new List<(Vector3, Vector3)>();
            if (drawChevrons)
                foreach (var t in tracks)
                    places.AddRange(NetworkMarkingMesh.ChevronPlaces(t, chevronSpacing / s, twoWayChevrons, chevronSize * 0.6f / s));
            ChevronCount = places.Count;
            if (places.Count > 0)
                Add(frame, "Chevrons", NetworkMarkingMesh.Chevrons(places, chevronSize / s, (height + 0.003f) / s, chevronColor), material);

            LaneCount = laneTint == LaneTint.None ? 0 : tracks.Count;
            if (LaneCount > 0)
                Add(frame, "Lanes", NetworkMarkingMesh.Lanes(tracks, laneWidth / s, height / s, LaneColor), material);
        }

        /// <summary>A lane's colour under the current tint.</summary>
        public Color LaneColor(MarkingTrack track)
        {
            if (laneColors == null || laneColors.Count == 0) return new Color(1f, 1f, 1f, 0.2f);
            int i = laneTint == LaneTint.ByCapacity ? track.Capacity - 1 : laneTint == LaneTint.ByProfile ? (track.Profile < 0 ? laneColors.Count - 1 : track.Profile) : (int)track.Type;
            return laneColors[Mathf.Clamp(i, 0, laneColors.Count - 1)];
        }

        private void Add(Transform frame, string name, Mesh mesh, Material material)
        {
            meshes.Add(mesh);
            NetworkMarkingMesh.Show(frame, name, mesh, material);
        }

        // sizes are in metres whatever the scale of the object the component is on
        private static float Scale(Transform t) => Mathf.Max(1e-4f, Mathf.Abs(t.lossyScale.x));

        private void Clear()
        {
            FloorMarker.Remove(transform, VisualChild);
            foreach (var m in meshes) NetworkMarkingMesh.Release(m);
            meshes.Clear();
            StickerCount = ChevronCount = LaneCount = 0;
        }
    }
}
