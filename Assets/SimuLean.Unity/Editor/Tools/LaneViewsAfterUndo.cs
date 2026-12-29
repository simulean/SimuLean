using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// After an undo or redo, the beds, strips and markings of the length-limited lanes are fitted to their lengths again: the
    /// undo gives the lengths back, not what was drawn from them. At once — the lane's own refit waits for an editor update,
    /// which does not come while the editor is in the background.
    /// </summary>
    [InitializeOnLoad]
    internal static class LaneViewsAfterUndo
    {
        static LaneViewsAfterUndo() => Undo.undoRedoPerformed += Fit;

        public static void Fit()
        {
            if (Application.isPlaying) return;
            foreach (var q in UnityCompat.FindAll<UnityLengthLimitedQueue>(true))
                if (q != null && q.gameObject.scene.IsValid()) q.FitLaneViews();
        }
    }
}
