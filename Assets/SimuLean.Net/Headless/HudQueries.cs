using System;
using SimuLean.Results.Live;
using SimuLean.Serialization;

namespace SimuLean.Headless
{
    /// <summary>A live interface's query filled from a model's config: what the statistics do not carry (capacities).</summary>
    public static class HudQueries
    {
        /// <summary>A query with the element capacities <paramref name="config"/> gives (a million or more counts as none).</summary>
        public static HudQuery FromConfig(SimulationConfig config)
        {
            var q = new HudQuery();
            if (config?.Elements == null) return q;
            foreach (var e in config.Elements)
            {
                if (e?.Settings == null || string.IsNullOrEmpty(e.Name)) continue;
                double c;
                try { c = e.Get("capacity", double.NaN); }
                catch (ArgumentException) { continue; }
                if (c >= 1 && c < 1e6) q.Capacities[e.Name] = c;
            }
            return q;
        }
    }
}
