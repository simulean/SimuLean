using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    // Loading or replacing a data table from a CSV / Excel file (the Data workspace's side box): only the tables the
    // model's author exposes (a lever data:<table> load=true). The file is read on the main thread (TableFiles: numbers
    // and dates in the invariant culture), checked on a worker (every reader finds its columns, the model builds with
    // it), then staged: the next reset and every comparison use it, never the run going on. Stored rows only: nothing is
    // read from the file again at run time, so a player needs no database and no file path at run.
    public partial class SimHud
    {
        private sealed class TableCandidate
        {
            public string Table, File, Sheet;
            public Dictionary<string, List<string>> Columns;
            public Task<List<string>> Check;
            public List<string> Problems;   // null until the check ends
        }

        private TableCandidate loadCandidate;
        private string loadPath = "", loadSheet = "";

        /// <summary>The problems the last checked file has (empty: it can be used; null while it is checked or when there
        /// is none).</summary>
        public IReadOnlyList<string> TableCheckProblems => loadCandidate?.Problems;

        // a data set's and a loaded table's marks on a source card
        private void AddTableMarks(VisualElement head, string table)
        {
            var s = EnsureExperiment();
            if (s == null) return;
            string of = s.DataSetOf(table);
            if (of != null)
            {
                var mark = Text("data set of " + of, "sl-kind");
                mark.tooltip = $"Scenario data: a scenario or a parameter puts these rows in place of {of}'s.";
                head.Add(mark);
            }
            if (s.Draft.Tables.ContainsKey(table)) head.Add(Text("loaded", "sl-kind"));
        }

        private VisualElement LoadBox()
        {
            var box = Box("data-load");
            box.AddToClassList("sl-sect");
            box.Add(Header("Load / replace data", ""));
            var s = EnsureExperiment();
            var loadable = s?.LoadableTables.ToList() ?? new List<string>();
            if (loadable.Count == 0)
            {
                box.AddToClassList("sl-locked");
                box.Add(Text("This model exposes no table to load. Its author makes a table loadable with a parameter " +
                             "data:<table> load=true.", "sl-dim"));
                return box;
            }
            if (!loadable.Contains(dataSelected))
            {
                box.Add(Text("Tables you can replace with your own file:", "sl-dim"));
                var list = new VisualElement();
                list.AddToClassList("sl-wrap");
                foreach (string t in loadable)
                {
                    string table = t;
                    list.Add(ButtonLabel(table, () => { dataSelected = table; showingResults = false; BindData(); }, "sl-btn"));
                }
                box.Add(list);
                return box;
            }

            bool locked = ExperimentLocked;
            string selected = dataSelected;
            if (s.Draft.Tables.TryGetValue(selected, out var loaded))
            {
                box.Add(Text(loaded.Origin, "sl-strong"));
                bool started = simClock != null && (simClock.SimStarted || simClock.SimOn);
                box.Add(Text(started ? "Used from the next reset (Restart); the run going on keeps its data." : "Used when the model runs, and by every comparison.", "sl-dim"));
                var back = ButtonLabel("Back to bundled", () => BackToBundled(selected), "sl-ghost", "The model's own rows again (from the next reset)");
                back.EnableInClassList("sl-locked", locked);
                box.Add(back);
            }
            box.Add(Text($"Replace {selected} with a CSV or Excel file: its columns are checked against what the model reads.", "sl-dim"));

            var pathRow = new VisualElement();
            pathRow.AddToClassList("sl-menu__row");
            var path = new TextField { name = "load-path", value = loadPath };
            path.AddToClassList("sl-field");
            path.style.flexGrow = 1;
            path.textEdition.placeholder = "File path (.csv, .xlsx)";
            path.RegisterValueChangedCallback(e => loadPath = e.newValue ?? "");
            pathRow.Add(path);
            if (HudFilePicker.Current != null)
                pathRow.Add(ButtonLabel("Browse…", () =>
                {
                    if (ExperimentLocked) return;
                    string picked = HudFilePicker.Current.PickTableFile("Load " + selected, PickFolder());
                    if (picked == null) return;
                    loadPath = picked;
                    ReadTableFile(selected, loadPath, loadSheet);
                }, "sl-btn"));
            box.Add(pathRow);
            var sheetRow = new VisualElement();
            sheetRow.AddToClassList("sl-menu__row");
            sheetRow.Add(Text("Excel sheet", "sl-dim"));
            var sheet = new TextField { name = "load-sheet", value = loadSheet };
            sheet.AddToClassList("sl-field");
            sheet.textEdition.placeholder = "the first";
            sheet.RegisterValueChangedCallback(e => loadSheet = e.newValue ?? "");
            sheetRow.Add(sheet);
            var read = ButtonLabel("Read and check", () => ReadTableFile(selected, loadPath, loadSheet), "sl-btn");
            read.EnableInClassList("sl-locked", locked);
            sheetRow.Add(read);
            box.Add(sheetRow);

            var c = loadCandidate != null && loadCandidate.Table == selected ? loadCandidate : null;
            if (c != null)
            {
                int rows = c.Columns?.Values.Select(v => v?.Count ?? 0).DefaultIfEmpty(0).Max() ?? 0;
                box.Add(Text($"{Path.GetFileName(c.File)}{(c.Sheet.Length > 0 ? " · " + c.Sheet : "")}: {rows} rows × {c.Columns?.Count ?? 0} columns", "sl-dim"));
                if (c.Problems == null) box.Add(Text("Checking…", "sl-dim"));
                else if (c.Problems.Count > 0) foreach (string p in c.Problems) box.Add(Text("⚠ " + p, "sl-src__warn"));
                else
                {
                    box.Add(Text("✓ Every reader finds its columns; the model builds with it.", "sl-src__ok"));
                    var use = ButtonLabel("Use this table", UseCheckedTable, "sl-btn", "From the next reset and in every comparison; never the run going on");
                    use.AddToClassList("sl-primary");
                    use.name = "load-use";
                    use.EnableInClassList("sl-locked", locked);
                    box.Add(use);
                }
            }
            if (locked) box.Add(Text(ComparisonRunning ? "Locked while the comparison runs." : "Locked while the headless run goes on.", "sl-dim"));
            return box;
        }

        private string PickFolder()
        {
            try
            {
                string dir = loadPath.Length > 0 ? Path.GetDirectoryName(Resolve(loadPath)) : null;
                return dir != null && Directory.Exists(dir) ? dir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            catch (ArgumentException) { return null; }
        }

        /// <summary>Reads <paramref name="path"/> (a CSV or Excel file; <paramref name="sheet"/> empty = the first) as the new
        /// rows of <paramref name="table"/> and starts its check on a worker; the Data workspace shows the file and the result.</summary>
        public void ReadTableFile(string table, string path, string sheet = "")
        {
            var s = EnsureExperiment();
            if (s == null || ExperimentLocked) return;
            dataSelected = table;
            showingResults = false;
            loadPath = path ?? "";
            loadSheet = sheet ?? "";
            var c = new TableCandidate { Table = table, File = Resolve(loadPath), Sheet = loadSheet.Trim() };
            loadCandidate = c;
            try
            {
                if (!s.CanLoad(table)) throw new ArgumentException($"'{table}' is not a table this model lets you load.");
                if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Give the file's path.");
                if (!File.Exists(c.File)) throw new FileNotFoundException("No such file: " + c.File);
                c.Columns = TableFiles.Read(c.File, c.Sheet.Length > 0 ? c.Sheet : null);
                var with = s.Draft.Clone();   // the selection as it is now: the worker never reads the draft being edited
                var columns = c.Columns;
                c.Check = Task.Run(() => s.CheckTable(table, columns, with));
            }
            catch (Exception e)
            {
                c.Problems = new List<string> { "The file could not be read: " + e.Message };
            }
            if (workspace == HudWorkspace.Data) BindData();
        }

        // each frame: the check's result when it ends
        private void UpdateTableCheck()
        {
            var c = loadCandidate;
            if (c?.Check == null || c.Problems != null || !c.Check.IsCompleted) return;
            c.Problems = c.Check.Status == TaskStatus.RanToCompletion ? c.Check.Result
                       : new List<string> { "The check failed: " + (c.Check.Exception?.GetBaseException().Message ?? "cancelled") };
            if (workspace == HudWorkspace.Data) BindData();
        }

        /// <summary>Blocks until the file's check ends (tests; the interface polls each frame).</summary>
        public bool WaitTableCheck(int milliseconds)
        {
            var task = loadCandidate?.Check;
            if (task != null)
                try { if (!task.Wait(milliseconds)) return false; }
                catch (AggregateException) { }
            UpdateTableCheck();
            return true;
        }

        /// <summary>Uses the checked file as the table's rows: staged in the selection and given to the clock, so the next
        /// reset (and every comparison) builds with it; the run going on keeps its data.</summary>
        public void UseCheckedTable()
        {
            var s = EnsureExperiment();
            var c = loadCandidate;
            if (s == null || c?.Problems == null || c.Problems.Count > 0 || ExperimentLocked || simClock == null) return;
            string origin = "Loaded from " + Path.GetFileName(c.File) + (c.Sheet.Length > 0 ? " (" + c.Sheet + ")" : "");
            s.LoadTable(c.Table, new LoadedTable { Columns = c.Columns, Origin = origin });
            simClock.Selection = s.ApplyTables();
            loadCandidate = null;
            AfterTableChange();
        }

        /// <summary>The model's own rows of <paramref name="table"/> again, from the next reset.</summary>
        public void BackToBundled(string table)
        {
            var s = EnsureExperiment();
            if (s == null || ExperimentLocked || simClock == null || !s.Draft.Tables.ContainsKey(table)) return;
            s.UnloadTable(table);
            simClock.Selection = s.ApplyTables();
            AfterTableChange();
        }

        private void AfterTableChange()
        {
            if (workspace == HudWorkspace.Data) { LoadData(); BindData(); }
            else if (workspace == HudWorkspace.Experiment) BindExperiment();
        }

        // the file's rows before they are used, in the same grid as a table of the model
        private void BindCandidatePreview()
        {
            var c = loadCandidate;
            var head = new VisualElement();
            head.AddToClassList("sl-src__head");
            head.Add(Text(c.Table, "sl-drawer__title"));
            head.Add(Text("from " + Path.GetFileName(c.File), "sl-kind"));
            dataPreview.Add(head);
            if (c.Columns.Count == 0) { dataPreview.Add(Text("The file has no columns.", "sl-empty")); return; }
            dataPreview.Add(Text("The file's rows, not used yet: check them, then Use this table.", "sl-dim"));
            var preview = DataSourceReport.AsRead(new DataTableConfig { Name = c.Table, Source = DataSourceKind.Inline, Columns = c.Columns });
            if (preview != null) AddGrid(preview);
        }
    }
}
