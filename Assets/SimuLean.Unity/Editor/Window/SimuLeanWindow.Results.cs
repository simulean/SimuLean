using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Results tab: charts of a result set — the last one produced in the session (an experiment, an
    /// optimisation, a run: <see cref="ResultsOutput.Last"/>) or a <c>.json</c> export opened from disk (the stable
    /// format, <see cref="ResultSet.FormatVersion"/>). Works on the set's long tables only, so a live set and a file
    /// draw the same. One scenario, and one to compare it with, are chosen for the whole tab; which blocks are drawn and
    /// in which order is a <see cref="ResultsView"/>.
    /// </summary>
    public partial class SimuLeanWindow
    {
        /// <summary>The tables of a result set being shown.</summary>
        internal sealed class ResultsDoc
        {
            public string Title;
            public ResultSet Set;                       // when live (exportable)
            public IReadOnlyDictionary<string, ResultTable> Tables = new Dictionary<string, ResultTable>();
            public ResultTable Table(string name) => Tables.TryGetValue(name, out var t) ? t : null;

            private Dictionary<string, string> meta;
            /// <summary>A line of the metadata ("" = it has none).</summary>
            public string About(string key)
            {
                if (meta == null)
                {
                    meta = new Dictionary<string, string>();
                    if (Table("metadata") is ResultTable t) foreach (var r in Rows(t)) if (!meta.ContainsKey(S(r, "key"))) meta[S(r, "key")] = S(r, "value");
                }
                return meta.TryGetValue(key, out string v) ? v : "";
            }

            /// <summary>The confidence level of its intervals.</summary>
            public double Confidence => double.TryParse(About("confidence"), NumberStyles.Float, CultureInfo.InvariantCulture, out double c) ? c : 0.95;
            /// <summary>The model's time unit, or null when it was not kept.</summary>
            public string TimeUnit => UnitSeconds > 0 ? ResultMetrics.TimeUnitName(UnitSeconds) : null;
            /// <summary>Seconds in a unit of time of the model; 0 when the results do not say.</summary>
            public double UnitSeconds => double.TryParse(About("time_unit_seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double us) && us > 0 ? us : 0;

            private List<(string name, string made)> layouts;
            /// <summary>The layouts its runs were of.</summary>
            public List<(string name, string made)> Layouts => layouts ??= Table("metadata") is ResultTable t
                ? Rows(t).Where(r => S(r, "key").StartsWith(SimuLean.Optimization.Study.LayoutKey, StringComparison.Ordinal))
                         .Select(r => (S(r, "key").Substring(SimuLean.Optimization.Study.LayoutKey.Length), S(r, "value"))).ToList()
                : new List<(string, string)>();

            private string[] metrics;
            /// <summary>The metrics the user defined.</summary>
            public string[] Metrics => metrics ??= Table("metric_summary") is ResultTable t ? Distinct(t, "metric") : Array.Empty<string>();

            private string[] scenarios;
            /// <summary>The scenarios of the statistics, in their order.</summary>
            public string[] Scenarios => scenarios ??= Table("summary") is ResultTable t ? Distinct(t, "scenario") : Array.Empty<string>();

            private readonly Dictionary<string, ScenarioFigures> figures = new Dictionary<string, ScenarioFigures>();
            /// <summary>The statistics of a scenario, read once: the table can hold many rows and the tab is drawn often.</summary>
            public ScenarioFigures Figures(string scenario)
            {
                if (!figures.TryGetValue(scenario, out var f)) figures[scenario] = f = Table("summary") is ResultTable t ? ScenarioFigures.Of(t, scenario) : new ScenarioFigures();
                return f;
            }

            private Dictionary<string, string> scenarioOfRun;
            /// <summary>The scenario of each run of the series.</summary>
            public Dictionary<string, string> ScenarioOfRun
            {
                get
                {
                    if (scenarioOfRun != null) return scenarioOfRun;
                    scenarioOfRun = new Dictionary<string, string>();
                    if (!(Table("series") is ResultTable t)) return scenarioOfRun;
                    int cRun = Col(t, "run"), cScenario = Col(t, "scenario");
                    if (cRun >= 0 && cScenario >= 0) foreach (var r in t.Rows) scenarioOfRun[Str(r[cRun])] = Str(r[cScenario]);
                    return scenarioOfRun;
                }
            }

            private (string[] scopes, string[] scenarios, Dictionary<string, string[]> replications)? timeline;
            /// <summary>What the timeline is of, read once: it has a row for each state of each element.</summary>
            public (string[] scopes, string[] scenarios, Dictionary<string, string[]> replications) Timeline
            {
                get
                {
                    if (timeline != null) return timeline.Value;
                    var t = Table("timeline");
                    var scopes = new List<string>();
                    var reps = new Dictionary<string, List<string>>();
                    if (t != null)
                    {
                        int cScope = Col(t, "scope"), cScenario = Col(t, "scenario"), cRep = Col(t, "replication");
                        foreach (var r in t.Rows)
                        {
                            string scope = Str(r[cScope]), scenario = Str(r[cScenario]), rep = Str(r[cRep]);
                            if (!scopes.Contains(scope)) scopes.Add(scope);
                            if (!reps.TryGetValue(scenario, out var list)) reps[scenario] = list = new List<string>();
                            if (!list.Contains(rep)) list.Add(rep);
                        }
                    }
                    timeline = (scopes.ToArray(), reps.Keys.ToArray(), reps.ToDictionary(k => k.Key, k => k.Value.ToArray()));
                    return timeline.Value;
                }
            }

            private string proposed;
            /// <summary>The view for what these results are of.</summary>
            public string Proposed => proposed ??= ProposeView(Scenarios.Length > 0 ? Figures(Scenarios[0]) : null);

            // the series indexed once (object → statistic → one line per run): the table can hold many rows
            private Dictionary<string, Dictionary<string, List<(string run, List<(double t, double v)> points)>>> series;
            public Dictionary<string, Dictionary<string, List<(string run, List<(double t, double v)> points)>>> Series
            {
                get
                {
                    if (series != null) return series;
                    series = new Dictionary<string, Dictionary<string, List<(string, List<(double, double)>)>>>();
                    var t = Table("series");
                    if (t == null) return series;
                    int cRun = Col(t, "run"), cScope = Col(t, "scope"), cName = Col(t, "name"), cMetric = Col(t, "metric"), cTime = Col(t, "time"), cValue = Col(t, "value");
                    var lines = new Dictionary<(string, string, string), List<(double, double)>>();
                    foreach (var r in t.Rows)
                    {
                        string obj = Str(r[cScope]) + " · " + Str(r[cName]), metric = Str(r[cMetric]), run = Str(r[cRun]);
                        if (!lines.TryGetValue((obj, metric, run), out var pts))
                        {
                            lines[(obj, metric, run)] = pts = new List<(double, double)>();
                            if (!series.TryGetValue(obj, out var byMetric)) series[obj] = byMetric = new Dictionary<string, List<(string, List<(double, double)>)>>();
                            if (!byMetric.TryGetValue(metric, out var runs)) byMetric[metric] = runs = new List<(string, List<(double, double)>)>();
                            runs.Add((run, pts));
                        }
                        pts.Add((Num(r[cTime]), Num(r[cValue])));
                    }
                    return series;
                }
            }
        }

        private ResultsDoc resultsDoc;
        private bool followLatest = true;
        private int resMetric, resScenario, resStateScope;
        private string statScope = "", statName = "", seriesObject = "", seriesMetric = "";

        /// <summary>Opens the window on the Results tab showing <paramref name="set"/> (null: the latest).</summary>
        public static void OpenResults(ResultSet set)
        {
            Open(TabIndex("Results"));
            var w = GetWindow<SimuLeanWindow>();
            if (set == null) w.followLatest = true;
            else { w.resultsDoc = Doc(set); w.followLatest = ReferenceEquals(set, ResultsOutput.Last); }
            w.Repaint();
        }

        /// <summary>Shows a <c>.json</c> export, <paramref name="down"/> points down.</summary>
        internal void ShowFile(string path, float down = 0) { resultsDoc = LoadJson(path); followLatest = false; scroll.y = down; }

        private static ResultsDoc Doc(ResultSet set)
        {
            return new ResultsDoc { Title = set.Name, Set = set, Tables = set.TablesOnDemand() };
        }

        internal static ResultsDoc LoadJson(string path)
        {
            if (!(MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string, object> root) || !(root.TryGetValue("tables", out object t) && t is Dictionary<string, object> tables))
                throw new FormatException("Not a SimuLean results file (no \"tables\").");
            var read = new Dictionary<string, ResultTable>();
            foreach (var kv in tables)
            {
                var rows = kv.Value as List<object>;
                if (rows == null || rows.Count == 0 || !(rows[0] is Dictionary<string, object> first)) continue;
                var columns = first.Keys.ToArray();
                var table = new ResultTable(kv.Key, columns);
                foreach (var r in rows.OfType<Dictionary<string, object>>())
                    table.Add(columns.Select(c => r.TryGetValue(c, out object v) ? v : null).ToArray());
                read[kv.Key] = table;
            }
            return new ResultsDoc { Title = Path.GetFileNameWithoutExtension(path), Tables = read };
        }

        private void DrawResults()
        {
            var latest = ResultsOutput.Last;
            if (followLatest && latest != null && (resultsDoc == null || !ReferenceEquals(resultsDoc.Set, latest))) resultsDoc = Doc(latest);

            EditorGUILayout.BeginHorizontal();
            bool follow = GUILayout.Toggle(followLatest, new GUIContent("Latest", "Show the last results produced in this session (experiment, optimisation, run)."), EditorStyles.miniButtonLeft);
            if (follow != followLatest) { followLatest = follow; if (follow && latest != null) resultsDoc = Doc(latest); }
            if (GUILayout.Button(new GUIContent("Open…", "A .json export (results folder)."), EditorStyles.miniButtonMid))
            {
                string path = EditorUtility.OpenFilePanel("Open results", ResultsOutput.Folder(ResultsOutput.ProjectRoot), "json");
                if (!string.IsNullOrEmpty(path))
                {
                    try { resultsDoc = LoadJson(path); followLatest = false; told.Clear(); }
                    catch (Exception e) { told.Say("Could not read the file: " + e.Message, MessageType.Error); }
                }
                GUIUtility.ExitGUI();   // the file dialog has ended this event's layout
            }
            GUI.enabled = resultsDoc != null;
            told.ExportButton(resultsDoc?.Set, EditorStyles.miniButtonMid, menu => menu.AddItem(new GUIContent("Tables for LaTeX (.tex)…"), false, SaveTex),
                              menu => menu.AddItem(new GUIContent("Report of this view: a web page to send or print (.html)…"), false, SaveReport));
            GUI.enabled = resultsDoc?.Set != null && resultsDoc.Set.StoreId == 0 && resultsDoc.Set.Source != "comparison";
            if (GUILayout.Button(new GUIContent(resultsDoc?.Set != null && resultsDoc.Set.StoreId > 0 ? $"Saved #{resultsDoc.Set.StoreId}" : "Save",
                                                "Keeps these results in the project database (SQLite), to open or compare them later: Stored lists them. " +
                                                "The Settings tab can have every experiment and optimisation kept when it ends."), EditorStyles.miniButtonMid))
            {
                try { ResultsOutput.Save(resultsDoc.Set, ResultsOutput.ProjectRoot); }
                catch (Exception e) { told.Say("Could not save the results: " + e.Message, MessageType.Error); }
            }
            GUI.enabled = true;
            showStored = GUILayout.Toggle(showStored, new GUIContent("Stored", "The results kept in the project database: open, rename, delete, compare."), EditorStyles.miniButtonMid);
            if (GUILayout.Button(new GUIContent("Folder", "Opens the results folder (the open model's own, when the scene is one of your models)."), EditorStyles.miniButtonRight))
            {
                string folder = ResultsOutput.Folder(ResultsOutput.ProjectRoot, UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                Directory.CreateDirectory(folder);
                EditorUtility.RevealInFinder(folder);
            }
            EditorGUILayout.EndHorizontal();
            if (showStored) DrawStored();

            if (resultsDoc == null)
            {
                EditorGUILayout.HelpBox("No results yet: run an experiment or an optimisation (Experiments tab), Run Headless on the clock, " +
                                        "or finish a run in Play mode — or open a .json export or a stored set (Stored).", MessageType.Info);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            double conf = resultsDoc.Confidence;
            EditorGUILayout.LabelField(resultsDoc.Title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(Headline(), EditorStyles.wordWrappedMiniLabel);
            DrawResultLayouts();

            TakeView();
            // with room, the scenarios are a list at the side, each a click away
            sideList = resultsDoc.Scenarios.Length > 1 && BodyWidth >= 760;
            if (sideList)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.BeginHorizontal();
                DrawScenarioList();
                GUILayout.Space(16);
                EditorGUILayout.BeginVertical();
            }
            DrawSelection();
            DrawCustomize();
            string unit = resultsDoc.TimeUnit;
            if (resultsDoc.Scenarios.Length > 0) EditorGUILayout.LabelField(RunLine(), EditorStyles.miniLabel);
            if (view.blocks.Contains(ResultsView.Search)) DrawAlgorithms();   // what a comparison was run for goes first
            for (int i = 0; i < view.blocks.Count; i++)
            {
                // the table and the chart of its column side by side, where there is room for both
                bool beside = ResultsWidth >= 960 && view.blocks[i] == ResultsView.Objects && i + 1 < view.blocks.Count && view.blocks[i + 1] == ResultsView.Statistic;
                if (beside)
                {
                    float half = (ResultsWidth - 40) / 2;
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.BeginVertical(GUILayout.Width(half));
                    DrawObjects(unit, half);
                    EditorGUILayout.EndVertical();
                    GUILayout.Space(16);
                    EditorGUILayout.BeginVertical();
                    DrawStatisticChart(conf);
                    EditorGUILayout.EndVertical();
                    EditorGUILayout.EndHorizontal();
                    i++;
                }
                else DrawBlock(view.blocks[i], conf, unit);
            }
            if (sideList) { EditorGUILayout.EndVertical(); EditorGUILayout.EndHorizontal(); }
            EditorGUILayout.EndScrollView();
        }

        // what the results are of
        private string Headline() => $"{resultsDoc.About("source")} · model {resultsDoc.About("model")} · {resultsDoc.About("runs")} run(s){Simulated()} · {resultsDoc.About("created")} · intervals {resultsDoc.Confidence * 100:0.#} %";

        // how long the runs simulated: the scenarios may differ (a run can end when its work does)
        private string Simulated()
        {
            var ends = resultsDoc.Scenarios.Select(s => resultsDoc.Figures(s).Mean("model", "model", ResultMetrics.EndTime)).Where(t => !double.IsNaN(t)).ToList();
            if (ends.Count == 0) return "";
            string Of(double t) => resultsDoc.UnitSeconds > 0 ? SimuLeanGUI.Duration(t, resultsDoc.UnitSeconds) : SimuLeanGUI.Format(t);
            return ends.Max() == ends.Min() ? $", each simulating {Of(ends[0])}" : $", simulating from {Of(ends.Min())} to {Of(ends.Max())}";
        }

        // how the scenario shown was run
        private string RunLine()
        {
            double span = Shown.Mean("model", "model", ResultMetrics.Makespan);
            return $"Times in {resultsDoc.TimeUnit ?? "the model's unit, not kept"} · run to t = {Written(ResultMetrics.EndTime, (Shown.Mean("model", "model", ResultMetrics.EndTime), double.NaN))}"
                   + (double.IsNaN(span) ? "" : $" · makespan {Written(ResultMetrics.Makespan, span)}")
                   + (Shown.Runs > 1 ? $" · mean ± {resultsDoc.Confidence * 100:0.#} % CI of {Shown.Runs} runs" : " · one run");
        }

        private void DrawBlock(string block, double conf, string unit)
        {
            switch (block)
            {
                case ResultsView.Figures: DrawFigures(unit); break;
                case ResultsView.Metrics: DrawMetricChart(conf); break;
                case ResultsView.Search: DrawSearch(); break;
                case ResultsView.Objects: DrawObjects(unit, ResultsWidth - 16); break;
                case ResultsView.Statistic: DrawStatisticChart(conf); break;
                case ResultsView.States: DrawStateChart(); break;
                case ResultsView.Series: DrawSeriesChart(unit); break;
                case ResultsView.Timeline: DrawTimelineChart(); break;
                case ResultsView.Other: DrawOther(); break;
                case ResultsView.Charts: DrawChartDefinitions(); break;
            }
        }

        // ── the layouts the results are of ──
        private static string layoutsCheckedFor;
        private static List<string> layoutsChecked;

        private void DrawResultLayouts()
        {
            var ran = resultsDoc.Layouts;
            if (ran.Count == 0) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string set = resultsDoc.About("name") + "|" + scene.path;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Layouts: " + string.Join(", ", ran.Select(l => l.name)), EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(resultsDoc.About("model") != scene.name || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(new GUIContent("Changed since?", "Makes each layout again and says which give another model than the one of these results (some seconds each; the scene must be the results' model)."),
                                     EditorStyles.miniButton, GUILayout.Width(110)))
                {
                    string root = resultsDoc.About(SimuLean.Optimization.Study.ModelRootKey);
                    LayoutActions.Later("Making the layouts again…", () =>
                    {
                        if (!LayoutActions.AtTheBase()) return;
                        layoutsChecked = LayoutExperiments.ChangedSince(ran, root);
                        layoutsCheckedFor = set;
                    });
                }
            EditorGUILayout.EndHorizontal();
            if (layoutsCheckedFor == set) EditorGUILayout.HelpBox(string.Join("\n", layoutsChecked), MessageType.Info);
        }

        // sources create (only "out" applies), sinks absorb (only "in"); the other flow-only elements have no utilisation
        private static bool IsSource(string type) => type != null && type.EndsWith("Source", StringComparison.Ordinal);
        private static bool IsSink(string type) => type == "Sink";
        internal static bool ElementBlank(string type, string metric)
        {
            if (IsSource(type)) return metric != ResultMetrics.Output;
            if (IsSink(type)) return metric != ResultMetrics.Input;
            return metric == ResultMetrics.Utilization && ResultMetrics.IsFlowOnly(type);
        }

        // ── the user's metrics per scenario, with their confidence intervals ──
        private void DrawMetricChart(double conf)
        {
            var metrics = resultsDoc.Metrics;
            if (metrics.Length == 0) return;
            GroupHeader("Metrics by scenario", "Experiments", $"mean ± {conf * 100:0.#} % CI");
            resMetric = Mathf.Clamp(EditorGUILayout.Popup("Metric", resMetric, metrics.Select(m => m.Replace('/', '∕')).ToArray()), 0, metrics.Length - 1);
            SimuLeanGUI.WholeText(ValueRect(), metrics[resMetric]);
            DrawQuery("metric", MetricQuery(metrics[resMetric], conf));
        }

        private static ChartQuery MetricQuery(string metric, double conf) => new ChartQuery
        {
            Kind = ChartKind.Bar, GroupBy = ChartGroup.Scenario, Confidence = conf, ValueLabels = true, Y = new ChartValue(ChartSource.Metric, metric),
        };

        // ── one statistic of every object of a kind ───────────────────────────
        private void DrawStatisticChart(double conf)
        {
            var scopes = StatisticKinds(Shown);
            if (scopes.Length == 0) return;
            GroupHeader("Statistics by object", "Flow", "mean over the replications ± CI");
            statScope = Pick("Kind", statScope, scopes);
            statName = Pick("Statistic", statName, StatisticsOf(Shown, statScope, statName));
            DrawQuery("statistic", StatisticQuery(statScope, statName, conf, out string left));
            if (left != null) EditorGUILayout.LabelField(left, SimuLeanGUI.Dim);
        }

        // the model's own figures are at the top
        private static string[] StatisticKinds(ScenarioFigures f)
            => f.Once("kinds", () => f.Order.Where(k => k.scope != "model" && !ResultMetrics.IsState(k.metric)).Select(k => k.scope).Distinct().ToArray());

        private static string[] StatisticsOf(ScenarioFigures f, string scope, string chosen)
        {
            var stats = f.Once("statistics|" + scope, () => f.Order.Where(k => k.scope == scope && !ResultMetrics.IsState(k.metric)).Select(k => k.metric).Distinct().ToArray());
            // a share of time chosen in the table is drawn too, though the list leaves the states to their own chart
            return ResultMetrics.IsState(chosen) && f.Once("states|" + scope, () => StatesOf(f, scope)).Contains(chosen) ? stats.Append(chosen).ToArray() : stats;
        }

        /// <summary>The objects a chart has room for: with more, those with the highest value.</summary>
        internal const int ChartShown = 40;

        // the names a chart keeps, as patterns ("" = all of them), and what is said of those it leaves out
        private static (string patterns, string left) MostOf(ScenarioFigures f, string scope, List<string> names, string metric, bool all)
        {
            if (names.Count <= ChartShown) return (all || names.Count == 0 ? "" : string.Join(";", names.Select(ChartQuestions.AsPattern)), null);
            var most = new HashSet<string>(names.OrderByDescending(n => f.Mean(scope, n, metric) is double v && double.IsNaN(v) ? double.NegativeInfinity : v).Take(ChartShown));
            return (string.Join(";", names.Where(most.Contains).Select(ChartQuestions.AsPattern)), $"The {ChartShown} with the highest {Head(metric).ToLowerInvariant()}, of {names.Count}. The table has them all.");
        }

        private ChartQuery StatisticQuery(string scope, string statistic, double conf, out string left)
        {
            var f = Shown;
            string objects;
            (objects, left) = f.Once("drawn|" + scope + "|" + statistic, () =>
            {
                var has = f.Objects.Where(o => o.scope == scope && f.Values.ContainsKey((scope, o.name, statistic))).ToList();
                // of the elements, those the statistic applies to (no "input" of a source)
                var apply = has.Where(o => scope != "element" || !ElementBlank(o.type, statistic)).Select(o => o.name).ToList();
                return MostOf(f, scope, apply, statistic, scope != "element");
            });
            return new ChartQuery
            {
                Kind = ChartKind.Bar, GroupBy = ChartGroup.Object, Confidence = conf, ValueLabels = true, Scenarios = ChartQuestions.AsPattern(Scenario) + (resCompare.Length > 0 ? ";" + ChartQuestions.AsPattern(resCompare) : ""),
                Title = $"{Head(statistic)} by {scope}" + (resScenarios.Length > 1 ? $" · {Scenario}" + (resCompare.Length > 0 ? $" against {resCompare}" : "") : ""),
                Y = new ChartValue(ChartSource.Statistic, statistic, scope, objects),
            };
        }

        // a / in a name would open a submenu
        private static string[] InMenu(string[] names) => Array.ConvertAll(names, n => n.Replace('/', '∕'));

        private static string Pick(string label, string now, string[] options)
        {
            string chosen = options[Mathf.Clamp(EditorGUILayout.Popup(label, Mathf.Max(0, Array.IndexOf(options, now)), InMenu(options)), 0, options.Length - 1)];
            SimuLeanGUI.WholeText(ValueRect(), chosen);
            return chosen;
        }

        // where the value of the last field is, beside its name
        private static Rect ValueRect()
        {
            var r = GUILayoutUtility.GetLastRect();
            r.xMin += EditorGUIUtility.labelWidth;
            return r;
        }

        // ── share of time per state (elements, slots, resources) ──────────────
        private void DrawStateChart()
        {
            if (resultsDoc.Scenarios.Length == 0) return;
            var scopes = StateKinds(Shown);
            if (scopes.Length == 0) return;
            GroupHeader("Time per state", "Resources", resultsDoc.Scenarios.Length > 1 ? Scenario : "mean share of time");
            resStateScope = Mathf.Clamp(EditorGUILayout.Popup("Kind", resStateScope, scopes), 0, scopes.Length - 1);
            DrawQuery("states", StatesQuery(scopes[resStateScope], out string left));
            if (left != null) EditorGUILayout.LabelField(left, SimuLeanGUI.Dim);
        }

        private static string[] StateKinds(ScenarioFigures f)
            => f.Once("state kinds", () => f.Order.Where(k => ResultMetrics.IsState(k.metric)).Select(k => k.scope).Distinct().ToArray());

        // the states of a kind of object, in the order they are drawn
        private static List<string> StatesOf(ScenarioFigures f, string scope)
            => f.Order.Where(k => k.scope == scope && ResultMetrics.IsState(k.metric)).Select(k => k.metric).Distinct().OrderBy(m => ChartPalette.StateRank(StateOf(m))).ToList();

        private ChartQuery StatesQuery(string scope, out string left)
        {
            var f = Shown;
            string objects;
            (objects, left) = f.Once("states drawn|" + scope, () =>
            {
                // of the elements, those that work on their items (a sink "processes" its whole run, a buffer idles)
                var working = f.Objects.Where(o => o.scope == scope && (scope != "element" || !ResultMetrics.IsFlowOnly(o.type))).Select(o => o.name).ToList();
                return MostOf(f, scope, working, ResultMetrics.Utilization, scope != "element");
            });
            return new ChartQuery
            {
                Kind = ChartKind.States, Scenarios = ChartQuestions.AsPattern(Scenario),
                Title = $"Time per state of {scope} objects" + (resultsDoc.Scenarios.Length > 1 ? $" · {Scenario}" : ""),
                Y = new ChartValue(ChartSource.Statistic, "", scope, objects),
            };
        }

        // ── the search of an optimisation: how it went, and what it tried ─────
        private const int CandidatesShown = 10;
        private bool allCandidates;

        private void DrawSearch()
        {
            var (columns, rows) = Candidates();
            if (rows.Count == 0) return;
            GroupHeader(SeveralAlgorithms ? "The best search" : "The search", "Experiments", rows.Count == 1 ? "1 candidate" : $"{rows.Count} candidates");
            if (SearchTold() is string told) EditorGUILayout.HelpBox(told, MessageType.Info);
            if (resultsDoc.Table("history")?.RowCount > 1) DrawChartRect("search", SearchChart, "search", 0);
            int shown = allCandidates ? rows.Count : Mathf.Min(CandidatesShown, rows.Count);
            float w = Mathf.Max(50, (ResultsWidth - 16) / columns.Count);
            TableStyles();
            var head = EditorGUILayout.GetControlRect(false, 18);
            for (int c = 0; c < columns.Count; c++) GUI.Label(new Rect(head.x + c * w, head.y, w - 6, 18), new GUIContent(columns[c], columns[c]), rightHeadLine);
            DrawVisible(shown, 20, (i, r) =>
            {
                for (int c = 0; c < columns.Count; c++) GUI.Label(new Rect(r.x + c * w, r.y, w - 6, r.height), new GUIContent(rows[i][c], rows[i][c]), rightLabel);
            });
            if (rows.Count > CandidatesShown && GUILayout.Button(allCandidates ? $"The best {CandidatesShown} only" : $"Show all {rows.Count}", EditorStyles.miniButton, GUILayout.Width(120))) allCandidates = !allCandidates;
        }

        // ── the algorithms of a comparison ───────────────────────────────────

        private bool SeveralAlgorithms => resultsDoc.Table(SimuLean.Optimization.AlgorithmComparison.SummaryTable)?.RowCount > 1;

        private void DrawAlgorithms()
        {
            if (!SeveralAlgorithms) return;
            var (heads, rows) = AlgorithmRows();
            GroupHeader("The algorithms", "Experiments", resultsDoc.About("compared"));
            DrawChartRect("algorithms", AlgorithmsChart, "algorithms", 0);
            TableStyles();
            float w = Mathf.Max(50, (ResultsWidth - 16) / (heads.Count + 1));   // the name takes two
            Rect Cell(Rect r, int c) => c == 0 ? new Rect(r.x, r.y, 2 * w - 6, r.height) : new Rect(r.x + (c + 1) * w, r.y, w - 6, r.height);
            var head = EditorGUILayout.GetControlRect(false, 18);
            for (int c = 0; c < heads.Count; c++) GUI.Label(Cell(head, c), new GUIContent(heads[c].name, heads[c].tip), c == 0 ? EditorStyles.miniBoldLabel : rightHeadLine);
            foreach (var row in rows)
            {
                var r = EditorGUILayout.GetControlRect(false, 18);
                for (int c = 0; c < row.Length; c++) GUI.Label(Cell(r, c), new GUIContent(row[c], row[c]), c == 0 ? EditorStyles.label : rightLabel);
            }
            EditorGUILayout.LabelField(AlgorithmsTold(), EditorStyles.wordWrappedMiniLabel);
        }

        private (List<(string name, string tip)> heads, List<string[]> rows) AlgorithmRows()
        {
            var t = resultsDoc.Table(SimuLean.Optimization.AlgorithmComparison.SummaryTable);
            var heads = new List<(string, string)>
            {
                ("Algorithm", ""), ("Mean", "The best fitness of each search, on average: what to expect of the algorithm in this problem."), ("Best", "The best fitness of its best search."),
                ("Worst", "The best fitness of its worst search."), ("Found at", "The candidate at which a search found its best, on average: the earlier, the fewer runs it needs."),
                ("Candidates", "Those each search simulated, on average."), ("Seconds", "What a search took, on average."),
            };
            string Number((ResultTable, object[]) r, string c) => D(r, c) is double v && !double.IsNaN(v) ? v.ToString("G5", CultureInfo.InvariantCulture) : "–";
            var rows = Rows(t).Select(r => new[]
            {
                S(r, "algorithm"), Number(r, "mean_best"), Number(r, "best"), Number(r, "worst"), Number(r, "evaluations_to_best"), Number(r, "evaluations"), Number(r, "elapsed_s"),
            }).ToList();
            return (heads, rows);
        }

        private string AlgorithmsTold()
        {
            var t = resultsDoc.Table(SimuLean.Optimization.AlgorithmComparison.SummaryTable);
            var rows = Rows(t).ToList();
            double first = D(rows[0], "mean_best"), sign = Least ? -1 : 1;
            // the worst search of the first against the best of the others: no search of theirs did as well
            bool clear = rows.Skip(1).All(r => double.IsNaN(D(r, "best")) || sign * D(rows[0], "worst") > sign * D(r, "best"));
            var alike = rows.Where(r => D(r, "mean_best") == first).Select(r => S(r, "algorithm")).ToList();
            int each = rows.Max(r => (int)D(r, "searches"));
            return (alike.Count > 1 ? $"{string.Join(", ", alike)} did equally well on average: of these, the one that finds it with fewer candidates is the better choice. "
                  : clear && each > 1 ? $"{S(rows[0], "algorithm")} did better in every search than any search of the others. "
                  : $"{S(rows[0], "algorithm")} did best on average, but not in every search: more searches of each would say it with more certainty. ")
                 + "It holds for this problem and this number of candidates.";
        }

        private ChartData AlgorithmsChart()
        {
            // the distance and not the fitness: on an axis from 0, algorithms that end close to each other would be one line
            var ends = Rows(resultsDoc.Table(SimuLean.Optimization.AlgorithmComparison.SummaryTable)).Select(r => D(r, "best")).Where(v => !double.IsNaN(v)).ToList();
            double best = ends.Count == 0 ? double.NaN : Least ? ends.Min() : ends.Max();
            var data = new ChartData { Kind = ChartKind.Line, Title = "How far each algorithm is from the best found", Subtitle = $"mean of its searches; 0 is the best fitness of all, {SimuLeanGUI.Format(best)}", XLabel = "candidates simulated", YLabel = "fitness it lacks" };
            foreach (var g in Rows(resultsDoc.Table(SimuLean.Optimization.AlgorithmComparison.HistoryTable)).GroupBy(r => S(r, "algorithm")))
            {
                var line = new ChartSeries { Name = g.Key };
                // a step where it improves: in between, the best is the one there was
                double at = double.NaN;
                foreach (var r in g)
                {
                    double x = D(r, "evaluations"), y = Math.Abs(D(r, "mean_best") - best);
                    if (!double.IsNaN(at) && at != y) line.Points.Add((x, at));
                    line.Points.Add((x, y));
                    at = y;
                }
                data.Series.Add(line);
            }
            if (data.Series.Count == 0) data.Message = "No candidate gave a fitness.";
            return data;
        }

        // the candidates from the best to the worst, as written
        private (List<string> columns, List<string[]> rows) Candidates()
        {
            if (candidates.of == resultsDoc && candidates.rows != null) return (candidates.columns, candidates.rows);
            var t = resultsDoc.Table("candidates");
            var columns = new List<string>();
            var rows = new List<string[]>();
            if (t != null && t.RowCount > 0)
            {
                bool failed = Rows(t).Any(r => S(r, "error").Length > 0);
                columns = t.Columns.Where(c => c != "iteration" && (c != "error" || failed)).ToList();
                var at = columns.Select(c => Col(t, c)).ToArray();
                string Text(object v) => v is double d ? d.ToString("G6", CultureInfo.InvariantCulture) : Str(v);
                rows = Rows(t).OrderByDescending(r => D(r, "fitness") is double v && (double.IsNaN(v) || double.IsInfinity(v)) ? double.NegativeInfinity : Least ? -v : v).Select(r => at.Select(i => Text(r.r[i])).ToArray()).ToList();
            }
            // as they are, not as written: large figures that differ little are written alike
            var values = t == null || t.RowCount < 2 ? new List<double>() : Rows(t).Select(r => D(r, "fitness")).ToList();
            candidates = (resultsDoc, columns, rows, values.Count > 1 && !double.IsNaN(values[0]) && values.All(v => v == values[0]));
            return (columns, rows);
        }
        private (ResultsDoc of, List<string> columns, List<string[]> rows, bool alike) candidates;

        // a search whose candidates are all alike has nothing to choose from
        private string SearchTold()
        {
            Candidates();
            return candidates.alike
                ? "Every candidate gave the same fitness: within these ranges the parameters do not change it. Try wider ranges, other parameters or another metric." : null;
        }

        // whether the search looked for the lowest fitness
        private bool Least => resultsDoc.About(SimuLean.Optimization.StudySpec.GoalKey) == SimuLean.Optimization.StudySpec.Minimise;

        private ChartData SearchChart()
        {
            var t = resultsDoc.Table("history");
            var best = new ChartSeries { Name = "best fitness" };
            foreach (var r in Rows(t)) if (!double.IsNaN(D(r, "best_fitness"))) best.Points.Add((D(r, "iteration"), D(r, "best_fitness")));
            return new ChartData { Message = best.Points.Count < 2 ? "No candidate gave a fitness." : null, Kind = ChartKind.Line, Title = "Best fitness so far", Subtitle = Least ? "after each iteration; the lower, the better" : "after each iteration", XLabel = "iteration", YLabel = "fitness", Series = { best } };
        }

        // ── time series: one line per run ─────────────────────────────────────
        private void DrawSeriesChart(string unit)
        {
            var index = resultsDoc.Series;
            if (index.Count == 0) return;
            GroupHeader("Over time", "Transport", eachRun ? "one line per run" : "mean of the runs");
            var objects = index.Keys.ToArray();
            seriesObject = Pick("Object", SeriesObject(index), objects);
            var byMetric = index[seriesObject];
            var metrics = byMetric.Keys.ToArray();
            seriesMetric = Pick("Statistic", SeriesMetric(metrics), metrics);
            eachRun = EditorGUILayout.Toggle(new GUIContent("Each run", "A line for each run of every scenario, with its picture to save; else the mean of the scenario shown, and of the one it is compared with."), eachRun);
            if (!eachRun) { DrawOverTime(byMetric[seriesMetric], seriesMetric, unit); return; }
            string[] parts = seriesObject.Split(new[] { " · " }, 2, StringSplitOptions.None);
            DrawQuery("series", new ChartQuery
            {
                Kind = ChartKind.Line,
                Y = new ChartValue(ChartSource.Statistic, seriesMetric, parts[0], parts.Length > 1 ? ChartQuestions.AsPattern(parts[1]) : ""),
            });
        }

        // the one chosen; to begin with, the station that works most
        private string SeriesObject<T>(Dictionary<string, T> index)
            => index.ContainsKey(seriesObject) ? seriesObject
             : Shown.Once("proposed", () => ProposedFigures(Shown)).Where(k => k.metric == ResultMetrics.Utilization).Select(k => k.scope + " · " + k.name).FirstOrDefault(index.ContainsKey) ?? index.Keys.First();

        private string SeriesMetric(string[] metrics)
            => metrics.Contains(seriesMetric) ? seriesMetric
             : new[] { ResultMetrics.Utilization, ResultMetrics.ContentAvg, ResultMetrics.Output, ResultMetrics.Input }.FirstOrDefault(metrics.Contains) ?? metrics[0];

        // ── state timeline: a Gantt of one run ──────────────────────────
        private int resGanttScope, resGanttScenario, resGanttRep;
        private TaskRows resGanttRows = TaskRows.Auto;
        private (double from, double to) resGanttWindow, resGanttWhole;   // (0, 0) = the whole run
        private string resGanttShown;
        private object resGanttDoc;
        private ChartPlot resGanttPlot;   // where the bars were last: a stretch with nothing in it has none, and is left with the same wheel and drag

        private string[] TimelineKinds()
            => resultsDoc.Timeline.scopes.Concat(resultsDoc.Table("jobs") != null ? new[] { "jobs" } : new string[0])
                                         .Concat(resultsDoc.Table("tasks")?.RowCount > 0 ? new[] { "tasks" } : new string[0]).ToArray();

        private ChartQuery TimelineQuery(string[] kinds, string scenario, int replication)
        {
            string kind = kinds[Mathf.Clamp(resGanttScope, 0, kinds.Length - 1)];
            return new ChartQuery
            {
                From = resGanttWindow.from, To = resGanttWindow.to, Rows = resGanttRows,
                Kind = kind == "jobs" ? ChartKind.JobGantt : kind == "tasks" ? ChartKind.TaskGantt : ChartKind.Gantt, Scenarios = ChartQuestions.AsPattern(scenario), Replication = replication,
                Y = new ChartValue(ChartSource.Statistic, "", kind),
            };
        }

        private void DrawTimelineChart()
        {
            var t = resultsDoc.Table("timeline");
            if (t == null || t.RowCount == 0) return;
            GroupHeader("Timeline", "Resources", "states (or items) over time, one run");
            var kept = resultsDoc.Timeline;
            var scopes = TimelineKinds();
            resGanttScope = Mathf.Clamp(EditorGUILayout.Popup("Kind", resGanttScope, scopes), 0, scopes.Length - 1);
            var scenarios = kept.scenarios;
            if (scenarios.Length > 1) resGanttScenario = Mathf.Clamp(EditorGUILayout.Popup("Scenario", resGanttScenario, InMenu(scenarios)), 0, scenarios.Length - 1);
            else resGanttScenario = 0;
            if (scenarios.Length > 1) SimuLeanGUI.WholeText(ValueRect(), scenarios[resGanttScenario]);
            var reps = kept.replications[scenarios[resGanttScenario]];
            if (reps.Length > 1) resGanttRep = Mathf.Clamp(EditorGUILayout.Popup("Replication", resGanttRep, reps), 0, reps.Length - 1);
            else resGanttRep = 0;
            int.TryParse(reps.Length > 0 ? reps[resGanttRep] : "0", out int rep);
            bool tasks = scopes[resGanttScope] == "tasks";
            if (tasks) resGanttRows = (TaskRows)EditorGUILayout.EnumPopup(new GUIContent("Rows", "Auto: a row per task while they all fit, else one per place."), resGanttRows);
            string shown = $"{scopes[resGanttScope]}|{scenarios[resGanttScenario]}|{rep}";
            if (shown != resGanttShown || !ReferenceEquals(resGanttDoc, resultsDoc)) { resGanttShown = shown; resGanttDoc = resultsDoc; resGanttWindow = resGanttWhole = (0, 0); resGanttPlot = default; }
            var (rect, chart) = DrawQuery("timeline", TimelineQuery(scopes, scenarios[resGanttScenario], rep));
            bool zoomed = resGanttWindow.to > resGanttWindow.from;
            if (!zoomed && !chart.Data.IsEmpty) resGanttWhole = (chart.Data.TimeFrom, chart.Data.TimeTo);
            if (resGanttWhole.to > resGanttWhole.from)
            {
                // the part of the run that is seen, as shares of it: a float keeps those of a long run too
                double all = resGanttWhole.to - resGanttWhole.from;
                float left = zoomed ? (float)((resGanttWindow.from - resGanttWhole.from) / all) : 0, right = zoomed ? (float)((resGanttWindow.to - resGanttWhole.from) / all) : 1;
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.MinMaxSlider(new GUIContent("Times", "The part of the run that is seen: drag its ends, or its middle to move it."), ref left, ref right, 0, 1);
                if (EditorGUI.EndChangeCheck()) resGanttWindow = TimeZoom.Between(resGanttWhole.from + left * all, resGanttWhole.from + right * all, resGanttWhole);
            }
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(zoomed ? $"{resGanttWindow.from:0.##} – {resGanttWindow.to:0.##} of {resGanttWhole.from:0.##} – {resGanttWhole.to:0.##}"
                                              : "Wheel on the bars: zoom in time. Drag: move. Double click: the whole run.", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(!zoomed))
                if (GUILayout.Button(new GUIContent("Whole run", "Back to the whole run."), EditorStyles.miniButton, GUILayout.Width(80))) resGanttWindow = (0, 0);
            EditorGUILayout.EndHorizontal();
            PointAtTimeline(rect, chart);
        }

        // the wheel zooms in time at the pointer, a drag moves the window, a double click goes back to the whole run
        private void PointAtTimeline(Rect rect, CachedChart chart)
        {
            int id = GUIUtility.GetControlID("SimuLeanTimeline".GetHashCode(), FocusType.Passive);
            float ppp = EditorGUIUtility.pixelsPerPoint;
            if (!chart.Data.IsEmpty && chart.Plot.Width > 0) resGanttPlot = chart.Plot;
            var plot = new Rect(rect.x + (float)resGanttPlot.X / ppp, rect.y + (float)resGanttPlot.Y / ppp, (float)resGanttPlot.Width / ppp, (float)resGanttPlot.Height / ppp);
            var seen = resGanttWindow.to > resGanttWindow.from ? resGanttWindow : resGanttWhole;
            var e = Event.current;
            if (GUIUtility.hotControl == id && e.GetTypeForControl(id) == EventType.MouseUp) { GUIUtility.hotControl = 0; e.Use(); return; }
            if (!(seen.to > seen.from) || plot.width < 1) return;
            double perPoint = (seen.to - seen.from) / plot.width;
            var before = resGanttWindow;
            switch (e.GetTypeForControl(id))
            {
                case EventType.ScrollWheel when plot.Contains(e.mousePosition):
                    resGanttWindow = TimeZoom.Zoom(resGanttWindow, seen.from + (e.mousePosition.x - plot.x) * perPoint, Math.Pow(1.08, Mathf.Clamp(e.delta.y, -9, 9)), resGanttWhole);
                    e.Use();
                    break;
                case EventType.MouseDown when e.button == 0 && plot.Contains(e.mousePosition):
                    if (e.clickCount == 2) resGanttWindow = (0, 0); else GUIUtility.hotControl = id;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    resGanttWindow = TimeZoom.Move(resGanttWindow, -e.delta.x * perPoint, resGanttWhole);
                    e.Use();
                    break;
            }
            if (before != resGanttWindow) Repaint();
        }

        // ── saved charts (ChartDefinition assets) ──────────────────
        private void DrawChartDefinitions()
        {
            GroupHeader("Charts", "Experiments", "saved with the project, drawn for these results");
            NewChartButton();
            // the one being made first: where the window goes, and by its fields
            var defs = SavedCharts().OrderBy(d => d == editedChart ? 0 : 1).ToList();
            if (defs.Count == 0)
                EditorGUILayout.LabelField("None yet. Press Keep under any chart of this tab to have it here for every result of this model, or New chart to start from what you want to know.", EditorStyles.wordWrappedMiniLabel);
            int hidden = 0;
            foreach (var d in defs)
            {
                // a chart of another model (e.g. the healthcare library's) has nothing to draw here: listed, not drawn
                string key = "def:" + AssetDatabase.GetAssetPath(d) + EditorJsonUtility.ToJson(d);
                ChartData Build() => d.Build(resultsDoc?.Tables, ResultsOutput.ProjectRoot);
                if (d != editedChart && d.source != ChartDataSource.StoredSets && Cached(key, null, Build).Data is ChartData drawn && (drawn.IsEmpty || !string.IsNullOrEmpty(drawn.Message))) { hidden++; continue; }
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(d.name, EditorStyles.boldLabel);
                if (GUILayout.Toggle(d == editedChart, new GUIContent("Edit", "Its fields, here."), EditorStyles.miniButtonLeft, GUILayout.Width(40)) != (d == editedChart))
                { editedChart = d == editedChart ? null : d; GUIUtility.ExitGUI(); }
                if (GUILayout.Button(new GUIContent("Delete", "Moves the chart to the system's trash."), EditorStyles.miniButtonMid, GUILayout.Width(50)))
                {
                    string path = AssetDatabase.GetAssetPath(d);
                    if (EditorUtility.DisplayDialog("SimuLean", $"Delete the chart '{d.name}'?\n{path}", "Delete", "Cancel")) AssetDatabase.MoveAssetToTrash(path);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("PNG…", $"Saves the chart as an image ({d.exportSize.x} × {d.exportSize.y} points, 2 pixels per point)."), EditorStyles.miniButtonMid, GUILayout.Width(44)))
                {
                    SaveChart(d.Build(resultsDoc?.Tables, ResultsOutput.ProjectRoot), d.name, d.exportSize.x, d.exportSize.y, "png");
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("SVG…", "Saves the chart as vector graphics (papers)."), EditorStyles.miniButtonRight, GUILayout.Width(44)))
                {
                    SaveChart(d.Build(resultsDoc?.Tables, ResultsOutput.ProjectRoot), d.name, d.exportSize.x, d.exportSize.y, "svg");
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
                if (d == editedChart)
                {
                    if (goToChart && Event.current.type == EventType.Repaint) { goToChart = false; scroll.y = Mathf.Max(0, GUILayoutUtility.GetLastRect().y - 40); Repaint(); }
                    EditChart(d);
                }
                DrawChartRect(key, Build, null, 0);
            }
            if (hidden > 0)
                EditorGUILayout.LabelField($"{hidden} saved chart(s) with nothing to draw for these results (other models' data) — hidden.",
                                           EditorStyles.wordWrappedMiniLabel);
        }

        private static List<ChartDefinition> savedCharts;   // looked for again when the project changes

        private static List<ChartDefinition> SavedCharts()
        {
            if (savedCharts == null) { EditorApplication.projectChanged -= ForgetCharts; EditorApplication.projectChanged += ForgetCharts; }
            if (savedCharts == null || savedCharts.Any(d => d == null))
                savedCharts = AssetDatabase.FindAssets("t:" + nameof(ChartDefinition)).Select(g => AssetDatabase.LoadAssetAtPath<ChartDefinition>(AssetDatabase.GUIDToAssetPath(g)))
                    .Where(d => d != null).OrderBy(d => d.name, StringComparer.OrdinalIgnoreCase).ToList();
            return savedCharts;
        }

        private static void ForgetCharts() => savedCharts = null;

        private bool goToChart;
        private ChartDefinition editedChart;                    // the saved chart whose fields are open under it
        private UnityEditor.SerializedObject editedChartFields;

        private void NewChartButton()
        {
            var content = new GUIContent("New chart…", "Choose what you want to know: a chart that answers it is made with these results, and you change it from there.");
            if (EditorGUILayout.DropdownButton(content, FocusType.Passive, GUILayout.Width(100)))
                ChartQuestions.Menu(resultsDoc?.Tables, null, q => SaveNewChart(ChartQuestions.Start(q, resultsDoc?.Tables), q.Name));
        }

        /// <summary>Keeps a chart with the project, opens its fields and goes to it.</summary>
        private void SaveNewChart(ChartQuery query, string name)
        {
            var def = CreateInstance<ChartDefinition>();
            def.spec = JsonUtility.FromJson<ChartQuery>(JsonUtility.ToJson(query));
            const string folder = "Assets/SimuLeanCharts";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "SimuLeanCharts");
            AssetDatabase.CreateAsset(def, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{ResultExport.FileName(name)}.asset"));
            AssetDatabase.SaveAssets();
            editedChart = def;
            if (!view.blocks.Contains(ResultsView.Charts)) { view.blocks.Add(ResultsView.Charts); ChangedView(); }
            ForgetCharts();
            goToChart = true;
            Notice.Show(this, "Kept in Saved charts");
            Repaint();
        }

        /// <summary>The first saved chart that these results can draw, with its fields open.</summary>
        internal void EditAChart()
            => editedChart = SavedCharts().FirstOrDefault(d => d.source == ChartDataSource.ShownResults && string.IsNullOrEmpty(d.Build(resultsDoc?.Tables, ResultsOutput.ProjectRoot).Message));

        /// <summary>Gives a saved chart another name; what refers to it goes on doing so. Null, or why it keeps the one it has.</summary>
        internal static string RenameChart(ChartDefinition d, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "A chart needs a name";
            string path = AssetDatabase.GetAssetPath(d), file = ResultExport.FileName(name);
            if (file == d.name) return null;
            string other = Path.GetDirectoryName(path).Replace('\\', '/') + "/" + file + ".asset";
            if (!string.Equals(other, path, StringComparison.OrdinalIgnoreCase) && File.Exists(other)) return $"There is another chart named '{file}'";
            string problem = AssetDatabase.RenameAsset(path, file);
            ForgetCharts();
            return string.IsNullOrEmpty(problem) ? null : problem;
        }

        private void EditChart(ChartDefinition d)
        {
            if (editedChartFields == null || editedChartFields.targetObject != d) editedChartFields = new UnityEditor.SerializedObject(d);
            editedChartFields.Update();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            string name = EditorGUILayout.DelayedTextField(new GUIContent("Name", "The name of the saved chart in this tab and in the project. The title drawn on it is in More."), d.name);
            if (name != d.name && RenameChart(d, name) is string problem) told.Say(problem, MessageType.Warning);
            ChartQuestions.Fields(editedChartFields, resultsDoc?.Tables);
            EditorGUILayout.EndVertical();
            editedChartFields.ApplyModifiedProperties();
        }

        // ── drawing: the engine's charts (one renderer for the window, the inspector, dashboards and PNG) ──

        private sealed class CachedChart { public string Key; public ChartData Data; public Texture2D Texture; public Vector2Int Size; public ChartPlot Plot; }
        private readonly Dictionary<string, CachedChart> chartCache = new Dictionary<string, CachedChart>();
        private readonly ChartBuffers chartBuffers = new ChartBuffers();
        private object chartDoc;

        private (Rect rect, CachedChart chart) DrawQuery(string slot, ChartQuery query)
        {
            string key = slot + ":" + JsonUtility.ToJson(query);
            return DrawChartRect(key, () => ChartBuilder.Build(query, resultsDoc.Tables), slot, 0, query);
        }

        /// <summary>Draws a chart at the window's width (rendered at the screen's pixel size, rebuilt only when the
        /// results, the definition or the size change), with a PNG… button.</summary>
        private (Rect rect, CachedChart chart) DrawChartRect(string key, Func<ChartData> build, string slot, float height, ChartQuery keep = null)
        {
            var cached = Cached(key, slot, build);
            float h = height > 0 ? height : Mathf.Clamp(position.width * 0.5f, 200, 340);
            var rect = GUILayoutUtility.GetRect(10, h, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && rect.width > 20)
            {
                float ppp = EditorGUIUtility.pixelsPerPoint;
                var size = new Vector2Int(Mathf.RoundToInt(rect.width * ppp), Mathf.RoundToInt(rect.height * ppp));
                if (cached.Texture == null || cached.Size != size)
                {
                    var image = ChartRenderer.Render(cached.Data, size.x, size.y, EditorGUIUtility.isProSkin ? ChartTheme.Dark : ChartTheme.Light,
                                                      ppp, chartBuffers, out cached.Plot);
                    cached.Texture = ChartTextures.ToTexture(image, cached.Texture);
                    cached.Size = size;
                }
                GUI.DrawTexture(rect, cached.Texture);
            }
            if (slot != null)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (keep != null && GUILayout.Button(new GUIContent("Keep", "Has this chart among the saved ones, to change it there; it is drawn again for each new result."), EditorStyles.miniButton, GUILayout.Width(44)))
                {
                    // for each new result, whose scenarios have other names; the title says what is drawn then
                    var query = JsonUtility.FromJson<ChartQuery>(JsonUtility.ToJson(keep));
                    query.Title = query.Scenarios = "";
                    query.Replication = 0;
                    SaveNewChart(query, cached.Data.Title);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("PNG…", "Saves this chart as an image (800 × 500 points, 2 pixels per point)."), EditorStyles.miniButtonLeft, GUILayout.Width(44)))
                {
                    SaveChart(cached.Data, resultsDoc.Title + "_" + slot, 800, 500, "png");
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("SVG…", "Saves this chart as vector graphics (papers)."), EditorStyles.miniButtonRight, GUILayout.Width(44)))
                {
                    SaveChart(cached.Data, resultsDoc.Title + "_" + slot, 800, 500, "svg");
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }
            return (rect, cached);
        }

        // the chart of a slot (or of its own key), built when the results or the definition change
        private CachedChart Cached(string key, string slot, Func<ChartData> build)
        {
            if (!ReferenceEquals(chartDoc, resultsDoc)) { chartDoc = resultsDoc; foreach (var c in chartCache.Values) if (c.Texture != null) DestroyImmediate(c.Texture); chartCache.Clear(); }
            string cacheKey = slot ?? key;
            if (!chartCache.TryGetValue(cacheKey, out var cached) || cached.Key != key)
                chartCache[cacheKey] = cached = new CachedChart { Key = key, Data = build(), Texture = cached?.Texture, Plot = cached?.Plot ?? default };   // drawn again into the same texture
            return cached;
        }

        /// <summary>Saves a chart as PNG (2 pixels per point) or SVG (vector), sizes in points.</summary>
        private void SaveChart(ChartData data, string name, int width, int height, string extension)
        {
            string folder = ResultsOutput.Folder(ResultsOutput.ProjectRoot);
            Directory.CreateDirectory(folder);
            string path = EditorUtility.SaveFilePanel("Save chart", folder, ResultExport.FileName(name) + "." + extension, extension);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                ChartRenderer.Save(data, path, Math.Max(200, width), Math.Max(150, height), ChartTheme.Light);
                told.Say("Chart saved: " + Path.GetFileName(path), MessageType.Info, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { told.Say("Could not save the chart: " + e.Message, MessageType.Error); }
        }

        // ── table access ──────────────────────────────────────────────────────

        private static IEnumerable<(ResultTable t, object[] r)> Rows(ResultTable t) => t.Rows.Select(r => (t, r));
        private static int Col(ResultTable t, string c) { for (int i = 0; i < t.Columns.Count; i++) if (t.Columns[i] == c) return i; return -1; }
        private static string S((ResultTable t, object[] r) row, string c) { int i = Col(row.t, c); return i < 0 ? "" : Convert.ToString(row.r[i], CultureInfo.InvariantCulture) ?? ""; }
        private static double D((ResultTable t, object[] r) row, string c)
        {
            int i = Col(row.t, c);
            object v = i < 0 ? null : row.r[i];
            return v == null || v is string ? double.NaN : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }
        private static string[] Distinct(ResultTable t, string c) => Rows(t).Select(r => S(r, c)).Distinct().ToArray();
        private static string Str(object v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        private static double Num(object v) => v == null || v is string ? double.NaN : Convert.ToDouble(v, CultureInfo.InvariantCulture);
    }
}
