using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The materials the scene's items can show as look variants (a reaction's Set Item Look with a variant: <c>'Primer'</c>,
    /// <c>item.colour</c>). A variant <c>V</c> on an item whose renderer shows material <c>M</c> becomes the listed material
    /// named <c>M_V</c> (a model's set: <c>CarBody</c> → <c>CarBody_Primer</c>), else the one named <c>V</c>; names match
    /// ignoring case. An empty or unknown variant puts the model's own materials back. View only: no result changes.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Item Materials", Singleton = true, Order = 5,
        Description = "Materials the items can switch to as look variants (Set Item Look with a variant: a body in white, primed, painted)")]
    [AddComponentMenu("SimuLean/Item Materials")]
    [DisallowMultipleComponent]
    [ExecuteAlways]   // registered in the editor too (previews, captures)
    public sealed class ItemMaterials : MonoBehaviour
    {
        [Tooltip("The materials of the look variants: for a model whose material is M, the variant V is the material named " +
                 "M_V (CarBody_Primer, CarBody_Red), else the one named V. Library models with several texture sets have " +
                 "them in their folder (Art/Models/<Model>/<Model>_<Set>.mat).")]
        public List<Material> materials = new List<Material>();

        private static readonly List<ItemMaterials> active = new List<ItemMaterials>();

        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }
        private void OnDisable() => active.Remove(this);

        /// <summary>The material that shows <paramref name="variant"/> in place of <paramref name="own"/> (null: none —
        /// the own material stays).</summary>
        public static Material Find(Material own, string variant)
        {
            if (string.IsNullOrWhiteSpace(variant)) return null;
            string v = variant.Trim();
            string baseName = own != null ? BaseName(own.name) : null;
            Material byName = null;
            foreach (var library in active)
                foreach (var m in library.materials)
                {
                    if (m == null) continue;
                    if (baseName != null && string.Equals(m.name, baseName + "_" + v, StringComparison.OrdinalIgnoreCase)) return m;
                    if (byName == null && string.Equals(m.name, v, StringComparison.OrdinalIgnoreCase)) byName = m;
                }
            return byName;
        }

        // a material's own name, without the instance suffix and without a variant of the same set already shown
        internal static string BaseName(string name)
        {
            const string instance = " (Instance)";
            if (name.EndsWith(instance, StringComparison.Ordinal)) name = name.Substring(0, name.Length - instance.Length);
            return name;
        }
    }
}
