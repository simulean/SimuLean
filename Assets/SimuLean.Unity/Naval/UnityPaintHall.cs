using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// The blasting and painting hall round a <see cref="UnityMultiServer"/>, made from its data with the pieces of the
    /// <c>BlockShopKit</c>: one cell for each of the station's slots, side by side along X, as large as the block it takes,
    /// with its walls, exhaust filters, fan unit, supports for the block and a folding door to −Z. The station's capacity is
    /// the number of cells and its items stand on the supports (<see cref="Fit"/>). In Play a cell's door closes while its
    /// block is worked on and opens when it is ready to leave. The hall has no roof, to look in. View only: it reads the
    /// station's state and moves its own doors.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Paint Hall")]
    [RequireComponent(typeof(UnityMultiServer))]
    public class UnityPaintHall : UnityBlockStation, IWorkFloor
    {
        /// <summary>The kits' folders in the library and their measures (m), as the pieces are made
        /// (<c>Tools/Blender/specs/BlockShopKit.json</c>).</summary>
        public const string Kit = "BlockShopKit";
        public const float Segment = 3f, LeafHeight = 1f, FloorTop = 0.05f, FoldedLeaf = 0.12f, WallThickness = 0.2f;
        /// <summary>Free height over the block (m), and how far out of the door's opening its columns stand.</summary>
        public const float Headroom = 1.5f, DoorJamb = 0.3f;

        [Serializable]
        public class Pieces
        {
            public GameObject HallWall, HallFilter, HallTop, HallPost, HallFloor, DoorLeaf, DoorHead, Duct, DuctDrop, FanUnit, WorkLift;
        }

        [Header("Hall")]
        [Tooltip("Work platforms in each cell, beside the block.")]
        [Range(0, 4)] public int workLifts = 2;
        [Tooltip("Seconds a door takes to open or close.")]
        [Min(0.1f)] public float doorTime = 4f;

        [Header("Pieces")]
        public Pieces pieces = new Pieces();
        [Tooltip("What a block stands on (the berths' block).")]
        public GameObject support;

        public float Height => FloorTop + UnityBerth.KeelHeight + blockHeight + Headroom;
        public override float SupportTop => FloorTop + UnityBerth.KeelHeight;

        // at the block's sides, one at each
        protected override Vector3 StaffPlace(bool second) =>
            (second ? 1f : -1f) * new Vector3(blockLength * 0.12f, 0f, blockBreadth / 2f + 0.9f) + Vector3.up * FloorTop;

        public override string GetSummary() =>
            $"Paint hall, {Cells} cell(s) for blocks of {blockLength:0.##} × {blockBreadth:0.##} × {blockHeight:0.##} m: {Length:0.##} × {Depth:0.##} m, {Height:0.##} m high";

        protected override string Drawing => $"{base.Drawing}|{workLifts}";

        public bool FloorAt(Vector3 point, out float height)
        {
            Vector3 p = transform.InverseTransformPoint(point);
            height = transform.TransformPoint(p.x, FloorTop, p.z).y;
            return Mathf.Abs(p.x) <= Length / 2f && Mathf.Abs(p.z) <= Depth / 2f;
        }

        protected override void ResolvePieces()
        {
            ModularKit.ResolvePieces(pieces, Kit);
            if (support == null) support = ModularKit.Load(UnityBerth.Kit, "BilgeBlock");
        }

        // ------------------------------------------------------------------ the pieces

        private sealed class Door
        {
            public Transform[] Leaves;
            public float Open = 1f, Drawn = -1f;
        }

        private readonly List<Door> doors = new List<Door>();
        private float leafHeight;

        protected override void Build(Transform root)
        {
            doors.Clear();
            var body = Group(root, "Hall", new Vector3(-Length / 2f, 0f, 0f));
            var all = new List<GameObject>();
            int rows = Mathf.Max(1, Mathf.RoundToInt(Height / Segment));
            float up = Height / (rows * Segment), cx = CellLength, d = Depth, h = Height;
            for (int c = 0; c < Cells; c++)
            {
                BuildCell(body, all, c * cx, rows, up);
                var door = Group(root, "Door_" + c, new Vector3(-Length / 2f + c * cx + DoorJamb, 0f, -d / 2f));
                doors.Add(BuildDoor(door, cx - 2f * DoorJamb));
            }
            for (int c = 0; c <= Cells; c++)
            {
                float x = c * cx;
                for (int j = 0; j < rows; j++)
                {
                    float y = j * Segment * up;
                    // a partition is two walls back to back: their inner faces to the cells
                    float back = c > 0 && c < Cells ? WallThickness : 0f;
                    if (c < Cells) Run(body, all, pieces.HallWall, new Vector3(x + back, y, -d / 2f), d, false, true, up);
                    if (c > 0) Run(body, all, pieces.HallWall, new Vector3(x - back, y, -d / 2f), d, false, false, up);
                    foreach (float z in new[] { -d / 2f, d / 2f })
                        all.Add(ModularKit.Place(pieces.HallPost, body, new Vector3(x, y, z), Quaternion.identity, new Vector3(1f, up, 1f)));
                }
                Run(body, all, pieces.HallTop, new Vector3(x, h, -d / 2f), d, false, c == 0);
            }
            all.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(body, all, chunkLength, 0);
            foreach (var door in doors) Pose(door);
        }

        private void BuildCell(Transform body, List<GameObject> all, float x, int rows, float up)
        {
            float cx = CellLength, d = Depth, h = Height, mid = x + cx / 2f;
            int strips = Mathf.Max(1, Mathf.RoundToInt(cx / Segment));
            for (int j = 0; j < strips; j++)
                Run(body, all, pieces.HallFloor, new Vector3(x + (j + 0.5f) * cx / strips, 0f, -d / 2f), d, false, false, 1f, cx / strips / Segment);
            for (int j = 0; j < rows; j++)
                Run(body, all, j == 0 ? pieces.HallFilter : pieces.HallWall, new Vector3(x, j * Segment * up, d / 2f), cx, true, true, up);
            Run(body, all, pieces.HallTop, new Vector3(x, h, d / 2f), cx, true, true);
            Run(body, all, pieces.DoorHead, new Vector3(x, h, -d / 2f), cx, true, false);
            // the extraction behind it: along the wall, down to its fan unit
            Run(body, all, pieces.Duct, new Vector3(x, h - 0.7f, d / 2f + 0.19f), cx, true, true);
            var back = Quaternion.Euler(0f, -90f, 0f);
            for (int j = 0; j < rows; j++)
                all.Add(ModularKit.Place(pieces.DuctDrop, body, new Vector3(mid - 0.4f, j * (h - 0.7f) / rows, d / 2f + 0.19f), back, new Vector3(1f, (h - 0.7f) / rows / Segment, 1f)));
            all.Add(ModularKit.Place(pieces.FanUnit, body, new Vector3(mid + 1.7f, 0f, d / 2f + 0.6f), back, Vector3.one));
            for (int i = 0; i < 3; i++)
                foreach (float z in new[] { -0.3f, 0.3f })
                    all.Add(ModularKit.Place(support, body, new Vector3(mid + (i - 1) * blockLength * 0.36f, FloorTop, z * blockBreadth), ItemVisuals.AlongFlow, Vector3.one));
            for (int i = 0; i < workLifts; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f, along = i < 2 ? side : -side;
                all.Add(ModularKit.Place(pieces.WorkLift, body, new Vector3(mid + along * blockLength * 0.32f, FloorTop, side * (blockBreadth / 2f + 0.9f)), ItemVisuals.AlongFlow, Vector3.one));
            }
        }

        private Door BuildDoor(Transform door, float width)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(Height / LeafHeight));
            leafHeight = Height / n;
            var leaves = new Transform[n];
            for (int j = 0; j < n; j++)
            {
                leaves[j] = Group(door, "Leaf_" + j, Vector3.zero);
                var parts = new List<GameObject>();
                Run(leaves[j], parts, pieces.DoorLeaf, Vector3.zero, width, true, false);
                parts.RemoveAll(g => g == null);
                if (combine) ModularKit.Combine(leaves[j], parts, Mathf.Max(chunkLength, 2f * width), 0);
            }
            return new Door { Leaves = leaves };
        }

        // closed, its sections hang one under the other; open, they are folded in the box over the opening
        private void Pose(Door door)
        {
            door.Drawn = door.Open;
            int n = door.Leaves.Length;
            for (int j = 0; j < n; j++)
            {
                if (door.Leaves[j] == null) continue;
                float shut = j * leafHeight, folded = Height + 0.05f + j * Mathf.Min(FoldedLeaf, 1.1f / n);
                door.Leaves[j].localPosition = new Vector3(0f, Mathf.Lerp(shut, folded, door.Open), 0f);
                door.Leaves[j].localScale = new Vector3(1f, Mathf.Lerp(leafHeight / LeafHeight, 0.1f, door.Open), 1f);
            }
        }

        // whole pieces along X or Z from `at`, stretched a little to fill the length. Their front (the inner face) looks to +Z
        // along X and to -X along Z; turned, to the other side
        private static void Run(Transform parent, List<GameObject> all, GameObject piece, Vector3 at, float length, bool alongX, bool turned,
                                float up = 1f, float across = 1f)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(length / Segment));
            float k = length / (n * Segment);
            var way = alongX ? Vector3.right : Vector3.forward;
            var turn = Quaternion.Euler(0f, (alongX ? 90f : 0f) + (turned ? 180f : 0f), 0f);
            for (int i = 0; i < n; i++)
                all.Add(ModularKit.Place(piece, parent, at + way * ((i + (turned ? 1 : 0)) * Segment * k), turn, new Vector3(across, up, k)));
        }

        // ------------------------------------------------------------------ the doors (view only)

        private UnityMultiServer station;

        private void Start()
        {
            station = GetComponent<UnityMultiServer>();
            // entering Play drops the lists of a kit built in edit mode: its doors are made again
            if (Application.isPlaying && doors.Count == 0) Rebuild();
        }

        private void LateUpdate()
        {
            if (Application.isPlaying && station != null && station.GetElement() is MultiServer ms) MoveDoors(ms, Time.deltaTime);
        }

        /// <summary>Moves each cell's door for <paramref name="seconds"/> towards shut while its slot works, open otherwise
        /// (the view's step; public for tests).</summary>
        public void MoveDoors(MultiServer ms, float seconds)
        {
            for (int i = 0; i < doors.Count; i++)
            {
                doors[i].Open = Mathf.MoveTowards(doors[i].Open, Works(ms, i) ? 0f : 1f, seconds / doorTime);
                if (!Mathf.Approximately(doors[i].Open, doors[i].Drawn)) Pose(doors[i]);
            }
        }

        /// <summary>How open the door of <paramref name="cell"/> is: 0 shut, 1 open.</summary>
        public float DoorOpen(int cell) => cell >= 0 && cell < doors.Count ? doors[cell].Open : 1f;

        private static bool Works(MultiServer ms, int slot)
        {
            foreach (var sp in ms.workInProgress)
                if (sp != null && sp.Index == slot && sp.GetState() == ElementState.PROCESSING) return true;
            return false;
        }
    }
}
