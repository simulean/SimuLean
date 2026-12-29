using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Expressions;
using SimuLean.Serialization;

namespace SimuLean.Logic
{
    /// <summary>
    /// Item labels read that nothing sets: a label value is an expression, so an unquoted
    /// text (<c>type = A</c>) reads the label <c>A</c> — every item got an empty label and the run only warned at its first
    /// read. A read of <c>item.X</c> is flagged when no writer of the model can set <c>X</c>:
    /// <list type="bullet">
    /// <item>a label assignment (create / entry / exit labels, a task's labels…) or a reaction's Set Item Label — the
    /// report's <see cref="DecisionSite.Writes"/>;</item>
    /// <item>a label an element sets by its own logic (a pick face's <c>sku</c>, a call-off's <c>family</c>, a stacker's
    /// <c>stackCount</c>, an agenda's <c>appt_time</c>…; <see cref="EngineLabels"/>);</item>
    /// <item>a name the model's settings give that is not an expression (a schedule table's column, a call-off's reference
    /// label, a type label…): any such text counts, so a label set by a configured name is never flagged.</item>
    /// </list>
    /// A model that reads a file at run (a Source's table file) may set labels from columns not known before the run: then
    /// nothing is flagged. The item's built-ins (<see cref="EntityScope.ItemBuiltIns"/>) are not labels.
    /// </summary>
    public static partial class ModelLogic
    {
        /// <summary>The labels engine elements set by their own logic (copies of an item's labels add no name).</summary>
        public static readonly IReadOnlyList<string> EngineLabels = new[]
        {
            CallOffFamily.LabelCallOffTime, CallOffFamily.LabelFamily, CallOffFamily.LabelPosition, "reference", "vehicle",
            PickFace.SkuLabel,
            SequencingStation.LabelSlot, SequencingStation.LabelFirstVehicle, SequencingStation.LabelLastVehicle,
            SequencingStation.LabelPieces, SequencingStation.LabelGaps, SequencingStation.LabelCloseTime,
            Stacker.LabelPosition, Stacker.LabelCount, Stacker.LabelHeight, Stacker.LabelKey, Stacker.LabelReason,
            SimuLean.Storage.StorageSystem.DefaultHeightLabel, "height",
            "booked_at", "appt_time", "lead_time", "rescheduled", "no_show",        // Agenda
            "ship", "blocks",                                                       // ErectionDock
        };

        /// <summary>One warning per item label read that nothing in <paramref name="model"/> sets, naming the reader and
        /// suggesting the quoted text: <c>Src.createLabels: reads item label 'A', which nothing sets — did you mean the text
        /// 'A'? …</c>. <paramref name="owner"/> limits it to one owner (an element, team or reaction name).</summary>
        public static List<string> UnsetLabelReads(SimulationConfig model, LogicReport report = null, string owner = null)
            => UnsetLabelReadsOf(model, report, owner == null ? null : new[] { owner });

        /// <summary>As <see cref="UnsetLabelReads"/>, for several owners (null = all): the model is read once for them all.</summary>
        public static List<string> UnsetLabelReadsOf(SimulationConfig model, LogicReport report, ICollection<string> owners)
        {
            var warnings = new List<string>();
            if (model == null) return warnings;
            // a composite element's parts say which labels it sets and reads
            var asked = owners == null ? null : new HashSet<string>(owners, StringComparer.Ordinal);
            SimulationConfig built;
            try { built = CompositeExpansion.Expand(model); }
            catch (FormatException) { built = model; }   // it cannot be built yet: the build says why
            if (built != model)
            {
                // a composite asked for by its name: its parts too, under the names they have in the model
                if (asked != null)
                {
                    var composites = CompositeExpansion.IdsIn(model);
                    foreach (var e in model.Elements)
                        if (e != null && owners.Contains(e.Name) && composites.Contains(e.Id ?? "")) asked.UnionWith(CompositeExpansion.PartNames(e));
                }
                model = built; report = null;
            }
            report = report ?? Of(model);
            var known = new HashSet<string>(EngineLabels, StringComparer.OrdinalIgnoreCase);
            foreach (string b in EntityScope.ItemBuiltIns) known.Add(b);
            foreach (var o in report.Owners)
                foreach (var s in o.Sites)
                    foreach (string w in s.Writes)
                        if (w.StartsWith("item.", StringComparison.Ordinal)) known.Add(LabelOf(w));
            bool fileAtRun = false;
            foreach (var e in model.Elements)
                if (e?.Settings != null) Names(e.Settings, e.Settings.GetType(), known, ref fileAtRun, 0);
            foreach (var t in model.ResourceTeams)
                if (t != null) Names(t, typeof(ResourceTeamConfig), known, ref fileAtRun, 0);
            // a source that reads a data table of the model: its columns are its items' labels
            foreach (var e in model.Elements)
                if (e?.Settings is SourceSettings src && !string.IsNullOrWhiteSpace(src.DataTable))
                {
                    var table = model.Tables?.Find(t => t != null && string.Equals(t.Name, src.DataTable.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (table?.Columns != null) AddNames(table.Columns, known);
                    else if (table != null) fileAtRun = true;   // not read yet: its columns are not known here
                }
            if (fileAtRun) return warnings;
            // the labels its records write: what a misspelt one was meant to be
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in report.Owners)
                foreach (var s in o.Sites)
                    foreach (string w in s.Writes) if (w.StartsWith("item.", StringComparison.Ordinal)) written.Add(LabelOf(w));

            foreach (var o in report.Owners)
            {
                if (asked != null && !asked.Contains(o.Name)) continue;
                foreach (var s in o.Sites)
                    foreach (string r in s.Reads)
                    {
                        if (!r.StartsWith("item.", StringComparison.Ordinal)) continue;
                        string label = LabelOf(r);
                        if (label.Length == 0 || known.Contains(label)) continue;
                        string lacks = LacksLabel(s.Key), meant = Misspelt(label, written);
                        string text = meant != null
                                    ? $"{o.Name}.{s.Key}: reads the item label '{label}', which nothing in the model sets; '{meant}' is set and looks " +
                                      "like it — is one of the two misspelt?"
                                    : lacks != null
                                    ? $"{o.Name}.{s.Key} = '{label}': nothing in the model sets that item label, so {lacks}. Set it where the items " +
                                      $"are made (createLabels: {label} = '…') or name the label they have."
                                    : $"{o.Name}.{s.Key}: reads the item label '{label}', which nothing in the model sets — did you mean " +
                                      $"the text '{label}'? Label values are expressions: write text in quotes ('{label}').";
                        if (!warnings.Contains(text)) warnings.Add(text);
                    }
            }
            return warnings;
        }

        /// <summary>The values <paramref name="model"/> gives the item label <paramref name="label"/> that are known without a run,
        /// each with its writer: constants and the branches of a choice in its elements' label records and its reactions, and
        /// the columns of the tables its sources read. For what gives a label a fixed set of words (a view's
        /// <c>mobility</c>).</summary>
        public static List<(string value, string by)> KnownLabelValues(SimulationConfig model, string label)
        {
            var found = new List<(string value, string by)>();
            if (model == null) return found;
            void Add(string value, string by) { if (!string.IsNullOrWhiteSpace(value) && !found.Contains((value, by))) found.Add((value, by)); }
            void Records(IEnumerable<string> records, string by)
            {
                try { if (LabelAssignments.Parse(records, by) is LabelAssignments a) foreach (string v in a.KnownValues(label)) Add(v, $"'{by}'"); }
                catch (FormatException) { }   // the build says it
            }
            void Column(IDictionary<string, List<string>> table, string by)
            {
                if (table != null && table.TryGetValue(label, out var cells) && cells != null) foreach (string v in cells) Add(v?.Trim(), by);
            }
            foreach (var e in model.Elements)
            {
                if (e?.Settings == null) continue;
                Records(e.Settings.EntryLabels, e.Name); Records(e.Settings.ExitLabels, e.Name);
                if (!(e.Settings is SourceSettings source)) continue;
                Records(source.CreateLabels, e.Name);
                Column(source.ArrivalsTable, $"'{e.Name}' (arrivals table)");
                if (!string.IsNullOrWhiteSpace(source.DataTable))
                    Column(model.Tables?.Find(t => t != null && string.Equals(t.Name, source.DataTable.Trim(), StringComparison.OrdinalIgnoreCase))?.Columns,
                           $"'{e.Name}' (table {source.DataTable.Trim()})");
            }
            foreach (var r in model.Reactions)
                foreach (var a in r?.Settings?.Actions ?? new List<ReactionActionSettings>())
                    if (a != null && a.Kind == SimuLean.Signals.ReactionActionKind.SetItemLabel && a.Name?.Trim() == label && !string.IsNullOrWhiteSpace(a.Value))
                    {
                        var before = found.Count;
                        Records(new[] { label + " = " + a.Value }, r.Id);
                        for (int i = before; i < found.Count; i++) found[i] = (found[i].value, $"reaction '{r.Id}'");
                    }
            return found;
        }

        /// <summary>Who may set the item labels <paramref name="labels"/> besides the label records and the reactions, which the
        /// decisions of <paramref name="report"/> say: the columns of a source's tables, an element whose settings name the
        /// label, and (owner null) an element's own logic (<see cref="EngineLabels"/>).</summary>
        public static List<(string label, LogicOwner owner, string how)> OtherLabelSources(SimulationConfig model, LogicReport report, ICollection<string> labels)
        {
            var found = new List<(string, LogicOwner, string)>();
            if (model == null || report == null) return found;
            foreach (var e in model.Elements)
            {
                var owner = e?.Settings == null ? null : report.Find(e.Name ?? e.Id, "element");
                if (owner == null) continue;
                var columns = new Dictionary<string, string>(StringComparer.Ordinal);
                if (e.Settings is SourceSettings source)
                {
                    if (source.ArrivalsTable != null) foreach (string c in source.ArrivalsTable.Keys) columns[c.Trim()] = "a column of its arrivals table";
                    string name = source.DataTable?.Trim();
                    var table = string.IsNullOrEmpty(name) ? null : model.Tables?.Find(t => t != null && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (table?.Columns != null) foreach (string c in table.Columns.Keys) columns[c.Trim()] = $"a column of the table {name}";
                }
                var named = new HashSet<string>(StringComparer.Ordinal);
                bool file = false;
                Names(e.Settings, e.Settings.GetType(), named, ref file, 0);
                // a setting that names a label it reads (a grouping, a destination) says so among the decisions
                var said = new HashSet<string>(owner.Sites.SelectMany(s => s.Reads.Concat(s.Writes)).Where(r => r.StartsWith("item.", StringComparison.Ordinal)).Select(LabelOf), StringComparer.Ordinal);
                foreach (string label in labels)
                    if (columns.TryGetValue(label, out string column)) found.Add((label, owner, column));
                    else if (named.Contains(label) && !said.Contains(label)) found.Add((label, owner, "perhaps: its settings name this label"));
            }
            foreach (string label in labels)
                if (EngineLabels.Contains(label) && !found.Any(f => f.Item1 == label)) found.Add((label, null, "an element sets it by itself"));
            return found;
        }

        // the label written that `label` most looks like: one letter changed, missing or added, or two swapped; none for a short
        // name, where any other is that near
        private static string Misspelt(string label, IEnumerable<string> written)
        {
            if (label.Length < 4) return null;
            string sorted = Sorted(label);
            return written.Where(w => w.Length >= 4 && (NameSuggestions.Distance(label.ToLowerInvariant(), w.ToLowerInvariant()) <= 1 || Sorted(w) == sorted))
                          .OrderBy(w => w, StringComparer.Ordinal).FirstOrDefault();
        }

        private static string Sorted(string s) => new string(s.ToLowerInvariant().OrderBy(c => c).ToArray());

        // what an item without the label misses, when the setting names the label itself (no expression reads it), else null
        private static string LacksLabel(string key)
            => key == "outputStrategy.destinationLabel" ? "no item has a destination to be routed to"
             : key == "slotLabel" ? "no item has a place of its own" : null;

        // "item.family" / "item.family (label)" → "family"
        private static string LabelOf(string read)
        {
            string s = read.Substring("item.".Length).Trim();
            int cut = s.IndexOfAny(new[] { ' ', '(', '[' });
            return cut >= 0 ? s.Substring(0, cut) : s;
        }

        // The texts of the settings that are not expressions (names a writer may set: a table's columns, a reference label…);
        // fileAtRun when a file is read at run (its columns are not known here).
        private static void Names(object group, Type type, HashSet<string> into, ref bool fileAtRun, int depth)
        {
            if (group == null || depth > 6) return;
            foreach (var m in SettingsPaths.Members(type))
            {
                object v = m.Get(group);
                if (v == null || m.Key == "destinationLabel" || m.Key == "slotLabel") continue;   // labels it reads, never sets
                var a = Attr(m);
                if (a != null && a.Role == SettingRole.File)
                {
                    if (v is string f && f.Trim().Length > 0) fileAtRun = true;
                    continue;
                }
                if (a != null && (a.Context != null || a.Role == SettingRole.Expression || a.Form == LogicForm.Assignments)) continue;
                if (m.IsGroup) { Names(v, m.Type, into, ref fileAtRun, depth + 1); continue; }
                if (m.RecordType != null && v is IList records)
                {
                    foreach (object r in records) Names(r, m.RecordType, into, ref fileAtRun, depth + 1);
                    continue;
                }
                AddNames(v, into);
            }
        }

        private static void AddNames(object v, HashSet<string> into)
        {
            switch (v)
            {
                case string s:
                    if (s.Trim().Length > 0) into.Add(s.Trim());
                    break;
                case IDictionary d:
                    foreach (DictionaryEntry kv in d)
                        if (kv.Key is string k && k.Trim().Length > 0) into.Add(k.Trim());   // a table's columns, not its cells
                    break;
            }
        }
    }
}
