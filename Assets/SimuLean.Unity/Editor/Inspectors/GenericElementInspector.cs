using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The inspector of every element without its own: its fields split between Parameters and
    /// Visual by kind (<see cref="SElementInspector.DrawRemaining"/>), the shared Flow / Resources / Statistics.
    /// </summary>
    [CustomEditor(typeof(SElement), true, isFallback = true)]
    [CanEditMultipleObjects]
    public class GenericElementInspector : SElementInspector
    {
        // every field is drawn by the base's DrawRemaining (Parameters / Visual by kind)
        protected override void DrawParameters() { }
        protected override void DrawVisual() { }
    }
}
