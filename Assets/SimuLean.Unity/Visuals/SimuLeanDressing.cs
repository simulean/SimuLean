using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Marks what dressing the scene made (<c>simulean_place_model action=dress</c>): the root group <c>Dressing</c>, a group
    /// per kit (floor markings, building, crane supports, decoration, lighting) and each object made in them, with the
    /// elements it is placed for, its place in the plan and the plan it was made from. An object is the dressing's only when
    /// it carries this marker, or is one of the <see cref="parts"/> recorded when it was made (or the kit's own pieces inside
    /// them) — never by its name or its group: an object placed by hand, even under a generated one, is not the dressing's.
    /// Dressing again rebuilds only what its plan changes; <c>clear=true</c> removes only what it made. The root also keeps
    /// each floor it fitted or laid as it was before, so clearing the floor kit puts them back. Scene data only: nothing
    /// happens at run time.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class SimuLeanDressing : MonoBehaviour
    {
        /// <summary>The root group's name.</summary>
        public const string RootName = "Dressing";

        [Tooltip("The kit that made it (floor, building, cranes, markings, decor, lighting); empty = the root group.")]
        public string kit = "";

        [Tooltip("Its place in the plan: what it is for (a role, an area, the hall…) and its index there.")]
        public string key = "";

        [Tooltip("The elements it is placed for (decoration, an area's zone, a team's crane); empty = the whole model.")]
        public List<GameObject> anchors = new List<GameObject>();

        [Tooltip("The plan it was made from: dressing again keeps it when the plan is the same.")]
        public string signature = "";

        [Tooltip("The objects it was made of (the kit's pieces inside a building component are its own).")]
        public List<Transform> parts = new List<Transform>();

        /// <summary>A floor as it was before the dressing fitted it (or laid it).</summary>
        [Serializable]
        public class FloorRecord
        {
            public SimuLeanFloor floor;
            public bool created;
            public Vector3 position, scale = Vector3.one;
        }

        [Tooltip("Root only: the floors the dressing fitted or laid, as they were.")]
        public List<FloorRecord> floors = new List<FloorRecord>();
    }
}
