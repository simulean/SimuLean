using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What the inspector shows first: the element's figures under its name, its usual settings, and the others folded in
    /// <i>More</i>, which names those that differ from the default — so nothing set is out of sight.
    /// </summary>
    public abstract partial class SElementInspector
    {
        /// <summary>For an inspector that draws its own fields: the parameters <see cref="DrawMore"/> draws. The remaining
        /// fields of other elements are divided by themselves: the first ones declared in sight, the others in More.</summary>
        protected virtual string[] MoreFields => Array.Empty<string>();

        /// <summary>Draws <see cref="MoreFields"/> (also those shown only under a condition).</summary>
        protected virtual void DrawMore() { }

        /// <summary>False for a setting that <see cref="DrawMore"/> leaves out now, as another one makes it of no use: More says so of one changed.</summary>
        protected virtual bool IsUsed(string field) => true;

        /// <summary>The fields among <see cref="DrawnFields"/> that <see cref="DrawVisual"/> draws and are not seen to be visual
        /// by their kind.</summary>
        protected virtual string[] VisualFields => Array.Empty<string>();

        /// <summary>The label this inspector gives to a field, when it is not the field's own name.</summary>
        protected virtual string LabelOf(string field) => null;

        /// <summary>The distribution that says how fast the element works, for the figures of the header (null = none now).</summary>
        protected virtual string TimeField => ParameterFields().FirstOrDefault(f => !InMore().Contains(f) && Prop(f).type == nameof(RandomProcessConfig));

        // parameters in sight of an element whose inspector declares none; a few more than these are not worth folding
        private const int InSight = 8, NotWorthFolding = 2;
        private static readonly string[] SeldomUsed = { "workNodes", "walkBy" };

        private List<string> parameterFields;
        private HashSet<string> moreSet;
        private string changedNote;
        private List<(string value, string what)> figures;

        internal string LabelText(string field) => LabelOf(field) ?? Prop(field)?.displayName ?? field;

        /// <summary>The element's own parameters: neither the shared sections' fields, nor how it looks, nor the hidden ones.</summary>
        internal List<string> ParameterFields()
        {
            if (parameterFields != null) return parameterFields;
            parameterFields = new List<string>();
            var it = serializedObject.GetIterator();
            for (bool enter = true; it.NextVisible(enter); enter = false)
                if (!SharedFields.Contains(it.name) && !IsVisual(it) && Array.IndexOf(HiddenFields, it.name) < 0 && Array.IndexOf(VisualFields, it.name) < 0)
                    parameterFields.Add(it.name);
            return parameterFields;
        }

        /// <summary>The parameters folded in <i>More</i>.</summary>
        internal HashSet<string> InMore()
        {
            if (moreSet != null) return moreSet;
            moreSet = new HashSet<string>(MoreFields);
            var rest = ParameterFields().Where(f => !Covered.Contains(f)).ToList();
            moreSet.UnionWith(rest.Where(f => Array.IndexOf(SeldomUsed, f) >= 0));
            rest.RemoveAll(moreSet.Contains);
            if (rest.Count > InSight + NotWorthFolding) moreSet.UnionWith(rest.Skip(InSight));
            return moreSet;
        }

        /// <summary>Those of <paramref name="fields"/> with a value that is not the default of the element's type, in any of the
        /// elements inspected.</summary>
        internal List<string> Changed(IEnumerable<string> fields)
        {
            var defaults = ElementDefaults.Of(target.GetType());
            return fields.Where(f => Prop(f) is SerializedProperty p
                                     && (p.hasMultipleDifferentValues || defaults.TryGetValue(f, out string d) && ElementDefaults.Text(p) != d)).ToList();
        }

        private void DrawParametersLeft()
        {
            remainingDrawn = true;
            var more = InMore();
            foreach (var p in Remaining(false)) if (!more.Contains(p.name)) SimuLeanGUI.Field(p, Label(p));
            if (more.Count == 0) return;

            if (Event.current.type == EventType.Layout || changedNote == null)
            {
                var changed = Changed(ParameterFields().Where(more.Contains));
                changedNote = changed.Count == 0 ? "" : $"{changed.Count} changed: " + string.Join(", ", changed.Select(f => LabelText(f) + (IsUsed(f) ? "" : " (not used now)")));
            }
            string key = "SimuLean.More." + target.GetType().Name;
            var r = EditorGUILayout.GetControlRect();
            bool open = SessionState.GetBool(key, false);
            bool now = EditorGUI.Foldout(r, open, "More", true);
            GuidedTour.Frame(r, Key("More"));
            if (now != open) SessionState.SetBool(key, now);
            // beside the name, over the foldout: what is set in there
            var note = new Rect(r.x + 60 + EditorGUI.indentLevel * 15, r.y, r.width - 60 - EditorGUI.indentLevel * 15, r.height);
            GUI.Label(note, new GUIContent(changedNote, changedNote), SimuLeanGUI.Noticed);
            if (!now) return;
            EditorGUI.indentLevel++;
            DrawMore();
            foreach (var p in Remaining(false)) if (more.Contains(p.name)) SimuLeanGUI.Field(p, Label(p));
            EditorGUI.indentLevel--;
        }

        private GUIContent Label(SerializedProperty p) => new GUIContent(LabelText(p.name), p.tooltip);

        // ── figures under the name ───────────────────────────────────────────

        // while editing, what the element is set to; in Play, the first results of its panel
        private void DrawFigures()
        {
            if (Event.current.type == EventType.Layout || figures == null) figures = (Application.isPlaying ? LiveFigures() : SetFigures()).Take(3).ToList();
            if (figures.Count > 0) SimuLeanGUI.Figures(figures);
        }

        internal IEnumerable<(string value, string what)> SetFigures()
        {
            var capacity = Prop("capacity");
            if (capacity != null && ParameterFields().Contains("capacity"))
            {
                string n = capacity.propertyType == SerializedPropertyType.Integer ? capacity.intValue.ToString()
                         : capacity.propertyType == SerializedPropertyType.Float ? SimuLeanGUI.Format(capacity.doubleValue) : null;
                if (n != null) yield return (n, LabelText("capacity").ToLowerInvariant());
            }
            string time = TimeField;
            if (time != null)
            {
                var p = Prop(time);
                var type = (RandomProcessType)p.FindPropertyRelative("strategyType").enumValueIndex;
                double mean = RandomProcessConfigDrawer.Mean(p, type);
                if (DistributionCurve.Problem(p, type) != null) yield return ("—", LabelText(time).ToLowerInvariant());
                else if (!double.IsNaN(mean)) yield return (DistributionCurve.Short(mean) + " " + SimuLeanGUI.TimeUnit, LabelText(time).ToLowerInvariant());
            }
            if (!Element.HasOutput || Element.sendTo != SElement.SendMode.Elements || Element.nextElements == null) yield break;
            var next = Element.nextElements.Where(x => x != null).ToList();
            if (next.Count == 1) yield return ("→ " + next[0].name, "next");
            else if (next.Count > 1) yield return ("→ " + next.Count, "next elements");
        }

        private IEnumerable<(string value, string what)> LiveFigures()
        {
            var e = Element.GetElement();
            var clock = UnitySimClock.Instance;
            if (e == null || clock == null || clock.clock == null) return Enumerable.Empty<(string, string)>();
            var ctx = new ElementInspectorContext { Clock = clock.clock, Owner = Element.gameObject, Now = clock.clock.GetSimulationTime() };
            return ElementInspectorReport.Build(e, ctx, withCharts: false).Kpis.Where(k => !k.Header && !string.IsNullOrEmpty(k.Value))
                                         .Select(k => (k.Value, k.Label.ToLowerInvariant()));
        }

        // ── several elements ─────────────────────────────────────────────────

        private void DrawMultiTools()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Table…", "One row for each element, its settings side by side"))) ElementTableWindow.Open(Elements);
                var content = new GUIContent("Copy settings from…", "Gives the others the parameters, labels, setup and teams of one of them. " +
                                                                     "Connections, places and looks stay each one's own.");
                var r = GUILayoutUtility.GetRect(content, EditorStyles.popup);
                if (!GUI.Button(r, content, EditorStyles.popup)) return;
                var menu = new GenericMenu();
                foreach (var e in Elements)
                {
                    var from = e;
                    menu.AddItem(new GUIContent(from.name.Replace("/", "∕")), false, () => CopySettings(from, Elements.ToList(), CopiedFields()));
                }
                menu.DropDown(r);
            }
        }

        private static readonly string[] SharedCopied = { "entryLabels", "exitLabels", "setup", "processBy", "transportBy" };

        /// <summary>What <see cref="CopySettings"/> takes: the settings that do not say where an element stands.</summary>
        internal List<string> CopiedFields()
            => ParameterFields().Where(f => !Connects(FieldOf(target.GetType(), f)?.FieldType, 0)).Concat(SharedCopied).Where(f => Prop(f) != null).ToList();

        internal static System.Reflection.FieldInfo FieldOf(Type type, string name)
        {
            for (; type != null; type = type.BaseType)
                if (type.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly) is System.Reflection.FieldInfo f) return f;
            return null;
        }

        // whether a value of this type can say another element, a list or a place, at any depth (by the type: an empty one counts too)
        private static bool Connects(Type type, int depth)
        {
            if (type == null || depth > 6) return false;
            if (type.IsArray) return Connects(type.GetElementType(), depth + 1);
            if (type.IsGenericType) return type.GetGenericArguments().Any(a => Connects(a, depth + 1));
            if (typeof(Object).IsAssignableFrom(type))
                return typeof(SElement).IsAssignableFrom(type) || typeof(UnitySimList).IsAssignableFrom(type) || typeof(UnityTransportNode).IsAssignableFrom(type) || typeof(Transform).IsAssignableFrom(type)
                       || type == typeof(GameObject) || type.IsAssignableFrom(typeof(MonoBehaviour));
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type.Namespace == null || !type.Namespace.StartsWith("SimuLean", StringComparison.Ordinal)) return false;
            return type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                       .Any(f => !f.IsNotSerialized && (f.IsPublic || f.IsDefined(typeof(SerializeField), true)) && Connects(f.FieldType, depth + 1));
        }

        /// <summary>Gives <paramref name="fields"/> of <paramref name="from"/> to the other elements, in one undo step.</summary>
        internal static void CopySettings(SElement from, IList<SElement> to, IList<string> fields)
        {
            int group = Undo.GetCurrentGroup(), done = 0;
            using (var source = new SerializedObject(from))
                foreach (var e in to)
                {
                    if (e == from || e == null) continue;
                    using (var so = new SerializedObject(e))
                    {
                        foreach (string f in fields) so.CopyFromSerializedProperty(source.FindProperty(f));
                        so.ApplyModifiedProperties();
                        done++;
                    }
                }
            Undo.SetCurrentGroupName("Copy settings from " + from.name);
            Undo.CollapseUndoOperations(group);
            SimuLeanGUI.NotifyApplied("Settings of " + from.name, done, ElementTypes.NameOf(from));
        }
    }

    /// <summary>The settings a new element of each type starts with, as texts to compare.</summary>
    internal static class ElementDefaults
    {
        private static readonly Dictionary<Type, Dictionary<string, string>> known = new Dictionary<Type, Dictionary<string, string>>();

        /// <summary>Field → <see cref="Text"/> of its default (read once per type and editor session).</summary>
        public static Dictionary<string, string> Of(Type type)
        {
            if (known.TryGetValue(type, out var fields)) return fields;
            known[type] = fields = new Dictionary<string, string>();
            // never active, never saved and gone at once: the scene does not notice it
            var go = new GameObject("Defaults") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                go.SetActive(false);
                var c = go.AddComponent(type);
                if (c == null) return fields;
                using (var so = new SerializedObject(c))
                {
                    var it = so.GetIterator();
                    for (bool enter = true; it.NextVisible(enter); enter = false) fields[it.name] = Text(it);
                }
            }
            finally { Object.DestroyImmediate(go); }
            return fields;
        }

        /// <summary>The value of a property with everything inside it, as a text.</summary>
        public static string Text(SerializedProperty p)
        {
            var b = new StringBuilder();
            Write(p, b);
            return b.ToString();
        }

        private static void Write(SerializedProperty p, StringBuilder b)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.LayerMask: case SerializedPropertyType.Character:
                    b.Append(p.longValue); return;
                case SerializedPropertyType.Enum: case SerializedPropertyType.ArraySize: b.Append(p.intValue); return;
                case SerializedPropertyType.Boolean: b.Append(p.boolValue); return;
                case SerializedPropertyType.Float: b.Append(p.doubleValue.ToString("R", inv)); return;
                case SerializedPropertyType.String: b.Append('"').Append(p.stringValue).Append('"'); return;
                case SerializedPropertyType.ObjectReference: b.Append(p.objectReferenceValue == null ? "none" : UnityCompat.ObjectId(p.objectReferenceValue).ToString()); return;
                case SerializedPropertyType.AnimationCurve:
                    foreach (var k in p.animationCurveValue.keys) b.Append(k.time.ToString("R", inv)).Append(':').Append(k.value.ToString("R", inv)).Append(' ');
                    return;
                case SerializedPropertyType.Generic: case SerializedPropertyType.ManagedReference: break;
                default: b.Append(p.boxedValue); return;
            }
            b.Append('{');
            var end = p.GetEndProperty();
            var c = p.Copy();
            for (bool enter = true; c.NextVisible(enter) && !SerializedProperty.EqualContents(c, end); enter = false)
            {
                b.Append(c.name).Append('=');
                Write(c, b);
                b.Append(';');
            }
            b.Append('}');
        }
    }
}
