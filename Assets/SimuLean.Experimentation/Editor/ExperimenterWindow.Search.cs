using System.Linq;
using UnityEditor;
using UnityEngine;
using SimuLean.Optimization;
using SimuLean.Optimization.Editor;
using SimuLean.Optimization.Evaluator;
using SimuLean.Experimentation.Controller;
using SimuLean.Unity.Editor;

namespace SimuLean.Experimentation.Editor
{
    /// <summary>
    /// The search for the best values in the Experiments window: the same tabs as an experiment, with the objective and its
    /// algorithm in the place of the scenarios. An experiment and a search keep their own parameters and metrics, and either
    /// starts from those of the other.
    /// </summary>
    public partial class ExperimenterWindow
    {
        internal const int ObjectiveTab = ScenariosTab;
        /// <summary>Whether a new window starts with the search.</summary>
        internal static bool StartWithSearch;
        private static readonly GUIContent[] Modes =
        {
            new GUIContent("Experimenter", "Runs the model with the values you give and compares what comes out."),
            new GUIContent("Optimizer", "Searches the parameter values that give the best result."),
        };
        private static readonly GUIContent[] SearchTabs =
        {
            new GUIContent("Parameters", "What the search may change, and between which values"),
            new GUIContent("Objective", "What is best, and the algorithm that looks for it"),
            new GUIContent("Metrics", "What is measured in each run"),
            new GUIContent("Runs", "How long, how many and how they run"),
            new GUIContent("Results", "The best values found by the last search"),
        };

        [SerializeField] private bool optimise = StartWithSearch;
        [SerializeField] private Optimizer optimizer;
        [SerializeField] private string optimizerPath;
        private SerializedObject searchSo;

        [MenuItem("CONTEXT/Optimizer/Set Up and Run")]
        private static void OpenSearchFromContext(MenuCommand command) => Open(command.context as Optimizer);

        /// <summary>Opens the window on a search, at a tab (none given: the objective, or the parameters while there is none), on
        /// the next editor tick as <see cref="Open(Experimenter, int)"/> does.</summary>
        public static void Open(Optimizer target, int tabIndex = -1)
        {
            EditorApplication.delayCall += () =>
            {
                var w = GetWindow<ExperimenterWindow>();
                w.minSize = new Vector2(560, 260);
                if (target != null) w.SetTarget(target);
                w.optimise = true;
                if (tabIndex < 0) tabIndex = w.optimizer != null && w.optimizer.Parameters.Count == 0 ? ParametersTab : ObjectiveTab;
                w.tab = Mathf.Clamp(tabIndex, 0, SearchTabs.Length - 1);
                w.Show();
                w.Focus();
            };
        }

        private void SetTarget(Optimizer target)
        {
            if (target == optimizer) return;
            optimizer = target;
            optimizerPath = target != null ? SimuLeanCommands.PathOf(target.transform) : null;
            searchSo = null;
        }

        private void SearchGUI()
        {
            if (optimizer == null && !string.IsNullOrEmpty(optimizerPath) && GameObject.Find(optimizerPath) is GameObject again && again.GetComponent<Optimizer>() is Optimizer found && found != null)
                optimizer = found;
            if (optimizer == null && Event.current.type == EventType.Layout)
            {
                var all = SimuLean.Unity.UnityCompat.FindAll<Optimizer>();
                if (all.Length == 1) SetTarget(all[0]);
            }
            if (optimizer == null)
            {
                EditorGUILayout.HelpBox("A search runs the model with many values, each chosen from what the ones before gave, and keeps the best.", MessageType.Info);
                var there = SimuLean.Unity.UnityCompat.FindAll<Optimizer>();
                foreach (var o in there)
                    if (GUILayout.Button("Open '" + o.name + "'")) SetTarget(o);
                if (there.Length == 0 && GUILayout.Button("New search", GUILayout.Height(28)))
                {
                    SetTarget(SimuLeanWindow.CreateTool<Optimizer>("Optimizer"));
                    tab = ParametersTab;
                }
                return;
            }
            if (searchSo == null || searchSo.targetObject != optimizer) searchSo = new SerializedObject(optimizer);
            searchSo.Update();
            var parameters = searchSo.FindProperty("parameters");

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            Named(optimizer);
            string each = SpecGUI.EachRun(searchSo.FindProperty("runTime"));
            GUILayout.Label($"{(optimizer.CompareWith.Count > 0 ? $"{optimizer.CompareWith.Count + 1} algorithms compared" : optimizer.Algorithm != null ? optimizer.Algorithm.DisplayName : "no algorithm")} · {(each != null ? $"each run {each} · " : "")}{optimizer.Parameters.Count} parameter(s) · {optimizer.Metrics.Count} metric(s)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            ExperimenterEditor.LayoutNotice();
            int newTab = SimuLeanGUI.Tabs(tab, SearchTabs);
            GuidedTour.FrameTabs(GUILayoutUtility.GetLastRect(), SearchTabs, Framed);
            using var rows = SimuLeanGUI.RoomyRows.Begin();
            using var body = new EditorGUILayout.VerticalScope(SimuLeanGUI.Body);
            if (newTab != tab) { tab = newTab; GUIUtility.keyboardControl = 0; }
            switch (tab)
            {
                case ParametersTab:
                    ParameterCards(parameters, optimizer.Parameters, true, "the search tries values within each range", parameters.DeleteArrayElementAtIndex, optimizer);
                    break;
                case ObjectiveTab: DrawObjective(); break;
                case MetricsTab: DrawMetrics(searchSo.FindProperty("metrics"), optimizer.Metrics, optimizer); break;
                case RunsTab:
                    listScroll = EditorGUILayout.BeginScrollView(listScroll);
                    OptimizerEditor.RunFields(searchSo);
                    EditorGUILayout.EndScrollView();
                    break;
                default:
                    listScroll = EditorGUILayout.BeginScrollView(listScroll);
                    OptimizerEditor.Result(optimizer);
                    EditorGUILayout.EndScrollView();
                    break;
            }
            if (searchSo.targetObject == null) return;
            if (searchSo.ApplyModifiedProperties()) OptimizerEditor.ForgetValidation();
            OptimizerEditor.RunRow(searchSo, optimizer);
            if (!optimizer.IsRunning && optimizer.HasBest && tab != ResultsTab && GUILayout.Button("See results")) tab = ResultsTab;
            EditorGUILayout.Space(4);
        }

        private void DrawObjective()
        {
            listScroll = EditorGUILayout.BeginScrollView(listScroll);
            EditorGUILayout.BeginHorizontal();
            string measured = optimizer.Metrics.Count == 0 ? "none yet: the fitness needs one" : string.Join(", ", optimizer.Metrics.Select(m => StudyOptions.NameOf(m.name ?? "") is string word && word != m.name ? $"{m.name} (in the fitness {word})" : m.name));
            EditorGUILayout.LabelField(new GUIContent("Metrics", "What is measured in each run: the fitness is written with their names."), new GUIContent(measured, measured));
            if (GUILayout.Button(new GUIContent("Edit…", "Opens the Metrics tab."), GUILayout.Width(80))) { tab = MetricsTab; GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            OptimizerEditor.Heading("What is best");
            OptimizerEditor.ObjectiveFields(searchSo);
            EditorGUILayout.EndScrollView();
        }

        // what the window shows: its name, which opens the list of the scene's others and a new one, and the way to it
        private static void Named(Component shown)
        {
            string kind = shown is Optimizer ? "Optimizer" : "Experimenter";
            var name = new GUIContent(shown.gameObject.name, $"The {kind} shown: click to change to another of this scene, or to add one. The window also follows the selection.");
            var r = GUILayoutUtility.GetRect(name, EditorStyles.toolbarDropDown, GUILayout.MinWidth(110), GUILayout.MaxWidth(240));
            if (EditorGUI.DropdownButton(r, name, FocusType.Keyboard, EditorStyles.toolbarDropDown)) Others(shown, kind).DropDown(r);
            if (GUILayout.Button(new GUIContent("Select", "Select it in the Hierarchy."), EditorStyles.toolbarButton, GUILayout.Width(50)))
            { Selection.activeGameObject = shown.gameObject; EditorGUIUtility.PingObject(shown); }
            GUILayout.FlexibleSpace();
        }

        /// <summary>A copy beside it, with everything it is set up with: to try another algorithm on the same problem.</summary>
        internal static GameObject Duplicate(Component shown)
        {
            var copy = Instantiate(shown.gameObject, shown.transform.parent);
            copy.name = GameObjectUtility.GetUniqueNameForSibling(shown.transform.parent, shown.name);
            copy.transform.SetSiblingIndex(shown.transform.GetSiblingIndex() + 1);
            Undo.RegisterCreatedObjectUndo(copy, "Duplicate " + shown.name);
            return Selection.activeGameObject = copy;
        }

        private static GenericMenu Others(Component shown, string kind)
        {
            var menu = new GenericMenu();
            var all = shown is Optimizer ? SimuLean.Unity.UnityCompat.FindAll<Optimizer>().Cast<Component>() : SimuLean.Unity.UnityCompat.FindAll<Experimenter>();
            foreach (var c in all.OrderBy(c => c.name, System.StringComparer.OrdinalIgnoreCase))
                menu.AddItem(new GUIContent(c.name.Replace('/', '∕')), c == shown, () => { if (c != null) Selection.activeGameObject = c.gameObject; });   // the window follows it
            menu.AddSeparator("");
            menu.AddItem(new GUIContent($"Duplicate This {kind}"), false, () => { if (shown != null) Duplicate(shown); });
            menu.AddItem(new GUIContent("New " + kind), false, () =>
            {
                if (shown is Optimizer) SimuLeanWindow.CreateTool<Optimizer>(kind); else SimuLeanWindow.CreateTool<Experimenter>(kind);
            });
            return menu;
        }

        // ── one starts from the other ────────────────────────────────────────

        // the button that fills the empty lists of one from the other's
        private static void OfferTheOthers(Component to)
        {
            var from = to is Optimizer
                ? SimuLean.Unity.UnityCompat.FindAll<Experimenter>().FirstOrDefault(e => Lends(e.Parameters.Count, e.Metrics.Count, to))
                : (Component)SimuLean.Unity.UnityCompat.FindAll<Optimizer>().FirstOrDefault(o => Lends(o.Parameters.Count, o.Metrics.Count, to));
            if (from == null) return;
            bool take = GUILayout.Button(new GUIContent($"Take those of '{from.name}'",
                "Copies its parameters and its metrics to the lists that are empty here. A copy: changing one does not change the other."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Take those of");
            if (!take) return;
            TakeFrom(from, to);
            GUIUtility.ExitGUI();   // the lists drawn are no longer the ones there are
        }

        private static bool Lends(int parameters, int metrics, Component to)
        {
            var (ownParameters, ownMetrics) = to is Optimizer o ? (o.Parameters.Count, o.Metrics.Count) : (((Experimenter)to).Parameters.Count, ((Experimenter)to).Metrics.Count);
            return ownParameters == 0 && parameters > 0 || ownMetrics == 0 && metrics > 0;
        }

        /// <summary>Copies the parameters and the metrics of one to the empty lists of the other. An experiment has no ranges: a
        /// search takes the one suggested around each present value.</summary>
        internal static void TakeFrom(Component from, Component to)
        {
            var source = new SerializedObject(from);
            var target = new SerializedObject(to);
            foreach (string name in new[] { "parameters", "metrics" })
            {
                var theirs = source.FindProperty(name);
                var own = target.FindProperty(name);
                if (own.arraySize > 0) continue;
                own.arraySize = theirs.arraySize;
                for (int i = 0; i < theirs.arraySize; i++)
                {
                    object copy = theirs.GetArrayElementAtIndex(i).boxedValue;
                    // the ranges an experiment holds are the ones a new parameter has, chosen by nobody
                    if (to is Optimizer && copy is ParameterSpec spec && SpecGUI.Info(spec) is ParameterInfo info && !info.IsText) { spec.min = info.Min; spec.max = info.Max; }
                    own.GetArrayElementAtIndex(i).boxedValue = copy;
                }
            }
            // a search with nothing to look for yet: the first of what the experiment measured, to be read and changed
            if (target.FindProperty("fitness") is SerializedProperty fitness && fitness.stringValue.Length == 0 && target.FindProperty("metrics") is SerializedProperty taken && taken.arraySize > 0)
                fitness.stringValue = taken.GetArrayElementAtIndex(0).FindPropertyRelative("name").stringValue is string first ? StudyOptions.NameOf(first) : "";
            target.ApplyModifiedProperties();
        }
    }
}
