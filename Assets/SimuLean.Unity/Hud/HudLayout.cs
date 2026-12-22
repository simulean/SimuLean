using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The runtime HUD's sizing rules, in panel units (the panel is 1920 wide on a 16:9 screen, wider or narrower with the
    /// aspect): what the menus and the top bar decide before UI Toolkit lays them out, so a segmented control never runs
    /// past its menu or over the next row and the top bar collapses its labels before its groups overlap. Text widths are
    /// estimated on the generous side (Inter's mean advance is about 0.55 em; 0.62 em is used for SemiBold), so a decision
    /// made here holds once laid out.
    /// </summary>
    public static class HudLayout
    {
        // ── text and buttons ─────────────────────────────────────────────────

        /// <summary>Estimated width of <paramref name="text"/> at <paramref name="px"/> (generous).</summary>
        public static float TextWidth(string text, float px, bool semiBold = true)
            => string.IsNullOrEmpty(text) ? 0f : text.Length * px * (semiBold ? 0.62f : 0.58f);

        /// <summary>Font sizes of the tokens (<c>--sl-font-*</c>).</summary>
        public const float Caption = 11f, Small = 12f, Body = 13f, Title = 14f, Heading = 17f;

        /// <summary>The run's time in the top bar (<c>.sl-simtime__main</c>).</summary>
        public const float TimeSize = 15f;

        /// <summary>The run-status chip's side padding (<c>.sl-simtime</c>).</summary>
        public const float ChipPadding = 10f;

        /// <summary>Height of a button (<c>.sl-btn</c>) at a density.</summary>
        public static float ButtonHeight(HudDensity d) => d == HudDensity.Compact ? 24f : 28f;

        /// <summary>Side padding of a button's label at a density.</summary>
        public static float ButtonPadding(HudDensity d) => d == HudDensity.Compact ? 6f : 8f;

        /// <summary>Width of a button labelled <paramref name="label"/>.</summary>
        public static float ButtonWidth(string label, HudDensity d) => Mathf.Max(28f, TextWidth(label, Small) + 2f * ButtonPadding(d));

        /// <summary>A segmented control's frame on each side: its padding and border.</summary>
        public const float GroupInset = 4f;

        // ── menus ────────────────────────────────────────────────────────────

        /// <summary>A menu's width (<c>.sl-menu</c>) and its padding / border on each side.</summary>
        public const float MenuWidth = 300f, MenuPadding = 12f, PanelBorder = 1f;

        /// <summary>The scrollbar of a menu's body (and of a side panel's list): its width and margin.</summary>
        public const float ScrollerWidth = 8f;

        /// <summary>The width a menu's rows have: the menu's less its padding, border and a scrollbar (the menu's right
        /// padding is 4 px, so a menu without a scrollbar keeps 12 px).</summary>
        public static float MenuContent(float menuWidth = MenuWidth) => menuWidth - 2f * (MenuPadding + PanelBorder);

        /// <summary>The least height of a menu row (a label and a switch).</summary>
        public const float RowMinHeight = 26f;

        /// <summary>The gap between a row's label and its control, and between a stacked row's label and its control.</summary>
        public const float LabelGap = 8f, StackGap = 4f;

        /// <summary>How the options of a segmented control go into lines no wider than <paramref name="available"/>
        /// (frame included): the line of each option, in order. An option wider than a line has a line of its own.</summary>
        public static int[] Lines(IReadOnlyList<string> labels, float available, HudDensity d)
        {
            var line = new int[labels.Count];
            float inner = available - 2f * GroupInset, used = 0f;
            int current = 0;
            for (int i = 0; i < labels.Count; i++)
            {
                float w = ButtonWidth(labels[i], d);
                if (used > 0f && used + w > inner) { current++; used = 0f; }
                line[i] = current;
                used += w;
            }
            return line;
        }

        /// <summary>The widest line of a segmented control laid out by <see cref="Lines"/>, frame included.</summary>
        public static float SegmentWidth(IReadOnlyList<string> labels, int[] lines, HudDensity d)
        {
            float widest = 0f, used = 0f;
            for (int i = 0; i < labels.Count; i++)
            {
                if (i > 0 && lines[i] != lines[i - 1]) used = 0f;
                used += ButtonWidth(labels[i], d);
                widest = Mathf.Max(widest, used);
            }
            return widest + 2f * GroupInset;
        }

        /// <summary>The height of a segmented control of <paramref name="lineCount"/> lines, frame included.</summary>
        public static float SegmentHeight(int lineCount, HudDensity d) => Mathf.Max(1, lineCount) * ButtonHeight(d) + 2f * GroupInset;

        /// <summary>The height a menu row reserves: its control's (below its label when stacked), never less than
        /// <see cref="RowMinHeight"/>.</summary>
        public static float RowHeight(float controlHeight, bool stacked)
            => stacked ? Body + 6f + StackGap + controlHeight : Mathf.Max(RowMinHeight, controlHeight);

        /// <summary>A menu's top (<c>.sl-menu</c>) and the margin it keeps from the screen's bottom.</summary>
        public const float MenuTop = 60f, ScreenMargin = 16f;

        /// <summary>The tallest a menu can be on a panel <paramref name="panelHeight"/> high (its body scrolls beyond).</summary>
        public static float PopoverMaxHeight(float panelHeight) => Mathf.Max(120f, panelHeight - MenuTop - ScreenMargin);

        // ── side panels and the drawer ───────────────────────────────────────

        /// <summary>Height of a row of a side panel (<c>.sl-row</c>) at a density.</summary>
        public static float ListRowHeight(HudDensity d) => d == HudDensity.Compact ? 21f : 25f;

        /// <summary>The height of a side panel's list that shows <paramref name="rows"/> rows at once (the others scroll).</summary>
        public static float ListHeight(int rows, HudDensity d) => rows <= 0 ? 0f : rows * ListRowHeight(d) + 4f;

        /// <summary>Where the panels under the top bar start (<c>.sl-kpis</c>, <c>.sl-rail</c>), and the gap below the KPI strip.</summary>
        public const float BelowTopBar = 68f, ScreenTop = 16f, StripGap = 12f;

        /// <summary>The selection drawer's top: below the KPI strip's laid-out bottom (<paramref name="stripBottom"/>; NaN or
        /// 0 when the strip is hidden or not laid out yet), else below the top bar, else the screen's top.</summary>
        public static float DrawerTop(bool topBar, float stripBottom)
        {
            float under = topBar ? BelowTopBar : ScreenTop;
            return float.IsNaN(stripBottom) || stripBottom <= 0f ? under : Mathf.Max(under, stripBottom + StripGap);
        }

        /// <summary>Where a dragged item drops among items whose centres are <paramref name="centres"/> (in order, along the
        /// drag's axis): the place of the item nearest to <paramref name="position"/> (0 when there are none).</summary>
        public static int DropIndex(IReadOnlyList<float> centres, float position)
        {
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < (centres?.Count ?? 0); i++)
            {
                float d = Mathf.Abs(centres[i] - position);
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            return best;
        }

        // ── top bar ──────────────────────────────────────────────────────────

        /// <summary>The top bar's height and the gap between its groups.</summary>
        public const float TopBarHeight = 56f, TopBarGap = 12f;

        // ── Experiment workspace ─────────────────────────────────────────────

        /// <summary>Below this screen width the Experiment workspace's columns are stacked (scenarios, parameters, compare).</summary>
        public const int ExperimentSideBySide = 1400;

        /// <summary>The Experiment workspace's columns at a screen width: side by side (scenarios and compare at a fixed
        /// width, the parameters the rest, at least <see cref="MinLeverColumn"/>) or stacked on a narrow screen.</summary>
        public struct ExperimentLayout
        {
            public bool Stacked;
            public float Scenarios, Levers, Compare;
        }

        /// <summary>The narrowest the parameters column may be side by side (a label, a field, a slider, a unit).</summary>
        public const float MinLeverColumn = 420f;

        /// <summary>The workspace's side margins and the gaps between its columns (<c>.sl-expws</c>).</summary>
        public const float WorkspaceMargin = 12f, ColumnGap = 12f;

        public static ExperimentLayout ExperimentColumns(float screenWidth)
        {
            float inner = screenWidth - 2 * WorkspaceMargin;
            if (screenWidth < ExperimentSideBySide) return new ExperimentLayout { Stacked = true, Scenarios = inner, Levers = inner, Compare = inner };
            float scen = Mathf.Clamp(inner * 0.24f, 320f, 440f), cmp = Mathf.Clamp(inner * 0.22f, 300f, 400f);
            return new ExperimentLayout { Scenarios = scen, Compare = cmp, Levers = Mathf.Max(MinLeverColumn, inner - scen - cmp - 2 * ColumnGap) };
        }

        /// <summary>
        /// How much the top bar collapses: 0 everything; 1 without the model's subtitle and the tabs to come; 2 also
        /// without the model's title, the icon for the wordmark; 3 also the run state's text (its dot stays) and the
        /// progress text (its bar stays).
        /// </summary>
        public const int MaxTopBarLevel = 3;

        /// <summary>The texts of the top bar (what its width depends on).</summary>
        public struct TopBarTexts
        {
            public string ModelTitle, ModelSub, Time, Progress, RunState, Seed;
            public string[] Tabs, LaterTabs, RunButtons, Speeds, Ghosts;
        }

        /// <summary>The estimated width of the top bar at a collapse level.</summary>
        public static float TopBarWidth(TopBarTexts t, int level, HudDensity d = HudDensity.Comfortable)
        {
            float w = 8f + 16f;                                  // the bar's padding
            int groups = 0;
            w += level >= 2 ? 34f : 150f; groups++;              // the wordmark, or the icon
            float tabs = 2f * GroupInset;
            foreach (string s in t.Tabs ?? new string[0]) tabs += 28f + TextWidth(s, Body);
            if (level < 1) foreach (string s in t.LaterTabs ?? new string[0]) tabs += 28f + TextWidth(s, Body);
            w += tabs; groups++;
            if (level < 2)
            {
                float model = TextWidth(t.ModelTitle, Title);
                if (level < 1) model = Mathf.Max(model, TextWidth(t.ModelSub, Caption, false));
                w += model + 9f; groups++;
            }
            // the run status, a framed chip on one line: the time, the state badge, the progress (bar and its text)
            float badge = 12f + 2f + 6f + (level >= 3 ? 0f : 5f + TextWidth(t.RunState, Caption));
            float progress = ProgressBarWidth + (level >= 3 ? 0f : 6f + TextWidth(t.Progress, Caption, false));
            w += 2f * (ChipPadding + 1f) + TextWidth(t.Time, TimeSize) + 10f + badge + 12f + progress; groups++;
            float ctrls = 2f * GroupInset + 9f;
            foreach (string s in t.RunButtons ?? new string[0]) ctrls += ButtonWidth(s, d);
            foreach (string s in t.Speeds ?? new string[0]) ctrls += ButtonWidth(s, d);
            w += ctrls; groups++;
            w += ButtonWidth(t.Seed, d); groups++;
            foreach (string s in t.Ghosts ?? new string[0]) { w += 24f + TextWidth(s, Small); groups++; }
            return w + (groups - 1) * TopBarGap;
        }

        /// <summary>The least collapse level at which the top bar fits <paramref name="available"/> (the most when none does).</summary>
        public static int TopBarLevel(float available, TopBarTexts t, HudDensity d = HudDensity.Comfortable)
        {
            for (int level = 0; level < MaxTopBarLevel; level++)
                if (TopBarWidth(t, level, d) <= available) return level;
            return MaxTopBarLevel;
        }

        /// <summary>The run's progress bar in the run-status chip (panel units).</summary>
        public const float ProgressBarWidth = 96f;
    }
}
