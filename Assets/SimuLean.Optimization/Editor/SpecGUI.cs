using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using SimuLean.Results;
using SimuLean.Unity;
using SimuLean.Unity.Editor;

namespace SimuLean.Optimization.Editor
{
    /// <summary>
    /// Inspector drawing of <see cref="ParameterSpec"/> / <see cref="MetricSpec"/> lists and of the algorithm choice, from
    /// the catalogs (what each element / team offers, the statistics of each scope): shared by the Optimizer and the
    /// Experimenter.
    /// </summary>
    public static class SpecGUI
    {
        // What each owner offers, kept until the scene or an undo changes something: building it extracts the owner's config,
        // and the inspector repaints many times a second.
        private static readonly Dictionary<string, IReadOnlyList<ParameterInfo>> optionsCache = new Dictionary<string, IReadOnlyList<ParameterInfo>>();
        private static readonly Dictionary<string, int> rowsCache = new Dictionary<string, int>();

        [InitializeOnLoadMethod]
        private static void WatchChanges()
        {
            ObjectChangeEvents.changesPublished += (ref ObjectChangeEventStream _) => ClearCache();
            Undo.undoRedoPerformed += ClearCache;
            EditorApplication.hierarchyChanged += ClearCache;
            EditorApplication.playModeStateChanged += _ => ClearCache();
        }

        private static void ClearCache() { optionsCache.Clear(); rowsCache.Clear(); }

        /// <summary><see cref="ParameterSpec.Options"/>, cached for the inspector.</summary>
        public static IReadOnlyList<ParameterInfo> Options(ParameterSpec spec)
        {
            UnityEngine.Object owner = spec.target == ParameterTarget.Team ? spec.team
                                     : spec.target == ParameterTarget.Downtime ? (UnityEngine.Object)spec.downtime
                                     : spec.target == ParameterTarget.Reaction ? (UnityEngine.Object)spec.reaction : spec.element;
            string key = (int)spec.target + "|" + UnityCompat.ObjectId(owner);
            if (!optionsCache.TryGetValue(key, out var options)) optionsCache[key] = options = spec.Options();
            return options;
        }

        /// <summary><see cref="ParameterSpec.Info"/>, cached for the inspector.</summary>
        public static ParameterInfo Info(ParameterSpec spec, IReadOnlyList<ParameterSpec> beside = null)
        {
            foreach (var p in Options(spec, beside)) if (p.Key == spec.key) return p;
            return null;
        }

        /// <summary>The options of <paramref name="spec"/> beside the other parameters of its list, cached: with the type of a
        /// distribution among them, also the keys of its other types.</summary>
        public static IReadOnlyList<ParameterInfo> Options(ParameterSpec spec, IReadOnlyList<ParameterSpec> beside)
        {
            var options = Options(spec);
            if (beside == null) return options;
            string types = string.Join("|", beside.Where(p => p != null && p.target == spec.target && p.Owner != null && p.Owner == spec.Owner
                                                              && (p.key ?? "").EndsWith(".strategyType", StringComparison.Ordinal)).Select(p => p.key).Distinct());
            if (types.Length == 0) return options;
            UnityEngine.Object owner = spec.target == ParameterTarget.Team ? spec.team
                                     : spec.target == ParameterTarget.Downtime ? (UnityEngine.Object)spec.downtime : spec.element;
            string key = (int)spec.target + "|" + UnityCompat.ObjectId(owner) + "|" + types;
            if (!optionsCache.TryGetValue(key, out var all)) optionsCache[key] = all = spec.Options(beside);
            return all;
        }

        // the parameters of a list as they are drawn now, edits not applied yet included
        private static List<ParameterSpec> SpecsOf(SerializedProperty list)
        {
            var specs = new List<ParameterSpec>();
            for (int i = 0; i < list.arraySize; i++) specs.Add((ParameterSpec)list.GetArrayElementAtIndex(i).boxedValue);
            return specs;
        }

        private static int ScheduleRows(SElement source)
        {
            string key = UnityCompat.ObjectId(source);
            if (!rowsCache.TryGetValue(key, out int rows))
                rowsCache[key] = rows = ModelParameterCatalog.ScheduleRows(SceneExtractor.ExtractElement(source));
            return rows;
        }
        /// <param name="ranges">Draw each parameter's range (Optimizer); the Experimenter's values come from its scenarios.</param>
        /// <param name="remove">Removes parameter i (null = from the list only); the Experimenter also removes its scenario
        /// values.</param>
        public static void ParameterList(SerializedProperty list, string title, bool ranges = true, Action<int> remove = null)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            var specs = SpecsOf(list);
            for (int i = 0; i < list.arraySize; i++)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (Parameter(list.GetArrayElementAtIndex(i), ranges, specs))
                {
                    if (remove != null) remove(i); else list.DeleteArrayElementAtIndex(i);
                    EditorGUILayout.EndVertical();
                    break;
                }
                EditorGUILayout.EndVertical();
            }
            if (GUILayout.Button("+ Parameter")) list.InsertArrayElementAtIndex(list.arraySize);
        }

        /// <summary>Draws one parameter; true when the user removes it.</summary>
        /// <param name="beside">The parameters of its list (<see cref="Options(ParameterSpec, IReadOnlyList{ParameterSpec})"/>).</param>
        public static bool Parameter(SerializedProperty p, bool ranges = true, IReadOnlyList<ParameterSpec> beside = null)
        {
            var target = p.FindPropertyRelative("target");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(target, GUIContent.none);
            bool remove = GUILayout.Button("✕", GUILayout.Width(22));
            EditorGUILayout.EndHorizontal();
            var kind = (ParameterTarget)target.enumValueIndex;
            EditorGUILayout.PropertyField(p.FindPropertyRelative("name"), new GUIContent("Name"));
            string owner = kind == ParameterTarget.Team ? "team" : kind == ParameterTarget.Downtime ? "downtime"
                         : kind == ParameterTarget.Reaction ? "reaction" : "element";
            var ownerProp = p.FindPropertyRelative(owner);
            EditorGUILayout.PropertyField(ownerProp, new GUIContent(kind == ParameterTarget.Team ? "Team" : kind == ParameterTarget.Downtime ? "Downtime"
                                                                   : kind == ParameterTarget.Reaction ? "Reaction"
                                                                   : kind == ParameterTarget.Element ? "Element" : "Source"));
            if (ownerProp.objectReferenceValue == null) return remove;

            if (kind == ParameterTarget.ScheduleSequence || kind == ParameterTarget.ScheduleBinary)
            {
                int rows = ScheduleRows(ownerProp.objectReferenceValue as SElement);
                if (rows == 0) EditorGUILayout.HelpBox("Needs a source with a loaded schedule table.", MessageType.Warning);
                else EditorGUILayout.LabelField(" ", kind == ParameterTarget.ScheduleSequence ? $"Order of {rows} rows (time slots stay)" : $"{rows} yes / no decisions");
                if (kind == ParameterTarget.ScheduleBinary) EditorGUILayout.PropertyField(p.FindPropertyRelative("column"), new GUIContent("Column"));
                return remove;
            }

            var spec = (ParameterSpec)p.boxedValue;
            var options = Options(spec, beside);
            if (options.Count == 0) { EditorGUILayout.HelpBox("Nothing to parameterise.", MessageType.Info); return remove; }
            var key = p.FindPropertyRelative("key");
            ParameterInfo info = KeyPopup(key, options);
            if (info == null)
            {
                EditorGUILayout.HelpBox($"'{key.stringValue}' is not offered by the element's current settings (e.g. another distribution " +
                                        "type). It is kept: it applies again when the settings offer it, or when the distribution's type is a parameter too; or pick another one above.", MessageType.Warning);
                return remove;
            }
            EditorGUILayout.LabelField(" ", Describe(info), EditorStyles.miniLabel);
            if (info.IsText)
            {
                // the Optimizer chooses among the texts given here; the Experimenter's scenarios give one each
                if (ranges) EditorGUILayout.PropertyField(p.FindPropertyRelative("texts"), new GUIContent("Texts to try",
                    "One text per entry (e.g. prio, table('T', item.k, 'p'); a request order |priority desc). The optimiser chooses among them."), true);
                if (ranges && spec.LooksForAnOrder)
                    EditorGUILayout.HelpBox("Without orders to try, the optimiser looks for the best one, from the present order and the simple rules.", MessageType.Info);
                return remove;
            }
            if (ranges && info.Key.EndsWith(".strategyType", StringComparison.Ordinal))
                EditorGUILayout.PropertyField(p.FindPropertyRelative("texts"), new GUIContent("Types to try",
                    "One type per entry (e.g. Constant, Uniform), each with its keys as parameters of this list where the model does not give them. Empty = every type."), true);
            bool number = info.Kind == VariableKind.Integer || info.Kind == VariableKind.Real;
            if (ranges && number)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(p.FindPropertyRelative("min"), new GUIContent(info.Length > 1 ? "Range (each value)" : "Range"));
                EditorGUILayout.PropertyField(p.FindPropertyRelative("max"), GUIContent.none);
                if (GUILayout.Button(new GUIContent("Suggest", $"Range {info.Min:G4} – {info.Max:G4} around the current value"), GUILayout.Width(60)))
                {
                    p.FindPropertyRelative("min").doubleValue = info.Min;
                    p.FindPropertyRelative("max").doubleValue = info.Max;
                }
                EditorGUILayout.EndHorizontal();
            }
            return remove;
        }

        /// <summary>"integer ×3, now 1, 2, 3" / "choice of 4, now RoundRobin" / "yes / no, now true".</summary>
        public static string Describe(ParameterInfo info)
        {
            if (info.IsText) return $"text, now '{info.CurrentText}'";
            string what = info.Kind == VariableKind.Choice ? $"choice of {info.Options.Count}"
                        : info.Kind == VariableKind.Binary ? "yes / no"
                        : (info.Kind == VariableKind.Integer ? "integer" : "real") + (info.Length > 1 ? " ×" + info.Length : "");
            return string.IsNullOrEmpty(info.CurrentText) ? $"{what}, of another type of the distribution" : $"{what}, now {info.CurrentText}";
        }

        /// <summary>A scenario value of a parameter, drawn by its kind: a popup for a choice, a toggle for a yes / no, a
        /// number field, or text for vectors / sequences.</summary>
        public static void Value(SerializedProperty value, ParameterInfo info, string label)
        {
            var content = new GUIContent(label, info != null ? Describe(info) : "a number, an option, true / false, or values separated by commas");
            if (info != null && info.IsText)
            {
                // an empty text is a value of its own (no priority, first come first served): a new row is not filled in
                // silently, the current text is offered instead
                EditorGUILayout.BeginHorizontal();
                value.stringValue = EditorGUILayout.TextField(content, value.stringValue);
                if (string.IsNullOrEmpty(value.stringValue) && !string.IsNullOrEmpty(info.CurrentText)
                    && GUILayout.Button(new GUIContent("Now", $"Use the current text '{info.CurrentText}' (empty = the setting cleared)"), GUILayout.Width(40)))
                    value.stringValue = info.CurrentText;
                EditorGUILayout.EndHorizontal();
            }
            else if (info != null && info.Kind == VariableKind.Choice)
            {
                var opts = Choices(info, value.stringValue, out int i);
                value.stringValue = opts[EditorGUILayout.Popup(content, i, opts.Select(o => new GUIContent(o.label)).ToArray())].value;
            }
            else if (info != null && info.Kind == VariableKind.Binary && info.Length == 1 && YesNo(info, value.stringValue) is bool on)
                value.stringValue = EditorGUILayout.Toggle(content, on) ? "true" : "false";
            else
            {
                if (string.IsNullOrEmpty(value.stringValue) && info != null) value.stringValue = info.CurrentText;
                value.stringValue = Typed(info, EditorGUILayout.TextField(content, value.stringValue));
            }
        }

        /// <summary>A yes / no as it is saved (empty = the current setting); null for any other text, which is drawn as text: a toggle would turn it into a no.</summary>
        internal static bool? YesNo(ParameterInfo info, string saved)
        {
            string text = (saved ?? "").Trim();
            if (text.Length == 0) return info.Current > 0.5;
            if (text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (text == "0" || text.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return null;
        }

        /// <summary>What is written in the value of a scenario, as it is kept: a decimal comma is a point, as in what is pasted.</summary>
        internal static string Typed(ParameterInfo info, string text) => SimuLean.Experimentation.Editor.ExperimentTable.DecimalPoint(info, text);

        /// <summary>The options of a choice for its popup. A saved value that is not among them is offered as well, and selected: drawing a popup must not change it. An
        /// empty one is the current setting.</summary>
        internal static List<(string value, string label)> Choices(ParameterInfo info, string saved, out int selected)
        {
            var options = info.Options.Select(o => (value: o, label: o)).ToList();
            if (string.IsNullOrEmpty(saved)) selected = Mathf.Clamp((int)info.Current, 0, options.Count - 1);
            else selected = SimuLeanGUI.KeepSaved(options, saved, options.FindIndex(o => o.value == saved));
            return options;
        }

        /// <summary>
        /// The key's popup. A saved key the current options do not offer (the element's distribution changed, say) is
        /// shown as such and kept until the user picks another (null returned): drawing the inspector used to replace it
        /// with the first option, silently, and dirty the scene.
        /// </summary>
        private static ParameterInfo KeyPopup(SerializedProperty key, IReadOnlyList<ParameterInfo> options)
        {
            int found = SelectedOption(key.stringValue, options);
            if (found < 0)
            {
                var labels = new[] { key.stringValue + " (not offered now)" }.Concat(options.Select(o => o.Label)).ToArray();
                int chosen = EditorGUILayout.Popup("What", 0, labels);
                if (chosen == 0) return null;
                key.stringValue = options[chosen - 1].Key;
                return options[chosen - 1];
            }
            int index = EditorGUILayout.Popup("What", found, options.Select(o => o.Label).ToArray());
            if (index != found || string.IsNullOrEmpty(key.stringValue)) key.stringValue = options[index].Key;
            return options[index];
        }

        /// <summary>The option of <paramref name="key"/>: its index; 0 for a new parameter (no key yet); −1 for a saved key
        /// the options do not offer (kept as it is).</summary>
        public static int SelectedOption(string key, IReadOnlyList<ParameterInfo> options)
        {
            int i = options.ToList().FindIndex(o => o.Key == key);
            if (i >= 0) return i;
            return string.IsNullOrEmpty(key) ? 0 : -1;
        }

        /// <summary>
        /// The statistics of a scope for their popup; of the model, also its KPIs (<c>kpi:name</c>, from the records <paramref name="kpis"/> of the clock); of an
        /// element, also those of its item statistics (<c>tally:name:mean</c>…, from its records <paramref name="tallies"/>). A saved one that is not among them is offered as well, and selected: drawing a popup must not change it.
        /// </summary>
        internal static List<(string value, string label)> Statistics(MetricScope scope, string saved, IEnumerable<string> kpis, out int selected, IEnumerable<string> tallies = null)
        {
            var options = MetricSpec.StatisticsOf(scope).Select(s => (value: s, label: s)).ToList();
            if (scope == MetricScope.Model)
                foreach (string record in kpis ?? Enumerable.Empty<string>())
                    if (record?.IndexOf('=') is int eq && eq > 0) options.Add((ResultMetrics.Kpi(record.Substring(0, eq).Trim()), ResultMetrics.Kpi(record.Substring(0, eq).Trim())));
            if (scope == MetricScope.Element)
            {
                foreach (string record in tallies ?? Enumerable.Empty<string>())
                {
                    string name = record?.IndexOf('=') is int eq && eq > 0 ? record.Substring(0, eq).Trim() : "";
                    if (name.Length == 0) continue;
                    foreach (string statistic in ResultMetrics.TallyStatistics) options.Add((ResultMetrics.Tally(name, statistic), ResultMetrics.Tally(name, statistic)));
                    // one of its split values is not in the list, and is measured all the same
                    if (saved != null && saved.StartsWith(ResultMetrics.TallyPrefix + name + "[", StringComparison.Ordinal)) options.Add((saved, saved));
                }
                foreach (string prefix in Prefixes) options.Add((prefix, prefix + "…"));
            }
            selected = string.IsNullOrEmpty(saved) ? 0
                     : SimuLeanGUI.KeepSaved(options, saved, options.FindIndex(o => o.value == saved || Prefixes.Contains(o.value) && saved.StartsWith(o.value, StringComparison.Ordinal)));
            return options;
        }

        // the statistics of an element that go on with a name
        private static readonly string[] Prefixes = { "state:", "member:" };

        public static void MetricList(SerializedProperty list, string title)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            for (int i = 0; i < list.arraySize; i++)
            {
                var m = list.GetArrayElementAtIndex(i);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(m.FindPropertyRelative("name"), GUIContent.none);
                var scope = m.FindPropertyRelative("scope");
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(scope, GUIContent.none, GUILayout.Width(80));
                bool otherScope = EditorGUI.EndChangeCheck();
                bool remove = GUILayout.Button("✕", GUILayout.Width(22));
                EditorGUILayout.EndHorizontal();
                // the word a search's fitness reads it by, when it is not the name itself
                string name = m.FindPropertyRelative("name").stringValue;
                if (list.serializedObject.targetObject is SimuLean.Optimization.Evaluator.Optimizer && StudyOptions.NameOf(name) is string word && word != name) Under($"in the fitness: {word}");
                var s = (MetricScope)scope.enumValueIndex;
                if (s != MetricScope.Model && s != MetricScope.Traffic)   // the model's and the traffic's statistics have no target
                    EditorGUILayout.PropertyField(m.FindPropertyRelative(s == MetricScope.Element ? "element" : s == MetricScope.Team ? "team"
                                                                       : s == MetricScope.Reaction ? "reaction" : s == MetricScope.Downtime ? "downtime" : "list"), new GUIContent(s.ToString()));
                var stat = m.FindPropertyRelative("statistic");
                var kpis = s == MetricScope.Model && UnitySimClock.Instance is UnitySimClock clock ? clock.Kpis : null;
                var tallies = s == MetricScope.Element && m.FindPropertyRelative("element").objectReferenceValue is SElement of && of.TakesConnections ? of.tallies : null;
                // the statistic of the scope it had goes with it, unless the new one has it too
                if (otherScope && !Statistics(s, "", kpis, out _, tallies).Any(o => o.value == stat.stringValue)) stat.stringValue = "";
                var options = Statistics(s, stat.stringValue, kpis, out int now, tallies);
                string chosen = options[EditorGUILayout.Popup("Statistic", now, options.Select(o => o.label).ToArray())].value;
                if (s == MetricScope.Element && Prefixes.Contains(chosen))
                {
                    bool state = chosen == "state:";
                    string value = stat.stringValue.StartsWith(chosen, StringComparison.Ordinal) ? stat.stringValue.Substring(chosen.Length) : state ? "PROCESSING" : "";
                    stat.stringValue = chosen + EditorGUILayout.TextField(new GUIContent(state ? "State" : "Member",
                        state ? "Share of time in this state." : "A public number of the engine element (property or method without parameters), e.g. GetMeanServiceTime."), value);
                }
                else stat.stringValue = chosen;
                EditorGUILayout.EndVertical();
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Metric " + (i + 1));
                if (remove) { list.DeleteArrayElementAtIndex(i); break; }
            }
            bool add = GUILayout.Button("+ Metric");
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "+ Metric");
            if (add) list.InsertArrayElementAtIndex(list.arraySize);
        }

        /// <summary>
        /// What Validate answered of an Experimenter or an Optimizer, said under its buttons until its setup changes. Kept
        /// beside the inspector, which is made again when the scene is opened again to make a layout.
        /// </summary>
        internal sealed class Answer
        {
            private string text, of;
            private bool valid;

            private static string At(Component c) => c.gameObject.scene.path + "|" + SimuLean.Unity.Editor.SimuLeanCommands.PathOf(c.transform) + "|" + c.GetType().Name;

            public void Say(Component of, string problem, IEnumerable<string> notes)
            {
                valid = problem == null;
                text = problem ?? "The set-up is valid." + string.Concat((notes ?? Enumerable.Empty<string>()).Select(n => "\n• " + n));
                this.of = At(of);
            }

            /// <summary>The setup has changed: the answer was about the one before.</summary>
            public void Forget() => of = null;

            public void Draw(Component of)
            {
                if (this.of == At(of)) EditorGUILayout.HelpBox(text, valid ? MessageType.Info : MessageType.Warning);
            }
        }

        // ── how long and how many at once ──

        /// <summary>The length of each run, with the clock's written under it while the field leaves it to the clock.</summary>
        internal static void RunTime(SerializedProperty runTime)
        {
            EditorGUILayout.PropertyField(runTime, new GUIContent($"Run Time ({SimuLeanGUI.TimeUnit})", "Simulated time of each run. 0 = the Max Simulation Time of the Simulation Clock, and it follows it when it changes."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Run Time");
            var clock = UnitySimClock.Instance;
            if (runTime.doubleValue > 0) { if (SimuLeanGUI.Duration(runTime.doubleValue).Contains("(")) Under(SimuLeanGUI.Duration(runTime.doubleValue)); }
            else Under(clock != null ? $"0 = as the Simulation Clock: {SimuLeanGUI.Duration(clock.MaxTime)}" : "0 = as the Simulation Clock, and this scene has none");
        }

        /// <summary>The time each run simulates, as text; null when nothing says it.</summary>
        internal static string EachRun(SerializedProperty runTime)
        {
            var clock = UnitySimClock.Instance;
            double time = runTime.doubleValue > 0 ? runTime.doubleValue : clock != null ? clock.MaxTime : 0;
            return time > 0 ? SimuLeanGUI.Duration(time) : null;
        }

        internal static void Threads(SerializedProperty threads)
        {
            EditorGUILayout.PropertyField(threads, new GUIContent("Threads", "Runs simulated at once; 1 = one after another. 0 = automatic: half the logical processors (about one per " +
                "physical core), 1 to 16. More threads than physical cores rarely help: the runs are bound by memory."));
            if (threads.intValue == 0) Under($"0 = automatic: {Study.DefaultThreads} at once on this computer");
        }

        // a note under a field, where its value is
        private static void Under(string note) => EditorGUILayout.LabelField(" ", note, EditorStyles.miniLabel);

        /// <summary>How a run goes, or how it ended: a bar while it runs, a message when it could not start or failed, else a line.</summary>
        internal static void RunState(bool running, float progress, string status)
        {
            if (running) EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false, 18), progress, status);
            else if (status.StartsWith("Invalid", StringComparison.Ordinal) || status.StartsWith("Failed", StringComparison.Ordinal)) EditorGUILayout.HelpBox(status, MessageType.Error);
            else EditorGUILayout.LabelField("Status", status, EditorStyles.wordWrappedLabel);
        }

        /// <summary>Every algorithm there is, by the name it is shown with.</summary>
        internal static IReadOnlyList<(Type type, string name)> Algorithms()
            => algorithms ??= TypeCache.GetTypesDerivedFrom<AlgorithmSettings>().Where(t => !t.IsAbstract).OrderBy(t => t.Name)
                                       .Select(t => (t, ((AlgorithmSettings)Activator.CreateInstance(t)).DisplayName)).ToList();
        private static List<(Type, string)> algorithms;

        /// <summary>Choice of the algorithm (every <see cref="AlgorithmSettings"/> subclass) and its settings.</summary>
        public static void Algorithm(SerializedProperty algorithm)
        {
            var types = Algorithms().Select(a => a.type).ToList();
            var names = Algorithms().Select(a => a.name).ToArray();
            object current = algorithm.managedReferenceValue;
            int index = current != null ? types.IndexOf(current.GetType()) : -1;
            int chosen = EditorGUILayout.Popup("Algorithm", index, names);
            if (chosen != index && chosen >= 0)
            {
                algorithm.managedReferenceValue = Activator.CreateInstance(types[chosen]);
                return;
            }
            if (current == null) return;
            string goodFor = (current as AlgorithmSettings)?.GoodFor;
            if (!string.IsNullOrEmpty(goodFor)) EditorGUILayout.LabelField(" ", goodFor, EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel++;
            var it = algorithm.Copy();
            var end = it.GetEndProperty();
            if (it.NextVisible(true))
                while (!SerializedProperty.EqualContents(it, end)) { EditorGUILayout.PropertyField(it, true); if (!it.NextVisible(false)) break; }
            EditorGUI.indentLevel--;
        }
    }
}
