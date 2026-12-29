using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    /// <summary>The HUD's workspaces (tabs of the top bar).</summary>
    public enum HudWorkspace { Run, Data, Experiment, Results }

    // The Data workspace: what the model reads (its data tables, their origin, size and readers, a preview) and what the
    // run produced (exports). Read side only: loading or replacing a table waits for the client player.
    public partial class SimHud
    {
        private HudWorkspace workspace = HudWorkspace.Run;
        private VisualElement dataLayer, dataSources, dataPreview, dataSide;
        private Label runTab, dataTab, dataNote, exportNote;
        private SimulationConfig dataConfig;
        private List<DataSourceInfo> dataInfo = new List<DataSourceInfo>();
        private string dataSelected, dataFilter = "", dataReadAt = "";
        // the preview shows a data table, or one of the run's result tables
        private bool showingResults;
        private string resultScope = "Element";
        private static readonly string[] ResultScopes = { "Element", "Resource", "Team", "List", "Downtime", "Series" };

        /// <summary>The workspace shown.</summary>
        public HudWorkspace Workspace => workspace;

        /// <summary>Shows a workspace: Run (the live panels), Data (the model's tables and the exports), Experiment (its
        /// scenarios and levers) or Results (the comparison). Experiment and Results only for a model with records.</summary>
        public void ShowWorkspace(HudWorkspace w)
        {
            RefreshExperimentTabs();
            if ((w == HudWorkspace.Experiment && !HasExperiment) || (w == HudWorkspace.Results && !ResultsAvailable)) w = HudWorkspace.Run;
            workspace = w;
            if (runTab != null)
            {
                runTab.EnableInClassList("sl-tab--on", w == HudWorkspace.Run);
                dataTab.EnableInClassList("sl-tab--on", w == HudWorkspace.Data);
                experimentTab?.EnableInClassList("sl-tab--on", w == HudWorkspace.Experiment);
                resultsTab?.EnableInClassList("sl-tab--on", w == HudWorkspace.Results);
            }
            if (w != HudWorkspace.Run) ClosePopover();
            if (w == HudWorkspace.Data) { LoadData(); BindData(); }
            if (w == HudWorkspace.Experiment) { confirmRestart = false; BindExperiment(); }
            if (w == HudWorkspace.Results) BindResults();
            Show(dataLayer, w == HudWorkspace.Data);
            Show(experimentLayer, w == HudWorkspace.Experiment);
            Show(resultsLayer, w == HudWorkspace.Results);
            ApplyProfile();
        }

        private void BuildDataWorkspace()
        {
            dataLayer = new VisualElement { name = "data" };
            dataLayer.AddToClassList("sl-layer");
            dataLayer.AddToClassList("sl-dimlayer");
            var grid = new VisualElement { pickingMode = PickingMode.Ignore };
            grid.AddToClassList("sl-dataws");
            dataSources = Box("data-sources"); dataSources.AddToClassList("sl-dataws__sources");
            dataPreview = Box("data-preview"); dataPreview.AddToClassList("sl-dataws__preview");
            dataSide = new VisualElement { pickingMode = PickingMode.Ignore }; dataSide.AddToClassList("sl-dataws__side");
            grid.Add(dataSources); grid.Add(dataPreview); grid.Add(dataSide);
            dataLayer.Add(grid);
            root.Insert(root.IndexOf(topBar), dataLayer);   // under the top bar, over the run panels
            dataLayer.style.display = DisplayStyle.None;
        }

        // the tables as the run read them: the run's config (its snapshot), else the scene extracted now
        private void LoadData()
        {
            try
            {
                bool fromRun = simClock != null && simClock.Model != null;
                dataConfig = fromRun ? simClock.Model.Config : simClock != null ? simClock.ExtractWithSelection() : HeadlessSceneRun.Extract();
                dataInfo = DataSourceReport.Describe(dataConfig);
                // when the snapshot was taken: at the run's start (the snapshot rule: never during the run), or just now
                dataReadAt = fromRun ? "read at the start of this run (seed " + simClock.Model.Clock.Context.Seed + ")" : "read from the scene just now";
            }
            catch (Exception e)
            {
                dataConfig = null;
                dataInfo = new List<DataSourceInfo>();
                Debug.LogWarning("[SimuLean HUD] The model's data could not be read: " + e.Message);
            }
            if (dataSelected == null || !dataInfo.Any(t => t.Name == dataSelected)) dataSelected = dataInfo.Count > 0 ? dataInfo[0].Name : null;
        }

        private void BindData()
        {
            BindSources();
            BindPreview();
            BindExports();
        }

        private static string KindText(DataSourceKind k) => k == DataSourceKind.File ? "File" : k == DataSourceKind.Sql ? "Database query" : "Inline";

        private void BindSources()
        {
            dataSources.Clear();
            dataSources.Add(Header("Sources", dataInfo.Count == 1 ? "1 table the model reads" : $"{dataInfo.Count} tables the model reads"));
            var search = new TextField { value = dataFilter };
            search.AddToClassList("sl-field");
            search.AddToClassList("sl-search");
            search.textEdition.placeholder = "Filter tables and readers";
            search.RegisterValueChangedCallback(e => { dataFilter = e.newValue ?? ""; BindSourceList(); });
            dataSources.Add(search);
            var list = new ScrollView(ScrollViewMode.Vertical) { name = "source-list" };
            list.style.flexGrow = 1;
            dataSources.Add(list);
            BindSourceList();
        }

        private void BindSourceList()
        {
            var list = dataSources.Q<ScrollView>("source-list");
            if (list == null) return;
            list.Clear();
            if (dataInfo.Count == 0) { list.Add(Text("This model reads no data tables.", "sl-empty")); return; }
            string f = dataFilter.Trim();
            foreach (var t in dataInfo)
            {
                if (f.Length > 0 && t.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0
                    && !t.Readers.Any(r => r.Owner.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                string name = t.Name;
                var card = new VisualElement();
                card.AddToClassList("sl-src");
                card.EnableInClassList("sl-src--sel", name == dataSelected && !showingResults);
                card.RegisterCallback<ClickEvent>(_ => { dataSelected = name; showingResults = false; BindSourceList(); BindPreview(); BindExports(); });
                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("sl-src__head");
                head.Add(Text(t.Name, "sl-strong"));
                head.Add(Text(KindText(t.Kind), "sl-kind"));
                AddTableMarks(head, t.Name);
                var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
                spacer.style.flexGrow = 1;
                head.Add(spacer);
                head.Add(Text(t.Rows >= 0 ? $"{t.Rows} × {t.ColumnNames.Count}" : "not read", "sl-dim"));
                card.Add(head);
                card.Add(Text(t.Origin, "sl-src__origin"));
                card.Add(Text(t.Readers.Count == 0 ? "No reader found" : "Read by " + string.Join(", ", t.Readers.Select(r => r.ToString())), "sl-src__readers"));
                foreach (var r in t.Readers.Where(r => r.Missing.Count > 0))
                    card.Add(Text($"⚠ {r.Owner} needs {string.Join(", ", r.Missing)}: not in the table", "sl-src__warn"));
                list.Add(card);
            }
        }

        private void BindPreview()
        {
            dataPreview.Clear();
            if (showingResults) { BindResultTable(); return; }
            if (loadCandidate != null && loadCandidate.Table == dataSelected && loadCandidate.Columns != null) { BindCandidatePreview(); return; }
            var info = dataInfo.FirstOrDefault(t => t.Name == dataSelected);
            var table = dataConfig?.Tables?.FirstOrDefault(t => t.Name == dataSelected);
            if (info == null || table == null) { dataPreview.Add(Text("Select a table.", "sl-empty")); return; }
            var head = new VisualElement();
            head.AddToClassList("sl-src__head");
            head.Add(Text(info.Name, "sl-drawer__title"));
            head.Add(Text(KindText(info.Kind), "sl-kind"));
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            head.Add(spacer);
            if (info.File.Length > 0) head.Add(ButtonLabel("Open origin", () => OpenFolder(Resolve(info.File)), "sl-ghost", "Show the file's folder"));
            head.Add(ButtonLabel("Export as read", () => ExportTable(table), "sl-ghost", "The table as this run read it, as CSV in the results folder"));
            dataPreview.Add(head);
            var preview = DataSourceReport.AsRead(table);
            if (preview == null) { dataPreview.Add(Text("Not read yet: it is read when a run starts.", "sl-empty")); return; }
            string fileDate = "";
            if (info.File.Length > 0)
            {
                string path = Resolve(info.File);
                if (File.Exists(path)) fileDate = " · file saved " + File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            }
            dataNote = Text($"{preview.Rows.Count} rows × {preview.Columns.Count} columns · read-only · {dataReadAt}{fileDate}", "sl-dim");
            dataPreview.Add(dataNote);
            foreach (var r in info.Readers.Where(r => r.Required.Count > 0))
                dataPreview.Add(Text(r.Missing.Count == 0
                    ? $"✓ {r.Owner} ({r.Setting}) finds the columns it needs: {string.Join(", ", r.Required)}"
                    : $"⚠ {r.Owner} ({r.Setting}) needs {string.Join(", ", r.Missing)}: not in the table", r.Missing.Count == 0 ? "sl-src__ok" : "sl-src__warn"));
            AddGrid(preview);
        }

        // one of the run's result tables (RunResults.ToTable of a scope, or the series), in the same grid, with its export
        private void BindResultTable()
        {
            var live = simClock != null && simClock.Model != null ? simClock.CaptureLive() : null;
            var head = new VisualElement();
            head.AddToClassList("sl-src__head");
            head.Add(Text("Results · " + ScopeLabel(resultScope), "sl-drawer__title"));
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            head.Add(spacer);
            ResultTable table = null;
            if (live != null)
                table = resultScope == "Series" ? live.ToSeriesTable()
                      : live.ToTable((ResultScope)Enum.Parse(typeof(ResultScope), resultScope));
            if (table != null) head.Add(ButtonLabel("Export this table", () => ExportResultTable(table), "sl-ghost", "As CSV in the results folder"));
            dataPreview.Add(head);
            if (live == null) { dataPreview.Add(Text("Run the model to see its results.", "sl-empty")); return; }
            if (table.Rows.Count == 0)
            {
                dataPreview.Add(Text(resultScope == "Series" ? "No series recorded: set the clock's Series Interval (Run settings also uses it)." :
                                     "Nothing of this kind in the model.", "sl-empty"));
                return;
            }
            dataPreview.Add(Text($"{table.Rows.Count} rows × {table.Columns.Count} columns · the run now (t = " +
                                 Results.Live.KpiDisplay.FormatNumber(live.Info.EndTime, "N0") + ")", "sl-dim"));
            AddGrid(table);
        }

        private static string ScopeLabel(string scope) => scope == "Series" ? "Series" : scope + "s";

        private void ExportResultTable(ResultTable table)
        {
            try
            {
                string folder = ResultsFolder();
                string path = Path.Combine(folder, ResultExport.FileName(gameObject.scene.name + "_" + table.Name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")) + ".csv");
                File.WriteAllText(path, table.ToCsv());
                if (exportNote != null) exportNote.text = "Written: " + Path.GetFileName(path);
            }
            catch (Exception e) { if (exportNote != null) exportNote.text = "Export failed: " + e.Message; }
        }

        // a virtualised grid: only the rows on screen are built
        private void AddGrid(ResultTable preview)
        {
            var header = new VisualElement { pickingMode = PickingMode.Ignore };
            header.AddToClassList("sl-grid__header");
            header.Add(Text("", "sl-grid__rn"));
            foreach (string c in preview.Columns) header.Add(Text(c, "sl-grid__cell", "sl-strong"));
            dataPreview.Add(header);
            var rows = Enumerable.Range(0, preview.Rows.Count).ToList();
            var view = new ListView(rows, 26, () =>
            {
                var row = new VisualElement();
                row.AddToClassList("sl-grid__row");
                row.Add(Text("", "sl-grid__rn"));
                for (int c = 0; c < preview.Columns.Count; c++) row.Add(Text("", "sl-grid__cell"));
                return row;
            }, (e, i) =>
            {
                var cells = e.Query<Label>().ToList();
                cells[0].text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var r = preview.Rows[i];
                // numbers as the rest of the HUD writes them (invariant, decimals by magnitude); text as it is
                for (int c = 0; c < r.Length && c + 1 < cells.Count; c++)
                    cells[c + 1].text = r[c] is double d ? Results.Live.KpiDisplay.FormatNumber(d, "") : r[c]?.ToString() ?? "";
            });
            view.selectionType = SelectionType.None;
            view.AddToClassList("sl-grid");
            view.style.flexGrow = 1;
            dataPreview.Add(view);
        }

        private void BindExports()
        {
            dataSide.Clear();
            var box = Box("data-export");
            box.AddToClassList("sl-sect");
            box.Add(Header("Export this run", ""));
            bool hasRun = simClock != null && simClock.Model != null;
            if (!hasRun) box.Add(Text("Run the model to export its results.", "sl-empty"));
            else
            {
                var row = new VisualElement();
                row.AddToClassList("sl-menu__row");
                row.Add(Text("Run results", "sl-menu__label"));
                row.Add(ButtonLabel("CSV", () => ExportRun(ResultFormats.Csv)));
                row.Add(ButtonLabel("JSON", () => ExportRun(ResultFormats.Json)));
                row.Add(ButtonLabel("Excel", () => ExportRun(ResultFormats.Excel)));
                box.Add(row);
                box.Add(Text("Exports the run as it is now: a run in progress, what it has so far.", "sl-dim"));
                box.Add(Text("One table", "sl-menu__title"));
                var scopes = new VisualElement();
                scopes.AddToClassList("sl-wrap");
                foreach (string sc in ResultScopes)
                {
                    string scope = sc;
                    var b = ButtonLabel(ScopeLabel(sc), () => { showingResults = true; resultScope = scope; BindPreview(); BindExports(); BindSourceList(); });
                    b.EnableInClassList("sl-btn--on", showingResults && resultScope == sc);
                    scopes.Add(b);
                }
                box.Add(scopes);
            }
            exportNote = Text("", "sl-dim");
            box.Add(exportNote);
            box.Add(ButtonLabel("Open results folder", () => OpenFolder(ResultsOutput.Folder(ResultsOutput.ProjectRoot)), "sl-ghost"));
            dataSide.Add(box);

            dataSide.Add(LoadBox());
        }

        private void ExportRun(ResultFormats formats)
        {
            try
            {
                var live = simClock.CaptureLive();
                var set = ResultsOutput.SingleRun(live, gameObject.scene.name, DateTime.Now, layout: OpenLayout.NameIn(gameObject.scene));
                var files = ResultsOutput.Export(set, formats, ResultsOutput.ProjectRoot);
                exportNote.text = files.Count > 0 ? "Written: " + string.Join(", ", files.Select(Path.GetFileName)) : "Nothing written.";
            }
            catch (Exception e) { exportNote.text = "Export failed: " + e.Message; }
        }

        private void ExportTable(DataTableConfig table)
        {
            try
            {
                var t = DataSourceReport.AsRead(table);
                if (t == null) { exportNote.text = "The table is not read yet."; return; }
                string folder = ResultsFolder();
                string path = Path.Combine(folder, ResultExport.FileName(table.Name + "_as_read") + ".csv");
                File.WriteAllText(path, t.ToCsv());
                if (exportNote != null) exportNote.text = "Written: " + Path.GetFileName(path);
            }
            catch (Exception e) { if (exportNote != null) exportNote.text = "Export failed: " + e.Message; }
        }

        // the project's results folder, made (with its .gitignore: results are not sources) when missing
        private static string ResultsFolder()
        {
            string folder = ResultsOutput.Folder(ResultsOutput.ProjectRoot);
            Directory.CreateDirectory(folder);
            string ignore = Path.Combine(folder, ".gitignore");
            if (!File.Exists(ignore)) File.WriteAllText(ignore, "*\n!.gitignore\n");
            return folder;
        }

        // a path relative to the project (the data tables' convention), else as it is
        private static string Resolve(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return "";
            return Path.IsPathRooted(file) ? file : Path.GetFullPath(Path.Combine(ResultsOutput.ProjectRoot, file));
        }

        // the folder in the system's file browser (nothing editor-only: a player build does the same)
        private static void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) { Debug.LogWarning("[SimuLean HUD] No such folder: " + folder); return; }
            Application.OpenURL(new Uri(folder).AbsoluteUri);
        }
    }
}
