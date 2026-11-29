using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A run-time overlay of the traffic on a transport network: every track painted on the floor in a colour from green
    /// (free) through yellow to red (congested) by a chosen live statistic of the run's traffic control — the mean
    /// occupancy, the waits, the time waited or the vehicles on it now — with a legend in a screen corner. Off by default
    /// (<see cref="visibleAtStart"/>), shown and hidden with <see cref="toggleKey"/>; recoloured on a timer
    /// (<see cref="interval"/> s of screen time), never every frame. Read-only: it reads
    /// <c>TrafficControl.SegmentStatistics</c> / <c>Occupancy</c> of the network's current run (the same numbers as the
    /// run's <c>segments</c> table) and schedules nothing. One batched mesh for all the tracks, never saved.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Congestion Heat Map",
        Description = "In a run, the network's tracks coloured by their traffic (occupancy, waits, time waited), with a legend; " +
                      "toggled with a key.", Order = 44)]
    [AddComponentMenu("SimuLean/Congestion Heat Map")]
    public sealed class UnityCongestionHeatMap : MonoBehaviour, IShotSwitchableView
    {
        public enum TrafficStatistic
        {
            /// <summary>The time-weighted mean of the vehicles on the track since the start (or the warm-up), over its capacity.</summary>
            Occupancy,
            /// <summary>The waits of vehicles about to enter the track.</summary>
            Waits,
            /// <summary>The time those vehicles waited in all (model time units).</summary>
            WaitTime,
            /// <summary>The vehicles on the track now, over its capacity.</summary>
            CurrentOccupancy,
        }

        [Tooltip("The network shown (empty = the scene's). Its run must have a team under traffic control.")]
        public UnityTransportNetwork network;
        [Tooltip("What colours a track: Occupancy (mean vehicles over capacity), Waits (count), Wait Time (total) or Current " +
                 "Occupancy (vehicles on it now over capacity).")]
        public TrafficStatistic statistic = TrafficStatistic.Occupancy;
        [Tooltip("Shown when the run starts (else hidden until the toggle key).")]
        public bool visibleAtStart;
        [Tooltip("Shows / hides the heat map in a run (None: no key).")]
        public KeyCode toggleKey = KeyCode.T;
        [Tooltip("Seconds of screen time between two recolourings.")]
        [Min(0.1f)] public float interval = 1f;
        [Tooltip("The value painted red (an occupancy as a fraction, e.g. 0.2 = 20 %); 0 = the busiest tracks of the moment: " +
                 "the 95th percentile of the occupied tracks (at least 5 %) for the occupancies, the largest value for waits " +
                 "and wait time. The legend shows the value at its red end.")]
        [Min(0f)] public float scaleMax;
        [Tooltip("Width of a track's strip (m).")]
        [Min(0.05f)] public float laneWidth = 0.6f;
        [Tooltip("Height of the strips above the nodes (m): over the floor markings.")]
        [Min(0f)] public float height = 0.012f;
        [Tooltip("Opacity of the strips.")]
        [Range(0.1f, 1f)] public float opacity = 0.65f;
        [Tooltip("Tracks with no traffic yet are drawn faintly (else not at all).")]
        public bool showIdleTracks = true;
        [Tooltip("The legend (statistic, colour scale, its range) in the bottom-left corner while it is shown.")]
        public bool showLegend = true;

        public const string VisualChild = "CongestionHeatMapVisual";

        /// <summary>Whether it is shown now (its toggle key, a Recorder shot's <c>views</c>). Switched on in a run, it is
        /// built and coloured AT ONCE (not at its next timer tick), so a picture taken in the same frame — a capture of a
        /// shot, a take's first frame of that shot — shows the coloured tracks and the legend; switched off, it is hidden at
        /// once.</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                if (!value) { if (visual != null) visual.SetActive(false); return; }
                // a run's traffic (none outside a run: Update draws it once there is one)
                if (resolved == null) resolved = Network;
                var traffic = resolved != null ? resolved.Traffic : null;
                if (traffic != null) ShowNow(traffic, resolved.ToConfig());
            }
        }
        private bool visible;

        /// <summary>The enabled heat maps (a picture composites the legends of those shown).</summary>
        public static IReadOnlyList<UnityCongestionHeatMap> Active => active;
        private static readonly List<UnityCongestionHeatMap> active = new List<UnityCongestionHeatMap>();
        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }

        /// <summary>True while its tracks are drawn (built, coloured, shown).</summary>
        public bool Drawn => visual != null && visual.activeSelf && mesh != null;
        /// <summary>The tracks' batched mesh (null until built).</summary>
        public Mesh TrackMesh => mesh;
        /// <summary>The legend as a picture (statistic, colour scale, its range), drawn on screen and composited into captures
        /// and takes (an IMGUI label is in neither); null until the first colouring.</summary>
        public Texture2D Legend => legend;

        /// <summary>The tracks drawn, in mesh order, and the value of each at the last recolouring.</summary>
        public IReadOnlyList<MarkingTrack> Tracks => tracks;
        public IReadOnlyList<float> Values => values;
        /// <summary>The value painted red at the last recolouring.</summary>
        public float ScaleMax { get; private set; }

        private readonly List<MarkingTrack> tracks = new List<MarkingTrack>();
        private readonly List<float> values = new List<float>();
        private readonly List<Color> colors = new List<Color>();
        private Mesh mesh;
        private GameObject visual;
        private TrafficControl builtFor;
        private float nextRefresh;
        private bool started;
        private UnityTransportNetwork resolved;

        public UnityTransportNetwork Network => network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();

        private void Start()
        {
            Visible = visibleAtStart;
            started = true;
        }

        private void OnDisable()
        {
            active.Remove(this);
            Clear();
        }

        private void OnDestroy()
        {
            if (legend != null) UnityCompat.DestroyObject(legend);
            legend = null;
        }

        private void Update()
        {
            if (!Application.isPlaying || !started) return;
            if (toggleKey != KeyCode.None && SimInput.GetKeyDown(toggleKey)) { Visible = !Visible; nextRefresh = 0f; }
            if (resolved == null) resolved = Network;   // looked up once, not every frame
            var traffic = resolved != null ? resolved.Traffic : null;
            if (!Visible || traffic == null)
            {
                if (visual != null) visual.SetActive(false);
                return;
            }
            if (traffic != builtFor) Build(traffic, resolved.ToConfig());
            if (visual != null && !visual.activeSelf) { visual.SetActive(true); nextRefresh = 0f; }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + interval;
            Refresh(traffic);
        }

        /// <summary>Builds (if needed), shows and colours the tracks of <paramref name="network"/> from
        /// <paramref name="traffic"/> now — what switching it on in a run does, callable without a run (tests).</summary>
        public void ShowNow(TrafficControl traffic, SimuLean.Serialization.NetworkConfig network)
        {
            if (traffic == null) return;
            if (traffic != builtFor || visual == null) Build(traffic, network);
            if (visual == null) return;
            visual.SetActive(true);
            Refresh(traffic);
            nextRefresh = Time.unscaledTime + interval;
        }

        // the strips of the network as the run built it (a new run may come with a changed network)
        private void Build(TrafficControl traffic, SimuLean.Serialization.NetworkConfig network)
        {
            Clear();
            builtFor = traffic;
            nextRefresh = 0f;   // coloured at once, not blank until the next tick
            var material = NetworkMarkingMesh.SharedMaterial;
            if (network == null || material == null) return;
            visual = new GameObject(VisualChild) { hideFlags = HideFlags.HideAndDontSave };
            visual.transform.SetParent(transform, false);
            float s = Mathf.Max(1e-4f, Mathf.Abs(visual.transform.lossyScale.x));
            foreach (var t in NetworkMarkingMesh.Tracks(network))
            {
                var local = t;
                local.A = visual.transform.InverseTransformPoint(t.A);
                local.B = visual.transform.InverseTransformPoint(t.B);
                tracks.Add(local);
            }
            mesh = NetworkMarkingMesh.Lanes(tracks, laneWidth / s, height / s, _ => Color.clear);
            NetworkMarkingMesh.Show(visual.transform, "Tracks", mesh, material);
        }

        /// <summary>Recolours the tracks from <paramref name="traffic"/>'s statistics now.</summary>
        public void Refresh(TrafficControl traffic)
        {
            if (mesh == null || traffic == null) return;
            double now = UnitySimClock.Instance != null && UnitySimClock.Instance.clock != null ? UnitySimClock.Instance.clock.GetSimulationTime() : 0;
            var byKey = new Dictionary<(string, string), TrafficSegmentStatistics>();
            if (statistic != TrafficStatistic.CurrentOccupancy)
                foreach (var s in traffic.SegmentStatistics(now)) byKey[(s.From, s.To)] = s;
            values.Clear();
            foreach (var t in tracks)
            {
                float v = statistic == TrafficStatistic.CurrentOccupancy
                    ? traffic.Occupancy(t.From, t.To) / (float)Mathf.Max(1, t.Capacity)
                    : byKey.TryGetValue(t.Key, out var s) ? ValueOf(s, statistic) : 0f;
                values.Add(v);
            }
            ScaleMax = ScaleFor(statistic, scaleMax, values);
            colors.Clear();
            foreach (float v in values)
            {
                Color c = v > 0f ? HeatColor(v / ScaleMax) : showIdleTracks ? new Color(0.6f, 0.6f, 0.6f, 0.25f) : Color.clear;
                if (v > 0f) c.a = opacity;
                colors.Add(c); colors.Add(c); colors.Add(c); colors.Add(c);
            }
            mesh.SetColors(colors);
            UpdateLegend();
        }

        /// <summary>The value of <paramref name="s"/> a track is coloured by (the occupancy over the track's capacity).</summary>
        public static float ValueOf(TrafficSegmentStatistics s, TrafficStatistic statistic)
        {
            if (s == null) return 0f;
            switch (statistic)
            {
                case TrafficStatistic.Waits: return s.Waits;
                case TrafficStatistic.WaitTime: return (float)s.WaitTotal;
                default: return (float)(s.OccupancyAvg / System.Math.Max(1, s.Capacity));
            }
        }

        /// <summary>The share of the non-zero occupancies at or under the value painted red (the busiest few tracks red).</summary>
        public const float OccupancyPercentile = 0.95f;
        /// <summary>The smallest occupancy painted red by default: a near-empty network stays green, not red at 1 %.</summary>
        public const float OccupancyFloor = 0.05f;

        /// <summary>The value painted red: the one given; else, for the occupancies, the <see cref="OccupancyPercentile"/>
        /// of the tracks' non-zero values, at least <see cref="OccupancyFloor"/> and at most 1 (each track of a robot grid
        /// is occupied a few % of the time: scaled to a full track, every one would sit green); for the counts and times,
        /// the largest value. Never 0.</summary>
        public static float ScaleFor(TrafficStatistic statistic, float given, IReadOnlyList<float> trackValues)
        {
            if (given > 0f) return given;
            bool occupancy = statistic == TrafficStatistic.Occupancy || statistic == TrafficStatistic.CurrentOccupancy;
            var busy = new List<float>();
            if (trackValues != null) foreach (float v in trackValues) if (v > 0f) busy.Add(v);
            if (busy.Count == 0) return occupancy ? OccupancyFloor : 1f;
            busy.Sort();
            if (!occupancy) return busy[busy.Count - 1];
            // the nearest-rank percentile
            int rank = Mathf.Clamp(Mathf.CeilToInt(OccupancyPercentile * busy.Count) - 1, 0, busy.Count - 1);
            return Mathf.Clamp(busy[rank], OccupancyFloor, 1f);
        }

        /// <summary>The colour of a value over the scale (0 green, 0.5 yellow, 1 and over red).</summary>
        public static Color HeatColor(float t)
        {
            t = Mathf.Clamp01(t);
            Color green = new Color(0.20f, 0.75f, 0.30f), yellow = new Color(0.98f, 0.85f, 0.15f), red = new Color(0.90f, 0.15f, 0.12f);
            return t < 0.5f ? Color.Lerp(green, yellow, t * 2f) : Color.Lerp(yellow, red, (t - 0.5f) * 2f);
        }

        // ── the legend: one picture for the screen, the captures and the takes ──

        /// <summary>The legend's size on a 720-pixel-high picture (scaled with the picture's height) and its margin.</summary>
        public const float LegendWidth = 220f, LegendHeight = 58f, LegendMargin = 12f;
        private const int LegendPixelsPerUnit = 2;   // rasterised at twice that size: sharp when scaled up

        private Texture2D legend;
        private string legendFor;

        /// <summary>The legend's title for a statistic.</summary>
        public static string LegendTitle(TrafficStatistic statistic)
            => statistic == TrafficStatistic.Occupancy ? "Traffic: mean occupancy"
             : statistic == TrafficStatistic.CurrentOccupancy ? "Traffic: occupancy now"
             : statistic == TrafficStatistic.Waits ? "Traffic: waits" : "Traffic: time waited";

        /// <summary>The value written at the red end of the legend.</summary>
        public static string LegendTop(TrafficStatistic statistic, float scaleMax)
            => statistic == TrafficStatistic.Occupancy || statistic == TrafficStatistic.CurrentOccupancy
                ? scaleMax.ToString("P0", System.Globalization.CultureInfo.InvariantCulture)
                : scaleMax.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        // redrawn only when its text changes (the statistic, the value painted red)
        private void UpdateLegend()
        {
            string title = LegendTitle(statistic), top = LegendTop(statistic, ScaleMax);
            string key = title + "|" + top;
            if (legend != null && key == legendFor) return;
            legendFor = key;
            int k = LegendPixelsPerUnit, w = (int)LegendWidth * k, h = (int)LegendHeight * k;
            var px = new Color[w * h];   // top-down here, flipped into the texture
            var panel = new Color(0.043f, 0.12f, 0.165f, 0.72f);
            for (int i = 0; i < px.Length; i++) px[i] = panel;
            void Blend(int x, int y, Color c, float a)
            {
                if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f) return;
                a = Mathf.Min(1f, a);
                var d = px[y * w + x];
                float oa = a + d.a * (1f - a);
                Color o = oa > 0f ? (c * a + d * d.a * (1f - a)) / oa : c;
                o.a = oa;
                px[y * w + x] = o;
            }
            for (int y = 24 * k; y < 34 * k; y++)
                for (int x = 8 * k; x < w - 8 * k; x++) Blend(x, y, HeatColor((x - 8f * k) / (w - 16f * k - 1)), 1f);
            var bold = SimuLean.Results.Charts.ChartFonts.SemiBold;
            var regular = SimuLean.Results.Charts.ChartFonts.Regular;
            float ts = 13f * k, vs = 12f * k;
            bold.Draw(title, 8 * k, 4 * k + bold.AscentPx(ts), ts, (x, y, c) => Blend(x, y, Color.white, c));
            regular.Draw("0", 8 * k, 37 * k + regular.AscentPx(vs), vs, (x, y, c) => Blend(x, y, Color.white, c));
            regular.Draw(top, w - 8 * k - regular.Measure(top, vs), 37 * k + regular.AscentPx(vs), vs, (x, y, c) => Blend(x, y, Color.white, c));
            if (legend == null)
                legend = new Texture2D(w, h, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave, name = "CongestionLegend" };
            var rows = new Color[px.Length];
            for (int y = 0; y < h; y++) System.Array.Copy(px, y * w, rows, (h - 1 - y) * w, w);
            legend.SetPixels(rows);
            legend.Apply(false);
        }

        /// <summary>True when its legend is to be drawn now (shown, drawn, its legend on).</summary>
        public bool LegendShown => showLegend && Visible && Drawn && legend != null;

        /// <summary>Draws the legends of the heat maps shown now over <paramref name="target"/> (a capture's or a take's frame
        /// of <paramref name="width"/> × <paramref name="height"/>): bottom left, sized with the frame's height, stacked
        /// upwards. Read-only for the model.</summary>
        public static int CompositeLegends(RenderTexture target, int width, int height)
        {
            int drawn = 0;
            float u = height / 720f;
            RenderTexture prev = null;
            foreach (var map in active)
            {
                if (map == null || !map.LegendShown) continue;
                if (drawn == 0) { prev = RenderTexture.active; RenderTexture.active = target; GL.PushMatrix(); GL.LoadPixelMatrix(0, width, height, 0); }
                float y = height - (LegendMargin + LegendHeight) * u * (drawn + 1) - LegendMargin * u * drawn;
                Graphics.DrawTexture(new Rect(LegendMargin * u, y, LegendWidth * u, LegendHeight * u), map.legend);
                drawn++;
            }
            if (drawn > 0) { GL.PopMatrix(); RenderTexture.active = prev; }
            return drawn;
        }

        /// <summary>Set by the runtime HUD: true while its legend bar shows the heat map's legend, so the screen corner shows
        /// none (it would sit under the HUD's left rail). Captures and takes still composite theirs.</summary>
        public static System.Func<bool> LegendShownElsewhere;

        private void OnGUI()
        {
            if (!LegendShown || (LegendShownElsewhere != null && LegendShownElsewhere())) return;
            GUI.DrawTexture(new Rect(LegendMargin, Screen.height - LegendHeight - LegendMargin, LegendWidth, LegendHeight), legend);
        }

        private void Clear()
        {
            if (visual != null) UnityCompat.DestroyObject(visual);
            visual = null;
            NetworkMarkingMesh.Release(mesh);
            mesh = null;
            tracks.Clear();
            values.Clear();
            builtFor = null;
        }
    }
}
