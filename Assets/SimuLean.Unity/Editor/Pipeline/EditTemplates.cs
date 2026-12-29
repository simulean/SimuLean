using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using SimuLean.Data;
using SimuLean.Expressions;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The written list of a <c>simulean_apply</c> as the plain operations it stands for, before any of them runs: an
    /// <c>each</c> (a template: a table of rows and the operations of one row, with holes <c>${…}</c>) becomes its operations
    /// row by row, and an <c>add</c> with <c>set</c> or a list written whole becomes one <c>set</c> per field. The rest of
    /// the command sees ordinary operations, so a template has the same checks, the same undo step and the same result as
    /// the list written by hand. Holes are calculations in the engine's expression language over the row only
    /// (<see cref="ExpressionContext.Template"/>): no model, no table functions, no random numbers. A hole that cannot be
    /// filled is an error, never an empty text.
    /// </summary>
    internal sealed class EditTemplates
    {
        /// <summary>The most operations the templates of one list may give; counted before they are written out.</summary>
        public const int MaxOperations = 20000;

        private const int MaxDepth = 3;
        private const int MaxErrors = 12;

        /// <summary>One operation to run.</summary>
        public sealed class Edit
        {
            public JObject Operation;
            /// <summary>Where it was written: 'operation 3', 'operation 3, row 7 (c=3, s=0), do[2]'.</summary>
            public string Label;
            /// <summary>The same place without the rows (an error repeated in every row is told once); null outside a template.</summary>
            public string Place;
            /// <summary>The add this set belongs to (its index in the list), or -1.</summary>
            public int Of = -1;
        }

        /// <summary>One top-level <c>each</c>: what it gave.</summary>
        public sealed class Use
        {
            public int Operation;
            public JObject Written;
            public string Save;
            /// <summary>The files its rows and joined lists are read from: as written → full path.</summary>
            public readonly Dictionary<string, string> Tables = new Dictionary<string, string>(StringComparer.Ordinal);
            public int Rows, First, Count, FirstRowCount;
        }

        public readonly List<Edit> Edits = new List<Edit>();
        public readonly List<Use> Uses = new List<Use>();
        public readonly List<string> Warnings = new List<string>();

        private readonly List<string> errors = new List<string>();
        private readonly string[] folders;
        private readonly Dictionary<JObject, List<Row>> rowsOf = new Dictionary<JObject, List<Row>>();
        private readonly Dictionary<string, Expression> parsed = new Dictionary<string, Expression>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> used = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> given = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly HashSet<string> run = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> skipped = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> failedPlaces = new HashSet<string>(StringComparer.Ordinal);

        private EditTemplates(string[] folders) { this.folders = folders; }

        /// <summary>The operations of <paramref name="written"/>; throws naming every template that cannot be written out.
        /// <paramref name="folders"/>: where a table file is looked for first (the model's folders).</summary>
        public static EditTemplates Expand(JArray written, params string[] folders)
        {
            var t = new EditTemplates(folders);
            t.CheckSize(written);
            for (int k = 0; k < written.Count; k++)
            {
                string label = $"operation {k + 1}";
                t.Try(label, null, () => t.Top(written[k], k, label));
            }
            if (t.errors.Count == 0) t.CheckNames();
            if (t.errors.Count > 0)
                throw new ArgumentException("The list cannot be written out — nothing was changed: " + string.Join(" | ", t.errors.Take(MaxErrors)) +
                                            (t.errors.Count > MaxErrors ? $" | … and {t.errors.Count - MaxErrors} more." : ""));
            t.WarnUnused();
            return t;
        }

        // ── the written list ─────────────────────────────────────────────────

        private void Top(JToken token, int k, string label)
        {
            if (!(token is JObject op)) { Add(token, label, null); return; }   // refused by the command, with its own words
            if (IsEach(op))
            {
                if (op["when"] != null) throw new ArgumentException("\"when\" belongs to an operation of an each's \"do\", where it reads the row.");
                var use = new Use { Operation = k + 1, Written = op, Save = SaveName(op), Rows = Rows(op).Count, First = Edits.Count };
                if (use.Save != null && Uses.Any(u => string.Equals(u.Save, use.Save, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"save: another template of this list is kept as '{use.Save}': give each its own name.");
                foreach (var holder in TableHolders(op)) use.Tables[(string)holder["rows"]] = FindTable((string)holder["rows"]);
                Uses.Add(use);
                Each(op, null, label, label, 1, use);
                use.Count = Edits.Count - use.First;
                return;
            }
            if (op["when"] != null) throw new ArgumentException("\"when\" belongs to an operation of an each's \"do\": there is no row here.");
            if (op.DescendantsAndSelf().OfType<JValue>().Any(v => v.Type == JTokenType.String && ((string)v).Contains("${")))
                throw new ArgumentException("a hole ${…} is filled from a row: write the operation in the \"do\" of an each.");
            Add(op, label, null);
        }

        /// <summary>The parts of an each that read a table file: itself, its joined lists and the eachs inside it.</summary>
        internal static IEnumerable<JObject> TableHolders(JObject each)
        {
            if (each["rows"]?.Type == JTokenType.String) yield return each;
            if (each["let"] is JObject let)
                foreach (var list in let.Properties().Select(p => p.Value).OfType<JObject>())
                    if (list["rows"]?.Type == JTokenType.String) yield return list;
            if (each["do"] is JArray body)
                foreach (var inner in body.OfType<JObject>().Where(IsEach))
                    foreach (var holder in TableHolders(inner)) yield return holder;
        }

        private static bool IsEach(JObject op) => string.Equals((string)(op["op"] as JValue), "each", StringComparison.OrdinalIgnoreCase);

        private static readonly string[] EachKeys = { "op", "rows", "count", "let", "do", "when", "save" };

        private void Each(JObject op, Scope outer, string label, string place, int depth, Use use = null)
        {
            var rows = Rows(op);
            var let = op["let"] as JObject;
            var known = rows.Count > 0 ? rows[0].Names.ToList() : new List<string>();
            var lets = let?.Properties().Select(p => p.Name).ToList() ?? new List<string>();
            foreach (string n in lets.Where(n => !Identifier.IsMatch(n)))
                throw new ArgumentException($"let: '{n}' is not a name (letters, digits and _, not starting with a digit).");
            foreach (string n in lets.Where(known.Contains)) throw new ArgumentException($"let: '{n}' is already a column.");
            foreach (string n in known.Concat(lets).Where(n => n != RowNumber && outer != null && outer.Has(n)))
                throw new ArgumentException($"'{n}' is already a name of the each outside this one: give it another name.");
            given[place] = known.Where(n => n != RowNumber).Concat(lets).ToList();
            if (!used.TryGetValue(place, out var names)) used[place] = names = new HashSet<string>(StringComparer.Ordinal);
            var body = (JArray)op["do"];
            for (int r = 0; r < rows.Count; r++)
            {
                string at = $"{label}, row {r + 1}{rows[r].Told}";
                var scope = new Scope(outer, rows[r], names);
                bool ready = Try(at, place, () =>
                {
                    foreach (var p in let?.Properties() ?? Enumerable.Empty<JProperty>())
                        scope.Set(p.Name, In("let " + p.Name, () => p.Value is JObject list ? Joined(list, scope, place + ", let " + p.Name) : Let(p.Value, scope)));
                });
                if (!ready) continue;
                for (int d = 0; d < body.Count; d++)
                {
                    string here = $"{at}, do[{d + 1}]", spot = $"{place}, do[{d + 1}]";
                    var item = body[d];
                    Try(here, spot, () => Item(item, scope, here, spot, depth));
                }
                if (use != null && use.FirstRowCount == 0) use.FirstRowCount = Edits.Count - use.First;
            }
        }

        private void Item(JToken item, Scope scope, string label, string place, int depth)
        {
            if (!(item is JObject op)) throw new ArgumentException("not an object.");
            if (op["when"] is JToken when && when.Type != JTokenType.Null)
            {
                string text = when.Type == JTokenType.String ? (string)when : when.ToString(Newtonsoft.Json.Formatting.None).ToLowerInvariant();
                bool runs = In("when", () => Holds(text, scope));
                if (!runs) { if (!skipped.ContainsKey(place)) skipped[place] = text; return; }
            }
            run.Add(place);
            if (IsEach(op))
            {
                if (depth >= MaxDepth) throw new ArgumentException($"an each inside another, {MaxDepth} levels at most: put the combinations in the table.");
                if (op["save"] != null) throw new ArgumentException("\"save\" belongs to the outer each.");
                Each(op, scope, label, place, depth + 1);
                return;
            }
            var filled = (JObject)Fill(op, scope);
            filled.Remove("when");
            Add(filled, label, place);
        }

        // ── an operation as plain ones ───────────────────────────────────────

        private void Add(JToken token, string label, string place)
        {
            var op = token as JObject;
            string kind = op != null && op["op"]?.Type == JTokenType.String ? ((string)op["op"]).ToLowerInvariant() : "";
            var fields = op?["set"];
            if (fields != null && fields.Type != JTokenType.Null)
            {
                if (kind != "add" && kind != "add_team" && kind != "set")
                    throw new ArgumentException($"\"set\" gives the fields of an add, an add_team or a set, not of '{kind}'.");
                if (!(fields is JObject map)) throw new ArgumentException("\"set\" is an object: {\"capacity\": 5, …}.");
                if (kind == "set" && (op["key"] != null || op["value"] != null || op["remove"] != null))
                    throw new ArgumentException("a set takes \"key\" and \"value\", or the several fields of \"set\", not both.");
                string name = (string)(op[kind == "set" ? "object" : "name"] as JValue);
                if (string.IsNullOrWhiteSpace(name))
                    throw new ArgumentException(kind == "set" ? "no \"object\"." : "an operation with \"set\" needs the \"name\" of what it adds.");
                int of = -1;
                if (kind != "set")
                {
                    var bare = (JObject)op.DeepClone();
                    bare.Remove("set");
                    of = Edits.Count;
                    Edits.Add(new Edit { Operation = bare, Label = label, Place = place });
                }
                foreach (var p in map.Properties()) Field(name, p.Name, p.Value, label, place, of);
                return;
            }
            if (kind == "set" && (op["value"] is JObject || (op["value"] is JArray list && !Joins(list))) && op["object"] != null && op["key"] != null)
            {
                Field((string)op["object"], (string)op["key"], op["value"], label, place, -1);
                return;
            }
            Edits.Add(new Edit { Operation = op ?? new JObject { ["op"] = token }, Label = label, Place = place });
        }

        // one field: a value, an object (its fields) or a list written whole (emptied, then item by item)
        private void Field(string target, string key, JToken value, string label, string place, int of)
        {
            if (value is JObject o)
            {
                if (!o.HasValues) throw new ArgumentException($"{key}: an empty object.");
                foreach (var p in o.Properties()) Field(target, key + "." + p.Name, p.Value, label, place, of);
                return;
            }
            if (value is JArray list && !Joins(list))
            {
                Set(target, key, "", label, place, of);
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is JObject item && !item.HasValues) throw new ArgumentException($"{key}[{i}]: an empty object.");
                    Field(target, $"{key}[{i}]", list[i], label, place, of);
                }
                return;
            }
            if (value == null || value.Type == JTokenType.Null) throw new ArgumentException($"{key}: no value (\"\" clears a field).");
            Set(target, key, value, label, place, of);
        }

        private void Set(string target, string key, JToken value, string label, string place, int of)
            => Edits.Add(new Edit
            {
                Operation = new JObject { ["op"] = "set", ["object"] = target, ["key"] = key, ["value"] = value },
                Label = $"{label}, {key}", Place = place != null ? $"{place}, {key}" : null, Of = of,
            });

        // a list the set command takes as one text, 'a,b,c': plain values without a comma inside
        private static bool Joins(JArray list)
            => list.All(x => x is JValue v && v.Type != JTokenType.Null && !(v.Type == JTokenType.String && ((string)v).Contains(",")));

        // two operations that add the same name: the second would fail far from its cause
        private void CheckNames()
        {
            var first = new Dictionary<string, Edit>(StringComparer.Ordinal);
            foreach (var e in Edits)
            {
                string kind = ((string)(e.Operation["op"] as JValue) ?? "").ToLowerInvariant();
                string name = kind == "add" || kind == "add_team" ? (string)(e.Operation["name"] as JValue) : null;
                if (string.IsNullOrEmpty(name)) continue;
                if (!first.TryGetValue(name, out var other)) { first[name] = e; continue; }
                if (e.Place == null && other.Place == null) continue;   // a plain list: the command's own check
                errors.Add($"{e.Label}: adds '{name}', which {other.Label} adds too: the name needs a hole that differs in each row.");
                if (errors.Count > MaxErrors) return;
            }
        }

        // ── rows ─────────────────────────────────────────────────────────────

        private const string RowNumber = "i";
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$");

        private readonly struct Cell
        {
            public readonly ExprValue Value;
            public readonly string Text;
            public Cell(ExprValue value, string text) { Value = value; Text = text; }
            public bool Empty => Value.Missing;
        }

        private sealed class Row
        {
            public readonly List<string> Names = new List<string>();
            public readonly Dictionary<string, Cell> Cells = new Dictionary<string, Cell>(StringComparer.Ordinal);
            public string Told = "";

            public void Add(string name, Cell cell) { Names.Add(name); Cells[name] = cell; }

            public void Tell()
            {
                var some = Names.Where(n => n != RowNumber).Take(3).Select(n => $"{n}={(Cells[n].Text.Length > 20 ? Cells[n].Text.Substring(0, 20) + "…" : Cells[n].Text)}").ToList();
                Told = some.Count > 0 ? $" ({string.Join(", ", some)})" : "";
            }
        }

        private static Cell CellOf(string text)
            => string.IsNullOrEmpty(text) ? new Cell(ExprValue.None, "")
             : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && ExprValue.IsFinite(d) ? new Cell(ExprValue.Of(d), text)
             : new Cell(ExprValue.Of(text), text);

        private static Cell NumberCell(double d) => new Cell(ExprValue.Of(d), Written(ExprValue.Of(d)));

        private List<Row> Rows(JObject op)
        {
            if (rowsOf.TryGetValue(op, out var rows)) return rows;
            var unknown = op.Properties().Select(p => p.Name).Where(n => !EachKeys.Contains(n)).ToList();
            if (unknown.Count > 0) throw new ArgumentException($"an each takes {string.Join(", ", EachKeys.Skip(1))} — not {string.Join(", ", unknown)}.");
            if (!(op["do"] is JArray body) || body.Count == 0) throw new ArgumentException("an each needs \"do\": the list of operations of one row.");
            if (op["let"] != null && !(op["let"] is JObject)) throw new ArgumentException("\"let\" is an object: {\"name\": \"text with ${holes}\", \"x\": \"=calculation\"}.");
            return Table(op);
        }

        // the rows of an each or of a joined list: "rows" (a CSV file or a list) or "count"
        private List<Row> Table(JObject op)
        {
            if (rowsOf.TryGetValue(op, out var rows)) return rows;
            if ((op["rows"] == null) == (op["count"] == null)) throw new ArgumentException("give \"rows\" (a CSV file or a list of objects) or \"count\", one of them.");
            rows = new List<Row>();
            if (op["count"] is JToken count)
            {
                if (count.Type != JTokenType.Integer || (long)count < 1 || (long)count > MaxOperations)
                    throw new ArgumentException($"count: '{count}' is not a whole number from 1 to {MaxOperations}.");
                for (int i = 0; i < (int)count; i++) rows.Add(new Row());
            }
            else if (op["rows"] is JArray list)
            {
                foreach (var x in list)
                {
                    if (!(x is JObject o)) throw new ArgumentException("rows: each row is an object, {\"column\": value, …}.");
                    var row = new Row();
                    foreach (var p in o.Properties())
                    {
                        if (p.Value is JContainer) throw new ArgumentException($"rows: '{p.Name}' is not a plain value.");
                        row.Add(p.Name, p.Value.Type == JTokenType.Boolean ? new Cell(ExprValue.Of((bool)p.Value ? 1 : 0), (bool)p.Value ? "true" : "false")
                                      : p.Value.Type == JTokenType.Integer || p.Value.Type == JTokenType.Float ? NumberCell((double)p.Value)
                                      : CellOf((string)p.Value));
                    }
                    rows.Add(row);
                }
                // a column a row leaves out is an empty cell of that row
                var all = rows.SelectMany(r => r.Names).Distinct().ToList();
                foreach (var row in rows) foreach (string n in all) if (!row.Cells.ContainsKey(n)) row.Add(n, CellOf(""));
            }
            else if (op["rows"].Type == JTokenType.String)
            {
                var table = ReadTable(FindTable((string)op["rows"]));
                int n = table.Count > 0 ? table.Values.Max(c => c.Count) : 0;
                for (int r = 0; r < n; r++)
                {
                    var row = new Row();
                    foreach (var c in table) row.Add(c.Key, CellOf(c.Value[r]));
                    rows.Add(row);
                }
            }
            else throw new ArgumentException("rows: a CSV file or a list of objects.");
            if (rows.Count == 0) throw new ArgumentException("rows: the table has no rows.");
            for (int r = 0; r < rows.Count; r++)
            {
                if (!rows[r].Cells.ContainsKey(RowNumber)) rows[r].Add(RowNumber, NumberCell(r + 1));
                rows[r].Tell();
            }
            return rowsOf[op] = rows;
        }

        private static Dictionary<string, List<string>> ReadTable(string path)
        {
            try { return TableReader.Read(path); }
            catch (NotSupportedException) { throw new ArgumentException($"rows: '{path}' is not a .csv or .data table (save an Excel sheet as CSV)."); }
        }

        private string FindTable(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) throw new ArgumentException("rows: no file named.");
            if (file.Contains("${")) throw new ArgumentException("rows: a file's name takes no holes (one table, whose rows an operation's \"when\" chooses).");
            var places = folders.Where(f => !string.IsNullOrEmpty(f)).Select(f => Path.Combine(ResultsOutput.ProjectRoot, f, file))
                                .Concat(new[] { file, Path.Combine(ResultsOutput.ProjectRoot, file), Path.Combine(Application.dataPath, file) });
            return places.Where(File.Exists).Select(Path.GetFullPath).FirstOrDefault()
                   ?? throw new ArgumentException($"rows: no file '{file}' (looked for in the model's folder, the project and Assets).");
        }

        // counted before anything is written out
        private void CheckSize(JArray written)
        {
            double total = 0;
            for (int k = 0; k < written.Count; k++)
                if (written[k] is JObject op && IsEach(op))
                    Try($"operation {k + 1}", null, () => total += SizeOf(op, 1));
            if (total > MaxOperations)
                throw new ArgumentException($"The templates give up to {total.ToString("0", CultureInfo.InvariantCulture)} operations, over the {MaxOperations} of one list — nothing was changed: split the table.");
            errors.Clear();   // told again, once, as they are written out
        }

        private double SizeOf(JObject op, int depth)
        {
            double one = 0;
            int rows = Rows(op).Count;
            foreach (var item in (JArray)op["do"])
                one += item is JObject o && IsEach(o) ? (depth < MaxDepth ? SizeOf(o, depth + 1) : 0)
                     : 1 + ((item as JObject)?["set"] is JContainer set ? set.Descendants().OfType<JValue>().Count() : 0);
            return one * rows;
        }

        private static string SaveName(JObject op)
        {
            if (op["save"] == null) return null;
            string name = ((string)(op["save"] as JValue) ?? "").Trim();
            if (!Regex.IsMatch(name, @"^[\w][\w \-]*$")) throw new ArgumentException($"save: '{name}' is not a file name (letters, digits, spaces, - and _).");
            return name;
        }

        // ── holes ────────────────────────────────────────────────────────────

        private static readonly Regex Hole = new Regex(@"\$\{([^{}]*)\}");
        private static readonly Regex Padding = new Regex(@"(?<!\|)\|\s*(0+)\s*$");

        private JToken Fill(JToken token, Scope scope)
        {
            switch (token)
            {
                case JObject o:
                    var filled = new JObject();
                    foreach (var p in o.Properties())
                    {
                        string name = In(p.Name, () => FillText(p.Name, scope).Text);
                        if (filled.ContainsKey(name)) throw new ArgumentException($"'{name}' is given twice.");
                        filled[name] = Named(p.Name, p.Value, scope);
                    }
                    return filled;
                case JArray a: return new JArray(a.Select(x => Fill(x, scope)));
                case JValue v when v.Type == JTokenType.String: return new JValue(FillText((string)v, scope).Text);
                default: return token.DeepClone();
            }
        }

        private JToken Named(string name, JToken value, Scope scope) => In(name, () => Fill(value, scope));

        private Cell FillText(string text, Scope scope)
        {
            var holes = Hole.Matches(text);
            if (Regex.Matches(text, @"\$\{").Count != holes.Count) throw new ArgumentException($"'{text}': a hole is written ${{…}}, without braces inside.");
            if (holes.Count == 0) return new Cell(ExprValue.Of(text), text);
            if (holes.Count == 1 && holes[0].Length == text.Length) return Value(holes[0].Groups[1].Value, scope);
            string all = Hole.Replace(text, m => Value(m.Groups[1].Value, scope).Text);
            return new Cell(ExprValue.Of(all), all);
        }

        private Cell Let(JToken value, Scope scope)
        {
            if (value is JContainer || value.Type == JTokenType.Null) throw new ArgumentException("a text, a calculation '=…' or a number.");
            if (value.Type != JTokenType.String) return value.Type == JTokenType.Boolean ? NumberCell((bool)value ? 1 : 0) : NumberCell((double)value);
            string text = (string)value;
            return text.StartsWith("=", StringComparison.Ordinal) ? Value(Plain(text.Substring(1)), scope) : FillText(text, scope);
        }

        private static readonly string[] JoinKeys = { "rows", "count", "text", "when", "join" };

        // a text made of one piece per row of a list: "content('Ring0') + content('Ring1') + …", "A;B;C"
        private Cell Joined(JObject list, Scope outer, string place)
        {
            var unknown = list.Properties().Select(p => p.Name).Where(n => !JoinKeys.Contains(n)).ToList();
            if (unknown.Count > 0) throw new ArgumentException($"a joined list takes {string.Join(", ", JoinKeys)} — not {string.Join(", ", unknown)}.");
            if (list["text"]?.Type != JTokenType.String) throw new ArgumentException("a joined list needs \"text\": the piece of one row.");
            var rows = Table(list);
            if ((joined += rows.Count) > MaxPieces) throw new ArgumentException($"the joined lists read over {MaxPieces} rows: split the table.");
            foreach (string n in rows[0].Names.Where(n => n != RowNumber && outer.Has(n)))
                throw new ArgumentException($"'{n}' is already a name of the row it is joined for: give the column another name.");
            if (!used.TryGetValue(place, out var names)) used[place] = names = new HashSet<string>(StringComparer.Ordinal);
            given[place] = rows[0].Names.Where(n => n != RowNumber).ToList();
            var pieces = new List<string>();
            for (int r = 0; r < rows.Count; r++)
            {
                var scope = new Scope(outer, rows[r], names);
                int at = r;
                string piece = In($"row {at + 1}{rows[at].Told}", () =>
                    list["when"] != null && !Holds((string)list["when"], scope) ? null : FillText((string)list["text"], scope).Text);
                if (piece != null) pieces.Add(piece);
            }
            if (pieces.Count == 0) throw new ArgumentException($"no row meets its when '{list["when"]}': the text would be empty.");
            string all = string.Join(list["join"] == null ? "" : (string)list["join"], pieces);
            return new Cell(ExprValue.Of(all), all);
        }

        private const int MaxPieces = 200000;
        private int joined;

        private bool Holds(string text, Scope scope)
        {
            var v = Evaluate(Plain(text), scope);
            if (v.IsText) throw new ArgumentException($"'{text}' gives the text '{v.Text}', not a condition: compare it (x == '{v.Text}') or test it with has(x).");
            return v.Number != 0;
        }

        private static string Plain(string text)
            => text.Contains("${") ? throw new ArgumentException($"'{text}' is a calculation: write its names without ${{…}}.") : text;

        // the value of one hole and how it is written
        private Cell Value(string text, Scope scope)
        {
            var pad = Padding.Match(text);
            string calculation = (pad.Success ? text.Substring(0, pad.Index) : text).Trim();
            if (calculation.Length == 0) throw new ArgumentException("an empty hole ${}.");
            var v = Evaluate(calculation, scope);
            if (v.Missing) throw new ArgumentException($"'{calculation}' has no value in this row.");
            if (pad.Success)
            {
                if (v.IsText || v.Number < 0 || v.Number != Math.Floor(v.Number))
                    throw new ArgumentException($"'{text}': |{pad.Groups[1].Value} writes a whole number from 0 up, not '{v}'.");
                return new Cell(v, Written(v).PadLeft(pad.Groups[1].Length, '0'));
            }
            // a column alone is written as the table has it ('07' stays '07')
            return new Cell(v, scope.TryGet(calculation, out var cell) ? cell.Text : Written(v));
        }

        // a number without the noise of its arithmetic (154.85, not 154.85000000000002)
        private static string Written(ExprValue v)
            => v.IsText ? v.Text
             : v.Number == Math.Floor(v.Number) && Math.Abs(v.Number) < 1e15 ? (v.Number + 0.0).ToString("0", CultureInfo.InvariantCulture)
             : double.Parse(v.Number.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);

        private ExprValue Evaluate(string text, Scope scope)
        {
            if (!parsed.TryGetValue(text, out var e))
            {
                try { e = Expression.Parse(text, ExpressionContext.Template); }
                catch (FormatException x) { throw new ArgumentException($"'{text}': {x.Message}"); }
                parsed[text] = e;
            }
            foreach (string name in e.References)
                if (!scope.Has(name))
                    throw new ArgumentException($"'{text}': no name '{name}' here (there are {string.Join(", ", scope.All())}).{NameSuggestions.DidYouMean(name, scope.All())}");
            scope.Reading = text;
            try { return e.Evaluate(scope); }
            catch (ExpressionException x) { throw new ArgumentException($"'{text}': {(x.InnerException ?? x).Message}"); }
        }

        /// <summary>The names of a row: its cells, those of its <c>let</c>, then the row of the each outside.</summary>
        private sealed class Scope : IExpressionScope
        {
            private readonly Scope outer;
            private readonly Dictionary<string, Cell> cells;
            private readonly List<string> names;
            private readonly HashSet<string> used;
            public string Reading = "";

            public Scope(Scope outer, Row row, HashSet<string> used)
            {
                this.outer = outer; this.used = used;
                cells = new Dictionary<string, Cell>(row.Cells, StringComparer.Ordinal);
                names = new List<string>(row.Names);
            }

            public void Set(string name, Cell cell) { cells[name] = cell; names.Add(name); }
            public bool Has(string name) => cells.ContainsKey(name) || (outer != null && outer.Has(name));
            public IEnumerable<string> All() => (outer == null ? names : names.Concat(outer.All())).Distinct();

            public bool TryGet(string name, out Cell cell)
            {
                if (cells.TryGetValue(name, out cell)) { used.Add(name); return true; }
                return outer != null && outer.TryGet(name, out cell);
            }

            public double Now => throw new InvalidOperationException("there is no time here: a template is filled before the model runs.");

            public ExprValue Get(string root, string name)
            {
                if (!TryGet(name, out var cell)) return ExprValue.None;
                if (cell.Empty && !Regex.IsMatch(Reading, @"\bhas\(\s*" + Regex.Escape(name) + @"\s*\)|\b" + Regex.Escape(name) + @"\s*\?\?"))
                    throw new InvalidOperationException($"'{name}' is empty in this row (a cell that may be empty is tested with has({name})).");
                return cell.Value;
            }
        }

        // ── messages ─────────────────────────────────────────────────────────

        // runs a part; its error is kept with where it is (once per place: a template's mistake is in every row)
        private bool Try(string label, string place, Action part)
        {
            try { part(); return true; }
            catch (ArgumentException e) { Fail(label, place, e.Message); }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException || e is InvalidCastException || e is OverflowException)
            { Fail(label, place, e.Message); }
            return false;
        }

        private void Fail(string label, string place, string message)
        {
            if (place == null || failedPlaces.Add(place)) errors.Add($"{label}: {message}");
        }

        // names the field an error is in
        private static T In<T>(string what, Func<T> part)
        {
            try { return part(); }
            catch (ArgumentException e) { throw new ArgumentException($"{what}: {e.Message}"); }
        }

        private void WarnUnused()
        {
            foreach (var g in given)
            {
                var idle = g.Value.Where(n => !used[g.Key].Contains(n)).ToList();
                if (idle.Count > 0) Warnings.Add($"{g.Key}: {string.Join(", ", idle)} {(idle.Count == 1 ? "is" : "are")} in the rows or let but in no hole.");
            }
            foreach (var s in skipped.Where(s => !run.Contains(s.Key))) Warnings.Add($"{s.Key}: no row meets its when '{s.Value}': it made nothing.");
        }
    }
}
