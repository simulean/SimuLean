using UnityEditor;
using UnityEditor.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Removes the overlays' hidden objects left without an owner (<see cref="OverlayVisuals.DestroyOrphans"/>): after a
    /// domain reload, which forgets every owner, and when a scene opens — never in Play, where a map that is being built
    /// owns its quad.
    /// </summary>
    [InitializeOnLoad]
    internal static class OverlayOrphanSweep
    {
        static OverlayOrphanSweep()
        {
            EditorApplication.delayCall += Sweep;
            EditorSceneManager.sceneOpened += (_, __) => Sweep();
        }

        private static void Sweep()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            OverlayVisuals.DestroyOrphans(UnityFootfallMap.VisualName);
        }
    }
}
