using System.Collections.Generic;
using SimuLean.Resources;
using SimuLean.Results;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A run-time overlay of where people walk: the floor of a walk grid painted from green (little) through yellow to red
    /// (most) by the footfall of the run — the walks that crossed each footfall cell, or the mean number of walkers in
    /// it —, for everybody on the grid or one walker (a team, the items walking out of an element), with a legend. Off by
    /// default (<see cref="visibleAtStart"/>), shown and hidden with <see cref="toggleKey"/> or the HUD; repainted on a
    /// timer (<see cref="interval"/> s of screen time), never every frame. Read-only: it reads
    /// <see cref="RunResults.FootfallOf"/> of the current run (the same rows as the run's <c>footfall</c> table), counts
    /// nothing itself and schedules nothing. One texture on one quad, never saved.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Footfall Map",
        Description = "In a run, the floor of a walk grid coloured by how much people walk on it (passes or mean occupancy), " +
                      "for everybody or one team, with a legend; toggled with a key.", Order = 45)]
    [AddComponentMenu("SimuLean/Footfall Map")]
    public sealed class UnityFootfallMap : MonoBehaviour, IShotSwitchableView, IHeatMapLegend
    {
        public enum FootfallStatistic
        {
            /// <summary>The walks that crossed the cell since the start (or the warm-up).</summary>
            Passes,
            /// <summary>The mean number of walkers in the cell over that time.</summary>
            Occupancy,
        }

        [Tooltip("The walk grid shown (empty = the scene's). Somebody must walk on it in the run: a team whose travel is " +
                 "Grid, or items that walk by themselves on it.")]
        public UnityWalkGrid grid;
        [Tooltip("What colours the floor: Passes (walks that crossed each cell) or Occupancy (mean walkers in it).")]
        public FootfallStatistic statistic = FootfallStatistic.Passes;
        [Tooltip("Whose walks: empty = everybody on the grid; else a team's name, or the name of an element whose items " +
                 "walk by themselves ('team:Name' / 'items:Name' when a team and an element share a name).")]
        public string walker = "";
        [Tooltip("Shown when the run starts (else hidden until the toggle key).")]
        public bool visibleAtStart;
        [Tooltip("Shows / hides the map in a run (None: no key).")]
        public KeyCode toggleKey = KeyCode.G;
        [Tooltip("Seconds of screen time between two repaintings.")]
        [Min(0.1f)] public float interval = 1f;
        [Tooltip("The value painted red; 0 = the busiest cells of the moment (the 95th percentile of the walked cells). The " +
                 "legend shows the value at its red end.")]
        [Min(0f)] public float scaleMax;
        [Tooltip("Height of the map above the grid's floor (m): over the floor markings.")]
        [Min(0f)] public float height = 0.015f;
        [Tooltip("Opacity of the walked cells.")]
        [Range(0.1f, 1f)] public float opacity = 0.7f;
        [Tooltip("The legend (statistic, colour scale, its range) in the bottom-left corner while it is shown.")]
        public bool showLegend = true;

        public const string VisualName = "FootfallMapVisual";
        /// <summary>The share of the walked cells at or under the value painted red (the busiest few cells red).</summary>
        public const float Percentile = 0.95f;

        /// <summary>Whether it is shown now (its toggle key, the HUD, a Recorder shot's <c>views</c>). Switched on in a
        /// run, it is painted AT ONCE, so a picture taken in the same frame shows it; switched off, hidden at once.</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                if (!value) { if (visual != null) visual.SetActive(false); return; }
                var model = Model;
                if (model != null) ShowNow(model);
            }
        }
        private bool visible;

        /// <summary>True while the map is drawn (painted, shown).</summary>
        public bool Drawn => visual != null && visual.activeSelf && texture != null;
        /// <summary>The map's picture: a pixel per footfall cell (null until painted).</summary>
        public Texture2D Texture => texture;
        /// <summary>The value of each footfall cell at the last repainting (index z · width + x) and the value painted red.</summary>
        public IReadOnlyList<float> Values => values;
        public float ScaleMax { get; private set; }
        /// <summary>The walkers of the grid in the run at the last repainting, as <see cref="walker"/> takes them (for a
        /// choice of one): a name, or <c>kind:name</c> for a team and an element of one name.</summary>
        public IReadOnlyList<string> Walkers => walkers;

        /// <summary>What <see cref="walker"/> calls a walker: its name, with its kind before it (<c>team:Name</c>,
        /// <c>items:Name</c>) when asked to tell a team from an element of the same name.</summary>
        public static string WalkerLabel(string kind, string name, bool withKind) => withKind ? kind + ":" + name : name;

        /// <summary>True when <paramref name="chosen"/> (a <see cref="walker"/> text) names that walker: its name — both
        /// kinds then — or <c>kind:name</c>.</summary>
        public static bool IsWalker(string chosen, string kind, string name)
            => chosen == name || chosen == WalkerLabel(kind, name, true);

        private readonly List<float> values = new List<float>();
        private readonly List<string> walkers = new List<string>();
        private readonly List<(string kind, string name)> seen = new List<(string, string)>();
        private Texture2D texture, legend;
        private Material material;
        private Mesh mesh;
        private GameObject visual;
        private WalkGrid builtFor;
        private Color32[] pixels;
        private float nextRefresh;
        private bool started;
        private UnityWalkGrid resolved;
        private string legendFor;

        public UnityWalkGrid Grid => grid != null ? grid : UnityCompat.FindAny<UnityWalkGrid>();

        private static SimuLean.Headless.HeadlessModelFactory Model => UnitySimClock.Instance != null ? UnitySimClock.Instance.Model : null;

        /// <summary>The engine grid of this map in <paramref name="model"/> and its id there; null when the run has none.</summary>
        public WalkGrid GridOf(SimuLean.Headless.HeadlessModelFactory model, out string id)
        {
            id = null;
            if (resolved == null) resolved = Grid;
            if (resolved == null || model?.Space == null) return null;
            id = SceneExtractor.SpaceId(resolved);
            return model.Space.Grids.TryGetValue(id, out var g) ? g : null;
        }

        /// <summary>True when the current run has this map's grid (the HUD shows its switch then, from the run's start:
        /// the floor fills in as people walk).</summary>
        public bool InRun => GridOf(Model, out _) != null;

        private void OnEnable() => HeatMapLegend.Register(this);

        private void Start()
        {
            Visible = visibleAtStart;
            started = true;
        }

        private void OnDisable()
        {
            HeatMapLegend.Unregister(this);
            Clear();
        }

        private void OnDestroy()
        {
            Clear();   // also when it was painted outside Play, where OnDisable never comes
            if (legend != null) UnityCompat.DestroyObject(legend);
            legend = null;
        }

        private void Update()
        {
            if (!Application.isPlaying || !started) return;
            if (toggleKey != KeyCode.None && SimInput.GetKeyDown(toggleKey)) { Visible = !Visible; nextRefresh = 0f; }
            var model = Visible ? Model : null;
            if (model == null)
            {
                if (visual != null) visual.SetActive(false);
                return;
            }
            if (Time.unscaledTime < nextRefresh) return;
            ShowNow(model);
        }

        /// <summary>Destroys the map's drawing now (the quad, its texture): what disabling it does, for a map painted
        /// outside Play.</summary>
        public void Release() => Clear();

        /// <summary>Builds (if needed), shows and paints the map from <paramref name="model"/>'s footfall now — what
        /// switching it on in a run does, callable without Play (tests).</summary>
        public void ShowNow(SimuLean.Headless.HeadlessModelFactory model)
        {
            var g = GridOf(model, out string id);
            nextRefresh = Time.unscaledTime + interval;   // also with nothing to show: looked up again then, not every frame
            if (g == null) { if (visual != null) visual.SetActive(false); return; }
            if (g != builtFor || visual == null) Build(g);
            if (visual == null) return;
            visual.SetActive(true);
            Refresh(RunResults.FootfallOf(model), id, g);
        }

        // one quad over the grid's area, a pixel of its texture per footfall cell
        private void Build(WalkGrid g)
        {
            Clear();
            builtFor = g;
            var shared = NetworkMarkingMesh.SharedMaterial;
            if (shared == null) return;
            var f = g.Footfall;
            texture = new Texture2D(f.Width, f.Depth, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave, name = "Footfall" };
            pixels = new Color32[f.Width * f.Depth];
            material = new Material(shared) { name = "FootfallMap", hideFlags = HideFlags.HideAndDontSave, mainTexture = texture };
            float w = (float)(f.Width * f.CellSize), d = (float)(f.Depth * f.CellSize);
            mesh = new Mesh { name = "FootfallMap", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(new List<Vector3> { new Vector3(0, 0, 0), new Vector3(w, 0, 0), new Vector3(w, 0, d), new Vector3(0, 0, d) });
            mesh.SetUVs(0, new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            mesh.SetColors(new List<Color> { Color.white, Color.white, Color.white, Color.white });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            mesh.RecalculateBounds();
            // in the world's axes whatever this object's: the engine grid is laid along x / z
            visual = OverlayVisuals.Create(VisualName, this);   // destroyed with this map, or as an orphan (OverlayVisuals)
            visual.transform.SetPositionAndRotation(new Vector3((float)g.OriginX, (float)g.Y + height, (float)g.OriginZ), Quaternion.identity);
            visual.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        /// <summary>Repaints the map from the footfall rows of a run (<see cref="RunResults.FootfallOf"/>): those of the
        /// grid <paramref name="id"/> and of the chosen walker.</summary>
        public void Refresh(IReadOnlyList<WalkGridCellStatistics> rows, string id, WalkGrid g)
        {
            if (texture == null || g == null || rows == null) return;
            var f = g.Footfall;
            values.Clear();
            for (int i = 0; i < f.Width * f.Depth; i++) values.Add(0f);
            walkers.Clear();
            seen.Clear();
            string chosen = (walker ?? "").Trim();
            foreach (var r in rows)
            {
                if (r.Grid != id) continue;
                if (!seen.Contains((r.Kind, r.Walker))) seen.Add((r.Kind, r.Walker));
                if (chosen.Length > 0 && !IsWalker(chosen, r.Kind, r.Walker)) continue;
                int i = r.Z * f.Width + r.X;
                if (i >= 0 && i < values.Count) values[i] += ValueOf(r, statistic);
            }
            // a team and an element of one name are two walkers: each listed with its kind
            foreach (var (kind, name) in seen)
                walkers.Add(WalkerLabel(kind, name, seen.Exists(o => o.name == name && o.kind != kind)));
            ScaleMax = ScaleFor(scaleMax, values);
            Color32 none = HeatMapLegend.HeatColor(0f);   // its colour with no opacity: the walked area fades out at its edge
            none.a = 0;
            byte alpha = (byte)Mathf.RoundToInt(opacity * 255f);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (values[i] <= 0f) { pixels[i] = none; continue; }
                Color32 c = HeatMapLegend.HeatColor(values[i] / ScaleMax);
                c.a = alpha;
                pixels[i] = c;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            UpdateLegend();
        }

        /// <summary>The value a cell is coloured by.</summary>
        public static float ValueOf(WalkGridCellStatistics r, FootfallStatistic statistic)
            => r == null ? 0f : statistic == FootfallStatistic.Passes ? r.Passes : (float)r.OccupancyAvg;

        /// <summary>The value painted red: the one given, else the <see cref="Percentile"/> of the walked cells. Never 0.</summary>
        public static float ScaleFor(float given, IReadOnlyList<float> cellValues)
        {
            if (given > 0f) return given;
            float busiest = HeatMapLegend.PercentileOfBusy(cellValues, Percentile);
            return busiest > 0f ? busiest : 1f;
        }

        // ── the legend ──

        public Texture2D Legend => legend;
        public bool LegendWanted => Visible && showLegend && texture != null;   // painted: a map with no grid in the run has none
        public bool LegendShown => LegendWanted && Drawn && legend != null;
        public string LegendTitle => TitleOf(statistic, walker);
        public string LegendTop => TopOf(statistic, ScaleMax);

        /// <summary>The legend's title for a statistic and a walker ("" = everybody).</summary>
        public static string TitleOf(FootfallStatistic statistic, string walker)
        {
            string what = statistic == FootfallStatistic.Passes ? "Footfall: passes" : "Footfall: mean occupancy";
            return string.IsNullOrWhiteSpace(walker) ? what : what + " (" + walker.Trim() + ")";
        }

        /// <summary>The value written at the red end of the legend.</summary>
        public static string TopOf(FootfallStatistic statistic, float scaleMax)
            => scaleMax.ToString(statistic == FootfallStatistic.Passes ? "0.#" : "0.###", System.Globalization.CultureInfo.InvariantCulture);

        // redrawn only when its text changes
        private void UpdateLegend()
        {
            string key = LegendTitle + "|" + LegendTop;
            if (legend != null && key == legendFor) return;
            legendFor = key;
            HeatMapLegend.Draw(ref legend, LegendTitle, LegendTop, "FootfallLegend");
        }

        private void OnGUI() => HeatMapLegend.OnGui(this);

        private void Clear()
        {
            OverlayVisuals.Release(visual);
            if (texture != null) UnityCompat.DestroyObject(texture);
            if (material != null) UnityCompat.DestroyObject(material);
            if (mesh != null) UnityCompat.DestroyObject(mesh);
            visual = null; texture = null; material = null; mesh = null; pixels = null;
            values.Clear();
            builtFor = null;
        }
    }
}
