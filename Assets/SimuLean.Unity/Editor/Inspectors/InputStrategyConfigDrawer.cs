using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Admission of an element the rule on one line (its description as the tooltip),
    /// then only the fields the rule needs; a condition shows its error when it has one.
    /// </summary>
    [CustomPropertyDrawer(typeof(InputStrategyConfig))]
    public class InputStrategyConfigDrawer : PropertyDrawer
    {
        private static float Line => EditorGUIUtility.singleLineHeight;
        private static float Gap => EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            var typeProp = property.FindPropertyRelative("strategyType");
            var type = (InputStrategyType)typeProp.enumValueIndex;
            var r = new Rect(position.x, position.y, position.width, Line);
            EditorGUI.PropertyField(r, typeProp, new GUIContent(label.text, Description(type)));
            // several objects with different rules: only the rule (the fields of one are not the other's)
            if (typeProp.hasMultipleDifferentValues) { EditorGUI.EndProperty(); return; }

            EditorGUI.indentLevel++;
            switch (type)
            {
                case InputStrategyType.SingleLabel:
                    r.y += Line + Gap;
                    EditorGUI.PropertyField(r, property.FindPropertyRelative("singleLabelName"), new GUIContent("Label"));
                    r.y += Line + Gap;
                    EditorGUI.PropertyField(r, property.FindPropertyRelative("singleLabelValue"),
                        new GUIContent("Value", "Empty = the value of the first item admitted."));
                    break;
                case InputStrategyType.MultiLabel:
                {
                    var pairs = property.FindPropertyRelative("multiLabelPairs");
                    r.y += Line + Gap;
                    r.height = EditorGUI.GetPropertyHeight(pairs, true);
                    EditorGUI.PropertyField(r, pairs, new GUIContent("Label = value", "Admitted when ANY pair matches (e.g. color=red, size=10)."), true);
                    break;
                }
                case InputStrategyType.Condition:
                {
                    var cond = property.FindPropertyRelative("condition");
                    r.y += Line + Gap;
                    var content = new GUIContent("Condition", "Admits the item when it holds, e.g. item.color == 'red' && item.weight <= element.maxWeight");
                    r.height = EditorGUI.GetPropertyHeight(cond, content);
                    EditorGUI.PropertyField(r, cond, content);
                    break;
                }
            }
            // merge priority, whatever the rule
            var prio = property.FindPropertyRelative("priority");
            r.y += r.height + Gap;
            r.height = EditorGUI.GetPropertyHeight(prio, true);
            EditorGUI.PropertyField(r, prio, new GUIContent("Inputs served first", prio.tooltip), true);
            if (prio.arraySize > 0)
            {
                r.y += r.height + Gap;
                r.height = Line;
                var limit = property.FindPropertyRelative("priorityLimit");
                EditorGUI.PropertyField(r, limit, new GUIContent("Items in a row (0 = strict)", limit.tooltip));
            }
            EditorGUI.indentLevel--;
            EditorGUI.EndProperty();
        }

        private static float PriorityHeight(SerializedProperty property)
        {
            var prio = property.FindPropertyRelative("priority");
            return Gap + EditorGUI.GetPropertyHeight(prio, true) + (prio.arraySize > 0 ? Gap + Line : 0);
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var typeProp = property.FindPropertyRelative("strategyType");
            if (typeProp.hasMultipleDifferentValues) return Line;
            var type = (InputStrategyType)typeProp.enumValueIndex;
            float rule;
            switch (type)
            {
                case InputStrategyType.SingleLabel: rule = Line * 3 + Gap * 2; break;
                case InputStrategyType.MultiLabel: rule = Line + Gap + EditorGUI.GetPropertyHeight(property.FindPropertyRelative("multiLabelPairs"), true); break;
                case InputStrategyType.Condition:
                    rule = Line + Gap + EditorGUI.GetPropertyHeight(property.FindPropertyRelative("condition"), new GUIContent("Condition")); break;
                default: rule = Line; break;
            }
            return rule + PriorityHeight(property);
        }


        public static string Description(InputStrategyType type)
        {
            switch (type)
            {
                case InputStrategyType.Default: return "Admits every item.";
                case InputStrategyType.SingleLabel: return "Admits the items with a label value.";
                case InputStrategyType.MultiLabel: return "Admits the items matching any of the label = value pairs.";
                case InputStrategyType.Condition: return "Admits the items for which a condition holds.";
                default: return "";
            }
        }
    }
}
