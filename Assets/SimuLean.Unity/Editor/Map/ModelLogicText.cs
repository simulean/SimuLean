using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SimuLean.Logic;

namespace SimuLean.Unity.Editor
{
    /// <summary>The logic of a model as text (Markdown), to read it whole outside Unity or to hand it to an assistant: where each
    /// object sends on, its decisions in sentences with what they read and write, and who sets and who reads each label. What is
    /// left at its default is only named.</summary>
    internal static class ModelLogicText
    {
        private static readonly (string kind, string title)[] Kinds =
            { ("element", "Elements"), ("team", "Teams"), ("list", "Lists"), ("reaction", "Reactions"), ("downtime", "Downtimes") };

        /// <summary>The text of <paramref name="report"/>; with <paramref name="only"/>, of these owners alone.</summary>
        public static string Of(LogicReport report, LogicSearch logic, string title, ICollection<LogicOwner> only = null)
        {
            var text = new StringBuilder();
            bool Kept(LogicOwner o) => only == null || only.Contains(o);
            var owners = report.Owners.Where(Kept).ToList();
            text.Append("# ").Append(title).Append(": logic\n\n");
            text.Append(string.Join(", ", Kinds.Select(k => (k.title, n: owners.Count(o => o.Kind == k.kind))).Where(k => k.n > 0)
                                               .Select(k => $"{k.title.ToLowerInvariant()}: {k.n}"))).Append(".\n");
            if (only != null) text.Append($"A part of the model: {owners.Count} of its {report.Owners.Count} objects.\n");

            foreach (var (kind, heading) in Kinds)
            {
                var all = owners.Where(o => o.Kind == kind).ToList();
                if (all.Count == 0) continue;
                text.Append("\n## ").Append(heading).Append('\n');
                bool Tells(LogicOwner o) => o.Decisions.Any(d => !d.IsDefault) || o.Notes.Count > 0 || o.WokenBy.Count > 0;
                foreach (var o in all.Where(Tells)) Owner(text, o);
                var plain = all.Where(o => !Tells(o)).ToList();
                if (plain.Count == 0) continue;
                text.Append("\nWithout decisions of their own:\n");
                foreach (var o in plain) text.Append($"- {o.Name} ({o.Type}){Next(o)}\n");
            }

            var labels = logic?.Labels().Where(u => only == null || u.Writers.Concat(u.Readers).Any(p => p.Owner != null && only.Contains(p.Owner))).ToList();
            if (labels == null || labels.Count == 0) return text.ToString();
            text.Append("\n## Item labels\n\n");
            foreach (var u in labels)
                text.Append($"- {u.Name}: set by {Names(u.Writers, u.Unset)}; read by {Names(u.Readers, "no decision")}\n");
            return text.ToString();
        }

        private static void Owner(StringBuilder text, LogicOwner o)
        {
            text.Append($"\n### {o.Name} ({o.Type}){Next(o)}\n\n");
            foreach (var d in o.Decisions.Where(d => !d.IsDefault))
            {
                text.Append($"- [{d.Site}] {d.Sentence}");
                if (d.Reads.Count > 0) text.Append(" | reads ").Append(string.Join(", ", d.Reads));
                if (d.Writes.Count > 0) text.Append(" | writes ").Append(string.Join(", ", d.Writes));
                if (d.LiveText != null) text.Append(" | run: ").Append(d.LiveText);
                if (d.Problem != null) text.Append(" | does not parse: ").Append(d.Problem);
                text.Append('\n');
            }
            if (o.WokenBy.Count > 0) text.Append("- its refused items are offered again by: ").Append(string.Join(", ", o.WokenBy)).Append('\n');
            foreach (string n in o.Notes) text.Append("- to check: ").Append(n).Append('\n');
        }

        private static string Next(LogicOwner o) => o.Next.Count == 0 ? "" : (o.Kind == "reaction" ? " on " : " -> ") + string.Join(", ", o.Next);

        private static string Names(List<LogicSearch.Place> places, string none)
            => places.Count == 0 ? none : string.Join(", ", places.Select(p => p.Owner?.Name ?? p.Text).Distinct());
    }
}
