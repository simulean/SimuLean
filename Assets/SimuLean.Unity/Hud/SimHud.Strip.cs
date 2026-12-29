using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // The charts strip: the scene's dashboard charts (UnityDashboard: its chart assets, drawn by the engine on a worker
    // thread) as cards along the bottom, between the left rail and the selection drawer, paged when they do not fit.
    public partial class SimHud
    {
        private UnityDashboard dashboard;
        private VisualElement strip, stripCards;
        private Label stripStatus, stripPage;
        private int stripFirst, stripShownCount = -1, stripShownFirst = -1;
        private float stripLeft = -1, stripRight = -1;
        private bool stripExpanded = true;

        /// <summary>Height of a chart card (panel pixels; the width follows the dashboard's chart shape).</summary>
        public const float ChartCardHeight = 220;

        private void BuildStrip()
        {
            strip = Box("charts");
            strip.AddToClassList("sl-strip");
            var head = new VisualElement();
            head.AddToClassList("sl-strip__head");
            head.Add(Text("Charts", "sl-sh__title"));
            stripStatus = Text("", "sl-sh__count");
            head.Add(stripStatus);
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            head.Add(spacer);
            stripPage = Text("", "sl-sh__count");
            head.Add(ButtonLabel("‹", () => { stripFirst = Mathf.Max(0, stripFirst - 1); stripShownCount = -1; }, tooltip: "Previous chart"));
            head.Add(stripPage);
            head.Add(ButtonLabel("›", () => { stripFirst++; stripShownCount = -1; }, tooltip: "Next chart"));
            head.Add(ButtonLabel("–", () => { if (dashboard != null) dashboard.expanded = !dashboard.expanded; stripShownCount = -1; }, tooltip: "Hide / show the charts"));
            strip.Add(head);
            stripCards = new VisualElement { pickingMode = PickingMode.Ignore };
            stripCards.AddToClassList("sl-strip__cards");
            strip.Add(stripCards);
            root.Add(strip);
            strip.style.display = DisplayStyle.None;
        }

        private bool StripShown => strip != null && strip.style.display == DisplayStyle.Flex;

        // each frame: shown when the scene has a dashboard with charts; laid out between the rail and the drawer
        private void UpdateStrip()
        {
            if (strip == null || ForVideo) return;   // the take's charts are its shots' (the main HUD keeps the dashboard)
            bool on = profile.charts && workspace == HudWorkspace.Run && dashboard != null && dashboard.isActiveAndEnabled && dashboard.charts.Count > 0;
            if (dashboard != null) dashboard.Shown = on;   // a dashboard draws only while its charts are shown
            bool wasShown = StripShown;
            Show(strip, on);
            bool expanded = dashboard != null && dashboard.expanded;
            if (on != wasShown || expanded != stripExpanded) { stripExpanded = expanded; PlaceBottom(); }
            if (!on) return;
            bool railShown = profile.flow || profile.queues || profile.teams || profile.downtime;
            float left = railShown ? 392 : 16;
            float right = drawer != null && drawer.style.display == DisplayStyle.Flex ? 444 : 16;
            if (left != stripLeft || right != stripRight) { strip.style.left = left; strip.style.right = right; stripLeft = left; stripRight = right; stripShownCount = -1; }
            dashboard.Theme = HudColors.ChartTheme(Theme);
            stripStatus.text = dashboard.Status ?? "";

            float aspect = dashboard.chartSize.y > 0 ? dashboard.chartSize.x / dashboard.chartSize.y : 1.6f;
            float cardW = Mathf.Round(ChartCardHeight * aspect);
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            dashboard.TargetSize = new Vector2Int(Mathf.RoundToInt(cardW * scale), Mathf.RoundToInt(ChartCardHeight * scale));
            float width = strip.layout.width > 0 ? strip.layout.width - 24 : 1920 - left - right - 24;
            int fit = Mathf.Max(1, Mathf.FloorToInt((width + 10) / (cardW + 10)));
            int count = dashboard.charts.Count;
            stripFirst = Mathf.Clamp(stripFirst, 0, Mathf.Max(0, count - fit));
            int shown = Mathf.Min(fit, count - stripFirst);
            stripPage.text = count > fit ? $"{stripFirst + 1}–{stripFirst + shown} of {count}" : "";
            stripCards.style.display = dashboard.expanded ? DisplayStyle.Flex : DisplayStyle.None;
            if (shown == stripShownCount && stripFirst == stripShownFirst) return;
            stripShownCount = shown; stripShownFirst = stripFirst;
            stripCards.Clear();
            for (int i = stripFirst; i < stripFirst + shown; i++)
            {
                int index = i;
                var card = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                card.AddToClassList("sl-strip__card");
                card.style.width = cardW;
                card.style.height = ChartCardHeight;   // folded, the strip hides them all: a card made then has its height when it opens
                // the dashboard draws into the same texture again: the card shows each refresh without being rebuilt
                card.schedule.Execute(() => { var t = dashboard != null && index < dashboard.Textures.Count ? dashboard.Textures[index] : null; if (card.image != t) card.image = t; }).Every(250);
                stripCards.Add(card);
            }
        }

        // the legend sits above the strip when the strip shows
        private void PlaceBottom()
        {
            if (legend == null) return;
            if (ForVideo) { legend.style.bottom = 96; return; }   // above the take's clock
            legend.style.bottom = StripShown ? (dashboard != null && dashboard.expanded ? ChartCardHeight : 0) + 66 : 12;
        }
    }
}
