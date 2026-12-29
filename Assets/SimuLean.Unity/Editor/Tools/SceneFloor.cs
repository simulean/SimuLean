using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The floor of a modelling scene: <see cref="SimuLeanSceneSetup"/> lays a <see cref="SimuLeanFloor"/> of
    /// <see cref="DefaultSize"/> × <see cref="DefaultSize"/> m at the origin when the scene has no ground (a SimuLean floor,
    /// an object called Floor / Ground, or a large flat surface at ground level), so elements are dragged onto something;
    /// <i>SimuLean ▸ Fit Floor to Model</i> resizes it to everything drawn, with a margin, on whole grid cells.
    /// </summary>
    public static class SceneFloor
    {
        public const float DefaultSize = 100f;
        public const float MinSize = 20f;
        public const string Name = "Floor";
        public const string MaterialPath = "Assets/SimuLean.Unity/Art/Floor/FloorGrid.mat";

        /// <summary>The height (m) a laid floor's surface lies at: just under the ground, so nothing standing on it flickers.</summary>
        public const float Level = -0.01f;

        /// <summary>Lays the default floor when <paramref name="scene"/> has no ground; returns the floor laid, or null.</summary>
        public static SimuLeanFloor Ensure(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || HasGround(scene)) return null;
            return Create(scene, new Vector2(DefaultSize, DefaultSize), Vector3.zero);
        }

        /// <summary>True when the scene already has a ground: a SimuLean floor, a root object called Floor or Ground, or a
        /// renderer that is a floor (<see cref="IsFloor(Renderer)"/>).</summary>
        public static bool HasGround(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == Name || root.name == "Ground") return true;
                if (root.GetComponentInChildren<SimuLeanFloor>(true) != null) return true;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    if (IsFloor(r)) return true;
            }
            return false;
        }

        /// <summary>Whether <paramref name="r"/> is ground: a SimuLean floor (a raised one too: a mezzanine), else — when it
        /// belongs to no SimuLean object (<see cref="ModelLayout.OwnerOf"/>: an element's pad, a floor zone, a floor plan or
        /// the building kit is no floor) — a flat renderer at least <see cref="MinSize"/> m on both sides lying at ground
        /// level. The one floor test of the scene set-up, the layout check and the view check.</summary>
        public static bool IsFloor(Renderer r) => IsFloor(r, ModelLayout.OwnerOf(r.transform));

        /// <summary><see cref="IsFloor(Renderer)"/> with the renderer's owner already known.</summary>
        internal static bool IsFloor(Renderer r, MonoBehaviour owner)
        {
            if (owner is SimuLeanFloor) return true;
            if (owner != null) return false;
            Bounds b = r.bounds;
            return b.size.x >= MinSize && b.size.z >= MinSize && b.size.y < 0.5f && b.max.y < 0.5f;
        }

        /// <summary>A floor of <paramref name="size"/> (x, z) metres centred at <paramref name="center"/> (undoable).</summary>
        public static SimuLeanFloor Create(Scene scene, Vector2 size, Vector3 center)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = Name;
            Object.DestroyImmediate(go.GetComponent<Collider>());   // decoration: nothing to hit (walk grids, placement)
            if (scene.IsValid()) SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(new Vector3(center.x, Level, center.z), Quaternion.Euler(90f, 0f, 0f));
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            else Debug.LogWarning($"[SimuLean] Floor material {MaterialPath} not found.");
            var floor = go.AddComponent<SimuLeanFloor>();
            go.transform.SetAsFirstSibling();
            Undo.RegisterCreatedObjectUndo(go, "Create floor");
            return floor;
        }

        /// <summary>
        /// Resizes the scene's floor (laid if missing) to everything drawn but the floor, plus <paramref name="margin"/>
        /// metres round it, rounded up to whole grid cells and at least <see cref="MinSize"/>; an empty scene gets the
        /// default floor at the origin. Returns the floor.
        /// </summary>
        public static SimuLeanFloor Fit(Scene scene, float margin = 5f)
        {
            SimuLeanFloor floor = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if ((floor = root.GetComponentInChildren<SimuLeanFloor>(true)) != null) break;

            Bounds? all = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.GetComponentInParent<SimuLeanFloor>() != null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                        continue;
                    if (all == null) all = r.bounds; else { Bounds b = all.Value; b.Encapsulate(r.bounds); all = b; }
                }

            Vector2 size = new Vector2(DefaultSize, DefaultSize);
            Vector3 center = Vector3.zero;
            if (all != null)
            {
                float cell = floor != null ? Mathf.Max(1f, floor.gridCell) : 5f;
                Bounds box = all.Value;
                size = new Vector2(RoundUp(Mathf.Max(MinSize, box.size.x + 2 * margin), cell),
                                   RoundUp(Mathf.Max(MinSize, box.size.z + 2 * margin), cell));
                center = new Vector3(Mathf.Round(box.center.x), 0f, Mathf.Round(box.center.z));
            }
            if (floor == null) return Create(scene, size, center);
            Undo.RecordObject(floor.transform, "Fit floor to model");
            Resize(floor, size, new Vector2(center.x, center.z));
            return floor;
        }

        /// <summary>The floor's size on the ground (world x, z, m) and its centre: its renderer's box, whatever its mesh (the
        /// set-up's quad laid flat, a plane).</summary>
        public static (Vector2 size, Vector2 center) Extent(SimuLeanFloor floor)
        {
            var b = floor.GetComponent<Renderer>().bounds;
            return (new Vector2(b.size.x, b.size.z), new Vector2(b.center.x, b.center.z));
        }

        /// <summary>Scales <paramref name="floor"/> so that it covers <paramref name="size"/> (world x, z, m) centred on
        /// <paramref name="center"/>, its height kept: each of its own axes lying along the world's X or Z is scaled by the
        /// ratio wanted along that direction, so a quad laid flat and a plane resize alike. The caller records the undo.</summary>
        public static void Resize(SimuLeanFloor floor, Vector2 size, Vector2 center)
        {
            var t = floor.transform;
            var (now, at) = Extent(floor);
            if (now.x < 1e-4f || now.y < 1e-4f) return;
            float kx = size.x / now.x, kz = size.y / now.y;
            var scale = t.localScale;
            for (int i = 0; i < 3; i++)
            {
                var axis = t.rotation * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward);
                if (Mathf.Abs(axis.x) > 0.9f) scale[i] *= kx;
                else if (Mathf.Abs(axis.z) > 0.9f) scale[i] *= kz;
            }
            // the pivot's offset from the box centre scales with it
            var p = t.position;
            var offset = new Vector2(at.x - p.x, at.y - p.z);
            t.localScale = scale;
            t.position = new Vector3(center.x - offset.x * kx, p.y, center.y - offset.y * kz);
        }

        /// <summary>A floor size (m) for <paramref name="needed"/>: rounded up to whole <paramref name="cell"/>s, at least
        /// <see cref="MinSize"/>.</summary>
        public static Vector2 Rounded(Vector2 needed, float cell)
            => new Vector2(RoundUp(Mathf.Max(MinSize, needed.x), cell), RoundUp(Mathf.Max(MinSize, needed.y), cell));

        private static float RoundUp(float v, float step) => Mathf.Ceil(v / step) * step;

        [MenuItem(SimuLeanMenu.Root + "Fit Floor to Model", true)]
        private static bool CanFit() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + "Fit Floor to Model", priority = SimuLeanMenu.Scene + 1)]
        private static void FitActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            Selection.activeObject = Fit(scene).gameObject;
            EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}
