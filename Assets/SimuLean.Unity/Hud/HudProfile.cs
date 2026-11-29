using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>The runtime HUD's presets: what it shows by default.</summary>
    public enum HudPreset
    {
        /// <summary>Top bar, KPI strip, flow / bottlenecks, queues, teams and downtime (when the model has them), legend,
        /// charts (the default).</summary>
        Standard,
        /// <summary>Top bar, KPI strip and legend.</summary>
        Minimal,
        /// <summary>Every panel, more rows and tiles.</summary>
        Analyst,
        /// <summary>KPI strip and legend, no controls: a video's interface.</summary>
        Presentation,
    }

    public enum HudTheme { Dark, Light }

    /// <summary>The state dots over the model: none, the stations' (default), or every element's.</summary>
    public enum HudBadges { None, Stations, All }

    public enum HudDensity { Comfortable, Compact }

    /// <summary>
    /// What the runtime HUD (<see cref="SimHud"/>) shows and how: preset, panels on / off, theme, density, rows, pins.
    /// Saved with the scene on the HUD; a change made in Play lasts for the session (the usual Play-mode rule).
    /// </summary>
    [System.Serializable]
    public sealed class HudProfile
    {
        public HudPreset preset = HudPreset.Standard;
        [Tooltip("The kind of model the panels are laid out for (Auto: read from the model): Manufacturing leads with the " +
                 "flow and marks the likely bottleneck, Logistics with the fleet, Service with the queues, Basic shows the KPI " +
                 "tiles, the legend and the selection only.")]
        public HudKind kind = HudKind.Auto;
        [Tooltip("Mark the likely bottleneck: as the kind says (Manufacturing only), always, or never.")]
        public HudBottleneck bottleneck = HudBottleneck.Auto;
        public HudTheme theme = HudTheme.Dark;
        public HudDensity density = HudDensity.Comfortable;

        [Header("Panels")]
        public bool topBar = true;
        public bool kpiStrip = true;
        [Tooltip("Stations ranked by how much they constrain the flow; the likely bottleneck marked.")]
        public bool flow = true;
        [Tooltip("Buffers and lists, fullest first.")]
        public bool queues = true;
        [Tooltip("Resource teams: utilisation, members by state, requests waiting (shown when the model has teams).")]
        public bool teams = true;
        [Tooltip("Stops in progress and the downtimes' stops and time (shown when the model has downtimes).")]
        public bool downtime = true;
        public bool legend = true;
        [Tooltip("The scene's dashboard charts along the bottom (shown when the scene has a Dashboard with charts).")]
        public bool charts = true;
        [Tooltip("Element names over the model (on by default for models of up to 40 elements).")]
        public bool names = true;
        [Tooltip("A dot coloured by the state now over the stations (or every element): the view shows where the trouble is.")]
        public HudBadges badges = HudBadges.Stations;
        [Tooltip("The model's connections drawn over the view (key C).")]
        public bool connections = false;

        [Header("Rows")]
        [Min(1)] public int topStations = 8;
        [Min(1)] public int topQueues = 5;
        [Min(1)] public int maxTiles = 6;

        [Header("Pins")]
        [Tooltip("KPI names or metric paths shown first in the KPI strip (Exit.output, team:Ops.utilization).")]
        public List<string> pinnedKpis = new List<string>();
        [Tooltip("Elements always listed in the flow and queue panels.")]
        public List<string> pinnedElements = new List<string>();

        /// <summary>The KPI tiles shown: <see cref="maxTiles"/>, at most three in <see cref="HudPreset.Presentation"/> (a
        /// video reads three at a glance; the profile keeps its own number for the other presets).</summary>
        public int TilesShown => preset == HudPreset.Presentation ? System.Math.Min(maxTiles, 3) : maxTiles;

        /// <summary>
        /// Sets every option <paramref name="p"/> owns — the panels (top bar, KPI strip, flow, queues, teams, downtime,
        /// legend, charts) and the rows (stations and queues shown at once, KPI tiles) — so switching back to a preset
        /// restores it exactly. The look (theme, density), the model kind, the bottleneck mark, what is drawn over the model
        /// (names, state dots, connections) and the pins are the user's and stay.
        /// </summary>
        public void Apply(HudPreset p)
        {
            preset = p;
            bool rail = p == HudPreset.Standard || p == HudPreset.Analyst;
            topBar = p != HudPreset.Presentation;
            kpiStrip = true;
            flow = queues = teams = downtime = rail;
            legend = true;
            charts = p != HudPreset.Minimal;
            topStations = p == HudPreset.Analyst ? 12 : 8;
            topQueues = p == HudPreset.Analyst ? 8 : 5;
            maxTiles = p == HudPreset.Analyst ? 8 : 6;
        }

        /// <summary>What a preset shows, in a line (the Customize menu's tooltips and the docs say the same).</summary>
        public static string Describe(HudPreset p)
        {
            switch (p)
            {
                case HudPreset.Minimal: return "Top bar, KPI strip (6 tiles) and legend: no side panels, no charts.";
                case HudPreset.Analyst: return "Every panel with more rows: 12 stations and 8 queues shown at once, 8 KPI tiles, charts.";
                case HudPreset.Presentation: return "KPI strip (3 tiles) and legend, no controls: a video's interface.";
                default: return "Top bar, KPI strip (6 tiles), flow · bottlenecks (8 stations shown), queues (5), teams and downtime when the model has them, legend, charts.";
            }
        }

        // ── the KPI strip's choice: the pinned KPIs, in their order ─────────────

        /// <summary>The tiles the KPI strip asks for: the pinned KPIs when there are (the strip is then exactly them, in their
        /// order; the others are in the full list), else the preset's (<see cref="TilesShown"/>).</summary>
        public int StripTiles => pinnedKpis.Count > 0 ? (preset == HudPreset.Presentation ? System.Math.Min(pinnedKpis.Count, 3) : pinnedKpis.Count) : TilesShown;

        /// <summary>True when the strip shows <paramref name="kpi"/> by choice.</summary>
        public bool IsPinned(string kpi) => pinnedKpis.Contains(kpi);

        // the first choice starts from what the strip shows now, so adding or removing one keeps the others where they are
        private void Seed(IEnumerable<string> shownNow)
        {
            if (pinnedKpis.Count > 0 || shownNow == null) return;
            foreach (string k in shownNow) if (!string.IsNullOrEmpty(k) && !pinnedKpis.Contains(k)) pinnedKpis.Add(k);
        }

        /// <summary>Puts <paramref name="kpi"/> on the strip, at its end (<paramref name="shownNow"/>: the strip's KPIs now, the
        /// choice's start when nothing is pinned yet).</summary>
        public void PinKpi(string kpi, IEnumerable<string> shownNow = null)
        {
            if (string.IsNullOrEmpty(kpi)) return;
            Seed(shownNow);
            if (!pinnedKpis.Contains(kpi)) pinnedKpis.Add(kpi);
        }

        /// <summary>Takes <paramref name="kpi"/> off the strip (it stays in the full list).</summary>
        public void UnpinKpi(string kpi, IEnumerable<string> shownNow = null)
        {
            Seed(shownNow);
            pinnedKpis.Remove(kpi);
        }

        /// <summary>Moves <paramref name="kpi"/> to position <paramref name="index"/> of the strip (pinned if it was not).</summary>
        public void MoveKpi(string kpi, int index, IEnumerable<string> shownNow = null)
        {
            if (string.IsNullOrEmpty(kpi)) return;
            Seed(shownNow);
            pinnedKpis.Remove(kpi);
            pinnedKpis.Insert(System.Math.Max(0, System.Math.Min(index, pinnedKpis.Count)), kpi);
        }

        /// <summary>Back to the automatic strip: no KPI pinned.</summary>
        public void ClearKpiChoice() => pinnedKpis.Clear();

        public static HudProfile Of(HudPreset p)
        {
            var profile = new HudProfile();
            profile.Apply(p);
            return profile;
        }
    }
}
