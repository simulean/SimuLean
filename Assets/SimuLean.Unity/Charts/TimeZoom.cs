using System;

namespace SimuLean.Unity
{
    /// <summary>
    /// The time window of a Gantt that is zoomed with the wheel and dragged: from one window to the next, kept inside the whole run.
    /// (0, 0) is the whole run, as in <see cref="SimuLean.Results.Charts.ChartQuery.From"/>.
    /// </summary>
    public static class TimeZoom
    {
        /// <summary>The closest zoom, as a share of the whole run.</summary>
        public const double Closest = 1e-5;

        /// <summary>The window <paramref name="factor"/> times as long (below 1 = closer), with the time <paramref name="at"/> left where it was.</summary>
        public static (double from, double to) Zoom((double from, double to) window, double at, double factor, (double from, double to) whole)
        {
            var w = window.to > window.from ? window : whole;
            double all = whole.to - whole.from, span = Math.Max(all * Closest, (w.to - w.from) * factor);
            if (!(all > 0) || span >= all * (1 - 1e-9)) return (0, 0);
            at = Math.Max(w.from, Math.Min(w.to, at));
            return Inside(at - (at - w.from) / (w.to - w.from) * span, span, whole);
        }

        /// <summary>The window moved by <paramref name="by"/>; the whole run stays as it is.</summary>
        public static (double from, double to) Move((double from, double to) window, double by, (double from, double to) whole)
            => window.to > window.from ? Inside(window.from + by, window.to - window.from, whole) : window;

        /// <summary>The window between two times set by hand (the ends of a slider), no closer than <see cref="Closest"/>.</summary>
        public static (double from, double to) Between(double from, double to, (double from, double to) whole)
        {
            double all = whole.to - whole.from, span = Math.Max(all * Closest, to - from);
            return !(all > 0) || span >= all * (1 - 1e-6) ? (0, 0) : Inside(from, span, whole);
        }

        private static (double from, double to) Inside(double from, double span, (double from, double to) whole)
        {
            from = Math.Max(whole.from, Math.Min(whole.to - span, from));
            return (from, from + span);
        }
    }
}
