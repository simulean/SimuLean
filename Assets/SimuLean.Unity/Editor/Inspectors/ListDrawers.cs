using System.Collections.Generic;
using SimuLean.Collections;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>One list field on one line: name | kind | source (label, built-in or formula) | monitor.</summary>
    [CustomPropertyDrawer(typeof(ListFieldSpec))]
    public class ListFieldSpecDrawer : PropertyDrawer
    {
        /// <summary>The built-in fields for their popup, with the saved one: a list also reads item.x and origin.x of any x, which are not listed.</summary>
        internal static List<(string value, string label)> BuiltIns(string saved, out int selected)
        {
            var options = new List<(string value, string label)>();
            foreach (string field in SimList.BuiltInFields) options.Add((field, field));
            string text = (saved ?? "").Trim();
            if (text.Length == 0) { selected = 0; return options; }
            int found = options.FindIndex(o => o.value == text);
            if (found < 0 && (text.StartsWith("item.", System.StringComparison.Ordinal) || text.StartsWith("origin.", System.StringComparison.Ordinal)))
            {
                options.Add((saved, text));
                found = options.Count - 1;
            }
            selected = SimuLeanGUI.KeepSaved(options, saved, found);
            return options;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

        public override void OnGUI(Rect r, SerializedProperty property, GUIContent label)
        {
            var name = property.FindPropertyRelative("name");
            var kind = property.FindPropertyRelative("kind");
            var source = property.FindPropertyRelative("source");
            var monitor = property.FindPropertyRelative("monitor");

            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            float x = r.x, w = r.width;
            var rName = new Rect(x, r.y, w * 0.24f, r.height);
            var rKind = new Rect(x + w * 0.25f, r.y, w * 0.2f, r.height);
            var rSource = new Rect(x + w * 0.46f, r.y, w * 0.44f, r.height);
            var rMon = new Rect(x + w * 0.91f, r.y, w * 0.09f, r.height);

            name.stringValue = EditorGUI.TextField(rName, name.stringValue);
            if (string.IsNullOrEmpty(name.stringValue))
                EditorGUI.LabelField(rName, "name", EditorStyles.centeredGreyMiniLabel);
            EditorGUI.BeginChangeCheck();
            EditorGUI.PropertyField(rKind, kind, GUIContent.none);
            // the label or the formula it was is not a built-in field
            if (EditorGUI.EndChangeCheck() && (ListFieldKind)kind.enumValueIndex == ListFieldKind.BuiltIn && System.Array.IndexOf(SimList.BuiltInFields, source.stringValue) < 0)
                source.stringValue = SimList.BuiltInFields[0];

            switch ((ListFieldKind)kind.enumValueIndex)
            {
                case ListFieldKind.BuiltIn:
                {
                    var options = BuiltIns(source.stringValue, out int now);
                    source.stringValue = options[EditorGUI.Popup(rSource, now, options.ConvertAll(o => o.label).ToArray())].value;
                    break;
                }
                case ListFieldKind.Expression:
                {
                    source.stringValue = EditorGUI.TextField(rSource, source.stringValue);
                    var check = ExpressionField.Check(source.stringValue, "listField");
                    string error = check.Severity == ExpressionField.Severity.Error || check.Severity == ExpressionField.Severity.Warning ? check.Message : null;
                    if (string.IsNullOrEmpty(source.stringValue))
                        EditorGUI.LabelField(rSource, "formula, e.g. prio * 10 + age", EditorStyles.centeredGreyMiniLabel);
                    else if (error != null)
                        EditorGUI.LabelField(rSource, new GUIContent("", error), EditorStyles.helpBox);
                    break;
                }
                default:
                    source.stringValue = EditorGUI.TextField(rSource, source.stringValue);
                    if (string.IsNullOrEmpty(source.stringValue))
                        EditorGUI.LabelField(rSource, "label (= name)", EditorStyles.centeredGreyMiniLabel);
                    break;
            }
            monitor.boolValue = EditorGUI.ToggleLeft(rMon, new GUIContent("Mon", "Monitor: record its values on push and pull"), monitor.boolValue);
            EditorGUI.indentLevel = indent;
        }

    }

    /// <summary>
    /// Query builder for a pull: one row per condition (field ▾ / operator ▾ / value), add / remove, and the
    /// order (field ▾, highest first). Fields come from the list the query reads (sibling <c>pullFromList</c>
    /// or <c>list</c> property); "(other…)" allows any item label.
    /// </summary>
    [CustomPropertyDrawer(typeof(ListQuerySpec))]
    public class ListQuerySpecDrawer : PropertyDrawer
    {
        private const string Other = "(other…)";
        private const string ListDefault = "(list default)";
        private static readonly string[] OpLabels = { "==", "!=", "<", "<=", ">", ">=" };
        private static float Line => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (OrderOnly(property)) return Line * 2;   // label, order
            int conditions = property.FindPropertyRelative("conditions").arraySize;
            return Line * (3 + conditions);   // label, conditions, "+ condition", order
        }

        // A resource team's request / resource order: only the order is used.
        private static bool OrderOnly(SerializedProperty p)
            => p.serializedObject.targetObject is UnityResourceTeam && (p.name == "requestOrder" || p.name == "resourceOrder");

        public override void OnGUI(Rect r, SerializedProperty property, GUIContent label)
        {
            List<string> fields = FieldsFor(property);
            var conditions = property.FindPropertyRelative("conditions");
            var orderBy = property.FindPropertyRelative("orderBy");
            var descending = property.FindPropertyRelative("descending");

            var row = new Rect(r.x, r.y, r.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(row, label, EditorStyles.boldLabel);
            int indent = EditorGUI.indentLevel;
            Rect inner = EditorGUI.IndentedRect(new Rect(r.x, r.y, r.width, r.height));
            EditorGUI.indentLevel = 0;

            if (OrderOnly(property))
            {
                row = new Rect(inner.x + 12, r.y + Line, inner.width - 12, EditorGUIUtility.singleLineHeight);
                DrawOrder(row, orderBy, descending, fields);
                EditorGUI.indentLevel = indent;
                return;
            }

            int remove = -1;
            for (int i = 0; i < conditions.arraySize; i++)
            {
                row = new Rect(inner.x + 12, r.y + Line * (i + 1), inner.width - 12, EditorGUIUtility.singleLineHeight);
                var c = conditions.GetArrayElementAtIndex(i);
                float w = row.width;
                FieldPopup(new Rect(row.x, row.y, w * 0.4f, row.height), c.FindPropertyRelative("field"), fields, null);
                var op = c.FindPropertyRelative("op");
                EditorGUI.showMixedValue = op.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                int opIndex = EditorGUI.Popup(new Rect(row.x + w * 0.41f, row.y, w * 0.14f, row.height), op.enumValueIndex, OpLabels);
                if (EditorGUI.EndChangeCheck()) op.enumValueIndex = opIndex;
                var value = c.FindPropertyRelative("value");
                EditorGUI.showMixedValue = value.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                string valueText = EditorGUI.TextField(new Rect(row.x + w * 0.56f, row.y, w * 0.36f, row.height), value.stringValue);
                if (EditorGUI.EndChangeCheck()) value.stringValue = valueText;
                EditorGUI.showMixedValue = false;
                if (GUI.Button(new Rect(row.x + w * 0.93f, row.y, w * 0.07f, row.height), "−")) remove = i;
            }
            if (remove >= 0) conditions.DeleteArrayElementAtIndex(remove);

            row = new Rect(inner.x + 12, r.y + Line * (conditions.arraySize + 1), 110, EditorGUIUtility.singleLineHeight);
            if (GUI.Button(row, "+ condition"))
            {
                conditions.InsertArrayElementAtIndex(conditions.arraySize);
                var c = conditions.GetArrayElementAtIndex(conditions.arraySize - 1);
                c.FindPropertyRelative("field").stringValue = fields.Count > 0 ? fields[0] : "";
                c.FindPropertyRelative("op").enumValueIndex = (int)ListOp.Equal;
                c.FindPropertyRelative("value").stringValue = "";
            }

            row = new Rect(inner.x + 12, r.y + Line * (conditions.arraySize + 2), inner.width - 12, EditorGUIUtility.singleLineHeight);
            DrawOrder(row, orderBy, descending, fields);
            EditorGUI.indentLevel = indent;
        }

        private static void DrawOrder(Rect row, SerializedProperty orderBy, SerializedProperty descending, List<string> fields)
        {
            EditorGUI.LabelField(new Rect(row.x, row.y, 60, row.height), "Order by");
            FieldPopup(new Rect(row.x + 62, row.y, row.width * 0.5f, row.height), orderBy, fields, ListDefault);
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(orderBy.stringValue) && !orderBy.hasMultipleDifferentValues))
            {
                EditorGUI.showMixedValue = descending.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                bool high = EditorGUI.ToggleLeft(new Rect(row.x + 70 + row.width * 0.5f, row.y, row.width * 0.5f - 70, row.height),
                                                 "Highest first", descending.boolValue);
                if (EditorGUI.EndChangeCheck()) descending.boolValue = high;
                EditorGUI.showMixedValue = false;
            }
        }

        // Popup over the list's fields (+ an optional empty choice); a value not in the list is edited as text. Several
        // objects with different values show "—" and are written only when a value is chosen.
        private static void FieldPopup(Rect r, SerializedProperty prop, List<string> fields, string emptyChoice)
        {
            if (prop.hasMultipleDifferentValues)
            {
                var choices = new List<string>();
                if (emptyChoice != null) choices.Add(emptyChoice);
                choices.AddRange(fields);
                EditorGUI.showMixedValue = true;
                EditorGUI.BeginChangeCheck();
                int pick = EditorGUI.Popup(r, -1, choices.ToArray());
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck() && pick >= 0) prop.stringValue = emptyChoice != null && pick == 0 ? "" : choices[pick];
                return;
            }
            var options = new List<string>();
            if (emptyChoice != null) options.Add(emptyChoice);
            options.AddRange(fields);
            options.Add(Other);
            string current = prop.stringValue ?? "";
            int index = emptyChoice != null && current.Length == 0 ? 0 : options.IndexOf(current);
            bool custom = index < 0 || (index == options.Count - 1);
            if (custom)
            {
                float half = r.width * 0.55f;
                prop.stringValue = EditorGUI.TextField(new Rect(r.x, r.y, half, r.height), current);
                int pick = EditorGUI.Popup(new Rect(r.x + half + 2, r.y, r.width - half - 2, r.height), options.Count - 1, options.ToArray());
                if (pick != options.Count - 1) prop.stringValue = emptyChoice != null && pick == 0 ? "" : options[pick];
                return;
            }
            int chosen = EditorGUI.Popup(r, index, options.ToArray());
            if (chosen == options.Count - 1) prop.stringValue = current.Length > 0 && !fields.Contains(current) ? current : "label";
            else prop.stringValue = emptyChoice != null && chosen == 0 ? "" : options[chosen];
        }

        // The list this query reads: the sibling "pullFromList" (SElement) or "list" (combiner list input).
        private static List<string> FieldsFor(SerializedProperty property)
        {
            string path = property.propertyPath;
            // Resource teams: request order → request fields; resource order / a requirement's query → member fields.
            if (property.serializedObject.targetObject is UnityResourceTeam owner)
                return property.name == "requestOrder" ? RequestFields() : MemberFields(owner);
            int req = path.IndexOf(".requirements.", System.StringComparison.Ordinal);
            if (req >= 0)
            {
                var team = property.serializedObject.FindProperty(path.Substring(0, req) + ".team");
                return MemberFields(team?.objectReferenceValue as UnityResourceTeam);
            }
            int dot = path.LastIndexOf('.');
            string parent = dot >= 0 ? path.Substring(0, dot + 1) : "";
            foreach (string sibling in new[] { "pullFromList", "list" })
            {
                var p = property.serializedObject.FindProperty(parent + sibling);
                if (p != null && p.objectReferenceValue is UnitySimList list) return list.AvailableFields();
            }
            return new List<string>(SimList.BuiltInFields);
        }

        private static List<string> RequestFields()
        {
            var f = new List<string>(SimuLean.Collections.ListFields.Request) { "origin.name" };
            foreach (var b in SimList.BuiltInFields) if (!f.Contains(b)) f.Add(b);
            return f;
        }

        private static List<string> MemberFields(UnityResourceTeam team)
        {
            var f = new List<string>(SimuLean.Collections.ListFields.Member);
            if (team != null)
                foreach (var m in team.members)
                    if (m?.properties != null)
                        foreach (var l in m.properties)
                        {
                            int eq = l?.IndexOf('=') ?? -1;
                            string n = eq > 0 ? l.Substring(0, eq).Trim() : null;
                            if (!string.IsNullOrEmpty(n) && !f.Contains(n)) f.Add(n);
                        }
            return f;
        }
    }
}
