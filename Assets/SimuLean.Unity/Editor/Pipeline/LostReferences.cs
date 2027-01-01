using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The prefabs and 3D models that the components of a scene name and the project does not have, for
    /// <c>simulean_validate</c> and the Model Check: a scene of another version, a pack that is not installed, a file that was
    /// deleted. Unity shows them only as <i>Missing</i> in the Inspector, and the model runs. The model of a station is told
    /// apart: people and items stand at its places, so without it the results change. Read-only.
    /// </summary>
    internal static class LostReferences
    {
        public static List<string> Warnings(GameObject root, Scene scene)
        {
            var warnings = new List<string>();
            var stations = InScope<StationModel>(root, scene).Where(LostModel).ToList();
            foreach (var instance in SceneIntegrity.MissingPrefabs(scene))
                if (StationOf(instance) is StationModel s && !stations.Contains(s) && (root == null || s.transform.IsChildOf(root.transform))) stations.Add(s);
            if (stations.Count > 0)
                warnings.Add($"The 3D model of {Named(stations.Select(s => s.name))} is not in the project. People and items stand at the places of that model, so without it they can " +
                             "stand and walk elsewhere, and the results change. Put it back (install its pack, or copy its file from the SimuLean the model was made with). Another model, chosen " +
                             "in the Visual section, has its own places.");
            foreach (var c in InScope<MonoBehaviour>(root, scene))
                foreach (string field in LostFields(c))
                    warnings.Add($"'{c.name}': its {field} is not in the project, so nothing is drawn for it, and no size is read from it. Put the file back " +
                                 "(install its pack, or copy it from the SimuLean the model was made with), or choose another.");
            foreach (var c in InScope<UnityCombiner>(root, scene))
                if (c.visualMode == UnityCombiner.VisualMode.NewItem && IsEmpty(c, nameof(UnityCombiner.combinedItemPrefab)))
                    warnings.Add($"'{c.name}': its visualMode is NewItem and it has no combinedItemPrefab, so the parts are shown on the main item (Attach). Choose the prefab, or Attach.");
            return warnings;
        }

        /// <summary>What there is to say of a source without an item prefab, in its Inspector and the Model Check; null when it has one, or one that is lost.
        /// <c>simulean_validate</c> does not: the items of some sources (orders, calls) are not to be seen.</summary>
        internal static string NoItemPrefab(UnitySource source)
            => source.itemPrefab == null && IsEmpty(source, nameof(UnitySource.itemPrefab))
                ? $"'{source.name}' has no item prefab: its items are not shown in the scene (Visual)." : null;

        /// <summary>The station whose own 3D model <paramref name="go"/> is, or is inside; null for any other object.</summary>
        internal static StationModel StationOf(GameObject go)
        {
            for (var t = go.transform; t.parent != null; t = t.parent)
                if (SceneIntegrity.BaseName(t.name) == StationModel.ModelChild && t.parent.TryGetComponent(out StationModel s)) return s;
            return null;
        }

        private static string Named(IEnumerable<string> names)
        {
            var all = names.Select(n => $"'{n}'").ToList();
            return string.Join(", ", all.Take(SceneIntegrity.MaxNamed)) + (all.Count > SceneIntegrity.MaxNamed ? $" and {all.Count - SceneIntegrity.MaxNamed} more" : "");
        }

        private static List<T> InScope<T>(GameObject root, Scene scene) where T : MonoBehaviour
            => (root != null ? new[] { root } : scene.IsValid() && scene.isLoaded ? scene.GetRootGameObjects() : new GameObject[0])
                .SelectMany(r => r.GetComponentsInChildren<T>(true)).Where(c => c != null).ToList();

        // the model it shows: one that it only offers draws nothing now
        private static bool LostModel(StationModel s)
        {
            if (s.look != StationModel.Look.Model || s.Chosen != null) return false;
            using var so = new SerializedObject(s);
            if (IsLost(so.FindProperty(nameof(StationModel.custom)))) return true;
            var options = so.FindProperty(nameof(StationModel.options));
            return s.selected >= 0 && s.selected < options.arraySize
                   && IsLost(options.GetArrayElementAtIndex(s.selected).FindPropertyRelative(nameof(StationModel.Option.model)));
        }

        private static IEnumerable<string> LostFields(MonoBehaviour c)
        {
            if (c is StationModel || PrefabFields(c.GetType()) is not { Count: > 0 } fields) yield break;
            // only what the scripts see as empty can be lost, and that is quick to know
            if (!fields.Any(f => HasEmpty(f, c))) yield break;
            using var so = new SerializedObject(c);
            foreach (var f in fields)
            {
                var p = so.FindProperty(f.Name);
                if (p == null) continue;
                if (!p.isArray) { if (IsLost(p)) yield return p.displayName; continue; }
                string inner = InnerPrefab(f.FieldType)?.Name;
                for (int i = 0; i < p.arraySize; i++)
                {
                    var e = p.GetArrayElementAtIndex(i);
                    if (IsLost(inner == null ? e : e.FindPropertyRelative(inner))) yield return $"{p.displayName} {i + 1}";
                }
            }
        }

        private static bool IsLost(SerializedProperty p)
            => p != null && p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue == null && p.objectReferenceEntityIdValue != EntityId.None;

        private static bool IsEmpty(Component c, string field)
        {
            using var so = new SerializedObject(c);
            var p = so.FindProperty(field);
            return p != null && p.objectReferenceValue == null && !IsLost(p);
        }

        // ── the fields of a component that hold prefabs ──────────────────────

        private static readonly Dictionary<Type, List<FieldInfo>> fieldsOf = new Dictionary<Type, List<FieldInfo>>();

        // the public ones: a prefab, a list of them, or a list of records with one
        private static List<FieldInfo> PrefabFields(Type type)
        {
            if (fieldsOf.TryGetValue(type, out var known)) return known;
            var found = (type.Namespace ?? "").StartsWith("SimuLean", StringComparison.Ordinal)
                ? type.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => !f.IsNotSerialized && !f.IsDefined(typeof(HideInInspector), true)
                    && (f.FieldType == typeof(GameObject) || ItemType(f.FieldType) == typeof(GameObject) || InnerPrefab(f.FieldType) != null)).ToList()
                : new List<FieldInfo>();
            return fieldsOf[type] = found;
        }

        private static Type ItemType(Type t)
            => t.IsArray ? t.GetElementType() : t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>) ? t.GetGenericArguments()[0] : null;

        private static FieldInfo InnerPrefab(Type list)
        {
            var item = ItemType(list);
            return item != null && item.IsDefined(typeof(SerializableAttribute), false) && !item.IsPrimitive && item != typeof(string)
                ? item.GetFields(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(f => f.FieldType == typeof(GameObject)) : null;
        }

        private static bool HasEmpty(FieldInfo f, object of)
        {
            object value = f.GetValue(of);
            if (f.FieldType == typeof(GameObject)) return (GameObject)value == null;
            var inner = InnerPrefab(f.FieldType);
            foreach (object item in (IEnumerable)value ?? new object[0])
                if (item == null || (GameObject)(inner == null ? item : inner.GetValue(item)) == null) return true;
            return false;
        }
    }
}
