using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Data tab: the project database as the hub of the model's data — its path (project
    /// settings), its tables (preview, use one in the scene as a data table), CSV / Excel import into a table, an SQL
    /// console, and the scene's data tables (load / refresh, select).
    /// </summary>
    public partial class SimuLeanWindow
    {
        private string dataImportFile = "", dataImportSheet = "", dataImportTable = "";
        private bool dataImportReplace = true;
        private string dataSql = "SELECT name FROM sqlite_master WHERE type = 'table'";
        private string dataMessage;
        private MessageType dataMessageType;
        private Dictionary<string, List<string>> dataPreview;
        private string dataPreviewTitle;
        private Vector2 dataPreviewScroll;
        private List<string> dataTables;

        private static string ProjectDatabasePath => ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot);

        private void DrawData()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.BeginVertical(GUILayout.Width(BodyWidth - 18));   // what is too wide is squeezed, not the rest pushed out

            var sceneTables = InScenes<UnityDataTable>().ToList();
            if (dataTables == null) dataTables = ListDatabaseTables();
            var exported = ExportedResults(dataTables);
            var own = dataTables.Where(t => !IsKeptResults(t) && !exported.Contains(t)).ToList();
            var kept = dataTables.Where(IsKeptResults).ToList();   // an import, below, forgets the list it was read from
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Data for the model: the tables it reads in a run, and the database they can come from.", EditorStyles.wordWrappedMiniLabel);
            DrawFoldAll();
            EditorGUILayout.EndHorizontal();

            if (Fold("Data.Scene", "Tables the model uses", GroupColor("Data"), sceneTables.Count.ToString()))
            {
                EditorGUILayout.LabelField("Arrivals, times, routes or orders that elements of this scene read.", EditorStyles.wordWrappedMiniLabel);
                if (sceneTables.Count == 0) EditorGUILayout.LabelField("None: add one from the Library (Data) or with Use in scene.", EditorStyles.miniLabel);
                foreach (var t in sceneTables)
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label(new GUIContent($"{t.TableName}  ·  {t.source}  ·  {RowCount(t)} rows", t.TableName), GUILayout.MinWidth(40));
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(52))) Select(t);
                    using (new EditorGUI.DisabledScope(t.source == DataSourceKind.Inline))
                        if (GUILayout.Button("Load", EditorStyles.miniButton, GUILayout.Width(44))) LoadSceneTable(t);
                    EditorGUILayout.EndHorizontal();
                }
                if (sceneTables.Any(t => t.source != DataSourceKind.Inline) && GUILayout.Button("Load all"))
                    foreach (var t in sceneTables.Where(x => x.source != DataSourceKind.Inline)) LoadSceneTable(t);
            }

            if (Fold("Data.Import", "Bring in a file", GroupColor("Data"), open: false))
            {
                EditorGUILayout.LabelField("Copies a CSV or Excel file to a table of the database, for any model of the project.", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.BeginHorizontal();
                dataImportFile = EditorGUILayout.TextField(new GUIContent("File", "CSV, .data or Excel."), dataImportFile);
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    string picked = EditorUtility.OpenFilePanelWithFilters("Import a table", ResultsOutput.ProjectRoot, new[] { "Tables", "csv,data,xlsx,xls", "All", "*" });
                    if (!string.IsNullOrEmpty(picked))
                    {
                        dataImportFile = Relative(picked);
                        if (string.IsNullOrEmpty(dataImportTable)) dataImportTable = TableNameOf(picked);
                        GUI.FocusControl(null);
                    }
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
                dataImportSheet = EditorGUILayout.TextField(new GUIContent("Sheet", "Excel: the sheet (empty = the first)."), dataImportSheet);
                dataImportTable = EditorGUILayout.TextField(new GUIContent("Table", "The table's name in the database (letters, digits, '_')."), dataImportTable);
                dataImportReplace = EditorGUILayout.Toggle(new GUIContent("Replace", "Replace the table if it exists; off = append the rows."), dataImportReplace);
                if (GUILayout.Button("Import")) Import();
            }

            if (Fold("Data.Tables", "Tables in the database", GroupColor("Data"), own.Count.ToString()))
            {
                EditorGUILayout.LabelField("Use in scene lets the open model read one.", EditorStyles.wordWrappedMiniLabel);
                if (own.Count == 0) EditorGUILayout.LabelField("No table.", EditorStyles.miniLabel);
                foreach (string table in own) DrawDatabaseTable(table);
                if (exported.Count > 0 && Fold("Data.Exported", "Results exported to the database", GroupColor("Experiments"), exported.Count.ToString(), open: false, level: 1))
                {
                    EditorGUILayout.LabelField("What Export writes in SQLite: the runs and their figures, to ask in SQL or to read from another program.", EditorStyles.wordWrappedMiniLabel);
                    foreach (string table in exported) DrawDatabaseTable(table);
                }
                if (kept.Count > 0 && Fold("Data.Kept", "Where the saved results are kept", GroupColor("Experiments"), kept.Count.ToString(), open: false, level: 1))
                {
                    EditorGUILayout.LabelField("SimuLean's own tables, for what Save and Store results keep. The Results tab opens them (Stored); do not change them here.", EditorStyles.wordWrappedMiniLabel);
                    foreach (string table in kept) DrawDatabaseTable(table);
                }
                EditorGUILayout.Space(4);
                if (GUILayout.Button("Refresh", EditorStyles.miniButton, GUILayout.Width(70))) dataTables = null;
            }

            if (Fold("Data.Sql", "Ask in SQL", GroupColor("Data"), open: false))
            {
                EditorGUILayout.LabelField("For who knows SQL: any question to the database.", EditorStyles.wordWrappedMiniLabel);
                dataSql = EditorGUILayout.TextArea(dataSql, GUILayout.MinHeight(40), GUILayout.MinWidth(60));
                if (GUILayout.Button("Run")) RunPreview(dataSql, "Query");
            }

            if (Fold("Data.Database", "The database file", GroupColor("Data"), open: false))
            {
                EditorGUILayout.LabelField("One for the whole project.", EditorStyles.wordWrappedMiniLabel);
                {
                    var s = SimuLeanProjectSettings.Load();
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.BeginHorizontal();
                    s.databasePath = EditorGUILayout.TextField(new GUIContent("Database", "The project's SQLite database: relative to the project, or absolute. Data tables, timetables, pick lists and SQLite exports use it."), s.databasePath);
                    if (GUILayout.Button("…", GUILayout.Width(24)))
                    {
                        string picked = EditorUtility.SaveFilePanel("Project database", Path.GetDirectoryName(ProjectDatabasePath), Path.GetFileName(ProjectDatabasePath), "db");
                        if (!string.IsNullOrEmpty(picked)) { s.databasePath = Relative(picked); s.Save(); dataTables = null; GUI.FocusControl(null); }
                        GUIUtility.ExitGUI();   // the file dialog has ended this event's layout
                    }
                    EditorGUILayout.EndHorizontal();
                    if (EditorGUI.EndChangeCheck()) { s.Save(); dataTables = null; }
                    bool exists = File.Exists(ProjectDatabasePath);
                    EditorGUILayout.LabelField(" ", exists ? ProjectDatabasePath : "Not created yet: an import creates it.", EditorStyles.miniLabel);
                }
            }

            if (!string.IsNullOrEmpty(dataMessage)) EditorGUILayout.HelpBox(dataMessage, dataMessageType);
            DrawDataPreviewTable();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        /// <summary>A table of the store of results, not one of the user's data.</summary>
        internal static bool IsKeptResults(string table) => table.StartsWith("rs_", System.StringComparison.Ordinal);

        // the tables of an export (ResultSet), when there is one: a table of the user's may be called "tasks" too
        private static readonly string[] ExportTables = { "metadata", "scenarios", "runs", "metrics", "metric_summary", "results", "summary", "series", "planners", "warnings", "timeline",
            "jobs", "tasks", "task_summary", "segments", "footfall", "candidates", "history",
            SimuLean.Optimization.AlgorithmComparison.SummaryTable, SimuLean.Optimization.AlgorithmComparison.HistoryTable };
        internal static List<string> ExportedResults(IReadOnlyCollection<string> tables)
            => new[] { "metadata", "runs", "results" }.All(tables.Contains) ? ExportTables.Where(tables.Contains).ToList() : new List<string>();

        private void DrawDatabaseTable(string table)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(table, GUILayout.MinWidth(40));
            if (GUILayout.Button("Preview", EditorStyles.miniButton, GUILayout.Width(60))) RunPreview($"SELECT * FROM \"{table}\" LIMIT 200", table);
            if (!IsKeptResults(table) && GUILayout.Button(new GUIContent("Use in scene", "Adds a Data Table to the scene that reads this table (SQL) at every run start."), EditorStyles.miniButton, GUILayout.Width(86)))
                AddSceneTable(table, DataSourceKind.Sql, $"SELECT * FROM \"{table}\"", null);
            EditorGUILayout.EndHorizontal();
        }

        private List<string> ListDatabaseTables()
        {
            if (!File.Exists(ProjectDatabasePath)) return new List<string>();
            try { return ProjectDatabaseRegistry.GetOrOpen(ProjectDatabasePath).ListTables(); }
            catch (System.Exception e) { Message("The project database could not be read: " + e.Message, MessageType.Error); return new List<string>(); }
        }

        private void Import()
        {
            try
            {
                string file = File.Exists(dataImportFile) ? dataImportFile : Path.Combine(ResultsOutput.ProjectRoot, dataImportFile);
                var columns = TableFiles.Read(file, string.IsNullOrEmpty(dataImportSheet) ? null : dataImportSheet);
                Directory.CreateDirectory(Path.GetDirectoryName(ProjectDatabasePath));
                int n = ProjectDatabaseRegistry.GetOrOpen(ProjectDatabasePath).ImportTable(dataImportTable, columns, dataImportReplace);
                dataTables = null;
                RunPreview($"SELECT * FROM \"{dataImportTable}\" LIMIT 200", dataImportTable);
                Message($"Imported {n} rows into '{dataImportTable}'.", MessageType.Info);   // the preview forgets the message before it
            }
            catch (System.Exception e) { Message("Import failed: " + e.Message, MessageType.Error); }
        }

        private void RunPreview(string sql, string title)
        {
            try
            {
                dataPreview = ProjectDatabaseRegistry.GetOrOpen(ProjectDatabasePath).QueryTable(sql);
                dataPreviewTitle = title;
                dataMessage = null;
            }
            catch (System.Exception e) { dataPreview = null; Message(e.Message, MessageType.Error); }
        }

        private void LoadSceneTable(UnityDataTable t)
        {
            try
            {
                Undo.RecordObject(t, "Load data table");
                t.Load(ProjectDatabasePath);
                EditorUtility.SetDirty(t);
                Message($"'{t.TableName}': {RowCount(t)} rows loaded.", MessageType.Info);
            }
            catch (System.Exception e) { Message(e.Message, MessageType.Error); }
        }

        /// <summary>Adds a Data Table to the open scene (in its hierarchy group), reading <paramref name="sql"/> or a file.</summary>
        private static void AddSceneTable(string name, DataSourceKind source, string sql, string file)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Add data table");
            var t = Undo.AddComponent<UnityDataTable>(go);
            t.tableName = name;
            t.source = source;
            if (sql != null) t.sql = sql;
            if (file != null) t.fileName = file;
            if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
            Select(t);
        }

        private void DrawDataPreviewTable()
        {
            if (dataPreview == null) return;
            var cols = dataPreview.Keys.ToList();
            int n = cols.Count > 0 ? dataPreview[cols[0]].Count : 0;
            GroupHeader(dataPreviewTitle ?? "Preview", "Data", $"{n} rows · {cols.Count} columns");
            dataPreviewScroll = EditorGUILayout.BeginScrollView(dataPreviewScroll, GUILayout.MinHeight(120), GUILayout.MaxHeight(320));
            EditorGUILayout.BeginHorizontal();
            foreach (var c in cols) GUILayout.Label(c, EditorStyles.boldLabel, GUILayout.Width(100));
            EditorGUILayout.EndHorizontal();
            for (int r = 0; r < n; r++)
            {
                EditorGUILayout.BeginHorizontal();
                foreach (var c in cols) GUILayout.Label(dataPreview[c][r], GUILayout.Width(100));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        private void Message(string text, MessageType type) { dataMessage = text; dataMessageType = type; }

        private static int RowCount(UnityDataTable t)
        {
            var rows = t.Rows;
            return rows.Count == 0 ? 0 : rows.Values.First().Count;
        }

        private static string Relative(string path)
        {
            string full = Path.GetFullPath(path), root = Path.GetFullPath(ResultsOutput.ProjectRoot) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, System.StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length).Replace('\\', '/') : full;
        }

        internal static string TableNameOf(string file)
        {
            var chars = Path.GetFileNameWithoutExtension(file).Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray();
            string name = new string(chars);
            return name.Length > 0 && char.IsDigit(name[0]) ? "t_" + name : name;
        }
    }
}
