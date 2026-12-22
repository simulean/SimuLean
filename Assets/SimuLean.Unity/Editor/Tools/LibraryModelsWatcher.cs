using System.Linq;
using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// Keeps <see cref="LibraryModels"/>' folder index and <see cref="PackContents"/>' table in step with the asset
    /// database: a folder added, moved or removed under a library root, or a rewritten classification, drops them; the
    /// preset menu follows the packs that are there (<see cref="PackMenus"/>).
    internal sealed class LibraryModelsWatcher : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            var all = imported.Concat(deleted).Concat(moved).Concat(movedFrom);
            bool library = false, table = false;
            foreach (var p in all)
            {
                if (p == PackContents.FilePath) table = true;
                else if (p.StartsWith(LibraryModels.PacksRoot) || LibraryModels.IsLibraryPath(p)) library = true;
            }
            if (library)
            {
                LibraryModels.Invalidate();
                EditorApplication.delayCall += PackMenus.ContentChanged;   // a pack that came or left: the preset menu follows
            }
            if (table) PackContents.Invalidate();
        }
    }
}
