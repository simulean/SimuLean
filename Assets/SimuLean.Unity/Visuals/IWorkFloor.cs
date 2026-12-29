using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A component beside an element whose people stand on a floor of its own, over or under the scene's ground (a slipway's
    /// inclined floor, a dock's bottom). A member at work or at rest there is drawn on it; elements without one keep their
    /// people on the ground, whatever the height of their places. View only.
    /// </summary>
    public interface IWorkFloor
    {
        /// <summary>The height of the floor under <paramref name="point"/> (world), or false off this floor.</summary>
        bool FloorAt(Vector3 point, out float height);
    }
}
