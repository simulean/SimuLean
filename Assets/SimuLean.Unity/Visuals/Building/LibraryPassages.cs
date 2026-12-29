using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The library models, and parts of models, that people walk through — a wall's door piece, a bay's curtain: the
    /// packs' model metadata a walk grid reads (<see cref="WalkGridModels"/>), so a door in a wall or a curtained bay front
    /// is not an obstacle while the wall or the bay is. An entry is a library model id (<c>Folder/File.fbx</c>, see
    /// <see cref="LibraryModels.IdOf"/>), the whole model or some of its nodes (a node's LOD meshes included, or one of them by its
    /// own name). Read in the
    /// editor, where a mesh's model is known: a built player keeps the grid it was baked with.
    /// </summary>
    public static class LibraryPassages
    {
        // model id → the passable nodes (null: the whole model)
        private static readonly Dictionary<string, string[]> passages = new Dictionary<string, string[]>();

        static LibraryPassages()
        {
            Add(SimuLeanPacks.Healthcare, "HospitalWall/HWall_Door.fbx");
            Add(SimuLeanPacks.Healthcare, "EdTreatmentBay/EdTreatmentBay.fbx", "Curtain", "Curtain_Open");
            Add(SimuLeanPacks.Healthcare, "PacuBay/PacuBay.fbx", "Curtain", "Curtain_Open");
            Add(SimuLeanPacks.Healthcare, "PreOpBay/PreOpBay.fbx", "Curtain", "Curtain_Open");
            // its far mesh draws the walls with the doors shut; the near ones, with the openings, are the walls
            Add(SimuLeanPacks.Healthcare, "Theatre/Theatre.fbx", "Door_In", "Door_Out", "Door_Core", "Body_LOD2");
            Add(SimuLeanPacks.Healthcare, "ConsultationBox/ConsultationBox.fbx", "Curtain");
        }

        // the pack names whose content an entry describes (the pack table reads it); the lookup is by model id
        private static void Add(string pack, string id, params string[] nodes) => passages[id] = nodes.Length == 0 ? null : nodes;

        /// <summary>The library model id of an asset (a model, one of its meshes), or null (not a library asset, or a
        /// built player).</summary>
        public static string ModelId(Object asset)
        {
#if UNITY_EDITOR
            if (asset == null) return null;
            string path = UnityEditor.AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return null;
            string id = LibraryModels.IdOf(path);
            return id == path.Replace('\\', '/') ? null : id;
#else
            return null;
#endif
        }

        /// <summary>True when the whole of <paramref name="model"/> (a library model asset, a kit piece) is walked through.</summary>
        public static bool Whole(Object model)
        {
            string id = ModelId(model);
            return id != null && passages.TryGetValue(id, out var nodes) && nodes == null;
        }

        /// <summary>True when people walk through what <paramref name="r"/> draws: a passable model, or a passable node of
        /// one (the renderer's object or a parent of it, below the model).</summary>
        public static bool Passable(Renderer r)
        {
            if (r == null) return false;
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            else
            {
                var filter = r.GetComponent<MeshFilter>();
                if (filter != null) mesh = filter.sharedMesh;
            }
            string id = ModelId(mesh);
            if (id == null || !passages.TryGetValue(id, out var nodes)) return false;
            if (nodes == null) return true;
            for (var t = r.transform; t != null; t = t.parent)
            {
                string node = NodeName(t.name);
                foreach (var n in nodes) if (node == n || t.name == n) return true;
            }
            return false;
        }

        // a node's name without its LOD suffix (Curtain_LOD1 → Curtain)
        private static string NodeName(string name)
        {
            int i = name.LastIndexOf("_LOD", System.StringComparison.Ordinal);
            return i > 0 && i + 4 < name.Length && int.TryParse(name.Substring(i + 4), out _) ? name.Substring(0, i) : name;
        }
    }
}
