using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// The bays of a block shop round a station (<see cref="UnityCombiner"/> or <see cref="UnityMultiServer"/>), one for each of
    /// its slots: the marked floor with its stools, scaffolds along the block's sides, and the welding sets, gas and screens of
    /// the crew. Made from the shop's existing pieces and the size of the block. View only.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Block Bays")]
    public class UnityBlockBays : UnityBlockStation
    {
        /// <summary>Measures of the pieces (m): the floor's size and its stools' top, a scaffold bay's length and its deck.</summary>
        public const float PadLength = 16f, PadBreadth = 15f, StoolTop = 1.2f, ScaffoldBay = 2.5f, ScaffoldDeck = 2f;
        // the scaffold stands this far from the block; its half width
        private const float ScaffoldGap = 0.35f, ScaffoldHalf = 0.4f;

        [Serializable]
        public class Pieces
        {
            public GameObject WeldingMachine, GasRack, WeldingScreen;
        }

        [Header("Bays")]
        [Tooltip("Levels of scaffold along the block's two sides (0 = none).")]
        [Range(0, 4)] public int scaffoldLevels = 1;
        [Tooltip("Welding sets, gas rack and screens beside each bay.")]
        public bool equipment = true;

        [Header("Pieces")]
        public Pieces pieces = new Pieces();
        [Tooltip("The floor of a bay with its stools, and a bay of scaffold.")]
        public GameObject floor, scaffold;

        public override float SupportTop => StoolTop;

        public override string GetSummary() =>
            $"{Cells} block bay(s) for blocks of {blockLength:0.##} × {blockBreadth:0.##} × {blockHeight:0.##} m: {Length:0.##} × {Depth:0.##} m";

        protected override string Drawing => $"{base.Drawing}|{scaffoldLevels}|{equipment}";

        protected override void ResolvePieces()
        {
            ModularKit.ResolvePieces(pieces, "ShipyardShop");
            if (floor == null) floor = ModularKit.Load("FlatBlockBays", "BlockWorkspace_FlatBlock");
            if (scaffold == null) scaffold = ModularKit.Load("BlockWorkspace", "BlockScaffold");
        }

        // at the block's ends: its sides have the scaffolds
        protected override Vector3 StaffPlace(bool second) => new Vector3((second ? 1f : -1f) * (blockLength / 2f + 0.9f), 0f, 0f);

        protected override void Build(Transform root)
        {
            var body = Group(root, "Bays", Vector3.zero);
            var all = new List<GameObject>();
            for (int c = 0; c < Cells; c++) BuildBay(body, all, CellCentre(c), c);
            all.RemoveAll(g => g == null);
            if (combine) ModularKit.Combine(body, all, chunkLength, 0);
        }

        private void BuildBay(Transform body, List<GameObject> all, float x, int bay)
        {
            // the pad is made for a block of 14.4 × 12 m; a larger one gets a larger pad
            var size = new Vector3((blockLength + 1.6f) / PadLength, 1f, (blockBreadth + 3f) / PadBreadth);
            all.Add(ModularKit.Place(floor, body, new Vector3(x, 0f, 0f), Quaternion.identity, size));
            float side = blockBreadth / 2f + ScaffoldGap + ScaffoldHalf;
            int n = Mathf.Max(1, Mathf.FloorToInt(blockLength / ScaffoldBay));
            foreach (float z in new[] { -side, side })
                for (int level = 0; level < scaffoldLevels; level++)
                    for (int i = 0; i < n; i++)
                        all.Add(ModularKit.Place(scaffold, body, new Vector3(x + (i - (n - 1) / 2f) * ScaffoldBay, level * ScaffoldDeck, z),
                                                 Quaternion.Euler(0f, z < 0f ? 0f : 180f, 0f), Vector3.one));   // its open side to the block
            if (!equipment) return;
            float back = blockBreadth / 2f + Mathf.Max(clearance - 0.8f, ScaffoldGap + 2f * ScaffoldHalf + 0.6f);
            foreach (float s in new[] { -1f, 1f })
                all.Add(ModularKit.Place(pieces.WeldingMachine, body, new Vector3(x + s * blockLength * 0.3f, 0f, back), Quaternion.Euler(0f, 180f, 0f), Vector3.one));
            all.Add(ModularKit.Place(pieces.GasRack, body, new Vector3(x, 0f, back), Quaternion.Euler(0f, 180f, 0f), Vector3.one));
            // screens between one bay and the next
            if (bay == 0) return;
            foreach (float z in new[] { -0.3f, 0.3f })
                all.Add(ModularKit.Place(pieces.WeldingScreen, body, new Vector3(x - CellLength / 2f, 0f, z * blockBreadth), Quaternion.Euler(0f, 90f, 0f), Vector3.one));
        }
    }
}
