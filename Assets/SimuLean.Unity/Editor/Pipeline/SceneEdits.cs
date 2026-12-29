using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What was changed by hand between two copies of a scene, as data that can be done again on the first: the objects
    /// removed, added (kept in a prefab, with their links to their own prefabs), put under another parent or in another
    /// order, their components, and every field that differs. A difference that cannot be written is told, never dropped
    /// in silence. An object is named by its path, one of the added ones by <c>+</c>, its number and its path inside.
    /// </summary>
    internal static class SceneEdits
    {
        // ── what counts ──────────────────────────────────────────────────────

        /// <summary>False for what is drawn and never saved, a kit's generated pieces and the screen's own objects.</summary>
        private static bool Counts(Transform t)
            => (t.gameObject.hideFlags & HideFlags.DontSave) == 0 && !(t is RectTransform)
               && !(t.name == ModularKit.GeneratedName && t.parent != null && t.parent.GetComponent<ModularAssetBehaviour>() != null);

        private static List<Transform> Children(Transform parent, Scene scene)
            => (parent == null ? scene.GetRootGameObjects().Select(g => g.transform) : parent.Cast<Transform>()).Where(Counts).ToList();

        private static IEnumerable<Transform> Walk(Transform t)
        {
            yield return t;
            foreach (Transform child in t)
                if (Counts(child))
                    foreach (var below in Walk(child)) yield return below;
        }

        private static IEnumerable<Transform> All(Scene scene) => Children(null, scene).SelectMany(Walk);

        // ── names ────────────────────────────────────────────────────────────

        // a path of names; the second of two siblings of one name ends in #1, the third in #2
        private static string Segment(Transform t, List<Transform> siblings)
        {
            int k = siblings.TakeWhile(s => s != t).Count(s => s.name == t.name);
            string name = t.name.Length == 0 ? "\\e" : t.name.Replace("\\", "\\\\").Replace("/", "\\s").Replace("#", "\\h");
            return k == 0 ? name : name + "#" + k.ToString(CultureInfo.InvariantCulture);
        }

        private static void Name(Transform parent, Scene scene, string at, Dictionary<GameObject, string> names)
        {
            var children = Children(parent, scene);
            foreach (var t in children)
            {
                string path = at.Length == 0 ? Segment(t, children) : at + "/" + Segment(t, children);
                names[t.gameObject] = path;
                Name(t, scene, path, names);
            }
        }

        private static Dictionary<GameObject, string> Names(Scene scene)
        {
            var names = new Dictionary<GameObject, string>();
            Name(null, scene, "", names);
            return names;
        }

        private static string TypeOf(GameObject go)
        {
            var own = go.GetComponents<MonoBehaviour>().Where(c => c != null && SimuLeanCommands.IsSimuLean(c)).ToList();
            var main = own.FirstOrDefault(c => c is SElement) ?? own.FirstOrDefault(c => c is UnityResourceTeam) ?? own.FirstOrDefault();
            return main != null ? main.GetType().Name : "GameObject";
        }

        /// <summary>The number each saved object has in its scene file; to be read before anything is added to the scene.</summary>
        internal static Dictionary<string, GameObject> Ids(Scene scene)
        {
            var all = All(scene).Select(t => (Object)t.gameObject).ToArray();
            var ids = new GlobalObjectId[all.Length];
            GlobalObjectId.GetGlobalObjectIdsSlow(all, ids);
            var known = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            for (int i = 0; i < all.Length; i++) known[ids[i].targetObjectId + "-" + ids[i].targetPrefabId] = (GameObject)all[i];
            return known;
        }

        // ── the difference ───────────────────────────────────────────────────

        /// <summary>Changes <paramref name="scene"/> into <paramref name="edited"/> and gives what it did, to be done again by
        /// <see cref="Apply"/> (null: nothing differs). The added objects go to <paramref name="partsPath"/>.</summary>
        /// <param name="ids">The objects of <paramref name="scene"/> that are in its file (<see cref="Ids"/>).</param>
        /// <param name="notKept">Filled with what cannot be written: the edits are then not whole.</param>
        internal static JObject Between(Scene scene, Scene edited, Dictionary<string, GameObject> ids, string partsPath, List<string> notKept)
        {
            // the same object in both: by its number in the file, else by its name under the same parent
            var twin = new Dictionary<GameObject, GameObject>();
            var taken = new HashSet<GameObject>();
            void Pair(GameObject theirs, GameObject ours) { twin[theirs] = ours; taken.Add(ours); }
            foreach (var kv in Ids(edited))
                if (ids.TryGetValue(kv.Key, out var ours) && ours != null) Pair(kv.Value, ours);
            void PairByName(Transform theirs, Transform ours)
            {
                var free = Children(ours, scene).Where(t => !taken.Contains(t.gameObject)).ToList();
                foreach (var t in Children(theirs, edited))
                {
                    if (!twin.ContainsKey(t.gameObject) && free.FirstOrDefault(f => f.name == t.name) is Transform same)
                    {
                        free.Remove(same);
                        Pair(t.gameObject, same.gameObject);
                    }
                    if (twin.TryGetValue(t.gameObject, out var mine)) PairByName(t, mine.transform);
                }
            }
            PairByName(null, null);

            var names = Names(scene);
            var types = names.Keys.ToDictionary(g => g, TypeOf);   // as they are before the edits
            string TypeBefore(GameObject g) => types.TryGetValue(g, out string type) ? type : null;
            var edits = new JObject();
            GameObject parts = Added(edited, twin, names, edits, partsPath);
            try
            {
                var kept = new HashSet<GameObject>(twin.Values);
                var removed = new JArray();
                foreach (var t in All(scene).Where(t => !kept.Contains(t.gameObject) && (t.parent == null || kept.Contains(t.parent.gameObject) || !Counts(t.parent))))
                    removed.Add(new JObject { ["object"] = names[t.gameObject], ["expects"] = types[t.gameObject] });
                if (removed.Count > 0) edits["removed"] = removed;

                // what stands under another parent now, the added ones included
                var added = AddedNames(edits, edited, twin);
                string Of(Transform theirs) => theirs == null ? "" : twin.TryGetValue(theirs.gameObject, out var o) ? names[o] : added[theirs.gameObject];
                var moved = new JArray();
                foreach (var t in All(edited))
                    if (twin.TryGetValue(t.gameObject, out var ours) && !SameParent(t, ours.transform, twin))
                        moved.Add(new JObject { ["object"] = names[ours], ["expects"] = types[ours], ["parent"] = Of(t.parent) });
                if (moved.Count > 0) edits["moved"] = moved;

                Structure(edits, parts, scene, out var byName);
                foreach (var kv in added) Pair(kv.Key, byName[kv.Value]);
                var reverse = byName.ToDictionary(kv => kv.Value, kv => kv.Key);

                var order = new JArray();
                void Order(Transform theirs, Transform ours)
                {
                    var children = Children(theirs, edited);
                    var wanted = children.Where(t => twin.ContainsKey(t.gameObject)).Select(t => twin[t.gameObject]).ToList();
                    if (!Children(ours, scene).Select(t => t.gameObject).Where(wanted.Contains).SequenceEqual(wanted))
                        order.Add(new JObject { ["parent"] = ours == null ? "" : reverse[ours.gameObject], ["children"] = new JArray(wanted.Select(g => reverse[g])) });
                    foreach (var t in children) if (twin.TryGetValue(t.gameObject, out var o)) Order(t, o.transform);
                }
                Order(null, null);
                if (order.Count > 0) edits["order"] = order;
                Reorder(edits, byName);

                Components(edits, edited, twin, reverse, TypeBefore);
                AddRemoveComponents(edits, byName);

                var changed = Fields(edited, twin, reverse, TypeBefore, null);
                if (changed.Count > 0) edits["changed"] = changed;
                Write(edits, byName);
                Rebuild(edits, byName);

                // what is still different could not be written
                Fields(edited, twin, reverse, TypeBefore, notKept);
                foreach (var t in All(edited))
                    if (twin.TryGetValue(t.gameObject, out var ours) && !SameParent(t, ours.transform, twin)) notKept.Add($"{t.name}: its place under {(t.parent == null ? "the scene" : t.parent.name)}");
                foreach (var t in All(edited).Where(t => !twin.ContainsKey(t.gameObject))) notKept.Add($"{t.name}: a new object");
                Screens(scene, edited, notKept);
                return edits.HasValues ? edits : null;
            }
            finally { if (parts != null) Object.DestroyImmediate(parts); }
        }

        // the screen's own objects (a canvas and what is in it) are not written: a change of one is told
        private static void Screens(Scene scene, Scene edited, List<string> notKept)
        {
            var ours = ScreensOf(scene);
            foreach (var (name, holds) in ScreensOf(edited))
            {
                int k = ours.FindIndex(o => o.name == name && o.holds == holds);
                if (k >= 0) ours.RemoveAt(k);
                else notKept.Add($"{name}: a canvas object, new or changed");
            }
            notKept.AddRange(ours.Where(o => !notKept.Any(n => n.StartsWith(o.name + ": a canvas object", StringComparison.Ordinal))).Select(o => $"{o.name}: a canvas object, removed"));
        }

        private static List<(string name, string holds)> ScreensOf(Scene scene)
        {
            var found = new List<(string, string)>();
            void Look(Transform t)
            {
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return;
                if (t is RectTransform)
                {
                    var said = new System.Text.StringBuilder(t.parent == null ? "" : t.parent.name);
                    foreach (var inside in t.GetComponentsInChildren<Transform>(true)) Tell(inside, said);
                    found.Add((t.name, said.ToString()));
                }
                else foreach (Transform child in t) Look(child);
            }
            foreach (var root in scene.GetRootGameObjects()) Look(root.transform);
            return found;
        }

        // every value of an object as text; what it points to by name, since the copies are other objects
        private static void Tell(Transform t, System.Text.StringBuilder said)
        {
            var none = new Dictionary<GameObject, string>();
            foreach (var o in ComponentsOf(t.gameObject).Values.Cast<Object>().Prepend(t.gameObject))
            {
                if (o is RectTransform && t.GetComponent<Canvas>() != null) continue;   // the screen's size decides it
                said.Append('\n').Append(o.GetType().Name);
                using var so = new SerializedObject(o);
                var p = so.GetIterator();
                bool into = true;
                while (p.Next(into))
                {
                    into = false;
                    if (p.depth == 0 && Passed.Contains(p.name)) continue;
                    if (p.propertyType == SerializedPropertyType.Generic) { into = true; continue; }
                    said.Append('|').Append(p.propertyType == SerializedPropertyType.ObjectReference ? p.objectReferenceValue != null ? p.objectReferenceValue.name : "none" : ValueOf(p, null, none, out _));
                }
            }
        }

        private static bool SameParent(Transform theirs, Transform ours, Dictionary<GameObject, GameObject> twin)
            => theirs.parent == null ? ours.parent == null
             : ours.parent != null && twin.TryGetValue(theirs.parent.gameObject, out var parent) && parent == ours.parent.gameObject;

        // the new objects of the edited scene, copied with their prefabs under one root and written as a prefab
        private static GameObject Added(Scene edited, Dictionary<GameObject, GameObject> twin, Dictionary<GameObject, string> names, JObject edits, string partsPath)
        {
            var fresh = Tops(edited, twin);
            if (fresh.Count == 0) return null;
            var root = new GameObject("Parts");
            SceneManager.MoveGameObjectToScene(root, edited);
            root.hideFlags = HideFlags.DontSave;   // not one of the scene's own while it is made
            var added = new JArray();
            foreach (var t in fresh)
            {
                var copy = GameObjectUtility.DuplicateGameObject(t.gameObject);
                copy.name = t.name;
                Strip(t, copy.transform, twin);
                copy.transform.SetParent(root.transform, false);
                added.Add(new JObject { ["name"] = t.name, ["parent"] = t.parent == null ? "" : names[twin[t.parent.gameObject]] });
            }
            edits["added"] = added;
            root.hideFlags = HideFlags.None;
            SimuLeanModels.EnsureFolder(System.IO.Path.GetDirectoryName(partsPath).Replace('\\', '/'));
            PrefabUtility.SaveAsPrefabAsset(root, partsPath, out bool ok);
            Object.DestroyImmediate(root);
            if (!ok) throw new InvalidOperationException($"The new objects could not be written to {partsPath}.");
            return Parts(partsPath);
        }

        // the new objects whose parent is not new, in the order of the hierarchy
        private static List<Transform> Tops(Scene edited, Dictionary<GameObject, GameObject> twin)
            => All(edited).Where(t => !twin.ContainsKey(t.gameObject) && (t.parent == null || twin.ContainsKey(t.parent.gameObject))).ToList();

        // a copy without what the scene already had (put under a new object) nor what is generated again
        private static void Strip(Transform original, Transform copy, Dictionary<GameObject, GameObject> twin)
        {
            var theirs = original.Cast<Transform>().ToList();
            var ours = copy.Cast<Transform>().ToList();
            for (int i = 0; i < theirs.Count && i < ours.Count; i++)
                if (!Counts(theirs[i]) || twin.ContainsKey(theirs[i].gameObject)) Object.DestroyImmediate(ours[i].gameObject);
                else Strip(theirs[i], ours[i], twin);
        }

        private static Dictionary<GameObject, string> AddedNames(JObject edits, Scene edited, Dictionary<GameObject, GameObject> twin)
        {
            var added = new Dictionary<GameObject, string>();
            void Name(Transform t, string at)
            {
                added[t.gameObject] = at;
                var children = Children(t, edited).Where(c => !twin.ContainsKey(c.gameObject)).ToList();
                foreach (var c in children) Name(c, at + "/" + Segment(c, children));
            }
            int k = 0;
            foreach (var t in Tops(edited, twin)) Name(t, "+" + k++.ToString(CultureInfo.InvariantCulture));
            return added;
        }

        // ── doing them ───────────────────────────────────────────────────────

        /// <summary>The added objects of a layout, unpacked in the active scene under one root (the caller destroys it).</summary>
        private static GameObject Parts(string partsPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(partsPath)
                        ?? throw new ArgumentException($"{partsPath}, with the objects the layout adds, is not there: restore it, or save the layout again.");
            var parts = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            PrefabUtility.UnpackPrefabInstance(parts, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            parts.hideFlags = HideFlags.DontSave;
            return parts;
        }

        /// <summary>Does <paramref name="edits"/> on <paramref name="scene"/>, which must be the active one. Edits whose object is
        /// gone or is of another type are refused, each named, before anything is changed.</summary>
        internal static void Apply(JObject edits, string partsPath, Scene scene)
        {
            var conflicts = Conflicts(edits, scene);
            if (conflicts.Count > 0) throw new ArgumentException($"what was changed by hand does not fit any more: {string.Join(" ", conflicts.Take(20))}" +
                                                                 (conflicts.Count > 20 ? $" … and {conflicts.Count - 20} more." : ""));
            GameObject parts = edits["added"] != null ? Parts(partsPath) : null;
            try
            {
                Structure(edits, parts, scene, out var byName);
                Reorder(edits, byName);
                AddRemoveComponents(edits, byName);
                Write(edits, byName);
                Rebuild(edits, byName);
            }
            finally { if (parts != null) Object.DestroyImmediate(parts); }
        }

        /// <summary>The objects of <paramref name="scene"/> that <paramref name="edits"/> need and that are gone or of another type.</summary>
        internal static List<string> Conflicts(JObject edits, Scene scene)
        {
            var names = Names(scene).ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);
            var conflicts = new List<string>();
            void Check(string name, string expects)
            {
                if (string.IsNullOrEmpty(name) || name[0] == '+') return;
                if (!names.TryGetValue(name, out var go)) conflicts.Add($"{name}: no such object.");
                else if (expects != null && TypeOf(go) != expects) conflicts.Add($"{name}: changed as {expects}, it is {TypeOf(go)} now.");
            }
            foreach (string list in new[] { "removed", "moved", "components", "changed" })
                foreach (var e in Items(edits, list)) Check((string)e["object"], (string)e["expects"]);
            foreach (var e in Items(edits, "added").Concat(Items(edits, "moved"))) Check((string)e["parent"], null);
            return conflicts;
        }

        /// <summary>How many edits there are, as a person counts them: an object once.</summary>
        internal static int Count(JObject edits)
            => edits == null ? 0 : Items(edits, "added").Count() + Items(edits, "removed").Count()
               + Items(edits, "changed").Concat(Items(edits, "moved")).Concat(Items(edits, "components")).Select(e => (string)e["object"]).Where(n => n[0] != '+').Distinct().Count();

        private static IEnumerable<JObject> Items(JObject edits, string list) => (edits[list] as JArray ?? new JArray()).OfType<JObject>();

        // adds, moves and removes; byName: every object by the name the edits give it
        private static void Structure(JObject edits, GameObject parts, Scene scene, out Dictionary<string, GameObject> byName)
        {
            var known = Names(scene).ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);
            GameObject At(string name) => known.TryGetValue(name, out var go) ? go : throw new ArgumentException($"what was changed by hand does not fit any more: {name}: no such object.");
            if (parts != null)
            {
                var tops = parts.transform.Cast<Transform>().ToList();
                var added = Items(edits, "added").ToList();
                if (tops.Count != added.Count) throw new ArgumentException("the prefab with the objects the layout adds is not the one its file was written with: save the layout again.");
                for (int k = 0; k < tops.Count; k++)
                {
                    string at = "+" + k.ToString(CultureInfo.InvariantCulture);
                    known[at] = tops[k].gameObject;
                    var inside = new Dictionary<GameObject, string>();
                    Name(tops[k], scene, at, inside);
                    foreach (var kv in inside) known[kv.Value] = kv.Key;
                }
                for (int k = 0; k < tops.Count; k++) Under(tops[k], (string)added[k]["parent"]);
            }
            foreach (var e in Items(edits, "moved")) Under(At((string)e["object"]).transform, (string)e["parent"]);
            foreach (var go in Items(edits, "removed").Select(e => At((string)e["object"])).ToList()) if (go != null) Object.DestroyImmediate(go);
            byName = known.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

            void Under(Transform t, string parent)
            {
                t.SetParent(string.IsNullOrEmpty(parent) ? null : At(parent).transform, false);
                if (string.IsNullOrEmpty(parent)) SceneManager.MoveGameObjectToScene(t.gameObject, scene);
            }
        }

        private static void Reorder(JObject edits, Dictionary<string, GameObject> byName)
        {
            foreach (var e in Items(edits, "order"))
            {
                int i = 0;
                foreach (var child in (JArray)e["children"])
                    if (byName.TryGetValue((string)child, out var go)) go.transform.SetSiblingIndex(i++);
            }
        }

        // ── components ───────────────────────────────────────────────────────

        // the k-th component of a type is the same one in both
        private static Dictionary<string, Component> ComponentsOf(GameObject go)
        {
            var found = new Dictionary<string, Component>(StringComparer.Ordinal);
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null || (c.hideFlags & HideFlags.DontSave) != 0) continue;
                string name = c.GetType().Name;
                int k = 0;
                while (found.ContainsKey(k == 0 ? name : name + "#" + k)) k++;
                found[k == 0 ? name : name + "#" + k] = c;
            }
            return found;
        }

        private static void Components(JObject edits, Scene edited, Dictionary<GameObject, GameObject> twin, Dictionary<GameObject, string> names, Func<GameObject, string> typeOf)
        {
            var list = new JArray();
            foreach (var t in All(edited))
            {
                if (!twin.TryGetValue(t.gameObject, out var ours)) continue;
                var theirs = ComponentsOf(t.gameObject);
                var mine = ComponentsOf(ours);
                var add = theirs.Where(kv => !mine.ContainsKey(kv.Key)).Select(kv => kv.Value.GetType().AssemblyQualifiedName).ToList();
                var remove = mine.Keys.Where(k => !theirs.ContainsKey(k)).ToList();
                if (add.Count + remove.Count > 0)
                    list.Add(new JObject { ["object"] = names[ours], ["expects"] = typeOf(ours), ["add"] = new JArray(add), ["remove"] = new JArray(remove) });
            }
            if (list.Count > 0) edits["components"] = list;
        }

        private static void AddRemoveComponents(JObject edits, Dictionary<string, GameObject> byName)
        {
            foreach (var e in Items(edits, "components"))
            {
                var go = byName[(string)e["object"]];
                var has = ComponentsOf(go);
                foreach (var name in ((JArray)e["remove"]).Reverse()) if (has.TryGetValue((string)name, out var c)) Object.DestroyImmediate(c);
                foreach (var name in (JArray)e["add"])
                {
                    var type = Type.GetType((string)name) ?? throw new ArgumentException($"{(string)e["object"]}: the component {name} is not in the project.");
                    // one that came with another it is needed by is not added twice
                    if (go.GetComponents(type).Length < ((JArray)e["add"]).Count(n => (string)n == (string)name) + has.Values.Count(c => c != null && c.GetType() == type))
                        go.AddComponent(type);
                }
            }
        }

        // ── fields ───────────────────────────────────────────────────────────

        // the editor's own bookkeeping, and what baking a walk grid writes (it is baked again after the edits)
        private static readonly HashSet<string> Passed = new HashSet<string>(StringComparer.Ordinal)
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_PrefabInternal", "m_GameObject", "m_EditorHideFlags", "m_Script",
            "m_EditorClassIdentifier", "m_Father", "m_Children", "m_RootOrder", "m_LocalEulerAnglesHint", "m_Component", "m_LocalIdentfierInFile", "m_InstanceID",
        };
        private static readonly HashSet<string> Baked = new HashSet<string>(StringComparer.Ordinal) { "rows", "bakedWith", "bakedFrom" };

        private static JArray Fields(Scene edited, Dictionary<GameObject, GameObject> twin, Dictionary<GameObject, string> names, Func<GameObject, string> typeOf, List<string> notKept)
        {
            var list = new JArray();
            foreach (var t in All(edited))
            {
                if (!twin.TryGetValue(t.gameObject, out var ours)) continue;
                var fields = new JObject();
                void Compare(string part, Object theirs, Object mine)
                {
                    using var a = new SerializedObject(mine);
                    using var b = new SerializedObject(theirs);
                    var p = b.GetIterator();
                    var beside = a.GetIterator();   // the same field of ours: both have the same type, so the same fields in the same order
                    bool into = true, first = true;
                    while (p.Next(into))
                    {
                        into = false;
                        if (p.depth == 0 && p.name != "Array")   // a list's own array counts as deep as the list
                        {
                            bool there = beside.Next(first);
                            first = false;
                            if (there && SerializedProperty.DataEquals(p, beside)) continue;
                            if (Passed.Contains(p.name) || theirs is UnityWalkGrid && Baked.Contains(p.name)) continue;
                        }
                        var q = a.FindProperty(p.propertyPath);
                        if (p.propertyType == SerializedPropertyType.Generic) { into = true; continue; }
                        string value = ValueOf(p, twin, names, out var written);
                        if (q != null && q.propertyType == p.propertyType && Same(p, q, value, twin, names)) continue;
                        if (notKept != null) notKept.Add($"{t.name}: {part}.{p.propertyPath}");
                        else if (written != null) fields[part + "." + p.propertyPath] = written;
                    }
                }
                Compare("GameObject", t.gameObject, ours);
                var has = ComponentsOf(ours);
                foreach (var kv in ComponentsOf(t.gameObject))
                    if (has.TryGetValue(kv.Key, out var mine)) Compare(kv.Key, kv.Value, mine);
                    else notKept?.Add($"{t.name}: the component {kv.Key}");
                if (fields.Count > 0) list.Add(new JObject { ["object"] = names[ours], ["expects"] = typeOf(ours), ["fields"] = fields });
            }
            return list;
        }

        private static bool Same(SerializedProperty theirs, SerializedProperty ours, string value, Dictionary<GameObject, GameObject> twin, Dictionary<GameObject, string> names)
        {
            bool Near(float x, float y) => x == y || Mathf.Abs(x - y) <= 1e-5f * Mathf.Max(1f, Mathf.Abs(x));
            switch (theirs.propertyType)
            {
                case SerializedPropertyType.Float: return Near(theirs.floatValue, ours.floatValue);
                case SerializedPropertyType.Vector3: { Vector3 x = theirs.vector3Value, y = ours.vector3Value; return Near(x.x, y.x) && Near(x.y, y.y) && Near(x.z, y.z); }
                case SerializedPropertyType.Quaternion: { Quaternion x = theirs.quaternionValue, y = ours.quaternionValue; return Mathf.Abs(Quaternion.Dot(x, y)) > 1f - 1e-6f; }
                case SerializedPropertyType.ObjectReference:
                    if (value != null) return value == ValueOf(ours, null, names, out _);
                    // neither an asset nor an object of the scene: drawn again by who made it, or the scene's own mesh or material
                    Object a = theirs.objectReferenceValue, b = ours.objectReferenceValue;
                    if ((a.hideFlags & HideFlags.DontSave) != 0 || a is GameObject || a is Component) return b == null || !EditorUtility.IsPersistent(b);
                    return b != null && a.GetType() == b.GetType() && a.name == b.name;
                default: return value != null ? value == ValueOf(ours, null, names, out _) : SerializedProperty.DataEquals(theirs, ours);
            }
        }

        // a leaf as text to compare and as it is written (null: there is no way to write it). twin: the property is of the edited
        // scene, and what it points to is named as in the other
        private static string ValueOf(SerializedProperty p, Dictionary<GameObject, GameObject> twin, Dictionary<GameObject, string> names, out JToken written)
        {
            JToken Numbers(params float[] v) => new JArray(v.Cast<object>().ToArray());
            written = null;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.LayerMask: case SerializedPropertyType.ArraySize: case SerializedPropertyType.Character:
                    written = p.longValue; break;
                case SerializedPropertyType.Enum: written = p.intValue; break;
                case SerializedPropertyType.Boolean: written = p.boolValue; break;
                case SerializedPropertyType.Float: written = p.doubleValue; break;
                case SerializedPropertyType.String: written = p.stringValue ?? ""; break;
                case SerializedPropertyType.Vector2: written = Numbers(p.vector2Value.x, p.vector2Value.y); break;
                case SerializedPropertyType.Vector3: written = Numbers(p.vector3Value.x, p.vector3Value.y, p.vector3Value.z); break;
                case SerializedPropertyType.Vector4: written = Numbers(p.vector4Value.x, p.vector4Value.y, p.vector4Value.z, p.vector4Value.w); break;
                case SerializedPropertyType.Quaternion: written = Numbers(p.quaternionValue.x, p.quaternionValue.y, p.quaternionValue.z, p.quaternionValue.w); break;
                case SerializedPropertyType.Color: written = Numbers(p.colorValue.r, p.colorValue.g, p.colorValue.b, p.colorValue.a); break;
                case SerializedPropertyType.Rect: written = Numbers(p.rectValue.x, p.rectValue.y, p.rectValue.width, p.rectValue.height); break;
                case SerializedPropertyType.Bounds: { var b = p.boundsValue; written = Numbers(b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z); break; }
                case SerializedPropertyType.ObjectReference:
                {
                    var o = p.objectReferenceValue;
                    if (o == null) { written = JValue.CreateNull(); return "none"; }
                    if (EditorUtility.IsPersistent(o)) { written = new JObject { ["asset"] = GlobalObjectId.GetGlobalObjectIdSlow(o).ToString(), ["name"] = o.name }; break; }
                    var go = o as GameObject ?? (o as Component)?.gameObject;
                    if (go == null || twin != null && !twin.TryGetValue(go, out go) || !names.TryGetValue(go, out string name)) return null;
                    var at = new JObject { ["object"] = name };
                    if (o is Component c) at["component"] = ComponentsOf(c.gameObject).FirstOrDefault(kv => kv.Value == c).Key;
                    written = at;
                    break;
                }
                default: return null;
            }
            return written.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static void Write(JObject edits, Dictionary<string, GameObject> byName)
        {
            var problems = new List<string>();
            foreach (var e in Items(edits, "changed"))
            {
                if (!byName.TryGetValue((string)e["object"], out var go)) { problems.Add($"{(string)e["object"]}: no such object."); continue; }
                var has = ComponentsOf(go);
                foreach (var part in ((JObject)e["fields"]).Properties().GroupBy(f => f.Name.Substring(0, f.Name.IndexOf('.'))))
                {
                    Object target = part.Key == "GameObject" ? go : has.TryGetValue(part.Key, out var c) ? c : null;
                    if (target == null) { problems.Add($"{(string)e["object"]}: it has no {part.Key}."); continue; }
                    using var so = new SerializedObject(target);
                    foreach (var f in part)
                    {
                        string path = f.Name.Substring(part.Key.Length + 1);
                        try
                        {
                            var p = so.FindProperty(path) ?? throw new ArgumentException("no such field");
                            Set(p, f.Value, byName);
                        }
                        catch (Exception x) when (x is ArgumentException || x is InvalidCastException || x is FormatException) { problems.Add($"{(string)e["object"]}: {f.Name}: {x.Message}."); }
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            if (problems.Count > 0) throw new ArgumentException($"what was changed by hand does not fit any more: {string.Join(" ", problems.Take(20))}" +
                                                                (problems.Count > 20 ? $" … and {problems.Count - 20} more." : ""));
        }

        private static void Set(SerializedProperty p, JToken v, Dictionary<string, GameObject> byName)
        {
            float N(int i) => (float)v[i];
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.LayerMask: case SerializedPropertyType.ArraySize: case SerializedPropertyType.Character:
                    p.longValue = (long)v; break;
                case SerializedPropertyType.Enum: p.intValue = (int)v; break;
                case SerializedPropertyType.Boolean: p.boolValue = (bool)v; break;
                case SerializedPropertyType.Float: p.doubleValue = (double)v; break;
                case SerializedPropertyType.String: p.stringValue = (string)v; break;
                case SerializedPropertyType.Vector2: p.vector2Value = new Vector2(N(0), N(1)); break;
                case SerializedPropertyType.Vector3: p.vector3Value = new Vector3(N(0), N(1), N(2)); break;
                case SerializedPropertyType.Vector4: p.vector4Value = new Vector4(N(0), N(1), N(2), N(3)); break;
                case SerializedPropertyType.Quaternion: p.quaternionValue = new Quaternion(N(0), N(1), N(2), N(3)); break;
                case SerializedPropertyType.Color: p.colorValue = new Color(N(0), N(1), N(2), N(3)); break;
                case SerializedPropertyType.Rect: p.rectValue = new Rect(N(0), N(1), N(2), N(3)); break;
                case SerializedPropertyType.Bounds: p.boundsValue = new Bounds(new Vector3(N(0), N(1), N(2)), new Vector3(N(3), N(4), N(5))); break;
                case SerializedPropertyType.ObjectReference:
                    if (v.Type == JTokenType.Null) { p.objectReferenceValue = null; break; }
                    if (v["asset"] != null)
                    {
                        var asset = GlobalObjectId.TryParse((string)v["asset"], out var id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) : null;
                        p.objectReferenceValue = asset != null ? asset : throw new ArgumentException($"the asset '{(string)v["name"]}' is not in the project");
                        break;
                    }
                    if (!byName.TryGetValue((string)v["object"], out var go)) throw new ArgumentException($"there is no object {(string)v["object"]}");
                    if (v["component"] == null) { p.objectReferenceValue = go; break; }
                    p.objectReferenceValue = ComponentsOf(go).TryGetValue((string)v["component"], out var c) ? c : throw new ArgumentException($"{go.name} has no {(string)v["component"]}");
                    break;
                default: throw new ArgumentException($"a field of kind {p.propertyType} cannot be written");
            }
        }

        // a building kit draws its pieces from its fields
        private static void Rebuild(JObject edits, Dictionary<string, GameObject> byName)
        {
            foreach (string name in Items(edits, "changed").Select(e => (string)e["object"]).Concat(byName.Keys.Where(n => n[0] == '+')).Distinct().ToList())
                if (byName[name] != null)
                    foreach (var kit in byName[name].GetComponents<ModularAssetBehaviour>()) kit.Rebuild();
        }
    }
}
