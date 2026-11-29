using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Parts of a placed 3D model (decoration: a library model or kit piece placed with <c>simulean_place_model</c>) switched
    /// off by name — the same rule as a station's <see cref="StationModel.hiddenParts"/> (<see cref="ModelParts"/>): a node of
    /// that name at any depth with every level of detail under it, e.g. a decorative booth's <c>Roof</c> and <c>Glazing</c>
    /// to see inside from above. Set by <c>simulean_place_model … hiddenParts=</c> or <c>simulean_set object=&lt;placed&gt;
    /// key=hiddenParts</c> (which adds this component). The switched-off state is saved with the scene, so Play and a reload
    /// show it as edited; a name taken out of the list shows its part again (removing the component leaves the parts as
    /// they are: empty the list first). View only, never part of the simulation model.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("SimuLean/Visuals/Hidden Model Parts")]
    public sealed class HiddenModelParts : MonoBehaviour
    {
        [Tooltip("Parts of this model to hide, by name (any depth; a part's levels of detail go with it): e.g. Roof, Glazing.")]
        public List<string> hiddenParts = new List<string>();

        // the parts this component switched off: shown again when their name leaves the list
        [SerializeField, HideInInspector] private List<GameObject> switchedOff = new List<GameObject>();

        // applied when the list is edited (the inspector, the commands); the state it leaves is saved with the scene, which
        // Play and a reload show as it is
#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying) return;
            UnityEditor.EditorApplication.delayCall += () => { if (this != null) Apply(); };
        }
#endif

        /// <summary>Switches the named parts off and the parts no longer named back on. Returns the names that pick no part.</summary>
        public List<string> Apply()
        {
            var named = new HashSet<GameObject>();
            foreach (var t in ModelParts.Find(transform, hiddenParts)) named.Add(t.gameObject);
            foreach (var go in switchedOff)
                if (go != null && !named.Contains(go) && !go.activeSelf) SetActive(go, true);
            // only what this component switches off is its to switch on again (a node the model ships inactive stays so)
            var keep = new HashSet<GameObject>();
            foreach (var go in named)
            {
                if (switchedOff.Contains(go)) keep.Add(go);
                else if (go.activeSelf) { SetActive(go, false); keep.Add(go); }
            }
            foreach (var go in keep)
                if (go.activeSelf) SetActive(go, false);
            if (switchedOff.Count != keep.Count || !switchedOff.TrueForAll(keep.Contains))
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RecordObject(this, "Hidden model parts");
#endif
                switchedOff = new List<GameObject>(keep);
            }
            return ModelParts.Unmatched(transform, hiddenParts);
        }

        private static void SetActive(GameObject go, bool on)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.Undo.RecordObject(go, "Hidden model parts");
#endif
            go.SetActive(on);
        }
    }
}
