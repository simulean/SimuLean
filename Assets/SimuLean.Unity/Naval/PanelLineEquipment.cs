using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// The equipment of one station of a <see cref="UnityPanelLine"/>, assembled from pieces: roller beds
    /// (<see cref="UnityRollerConveyor"/>, side by side), portals of the <c>PanelLine</c> kit stretched across the panel, their
    /// heads, and for the webs the library's industrial robot hung from the portal. Its frame is the station's: the flow along
    /// +X, the panel's centre over the origin. While the station works in Play the portals pass over the panel and the heads run
    /// along the girder. View only: it reads the element's state and moves its own pieces.
    /// </summary>
    public class PanelLineEquipment : ModularAssetBehaviour
    {
        /// <summary>The kit's folder in the library; roller tops, girder underside and height (m), as the pieces are made
        /// (<c>Tools/Blender/specs/PanelLine.json</c>).</summary>
        public const string Kit = "PanelLine";
        public const float BedTop = 0.80f, GirderUnderside = 3.0f, GirderHeight = 0.9f, GirderFront = 0.35f;
        /// <summary>What the portal's rails stand clear of the panel on each side (m).</summary>
        public const float SideClear = 1.2f;
        /// <summary>Seconds of a portal's way there and back, and of a head's, while the station works.</summary>
        public const float PortalPeriod = 60f, HeadPeriod = 16f;

        [Serializable]
        public class Pieces
        {
            public GameObject PortalLeg, Girder, GirderEnd, FloorRail, ClampBeam, ClampHanger, SeamHead, MarkHead, PressHead, FilletHead;
        }

        [Header("Station")]
        public PanelStationKind kind;
        [Min(1f)] public float panelWidth = 14.4f, panelLength = 12f, stationLength = 16f;
        [Range(0, 4)] public int portals = 1;
        [Range(0, 12)] public int heads = 1;

        [Header("Pieces")]
        public Pieces pieces = new Pieces();
        [Tooltip("The robot hung from the portal of the web station.")]
        public GameObject webRobot;

        /// <summary>The portals' span between their rails (m).</summary>
        public float Span => panelWidth + 2f * SideClear;

        /// <summary>A portal that stands over its seam while the panel is fed under it; the others travel.</summary>
        public bool Travels => kind != PanelStationKind.PlateJoining;

        public override string GetSummary() =>
            $"{kind}: panel {panelWidth:0.##} × {panelLength:0.##} m, station {stationLength:0.##} m, {portals} portal(s) with {heads} head(s)";

        protected override void ResolvePieces()
        {
            ModularKit.ResolvePieces(pieces, Kit);
            if (webRobot == null) webRobot = ModularKit.Load("IndustrialRobot", "IndustrialRobot");
        }

        private string drawn;

        /// <summary>True when the pieces show other data than the fields have now (a new component is drawn at its defaults
        /// first; an undone change brings the fields back, not the pieces).</summary>
        public bool Stale => !HasGenerated || drawn != GetSummary();

        private sealed class Mover
        {
            public Transform T;
            public Vector3 Rest, Way;      // the way from its rest place, there and back
            public float Period, Phase;
        }

        private readonly List<Mover> movers = new List<Mover>();

        [ContextMenu("Rebuild Equipment")]
        public override void Rebuild()
        {
            var root = BeginBuild();
            drawn = GetSummary();
            movers.Clear();
            BuildBeds(root);
            if (kind == PanelStationKind.OpenBed || portals < 1) return;
            float half = Span / 2f;
            if (Travels)
                foreach (float z in new[] { -half, half }) BuildRail(root, z);
            // the portals share the panel's length: each passes over its own part
            float part = panelLength / portals;
            for (int i = 0; i < portals; i++)
            {
                float x = -panelLength / 2f + (i + 0.5f) * part;
                BuildPortal(root, Travels ? x : 0f, part, i);
            }
        }

        // the bed: rollers across the panel in strips along the flow, with a gap under a joining station's clamping beam
        private void BuildBeds(Transform root)
        {
            int strips = Mathf.Max(1, Mathf.RoundToInt(panelWidth / 1.8f));
            float pitch = panelWidth / strips, half = stationLength / 2f;
            bool gap = kind == PanelStationKind.PlateJoining && portals > 0;
            for (int i = 0; i < strips; i++)
            {
                float z = -panelWidth / 2f + (i + 0.5f) * pitch;
                if (gap)
                {
                    BuildBed(root, -half, -0.5f, z, pitch * 0.8f);
                    BuildBed(root, 0.5f, half, z, pitch * 0.8f);
                }
                else BuildBed(root, -half, half, z, pitch * 0.8f);
            }
        }

        private static void BuildBed(Transform root, float from, float to, float z, float width)
        {
            if (to - from < 0.5f) return;
            var go = new GameObject("Rollers", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(from, 0f, z);
            go.transform.localRotation = ItemVisuals.AlongFlow;
            var bed = go.AddComponent<UnityRollerConveyor>();
            bed.length = to - from;
            bed.width = width;
            bed.bedHeight = BedTop;
            bed.rollerPitch = 0.9f;
            bed.rollerRadius = 0.09f;
            bed.railWidth = 0.08f;
            bed.frameHeight = 0.18f;
            bed.frameThickness = 0.012f;
            bed.legSize = 0.10f;
            bed.legSpacing = 2.5f;
            bed.diagonalBraceEvery = 0;
            bed.Rebuild();
        }

        private void BuildRail(Transform root, float z)
        {
            var rail = Group(root, "Rail", new Vector3(-stationLength / 2f, 0f, z));
            rail.localRotation = ItemVisuals.AlongFlow;
            var all = ModularKit.Strip(rail, Vector3.zero, stationLength, pieces.FloorRail);
            if (combine) ModularKit.Combine(rail, all, chunkLength, 2);
        }

        private void BuildPortal(Transform root, float x, float part, int index)
        {
            float half = Span / 2f;
            var portal = Group(root, "Portal_" + index, new Vector3(x - (Travels ? HeadReach : 0f), 0f, 0f));
            var frame = Group(portal, "Frame", Vector3.zero);
            var all = ModularKit.Strip(frame, new Vector3(0f, 0f, -half), Span, pieces.Girder);
            var turned = Quaternion.Euler(0f, 180f, 0f);
            all.Add(ModularKit.Place(pieces.PortalLeg, frame, new Vector3(0f, 0f, half)));
            all.Add(ModularKit.Place(pieces.PortalLeg, frame, new Vector3(0f, 0f, -half), turned, Vector3.one));
            all.Add(ModularKit.Place(pieces.GirderEnd, frame, new Vector3(0f, 0f, half)));
            all.Add(ModularKit.Place(pieces.GirderEnd, frame, new Vector3(0f, 0f, -half), turned, Vector3.one));
            if (kind == PanelStationKind.PlateJoining)
            {
                float reach = half - 0.45f;
                all.AddRange(ModularKit.Strip(frame, new Vector3(0f, 0f, -reach), 2f * reach, pieces.ClampBeam));
                foreach (float z in new[] { -half + 0.6f, half - 0.6f })
                    all.Add(ModularKit.Place(pieces.ClampHanger, frame, new Vector3(0f, 0f, z)));
            }
            all.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(frame, all, Mathf.Max(chunkLength, 2f * Span), 2);

            if (Travels && part > 3f)
                movers.Add(new Mover { T = portal, Rest = portal.localPosition, Way = Vector3.right * (part / 2f - 1f), Period = PortalPeriod, Phase = 0.25f * index });

            float share = panelWidth / Mathf.Max(1, heads);
            for (int i = 0; i < heads; i++)
            {
                float z = -panelWidth / 2f + (i + 0.5f) * share;
                var head = BuildHead(portal, z);
                if (head == null) continue;
                // a mounting portal's cylinders press where they are; the others run along their part of the girder
                float sweep = kind == PanelStationKind.StiffenerMounting ? 0f : Mathf.Max(0f, share / 2f - 0.6f);
                if (sweep > 0f) movers.Add(new Mover { T = head, Rest = head.localPosition, Way = Vector3.forward * sweep, Period = HeadPeriod * Mathf.Max(1f, share / 4f) });
            }
        }

        // how far in front of the girder the heads work: a travelling portal stands that much behind its place
        private const float HeadReach = 0.67f;

        private Transform BuildHead(Transform portal, float z)
        {
            if (kind == PanelStationKind.WebMounting)
            {
                if (webRobot == null) return null;
                var hung = Group(portal, "Robot", new Vector3(GirderFront + 0.45f, GirderUnderside + GirderHeight, z));
                ModularKit.Place(webRobot, hung, Vector3.zero, Quaternion.Euler(0f, 0f, 180f) * webRobot.transform.localRotation, webRobot.transform.localScale);
                return hung;
            }
            var piece = kind == PanelStationKind.PlateJoining ? pieces.SeamHead
                      : kind == PanelStationKind.MarkingCutting ? pieces.MarkHead
                      : kind == PanelStationKind.StiffenerMounting ? pieces.PressHead : pieces.FilletHead;
            var go = ModularKit.Place(piece, portal, new Vector3(0f, 0f, z));
            return go != null ? go.transform : null;
        }

        private static Transform Group(Transform parent, string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            return go.transform;
        }

        // ------------------------------------------------------------------ motion (view only)

        private SElement element;
        private double lastTime = double.NaN;
        private float phase;

        private void Start()
        {
            element = GetComponentInParent<SElement>();
            // entering Play drops the lists of a kit built in edit mode: its own pieces are made again
            if (movers.Count == 0 && kind != PanelStationKind.OpenBed && portals > 0) Rebuild();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || element == null) return;
            var clock = UnitySimClock.Instance;
            double now = clock != null && clock.clock != null ? clock.clock.GetSimulationTime() : double.NaN;
            bool advancing = !double.IsNaN(now) && !double.IsNaN(lastTime) && now > lastTime;
            lastTime = now;
            if (!advancing || !MachineStateView.Working(element.GetElement()?.CurrentState.Name)) return;
            phase += Time.deltaTime;
            foreach (var m in movers)
                if (m.T != null) m.T.localPosition = m.Rest + m.Way * Mathf.Sin(2f * Mathf.PI * (phase / m.Period + m.Phase));
        }
    }
}
