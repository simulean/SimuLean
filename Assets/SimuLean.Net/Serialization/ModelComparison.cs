using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SimuLean.Data;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Two models as data, whatever the session they were extracted in: <see cref="Fingerprint"/> tells whether they are the
    /// same model, <see cref="Changes"/> what differs. An extracted model carries the editor's object numbers in its ids; both
    /// leave them out, and what does not make the model — its seed, the path of its database, its levers, its scenarios and what was seen when it was made.
    /// </summary>
    public static class ModelComparison
    {
        /// <summary>One difference: where (<c>Elements[Press].Settings.capacity</c>), and the values (null = not there) or, for
        /// what has none worth telling, <see cref="Note"/>.</summary>
        public sealed class Change
        {
            public string Path, Before, After, Note;
            public override string ToString()
                => Note != null ? $"{Path}: {Note}" : Before == null ? $"{Path}: added{Told(After)}" : After == null ? $"{Path}: removed{Told(Before)}" : $"{Path}: {Before} -> {After}";
            private static string Told(string v) => string.IsNullOrEmpty(v) ? "" : $" ({v})";
        }

        /// <summary>A short text, the same for the same model in every session.</summary>
        public static string Fingerprint(SimulationConfig model)
        {
            ulong h = 14695981039346656037UL;   // FNV-1a: string.GetHashCode differs between sessions
            unchecked { foreach (char c in Canonical(model)) h = (h ^ c) * 1099511628211UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>What <paramref name="b"/> has that <paramref name="a"/> has not, and the other way round, object by object
        /// (matched by name). Empty when they are the same model.</summary>
        public static List<Change> Changes(SimulationConfig a, SimulationConfig b)
        {
            var changes = new List<Change>();
            Compare("", MiniJson.Parse(Canonical(a)), MiniJson.Parse(Canonical(b)), changes);
            return changes;
        }

        // the model file's text without the seed, the path, the experiment records and the editor's numbers
        private static string Canonical(SimulationConfig model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var c = model.Clone();
            c.UseFixedSeed = false;
            c.Seed = 0;
            c.DatabasePath = null;
            c.Levers.Clear();
            c.Scenarios.Clear();
            c.ExperimentReplications = 0;
            c.Warnings.Clear();
            c.StartedFrom.Clear();
            var numbers = new HashSet<string>(StringComparer.Ordinal);
            void Id(string id, string name)
            {
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return;
                int at = id.LastIndexOf(name + "_", StringComparison.Ordinal);   // the type may end like the name: UnitySource_Source_
                if (at >= 0) numbers.Add(id.Substring(at + name.Length + 1));
            }
            foreach (var e in c.Elements) Id(e?.Id, e?.Name);
            foreach (var t in c.ResourceTeams) Id(t?.Id, t?.Name);
            // a grid or a matrix has no name of its own: its id is the object's name and number
            foreach (string id in c.WalkGrids.Select(g => g?.Id).Concat(c.TravelMatrices.Select(m => m?.Id)))
                if (Regex.Match(id ?? "", @"_(-?\d+(?::\d+)+|-?\d{4,})$") is Match m && m.Success) numbers.Add(m.Groups[1].Value);
            return Regex.Replace(ConfigJson.Serialize(c, withVersion: false), @"_(-?\d+(?::\d+)*)", m =>
            {
                // "<number>:<lane>": the longest start that is a number of the session
                string v = m.Groups[1].Value;
                for (int end = v.Length; end > 0; end = v.LastIndexOf(':', end - 1))
                    if (numbers.Contains(v.Substring(0, end))) return "_" + v.Substring(end);
                return m.Value;
            });
        }

        private static void Compare(string path, object a, object b, List<Change> changes)
        {
            if (a is Dictionary<string, object> da && b is Dictionary<string, object> db)
            {
                foreach (string k in da.Keys.Union(db.Keys).ToList())
                    Compare(path.Length == 0 ? k : path + "." + k, da.TryGetValue(k, out var x) ? x : null, db.TryGetValue(k, out var y) ? y : null, changes);
                return;
            }
            if (a is List<object> la && b is List<object> lb) { CompareLists(path, la, lb, changes); return; }
            string ta = Text(a), tb = Text(b);
            if (ta != tb) changes.Add(new Change { Path = Place(path), Before = a == null ? null : Short(ta), After = b == null ? null : Short(tb) });
        }

        private static void CompareLists(string path, List<object> a, List<object> b, List<Change> changes)
        {
            if (Text(a) == Text(b)) return;
            // a walk grid's rows: how many cells, not the rows
            if (path.EndsWith(".Rows", StringComparison.OrdinalIgnoreCase) && a.Count == b.Count && a.Concat(b).All(r => r is string))
            {
                int cells = a.Zip(b, (x, y) => Cells((string)x, (string)y)).Sum();
                changes.Add(new Change { Path = Place(path), Note = cells == 1 ? "1 cell differs" : $"{cells} cells differ" });
                return;
            }
            var na = Named(a); var nb = Named(b);
            if (na != null && nb != null)
            {
                foreach (var kv in na) if (!nb.ContainsKey(kv.Key)) changes.Add(new Change { Path = $"{Place(path)}[{kv.Key}]", Before = "" });
                foreach (var kv in nb)
                    if (na.TryGetValue(kv.Key, out var before)) Compare($"{path}[{kv.Key}]", before, kv.Value, changes);
                    else changes.Add(new Change { Path = $"{Place(path)}[{kv.Key}]", After = "" });
                var both = na.Keys.Where(nb.ContainsKey).ToList();
                if (!both.SequenceEqual(nb.Keys.Where(na.ContainsKey))) changes.Add(new Change { Path = Place(path), Note = "in another order" });
                return;
            }
            var left = a.Select(Text).ToList(); var right = b.Select(Text).ToList();
            var gone = new List<string>(left); foreach (string r in right) gone.Remove(r);
            var come = new List<string>(right); foreach (string l in left) come.Remove(l);
            foreach (string g in gone) changes.Add(new Change { Path = Place(path), Before = Short(g) });
            foreach (string g in come) changes.Add(new Change { Path = Place(path), After = Short(g) });
            if (gone.Count == 0 && come.Count == 0) changes.Add(new Change { Path = Place(path), Note = "in another order" });
        }

        private static int Cells(string x, string y)
        {
            int n = Math.Abs(x.Length - y.Length);
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) n++;
            return n;
        }

        // the objects of a list by their name (a connection by its ends), null when some have none or one repeats
        private static Dictionary<string, object> Named(List<object> list)
        {
            var named = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var item in list)
            {
                if (!(item is Dictionary<string, object> o)) return null;
                string Of(params string[] keys) => keys.Select(k => o.FirstOrDefault(p => string.Equals(p.Key, k, StringComparison.OrdinalIgnoreCase)).Value as string).FirstOrDefault(v => !string.IsNullOrEmpty(v));
                string from = Of("SourceId"), to = Of("TargetId");
                string key = from != null && to != null ? Plain(from) + " -> " + Plain(to) : Plain(Of("Name", "Id"));
                if (key == null || named.ContainsKey(key)) return null;
                named[key] = item;
            }
            return named;
        }

        // an id without the editor's number, by the object's name: "UnityQueue_Buffer_" -> "Buffer"
        private static string Plain(string id) => id == null ? null : Regex.Replace(id.TrimEnd('_'), "^Unity[A-Za-z]+_", "");
        private static string Place(string path) => path.StartsWith("model.", StringComparison.Ordinal) ? path.Substring(6) : path;
        private static string Short(string text) => text.Length <= 80 ? text : text.Substring(0, 77) + "...";

        private static string Text(object v)
        {
            switch (v)
            {
                case null: return "";
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case Dictionary<string, object> o: return "{" + string.Join(", ", o.Select(p => p.Key + ": " + Text(p.Value))) + "}";
                case List<object> l: return "[" + string.Join(", ", l.Select(Text)) + "]";
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }
    }
}
