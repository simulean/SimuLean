using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    public enum BerthKind { Slipway, BuildingDock }

    /// <summary>
    /// The berth a <see cref="UnityErectionDock"/> builds its hull on, made from its data with the pieces of the
    /// <c>BerthKit</c>: a <b>slipway</b> (an inclined floor that goes down into the sea, launching ways) or a <b>building
    /// dock</b> (a pit with its walls and gate), of any length and breadth, with its keel and bilge blocks, staging and
    /// crane rails. The hull lies along +X, the sea at its end; X is counted from this object as the blocks' <c>hull_x</c>
    /// is, and the hull stands on the blocks (<see cref="HullPose"/>). View only: it takes no part in the model.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("SimuLean/Visuals/Berth")]
    public class UnityBerth : ModularAssetBehaviour, IWorkFloor
    {
        /// <summary>The kit's folder in the library and its measures (m), as the pieces are made
        /// (<c>Tools/Blender/specs/BerthKit.json</c>).</summary>
        public const string Kit = "BerthKit";
        public const float KeelHeight = 1.4f, Segment = 6f, PanelHeight = 2f, GateSegment = 3f, StagingBay = 2.4f, GateDepth = 1f;
        /// <summary>The water under the yard's level at a dock's gate; over the ground at a slipway's end (m).</summary>
        public const float DockWater = -1.5f, SlipwayWater = 0.06f;
        private const float SeaMargin = 8f;

        [Serializable]
        public class Pieces
        {
            public GameObject Slab, WallPanel, Coping, KeelBlock, BilgeBlock, GroundWay, CraneRail, GatePanel, GateCap,
                              Staging, StagingEnd, StagingRail, Water;
        }

        [Header("Hull")]
        public BerthKind kind;
        [Tooltip("Length and breadth of the hull the berth takes (m).")]
        [Min(3f)] public float hullLength = 57.6f;
        [Min(3f)] public float hullBreadth = 24f;
        [Tooltip("Where the hull begins, on the axis its blocks' hull_x is counted (m): minus half a block when the first one is at 0.")]
        public float hullStart = -7.2f;
        [Tooltip("Free floor round the hull (m).")]
        [Range(2f, 20f)] public float margin = 5f;

        [Header("Berth")]
        [Tooltip("Slipway: its fall to the sea, metres in a hundred.")]
        [Range(0f, 10f)] public float slope = 5f;
        [Tooltip("Building dock: its floor under the yard's level (m).")]
        [Range(2f, 16f)] public float depth = 8f;
        [Tooltip("Levels of staging along both sides, 2 m each (0 = none).")]
        [Range(0, 10)] public int stagingLevels = 3;
        [Tooltip("Length of sea drawn at its end (m, 0 = none).")]
        [Range(0f, 400f)] public float sea = 30f;

        [Header("Crane track")]
        public bool craneRails = true;
        [Tooltip("On the other side of the berth (-Z).")]
        public bool cranesOnTheOtherSide;
        [Tooltip("Between the rails (m): 10.5 for the library's level-luffing crane.")]
        [Min(1f)] public float railGauge = 10.5f;
        [Tooltip("How far the track goes on past the berth's landward end, towards the block yard (m).")]
        [Min(0f)] public float railRunUp = 20f;

        [Header("Pieces")]
        public Pieces pieces = new Pieces();

        public float Length => hullLength + 2f * margin;
        public float Breadth => hullBreadth + 2f * margin;
        /// <summary>The berth's landward end and its end at the sea, along X from this object.</summary>
        public float Start => hullStart - margin;
        public float End => Start + Length;
        private bool Slipway => kind == BerthKind.Slipway;
        private float Fall => Slipway ? slope / 100f : 0f;

        /// <summary>The middle of the crane track (local z): a rail crane's team stands there, turned along X.</summary>
        public float CraneLine => (cranesOnTheOtherSide ? -1f : 1f) * (Breadth / 2f + RailClear + railGauge / 2f);
        private const float RailClear = 3f;

        // the berth's floor: its landward end over the axis; it falls towards +X
        private Quaternion FloorTurn => Quaternion.Euler(0f, 0f, -Mathf.Atan(Fall) * Mathf.Rad2Deg);
        private Vector3 FloorStart => new Vector3(Start, Slipway ? Length * Fall : -depth, 0f);

        /// <summary>Where the hull stands, in this object's frame: its origin (hull_x 0) on top of the keel blocks, inclined
        /// as the berth is.</summary>
        public void HullPose(out Vector3 position, out Quaternion rotation)
        {
            rotation = FloorTurn;
            position = FloorStart + rotation * new Vector3(-Start, KeelHeight, 0f);
        }

        /// <summary>A point of the berth's floor beside the hull, on the side away from the cranes, <paramref name="along"/>
        /// metres from the hull's beginning, in this object's frame: where its people work.</summary>
        public Vector3 WorkPoint(float along) =>
            FloorStart + FloorTurn * new Vector3(margin + along, 0f, (cranesOnTheOtherSide ? 1f : -1f) * ((hullBreadth + Breadth) / 4f + 0.8f));

        /// <summary>The berth's own floor under a point within its walls: its people are drawn on it.</summary>
        public bool FloorAt(Vector3 point, out float height)
        {
            Vector3 p = transform.InverseTransformPoint(point);
            bool within = p.x >= Start && p.x <= End && Mathf.Abs(p.z) <= Breadth / 2f;
            height = within ? transform.TransformPoint(p.x, Slipway ? (End - p.x) * Fall : -depth, p.z).y : 0f;
            return within;
        }

        /// <summary>Where the launched ship floats, in this object's frame: the hull just off the berth's end, 1.2 m in the water
        /// (it needs a <see cref="sea"/> longer than the hull).</summary>
        public Vector3 AfloatPoint => new Vector3(End + 4f - hullStart, Slipway ? -1.2f : DockWater - 1.2f, 0f);

        public override string GetSummary() =>
            $"{(Slipway ? "Slipway" : "Building dock")} for a hull of {hullLength:0.##} × {hullBreadth:0.##} m: {Length:0.##} × {Breadth:0.##} m, " +
            (Slipway ? $"fall {slope:0.##} %" : $"{depth:0.##} m deep");

        // everything the pieces are drawn from
        private string Drawing => $"{GetSummary()}|{hullStart}|{margin}|{stagingLevels}|{sea}|{craneRails}|{cranesOnTheOtherSide}|{railGauge}|{railRunUp}|{combine}|{chunkLength}";
        private string drawn;

        // where the crane's track and the afloat point were when it was last drawn: what stands there follows a new size
        [SerializeField, HideInInspector] private bool drawnOnce;
        [SerializeField, HideInInspector] private float drawnCraneLine;
        [SerializeField, HideInInspector] private Vector3 drawnAfloat;

        /// <summary>Where the crane's track and the launched ship were when the berth was last drawn; false before that.</summary>
        public bool LastDrawn(out float craneLine, out Vector3 afloat)
        {
            craneLine = drawnCraneLine;
            afloat = drawnAfloat;
            return drawnOnce;
        }

        /// <summary>True when the pieces show other data than the fields have now (an undone change brings the fields back,
        /// not the pieces).</summary>
        public bool Stale => !HasGenerated || drawn != Drawing;

        protected override void ResolvePieces() => ModularKit.ResolvePieces(pieces, Kit);

        // ------------------------------------------------------------------ the pieces

        [ContextMenu("Rebuild Berth")]
        public override void Rebuild()
        {
            var root = BeginBuild();
            drawn = Drawing;
            (drawnOnce, drawnCraneLine, drawnAfloat) = (true, CraneLine, AfloatPoint);
            var floor = Group(root, "Floor", FloorStart, FloorTurn);
            var level = Group(root, "Ground", new Vector3(Start, 0f, 0f), Quaternion.identity);
            var onFloor = new List<GameObject>();
            var onGround = new List<GameObject>();
            if (Slipway) BuildSlipway(floor, onFloor); else BuildDock(floor, level, onFloor, onGround);
            BuildBlocks(floor, onFloor);
            BuildStaging(floor, onFloor);
            if (craneRails)
                foreach (float z in new[] { CraneLine - railGauge / 2f, CraneLine + railGauge / 2f })
                    Run(level, onGround, pieces.CraneRail, new Vector3(-railRunUp, 0f, z), Length + railRunUp, Segment, true);
            if (sea > 0f) BuildSea(level, onGround);
            Finish(floor, onFloor);
            Finish(level, onGround);
            OpenTheFloor();
        }

        private void Finish(Transform container, List<GameObject> all)
        {
            all.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(container, all, chunkLength, 0);
        }

        private void BuildSlipway(Transform floor, List<GameObject> all)
        {
            float l = Length, w = Breadth, high = l * Fall + 0.6f, toe = Mathf.Min(sea * 0.3f, 12f);
            BuildFloor(floor, all, l + toe, w);
            Wall(floor, all, new Vector3(0f, 0f, w / 2f), l, high, true, false);
            Wall(floor, all, new Vector3(0f, 0f, -w / 2f), l, high, true, true);
            Wall(floor, all, new Vector3(0f, 0f, -w / 2f), w, high, false, false);
            foreach (float s in new[] { -1f, 1f })
                Run(floor, all, pieces.GroundWay, new Vector3(0.6f, 0f, s * hullBreadth * 0.23f), l - 1.2f + toe, Segment, true);
        }

        private void BuildDock(Transform floor, Transform level, List<GameObject> onFloor, List<GameObject> onGround)
        {
            float l = Length, w = Breadth;
            BuildFloor(floor, onFloor, l, w);
            Wall(level, onGround, new Vector3(0f, 0f, w / 2f), l + GateDepth, depth, true, true);
            Wall(level, onGround, new Vector3(0f, 0f, -w / 2f), l + GateDepth, depth, true, false);
            Wall(level, onGround, new Vector3(0f, 0f, -w / 2f), w, depth, false, true);
            for (int j = 0; j < Panels(depth); j++)
                Run(level, onGround, pieces.GatePanel, new Vector3(l, -j * PanelHeight, -w / 2f), w, GateSegment, false);
            Run(level, onGround, pieces.GateCap, new Vector3(l, 0f, -w / 2f), w, GateSegment, false);
        }

        private void BuildFloor(Transform floor, List<GameObject> all, float length, float width)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(width / Segment));
            float strip = width / n;
            for (int j = 0; j < n; j++)
                Run(floor, all, pieces.Slab, new Vector3(0f, 0f, -width / 2f + (j + 0.5f) * strip), length, Segment, true, false, strip / Segment);
        }

        private void BuildBlocks(Transform floor, List<GameObject> all)
        {
            Row(floor, all, pieces.KeelBlock, 1.8f, 0f);
            var rows = Slipway ? new[] { 0.36f } : new[] { 0.18f, 0.36f };       // a slipway's ways lie between them
            foreach (float r in rows)
            {
                Row(floor, all, pieces.BilgeBlock, 3.6f, r * hullBreadth);
                Row(floor, all, pieces.BilgeBlock, 3.6f, -r * hullBreadth);
            }
        }

        private void Row(Transform floor, List<GameObject> all, GameObject piece, float pitch, float z)
        {
            int n = Mathf.Max(2, Mathf.RoundToInt(hullLength / pitch));
            for (int i = 0; i < n; i++)
                all.Add(ModularKit.Place(piece, floor, new Vector3(margin + (i + 0.5f) * hullLength / n, 0f, z), ItemVisuals.AlongFlow, Vector3.one));
        }

        private void BuildStaging(Transform floor, List<GameObject> all)
        {
            if (stagingLevels < 1) return;
            foreach (bool far in new[] { true, false })
            {
                float z = (far ? 1f : -1f) * (hullBreadth / 2f + 1f);
                for (int j = 0; j < stagingLevels; j++)
                {
                    float y = j * PanelHeight;
                    Run(floor, all, pieces.Staging, new Vector3(margin, y, z), hullLength, StagingBay, true, far);
                    // the frame that closes the last bay: a run turned to the far side ends at its start
                    all.Add(ModularKit.Place(pieces.StagingEnd, floor, new Vector3(far ? margin : margin + hullLength, y, z),
                                             Turn(true, far), Vector3.one));
                }
                Run(floor, all, pieces.StagingRail, new Vector3(margin, stagingLevels * PanelHeight, z), hullLength, StagingBay, true, far);
            }
        }

        private void BuildSea(Transform level, List<GameObject> all)
        {
            float w = Breadth + 2f * SeaMargin, from = Slipway ? Length - 2f : Length + GateDepth, long_ = Slipway ? sea + 2f : sea;
            float y = Slipway ? SlipwayWater : DockWater;
            int n = Mathf.Max(1, Mathf.RoundToInt(w / Segment));
            for (int j = 0; j < n; j++)
                Run(level, all, pieces.Water, new Vector3(from, y, -w / 2f + (j + 0.5f) * w / n), long_, Segment, true, false, w / n / Segment);
            if (Slipway) return;
            const float quay = 4f;                                              // the basin's walls, down under the water
            Wall(level, all, new Vector3(from, 0f, w / 2f), long_, quay, true, true);
            Wall(level, all, new Vector3(from, 0f, -w / 2f), long_, quay, true, false);
            Wall(level, all, new Vector3(from, 0f, Breadth / 2f), SeaMargin, quay, false, true);
            Wall(level, all, new Vector3(from, 0f, -w / 2f), SeaMargin, quay, false, true);
        }

        private static int Panels(float height) => Mathf.Max(1, Mathf.CeilToInt(height / PanelHeight - 0.01f));

        // a wall under y: its front to +Z (along X) or to -X (along Z); turned, to the other side
        private void Wall(Transform parent, List<GameObject> all, Vector3 at, float length, float height, bool alongX, bool turned)
        {
            for (int j = 0; j < Panels(height); j++)
                Run(parent, all, pieces.WallPanel, at + Vector3.down * (j * PanelHeight), length, Segment, alongX, turned);
            Run(parent, all, pieces.Coping, at, length, Segment, alongX, turned);
        }

        private static Quaternion Turn(bool alongX, bool turned) => Quaternion.Euler(0f, (alongX ? 90f : 0f) + (turned ? 180f : 0f), 0f);

        // whole pieces along X or Z from `at`, stretched a little to fill the length; turned: their front to the other side
        private static void Run(Transform parent, List<GameObject> all, GameObject piece, Vector3 at, float length, float segment,
                                bool alongX, bool turned = false, float across = 1f)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(length / segment));
            float k = length / (n * segment);
            var way = alongX ? Vector3.right : Vector3.forward;
            for (int i = 0; i < n; i++)
                all.Add(ModularKit.Place(piece, parent, at + way * ((i + (turned ? 1 : 0)) * segment * k), Turn(alongX, turned), new Vector3(across, 1f, k)));
        }

        private static Transform Group(Transform parent, string name, Vector3 at, Quaternion turn)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = turn;
            return go.transform;
        }

        // ------------------------------------------------------------------ the hole in the scene's floor

        private Matrix4x4 openedAt;

        // a dock is a pit: the scene's floor is not drawn over it, nor over the water at its gate
        private void OpenTheFloor()
        {
            openedAt = transform.localToWorldMatrix;
            if (Slipway || !isActiveAndEnabled) { FloorOpenings.Clear(this); return; }
            var open = new List<Vector3[]> { Corners(Start, End + GateDepth, Breadth / 2f) };
            if (sea > 0f) open.Add(Corners(End + GateDepth, End + GateDepth + sea, Breadth / 2f + SeaMargin));
            FloorOpenings.Set(this, open);
        }

        private Vector3[] Corners(float x0, float x1, float z) => new[]
        {
            transform.TransformPoint(x0, 0f, -z), transform.TransformPoint(x1, 0f, -z),
            transform.TransformPoint(x1, 0f, z), transform.TransformPoint(x0, 0f, z),
        };

        private void OnEnable() => OpenTheFloor();
        private void OnDisable() => FloorOpenings.Clear(this);

        private void Update()
        {
            if (transform.localToWorldMatrix != openedAt) OpenTheFloor();
        }
    }
}
