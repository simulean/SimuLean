using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity wrapper of <see cref="LengthLimitedQueue"/>: one or more parallel accumulation lanes
    /// limited by the total length of the items on them (roller-conveyor buffers, floor lanes).
    /// Follows the standard <see cref="SElement"/> lifecycle (Start registers, the element is built
    /// in <see cref="InitializeSim"/>, wired by <see cref="SElement.ConnectSim"/>, started in
    /// <see cref="StartSim"/>) and is extracted for headless runs by <c>LengthLimitedQueueHandler</c>.
    ///
    /// <para><b>Layout (the library's element frame).</b> Local +X of <see cref="laneOrigin"/> (default: this
    /// transform) is the flow direction and the origin is the lane <b>exit</b>: items are drawn end to end backwards along
    /// −X with their real lengths and the gap (their +Z along the flow, <see cref="ItemVisuals.AlongFlow"/>), lane <i>i</i>
    /// offset by <c>i × laneSpacing</c> towards the front (−Z). Item GameObjects are only positioned, never scaled. The
    /// lanes are drawn as gizmos.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Length-Limited Queue")]
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Buffers, "Length-Limited Lane", InLibrary = false, Description = "Accumulation lane(s) limited by the total item length (conveyors)", Order = 2, Icon = "Assets/SimuLean.Unity/Editor/Icons/RollerConveyor.png")]
    public class UnityLengthLimitedQueue : SElement, IVElement, IStageSlots, IItemEnds
    {
        private LengthLimitedQueue theQueue;

        [Header("Lanes")]
        [Tooltip("Length of each parallel lane (model units, metres by convention). One entry = a single lane.")]
        public List<float> laneLengths = new List<float> { 10f };

        [Tooltip("Free space kept between consecutive items on a lane.")]
        public float gap = 0.2f;

        [Tooltip("Length used when an item has no positive length label.")]
        public float defaultItemLength = 1f;

        [Tooltip("Numeric item label holding the item length (empty = always use the default length).")]
        public string lengthLabel = "length";

        [Tooltip("Optional count limit on top of the length rule (0 = unlimited).")]
        public int maxItems = 0;

        [Tooltip("An empty lane always takes one item, even a longer one (avoids deadlocks with oversize items).")]
        public bool acceptOversizeOnEmptyLane = true;

        [Tooltip("Conveying speed (model length units per time unit). 0 = an accumulation lane with no transit time; > 0 = a " +
                 "conveyor: an item takes the lane's length ÷ speed to reach the end, then leaves from the front.")]
        [Min(0f)] public float speed = 0f;

        [Tooltip("With a speed: an item standing in the accumulation rolls up at the conveying speed when the one ahead " +
                 "leaves, and may leave only once it has reached the end. Off: it is at its new place at once (the next item " +
                 "may leave the moment the one ahead has gone).")]
        public bool moveUpAtSpeed = false;


        [Header("Visualization")]
        [Tooltip("Lane exit and orientation (+X = flow direction). Empty = this transform.")]
        public Transform laneOrigin;
        [Tooltip("Distance between parallel lanes, towards the front (local −Z).")]
        public float laneSpacing = 1.5f;
        [Tooltip("Height of the item pivot above the lane origin.")]
        public float itemHeight = 0.5f;

        /// <summary>The wrapped engine element (null before <see cref="InitializeSim"/>).</summary>
        public LengthLimitedQueue Queue => theQueue;

        /// <summary>A conveyor's rollers (child <see cref="UnityRollerConveyor"/>, one per lane in order; the Conveyor preset),
        /// a kit strip of bed modules (<see cref="UnityModularStrip"/>: its run along the lane, from the lane's entry to its
        /// exit; the skid conveyor) and an accumulation lane's floor marking (<see cref="UnityLaneMarking"/>) fitted to the
        /// lanes' lengths and spacing. Visual only: the inspector calls it after an edit, and so does <c>simulean_set</c>.</summary>
        public void FitLaneViews()
        {
            int lane = 0;
            foreach (Transform child in transform)
            {
                var rollers = child.GetComponent<UnityRollerConveyor>();
                var strip = child.GetComponent<UnityModularStrip>();
                var marking = child.GetComponent<UnityLaneMarking>();
                if (rollers == null && strip == null && marking == null) continue;
                if (lane >= laneLengths.Count) break;
                float length = Mathf.Max(0.1f, laneLengths[lane]);
                if (rollers != null) rollers.FitTo(length, lane * laneSpacing);
                else if (strip != null)
                {
                    // a strip runs along its own +Z from its origin: the lane's entry, turned to the flow (+X)
                    child.localPosition = new Vector3(-length, 0f, -lane * laneSpacing);
                    child.localRotation = Quaternion.Euler(0f, 90f, 0f);
                    if (!Mathf.Approximately(strip.length, length) || !strip.HasGenerated)
                    {
                        strip.length = length;
                        strip.Rebuild();
                    }
                }
                else marking.FitTo(length, lane * laneSpacing);
                lane++;
            }
        }

#if UNITY_EDITOR
        // the views follow an inspector edit, after the change is applied
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null || Application.isPlaying) return;
                FitLaneViews();
            };
        }
#endif

        public int Content => theQueue != null ? theQueue.GetQueueLength() : 0;

        /// <summary>Lane lengths as doubles (invalid entries replaced by 1).</summary>
        public double[] GetLaneLengths()
        {
            if (laneLengths == null || laneLengths.Count == 0) return new[] { 10.0 };
            var a = new double[laneLengths.Count];
            for (int i = 0; i < a.Length; i++) a[i] = laneLengths[i] > 0 ? laneLengths[i] : 1.0;
            return a;
        }

        protected override void OnBound(Element built)
        {
            theQueue = (LengthLimitedQueue)built;
            if (laneOrigin == null) laneOrigin = transform;
        }

        public override void ClearViews()
        {
            if (theQueue != null)
                foreach (Item it in theQueue.Items)
                    if (it.vItem is GameObject go) UnityCompat.DestroyObject(go);
        }

        // ── VElement (visual only) ───────────────────────────────────────────

        void IVElement.ReportState(string msg) => Reposition();
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item vItem) => Reposition();
        void IVElement.UnloadItem(Item vItem) => Reposition();

        // A conveyor (speed > 0): the items move along the lane every frame (read-only, as every view).
        private void Update()
        {
            if (theQueue != null && theQueue.Speed > 0 && theQueue.GetQueueLength() > 0) Reposition();
        }

        private void Reposition()
        {
            if (theQueue == null) return;
            Transform o = laneOrigin != null ? laneOrigin : transform;
            // one pass per lane, front to back: each item's offset from the exit is the lengths and gaps before it
            for (int lane = 0; lane < theQueue.LaneCount; lane++)
            {
                double offset = 0;
                foreach (Item it in theQueue.ItemsOnLane(lane))
                {
                    double length = theQueue.LengthOf(it);
                    if (it.vItem is GameObject go && go != null && !VisualStage.Drives(it, this))   // a visual reaction draws it (the visual stage): its place waits
                        go.transform.SetPositionAndRotation(PoseOf(o, lane, theQueue.DistanceToExit(it, offset), length), o.rotation * ItemVisuals.AlongFlow);
                    offset += length + theQueue.Gap;
                }
            }
        }

        // an item's pivot on its lane, its leading edge that far from the exit
        private Vector3 PoseOf(Transform o, int lane, double distanceToExit, double length)
            => o.TransformPoint(new Vector3(-(float)(distanceToExit + length / 2.0), itemHeight, -lane * laneSpacing));

        /// <summary>Where the lane draws <paramref name="item"/> now (its place in the accumulation, or on its way to it on a
        /// conveyor), read only — nothing placed: the visual stage's <c>MySlot</c>, read every frame by a ride-in onto a
        /// moving conveyor. False when the lane does not hold it.</summary>
        public bool SlotOf(Item item, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            int lane = theQueue != null ? theQueue.LaneOf(item) : -1;
            if (lane < 0) return false;
            Transform o = laneOrigin != null ? laneOrigin : transform;
            position = PoseOf(o, lane, theQueue.DistanceToExit(item), theQueue.LengthOf(item));
            rotation = o.rotation * ItemVisuals.AlongFlow;
            return true;
        }

        /// <summary>Where the first lane draws an item that comes in (a default-length item, its rear at the lane's entry; a
        /// lane shorter than the item draws it with its front at the exit): what a reaction's <c>Next.Take</c> on the element
        /// before it, and a ride-in onto it, aim at — the conveyor's middle made a body roll off a turntable and then jump
        /// to its entry. With no speed, the tail of the accumulation. The lane's item height is read as the item's bottom (library
        /// items stand on their pivot).</summary>
        public Vector3 TakeWorld()
        {
            if (speed > 0f) return LanePoint(0, Mathf.Max(0f, FirstLane - defaultItemLength) + defaultItemLength / 2f);
            // no transit: an item goes straight to the tail of the accumulation (at the exit when the lane is empty)
            float tail = theQueue != null && theQueue.CountOnLane(0) > 0 ? (float)(theQueue.UsedLength(0) + theQueue.Gap) : 0f;
            return LanePoint(0, Mathf.Min(Mathf.Max(0f, FirstLane - defaultItemLength), tail) + defaultItemLength / 2f);
        }

        /// <summary>Where the first lane draws the item at its front, about to leave (its front at the exit).</summary>
        public Vector3 ReleaseWorld() => LanePoint(0, defaultItemLength / 2f);

        private float FirstLane => laneLengths != null && laneLengths.Count > 0 ? Mathf.Max(0.01f, laneLengths[0]) : 0f;

        // a point on lane `lane`, `fromExit` metres before its exit, at the items' height
        private Vector3 LanePoint(int lane, float fromExit)
        {
            Transform o = laneOrigin != null ? laneOrigin : transform;
            return o.TransformPoint(new Vector3(-fromExit, itemHeight, -lane * laneSpacing));
        }

        // ── authoring gizmos ─────────────────────────────────────────────────

        private void OnDrawGizmos()
        {
            Transform o = laneOrigin != null ? laneOrigin : transform;
            if (laneLengths == null) return;
            Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.8f);
            var m = Gizmos.matrix;
            Gizmos.matrix = o.localToWorldMatrix;
            for (int i = 0; i < laneLengths.Count; i++)
            {
                float len = Mathf.Max(0.01f, laneLengths[i]);
                float z = -i * laneSpacing;
                Gizmos.DrawWireCube(new Vector3(-len / 2f, 0.02f, z), new Vector3(len, 0.04f, Mathf.Max(0.1f, laneSpacing * 0.8f)));
                Gizmos.DrawLine(new Vector3(-0.3f, 0.05f, z + 0.2f), new Vector3(0f, 0.05f, z));   // exit arrow
                Gizmos.DrawLine(new Vector3(-0.3f, 0.05f, z - 0.2f), new Vector3(0f, 0.05f, z));
            }
            Gizmos.matrix = m;
        }
    }
}
