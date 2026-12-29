using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>What the Results tab shows and in which order: data, so that a model's own, or a user's, needs no code.
    /// A view changes what is seen first, never a figure.</summary>
    [Serializable]
    internal sealed class ResultsView
    {
        [Serializable]
        public sealed class Table
        {
            public string scope = "";
            public List<string> columns = new List<string>();
            public Table() { }
            public Table(string scope, params string[] columns) { this.scope = scope; this.columns = columns.ToList(); }
        }

        public string name = "";
        public List<string> blocks = new List<string>();
        public List<Table> tables = new List<Table>();
        /// <summary>Figures the user keeps at the top: <c>scope|object|statistic</c> (empty = those proposed).</summary>
        public List<string> pins = new List<string>();

        /// <summary>The table by element starts with the stations, then what only holds or moves items, then where they come in and go out;
        /// false = in the flow's order.</summary>
        public bool stationsFirst;

        public const string Figures = "figures", Metrics = "metrics", Objects = "objects", Statistic = "statistic", States = "states",
                            Series = "series", Timeline = "timeline", Other = "other", Charts = "charts", Search = "search";

        /// <summary>Every block, as <i>General</i> orders them, with its name.</summary>
        public static readonly (string id, string title)[] Blocks =
        {
            (Figures, "Figures at the top"), (Metrics, "Metrics by scenario"), (Search, "The search of an optimisation"), (Objects, "Table by element"), (Statistic, "Chart of a statistic"), (States, "Time per state"),
            (Series, "Over time"), (Timeline, "Timeline"), (Other, "Other measures"), (Charts, "Saved charts"),
        };

        public const string General = "General", Manufacturing = "Manufacturing", Logistics = "Logistics", Service = "Service";
        public static readonly string[] BuiltIn = { General, Manufacturing, Logistics, Service };

        public ResultsView Copy(string newName) { var v = JsonUtility.FromJson<ResultsView>(JsonUtility.ToJson(this)); v.name = newName; return v; }

        /// <summary>One of the views that come with SimuLean: they differ in the order and in the columns, and all have every block.</summary>
        public static ResultsView Make(string name)
        {
            var elements = new Table("element", ResultMetrics.Input, ResultMetrics.Output, ResultMetrics.ContentAvg, ResultMetrics.StayAvg, ResultMetrics.Utilization);
            var teams = new Table("team", ResultMetrics.Members, ResultMetrics.Utilization, ResultMetrics.RequestWaitAvg, ResultMetrics.RequestsWaitingAvg);
            var lists = new Table("list", ResultMetrics.Pushed, ResultMetrics.Pulled, ResultMetrics.ContentAvg, ResultMetrics.WaitAvg);
            var v = new ResultsView { name = name, blocks = Blocks.Select(b => b.id).ToList(), tables = { elements, teams, lists } };
            void First(params string[] ids) => v.blocks = ids.Concat(v.blocks.Except(ids)).ToList();
            switch (name)
            {
                case Manufacturing:
                    v.stationsFirst = true;   // where the time goes is seen in their rows
                    First(Figures, Metrics, Search, Objects, States);
                    break;
                case Logistics:
                    v.tables = new List<Table> { teams, elements, lists };
                    First(Figures, Metrics, Search, Objects, States);
                    break;
                case Service:
                    elements.columns = new List<string> { ResultMetrics.Input, ResultMetrics.Output, ResultMetrics.StayAvg, ResultMetrics.StayMax, ResultMetrics.ContentMax };
                    v.tables = new List<Table> { elements, lists, teams };
                    break;
            }
            return v;
        }
    }

    public partial class SimuLeanWindow
    {
        // ── the statistics of one scenario, read once ────────────────────────

        internal sealed class ScenarioFigures
        {
            public readonly List<(string scope, string name, string type)> Objects = new List<(string, string, string)>();
            public readonly Dictionary<(string scope, string name, string metric), (double mean, double half)> Values = new Dictionary<(string, string, string), (double, double)>();
            public readonly List<(string scope, string name, string metric)> Order = new List<(string, string, string)>();
            public int Runs = 1;

            private readonly Dictionary<string, object> known = new Dictionary<string, object>();
            /// <summary>What is read out of these figures, worked out the first time: the tab is drawn at each move of the mouse.</summary>
            public T Once<T>(string what, Func<T> read)
            {
                if (!known.TryGetValue(what, out object v)) known[what] = v = read();
                return (T)v;
            }

            public double Mean(string scope, string name, string metric) => Values.TryGetValue((scope, name, metric), out var v) ? v.mean : double.NaN;

            public static ScenarioFigures Of(SimuLean.Data.ResultTable summary, string scenario)
            {
                var f = new ScenarioFigures();
                var seen = new HashSet<(string, string)>();
                foreach (var r in Rows(summary))
                {
                    if (S(r, "scenario") != scenario) continue;
                    var o = (S(r, "scope"), S(r, "name"));
                    if (seen.Add(o)) f.Objects.Add((o.Item1, o.Item2, S(r, "type")));
                    double n = D(r, "n"), mean = D(r, "mean"), high = D(r, "ci_high");
                    if (n > f.Runs) f.Runs = (int)n;
                    var key = (o.Item1, o.Item2, S(r, "metric"));
                    if (!f.Values.ContainsKey(key)) f.Order.Add(key);
                    f.Values[key] = (mean, n > 1 && !double.IsNaN(high) ? high - mean : double.NaN);
                }
                return f;
            }
        }

        // ── the selection of the whole tab ───────────────────────────────────

        private string resCompare = "";
        private string[] resScenarios = Array.Empty<string>();
        private string Scenario => resScenarios.Length == 0 ? "" : resScenarios[Mathf.Clamp(resScenario, 0, resScenarios.Length - 1)];
        private ScenarioFigures Shown => resultsDoc.Figures(Scenario);
        private ScenarioFigures Reference => resCompare.Length > 0 ? resultsDoc.Figures(resCompare) : null;

        private bool sideList;
        private const float ListWidth = 180;
        /// <summary>The width there is for the blocks.</summary>
        private float ResultsWidth => BodyWidth - (sideList ? ListWidth + 16 : 0);

        // every scenario, the one shown marked, and which one it is compared with
        private void DrawScenarioList()
        {
            resScenarios = resultsDoc.Scenarios;
            EditorGUILayout.BeginVertical(GUILayout.Width(ListWidth));
            for (int i = 0; i < resScenarios.Length; i++)
            {
                var r = EditorGUILayout.GetControlRect(false, 38);
                int runs = resultsDoc.Figures(resScenarios[i]).Runs;
                if (!SimuLeanGUI.Item(r, resScenarios[i], (runs == 1 ? "1 run" : runs + " runs") + (resScenarios[i] == resCompare ? " · reference" : ""), i == resScenario)) continue;
                if (resScenarios[i] == resCompare) resCompare = Scenario;   // the two change places
                resScenario = i;
                FollowInTimeline();
            }
            EditorGUILayout.Space(10);
            GUILayout.Label("Compare with", SimuLeanGUI.Dim);
            DrawCompare();
            EditorGUILayout.EndVertical();
        }

        private void DrawCompare()
        {
            var others = new[] { "nothing" }.Concat(resScenarios.Where(s => s != Scenario)).ToArray();
            int against = EditorGUILayout.Popup(Mathf.Max(0, Array.IndexOf(others, resCompare, 1)), InMenu(others), GUILayout.MinWidth(70));
            SimuLeanGUI.WholeText(GUILayoutUtility.GetLastRect(), others[against]);
            resCompare = against <= 0 ? "" : others[against];
        }

        private void DrawSelection()
        {
            var summary = resultsDoc.Table("summary");
            resScenarios = summary == null ? Array.Empty<string>() : resultsDoc.Scenarios;
            EditorGUILayout.BeginHorizontal();
            DrawViewMenu();
            NewChartButton();
            bool narrow = ResultsWidth < 640;   // a row for each: two names cut short look the same
            if (sideList) GUILayout.FlexibleSpace();
            else if (resScenarios.Length > 1)
            {
                if (narrow) { EditorGUILayout.EndHorizontal(); EditorGUILayout.BeginHorizontal(); }
                string before = Scenario;
                EditorGUI.BeginChangeCheck();
                GUILayout.Label("Scenario", EditorStyles.miniLabel, GUILayout.Width(50));
                resScenario = EditorGUILayout.Popup(Mathf.Clamp(resScenario, 0, resScenarios.Length - 1), InMenu(resScenarios), GUILayout.MinWidth(70));
                SimuLeanGUI.WholeText(GUILayoutUtility.GetLastRect(), Scenario);
                if (EditorGUI.EndChangeCheck()) FollowInTimeline();
                if (Scenario == resCompare) resCompare = before;   // the two change places
                if (narrow) { EditorGUILayout.EndHorizontal(); EditorGUILayout.BeginHorizontal(); }
                GUILayout.Label("against", EditorStyles.miniLabel, GUILayout.Width(50));
                DrawCompare();
            }
            else { resScenario = 0; resCompare = ""; }
            EditorGUILayout.EndHorizontal();
            if (Reference is ScenarioFigures reference && (Shown.Runs < 2 || reference.Runs < 2))
                EditorGUILayout.HelpBox($"There is one run of '{(Shown.Runs < 2 ? Scenario : resCompare)}': a difference may be chance. More replications tell.", MessageType.Info);
        }

        /// <summary>Shows only these blocks, without keeping it as the user's choice.</summary>
        internal void ShowOnly(params string[] blocks)
        {
            TakeView();
            view = view.Copy(view.name);
            view.blocks = blocks.ToList();
        }

        /// <summary>Shows one scenario of the results against another, by their names.</summary>
        internal void Compare(string scenario, string against)
        {
            if (resultsDoc == null && ResultsOutput.Last != null) resultsDoc = Doc(ResultsOutput.Last);
            if (resultsDoc == null) return;
            resScenarios = resultsDoc.Scenarios;
            resScenario = Mathf.Max(0, Array.IndexOf(resScenarios, scenario));
            resCompare = resScenarios.Contains(against) && against != Scenario ? against : "";
            FollowInTimeline();
        }

        // the timeline has a choice of its own, since one set may keep it for some scenarios only
        private void FollowInTimeline()
        {
            var t = resultsDoc.Table("timeline");
            int i = t == null ? -1 : Array.IndexOf(resultsDoc.Timeline.scenarios, Scenario);
            if (i >= 0) { resGanttScenario = i; resGanttRep = 0; }
        }

        // ── which view ───────────────────────────────────────────────────────

        [Serializable] private sealed class SavedViews { public List<ResultsView> views = new List<ResultsView>(); }
        [Serializable] private sealed class ModelView { public string chosen = ""; public ResultsView changed; public bool isChanged; }

        private const string AutoView = "";   // proposed from the content
        private static string ViewsFile => Path.Combine(ResultsOutput.ProjectRoot, "ProjectSettings", "SimuLeanResultViews.json");
        private static SavedViews savedViews;
        // read again after a compilation: kept by Unity through it, "none yet" would come back as an empty view
        [NonSerialized] private ModelView modelView;
        [NonSerialized] private string modelViewOf;
        [NonSerialized] private ResultsView view;
        private bool customizing;
        private string viewName = "";

        private static SavedViews Saved
        {
            get
            {
                if (savedViews != null) return savedViews;
                try { savedViews = File.Exists(ViewsFile) ? JsonUtility.FromJson<SavedViews>(File.ReadAllText(ViewsFile)) : null; }
                catch (Exception e) when (e is IOException || e is ArgumentException) { Debug.LogWarning($"[SimuLean] The saved views of results could not be read ({ViewsFile}): {e.Message}"); }
                return savedViews ??= new SavedViews();
            }
        }

        private static string ViewPref(string model) => "SimuLean.Results.View." + model;

        // the last one used with this model
        private void TakeView()
        {
            string model = resultsDoc.About("model");
            if (modelView == null || modelViewOf != model)
            {
                modelViewOf = model;
                string kept = EditorPrefs.GetString(ViewPref(model), "");
                modelView = (kept.Length > 0 ? JsonUtility.FromJson<ModelView>(kept) : null) ?? new ModelView();
                view = null;
            }
            view ??= modelView.isChanged && modelView.changed != null ? modelView.changed : Named(modelView.chosen);
        }

        private ResultsView Named(string name)
            => Saved.views.FirstOrDefault(v => v.name == name)?.Copy(name) ?? ResultsView.Make(ResultsView.BuiltIn.Contains(name) ? name : resultsDoc.Proposed);

        private void Choose(string name)
        {
            modelView.chosen = name; modelView.isChanged = false; modelView.changed = null;
            view = null; viewName = "";
            KeepView();
        }

        private void ChangedView() { modelView.isChanged = true; modelView.changed = view; KeepView(); }
        private void KeepView() => EditorPrefs.SetString(ViewPref(modelViewOf), JsonUtility.ToJson(modelView));

        private void DrawViewMenu()
        {
            string label = "View: " + (modelView.chosen == AutoView ? $"Auto ({view.name})" : view.name) + (modelView.isChanged ? " *" : "");
            var content = new GUIContent(label, label + "\nWhat is shown, and in which order (* = changed by you). The figures are the same in all.");
            if (!EditorGUILayout.DropdownButton(content, FocusType.Passive, GUILayout.MinWidth(110))) return;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent($"Auto ({resultsDoc.Proposed})"), modelView.chosen == AutoView && !modelView.isChanged, () => Choose(AutoView));
            menu.AddSeparator("");
            foreach (string name in ResultsView.BuiltIn.Concat(Saved.views.Select(v => v.name)))
            {
                string n = name;
                menu.AddItem(new GUIContent(n.Replace('/', '-')), modelView.chosen == n && !modelView.isChanged, () => Choose(n));
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Change it…"), customizing, () => customizing = !customizing);
            menu.ShowAsContext();
        }

        /// <summary>The view for the content of a set, by the rule the run-time HUD has for its panels (<see cref="SimHud.Detect"/>), read from
        /// the summary table so that a stored or opened set has one too.</summary>
        internal static string ProposeView(ScenarioFigures f)
        {
            if (f == null) return ResultsView.General;
            var elements = f.Objects.Where(o => o.scope == "element").ToList();
            if (elements.Any(o => o.type == "Agenda")) return ResultsView.Service;
            int stations = elements.Count(o => !ResultMetrics.IsFlowOnly(o.type) && !IsSource(o.type) && !IsSink(o.type) && !double.IsNaN(f.Mean(o.scope, o.name, ResultMetrics.Utilization)));
            int queues = elements.Count(o => o.type != null && o.type.EndsWith("Queue", StringComparison.Ordinal));
            var teams = f.Objects.Where(o => o.scope == "team").ToList();
            double travel = f.Values.Where(v => v.Key.scope == "team" && v.Key.metric.StartsWith(ResultMetrics.StatePrefix + "TRAVEL", StringComparison.Ordinal) && !double.IsNaN(v.Value.mean)).Sum(v => v.Value.mean);
            bool travelling = teams.Count > 0 && travel / teams.Count >= 0.25;
            if ((travelling || f.Objects.Any(o => o.scope == "traffic")) && stations < 3) return ResultsView.Logistics;
            if (queues > 0 && stations > 0 && queues >= 2 * stations) return ResultsView.Service;
            return stations >= 2 ? ResultsView.Manufacturing : ResultsView.General;
        }

        private void DrawCustomize()
        {
            if (!customizing) return;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.LabelField("What is shown", EditorStyles.boldLabel);
            var order = view.blocks.Concat(ResultsView.Blocks.Select(b => b.id).Except(view.blocks)).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                string id = order[i];
                string title = ResultsView.Blocks.FirstOrDefault(b => b.id == id).title;
                if (title == null) continue;   // of a later version
                bool on = view.blocks.Contains(id);
                EditorGUILayout.BeginHorizontal();
                bool now = EditorGUILayout.ToggleLeft(title, on);
                using (new EditorGUI.DisabledScope(!on || i == 0))
                    if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(26))) { view.blocks.RemoveAt(i); view.blocks.Insert(i - 1, id); GUI.changed = true; }
                using (new EditorGUI.DisabledScope(!on || i >= view.blocks.Count - 1))
                    if (GUILayout.Button("▼", EditorStyles.miniButtonRight, GUILayout.Width(26))) { view.blocks.RemoveAt(i); view.blocks.Insert(i + 1, id); GUI.changed = true; }
                EditorGUILayout.EndHorizontal();
                if (now && !on) view.blocks.Add(id);
                else if (!now && on) view.blocks.Remove(id);
            }
            foreach (var t in view.tables)
            {
                if (!Shown.Objects.Any(o => o.scope == t.scope)) continue;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"Columns of the {t.scope}s", string.Join(", ", t.columns.Select(Head)), EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Choose…", EditorStyles.miniButton, GUILayout.Width(60))) ColumnMenu(t);
                EditorGUILayout.EndHorizontal();
            }
            if (view.pins.Count > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Your figures", $"{view.pins.Count} at the top", EditorStyles.miniLabel);
                if (GUILayout.Button("Clear", EditorStyles.miniButton, GUILayout.Width(60))) { view.pins.Clear(); GUI.changed = true; }
                EditorGUILayout.EndHorizontal();
            }
            else EditorGUILayout.LabelField("Right-click a figure in the table to keep it at the top.", EditorStyles.miniLabel);
            if (EditorGUI.EndChangeCheck()) ChangedView();

            EditorGUILayout.BeginHorizontal();
            viewName = EditorGUILayout.TextField(viewName);
            string name = viewName.Trim();
            using (new EditorGUI.DisabledScope(name.Length == 0 || ResultsView.BuiltIn.Contains(name)))
                if (GUILayout.Button(new GUIContent("Save as", "Keeps this view with the project under this name, for any model."), EditorStyles.miniButtonLeft, GUILayout.Width(60))) { SaveView(name); GUIUtility.ExitGUI(); }
            using (new EditorGUI.DisabledScope(Saved.views.All(v => v.name != modelView.chosen)))
                if (GUILayout.Button(new GUIContent("Delete", "Deletes the saved view shown."), EditorStyles.miniButtonMid, GUILayout.Width(54))
                    && EditorUtility.DisplayDialog("SimuLean", $"Delete the view '{modelView.chosen}'?", "Delete", "Cancel"))
                { Saved.views.RemoveAll(v => v.name == modelView.chosen); told.Say(WriteViews(), MessageType.Error); Choose(AutoView); GUIUtility.ExitGUI(); }
            using (new EditorGUI.DisabledScope(!modelView.isChanged))
                if (GUILayout.Button(new GUIContent("Undo changes", "Back to the view as it was chosen."), EditorStyles.miniButtonMid, GUILayout.Width(90))) { Choose(modelView.chosen); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("Close", EditorStyles.miniButtonRight, GUILayout.Width(50))) customizing = false;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ColumnMenu(ResultsView.Table t)
        {
            var menu = new GenericMenu();
            var known = Shown.Order.Where(k => k.scope == t.scope && !double.IsNaN(Shown.Values[k].mean)).Select(k => k.metric).Distinct();
            foreach (string m in t.columns.Concat(known).Distinct())
            {
                string metric = m;
                string path = ResultMetrics.IsState(m) ? "Time per state/" + m.Substring(ResultMetrics.StatePrefix.Length) : ResultMetrics.IsField(m) ? "Fields/" + m : Head(m);
                menu.AddItem(new GUIContent(path), t.columns.Contains(metric), () =>
                {
                    if (!t.columns.Remove(metric)) t.columns.Add(metric);
                    ChangedView();
                    Repaint();
                });
            }
            menu.ShowAsContext();
        }

        private void SaveView(string name)
        {
            if (name != modelView.chosen && Saved.views.Any(v => v.name == name) && !EditorUtility.DisplayDialog("SimuLean", $"There is a view '{name}' already. Replace it?", "Replace", "Cancel")) return;
            Saved.views.RemoveAll(v => v.name == name);
            Saved.views.Add(view.Copy(name));
            told.Say(WriteViews(), MessageType.Error);
            Choose(name);
        }

        private static string WriteViews()
        {
            try { File.WriteAllText(ViewsFile, JsonUtility.ToJson(Saved, true)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return "Could not save the view: " + e.Message; }
            return null;
        }

        // ── how a statistic is named and written ─────────────────────────────

        private static readonly Dictionary<string, string> Heads = new Dictionary<string, string>
        {
            { ResultMetrics.Input, "In" }, { ResultMetrics.Output, "Out" }, { ResultMetrics.Utilization, "Utilisation" }, { ResultMetrics.RequestWaitAvg, "Wait avg" },
            { ResultMetrics.RequestsWaitingAvg, "Waiting avg" }, { ResultMetrics.TisAvg, "Time in system avg" }, { ResultMetrics.TisP95, "Time in system p95" },
        };

        internal static string Head(string metric)
        {
            if (Heads.TryGetValue(metric, out string head)) return head;
            if (ResultMetrics.IsState(metric)) metric = metric.Substring(ResultMetrics.StatePrefix.Length).ToLowerInvariant();
            else if (metric.StartsWith(ResultMetrics.KpiPrefix, StringComparison.Ordinal)) return metric.Substring(ResultMetrics.KpiPrefix.Length);
            string s = metric.Replace('_', ' ');
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        // outside a table, where "in" says little
        private static string InWords(string metric) => metric == ResultMetrics.Input ? "items in" : metric == ResultMetrics.Output ? "items out" : Head(metric).ToLowerInvariant();

        private static readonly HashSet<string> Times = new HashSet<string>
        {
            ResultMetrics.StayAvg, ResultMetrics.StayStd, ResultMetrics.StayMin, ResultMetrics.StayMax, ResultMetrics.StayP90, ResultMetrics.StayP95,
            ResultMetrics.TisAvg, ResultMetrics.TisStd, ResultMetrics.TisMin, ResultMetrics.TisMax, ResultMetrics.TisP90, ResultMetrics.TisP95,
            ResultMetrics.RequestWaitAvg, ResultMetrics.WaitAvg, ResultMetrics.WaitMax, ResultMetrics.WaitTotal, ResultMetrics.DowntimeTotal,
        };

        private static bool IsShare(string metric) => metric == ResultMetrics.Utilization || metric == ResultMetrics.UtilizationOnShift || ResultMetrics.IsState(metric);

        internal static string Written(string metric, double x) => Number(metric, x, x) + (IsShare(metric) ? " %" : "");

        // with the decimals of the figure it goes with: an interval is not known better than its mean
        private static string Number(string metric, double x, double of)
        {
            double k = IsShare(metric) ? 100 : 1;
            return (x * k).ToString(k > 1 || Math.Abs(of) >= 100 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
        }

        // no "± 0": an interval of zero width (a deterministic model) is noise
        internal static string Written(string metric, (double mean, double half) v)
            => double.IsNaN(v.mean) ? "—" : Number(metric, v.mean, v.mean) + (Interval(metric, v) is string i && i.Length > 0 ? " " + i : "") + (IsShare(metric) ? " %" : "");

        private static string Interval(string metric, (double mean, double half) v)
            => double.IsNaN(v.half) || Number(metric, v.half, v.mean) == "0" ? "" : "± " + Number(metric, v.half, v.mean);

        private string Difference(string scope, string name, string metric)
        {
            if (Reference == null) return "";
            double d = Shown.Mean(scope, name, metric) - Reference.Mean(scope, name, metric);
            if (double.IsNaN(d)) return "";
            string text = Number(metric, d, Shown.Mean(scope, name, metric));
            return text == "0" || text == "-0" ? "=" : d > 0 ? "+" + text : text;
        }

        // ── the figures at the top ───────────────────────────────────────────

        internal static List<(string scope, string name, string metric)> ProposedFigures(ScenarioFigures f)
        {
            var figures = new List<(string, string, string)>();
            // what came out, and how long it took, by the exit that takes most
            var exits = f.Objects.Where(o => o.scope == "element" && IsSink(o.type)).OrderByDescending(o => f.Mean(o.scope, o.name, ResultMetrics.Input)).ToList();
            if (exits.Count > 0)
            {
                figures.Add(("element", exits[0].name, ResultMetrics.Input));
                if (!double.IsNaN(f.Mean("element", exits[0].name, ResultMetrics.TisAvg))) figures.Add(("element", exits[0].name, ResultMetrics.TisAvg));
            }
            // who works most, of the stations and of the teams
            foreach (string scope in new[] { "element", "team" })
            {
                var busiest = f.Objects.Where(o => o.scope == scope && (scope == "team" || !ElementBlank(o.type, ResultMetrics.Utilization)))
                               .Select(o => (o.name, share: f.Mean(scope, o.name, ResultMetrics.Utilization))).Where(o => !double.IsNaN(o.share)).OrderByDescending(o => o.share).FirstOrDefault();
                if (busiest.name != null) figures.Add((scope, busiest.name, ResultMetrics.Utilization));
            }
            return figures;
        }

        // scope|object|statistic, where the object's own name may hold a |
        internal static (string scope, string name, string metric) PinOf(string pin)
        {
            int first = pin.IndexOf('|'), last = pin.LastIndexOf('|');
            return last > first ? (pin.Substring(0, first), pin.Substring(first + 1, last - first - 1), pin.Substring(last + 1)) : ("", "", "");
        }

        // those the user keeps, else those proposed
        private List<(string scope, string name, string metric)> FigureKeys()
        {
            var pins = view.pins.Select(PinOf).Where(Shown.Values.ContainsKey).ToList();
            return pins.Count > 0 ? pins : Shown.Once("proposed", () => ProposedFigures(Shown));
        }

        private void DrawFigures(string unit)
        {
            var f = Shown;
            var keys = FigureKeys();
            int perRow = ResultsWidth < 640 ? 2 : 4;
            for (int i = 0; i < keys.Count; i += perRow)
                SimuLeanGUI.Figures(keys.Skip(i).Take(perRow).Select(k =>
                {
                    var (note, good) = Verdict(k.scope, k.name, k.metric);
                    return ($"{k.name} · {InWords(k.metric)}", Written(k.metric, f.Values[k]) + (Times.Contains(k.metric) && unit != null ? " " + unit : ""), note, good);
                }).ToList(), perRow, Reference != null);
        }

        /// <summary>What the difference from the reference tells: nothing with one run, nothing when it is within the two intervals; else how
        /// much, and whether it is better (null = it is neither: a share of time says nothing by itself).</summary>
        private (string text, bool? good) Verdict(string scope, string name, string metric)
            => Reference == null || !Shown.Values.TryGetValue((scope, name, metric), out var a) || !Reference.Values.TryGetValue((scope, name, metric), out var b) ? ("", null)
             : Compared(metric, a, b, Mathf.Min(Shown.Runs, Reference.Runs));

        internal static (string text, bool? good) Compared(string metric, (double mean, double half) a, (double mean, double half) b, int runs)
        {
            double d = a.mean - b.mean;
            if (double.IsNaN(d)) return ("", null);
            string size = Number(metric, d, a.mean);
            if (size == "0" || size == "-0") return ("no difference", null);
            if (d > 0) size = "+" + size;
            if (IsShare(metric)) size += " points";
            if (runs < 2) return (size + " · one run, not conclusive", null);
            double noise = Math.Sqrt((double.IsNaN(a.half) ? 0 : a.half * a.half) + (double.IsNaN(b.half) ? 0 : b.half * b.half));
            if (Math.Abs(d) <= noise) return ("no clear difference", null);
            bool? good = Times.Contains(metric) ? d < 0 : metric == ResultMetrics.Input || metric == ResultMetrics.Output ? d > 0 : (bool?)null;
            return (size + (good == null ? "" : good.Value ? " · better" : " · worse"), good);
        }

        // ── the table ────────────────────────────────────────────────────────

        private string objectFilter = "", sortScope = "", sortMetric = "";
        private bool sortUp, seriesChosen;
        private static GUIStyle rightLabel, rightHead, rightHeadLine, rightSmall, nameLabel;

        private static void TableStyles()
        {
            if (rightLabel != null) return;
            rightLabel = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Ellipsis };
            rightHead = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.LowerRight, wordWrap = true };
            rightHeadLine = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Ellipsis };
            rightSmall = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            nameLabel = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Ellipsis };
        }

        /// <summary>Rows of one height, of which only those in sight are drawn. They have no controls of their own: a control that comes and goes
        /// with the scroll would take the place of another.</summary>
        private void DrawVisible(int count, float height, Action<int, Rect> draw)
        {
            var all = GUILayoutUtility.GetRect(10, count * height, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Layout) return;
            int first = Mathf.Max(0, Mathf.FloorToInt((scroll.y - all.y) / height)), last = Mathf.Min(count - 1, Mathf.CeilToInt((scroll.y + position.height - all.y) / height));
            for (int i = first; i <= last; i++) draw(i, new Rect(all.x, all.y + i * height, all.width, height));
        }

        private const int RowsShown = 40;
        private bool allRows;

        private void DrawObjects(string unit, float width)
        {
            var f = Shown;
            if (f.Objects.Count == 0) return;
            GroupHeader("By element", "Flow", resCompare.Length > 0 ? $"mean ± interval, and the difference from {resCompare}" : "click a heading to sort and draw it");
            TableStyles();
            objectFilter = EditorGUILayout.TextField(objectFilter, EditorStyles.toolbarSearchField);
            foreach (var t in view.tables) DrawTable(t, unit, width);
        }

        internal static int RowRank(string type, bool stationsFirst)
            => IsSource(type) ? (stationsFirst ? 3 : 0) : IsSink(type) ? 4 : stationsFirst && (ResultMetrics.IsFlowOnly(type) || type != null && type.EndsWith("Queue", StringComparison.Ordinal)) ? 2 : 1;

        /// <summary>What a table of the view has: the columns with any value, its rows in order, and the states of its bars.</summary>
        private (List<string> columns, List<(string scope, string name, string type)> rows, List<string> states) TableOf(ResultsView.Table t, string filter)
        {
            var f = Shown;
            return f.Once(string.Join("|", "table", t.scope, string.Join(",", t.columns), view.stationsFirst, sortScope, sortMetric, sortUp, filter), () =>
            {
                var of = f.Objects.Where(o => o.scope == t.scope).ToList();
                var columns = t.columns.Where(c => of.Any(o => !double.IsNaN(f.Mean(o.scope, o.name, c)))).ToList();
                bool Found(string text) => (text ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                var rows = filter.Length == 0 ? of : of.Where(o => Found(o.name) || Found(o.type)).ToList();
                double Value(string name) { double v = f.Mean(t.scope, name, sortMetric); return double.IsNaN(v) ? double.NegativeInfinity : v; }
                if (sortScope == t.scope && columns.Contains(sortMetric)) rows = (sortUp ? rows.OrderBy(o => Value(o.name)) : rows.OrderByDescending(o => Value(o.name))).ToList();
                else if (t.scope == "element") rows = rows.OrderBy(o => RowRank(o.type, view.stationsFirst)).ToList();
                return (columns, rows, StatesOf(f, t.scope));
            });
        }

        private void DrawTable(ResultsView.Table t, string unit, float width)
        {
            var f = Shown;
            var (columns, list, states) = TableOf(t, objectFilter);
            if (list.Count == 0 || columns.Count == 0) return;
            bool sorted = sortScope == t.scope && columns.Contains(sortMetric);
            float least = width < 440 ? 44f : 50f, names = width < 440 ? 96f : 130f;
            const float gap = 4f;
            float bar = states.Count == 0 ? 0 : Mathf.Min(width * 0.22f, 220f, width - names - columns.Count * (least + gap));
            if (bar < 60f) bar = 0;   // no room for it: the block Time per state has it
            float column = Mathf.Max(least, (width - names - bar) / columns.Count - gap);
            bool twoLines = Reference != null || f.Runs > 1;
            float ColumnX(Rect row, int c) => row.xMax - bar - (columns.Count - c) * (column + gap) + gap;

            var heads = columns.Select(c => new GUIContent((column < 62f && c == ResultMetrics.Utilization ? "Util." : Head(c)) + (Times.Contains(c) && unit != null ? $" ({unit})" : "")
                                                           + (sorted && sortMetric == c ? (sortUp ? " ▲" : " ▼") : ""), c)).ToList();
            var head = GUILayoutUtility.GetRect(10, Mathf.Max(18, heads.Max(h => rightHead.CalcHeight(h, column))), GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(head.x, head.y, ColumnX(head, 0) - head.x - gap, head.height), $"{Head(t.scope)}s ({list.Count})", EditorStyles.miniBoldLabel);
            for (int i = 0; i < columns.Count; i++)
            {
                string c = columns[i];
                if (!GUI.Button(new Rect(ColumnX(head, i), head.y, column, head.height), heads[i], rightHead)) continue;
                sortUp = sorted && sortMetric == c && !sortUp;
                sortScope = statScope = t.scope; sortMetric = statName = c;
            }
            if (bar > 0) GUI.Label(new Rect(head.xMax - bar, head.y, bar, head.height), "   Time per state", EditorStyles.miniBoldLabel);

            var e = Event.current;
            DrawVisible(allRows ? list.Count : Mathf.Min(RowsShown, list.Count), twoLines ? 36 : 26, (n, row) =>
            {
                var o = list[n];
                EditorGUI.DrawRect(new Rect(row.x, row.y, row.width, 1), new Color(0.5f, 0.5f, 0.5f, 0.15f));
                if (seriesChosen && seriesObject == t.scope + " · " + o.name) EditorGUI.DrawRect(row, new Color(0.35f, 0.6f, 0.9f, 0.18f));
                var name = new Rect(row.x, row.y, ColumnX(row, 0) - row.x - gap, row.height);
                GUI.Label(name, new GUIContent(o.name, $"{o.name} ({o.type}) — click: its statistics over time"), nameLabel);
                if (e.type == EventType.MouseDown && e.button == 0 && name.Contains(e.mousePosition)) { seriesObject = t.scope + " · " + o.name; seriesChosen = true; e.Use(); Repaint(); }
                for (int i = 0; i < columns.Count; i++)
                {
                    string c = columns[i];
                    if (t.scope == "element" && ElementBlank(o.type, c) || !f.Values.TryGetValue((t.scope, o.name, c), out var v)) continue;
                    var cell = new Rect(ColumnX(row, i), row.y, column, row.height);
                    string text = Written(c, v);
                    if (!twoLines) GUI.Label(cell, text, rightLabel);
                    else
                    {
                        // the interval stays when there is a difference: it says how much the difference tells
                        string interval = Interval(c, v), d = Difference(t.scope, o.name, c), small = string.Join("  ", new[] { interval, d }.Where(x => x.Length > 0));
                        // no room for both: what changed, else how sure the mean is
                        if (interval.Length > 0 && d.Length > 0 && rightSmall.CalcSize(new GUIContent(small)).x > column) small = d != "=" ? d : interval;
                        GUI.Label(new Rect(cell.x, cell.y + 2, column, small.Length > 0 ? 17 : cell.height - 4), new GUIContent(Written(c, v.mean), text), rightLabel);
                        if (small.Length > 0) GUI.Label(new Rect(cell.x, cell.y + 18, column, 15), new GUIContent(small, text), rightSmall);
                    }
                    if (e.type == EventType.ContextClick && cell.Contains(e.mousePosition)) PinMenu(t.scope, o.name, c);
                }
                if (bar > 0) StateBar(new Rect(row.xMax - bar, row.y, bar, row.height), f, t.scope, o.name, t.scope == "element" && ResultMetrics.IsFlowOnly(o.type) ? null : states);
            });
            if (list.Count > RowsShown && GUILayout.Button(allRows ? $"The first {RowsShown} only" : $"Show all {list.Count}", EditorStyles.miniButton, GUILayout.Width(120))) allRows = !allRows;
            if (bar > 0) StateLegend(SeenStates(t.scope), width);
            EditorGUILayout.Space(10);
        }

        // the states any object of a kind spends time in
        private List<string> SeenStates(string scope)
        {
            var f = Shown;
            return f.Once("seen|" + scope, () => StatesOf(f, scope).Where(m => f.Objects.Any(o => o.scope == scope && f.Mean(scope, o.name, m) >= 0.005)).ToList());
        }

        private static string StateOf(string metric) => metric.Substring(ResultMetrics.StatePrefix.Length);
        private static Color ColourOf(string state) { var (r, g, b) = ChartPalette.ToFloats(ChartPalette.StateColor(state)); return new Color(r, g, b); }

        private static void StateBar(Rect r, ScenarioFigures f, string scope, string name, List<string> states)
        {
            if (states == null) return;   // it does not work on what passes: its states say nothing
            r = new Rect(r.x + 10, r.center.y - 5, r.width - 12, 10);
            float x = r.x;
            var said = new List<string>();
            foreach (string m in states)
            {
                double share = f.Mean(scope, name, m);
                if (double.IsNaN(share) || share <= 0) continue;
                float w = Mathf.Min((float)share * r.width, r.xMax - x);
                EditorGUI.DrawRect(new Rect(x, r.y, w, r.height), ColourOf(StateOf(m)));
                x += w;
                if (share >= 0.005) said.Add($"{Head(m)} {Written(m, share)}");
            }
            GUI.Label(r, new GUIContent("", string.Join("\n", said)));
        }

        private static GUIStyle legendMark;

        private static void StateLegend(List<string> states, float width)
        {
            if (states.Count == 0) return;
            legendMark ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), fontSize = 9 };
            float x = 0;
            Rect row = default;
            for (int i = 0; i < states.Count; i++)
            {
                string state = StateOf(states[i]);
                var text = new GUIContent(Head(states[i]));
                float w = 20 + Mathf.Ceil(EditorStyles.miniLabel.CalcSize(text).x) + 14;   // a style that shortens its text measures it shortened
                if (i == 0 || x + w > width) { row = EditorGUILayout.GetControlRect(false, 18); x = 0; }
                var mark = new Rect(row.x + x, row.y + 2, 14, 14);
                Color c = ColourOf(state);
                EditorGUI.DrawRect(mark, c);
                legendMark.normal.textColor = InspectorPalette.TextOn(c);
                GUI.Label(mark, ChartPalette.StateSymbol(state), legendMark);
                GUI.Label(new Rect(mark.xMax + 5, row.y + 1, w - 20, 16), text, SimuLeanGUI.Dim);
                x += w;
            }
        }

        // ── over time: the scenario shown against the reference, with the values under the pointer ──

        private bool eachRun;
        private string overTimeKey;
        private object overTimeDoc;
        private List<(double t, double v)> overTime, overTimeReference;

        /// <summary>The mean of several runs at each time any of them has (each run holds its last value).</summary>
        internal static List<(double t, double v)> MeanOf(List<List<(double t, double v)>> runs)
        {
            var mean = new List<(double, double)>();
            var at = new int[runs.Count];
            foreach (double time in runs.SelectMany(r => r.Select(p => p.t)).Distinct().OrderBy(x => x))
            {
                double sum = 0;
                int n = 0;
                for (int i = 0; i < runs.Count; i++)
                {
                    var r = runs[i];
                    while (at[i] < r.Count && r[at[i]].t <= time) at[i]++;
                    if (at[i] == 0 || double.IsNaN(r[at[i] - 1].v)) continue;
                    sum += r[at[i] - 1].v;
                    n++;
                }
                if (n > 0) mean.Add((time, sum / n));
            }
            return mean;
        }

        private static double ValueAt(List<(double t, double v)> line, double time)
        {
            // on the line as it is drawn, straight from one point to the next
            for (int i = 0; i < line.Count; i++)
            {
                if (line[i].t < time) continue;
                if (i == 0) return line[0].t > time ? double.NaN : line[0].v;
                var (a, b) = (line[i - 1], line[i]);
                return b.t > a.t ? a.v + (b.v - a.v) * (time - a.t) / (b.t - a.t) : b.v;
            }
            return line.Count > 0 ? line[line.Count - 1].v : double.NaN;
        }

        private void DrawOverTime(List<(string run, List<(double t, double v)> points)> runs, string metric, string unit)
        {
            string key = string.Join("|", seriesObject, metric, Scenario, resCompare);
            if (overTime == null || overTimeKey != key || !ReferenceEquals(overTimeDoc, resultsDoc))
            {
                List<(double, double)> Of(string scenario)
                    => MeanOf(runs.Where(r => scenario.Length == 0 || !resultsDoc.ScenarioOfRun.TryGetValue(r.run, out string s) || s == scenario).Select(r => r.points).ToList());
                overTimeKey = key;
                overTimeDoc = resultsDoc;
                overTime = Of(Scenario);
                overTimeReference = resCompare.Length > 0 ? Of(resCompare) : null;
            }
            var lines = overTimeReference == null ? new[] { overTime } : new[] { overTimeReference, overTime };
            var all = lines.SelectMany(l => l).ToList();
            if (all.Count < 2) { EditorGUILayout.LabelField($"No values of {Scenario} over time: only some scenarios keep them.", EditorStyles.miniLabel); return; }
            double k = IsShare(metric) ? 100 : 1;
            double from = all.Min(p => p.t), to = all.Max(p => p.t), low = Math.Min(0, all.Min(p => p.v) * k), high = all.Max(p => p.v) * k;
            var ticks = ChartRenderer.NiceTicks(low, high > low ? high : low + 1, 4);
            var times = ChartRenderer.NiceTicks(from, to > from ? to : from + 1, 5);
            low = Math.Min(low, ticks.First()); high = Math.Max(high, ticks.Last());
            if (to <= from) to = from + 1;

            var said = EditorGUILayout.GetControlRect(false, 18);
            var r0 = GUILayoutUtility.GetRect(10, Mathf.Clamp(ResultsWidth * 0.35f, 170, 260), GUILayout.ExpandWidth(true));
            var plot = Rect.MinMaxRect(r0.x + 44, r0.y + 6, r0.xMax - 12, r0.yMax - 22);
            float X(double t) => plot.x + (float)((t - from) / (to - from)) * plot.width;
            float Y(double v) => plot.yMax - (float)((v - low) / (high - low)) * plot.height;
            string Say(double v) => double.IsNaN(v) ? "—" : Written(metric, v);
            bool over = plot.Contains(Event.current.mousePosition);
            double now = from + (Event.current.mousePosition.x - plot.x) / plot.width * (to - from);
            string text = over ? $"t = {now:0.#}{(unit != null ? " " + unit : "")} · {(Scenario.Length > 0 ? Scenario : "value")}: {Say(ValueAt(overTime, now))}" + (overTimeReference != null ? $" · {resCompare}: {Say(ValueAt(overTimeReference, now))}" : "")
                               : overTimeReference != null ? $"{Scenario} (solid), {resCompare} (dashed)" : Scenario;
            GUI.Label(said, text, SimuLeanGUI.Dim);
            if (Event.current.type == EventType.MouseMove && r0.Contains(Event.current.mousePosition)) Repaint();
            if (Event.current.type != EventType.Repaint) return;

            Color grid = new Color(0.5f, 0.5f, 0.5f, 0.3f), muted = SimuLeanGUI.Dim.normal.textColor;
            chartRight ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            chartCentre ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter };
            foreach (double v in ticks)
            {
                EditorGUI.DrawRect(new Rect(plot.x, Y(v), plot.width, 1), grid);
                GUI.Label(new Rect(r0.x, Y(v) - 8, 40, 16), ChartRenderer.Format(v, ticks), chartRight);
            }
            foreach (double t in times) if (t >= from && t <= to) GUI.Label(new Rect(X(t) - 40, plot.yMax + 4, 80, 16), ChartRenderer.Format(t, times), chartCentre);
            Vector3[] Points(List<(double t, double v)> l) => l.Select(p => new Vector3(X(p.t), Y(p.v * k))).ToArray();
            var was = Handles.color;
            if (overTimeReference != null && overTimeReference.Count > 1) { Handles.color = muted; Dashed(Points(overTimeReference)); }
            Handles.color = SimuLeanGUI.Accent;
            if (overTime.Count > 1) Handles.DrawAAPolyLine(3f, Points(overTime));
            Handles.color = was;
            if (!over) return;
            EditorGUI.DrawRect(new Rect(Event.current.mousePosition.x, plot.y, 1, plot.height), muted);
            double here = ValueAt(overTime, now) * k;
            if (!double.IsNaN(here)) EditorGUI.DrawRect(new Rect(Event.current.mousePosition.x - 3, Y(here) - 3, 7, 7), SimuLeanGUI.Accent);
        }

        private static GUIStyle chartRight, chartCentre;

        // even dashes along the whole line, however close its points are
        private static void Dashed(Vector3[] line)
        {
            const float dash = 6f, gap = 4f;
            float along = 0;
            for (int i = 1; i < line.Length; i++)
            {
                Vector3 a = line[i - 1], b = line[i];
                float length = Vector3.Distance(a, b), done = 0;
                while (done < length)
                {
                    float phase = along % (dash + gap), step = Mathf.Min((phase < dash ? dash : dash + gap) - phase + 0.01f, length - done);
                    if (phase < dash) Handles.DrawAAPolyLine(2f, Vector3.Lerp(a, b, done / length), Vector3.Lerp(a, b, (done + step) / length));
                    done += step;
                    along += step;
                }
            }
        }

        /// <summary>The share of time each element and team works in the last results of this session, when they are of <paramref name="model"/>:
        /// by kind (<c>element</c>, <c>team</c>) and name, of the first scenario.</summary>
        internal static Dictionary<(string kind, string name), double> LastBusy(string model)
        {
            var busy = new Dictionary<(string, string), double>();
            if (ResultsOutput.Last == null) return busy;
            var doc = Doc(ResultsOutput.Last);
            if (doc.Scenarios.Length == 0 || doc.About("model") != model) return busy;
            var f = doc.Figures(doc.Scenarios[0]);
            foreach (var o in f.Objects)
            {
                double share = f.Mean(o.scope, o.name, ResultMetrics.Utilization);
                if (!double.IsNaN(share) && !(o.scope == "element" && ElementBlank(o.type, ResultMetrics.Utilization))) busy[(o.scope, o.name)] = share;
            }
            return busy;
        }

        private void PinMenu(string scope, string name, string metric)
        {
            string pin = string.Join("|", scope, name, metric);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Keep at the Top"), view.pins.Contains(pin), () =>
            {
                if (!view.pins.Remove(pin)) view.pins.Add(pin);
                ChangedView();
                Repaint();
            });
            menu.ShowAsContext();
            Event.current.Use();
        }

        // ── what no other block shows ────────────────────────────────────────

        private const int OtherShown = 200;
        private bool otherOpen;
        private string otherFilter = "";

        /// <summary>Every statistic that the table does not show, so that what a module measures is there with nothing to declare here.</summary>
        internal static List<(string scope, string name, string metric)> OtherFigures(ScenarioFigures f, ResultsView view)
        {
            var shown = new HashSet<(string, string)>(view.tables.SelectMany(t => t.columns.Select(c => (t.scope, c))));
            return f.Order.Where(k => !ResultMetrics.IsState(k.metric) && !double.IsNaN(f.Values[k].mean) && !shown.Contains((k.scope, k.metric))).ToList();
        }

        private List<(string scope, string name, string metric)> Others()
            => Shown.Once("other|" + string.Join("|", view.tables.Select(t => t.scope + ":" + string.Join(",", t.columns))), () => OtherFigures(Shown, view));

        private void DrawOther()
        {
            var others = Others();
            if (others.Count == 0) return;
            GroupHeader("Other measures", "Logic", $"{others.Count}");
            otherOpen = EditorGUILayout.Foldout(otherOpen, "Every other statistic of these results", true);
            if (!otherOpen) return;
            otherFilter = EditorGUILayout.TextField(otherFilter, EditorStyles.toolbarSearchField);
            var words = otherFilter.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var found = others.Where(k => words.All(w => $"{k.scope} {k.name} {k.metric} {Head(k.metric)}".IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            foreach (var k in found.Take(OtherShown))
            {
                var r = EditorGUILayout.GetControlRect();
                GUI.Label(new Rect(r.x, r.y, r.width * 0.4f, r.height), new GUIContent(k.name, k.scope));
                GUI.Label(new Rect(r.x + r.width * 0.4f, r.y, r.width * 0.35f, r.height), new GUIContent(Head(k.metric), k.metric));
                GUI.Label(new Rect(r.x + r.width * 0.75f, r.y, r.width * 0.25f, r.height), Written(k.metric, Shown.Values[k]) + (Reference != null ? "   " + Difference(k.scope, k.name, k.metric) : ""));
                if (Event.current.type == EventType.ContextClick && r.Contains(Event.current.mousePosition)) PinMenu(k.scope, k.name, k.metric);
            }
            if (found.Count > OtherShown) EditorGUILayout.LabelField($"… {found.Count - OtherShown} more: type a word of what you look for.", EditorStyles.miniLabel);
        }
    }
}
