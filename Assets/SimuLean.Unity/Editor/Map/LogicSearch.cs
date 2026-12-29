using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Expressions;
using SimuLean.Logic;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor
{
    /// <summary>Where a search looks.</summary>
    internal enum SearchIn { Anywhere, Names, Writes, Reads }

    /// <summary>
    /// The one search of the model's logic, for the Model Map and what it exports: an owner by its name, type, notes or
    /// decisions (sentence, settings, what they read and write), and for a label, a property, a list or a message, each place
    /// that sets it and each that reads it — the question an old model leaves open.
    /// </summary>
    internal sealed class LogicSearch
    {
        /// <summary>One place where a name is set or read: whose, in which decision, and the setting that does it.</summary>
        public sealed class Place
        {
            /// <summary>Null when an element does it by itself and the report does not say which.</summary>
            public LogicOwner Owner;
            /// <summary>Null when no decision does it (a table's column).</summary>
            public Decision Decision;
            public string Text;
        }

        /// <summary>A name the logic sets or reads, with the places that do.</summary>
        public sealed class Use
        {
            public string Name;
            public List<Place> Writers = new List<Place>(), Readers = new List<Place>();
            /// <summary>Why no place sets it: every item has it (its id, its type…), or none was seen.</summary>
            public string Unset => BuiltIn(this) ? "every item has it" : "nothing seen sets it";
            public bool IsLabel => Name.StartsWith(Label, StringComparison.Ordinal);
        }

        private const string Label = "item.", Message = "message ";

        private readonly LogicReport report;
        private readonly SortedDictionary<string, Use> uses = new SortedDictionary<string, Use>(StringComparer.Ordinal);

        public LogicSearch(LogicReport report, SimulationConfig model)
        {
            this.report = report;
            foreach (var o in report.Owners)
                foreach (var d in o.Decisions)
                    foreach (var s in d.Sites)
                    {
                        var place = new Place { Owner = o, Decision = d, Text = Around(s.Setting, null) };
                        foreach (string w in s.Writes) Add(w, new Place { Owner = o, Decision = d, Text = Around(AssignmentOf(s, w) ?? s.Setting, w) }, true);
                        foreach (string r in s.Reads) Add(r, s.Setting.Length <= Longest ? place : new Place { Owner = o, Decision = d, Text = Around(s.Setting, r) }, false);
                        // a reaction to a message: whoever sends it is what starts it
                        if (s.Key == "signal" && MessageOf(s) is string message) Add(Message + message, place, false);
                    }
            var read = uses.Values.Where(u => u.IsLabel && u.Readers.Count > 0 && !BuiltIn(u)).Select(u => u.Name.Substring(Label.Length)).ToList();
            foreach (var (label, owner, how) in ModelLogic.OtherLabelSources(model, report, read))
                Add(Label + label, new Place { Owner = owner, Text = how }, true);
        }

        // a setting may be a page long (one that reads hundreds of labels), and it is shown at each name: only what is round the name
        internal const int Longest = 240;

        internal static string Around(string text, string name)
        {
            if (text == null || text.Length <= Longest) return text;
            string bare = name == null ? null : name.StartsWith(Label, StringComparison.Ordinal) ? name.Substring(Label.Length) : name;
            int at = string.IsNullOrEmpty(bare) ? 0 : Math.Max(0, text.IndexOf(bare, StringComparison.Ordinal));
            int from = Math.Max(0, Math.Min(at - 80, text.Length - Longest));
            return (from > 0 ? "…" : "") + text.Substring(from, Longest) + (from + Longest < text.Length ? "…" : "");
        }

        // of a setting that sets several labels ("exitLabels = [seq = id + 1, colour = pick(30, 'white')]"), the one asked for;
        // null when it is no such list
        internal static string AssignmentOf(DecisionSite site, string written)
        {
            string v = site.Value?.Trim();
            if (v == null || !written.StartsWith(Label, StringComparison.Ordinal) || v.Length < 2 || v[0] != '[' || v[v.Length - 1] != ']') return null;
            string label = written.Substring(Label.Length);
            int depth = 0, from = 1;
            char quote = '\0';
            for (int i = 1; i < v.Length; i++)
            {
                char c = v[i];
                bool end = i == v.Length - 1;
                if (quote != '\0' && !end) { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') { quote = c; continue; }
                if (!end && (c == '(' || c == '[')) { depth++; continue; }
                if (!end && (c == ')' || c == ']')) { depth--; continue; }
                if (!end && (c != ',' || depth > 0)) continue;
                string one = v.Substring(from, i - from).Trim();
                from = i + 1;
                int eq = one.IndexOf('=');
                if (eq > 0 && one.Substring(0, eq).Trim() == label) return site.Key + ": " + one;
            }
            return null;
        }

        private static string MessageOf(DecisionSite signal)
        {
            const string start = "message '";
            if (signal.Value == null || !signal.Value.StartsWith(start, StringComparison.Ordinal)) return null;
            int end = signal.Value.IndexOf('\'', start.Length);
            return end < 0 ? null : signal.Value.Substring(start.Length, end - start.Length);
        }

        private void Add(string name, Place place, bool writes)
        {
            if (name.StartsWith(Label, StringComparison.Ordinal))   // "item.family (label)" is the label too
            {
                int cut = name.IndexOf(' ');
                if (cut > 0) name = name.Substring(0, cut);
            }
            if (!uses.TryGetValue(name, out var u)) uses[name] = u = new Use { Name = name };
            var list = writes ? u.Writers : u.Readers;
            if (!list.Any(p => p.Owner == place.Owner && p.Text == place.Text)) list.Add(place);
        }

        private static bool Has(string text, string q) => text != null && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The names that hold <paramref name="text"/> (every one when it is empty), those that something sets first.</summary>
        public List<Use> Uses(string text)
        {
            string q = text?.Trim() ?? "";
            return uses.Values.Where(u => Has(u.Name, q)).OrderBy(u => u.Writers.Count == 0 ? 1 : 0).ToList();
        }

        /// <summary>The item labels of the model (not the item's built-ins: its id, its type…).</summary>
        public List<Use> Labels()
            => uses.Values.Where(u => u.IsLabel && !BuiltIn(u)).ToList();

        private static bool BuiltIn(Use u) => u.IsLabel && EntityScope.ItemBuiltIns.Contains(u.Name.Substring(Label.Length), StringComparer.OrdinalIgnoreCase);

        /// <summary>The owners <paramref name="text"/> finds, looking in <paramref name="where"/>, with a decision of the kind
        /// <paramref name="site"/> (null = any).</summary>
        public HashSet<LogicOwner> Find(string text, SearchIn where, string site = null)
        {
            var found = new HashSet<LogicOwner>();
            string q = text?.Trim() ?? "";
            if (where == SearchIn.Names) found.UnionWith(report.Owners.Where(o => Has(o.Name, q) || Has(o.Type, q)));
            if (where == SearchIn.Anywhere) found.UnionWith(report.Owners.Where(o => Matches(o, q, site)));
            if (where == SearchIn.Writes || where == SearchIn.Anywhere && q.Length > 0) found.UnionWith(Uses(q).SelectMany(u => u.Writers).Select(p => p.Owner));
            if (where == SearchIn.Reads || where == SearchIn.Anywhere && q.Length > 0) found.UnionWith(Uses(q).SelectMany(u => u.Readers).Select(p => p.Owner));
            found.Remove(null);
            if (site != null) found.RemoveWhere(o => !o.Decisions.Any(d => d.Site == site && !d.IsDefault));
            return found;
        }

        /// <summary>What acts on <paramref name="owner"/> or speaks of it from elsewhere: the decisions of others that name it, and
        /// for a reaction to a message, whoever sends it.</summary>
        public List<Place> ActingOn(LogicOwner owner)
        {
            var places = new List<Place>();
            foreach (var s in owner.Sites)
                if (s.Key == "signal" && MessageOf(s) is string message && uses.TryGetValue(Message + message, out var sent)) places.AddRange(sent.Writers);
            foreach (var o in report.Owners)
                if (o != owner)
                    foreach (var d in o.Decisions)
                        if (d.Links.Contains(owner.Name) && !places.Any(p => p.Decision == d)) places.Add(new Place { Owner = o, Decision = d, Text = d.Sentence });
            return places;
        }

        /// <summary>True when <paramref name="o"/> answers <paramref name="text"/> (empty: every owner does) and has a decision of
        /// the kind <paramref name="site"/> (null = any).</summary>
        public static bool Matches(LogicOwner o, string text, string site = null)
        {
            if (site != null && !o.Decisions.Any(d => d.Site == site && !d.IsDefault)) return false;
            string q = text?.Trim();
            if (string.IsNullOrEmpty(q)) return true;
            return Has(o.Name, q) || Has(o.Type, q) || o.Notes.Any(n => Has(n, q))
                || o.Decisions.Any(d => (site == null || d.Site == site) && (Has(d.Sentence, q) || d.Sites.Any(s => Has(s.Setting, q))
                                        || d.Reads.Any(r => Has(r, q)) || d.Writes.Any(w => Has(w, q))));
        }
    }
}
