using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A coloured box standing in for a 3D model not made or imported yet, placed by the agent commands
    /// (<c>simulean_place_model asset=Box box=L,W,H colour=… name=…</c>): its pivot is the box's bottom centre, as a library
    /// model's, and its <see cref="size"/> runs along its own X (length), Z (width) and Y (height). Decoration, never part of
    /// the model; <c>simulean_place_model asset=… instead=&lt;name&gt;</c> puts the real model in its place. Nothing at run time.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class PlaceholderBox : MonoBehaviour
    {
        /// <summary>The box: length along X, height along Y, width along Z (metres).</summary>
        public Vector3 size = Vector3.one;
        public Color colour = new Color(0.78f, 0.78f, 0.78f);
    }
}
