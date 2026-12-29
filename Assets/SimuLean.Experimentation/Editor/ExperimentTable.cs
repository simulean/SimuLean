using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SimuLean.Optimization;
using SimuLean.Results;

namespace SimuLean.Experimentation.Editor
{
    /// <summary>One scenario row as plain data: its name, replications and one value per parameter (in order).</summary>
    public sealed class ScenarioRow
    {
        public string Name = "";
        public int Replications = 1;
        /// <summary>The layout it runs (empty = the base).</summary>
        public string Layout = "";
        public List<string> Values = new List<string>();

        public ScenarioRow() { }
        public ScenarioRow(string name, int replications, IEnumerable<string> values)
        {
            Name = name ?? ""; Replications = replications; Values = values != null ? values.ToList() : new List<string>();
        }
    }

    /// <summary>A pasted scenario: <see cref="Replications"/> null and a null value mean the column was not pasted.</summary>
    public sealed class PastedScenario
    {
        public string Name = "";
        public int? Replications;
        public string Layout;
        public string[] Values = Array.Empty<string>();
    }

    /// <summary>What a pasted table holds: its scenarios, which parameter each column fills, and its problems (nothing is
    /// applied while there is one).</summary>
    public sealed class PasteResult
    {
        public readonly List<PastedScenario> Scenarios = new List<PastedScenario>();
        public readonly List<string> Errors = new List<string>();
        /// <summary>Header cells that name no parameter (their column is skipped).</summary>
        public readonly List<string> IgnoredColumns = new List<string>();
        /// <summary>Parameter indices a column of the paste fills.</summary>
        public readonly List<int> PastedParameters = new List<int>();
        public bool Ok => Errors.Count == 0;
    }

    /// <summary>The paste applied to the current scenarios: the new rows and what changed.</summary>
    public sealed class PasteMerge
    {
        public readonly List<ScenarioRow> Rows = new List<ScenarioRow>();
        public int Updated, Added, Removed;
    }

    /// <summary>A scenario of a finished experiment: its runs and, per metric, the summary across its replications.</summary>
    public sealed class ScenarioResult
    {
        public string Scenario = "";
        public int Runs, Failed;
        public StatSummary[] Metrics = Array.Empty<StatSummary>();
    }

    /// <summary>
    /// The Experimenter's design as a table — scenarios × parameters — with no editor state: the run total, which cells
    /// differ from the base (first) scenario, the tab-separated text Excel copies and pastes, the check of a pasted value
    /// against its parameter's kind, and the scenario × metric summary of the results. The inspector and the
    /// <see cref="ExperimenterWindow"/> draw it; tests check it.
    /// </summary>
    public static class ExperimentTable
    {
        public const string NameHeader = "Scenario", RepsHeader = "Replications", LayoutHeader = "Layout";
        private const int MaxListedErrors = 12;

        // ── counts ───────────────────────────────────────────────────────────

        /// <summary>Runs of the experiment: the sum of every scenario's replications (at least 1 each); no scenario = the
        /// one baseline run the Experimenter makes then.</summary>
        public static long RunTotal(IEnumerable<int> replications)
        {
            long total = 0;
            int scenarios = 0;
            foreach (int r in replications) { total += Math.Max(1, r); scenarios++; }
            return scenarios == 0 ? 1 : total;
        }

        // ── differences ──────────────────────────────────────────────────────

        /// <summary>True when the value of parameter <paramref name="p"/> in <paramref name="values"/> is not the base
        /// scenario's. Numbers compare by value (2 = 2.0), yes / no by meaning (true = 1), texts trimmed, ordinal.</summary>
        public static bool DiffersFromBase(IReadOnlyList<string> baseValues, IReadOnlyList<string> values, int p)
            => !SameValue(At(baseValues, p), At(values, p));

        public static bool SameValue(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim();
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            bool? ba = Bool(a), bb = Bool(b);
            if (ba.HasValue && bb.HasValue) return ba.Value == bb.Value;
            var na = Numbers(a); var nb = Numbers(b);
            return na != null && nb != null && na.SequenceEqual(nb);
        }

        private static string At(IReadOnlyList<string> values, int p) => values != null && p >= 0 && p < values.Count ? values[p] : "";

        // a yes / no value: true / false (any case) or 1 / 0
        private static bool? Bool(string s)
        {
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return null;
        }

        private static readonly char[] VectorSeparators = { ',', ';', '|' };

        /// <summary>The numbers of a value (one, or a vector separated by , ; |); null when a part is not a number.</summary>
        public static double[] Numbers(string s)
        {
            var parts = (s ?? "").Split(VectorSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            var result = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])) return null;
            return result;
        }

        /// <summary>"<paramref name="name"/> copy", or "… copy 2", "… copy 3": the first no scenario uses (scenarios are
        /// told apart by name).</summary>
        public static string UniqueName(string name, IEnumerable<string> used)
        {
            var taken = new HashSet<string>(used ?? Array.Empty<string>(), StringComparer.Ordinal);
            string stem = (string.IsNullOrWhiteSpace(name) ? "Scenario" : name.Trim()) + " copy";
            if (!taken.Contains(stem)) return stem;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{stem} {k}")) return $"{stem} {k}";
        }

        // ── search ───────────────────────────────────────────────────────────

        /// <summary>True when every word of <paramref name="filter"/> is in one of <paramref name="texts"/> (any case); an
        /// empty filter matches everything.</summary>
        public static bool Matches(string filter, params string[] texts)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            foreach (string word in filter.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (!texts.Any(t => t != null && t.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            return true;
        }

        // ── values ───────────────────────────────────────────────────────────

        /// <summary>Why <paramref name="value"/> does not fit its parameter (null: it does, or the kind is not known): a
        /// value of the wrong kind, or another count of values than the parameter's <see cref="ParameterInfo.Length"/> (a
        /// number is one value; "1,5" pasted from a comma-decimal spreadsheet is two, and the problem says to use '.'). An
        /// empty value is accepted: the editor shows the current setting for it, as for a new scenario.</summary>
        public static string CheckValue(ParameterInfo info, string value)
        {
            if (info == null || info.IsText) return null;
            string v = (value ?? "").Trim();
            if (v.Length == 0) return null;
            if (info.Kind == VariableKind.Choice)
                return info.Options.Contains(v) ? null : $"'{v}' is not an option ({string.Join(", ", info.Options)})";
            if (info.Kind != VariableKind.Binary && info.Kind != VariableKind.Integer && info.Kind != VariableKind.Real) return null;

            string[] parts = v.Split(VectorSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                string t = part.Trim();
                if (info.Kind == VariableKind.Binary)
                {
                    if (Bool(t) == null) return $"'{t}' is not true / false";
                    continue;
                }
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                    return $"'{t}' is not a number (decimal point: '.')";
                if (info.Kind == VariableKind.Integer && Math.Abs(d - Math.Round(d)) > 1e-9) return $"'{t}' is not an integer";
            }
            // the apply needs exactly the parameter's count of values
            int length = Math.Max(1, info.Length);
            if (parts.Length == length) return null;
            if (length == 1 && info.Kind != VariableKind.Binary && parts.Length == 2 && v.IndexOf(',') >= 0 && v.IndexOfAny(new[] { ';', '|' }) < 0)
                return $"'{v}' is two numbers, the parameter takes one: use a decimal point '.'";
            return length == 1 ? $"'{v}' has {parts.Length} values, the parameter takes one"
                               : $"'{v}' has {parts.Length} values, the parameter takes {length}";
        }

        /// <summary>A number as a comma-decimal spreadsheet writes it, with the decimal point, where the parameter takes one number: "1,5" is 1.5. "1,500" is
        /// left as it is, as it may be a thousand and a half.</summary>
        public static string DecimalPoint(ParameterInfo info, string value)
            => info != null && !info.IsText && !info.IsList && info.Kind == VariableKind.Real && info.Length <= 1 && value != null
               && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"^[-+]?\d+,(\d{1,2}|\d{4,})$") ? value.Trim().Replace(',', '.') : value;

        // ── TSV (Excel's clipboard format) ───────────────────────────────────

        /// <summary>A text file of scenarios (separated by commas, semicolons or tabs, found by itself) as <see cref="ParsePaste"/> reads it.</summary>
        public static string FromFile(string path)
        {
            // Excel keeps the file it shows open for itself
            using var stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
            using var bytes = new System.IO.MemoryStream();
            stream.CopyTo(bytes);
            return FromCsv(TextOf(bytes.ToArray()));
        }

        /// <summary>The text of a file in UTF-8 or, when it is not, in the Western code page Excel's plain CSV is written with.</summary>
        internal static string TextOf(byte[] file)
        {
            try
            {
                bool utf16 = file.Length > 1 && (file[0] == 0xFF && file[1] == 0xFE || file[0] == 0xFE && file[1] == 0xFF);
                if (!utf16) new UTF8Encoding(false, true).GetCharCount(file);   // the reader does not refuse a letter cut at the very end
                using var reader = new System.IO.StreamReader(new System.IO.MemoryStream(file), new UTF8Encoding(false, true));
                return reader.ReadToEnd();
            }
            catch (DecoderFallbackException) { return Encoding.GetEncoding("iso-8859-1").GetString(file); }
        }

        public static string FromCsv(string text)
            => string.Join("\r\n", SimuLean.Data.TableReader.ParseCsv(text ?? "").Select(row => string.Join("\t", row.Select(Cell))));


        /// <summary>The scenarios as tab-separated text: a header (Scenario, Replications, Layout when a scenario has one, then
        /// each parameter's name) and a row per scenario. A cell with a tab, a line break or a quote is quoted, as Excel does.</summary>
        public static string ToTsv(IReadOnlyList<string> parameterNames, IEnumerable<ScenarioRow> rows)
        {
            var sb = new StringBuilder();
            var all = rows.ToList();
            // a parameter of that name keeps the column: a paste could not tell them apart
            bool laid = all.Any(r => !string.IsNullOrWhiteSpace(r.Layout)) && !parameterNames.Any(p => Eq((p ?? "").Trim(), LayoutHeader));
            var header = new List<string> { NameHeader, RepsHeader };
            if (laid) header.Add(LayoutHeader);
            header.AddRange(parameterNames);
            sb.Append(string.Join("\t", header.Select(Cell))).Append("\r\n");
            foreach (var r in all)
            {
                var cells = new List<string> { r.Name, Math.Max(1, r.Replications).ToString(CultureInfo.InvariantCulture) };
                if (laid) cells.Add(string.IsNullOrWhiteSpace(r.Layout) ? Study.BaseLayout : r.Layout.Trim());
                for (int p = 0; p < parameterNames.Count; p++) cells.Add(p < r.Values.Count ? r.Values[p] ?? "" : "");
                sb.Append(string.Join("\t", cells.Select(Cell))).Append("\r\n");
            }
            return sb.ToString();
        }

        public static string Cell(string s)
        {
            s = s ?? "";
            if (s.IndexOfAny(new[] { '\t', '\n', '\r', '"' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>The cells of tab-separated text (rows of cells): quoted cells may hold tabs, line breaks and doubled
        /// quotes; \r\n, \n and \r end a row; empty lines are skipped.</summary>
        public static List<List<string>> ParseCells(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            text = text ?? "";
            bool quoted = false, cellStarted = false;
            void EndCell() { row.Add(cell.ToString()); cell.Clear(); cellStarted = false; }
            void EndRow()
            {
                EndCell();
                if (row.Any(x => x.Trim().Length > 0)) rows.Add(row);   // an empty line (or one of empty cells) is no row
                row = new List<string>();
            }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                        else quoted = false;
                    }
                    else cell.Append(c);
                    continue;
                }
                if (c == '"' && !cellStarted && cell.Length == 0) { quoted = true; cellStarted = true; }
                else if (c == '\t') EndCell();
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    EndRow();
                }
                else { cell.Append(c); cellStarted = true; }
            }
            if (cellStarted || cell.Length > 0 || row.Count > 0) EndRow();
            return rows;
        }

        /// <summary>
        /// Reads a pasted table: the header names the columns (Scenario — or Name —, Replications — or Reps —, Layout, and
        /// parameters by name, any case, in any order; a column of another name is skipped and reported), then a scenario
        /// per row. Names must be present and unique, replications whole numbers ≥ 1, and each value fit its parameter
        /// (<paramref name="check"/>: parameter index and value → the problem, or null); a layout must be one of
        /// <paramref name="layouts"/>, the base's name or empty.
        /// </summary>
        public static PasteResult ParsePaste(string text, IReadOnlyList<string> parameterNames, Func<int, string, string> check = null, IReadOnlyList<string> layouts = null)
        {
            var result = new PasteResult();
            var rows = ParseCells(text);
            if (rows.Count == 0) { result.Errors.Add("The clipboard holds no table."); return result; }

            var header = rows[0];
            int nameCol = -1, repsCol = -1, layoutCol = -1;
            var paramOfCol = new int[header.Count];
            var taken = new HashSet<int>();
            for (int c = 0; c < header.Count; c++)
            {
                paramOfCol[c] = -1;
                string h = header[c].Trim();
                if (nameCol < 0 && (Eq(h, NameHeader) || Eq(h, "Name"))) { nameCol = c; continue; }
                if (repsCol < 0 && (Eq(h, RepsHeader) || Eq(h, "Reps"))) { repsCol = c; continue; }
                int p = -1;
                for (int k = 0; k < parameterNames.Count; k++)
                    if (!taken.Contains(k) && Eq(h, (parameterNames[k] ?? "").Trim())) { p = k; break; }
                if (p >= 0) { paramOfCol[c] = p; taken.Add(p); result.PastedParameters.Add(p); }
                else if (layoutCol < 0 && Eq(h, LayoutHeader)) layoutCol = c;
                else if (h.Length > 0) result.IgnoredColumns.Add(h);
            }
            if (nameCol < 0)
            {
                result.Errors.Add($"The first row must be the header: {NameHeader}, {RepsHeader}, then the parameters' names (Copy writes one).");
                return result;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 1; r < rows.Count; r++)
            {
                var cells = rows[r];
                int line = r + 1;
                var s = new PastedScenario { Name = Get(cells, nameCol).Trim(), Values = new string[parameterNames.Count] };
                if (s.Name.Length == 0) result.Errors.Add($"Row {line}: no scenario name.");
                else if (!names.Add(s.Name)) result.Errors.Add($"Row {line}: scenario '{s.Name}' appears twice.");
                if (repsCol >= 0)
                {
                    string reps = Get(cells, repsCol).Trim();
                    if (int.TryParse(reps, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 1) s.Replications = n;
                    else result.Errors.Add($"Row {line} ('{s.Name}'): replications '{reps}' is not a whole number ≥ 1.");
                }
                if (layoutCol >= 0)
                {
                    string layout = Get(cells, layoutCol).Trim();
                    s.Layout = layout.Length == 0 || Eq(layout, Study.BaseLayout) ? "" : layouts?.FirstOrDefault(l => Eq(l, layout));
                    if (s.Layout == null)
                        result.Errors.Add($"Row {line} ('{s.Name}'): the scene has no layout '{layout}' (layouts: {string.Join(", ", new[] { Study.BaseLayout }.Concat(layouts ?? Array.Empty<string>()))}).");
                }
                for (int c = cells.Count; c-- > header.Count;)
                    if (cells[c].Trim().Length > 0) { result.Errors.Add($"Row {line} ('{s.Name}'): more cells than the header has columns."); break; }
                for (int c = 0; c < header.Count; c++)
                {
                    int p = paramOfCol[c];
                    if (p < 0 || c >= cells.Count) continue;   // a short row keeps the values it does not give
                    s.Values[p] = cells[c].Trim();
                    string problem = check?.Invoke(p, s.Values[p]);
                    if (problem != null) result.Errors.Add($"Row {line} ('{s.Name}'), {parameterNames[p]}: {problem}.");
                }
                result.Scenarios.Add(s);
            }
            if (result.Scenarios.Count == 0) result.Errors.Add("The table has a header but no scenario.");
            if (result.Errors.Count > MaxListedErrors)
            {
                int more = result.Errors.Count - MaxListedErrors;
                result.Errors.RemoveRange(MaxListedErrors, more);
                result.Errors.Add($"… and {more} more.");
            }
            return result;
        }

        /// <summary>
        /// The scenarios after a paste: the pasted ones, in the paste's order. A scenario already there (same name) keeps
        /// what the paste does not give (its replications, the parameters without a column); a new one takes them from the
        /// base (first) scenario, and 1 replication. Scenarios the paste does not name are removed.
        /// </summary>
        public static PasteMerge Merge(PasteResult paste, IReadOnlyList<ScenarioRow> current, int parameterCount)
        {
            var merge = new PasteMerge();
            var byName = new Dictionary<string, ScenarioRow>(StringComparer.Ordinal);
            foreach (var row in current) if (!byName.ContainsKey(row.Name)) byName[row.Name] = row;
            var baseRow = current.Count > 0 ? current[0] : null;
            var kept = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in paste.Scenarios)
            {
                bool existing = byName.TryGetValue(s.Name, out var old);
                var from = existing ? old : baseRow;
                var row = new ScenarioRow { Name = s.Name, Replications = s.Replications ?? (existing ? Math.Max(1, old.Replications) : 1), Layout = s.Layout ?? from?.Layout ?? "" };
                for (int p = 0; p < parameterCount; p++)
                    row.Values.Add(p < s.Values.Length && s.Values[p] != null ? s.Values[p]
                                 : from != null && p < from.Values.Count ? from.Values[p] ?? "" : "");
                merge.Rows.Add(row);
                if (existing) { merge.Updated++; kept.Add(s.Name); } else merge.Added++;
            }
            merge.Removed = current.Count(r => !kept.Contains(r.Name));
            return merge;
        }

        /// <summary>"Pasted 24 scenarios × 5 parameters: 3 updated, 21 added, 2 removed. Skipped columns: foo."</summary>
        public static string Describe(PasteResult paste, PasteMerge merge)
        {
            string text = $"Pasted {merge.Rows.Count} scenario(s) × {paste.PastedParameters.Count} parameter(s): " +
                          $"{merge.Updated} updated, {merge.Added} added, {merge.Removed} removed.";
            if (paste.IgnoredColumns.Count > 0) text += " Skipped columns (no parameter of that name): " + string.Join(", ", paste.IgnoredColumns) + ".";
            return text;
        }

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static string Get(List<string> cells, int c) => c >= 0 && c < cells.Count ? cells[c] ?? "" : "";

        // ── results ──────────────────────────────────────────────────────────

        /// <summary>
        /// The scenario × metric table of an experiment's runs: per scenario (those of <paramref name="scenarioOrder"/>
        /// first, then any other in the order the runs give), its runs, the failed ones, and per metric the mean and the
        /// confidence interval across the replications that measured it (<see cref="StatSummary"/>).
        /// </summary>
        public static List<ScenarioResult> Summarise(IEnumerable<ResultRun> runs, IReadOnlyList<string> scenarioOrder,
                                                     IReadOnlyList<string> metrics, double confidence = 0.95)
        {
            var groups = new Dictionary<string, List<ResultRun>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (string s in scenarioOrder ?? Array.Empty<string>())
                if (!groups.ContainsKey(s)) { groups[s] = new List<ResultRun>(); order.Add(s); }
            foreach (var run in runs)
            {
                string s = run.Scenario ?? "";
                if (!groups.TryGetValue(s, out var list)) { groups[s] = list = new List<ResultRun>(); order.Add(s); }
                list.Add(run);
            }
            var table = new List<ScenarioResult>();
            foreach (string s in order)
            {
                var list = groups[s];
                if (list.Count == 0) continue;   // a scenario added after the experiment
                var row = new ScenarioResult { Scenario = s, Runs = list.Count, Failed = list.Count(r => r.Error != null), Metrics = new StatSummary[metrics.Count] };
                for (int m = 0; m < metrics.Count; m++)
                {
                    var values = new List<double>();
                    foreach (var r in list)
                        if (r.Error == null && r.Metrics.TryGetValue(metrics[m], out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) values.Add(v);
                    row.Metrics[m] = StatSummary.Of(values, confidence);
                }
                table.Add(row);
            }
            return table;
        }

        /// <summary>The results table as tab-separated text: Scenario, Runs, Failed, then per metric its mean and its
        /// half-width (empty when there is no interval or no value). Numbers are invariant (decimal point).</summary>
        public static string ResultsTsv(IReadOnlyList<ScenarioResult> table, IReadOnlyList<string> metrics)
        {
            var sb = new StringBuilder();
            var header = new List<string> { NameHeader, "Runs", "Failed" };
            foreach (string m in metrics) { header.Add(m + " mean"); header.Add(m + " ±"); }
            sb.Append(string.Join("\t", header.Select(Cell))).Append("\r\n");
            foreach (var row in table)
            {
                var cells = new List<string> { row.Scenario, row.Runs.ToString(CultureInfo.InvariantCulture), row.Failed.ToString(CultureInfo.InvariantCulture) };
                for (int m = 0; m < metrics.Count; m++)
                {
                    var s = m < row.Metrics.Length ? row.Metrics[m] : StatSummary.Of(null);
                    cells.Add(s.N > 0 ? s.Mean.ToString("R", CultureInfo.InvariantCulture) : "");
                    cells.Add(s.N > 0 && s.HasInterval ? s.HalfWidth.ToString("R", CultureInfo.InvariantCulture) : "");
                }
                sb.Append(string.Join("\t", cells.Select(Cell))).Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>"12.3 ± 0.45", "12.3" (one value), "—" (none).</summary>
        public static string Format(StatSummary s)
            => s.N == 0 ? "—" : s.HasInterval ? $"{s.Mean:G5} ± {s.HalfWidth:G3}" : $"{s.Mean:G5}";
    }
}
