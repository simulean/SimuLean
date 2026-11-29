using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The named parts of a 3D model, as <see cref="StationModel.hiddenParts"/> and <see cref="HiddenModelParts.hiddenParts"/>
    /// name them: a part is a node of that name at any depth (its whole subtree goes with it — every level of detail of a
    /// library model sits under its part node, <c>Roof</c> › <c>Roof_LOD0/1/2</c>), or, in a model whose levels are not
    /// grouped under a node, the meshes named <c>&lt;name&gt;_LOD&lt;n&gt;</c>. Matching is exact (case-sensitive) after trimming.
    /// </summary>
    public static class ModelParts
    {
        private static readonly Regex LodSuffix = new Regex(@"_LOD\d+$");

        /// <summary>The names given, trimmed, without the empty ones.</summary>
        public static List<string> Names(IEnumerable<string> names)
            => (names ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();

        /// <summary>Whether a node named <paramref name="nodeName"/> is the part <paramref name="name"/>: named so, or one of its levels
        /// (<c>name_LOD0</c>…).</summary>
        public static bool IsPart(string nodeName, string name)
            => string.Equals(nodeName, name, StringComparison.Ordinal)
               || (nodeName.Length > name.Length && nodeName.StartsWith(name, StringComparison.Ordinal)
                   && LodSuffix.IsMatch(nodeName) && LodSuffix.Match(nodeName).Index == name.Length);

        /// <summary>The nodes under <paramref name="root"/> (not the root) that the <paramref name="names"/> pick, outermost
        /// only: a node inside a picked one goes with it.</summary>
        public static List<Transform> Find(Transform root, IEnumerable<string> names)
        {
            var wanted = Names(names);
            var found = new List<Transform>();
            if (root == null || wanted.Count == 0) return found;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != root && wanted.Any(n => IsPart(t.name, n))) found.Add(t);
            return found.Where(t => !found.Any(o => o != t && t.IsChildOf(o))).ToList();
        }

        /// <summary>The <paramref name="names"/> that pick no node under <paramref name="root"/>.</summary>
        public static List<string> Unmatched(Transform root, IEnumerable<string> names)
        {
            var nodes = root != null ? root.GetComponentsInChildren<Transform>(true).Where(t => t != root).Select(t => t.name).ToList()
                                     : new List<string>();
            return Names(names).Where(n => !nodes.Any(node => IsPart(node, n))).ToList();
        }

        /// <summary>The part names <paramref name="root"/> offers (its nodes, the levels' <c>_LOD&lt;n&gt;</c> taken off), for
        /// a hint.</summary>
        public static List<string> PartNames(Transform root)
            => root == null ? new List<string>()
               : root.GetComponentsInChildren<Transform>(true).Where(t => t != root)
                     .Select(t => LodSuffix.Replace(t.name, "")).Distinct().ToList();

        /// <summary>A warning per name that picks nothing, with the parts <paramref name="root"/> has.</summary>
        public static string UnmatchedWarning(string owner, Transform root, IEnumerable<string> names)
        {
            var missing = Unmatched(root, names);
            if (missing.Count == 0) return null;
            var parts = PartNames(root);
            string have = parts.Count == 0 ? "none" : string.Join(", ", parts.Take(16)) + (parts.Count > 16 ? $" … ({parts.Count})" : "");
            return $"'{owner}'.hiddenParts: {string.Join(", ", missing.Select(m => "'" + m + "'"))} name{(missing.Count == 1 ? "s" : "")} " +
                   $"no part of its model, nothing hidden for {(missing.Count == 1 ? "it" : "them")} (its parts: {have}).";
        }
    }
}
