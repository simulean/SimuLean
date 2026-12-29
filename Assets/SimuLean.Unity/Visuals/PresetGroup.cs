using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The mark of a group that a preset of several parts placed (a screening line, a dispatch dock): one thing to who placed
    /// it, so the commands move, rename, remove and repeat it by its name. A parent object made by hand to tidy the scene has none and is
    /// never taken for one. It keeps the name its parts carry before their own, so that they still follow after the group, or some of
    /// them, were renamed by hand. Never part of the model; nothing at run time.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class PresetGroup : MonoBehaviour
    {
        [Tooltip("The name the group's parts carry before their own ('Line 1' of 'Line 1 Machine').")]
        public string partsName = "";

        /// <summary>Marks <paramref name="root"/>, a plain object whose parts its preset names after it.</summary>
        public static void Mark(GameObject root) => root.AddComponent<PresetGroup>().partsName = root.name;
    }
}
