using System.Collections.Generic;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    /// <summary>The HUD's colours as Unity colours, from the engine's tokens (one source with the charts).</summary>
    public static class HudColors
    {
        public static Color Of(UiColor c) => new Color32((byte)c.R, (byte)c.G, (byte)c.B, (byte)c.A);
        public static Color State(string state) => Of(UiTokens.State(state));
        public static Color Status(UiTheme theme, KpiStatus s) => Of(theme.Status(s));
        public static Color Rgb(int rgb) => Of(UiColor.Rgb(rgb));

        /// <summary>The engine charts' theme in the HUD's colours (a chart in a panel reads as part of it).</summary>
        public static SimuLean.Results.Charts.ChartTheme ChartTheme(UiTheme theme)
        {
            bool light = theme == UiTokens.Light;
            int Hex(UiColor c) => (c.R << 16) | (c.G << 8) | c.B;
            return new SimuLean.Results.Charts.ChartTheme
            {
                Background = Hex(theme["panel-solid"]), Text = Hex(theme.Text), Muted = Hex(theme["text-3"]),
                Grid = light ? 0xE3EAE8 : 0x1E2A27, Axis = light ? 0xC3CFCB : 0x354340, Whisker = Hex(theme.Text),
            };
        }
    }

    /// <summary>A small line chart of a tile's last values, with its target as a dashed line (drawn, no texture).</summary>
    public sealed class Sparkline : VisualElement
    {
        private IReadOnlyList<double> values = System.Array.Empty<double>();
        private double target = double.NaN;
        private Color colour = Color.white, guide = Color.gray;

        public Sparkline()
        {
            AddToClassList("sl-spark");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Set(IReadOnlyList<double> v, double targetValue, Color line, Color targetColour)
        {
            values = v ?? System.Array.Empty<double>(); target = targetValue; colour = line; guide = targetColour;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            if (values.Count < 2) return;
            float w = contentRect.width, h = contentRect.height;
            if (w <= 4 || h <= 4) return;
            double min = double.MaxValue, max = double.MinValue;
            foreach (double v in values) { if (v < min) min = v; if (v > max) max = v; }
            if (!double.IsNaN(target)) { min = System.Math.Min(min, target); max = System.Math.Max(max, target); }
            double span = max - min;
            if (span <= 0) { span = System.Math.Max(1e-9, System.Math.Abs(max) * 0.1 + 1e-9); min -= span / 2; }
            float X(int i) => 2 + i * (w - 4) / (values.Count - 1);
            float Y(double v) => (float)(h - 3 - (v - min) / span * (h - 6));
            var p = ctx.painter2D;
            if (!double.IsNaN(target))
            {
                p.strokeColor = guide; p.lineWidth = 1;
                float ty = Y(target);
                for (float x = 2; x < w - 2; x += 6) { p.BeginPath(); p.MoveTo(new Vector2(x, ty)); p.LineTo(new Vector2(Mathf.Min(x + 3, w - 2), ty)); p.Stroke(); }
            }
            p.fillColor = new Color(colour.r, colour.g, colour.b, 0.12f);
            p.BeginPath();
            p.MoveTo(new Vector2(X(0), h));
            for (int i = 0; i < values.Count; i++) p.LineTo(new Vector2(X(i), Y(values[i])));
            p.LineTo(new Vector2(X(values.Count - 1), h));
            p.ClosePath();
            p.Fill();
            p.strokeColor = colour; p.lineWidth = 1.8f; p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(X(0), Y(values[0])));
            for (int i = 1; i < values.Count; i++) p.LineTo(new Vector2(X(i), Y(values[i])));
            p.Stroke();
            p.fillColor = colour;
            p.BeginPath();
            p.Arc(new Vector2(X(values.Count - 1), Y(values[values.Count - 1])), 2.6f, 0, 360);
            p.Fill();
        }
    }

    /// <summary>A horizontal bar of shares (a station's time per state, a team's members), each in its colour.</summary>
    public sealed class SegmentBar : VisualElement
    {
        private readonly List<(float share, Color colour)> parts = new List<(float, Color)>();
        private Color track = new Color(1, 1, 1, 0.08f);
        private float gap;

        public SegmentBar(float gapPx = 0)
        {
            gap = gapPx;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Set(IEnumerable<(float share, Color colour)> segments, Color trackColour)
        {
            parts.Clear();
            if (segments != null) parts.AddRange(segments);
            track = trackColour;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width, h = contentRect.height;
            if (w <= 0 || h <= 0) return;
            var p = ctx.painter2D;
            Rect(p, 0, w, h, track);
            float x = 0, total = 0;
            foreach (var s in parts) total += Mathf.Max(0, s.share);
            float scale = total > 1 ? 1 / total : 1;
            foreach (var (share, colour) in parts)
            {
                float sw = Mathf.Max(0, share) * scale * w;
                if (sw <= 0.2f) continue;
                Rect(p, x, Mathf.Max(0.5f, sw - gap), h, colour);
                x += sw;
            }
        }

        private static void Rect(Painter2D p, float x, float w, float h, Color c)
        {
            p.fillColor = c;
            p.BeginPath();
            p.MoveTo(new Vector2(x, 0)); p.LineTo(new Vector2(x + w, 0)); p.LineTo(new Vector2(x + w, h)); p.LineTo(new Vector2(x, h));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>A fill bar (a queue's content against its capacity) with a mark (its peak).</summary>
    public sealed class FillBar : VisualElement
    {
        private float fill, mark = -1;
        private Color colour = Color.white, track = new Color(1, 1, 1, 0.08f), markColour = Color.gray;

        public FillBar()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Set(float fillFraction, float markFraction, Color fillColour, Color trackColour, Color markLine)
        {
            fill = Mathf.Clamp01(fillFraction); mark = markFraction; colour = fillColour; track = trackColour; markColour = markLine;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width, h = contentRect.height;
            if (w <= 0 || h <= 0) return;
            var p = ctx.painter2D;
            Box(p, 0, w, h, track);
            if (fill > 0) Box(p, 0, Mathf.Max(2, fill * w), h, colour);
            if (mark >= 0 && mark <= 1)
            {
                p.strokeColor = markColour; p.lineWidth = 2;
                p.BeginPath(); p.MoveTo(new Vector2(mark * w, -2)); p.LineTo(new Vector2(mark * w, h + 2)); p.Stroke();
            }
        }

        private static void Box(Painter2D p, float x, float w, float h, Color c)
        {
            p.fillColor = c;
            p.BeginPath();
            p.MoveTo(new Vector2(x, 0)); p.LineTo(new Vector2(x + w, 0)); p.LineTo(new Vector2(x + w, h)); p.LineTo(new Vector2(x, h));
            p.ClosePath();
            p.Fill();
        }
    }
}
