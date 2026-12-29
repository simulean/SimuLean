using System.Collections.Generic;
using System.Text;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A run-time overlay of the way each vehicle under traffic control has ahead of it: a strip of its own colour on every
    /// track from where it is to where it goes, with chevrons the way it drives; ways that share a track lie side by side.
    /// The way is the one the vehicle has now, whoever chose it (the shortest, a way round, a team's planner). Off by
    /// default (<see cref="visibleAtStart"/>), shown and hidden with <see cref="toggleKey"/>; looked at on a timer
    /// (<see cref="interval"/> s of screen time) and redrawn only when a way changed. Read-only, never saved.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Vehicle Ways",
        Description = "In a run, the way each vehicle under traffic control has ahead, in its own colour on the floor; toggled with a key.", Order = 46)]
    [AddComponentMenu("SimuLean/Vehicle Ways")]
    public sealed class UnityVehicleWays : MonoBehaviour, IShotSwitchableView
    {
        [Tooltip("The network whose vehicles are drawn (empty: the scene's).")]
        public UnityTransportNetwork network;
        [Tooltip("Shown when the run starts (else hidden until the toggle key).")]
        public bool visibleAtStart;
        [Tooltip("Shows / hides the ways in a run (None: no key).")]
        public KeyCode toggleKey = KeyCode.Y;
        [Tooltip("Only the vehicles with these names: * any text, ? one character, | alternatives (empty: all).")]
        public string vehicleFilter = "";
        [Tooltip("Seconds of screen time between two looks at the ways.")]
        [Min(0.05f)] public float interval = 0.25f;
        [Tooltip("Width of a way's strip (m).")]
        [Min(0.02f)] public float width = 0.15f;
        [Tooltip("Height of the strips above the nodes (m): over the floor markings and the heat map.")]
        [Min(0f)] public float height = 0.016f;
        [Tooltip("Opacity of the strips.")]
        [Range(0.1f, 1f)] public float opacity = 0.8f;

        public const string VisualChild = "VehicleWaysVisual";

        /// <summary>Whether it is shown now (its toggle key, a Recorder shot's <c>views</c>); switched on in a run it is drawn at
        /// once, so a picture taken in the same frame shows it.</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                if (!value) { if (visual != null) visual.SetActive(false); return; }
                if (resolved == null) resolved = Network;
                if (resolved != null && resolved.Traffic != null) ShowNow(resolved.Traffic, resolved.ToConfig());
            }
        }
        private bool visible;

        /// <summary>True while ways are drawn.</summary>
        public bool Drawn => visual != null && visual.activeSelf && strips.Count > 0;
        /// <summary>The strips drawn: a track of a vehicle's way, in the direction it drives it.</summary>
        public IReadOnlyList<(string vehicle, MarkingTrack track)> Strips => strips;

        public UnityTransportNetwork Network => network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();

        private readonly Dictionary<string, Vector3> points = new Dictionary<string, Vector3>();
        private readonly Dictionary<string, Color> colors = new Dictionary<string, Color>();
        private List<(string vehicle, MarkingTrack track)> strips = new List<(string, MarkingTrack)>();
        private readonly List<Mesh> meshes = new List<Mesh>();
        private GameObject visual;
        private TrafficControl builtFor;
        private string drawnFor;
        private float nextLook;
        private bool started;
        private UnityTransportNetwork resolved;

        private void Start()
        {
            Visible = visibleAtStart;
            started = true;
        }

        private void OnDisable() => Clear();

        private void Update()
        {
            if (!Application.isPlaying || !started) return;
            if (toggleKey != KeyCode.None && SimInput.GetKeyDown(toggleKey)) Visible = !Visible;
            if (!Visible || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + interval;
            if (resolved == null) resolved = Network;
            var traffic = resolved != null ? resolved.Traffic : null;
            if (traffic == null) Clear();
            else ShowNow(traffic, traffic == builtFor ? null : resolved.ToConfig());
        }

        /// <summary>Draws the ways the vehicles of <paramref name="traffic"/> have now (callable without a run).
        /// <paramref name="config"/>: the network, needed the first time.</summary>
        public void ShowNow(TrafficControl traffic, NetworkConfig config)
        {
            if (traffic == null) return;
            if (traffic != builtFor)
            {
                Clear();
                if (config == null) return;
                builtFor = traffic;
                foreach (var n in config.Nodes) if (n?.Id != null) points[n.Id] = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
            }
            var vehicles = PlanTraffic.VehiclesOf(traffic);
            // by its place among all: the same colour whatever the filter
            for (int i = colors.Count; i < vehicles.Count; i++) colors[vehicles[i].Id] = ColorOf(i, opacity);
            vehicles.RemoveAll(v => !NetworkMarkingMesh.Matches(vehicleFilter, v.Id));
            var key = new StringBuilder();
            foreach (var v in vehicles) if (v.Way.Count > 0) key.Append(v.Id).Append(':').Append(v.At).Append('>').Append(string.Join(">", v.Way)).Append('\n');
            string now = key.ToString();
            if (visual == null || now != drawnFor) Draw(vehicles, now);
            if (visual != null) visual.SetActive(true);
        }

        private void Draw(List<PlanVehicle> vehicles, string key)
        {
            RemoveVisual();
            drawnFor = key;
            var material = NetworkMarkingMesh.SharedMaterial;
            if (material == null) return;
            strips = StripsOf(vehicles, points, width);
            visual = new GameObject(VisualChild) { hideFlags = HideFlags.HideAndDontSave };
            visual.transform.SetParent(transform, false);
            float s = Mathf.Max(1e-4f, Mathf.Abs(visual.transform.lossyScale.x));
            var tracks = new List<MarkingTrack>();
            var owner = new List<string>();
            var chevrons = new List<(Vector3, Vector3)>();
            foreach (var (vehicle, t) in strips)
            {
                var local = t;
                local.A = visual.transform.InverseTransformPoint(t.A);
                local.B = visual.transform.InverseTransformPoint(t.B);
                tracks.Add(local);
                owner.Add(vehicle);
                chevrons.AddRange(NetworkMarkingMesh.ChevronPlaces(local, 0f, false, 0f));
            }
            int k = 0;
            Show("Ways", NetworkMarkingMesh.Lanes(tracks, width / s, height / s, _ => colors[owner[k++]]), material);
            Show("Chevrons", NetworkMarkingMesh.Chevrons(chevrons, 0.8f * width / s, (height + 0.002f) / s, new Color(1f, 1f, 1f, opacity)), material);
        }

        private void Show(string part, Mesh mesh, Material material)
        {
            meshes.Add(mesh);
            NetworkMarkingMesh.Show(visual.transform, part, mesh, material);
        }

        /// <summary>The strips of the ways ahead: one per track of each way, in the direction it is driven, to the right of the
        /// track's middle, the ways that drive the same track the same way side by side.</summary>
        public static List<(string vehicle, MarkingTrack track)> StripsOf(IEnumerable<PlanVehicle> vehicles, IReadOnlyDictionary<string, Vector3> points, float width)
        {
            var strips = new List<(string, MarkingTrack)>();
            var beside = new Dictionary<(string, string), int>();
            foreach (var v in vehicles)
            {
                string from = v.At;
                foreach (string to in v.Way)
                {
                    if (from != null && points.TryGetValue(from, out var a) && points.TryGetValue(to, out var b))
                    {
                        beside.TryGetValue((from, to), out int n);
                        beside[(from, to)] = n + 1;
                        Vector3 along = b - a; along.y = 0f;
                        Vector3 right = Vector3.Cross(Vector3.up, along.normalized) * ((n + 0.5f) * 1.2f * width);
                        strips.Add((v.Id, new MarkingTrack { From = from, To = to, A = a + right, B = b + right, OneWay = true, Capacity = 1 }));
                    }
                    from = to;
                }
            }
            return strips;
        }

        /// <summary>The colour of the vehicle number <paramref name="i"/>: hues a golden section apart, so that neighbours differ.</summary>
        public static Color ColorOf(int i, float opacity)
        {
            var c = Color.HSVToRGB(Mathf.Repeat(0.58f + 0.618034f * i, 1f), 0.75f, 0.95f);
            c.a = opacity;
            return c;
        }

        private void RemoveVisual()
        {
            if (visual != null) UnityCompat.DestroyObject(visual);
            visual = null;
            foreach (var m in meshes) NetworkMarkingMesh.Release(m);
            meshes.Clear();
            strips = new List<(string, MarkingTrack)>();
            drawnFor = null;
        }

        private void Clear()
        {
            RemoveVisual();
            points.Clear();
            colors.Clear();
            builtFor = null;
        }
    }
}
