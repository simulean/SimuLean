using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The hidden objects an overlay draws with (a map's quad, never saved): made here with their owner, destroyed with
    /// it. A hidden, never-saved object survives scene changes, so one whose owner is gone stays drawn in every scene the
    /// editor opens — a component that is not <c>ExecuteAlways</c> gets no <c>OnDisable</c> in Edit Mode (a test that
    /// paints a map and destroys it), and a domain reload forgets the owner's reference. <see cref="DestroyOrphans"/>
    /// removes those: the editor calls it after a reload and when a scene opens, outside Play.
    /// </summary>
    public static class OverlayVisuals
    {
        private static readonly Dictionary<GameObject, Object> owners = new Dictionary<GameObject, Object>();
        private static readonly HashSet<string> names = new HashSet<string>();

        /// <summary>A hidden, never-saved object named <paramref name="name"/>, drawn for <paramref name="owner"/>.</summary>
        public static GameObject Create(string name, Object owner)
        {
            names.Add(name);
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            owners[go] = owner;
            return go;
        }

        /// <summary>Destroys an object made by <see cref="Create"/>.</summary>
        public static void Release(GameObject go)
        {
            if (go == null) return;
            owners.Remove(go);
            UnityCompat.DestroyObject(go);
        }

        /// <summary>Overlay objects whose owner is gone (or unknown, after a domain reload) are destroyed; returns how
        /// many. <paramref name="name"/> are the overlays' object names (besides those made in this domain).</summary>
        public static int DestroyOrphans(params string[] name)
        {
            foreach (var n in name) names.Add(n);
            int destroyed = 0;
            foreach (var go in UnityEngine.Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go == null || go.hideFlags != HideFlags.HideAndDontSave || !names.Contains(go.name)) continue;
                if (go.transform.parent != null) continue;   // overlay objects are roots
                if (owners.TryGetValue(go, out var owner) && owner != null) continue;
                owners.Remove(go);
                UnityCompat.DestroyObject(go);
                destroyed++;
            }
            return destroyed;
        }

        /// <summary>How many overlay objects named <paramref name="name"/> exist now (tests).</summary>
        public static int Count(string name)
        {
            int n = 0;
            foreach (var go in UnityEngine.Resources.FindObjectsOfTypeAll<GameObject>())
                if (go != null && go.hideFlags == HideFlags.HideAndDontSave && go.name == name && go.transform.parent == null) n++;
            return n;
        }
    }
}
