using System.Collections.Generic;
using SimuLean.Naval;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// The scene view of <see cref="ErectionDock"/>: a slipway / building dock that erects ship blocks
    /// in sequence or by precedence, keeps the hull and launches the complete ship. A block being erected hangs over its
    /// place on the hull (its position labels, x along, y up, z across, from this transform, or from the keel
    /// blocks of its <see cref="UnityBerth"/>) and settles when erected; the
    /// launched ship gathers the hull's blocks into one object that travels on to the launch sink. Parameters are
    /// extracted to the engine element (one build path); this component only shows the run.
    /// </summary>
    [SimuLeanElement(SimuLeanModules.Shipbuilding, "Erection Dock",
        Description = "Slipway / building dock: erects ship blocks in sequence or by precedence, keeps the hull, launches the ship",
        Icon = "Assets/SimuLean.Unity/Editor/Icons/Shipbuilding/BuildingDock.png", Order = 0)]
    public class UnityErectionDock : SElement, IVElement, IProcessResourceUser, ISetupUser, IItemRestPlace
    {
        [Tooltip("Setup (a front's staging / jigs) before a block's erection: when, how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;

        public override bool HasInput => true;

        [Tooltip("Erection fronts: blocks erected at the same time.")]
        [Min(1)] public int capacity = 1;
        [Tooltip("Sequence: only the next block of the erection sequence (its sequence label). Precedence: any block whose " +
                 "predecessors (its predecessors label) are all erected.")]
        public ErectionDock.ErectionRule erectionRule = ErectionDock.ErectionRule.Sequence;
        [Tooltip("Erection time of a block (an expression may read its labels, e.g. 2 + 0.05 * weight).")]
        public RandomProcessConfig delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 24 };
        [Tooltip("Blocks of a complete hull: then it leaves as one ship item to the output. 0 = the hull stays.")]
        [Min(0)] public int expectedBlocks = 0;

        [Header("Block labels")]
        [Tooltip("Item label holding a block's number (default block).")]
        public string blockLabel = "block";
        [Tooltip("Item label holding a block's place in the erection sequence, read by the Sequence rule (default erect_seq).")]
        public string sequenceLabel = "erect_seq";
        [Tooltip("Item label listing the blocks that must be erected before this one, read by the Precedence rule (default erect_after).")]
        public string predecessorsLabel = "erect_after";
        [Tooltip("Item name (type) of the ship that leaves once the hull is complete (default Ship).")]
        public string shipName = "Ship";

        [Header("Visual")]
        [Tooltip("Labels of a block's place on the hull from this dock (x along, y up, z across, m) and, fourth and optional, " +
                 "its turn about the vertical (degrees: 180 for a side block on the other side).")]
        public string positionLabels = "hull_x,hull_z,hull_y,hull_turn";
        [Tooltip("How high a block hangs over its place while it is erected (m).")]
        [Min(0)] public float hoistHeight = 3f;

        private ErectionDock dock;
        private readonly List<GameObject> views = new List<GameObject>();

        public ErectionDock Dock => dock;

        protected override void OnBound(Element built)
        {
            dock = (ErectionDock)built;
            ItemRestPlaces.Register(this);
        }

        private void OnDisable() => ItemRestPlaces.Unregister(this);

        /// <summary>A block a carrier brings is lowered onto its place on the hull, not onto the dock's point.</summary>
        bool IItemRestPlace.RestOf(Item block, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (dock == null || node == null || node != dock.ArrivalNodeFor(block) || !ItemRestPlaces.DeliversInto(carrier, dock)) return false;
            if (!(block.vItem is GameObject g) || g == null) return false;
            PlaceOf(block, g, hoistHeight, out pivot, out _);
            return true;
        }

        // where the hull stands: on its berth's blocks, or on this object
        private void HullPose(out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;
            if (!TryGetComponent(out UnityBerth berth)) return;
            berth.HullPose(out Vector3 at, out Quaternion turn);
            position = transform.TransformPoint(at);
            rotation *= turn;
        }

        void IVElement.ReportState(string msg)
        {
            if (dock == null) return;
            if (msg == "Erected")
                foreach (var block in dock.Hull) Place(block, 0f);   // settled on its place
        }

        // the launched ship: one object holding the hull's block views
        object IVElement.GenerateItem(int type)
        {
            if (dock == null) return null;
            var ship = new GameObject($"{shipName} {type}");
            HullPose(out Vector3 at, out Quaternion turn);
            ship.transform.SetPositionAndRotation(at, turn * ItemVisuals.AlongFlow);   // items lie along the flow: so the hull keeps its heading
            foreach (var block in dock.Hull)
                if (block.vItem is GameObject g && g != null) { g.transform.SetParent(ship.transform, true); views.Remove(g); }
            return ship;
        }

        void IVElement.LoadItem(Item block)
        {
            if (block.vItem is GameObject g && g != null) { views.Add(g); g.transform.SetParent(transform, true); }
            Place(block, hoistHeight);
        }

        void IVElement.UnloadItem(Item block) { }

        private void Place(Item block, float lift)
        {
            if (!(block.vItem is GameObject g) || g == null || VisualStage.Drives(block, this)) return;   // a visual reaction draws it
            PlaceOf(block, g, lift, out Vector3 at, out Quaternion turn);
            g.transform.SetPositionAndRotation(at, turn);
        }

        private void PlaceOf(Item block, GameObject g, float lift, out Vector3 position, out Quaternion rotation)
        {
            HullPose(out Vector3 origin, out Quaternion hull);
            var labels = (positionLabels ?? "").Split(',');
            Vector3 local = Vector3.zero;
            if (labels.Length >= 3)
                local = new Vector3((float)(block.GetLabelValue(labels[0].Trim()) ?? 0),
                                    (float)(block.GetLabelValue(labels[1].Trim()) ?? 0),
                                    (float)(block.GetLabelValue(labels[2].Trim()) ?? 0));
            float turn = labels.Length > 3 ? (float)(block.GetLabelValue(labels[3].Trim()) ?? 0) : 0f;
            position = origin + hull * (local + Vector3.up * (lift + ItemVisuals.PivotHeight(g)));
            rotation = hull * Quaternion.Euler(0f, turn, 0f);
        }

        public override void ClearViews()
        {
            foreach (var g in views) if (g != null) UnityCompat.DestroyObject(g);
            views.Clear();
            ItemRestPlaces.Unregister(this);   // the run is over (bound again by the next run)
        }
    }
}
