using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The scene's objects by name while one <c>simulean_apply</c> runs. Without it each operation reads every object of the
    /// scene to find one name, so a long list on a large scene took minutes. Read again after every operation that may add,
    /// remove or rename an object (<see cref="Changed"/>); outside an apply there is none and each search reads the scene.
    /// </summary>
    internal sealed class SceneNameIndex : IDisposable
    {
        /// <summary>The index of the apply that runs, or null.</summary>
        public static SceneNameIndex Active { get; private set; }

        private readonly SceneNameIndex outer;
        private Dictionary<string, List<Transform>> byName;
        private bool namesTold;

        public SceneNameIndex() { outer = Active; Active = this; }
        public void Dispose() => Active = outer;

        /// <summary>The scene may have other objects or names: the next search reads it again.</summary>
        public void Changed() { byName = null; namesTold = false; }

        /// <summary>True once after each change: a list of names kept elsewhere is to be read again.</summary>
        public bool TakeChanged() { bool first = !namesTold; namesTold = true; return first; }

        /// <summary>The objects named <paramref name="name"/> in the open scenes (inactive ones too).</summary>
        public List<Transform> Named(string name)
        {
            if (byName == null)
            {
                byName = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
                foreach (var t in UnityCompat.FindAll<Transform>(true))
                {
                    if (t == null || !t.gameObject.scene.IsValid() || EditorUtility.IsPersistent(t)) continue;
                    string n = t.name;
                    if (!byName.TryGetValue(n, out var list)) byName[n] = list = new List<Transform>();
                    list.Add(t);
                }
            }
            if (!byName.TryGetValue(name, out var found)) return new List<Transform>();
            // the operation that runs may have destroyed or renamed some since
            found.RemoveAll(t => t == null || t.name != name);
            return new List<Transform>(found);
        }
    }
}
