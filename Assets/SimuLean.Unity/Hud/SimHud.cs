using System.Collections.Generic;
using System.Threading.Tasks;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    /// <summary>
    /// SimuLean's runtime interface (UI Toolkit) for any scene driven by a <see cref="UnitySimClock"/>: a top bar (the
    /// SimuLean wordmark, workspace tabs, the model, run state, clock, run / speed controls, seed, views, customise, help),
    /// a KPI strip (tiles with status against target and trend), the flow / bottlenecks panel (stations ranked by how
    /// much they constrain the flow, the likely bottleneck marked), queues and WIP, the state legend, element names and,
    /// on demand, the model's connections. What it shows is its <see cref="HudProfile"/> (presets Standard, Minimal…).
    /// <para>Read-only: twice a second (real time) it captures the run (<see cref="UnitySimClock.CaptureLive"/> and
    /// <see cref="NowState"/>) on the main thread, builds the engine's <see cref="LiveSummary"/> on a worker and binds it —
    /// it schedules nothing and moves nothing. Nothing in it is editor-only, so a player build shows it too.</para>
    /// Keys: Space run / pause · + / − speed ×2 / ×0.5 · H help · C connections · N names.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Runtime HUD",
                  Description = "The run's live interface: clock and run controls, KPIs, bottlenecks, queues", Singleton = true, Order = 2)]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]   // after the inspector (-100), before the clock: an Esc that closes a menu does not quit
    public partial class SimHud : MonoBehaviour
    {
        [Tooltip("The clock whose run the HUD shows and controls (empty = found in the scene).")]
        public UnitySimClock simClock;
        [Tooltip("The camera controller the HUD's view controls drive (empty = found in the scene).")]
        public SimCameraController cameraController;
        [Tooltip("What the HUD shows and how: preset, panels on / off, theme, density, rows and pins (saved with the scene).")]
        public HudProfile profile = new HudProfile();
        [Tooltip("Speed presets (model time per real second).")]
        public double[] speedPresets = { 1, 60, 600, 3600, 40000 };
        [Tooltip("Seconds of real time between two refreshes of the panels.")]
        [Min(0.1f)] public float refreshInterval = 0.5f;

        /// <summary>Set by the editor: keeps this HUD's profile as set in Play into the scene when Play ends (null in a
        /// player build, where <i>Customize</i> offers no Keep).</summary>
        public static System.Action<SimHud> KeepProfile;

        /// <summary>The interface's panel (null before Play or when the HUD is disabled).</summary>
        public IPanel Panel => document != null ? document.rootVisualElement?.panel : null;
        /// <summary>The summary bound last (null before the first refresh).</summary>
        public LiveSummary Summary { get; private set; }

        private GameObject documentHost;
        private UIDocument document;
        private PanelSettings panelSettings;
        private Task<LiveSummary> pending;
        private float nextRefresh;
        private bool refreshFailed;
        private object summaryModel;
        private HudQuery baseQuery;
        private SElement[] elements = new SElement[0];
        private readonly Dictionary<string, GameObject> objectByName = new Dictionary<string, GameObject>();
        private System.Func<Vector2, bool> picker;
        private System.Func<bool> heatLegendHost;
        private const int TrendPoints = 60;

#if UNITY_EDITOR
        private void Reset()
        {
            // this scene's clock and camera (another open scene's would be a cross-scene reference, dropped on save)
            simClock = UnityCompat.FindInScene<UnitySimClock>(gameObject.scene);
            cameraController = UnityCompat.FindInScene<SimCameraController>(gameObject.scene);
        }
#endif

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (simClock == null) simClock = UnityCompat.FindAny<UnitySimClock>();
            if (cameraController == null) cameraController = UnityCompat.FindAny<SimCameraController>();
            ScanElements();
            if (elements.Length > 40) profile.names = false;   // a large model: names on demand (N)
            CreatePanel();
            if (ForVideo) return;   // a take's HUD: no pointer, no connections drawn in the scene
            ReadSmokeArgument();
            picker = OverPanel;
            HudScreen.AddPicker(picker);
            heatLegendHost = HeatLegendInHud;
            UnityCongestionHeatMap.LegendShownElsewhere = heatLegendHost;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        // the scene's elements, by name (again for each model built: a builder may add elements after Play started)
        private void ScanElements()
        {
            inspector = UnityCompat.FindAny<ElementInspector>();
            dashboard = UnityCompat.FindAny<UnityDashboard>();
            elements = UnityCompat.FindAll<SElement>();
            objectByName.Clear();
            foreach (var e in elements) if (e != null && !objectByName.ContainsKey(e.name)) objectByName[e.name] = e.gameObject;
        }

        private void OnDisable()
        {
            comparisonCancel?.Cancel();   // a comparison never outlives its HUD
            if (ForVideo)
            {
                if (documentHost != null) Destroy(documentHost);
                if (panelSettings != null) Destroy(panelSettings);
                documentHost = null; document = null; panelSettings = null;
                DestroyShotImages();
                return;
            }
            HudScreen.IsTyping = false;
            HudScreen.PopoverOpen = false;
            LiveValues.Clear();
            DestroyChartTextures();
            if (picker != null) HudScreen.RemovePicker(picker);
            if (heatLegendHost != null && UnityCongestionHeatMap.LegendShownElsewhere == heatLegendHost) UnityCongestionHeatMap.LegendShownElsewhere = null;
            heatLegendHost = null;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            if (documentHost != null) Destroy(documentHost);
            if (panelSettings != null) Destroy(panelSettings);
            documentHost = null; document = null; panelSettings = null;
        }

        // the panel lives on a child of its own, made for the run and never saved: the scene keeps only the HUD
        private void CreatePanel()
        {
            panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            panelSettings.name = "SimuLean HUD";
            panelSettings.themeStyleSheet = UnityEngine.Resources.Load<ThemeStyleSheet>("SimuLean/Hud/SimHudTheme");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1920, 1080);
            panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panelSettings.match = 0.5f;
            panelSettings.sortingOrder = 100;
            if (videoTarget != null)
            {
                // a take's HUD: drawn into the take's texture, transparent where there is no panel
                panelSettings.targetTexture = videoTarget;
                panelSettings.clearColor = true;
                panelSettings.colorClearValue = new Color(0, 0, 0, 0);
            }
            documentHost = new GameObject("SimuLean HUD (runtime)") { hideFlags = HideFlags.DontSave };
            documentHost.SetActive(false);
            documentHost.transform.SetParent(transform, false);
            document = documentHost.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            documentHost.SetActive(true);
            BuildTree(document.rootVisualElement);
        }

        // true when the screen point (bottom-left origin) is over a panel of the interface (not its empty layers)
        private bool OverPanel(Vector2 screen)
        {
            var panel = Panel;
            if (panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            return panel.Pick(p) != null;
        }

        private void Update()
        {
            if (document == null || simClock == null) return;
            if (ForVideo) { UpdateNames(); return; }   // a take refreshes it itself (RefreshNow), on the video's clock
            UpdateSlot();
            ReleaseStaleCaptures(SimInput.GetMouseButton(0) || SimInput.GetMouseButton(1) || SimInput.GetMouseButton(2));
            HandleKeys();
            UpdateTopBar();
            UpdateNames();
            UpdateHeadless();
            UpdateExperimentTabs();
            UpdateComparison();
            UpdateTableCheck();
            UpdateSmoke();
            UpdateDrawer();
            UpdateStrip();
            UpdateHeatLegend();
            var model = simClock.Model;
            // a headless run's results stay in the panels until "Back to live"
            if (pending == null && model != null && !HeadlessActive && Time.unscaledTime >= nextRefresh) StartRefresh(model);
            // a click in progress is never cut by a rebuild of the rows (a click needs its press and release on one row)
            if (pending != null && pending.IsCompleted && !SimInput.GetMouseButton(0))
            {
                if (pending.Status == TaskStatus.RanToCompletion && !HeadlessActive) { Summary = pending.Result; Bind(Summary); }
                else if (!refreshFailed) { refreshFailed = true; Debug.LogWarning("[SimuLean HUD] " + pending.Exception?.GetBaseException().Message); }
                pending = null;
            }
        }

        // main thread: the capture (statistics are not thread-safe); worker: the summary, from the snapshot only
        private void StartRefresh(SimuLean.Headless.HeadlessModelFactory model)
        {
            nextRefresh = Time.unscaledTime + Mathf.Max(0.1f, refreshInterval);
            var results = simClock.CaptureSnapshot(TrendPoints);
            if (results == null) return;
            NowState.Capture(model, results);
            lastResults = results;
            LiveValues.Publish(results);   // labels and captions read this capture
            TakeBadgeStates(results);
            if (!ReferenceEquals(summaryModel, model))
            {
                summaryModel = model;
                ScanElements();
                baseQuery = SimuLean.Headless.HudQueries.FromConfig(model.Config);
            }
            var query = new HudQuery
            {
                // the lists hold more rows than they show (the profile's rows): the others a wheel away
                TopStations = System.Math.Max(profile.topStations, ListedRows), TopQueues = System.Math.Max(profile.topQueues, ListedRows),
                MaxTiles = profile.StripTiles,   // the KPIs chosen for the strip, else the preset's number
                Capacities = baseQuery.Capacities, PinnedKpis = new List<string>(profile.pinnedKpis),
                PinnedElements = new HashSet<string>(profile.pinnedElements), Surface = KpiShow.Hud,
            };
            var displays = model.KpiDisplays;
            pending = Task.Run(() => LiveSummary.From(results, displays, query));
        }

        private void HandleKeys()
        {
            HudScreen.IsTyping = document.rootVisualElement?.focusController?.focusedElement is TextField;
            if (HudScreen.IsTyping) return;   // typing a seed
            if (SimInput.GetKeyDown(KeyCode.Space)) TogglePause();
            if (SimInput.GetKeyDown(KeyCode.KeypadPlus) || SimInput.GetKeyDown(KeyCode.Equals) || SimInput.GetKeyDown(KeyCode.RightBracket))
                simClock.TimeScale = simClock.TimeScale * 2;
            if (SimInput.GetKeyDown(KeyCode.KeypadMinus) || SimInput.GetKeyDown(KeyCode.Minus) || SimInput.GetKeyDown(KeyCode.LeftBracket))
                simClock.TimeScale = simClock.TimeScale * 0.5;
            if (SimInput.GetKeyDown(KeyCode.H)) ToggleOverlay(help);
            if (SimInput.GetKeyDown(KeyCode.C)) { profile.connections = !profile.connections; RefreshMenus(); }
            if (SimInput.GetKeyDown(KeyCode.N)) { profile.names = !profile.names; RefreshMenus(); }
        }

        private void TogglePause()
        {
            if (headless != null && headless.IsRunning) return;   // the visual run waits for the headless one
            if (showingHeadless) EndHeadlessView();
            if (!simClock.SimOn && !simClock.SimStarted) { simClock.RunSimulation(); return; }
            if (Ended) { Restart(); return; }
            if (simClock.SimPaused) simClock.ResumeSim(); else simClock.PauseSim();
        }

        /// <summary>Runs the model again from the start (RunSimulation on a started run toggles it: a second call turns it on).</summary>
        private void Restart()
        {
            EndHeadlessView();
            simClock.RunSimulation();
            if (!simClock.SimOn) simClock.RunSimulation();
        }

        // the run finished (its end condition or horizon): not running, not paused
        private bool Ended => simClock.SimStarted && !simClock.SimOn && !simClock.SimPaused;

        private void SelectElement(string name)
        {
            if (cameraController == null || !objectByName.TryGetValue(name, out var go) || go == null) return;
            cameraController.Select(go);
            cameraController.Frame(go);
            if (Summary != null) Bind(Summary);
        }

        /// <summary>Opens <paramref name="e"/>'s statistics in the inspector (a click on its name over the model): selected in
        /// the view and shown in the drawer, without moving the camera.</summary>
        public void OpenElement(SElement e)
        {
            if (e == null) return;
            if (inspector == null) inspector = UnityCompat.FindAny<ElementInspector>();
            if (cameraController != null) cameraController.Select(e.gameObject);   // the inspector follows the selection
            var el = e.GetElement();
            if (inspector != null && inspector.IsInspectable(el) && inspector.Current != el) inspector.Show(el, e.gameObject);
            if (Summary != null) Bind(Summary);
        }

        private string SelectedName()
        {
            var sel = cameraController != null ? cameraController.Selected : null;
            if (sel == null) return null;
            var el = ElementPicking.FindElement(sel, out _);
            return el?.Name;
        }

        // ── badges over the model: names and the stations' state ─────────────

        private readonly List<VisualElement> badges = new List<VisualElement>();
        private readonly Dictionary<string, (string state, bool station)> badgeState = new Dictionary<string, (string, bool)>();
        private string hoverName;

        /// <summary>The element a row of the HUD points at (the mouse over it): its badge is highlighted in the view.</summary>
        public string HoverElement { get => hoverName; set => hoverName = value; }

        // the stations' states from the last capture (read at the refresh, never from the elements every frame)
        private void TakeBadgeStates(RunResults results)
        {
            badgeState.Clear();
            if (results == null) return;
            foreach (var o in results.Of(ResultScope.Element))
            {
                if (o.Group.Length > 0) continue;
                string state = results.Now != null && results.Now.Elements.TryGetValue(o.Name, out var st) ? st.State : "";
                badgeState[o.Name] = (state, !ResultMetrics.IsFlowOnly(o.Type) && !o.Type.EndsWith("Queue", System.StringComparison.Ordinal));
            }
        }

        private void UpdateNames()
        {
            bool any = (profile.names || profile.badges != HudBadges.None) && names != null && workspace == HudWorkspace.Run;
            if (names != null) names.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            if (!any) return;
            var cam = ViewCam;
            var panel = Panel;
            if (cam == null || panel == null) return;
            while (badges.Count < elements.Length)
            {
                var badge = new VisualElement { pickingMode = PickingMode.Ignore };
                int index = badges.Count;
                // a name shown is a shortcut: a click opens its element's statistics (the inspector), as a click on it would
                badge.RegisterCallback<ClickEvent>(_ => { if (index < elements.Length) OpenElement(elements[index]); });
                badge.AddToClassList("sl-name");
                var dot = new VisualElement { name = "dot", pickingMode = PickingMode.Ignore };
                dot.AddToClassList("sl-name__dot");
                badge.Add(dot);
                badge.Add(new Label { name = "text", pickingMode = PickingMode.Ignore });
                names.Add(badge);
                badges.Add(badge);
            }
            // a row rebuilt under the mouse never says the mouse left it: off the interface, no row is hovered
            if (hoverName != null && (ForVideo || !HudScreen.IsPointerOverHud(SimInput.MousePosition))) hoverName = null;
            Vector2 panelSize = panel.visualTree.layout.size;
            if (float.IsNaN(panelSize.x) || panelSize.x <= 0) return;
            string selected = SelectedName();
            string bottleneck = ShowsBottleneck ? Summary?.Bottleneck?.Name : null;
            for (int i = 0; i < badges.Count; i++)
            {
                var e = i < elements.Length ? elements[i] : null;
                var badge = badges[i];
                if (e == null || !e.isActiveAndEnabled) { badge.style.display = DisplayStyle.None; continue; }
                badgeState.TryGetValue(e.name, out var info);
                bool dotShown = profile.badges == HudBadges.All || (profile.badges == HudBadges.Stations && info.station);
                bool focused = focus.Count > 0 && focus.Contains(e.name);
                bool special = e.name == selected || e.name == hoverName || e.name == bottleneck || focused;
                if (!profile.names && !dotShown && !special) { badge.style.display = DisplayStyle.None; continue; }
                Vector3 world = e.transform.position + Vector3.up * 2.2f;
                Vector3 vp = cam.WorldToViewportPoint(world);
                if (vp.z <= 0) { badge.style.display = DisplayStyle.None; continue; }
                // through the viewport and the panel's own size: right on the screen and in a take's texture alike (the
                // screen-based conversion places a texture panel's badges by the game view's size, so they drift off)
                Vector2 p = new Vector2(vp.x * panelSize.x, (1f - vp.y) * panelSize.y);
                badge.style.display = DisplayStyle.Flex;
                badge.style.left = p.x; badge.style.top = p.y;
                var text = badge.Q<Label>("text");
                bool showText = profile.names || special;
                text.style.display = showText ? DisplayStyle.Flex : DisplayStyle.None;
                var picking = showText && !ForVideo ? PickingMode.Position : PickingMode.Ignore;
                if (badge.pickingMode != picking) badge.pickingMode = picking;
                badge.EnableInClassList("sl-name--link", picking == PickingMode.Position);
                if (showText && text.text != e.name) text.text = e.name;
                var dot = badge.Q("dot");
                bool hasState = dotShown && !string.IsNullOrEmpty(info.state);
                dot.style.display = hasState ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasState) dot.style.backgroundColor = HudColors.State(info.state);
                badge.style.borderTopColor = badge.style.borderBottomColor = badge.style.borderLeftColor = badge.style.borderRightColor =
                    hasState && !special ? HudColors.State(info.state) : new StyleColor(StyleKeyword.Null);   // a ring's colour wins
                badge.EnableInClassList("sl-name--sel", e.name == selected || focused);
                badge.style.opacity = focus.Count > 0 && !special ? 0.45f : 1f;   // a shot about some elements dims the rest
                badge.EnableInClassList("sl-name--hover", e.name == hoverName);
                badge.EnableInClassList("sl-name--bn", e.name == bottleneck);
            }
        }

        // ── the model's connections over the view (optional, read-only) ──────

        private readonly List<Connection> connections = new List<Connection>();
        private float nextConnectionScan;

        private void OnEndCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam) => DrawConnections(cam, true);

        private void OnRenderObject()
        {
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null) DrawConnections(Camera.current, false);
        }

        private void DrawConnections(Camera cam, bool setMatrices)
        {
            if (!profile.connections || cam == null || cam.cameraType != CameraType.Game) return;
            if (Time.unscaledTime >= nextConnectionScan)   // the wiring does not change during a run; rescan now and then
            {
                connections.Clear();
                connections.AddRange(SceneConnections.All());
                nextConnectionScan = Time.unscaledTime + 1f;
            }
            ConnectionOverlay.Material.SetPass(0);
            GL.PushMatrix();
            if (setMatrices)
            {
                GL.LoadProjectionMatrix(cam.projectionMatrix);
                GL.modelview = cam.worldToCameraMatrix;
            }
            GL.Begin(GL.QUADS);
            foreach (var c in connections)
            {
                // the item flow and the lists (the other groups — resources, locations, logic — are the editor's views)
                var group = SceneConnections.GroupOf(c.Kind);
                if (!c.IsValid || (group != ConnectionGroup.Flow && group != ConnectionGroup.Lists)) continue;
                Color col = SceneConnections.ColorOf(SceneConnections.GroupOf(c.Kind));
                col.a = 0.85f;
                ConnectionOverlay.Ribbon(cam.transform.position, SceneConnections.Anchor(c.From), SceneConnections.Anchor(c.To), col, SceneConnections.IsDirected(c));
            }
            GL.End();
            GL.PopMatrix();
        }
    }
}
