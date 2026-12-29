using System.Collections.Generic;
using System.Globalization;
using SimuLean.Results;
using SimuLean.Results.Live;

namespace SimuLean.Unity
{
    /// <summary>
    /// The run's values as the runtime HUD last captured them (<see cref="SimHud"/> publishes each capture here, on the
    /// main thread), for the views that write numbers into the scene — element labels, the Recorder's captions — so they
    /// read the one capture instead of the elements' statistics. Read-only; empty before the first capture.
    /// <para>Placeholders (<see cref="Fill"/>): <c>{kpi:name}</c>, <c>{metric:path}</c> (any <see cref="MetricPath"/>:
    /// <c>Exit.output</c>, <c>team:Ops.utilization</c>), <c>{state:E}</c>, <c>{util:E}</c>, <c>{content:E}</c>,
    /// <c>{input:E}</c>, <c>{output:E}</c>, <c>{wip}</c> — an element argument left out means the label's own element.</para>
    /// </summary>
    public static class LiveValues
    {
        /// <summary>Counts the captures published (a view refills its text when it changes).</summary>
        public static int Version { get; private set; }

        /// <summary>The last capture (null before one).</summary>
        public static RunResults Results { get; private set; }
        private static HashSet<string> kpiNames = new HashSet<string>();

        /// <summary>Publishes a capture (the HUD's, each refresh).</summary>
        public static void Publish(RunResults results)
        {
            Results = results;
            Version++;
            var names = new HashSet<string>();
            var model = results?.Find(ResultScope.Model, "model");
            if (model != null)
                foreach (var m in model.Metrics)
                    if (m.Key.StartsWith(ResultMetrics.KpiPrefix, System.StringComparison.Ordinal)) names.Add(m.Key.Substring(ResultMetrics.KpiPrefix.Length));
            kpiNames = names;
        }

        /// <summary>Forgets the capture (a new run, the HUD gone).</summary>
        public static void Clear() { Results = null; kpiNames = new HashSet<string>(); Version++; }

        /// <summary>The value of one placeholder (<paramref name="kind"/>, <paramref name="arg"/>) — null when it is not one
        /// of these kinds, "–" when it is but has no value yet. <paramref name="self"/> is the element an argument-less
        /// placeholder means.</summary>
        public static string Value(string kind, string arg, string self = null)
        {
            string element = string.IsNullOrEmpty(arg) ? self : arg;
            switch (kind)
            {
                case "kpi":
                    return Number(arg != null && MetricPath.TryParse(arg, kpiNames, out var kp) ? kp.Read(Results) : double.NaN, "");
                case "metric":
                    return Number(arg != null && MetricPath.TryParse(arg, kpiNames, out var mp) ? mp.Read(Results) : double.NaN, "");
                case "content": case "input": case "output":
                    return Number(Read(element, kind), "N0");
                case "util":
                    double u = Read(element, ResultMetrics.Utilization);
                    return double.IsNaN(u) ? "–" : (u * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
                case "state":
                    return Results?.Now != null && element != null && Results.Now.Elements.TryGetValue(element, out var st)
                        ? SimHud.StateName(st.State) : "–";
                case "wip":
                    if (Results == null) return "–";
                    double wip = Results.Now?.LoadsUnderWay ?? 0;   // as the HUD's tile
                    foreach (var o in Results.Of(ResultScope.Element))
                        if (o.Group.Length == 0 && o.Type != "Sink" && !o.Type.EndsWith("Source", System.StringComparison.Ordinal)
                            && o.TryGet(ResultMetrics.Content, out double c)) wip += c;
                    return Number(wip, "N0");
            }
            return null;
        }

        /// <summary>A text with its live placeholders filled (others left as written).</summary>
        public static string Fill(string template, string self = null)
            => SimRecorder.FillTemplate(template, (kind, arg) => Value(kind, arg, self));

        private static double Read(string element, string metric)
        {
            if (Results == null || string.IsNullOrEmpty(element)) return double.NaN;
            var o = Results.Find(ResultScope.Element, element);
            return o != null && o.TryGet(metric, out double v) ? v : double.NaN;
        }

        private static string Number(double v, string format) => KpiDisplay.FormatNumber(v, format);
    }
}
