using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// The turning positioner of a station that turns blocks over, made from its data with the pieces of the
    /// <c>BlockShopKit</c>: a tower at each end of the block, on floor rails, whose slide lifts it and whose plate rolls it
    /// about its long axis. The towers are as high as the largest block needs to turn clear of the floor. With the
    /// <see cref="BlockTurnView"/> beside it, which draws the block, the towers close on the block's ends and their claws on its
    /// height, and slide and plate follow it. View only.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Block Turner")]
    [RequireComponent(typeof(BlockTurnView))]
    public class UnityBlockTurner : ModularAssetBehaviour
    {
        /// <summary>Measures of the pieces (m), as they are made (<c>Tools/Blender/specs/BlockShopKit.json</c>).</summary>
        public const float Mast = 2f, BaseTop = 0.5f, PlateReach = 0.95f, ClawReach = 0.55f, FloorClear = 0.6f;
        /// <summary>Height a block lies at before and after its turn (m): its supports'.</summary>
        public const float Rest = UnityBerth.KeelHeight;
        /// <summary>How fast the towers and claws close on a block (m/s of the picture).</summary>
        public const float CloseSpeed = 3f;
        /// <summary>How far the towers stand back while there is no block between them (m).</summary>
        public const float StandBack = 0.8f;
        private const string WorkPointName = "Block Place";

        [Serializable]
        public class Pieces
        {
            public GameObject TurnerBase, TurnerMast, TurnerCap, TurnerHub, TurnerPlate, TurnerBeam, TurnerClaw;
        }

        [Header("Largest block")]
        [Tooltip("Length (along X), breadth (along Z) and height of the largest block it turns (m).")]
        [Min(1f)] public float blockLength = 14.4f;
        [Min(1f)] public float blockBreadth = 12f;
        [Min(0.3f)] public float blockHeight = 3f;

        [Header("Pieces")]
        public Pieces pieces = new Pieces();
        [Tooltip("The towers' floor rail (the panel line's) and what a block lies on (the berths' block).")]
        public GameObject rail, support;

        /// <summary>The height of the axis the block rolls about: half its diagonal, clear of its supports.</summary>
        public float AxisHeight => Mathf.Sqrt(blockBreadth * blockBreadth + blockHeight * blockHeight) / 2f + Mathf.Max(FloorClear, Rest + 0.1f);
        private float Top => AxisHeight + 0.9f;
        private float BeamLength => blockBreadth * 0.6f;
        private float ClawAt => BeamLength / 2f - 0.35f;

        public override string GetSummary() =>
            $"Block turner for {blockLength:0.##} × {blockBreadth:0.##} × {blockHeight:0.##} m: axis at {AxisHeight:0.##} m";

        private string Drawing => $"{GetSummary()}|{combine}|{chunkLength}";
        private string drawn;
        public bool Stale => !HasGenerated || drawn != Drawing;

        protected override void ResolvePieces()
        {
            ModularKit.ResolvePieces(pieces, UnityPaintHall.Kit);
            if (rail == null) rail = ModularKit.Load(PanelLineEquipment.Kit, "FloorRail");
            if (support == null) support = ModularKit.Load(UnityBerth.Kit, "BilgeBlock");
        }

        /// <summary>Draws the positioner again and gives its station the place of the block, on the supports, and its
        /// view the axis to turn about.</summary>
        [ContextMenu("Rebuild Turner")]
        public void Fit()
        {
            Rebuild();
            GetComponent<BlockTurnView>().axisHeight = AxisHeight;
            if (!TryGetComponent(out UnityMultiServer station)) return;
            var place = transform.Find(WorkPointName);
            if (place == null)
            {
                place = new GameObject(WorkPointName).transform;
                place.SetParent(transform, false);
            }
            place.localPosition = Vector3.up * Rest;
            station.inItemPosition = place;
        }

        // ------------------------------------------------------------------ the pieces

        // one tower: the whole of it moves along X, its slide up and down, its plate rolls, its claws close
        private sealed class Tower
        {
            public float Side;
            public Transform Body, Slide, Plate;
            public Transform[] Claws, Posts;
        }

        private readonly List<Tower> towers = new List<Tower>();
        private float gripLength, gripBreadth, gripHeight, axis, roll, open;

        public override void Rebuild()
        {
            var root = BeginBuild();
            drawn = Drawing;
            towers.Clear();
            var still = new List<GameObject>();
            var floor = Group(root, "Floor", Vector3.zero);
            float reach = blockLength / 2f + PlateReach + ClawReach + StandBack + 1.2f;
            foreach (float z in new[] { -1.45f, 1.45f })
                foreach (float side in new[] { -1f, 1f })
                {
                    // from the shortest block's end to the longest's
                    var strip = Group(floor, "Rail", new Vector3(side < 0f ? -reach : reach - RailLength, 0f, z));
                    strip.localRotation = ItemVisuals.AlongFlow;
                    still.AddRange(ModularKit.Strip(strip, Vector3.zero, RailLength, rail));
                }
            foreach (float x in new[] { -0.3f, 0.3f })
                foreach (float z in new[] { -0.3f, 0.3f })
                    still.Add(ModularKit.Place(support, floor, new Vector3(x * blockLength, 0f, z * blockBreadth), ItemVisuals.AlongFlow, Vector3.one));
            still.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(floor, still, chunkLength, 0);
            foreach (float side in new[] { -1f, 1f }) towers.Add(BuildTower(root, side));
            (gripLength, gripBreadth, gripHeight, axis, roll, open) = (blockLength, blockBreadth, blockHeight, Rest + blockHeight / 2f, 0f, StandBack);
            Pose();
        }

        private float RailLength => Mathf.Clamp(blockLength * 0.35f, 2.5f, 6f);

        private Tower BuildTower(Transform root, float side)
        {
            var t = new Tower { Side = side, Body = Group(root, side < 0f ? "Tower_In" : "Tower_Out", Vector3.zero) };
            t.Body.localRotation = Quaternion.Euler(0f, side < 0f ? 0f : 180f, 0f);
            var frame = Group(t.Body, "Frame", Vector3.zero);
            var all = new List<GameObject> { ModularKit.Place(pieces.TurnerBase, frame, Vector3.zero) };
            int n = Mathf.Max(1, Mathf.RoundToInt((Top - BaseTop) / Mast));
            float k = (Top - BaseTop) / (n * Mast);
            for (int j = 0; j < n; j++)
                all.Add(ModularKit.Place(pieces.TurnerMast, frame, Vector3.up * (BaseTop + j * Mast * k), Quaternion.identity, new Vector3(1f, k, 1f)));
            all.Add(ModularKit.Place(pieces.TurnerCap, frame, Vector3.up * Top));
            all.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(frame, all, chunkLength, 0);

            t.Slide = Group(t.Body, "Slide", Vector3.zero);
            ModularKit.Place(pieces.TurnerHub, t.Slide, Vector3.zero);
            t.Plate = Group(t.Slide, "Plate", Vector3.right * PlateReach);
            ModularKit.Place(pieces.TurnerPlate, t.Plate, Vector3.zero);
            Beam(t.Plate, new Vector3(0f, 0f, -BeamLength / 2f), Quaternion.identity, BeamLength);
            t.Posts = new[] { Group(t.Plate, "Post_0", Vector3.zero), Group(t.Plate, "Post_1", Vector3.zero) };   // the claws slide on them
            foreach (var post in t.Posts) Beam(post, new Vector3(0f, -blockHeight / 2f - 0.3f, 0f), Quaternion.Euler(-90f, 0f, 0f), blockHeight + 0.6f);
            t.Claws = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                // two under the block, and the same two upside down over it
                t.Claws[i] = Group(t.Plate, "Claw_" + i, Vector3.zero);
                t.Claws[i].localRotation = Quaternion.Euler(i < 2 ? 0f : 180f, 0f, 0f);
                ModularKit.Place(pieces.TurnerClaw, t.Claws[i], Vector3.zero);
            }
            return t;
        }

        private void Beam(Transform parent, Vector3 from, Quaternion turn, float length)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(length));
            for (int i = 0; i < n; i++)
                ModularKit.Place(pieces.TurnerBeam, parent, from + turn * Vector3.forward * (i * length / n), turn, new Vector3(1f, 1f, length / n));
        }

        private static Transform Group(Transform parent, string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            return go.transform;
        }

        // ------------------------------------------------------------------ motion (view only)

        private void Start()
        {
            if (towers.Count == 0) Rebuild();        // entering Play drops the lists of a kit built in edit mode
        }

        /// <summary>The block it holds now: its length, breadth and height, the height of its middle and how far it has rolled (degrees).
        /// Towers and claws close on it at <see cref="CloseSpeed"/> for <paramref name="seconds"/>.</summary>
        public void Hold(float length, float breadth, float height, float middle, float degrees, float seconds)
        {
            float step = CloseSpeed * seconds;
            gripLength = Mathf.MoveTowards(gripLength, Mathf.Min(length, blockLength), step);
            gripBreadth = Mathf.MoveTowards(gripBreadth, breadth, step);
            gripHeight = Mathf.MoveTowards(gripHeight, height, step);
            open = Mathf.MoveTowards(open, 0f, step);
            (axis, roll) = (middle, degrees);
            Pose();
        }

        /// <summary>No block to turn: the towers stand back for the next one, their slides down.</summary>
        public void Release(float seconds)
        {
            float step = CloseSpeed * seconds;
            open = Mathf.MoveTowards(open, StandBack, step);
            axis = Mathf.MoveTowards(axis, Rest + gripHeight / 2f, step);
            roll = 0f;                              // the claws are the same upside down
            Pose();
        }

        /// <summary>The middle of the blocks it lifts, and their roll, as its towers show them.</summary>
        public float SlideHeight => axis;

        private void Pose()
        {
            float at = Mathf.Clamp(gripBreadth / 2f - 0.6f, 0.3f, ClawAt);          // on the block, however narrow it is
            foreach (var t in towers)
            {
                if (t.Body == null) continue;
                t.Body.localPosition = Vector3.right * (t.Side * (gripLength / 2f + PlateReach + ClawReach + open));
                t.Slide.localPosition = Vector3.up * axis;
                t.Plate.localRotation = Quaternion.Euler(-t.Side * roll, 0f, 0f);
                for (int i = 0; i < t.Posts.Length; i++) t.Posts[i].localPosition = Vector3.forward * (i == 0 ? -at : at);
                for (int i = 0; i < t.Claws.Length; i++)
                {
                    float z = (i % 2 == 0 ? -at : at);
                    t.Claws[i].localPosition = new Vector3(0f, (i < 2 ? -1f : 1f) * gripHeight / 2f, z);
                }
            }
        }
    }
}
