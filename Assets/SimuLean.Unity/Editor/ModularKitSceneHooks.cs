using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Keeps the modular kits' generated pieces (walls, columns, strips, cranes: the <c>Generated</c> child and its combined
    /// meshes) out of the scene file — they are rebuilt from the kit's fields, and saved they made a hall's scene tens of
    /// megabytes. Just before a scene is saved its generated pieces are marked not to be saved, and unmarked once it is
    /// saved (nothing changes in the open scene, Play keeps them); when a scene is opened, a kit without its pieces is
    /// rebuilt (the scene is not marked modified).
    /// </summary>
    [InitializeOnLoad]
    internal static class ModularKitSceneHooks
    {
        private static readonly List<GameObject> marked = new List<GameObject>();

        static ModularKitSceneHooks()
        {
            EditorSceneManager.sceneSaving += (scene, path) => Mark(scene);
            EditorSceneManager.sceneSaved += scene => Unmark();
            EditorSceneManager.sceneOpened += (scene, mode) => RebuildMissing(scene);
            // the scenes already open when the editor starts or the scripts reload
            EditorApplication.delayCall += () =>
            {
                for (int i = 0; i < SceneManager.sceneCount; i++) RebuildMissing(SceneManager.GetSceneAt(i));
            };
        }

        private static IEnumerable<ModularAssetBehaviour> KitsIn(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) yield break;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var kit in root.GetComponentsInChildren<ModularAssetBehaviour>(true))
                    yield return kit;
        }

        private static void Mark(Scene scene)
        {
            Unmark();
            foreach (var kit in KitsIn(scene))
            {
                var generated = kit.transform.Find(ModularKit.GeneratedName);
                if (generated == null) continue;
                foreach (var t in generated.GetComponentsInChildren<Transform>(true))
                    if ((t.gameObject.hideFlags & HideFlags.DontSave) == 0)
                    {
                        t.gameObject.hideFlags |= HideFlags.DontSave;
                        marked.Add(t.gameObject);
                    }
            }
        }

        private static void Unmark()
        {
            foreach (var go in marked) if (go != null) go.hideFlags &= ~HideFlags.DontSave;
            marked.Clear();
        }

        /// <summary>Rebuilds the kits of <paramref name="scene"/> that have no generated pieces (a scene saved without them).</summary>
        internal static int RebuildMissing(Scene scene)
        {
            if (Application.isPlaying) return 0;
            int n = 0;
            foreach (var kit in KitsIn(scene))
                if (kit != null && !kit.HasGenerated) { kit.Rebuild(); n++; }
            return n;
        }
    }
}
