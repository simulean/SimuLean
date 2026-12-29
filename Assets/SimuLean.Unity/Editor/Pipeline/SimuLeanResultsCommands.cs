using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Charts;
using Unity.Pipeline.Commands;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Results through the MCP: what the Results tab does — the last result
    /// set and the stored ones, keep one, export it, chart it — as commands.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_results", "Result sets: action=list (the last one and the stored ones), read (a set's metrics per " +
                                        "scenario, mean ± half-width; the last study's answer as its command gave it, a page at a time with top / " +
                                        "offset / sort, every digit and each run with detail=full, compareTo a scenario for paired differences; an optimisation's set also gives its best candidates and its convergence history), save (keep a set in the project's store), export (files: " +
                                        "csv, excel, sqlite, json), chart (a PNG / SVG: kind bar | box | histogram | scatter | " +
                                        "line | states; yAxis and xAxis written as in a study: a named metric, a factor path or a statistic path " +
                                        "'last' (default), a stored set's id or its name) or delete (path= a file or folder that export, " +
                                        "chart, simulean_capture, simulean_record_start or a run's file / timeline / compareTo wrote in " +
                                        "this editor session under the results folder, Recordings/ or Temp/, or a run's file or a chart anywhere in the project when it was new and nobody changed it since, to the OS trash; or " +
                                        "resultSet= the name of a set that export wrote with sqlite in this session, its rows removed from the project database, or the id " +
                                        "(or name, without such rows) of one that save stored in this session, removed from the store for good; anything else is refused).", Tags = new[] { Tag })]
        public static object Results(
            [CliArg("action", "list | read | save | export | chart | delete.")] string action = "list",
            [CliArg("resultSet", "'last' (the last run / study / optimisation), a stored set's id or its name.")] string resultSet = "last",
            [CliArg("formats", "export: 'csv;excel;sqlite;json' (any of them).")] string formats = "csv",
            [CliArg("kind", "chart: bar | box | histogram | scatter | line | states.")] string kind = "bar",
            [CliArg("yAxis", "chart: the value, as a study writes it — a named metric (out), a factor (Buf.capacity) or a statistic path (Srv.utilization, Srv;Buf.utilization, *.utilization, team:*.utilization, model.makespan).")] string yAxis = "",
            [CliArg("xAxis", "chart: scatter's x axis (as yAxis).")] string xAxis = "",
            [CliArg("groupBy", "chart: scenario | object | run.")] string groupBy = "scenario",
            [CliArg("title", "chart: its title.")] string title = "",
            [CliArg("path", "chart: the file, .png or .svg (empty = Recordings/Charts/<set>_<time>.png); delete: the file or folder to delete (as the command that wrote it answered, or relative to the project).")] string path = "",
            [CliArg("name", "save: the stored set's name (empty = the set's).")] string name = "",
            [CliArg("detail", "read: 'metrics' (the compact answer: the named metrics, 6 significant digits) or 'full' (every digit, the model block, the elements', resources', teams' and lists' KPIs and perRun: each run's end reason and metric values); empty = as the study answered (a stored set: metrics).")] string detail = "",
            [CliArg("top", "read: how many scenarios a page gives (0 = 25; an answer over ~40 KB without top / offset / sort is a table of the first ones); an optimisation's set: also how many best candidates (0 = 10).")] int top = 0,
            [CliArg("sort", "read: a page's order — a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order).")] string sort = "",
            [CliArg("offset", "read: a page's first scenario, from 0 (page.next of an answer gives the next page).")] int offset = 0,
            [CliArg("compareTo", "read: a scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with on common seeds — each other scenario's paired differences, as simulean_run_headless compareTo (empty = as the study answered).")] string compareTo = "",
            [CliArg("changedSince", "read: makes each layout of the set again and says which give another model now than the one of the results (some seconds each; the scene must be the results' model, saved, at its base).")] bool changedSince = false)
            => AgentReply.Of(() =>
            {
                if (changedSince && !string.Equals((action ?? "").Trim(), "read", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("changedSince: taken with action=read only.");
                switch ((action ?? "list").Trim().ToLowerInvariant())
                {
                    case "list": return ListResults();
                    case "read": return ReadResults(resultSet, detail, top, sort, offset, compareTo, changedSince);
                    case "save": return SaveResults(resultSet, name);
                    case "export": return ExportResults(resultSet, formats);
                    case "chart": return ChartResults(resultSet, kind, yAxis, xAxis, groupBy, title, path);
                    case "delete": return DeleteResults(resultSet, path);
                }
                throw new ArgumentException($"action: '{action}' is not list, read, save, export, chart or delete.");
            });

        private static object ListResults()
        {
            var last = ResultsOutput.Last;
            var stored = ResultsOutput.Store(ResultsOutput.ProjectRoot).List();
            return new
            {
                last = last == null ? null : new { name = last.Name, source = last.Source, model = last.Model, scenarios = last.Scenarios.Count, runs = last.Runs.Count },
                stored = stored.Select(s => new { id = s.Id, name = s.Name, kind = s.Kind, model = s.Model, created = s.Created.ToString("s"), s.Scenarios, s.Runs }).ToList(),
            };
        }

        /// <summary>The set named by <paramref name="set"/>: <c>last</c>, a stored set's id, or its name (the newest of that name).</summary>
        internal static ResultSet ResultSetOf(string set)
        {
            string s = string.IsNullOrWhiteSpace(set) ? "last" : set.Trim();
            if (s.Equals("last", StringComparison.OrdinalIgnoreCase))
                return ResultsOutput.Last ?? throw new ArgumentException("resultSet: no result set yet — run a study (simulean_run_headless) first.");
            var store = ResultsOutput.Store(ResultsOutput.ProjectRoot);
            var all = store.List();
            var hit = int.TryParse(s, out int id) ? all.FirstOrDefault(x => x.Id == id) : all.Where(x => x.Name == s).OrderByDescending(x => x.Created).FirstOrDefault();
            if (hit == null)
                throw new ArgumentException($"resultSet: no stored set '{s}'" + (all.Count == 0 ? " (none stored)." : $" (stored: {string.Join(", ", all.Take(10).Select(x => $"#{x.Id} {x.Name}"))})."));
            return store.Load(hit.Id);
        }

        /// <summary>
        /// <c>action=read</c>: a set's answer as a study gives it (<see cref="SimuLean.Optimization.StudySpec.Answer"/>), paged
        /// (<see cref="SimuLean.Optimization.AnswerPages.Study"/>). The last study the commands ran answers as its command did
        /// — its settings, warnings, reference scenario —, so its pages need no second run; another set (a stored one, an
        /// optimisation's) answers its scenarios, its metrics and what its runs say of their settings
        /// (<see cref="SimuLean.Optimization.StudySpec.SettingsOfRuns"/>: the unit of its times among them).
        /// </summary>
        private static object ReadResults(string set, string detail, int top, string sort, int offset, string compareTo = "", bool changedSince = false)
        {
            var rs = ResultSetOf(set);
            string d = (detail ?? "").Trim();
            if (d.Length > 0 && !d.Equals("full", StringComparison.OrdinalIgnoreCase) && !d.Equals("metrics", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"detail: '{detail}' is not 'metrics' or 'full'.");
            var study = lastStudy;
            bool ofStudy = study != null && ReferenceEquals(study.Set, rs);
            bool full = d.Length > 0 ? d.Equals("full", StringComparison.OrdinalIgnoreCase) : ofStudy && study.Full;
            var answer = ofStudy ? study.Answer(full, compareTo) : SimuLean.Optimization.StudySpec.Answer(rs, full, null, SimuLean.Optimization.StudySpec.SettingsOfRuns(rs), compareTo: compareTo);
            answer["name"] = rs.Name;
            answer["source"] = rs.Source;
            answer["metadata"] = rs.Metadata.GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => (object)g.Last().Value);
            if (LayoutsSince(rs, changedSince) is object since) answer["layoutsSince"] = since;
            // an optimisation's set: its best candidates and its convergence beside the scenarios (never among them)
            foreach (var kv in SimuLean.Optimization.StudySpec.OptimizationExtras(rs, top, full)) answer[kv.Key] = kv.Value;
            string which = string.IsNullOrWhiteSpace(set) ? "last" : set.Trim();
            return SimuLean.Optimization.AnswerPages.Study(answer, top, sort, offset, PagesOf(which.Contains(" ") ? $"'{which}'" : which, full, compareTo), MaxAnswer);
        }

        // whether the layouts a set ran are still those: a line each when asked, else that nobody looked; null without layouts
        private static object LayoutsSince(ResultSet rs, bool compare)
        {
            var ran = rs.Metadata.Where(kv => kv.Key.StartsWith(SimuLean.Optimization.Study.LayoutKey, StringComparison.Ordinal))
                        .Select(kv => (kv.Key.Substring(SimuLean.Optimization.Study.LayoutKey.Length), kv.Value)).ToList();
            if (ran.Count == 0) return compare ? throw new ArgumentException("changedSince: this set ran no layouts.") : (object)null;
            if (!compare) return "Not compared with the layouts as they are now: changedSince=true makes each again and says which have changed.";
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (rs.Model != scene) throw new InvalidOperationException($"changedSince: these results are of the model '{rs.Model}', and '{scene}' is open: open it first.");
            if (LayoutReplay.NotReady() is string why) throw new InvalidOperationException("changedSince: " + why);
            return LayoutExperiments.ChangedSince(ran, rs.Metadata.LastOrDefault(kv => kv.Key == SimuLean.Optimization.Study.ModelRootKey).Value);
        }

        private static object SaveResults(string set, string name)
        {
            var rs = ResultSetOf(set);
            if (!string.IsNullOrWhiteSpace(name)) rs.Name = name.Trim();
            int id = ResultsOutput.Save(rs, ResultsOutput.ProjectRoot);
            AgentSaved(id);
            return new { saved = id, name = rs.Name };
        }

        private static object ExportResults(string set, string formats)
        {
            var rs = ResultSetOf(set);
            var f = ResultFormats.None;
            foreach (string part in (formats ?? "").Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Enum.TryParse(part.Trim(), true, out ResultFormats one) || one == ResultFormats.None)
                    throw new ArgumentException($"formats: '{part.Trim()}' is not csv, excel, sqlite or json.");
                f |= one;
            }
            if (f == ResultFormats.None) throw new ArgumentException("formats: give one or more of csv, excel, sqlite, json.");
            bool sqlite = (f & ResultFormats.Sqlite) != 0;
            NoteExports();
            var tables = sqlite ? ResultExport.SqliteTables(rs) : null;
            var db = sqlite ? Database() : null;
            var stood = sqlite ? db.ListTables() : null;
            bool replaces = sqlite && ResultExport.InSqlite(rs.Name, tables, db);
            List<string> written;
            exporting = true;
            try { written = ResultsOutput.Export(rs, f, ResultsOutput.ProjectRoot); }
            finally { exporting = false; }
            // the project database (sqlite) is not a file the export made: never one to delete
            string database = FullPath(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot));
            foreach (string p in written) if (!SamePath(FullPath(p), database)) AgentWrote(p);
            string note = null;
            if (sqlite)
            {
                bool own = NoteSqlite(rs.Name, tables, tables.Except(stood).ToList(), replaces);
                note = $"sqlite: rows with result_set = '{rs.Name}' in the tables {string.Join(", ", tables)} of the project database, where they stay. " +
                       (own ? $"To take them out: simulean_results action=delete resultSet='{rs.Name}'."
                            : "They replaced rows of that set that these commands had not written, so delete does not take them out.");
            }
            return new { exported = written.Select(p => p.Replace('\\', '/')).ToList(), note };
        }

        private static object ChartResults(string set, string kind, string y, string x, string groupBy, string title, string path)
        {
            var rs = ResultSetOf(set);
            if (!Enum.TryParse((kind ?? "").Trim(), true, out ChartKind k)
                || !new[] { ChartKind.Bar, ChartKind.Box, ChartKind.Histogram, ChartKind.Scatter, ChartKind.Line, ChartKind.States }.Contains(k))
                throw new ArgumentException($"kind: '{kind}' is not bar, box, histogram, scatter, line or states.");
            if (!Enum.TryParse((groupBy ?? "scenario").Trim(), true, out ChartGroup g))
                throw new ArgumentException($"groupBy: '{groupBy}' is not scenario, object or run.");
            var query = new ChartQuery { Kind = k, GroupBy = g, Title = title ?? "", Confidence = rs.Confidence > 0 ? rs.Confidence : 0.95 };
            if (k != ChartKind.States)
            {
                if (string.IsNullOrWhiteSpace(y)) throw new ArgumentException("yAxis: the value to chart, e.g. out (a named metric) or Srv.utilization.");
                query.Y = ChartValueOf(y, "yAxis", rs);
            }
            if (!string.IsNullOrWhiteSpace(x)) query.X = ChartValueOf(x, "xAxis", rs);
            else if (k == ChartKind.Scatter) throw new ArgumentException("xAxis: a scatter needs xAxis, e.g. a factor such as Buffer.capacity.");
            var data = ChartBuilder.Build(query, rs);
            if (data.Series.Count == 0 && data.Segments.Count == 0)
                throw new ArgumentException($"The chart has no data: check yAxis / xAxis against the set's metrics ({string.Join(", ", rs.MetricNames)}) and objects.");
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(ResultsOutput.ProjectRoot, "Recordings", "Charts", $"{Safe(rs.Name)}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            else if (!Path.IsPathRooted(path)) path = Path.Combine(ResultsOutput.ProjectRoot, path);
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) path += ".png";
            string before = FileStamp(path);
            ChartRenderer.Save(data, path);
            AgentWrote(path);
            NoteFile(path, before, FileStamp(path));
            return new { path = path.Replace('\\', '/'), kind = k.ToString(), categories = data.Categories.Count, series = data.Series.Select(s => s.Name).ToList() };
        }

        // a named metric, a factor or a statistic path, as a study writes them (ChartValue.Parse)
        private static ChartValue ChartValueOf(string text, string what, ResultSet set)
        {
            try { return ChartValue.Parse(text, set); }
            catch (ArgumentException ex) { throw new ArgumentException($"{what}: {ex.Message}"); }
        }

        // ── what the commands wrote in this editor session, and deleting it ──────────────

        // kept across domain reloads (a take enters and leaves Play) as SimuLeanModelCommands.AgentScenes
        private const string WrittenKey = "SimuLean.AgentWrittenFiles", SavedSetsKey = "SimuLean.AgentSavedSets";

        /// <summary>Notes a file or folder a command wrote (an export, a chart, a capture, a recorder take): the only ones
        /// <c>action=delete</c> removes — a file the user made under the same folders is never one.</summary>
        internal static void AgentWrote(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full = FullPath(path);
            var list = Listed(WrittenKey);
            if (list.Any(p => SamePath(p, full))) return;
            list.Add(full);
            UnityEditor.SessionState.SetString(WrittenKey, string.Join("|", list));
        }

        // the trace / timeline files of the runs since; before a reload of the code too (Play), which empties the queue
        private static void NoteRunFiles()
        {
            while (RunFilesWritten.TryDequeue(out var run))
            {
                AgentWrote(run.File);
                NoteFile(run.File, run.Before, run.Stamp);
            }
        }

        private const string FilesKey = "SimuLean.AgentFileStamps", SqliteKey = "SimuLean.AgentSqliteExports";
        // what is kept instead of a stamp for a file that somebody else had there
        private const string Theirs = "theirs";

        /// <summary>A file's time and size, null when there is none: whether it is still as a command left it.</summary>
        internal static string FileStamp(string path)
        {
            var file = new FileInfo(FullPathIn(path));
            return file.Exists ? file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                                 file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        // a command may write from a worker thread, where the project's folder cannot be asked: it gives the full path
        private static string FullPathIn(string path) => Path.IsPathRooted(path) ? path : FullPath(path);

        private static Newtonsoft.Json.Linq.JObject Kept(string key)
        {
            string text = UnityEditor.SessionState.GetString(key, "");
            return string.IsNullOrEmpty(text) ? new Newtonsoft.Json.Linq.JObject() : Newtonsoft.Json.Linq.JObject.Parse(text);
        }

        /// <summary>Notes a file that a command wrote where it was told, which may be any folder: new, or over one of these commands' own
        /// that nobody had changed (<paramref name="before"/>), it is theirs to delete; over any other, never.</summary>
        internal static void NoteFile(string path, string before, string stamp)
        {
            if (stamp == null) return;
            var files = Kept(FilesKey);
            string full = FullPath(path), had = StampOf(files, full);
            files[KeyOf(files, full)] = before == null || before == had ? stamp : Theirs;
            UnityEditor.SessionState.SetString(FilesKey, files.ToString(Newtonsoft.Json.Formatting.None));
        }

        /// <summary>Whether a run or a chart of these commands wrote that file, where there was none, and it is still as they left it.</summary>
        internal static bool WroteAsItStands(string path)
        {
            NoteRunFiles();
            string stamp = StampOf(Kept(FilesKey), FullPath(path));
            return stamp != null && stamp == FileStamp(path);
        }

        private static string KeyOf(Newtonsoft.Json.Linq.JObject files, string full)
            => files.Properties().FirstOrDefault(p => SamePath(p.Name, full))?.Name ?? full;

        private static string StampOf(Newtonsoft.Json.Linq.JObject files, string full) => (string)files[KeyOf(files, full)];

        /// <summary>Notes the rows an export put in the project database; false when they replaced some that these commands had not
        /// written, which are then never theirs to remove.</summary>
        private static bool NoteSqlite(string set, List<string> tables, List<string> created, bool replaces)
        {
            var exports = Kept(SqliteKey);
            string key = SqliteEntry(set);
            var known = exports[key] as Newtonsoft.Json.Linq.JObject;
            if (replaces && known == null) return false;
            IEnumerable<string> Had(string what) => known?[what]?.Select(t => (string)t) ?? Enumerable.Empty<string>();
            exports[key] = new Newtonsoft.Json.Linq.JObject
            {
                ["tables"] = new Newtonsoft.Json.Linq.JArray(Had("tables").Union(tables)), ["created"] = new Newtonsoft.Json.Linq.JArray(Had("created").Union(created)),
            };
            UnityEditor.SessionState.SetString(SqliteKey, exports.ToString(Newtonsoft.Json.Formatting.None));
            return true;
        }

        // the project's database may be set to another file meanwhile
        private static string SqliteEntry(string set) => FullPath(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot)) + "|" + set;

        // the exports made outside action=export (the window, the HUD, the end of a run), some from a worker thread
        private static readonly System.Collections.Concurrent.ConcurrentQueue<(string entry, List<string> files)> ExportsElsewhere =
            new System.Collections.Concurrent.ConcurrentQueue<(string, List<string>)>();
        [ThreadStatic] private static bool exporting;

        // what they wrote over is somebody else's from then on
        private static void NoteExports()
        {
            while (ExportsElsewhere.TryDequeue(out var export))
            {
                var exports = Kept(SqliteKey);
                if (export.entry != null && exports.Remove(export.entry)) UnityEditor.SessionState.SetString(SqliteKey, exports.ToString(Newtonsoft.Json.Formatting.None));
                Unlist(WrittenKey, w => export.files.Any(p => SamePath(p, w)));
            }
        }

        [UnityEditor.InitializeOnLoadMethod]
        private static void KeepRunFiles()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += () => { NoteRunFiles(); NoteExports(); };
            string root = ResultsOutput.ProjectRoot;   // asked here, on the main thread
            ResultsOutput.Exported += (set, formats, written) =>
            {
                if (exporting) return;
                string entry = (formats & ResultFormats.Sqlite) != 0 ? Path.GetFullPath(ResultsOutput.DatabasePath(root)) + "|" + set.Name : null;
                ExportsElsewhere.Enqueue((entry, written.Select(p => Path.GetFullPath(p)).ToList()));
            };
        }

        /// <summary>Notes a result set a command stored (<c>action=save</c>).</summary>
        internal static void AgentSaved(int id)
        {
            var list = Listed(SavedSetsKey);
            string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (list.Contains(key)) return;
            list.Add(key);
            UnityEditor.SessionState.SetString(SavedSetsKey, string.Join("|", list));
        }

        private static List<string> Listed(string key)
            => (UnityEditor.SessionState.GetString(key, "") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        private static void Unlist(string key, Func<string, bool> gone)
            => UnityEditor.SessionState.SetString(key, string.Join("|", Listed(key).Where(p => !gone(p))));

        internal static string FullPath(string path)
        {
            string p = Path.IsPathRooted(path) ? path : Path.Combine(ResultsOutput.ProjectRoot, path);
            return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static StringComparison PathComparison
            => UnityEngine.Application.platform == UnityEngine.RuntimePlatform.LinuxEditor ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private static bool SamePath(string a, string b) => string.Equals(a, b, PathComparison);

        // a path inside a folder (not the folder itself)
        private static bool Under(string path, string folder) => path.StartsWith(folder + Path.DirectorySeparatorChar, PathComparison);

        /// <summary>
        /// <c>action=delete</c>: a stored set that <c>save</c> stored in this editor session, removed from the store; or the rows
        /// that <c>export</c> put in the project database under that name (first, when there are both: never the two at once); or a file / folder that a command wrote in this session
        /// (<see cref="AgentWrote"/>, or one inside a folder it wrote) under the results folder, <c>Recordings/</c> or <c>Temp/</c>,
        /// or a run's file or a chart written anywhere in the project (<see cref="NoteFile"/>: new then, and unchanged since), moved to
        /// the OS trash (<see cref="Trash"/>). Anything else is refused, naming why, so
        /// nothing is deleted through <c>eval</c>.
        /// </summary>
        private static object DeleteResults(string set, string path)
        {
            bool byPath = !string.IsNullOrWhiteSpace(path);
            bool bySet = !string.IsNullOrWhiteSpace(set) && !set.Trim().Equals("last", StringComparison.OrdinalIgnoreCase);
            if (byPath == bySet)
                throw new ArgumentException("delete: give path= (a file or folder that export, chart, simulean_capture or simulean_record_start wrote) " +
                                            "or resultSet= (a stored set's id or name that save stored, or the name of one that export wrote with sqlite), one of them.");
            NoteExports();
            if (bySet)
            {
                var store = ResultsOutput.Store(ResultsOutput.ProjectRoot);
                var all = store.List();
                string s = set.Trim();
                var hit = int.TryParse(s, out int id) ? all.FirstOrDefault(x => x.Id == id) : all.Where(x => x.Name == s).OrderByDescending(x => x.Created).FirstOrDefault();
                bool saved = hit != null && Listed(SavedSetsKey).Contains(hit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                // the note of an export says to delete by the name, and a set that was kept has the same one: only the rows go, which the
                // set can write again
                var exports = Kept(SqliteKey);
                if (exports[SqliteEntry(s)] is Newtonsoft.Json.Linq.JObject entry)
                {
                    var taken = ResultExport.RemoveFromSqlite(s, entry["tables"].Select(t => (string)t), entry["created"].Select(t => (string)t).ToList(), Database());
                    exports.Remove(SqliteEntry(s));
                    UnityEditor.SessionState.SetString(SqliteKey, exports.ToString(Newtonsoft.Json.Formatting.None));
                    return new
                    {
                        deleted = s, from = $"the tables {string.Join(", ", taken)} of the project database",
                        note = hit == null ? null : $"The stored set #{hit.Id} stays: " + (saved ? $"action=delete resultSet={hit.Id} removes it, for good." : "these commands did not store it."),
                    };
                }
                if (hit == null) throw new ArgumentException($"resultSet: no stored set '{s}' — not deleted.");
                if (!saved)
                    throw new ArgumentException($"resultSet: #{hit.Id} '{hit.Name}' was not stored by simulean_results action=save in this editor session: " +
                                                "not deleted (it may be the user's; ask them, or remove it in the Results tab).");
                store.Delete(hit.Id);
                Unlist(SavedSetsKey, k => k == hit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return new
                {
                    deleted = $"#{hit.Id} {hit.Name}", from = "the results store",
                    note = exports[SqliteEntry(hit.Name)] == null ? null : $"The rows that its export left in the project database stay: action=delete resultSet='{hit.Name}' takes them out.",
                };
            }
            NoteRunFiles();
            string full = FullPath(path.Trim());
            string root = ResultsOutput.ProjectRoot;
            // the run files (trace, timeline, comparison) go to Temp/ by default
            var places = new[] { FullPath(ResultsOutput.Folder(root)), FullPath(Path.Combine(root, "Recordings")), FullPath(Path.Combine(root, "Temp")) };
            bool elsewhere = !places.Any(f => Under(full, f));
            if (elsewhere) RefuseElsewhere(path, full, root);
            if (SamePath(full, FullPath(ResultsOutput.DatabasePath(root))))
                throw new ArgumentException($"path: '{path}' is the project database: not deleted.");
            var written = Listed(WrittenKey);
            if (!written.Any(w => SamePath(w, full) || Under(full, w)))
                throw new ArgumentException($"path: '{path}' was not written by these commands in this editor session: not deleted (it may be the " +
                                            "user's; ask them)." + (written.Count == 0 ? "" : $" Written this session: {IdRange(written.Select(w => w.Replace('\\', '/')).ToList())}."));
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                Unlist(WrittenKey, w => SamePath(w, full));
                throw new ArgumentException($"path: '{path}' does not exist (deleted already?).");
            }
            string where = MoveToTrash(full);
            if (elsewhere && File.Exists(full + ".meta")) MoveToTrash(full + ".meta");   // Unity's, of a file under Assets
            Unlist(WrittenKey, w => SamePath(w, full) || Under(w, full));
            var files = Kept(FilesKey);
            if (files.Remove(KeyOf(files, full))) UnityEditor.SessionState.SetString(FilesKey, files.ToString(Newtonsoft.Json.Formatting.None));
            return new { deleted = full.Replace('\\', '/'), to = where };
        }

        // out of the folders of results the commands delete a single file: one they made, still as they left it
        private static void RefuseElsewhere(string path, string full, string root)
        {
            string stamp = Under(full, FullPath(root)) ? StampOf(Kept(FilesKey), full) : null;
            if (stamp == null)
                throw new ArgumentException($"path: '{path}' is not inside the results folder, Recordings/ or Temp/: not deleted (elsewhere in the project the commands " +
                                            "delete only a run's file or a chart that they wrote in this editor session).");
            if (stamp == Theirs)
                throw new ArgumentException($"path: '{path}' was there before a command wrote over it: not deleted (it may be the user's; ask them).");
            if (File.Exists(full) && FileStamp(full) != stamp)
                throw new ArgumentException($"path: '{path}' was changed after the command wrote it: not deleted (it may hold somebody's work; ask them).");
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct ShellFileOperation
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom, pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SHFileOperation(ref ShellFileOperation operation);

        /// <summary>How <c>action=delete</c> removes a file or folder (returns where it went): the OS trash
        /// (<see cref="Trash"/>). A test replaces it, so a test run sends nothing to the machine's recycle bin.</summary>
        internal static Func<string, string> MoveToTrash = Trash;

        /// <summary>Moves a file or folder to the OS trash, with no dialog, and says where: the Windows recycle bin (the shell's
        /// delete with undo: FO_DELETE, FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_NOCONFIRMMKDIR),
        /// the macOS Trash (moved into ~/.Trash). Elsewhere, or when it fails, nothing is deleted and it throws: never a
        /// permanent delete.</summary>
        private static string Trash(string full)
        {
            var platform = UnityEngine.Application.platform;
            if (platform == UnityEngine.RuntimePlatform.WindowsEditor)
            {
                var op = new ShellFileOperation { wFunc = 3, pFrom = full + "\0\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 | 0x200 };
                int code = SHFileOperation(ref op);
                if (code != 0 || op.fAnyOperationsAborted != 0 || File.Exists(full) || Directory.Exists(full))
                    throw new IOException($"'{full}' could not be moved to the recycle bin (code {code}): not deleted.");
                return "the recycle bin";
            }
            if (platform == UnityEngine.RuntimePlatform.OSXEditor)
            {
                string trash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), ".Trash");
                if (!Directory.Exists(trash)) throw new IOException("No ~/.Trash: not deleted.");
                string name = Path.GetFileName(full), target = Path.Combine(trash, name);
                for (int i = 2; File.Exists(target) || Directory.Exists(target); i++)
                    target = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(name)} {i}{Path.GetExtension(name)}");
                if (Directory.Exists(full)) Directory.Move(full, target); else File.Move(full, target);
                return "the Trash";
            }
            throw new InvalidOperationException("No trash this editor can use on this platform: not deleted (ask the user to remove it).");
        }

        private static string Safe(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            return new string((name ?? "results").Select(ch => bad.Contains(ch) || ch == ' ' ? '_' : ch).ToArray());
        }
    }
}
