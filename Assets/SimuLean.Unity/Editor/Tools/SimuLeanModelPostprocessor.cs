using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Import conventions for the script-built 3D asset library
    /// (Tools/Blender -> the library folder &lt;Name&gt;/ under a root of <see cref="LibraryModels"/>).
    ///
    /// Each model folder holds &lt;Name&gt;.fbx plus a baked PBR set
    /// &lt;Name&gt;_Albedo / _MetallicSmoothness / _Normal / _Occlusion / _Emission .png.
    /// A modular KIT folder (IndustrialBuilding, OverheadCrane) instead holds one FBX per
    /// piece (Wall_Panel.fbx, EndTruck.fbx, ...) sharing the folder's texture set.
    /// On import this postprocessor:
    ///  - sets the texture types (normal map, linear masks, 2048 max);
    ///  - builds &lt;Name&gt;.mat (Standard, GPU instancing on) from the texture set, and
    ///    one material per extra colour set (&lt;Name&gt;_Orange_Albedo.png -> &lt;Name&gt;_Orange.mat);
    ///  - assigns that single shared material to every renderer of the model
    ///    (&lt;stem&gt;.mat, or the folder's &lt;Folder&gt;.mat for kit pieces);
    ///  - keeps kit-piece meshes readable so ModularKit.Combine can merge them;
    ///  - makes the material Cutout when the albedo has an alpha channel (hair cards, operator);
    ///  - replaces Unity's per-node auto LODGroups with ONE LODGroup on the model root,
    ///    built from every renderer named *_LOD0/1/2 anywhere in the hierarchy
    ///    (the last level is culled below 1 % of the screen height).
    ///
    /// Animate the named transforms (Mast, Carriage, Wheel_FL, Leaf, Trolley nodes, ...),
    /// never the *_LODn meshes. Only folders with their own &lt;Folder&gt;_Albedo.png are handled
    /// (<see cref="InLibrary"/>), so the pre-existing models keep their import settings.
    /// </summary>
    public class SimuLeanModelPostprocessor : AssetPostprocessor
    {
        // Screen-relative height at which each level stops being used (LOD0 > 25 %, LOD1 > 7 %;
        // the LAST level, whichever it is, stays until 1 % and is culled below). Tuned for
        // scenes with dozens of vehicles. ModularKit.Combine uses the same policy.
        static readonly float[] LodTransitions = { 0.25f, 0.07f };
        const float CullBelow = 0.01f;
        const int ShadowlessFromLod = 2;
        const float EmissionIntensity = 2f;     // matches the Blender preview material

        static readonly Regex LodName = new Regex(@"_LOD(\d+)$");
        static readonly string[] MapSuffixes =
            { "_Albedo", "_MetallicSmoothness", "_Normal", "_Occlusion", "_Emission" };

        /// <summary>
        /// A library asset: under a library root (<see cref="LibraryModels.IsLibraryPath"/>) AND in a folder that holds
        /// its own baked texture set (<c>&lt;Folder&gt;/&lt;Folder&gt;_Albedo.png</c>). Older hand-made models in the same
        /// root (AGV_Mouse, BufferBox, SourceFiles, ...) have no such set and keep their import settings untouched.
        /// </summary>
        static bool InLibrary(string path)
        {
            path = path.Replace('\\', '/');
            if (!LibraryModels.IsLibraryPath(path)) return false;
            string dir = Dir(path);
            return File.Exists($"{dir}/{Path.GetFileName(dir)}_Albedo.png");
        }

        static string Dir(string path) => Path.GetDirectoryName(path).Replace('\\', '/');
        static string FolderName(string path) => Path.GetFileName(Dir(path));

        /// A piece of a modular kit: an FBX not named after its folder (Wall_Panel.fbx in IndustrialBuilding/).
        static bool IsKitPiece(string path) =>
            Path.GetFileNameWithoutExtension(path) != FolderName(path);

        // ------------------------------------------------------------------ textures

        void OnPreprocessTexture()
        {
            if (!InLibrary(assetPath)) return;
            var ti = (TextureImporter)assetImporter;
            string stem = Path.GetFileNameWithoutExtension(assetPath);
            ti.maxTextureSize = Mathf.Min(ti.maxTextureSize, 2048);
            ti.mipmapEnabled = true;
            ti.anisoLevel = 4;
            if (stem.EndsWith("_Normal"))
            {
                ti.textureType = TextureImporterType.NormalMap;     // OpenGL (Y+) from Blender
            }
            else if (stem.EndsWith("_Albedo"))
            {
                ti.alphaIsTransparency = ti.DoesSourceTextureHaveAlpha();   // cut-out cards: no dark fringes
            }
            else if (stem.EndsWith("_MetallicSmoothness") || stem.EndsWith("_Occlusion"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = false;
            }
        }

        // ------------------------------------------------------------------ models

        void OnPreprocessModel()
        {
            if (!InLibrary(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importTangents = ModelImporterTangents.CalculateMikk;  // Blender bakes in MikkTSpace
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.isReadable = IsKitPiece(assetPath);      // ModularKit.Combine merges kit pieces on the CPU
            // The FBX materials are placeholders: the shared library material is assigned below.
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!InLibrary(assetPath)) return;
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(assetPath));
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (material != null)
                foreach (var r in renderers)
                    r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
            BuildLodGroup(root, renderers);
        }

        static void BuildLodGroup(GameObject root, Renderer[] renderers)
        {
            var byLevel = new SortedDictionary<int, List<Renderer>>();
            foreach (var r in renderers)
            {
                var m = LodName.Match(r.name);
                if (!m.Success) continue;
                int level = int.Parse(m.Groups[1].Value);
                if (!byLevel.TryGetValue(level, out var list)) byLevel[level] = list = new List<Renderer>();
                list.Add(r);
                if (level >= ShadowlessFromLod) r.shadowCastingMode = ShadowCastingMode.Off;
            }
            if (byLevel.Count < 2) return;

            foreach (var g in root.GetComponentsInChildren<LODGroup>(true))
                Object.DestroyImmediate(g);

            var lods = new List<LOD>();
            int i = 0;
            foreach (var kv in byLevel)
            {
                float h = i == byLevel.Count - 1 ? CullBelow : LodTransitions[Mathf.Min(i, LodTransitions.Length - 1)];
                lods.Add(new LOD(h, kv.Value.ToArray()));
                i++;
            }
            var group = root.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.None;
            group.SetLODs(lods.ToArray());
            group.RecalculateBounds();
        }

        // ------------------------------------------------------------------ materials

        /// &lt;stem&gt;.mat next to the model, else the folder's shared &lt;Folder&gt;.mat (kit pieces).
        static string MaterialPath(string modelPath)
        {
            string dir = Dir(modelPath);
            string own = $"{dir}/{Path.GetFileNameWithoutExtension(modelPath)}.mat";
            if (!IsKitPiece(modelPath) || AssetDatabase.LoadAssetAtPath<Material>(own) != null) return own;
            return $"{dir}/{FolderName(modelPath)}.mat";
        }

        /// Creating assets is only safe after import, so materials are made here. A model imported
        /// before its material could be loaded — the material made here after it, or, in a fresh
        /// checkout, the committed .mat imported after the model — is reimported once to pick it up.
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            var modelsToReimport = new HashSet<string>();
            foreach (var path in imported)
            {
                if (!InLibrary(path)) continue;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                string stem = Path.GetFileNameWithoutExtension(path);
                string dir = Path.GetDirectoryName(path).Replace('\\', '/');

                string suffix = ext == ".png" ? MapSuffixes.FirstOrDefault(s => stem.EndsWith(s)) : null;
                if (suffix != null)
                {
                    // any map completes the material (the maps may import in any order); a new material goes to the
                    // models already imported without it: the model of that name, or a kit's pieces
                    string baseName = stem.Substring(0, stem.Length - suffix.Length);
                    if (EnsureMaterial(dir, baseName))
                    {
                        string own = $"{dir}/{baseName}.fbx";
                        if (File.Exists(own)) modelsToReimport.Add(own);
                        if (baseName == Path.GetFileName(dir))
                            foreach (var fbx in Directory.GetFiles(dir, "*.fbx"))
                                if (IsKitPiece(fbx)) modelsToReimport.Add(fbx.Replace('\\', '/'));
                    }
                }
                else if (ext == ".fbx")
                {
                    bool created = EnsureMaterial(dir, IsKitPiece(path) ? FolderName(path) : stem);
                    if (created) modelsToReimport.Add(path);
                    else if (LacksItsMaterial(path) && reimported.Add(path)) modelsToReimport.Add(path);   // once per session: never a loop
                }
            }
            if (modelsToReimport.Count > 0)
                EditorApplication.delayCall += () =>
                {
                    foreach (var p in modelsToReimport)
                        AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                };
        }

        // the models this session reimported to pick up their material (main process: the import workers never get here)
        static readonly HashSet<string> reimported = new HashSet<string>();

        /// Marks a project's Library as checked for models imported without their material (<see cref="HealLibrary"/>).
        const string HealedMarker = "Library/SimuLeanModelMaterials.checked";

        /// A Library imported before this postprocessor reimported such models keeps them without their material (white)
        /// until each is reimported: once per Library, after the editor loads, every library model lacking its material is
        /// reimported. New imports are handled as they come (<see cref="OnPostprocessAllAssets"/>).
        [InitializeOnLoadMethod]
        static void HealLibraryOnce()
        {
            if (File.Exists(HealedMarker)) return;
            EditorApplication.delayCall += HealLibrary;
        }

        static void HealLibrary()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += HealLibrary;   // after the import / compile in progress
                return;
            }
            if (File.Exists(HealedMarker)) return;
            var white = AssetDatabase.FindAssets("t:Model", LibraryModels.Roots().Select(r => r.TrimEnd('/')).ToArray())
                .Select(AssetDatabase.GUIDToAssetPath).Where(LacksItsMaterial).ToList();
            foreach (var p in white)
                if (reimported.Add(p)) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            if (white.Count > 0) Debug.Log($"[SimuLean] Reimported {white.Count} library model(s) imported without their material.");
            File.WriteAllText(HealedMarker, "checked\n");
        }

        /// A library model whose renderers do not carry its material although the material loads now: it was imported
        /// before the material (a fresh checkout may import a model before its committed .mat).
        internal static bool LacksItsMaterial(string modelPath)
        {
            if (!InLibrary(modelPath) || !modelPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) return false;
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(modelPath));
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (material == null || model == null) return false;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != material) return true;
            return false;
        }

        /// A map of the set whose file is there but not imported yet: the material waits for it (that map's own import
        /// completes it) instead of being saved without it.
        static bool MapPending(string dir, string baseName)
        {
            foreach (var s in MapSuffixes)
                if (File.Exists($"{dir}/{baseName}{s}.png") && LoadMap(dir, baseName, s) == null)
                {
                    Debug.LogWarning($"[SimuLean] {dir}/{baseName}{s}.png is not imported yet: {baseName}.mat waits for it (reimport the map if this stays).");
                    return true;
                }
            return false;
        }

        /// The library's materials: the project renders with the Universal Render Pipeline.
        const string LitShader = "Universal Render Pipeline/Lit";

        /// Creates or refreshes &lt;dir&gt;/&lt;baseName&gt;.mat from the baked maps; returns true if created.
        static bool EnsureMaterial(string dir, string baseName)
        {
            var albedo = LoadMap(dir, baseName, "_Albedo");
            if (albedo == null || MapPending(dir, baseName)) return false;

            string matPath = $"{dir}/{baseName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool created = mat == null;
            var lit = Shader.Find(LitShader) ?? Shader.Find("Standard");   // a project without URP keeps the built-in one
            if (created)
                mat = new Material(lit) { name = baseName };
            else if (mat.shader != lit)
                mat.shader = lit;

            // URP Lit, metallic workflow, opaque (or alpha-clipped)
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetFloat("_Surface", 0f);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", albedo);
            SetCutout(mat, AlbedoHasAlpha(dir, baseName));

            var ms = LoadMap(dir, baseName, "_MetallicSmoothness");
            mat.SetTexture("_MetallicGlossMap", ms);
            SetKeyword(mat, "_METALLICSPECGLOSSMAP", ms != null);
            mat.SetFloat("_Metallic", 0f);   // with the map, metallic is the map's red channel
            mat.SetFloat("_Smoothness", ms != null ? 1f : 0.5f);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);   // metallic alpha

            var nrm = LoadMap(dir, baseName, "_Normal");
            mat.SetTexture("_BumpMap", nrm);
            mat.SetFloat("_BumpScale", 1f);
            SetKeyword(mat, "_NORMALMAP", nrm != null);

            var ao = LoadMap(dir, baseName, "_Occlusion");
            mat.SetTexture("_OcclusionMap", ao);
            mat.SetFloat("_OcclusionStrength", 1f);
            SetKeyword(mat, "_OCCLUSIONMAP", ao != null);

            var em = LoadMap(dir, baseName, "_Emission");
            mat.SetTexture("_EmissionMap", em);
            mat.SetColor("_EmissionColor", em != null ? Color.white * EmissionIntensity : Color.black);
            SetKeyword(mat, "_EMISSION", em != null);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

            mat.enableInstancing = true;   // dozens of identical vehicles batch into few draws

            if (created) AssetDatabase.CreateAsset(mat, matPath);
            else EditorUtility.SetDirty(mat);
            return created;
        }

        /// An albedo saved with an alpha channel (RGBA: cut-out cards such as hair) makes the material Cutout.
        static bool AlbedoHasAlpha(string dir, string baseName) =>
            AssetImporter.GetAtPath($"{dir}/{baseName}_Albedo.png") is TextureImporter ti && ti.DoesSourceTextureHaveAlpha();

        static void SetCutout(Material m, bool cutout)
        {
            m.SetFloat("_AlphaClip", cutout ? 1f : 0f);
            m.SetFloat("_Cutoff", 0.5f);
            m.SetOverrideTag("RenderType", cutout ? "TransparentCutout" : "");
            SetKeyword(m, "_ALPHATEST_ON", cutout);
            m.renderQueue = cutout ? (int)RenderQueue.AlphaTest : -1;
        }

        static Texture2D LoadMap(string dir, string baseName, string suffix) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{baseName}{suffix}.png");

        static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
        }

        [MenuItem(SimuLeanMenu.Checks + "Reimport 3D Model Library", priority = SimuLeanMenu.Maintenance)]
        static void ReimportLibrary()
        {
            var paths = AssetDatabase.FindAssets("", LibraryModels.Roots().Select(r => r.TrimEnd('/')).ToArray())
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(InLibrary)
                .Where(p => MapSuffixes.Any(s => Path.GetFileNameWithoutExtension(p).EndsWith(s))
                            || p.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) // textures first
                .ToList();
            foreach (var p in paths)
                AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            Debug.Log($"[SimuLean] Reimported {paths.Count} model-library assets.");
        }
    }
}
