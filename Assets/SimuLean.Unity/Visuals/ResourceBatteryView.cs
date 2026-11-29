using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A member's battery as a small bar over its view (red when low, green when full), facing the camera, and — while the
    /// member charges at a charger whose model has a <c>Lamp</c> — that lamp lit (every renderer under the <c>Lamp</c> node: one per LOD). It reads <see cref="TaskExecutor.Battery"/>
    /// only: it changes no material (a property block on the lamp, restored when the charge ends) and moves nothing in the
    /// model. Its team adds it to the member views it spawns when <see cref="UnityResourceTeam.showBatteries"/> is on.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ResourceBatteryView : MonoBehaviour, IViewState
    {
        /// <summary>How far (on the floor) a charger model's lamp may stand from its charger node.</summary>
        public const float LampReach = 1.5f;

        [Tooltip("Height of the bar over the member's pivot.")]
        public float height = 1.6f;
        [Tooltip("Length of the bar when full.")]
        public float width = 0.6f;
        [Tooltip("The lamp's colour while a member charges.")]
        public Color chargingLamp = new Color(0.2f, 1f, 0.35f);

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        private TaskExecutor member;
        private IReadOnlyDictionary<string, Renderer[]> lamps;
        private Transform bar, fill;
        private Renderer fillRenderer;
        private MaterialPropertyBlock block;
        private Renderer[] litLamp;
        private MaterialPropertyBlock[] lampBefore;

        /// <summary>The member it shows, and the chargers' lamps (each its renderers) by node id (may be empty).</summary>
        public void Bind(TaskExecutor executor, IReadOnlyDictionary<string, Renderer[]> chargerLamps)
        {
            member = executor;
            lamps = chargerLamps;
            if (bar == null) Build();
        }

        /// <summary>The charge shown now (0–1; NaN without a battery).</summary>
        public float Shown => member?.Battery != null ? (float)member.Battery.Fraction : float.NaN;

        private void Build()
        {
            bar = new GameObject("BatteryBar").transform;
            bar.SetParent(transform, false);
            var back = Quad("Back", new Color(0.1f, 0.1f, 0.1f), 0f);
            back.localScale = new Vector3(width + 0.04f, 0.1f, 1f);
            fill = Quad("Fill", Color.green, -0.001f);
            fillRenderer = fill.GetComponent<Renderer>();
            block = new MaterialPropertyBlock();
        }

        private Transform Quad(string name, Color color, float z)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            var col = q.GetComponent<Collider>();
            if (col != null) UnityCompat.DestroyObject(col);
            q.transform.SetParent(bar, false);
            q.transform.localPosition = new Vector3(0f, 0f, z);
            var r = q.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var b = new MaterialPropertyBlock();
            b.SetColor(BaseColor, color);
            b.SetColor(ColorId, color);
            r.SetPropertyBlock(b);
            return q.transform;
        }

        private void LateUpdate()
        {
            if (bar == null || member?.Battery == null) return;
            float f = Mathf.Clamp01((float)member.Battery.Fraction);
            bar.position = transform.position + Vector3.up * height;
            var cam = Camera.main;
            if (cam != null) bar.rotation = cam.transform.rotation;
            fill.localScale = new Vector3(Mathf.Max(0.0001f, width * f), 0.06f, 1f);
            fill.localPosition = new Vector3(-width * (1f - f) / 2f, 0f, -0.001f);
            var c = Color.Lerp(new Color(0.9f, 0.15f, 0.1f), new Color(0.2f, 0.85f, 0.3f), f);
            block.SetColor(BaseColor, c);
            block.SetColor(ColorId, c);
            fillRenderer.SetPropertyBlock(block);
            Lamp();
        }

        // The lamp of the charger it charges at, lit; the one it lit before, back as it was.
        private void Lamp()
        {
            Renderer[] want = null;
            if (member.CurrentState == ResourceStates.CHARGING && member.Location != null && lamps != null)
                lamps.TryGetValue(member.Location, out want);
            if (want == litLamp) return;
            Unlight();
            if (want == null) return;
            litLamp = want;
            lampBefore = new MaterialPropertyBlock[want.Length];
            for (int i = 0; i < want.Length; i++)
            {
                if (want[i] == null) continue;
                lampBefore[i] = new MaterialPropertyBlock();
                want[i].GetPropertyBlock(lampBefore[i]);
                var lit = new MaterialPropertyBlock();
                want[i].GetPropertyBlock(lit);
                lit.SetColor(BaseColor, chargingLamp);
                lit.SetColor(ColorId, chargingLamp);
                lit.SetColor(Emission, chargingLamp * 2f);
                want[i].SetPropertyBlock(lit);
            }
        }

        private void Unlight()
        {
            if (litLamp != null)
                for (int i = 0; i < litLamp.Length; i++)
                    if (litLamp[i] != null && lampBefore[i] != null) litLamp[i].SetPropertyBlock(lampBefore[i]);
            litLamp = null;
            lampBefore = null;
        }

        private void OnDestroy() => Unlight();

        /// <summary>The charge shown and whether it lights a charger's lamp. Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            view.Set("battery", Shown);
            view.Set("chargerLamp", litLamp != null);
        }
    }
}
