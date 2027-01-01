using System;
using System.Collections.Generic;

namespace SimuLean.Drawings
{
    /// <summary>The lines of some layers as a picture of one channel: how much of each point a line covers, 0 where there is none.</summary>
    public sealed class PlanPicture
    {
        /// <summary>A line at its strongest, as in <c>Tools/FloorPlan</c>.</summary>
        public const byte Line = 220;

        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>A byte for each point, row by row from the lowest y.</summary>
        public byte[] Grey { get; private set; }
        /// <summary>What it covers exactly, in the units of the drawing.</summary>
        public PlanBox Covers { get; private set; }
        /// <summary>Points for each unit of the drawing.</summary>
        public double Scale { get; private set; }

        /// <summary>Draws what <paramref name="layers"/> have in <paramref name="box"/>, and half a line round it, so that the lines on its edge are whole.</summary>
        /// <param name="longest">The points of the longest side, at most.</param>
        /// <param name="finest">The points for each unit, at most.</param>
        /// <param name="thick">How thick a line is, in units; never less than 1.2 points.</param>
        public static PlanPicture Of(IEnumerable<PlanLayer> layers, PlanBox box, int longest, double finest, double thick)
        {
            longest = Math.Max(8, longest / 4 * 4);
            double scale = Math.Min(finest, longest / Math.Max(box.Longest + thick, 1e-9));
            double edge = Math.Max(thick / 2, 1.5 / scale);
            box = box.Grown(edge);
            scale = Math.Min(finest, longest / box.Longest);
            // sides that a compressed texture can have
            int Side(double length) => Math.Min(longest, Math.Max(4, (int)Math.Ceiling(length * scale / 4 - 1e-6) * 4));
            int w = Side(box.Width), h = Side(box.Height);
            var made = new PlanPicture { Width = w, Height = h, Grey = new byte[w * h], Scale = scale, Covers = new PlanBox(box.X0, box.Y0, box.X0 + w / scale, box.Y0 + h / scale) };
            double half = Math.Max(1.2, thick * scale) / 2;
            var near = new PlanBox(-half - 1, -half - 1, w + half + 1, h + half + 1);
            foreach (var layer in layers)
                layer.Segments((ax, ay, bx, by) =>
                {
                    // from the corner before the scale: the coordinates may be large, and the picture is small
                    ax = (ax - box.X0) * scale; ay = (ay - box.Y0) * scale; bx = (bx - box.X0) * scale; by = (by - box.Y0) * scale;
                    if (near.Clip(ref ax, ref ay, ref bx, ref by)) made.Stroke(ax, ay, bx, by, half);
                });
            return made;
        }

        // Each point takes the part that the line covers by its distance to it. It goes along the longer way of the line, and across only as far as it is thick.
        private void Stroke(double ax, double ay, double bx, double by, double half)
        {
            bool steep = Math.Abs(by - ay) > Math.Abs(bx - ax);
            if (steep) (ax, ay, bx, by) = (ay, ax, by, bx);
            if (ax > bx) (ax, ay, bx, by) = (bx, by, ax, ay);
            double dx = bx - ax, dy = by - ay, length = Math.Sqrt(dx * dx + dy * dy), slope = dx > 0 ? dy / dx : 0;
            double ux = length > 0 ? dx / length : 1, uy = length > 0 ? dy / length : 0;
            int along = steep ? Height : Width, across = steep ? Width : Height;
            double reach = (half + 0.5) * Math.Sqrt(1 + slope * slope) + 0.5;
            int first = Math.Max(0, (int)Math.Floor(ax - half - 0.5)), last = Math.Min(along - 1, (int)Math.Ceiling(bx + half + 0.5));
            for (int u = first; u <= last; u++)
            {
                double x = u + 0.5, middle = ay + (Math.Min(bx, Math.Max(ax, x)) - ax) * slope;
                int low = Math.Max(0, (int)Math.Floor(middle - reach)), high = Math.Min(across - 1, (int)Math.Ceiling(middle + reach));
                for (int v = low; v <= high; v++)
                {
                    double px = x - ax, py = v + 0.5 - ay, t = px * ux + py * uy;
                    double off;
                    if (t <= 0) off = Math.Sqrt(px * px + py * py);
                    else if (t >= length) { px -= dx; py -= dy; off = Math.Sqrt(px * px + py * py); }
                    else off = Math.Abs(px * uy - py * ux);
                    double covered = half + 0.5 - off;
                    if (covered <= 0) continue;
                    byte grey = covered >= 1 ? Line : (byte)(covered * Line);
                    int at = steep ? u * Width + v : v * Width + u;
                    if (Grey[at] < grey) Grey[at] = grey;
                }
            }
        }
    }
}
