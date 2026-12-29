using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>The engine element behind a picked object: what the camera, the HUD and the inspector select.</summary>
    public static class ElementPicking
    {
        /// <summary>
        /// Finds the engine <see cref="Element"/> behind a picked object by walking up the hierarchy:
        /// an <see cref="SElement"/> wrapper, or any component exposing an <see cref="Element"/> field/property
        /// (e.g. case-specific views).
        /// </summary>
        public static Element FindElement(GameObject go, out GameObject owner)
        {
            for (var t = go.transform; t != null; t = t.parent)
            {
                foreach (var c in t.GetComponents<MonoBehaviour>())
                {
                    if (c == null) continue;
                    Element el = null;
                    if (c is ICompositeElement composite) el = composite.PartAt(go);
                    else if (c is SElement se) { try { el = se.GetElement(); } catch { } }
                    else el = ReflectElement(c);
                    if (el != null) { owner = t.gameObject; return el; }
                }
            }
            // a member of a resource team (an operator, a vehicle): its resource, the member's view as the owner
            var team = go.GetComponentInParent<UnityResourceTeam>();
            var member = team != null ? team.ExecutorOf(go) : null;
            if (member != null)
            {
                owner = go;
                for (var t = go.transform; t != null && t != team.transform; t = t.parent) if (t.name == member.Name) { owner = t.gameObject; break; }
                return member;
            }
            owner = go;
            return null;
        }

        /// <summary>The item whose visual is <paramref name="go"/> or one of its parents (a load, a pod, a container), or null
        /// (<see cref="ItemViews.ItemOf"/>).</summary>
        public static Item FindItem(GameObject go, out GameObject visual) => ItemViews.ItemOf(go, out visual);

        /// <summary>True when a click on <paramref name="go"/> selects something: an element or an item.</summary>
        public static bool IsSelectable(GameObject go) => go != null && (FindItem(go, out _) != null || FindElement(go, out _) != null);

        /// <summary>The storage that has <paramref name="item"/> in one of its lanes now (not on its way, not drawn on a
        /// carrier), among <paramref name="elements"/>; null otherwise. A click on a stored load selects its storage.</summary>
        public static SimuLean.Storage.StorageSystem StorageHolding(Item item, IEnumerable<Element> elements)
        {
            if (item == null || elements == null || UnityVehicleAnimator.DrawsOnCarrier(item)) return null;
            foreach (var e in elements)
                if (e is SimuLean.Storage.StorageSystem s)
                    foreach (var r in s.StoredItems)
                        if (ReferenceEquals(r.Item, item)) return r.LaneId != null ? s : null;
            return null;
        }

        // ── pick volumes: places with no renderer of their own (a storage's cells on a network's nodes) ──

        private static readonly List<IPickVolume> volumes = new List<IPickVolume>();

        /// <summary>Registers a pick volume (a component whose places have no renderer of their own); unregister it when it goes.</summary>
        public static void Register(IPickVolume v) { if (v != null && !volumes.Contains(v)) volumes.Add(v); }
        public static void Unregister(IPickVolume v) => volumes.Remove(v);

        /// <summary>The nearest registered volume the ray crosses: its object and the distance, or null.</summary>
        public static GameObject PickVolume(Ray ray, out float distance)
        {
            GameObject best = null;
            distance = float.MaxValue;
            for (int i = volumes.Count - 1; i >= 0; i--)
            {
                var v = volumes[i];
                if (v == null || (v is Object o && o == null)) { volumes.RemoveAt(i); continue; }
                if (v.Raycast(ray, out float d) && d < distance) { distance = d; best = v.PickTarget; }
            }
            return best;
        }

        private static readonly Dictionary<System.Type, MemberInfo> memberCache = new Dictionary<System.Type, MemberInfo>();

        private static Element ReflectElement(MonoBehaviour c)
        {
            var type = c.GetType();
            if (!memberCache.TryGetValue(type, out var m))
            {
                const BindingFlags f = BindingFlags.Instance | BindingFlags.Public;
                foreach (var fi in type.GetFields(f)) if (typeof(Element).IsAssignableFrom(fi.FieldType)) { m = fi; break; }
                if (m == null)
                    foreach (var pi in type.GetProperties(f))
                        if (pi.CanRead && pi.GetIndexParameters().Length == 0 && typeof(Element).IsAssignableFrom(pi.PropertyType)) { m = pi; break; }
                memberCache[type] = m;
            }
            if (m is FieldInfo fld) return fld.GetValue(c) as Element;
            if (m is PropertyInfo prop) { try { return prop.GetValue(c) as Element; } catch { return null; } }
            return null;
        }
    }

    /// <summary>
    /// Something a click selects that has no renderer where it is clicked: e.g. a Storage System whose lanes are the
    /// nodes of a transport network (a field of single-load cells) — a click on an empty cell selects the storage. Registered
    /// with <see cref="ElementPicking.Register"/>; <see cref="SimCameraController.PickObject"/> tests it like an element's
    /// renderer. View only.
    /// </summary>
    public interface IPickVolume
    {
        /// <summary>True when <paramref name="ray"/> crosses one of its places, at <paramref name="distance"/> along it.</summary>
        bool Raycast(Ray ray, out float distance);
        /// <summary>The object a hit selects (an element's scene object).</summary>
        GameObject PickTarget { get; }
    }
}
