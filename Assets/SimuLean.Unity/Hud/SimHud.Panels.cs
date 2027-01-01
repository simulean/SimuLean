using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The visual tree of the runtime HUD: built once, bound to each summary.
    public partial class SimHud
    {
        private VisualElement root, names, topBar, kpis, flowPanel, queuePanel, teamPanel, downtimePanel, legend, menu, help, refusal;
        private ScrollView rail;
        private bool compactLogo;
        private Image wordmark;
        private Label refusalText, runPillText, simTime, simSub, seedLabel, modelName, modelSub, speedAuto;
        private VisualElement runPill, runDot, playButton, restartButton, modelBlock;
        private FillBar progressBar;
        private ScrollView menuBody;
        private readonly List<VisualElement> laterTabs = new List<VisualElement>();
        private readonly List<string> ghostNames = new List<string>();

        /// <summary>How much the top bar is collapsed now (<see cref="HudLayout.TopBarLevel"/>: 0 everything shown).</summary>
        public int TopBarLevel { get; private set; }
        private readonly List<(Label label, double speed)> speedButtons = new List<(Label, double)>();
        private StyleSheet darkTokens, lightTokens;
        private float nextTopBar;

        private UiTheme Theme => profile.theme == HudTheme.Light ? UiTokens.Light : UiTokens.Dark;

        /// <summary>Builds the interface's tree into <paramref name="host"/> and returns its root (what Play does on the
        /// HUD's own panel; tests build it into a plain element).</summary>
        public VisualElement BuildInto(VisualElement host) { BuildTree(host); return root; }

        /// <summary>Shows <paramref name="summary"/> in the panels (what each refresh does).</summary>
        public void Show(LiveSummary summary) { Summary = summary; Bind(summary); }

        private void BuildTree(VisualElement host)
        {
            darkTokens = UnityEngine.Resources.Load<StyleSheet>("SimuLean/Hud/Tokens-Dark");
            lightTokens = UnityEngine.Resources.Load<StyleSheet>("SimuLean/Hud/Tokens-Light");
            root = new VisualElement { name = "simulean-hud", pickingMode = PickingMode.Ignore };
            root.AddToClassList("sl-root");
            root.AddToClassList("sl-theme");
            var layout = UnityEngine.Resources.Load<StyleSheet>("SimuLean/Hud/SimHud");
            if (layout != null) root.styleSheets.Add(layout);
            host.Add(root);

            names = Layer("names");
            topBar = BuildTopBar();
            kpis = new VisualElement { name = "kpis", pickingMode = PickingMode.Ignore };
            kpis.AddToClassList("sl-kpis");
            root.Add(kpis);
            refusal = Box("refusal");   // in the place of the KPIs, only when the model does not run
            refusal.pickingMode = PickingMode.Ignore;
            refusal.style.position = Position.Absolute;
            refusal.style.maxWidth = 760;
            refusal.style.paddingLeft = refusal.style.paddingRight = 14;
            refusal.style.paddingTop = refusal.style.paddingBottom = 10;
            refusal.Add(refusalText = Text("", "sl-src__warn"));
            refusalText.style.marginTop = 0;
            refusal.style.display = DisplayStyle.None;
            root.Add(refusal);
            // the left rail scrolls when its panels are taller than the screen (a large model, the Analyst preset)
            rail = new ScrollView(ScrollViewMode.Vertical) { name = "rail", pickingMode = PickingMode.Ignore };
            rail.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            rail.verticalScrollerVisibility = ScrollerVisibility.Auto;
            rail.contentContainer.pickingMode = PickingMode.Ignore;
            rail.contentViewport.pickingMode = PickingMode.Ignore;
            rail.AddToClassList("sl-rail");
            root.Add(rail);
            flowPanel = Box("flow"); rail.Add(flowPanel); flowPanel.AddToClassList("sl-sect");
            queuePanel = Box("queues"); rail.Add(queuePanel); queuePanel.AddToClassList("sl-sect");
            teamPanel = Box("teams"); rail.Add(teamPanel); teamPanel.AddToClassList("sl-sect");
            downtimePanel = Box("downtime"); rail.Add(downtimePanel); downtimePanel.AddToClassList("sl-sect");
            legend = Box("legend"); legend.AddToClassList("sl-legend"); root.Add(legend);
            BuildDrawer();
            BuildStrip();
            BuildDataWorkspace();
            BuildExperimentWorkspace();
            BuildResultsWorkspace();
            menu = Box("menu"); menu.AddToClassList("sl-menu"); root.Add(menu); menu.style.display = DisplayStyle.None;
            // a menu taller than the screen scrolls (wheel, thin scrollbar): its last options stay reachable
            menuBody = new ScrollView(ScrollViewMode.Vertical) { name = "menu-body" };
            menuBody.AddToClassList("sl-menu__body");
            menuBody.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            menuBody.verticalScrollerVisibility = ScrollerVisibility.Auto;
            menu.Add(menuBody);
            root.RegisterCallback<GeometryChangedEvent>(_ => FitPopovers());
            help = BuildHelp(); root.Add(help);
            if (ForVideo) { help.style.display = DisplayStyle.None; BuildVideoPieces(); }
            else
            {
                help.style.display = PlayerPrefs.GetInt(HelpSeenKey, 0) == 1 ? DisplayStyle.None : DisplayStyle.Flex;
                PlayerPrefs.SetInt(HelpSeenKey, 1);   // the help opens by itself the first time only
            }
            ApplyProfile();
            BindEmpty();
        }

        private const string HelpSeenKey = "SimuLean.Hud.HelpSeen.v2";

        private VisualElement Layer(string name)
        {
            var l = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            l.AddToClassList("sl-layer");
            root.Add(l);
            return l;
        }

        private static VisualElement Box(string name)
        {
            var p = new VisualElement { name = name };
            p.AddToClassList("sl-panel");
            return p;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (string c in classes) l.AddToClassList(c);
            return l;
        }

        private static Label ButtonLabel(string text, System.Action onClick, string cls = "sl-btn", string tooltip = null)
        {
            var b = new Label(text) { tooltip = tooltip ?? "" };
            b.AddToClassList(cls);
            b.RegisterCallback<ClickEvent>(_ => onClick());
            return b;
        }

        /// <summary>Applies the profile: panels shown, theme, density.</summary>
        public void ApplyProfile()
        {
            if (root == null) return;
            if (darkTokens != null) root.styleSheets.Remove(darkTokens);
            if (lightTokens != null) root.styleSheets.Remove(lightTokens);
            var tokens = profile.theme == HudTheme.Light ? lightTokens : darkTokens;
            if (tokens != null) root.styleSheets.Add(tokens);
            else Debug.LogWarning("[SimuLean HUD] Token sheet missing in Resources/SimuLean/Hud: the panels have no colours.");
            root.EnableInClassList("sl-compact", profile.density == HudDensity.Compact);
            SetLogo();
            bool run = workspace == HudWorkspace.Run;   // the Data workspace hides the live panels
            Show(topBar, profile.topBar || !run);
            ShowRefusal();
            bool basic = EffectiveKind == HudKind.Basic && profile.preset == HudPreset.Standard;   // Basic: tiles, legend, selection
            Show(rail, run && !basic);
            Show(flowPanel, profile.flow);
            Show(queuePanel, profile.queues);
            ShowTeamsAndDowntime();
            Show(legend, profile.legend && run);
            bool railShown = !basic && (profile.flow || profile.queues || profile.teams || profile.downtime);
            bool presentation = profile.preset == HudPreset.Presentation;
            // a video's layout: the title band top left, the tiles top right, the legend and the clock bottom left
            kpis.style.left = presentation ? Length.Percent(46) : railShown ? 392 : 16;
            kpis.style.right = presentation ? 40 : 16;
            kpis.style.top = presentation ? 36 : profile.topBar ? 68 : 16;
            refusal.style.left = kpis.style.left;
            refusal.style.top = kpis.style.top;
            rail.style.top = profile.topBar ? 68 : 16;
            legend.style.left = presentation ? 40 : railShown ? 392 : 16;
            stripShownCount = -1; stripLeft = -1;
            PlaceBottom();
            if (Summary != null) Bind(Summary);
        }

        // the clock says why the last run did not go: the reason over the model, in the place of the KPIs
        private void ShowRefusal()
        {
            string why = simClock != null && !HeadlessActive ? simClock.FailedBecause : null;
            bool run = workspace == HudWorkspace.Run;
            Show(refusal, run && why != null);
            Show(kpis, profile.kpiStrip && run && why == null);
            if (why != null) SetText(refusalText, "⚠ " + Short(why) + " The Console has the whole message.");
        }

        /// <summary>The first sentence of a message, at most some two lines of it. Of a heading with a list below, the first of the list and how many more there are.</summary>
        public static string Short(string message)
        {
            var lines = message.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            string s = lines.Count > 0 ? lines[0] : "", more = "";
            if (s.EndsWith(":") && lines.Count > 1)
            {
                s = lines[1].StartsWith("- ") ? lines[1].Substring(2) : lines[1];
                int others = lines.Skip(2).Count(l => l.StartsWith("- "));
                // a long list ends with "- … 5 more" itself
                if (others > 0 && lines[lines.Count - 1].StartsWith("- … ") && int.TryParse(lines[lines.Count - 1].Substring(4).Split(' ')[0], out int unsaid)) others += unsaid - 1;
                if (others > 0) more = $" (and {others} more)";
            }
            s = FirstSentence(s).TrimEnd('.', ':', ' ');
            if (s.Length > 240) s = s.Substring(0, 239).TrimEnd() + "…";
            return s + more + (more.Length == 0 && (s.EndsWith("…") || s.EndsWith("?")) ? "" : ".");
        }

        // a full stop ends the sentence before a capital or a quote, out of brackets and of quoted names: not in "(e.g. Mon-Fri)", nor in 'Machine No. 2'
        private static string FirstSentence(string s)
        {
            int brackets = 0;
            bool quoted = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool wordBefore = i > 0 && char.IsLetterOrDigit(s[i - 1]), wordAfter = i + 1 < s.Length && char.IsLetterOrDigit(s[i + 1]);
                if (c == '\'') { if (quoted ? !wordAfter : !wordBefore) quoted = !quoted; }   // the others are apostrophes
                else if (quoted) continue;
                else if (c == '(') brackets++;
                else if (c == ')') brackets--;
                else if (c == '.' && brackets <= 0 && i + 2 < s.Length && s[i + 1] == ' ' && (char.IsUpper(s[i + 2]) || s[i + 2] == '\'')
                         && !s.Substring(0, i).EndsWith("e.g")) return s.Substring(0, i);
            }
            return s;
        }

        // the wordmark, or the icon where the bar is narrow (never both: the icon is part of the wordmark)
        private void SetLogo()
        {
            if (wordmark == null) return;
            compactLogo = WantsCompactLogo;
            wordmark.image = UnityEngine.Resources.Load<Texture2D>("SimuLean/Hud/Brand/" + (compactLogo ? UiTokens.Icon.File : Theme.Wordmark.File));
            wordmark.EnableInClassList("sl-wordmark--compact", compactLogo);
        }

        /// <summary>Below this screen width (pixels) the top bar shows the SimuLean icon instead of the wordmark.</summary>
        public const int CompactLogoWidth = 1400;

        // the icon on a narrow screen or a top bar collapsed past the model's title
        private bool WantsCompactLogo => (Screen.width > 0 && Screen.width < CompactLogoWidth) || TopBarLevel >= 2;

        // teams and downtime only for a model that has them
        private void ShowTeamsAndDowntime()
        {
            var s = Summary;
            Show(teamPanel, profile.teams && s != null && s.Teams.Count > 0);
            Show(downtimePanel, profile.downtime && s != null && (s.Downtimes.Count > 0 || s.ActiveStops.Count > 0));
        }

        private static void Show(VisualElement e, bool on) { if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        // ── top bar ──────────────────────────────────────────────────────────

        private VisualElement BuildTopBar()
        {
            var bar = new VisualElement { name = "topbar" };
            bar.AddToClassList("sl-topbar");
            root.Add(bar);
            wordmark = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            wordmark.AddToClassList("sl-wordmark");
            bar.Add(wordmark);

            var tabs = new VisualElement();
            tabs.AddToClassList("sl-group");
            runTab = ButtonLabel("Run", () => ShowWorkspace(HudWorkspace.Run), "sl-tab", "The run, live");
            runTab.AddToClassList("sl-tab--on");
            dataTab = ButtonLabel("Data", () => ShowWorkspace(HudWorkspace.Data), "sl-tab", "What the model reads (its data tables) and the exports");
            tabs.Add(runTab);
            tabs.Add(dataTab);
            BuildExperimentTabs(tabs);
            bar.Add(tabs);

            // the model (shrinks first, its texts cut with an ellipsis), then the run status, the controls and the menus
            modelBlock = new VisualElement { name = "model" };   // pickable: its tooltip has the texts an ellipsis cut
            modelBlock.AddToClassList("sl-model");
            modelName = Text(ModelTitle(), "sl-model__name");
            modelSub = Text("", "sl-model__sub");
            modelBlock.Add(modelName); modelBlock.Add(modelSub);
            bar.Add(modelBlock);
            bar.Add(new VisualElement { pickingMode = PickingMode.Ignore }.WithClass("sl-spacer"));

            // the run status, one framed group on one line, as tall as the other groups: the time, the run state (a small
            // badge), the progress (a thin bar, display only) and its text
            var time = new VisualElement { name = "run-status", tooltip = "Run settings: speed, run length, warm-up, headless run" };
            time.AddToClassList("sl-simtime");
            time.AddToClassList("sl-clickable");
            // the whole chip is one target, opened on the press (a click needs its press and release on one element, which a
            // capture left elsewhere or the chip's texts relaid out every 0.1 s could break)
            time.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; OpenMenu(BuildRunMenu); e.StopPropagation(); });
            simTime = Text("", "sl-simtime__main");
            time.Add(simTime);
            runPill = new VisualElement { name = "run-state", pickingMode = PickingMode.Ignore };
            runPill.AddToClassList("sl-runpill");
            runDot = new VisualElement { pickingMode = PickingMode.Ignore };
            runDot.AddToClassList("sl-dot");
            runPillText = Text("", "sl-runpill__text");
            runPill.Add(runDot); runPill.Add(runPillText);
            time.Add(runPill);
            var progress = new VisualElement { pickingMode = PickingMode.Ignore };
            progress.AddToClassList("sl-progress");
            progressBar = new FillBar { name = "run-progress", pickingMode = PickingMode.Ignore };
            progressBar.AddToClassList("sl-progress__bar");
            progress.Add(progressBar);
            simSub = Text("", "sl-simtime__sub");
            progress.Add(simSub);
            time.Add(progress);
            PassPointerTo(time);
            bar.Add(time);

            var ctrls = new VisualElement();
            ctrls.AddToClassList("sl-group");
            restartButton = ButtonLabel("Restart", Restart, tooltip: "Run the model again from the start (with the seed shown)");
            playButton = ButtonLabel("Run", TogglePause, tooltip: "Run / pause (Space)");
            ctrls.Add(restartButton); ctrls.Add(playButton);
            ctrls.Add(new VisualElement { pickingMode = PickingMode.Ignore }.WithClass("sl-sep"));
            speedButtons.Clear();
            foreach (double s in speedPresets)
            {
                double speed = s;
                var b = ButtonLabel("×" + FormatScale(s), () => simClock.TimeScale = speed, tooltip: "Speed: model time per real second (+ / −)");
                ctrls.Add(b);
                speedButtons.Add((b, s));
            }
            speedAuto = ButtonLabel("Auto", () => SimSpeedProfile.Active?.ResumeAuto(), tooltip: "Give the speed back to the speed profile");
            ctrls.Add(speedAuto);
            bar.Add(ctrls);

            seedLabel = ButtonLabel("seed", () => OpenMenu(BuildSeedMenu), "sl-btn", "The model's seed: keep it, type one or draw a new one");
            bar.Add(seedLabel);
            ghostNames.Clear();
            if (cameraController != null && cameraController.presets.Count > 0)
            {
                bar.Add(ButtonLabel("Views", () => OpenMenu(BuildViewsMenu), "sl-ghost", "Preset camera views (1–9, R resets)"));
                ghostNames.Add("Views");
            }
            bar.Add(ButtonLabel("Customize", () => OpenMenu(BuildCustomizeMenu), "sl-ghost", "Panels, theme, density, what is drawn over the model"));
            bar.Add(ButtonLabel("?", () => ToggleOverlay(help), "sl-ghost", "Help (H)"));
            ghostNames.Add("Customize"); ghostNames.Add("?");
            return bar;
        }

        // the texts the top bar's width depends on, as shown now
        private HudLayout.TopBarTexts TopBarTexts()
        {
            var speeds = new List<string>();
            foreach (var (label, _) in speedButtons) speeds.Add(label.text);
            var run = new List<string>();
            if (restartButton != null && restartButton.style.display != DisplayStyle.None) run.Add("Restart");
            if (playButton is Label play) run.Add(play.text);
            return new HudLayout.TopBarTexts
            {
                ModelTitle = modelName?.text, ModelSub = modelSub?.text, Time = simTime?.text, Progress = simSub?.text,
                RunState = runPillText?.text, Seed = seedLabel?.text, Tabs = new[] { "Run", "Data" }.Concat(LiveExperimentTabs()).ToArray(), LaterTabs = laterTabs.Select(t => ((Label)t).text).ToArray(),
                RunButtons = run.ToArray(), Speeds = speeds.ToArray(), Ghosts = ghostNames.ToArray(),
            };
        }

        /// <summary>Collapses the top bar to <paramref name="level"/> (<see cref="HudLayout.TopBarLevel"/>): the model's
        /// subtitle and the tabs to come first, then the model's title (the icon for the wordmark), then the run state's and
        /// the progress's texts (their dot and bar stay, the state in the tooltip).</summary>
        public void CollapseTopBar(int level)
        {
            level = Mathf.Clamp(level, 0, HudLayout.MaxTopBarLevel);
            TopBarLevel = level;
            foreach (var t in laterTabs) Show(t, level < 1);
            Show(modelSub, level < 1);
            Show(modelBlock, level < 2);
            Show(runPillText, level < 3);
            Show(simSub, level < 3);
            SetLogo();
        }

        private string ModelTitle() => OpenLayout.TitleOf(gameObject.scene);

        private void UpdateTopBar()
        {
            if (topBar == null || Time.unscaledTime < nextTopBar) return;
            nextTopBar = Time.unscaledTime + 0.1f;
            if (compactLogo != WantsCompactLogo) SetLogo();
            // a headless run's results shown: its time, not the paused live run's
            double t = showingHeadless && Summary != null ? Summary.Clock.Time
                     : headless != null && headless.IsRunning ? headless.SimTime
                     : simClock.clock != null ? simClock.clock.GetSimulationTime() : 0;
            double unitSeconds = simClock.TimeUnitSeconds > 0 ? simClock.TimeUnitSeconds : 1;
            string unit = ResultMetrics.TimeUnitName(unitSeconds);
            bool dated = !string.IsNullOrWhiteSpace(simClock.StartDateTime);
            simTime.text = dated && simClock.clock != null && simClock.TryGetModelStart(out System.DateTime calendarStart)
                ? calendarStart.AddSeconds(t * unitSeconds).ToString("ddd dd MMM · HH:mm:ss", CultureInfo.InvariantCulture)
                : "t = " + KpiDisplay.FormatNumber(t, "N0") + " " + unit;
            string progress = simClock.MaxTime > 0 ? (t / simClock.MaxTime * 100).ToString("0", CultureInfo.InvariantCulture) + " % of " +
                              KpiDisplay.FormatNumber(simClock.MaxTime, "") + " " + unit : "";
            simSub.text = (dated ? "t = " + KpiDisplay.FormatNumber(t, "N0") + " " + unit + (progress.Length > 0 ? " · " : "") : "") + progress;
            // the run's progress, the warm-up's end marked on it; its track in the line colour, so the whole bar shows on
            // the chip's panel and its text reads as following the bar's end, not a gap after the filled part
            var theme = Theme;
            Show(progressBar, simClock.MaxTime > 0);
            if (simClock.MaxTime > 0)
                progressBar.Set((float)(t / simClock.MaxTime), simClock.WarmupTime > 0 ? (float)(simClock.WarmupTime / simClock.MaxTime) : -1f,
                                HudColors.Of(theme.Accent), HudColors.Of(theme["line-2"]), HudColors.Of(theme["text-3"]));

            bool started = simClock.SimStarted || simClock.SimOn;
            bool warm = simClock.WarmupTime > 0 && t < simClock.WarmupTime;
            string state = !started ? "Ready" : simClock.SimPaused ? "Paused" : simClock.SimOn ? (warm ? "Running · warm-up" : "Running")
                         : "Ended" + (simClock.Model != null ? " · " + simClock.Model.Clock.Context.Run.EndReason : "");
            if (headless != null && headless.IsRunning) state = "Headless · " + (headless.Progress * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
            else if (showingHeadless) state = "Headless results";
            else if (simClock.FailedBecause != null) state = started ? "Failed" : "Does not run";
            bool failed = state == "Failed" || state == "Does not run";
            ShowRefusal();
            runPillText.text = state;
            runPill.EnableInClassList("sl-runpill--paused", !failed && (!started || simClock.SimPaused));
            runPill.EnableInClassList("sl-runpill--ended", failed || started && !simClock.SimOn && !simClock.SimPaused);
            runDot.style.backgroundColor = HudColors.Of(failed ? Theme["next"] : !started || simClock.SimPaused ? Theme["text-3"]
                                                       : simClock.SimOn ? Theme.Accent : Theme["next"]);
            ((Label)playButton).text = !started ? "Run" : Ended ? "Run again" : simClock.SimPaused ? "Resume" : "Pause";
            restartButton.style.display = started && !Ended ? DisplayStyle.Flex : DisplayStyle.None;   // ended: "Run again" says it
            foreach (var (label, speed) in speedButtons) label.EnableInClassList("sl-btn--on", System.Math.Abs(simClock.TimeScale - speed) < 1e-9);
            var speedProfile = SimSpeedProfile.Active;
            speedAuto.style.display = speedProfile != null && speedProfile.Manual ? DisplayStyle.Flex : DisplayStyle.None;
            int? next = simClock.NextRunSeed;
            // the next run's seed when fixed; in random mode the last run's (the one to keep)
            seedLabel.text = "seed " + (next.HasValue ? next.Value.ToString(CultureInfo.InvariantCulture)
                                        : simClock.HasLastRunSeed ? simClock.LastRunSeed.ToString(CultureInfo.InvariantCulture) + " · random" : "random");
            modelSub.text = Summary != null ? $"{Summary.StationCount} stations · {Summary.QueueCount} queues" +
                                              (Summary.Teams.Count > 0 ? $" · {Summary.Teams.Count} teams" : "") +
                                              $" · {EffectiveKind}" + (profile.kind == HudKind.Auto ? " (auto)" : "") : "";
            modelBlock.tooltip = modelName.text + (modelSub.text.Length > 0 ? "\n" + modelSub.text : "");
            // collapse labels before the groups overlap (the panel's own width: a narrow or tall window)
            float width = root != null ? root.layout.width : float.NaN;
            if (!float.IsNaN(width) && width > 0)
            {
                int level = HudLayout.TopBarLevel(width, TopBarTexts(), profile.density);
                if (level != TopBarLevel) CollapseTopBar(level);
            }
        }

        /// <summary>Every element inside <paramref name="target"/> lets the pointer through to it (the target itself is
        /// picked): a button made of texts and marks is one click target over its whole area.</summary>
        public static void PassPointerTo(VisualElement target)
        {
            target.pickingMode = PickingMode.Position;
            foreach (var e in target.Query<VisualElement>().Build())
                if (e != target) e.pickingMode = PickingMode.Ignore;
        }

        /// <summary>With no button held, no element of the interface keeps the pointer captured: a capture left by a press
        /// that ended elsewhere (over the model, or on an element rebuilt meanwhile) would take the next press away from
        /// what is under the pointer. Returns true when it released one.</summary>
        public bool ReleaseStaleCaptures(bool buttonHeld)
        {
            var panel = root != null ? root.panel : null;
            if (buttonHeld || panel == null) return false;
            if (!(panel.GetCapturingElement(PointerId.mousePointerId) is VisualElement held) || held.panel != panel) return false;
            held.ReleasePointer(PointerId.mousePointerId);
            return true;
        }

        private static string FormatScale(double s)
            => s >= 1000 ? (s / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : s.ToString("0.##", CultureInfo.InvariantCulture);

        // ── binding ──────────────────────────────────────────────────────────
        // A refresh updates the panels in place: the rows, tiles and headers made once are kept and given the new texts,
        // colours and bars; a row is added, removed or remade only when the number or the kind of the rows changes.
        // Rebuilding every panel at every refresh relaid out and repainted the whole interface (frames of 20–40 ms every
        // half second).

        private void BindEmpty()
        {
            foreach (var v in tileViews) v.Root.RemoveFromHierarchy();
            tileViews.Clear();
            kpis.Clear();
            var flow = Parts(flowPanel);
            SetListHeight(flow, 0);
            TrimRows(flow.List, 0);
            SetHeader(flow.Header, "Flow · bottlenecks", "", null);
            SetEmpty(flow, "Run the model to see its stations ranked by how much they constrain the flow.");
            SetNote(flow, null, null);
            var queues = Parts(queuePanel);
            SetListHeight(queues, 0);
            TrimRows(queues.List, 0);
            SetHeader(queues.Header, "Queues · WIP", "", null);
            SetEmpty(queues, "Buffers and lists, fullest first, once the model runs.");
            BindLegend(null);
        }

        // ── the side panels' lists: a few rows shown, the others a wheel away ─

        /// <summary>The rows the side panels list (the profile's rows are those shown at once; the others scroll).</summary>
        public const int ListedRows = 30;

        // a panel's header: its title, a count and a note on the right (the last two only when they say something)
        private sealed class HeaderParts
        {
            public VisualElement Root;
            public Label Title, Count, Right;
        }

        // a side panel's parts: its header and an empty-state text, its rows (a list that scrolls: wheel, thin scrollbar)
        // and the note that follows them
        private sealed class PanelParts
        {
            public VisualElement Head, Foot;
            public ScrollView List;
            public HeaderParts Header;
            public Label Empty;
            public VisualElement Note;
            public Label NoteTitle, NoteText;
            public float ListHeight = -1;
        }

        private static PanelParts Parts(VisualElement panel)
        {
            if (panel.userData is PanelParts p && p.List.parent == panel) return p;
            panel.Clear();
            p = new PanelParts
            {
                Head = new VisualElement { pickingMode = PickingMode.Ignore },
                List = new ScrollView(ScrollViewMode.Vertical) { name = panel.name + "-rows" },
                Foot = new VisualElement { pickingMode = PickingMode.Ignore },
                Header = NewHeader(),
            };
            p.List.AddToClassList("sl-list");
            p.List.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            p.List.verticalScrollerVisibility = ScrollerVisibility.Auto;
            p.Head.Add(p.Header.Root);
            panel.Add(p.Head); panel.Add(p.List); panel.Add(p.Foot);
            panel.userData = p;
            return p;
        }

        private static HeaderParts NewHeader()
        {
            var h = new HeaderParts { Root = new VisualElement { pickingMode = PickingMode.Ignore } };
            h.Root.AddToClassList("sl-sh");
            h.Title = Text("", "sl-sh__title");
            h.Count = Text("", "sl-sh__count");
            h.Right = Text("", "sl-sh__right");
            h.Root.Add(h.Title);
            return h;
        }

        private static void SetHeader(HeaderParts h, string title, string count, string right)
        {
            SetText(h.Title, title);
            SetText(h.Count, count ?? "");
            SetText(h.Right, right ?? "");
            Keep(h.Root, h.Title, string.IsNullOrEmpty(count) ? null : h.Count, string.IsNullOrEmpty(right) ? null : h.Right);
        }

        // the list as tall as `visible` rows (the others scroll)
        private void SetListHeight(PanelParts p, int visible)
        {
            float height = HudLayout.ListHeight(visible, profile.density);
            if (height == p.ListHeight) return;
            p.ListHeight = height;
            p.List.style.maxHeight = height;
        }

        // the text an empty panel shows under its header (none: removed)
        private static void SetEmpty(PanelParts p, string text)
        {
            if (text != null && p.Empty == null) p.Empty = Text("", "sl-empty");
            if (text != null) SetText(p.Empty, text);
            Keep(p.Head, p.Header.Root, text != null ? p.Empty : null);
        }

        // the note under the rows (the likely bottleneck; none: removed)
        private static void SetNote(PanelParts p, string title, string text)
        {
            if (title != null && p.Note == null)
            {
                p.Note = new VisualElement { pickingMode = PickingMode.Ignore };
                p.Note.AddToClassList("sl-note");
                p.NoteTitle = Text("", "sl-note__title");
                p.NoteText = Text("", "sl-dim2");
                p.Note.Add(p.NoteTitle);
                p.Note.Add(p.NoteText);
            }
            if (title != null) { SetText(p.NoteTitle, title); SetText(p.NoteText, text ?? ""); }
            Keep(p.Foot, title != null ? p.Note : null);
        }

        private static void SetText(Label l, string text)
        {
            if (l.text != text) l.text = text;
        }

        // makes `parent`'s children exactly the non-null `wanted`, in that order; the tree is touched only when they differ
        private static void Keep(VisualElement parent, params VisualElement[] wanted)
        {
            int i = 0;
            bool same = true;
            foreach (var w in wanted)
            {
                if (w == null) continue;
                if (i >= parent.childCount || parent[i] != w) { same = false; break; }
                i++;
            }
            if (same && i == parent.childCount) return;
            parent.Clear();
            foreach (var w in wanted) if (w != null) parent.Add(w);
        }

        // a row of a panel's list, kept from one refresh to the next: what it shows now and its parts
        private sealed class HudRow
        {
            public string Kind, Key;
            public VisualElement Root, Dot;
            public Label Name, Value, Value2, Mark, Caret;
            public SegmentBar Segments;
            public FillBar Fill;
            public Element Member;
            public bool Selectable;
        }

        // the row at `index` of `list`, of `kind`: the one there when it is of that kind, else a new one put in its place
        private static HudRow RowAt(VisualElement list, int index, string kind, System.Func<HudRow> make)
        {
            if (index < list.childCount && list[index].userData is HudRow r && r.Kind == kind) return r;
            var made = make();
            made.Kind = kind;
            made.Root.userData = made;
            if (index < list.childCount) list.RemoveAt(index);
            list.Insert(index, made.Root);
            return made;
        }

        // the row now shows `key`: the element the mouse rests on follows the row it rests on (rows re-rank under a still
        // pointer)
        private void SetKey(HudRow r, string key)
        {
            if (r.Key == key) return;
            if (r.Key != null && hoverName == r.Key) hoverName = key;
            r.Key = key;
        }

        // the rows past `count` removed
        private static void TrimRows(VisualElement list, int count)
        {
            while (list.childCount > count) list.RemoveAt(list.childCount - 1);
        }

        private static VisualElement Dot()
        {
            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.AddToClassList("sl-row__dot");
            return dot;
        }

        private static VisualElement Spacer()
        {
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            return spacer;
        }

        private void Bind(LiveSummary s)
        {
            if (root == null) return;
            TakeKind(s);
            BindTiles(s);
            BindFlow(s);
            BindQueues(s);
            BindTeams(s);
            BindDowntime(s);
            ShowTeamsAndDowntime();
            BindLegend(s);
        }

        private VisualElement Header(string title, string count, string right = null)
        {
            var h = NewHeader();
            SetHeader(h, title, count, right);
            return h.Root;
        }

        private static string StatusText(KpiStatus s) => s == KpiStatus.Good ? "● On target" : s == KpiStatus.Warn ? "▲ Near target" : s == KpiStatus.Bad ? "▲ Off target" : "";

        // a KPI tile of the strip, kept from one refresh to the next
        private sealed class TileView
        {
            public VisualElement Root, Row, Left, Value;
            public Label Label, Status, Num, Unit, Trend, Target;
            public Sparkline Spark;
            public string Name = "";
        }

        private readonly List<TileView> tileViews = new List<TileView>();
        private readonly List<VisualElement> tileItems = new List<VisualElement>();   // the tiles that can be dragged now
        private VisualElement moreTile;
        private Label moreCount, moreText;

        private TileView NewTile()
        {
            var v = new TileView { Root = Box("tile") };
            v.Root.AddToClassList("sl-tile");
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("sl-tile__head");
            v.Label = Text("", "sl-tile__label");
            v.Status = Text("", "sl-tile__status");
            head.Add(v.Label);
            head.Add(v.Status);
            v.Root.Add(head);
            v.Row = new VisualElement { pickingMode = PickingMode.Ignore };
            v.Row.AddToClassList("sl-tile__row");
            v.Left = new VisualElement { pickingMode = PickingMode.Ignore };
            v.Value = new VisualElement { pickingMode = PickingMode.Ignore };
            v.Value.AddToClassList("sl-tile__value");
            v.Num = Text("", "sl-tile__num");
            v.Unit = Text("", "sl-tile__unit");
            v.Trend = Text("", "sl-tile__trend");
            v.Target = Text("", "sl-tile__target");
            v.Spark = new Sparkline();
            v.Value.Add(v.Num);
            v.Left.Add(v.Value);
            v.Row.Add(v.Left);
            v.Root.Add(v.Row);
            // a tile of the default strip (no name: the likely bottleneck) is not dropped anywhere
            if (!ForVideo) RegisterReorder(v.Root, v.Root, tileItems, true, i => { if (v.Name.Length > 0) MoveKpi(v.Name, i); });
            tileViews.Add(v);
            return v;
        }

        private void BindTiles(LiveSummary s)
        {
            var theme = Theme;
            int n = 0;
            tileItems.Clear();
            foreach (var t in s.Tiles)
            {
                if (t.Label == "Likely bottleneck" && t.Name.Length == 0 && !ShowsBottleneck) continue;   // a default tile
                var v = n < tileViews.Count ? tileViews[n] : NewTile();
                n++;
                Color c = t.Colour >= 0 ? HudColors.Rgb(t.Colour) : t.Status == KpiStatus.None ? HudColors.Of(theme["line-2"]) : HudColors.Status(theme, t.Status);
                v.Root.style.borderLeftColor = c;
                SetText(v.Label, t.Label);
                SetText(v.Status, StatusText(t.Status));
                v.Status.style.color = c;
                SetText(v.Num, t.Text);
                v.Num.EnableInClassList("sl-dim", t.WarmingUp);   // "warming up": no value before the statistics are reset
                SetText(v.Unit, t.Unit ?? "");
                bool trend = t.TrendKind != KpiTrend.None && t.Direction != 0;
                SetText(v.Trend, t.Direction > 0 ? "↑" : "↓");
                Keep(v.Value, v.Num, string.IsNullOrEmpty(t.Unit) ? null : v.Unit, trend ? v.Trend : null);
                bool target = t.TargetText.Length > 0;
                SetText(v.Target, target ? "Target " + t.TargetText + (t.Unit.Length > 0 ? " " + t.Unit : "") : "");
                Keep(v.Left, v.Value, target ? v.Target : null);
                bool spark = t.TrendKind == KpiTrend.Sparkline && t.Trend.Count >= 2;
                if (spark) v.Spark.Set(t.Trend, t.Target, t.Status == KpiStatus.None ? HudColors.Of(theme.Accent) : c, HudColors.Of(theme["text-3"]));
                Keep(v.Row, v.Left, spark ? v.Spark : null);
                v.Root.tooltip = t.Name + (ForVideo || t.Name.Length == 0 ? "" : "\nDrag it to move it on the strip");
                v.Name = t.Name;
                if (!ForVideo && t.Name.Length > 0) tileItems.Add(v.Root);
            }
            while (tileViews.Count > n) { tileViews[tileViews.Count - 1].Root.RemoveFromHierarchy(); tileViews.RemoveAt(tileViews.Count - 1); }
            // the strip's end: the chooser of its KPIs (how many more there are when some are not on it)
            if (moreTile == null)
            {
                moreTile = Box("more");
                moreTile.AddToClassList("sl-more");
                moreTile.AddToClassList("sl-clickable");
                moreCount = Text("", "sl-strong");
                moreText = Text("", "sl-dim");
                moreTile.Add(moreCount);
                moreTile.Add(moreText);
                moreTile.tooltip = "Choose the strip's KPIs and their order (every KPI with its value, target and status)";
                moreTile.RegisterCallback<ClickEvent>(_ => OpenMenu(BuildKpiMenu));
            }
            SetText(moreCount, s.MoreTiles.Count > 0 ? "+" + s.MoreTiles.Count : "⋯");
            SetText(moreText, s.MoreTiles.Count > 0 ? "more" : "KPIs");
            var strip = new List<VisualElement>(tileViews.Count + 1);
            foreach (var v in tileViews) strip.Add(v.Root);
            if (!ForVideo || s.MoreTiles.Count > 0) strip.Add(moreTile);
            Keep(kpis, strip.ToArray());
            if (openMenu == (System.Action<VisualElement>)BuildKpiMenu && kpiDrag == null) RefreshMenus();   // the open list follows the run
        }

        // ── choosing the strip's KPIs (HudProfile.pinnedKpis: the strip is the pinned KPIs, in their order) ──

        private VisualElement kpiDrag;   // the row or tile being dragged (no rebuild meanwhile)

        // the strip's KPIs as shown now (the start of a first choice)
        private List<string> StripNames()
        {
            var names = new List<string>();
            if (profile.pinnedKpis.Count > 0) { names.AddRange(profile.pinnedKpis); return names; }   // the choice, not a stale summary
            if (Summary != null) foreach (var t in Summary.Tiles) if (!string.IsNullOrEmpty(t.Name)) names.Add(t.Name);
            return names;
        }

        // a choice changed: kept in the profile (Customize ▸ Keep in the scene keeps it), the strip rebuilt at the next refresh
        private void KpiChoiceChanged()
        {
            nextRefresh = 0;
            RefreshMenus();
        }

        /// <summary>Opens (or closes) the KPI chooser (what the strip's last tile does): every KPI with its value, target and
        /// status; a switch puts one on the strip or takes it off, the handle (or a tile on the strip) drags it to its place.</summary>
        public void OpenKpis() => OpenMenu(BuildKpiMenu);

        /// <summary>True when <paramref name="kpi"/> is on the strip now: by the choice when there is one, else as the strip
        /// shows it (the chooser's switches read it, so one click always toggles, from the automatic strip too).</summary>
        public bool KpiOnStrip(string kpi) => profile.pinnedKpis.Count > 0 ? profile.IsPinned(kpi) : StripNames().Contains(kpi);

        /// <summary>Puts a KPI on the strip or takes it off (the chooser's switch).</summary>
        public void SetKpiOnStrip(string kpi, bool on)
        {
            if (on) profile.PinKpi(kpi, StripNames()); else profile.UnpinKpi(kpi, StripNames());
            KpiChoiceChanged();
        }

        /// <summary>Moves a KPI to a place on the strip (a drop in the chooser or on the strip).</summary>
        public void MoveKpi(string kpi, int index)
        {
            profile.MoveKpi(kpi, index, StripNames());
            KpiChoiceChanged();
        }

        private void BuildKpiMenu(VisualElement m)
        {
            m.Add(Text("KPIs on the strip", "sl-menu__title"));
            var s = Summary;
            if (s == null) { m.Add(Text("Run the model to see its KPIs.", "sl-dim")); return; }
            m.Add(Text(profile.pinnedKpis.Count > 0
                ? "Your choice, in this order: switch a KPI on or off, drag ⋮⋮ (or a tile on the strip) to move it. Keep in the scene keeps it."
                : "Chosen automatically. Switch a KPI on or off, or drag ⋮⋮ to reorder, to choose them yourself.", "sl-dim"));
            var theme = Theme;
            var stripRows = new List<VisualElement>();
            // the sections follow the choice now (the profile), not the last summary: a switch shows at once, and the next
            // click toggles from what it shows
            var all = new List<KpiTile>();
            foreach (var list in new[] { s.Tiles, s.MoreTiles })
                foreach (var t in list)
                    if (!(t.Label == "Likely bottleneck" && t.Name.Length == 0 && !ShowsBottleneck)) all.Add(t);   // as in the strip
            var onList = new List<KpiTile>();
            if (profile.pinnedKpis.Count > 0)
                foreach (string p in profile.pinnedKpis) { var t = all.Find(x => x.Name == p); if (t != null) onList.Add(t); }
            else onList.AddRange(s.Tiles.Where(t => all.Contains(t)));
            var offList = all.Where(t => !onList.Contains(t)).ToList();
            foreach (var list in new[] { onList, offList })
            {
                bool onStrip = list == onList;
                if (!onStrip && list.Count > 0) m.Add(Text("Not on the strip", "sl-menu__title"));
                foreach (var t in list)
                {
                    string name = t.Name;
                    var row = new VisualElement { tooltip = t.Name };
                    row.AddToClassList("sl-kpirow");
                    Color c = t.Status == KpiStatus.None ? HudColors.Of(theme["line-2"]) : HudColors.Status(theme, t.Status);
                    row.style.borderLeftColor = c;
                    var head = new VisualElement { pickingMode = PickingMode.Ignore };
                    head.AddToClassList("sl-kpirow__head");
                    if (onStrip && name.Length > 0)
                    {
                        var handle = Text("⋮⋮", "sl-kpirow__handle");
                        handle.pickingMode = PickingMode.Position;
                        handle.tooltip = "Drag to move it on the strip";
                        RegisterReorder(handle, row, stripRows, false, i => MoveKpi(name, i));
                        head.Add(handle);
                        stripRows.Add(row);
                    }
                    head.Add(Text(t.Label, "sl-kpirow__label"));
                    head.Add(Text(t.Text + (string.IsNullOrEmpty(t.Unit) ? "" : " " + t.Unit), "sl-kpirow__value"));
                    if (name.Length > 0)
                        head.Add(ButtonLabel(onStrip ? "On" : "Off", () => SetKpiOnStrip(name, !KpiOnStrip(name)), "sl-btn",
                                             onStrip ? "Take it off the strip" : "Put it on the strip").WithClassIf("sl-btn--on", onStrip));
                    row.Add(head);
                    string target = t.TargetText.Length > 0 ? "Target " + t.TargetText + (t.Unit.Length > 0 ? " " + t.Unit : "") : "";
                    string status = StatusText(t.Status);
                    if (target.Length > 0 || status.Length > 0)
                    {
                        var sub = Text(target + (target.Length > 0 && status.Length > 0 ? " · " : "") + status, "sl-dim");
                        if (status.Length > 0) sub.style.color = c;
                        row.Add(sub);
                    }
                    m.Add(row);
                }
            }
            if (profile.pinnedKpis.Count > 0)
                m.Add(ButtonLabel("Automatic", () => { profile.ClearKpiChoice(); KpiChoiceChanged(); }, "sl-ghost",
                                  "Forget the choice: the strip picks its KPIs again"));
            if (KeepProfile != null && profile.pinnedKpis.Count > 0)
            {
                // the choice is part of the profile: kept with the rest of Customize
                m.Add(ButtonLabel("Keep in the scene", () => { KeepProfile(this); keptNote = true; RefreshMenus(); }, "sl-ghost",
                                  "Write this choice (and the other HUD settings) into the scene's HUD when Play ends"));
                if (keptNote) m.Add(Text("Kept: written into the scene when Play ends.", "sl-dim"));
            }
        }

        // Drag to reorder: a press on `handle` drags `item` among `items` (vertically, or horizontally for the strip's tiles);
        // a release over another item drops it at that item's place. Short presses are clicks, never drops.
        private void RegisterReorder(VisualElement handle, VisualElement item, List<VisualElement> items, bool horizontal, System.Action<int> drop)
        {
            Vector2 start = default;
            bool moved = false;
            handle.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                start = e.position; moved = false;
                kpiDrag = item;
                handle.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            handle.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (kpiDrag != item || !handle.HasPointerCapture(e.pointerId)) return;
                if (!moved && ((Vector2)e.position - start).sqrMagnitude < 36f) return;
                moved = true;
                item.AddToClassList("sl-drag");
                int target = HudLayout.DropIndex(Centres(items, horizontal), horizontal ? e.position.x : e.position.y);
                for (int i = 0; i < items.Count; i++) items[i].EnableInClassList("sl-drop", i == target && items[i] != item);
                e.StopPropagation();
            });
            handle.RegisterCallback<PointerUpEvent>(e =>
            {
                if (handle.HasPointerCapture(e.pointerId)) handle.ReleasePointer(e.pointerId);   // always: never a capture left behind
                if (kpiDrag != item) return;
                kpiDrag = null;
                foreach (var it in items) { it.RemoveFromClassList("sl-drop"); it.RemoveFromClassList("sl-drag"); }
                if (moved)
                {
                    e.StopPropagation();
                    drop(HudLayout.DropIndex(Centres(items, horizontal), horizontal ? e.position.x : e.position.y));
                }
            });
            handle.RegisterCallback<PointerCaptureOutEvent>(_ => { if (kpiDrag == item) kpiDrag = null; });
        }

        private static float[] Centres(List<VisualElement> items, bool horizontal)
        {
            var c = new float[items.Count];
            for (int i = 0; i < items.Count; i++) c[i] = horizontal ? items[i].worldBound.center.x : items[i].worldBound.center.y;
            return c;
        }

        private void BindFlow(LiveSummary s)
        {
            var parts = Parts(flowPanel);
            SetListHeight(parts, profile.topStations);
            int shown = 0;
            foreach (var a in s.Areas) shown += a.Rows.Count;
            string count = s.StationCount == 0 ? "" : shown < s.StationCount ? $"top {shown} of {s.StationCount}" : s.StationCount.ToString(CultureInfo.InvariantCulture);
            SetHeader(parts.Header, ShowsBottleneck ? "Flow · bottlenecks" : "Stations", count, "busy share");
            var list = parts.List;
            if (s.StationCount == 0)
            {
                SetEmpty(parts, "No stations in this model.");
                TrimRows(list, 0);
                SetNote(parts, null, null);
                return;
            }
            SetEmpty(parts, null);
            var theme = Theme;
            string selected = SelectedName();
            int index = 0;
            foreach (var area in s.Areas)
            {
                if (area.Name.Length > 0)
                {
                    var head = RowAt(list, index++, "area", MakeAreaRow);
                    SetText(head.Name, area.Name.ToUpperInvariant());
                    SetText(head.Value, (area.Utilization * 100).ToString("0", CultureInfo.InvariantCulture) + " % busy" +
                                        (area.DownNow > 0 ? $" · {area.DownNow} down" : ""));
                }
                foreach (var st in area.Rows)
                {
                    var row = RowAt(list, index++, "station", MakeStationRow);
                    SetKey(row, st.Name);
                    row.Root.tooltip = st.Type;
                    row.Root.EnableInClassList("sl-row--sel", st.Name == selected);
                    string dotState = st.StateNow.Length > 0 ? st.StateNow : st.States.Count > 0 ? st.States[0].State : "IDLE";
                    row.Dot.style.backgroundColor = HudColors.State(dotState);
                    SetText(row.Name, st.Name);
                    var segs = new List<(float, Color)>();
                    foreach (var share in st.States) segs.Add(((float)share.Share, HudColors.State(share.State)));
                    row.Segments.Set(segs, HudColors.Of(theme["track"]));
                    SetText(row.Value, (st.Utilization * 100).ToString("0", CultureInfo.InvariantCulture) + " %");
                    Keep(row.Root, row.Dot, row.Name, row.Segments, row.Value, st.IsBottleneck && ShowsBottleneck ? row.Mark : null);
                }
            }
            TrimRows(list, index);
            bool note = s.Bottleneck != null && ShowsBottleneck;
            SetNote(parts, note ? "Likely bottleneck: " + s.Bottleneck.Name : null, note ? s.BottleneckReason : null);
        }

        private HudRow MakeAreaRow()
        {
            var r = new HudRow { Root = new VisualElement { pickingMode = PickingMode.Ignore } };
            r.Root.AddToClassList("sl-area");
            r.Name = Text("", "sl-area__name");
            r.Value = Text("", "sl-area__roll");
            r.Root.Add(r.Name);
            r.Root.Add(r.Value);
            return r;
        }

        private HudRow MakeStationRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-row");
            r.Root.RegisterCallback<ClickEvent>(_ => SelectElement(r.Key));
            // the row and its element in the view, linked: the badge rings while the mouse is on the row
            r.Root.RegisterCallback<PointerEnterEvent>(_ => hoverName = r.Key);
            r.Root.RegisterCallback<PointerLeaveEvent>(_ => { if (hoverName == r.Key) hoverName = null; });
            r.Dot = Dot();
            r.Name = Text("", "sl-row__name");
            r.Segments = new SegmentBar();
            r.Segments.AddToClassList("sl-row__bar");
            r.Value = Text("", "sl-row__val");
            r.Mark = Text("!", "sl-bn");
            r.Root.Add(r.Dot); r.Root.Add(r.Name); r.Root.Add(r.Segments); r.Root.Add(r.Value);
            return r;
        }

        private void BindQueues(LiveSummary s)
        {
            var parts = Parts(queuePanel);
            SetListHeight(parts, profile.topQueues);
            string count = s.QueueCount == 0 ? "" : (s.Queues.Count < s.QueueCount ? $"{s.Queues.Count} of {s.QueueCount}" : s.QueueCount.ToString(CultureInfo.InvariantCulture)) + " · fullest first";
            SetHeader(parts.Header, "Queues · WIP", count, "now / cap");
            var list = parts.List;
            if (s.QueueCount == 0)
            {
                SetEmpty(parts, "No buffers or lists in this model.");
                TrimRows(list, 0);
                return;
            }
            SetEmpty(parts, null);
            var theme = Theme;
            int index = 0;
            foreach (var q in s.Queues)
            {
                var row = RowAt(list, index++, "queue", MakeQueueRow);
                SetKey(row, q.Name);
                row.Selectable = q.Type != "List";
                row.Root.tooltip = q.Type + (double.IsNaN(q.WaitAvg) ? "" : " · mean wait " + KpiDisplay.FormatNumber(q.WaitAvg, ""));
                SetText(row.Name, q.Name);
                Color fill = q.Fill >= 0.9 ? HudColors.Of(theme["bad"]) : q.Fill >= 0.75 ? HudColors.Of(theme["warn"]) : HudColors.Of(theme.Accent);
                double denom = !double.IsNaN(q.Capacity) ? q.Capacity : q.ContentMax;
                float mark = denom > 0 ? (float)(q.ContentMax / denom) : -1;
                row.Fill.Set((float)q.Fill, mark, fill, HudColors.Of(theme["track"]), HudColors.Of(theme["text-2"]));
                SetText(row.Value, KpiDisplay.FormatNumber(q.Content, "N0") + " / " +
                                   (double.IsNaN(q.Capacity) ? "max " + KpiDisplay.FormatNumber(q.ContentMax, "N0") : KpiDisplay.FormatNumber(q.Capacity, "N0")));
            }
            TrimRows(list, index);
        }

        private HudRow MakeQueueRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-row");
            // a list is no scene object: its row selects nothing
            r.Root.RegisterCallback<ClickEvent>(_ => { if (r.Selectable) SelectElement(r.Key); });
            r.Root.RegisterCallback<PointerEnterEvent>(_ => { if (r.Selectable) hoverName = r.Key; });
            r.Root.RegisterCallback<PointerLeaveEvent>(_ => { if (hoverName == r.Key) hoverName = null; });
            r.Name = Text("", "sl-row__name", "sl-row__name--wide");
            r.Fill = new FillBar();
            r.Fill.AddToClassList("sl-row__bar");
            r.Value = Text("", "sl-row__val", "sl-row__val--wide");
            r.Root.Add(r.Name); r.Root.Add(r.Fill); r.Root.Add(r.Value);
            return r;
        }

        /// <summary>The rows the Teams panel shows at once (teams and the members of those opened); the others scroll.</summary>
        public const int TeamRowsShown = 6;
        private readonly HashSet<string> openTeams = new HashSet<string>();

        private void BindTeams(LiveSummary s)
        {
            var parts = Parts(teamPanel);
            SetListHeight(parts, TeamRowsShown);
            SetHeader(parts.Header, "Teams", s.Teams.Count.ToString(CultureInfo.InvariantCulture), "util · waiting");
            var list = parts.List;
            var theme = Theme;
            string shownTeam = inspector != null ? inspector.CurrentTeam : null;
            var shownElement = inspector != null ? inspector.Current : null;
            int index = 0;
            foreach (var t in s.Teams)
            {
                var row = RowAt(list, index++, "team", MakeTeamRow);
                row.Key = t.Name;
                row.Root.tooltip = $"{t.Members} members" + (double.IsNaN(t.RequestWaitAvg) ? "" : " · mean wait " + KpiDisplay.FormatNumber(t.RequestWaitAvg, "")) +
                                   " · click: the team's statistics";
                row.Root.EnableInClassList("sl-row--sel", t.Name == shownTeam);
                // its members, listed under it on demand (each opens its own statistics)
                bool open = openTeams.Contains(t.Name);
                SetText(row.Caret, open ? "▾" : "▸");
                row.Caret.tooltip = open ? "Hide its members" : "List its members";
                SetText(row.Name, t.Name);
                var segs = new List<(float, Color)>();
                if (t.MemberStates.Count > 0) foreach (string m in t.MemberStates) segs.Add((1f / t.MemberStates.Count, HudColors.State(m)));
                else foreach (var share in t.States) segs.Add(((float)share.Share, HudColors.State(share.State)));
                row.Segments.Set(segs, HudColors.Of(theme["track"]));
                SetText(row.Value, (t.Utilization * 100).ToString("0", CultureInfo.InvariantCulture) + " %");
                SetText(row.Value2, t.Waiting >= 0 ? t.Waiting + " req" : "");
                bool warn = t.Waiting > 0 && t.Waiting >= System.Math.Max(1, t.Members);
                row.Value2.style.color = warn ? new StyleColor(HudColors.Of(theme["warn"])) : new StyleColor(StyleKeyword.Null);
                if (!open) continue;
                foreach (var m in TeamMembers(t.Name))
                {
                    var mrow = RowAt(list, index++, "member", MakeMemberRow);
                    string state = m.CurrentState.Name;
                    mrow.Member = m;
                    mrow.Root.tooltip = InspectorPalette.StateText(state) + " · click: its statistics";
                    mrow.Root.EnableInClassList("sl-row--sel", ReferenceEquals(m, shownElement));
                    mrow.Dot.style.backgroundColor = HudColors.State(state);
                    SetText(mrow.Name, m.Name);
                    SetText(mrow.Value, (m.Utilization * 100).ToString("0", CultureInfo.InvariantCulture) + " %");
                }
            }
            TrimRows(list, index);
        }

        private HudRow MakeTeamRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-row");
            r.Root.RegisterCallback<ClickEvent>(_ => OpenTeam(r.Key));
            r.Caret = ButtonLabel("▸", () => { if (!openTeams.Remove(r.Key)) openTeams.Add(r.Key); if (Summary != null) BindTeams(Summary); }, "sl-caret");
            r.Caret.RegisterCallback<ClickEvent>(e => e.StopPropagation());   // not the team's statistics
            r.Name = Text("", "sl-row__name", "sl-row__name--wide");
            r.Segments = new SegmentBar(2);
            r.Segments.AddToClassList("sl-row__bar");
            r.Value = Text("", "sl-row__val");
            r.Value2 = Text("", "sl-row__val");
            r.Root.Add(r.Caret); r.Root.Add(r.Name); r.Root.Add(r.Segments); r.Root.Add(r.Value); r.Root.Add(r.Value2);
            return r;
        }

        private HudRow MakeMemberRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-row");
            r.Root.AddToClassList("sl-row--member");
            r.Root.RegisterCallback<ClickEvent>(_ => OpenMember(r.Member));
            r.Dot = Dot();
            r.Name = Text("", "sl-row__name", "sl-row__name--wide");
            r.Value = Text("", "sl-row__val");
            r.Root.Add(r.Dot); r.Root.Add(r.Name); r.Root.Add(Spacer()); r.Root.Add(r.Value);
            return r;
        }

        // the run's members of a team (none outside a run or for a headless run's results)
        private IReadOnlyList<SimuLean.Resources.TaskExecutor> TeamMembers(string team)
        {
            var d = simClock == null || simClock.clock == null || showingHeadless ? null : simClock.clock.Context.FindTeam(team);
            return d != null ? d.Members : System.Array.Empty<SimuLean.Resources.TaskExecutor>();
        }

        /// <summary>Opens a resource team's statistics in the inspector (a click on its row in the Teams panel).</summary>
        public void OpenTeam(string team)
        {
            if (inspector == null) inspector = UnityCompat.FindAny<ElementInspector>();
            if (inspector == null || string.IsNullOrEmpty(team)) return;
            if (cameraController != null && cameraController.Selected != null) cameraController.Select(null);
            inspector.ShowTeam(team);
            if (Summary != null) Bind(Summary);
        }

        /// <summary>Opens a team member's statistics in the inspector (a click on its row): selected in the view, as a click
        /// on it would.</summary>
        public void OpenMember(Element member)
        {
            if (member == null) return;
            if (inspector == null) inspector = UnityCompat.FindAny<ElementInspector>();
            var go = member.vElement is Component c && c != null ? c.gameObject : null;
            if (cameraController != null && go != null) cameraController.Select(go);
            if (inspector != null && inspector.Current != member) inspector.Show(member, go);
            if (Summary != null) Bind(Summary);
        }

        private HeaderParts downtimeHeader;

        private void BindDowntime(LiveSummary s)
        {
            if (downtimeHeader == null || downtimeHeader.Root.parent != downtimePanel)
            {
                downtimePanel.Clear();
                downtimeHeader = NewHeader();
                downtimePanel.Add(downtimeHeader.Root);
            }
            double stops = 0;
            foreach (var d in s.Downtimes) stops += d.Stops;
            SetHeader(downtimeHeader, "Downtime", KpiDisplay.FormatNumber(stops, "N0") + (stops == 1 ? " stop" : " stops"), s.ActiveStops.Count > 0 ? s.ActiveStops.Count + " down now" : "");
            double now = s.Clock.Time;
            int index = 1;   // after the header
            foreach (var a in s.ActiveStops)
            {
                var stop = RowAt(downtimePanel, index++, "stop", MakeStopRow);
                stop.Key = a.Element;
                stop.Root.tooltip = StateName(a.State);
                stop.Dot.style.backgroundColor = HudColors.State(a.State);
                SetText(stop.Name, a.Element);
                SetText(stop.Value, StateName(a.State).ToLowerInvariant());
                // a stop that began before the warm-up: its state tracker restarted there
                bool sinceWarmup = s.Clock.WarmupTime > 0 && a.Since <= s.Clock.WarmupTime;
                SetText(stop.Value2, (sinceWarmup ? "since warm-up, " : "for ") + DurationText(System.Math.Max(0, now - a.Since)));
            }
            var rows = new List<DowntimeRow>(s.Downtimes);
            rows.Sort((x, y) => y.DowntimeTotal.CompareTo(x.DowntimeTotal));
            int shown = 0;
            foreach (var d in rows)
            {
                if (shown++ >= 4) break;
                // a generator on several machines has one row per machine: the machine names it (the generator in the tooltip)
                string generator = d.Name.Contains("@") ? d.Name.Substring(0, d.Name.IndexOf('@')) : d.Name;
                var row = RowAt(downtimePanel, index++, "downtime", MakeDowntimeRow);
                row.Root.tooltip = generator.Replace('_', ' ') + " · " + d.Kind;
                SetText(row.Name, d.Target.Length > 0 ? d.Target : generator);
                SetText(row.Value, KpiDisplay.FormatNumber(d.Stops, "N0") + (d.Stops == 1 ? " stop" : " stops"));
                SetText(row.Value2, DurationText(d.DowntimeTotal));
            }
            if (rows.Count > 4)
            {
                var more = RowAt(downtimePanel, index++, "more", () => new HudRow { Root = Text("", "sl-dim") });
                SetText((Label)more.Root, $"+{rows.Count - 4} more");
            }
            TrimRows(downtimePanel, index);
        }

        private HudRow MakeStopRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-stop");
            r.Root.RegisterCallback<ClickEvent>(_ => SelectElement(r.Key));
            r.Dot = Dot();
            r.Name = Text("", "sl-strong");
            r.Value = Text("", "sl-stop__what");
            r.Value2 = Text("", "sl-stop__since");
            r.Root.Add(r.Dot); r.Root.Add(r.Name); r.Root.Add(r.Value); r.Root.Add(r.Value2);
            return r;
        }

        private HudRow MakeDowntimeRow()
        {
            var r = new HudRow { Root = new VisualElement() };
            r.Root.AddToClassList("sl-row");
            r.Name = Text("", "sl-row__name", "sl-row__name--wide");
            r.Value = Text("", "sl-row__val", "sl-row__val--wide");
            r.Value2 = Text("", "sl-row__val", "sl-row__val--wide");
            r.Root.Add(r.Name); r.Root.Add(Spacer()); r.Root.Add(r.Value); r.Root.Add(r.Value2);
            return r;
        }

        private string boundLegend;

        private void BindLegend(LiveSummary s)
        {
            IReadOnlyList<string> states = s != null && s.LegendStates.Count > 0 ? s.LegendStates : UiTokens.CoreStates;
            bool bottleneck = s?.Bottleneck != null && ShowsBottleneck;
            // what the legend shows, as one key: it is built again only when that changes (a theme, a heat map, a state)
            string key = string.Join("|", states) + "|" + bottleneck + "|" + profile.theme + "|" + HeatLegendKey();
            if (key == boundLegend && legend.childCount > 0) return;
            boundLegend = key;
            legend.Clear();
            legend.Add(Text("STATES", "sl-legend__title"));
            foreach (string st in states)
            {
                var k = new VisualElement { pickingMode = PickingMode.Ignore };
                k.AddToClassList("sl-legend__key");
                var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                sw.AddToClassList("sl-swatch");
                sw.style.backgroundColor = HudColors.State(st);
                k.Add(sw);
                k.Add(Text(StateName(st)));
                legend.Add(k);
            }
            if (bottleneck)
            {
                var k = Text("! Likely bottleneck", "sl-legend__key", "sl-strong");
                k.style.color = HudColors.Of(Theme["next"]);
                legend.Add(k);
            }
            HeatLegend(legend);
        }

        /// <summary>A state's name as people read it: <c>WAITING_FOR_REPAIR</c> → "Waiting for repair".</summary>
        public static string StateName(string state)
        {
            if (string.IsNullOrEmpty(state)) return "";
            string s = state.Replace('_', ' ').ToLowerInvariant();
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        // ── menus and help ───────────────────────────────────────────────────

        private System.Action<VisualElement> openMenu;
        private bool keptNote;

        private void OpenMenu(System.Action<VisualElement> build)
        {
            if (menu.style.display == DisplayStyle.Flex && openMenu == build) { menu.style.display = DisplayStyle.None; openMenu = null; return; }
            openMenu = build;
            help.style.display = DisplayStyle.None;
            menu.style.width = build == (System.Action<VisualElement>)BuildRunMenu ? 440 : 300;
            menuBody.Clear();
            build(menuBody);
            menuBody.scrollOffset = Vector2.zero;
            FitPopovers();
            menu.style.display = DisplayStyle.Flex;
        }

        // a menu ends above the screen's bottom (its body scrolls beyond): from the panel's own height
        private void FitPopovers()
        {
            float h = root != null ? root.layout.height : float.NaN;
            if (menu == null || float.IsNaN(h) || h <= 0) return;
            menu.style.maxHeight = HudLayout.PopoverMaxHeight(h);
        }

        /// <summary>True while a menu or the help is open (they share the right side with the selection drawer).</summary>
        public bool PopoverIsOpen => (menu != null && menu.style.display == DisplayStyle.Flex) || (help != null && help.style.display == DisplayStyle.Flex);

        /// <summary>Closes the open menu or help.</summary>
        public void ClosePopover()
        {
            if (menu != null) menu.style.display = DisplayStyle.None;
            if (help != null) help.style.display = DisplayStyle.None;
            openMenu = null;
        }

        /// <summary>The menus a caller can open by name (<see cref="OpenMenuNamed"/>): the top bar's buttons.</summary>
        public static readonly IReadOnlyList<string> MenuNames = new[] { "views", "customize", "kpis", "run", "seed", "help" };

        /// <summary>The open menu by its name (<see cref="MenuNames"/>), "help", or null when none is open.</summary>
        public string OpenMenuName
        {
            get
            {
                if (help != null && help.style.display == DisplayStyle.Flex) return "help";
                if (menu == null || menu.style.display != DisplayStyle.Flex || openMenu == null) return null;
                if (openMenu == (System.Action<VisualElement>)BuildViewsMenu) return "views";
                if (openMenu == (System.Action<VisualElement>)BuildCustomizeMenu) return "customize";
                if (openMenu == (System.Action<VisualElement>)BuildKpiMenu) return "kpis";
                if (openMenu == (System.Action<VisualElement>)BuildRunMenu) return "run";
                if (openMenu == (System.Action<VisualElement>)BuildSeedMenu) return "seed";
                return "menu";
            }
        }

        /// <summary>Opens a menu as its top-bar button does (<see cref="MenuNames"/>; an open one stays open). Throws on an
        /// unknown name.</summary>
        public void OpenMenuNamed(string name)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            if (OpenMenuName == n) return;
            switch (n)
            {
                case "views": OpenMenu(BuildViewsMenu); break;
                case "customize": OpenMenu(BuildCustomizeMenu); break;
                case "kpis": OpenMenu(BuildKpiMenu); break;
                case "run": OpenMenu(BuildRunMenu); break;
                case "seed": OpenMenu(BuildSeedMenu); break;
                case "help": ClosePopover(); ToggleOverlay(help); break;
                default: throw new System.ArgumentException($"menu '{name}': one of {string.Join(", ", MenuNames)}.");
            }
        }

        private object lastSelected;

        // The right side holds one thing at a time: a menu, the help, or the selection drawer. A menu closes on Esc (before
        // the drawer, before the clock's quit), on a click in the scene and when another element or item is selected.
        private void UpdateSlot()
        {
            bool popover = PopoverIsOpen;
            HudScreen.PopoverOpen = popover;
            var selected = inspector != null ? inspector.Shown : null;
            if (selected != null && selected != lastSelected && popover) { ClosePopover(); popover = false; }
            lastSelected = selected;
            if (!popover) return;
            if (SimInput.GetKeyDown(KeyCode.Escape)) { UnitySimClock.ConsumeEscape(); ClosePopover(); return; }
            if (SimInput.GetMouseButtonDown(0) && !HudScreen.IsPointerOverHud(SimInput.MousePosition)) ClosePopover();
        }

        private void RefreshMenus()
        {
            if (openMenu == null || menu.style.display != DisplayStyle.Flex) return;
            var offset = menuBody.scrollOffset;   // a switch near the bottom keeps the menu where it was
            menuBody.Clear();
            openMenu(menuBody);
            menuBody.scrollOffset = offset;
        }

        private void ToggleOverlay(VisualElement overlay)
        {
            bool open = overlay.style.display == DisplayStyle.Flex;
            menu.style.display = DisplayStyle.None; openMenu = null;
            overlay.style.display = open ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // A label and its control on one row, or the control under the label when both do not fit the menu's width; the row
        // reserves its control's height (HudLayout), so a taller control never runs over the next row.
        private VisualElement MenuRow(string label, VisualElement control, float controlWidth = 0f, float controlHeight = 0f)
        {
            var d = profile.density;
            if (controlHeight <= 0f) controlHeight = HudLayout.ButtonHeight(d);
            bool stacked = controlWidth > 0f && HudLayout.TextWidth(label, HudLayout.Body, false) + HudLayout.LabelGap + controlWidth > HudLayout.MenuContent();
            var row = new VisualElement();
            row.AddToClassList("sl-menu__row");
            row.EnableInClassList("sl-menu__row--stacked", stacked);
            row.style.minHeight = HudLayout.RowHeight(controlHeight, stacked);
            row.Add(Text(label, "sl-menu__label"));
            row.Add(control);
            return row;
        }

        // A segmented control (one option on): its options in lines no wider than the space it has.
        private VisualElement Choice<T>(T current, T[] options, System.Action<T> set, System.Func<T, string> name = null,
                                        float available = 0f, System.Func<T, string> tip = null)
        {
            var d = profile.density;
            var labels = new string[options.Length];
            for (int i = 0; i < options.Length; i++) labels[i] = name != null ? name(options[i]) : options[i].ToString();
            if (available <= 0f) available = HudLayout.MenuContent();
            int[] lines = HudLayout.Lines(labels, available, d);
            int lineCount = lines.Length > 0 ? lines[lines.Length - 1] + 1 : 1;
            var g = new VisualElement();
            g.AddToClassList("sl-group");
            g.AddToClassList("sl-segment");
            g.userData = new SegmentLayout { Labels = labels, Lines = lines, Width = HudLayout.SegmentWidth(labels, lines, d),
                                            Height = HudLayout.SegmentHeight(lineCount, d), Available = available };
            if (lineCount > 1) g.style.flexDirection = FlexDirection.Column;
            VisualElement line = null;
            for (int i = 0; i < options.Length; i++)
            {
                if (line == null || (i > 0 && lines[i] != lines[i - 1]))
                {
                    line = lineCount > 1 ? new VisualElement().WithClass("sl-segment__line") : g;
                    if (line != g) g.Add(line);
                }
                var opt = options[i];
                var b = ButtonLabel(labels[i], () => { set(opt); ApplyProfile(); RefreshMenus(); }, tooltip: tip != null ? tip(opt) : null);
                b.EnableInClassList("sl-btn--on", EqualityComparer<T>.Default.Equals(opt, current));
                line.Add(b);
            }
            return g;
        }

        /// <summary>How a segmented control of a menu was laid out (<see cref="HudLayout"/>): its options, the line of each,
        /// its widest line and height, the width it had.</summary>
        public sealed class SegmentLayout
        {
            public string[] Labels;
            public int[] Lines;
            public float Width, Height, Available;
        }

        // A label and a segmented control: beside the label when it fits, else under it with the menu's whole width.
        private VisualElement ChoiceRow<T>(string label, T current, T[] options, System.Action<T> set, System.Func<T, string> name = null)
        {
            float beside = HudLayout.MenuContent() - HudLayout.TextWidth(label, HudLayout.Body, false) - HudLayout.LabelGap;
            var control = Choice(current, options, set, name, beside);
            var layout = (SegmentLayout)control.userData;
            if (layout.Lines.Length > 0 && layout.Lines[layout.Lines.Length - 1] > 0)   // more than one line beside it: under it
            {
                control = Choice(current, options, set, name);
                layout = (SegmentLayout)control.userData;
                return MenuRow(label, control, HudLayout.MenuContent() + 1f, layout.Height);
            }
            return MenuRow(label, control, layout.Width, layout.Height);
        }

        private VisualElement Switch(bool on, System.Action<bool> set)
            => ButtonLabel(on ? "On" : "Off", () => { set(!on); ApplyProfile(); RefreshMenus(); }, "sl-btn").WithClassIf("sl-btn--on", on);

        /// <summary>Opens (or closes) the Customize menu.</summary>
        public void OpenCustomize() => OpenMenu(BuildCustomizeMenu);

        private void BuildCustomizeMenu(VisualElement m)
        {
            m.Add(Text("Preset", "sl-menu__title"));
            m.Add(Choice(profile.preset, new[] { HudPreset.Standard, HudPreset.Minimal, HudPreset.Analyst }, p => profile.Apply(p),
                         tip: HudProfile.Describe));
            m.Add(Text(HudProfile.Describe(profile.preset), "sl-dim"));
            m.Add(Text("Model kind", "sl-menu__title"));
            m.Add(Choice(profile.kind, new[] { HudKind.Auto, HudKind.Basic, HudKind.Manufacturing, HudKind.Logistics, HudKind.Service },
                         k => { profile.kind = k; EffectiveKind = HudKind.Auto; if (Summary != null) TakeKind(Summary); }));
            m.Add(ChoiceRow("Likely bottleneck", profile.bottleneck, new[] { HudBottleneck.Auto, HudBottleneck.On, HudBottleneck.Off }, b => profile.bottleneck = b));
            m.Add(Text("Look", "sl-menu__title"));
            m.Add(ChoiceRow("Theme", profile.theme, new[] { HudTheme.Dark, HudTheme.Light }, t => profile.theme = t));
            m.Add(ChoiceRow("Density", profile.density, new[] { HudDensity.Comfortable, HudDensity.Compact }, d => profile.density = d));
            m.Add(Text("Panels", "sl-menu__title"));
            m.Add(MenuRow("KPI strip", Switch(profile.kpiStrip, v => profile.kpiStrip = v)));
            m.Add(MenuRow("Its KPIs" + (profile.pinnedKpis.Count > 0 ? " (" + profile.pinnedKpis.Count + " chosen)" : " (automatic)"),
                          ButtonLabel("Choose…", OpenKpis, tooltip: "Which KPIs the strip shows and in what order")));
            m.Add(MenuRow("Flow · bottlenecks", Switch(profile.flow, v => profile.flow = v)));
            m.Add(MenuRow("Queues · WIP", Switch(profile.queues, v => profile.queues = v)));
            m.Add(MenuRow("Teams", Switch(profile.teams, v => profile.teams = v)));
            m.Add(MenuRow("Downtime", Switch(profile.downtime, v => profile.downtime = v)));
            m.Add(MenuRow("Legend", Switch(profile.legend, v => profile.legend = v)));
            m.Add(MenuRow("Charts", Switch(profile.charts, v => profile.charts = v)));
            m.Add(Text("Over the model", "sl-menu__title"));
            m.Add(MenuRow("Names (N)", Switch(profile.names, v => profile.names = v)));
            m.Add(ChoiceRow("State dots", profile.badges, new[] { HudBadges.None, HudBadges.Stations, HudBadges.All }, b => profile.badges = b));
            m.Add(MenuRow("Connections (C)", Switch(profile.connections, v => profile.connections = v)));
            var heat = TrafficHeatMap();
            if (heat != null)
            {
                string key = heat.toggleKey != KeyCode.None ? " (" + heat.toggleKey + ")" : "";
                m.Add(MenuRow("Traffic heat map" + key, Switch(heat.Visible, v => heat.Visible = v)));
                if (heat.Visible)
                    m.Add(ChoiceRow("Coloured by", heat.statistic, HeatStatistics, s => { heat.statistic = s; heat.Visible = true; }, HeatStatisticName));
            }
            var footfalls = FootfallMaps();
            if (footfalls.Count > 0)
            {
                // one switch for every map of the run (a map per walk grid): they are read together, and share their key
                var footfall = footfalls[0];
                string key = footfall.toggleKey != KeyCode.None ? " (" + footfall.toggleKey + ")" : "";
                m.Add(MenuRow("Footfall map" + key, Switch(footfalls.Exists(f => f.Visible), v => { foreach (var f in footfalls) f.Visible = v; })));
                if (footfalls.Exists(f => f.Visible))
                {
                    m.Add(ChoiceRow("Coloured by", footfall.statistic, FootfallStatistics,
                                    s => { foreach (var f in footfalls) { f.statistic = s; f.Visible = true; } },
                                    s => s == UnityFootfallMap.FootfallStatistic.Passes ? "Passes" : "Mean"));
                    var who = new List<string> { "" };
                    foreach (var f in footfalls)
                        foreach (string w in f.Walkers) if (!who.Contains(w)) who.Add(w);
                    if (!who.Contains(footfall.walker ?? "")) who.Add(footfall.walker);
                    if (who.Count > 2)
                        m.Add(ChoiceRow("Walker", footfall.walker ?? "", who.ToArray(),
                                        w => { foreach (var f in footfalls) { f.walker = w; f.Visible = true; } },
                                        w => w.Length == 0 ? "All" : w));
                }
            }
            if (KeepProfile != null)
            {
                m.Add(ButtonLabel("Keep in the scene", () => { KeepProfile(this); keptNote = true; RefreshMenus(); }, "sl-ghost",
                                  "Write these settings into the scene's HUD when Play ends (then save the scene)"));
                if (keptNote) m.Add(Text("Kept: written into the scene when Play ends.", "sl-dim"));
            }
        }

        // ── the traffic heat map (a scene's UnityCongestionHeatMap: the HUD switches it, never creates one) ──

        private static readonly UnityCongestionHeatMap.TrafficStatistic[] HeatStatistics =
        {
            UnityCongestionHeatMap.TrafficStatistic.Occupancy, UnityCongestionHeatMap.TrafficStatistic.CurrentOccupancy,
            UnityCongestionHeatMap.TrafficStatistic.Waits, UnityCongestionHeatMap.TrafficStatistic.WaitTime,
        };

        private static string HeatStatisticName(UnityCongestionHeatMap.TrafficStatistic s)
            => s == UnityCongestionHeatMap.TrafficStatistic.Occupancy ? "Mean"
             : s == UnityCongestionHeatMap.TrafficStatistic.CurrentOccupancy ? "Now"
             : s == UnityCongestionHeatMap.TrafficStatistic.Waits ? "Waits" : "Time waited";

        /// <summary>The scene's congestion heat map that has a run's traffic to show — a transport network whose team is under
        /// traffic control — or null (none in the scene, or no traffic in this run): the Customize menu shows its switch only
        /// then.</summary>
        public static UnityCongestionHeatMap TrafficHeatMap()
        {
            foreach (var m in UnityCompat.FindAll<UnityCongestionHeatMap>())
                if (m != null && m.enabled && m.gameObject.activeInHierarchy && m.Network != null && m.Network.Traffic != null) return m;
            return null;
        }

        private static readonly UnityFootfallMap.FootfallStatistic[] FootfallStatistics =
        {
            UnityFootfallMap.FootfallStatistic.Passes, UnityFootfallMap.FootfallStatistic.Occupancy,
        };

        /// <summary>The scene's footfall maps whose walk grid is in this run, in a stable order (by name): the Customize
        /// menu shows their one switch then, from the run's start (the HUD switches them, never creates one).</summary>
        public static List<UnityFootfallMap> FootfallMaps()
        {
            var maps = new List<UnityFootfallMap>();
            foreach (var m in UnityCompat.FindAll<UnityFootfallMap>())
                if (m != null && m.enabled && m.gameObject.activeInHierarchy && m.InRun) maps.Add(m);
            maps.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return maps;
        }

        // the heat maps shown with their legend on (congestion, footfall), in the order they were enabled
        private static IEnumerable<IHeatMapLegend> ShownHeatMaps()
        {
            foreach (var m in HeatMapLegend.Maps)
                if (m != null && !(m is Object o && o == null) && m.LegendWanted) yield return m;
        }

        // what the heat maps' legends say now ("" when none is shown)
        private static string HeatLegendKey()
        {
            string key = "";
            foreach (var m in ShownHeatMaps()) key += m.LegendTitle + "|" + m.LegendTop + ";";
            return key;
        }

        private string boundHeatKey = "";

        // each frame: a heat map switched by its own key (T) or recoloured to a new scale rebinds the legend bar at once,
        // as the Customize switch does (not at the next refresh)
        private void UpdateHeatLegend()
        {
            if (legend == null) return;
            string key = HeatLegendKey();
            if (key != boundHeatKey) BindLegend(Summary);
        }

        // the heat map's legend in the HUD's legend (its own screen legend would sit under the left rail)
        private void HeatLegend(VisualElement into)
        {
            boundHeatKey = HeatLegendKey();
            foreach (var shown in ShownHeatMaps())
            {
                var key = new VisualElement { name = "heat-legend", pickingMode = PickingMode.Ignore };
                key.AddToClassList("sl-legend__key");
                key.Add(Text(shown.LegendTitle.ToUpperInvariant(), "sl-legend__title"));
                key.Add(Text("0", "sl-dim"));
                for (int i = 0; i <= 4; i++)
                {
                    var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                    sw.AddToClassList("sl-swatch");
                    sw.AddToClassList("sl-swatch--heat");
                    sw.style.backgroundColor = HeatMapLegend.HeatColor(i / 4f);
                    key.Add(sw);
                }
                key.Add(Text(shown.LegendTop, "sl-dim"));
                into.Add(key);
            }
        }

        /// <summary>True while the HUD's legend bar is shown: it hosts a heat map's legend (the heat map then draws no screen
        /// legend of its own — not even for the frame between its key and the bar's rebind).</summary>
        public bool HostsHeatLegend => legend != null && legend.style.display == DisplayStyle.Flex;

        private bool HeatLegendInHud() => HostsHeatLegend;

        private void BuildViewsMenu(VisualElement m)
        {
            m.Add(Text("Views", "sl-menu__title"));
            if (cameraController == null) return;
            for (int i = 0; i < cameraController.presets.Count; i++)
            {
                int index = i;
                m.Add(ButtonLabel((i < 9 ? (i + 1) + "  " : "    ") + cameraController.presets[i].name, () => cameraController.GoTo(index)));
            }
            m.Add(ButtonLabel("R  Reset view", () => cameraController.ResetView()));
        }

        private void BuildSeedMenu(VisualElement m)
        {
            bool random = simClock.SeedMode == SeedMode.RandomEachRun;
            m.Add(Text("Seed", "sl-menu__title"));
            var field = new TextField { value = (!random ? simClock.Seed : simClock.HasLastRunSeed ? simClock.LastRunSeed : simClock.Seed).ToString(CultureInfo.InvariantCulture) };
            field.AddToClassList("sl-field");
            field.RegisterValueChangedCallback(e =>
            {
                if (int.TryParse(e.newValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) simClock.UseFixedSeed(v);
            });
            m.Add(MenuRow("Next run", field));
            m.Add(MenuRow("Random each run", Switch(random, on =>
            {
                if (on) simClock.UseRandomSeedEachRun();
                else simClock.UseFixedSeed(simClock.HasLastRunSeed ? simClock.LastRunSeed : simClock.Seed);
            })));
            var actions = new VisualElement();
            actions.AddToClassList("sl-menu__row");
            if (simClock.HasLastRunSeed) actions.Add(ButtonLabel("Keep last", () => { simClock.KeepLastRunSeed(); RefreshMenus(); }, tooltip: "Use the last run's seed again"));
            actions.Add(ButtonLabel("New", () => { simClock.DrawNewSeed(); RefreshMenus(); }, tooltip: "Draw a new seed for the next run"));
            if (simClock.SimStarted) actions.Add(ButtonLabel("Restart", Restart));
            m.Add(actions);
            string last = simClock.HasLastRunSeed ? simClock.LastRunSeed.ToString(CultureInfo.InvariantCulture) : "–";
            m.Add(Text($"Last run: {last} · next: {(random ? "a new random seed" : "seed " + simClock.Seed.ToString(CultureInfo.InvariantCulture))}", "sl-dim"));
        }

        private VisualElement BuildHelp()
        {
            var h = Box("help");
            h.AddToClassList("sl-help");
            h.Add(Text("Controls", "sl-menu__title"));
            foreach (var (k, what) in new[]
            {
                ("Right-drag", "orbit"), ("Left / middle-drag, WASD", "pan (Shift faster)"), ("Wheel", "zoom to the cursor"),
                ("Q / E", "down / up"), ("Click", "select an element"), ("F", "frame the selection"), ("1–9 · R", "preset views · reset"),
                ("Space", "run / pause"), ("+ / −", "speed ×2 / ×0.5"), ("H · C · N", "help · connections · names"), ("Esc", "quit"),
            })
            {
                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.AddToClassList("sl-help__line");
                line.Add(Text(k, "sl-help__key"));
                line.Add(Text(what, "sl-help__what"));
                h.Add(line);
            }
            h.Add(ButtonLabel("Close (H)", () => ToggleOverlay(help), "sl-ghost"));
            return h;
        }
    }

    internal static class HudTreeExtensions
    {
        public static T WithClass<T>(this T e, string cls) where T : VisualElement { e.AddToClassList(cls); return e; }
        public static T WithClassIf<T>(this T e, string cls, bool on) where T : VisualElement { e.EnableInClassList(cls, on); return e; }
    }
}
