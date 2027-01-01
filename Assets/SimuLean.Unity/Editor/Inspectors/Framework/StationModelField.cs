using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The first rows of an element's <i>Visual</i> section: everything about its look. The 3D model that is seen, the looks it
    /// brings by name, its turn and, folded, the parts hidden and what is shown instead of a model. It edits the element's
    /// <see cref="StationModel"/>, adding it when there is none, and builds the model at once, in one undo step for every element
    /// selected. That component holds the data and is not drawn beside the element (<see cref="Reach"/>). A view: nothing here is
    /// a setting of the model.
    /// </summary>
    internal static class StationModelField
    {
        internal const string Label = "3D model";
        internal const float TooSmall = 0.05f, TooLarge = 50f;   // metres

        /// <summary>The settings of a <see cref="StationModel"/> that have a row here: with one missing, it would be out of reach.</summary>
        internal static readonly string[] Rows =
            { "options", "selected", "custom", "hiddenParts", "modelYaw", "look", "virtualSize", "virtualCaption", "virtualColor" };

        private static readonly GUIContent ModelLabel = new GUIContent(Label,
            "The model that is seen. Drop a prefab or a model file (FBX, OBJ…) here, or choose one with the circle.\n" +
            "Emptied, your own model goes away and the element is as it came: the look it brought, else its plain shape. " +
            "To draw nothing, open More of the look and set Shows to Nothing.\n" +
            "The look does not change the results, with one exception: a team that travels Straight or Grid walks to the place " +
            "where a person stands at the model, so its distances can change.");
        private static readonly GUIContent LookLabel = new GUIContent("Look", "The looks this element comes with. Choosing one takes your own model away.");
        private static readonly GUIContent TurnLabel = new GUIContent("Turn (°)",
            "Turn of the model about the vertical. The items flow along the element's X (red arrow) and the front of a model looks along −Z.");
        private static readonly GUIContent ShowsLabel = new GUIContent("Shows",
            "Its model; a mark on the floor, for a step done elsewhere; or nothing, only the items. The model is kept for when you come back to it.");
        private static readonly GUIContent[] ShowsNames = { new GUIContent("Its model"), new GUIContent("A mark on the floor"), new GUIContent("Nothing") };
        private static readonly GUIContent HiddenLabel = new GUIContent("Hidden parts",
            "Parts of the model that are not drawn, such as a cover that hides the item. They stay hidden with another model that has parts of the same name.");
        private static readonly GUIContent OptionsLabel = new GUIContent("Looks it brings", "The models offered by name in Look.");

        /// <summary>Whether the Library places elements of this type with a prefab or a model, whose place another model can take.
        /// The others build their own body (racks, conveyors, sorters) or have none. Not the flow elements: their pipes and
        /// levels are drawn on their own model.</summary>
        internal static bool IsDrawnAsStation(Type type)
        {
            var info = type.GetCustomAttribute<SimuLeanElementAttribute>();
            return info != null && info.Module != SimuLeanModules.Continuous && !(string.IsNullOrEmpty(info.Prefab) && string.IsNullOrEmpty(info.Model));
        }

        /// <summary>Whether the field is offered for this element: drawn as a station, or with a station model already. Not for
        /// a Delay drawn as a conveyor, whose path is made of the pieces under it.</summary>
        internal static bool Offered(SElement e)
            => e != null && !(e is UnityDelay d && d.itemView == DelayItemView.Conveyor)
               && (e.GetComponent<StationModel>() != null || IsDrawnAsStation(e.GetType()));

        /// <summary>The model that is seen in this element, wherever it comes from: its own, or the look it brought.</summary>
        internal static GameObject Shown(SElement e) => e.GetComponent<StationModel>() is StationModel sm && sm != null ? sm.Chosen : null;

        /// <summary>The objects placed under an element that are its body, when nothing here built them (a gantry that a view
        /// moves): no stand-in and no station model steps aside for another, so a model given would be drawn over them.</summary>
        internal static List<Transform> BodyOfItsOwn(SElement e)
        {
            var body = new List<Transform>();
            // with looks it brings, what else is under it is decoration round its model
            if (Application.isPlaying || e.transform.Find(StationModel.StandInChild) != null || HasOwnShape(e)
                || e.GetComponent<StationModel>() is StationModel sm && sm != null && sm.options.Count > 0) return body;
            foreach (Transform child in e.transform)
                if (child.name != StationModel.ModelChild && child.name != StationModel.VirtualChild && child.GetComponent<SElement>() == null
                    && child.GetComponentsInChildren<Renderer>().Any(r => r.enabled && !(r is LineRenderer) && r.GetComponent<TextMesh>() == null)) body.Add(child);
            return body;
        }

        internal static string BodyNotice(IReadOnlyList<Transform> body)
            => body.Count == 1 ? $"It is drawn by the object '{body[0].name}' under it: change it there, in the Hierarchy."
                : $"It is drawn by the {body.Count} objects under it ({string.Join(", ", body.Take(3).Select(b => b.name))}{(body.Count > 3 ? "…" : "")}): change them there, in the Hierarchy.";

        /// <summary>What is said under an empty box while something is seen: the plain shape of the element. Null when nothing is.</summary>
        internal static string PlainNotice(SElement e)
        {
            var sm = e.GetComponent<StationModel>();
            if (Shown(e) != null || sm != null && sm.look != StationModel.Look.Model) return null;
            return e.transform.Find(StationModel.StandInChild) != null || HasOwnShape(e) ? "It shows the plain shape that it comes with." : null;
        }

        private static bool HasOwnShape(SElement e) => e.GetComponent<Renderer>() is Renderer own && own != null && own.enabled;

        // ── the component, out of the inspector ──────────────────────────────

        /// <summary>Takes the station models of the elements inspected out of the Inspector while their Visual section shows them, and
        /// puts them back where it does not. True when one changed.</summary>
        internal static bool Reach(IReadOnlyList<SElement> elements, bool hasVisual)
        {
            bool here = hasVisual && elements.Count > 0 && elements.All(Offered), changed = false;
            foreach (var e in elements)
                // a prefab file is left as it is: its rows are read-only until it is opened
                if (e != null && !EditorUtility.IsPersistent(e) && e.GetComponent<StationModel>() is StationModel sm && sm != null) changed |= Hide(sm, here);
            return changed;
        }

        /// <summary>Puts back a station model whose element is gone: nothing else shows it.</summary>
        internal static bool PutBack(StationModel sm) => sm != null && sm.GetComponent<SElement>() == null && Hide(sm, false);

        private static bool Hide(StationModel sm, bool hide)
        {
            var flags = hide ? sm.hideFlags | HideFlags.HideInInspector : sm.hideFlags & ~HideFlags.HideInInspector;
            if (flags == sm.hideFlags) return false;
            sm.hideFlags = flags;
            return true;
        }

        // an element removed while it was not selected left its station model saved as hidden
        [InitializeOnLoadMethod]
        private static void PutBackWhenSelected()
            => Selection.selectionChanged += () => { if (PutBack(Selection.gameObjects)) ActiveEditorTracker.sharedTracker.ForceRebuild(); };

        internal static bool PutBack(IEnumerable<GameObject> selected)
        {
            bool changed = false;
            foreach (var go in selected) if (!EditorUtility.IsPersistent(go)) changed |= PutBack(go.GetComponent<StationModel>());
            return changed;
        }

        // ── the rows ─────────────────────────────────────────────────────────

        internal static void Draw(IEnumerable<SElement> selected, string typeName)
        {
            var elements = selected.ToList();
            if (elements.Count == 0 || !elements.All(Offered)) return;
            var models = elements.Select(e => e.GetComponent<StationModel>()).ToList();
            var bodies = elements.Where(e => Shown(e) == null).Select(BodyOfItsOwn).FirstOrDefault(b => b.Count > 0);
            if (bodies != null)
            {
                // read-only: a click finds it in the Hierarchy
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(ModelLabel, bodies[0].gameObject, typeof(GameObject), true);
                EditorGUILayout.LabelField(BodyNotice(bodies), EditorStyles.wordWrappedMiniLabel);
                if (models.Any(m => m != null)) DrawMore(elements, models, false, typeName);
                return;
            }
            // what is drawn is decided before a change made here: the rows of one pass stay the same
            var names = Looks(models);
            bool turns = models.All(m => m != null && m.Chosen != null);
            string size = SizeNotice(models);
            string plain = elements.Select(PlainNotice).Distinct().Count() == 1 ? PlainNotice(elements[0]) : null;
            // a prefab is edited open (its model is a child of it), and a model is not built in Play
            using (new EditorGUI.DisabledScope(Application.isPlaying || elements.Any(EditorUtility.IsPersistent)))
            {
                var shown = elements.Select(Shown).ToList();
                if (Changed(Mixed(shown), () => (GameObject)EditorGUILayout.ObjectField(ModelLabel, shown[0], typeof(GameObject), false), out var model))
                    Apply(elements, model, typeName);
                if (plain != null) EditorGUILayout.LabelField(" ", plain, EditorStyles.miniLabel);

                if (names != null)
                {
                    var chosen = models.Select(m => m.custom != null ? names.Length - 1 : m.selected).ToList();
                    if (Changed(Mixed(chosen), () => EditorGUILayout.Popup(LookLabel, chosen[0], names), out int look) && look < models[0].options.Count)
                        Choose(elements, look, typeName);
                }
                if (turns)
                {
                    var yaws = models.Select(m => m.modelYaw).ToList();
                    if (Changed(Mixed(yaws), () => EditorGUILayout.DelayedFloatField(TurnLabel, yaws[0]), out float turn))
                        Turn(elements, turn, typeName);
                }
            }
            if (size != null) EditorGUILayout.HelpBox(size, MessageType.Warning);
            DrawMore(elements, models, turns, typeName);
        }

        private static void DrawMore(List<SElement> elements, List<StationModel> models, bool built, string typeName)
        {
            const string key = "SimuLean.More.Look";
            const float beside = 130;
            var r = EditorGUILayout.GetControlRect();
            bool open = SessionState.GetBool(key, false);
            bool now = EditorGUI.Foldout(r, open, "More of the look", true);
            if (now != open) SessionState.SetBool(key, now);
            string note = Note(models);
            GUI.Label(new Rect(r.x + beside, r.y, r.width - beside, r.height), new GUIContent(note, note), SimuLeanGUI.Noticed);
            if (!now) return;

            EditorGUI.indentLevel++;
            using (new EditorGUI.DisabledScope(Application.isPlaying || elements.Any(EditorUtility.IsPersistent)))
            {
                if (built) DrawHidden(elements, models, typeName);
                var shows = models.Select(m => m != null ? (int)m.look : 0).ToList();
                bool mark = models.All(m => m != null && m.look == StationModel.Look.Virtual), have = models.All(m => m != null);
                if (Changed(Mixed(shows), () => EditorGUILayout.Popup(ShowsLabel, shows[0], ShowsNames), out int look))
                    Show(elements, (StationModel.Look)look, typeName);
                if (have) DrawSettings(elements, models, mark, typeName);
            }
            EditorGUI.indentLevel--;
        }

        // what is set in the fold, beside its name: never out of sight
        internal static string Note(IEnumerable<StationModel> models)
        {
            var sm = models.FirstOrDefault(m => m != null && (m.look != StationModel.Look.Model || ModelParts.Names(m.hiddenParts).Count > 0));
            if (sm == null) return "";
            return sm.look == StationModel.Look.None ? "nothing is drawn" : sm.look == StationModel.Look.Virtual ? "a mark on the floor"
                : "hidden: " + string.Join(", ", ModelParts.Names(sm.hiddenParts));
        }

        private static void DrawHidden(List<SElement> elements, List<StationModel> models, string typeName)
        {
            var hidden = models.Select(m => string.Join(", ", ModelParts.Names(m.hiddenParts))).ToList();
            bool same = !Mixed(models.Select(m => m.Chosen).ToList());
            var r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), HiddenLabel);
            string text = !same ? "different models" : Mixed(hidden) ? "—" : hidden[0].Length == 0 ? "None" : hidden[0];
            using (new EditorGUI.DisabledScope(!same))
                if (EditorGUI.DropdownButton(r, new GUIContent(text, text), FocusType.Keyboard))
                {
                    var menu = new GenericMenu();
                    foreach (string part in PartsToHide(models[0]))
                    {
                        string name = part;
                        bool on = models.All(m => ModelParts.Names(m.hiddenParts).Contains(name));
                        menu.AddItem(new GUIContent(name.Replace('/', '\u2215')), on, () => HidePart(elements, name, !on, typeName));
                    }
                    if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("The model is one piece"));
                    menu.DropDown(r);
                }
        }

        /// <summary>The parts of the model shown that can be hidden (those with something drawn), and the names already listed.</summary>
        internal static List<string> PartsToHide(StationModel sm)
        {
            var drawn = new HashSet<Transform>();
            if (sm.Instance != null)
                foreach (var r in sm.Instance.GetComponentsInChildren<Renderer>(true))
                    for (var t = r.transform; t != null && t != sm.ModelRoot; t = t.parent) drawn.Add(t);
            var names = ModelParts.PartNames(sm.ModelRoot).Where(n => drawn.Any(t => ModelParts.IsPart(t.name, n)));
            return names.Union(ModelParts.Names(sm.hiddenParts)).ToList();
        }

        // the mark on the floor and the list of looks: plain fields of the component
        private static void DrawSettings(List<SElement> elements, List<StationModel> models, bool mark, string typeName)
        {
            using var so = new SerializedObject(models.ToArray<Object>());
            EditorGUI.BeginChangeCheck();
            if (mark)
            {
                EditorGUILayout.PropertyField(so.FindProperty("virtualSize"), new GUIContent("Mark size (m)", "Along the element's X and Z."));
                EditorGUILayout.PropertyField(so.FindProperty("virtualCaption"), new GUIContent("Mark caption", "Written on the mark, such as At home. Empty: none."));
                EditorGUILayout.PropertyField(so.FindProperty("virtualColor"), new GUIContent("Mark colour"));
            }
            bool marked = EditorGUI.EndChangeCheck();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(so.FindProperty("options"), OptionsLabel, true);
            if (EditorGUI.EndChangeCheck()) SetLooks(elements, so, typeName);
            else if (marked) SetMark(models, so);
        }

        internal static void SetLooks(IReadOnlyList<SElement> elements, SerializedObject edited, string typeName = "element")
            => Change(elements, "Looks it brings", typeName, false, false, _ => edited.ApplyModifiedProperties());

        internal static void SetMark(List<StationModel> models, SerializedObject edited)
        {
            edited.ApplyModifiedProperties();
            foreach (var m in models) m.ApplyLook();
        }

        private static bool Mixed<T>(List<T> values) => values.Any(v => !EqualityComparer<T>.Default.Equals(v, values[0]));

        private static bool Changed<T>(bool mixed, Func<T> draw, out T value)
        {
            bool before = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            value = draw();
            EditorGUI.showMixedValue = before;
            return EditorGUI.EndChangeCheck();
        }

        // the names of the looks, when every element has the same ones and there is something to choose; last, the model of one's own
        private static GUIContent[] Looks(List<StationModel> models)
        {
            if (models.Any(m => m == null || m.options == null || m.options.Count == 0)) return null;
            var names = models[0].options.Select(NameOf).ToList();
            if (!models.All(m => m.options.Select(NameOf).SequenceEqual(names))) return null;
            var own = models.Select(m => m.custom).Where(c => c != null).Distinct().ToList();
            if (names.Count == 1 && own.Count == 0 && models.All(m => m.selected == 0)) return null;
            if (own.Count > 0) names.Add(own.Count == 1 ? "Your own: " + own[0].name : "Your own model");
            return names.Select(n => new GUIContent(n)).ToArray();
        }

        private static string NameOf(StationModel.Option o) => !string.IsNullOrEmpty(o.name) ? o.name : o.model != null ? o.model.name : "(empty)";

        /// <summary>Shows a model in the elements: the look of that model when they bring it, else as their own. Null takes their own away:
        /// back to the look they came with, else the stand-in.</summary>
        internal static void Apply(IReadOnlyList<SElement> elements, GameObject model, string typeName = "element")
        {
            if (Refusal(model) is string no) { SimuLeanGUI.Say(no); return; }
            var targets = elements;
            if (model == null)
            {
                targets = elements.Where(e => e.GetComponent<StationModel>() is StationModel m && m != null && m.custom != null).ToList();
                string back = Emptied(elements);
                if (back != null) SimuLeanGUI.Say(back);
                if (targets.Count == 0) return;
            }
            Change(targets, Label, typeName, model != null, true, sms =>
            {
                foreach (var sm in sms)
                {
                    int brought = model == null || sm.options == null ? -1 : sm.options.FindIndex(o => o.model == model);
                    sm.custom = brought >= 0 ? null : model;
                    if (brought >= 0) sm.selected = brought;
                    if (model != null) sm.look = StationModel.Look.Model;
                }
            });
        }

        /// <summary>What is said when the box is emptied and fills again with the look the element brought; null when it stays empty.</summary>
        internal static string Emptied(IEnumerable<SElement> elements)
        {
            foreach (var e in elements)
            {
                var sm = e.GetComponent<StationModel>();
                if (sm == null || sm.options == null || sm.selected < 0 || sm.selected >= sm.options.Count || sm.options[sm.selected].model == null) continue;
                return $"'{NameOf(sm.options[sm.selected])}' is the look it came with. To draw nothing: More of the look ▸ Shows ▸ Nothing.";
            }
            return null;
        }

        /// <summary>Why this is not a model, or null. The picker lists every prefab, those of the elements and teams too: put inside a
        /// machine, one more would run.</summary>
        internal static string Refusal(GameObject model)
            => model != null && (model.GetComponentInChildren<SElement>(true) != null || model.GetComponentInChildren<UnityResourceTeam>(true) != null)
                ? $"'{model.name}' is an element or a team, not a 3D model: it would run inside this one." : null;

        /// <summary>Shows look number <paramref name="option"/> of those they bring.</summary>
        internal static void Choose(IReadOnlyList<SElement> elements, int option, string typeName = "element")
            => Each(elements, "Look", typeName, false, sm => { sm.custom = null; sm.selected = option; sm.look = StationModel.Look.Model; });

        internal static void Turn(IReadOnlyList<SElement> elements, float degrees, string typeName = "element")
            => Each(elements, "Turn", typeName, false, sm => sm.modelYaw = degrees);

        /// <summary>Its model, a mark on the floor or nothing.</summary>
        internal static void Show(IReadOnlyList<SElement> elements, StationModel.Look look, string typeName = "element")
            => Each(elements, "Shows", typeName, look != StationModel.Look.Model, sm => sm.look = look);

        internal static void HidePart(IReadOnlyList<SElement> elements, string part, bool hide, string typeName = "element")
            => Each(elements, "Hidden parts", typeName, false, sm =>
            {
                var names = ModelParts.Names(sm.hiddenParts).Where(n => n != part);
                sm.hiddenParts = (hide ? names.Append(part) : names).ToList();
            });

        private static void Each(IReadOnlyList<SElement> elements, string what, string typeName, bool add, Action<StationModel> set)
            => Change(elements, what, typeName, add, true, sms => sms.ForEach(set));

        // rebuild: always, or only when the model shown is no longer the chosen one
        private static void Change(IReadOnlyList<SElement> elements, string what, string typeName, bool add, bool rebuild, Action<List<StationModel>> set)
        {
            if (rebuild) Undo.IncrementCurrentGroup();   // else a name being typed goes on in its own step
            int group = Undo.GetCurrentGroup();
            var models = new List<StationModel>();
            var beside = new List<Object>();             // what the look switches on and off beside it
            foreach (var e in elements)
            {
                var sm = e.GetComponent<StationModel>();
                if (sm == null && add) sm = Undo.AddComponent<StationModel>(e.gameObject);
                if (sm == null) continue;
                Undo.RegisterCompleteObjectUndo(sm, what);   // whole: what it shows now is a field of it
                models.Add(sm);
                if (sm.StandIn != null) beside.Add(sm.StandIn.gameObject);
                beside.AddRange(e.GetComponents<Renderer>());
            }
            if (beside.Count > 0) Undo.RecordObjects(beside.ToArray(), what);
            set(models);
            foreach (var sm in models)
            {
                if (rebuild || sm.Stale) sm.Rebuild();
                sm.ApplyLook();
            }
            foreach (var o in beside.Concat(models)) PrefabUtility.RecordPrefabInstancePropertyModifications(o);
            if (rebuild)
            {
                Undo.SetCurrentGroupName(what);
                Undo.CollapseUndoOperations(group);
            }
            SimuLeanGUI.NotifyApplied(what, models.Count, typeName);
        }

        // a file in millimetres or in inches: said, never corrected
        internal static string SizeNotice(IEnumerable<StationModel> models)
        {
            foreach (var sm in models)
            {
                if (sm == null || sm.Instance == null || !SizeOf(sm.Instance, out Vector3 size)) continue;
                float largest = Mathf.Max(size.x, size.y, size.z);
                if (largest >= TooSmall && largest <= TooLarge) continue;
                return $"The model is {SimuLeanGUI.Format(size.x)} × {SimuLeanGUI.Format(size.y)} × {SimuLeanGUI.Format(size.z)} m (X × height × Z). " +
                       "If its file is not in metres, select the file in the Project window and change Scale Factor in the Inspector, then Apply.";
            }
            return null;
        }

        private static bool SizeOf(Transform model, out Vector3 size)
        {
            size = default;
            Bounds? all = null;
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                if (all == null) { all = r.bounds; continue; }
                var b = all.Value;
                b.Encapsulate(r.bounds);
                all = b;
            }
            if (all == null) return false;
            size = all.Value.size;
            return true;
        }
    }
}
