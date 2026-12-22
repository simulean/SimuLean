using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A floor heat map with a legend (the network's congestion, a walk grid's footfall): what the runtime HUD's
    /// legend bar, a capture and a take need to show it — one contract, so every heat map reads alike.</summary>
    public interface IHeatMapLegend
    {
        /// <summary>True while the map is shown with its legend on (drawn yet or not).</summary>
        bool LegendWanted { get; }
        /// <summary>True when its legend picture is to be drawn now (wanted, the map drawn, the picture made).</summary>
        bool LegendShown { get; }
        /// <summary>The legend as a picture (null until the first colouring).</summary>
        Texture2D Legend { get; }
        /// <summary>What the legend says: the statistic, and the value at its red end.</summary>
        string LegendTitle { get; }
        string LegendTop { get; }
    }

    /// <summary>
    /// What the floor heat maps share: the colour scale (green → yellow → red), the value painted red by default (a
    /// percentile of the busy values), the legend picture and where it is drawn — on screen, in the HUD's legend bar
    /// (<see cref="ShownElsewhere"/>), composited into captures and takes. Views only: nothing of the model is read here.
    /// </summary>
    public static class HeatMapLegend
    {
        /// <summary>The legend's size on a 720-pixel-high picture (scaled with the picture's height) and its margin.</summary>
        public const float Width = 220f, Height = 58f, Margin = 12f;
        private const int PixelsPerUnit = 2;   // rasterised at twice that size: sharp when scaled up

        /// <summary>The enabled heat maps, in the order they were enabled.</summary>
        public static IReadOnlyList<IHeatMapLegend> Maps => maps;
        private static readonly List<IHeatMapLegend> maps = new List<IHeatMapLegend>();
        public static void Register(IHeatMapLegend map) { if (map != null && !maps.Contains(map)) maps.Add(map); }
        public static void Unregister(IHeatMapLegend map) => maps.Remove(map);

        /// <summary>Set by the runtime HUD: true while its legend bar shows the heat maps' legends, so the screen corner
        /// shows none (they would sit under the HUD's left rail). Captures and takes still composite theirs.</summary>
        public static System.Func<bool> ShownElsewhere;

        /// <summary>The colour of a value over the scale (0 green, 0.5 yellow, 1 and over red).</summary>
        public static Color HeatColor(float t)
        {
            t = Mathf.Clamp01(t);
            Color green = new Color(0.20f, 0.75f, 0.30f), yellow = new Color(0.98f, 0.85f, 0.15f), red = new Color(0.90f, 0.15f, 0.12f);
            return t < 0.5f ? Color.Lerp(green, yellow, t * 2f) : Color.Lerp(yellow, red, (t - 0.5f) * 2f);
        }

        /// <summary>The nearest-rank <paramref name="percentile"/> (0–1) of the values above 0; 0 when there is none.</summary>
        public static float PercentileOfBusy(IReadOnlyList<float> values, float percentile)
        {
            var busy = new List<float>();
            if (values != null) foreach (float v in values) if (v > 0f) busy.Add(v);
            if (busy.Count == 0) return 0f;
            busy.Sort();
            return busy[Mathf.Clamp(Mathf.CeilToInt(percentile * busy.Count) - 1, 0, busy.Count - 1)];
        }

        /// <summary>Draws a legend (a title, the colour scale, 0 and <paramref name="top"/> at its ends) into
        /// <paramref name="legend"/>, made when null.</summary>
        public static void Draw(ref Texture2D legend, string title, string top, string name)
        {
            int k = PixelsPerUnit, w = (int)Width * k, h = (int)Height * k;
            var px = new Color[w * h];   // top-down here, flipped into the texture
            var panel = new Color(0.043f, 0.12f, 0.165f, 0.72f);
            for (int i = 0; i < px.Length; i++) px[i] = panel;
            void Blend(int x, int y, Color c, float a)
            {
                if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f) return;
                a = Mathf.Min(1f, a);
                var d = px[y * w + x];
                float oa = a + d.a * (1f - a);
                Color o = oa > 0f ? (c * a + d * d.a * (1f - a)) / oa : c;
                o.a = oa;
                px[y * w + x] = o;
            }
            for (int y = 24 * k; y < 34 * k; y++)
                for (int x = 8 * k; x < w - 8 * k; x++) Blend(x, y, HeatColor((x - 8f * k) / (w - 16f * k - 1)), 1f);
            var bold = SimuLean.Results.Charts.ChartFonts.SemiBold;
            var regular = SimuLean.Results.Charts.ChartFonts.Regular;
            float ts = 13f * k, vs = 12f * k;
            bold.Draw(title, 8 * k, 4 * k + bold.AscentPx(ts), ts, (x, y, c) => Blend(x, y, Color.white, c));
            regular.Draw("0", 8 * k, 37 * k + regular.AscentPx(vs), vs, (x, y, c) => Blend(x, y, Color.white, c));
            regular.Draw(top, w - 8 * k - regular.Measure(top, vs), 37 * k + regular.AscentPx(vs), vs, (x, y, c) => Blend(x, y, Color.white, c));
            if (legend == null)
                legend = new Texture2D(w, h, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave, name = name };
            var rows = new Color[px.Length];
            for (int y = 0; y < h; y++) System.Array.Copy(px, y * w, rows, (h - 1 - y) * w, w);
            legend.SetPixels(rows);
            legend.Apply(false);
        }

        // the legends drawn now, in order: bottom left, stacked upwards
        private static IEnumerable<Texture2D> Shown()
        {
            foreach (var map in maps)
                if (map != null && !(map is Object o && o == null) && map.LegendShown) yield return map.Legend;
        }

        /// <summary>Draws the legends of the heat maps shown now over <paramref name="target"/> (a capture's or a take's frame
        /// of <paramref name="width"/> × <paramref name="height"/>): bottom left, sized with the frame's height, stacked
        /// upwards. Read-only for the model.</summary>
        public static int Composite(RenderTexture target, int width, int height)
        {
            int drawn = 0;
            float u = height / 720f;
            RenderTexture prev = null;
            foreach (var texture in Shown())
            {
                if (drawn == 0) { prev = RenderTexture.active; RenderTexture.active = target; GL.PushMatrix(); GL.LoadPixelMatrix(0, width, height, 0); }
                float y = height - (Margin + Height) * u * (drawn + 1) - Margin * u * drawn;
                Graphics.DrawTexture(new Rect(Margin * u, y, Width * u, Height * u), texture);
                drawn++;
            }
            if (drawn > 0) { GL.PopMatrix(); RenderTexture.active = prev; }
            return drawn;
        }

        /// <summary>Draws the legends on screen (a map's <c>OnGUI</c>; the first registered map draws them all, so two maps
        /// never draw over each other), unless the HUD's legend bar shows them.</summary>
        public static void OnGui(IHeatMapLegend caller)
        {
            if (ShownElsewhere != null && ShownElsewhere()) return;
            IHeatMapLegend first = null;
            foreach (var map in maps) if (map != null && map.LegendShown) { first = map; break; }
            if (first != caller) return;
            int drawn = 0;
            foreach (var texture in Shown())
            {
                GUI.DrawTexture(new Rect(Margin, Screen.height - (Height + Margin) * (drawn + 1), Width, Height), texture);
                drawn++;
            }
        }
    }
}
