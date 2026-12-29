using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SimuLean.Data;
using SimuLean.Expressions;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Who draws random numbers in a model. Each source has its own stream, keyed by its name
    /// (<see cref="SimContext.CreateRandomStream(string, string)"/>), so another name gives other numbers for the same seed.
    /// </summary>
    public static class RandomUse
    {
        // a distribution written as text (Uniform~1~3)
        private static readonly Regex Compact = new Regex(@"\b(" + string.Join("|", SamplerSpec.Fields.Keys.Where(k => k != "Constant")) + ")~", RegexOptions.CultureInvariant);
        private static readonly Regex Drawn = new Regex(@"\b(" + string.Join("|", Expression.RandomFunctions) + @")\s*\(", RegexOptions.CultureInvariant);

        /// <summary>The names of the objects of <paramref name="model"/> that draw: with a distribution, the arrivals of a rate table,
        /// the setup times of a table's cells, routing by weights, a random place of a store, chances of an agenda, the error of a
        /// planner's announcements or a random function in an expression. A team's members draw their turnarounds, their properties
        /// and where they start in their zone by their own names, and a random downtime once per target (<c>downtime:target</c>).
        /// What a rule or a planner written in code draws is not seen.</summary>
        public static HashSet<string> Owners(SimulationConfig model)
        {
            var owners = new HashSet<string>(StringComparer.Ordinal);
            void Add(string name, object record) { if (!string.IsNullOrEmpty(name) && Draws(record)) owners.Add(name); }
            foreach (var e in model.Elements)
            {
                if (e == null) continue;
                if (!string.IsNullOrEmpty(e.Name) && (e.Settings is SourceSettings { Mode: "RateTable" } || DrawsSetup(e, model))) owners.Add(e.Name);
                else Add(e.Name, e);
            }
            foreach (var t in model.ResourceTeams)
            {
                if (t == null) continue;
                var parts = (Dictionary<string, object>)Written(t);
                var ofMembers = parts.Where(p => Same(p.Key, nameof(t.Members)) || Same(p.Key, nameof(t.Turnaround))).ToList();
                if (parts.Except(ofMembers).Any(p => In(p.Value, p.Key)) || t.AnnouncementError > 0 && !string.IsNullOrWhiteSpace(t.Planner)) owners.Add(t.Name);
                if (t.Rail?.StartInZone == true || ofMembers.Any(p => In(p.Value, p.Key))) owners.UnionWith(Members(t));
            }
            foreach (var l in model.Lists) if (l != null) Add(l.Name, l);
            foreach (var r in model.Reactions) if (r != null) Add("reaction:" + r.Id, r);
            foreach (var d in model.Downtimes)
                if (d != null && Draws(d))
                    foreach (string id in d.TargetIds)
                    {
                        string of = DowntimeBuilder.TrySplitMemberGroup(id, out string group, out _) ? group : id;
                        var team = model.ResourceTeams.Find(t => t?.Id == of);
                        if (team != null) owners.UnionWith(Members(team).Select(m => d.Id + ":" + m));
                        else owners.Add(d.Id + ":" + (model.Elements.Find(e => e?.Id == id)?.Name ?? id));
                    }
            return owners;
        }

        private static IEnumerable<string> Members(ResourceTeamConfig team) => team.Members.Select((m, i) => ResourceBuild.MemberName(team.Name, m, i + 1));

        // a setup whose times are in a table: a cell may be a distribution
        private static bool DrawsSetup(ElementConfig e, SimulationConfig model)
        {
            var setup = e.Settings?.Setup;
            if (setup == null || setup.When == SetupWhen.None || string.IsNullOrWhiteSpace(setup.Matrix)) return false;
            var cells = model.Tables.Find(t => t?.Name == setup.Matrix.Trim())?.Columns;
            return cells != null && cells.Any(c => Same(c.Key?.Trim(), SetupMatrix.TimeColumn) && c.Value != null && c.Value.Any(v => v != null && DrawsText(v)));
        }

        private static bool Draws(object record) => In(Written(record), "");

        private static object Written(object record)
        {
            var text = new StringBuilder();
            ConfigJson.Write(text, record, record.GetType(), "");
            return MiniJson.Parse(text.ToString());
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether a text draws: a random function called, or a distribution other than a constant (<c>Uniform~1~3</c>).</summary>
        public static bool DrawsText(string text) => Drawn.IsMatch(text) || Compact.IsMatch(text);

        private static bool In(object value, string key)
        {
            bool Is(string name) => string.Equals(key, name, StringComparison.OrdinalIgnoreCase);
            switch (value)
            {
                case Dictionary<string, object> o: return o.Any(kv => In(kv.Value, kv.Key));
                case List<object> l: return Is("weights") && l.Count(w => !(w is double d) || d > 0) > 1 || l.Any(v => In(v, key));
                case string s:
                    if (s.Length == 0 || Is("why") || Is("name") || Is("description")) return false;
                    if (Is("strategyType")) return s != "Constant" && SamplerSpec.Fields.ContainsKey(s);
                    if (Is("noShow") || Is("cancel")) return s.Trim() != "0";
                    return s == "Random" || DrawsText(s);
                default: return false;
            }
        }
    }
}
