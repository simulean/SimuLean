using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <i>SimuLean ▸ Element Table</i>: elements of one type with a row each and a column for each setting; the first row sets a
    /// value in all of them. The cells are the inspector's own fields, so they check, undo and mark what they change alike; lists
    /// and groups of settings stay in the inspector. (Drawn with IMGUI for that reason: the settings' drawers are.)
    /// </summary>
    internal sealed class ElementTableWindow : EditorWindow
    {
        private const float Row = 22f, Names = 170f;

        [SerializeField] private List<SElement> elements = new List<SElement>();
        [SerializeField] private bool every, wholeType;
        [SerializeField] private Vector2 scroll;

        private SElementInspector inspector;                            // says which settings the type has, and edits them all
        private readonly List<SerializedObject> rows = new List<SerializedObject>();
        private List<string> columns = new List<string>();
        private int unshown;
        private Vector2Int drawn, held = new Vector2Int(-1, -1);       // the rows in view, and those there were when typing began
        private readonly List<int> order = new List<int>();

        [MenuItem(SimuLeanMenu.Root + "Element Table", priority = SimuLeanMenu.Windows + 5)]
        private static void OpenMenu()
        {
            var selected = ElementTypes.Groups(Selection.gameObjects).FirstOrDefault();
            bool whole = selected == null || selected.Count == 1;
            if (selected != null && whole) selected = ElementTypes.AllLike(selected[0]);
            Open(selected ?? ElementTypes.Groups(UnityCompat.FindAll<SElement>().Select(e => e.gameObject)).FirstOrDefault() ?? new List<SElement>()).wholeType = whole;
        }

        /// <summary>Shows <paramref name="elements"/>, all of one type.</summary>
        public static ElementTableWindow Open(IEnumerable<SElement> elements)
        {
            var w = GetWindow<ElementTableWindow>("Element Table");
            w.minSize = new Vector2(420, 160);
            w.Show(elements);
            return w;
        }

        internal void Show(IEnumerable<SElement> shown)
        {
            wholeType = false;
            Take(shown);
            scroll = Vector2.zero;
            Read();
            Repaint();
        }

        /// <summary>Shows every element of the type of <paramref name="one"/>, those added later too.</summary>
        internal void ShowType(SElement one) { Show(ElementTypes.AllLike(one)); wholeType = true; }
        internal int Rows => elements.Count;

        private void Take(IEnumerable<SElement> shown)
        {
            elements = shown.Where(e => e != null).ToList();
            elements.Sort((a, b) => EditorUtility.NaturalCompare(a.name, b.name));   // Weld 2 before Weld 10
        }

        // one deleted, brought back or added: "All" says all of the type
        internal void Follow()
        {
            var one = elements.FirstOrDefault(e => e != null);
            if (wholeType && one != null && !EditorGUIUtility.editingTextField && ElementTypes.AllLike(one) is var now && !new HashSet<SElement>(now).SetEquals(elements)) { Take(now); Read(); }
            Repaint();
        }

        internal IReadOnlyList<string> Columns => columns;
        internal bool Every { set { every = value; Read(); } }

        private void OnEnable() { titleContent = new GUIContent("Element Table"); Undo.undoRedoPerformed += Follow; EditorApplication.hierarchyChanged += Follow; Read(); }
        private void OnDisable() { Undo.undoRedoPerformed -= Follow; EditorApplication.hierarchyChanged -= Follow; Forget(); }
        private void OnInspectorUpdate() => Repaint();   // what the inspector or a tool changes meanwhile

        private void Forget()
        {
            foreach (var r in rows) r.Dispose();
            rows.Clear();
            if (inspector != null) DestroyImmediate(inspector);
            inspector = null;
        }

        private void Read()
        {
            Forget();
            columns = new List<string>();
            elements.RemoveAll(e => e == null);
            if (elements.Count == 0) return;
            inspector = UnityEditor.Editor.CreateEditor(elements.Cast<UnityEngine.Object>().ToArray()) as SElementInspector;
            if (inspector == null) return;
            foreach (var e in elements) rows.Add(new SerializedObject(e));
            var fields = inspector.ParameterFields();
            var cells = fields.Where(f => FitsACell(inspector.serializedObject.FindProperty(f))).ToList();
            var more = inspector.InMore();
            var changed = new HashSet<string>(inspector.Changed(cells));
            columns = cells.Where(f => every || !more.Contains(f) || changed.Contains(f)).ToList();
            unshown = cells.Count - columns.Count;
        }

        private static bool IsDistribution(SerializedProperty p) => p.type == nameof(RandomProcessConfig);

        private static bool FitsACell(SerializedProperty p)
            => IsDistribution(p) || p.propertyType != SerializedPropertyType.Generic && p.propertyType != SerializedPropertyType.ManagedReference
                                    && p.propertyType != SerializedPropertyType.AnimationCurve;

        private float Width(string field)
        {
            var p = inspector.serializedObject.FindProperty(field);
            float w = IsDistribution(p) ? 260f : p.propertyType == SerializedPropertyType.Boolean ? 50f
                    : p.propertyType == SerializedPropertyType.Integer || p.propertyType == SerializedPropertyType.Float ? 80f
                    : p.propertyType == SerializedPropertyType.Enum ? 130f : 160f;
            return Mathf.Max(w, EditorStyles.miniBoldLabel.CalcSize(new GUIContent(inspector.LabelText(field))).x + 12f);
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Layout && (elements.Any(e => e == null) || elements.Count > 0 && inspector == null)) Read();
            Bar();
            if (inspector == null || elements.Count == 0)
            {
                EditorGUILayout.HelpBox("No elements: choose a type above, or select some and press Selection.", MessageType.Info);
                return;
            }
            if (Event.current.type == EventType.Layout)
            {
                inspector.serializedObject.Update();
                foreach (var r in rows) r.Update();
            }
            EditorGUI.indentLevel = 0;
            var area = GUILayoutUtility.GetRect(0, 100000, 0, 100000);
            var widths = columns.Select(Width).ToList();
            var grid = new Rect(area.x + Names, area.y + Row * 2, area.width - Names, area.height - Row * 2);
            var inside = new Rect(0, 0, widths.Sum(), rows.Count * Row);

            // the names of the settings and the row for all: they move sideways only
            EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, Row * 2), new Color(0.5f, 0.5f, 0.5f, 0.15f));
            GUI.Label(new Rect(area.x + 6, area.y + Row, Names - 8, Row), new GUIContent($"All {rows.Count}", "A value set here goes to every row"), EditorStyles.boldLabel);
            GUI.BeginClip(new Rect(grid.x, area.y, grid.width - 14, Row * 2));
            float x = -scroll.x;
            for (int c = 0; c < columns.Count; x += widths[c], c++)
            {
                var p = inspector.serializedObject.FindProperty(columns[c]);
                GUI.Label(new Rect(x + 3, 0, widths[c] - 4, Row), new GUIContent(inspector.LabelText(columns[c]), p.tooltip), EditorStyles.miniBoldLabel);
                Cell(new Rect(x + 3, Row + 2, widths[c] - 8, EditorGUIUtility.singleLineHeight), p);
            }
            GUI.EndClip();
            if (inspector.serializedObject.ApplyModifiedProperties()) foreach (var r in rows) r.Update();

            // whose row it is: moves up and down only
            int first = Mathf.Max(0, (int)(scroll.y / Row)), last = Mathf.Min(rows.Count - 1, first + (int)(position.height / Row) + 1);   // the layout event does not know the grid yet
            GUI.BeginClip(new Rect(area.x, grid.y, Names, grid.height));
            for (int i = first; i <= last; i++)
                if (elements[i] != null && GUI.Button(new Rect(4, i * Row - scroll.y + 1, Names - 8, Row - 3), new GUIContent(elements[i].name, "Select it"), EditorStyles.miniButtonLeft))
                {
                    Selection.activeGameObject = elements[i].gameObject;
                    EditorGUIUtility.PingObject(elements[i].gameObject);
                }
            GUI.EndClip();

            // only the rows in view are drawn, and a field knows itself by its order: while one is typed in, the rows there were go first, so that
            // scrolling does not make it the field of another row
            if (Event.current.type == EventType.Layout)
            {
                bool typing = EditorGUIUtility.editingTextField && focusedWindow == this;
                if (typing && held.x < 0) held = drawn;
                else if (!typing && held.x >= 0) { if (held != new Vector2Int(first, last)) GUIUtility.keyboardControl = 0; held = new Vector2Int(-1, -1); }
                drawn = new Vector2Int(first, last);
                order.Clear();
                if (held.x >= 0) for (int i = held.x; i <= Mathf.Min(held.y, rows.Count - 1); i++) order.Add(i);
                for (int i = first; i <= last; i++) if (held.x < 0 || i < held.x || i > held.y) order.Add(i);
            }
            scroll = GUI.BeginScrollView(grid, scroll, inside);
            bool any = false;
            foreach (int i in order)
            {
                if (i >= rows.Count) continue;
                if (i % 2 == 1) EditorGUI.DrawRect(new Rect(0, i * Row, inside.width, Row), new Color(0.5f, 0.5f, 0.5f, 0.06f));
                x = 0;
                for (int c = 0; c < columns.Count; x += widths[c], c++)
                    Cell(new Rect(x + 3, i * Row + 2, widths[c] - 8, EditorGUIUtility.singleLineHeight), rows[i].FindProperty(columns[c]));
                any |= rows[i].ApplyModifiedProperties();
            }
            GUI.EndScrollView();
            if (any) inspector.serializedObject.Update();
        }

        private void Bar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var name = new GUIContent(elements.Count > 0 && elements[0] != null ? ElementTypes.NameOf(elements[0]) : "Type", "All the elements of a type in the scene");
                var r = GUILayoutUtility.GetRect(name, EditorStyles.toolbarDropDown, GUILayout.Width(170));
                if (GUI.Button(r, name, EditorStyles.toolbarDropDown))
                {
                    var menu = new GenericMenu();
                    foreach (var g in ElementTypes.Groups(UnityCompat.FindAll<SElement>().Select(e => e.gameObject).Distinct()))
                    {
                        var one = g[0];
                        menu.AddItem(new GUIContent($"{ElementTypes.NameOf(one)} ({g.Count})"), false, () => { if (one != null) ShowType(one); });
                    }
                    menu.DropDown(r);
                }
                if (GUILayout.Button(new GUIContent("Selection", "The selected elements (of the type there are most of)"), EditorStyles.toolbarButton))
                {
                    var g = ElementTypes.Groups(Selection.gameObjects).FirstOrDefault();
                    if (g != null) Show(g);
                }
                bool now = GUILayout.Toggle(every, new GUIContent("All settings", "Also the seldom used ones that nobody has changed"), EditorStyles.toolbarButton);
                if (now != every) Every = now;
                GUILayout.FlexibleSpace();
                if (unshown > 0 && !every) GUILayout.Label($"{unshown} more at their default", EditorStyles.miniLabel);
            }
        }

        // a heading or a space declared over a field belongs to the inspector: here it would push the field onto the next row
        private static void Plain(Rect r, SerializedProperty p)
        {
            float above = EditorGUI.GetPropertyHeight(p, GUIContent.none, false) - EditorGUIUtility.singleLineHeight;
            if (above <= 1f) { EditorGUI.PropertyField(r, p, GUIContent.none); return; }
            GUI.BeginClip(r);
            EditorGUI.PropertyField(new Rect(0, -above, r.width, r.height + above), p, GUIContent.none);
            GUI.EndClip();
        }

        // the limits a whole number declares; false when a drawer of its own edits it
        private static bool Limits(SerializedProperty p, out double least, out double most)
        {
            (least, most) = (int.MinValue, int.MaxValue);
            var field = SElementInspector.FieldOf(p.serializedObject.targetObject.GetType(), p.propertyPath);
            if (field == null || field.FieldType != typeof(int)) return false;
            foreach (PropertyAttribute a in field.GetCustomAttributes(typeof(PropertyAttribute), true))
                if (a is MinAttribute min) least = min.min;
                else if (a is RangeAttribute range) (least, most) = (range.min, range.max);
                else if (!(a is HeaderAttribute || a is SpaceAttribute || a is TooltipAttribute)) return false;
            return true;
        }

        private static void Cell(Rect r, SerializedProperty p)
        {
            if (!IsDistribution(p))
            {
                if (p.propertyType == SerializedPropertyType.Float && p.type == "double") SimuLeanGUI.Number(r, p, GUIContent.none);
                else if (p.propertyType == SerializedPropertyType.Integer && Limits(p, out double least, out double most)) SimuLeanGUI.Whole(r, p, least, most);
                else Plain(r, p);
                return;
            }
            var kind = p.FindPropertyRelative("strategyType");
            EditorGUI.PropertyField(new Rect(r.x, r.y, 100, r.height), kind, GUIContent.none);
            if (kind.hasMultipleDifferentValues) return;
            var type = (RandomProcessType)kind.enumValueIndex;
            if (DistributionCurve.Problem(p, type) is string problem)
            {
                EditorGUI.DrawRect(new Rect(r.x, r.yMax, r.width, 2), new Color(0.9f, 0.35f, 0.3f));
                GUI.Label(r, new GUIContent("", problem));
            }
            var rest = new Rect(r.x + 104, r.y, r.width - 104, r.height);
            if (type == RandomProcessType.Expression)
            {
                var e = p.FindPropertyRelative("expression");
                EditorGUI.BeginProperty(rest, GUIContent.none, e);
                EditorGUI.BeginChangeCheck();
                string text = EditorGUI.DelayedTextField(rest, e.stringValue);
                if (EditorGUI.EndChangeCheck()) e.stringValue = text;
                EditorGUI.EndProperty();
                return;
            }
            var values = RandomProcessConfigDrawer.Parameters(type);
            if (values.Length == 0) { GUI.Label(rest, "in the inspector", EditorStyles.miniLabel); return; }
            float w = rest.width / values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                var q = p.FindPropertyRelative(values[i].field);
                var cell = new Rect(rest.x + i * w, rest.y, w - 3, rest.height);
                if (q.propertyType == SerializedPropertyType.Float) SimuLeanGUI.Number(cell, q, GUIContent.none);
                else if (q.propertyType == SerializedPropertyType.Integer) SimuLeanGUI.Whole(cell, q);
                else EditorGUI.PropertyField(cell, q, GUIContent.none);
                GUI.Label(cell, new GUIContent("", values[i].label));   // which one it is, on hover
            }
        }
    }
}
