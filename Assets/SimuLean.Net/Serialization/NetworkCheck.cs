using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimuLean.Serialization
{
    /// <summary>What is hardly ever meant in a transport network's settings, in words: a value the model accepts and that acts
    /// otherwise than it reads.</summary>
    public static class NetworkCheck
    {
        /// <summary>A speed factor above this is told: it multiplies the limits, and 80 for 0.8 takes them away.</summary>
        public const double HighestUsualFactor = 2;

        /// <summary>Tracks this many times as long as they are drawn make a drawing to scale, not a road with bends.</summary>
        public const double DrawnToScale = 3;

        /// <summary>A speed limit above this is told (m/s, 250 km/h): no road has it, and km/h typed as m/s gives it from 70 on. It
        /// is taken as it is: what an import refuses, above 500 km/h, is a class's speed in km/h.</summary>
        public const double HighestUsualLimit = 250 / 3.6;

        /// <summary>One line for all the tracks whose limit, their own or their class's, is above <see cref="HighestUsualLimit"/>.</summary>
        public static string HighLimits(NetworkConfig network)
        {
            int n = 0;
            double most = 0;
            string where = null;
            foreach (var t in network?.Tracks ?? new List<NetworkTrackConfig>())
            {
                if (t == null) continue;
                double limit = t.MaxSpeed > 0 ? t.MaxSpeed : string.IsNullOrWhiteSpace(t.Profile) ? 0 : network.Profiles?.Find(p => p?.Id?.Trim() == t.Profile.Trim())?.MaxSpeed ?? 0;
                if (!(limit > HighestUsualLimit)) continue;
                n++;
                if (!(limit > most)) continue;
                most = limit;
                where = $"{t.From}-{t.To}" + (t.MaxSpeed > 0 ? "" : $" (of its class, '{t.Profile.Trim()}')");
            }
            return n == 0 ? null : $"Network: {n} track(s) have a speed limit above {N(HighestUsualLimit * 3.6)} km/h, more than any road has. The highest, of {where}, is {N(most)} m/s: {N(most * 3.6)} km/h. " +
                                   $"A limit is given in m/s: {N(most)} km/h would be {N(Math.Round(most / 3.6, 1))}. For no limit, give 0.";
        }

        private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>One line per class of tracks whose speed factor is above <see cref="HighestUsualFactor"/>.</summary>
        public static IEnumerable<string> HighFactors(NetworkConfig network)
        {
            foreach (var p in network?.Profiles ?? new List<NetworkProfileConfig>())
            {
                if (p == null || !(p.SpeedFactor > HighestUsualFactor)) continue;
                // the limits its tracks have: one of their own goes before the class's
                var limits = (network.Tracks ?? new List<NetworkTrackConfig>()).Where(t => t != null && t.Profile?.Trim() == p.Id?.Trim()).Select(t => t.MaxSpeed > 0 ? t.MaxSpeed : p.MaxSpeed).Where(v => v > 0).ToList();
                if (limits.Count == 0 && p.MaxSpeed > 0) limits.Add(p.MaxSpeed);
                string Km(double v) => Math.Round(v * 3.6).ToString(CultureInfo.InvariantCulture);
                string limit = "";
                if (limits.Count > 0)
                {
                    double least = limits.Min(), most = limits.Max();
                    limit = Km(least) == Km(most) ? $" ({Km(least)} km/h become {Km(least * p.SpeedFactor)})"
                          : $" (limits of {Km(least)} to {Km(most)} km/h become {Km(least * p.SpeedFactor)} to {Km(most * p.SpeedFactor)})";
                }
                yield return $"Network: the speed factor of the class '{p.Id}' is {N(p.SpeedFactor)}: its tracks may be driven {N(p.SpeedFactor)} times as fast{limit}. It multiplies the limits: a fifth slower is 0.8.";
            }
        }

        /// <summary>Why the setting <paramref name="key"/> of the class of tracks <paramref name="id"/>, or of the network itself, has
        /// no part in it; null when it has, or when the network has no such class.</summary>
        public static string Unused(NetworkConfig network, string id, string key)
        {
            if (id == "network")
                return key == "segmentCapacity" && network?.Tracks?.Count > 0 && network.Tracks.TrueForAll(t => t == null || t.Capacity > 0) ? "every track has a capacity of its own, which goes first" : null;
            var tracks = TracksOf(network, id, out var profile);
            if (profile == null) return null;
            if (tracks.Count == 0) return $"no track is of the class '{id}'";
            if (key == "maxSpeed" && tracks.All(t => t.MaxSpeed > 0))
                return $"every track of the class '{id}' ({tracks.Count}) has a limit of its own, which goes first (speedFactor multiplies those too)";
            if (key == "speedFactor" && profile.MaxSpeed <= 0 && tracks.All(t => t.MaxSpeed <= 0))
                return $"neither the class '{id}' nor a track of it has a limit to multiply";
            return null;
        }

        /// <summary>How many tracks of the class <paramref name="id"/> do not take its limit; null when all or none do.</summary>
        public static string PartlyUsed(NetworkConfig network, string id, string key)
        {
            if (key != "maxSpeed") return null;
            var tracks = TracksOf(network, id, out _);
            int own = tracks.Count(t => t.MaxSpeed > 0);
            return own == 0 || own == tracks.Count ? null
                : $"{own} of the {tracks.Count} tracks of the class '{id}' have a limit of their own, which goes first: they keep it (speedFactor multiplies those too)";
        }

        /// <summary>How many times as long as drawn the shortest ways between <paramref name="places"/> are, over the tracks in either
        /// direction; 0 when no two of them are joined, or nothing can be compared. The whole way, not the tracks at the places: what
        /// joins a place that lies on a road to it has no length.</summary>
        public static double ScaleAt(NetworkConfig network, ICollection<string> places)
        {
            var from = WaysFrom(network);
            var left = new HashSet<string>(places.Where(from.ContainsKey), StringComparer.Ordinal);
            double length = 0, drawn = 0;
            foreach (string start in left.OrderBy(p => p, StringComparer.Ordinal).ToList())
                if (left.Remove(start)) Reach(from, start, left, ref length, ref drawn);   // else reached from a place before it
            return drawn <= 0 ? 0 : length / drawn;
        }

        /// <summary>The same for the shortest ways from <paramref name="place"/> to every node they reach; 0 when it is on no track.</summary>
        public static double ScaleFrom(NetworkConfig network, string place)
        {
            var from = WaysFrom(network);
            if (!from.ContainsKey(place)) return 0;
            var left = new HashSet<string>(from.Keys, StringComparer.Ordinal);
            left.Remove(place);
            double length = 0, drawn = 0;
            Reach(from, place, left, ref length, ref drawn);
            return drawn <= 0 ? 0 : length / drawn;
        }

        // each node's tracks, in either direction, as long as they are and as drawn
        private static Dictionary<string, List<(string to, double length, double drawn)>> WaysFrom(NetworkConfig network)
        {
            var from = new Dictionary<string, List<(string to, double length, double drawn)>>(StringComparer.Ordinal);
            if (network?.Nodes == null || network.Tracks == null) return from;
            var nodes = new Dictionary<string, NetworkNodeConfig>(StringComparer.Ordinal);
            foreach (var n in network.Nodes) if (n?.Id != null) nodes[n.Id] = n;
            void Join(string a, string b, double real, double drawn)
            {
                if (!from.TryGetValue(a, out var list)) from[a] = list = new List<(string, double, double)>();
                list.Add((b, real, drawn));
            }
            foreach (var t in network.Tracks)
            {
                if (t?.From == null || t.To == null || !nodes.TryGetValue(t.From, out var a) || !nodes.TryGetValue(t.To, out var b)) continue;
                double straight = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
                Join(t.From, t.To, t.Length < 0 ? straight : t.Length, straight);
                Join(t.To, t.From, t.Length < 0 ? straight : t.Length, straight);
            }
            return from;
        }

        // the shortest ways from the start to those left, which it takes out: their length and drawn length added
        private static void Reach(Dictionary<string, List<(string to, double length, double drawn)>> from, string start, HashSet<string> left, ref double length, ref double drawn)
        {
            var best = new Dictionary<string, (double length, double drawn)>(StringComparer.Ordinal) { [start] = (0, 0) };
            var next = new SortedSet<(double length, string node)> { (0, start) };
            while (next.Count > 0 && left.Count > 0)
            {
                var (done, node) = next.Min;
                next.Remove((done, node));
                double seen = best[node].drawn;
                if (left.Remove(node)) { length += done; drawn += seen; }
                foreach (var (to, more, straight) in from[node])
                {
                    bool known = best.TryGetValue(to, out var old);
                    if (known && old.length <= done + more) continue;
                    if (known) next.Remove((old.length, to));
                    best[to] = (done + more, seen + straight);
                    next.Add((done + more, to));
                }
            }
        }

        private static List<NetworkTrackConfig> TracksOf(NetworkConfig network, string id, out NetworkProfileConfig profile)
        {
            profile = network?.Profiles?.Find(p => p?.Id?.Trim() == id);
            return network?.Tracks?.FindAll(t => t != null && t.Profile?.Trim() == id) ?? new List<NetworkTrackConfig>();
        }
    }
}
