using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// An empty, named point of the scene — a waypoint of a paced line's path, an element's item position, a camera's
    /// target — placed by the agent commands (<c>simulean_place_model model=Marker</c>). Nothing at run time; a small gizmo in
    /// the editor. Decoration: never part of the model.
    /// </summary>
    [AddComponentMenu("SimuLean/Scene Marker")]
    public sealed class SceneMarker : MonoBehaviour
    {
        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 0.25f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * 0.6f);
        }
    }
}
