using System.Collections.Generic;
using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The HUD of a Recorder take: a second SimHud that draws into a texture of the take's size (no input, no pointer),
    // refreshed on the take's own clock — every half second of video, synchronously — so a take shows the same interface
    // whatever the machine's speed. The Recorder composites its texture over each frame on the GPU.
    public partial class SimHud
    {
        private RenderTexture videoTarget;
        private Camera videoCamera;
        private VisualElement titleBand, cornerMark;
        private Label titleKick, titleMain, titleSub, videoClock;
        private VisualElement chartColumn, endCard, endKpis;
        private Label endTitle;
        private List<string> basePins = new List<string>();
        private readonly List<string> shotCharts = new List<string>();
        private readonly HashSet<string> focus = new HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>The longest stretch of a shot chart's series shown (its latest points).</summary>
        private const int ShotChartPoints = 240;

        /// <summary>Size of a dashboard chart in a shot, in the panel's units (1080 high).</summary>
        private static readonly Vector2Int ShotImageSize = new Vector2Int(620, 400);
        private readonly List<Texture2D> shotImages = new List<Texture2D>();

        /// <summary>True for the HUD of a Recorder take (it draws into a texture; no keys, no pointer).</summary>
        public bool ForVideo => videoTarget != null;

        /// <summary>
        /// A HUD that draws into <paramref name="target"/> (a take's size) with <paramref name="profile"/>, its badges placed
        /// for <paramref name="view"/> (the take's camera), reading the same clock as <paramref name="source"/>. Destroy its
        /// game object when the take ends. <paramref name="target"/> needs a depth-stencil buffer (the panels clip to their
        /// rounded corners).
        /// </summary>
        public static SimHud CreateForVideo(SimHud source, RenderTexture target, HudProfile profile, Camera view)
        {
            var go = new GameObject("SimuLean HUD (video)") { hideFlags = HideFlags.DontSave };
            go.SetActive(false);
            var hud = go.AddComponent<SimHud>();
            hud.videoTarget = target;
            hud.videoCamera = view;
            hud.simClock = source != null ? source.simClock : UnityCompat.FindAny<UnitySimClock>();
            hud.profile = profile ?? HudProfile.Of(HudPreset.Presentation);
            hud.profile.connections = false;
            if (source != null) { hud.profile.theme = source.profile.theme; hud.profile.pinnedKpis = new List<string>(source.profile.pinnedKpis); }
            hud.basePins = new List<string>(hud.profile.pinnedKpis);
            go.SetActive(true);
            return hud;
        }

        /// <summary>The camera the badges are placed for: the take's for a video HUD, else the main camera.</summary>
        private Camera ViewCam => videoCamera != null ? videoCamera : Camera.main;

        /// <summary>
        /// Captures the run and binds it now, on this thread (a take's refresh: the frame it is drawn on is the frame it
        /// was captured on, whatever the machine's speed).
        /// </summary>
        public void RefreshNow()
        {
            var model = simClock != null ? simClock.Model : null;
            if (model == null || document == null) return;
            var results = simClock.CaptureSnapshot(TrendPoints);
            if (results == null) return;
            NowState.Capture(model, results);
            lastResults = results;
            TakeBadgeStates(results);
            if (!ReferenceEquals(summaryModel, model)) { summaryModel = model; ScanElements(); baseQuery = SimuLean.Headless.HudQueries.FromConfig(model.Config); }
            var query = new HudQuery
            {
                TopStations = profile.topStations, TopQueues = profile.topQueues, MaxTiles = profile.TilesShown,
                Capacities = baseQuery.Capacities, PinnedKpis = new List<string>(profile.pinnedKpis),
                PinnedElements = new HashSet<string>(profile.pinnedElements), Surface = KpiShow.Video,
            };
            Summary = LiveSummary.From(results, model.KpiDisplays, query);
            Bind(Summary);
            BindShotCharts(results, model);
        }

        /// <summary>
        /// A shot of the take: the HUD's <paramref name="preset"/>, the KPIs shown first (none: the HUD's pins), the trend
        /// charts (KPI names, metric paths or the dashboard's charts) and the elements the shot is about (ringed and named, the others dimmed).
        /// Refreshes at once.
        /// </summary>
        public void SetShot(HudPreset preset, IList<string> kpis, IList<string> charts, IList<string> focusNames)
        {
            if (profile.preset != preset) { profile.Apply(preset); profile.connections = false; ApplyProfile(); }
            profile.pinnedKpis = kpis != null && kpis.Count > 0 ? new List<string>(kpis) : new List<string>(basePins);
            focus.Clear();
            if (focusNames != null) foreach (string f in focusNames) focus.Add(f);
            profile.pinnedElements = new List<string>(focus);
            shotCharts.Clear();
            if (charts != null) shotCharts.AddRange(charts);
            RefreshNow();
        }

        /// <summary>The end card at <paramref name="alpha"/> (0 hides it): the wordmark, <paramref name="title"/> and the
        /// headline KPIs of the last refresh.</summary>
        public void SetEndCard(string title, float alpha)
        {
            if (endCard == null) return;
            alpha = Mathf.Clamp01(alpha);
            endCard.style.display = alpha > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            endCard.style.opacity = alpha;
            if (alpha <= 0f) return;
            endTitle.text = title ?? "";
            if (Summary == null || endKpis.userData == Summary) return;
            endKpis.userData = Summary;
            endKpis.Clear();
            foreach (var t in Summary.Tiles)
            {
                if (t.Label == "Likely bottleneck" && t.Name.Length == 0) continue;
                var k = new VisualElement { pickingMode = PickingMode.Ignore };
                k.AddToClassList("sl-endcard__kpi");
                var value = new VisualElement { pickingMode = PickingMode.Ignore };
                value.AddToClassList("sl-tile__value");
                value.Add(Text(t.Text, "sl-endcard__num"));
                if (t.Unit.Length > 0) value.Add(Text(t.Unit, "sl-tile__unit"));
                k.Add(value);
                k.Add(Text(t.Label, "sl-tile__label"));
                endKpis.Add(k);
            }
        }

        // the shot's trend charts, bottom right: each a card with the latest value and its recorded series
        private void BindShotCharts(RunResults results, SimuLean.Headless.HeadlessModelFactory model)
        {
            if (chartColumn == null) return;
            chartColumn.Clear();
            chartColumn.style.display = shotCharts.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (shotCharts.Count == 0) return;
            var kpiNames = model.Kpis != null ? new HashSet<string>(model.Kpis.Names, System.StringComparer.Ordinal) : new HashSet<string>();
            var theme = Theme;
            RunResults whole = null;   // with what the dashboard's charts of the shot draw
            int images = 0;
            bool wide = false;
            foreach (string name in shotCharts)
            {
                if (!MetricPath.TryParse(name, kpiNames, out var path))
                {
                    var chart = dashboard != null ? dashboard.ChartNamed(name) : null;
                    if (chart == null) continue;   // the shot check names it before the take
                    whole ??= simClock.CaptureFor(UnityDashboard.LiveCharts(shotCharts.Select(n => dashboard.ChartNamed(n))));
                    chartColumn.Add(ShotImage(chart, whole, images++));
                    wide = true;
                    continue;
                }
                KpiDisplay d = null;
                if (model.KpiDisplays != null) foreach (var x in model.KpiDisplays) if (x.Name == name) { d = x; break; }
                d ??= KpiDisplay.Of(name, LiveSummary.Readable(name));
                double v = path.Read(results);
                var card = Box("shotchart");
                card.AddToClassList("sl-shotchart");
                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("sl-tile__head");
                head.Add(Text(d.Label, "sl-tile__label"));
                head.Add(Text(d.FormatValue(v) + (d.Unit.Length > 0 ? " " + d.Unit : ""), "sl-shotchart__value"));
                card.Add(head);
                var values = new List<double>();
                var ts = path.SeriesIn(results);
                if (ts != null)
                    for (int k = System.Math.Max(0, ts.Values.Count - ShotChartPoints); k < ts.Values.Count; k++)
                        if (!double.IsNaN(ts.Values[k])) values.Add(ts.Values[k]);
                if (values.Count >= 2)
                {
                    var line = new Sparkline();
                    line.AddToClassList("sl-shotchart__line");
                    var status = d.StatusOf(v);
                    line.Set(values, d.Target, status == KpiStatus.None ? HudColors.Of(theme.Accent) : HudColors.Status(theme, status), HudColors.Of(theme["text-3"]));
                    card.Add(line);
                }
                else card.Add(Text("Its series starts at the next record (the clock's Series Interval).", "sl-empty"));
                chartColumn.Add(card);
            }
            chartColumn.EnableInClassList("sl-shotcharts--wide", wide);
        }

        // a chart of the dashboard as a card, drawn at the take's resolution on this frame
        private VisualElement ShotImage(ChartDefinition chart, RunResults results, int index)
        {
            ChartTextures.UseResourceFonts();
            var data = chart.Build(ResultsOutput.SingleRun(results, gameObject.scene.name, System.DateTime.Now), ResultsOutput.ProjectRoot);
            if (string.IsNullOrWhiteSpace(data.Title)) data.Title = chart.name;
            if (chart.source == ChartDataSource.ShownResults && data.Kind != SimuLean.Results.Charts.ChartKind.Bar) data.Subtitle = null;   // "run · replication 1": the take is one run
            if (data.Kind == SimuLean.Results.Charts.ChartKind.Line) data.YLabel = null;   // the card's title says it
            float scale = videoTarget.height / 1080f;
            var image = SimuLean.Results.Charts.ChartRenderer.Render(data, Mathf.RoundToInt(ShotImageSize.x * scale), Mathf.RoundToInt(ShotImageSize.y * scale),
                                                                    HudColors.ChartTheme(Theme), scale * 1.25f);
            while (shotImages.Count <= index) shotImages.Add(null);
            shotImages[index] = ChartTextures.ToTexture(image, shotImages[index]);
            var card = new Image { image = shotImages[index], scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            card.AddToClassList("sl-shotchart__image");
            card.style.width = ShotImageSize.x;
            card.style.height = ShotImageSize.y;
            return card;
        }

        private void DestroyShotImages()
        {
            foreach (var t in shotImages) if (t != null) Destroy(t);
            shotImages.Clear();
        }

        /// <summary>The take's caption: the shot's title and subtitle (empty: no band) and the clock, at their opacity.</summary>
        public void SetCaption(string kick, string title, string subtitle, string clock, float alpha)
        {
            if (titleBand == null) return;
            bool on = !string.IsNullOrEmpty(title);
            titleBand.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            titleBand.style.opacity = Mathf.Clamp01(alpha);
            titleKick.text = kick ?? "";
            titleKick.style.display = string.IsNullOrEmpty(kick) ? DisplayStyle.None : DisplayStyle.Flex;
            titleMain.text = title ?? "";
            titleSub.text = subtitle ?? "";
            titleSub.style.display = string.IsNullOrEmpty(subtitle) ? DisplayStyle.None : DisplayStyle.Flex;
            videoClock.text = clock ?? "";
            videoClock.parent.style.display = string.IsNullOrEmpty(clock) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // the video's own pieces: the title band (top left), the clock (bottom left) and the SimuLean icon (bottom right)
        private void BuildVideoPieces()
        {
            titleBand = Box("titleband");
            titleBand.AddToClassList("sl-titleband");
            titleKick = Text("", "sl-titleband__kick");
            titleMain = Text("", "sl-titleband__title");
            titleSub = Text("", "sl-titleband__sub");
            titleBand.Add(titleKick); titleBand.Add(titleMain); titleBand.Add(titleSub);
            root.Add(titleBand);
            titleBand.style.display = DisplayStyle.None;
            var clockBox = Box("videoclock");
            clockBox.AddToClassList("sl-videoclock");
            videoClock = Text("", "sl-videoclock__time");
            clockBox.Add(videoClock);
            root.Add(clockBox);
            clockBox.style.display = DisplayStyle.None;
            chartColumn = new VisualElement { name = "shotcharts", pickingMode = PickingMode.Ignore };
            chartColumn.AddToClassList("sl-shotcharts");
            chartColumn.style.display = DisplayStyle.None;
            root.Add(chartColumn);
            endCard = new VisualElement { name = "endcard", pickingMode = PickingMode.Ignore };
            endCard.AddToClassList("sl-endcard");
            var mark = new Image { image = UnityEngine.Resources.Load<Texture2D>("SimuLean/Hud/Brand/" + Theme.Wordmark.File), scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            mark.AddToClassList("sl-endcard__mark");
            endCard.Add(mark);
            endTitle = Text("", "sl-endcard__title");
            endCard.Add(endTitle);
            endKpis = new VisualElement { pickingMode = PickingMode.Ignore };
            endKpis.AddToClassList("sl-endcard__kpis");
            endCard.Add(endKpis);
            endCard.style.display = DisplayStyle.None;
            root.Add(endCard);
            cornerMark = new Image { image = UnityEngine.Resources.Load<Texture2D>("SimuLean/Hud/Brand/" + UiTokens.Icon.File), pickingMode = PickingMode.Ignore };
            cornerMark.AddToClassList("sl-cornermark");
            root.Add(cornerMark);
        }
    }
}
