using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SimuLean.Results.Charts;

namespace SimuLean.Results.Live
{
    /// <summary>A colour with alpha, 0xRRGGBBAA.</summary>
    public readonly struct UiColor
    {
        public readonly uint Rgba;
        public UiColor(uint rgba) { Rgba = rgba; }
        public static UiColor Rgb(int rgb, double alpha = 1) => new UiColor(((uint)rgb << 8) | (uint)System.Math.Round(System.Math.Max(0, System.Math.Min(1, alpha)) * 255));
        public int R => (int)(Rgba >> 24) & 255;
        public int G => (int)(Rgba >> 16) & 255;
        public int B => (int)(Rgba >> 8) & 255;
        public int A => (int)Rgba & 255;
        public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
        /// <summary>CSS / USS form: <c>rgb(…)</c> or <c>rgba(…)</c>.</summary>
        public string Css => A == 255 ? $"rgb({R}, {G}, {B})"
                                      : $"rgba({R}, {G}, {B}, {(A / 255.0).ToString("0.###", CultureInfo.InvariantCulture)})";
        public override string ToString() => Hex;
    }

    /// <summary>One theme's colours (<see cref="UiTokens.Dark"/>, <see cref="UiTokens.Light"/>).</summary>
    public sealed class UiTheme
    {
        public string Name { get; }
        /// <summary>The named colours in a fixed order: <c>panel</c>, <c>text</c>, <c>accent</c>, <c>good</c>…</summary>
        public IReadOnlyList<KeyValuePair<string, UiColor>> Colours => colours;
        /// <summary>The wordmark for this theme's background (<see cref="UiTokens.WordmarkDark"/> on dark).</summary>
        public BrandAsset Wordmark { get; }
        private readonly List<KeyValuePair<string, UiColor>> colours = new List<KeyValuePair<string, UiColor>>();
        private readonly Dictionary<string, UiColor> byName = new Dictionary<string, UiColor>();

        internal UiTheme(string name, BrandAsset wordmark) { Name = name; Wordmark = wordmark; }
        internal UiTheme Set(string name, UiColor c) { colours.Add(new KeyValuePair<string, UiColor>(name, c)); byName[name] = c; return this; }

        public UiColor this[string name] => byName[name];
        public UiColor Panel => byName["panel"];
        public UiColor Text => byName["text"];
        public UiColor Accent => byName["accent"];

        /// <summary>The colour of a KPI status (none = the secondary text colour).</summary>
        public UiColor Status(KpiStatus s)
            => s == KpiStatus.Good ? byName["good"] : s == KpiStatus.Warn ? byName["warn"] : s == KpiStatus.Bad ? byName["bad"] : byName["text-2"];
    }

    /// <summary>A brand file of the SimuLean kit and its rules of use.</summary>
    public sealed class BrandAsset
    {
        /// <summary>File name without extension (an SVG and, for the icon, a 512 px PNG).</summary>
        public string File { get; }
        /// <summary>Smallest height in pixels it may be drawn at; below it use the icon or the name in plain text.</summary>
        public int MinHeight { get; }
        /// <summary>Clear space to add on every side, as a fraction of the drawn height (the wordmark files already hold
        /// twice the L's foot in their view box: 0).</summary>
        public double ClearSpace { get; }
        internal BrandAsset(string file, int minHeight, double clearSpace) { File = file; MinHeight = minHeight; ClearSpace = clearSpace; }
    }

    /// <summary>
    /// The design tokens of SimuLean's runtime interface, defined once in the engine (no Unity): colours of the dark and
    /// light themes seeded from the brand, the state colours (<see cref="ChartPalette"/>), a 4-px spacing scale, radii,
    /// the type scale on Inter (the charts' font) and the brand assets with their rules. The Unity layer's style sheet is
    /// generated from <see cref="ToUss"/> and a test checks they match, so charts, panels and videos share one look.
    /// </summary>
    public static class UiTokens
    {
        /// <summary>Brand colours (LOGO.md): Simu, Lean and the next event, for light backgrounds and for dark ones, and
        /// the icon's background.</summary>
        public const int BrandSimu = 0x04342C, BrandLean = 0x1D9E75, BrandNext = 0xD85A30;
        public const int BrandSimuOnDark = 0xE1F5EE, BrandLeanOnDark = 0x5DCAA5, BrandNextOnDark = 0xF0997B, BrandIcon = 0x085041;

        public static readonly BrandAsset WordmarkLight = new BrandAsset("simulean-logo-light", 24, 0.0);
        public static readonly BrandAsset WordmarkDark = new BrandAsset("simulean-logo-dark", 24, 0.0);
        public static readonly BrandAsset Icon = new BrandAsset("simulean-icon", 16, 0.0);

        /// <summary>The spacing scale (px): s1 … s6.</summary>
        public static readonly IReadOnlyList<int> Spacing = new[] { 4, 8, 12, 16, 20, 24 };
        public const int RadiusSmall = 4, RadiusMedium = 8, RadiusLarge = 12;

        public const string Font = "Inter";
        /// <summary>The type scale (px): caption, small, body, title, heading, value, value-large (presentation).</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, int>> TypeScale = new[]
        {
            new KeyValuePair<string, int>("caption", 11), new KeyValuePair<string, int>("small", 12),
            new KeyValuePair<string, int>("body", 13), new KeyValuePair<string, int>("title", 14),
            new KeyValuePair<string, int>("heading", 17), new KeyValuePair<string, int>("value", 26),
            new KeyValuePair<string, int>("value-large", 34),
        };

        /// <summary>The default theme: a dark translucent panel reads better over a 3D scene.</summary>
        public static readonly UiTheme Dark = new UiTheme("dark", WordmarkDark)
            .Set("panel", UiColor.Rgb(0x0D1614, 0.86)).Set("panel-solid", UiColor.Rgb(0x0F1A18)).Set("panel-2", UiColor.Rgb(0xFFFFFF, 0.045))
            .Set("line", UiColor.Rgb(BrandSimuOnDark, 0.10)).Set("line-2", UiColor.Rgb(BrandSimuOnDark, 0.18))
            .Set("text", UiColor.Rgb(0xE8F2EE)).Set("text-2", UiColor.Rgb(0xA9BDB6)).Set("text-3", UiColor.Rgb(0x6F8780))
            .Set("accent", UiColor.Rgb(BrandLeanOnDark)).Set("accent-soft", UiColor.Rgb(BrandLeanOnDark, 0.16))
            .Set("next", UiColor.Rgb(BrandNextOnDark)).Set("next-soft", UiColor.Rgb(BrandNextOnDark, 0.16))
            .Set("good", UiColor.Rgb(BrandLeanOnDark)).Set("warn", UiColor.Rgb(0xF2CC40)).Set("bad", UiColor.Rgb(0xF2675C))
            .Set("track", UiColor.Rgb(BrandSimuOnDark, 0.08)).Set("dim", UiColor.Rgb(0x080E0D, 0.55));

        public static readonly UiTheme Light = new UiTheme("light", WordmarkLight)
            .Set("panel", UiColor.Rgb(0xFAFCFB, 0.93)).Set("panel-solid", UiColor.Rgb(0xFAFCFB)).Set("panel-2", UiColor.Rgb(BrandSimu, 0.04))
            .Set("line", UiColor.Rgb(BrandSimu, 0.10)).Set("line-2", UiColor.Rgb(BrandSimu, 0.18))
            .Set("text", UiColor.Rgb(BrandSimu)).Set("text-2", UiColor.Rgb(0x3E5E57)).Set("text-3", UiColor.Rgb(0x7F948F))
            .Set("accent", UiColor.Rgb(BrandLean)).Set("accent-soft", UiColor.Rgb(BrandLean, 0.12))
            .Set("next", UiColor.Rgb(BrandNext)).Set("next-soft", UiColor.Rgb(BrandNext, 0.12))
            .Set("good", UiColor.Rgb(BrandLean)).Set("warn", UiColor.Rgb(0xC7951A)).Set("bad", UiColor.Rgb(0xD33A2C))
            .Set("track", UiColor.Rgb(BrandSimu, 0.08)).Set("dim", UiColor.Rgb(0xF0F6F4, 0.55));

        public static UiTheme Theme(string name) => name == "light" ? Light : Dark;

        /// <summary>A state's colour (the charts' and the 3D views' — <see cref="ChartPalette.StateColor"/>).</summary>
        public static UiColor State(string state) => UiColor.Rgb(ChartPalette.StateColor(state));

        /// <summary>The states the legend names, in display order.</summary>
        public static readonly IReadOnlyList<string> CoreStates = new[] { "PROCESSING", "SETUP", "BLOCKED", "IDLE", "BREAKDOWN", "TRAVELING" };

        /// <summary>
        /// The tokens of <paramref name="theme"/> as USS custom properties on <c>:root</c> — the Unity style sheet's
        /// variables (<c>--sl-panel</c>, <c>--sl-state-processing</c>, <c>--sl-s2</c>, <c>--sl-font-body</c>…).
        /// </summary>
        public static string ToUss(UiTheme theme)
        {
            var sb = new StringBuilder();
            sb.Append("/* generated from SimuLean.Results.Live.UiTokens (").Append(theme.Name).Append(") — do not edit */\n");
            sb.Append(":root, .sl-theme {\n");   // the panel root, and the interface root that carries the sheet
            foreach (var kv in theme.Colours) sb.Append("    --sl-").Append(kv.Key).Append(": ").Append(kv.Value.Css).Append(";\n");
            foreach (string s in ChartPalette.StateOrder)
                sb.Append("    --sl-state-").Append(s.ToLowerInvariant().Replace('_', '-')).Append(": ").Append(State(s).Css).Append(";\n");
            for (int i = 0; i < Spacing.Count; i++) sb.Append("    --sl-s").Append(i + 1).Append(": ").Append(Spacing[i]).Append("px;\n");
            sb.Append("    --sl-r-sm: ").Append(RadiusSmall).Append("px;\n");
            sb.Append("    --sl-r-md: ").Append(RadiusMedium).Append("px;\n");
            sb.Append("    --sl-r-lg: ").Append(RadiusLarge).Append("px;\n");
            foreach (var kv in TypeScale) sb.Append("    --sl-font-").Append(kv.Key).Append(": ").Append(kv.Value).Append("px;\n");
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
