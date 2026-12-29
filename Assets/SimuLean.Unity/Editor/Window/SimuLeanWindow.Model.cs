using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    public partial class SimuLeanWindow
    {
        private static GUIStyle badgeStyle;

        private void DrawModel()
        {
            EditorGUILayout.BeginHorizontal();
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            if (GUILayout.Button(new GUIContent("Organize", "Moves the SimuLean objects at the scene root into their groups."), EditorStyles.miniButton, GUILayout.Width(70)))
                ModelHierarchy.OrganizeOpenScenes();
            if (GUILayout.Button(new GUIContent("Map", "Opens the Model Map: the model drawn by its flow or as in the scene, with the decisions of what you choose."), EditorStyles.miniButton, GUILayout.Width(40)))
                ModelMapWindow.Open();
            DrawFoldAll();
            EditorGUILayout.EndHorizontal();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawFirstSteps();
            DrawLayouts();
            int problems = 0;
            problemsOf.Clear();   // counted once for each time it is drawn: for its row and for its headings
            foreach (string group in ModelHierarchy.Groups)
            {
                // one row per object, with its SimuLean components (the clock's object holds the clock and its views)
                var objects = ObjectsOf(group).Where(c => Matches(c.gameObject.name, c.GetType().Name))
                                              .GroupBy(c => c.gameObject).ToList();
                if (objects.Count == 0) continue;
                bool searching = !string.IsNullOrEmpty(search);
                if (objects.Count <= RowsOfAKind)
                {
                    int wrong = objects.Sum(ProblemsOf);
                    problems += wrong;
                    if (Fold("Model." + group, group, GroupColor(group), Noted(objects.Count, wrong), found: searching))
                        foreach (var o in objects) DrawModelRow(o.ToList());
                    continue;
                }
                // a long list is one line for each kind, opened one by one
                var kinds = objects.GroupBy(o => TypeName(Main(o.ToList()))).OrderBy(k => k.Key, System.StringComparer.Ordinal)
                                   .Select(k => (name: k.Key, objects: k.ToList(), wrong: k.Sum(ProblemsOf))).ToList();
                problems += kinds.Sum(k => k.wrong);
                if (!Fold("Model." + group, group, GroupColor(group), Noted(objects.Count, kinds.Sum(k => k.wrong)), found: searching)) continue;
                foreach (var kind in kinds)
                    if (Fold($"Model.{group}.{kind.name}", kind.name, GroupColor(group), Noted(kind.objects.Count, kind.wrong), open: false, found: searching, level: 1))
                        foreach (var o in kind.objects) DrawModelRow(o.ToList(), 14);
            }
            if (problems > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.HelpBox($"{problems} problem(s) in the model: select an element marked ⚠ — its inspector says how to fix it.", MessageType.Warning);
                if (GUILayout.Button(new GUIContent("Check…", "Everything wrong in the model, with where and how to fix it."), GUILayout.Width(80), GUILayout.Height(38))) ModelProblemsWindow.Open();
                EditorGUILayout.EndHorizontal();
            }
            DrawConnectionList();
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Objects a group lists as they are; with more, by kind.</summary>
        internal const int RowsOfAKind = 20;

        private static string Noted(int count, int wrong) => wrong > 0 ? $"⚠ {wrong}   {count}" : count.ToString();
        private readonly Dictionary<SElement, int> problemsOf = new Dictionary<SElement, int>();
        private int ProblemsOf(IEnumerable<Component> components)
        {
            var element = components.OfType<SElement>().FirstOrDefault();
            if (element == null) return 0;
            return problemsOf.TryGetValue(element, out int known) ? known : problemsOf[element] = ElementChecks.ProblemCount(element);
        }
        private static Component Main(List<Component> components) => components.Find(x => x is SElement) ?? components.Find(x => x is UnitySimClock) ?? components[0];

        /// <summary>The scene objects of a hierarchy group (whatever their parent).</summary>
        private IEnumerable<Component> ObjectsOf(string group)
        {
            IEnumerable<Component> found = group == "Flow"
                ? InScenes<SElement>().Cast<Component>()
                : tools.Where(t => ModelHierarchy.GroupOf(t.type) == group)
                       .SelectMany(t => UnityCompat.FindAll(t.type, true).OfType<Component>()
                                                    .Where(c => c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c)));
            return found.OrderBy(c => c.gameObject.name, System.StringComparer.Ordinal);
        }

        private void DrawModelRow(List<Component> components, float indent = 0)
        {
            var c = Main(components);
            if (badgeStyle == null) badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = new Color(1f, 0.75f, 0.2f) } };
            int problems = ProblemsOf(components);
            bool selected = Selection.activeGameObject == c.gameObject;
            var r = EditorGUILayout.GetControlRect();
            r.xMin += indent;
            if (selected) EditorGUI.DrawRect(r, new Color(0.24f, 0.48f, 0.9f, 0.35f));
            string type = string.Join(" · ", components.Select(TypeName));
            float w = r.width;
            if (GUI.Button(new Rect(r.x + 10, r.y, w * 0.5f, r.height), c.gameObject.name, EditorStyles.label)) Select(c);
            GUI.Label(new Rect(r.x + 10 + w * 0.5f, r.y, w * 0.5f - 90, r.height), new GUIContent(type, type), EditorStyles.miniLabel);
            if (problems > 0) GUI.Label(new Rect(r.xMax - 64, r.y, 40, r.height), new GUIContent($"⚠ {problems}", "Something to check: see its inspector"), badgeStyle);
            if (GUI.Button(new Rect(r.xMax - 20, r.y, 20, r.height), new GUIContent("×", "Remove from the scene (Undo brings it back)"), EditorStyles.miniButton))
            {
                Notice.Show(this, $"'{c.gameObject.name}' is removed: Undo brings it back");
                Undo.DestroyObjectImmediate(c.gameObject);
                GUIUtility.ExitGUI();
            }
        }

        private static string TypeName(Component c)
            => c.GetType().GetCustomAttributes(typeof(SimuLeanElementAttribute), false).OfType<SimuLeanElementAttribute>().FirstOrDefault()?.DisplayName
               ?? c.GetType().GetCustomAttributes(typeof(SimuLeanToolAttribute), false).OfType<SimuLeanToolAttribute>().FirstOrDefault()?.DisplayName
               ?? c.GetType().Name;

        private void DrawConnectionList()
        {
            var all = ConnectionModel.All();
            if (!Fold("Model.Connections", "Connections", GroupColor("Flow"), all.Count.ToString(), open: false)) return;
            if (GUILayout.Button(new GUIContent("Connect tool", "Edit the connections in the Scene view (Shift+C)"), EditorStyles.miniButton, GUILayout.Width(90)))
                SimuLeanConnectTool.Activate();
            foreach (var kind in all.Select(c => c.Kind).Distinct())
            {
                var ofKind = all.Where(c => c.Kind == kind).ToList();
                if (!Fold("Model.Connections." + kind, ConnectionModel.Label(kind), ConnectionModel.ColorOf(ConnectionModel.GroupOf(kind)), ofKind.Count.ToString(),
                          open: ofKind.Count <= RowsOfAKind, level: 1)) continue;
                foreach (var c in ofKind)
                {
                    var r = EditorGUILayout.GetControlRect();
                    EditorGUI.DrawRect(new Rect(r.x + 4, r.y + 6, 6, 6), ConnectionModel.ColorOf(ConnectionModel.GroupOf(kind)));
                    if (GUI.Button(new Rect(r.x + 14, r.y, r.width - 40, r.height), $"{c.From.name} → {c.To.name}", EditorStyles.label))
                        Select(c.Owner);
                    if (GUI.Button(new Rect(r.xMax - 20, r.y, 20, r.height), new GUIContent("×", "Remove the connection"), EditorStyles.miniButton))
                    {
                        ConnectionModel.Remove(c);
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }
    }
}
