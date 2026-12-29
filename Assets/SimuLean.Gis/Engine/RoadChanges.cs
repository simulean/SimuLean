using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;

namespace SimuLean.Gis
{
    /// <summary>What a map changed in a network that had another one: the places that moved, and the kilometres of each class of road.</summary>
    public static class RoadChanges
    {
        /// <summary>The kilometres of <paramref name="tracks"/> by class, without <paramref name="access"/>: the ways between a place and its road are not roads of the map.</summary>
        public static SortedDictionary<string, double> KilometresByClass(IEnumerable<NetworkTrackConfig> tracks, string access)
        {
            var km = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var t in tracks)
                if (t.Profile != access) km[t.Profile ?? ""] = (km.TryGetValue(t.Profile ?? "", out double had) ? had : 0) + t.Length / 1000;
            return km;
        }

        /// <summary>The places of <paramref name="made"/> that stood in the scene (<paramref name="standing"/>) and that the roads before
        /// (<paramref name="had"/>) did not reach: kept from an older map or put by hand. The drawing may have changed its scale since they
        /// were placed, so where they stood tells nothing of the ground.</summary>
        public static List<string> NotInTheMapBefore(IEnumerable<string> standing, IEnumerable<NetworkTrackConfig> had, RoadImportResult made)
        {
            var reached = new HashSet<string>(had.SelectMany(t => new[] { t.From, t.To }), StringComparer.Ordinal);
            var stood = new HashSet<string>(standing.Where(id => !reached.Contains(id)), StringComparer.Ordinal);
            return made.Report.Places.Select(p => p.Key).Where(stood.Contains).ToList();
        }

        /// <summary>The metres of the ground each place moved: not those of the drawing, which another scale moves whole. <paramref name="before"/>:
        /// where they stood on the Earth, as drawn at <paramref name="scaleBefore"/>; those of <paramref name="notBefore"/> (<see cref="NotInTheMapBefore"/>) are left out.</summary>
        public static IEnumerable<KeyValuePair<string, double>> Moved(IReadOnlyDictionary<string, GeoPoint> before, double scaleBefore, RoadImportResult made, double scale,
            ICollection<string> notBefore = null)
        {
            foreach (string id in made.Report.Places.Select(p => p.Key))
            {
                if (!before.TryGetValue(id, out var was) || notBefore != null && notBefore.Contains(id)) continue;
                var n = made.Network.Nodes.Find(o => o.Id == id);
                double metres = was.DistanceTo(made.Projection.ToGeo(n.X * scale, n.Z * scale));
                // (a transform keeps seven figures: metres, on a map of a continent; and each drawing rounds both coordinates of a place)
                if (metres >= 1 + 1e-6 * scale * Math.Sqrt(n.X * n.X + n.Z * n.Z) + Math.Sqrt(0.5) * RoadImport.Grain * (scaleBefore + scale)) yield return new KeyValuePair<string, double>(id, metres);
            }
        }

        /// <summary>In sentences. <paramref name="moved"/>: the metres of the ground each place moved. The limits, when given, are those of the
        /// classes: one that a person changed in the roads is lost with them. <paramref name="notBefore"/>: the places not compared.</summary>
        public static List<string> Told(IEnumerable<KeyValuePair<string, double>> moved, SortedDictionary<string, double> before, SortedDictionary<string, double> after,
            IEnumerable<NetworkProfileConfig> limitsBefore = null, IEnumerable<NetworkProfileConfig> limitsAfter = null, ICollection<string> notBefore = null)
        {
            const double Least = 0.01;      // (km, km/h: less is the rounding of lengths and speeds)
            string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            string Far(double metres) => metres < 1000 ? metres.ToString("0", CultureInfo.InvariantCulture) + " m" : N(metres / 1000) + " km";
            double In(SortedDictionary<string, double> km, string of) => km.TryGetValue(of, out double v) ? v : 0;
            var said = new List<string>();
            var places = moved.OrderByDescending(p => p.Value).ToList();
            if (places.Count > 0)
                said.Add($"Places moved: {string.Join(", ", places.Take(10).Select(p => $"'{p.Key}' {Far(p.Value)}"))}{(places.Count > 10 ? $" and {places.Count - 10} more, less" : "")}.");
            if (notBefore != null && notBefore.Count > 0)
                said.Add($"Places of the scene that the map before did not have, put where the files say: {string.Join(", ", notBefore.Take(10).Select(p => $"'{p}'"))}{(notBefore.Count > 10 ? $" and {notBefore.Count - 10} more" : "")}.");
            var all = before.Keys.Union(after.Keys).OrderBy(c => c, StringComparer.Ordinal).ToList();
            var other = all.Where(c => Math.Abs(In(after, c) - In(before, c)) >= Least).ToList();
            if (other.Count > 0)
                said.Add($"Kilometres of road by class, before → after: {string.Join(", ", other.Select(c => $"{(c.Length > 0 ? c : "(no class)")} {N(In(before, c))} → {N(In(after, c))}"))}." +
                         (other.Count < all.Count ? " The other classes have what they had." : ""));
            var limits = new List<string>();
            foreach (var had in limitsBefore ?? new NetworkProfileConfig[0])
                if (limitsAfter?.FirstOrDefault(p => p.Id == had.Id) is NetworkProfileConfig has && Math.Abs(has.MaxSpeed - had.MaxSpeed) * 3.6 >= Least)
                    limits.Add($"{had.Id} {Limit(had.MaxSpeed)} → {Limit(has.MaxSpeed)}{(has.MaxSpeed > 0 || had.MaxSpeed > 0 ? " km/h" : "")}");
            string Limit(double metresPerSecond) => metresPerSecond > 0 ? N(metresPerSecond * 3.6) : "none";
            if (limits.Count > 0) said.Add($"Limits of the classes of road, before → after: {string.Join(", ", limits)}.");
            if (said.Count == 0) said.Add("No place moved, and each class of road has the kilometres it had.");
            return said;
        }
    }
}
