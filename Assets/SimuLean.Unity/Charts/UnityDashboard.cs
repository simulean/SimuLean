using System.Collections.Generic;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A live dashboard in Play: <see cref="ChartDefinition"/>s shown in the runtime HUD's charts strip
    /// (<see cref="SimHud"/>) while the model runs, from the
    /// run going on (the statistics so far and, with the clock's Series Interval, the
    /// series) — or from their stored sets. Refreshed every <see cref="refreshSeconds"/> of real time, drawn by the engine
    /// (<see cref="ChartRenderer"/>, the Results tab's charts) <b>on a worker thread</b>: the frame only captures the
    /// run (a copy of what the charts draw, <see cref="UnitySimClock.CaptureFor"/>) and uploads the finished images, so a long run's Gantt (≈ 360 ms to build and draw at a few
    /// thousand intervals in Debug) no longer stalls the scene every second. <b>Read-only</b>: it reads the statistics and never schedules an
    /// event or moves an item, so the run is unchanged. Optional (create it from the SimuLean window ▸ Experiments ▸ Analysis).
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Analysis, "Dashboard",
        Description = "Charts (chart assets) shown live in the HUD's charts strip in Play, from the run going on. Set the clock's " +
                      "Series Interval for charts over time.", Order = 30)]
    [AddComponentMenu("SimuLean/Dashboard")]
    [DisallowMultipleComponent]
    public sealed class UnityDashboard : MonoBehaviour
    {
        [Tooltip("The charts shown (Assets ▸ Create ▸ SimuLean ▸ Chart, or Results tab ▸ Charts ▸ New chart).")]
        public List<ChartDefinition> charts = new List<ChartDefinition>();
        [Tooltip("The clock whose run is charted (empty = the scene's).")]
        public UnitySimClock simClock;
        [Tooltip("Seconds of real time between refreshes.")]
        [Min(0.1f)] public float refreshSeconds = 1f;
        [Tooltip("The shape of a chart card in the strip (width × height; the strip sets the height, the width follows).")]
        public Vector2 chartSize = new Vector2(480, 300);
        [Tooltip("Key that shows / hides the charts (None = only the strip's header button).")]
        public KeyCode toggleKey = KeyCode.None;
        [Tooltip("Shown when Play starts (else collapsed to its header).")]
        public bool expanded = true;

        /// <summary>True while the runtime HUD shows the charts (set by its strip each frame): they are drawn only then.</summary>
        public bool Shown { get; set; }

        /// <summary>The pixel size the strip asks the charts to be drawn at (zero: from <see cref="chartSize"/> and the screen).</summary>
        public Vector2Int TargetSize { get; set; }
        /// <summary>The theme the charts are drawn in (null: the panel theme): the HUD's colours.</summary>
        public ChartTheme Theme { get; set; }
        /// <summary>The charts' images, in the order of <see cref="charts"/> (an entry is null until drawn).</summary>
        public IReadOnlyList<Texture2D> Textures => textures;
        /// <summary>What the last refresh read ("t = …", an error, or waiting for the run).</summary>
        public string Status => status;

        private readonly List<Texture2D> textures = new List<Texture2D>();
        private readonly Dictionary<ChartDefinition, ChartData> stored = new Dictionary<ChartDefinition, ChartData>();
        private float nextRefresh;
        private Vector2Int renderedSize;
        private string status = "Waiting for the run.";

        private void Awake()
        {
            if (simClock == null) simClock = UnityCompat.FindAny<UnitySimClock>();
            // the runtime HUD's strip shows the charts: without it nothing would
            if (Application.isPlaying && UnityCompat.FindAny<SimHud>() == null)
                Debug.LogWarning("[SimuLean] The Dashboard's charts are shown by the Runtime HUD's charts strip: add the Runtime HUD (SimuLean ▸ Set Up Scene).");
        }

        private void Update()
        {
            if (toggleKey != KeyCode.None && SimInput.GetKeyDown(toggleKey)) expanded = !expanded;
            if (job != null)
            {
                if (!job.IsCompleted) return;   // one refresh at a time
                Finish(job);
                job = null;
            }
            if (!expanded || !Shown || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + refreshSeconds;
            job = Begin().Draw();
        }

        /// <summary>Rebuilds every chart from the run now, on this thread (the timer does it on a worker thread).</summary>
        public void Refresh()
        {
            var work = Begin();
            if (job != null) work.Buffers = new ChartBuffers[work.Charts.Count];   // a refresh in flight draws into the kept ones
            work.Run();
            var done = new System.Threading.Tasks.TaskCompletionSource<Work>();
            done.SetResult(work);
            Finish(done.Task);
        }

        // One refresh: what the frame captured (the run's copy, each chart's query, the size), then built and drawn on a
        // worker thread — engine code only (the charts, the renderer; the fonts' cache is locked) — and uploaded by the frame.
        private sealed class Work
        {
            public RunResults Live;
            public string Model;
            public Vector2Int Size;
            public float Ui;
            public ChartTheme Theme;
            public readonly List<(ChartQuery spec, string title, ChartData stored)> Charts = new List<(ChartQuery, string, ChartData)>();
            public ChartImage[] Images;
            public ChartBuffers[] Buffers;   // the dashboard's, one per chart: drawn into again (one refresh at a time)

            public System.Threading.Tasks.Task<Work> Draw() => System.Threading.Tasks.Task.Run(() => { Run(); return this; });

            public void Run()
            {
                IReadOnlyDictionary<string, ResultTable> tables = Live != null
                    ? ChartDefinition.Tables(ResultsOutput.SingleRun(Live, Model, System.DateTime.Now)) : null;
                Images = new ChartImage[Charts.Count];
                for (int i = 0; i < Charts.Count; i++)
                {
                    var (spec, title, stored) = Charts[i];
                    if (spec == null) continue;
                    var data = stored ?? (tables != null ? ChartBuilder.Build(spec, tables)
                                                         : new ChartData { Title = title, Message = "No results yet: run the model." });
                    if (string.IsNullOrWhiteSpace(data.Title)) data.Title = title;
                    Images[i] = ChartRenderer.Render(data, Size.x, Size.y, Theme ?? ChartTheme.Panel, Ui, Buffers[i]);
                }
            }
        }

        private System.Threading.Tasks.Task<Work> job;
        private readonly List<ChartBuffers> buffers = new List<ChartBuffers>();

        private Work Begin()
        {
            float ui = Mathf.Max(1f, Screen.height / 1080f);
            var size = TargetSize.x > 0 && TargetSize.y > 0 ? TargetSize
                     : new Vector2Int(Mathf.Max(80, Mathf.RoundToInt(chartSize.x * ui)), Mathf.Max(60, Mathf.RoundToInt(chartSize.y * ui)));
            var work = new Work
            {
                Live = simClock != null ? simClock.CaptureFor(LiveCharts(charts)) : null, Model = gameObject.scene.name, Ui = ui, Theme = Theme,
                Size = new Vector2Int(Mathf.Max(80, size.x), Mathf.Max(60, size.y)),
            };
            if (work.Live != null) status = "t = " + work.Live.Info.EndTime.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            ChartTextures.UseResourceFonts();   // Unity's Resources: on this thread
            string root = ResultsOutput.ProjectRoot;
            foreach (var def in charts)
            {
                if (def == null) { work.Charts.Add((null, null, null)); continue; }
                ChartData data = null;
                if (def.source == ChartDataSource.StoredSets && !stored.TryGetValue(def, out data))   // stored sets don't change: read once
                    stored[def] = data = def.Build((IReadOnlyDictionary<string, ResultTable>)null, root);
                work.Charts.Add((def.spec, def.name, data));
            }
            while (buffers.Count < work.Charts.Count) buffers.Add(new ChartBuffers());
            work.Buffers = buffers.GetRange(0, work.Charts.Count).ToArray();
            return work;
        }

        /// <summary>The definitions among <paramref name="charts"/> that are drawn from the run going on.</summary>
        public static List<ChartQuery> LiveCharts(IEnumerable<ChartDefinition> charts)
        {
            var live = new List<ChartQuery>();
            foreach (var c in charts) if (c != null && c.source == ChartDataSource.ShownResults) live.Add(c.spec);
            return live;
        }

        private void Finish(System.Threading.Tasks.Task<Work> done)
        {
            if (done.IsFaulted)
            {
                status = "chart error: " + done.Exception?.GetBaseException().Message;
                return;
            }
            var work = done.Result;
            for (int i = 0; i < work.Images.Length && i < charts.Count; i++)
            {
                while (textures.Count <= i) textures.Add(null);
                if (work.Images[i] != null) textures[i] = ChartTextures.ToTexture(work.Images[i], textures[i]);
            }
            // charts removed from the list: their textures go too
            for (int i = textures.Count - 1; i >= charts.Count; i--)
            {
                if (textures[i] != null) Destroy(textures[i]);
                textures.RemoveAt(i);
            }
            renderedSize = work.Size;
        }

        /// <summary>The chart named <paramref name="name"/> (its asset's name or its title); null when it has none.</summary>
        public ChartDefinition ChartNamed(string name)
            => string.IsNullOrWhiteSpace(name) ? null
             : charts.Find(c => c != null && c.name == name) ?? charts.Find(c => c != null && c.spec.Title == name);

        private void OnDestroy()
        {
            foreach (var t in textures) if (t != null) Destroy(t);
            textures.Clear();
        }

        /// <summary>The size the charts were last rendered at (pixels), for tests.</summary>
        public Vector2Int RenderedSize => renderedSize;
    }
}
