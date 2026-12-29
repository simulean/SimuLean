using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SimuLean.Unity
{
    /// <summary>
    /// A scene's showcase rendering, opt-in (a demo, a video): post-processing (neutral tonemapping, bloom on the emissive
    /// lamps, a little contrast and saturation, a soft vignette), anti-aliasing and ambient occlusion on every camera that
    /// renders while it is on (the game view, the scene view, captures and recordings), a soft ambient light, one reflection probe over the floor so
    /// painted and metal surfaces reflect the hall, soft shadows from the sun, and an outside ground round the floor instead
    /// of the void. Everything it makes is built when it is enabled and never saved (only its fields are); a scene
    /// without it renders unchanged. A view only: nothing in the model.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Showcase Look", Singleton = true, Order = 6,
        Description = "Showcase rendering for demos and videos: post-processing, anti-aliasing, ambient light, reflections, outside ground")]
    [AddComponentMenu("SimuLean/Showcase Look")]
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed class ShowcaseLook : MonoBehaviour
    {
        [Header("Image")]
        [Tooltip("Bloom on bright and emissive surfaces (lamps, status lights); 0 = none.")]
        [Range(0f, 2f)] public float bloom = 0.35f;
        [Tooltip("Contrast added (−100..100).")]
        [Range(-50f, 50f)] public float contrast = 18f;
        [Tooltip("Saturation added (−100..100).")]
        [Range(-50f, 50f)] public float saturation = 8f;
        [Tooltip("Darkened image corners; 0 = none.")]
        [Range(0f, 0.6f)] public float vignette = 0.22f;
        [Tooltip("Exposure change in stops.")]
        [Range(-2f, 2f)] public float exposure = -0.1f;
        [Tooltip("Ambient occlusion (contact shadows where things meet the floor and each other): the cameras use the " +
                 "pipeline's renderer whose name ends in '" + ShowcaseRendererSuffix + "' (SimuLean's has screen-space " +
                 "ambient occlusion); without one, nothing changes.")]
        public bool ambientOcclusion = true;

        [Header("Light")]
        [Tooltip("Ambient light from above (sky), the horizon and below (the floor's bounce).")]
        public Color ambientSky = new Color(0.62f, 0.66f, 0.72f), ambientEquator = new Color(0.50f, 0.50f, 0.50f),
                     ambientGround = new Color(0.30f, 0.29f, 0.27f);
        [Tooltip("The scene's directional lights cast soft shadows.")]
        public bool softShadows = true;
        [Tooltip("A reflection probe over the floor (painted and metal surfaces reflect the hall).")]
        public bool reflections = true;

        [Header("Outside")]
        [Tooltip("A ground round the floor (asphalt), as far as Outside Size; off = the camera's background.")]
        public bool outsideGround = true;
        [Tooltip("Size of the outside ground (m, square), centred on the floor.")]
        [Min(50f)] public float outsideSize = 600f;
        public Color outsideColor = new Color(0.33f, 0.34f, 0.33f);
        [Tooltip("The cameras' background where nothing is drawn (a hazy sky).")]
        public Color background = new Color(0.72f, 0.78f, 0.84f);

        public const string BuiltChild = "ShowcaseBuilt";
        /// <summary>The name ending of the pipeline's renderer the cameras use for <see cref="ambientOcclusion"/>.</summary>
        public const string ShowcaseRendererSuffix = "_Showcase";
        // the cameras set to the showcase renderer, put back to the default one when the look goes off
        private readonly System.Collections.Generic.HashSet<Camera> onShowcaseRenderer = new System.Collections.Generic.HashSet<Camera>();
        private static ShowcaseLook active;
        private VolumeProfile profile;
        private Material groundMaterial;
        private MeshFilter ground;
        private Mesh wholeGround, openGround;

        /// <summary>The scene's showcase look when one is on (cameras made later — captures — follow it).</summary>
        public static ShowcaseLook Active => active != null && active.isActiveAndEnabled ? active : null;

        private void OnEnable()
        {
            active = this;
            Rebuild();
            FloorOpenings.Changed += OpenGround;
            RenderPipelineManager.beginCameraRendering += OnCamera;
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
#endif
        }

        private void OnDisable()
        {
            FloorOpenings.Changed -= OpenGround;
            RenderPipelineManager.beginCameraRendering -= OnCamera;
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
#endif
            ResetRenderers();
            FloorMarker.Remove(transform, BuiltChild);
            if (profile != null) UnityCompat.DestroyObject(profile);
            if (groundMaterial != null) UnityCompat.DestroyObject(groundMaterial);
            if (openGround != null) UnityCompat.DestroyObject(openGround);
            if (active == this) active = null;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () => { if (this != null && isActiveAndEnabled) Rebuild(); };
        }
#endif

        /// <summary>Builds the volume, probe and ground again from the fields.</summary>
        [SimuLeanAction("Rebuild the showcase look after the floor or the fields changed")]
        public void Rebuild()
        {
            FloorMarker.Remove(transform, BuiltChild);
            var root = new GameObject(BuiltChild) { hideFlags = HideFlags.DontSave };
            root.transform.SetParent(transform, false);
            BuildVolume(root.transform);
            Bounds floor = FloorBounds();
            if (reflections) BuildProbe(root.transform, floor);
            if (outsideGround) BuildGround(root.transform, floor);
            ApplyLight();
        }

        private void BuildVolume(Transform root)
        {
            if (profile != null) UnityCompat.DestroyObject(profile);
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.HideAndDontSave;
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            var b = profile.Add<Bloom>(true);
            b.intensity.Override(bloom);
            b.threshold.Override(1.0f);
            b.scatter.Override(0.6f);
            var c = profile.Add<ColorAdjustments>(true);
            c.contrast.Override(contrast);
            c.saturation.Override(saturation);
            c.postExposure.Override(exposure);
            var v = profile.Add<Vignette>(true);
            v.intensity.Override(vignette);
            v.smoothness.Override(0.45f);
            var go = new GameObject("Volume") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(root, false);
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.sharedProfile = profile;
        }

        private static void BuildProbe(Transform root, Bounds floor)
        {
            var go = new GameObject("Reflections") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(root, false);
            go.transform.position = floor.center + Vector3.up * 6f;
            var p = go.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Realtime;
            p.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            p.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            p.size = new Vector3(floor.size.x + 20f, 30f, floor.size.z + 20f);
            p.resolution = 256;
            p.intensity = 0.9f;
            p.RenderProbe();
        }

        private void BuildGround(Transform root, Bounds floor)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return;
            if (groundMaterial == null) groundMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            groundMaterial.SetColor("_BaseColor", outsideColor);
            groundMaterial.SetFloat("_Smoothness", 0.15f);
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Outside";
            go.hideFlags = HideFlags.DontSave;
            var col = go.GetComponent<Collider>();
            UnityCompat.DestroyObject(col);
            go.transform.SetParent(root, false);
            // just under the floor: the floor (and everything on it) stays on top
            go.transform.SetPositionAndRotation(new Vector3(floor.center.x, floor.min.y - 0.03f, floor.center.z), Quaternion.Euler(90f, 0f, 0f));
            go.transform.localScale = new Vector3(Mathf.Max(outsideSize, floor.size.x + 50f), Mathf.Max(outsideSize, floor.size.z + 50f), 1f);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = groundMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            ground = go.GetComponent<MeshFilter>();
            wholeGround = ground.sharedMesh;
            OpenGround();
        }

        // a building dock's pit is open in the ground round the floor too
        private void OpenGround()
        {
            if (ground == null) return;
            var parts = FloorOpenings.Cut(FloorOpenings.In(ground));
            if (parts == null) { ground.sharedMesh = wholeGround; return; }
            if (openGround == null) openGround = new Mesh { name = "Outside", hideFlags = HideFlags.HideAndDontSave };
            FloorOpenings.Fill(openGround, parts);
            ground.sharedMesh = openGround;
        }

        private void ApplyLight()
        {
            // compared first: a scene opened with the look already set is not changed
            if (RenderSettings.ambientMode != AmbientMode.Trilight) RenderSettings.ambientMode = AmbientMode.Trilight;
            if (RenderSettings.ambientSkyColor != ambientSky) RenderSettings.ambientSkyColor = ambientSky;
            if (RenderSettings.ambientEquatorColor != ambientEquator) RenderSettings.ambientEquatorColor = ambientEquator;
            if (RenderSettings.ambientGroundColor != ambientGround) RenderSettings.ambientGroundColor = ambientGround;
            if (!softShadows) return;
            foreach (var l in UnityCompat.FindAll<Light>())
                if (l != null && l.type == LightType.Directional && l.shadows == LightShadows.Hard) l.shadows = LightShadows.Soft;
        }

        /// <summary>Gives <paramref name="cam"/> the scene's showcase look now, when one is on (nothing otherwise): a camera
        /// made for one picture (a capture, a recording's) calls it before it renders, since the renderer a camera uses
        /// for a frame is chosen before the look hears that frame begin.</summary>
        public static void Prepare(Camera cam) => Active?.Apply(cam);

        // every camera that renders while the look is on: post-processing, SMAA, ambient occlusion, the hazy background
        private void OnCamera(ScriptableRenderContext context, Camera cam) => Apply(cam);

        private void Apply(Camera cam)
        {
            if (cam == null || !isActiveAndEnabled) return;
            var data = cam.GetUniversalAdditionalCameraData();
            if (data == null) return;
            if (!data.renderPostProcessing) data.renderPostProcessing = true;
            if (data.antialiasing != AntialiasingMode.SubpixelMorphologicalAntiAliasing)
            {
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                data.antialiasingQuality = AntialiasingQuality.High;
            }
            if (onShowcaseRenderer.Count > 16) onShowcaseRenderer.RemoveWhere(c => c == null);   // captures' cameras, gone
            int showcase = ambientOcclusion ? ShowcaseRendererIndex() : -1;
            if (showcase >= 0 && onShowcaseRenderer.Add(cam)) data.SetRenderer(showcase);
            else if (showcase < 0 && onShowcaseRenderer.Remove(cam)) data.SetRenderer(-1);
            if (cam.cameraType == CameraType.Game && cam.clearFlags == CameraClearFlags.SolidColor && cam.backgroundColor != background)
                cam.backgroundColor = background;
        }

        // the cameras back on the default renderer (they get the showcase one again at their next frame)
        private void ResetRenderers()
        {
            foreach (var cam in onShowcaseRenderer)
                if (cam != null) cam.GetUniversalAdditionalCameraData()?.SetRenderer(-1);
            onShowcaseRenderer.Clear();
        }

#if UNITY_EDITOR
        // a scene is saved with its cameras on the default renderer: opened where the pipeline has no showcase renderer,
        // a saved index would point at nothing
        private void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => ResetRenderers();
#endif

        /// <summary>The index of the pipeline's renderer whose name ends in <see cref="ShowcaseRendererSuffix"/>, or −1.</summary>
        public static int ShowcaseRendererIndex()
        {
            var asset = UniversalRenderPipeline.asset;
            if (asset == null) return -1;
            var list = asset.rendererDataList;
            for (int i = 0; i < list.Length; i++)
                if (list[i] != null && list[i].name.EndsWith(ShowcaseRendererSuffix, System.StringComparison.Ordinal)) return i;
            return -1;
        }

        // the floor the look is laid round: the SimuLean floors, else what the scene's renderers cover
        private static Bounds FloorBounds()
        {
            bool any = false;
            Bounds b = default;
            foreach (var f in UnityCompat.FindAll<SimuLeanFloor>())
            {
                var r = f != null ? f.GetComponent<Renderer>() : null;
                if (r == null) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (any) return b;
            return new Bounds(Vector3.zero, new Vector3(100f, 0f, 100f));
        }

    }
}
