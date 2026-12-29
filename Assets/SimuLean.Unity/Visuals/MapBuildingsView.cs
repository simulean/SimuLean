using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The buildings of a map raised beside the roads of a <see cref="UnityTransportNetwork"/> (<c>SimuLean.Gis</c>): what they are of, so they follow the
    /// roads and are raised again without asking the same. The shapes are its children. Only drawn: a run does not know them.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MapBuildingsView : MonoBehaviour
    {
        [Tooltip("Whose data they are made from, to name with them (empty = nobody's).")]
        public string credit = "";
        [Tooltip("What was said of their heights, as JSON.")]
        public string answers = "";
        [Tooltip("The point of the Earth their shapes are measured from, in degrees.")]
        public double longitude, latitude;

        /// <summary>The file and the ground they are of: the answers are for those.</summary>
        [HideInInspector] public string of = "";
        /// <summary>The shapes that these took the place of: thrown away when the scene is saved without them.</summary>
        [HideInInspector] public List<string> replaced = new List<string>();
    }
}
