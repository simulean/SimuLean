using System.Collections.Generic;
using System.Globalization;
using SimuLean.Results.Charts;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The selection drawer: the element inspector's view of the clicked element (KPIs, charts, detail, what the
    // contributors add), drawn on the right; the inspector (ElementInspector) builds it, the drawer only draws it.
    public partial class SimHud
    {
        private ElementInspector inspector;

        /// <summary>The inspector whose view the drawer draws (found in the scene when Play starts).</summary>
        public ElementInspector Inspector { get => inspector; set => inspector = value; }
        private VisualElement drawer, drawerHead, drawerTabs;
        private ScrollView drawerBody;
        private int boundVersion = -1, boundChartsVersion = -1;
        private readonly List<Texture2D> chartTextures = new List<Texture2D>();
        private readonly List<double> chartMaxima = new List<double>();
        private readonly ChartBuffers chartBuffers = new ChartBuffers();

        private void BuildDrawer()
        {
            drawer = Box("drawer");
            drawer.AddToClassList("sl-drawer");
            drawerHead = new VisualElement();
            drawerHead.AddToClassList("sl-drawer__head");
            drawerTabs = new VisualElement();
            drawerTabs.AddToClassList("sl-drawer__tabs");
            drawerBody = new ScrollView(ScrollViewMode.Vertical);
            drawerBody.AddToClassList("sl-drawer__body");
            drawerBody.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            drawer.Add(drawerHead);
            drawer.Add(drawerTabs);
            drawer.Add(drawerBody);
            root.Add(drawer);
            drawer.style.display = DisplayStyle.None;
        }

        // each frame: shown while the inspector has a view, rebound when it built a new one
        private void UpdateDrawer()
        {
            if (drawer == null) return;
            var view = inspector != null ? inspector.View : null;
            // one thing at a time on the right: an open menu or help hides the drawer until it closes
            Show(drawer, view != null && !PopoverIsOpen && workspace == HudWorkspace.Run);
            PlaceDrawer();
            if (view == null) { boundVersion = -1; return; }
            if (inspector.Version == boundVersion) return;
            BindDrawer(view, inspector.ChartsVersion != boundChartsVersion);
            boundVersion = inspector.Version;
            boundChartsVersion = inspector.ChartsVersion;
        }

        /// <summary>Puts the drawer's top under what is above it: the KPI strip's laid-out bottom when the strip shows (its
        /// tiles are as tall as their density, targets and trends make them), else under the top bar or the screen's top.</summary>
        public void PlaceDrawer()
        {
            if (drawer == null) return;
            bool strip = kpis != null && kpis.style.display != DisplayStyle.None && kpis.childCount > 0;
            float stripBottom = strip ? kpis.layout.yMax : float.NaN;
            float top = HudLayout.DrawerTop(profile.topBar, stripBottom);
            if (drawer.style.top.value.value != top) drawer.style.top = top;
        }

        private void BindDrawer(InspectorView view, bool freshCharts)
        {
            var theme = Theme;
            drawerHead.Clear();
            var top = new VisualElement();
            top.AddToClassList("sl-drawer__top");
            var titles = new VisualElement { pickingMode = PickingMode.Ignore };
            titles.style.flexGrow = 1;
            titles.Add(Text(view.Title ?? "", "sl-drawer__title"));
            if (!string.IsNullOrEmpty(view.Subtitle)) titles.Add(Text(view.Subtitle, "sl-dim"));
            top.Add(titles);
            // pinned by the name the panels list it by: a part of a sorter is shown under the sorter's
            string name = inspector.Current != null ? inspector.Current.Name : view.Title ?? "";
            bool isItem = !inspector.ShowsElement;   // an item or a team: no pin, no charts
            bool pinned = profile.pinnedElements.Contains(name);
            if (!isItem)
                top.Add(ButtonLabel(pinned ? "Pinned" : "Pin", () =>
                {
                    if (profile.pinnedElements.Contains(name)) profile.pinnedElements.Remove(name); else profile.pinnedElements.Add(name);
                    boundVersion = -1; nextRefresh = 0;
                }, "sl-btn", "Always list it in the flow / queue panels").WithClassIf("sl-btn--on", pinned));
            if (inspector.Owner != null && cameraController != null)
                top.Add(ButtonLabel("Frame", () => cameraController.Frame(inspector.Owner), tooltip: "Frame it in the view (F)"));
            top.Add(ButtonLabel("×", () => inspector.Close(), tooltip: "Close (Esc)"));
            drawerHead.Add(top);
            if (!string.IsNullOrEmpty(view.StateText))   // a sink has none
            {
                var pill = new VisualElement { pickingMode = PickingMode.Ignore };
                pill.AddToClassList("sl-statepill");
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("sl-dot");
                dot.style.backgroundColor = view.StateColor;
                pill.Add(dot);
                pill.Add(Text(view.StateText, "sl-strong"));
                pill.style.color = view.StateColor;
                pill.style.backgroundColor = new Color(view.StateColor.r, view.StateColor.g, view.StateColor.b, 0.16f);
                drawerHead.Add(pill);
            }

            drawerTabs.Clear();
            string[] tabs = { "KPIs", "Charts", "Detail" };
            for (int i = 0; i < tabs.Length; i++)
            {
                if (isItem && i == 1) continue;
                int index = i;
                var t = ButtonLabel(tabs[i], () => { inspector.SelectTab(index); boundVersion = -1; }, "sl-drawer__tab");
                t.EnableInClassList("sl-drawer__tab--on", inspector.CurrentTab == i);
                drawerTabs.Add(t);
            }

            // keep the reading position over a refresh
            Vector2 scroll = drawerBody.scrollOffset;
            drawerBody.Clear();
            switch (inspector.CurrentTab)
            {
                case 1: DrawerCharts(view, theme, freshCharts); break;
                case 2: DrawerRows(view.Detail, theme); break;
                default: DrawerRows(view.Kpis, theme); break;
            }
            drawerBody.scrollOffset = scroll;
        }

        private void DrawerRows(List<InspectorRow> rows, UiTheme theme)
        {
            foreach (var r in rows)
            {
                if (r.Header) { drawerBody.Add(Text(r.Label, "sl-drawer__section")); continue; }
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("sl-kv");
                var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                sw.AddToClassList("sl-swatch");
                if (r.Swatch.HasValue) sw.style.backgroundColor = r.Swatch.Value; else sw.style.visibility = Visibility.Hidden;
                row.Add(sw);
                row.Add(Text(r.Label ?? "", "sl-kv__label"));
                var right = new VisualElement { pickingMode = PickingMode.Ignore };
                right.AddToClassList("sl-kv__right");
                if (!string.IsNullOrEmpty(r.Value)) right.Add(Text(r.Value, "sl-kv__value"));
                if (!string.IsNullOrEmpty(r.Note)) right.Add(Text(r.Note, "sl-kv__note"));
                row.Add(right);
                drawerBody.Add(row);
            }
        }

        private void DrawerCharts(InspectorView view, UiTheme theme, bool fresh)
        {
            if (view.Charts.Count == 0)
            {
                drawerBody.Add(Text(inspector.Current is Sink ? "No charts: a sink holds nothing, it counts what arrives."
                                                              : "No data yet: the history is recorded while the simulation runs.", "sl-empty"));
                return;
            }
            float width = Mathf.Max(200, drawer.layout.width > 0 ? drawer.layout.width - 40 : 380);
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            var chartTheme = HudColors.ChartTheme(theme);
            while (chartTextures.Count < view.Charts.Count) { chartTextures.Add(null); chartMaxima.Add(0); }
            for (int i = 0; i < view.Charts.Count; i++)
            {
                var spec = view.Charts[i];
                drawerBody.Add(Text(spec.Title, "sl-drawer__section"));
                if (spec.Kind == ChartKind.Bar)
                {
                    foreach (var s in spec.Series)
                    {
                        var row = new VisualElement { pickingMode = PickingMode.Ignore };
                        row.AddToClassList("sl-row");
                        row.Add(Text(s.Name, "sl-row__name"));
                        var bar = new FillBar();
                        bar.AddToClassList("sl-row__bar");
                        float share = s.Values != null && s.Values.Length > 0 ? Mathf.Clamp01((float)s.Values[0]) : 0f;
                        bar.Set(share, -1, InspectorPalette.ToColor(s.Color), HudColors.Of(theme["track"]), Color.clear);
                        row.Add(bar);
                        row.Add(Text(s.Note ?? "", "sl-row__val", "sl-row__val--wide"));
                        drawerBody.Add(row);
                    }
                    continue;
                }
                var legend = new VisualElement { pickingMode = PickingMode.Ignore };
                legend.AddToClassList("sl-chartlegend");
                foreach (var s in spec.Series)
                {
                    var key = new VisualElement { pickingMode = PickingMode.Ignore };
                    key.AddToClassList("sl-legend__key");
                    var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                    sw.AddToClassList("sl-swatch");
                    sw.style.backgroundColor = InspectorPalette.ToColor(s.Color);
                    key.Add(sw);
                    key.Add(Text(s.Name));
                    legend.Add(key);
                }
                drawerBody.Add(legend);
                int pw = Mathf.Clamp(Mathf.RoundToInt(width * scale), 16, 2048), ph = Mathf.RoundToInt(140 * scale);
                if (fresh || chartTextures[i] == null)
                {
                    // the engine draws the plot (one chart renderer for the HUD, the results and the exports)
                    ChartTextures.UseResourceFonts();
                    var img = ChartRenderer.RenderPlot(spec, pw, ph, chartTheme, out double yMax, scale, chartBuffers);
                    chartMaxima[i] = yMax;
                    chartTextures[i] = ChartTextures.ToTexture(img, chartTextures[i]);
                    chartTextures[i].name = "SimuLean HUD chart " + i;
                }
                var plot = new Image { image = chartTextures[i], scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
                plot.AddToClassList("sl-chart");
                drawerBody.Add(plot);
                var axis = new VisualElement { pickingMode = PickingMode.Ignore };
                axis.AddToClassList("sl-chartaxis");
                axis.Add(Text(spec.XStart ?? "", "sl-dim"));
                axis.Add(Text(spec.XCenter ?? "", "sl-dim"));
                axis.Add(Text(spec.XEnd ?? "", "sl-dim"));
                drawerBody.Add(axis);
                if (chartMaxima[i] > 0) drawerBody.Add(Text("max " + KpiDisplay.FormatNumber(chartMaxima[i], "") + (spec.Unit == "%" ? " %" : ""), "sl-dim"));
            }
            drawerBody.Add(Text("Content means are time-weighted; maxima are sampled once per rendered frame.", "sl-kv__note"));
        }

        private void DestroyChartTextures()
        {
            foreach (var t in chartTextures) if (t != null) Destroy(t);
            chartTextures.Clear();
            chartMaxima.Clear();
        }
    }
}
