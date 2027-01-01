using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The inspector standard of every SimuLean element: a header (type, module, state in Play) with the
    /// problems found and their fix, then the sections <b>Parameters → Flow → Resources → Visual → Statistics</b>
    /// (statistics in Play only, the same KPIs as the run-time element panel, <see cref="ElementInspectorReport"/>).
    /// An element's inspector only says what goes into Parameters and Visual (and its own checks); the rest is shared.
    /// <para>Several elements of one type selected: every serialized field edits them all (mixed values show "—", one undo
    /// step per change, a notification says how many took the change); what belongs to one element — its connections, its
    /// location node, its reactions, live statistics, buttons that build or act on one object — is summarised read-only.
    /// Each concrete inspector carries <c>[CanEditMultipleObjects]</c> (Unity does not inherit it).</para>
    /// </summary>
    public abstract partial class SElementInspector : UnityEditor.Editor
    {
        /// <summary>The element's parameters (capacity, times, rules…). Use <see cref="SimuLeanGUI.Field"/>.</summary>
        protected abstract void DrawParameters();

        /// <summary>How the element looks (item positions, spacing, animator). Empty = no Visual section.</summary>
        protected virtual void DrawVisual() { }
        protected virtual bool HasVisual => true;

        /// <summary>Elements that choose their inputs themselves (Combiner) or never receive (sources) say false.</summary>
        protected virtual bool DrawsReceive => true;

        /// <summary>Element-specific problems of <paramref name="element"/> (added after the shared ones). Called once per
        /// selected element: read the element, not <c>target</c> or <c>serializedObject</c>.</summary>
        protected virtual void CollectIssues(SElement element, List<InspectorIssue> issues) { }

        /// <summary>More of the Flow section (e.g. the combiner's inputs), drawn after the shared fields (one element only).</summary>
        protected virtual void DrawFlowExtra() { }

        /// <summary>More of the Statistics section in Play (live controls, progress), drawn after the KPIs (one element only).</summary>
        protected virtual void DrawPlayExtra() { }

        /// <summary>The fields <see cref="DrawParameters"/>, <see cref="DrawVisual"/> and <see cref="DrawFlowExtra"/> draw
        /// themselves (also those drawn only under a condition). Every other serialized field — but the shared sections' and
        /// <see cref="HiddenFields"/> — is drawn after them by <see cref="DrawRemaining"/> (unless the section called it
        /// itself, at the place it chose), so a field added to an element is never missing from its inspector. An inspector that declares fields must declare every one (<c>InspectorCoverageTests</c>); one that
        /// declares none shows them all among the remaining fields, as the generic inspector does.</summary>
        protected virtual string[] DrawnFields => System.Array.Empty<string>();

        /// <summary>Serialized fields deliberately not drawn (data kept by tooling, e.g. a loaded table's copy).</summary>
        protected virtual string[] HiddenFields => System.Array.Empty<string>();

        /// <summary>Fields the shared sections draw (Flow, Resources, Setup).</summary>
        internal static IEnumerable<string> SharedFieldNames => SharedFields;

        /// <summary>The fields this inspector draws itself or hides (the others are drawn by <see cref="DrawRemaining"/>).</summary>
        internal IEnumerable<string> CoveredFields
        {
            get { foreach (var f in DrawnFields) yield return f; foreach (var f in HiddenFields) yield return f; }
        }

        private HashSet<string> covered;
        private HashSet<string> Covered => covered ?? (covered = new HashSet<string>(CoveredFields));
        private bool remainingDrawn;   // the section being drawn already called DrawRemaining

        /// <summary>The (first) element inspected.</summary>
        protected SElement Element => (SElement)target;

        /// <summary>Several elements are selected: <c>serializedObject</c> edits them all; per-element things are read-only.</summary>
        protected bool Multi => targets != null && targets.Length > 1;

        /// <summary>Every element inspected (one when <see cref="Multi"/> is false).</summary>
        protected IEnumerable<SElement> Elements
        {
            get { foreach (var t in targets) if (t is SElement e) yield return e; }
        }

        protected SerializedProperty Prop(string name) => serializedObject.FindProperty(name);
        private string Key(string section) => target.GetType().Name + "." + section;

        /// <summary>The element type's name in the Library (Queue, Multi-Server…).</summary>
        protected string TypeDisplayName
        {
            get
            {
                var info = target.GetType().GetCustomAttribute<SimuLeanElementAttribute>();
                return info != null ? info.DisplayName : ObjectNames.NicifyVariableName(target.GetType().Name);
            }
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        protected virtual void OnEnable()
        {
            // the connection drawing switch is in the Visual section: its component stays out of the inspector
            if (target == null) return;
            foreach (var el in Elements)
                if (el != null && el.GetComponent<SElementConnectionGizmo>() is SElementConnectionGizmo g)
                    g.hideFlags |= HideFlags.HideInInspector;
            // so is the look: its component holds the data and is drawn only where that section does not show it
            KeepLookInOnePlace();
        }

        private List<StationModel> looks;

        internal bool KeepLookInOnePlace()
        {
            var elements = Elements.ToList();
            looks = elements.Select(e => e.GetComponent<StationModel>()).Where(m => m != null).ToList();
            return StationModelField.Reach(elements, HasVisual);
        }

        protected virtual void OnDisable()
        {
            // the element removed from its object: the station model it leaves is seen again
            if (looks != null) foreach (var sm in looks) StationModelField.PutBack(sm);
        }

        public override void OnInspectorGUI()
        {
            using var rows = SimuLeanGUI.RoomyRows.Begin();
            serializedObject.Update();
            // a station model added or an element changed since the inspector opened
            if (Event.current.type == EventType.Layout && KeepLookInOnePlace())
                EditorApplication.delayCall += () => ActiveEditorTracker.sharedTracker.ForceRebuild();
            DrawElementHeader();

            if (SimuLeanGUI.Section(Key("Parameters"), "Parameters"))
            { EditorGUI.indentLevel++; remainingDrawn = false; DrawParameters(); if (!remainingDrawn) DrawParametersLeft(); DrawProperties(); EditorGUI.indentLevel--; }
            if (SimuLeanGUI.Section(Key("Flow"), "Flow", false, Common(FlowSummary)))
            {
                EditorGUI.indentLevel++;
                if (Multi) DrawFlowMulti();
                else
                {
                    SElementEditorHelper.DrawFlow(serializedObject, DrawsReceive);
                    DrawFlowExtra();
                }
                if (GUI.Button(EditorGUI.IndentedRect(EditorGUILayout.GetControlRect()), new GUIContent("Edit connections in the Scene view (Shift+C)", "Opens the SimuLean Connect tool")))
                    SimuLeanConnectTool.Activate();
                EditorGUI.indentLevel--;
            }
            if (SimuLeanGUI.Section(Key("Resources"), "Resources", false, Common(ResourcesSummary)))
            {
                EditorGUI.indentLevel++;
                if (Multi) DrawResourcesMulti();
                else SElementEditorHelper.DrawResourceFields(serializedObject);
                EditorGUI.indentLevel--;
            }
            // a station's setup before its process: Multi-Server, Combiner, Picking Station
            if (target is ISetupUser && SimuLeanGUI.Section(Key("Setup"), "Setup", false, Common(e => SetupSummary((ISetupUser)e))))
            { EditorGUI.indentLevel++; SElementEditorHelper.DrawSetup(serializedObject); EditorGUI.indentLevel--; }
            // what reacts to this element, and + Reaction (the scene's reactions looked up once for every selected element)
            var reactions = ReactionsSection.Scene();
            if (SimuLeanGUI.Section(Key("Reactions"), "Reactions", false, Common(e => ReactionsSection.Summary(e, reactions))))
            {
                EditorGUI.indentLevel++;
                if (Multi)
                    EditorGUILayout.LabelField("Reactions are listed per element: select one element to see them or add one.",
                                               EditorStyles.wordWrappedMiniLabel);
                else ReactionsSection.Draw(Element);
                EditorGUI.indentLevel--;
            }
            if (HasVisual && SimuLeanGUI.Section(Key("Visual"), "Visual", false))
            { EditorGUI.indentLevel++; StationModelField.Draw(Elements, TypeDisplayName); remainingDrawn = false; DrawVisual(); if (!remainingDrawn) DrawRemaining(true); DrawConnectionSwitch(); EditorGUI.indentLevel--; }
            if (Application.isPlaying && SimuLeanGUI.Section(Key("Statistics"), "Statistics"))
            {
                EditorGUI.indentLevel++;
                if (Multi)
                    EditorGUILayout.LabelField("Statistics are shown per element: select one element.", EditorStyles.wordWrappedMiniLabel);
                else { DrawStatistics(); DrawPlayExtra(); }
                EditorGUI.indentLevel--;
            }

            if (Multi) ApplyToAll();
            else serializedObject.ApplyModifiedProperties();
            SimuLeanGUI.FlushNotice();
        }

        // ── several elements ─────────────────────────────────────────────────

        // Applies the pending edit to every target and, when it changed something, says so once per edit gesture.
        private void ApplyToAll()
        {
            if (!serializedObject.hasModifiedProperties) { serializedObject.ApplyModifiedProperties(); return; }
            var before = new SerializedObject[targets.Length];
            for (int i = 0; i < targets.Length; i++) before[i] = new SerializedObject(targets[i]);   // a copy until Update()
            serializedObject.ApplyModifiedProperties();
            string changed = null;
            for (int i = 0; i < targets.Length && changed == null; i++)
            {
                using (var after = new SerializedObject(targets[i])) changed = FirstChanged(before[i], after);
            }
            foreach (var b in before) b.Dispose();
            if (changed != null) SimuLeanGUI.NotifyApplied(changed, targets.Length, TypeDisplayName);
        }

        // The display name of the first top-level property whose data differs between two copies of one object.
        private static string FirstChanged(SerializedObject before, SerializedObject after)
        {
            var it = before.GetIterator();
            for (bool enter = true; it.Next(enter); enter = false)
            {
                var other = after.FindProperty(it.propertyPath);
                if (other == null || !SerializedProperty.DataEquals(it, other)) return it.displayName;
            }
            return null;
        }

        // A section note shared by the elements, "mixed" when they differ.
        private string Common(System.Func<SElement, string> summary)
        {
            if (!Multi) return summary(Element);
            string first = null;
            bool any = false;
            foreach (var e in Elements)
            {
                string s = summary(e);
                if (!any) { first = s; any = true; }
                else if (s != first) return "mixed";
            }
            return first;
        }

        // Connections are per element; the routing and admission rules are settings and edit them all.
        private void DrawFlowMulti()
        {
            int n = targets.Length;
            EditorGUILayout.HelpBox($"{n} elements — edit connections one at a time or with the Connect tool.", MessageType.None);
            bool allOutput = true, allInput = true;
            foreach (var e in Elements) { allOutput &= e.HasOutput; allInput &= e.HasInput; }
            if (allOutput)
                EditorGUILayout.PropertyField(Prop("outputStrategy"), new GUIContent("Routing",
                    "Which next element gets each item (by the outputs' indexes of each element)."), true);
            if (DrawsReceive && allInput)
                EditorGUILayout.PropertyField(Prop("inputStrategy"), new GUIContent("Admission",
                    "Which items these elements admit (checked before every hand-over)."), true);
        }

        // The location node is where each element stands: shown, not edited; the team uses edit them all.
        private void DrawResourcesMulti()
        {
            int set = 0;
            foreach (var e in Elements) if (e.location != null) set++;
            SimuLeanGUI.Row("Location (node)", Common(e => e.location != null ? e.location.name : "none"),
                            $"set on {set} of {targets.Length} · per element");
            if (target is IProcessResourceUser)
                EditorGUILayout.PropertyField(Prop("processBy"), new GUIContent("Process"));
            EditorGUILayout.PropertyField(Prop("transportBy"), new GUIContent("Transport"));
        }

        /// <summary>The problems of several elements, one line per problem: "2 of 5: …" ("All 5: …" when every element has
        /// it); its fix, when there is one, fixes every element that has it in one undo step.</summary>
        internal static List<InspectorIssue> Aggregate(IList<List<InspectorIssue>> perElement)
        {
            int n = perElement.Count;
            var order = new List<(MessageType, string)>();
            var groups = new Dictionary<(MessageType, string), (int count, string label, List<System.Action> fixes)>();
            foreach (var issues in perElement)
            {
                var seen = new HashSet<(MessageType, string)>();
                foreach (var i in issues)
                {
                    var key = (i.Severity, i.Text);
                    if (!seen.Add(key)) continue;
                    if (!groups.TryGetValue(key, out var g)) { g = (0, i.FixLabel, new List<System.Action>()); order.Add(key); }
                    g.count++;
                    if (i.Fix != null && !g.fixes.Contains(i.Fix)) g.fixes.Add(i.Fix);   // a shared fix (open a tool) runs once
                    if (g.label == null) g.label = i.FixLabel;
                    groups[key] = g;
                }
            }
            var result = new List<InspectorIssue>();
            foreach (var key in order)
            {
                var g = groups[key];
                string prefix = g.count == n ? $"All {n}: " : $"{g.count} of {n}: ";
                System.Action fix = null;
                if (g.fixes.Count > 0)
                {
                    var fixes = g.fixes;
                    fix = () =>
                    {
                        int group = Undo.GetCurrentGroup();
                        foreach (var f in fixes) f();
                        Undo.CollapseUndoOperations(group);
                    };
                }
                result.Add(new InspectorIssue(key.Item1, prefix + key.Item2, g.label, fix));
            }
            return result;
        }

        // ── header and issues ────────────────────────────────────────────────

        // The element's look as its icon: the prefab it was
        // placed from, else the Library's prefab or icon of its type; previews load over a few frames.
        private Texture HeaderIcon(SimuLeanElementAttribute info)
        {
            Object source = target is Component c ? PrefabUtility.GetCorrespondingObjectFromSource(c.gameObject) : null;
            if (source == null && !string.IsNullOrEmpty(info?.Prefab))
                source = AssetDatabase.LoadMainAssetAtPath("Assets/SimuLean.Unity/Prefabs/Elements/" + info.Prefab);
            if (source == null && !string.IsNullOrEmpty(info?.Icon))
                source = AssetDatabase.LoadMainAssetAtPath(LibraryModels.Path(info.Icon) ?? info.Icon);
            if (source is Texture t) return t;
            if (source != null)
            {
                var preview = AssetPreview.GetAssetPreview(source);
                if (preview != null) return preview;
                if (AssetPreview.IsLoadingAssetPreview(UnityCompat.Entity(source))) Repaint();
            }
            return AssetPreview.GetMiniThumbnail(target);
        }

        private void DrawElementHeader()
        {
            var info = target.GetType().GetCustomAttribute<SimuLeanElementAttribute>();
            if (Multi) { DrawMultiHeader(info); return; }
            string title = target.name;
            string subtitle = info != null ? $"{info.DisplayName} · {info.Module}" : target.GetType().Name;
            string badge = null;
            Color color = Color.gray;
            var e = Application.isPlaying ? Element.GetElement() : null;
            if (e != null)
            {
                string s = e.CurrentState.Name;
                badge = (Results.Charts.ChartPalette.StateSymbol(s) + " " + InspectorPalette.StateText(s)).TrimStart();
                color = InspectorPalette.StateColor(s);
            }
            SimuLeanGUI.Header(title, subtitle, badge, color, HeaderIcon(info), info?.Description);
            DrawFigures();

            var issues = new List<InspectorIssue>();
            SharedIssues(Element, issues);
            CollectIssues(Element, issues);
            SimuLeanGUI.Issues(issues);
        }

        // "5 × Queue", the names, and each problem once with how many of the elements have it.
        private void DrawMultiHeader(SimuLeanElementAttribute info)
        {
            var names = new List<string>();
            foreach (var t in targets) { if (names.Count == 4) { names.Add("…"); break; } names.Add(t.name); }
            string subtitle = (info != null ? info.Module + " · " : "") + string.Join(", ", names);
            SimuLeanGUI.Header($"{targets.Length} × {TypeDisplayName}", subtitle, null, Color.gray, HeaderIcon(info));
            EditorGUILayout.LabelField("Changes apply to every selected element; connections, location, reactions and statistics are per element.",
                                       EditorStyles.wordWrappedMiniLabel);

            DrawMultiTools();

            // the "fed" check scans the scene's connections: once for all the selected elements
            var fed = DrawsReceive ? ElementChecks.FedElements() : null;
            var perElement = new List<List<InspectorIssue>>();
            foreach (var el in Elements)
            {
                var issues = new List<InspectorIssue>();
                AllIssues(el, fed, issues);
                perElement.Add(issues);
            }
            SimuLeanGUI.Issues(Aggregate(perElement));
        }

        /// <summary>Every problem of <paramref name="el"/>, an element of this inspector's type (the Model Check window reads them
        /// so, with one scan of the connections for the whole scene in <paramref name="fed"/>).</summary>
        internal void AllIssues(SElement el, ISet<SElement> fed, List<InspectorIssue> issues)
        {
            ElementChecks.Collect(el, issues, DrawsReceive ? fed : null);
            ElementChecks.Distributions(el, issues);
            CollectIssues(el, issues);
        }

        private void SharedIssues(SElement el, List<InspectorIssue> issues)
        {
            ElementChecks.Collect(el, issues, DrawsReceive);
            ElementChecks.Distributions(el, issues);
        }

        private static string FlowSummary(SElement el)
        {
            int outs = 0;
            SElement one = null;
            if (el.nextElements != null) foreach (var x in el.nextElements) if (x != null) { outs++; one = x; }
            string send = !el.HasOutput ? null : el.sendTo == SElement.SendMode.List ? "→ list" : outs == 1 ? "→ " + one.name : $"→ {outs}";
            return send;
        }

        private static string ResourcesSummary(SElement el)
        {
            var parts = new List<string>();
            if (el is IProcessResourceUser && el.processBy?.team != null) parts.Add("process: " + el.processBy.team.name);
            if (el.transportBy?.team != null) parts.Add("transport: " + el.transportBy.team.name);
            return parts.Count > 0 ? string.Join(" · ", parts) : "none";
        }

        private static string SetupSummary(ISetupUser user)
        {
            var s = user.Setup;
            if (s == null || !s.IsUsed) return "none";
            string when = s.when == SetupWhen.LabelChange ? "on change of " + s.label : s.after ? "after each item" : "each item";
            string who = s.keepForProcess ? "process team" : s.setupBy?.team != null ? s.setupBy.team.name : "machine";
            return when + (s.matrix != null ? " · matrix " + s.matrix.TableName : "") + " · " + who;
        }

        // ── shared helpers for element inspectors ────────────────────────────

        private static readonly HashSet<string> SharedFields = new HashSet<string>(SElementEditorHelper.ConnectionFields);
        // HiddenFields of every element: none yet

        /// <summary>
        /// Every serialized field of the element not drawn by the shared sections nor listed in <paramref name="skip"/>,
        /// split by kind: <paramref name="visual"/> = scene references (Transform, GameObject, Animator, materials…) and
        /// layout fields; the others are parameters. Used by the generic inspector and the elements with many fields.
        /// </summary>
        protected void DrawRemaining(bool visual, params string[] skip)
        {
            remainingDrawn = true;
            foreach (var p in Remaining(visual, skip)) SimuLeanGUI.Field(p);
        }

        private IEnumerable<SerializedProperty> Remaining(bool visual, params string[] skip)
        {
            var it = serializedObject.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (SharedFields.Contains(it.name) || Covered.Contains(it.name) || System.Array.IndexOf(skip, it.name) >= 0) continue;
                if (IsVisual(it) == visual) yield return it.Copy();
            }
        }

        private static bool IsVisual(SerializedProperty p)
        {
            if (p.propertyType == SerializedPropertyType.ObjectReference)
            {
                string t = p.type;   // "PPtr<$Transform>"…
                return t.Contains("Transform") || t.Contains("GameObject") || t.Contains("Animator") || t.Contains("Material")
                       || t.Contains("Mesh") || t.Contains("Renderer");
            }
            string n = p.name.ToLowerInvariant();
            return n.Contains("separation") || n.Contains("spacing") || n.Contains("layout") || n.Contains("visual")
                   || n.Contains("color") || n.Contains("colour");
        }

        private void DrawConnectionSwitch()
        {
            if (Multi) { DrawConnectionSwitchMulti(); return; }
            var g = Element.GetComponent<SElementConnectionGizmo>();
            if (g == null) return;
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUILayout.Toggle(new GUIContent("Draw connections", "Draw the connections that start here in the Scene view."), g.showConnections);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(g, "Draw connections");
                g.showConnections = on;
                EditorUtility.SetDirty(g);
            }
        }

        private void DrawConnectionSwitchMulti()
        {
            var gizmos = new List<SElementConnectionGizmo>();
            foreach (var el in Elements) if (el.GetComponent<SElementConnectionGizmo>() is SElementConnectionGizmo g) gizmos.Add(g);
            if (gizmos.Count == 0) return;
            bool first = gizmos[0].showConnections, mixed = false;
            foreach (var g in gizmos) mixed |= g.showConnections != first;
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUILayout.Toggle(new GUIContent("Draw connections", "Draw the connections that start here in the Scene view."), first);
            EditorGUI.showMixedValue = false;
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObjects(gizmos.ToArray(), "Draw connections");
            foreach (var g in gizmos) { g.showConnections = on; EditorUtility.SetDirty(g); }
            SimuLeanGUI.NotifyApplied("Draw connections", gizmos.Count, TypeDisplayName);
        }

        // ── user properties ─────────────────────────────────────────

        private void DrawProperties()
        {
            if (Multi) { DrawPropertiesMulti(); return; }
            var go = Element.gameObject;
            if (go.GetComponent<SElementProperties>() != null) return;   // edited in its own component
            var r = EditorGUILayout.GetControlRect();
            r = EditorGUI.PrefixLabel(r, new GUIContent("Properties", "User properties (key = value) read by expressions, lists and routing."));
            if (GUI.Button(r, "+ Add properties")) Undo.AddComponent<SElementProperties>(go);
        }

        private void DrawPropertiesMulti()
        {
            var missing = new List<GameObject>();
            foreach (var el in Elements) if (el.GetComponent<SElementProperties>() == null) missing.Add(el.gameObject);
            if (missing.Count == 0) return;
            var r = EditorGUILayout.GetControlRect();
            r = EditorGUI.PrefixLabel(r, new GUIContent("Properties", "User properties (key = value) read by expressions, lists and routing."));
            if (!GUI.Button(r, $"+ Add properties ({missing.Count} of {targets.Length} have none)")) return;
            int group = Undo.GetCurrentGroup();
            foreach (var go in missing) Undo.AddComponent<SElementProperties>(go);
            Undo.CollapseUndoOperations(group);
            SimuLeanGUI.NotifyApplied("Properties", missing.Count, TypeDisplayName);
        }

        // ── statistics (Play) ────────────────────────────────────────────────

        private void DrawStatistics()
        {
            var e = Element.GetElement();
            var clock = UnitySimClock.Instance;
            if (e == null || clock == null || clock.clock == null) { EditorGUILayout.LabelField("Not running.", EditorStyles.miniLabel); return; }
            var ctx = new ElementInspectorContext { Clock = clock.clock, Owner = Element.gameObject, Now = clock.clock.GetSimulationTime() };
            var view = ElementInspectorReport.Build(e, ctx, withCharts: false);
            foreach (var row in view.Kpis)
            {
                if (row.Header) SimuLeanGUI.SubHeader(row.Label);
                else SimuLeanGUI.Row(row.Label, row.Value, row.Note, row.Swatch);
            }
        }
    }
}
