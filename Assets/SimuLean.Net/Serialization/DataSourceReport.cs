using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SimuLean.Data;

namespace SimuLean.Serialization
{
    /// <summary>Who reads a data table: an element, team, downtime, reaction or the model's KPIs, and through which setting.</summary>
    public sealed class DataReader
    {
        /// <summary>Element, Team, Downtime, Reaction, List, Connection, Model.</summary>
        public string Kind { get; }
        public string Owner { get; }
        /// <summary>The setting path (<c>setup.matrix</c>, <c>dataTable</c>, <c>kpis</c>…).</summary>
        public string Setting { get; }
        /// <summary>The columns this reader needs (empty: none known — a source's table, an expression).</summary>
        public IReadOnlyList<string> Required { get; }
        /// <summary>Required columns the table's snapshot lacks (empty: all there, or not read yet).</summary>
        public IReadOnlyList<string> Missing { get; internal set; } = Array.Empty<string>();
        public DataReader(string kind, string owner, string setting, IReadOnlyList<string> required = null)
        {
            Kind = kind; Owner = owner; Setting = setting; Required = required ?? Array.Empty<string>();
        }
        public override string ToString() => $"{Owner} ({Setting})";
    }

    /// <summary>One data table of a model as the Data workspace lists it.</summary>
    public sealed class DataSourceInfo
    {
        public string Name { get; internal set; } = "";
        public DataSourceKind Kind { get; internal set; }
        /// <summary>Where its rows come from, as text: the file (and sheet), the SQL, or "in the model".</summary>
        public string Origin { get; internal set; } = "";
        /// <summary>The file of a file source (else empty).</summary>
        public string File { get; internal set; } = "";
        public IReadOnlyList<string> ColumnNames { get; internal set; } = Array.Empty<string>();
        /// <summary>Rows of the snapshot (−1: not read yet).</summary>
        public int Rows { get; internal set; } = -1;
        public IReadOnlyList<DataReader> Readers { get; internal set; } = Array.Empty<DataReader>();
        /// <summary>True when every reader finds the columns it needs (or the table is not read yet).</summary>
        public bool ColumnsOk => Readers.All(r => r.Missing.Count == 0);
    }

    /// <summary>
    /// The model's data tables for the Data workspace, from the extracted config (never from scene lookups): each
    /// table's origin, size and columns, and <b>who reads it</b> — every element, team, downtime and reaction setting whose
    /// value names the table (a table setting such as <c>setup.matrix</c> or <c>dataTable</c>, or an expression
    /// <c>table('T', …)</c> / <c>cell</c> / <c>rows</c> / <c>sum</c>), the lists' calculated fields and pull queries, and the
    /// model's KPIs that read it. Read-only.
    /// </summary>
    public static class DataSourceReport
    {
        /// <summary>The tables of <paramref name="config"/> with their readers, in the config's order.</summary>
        public static List<DataSourceInfo> Describe(SimulationConfig config)
        {
            var list = new List<DataSourceInfo>();
            if (config?.Tables == null) return list;
            var readers = new Dictionary<string, List<DataReader>>(StringComparer.Ordinal);
            foreach (var t in config.Tables) if (!string.IsNullOrEmpty(t?.Name)) readers[t.Name] = new List<DataReader>();
            if (readers.Count == 0) return list;

            void Scan(string kind, string owner, object settings, IConfigValues values)
            {
                if (settings == null) return;
                foreach (var (path, value) in SettingsPaths.Values(settings))
                {
                    bool key = IsTableKey(kind, path);
                    foreach (string table in Named(value, readers.Keys, key))
                        Add(readers[table], new DataReader(kind, owner, path, key ? Required(kind, path, values) : null));
                }
            }
            foreach (var e in config.Elements) Scan("Element", e.Name ?? e.Id, e.Settings, e);
            foreach (var t in config.ResourceTeams) Scan("Team", t.Name ?? t.Id, t, t);
            foreach (var d in config.Downtimes) Scan("Downtime", d.Id, d.Settings, d);
            foreach (var r in config.Reactions) Scan("Reaction", r.Id, r.Settings, r);
            // a list's calculated fields and the list pull queries of the connections
            foreach (var l in config.Lists)
                foreach (var f in l.Fields ?? new List<SimuLean.Collections.ListFieldSpec>())
                    foreach (string table in Named(f?.source, readers.Keys, false))
                        Add(readers[table], new DataReader("List", l.Name ?? l.Id, "fields." + f.name));
            foreach (var c in config.Connections)
                foreach (string table in Named(c?.Query, readers.Keys, false))
                    Add(readers[table], new DataReader("Connection", c.SourceId + " → " + c.TargetId, "query"));
            foreach (string k in config.Kpis ?? new List<string>())
            {
                string name = k.Contains("=") ? k.Substring(0, k.IndexOf('=')).Trim() : k;
                foreach (string table in Named(k, readers.Keys, false)) Add(readers[table], new DataReader("Model", "KPI " + name, "kpis"));
            }

            foreach (var t in config.Tables)
            {
                if (string.IsNullOrEmpty(t?.Name)) continue;
                var info = new DataSourceInfo
                {
                    Name = t.Name, Kind = t.Source, Readers = readers[t.Name],
                    File = t.Source == DataSourceKind.File ? t.File ?? "" : "",
                    Origin = t.Source == DataSourceKind.File ? (t.File ?? "") + (string.IsNullOrEmpty(t.Sheet) ? "" : " › sheet " + t.Sheet)
                           : t.Source == DataSourceKind.Sql ? (t.Sql ?? "").Trim() : "in the model",
                };
                if (t.Columns != null)
                {
                    info.ColumnNames = t.Columns.Keys.ToList();
                    info.Rows = t.Columns.Count == 0 ? 0 : t.Columns.Values.Max(c => c?.Count ?? 0);
                    foreach (var r in readers[t.Name])
                        r.Missing = r.Required.Where(c => !info.ColumnNames.Contains(c, StringComparer.Ordinal)).ToList();   // as the engine reads columns
                }
                list.Add(info);
            }
            return list;
        }

        /// <summary>The first <paramref name="maxRows"/> rows of a table's snapshot (null: not read yet).</summary>
        public static ResultTable Preview(DataTableConfig table, int maxRows = 200)
        {
            if (table?.Columns == null) return null;
            var names = table.Columns.Keys.ToArray();
            var result = new ResultTable(table.Name ?? "table", names);
            int rows = names.Length == 0 ? 0 : table.Columns.Values.Max(c => c?.Count ?? 0);
            for (int r = 0; r < Math.Min(rows, Math.Max(0, maxRows)); r++)
            {
                var row = new object[names.Length];
                for (int c = 0; c < names.Length; c++)
                {
                    var col = table.Columns[names[c]];
                    row[c] = col != null && r < col.Count ? col[r] ?? "" : "";
                }
                result.Add(row);
            }
            return result;
        }

        /// <summary>The whole snapshot as a table (what the run read), for an export.</summary>
        public static ResultTable AsRead(DataTableConfig table) => Preview(table, int.MaxValue);

        private static void Add(List<DataReader> list, DataReader r)
        {
            foreach (var x in list) if (x.Owner == r.Owner && x.Setting == r.Setting) return;
            list.Add(r);
        }

        // The columns a table setting's reader needs, as its build reads them: a setup matrix from / to / time, a downtime
        // timetable its start and end or duration (and the target / code / reason columns it names), a pick table its key,
        // sku and qty, a storage's contents its lane. Other table settings (a source's arrivals, an agenda's templates) have no fixed columns.
        private static IReadOnlyList<string> Required(string kind, string path, IConfigValues values)
        {
            string prefix = path.Substring(0, path.LastIndexOf('.') + 1);
            string Get(string key, string fallback)
            {
                string v = null;
                try { v = values?.Get<string>(prefix + key, null); } catch (ArgumentException) { }
                return string.IsNullOrWhiteSpace(v) ? fallback : v.Trim();
            }
            var cols = new List<string>();
            void Need(string c) { if (!string.IsNullOrEmpty(c) && !cols.Contains(c)) cols.Add(c); }
            if (path.EndsWith("setup.matrix", StringComparison.OrdinalIgnoreCase))
            {
                Need(SimuLean.SetupMatrix.FromColumn); Need(SimuLean.SetupMatrix.ToColumn); Need(SimuLean.SetupMatrix.TimeColumn);
            }
            else if (kind == "Downtime" && path.EndsWith("dataTable", StringComparison.OrdinalIgnoreCase))
            {
                Need(Get("startColumn", "start"));
                string end = Get("endColumn", null);
                Need(end ?? Get("durationColumn", "duration"));
                Need(Get("targetColumn", null)); Need(Get("codeColumn", null)); Need(Get("reasonColumn", null));
            }
            else if (path.EndsWith("pickTable", StringComparison.OrdinalIgnoreCase))
            {
                Need(Get("keyColumn", null)); Need(Get("skuColumn", "sku")); Need(Get("qtyColumn", "qty"));
            }
            else if (path.EndsWith("tasksTable", StringComparison.OrdinalIgnoreCase))
            {
                Need(AssemblyTaskTable.TaskColumn); Need(AssemblyTaskTable.DurationColumn);
            }
            else if (path.EndsWith("contentsFrom", StringComparison.OrdinalIgnoreCase))
            {
                // a storage's stock at time 0: its lane column; the position, type and labels columns only when named on purpose
                Need(Get("contentsLaneColumn", SimuLean.Storage.StorageContents.DefaultLaneColumn));
                string position = Get("contentsPositionColumn", null), type = Get("contentsTypeColumn", null), records = Get("contentsLabelsColumn", null);
                if (position != SimuLean.Storage.StorageContents.DefaultPositionColumn) Need(position);
                if (type != SimuLean.Storage.StorageContents.DefaultTypeColumn) Need(type);
                if (records != SimuLean.Storage.StorageContents.DefaultLabelsColumn) Need(records);
            }
            return cols;
        }

        // the settings that hold a data table's name (a team's matrix is a distance matrix, not a table)
        private static bool IsTableKey(string kind, string path)
        {
            string leaf = path.Substring(path.LastIndexOf('.') + 1);
            return leaf.Equals("dataTable", StringComparison.OrdinalIgnoreCase) || leaf.Equals("pickTable", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("tasksTable", StringComparison.OrdinalIgnoreCase) || leaf.Equals("templateTable", StringComparison.OrdinalIgnoreCase) || leaf.Equals("contentsFrom", StringComparison.OrdinalIgnoreCase)
                || (kind != "Team" && path.EndsWith("setup.matrix", StringComparison.OrdinalIgnoreCase));
        }

        // the tables a setting's value names: the value itself when the setting holds a table (<paramref name="tableKey"/>),
        // an item of a list, or a data function's first argument in an expression
        private static IEnumerable<string> Named(object value, ICollection<string> tables, bool tableKey)
        {
            if (value is string s)
            {
                string v = s.Trim();
                if (tableKey && tables.Contains(v)) { yield return v; yield break; }
                if (v.IndexOf('(') >= 0)
                    foreach (Match m in DataCall.Matches(v))
                        if (tables.Contains(m.Groups[2].Value)) yield return m.Groups[2].Value;
            }
            else if (value is IEnumerable items && !(value is string))
                foreach (var item in items)
                    foreach (string t in Named(item, tables, tableKey)) yield return t;
        }

        private static readonly Regex DataCall = new Regex(@"\b(table|cell|rows|sum)\s*\(\s*['""]([^'""]+)['""]", RegexOptions.Compiled);
    }
}
