using System;
using System.Collections.Generic;
using System.Linq;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The settings that a released version wrote in its model files and this one no longer has: the one place where they are
    /// understood. The reader passes each element through it before it looks at its settings, so the engine itself knows only
    /// the names of today. An entry changes what was read into what is used now and returns the warning that says so (never
    /// silence), or refuses what cannot be translated, saying the way out. An entry stays for a year after the release that
    /// took the name away.
    /// </summary>
    public static class OldNames
    {
        /// <summary>By element type: changes the settings read, in place, and returns the warning (null: nothing old in them).</summary>
        private static readonly Dictionary<string, Func<Dictionary<string, object>, string>> Table =
            new Dictionary<string, Func<Dictionary<string, object>, string>>(StringComparer.Ordinal)
            {
                ["MilkRun"] = FixedToursOnly,   // gone in 1.6.0
            };

        /// <summary>The settings of an element with their names of today: the same object when it has no old one.</summary>
        internal static object Translate(string type, string owner, object settings)
        {
            if (type == null || !(settings is Dictionary<string, object> read) || !Table.TryGetValue(type, out var entry)) return settings;
            var now = new Dictionary<string, object>(read);
            string warning;
            try { warning = entry(now); }
            catch (FormatException e) { throw new FormatException($"{owner}: {e.Message}", e); }
            if (warning == null) return settings;
            SimLog.Warning($"[SimuLean] {owner}: {warning}");
            return now;
        }

        /// <summary>What there is to say of a milk run that was not on fixed tours, also in a scene, whose saved fields Unity reads.</summary>
        /// <param name="mode">Its <c>tourMode</c>.</param>
        /// <param name="where">What holds it: "file", "model".</param>
        public static string NoTourMode(string mode, string where)
            => $"has no tourMode '{mode}' since SimuLean 1.6.0: it keeps its fixed tours only. For trains that take " +
               "the requests as they come, give a Resource Team with a capacity and rounds as the Transport By of each origin; " +
               $"SimuLean 1.5.1 still runs the {where} as it is.";

        // The milk run that chose its way on demand was taken away; every file wrote its settings, also those of fixed tours,
        // where none of them did anything.
        private static string FixedToursOnly(Dictionary<string, object> settings)
        {
            if (settings.TryGetValue("tourMode", out object mode) && !(mode is string m && m == "Fixed"))
                throw new FormatException("the milk run " + NoTourMode(mode as string, "file"));
            var gone = new[] { "tourMode", "policy", "assignment", "oneStopPerTrip", "fillTimeout", "loadTimeout", "requestOrder", "deliveryOrder",
                               "requestFields", "pickups", "namedOrders" }.Where(settings.Remove).ToList();
            return gone.Count == 0 ? null
                 : $"the file is of a SimuLean before 1.6.0, and {string.Join(", ", gone)} are no longer settings of a milk run. They did nothing on its " +
                   "fixed tours: they are left out, and nothing changes. Export the model again, or take them out of the file, and this warning goes.";
        }
    }
}
