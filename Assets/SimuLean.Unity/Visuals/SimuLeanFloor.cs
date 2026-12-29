using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The floor of a modelling scene: a horizontal quad with a grid of 1 m lines and a heavier line every
    /// <see cref="gridCell"/> metres, laid on the world's metres whatever its size and position (the texture's tiling and
    /// offset follow the quad, per renderer). Created by <i>Set Up Scene</i> (100 × 100 m) and resized to the model by
    /// <i>SimuLean ▸ Fit Floor to Model</i>; decoration only — no collider, nothing reads it.
    /// Where something goes under the ground (<see cref="FloorOpenings"/>: a building dock) the floor is drawn without that part.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshRenderer))]
    public class SimuLeanFloor : MonoBehaviour
    {
        [Tooltip("Metres between the heavier grid lines (one tile of the grid texture); the light lines are every metre.")]
        [Min(1f)] public float gridCell = 5f;

        public enum Surface { Grid, Concrete }

        [Tooltip("Grid: the modelling grid (1 m lines). Concrete: a plant's sealed concrete floor, with its saw-cut joints " +
                 "every Grid Cell metres (a showcase; the grid is gone).")]
        public Surface surface = Surface.Grid;
        [Tooltip("Concrete: the floor's tint (a darker one sets the equipment off from a sunlit floor).")]
        public Color concreteTint = new Color(0.66f, 0.66f, 0.64f, 1f);

        private MaterialPropertyBlock block;
        private Vector3 appliedScale, appliedPosition;
        private Quaternion appliedRotation;

        private void OnEnable()
        {
            FloorOpenings.Changed += Apply;
            Apply();
        }

        private void OnDisable() => FloorOpenings.Changed -= Apply;
        private void OnValidate() => appliedScale = Vector3.zero;   // drawn again at the next update: objects cannot be made here

        private void Update()
        {
            if (transform.lossyScale != appliedScale || transform.position != appliedPosition || transform.rotation != appliedRotation) Apply();
        }

        /// <summary>Size of the floor on the ground (x, z) in metres: the quad is 1 × 1 m, laid flat.</summary>
        public Vector2 Size => new Vector2(transform.lossyScale.x, transform.lossyScale.y);

        private void Apply()
        {
            var r = GetComponent<MeshRenderer>();
            if (r == null) return;
            appliedScale = transform.lossyScale;
            appliedPosition = transform.position;
            appliedRotation = transform.rotation;
            Vector2 size = Size;
            float cell = Mathf.Max(1f, gridCell);
            // the quad's UV (0,0) is its corner at −x, −z: offsetting by that corner puts the lines on world multiples
            float x0 = transform.position.x - size.x * 0.5f, z0 = transform.position.z - size.y * 0.5f;
            block ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            var st = new Vector4(size.x / cell, size.y / cell, Frac(x0 / cell), Frac(z0 / cell));
            block.SetVector("_MainTex_ST", st);
            if (surface == Surface.Concrete)
            {
                var tex = ConcreteTexture();
                block.SetTexture("_BaseMap", tex);
                block.SetTexture("_MainTex", tex);
                block.SetVector("_BaseMap_ST", st);
                block.SetColor("_BaseColor", concreteTint);   // sealed concrete: mid grey by default, not paper white
                block.SetFloat("_Smoothness", 0.42f);
            }
            else
            {
                block.Clear();
                block.SetVector("_MainTex_ST", st);
            }
            r.SetPropertyBlock(block);
            DrawOpenings(r);
        }

        private const string CutName = "Floor With Openings";
        private MeshRenderer cut;

        // a floor with openings is drawn by a child that is never saved: the floor's own quad, its size and the scene's file
        // stay as they are
        private void DrawOpenings(MeshRenderer r)
        {
            if (!isActiveAndEnabled) return;
            var parts = FloorOpenings.Cut(FloorOpenings.In(this));
            if (cut == null)
            {
                var had = transform.Find(CutName);      // after a reload, or in a copy of a floor: then its mesh is the first one's
                cut = had != null ? had.GetComponent<MeshRenderer>() : null;
                if (cut != null) cut.GetComponent<MeshFilter>().sharedMesh = NewMesh();
            }
            r.forceRenderingOff = parts != null;
            if (parts == null)
            {
                if (cut != null) cut.enabled = false;
                return;
            }
            if (cut == null)
            {
                var go = new GameObject(CutName, typeof(MeshFilter), typeof(MeshRenderer)) { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(transform, false);
                cut = go.GetComponent<MeshRenderer>();
                go.GetComponent<MeshFilter>().sharedMesh = NewMesh();
            }
            cut.enabled = true;
            cut.sharedMaterial = r.sharedMaterial;
            cut.shadowCastingMode = r.shadowCastingMode;
            cut.SetPropertyBlock(block);

            FloorOpenings.Fill(cut.GetComponent<MeshFilter>().sharedMesh, parts);
        }

        private static Mesh NewMesh() => new Mesh { name = CutName, hideFlags = HideFlags.HideAndDontSave };

        private static float Frac(float v) => v - Mathf.Floor(v);

        private static Texture2D concrete;

        /// <summary>One tile of sealed concrete (made once, never saved).</summary>
        // mottled grey, fine speckle, a saw-cut joint at its edges
        public static Texture2D ConcreteTexture()
        {
            if (concrete != null) return concrete;
            const int n = 512;
            concrete = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SimuLeanConcrete", hideFlags = HideFlags.HideAndDontSave,
                                                                         wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    float mottle = Tiled(u, v, 3f, 0f) * 0.55f + Tiled(u, v, 9f, 31f) * 0.30f + Tiled(u, v, 27f, 57f) * 0.15f;
                    float speck = Speck(x, y);
                    float g = 0.78f + (mottle - 0.5f) * 0.16f + (speck > 0.985f ? -0.10f : speck < 0.01f ? 0.06f : 0f);
                    int dx = Mathf.Min(x, n - 1 - x), dy = Mathf.Min(y, n - 1 - y);
                    if (Mathf.Min(dx, dy) < 1) g *= 0.80f;   // the saw-cut joint: a fine line, not a tile edge
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255);
                    px[y * n + x] = new Color32(b, b, (byte)Mathf.Clamp(b - 4, 0, 255), 255);
                }
            concrete.SetPixels32(px);
            concrete.Apply(true, true);
            return concrete;
        }

        // a fixed speckle per pixel (an integer hash: a view's pattern, no random stream)
        private static float Speck(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
        }

        // Perlin noise that tiles over the unit square (the period is the scale)
        private static float Tiled(float u, float v, float scale, float seed)
        {
            float x = u * scale, y = v * scale;
            float a = Mathf.PerlinNoise(x + seed, y + seed), b = Mathf.PerlinNoise(x - scale + seed, y + seed);
            float c = Mathf.PerlinNoise(x + seed, y - scale + seed), d = Mathf.PerlinNoise(x - scale + seed, y - scale + seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }
    }
}
