using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A chart by the question it answers, and its fields in that order: what is asked, of what, of which objects and in which
    /// scenarios, each chosen from what the results have. The rest is under <i>More</i>. The Results tab and the inspector of a
    /// <see cref="ChartDefinition"/> draw the same fields.
    /// </summary>
    internal static class ChartQuestions
    {
        internal sealed class Question
        {
            public string Name, Tip, Needs, Lacking;
            public ChartKind Kind;
            public ChartGroup? Group;
        }

        public static readonly Question[] All =
        {
            new Question { Name = "Compare scenarios", Tip = "A bar for each scenario, with its interval.", Kind = ChartKind.Bar, Group = ChartGroup.Scenario },
            new Question { Name = "Compare elements", Tip = "A bar for each element, team or list.", Kind = ChartKind.Bar, Group = ChartGroup.Object },
            new Question { Name = "Follow it over time", Tip = "A line for each run.", Kind = ChartKind.Line, Needs = "series", Lacking = "set a Series Interval and run again" },
            new Question { Name = "See how time is spent", Tip = "The share of time in each state.", Kind = ChartKind.States },
            new Question { Name = "See how much it varies between runs", Tip = "The least, the middle half and the most.", Kind = ChartKind.Box },
            new Question { Name = "See how often each value comes out", Tip = "The runs counted by their value.", Kind = ChartKind.Histogram },
            new Question { Name = "Put one thing against another", Tip = "A point for each run: a parameter and what comes out, say.", Kind = ChartKind.Scatter },
            new Question { Name = "Timeline of the elements", Tip = "What each one was doing at each time of a run.", Kind = ChartKind.Gantt, Needs = "timeline", Lacking = "switch on Record Timeline and run again" },
            new Question { Name = "Timeline of the items", Tip = "Where each item was at each time of a run.", Kind = ChartKind.JobGantt, Needs = "jobs", Lacking = "switch on Record Timeline and run again" },
            new Question { Name = "Timeline of the tasks of a job", Tip = "The tasks of an assembly: their wait and their work.", Kind = ChartKind.TaskGantt, Needs = "tasks", Lacking = "only assembly stations with tasks and Record Timeline" },
        };

        public static Question Of(ChartKind kind, ChartGroup group)
            => All.FirstOrDefault(q => q.Kind == kind && (q.Group == null || q.Group == group)) ?? All.FirstOrDefault(q => q.Kind == kind);

        /// <summary>What these results lack to answer the question; null when they can, or when there are none to tell.</summary>
        public static string Lack(Question q, IReadOnlyDictionary<string, ResultTable> tables)
        {
            if (tables == null) return null;
            if (q.Needs != null) return tables.TryGetValue(q.Needs, out var t) && t.RowCount > 0 ? null : q.Lacking;
            var runs = tables.TryGetValue("runs", out var r) && Col(r, "scenario") >= 0 ? r.Rows.GroupBy(x => Text(x[Col(r, "scenario")])).Select(g => g.Count()).ToList() : new List<int>();
            if (q.Kind != ChartKind.States && !Values(tables, q.Kind).Any(v => q.Group != ChartGroup.Object || v.value.Source == ChartSource.Statistic)) return "no statistics kept";
            switch (q.Kind)
            {
                case ChartKind.Bar when q.Group == ChartGroup.Scenario: return runs.Count == 1 ? "only one scenario: run an experiment" : null;
                case ChartKind.Bar: return null;
                case ChartKind.States: return StatesOf(tables).Any() ? null : "no time in each state";
                case ChartKind.Box: case ChartKind.Histogram: return runs.Count > 0 && runs.Max() < 2 ? "one run of each scenario: ask for more replications" : null;
                case ChartKind.Scatter: return runs.Sum() == 1 ? "only one run" : null;
                default: return null;
            }
        }

        /// <summary>
        /// What a chart of this kind can draw from these results: only what has a number in some run, and whether it is 0 in all of them.
        /// </summary>
        public static List<(ChartValue value, bool zero)> Values(IReadOnlyDictionary<string, ResultTable> tables, ChartKind kind)
        {
            var found = new Dictionary<(ChartSource, string scope, string name), bool>();
            void Read(string table, ChartSource source, string nameColumn)
            {
                if (tables == null || !tables.TryGetValue(table, out var t)) return;
                int n = Col(t, nameColumn), v = Col(t, "value"), s = Col(t, "scope");
                if (n < 0 || v < 0) return;
                foreach (var row in t.Rows)
                {
                    string name = Text(row[n]);
                    if (name.Length == 0 || source == ChartSource.Statistic && ResultMetrics.IsState(name) || !Number(row[v], out double x)) continue;
                    var key = (source, source == ChartSource.Statistic && s >= 0 ? Text(row[s]) : "", name);
                    found[key] = x == 0 && (!found.TryGetValue(key, out bool zero) || zero);
                }
            }
            if (kind != ChartKind.Line) Read("metrics", ChartSource.Metric, "metric");
            if (kind == ChartKind.Scatter) Read("scenarios", ChartSource.Parameter, "parameter");
            Read(kind == ChartKind.Line ? "series" : "results", ChartSource.Statistic, "metric");
            return found.Select(f => (new ChartValue(f.Key.Item1, f.Key.name, f.Key.scope.Length > 0 ? f.Key.scope : "element"), f.Value)).ToList();
        }

        /// <summary>
        /// Drops the objects, then the scenarios, that were left from an earlier choice and leave the chart with nothing to draw. True when it dropped any.
        /// </summary>
        public static bool Settle(ChartQuery spec, IReadOnlyDictionary<string, ResultTable> tables)
        {
            bool Empty() { var d = ChartBuilder.Build(spec, tables); return d.IsEmpty || !string.IsNullOrEmpty(d.Message); }
            if (tables == null || !Empty()) return false;
            string x = spec.X.Objects, y = spec.Y.Objects, scenarios = spec.Scenarios;
            spec.X.Objects = "";
            if (Empty()) { spec.X.Objects = x; spec.Y.Objects = ""; }
            if (Empty()) spec.X.Objects = "";
            if (Empty()) spec.Scenarios = "";
            if (!Empty()) return true;
            (spec.X.Objects, spec.Y.Objects, spec.Scenarios) = (x, y, scenarios);   // it is not these: the chart says what is wrong
            return false;
        }

        /// <summary>A chart for the question that already shows something of these results.</summary>
        public static ChartQuery Start(Question q, IReadOnlyDictionary<string, ResultTable> tables)
        {
            var spec = new ChartQuery { Kind = q.Kind, GroupBy = q.Group ?? ChartGroup.Scenario, ValueLabels = q.Kind == ChartKind.Bar };
            var can = Values(tables, ChartKind.Scatter).Where(v => !v.zero).Select(v => v.value).ToList();
            string metric = can.FirstOrDefault(v => v.Source == ChartSource.Metric)?.Name, parameter = can.FirstOrDefault(v => v.Source == ChartSource.Parameter)?.Name;
            var statistic = new ChartValue(ChartSource.Statistic, ResultMetrics.Utilization, "element", string.Join(";", Working(tables).OrderByDescending(w => w.Value).Select(w => AsPattern(w.Key))));
            switch (q.Kind)
            {
                case ChartKind.Line:
                    var kept = Values(tables, q.Kind).Where(v => v.value.Scope == "element" && !v.zero).Select(v => v.value.Name).ToList();
                    spec.Y = new ChartValue(ChartSource.Statistic, kept.Contains(ResultMetrics.Utilization) ? ResultMetrics.Utilization : kept.Contains(ResultMetrics.ContentAvg) ? ResultMetrics.ContentAvg : kept.FirstOrDefault() ?? "", "element",
                                            Busiest(tables));
                    break;
                case ChartKind.States: case ChartKind.Gantt: case ChartKind.JobGantt: case ChartKind.TaskGantt:
                    spec.Y = new ChartValue(ChartSource.Statistic, "", "element");
                    break;
                default:
                    // one value for each scenario or run: a metric, or what the busiest element gives
                    spec.Y = q.Group == ChartGroup.Object ? statistic : metric != null ? new ChartValue(ChartSource.Metric, metric)
                           : new ChartValue(ChartSource.Statistic, ResultMetrics.Output, "element", Busiest(tables));
                    break;
            }
            if (q.Kind == ChartKind.Scatter)
                spec.X = parameter != null ? new ChartValue(ChartSource.Parameter, parameter) : new ChartValue(ChartSource.Statistic, ResultMetrics.Utilization, "element", Busiest(tables));
            Settle(spec, tables);
            return spec;
        }

        private static string Busiest(IReadOnlyDictionary<string, ResultTable> tables) => AsPattern(Working(tables).OrderByDescending(w => w.Value).FirstOrDefault().Key ?? "");

        // the elements that work on what passes, with their utilisation: a source or a sink is never busy, a buffer says nothing by it
        private static Dictionary<string, double> Working(IReadOnlyDictionary<string, ResultTable> tables)
        {
            var working = new Dictionary<string, double>();
            if (tables == null || !tables.TryGetValue("results", out var t)) return working;
            int cScope = Col(t, "scope"), cName = Col(t, "name"), cMetric = Col(t, "metric"), cValue = Col(t, "value"), cType = Col(t, "type");
            foreach (var r in t.Rows)
            {
                if (Text(r[cScope]) != "element" || Text(r[cMetric]) != ResultMetrics.Utilization || !Number(r[cValue], out double v)) continue;
                if (cType >= 0 && SimuLeanWindow.ElementBlank(Text(r[cType]), ResultMetrics.Utilization)) continue;
                string name = Text(r[cName]);
                working[name] = working.TryGetValue(name, out double most) ? Math.Max(most, v) : v;
            }
            return working;
        }

        /// <summary>A name as a pattern of a list: a ; in it would split it in two.</summary>
        internal static string AsPattern(string name) => name.Replace(';', '*');

        /// <summary>The menu of questions; those the results cannot answer say what is missing.</summary>
        public static void Menu(IReadOnlyDictionary<string, ResultTable> tables, Question now, Action<Question> choose)
        {
            var menu = new GenericMenu();
            foreach (var q in All)
            {
                var question = q;
                string lack = Lack(q, tables);
                if (lack == null) menu.AddItem(new GUIContent(q.Name, q.Tip), q == now, () => choose(question));
                else menu.AddDisabledItem(new GUIContent($"{q.Name} ({lack})"));
            }
            menu.ShowAsContext();
        }

        // ── the fields ───────────────────────────────────────────────────────

        public static void Fields(SerializedObject so, IReadOnlyDictionary<string, ResultTable> tables)
        {
            var spec = so.FindProperty("spec");
            SerializedProperty kindOf = spec.FindPropertyRelative("Kind"), groupOf = spec.FindPropertyRelative("GroupBy"), y = spec.FindPropertyRelative("Y"), x = spec.FindPropertyRelative("X");
            var kind = (ChartKind)kindOf.enumValueIndex;
            bool gantt = kind == ChartKind.Gantt || kind == ChartKind.JobGantt || kind == ChartKind.TaskGantt;
            var question = Of(kind, (ChartGroup)groupOf.enumValueIndex);

            if (Drop("Question", question?.Name ?? ObjectNames.NicifyVariableName(kind.ToString()), question?.Tip))
                Menu(tables, question, q => Set(so, tables, () =>
                {
                    kindOf.enumValueIndex = (int)q.Kind;
                    if (q.Group != null) groupOf.enumValueIndex = (int)q.Group.Value;
                    // what was plotted stays when the new question can plot it
                    string name = y.FindPropertyRelative("Name").stringValue, scope = y.FindPropertyRelative("Scope").stringValue;
                    var source = (ChartSource)y.FindPropertyRelative("Source").enumValueIndex;
                    if (q.Kind == ChartKind.States || q.Kind == ChartKind.Gantt)
                    {
                        if (tables != null && !StatesOf(tables, q.Kind).Any(o => o.scope == scope)) Write(y, Start(q, tables).Y);
                    }
                    else if (q.Kind != ChartKind.JobGantt && q.Kind != ChartKind.TaskGantt
                             && (name.Length == 0 || tables != null && !Values(tables, q.Kind).Any(o => o.value.Source == source && o.value.Name == name && (source != ChartSource.Statistic || o.value.Scope == scope))))
                        Write(y, Start(q, tables).Y);
                    // one element is nothing to compare
                    if (q.Group == ChartGroup.Object && q.Kind == ChartKind.Bar && ChartBuilder.Patterns(y.FindPropertyRelative("Objects").stringValue) is var kept && kept.Count == 1 && !kept[0].Contains("*"))
                        y.FindPropertyRelative("Objects").stringValue = "";
                    if (q.Kind == ChartKind.Scatter && x.FindPropertyRelative("Name").stringValue.Length == 0) Write(x, Start(q, tables).X);
                    if (q.Kind == ChartKind.JobGantt || q.Kind == ChartKind.TaskGantt) y.FindPropertyRelative("Objects").stringValue = "";
                }));
            if (kind == ChartKind.Stacked || kind == ChartKind.Area)
                EditorGUILayout.HelpBox("This kind is drawn from live data (the element inspector, dashboards), not from results.", MessageType.Info);
            else if (question != null && Lack(question, tables) is string lack)
                EditorGUILayout.HelpBox($"These results say little here: {lack}.", MessageType.Info);

            if (kind == ChartKind.Scatter) What(so, x, "Across", tables, kind);
            if (kind == ChartKind.States || kind == ChartKind.Gantt) KindOfObject(so, y.FindPropertyRelative("Scope"), y.FindPropertyRelative("Objects"), tables, kind);
            else if (!gantt) What(so, y, kind == ChartKind.Scatter ? "Up" : "What", tables, kind);
            if (kind == ChartKind.Scatter && Statistic(x)) Of(so, x, "Across, of", tables, kind);
            if (gantt || kind == ChartKind.States || Statistic(y)) Of(so, y, kind == ChartKind.Scatter ? "Up, of" : "Of which", tables, kind);
            Several(so, tables, spec.FindPropertyRelative("Scenarios"), "Scenarios", "All of them", Column(tables, "runs", "scenario").Concat(Column(tables, "metrics", "scenario")));

            if (Little(so, tables) is string little) EditorGUILayout.LabelField(" ", little, EditorStyles.wordWrappedMiniLabel);

            // what is rarely changed
            var more = so.FindProperty("source");
            more.isExpanded = EditorGUILayout.Foldout(more.isExpanded, "More", true);
            if (!more.isExpanded) return;
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(spec.FindPropertyRelative("Title"), new GUIContent("Title", "Empty = made from what is plotted."));
            if (kind == ChartKind.Bar || kind == ChartKind.Box) EditorGUILayout.PropertyField(groupOf, new GUIContent("One for each"));
            if (kind == ChartKind.Histogram) EditorGUILayout.PropertyField(spec.FindPropertyRelative("Bins"), new GUIContent("Bins", "0 = chosen from how many values there are."));
            if (kind == ChartKind.Bar)
            {
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("Confidence"));
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("ValueLabels"), new GUIContent("Values on bars"));
            }
            if (gantt)
            {
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("Replication"), new GUIContent("Replication", "Of the first scenario kept (0 = the first one)."));
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("From"), new GUIContent("From", "Time window (From = To = 0: the whole run)."));
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("To"));
                EditorGUILayout.PropertyField(spec.FindPropertyRelative("Last"), new GUIContent("Last", "The last time units up to where the run is, instead of From and To (0 = not): on a dashboard the chart follows the run."));
                if (kind == ChartKind.TaskGantt)
                    EditorGUILayout.PropertyField(spec.FindPropertyRelative("Rows"), new GUIContent("Rows", "Auto: a row per task while they all fit, else one per place."));
            }
            if (gantt || kind == ChartKind.States || Statistic(y))
                EditorGUILayout.PropertyField(y.FindPropertyRelative("Objects"), new GUIContent("Objects by name", "Names or * patterns separated by ; (empty = all): Mill* takes every one that starts so."));
            EditorGUILayout.PropertyField(spec.FindPropertyRelative("Scenarios"), new GUIContent("Scenarios by name", "Names or * patterns separated by ; (empty = all)."));
            EditorGUILayout.PropertyField(more, new GUIContent("Results of"));
            if (more.enumValueIndex == (int)ChartDataSource.StoredSets)
                EditorGUILayout.PropertyField(so.FindProperty("storedSets"), new GUIContent("Stored sets (#id)"), true);
            EditorGUILayout.PropertyField(so.FindProperty("exportSize"));
            EditorGUI.indentLevel--;
        }

        private static (string key, object tables, string text) little;   // of the last chart looked at: its fields are drawn often

        private static string Little(SerializedObject so, IReadOnlyDictionary<string, ResultTable> tables)
        {
            if (tables == null || !(so.targetObject is ChartDefinition def) || def.source == ChartDataSource.StoredSets) return null;
            string key = JsonUtility.ToJson(def.spec);
            if (little.key != key || !ReferenceEquals(little.tables, tables)) little = (key, tables, Little(ChartBuilder.Build(def.spec, tables), def.spec.Kind));
            return little.text;
        }

        /// <summary>Why a chart that is drawn tells little; null when it tells something.</summary>
        internal static string Little(ChartData data, ChartKind kind)
        {
            if (data.IsEmpty || !string.IsNullOrEmpty(data.Message)) return null;   // it says so itself
            var values = data.Series.Where(s => s.Values != null).SelectMany(s => s.Values).Where(v => !double.IsNaN(v)).ToList();
            var points = data.Series.SelectMany(s => s.Points).ToList();
            switch (kind)
            {
                case ChartKind.Bar: return values.Count > 0 && values.All(v => v == 0) ? "It is 0 in all of them." : values.Count == 1 ? "There is only one bar: nothing to compare it with." : null;
                case ChartKind.Line: return points.Count > 0 && points.All(p => p.y == 0) ? "It is 0 all the time." : null;
                case ChartKind.Histogram: return data.Series.All(s => s.Points.Count <= 1) ? "Every run gives the same value." : null;
                case ChartKind.Scatter:
                    return points.Select(p => p.x).Distinct().Count() == 1 ? "What goes across is the same in every run drawn: choose more scenarios or another thing."
                         : points.Select(p => p.y).Distinct().Count() == 1 ? "What goes up is the same in every run drawn." : null;
                default: return null;
            }
        }

        private static bool Statistic(SerializedProperty v) => v.FindPropertyRelative("Source").enumValueIndex == (int)ChartSource.Statistic && v.FindPropertyRelative("Scope").stringValue != "model";

        // the quantity, in one menu: your metrics, the statistics by kind of object, the parameters
        private static void What(SerializedObject so, SerializedProperty v, string label, IReadOnlyDictionary<string, ResultTable> tables, ChartKind kind)
        {
            var source = (ChartSource)v.FindPropertyRelative("Source").enumValueIndex;
            string name = v.FindPropertyRelative("Name").stringValue, scope = v.FindPropertyRelative("Scope").stringValue;
            string now = name.Length == 0 ? "Choose…" : source == ChartSource.Statistic ? $"{SimuLeanWindow.Head(name)} · {scope}" : name;
            if (!Drop(label, now, "What is drawn: a metric of yours, a statistic of the model's objects or a parameter of the scenarios.")) return;
            var menu = new GenericMenu();
            foreach (var (value, zero) in Values(tables, kind).OrderBy(o => o.zero))
            {
                var chosen = value;
                string path = value.Source == ChartSource.Metric ? "Your metrics/" + Safe(value.Name) : value.Source == ChartSource.Parameter ? "Parameters/" + Safe(value.Name)
                            : $"{SimuLeanWindow.Head(value.Scope)}/{Safe(SimuLeanWindow.Head(value.Name))}";
                bool on = source == value.Source && name == value.Name && (value.Source != ChartSource.Statistic || scope == value.Scope);
                menu.AddItem(new GUIContent(zero ? "Always 0 in these results/" + path : path), on, () => Set(so, tables, () =>
                {
                    if (chosen.Source == ChartSource.Statistic && v.FindPropertyRelative("Scope").stringValue == chosen.Scope) chosen.Objects = v.FindPropertyRelative("Objects").stringValue;
                    Write(v, chosen);
                }));
            }
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("No results with numbers yet: run the model"));
            menu.ShowAsContext();
        }

        private static void KindOfObject(SerializedObject so, SerializedProperty scope, SerializedProperty objects, IReadOnlyDictionary<string, ResultTable> tables, ChartKind kind)
        {
            if (!Drop("What", scope.stringValue + "s", "The kind of object.")) return;
            var menu = new GenericMenu();
            var scopes = StatesOf(tables, kind).Select(r => r.scope).Distinct().ToList();
            foreach (string s in scopes.Count > 0 ? scopes : new List<string> { "element", "team" })
                menu.AddItem(new GUIContent(s + "s"), scope.stringValue == s, () => Set(so, tables, () => { scope.stringValue = s; objects.stringValue = ""; }));
            menu.ShowAsContext();
        }

        // the objects with states: of the statistics or, for a timeline, those it kept
        private static IEnumerable<(string scope, string name)> StatesOf(IReadOnlyDictionary<string, ResultTable> tables, ChartKind kind = ChartKind.States)
        {
            if (kind == ChartKind.Gantt)
                return tables != null && tables.TryGetValue("timeline", out var line) ? line.Rows.Select(r => (Text(r[Col(line, "scope")]), Text(r[Col(line, "name")]))).Distinct() : Enumerable.Empty<(string, string)>();
            if (tables == null || !tables.TryGetValue("results", out var t)) return Enumerable.Empty<(string, string)>();
            int s = Col(t, "scope"), n = Col(t, "name"), m = Col(t, "metric");
            return t.Rows.Where(r => ResultMetrics.IsState(Text(r[m]))).Select(r => (Text(r[s]), Text(r[n]))).Distinct();
        }

        private static void Of(SerializedObject so, SerializedProperty v, string label, IReadOnlyDictionary<string, ResultTable> tables, ChartKind kind)
        {
            string scope = v.FindPropertyRelative("Scope").stringValue, name = v.FindPropertyRelative("Name").stringValue;
            var names = kind == ChartKind.TaskGantt ? Column(tables, "tasks", "task")
                      : kind == ChartKind.JobGantt ? Enumerable.Empty<string>()   // too many to list: by name, in More
                      : kind == ChartKind.States || kind == ChartKind.Gantt ? StatesOf(tables, kind).Where(o => o.scope == scope).Select(o => o.name)
                      : Rows(tables, kind == ChartKind.Line ? "series" : "results", scope, name);
            Several(so, tables, v.FindPropertyRelative("Objects"), label, "All of them", names);
        }

        private static IEnumerable<string> Rows(IReadOnlyDictionary<string, ResultTable> tables, string table, string scope, string metric)
        {
            if (tables == null || !tables.TryGetValue(table, out var t)) return Enumerable.Empty<string>();
            int s = Col(t, "scope"), n = Col(t, "name"), m = Col(t, "metric");
            int v = Col(t, "value");
            return t.Rows.Where(r => Text(r[s]) == scope && Text(r[m]) == metric && Number(r[v], out _)).Select(r => Text(r[n])).Distinct();
        }

        // some of a list of names, ticked in a menu; kept as the names separated by ;
        private static void Several(SerializedObject so, IReadOnlyDictionary<string, ResultTable> tables, SerializedProperty p, string label, string all, IEnumerable<string> options)
        {
            var chosen = ChartBuilder.Patterns(p.stringValue);
            string now = chosen.Count == 0 ? all : chosen.Count <= 3 ? string.Join(", ", chosen) : $"{chosen.Count} chosen: {string.Join(", ", chosen)}";
            if (!Drop(label, now, "Tick the ones to draw; a name or a pattern can be written in More.")) return;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(all), chosen.Count == 0, () => Set(so, tables, () => p.stringValue = ""));
            menu.AddSeparator("");
            const int most = 200;
            var names = options.Where(o => o.Length > 0).Distinct().ToList();
            foreach (string o in names.Take(most))
                menu.AddItem(new GUIContent(Safe(o)), chosen.Contains(AsPattern(o)), () => Set(so, tables, () => p.stringValue = Toggled(p.stringValue, AsPattern(o))));
            if (names.Count > most) menu.AddDisabledItem(new GUIContent($"… {names.Count - most} more: by name, in More"));
            menu.ShowAsContext();
        }

        internal static string Toggled(string list, string name)
        {
            var names = ChartBuilder.Patterns(list);
            if (names.Remove(name)) return string.Join(";", names);
            // a pattern that already takes it would hide the choice
            names.RemoveAll(n => n.Contains("*") && System.Text.RegularExpressions.Regex.IsMatch(name, "^" + System.Text.RegularExpressions.Regex.Escape(n).Replace("\\*", ".*") + "$"));
            names.Add(name);
            return string.Join(";", names);
        }

        private static bool Drop(string label, string now, string tip)
        {
            var r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label, tip));
            return EditorGUI.DropdownButton(r, new GUIContent(now, now), FocusType.Keyboard);
        }

        private static void Set(SerializedObject so, IReadOnlyDictionary<string, ResultTable> tables, Action change)
        {
            if (!(so.targetObject is ChartDefinition def)) return;
            so.Update();
            change();
            so.ApplyModifiedProperties();
            var spec = JsonUtility.FromJson<ChartQuery>(JsonUtility.ToJson(def.spec));
            if (Settle(spec, tables))
            {
                var p = so.FindProperty("spec");
                p.FindPropertyRelative("Scenarios").stringValue = spec.Scenarios;
                p.FindPropertyRelative("X").FindPropertyRelative("Objects").stringValue = spec.X.Objects;
                p.FindPropertyRelative("Y").FindPropertyRelative("Objects").stringValue = spec.Y.Objects;
                so.ApplyModifiedProperties();
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static void Write(SerializedProperty v, ChartValue value)
        {
            v.FindPropertyRelative("Source").enumValueIndex = (int)value.Source;
            v.FindPropertyRelative("Name").stringValue = value.Name;
            v.FindPropertyRelative("Scope").stringValue = value.Scope;
            v.FindPropertyRelative("Objects").stringValue = value.Objects;
        }

        private static string Safe(string name) => name.Replace('/', '∕');   // a / would open a submenu

        // ── the names in the results ─────────────────────────────────────────

        private static string Text(object v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        private static bool Number(object v, out double x)
        {
            x = double.NaN;
            if (v == null) return false;
            if (v is string s) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && !double.IsNaN(x) && !double.IsInfinity(x);
            x = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        private static int Col(ResultTable t, string name) { for (int i = 0; i < t.Columns.Count; i++) if (t.Columns[i] == name) return i; return -1; }

        private static IEnumerable<string> Column(IReadOnlyDictionary<string, ResultTable> tables, string table, string column)
        {
            if (tables == null || !tables.TryGetValue(table, out var t)) return Enumerable.Empty<string>();
            int c = Col(t, column);
            return c < 0 ? Enumerable.Empty<string>() : t.Rows.Select(r => Text(r[c])).Distinct();
        }

        private static IEnumerable<string> Where(IReadOnlyDictionary<string, ResultTable> tables, string table, string by, string value, string column)
        {
            if (tables == null || !tables.TryGetValue(table, out var t)) return Enumerable.Empty<string>();
            int w = Col(t, by), c = Col(t, column);
            return w < 0 || c < 0 ? Enumerable.Empty<string>() : t.Rows.Where(r => Text(r[w]) == value).Select(r => Text(r[c])).Distinct();
        }
    }
}
