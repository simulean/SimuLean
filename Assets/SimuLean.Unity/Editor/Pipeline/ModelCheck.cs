using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <c>simulean_place_model action=check</c>: a 3D model read as text — a library model (or any model / prefab asset) or
    /// an object placed in the scene — so its real size and make-up are known without <c>eval</c> or a README: its bounds
    /// (length along its own X × width along Z × height, metres, as placed with no turn), the pivot against them, the
    /// triangles and renderers per LOD with the LODGroup's transition heights, each material with its shader and which maps
    /// are assigned, and its named sockets (child transforms with no renderer under them) with their offsets from the
    /// pivot. The bounds are the boxes of the renderers' meshes (LOD0 and the renderers outside the LODGroup), each turned
    /// into the model's frame — coarse where a turned mesh's box is larger than the mesh. Read-only: nothing is placed.
    /// </summary>
    internal static class ModelCheck
    {
        /// <summary>The most sockets listed (the rest counted).</summary>
        public const int MaxSockets = 40;

        /// <summary>The texture properties read as a material's maps (URP Lit and the built-in Standard names).</summary>
        private static readonly (string prop, string name)[] Maps =
        {
            ("_BaseMap", "base"), ("_MainTex", "base"), ("_BumpMap", "normal"), ("_MetallicGlossMap", "metallic"),
            ("_SpecGlossMap", "specular"), ("_OcclusionMap", "occlusion"), ("_EmissionMap", "emission"), ("_ParallaxMap", "height"),
            ("_DetailAlbedoMap", "detail"),
        };

        /// <summary>The check of <paramref name="asset"/> (a library model by folder / file, or an asset path) or of the
        /// placed object <paramref name="obj"/> — one of them.</summary>
        public static Dictionary<string, object> Of(string asset, string obj)
        {
            bool hasAsset = SimuLeanCommands.IsGiven(asset), hasObject = SimuLeanCommands.IsGiven(obj);
            if (hasAsset == hasObject)
                throw new ArgumentException("action=check reads one model: asset=<library model or asset path> or object=<placed object>, one of them.");
            GameObject root;
            string source;
            if (hasAsset)
            {
                root = SimuLeanCommands.ModelAsset(asset) ?? throw new ArgumentException($"No library model '{asset}' (simulean_place_model without an asset lists them).");
                source = AssetDatabase.GetAssetPath(root);
            }
            else
            {
                root = SimuLeanCommands.FindObject(obj);
                string from = PrefabUtility.IsPartOfPrefabInstance(root) ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) : null;
                source = string.IsNullOrEmpty(from) ? "a scene object" : "an instance of " + from;
            }
            return Describe(root, source, placed: hasObject);
        }

        /// <summary>The answer for <paramref name="root"/>. <paramref name="placed"/>: a scene object, measured in its own frame
        /// (its position and turn about the vertical taken out; its tilt and scale kept, as it stands).</summary>
        internal static Dictionary<string, object> Describe(GameObject root, string source, bool placed)
        {
            var t = root.transform;
            // the model's frame: the pivot at the origin, no turn about the vertical; metres. A placed model's turn is taken
            // without its asset's own root rotation (a Z-up import turned about X), whose Euler angles hide the yaw
            float yaw = placed ? SimuLeanCommands.PlacedYaw(root) : t.eulerAngles.y;
            var frame = placed ? Matrix4x4.TRS(t.position, Quaternion.Euler(0f, yaw, 0f), Vector3.one).inverse : Matrix4x4.Translate(-t.position);

            var lodGroup = root.GetComponentInChildren<LODGroup>(true);
            var lods = lodGroup != null ? lodGroup.GetLODs() : new LOD[0];
            var inLods = new HashSet<Renderer>(lods.SelectMany(l => l.renderers).Where(r => r != null));
            var all = root.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && !(r is LineRenderer) && !(r is TrailRenderer)).ToList();
            var outside = all.Where(r => !inLods.Contains(r)).ToList();
            var measured = (lods.Length > 0 ? lods[0].renderers.Where(r => r != null) : Enumerable.Empty<Renderer>()).Concat(outside).Distinct().ToList();

            var d = new Dictionary<string, object> { ["model"] = root.name, ["source"] = source };
            var box = BoundsIn(measured, frame);
            if (box.HasValue)
            {
                var b = box.Value;
                d["size"] = $"{M(b.size.x)} × {M(b.size.z)} × {M(b.size.y)} m (length along its X × width along its Z × height)";
                d["pivot"] = $"bottom at y {M(b.min.y)}, top at {M(b.max.y)}; the box's centre {M(b.center.x)}, {M(b.center.z)} from the pivot (x, z)" +
                             (Mathf.Abs(b.min.y) <= 0.01f && Mathf.Abs(b.center.x) <= 0.05f && Mathf.Abs(b.center.z) <= 0.05f ? ": the pivot is its bottom centre" : "");
            }
            else d["size"] = "no mesh to measure (no renderer with a mesh)";
            if (placed)
            {
                d["at"] = $"{M(t.position.x)}, {M(t.position.y)}, {M(t.position.z)}; rotY {Math.Round(yaw, 1).ToString(CultureInfo.InvariantCulture)}°" +
                          (Vector3.Distance(t.lossyScale, Vector3.one) > 0.001f ? $"; scale {M(t.lossyScale.x)}, {M(t.lossyScale.y)}, {M(t.lossyScale.z)}" : "");
            }

            // per LOD: renderers, triangles, transition height
            var lodRows = new List<string>();
            for (int i = 0; i < lods.Length; i++)
            {
                var rs = lods[i].renderers.Where(r => r != null).ToList();
                lodRows.Add($"LOD{i}: {rs.Count} renderer{(rs.Count == 1 ? "" : "s")}, {Triangles(rs)} triangles, shown down to " +
                            $"{Math.Round(lods[i].screenRelativeTransitionHeight * 100, 1).ToString(CultureInfo.InvariantCulture)} % of the screen height");
            }
            if (outside.Count > 0)
                lodRows.Add($"{(lods.Length > 0 ? "outside the LODGroup" : "no LODGroup")}: {outside.Count} renderer{(outside.Count == 1 ? "" : "s")}, {Triangles(outside)} triangles");
            if (lodRows.Count == 0) lodRows.Add("no renderer");
            d["lods"] = lodRows;

            // materials: shader and maps
            var mats = all.SelectMany(r => r.sharedMaterials).Distinct().ToList();
            var matRows = new List<string>();
            int missing = mats.Count(m => m == null);
            foreach (var m in mats.Where(m => m != null))
            {
                var set = new List<string>();
                var empty = new List<string>();
                foreach (var (prop, name) in Maps)
                {
                    if (!m.HasProperty(prop) || set.Contains(name) || empty.Contains(name)) continue;
                    if (m.GetTexture(prop) != null) { set.Add(name); empty.Remove(name); }
                    else empty.Add(name);
                }
                empty.RemoveAll(set.Contains);
                matRows.Add($"{m.name} ({m.shader.name}): maps {(set.Count == 0 ? "none" : string.Join(", ", set))}" +
                            (empty.Count > 0 ? $"; empty: {string.Join(", ", empty)}" : ""));
            }
            if (missing > 0) matRows.Add($"{missing} renderer slot{(missing == 1 ? "" : "s")} with no material (drawn magenta)");
            d["materials"] = matRows.Count > 0 ? (object)matRows : "none";

            // sockets: named child transforms with no renderer under them (attachment points), offsets from the pivot; a
            // skinned mesh's bones are its rig, not sockets
            var bones = new HashSet<Transform>(root.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(s => s.bones ?? new Transform[0]).Where(b => b != null));
            var sockets = t.GetComponentsInChildren<Transform>(true)
                .Where(c => c != t && !bones.Contains(c) && c.GetComponentsInChildren<Renderer>(true).Length == 0 && c.GetComponent<LODGroup>() == null)
                .Select(c =>
                {
                    var p = frame.MultiplyPoint3x4(c.position);
                    string turn = Quaternion.Angle(c.rotation, t.rotation) > 0.5f ? $", turned {Math.Round(Quaternion.Angle(c.rotation, t.rotation), 1).ToString(CultureInfo.InvariantCulture)}° from the model" : "";
                    return $"{SocketPath(c, t)}: {M(p.x)}, {M(p.y)}, {M(p.z)}{turn}";
                }).ToList();
            if (sockets.Count == 0) d["sockets"] = "none";
            else d["sockets"] = sockets.Count <= MaxSockets ? sockets : sockets.Take(MaxSockets).Concat(new[] { $"… {sockets.Count - MaxSockets} more" }).ToList();
            return d;
        }

        /// <summary>The box, in <paramref name="frame"/>, of the renderers' mesh boxes (null: no mesh).</summary>
        internal static Bounds? BoundsIn(IEnumerable<Renderer> renderers, Matrix4x4 frame)
        {
            Bounds? box = null;
            foreach (var r in renderers)
            {
                var mesh = MeshOf(r);
                if (mesh == null) continue;
                var m = frame * r.localToWorldMatrix;
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (box.HasValue) { var b = box.Value; b.Encapsulate(p); box = b; }
                    else box = new Bounds(p, Vector3.zero);
                }
            }
            return box;
        }

        private static Mesh MeshOf(Renderer r)
            => r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>() is MeshFilter f ? f.sharedMesh : null;

        /// <summary>The triangles the renderers draw (their meshes' triangle sub-meshes; readable or not).</summary>
        internal static long Triangles(IEnumerable<Renderer> renderers)
        {
            long n = 0;
            foreach (var r in renderers)
            {
                var mesh = MeshOf(r);
                if (mesh == null) continue;
                for (int s = 0; s < mesh.subMeshCount; s++)
                    if (mesh.GetTopology(s) == MeshTopology.Triangles) n += mesh.GetIndexCount(s) / 3;
            }
            return n;
        }

        private static string SocketPath(Transform c, Transform root)
        {
            var parts = new List<string>();
            for (var x = c; x != null && x != root; x = x.parent) parts.Insert(0, x.name);
            return string.Join("/", parts);
        }

        private static string M(float v) => LayoutCheck.M(v);
    }
}
