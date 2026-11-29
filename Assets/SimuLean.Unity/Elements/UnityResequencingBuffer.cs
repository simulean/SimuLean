using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity component of a <see cref="ResequencingBuffer"/>: parallel lanes that restore a planned sequence — the
    /// selectivity bank between paint and final assembly. Each lane is drawn along the element's local −X from its exit
    /// (the element's position), lanes side by side along −Z; items stand end to end at <see cref="pitch"/>.
    /// </summary>
    [SimuLeanElement(SimuLeanModules.Assembly, "Resequencing Bank", Model = "BufferBox/BufferBox.fbx", Icon = "Assets/SimuLean.Unity/Art/Models/BufferBox/BufferBox.fbx",
        Description = "Parallel lanes that restore the planned sequence and keep colour blocks together (a selectivity bank)", Order = 21, Pack = SimuLeanPacks.Manufacturing)]
    public class UnityResequencingBuffer : SElement, IVElement, IViewState
    {
        private ResequencingBuffer theBank;

        [Tooltip("Parallel lanes.")]
        [Min(1)] public int lanes = 4;
        [Tooltip("Items each lane holds.")]
        [Min(1)] public int laneCapacity = 8;
        [Tooltip("How an entering item picks its lane: Sequence Fit keeps the order per lane; Same Group Tail joins the lane " +
                 "ending in its group (colour blocks); Shortest is a plain bank.")]
        public ResequencingLaneRule laneRule = ResequencingLaneRule.SequenceFit;
        [Tooltip("Which front leaves next: Sequence restores the planned order; Group Runs forms blocks of one group (colour " +
                 "sorting before a paint booth) — the run of the last group goes on up to Max Run, then the longest next run; " +
                 "a front that has waited Max Wait (busy output included) goes first.")]
        public ResequencingReleaseRule releaseRule = ResequencingReleaseRule.Sequence;
        [Tooltip("With Group Runs: the most items of one group released one after another while another group waits (a block " +
                 "size). 0 = no limit.")]
        [Min(0)] public int maxRun = 0;
        [Tooltip("The numeric item label of the planned sequence (1, 2, 3…).")]
        public string sequenceLabel = "seq";
        [Tooltip("The item label of the groups kept together (a colour). Empty = none.")]
        public string groupLabel = "";
        [Tooltip("The first expected sequence number.")]
        public float firstSequence = 1;
        [Tooltip("How long the oldest lane front may wait for the expected number before it gives up on it. 0 = until the bank is full.")]
        [Min(0f)] public float maxWait = 0f;
        [Tooltip("The time an item takes to roll from the bank's entry to a lane's front (a lane's length over its conveyor's " +
                 "speed): a front leaves only that long after it came in, so a body that finds its lane empty still rolls down " +
                 "it before it can go. 0 = at once.")]
        [Min(0f)] public float laneTravelTime = 0f;
        [Tooltip("With Group Runs: the bodies the bank holds before it starts a new run, so it has a stock to sort from (a " +
                 "real selectivity bank). The run of the last group goes on below it; a full bank or a front that has waited " +
                 "Max Wait releases at once. 0 = never waits (a new run starts whenever the output takes an item).")]
        [Min(0)] public int minStock = 0;
        [Tooltip("An item that needs an empty lane takes the one empty the longest instead of the first, so the lanes share " +
                 "the work. Off = the first empty lane.")]
        public bool spreadEmptyLanes = false;

        [Header("View")]
        [Tooltip("Distance between two items on a lane (m).")]
        [Min(0.1f)] public float pitch = 5f;
        [Tooltip("Distance between two lanes (m).")]
        [Min(0.1f)] public float laneSpacing = 3f;
        [Tooltip("Height of the items above the element (m), or above their slot.")]
        public float itemHeight = 0.3f;
        [Tooltip("Optional: an object whose descendants named Slot… are the places of the lanes' positions, in hierarchy order " +
                 "(lane 0's positions first) — e.g. a high-bay body store's compartments. An item keeps the place its lane gave " +
                 "it when it came for its whole stay (the first free one). Empty = straight lanes side by side, where items " +
                 "move up as the front leaves. A position beyond the slots found stays on the straight lanes. Carried in and " +
                 "out by a team that travels between points (Straight or Grid: a stacker crane), each slot is a point of the " +
                 "model and the crane takes and brings each item at its own slot.")]
        public Transform slotsRoot;

        [Header("Derived view (drawing only)")]
        [Tooltip("How the items are drawn. Positions: each at its lane position (its slot in a store); a lane moving up jumps a " +
                 "pitch. Conveyor: the lanes are conveyors — items roll on to their positions at the lane speed, a pitch apart, " +
                 "and come in square to the lanes (across to their lane behind its tail, then into it). View only: results unchanged.")]
        public ResequencingLaneDrawing laneView = ResequencingLaneDrawing.Positions;
        [Tooltip("Conveyor view: the speed of the lanes and of the transfer into them (metres per model time unit). View only.")]
        [Min(0.01f)] public float laneSpeed = 0.5f;

        [System.NonSerialized] private ResequencingLaneView derivedView;

        /// <summary>The derived view drawing the items (<see cref="laneView"/>), or null for the bank's own positions.</summary>
        public ResequencingLaneView View
        {
            get
            {
                if (laneView != ResequencingLaneDrawing.Conveyor) { derivedView = null; return null; }
                if (derivedView == null)
                {
                    derivedView = new ResequencingLaneView(this);
                    if (theBank != null) derivedView.Bound(theBank);
                }
                return derivedView;
            }
        }

        /// <summary>Draws the items at model time <paramref name="now"/> with the derived view (its frame step; tests). Nothing
        /// for the bank's own positions.</summary>
        public void StepView(double now) => View?.Step(now);

        // the derived view's frame step, at the clock's smooth time (frozen while paused, never past the model)
        private void LateUpdate()
        {
            if (laneView != ResequencingLaneDrawing.Conveyor || theBank == null) return;
            var sim = UnitySimClock.Instance;
            if (sim != null) View?.Step(sim.ViewTime);
        }

        /// <summary>The prefix of a slot's automatic point (<see cref="SlotNodeId"/>).</summary>
        public const string SlotNodePrefix = "slot:";

        /// <summary>True when the slots are points of the model: there are slots, a team that travels between points
        /// (Straight or Grid) carries this bank's items out or the items of an element into it — its stacker crane goes to
        /// each item's slot (the extractor adds the points, <see cref="SlotNodeId"/>) — and no other spatial team does (a
        /// vehicle on the network could not reach a free point: it keeps the bank's location).</summary>
        public bool SlotsAreNodes
        {
            get
            {
                if (slotsRoot == null || Slots().Count == 0) return false;
                int points = Carriers(this, 0);
                foreach (var e in UnityCompat.FindAll<SElement>())
                    if (e != null && e != this && e.nextElements != null && e.nextElements.Contains(this)) points = Carriers(e, points);
                return points > 0;
            }
        }

        // counts a team travelling between points that carries e's items; any other spatial team rules the points out (−∞)
        private static int Carriers(SElement e, int points)
        {
            var team = e.transportBy != null && e.transportBy.IsUsed ? e.transportBy.EffectiveTeam : null;
            if (team == null || points < 0 || team.travel == TeamTravel.Abstract) return points;
            return ExtractionRules.UsesAutoPoints(team.travel) ? points + 1 : int.MinValue;
        }

        /// <summary>The automatic point of slot <paramref name="index"/> (<see cref="SlotsAreNodes"/>).</summary>
        public string SlotNodeId(int index) => SlotNodePrefix + name + "_" + UnityCompat.ObjectId(this) + ":" + index;

        /// <summary>The slots under <see cref="slotsRoot"/> (descendants named <c>Slot…</c>, in hierarchy order).</summary>
        public List<Transform> Slots()
        {
            var list = new List<Transform>();
            if (slotsRoot == null) return list;
            foreach (var t in slotsRoot.GetComponentsInChildren<Transform>(true))
                if (t != slotsRoot && t.name.StartsWith("Slot", System.StringComparison.Ordinal)) list.Add(t);
            return list;
        }

        /// <summary>Where position <paramref name="k"/> of lane <paramref name="lane"/> shows its item: its slot (the item
        /// along the slot's +Z, <see cref="itemHeight"/> above it), else on the straight lanes.</summary>
        public Vector3 PlaceOf(int lane, int k, List<Transform> slots, out Quaternion rotation)
        {
            int index = lane * laneCapacity + k;
            if (slots != null && index < slots.Count && slots[index] != null)
            {
                var s = slots[index];
                rotation = s.rotation;
                return s.position + s.up * itemHeight;
            }
            rotation = transform.rotation * ItemVisuals.AlongFlow;
            return transform.TransformPoint(new Vector3(-k * pitch, itemHeight, -lane * laneSpacing));
        }

        /// <summary>Where the view draws its items: every lane position (its slot in the store, else the straight lanes),
        /// each reaching half a pitch. Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            view.Set("lanes", lanes).Set("laneCapacity", laneCapacity);
            var slots = Slots();
            if (slots.Count > 0) view.Set("slots", slots.Count);
            float reach = Mathf.Max(pitch * 0.5f, 1f);
            for (int lane = 0; lane < lanes; lane++)
                for (int k = 0; k < laneCapacity; k++)
                    view.Place(PlaceOf(lane, k, slots, out _), reach);
            View?.Describe(view);
        }

        private List<Transform> slotCache;   // the run's slots, found once

        protected override void OnBound(Element built)
        {
            theBank = (ResequencingBuffer)built;
            slotCache = null;
            View?.Bound(theBank);
        }

        // In a store (slots) each item is drawn at the place in its lane the bank gave it when it came, kept for its stay
        // (ResequencingBuffer.PlaceOf: a body stays in its compartment while the lane's front leaves); straight lanes
        // advance instead, as a conveyor does.
        private void Reposition()
        {
            if (theBank == null) return;
            if (View != null)
            {
                // the derived view draws in the frame's step in Play, at once outside it
                if (!Application.isPlaying) View.Step(theBank.GetSimClock().GetSimulationTime());
                return;
            }
            var slots = slotCache ??= Slots();
            bool store = slots.Count > 0;
            for (int lane = 0; lane < theBank.Lanes; lane++)
            {
                var items = theBank.ItemsOnLane(lane);
                for (int k = 0; k < items.Count; k++)
                {
                    if (!(items[k].vItem is GameObject go) || go == null || VisualStage.Drives(items[k], this)) continue;   // a visual reaction draws it (the visual stage): its slot waits
                    if (theBank.IsLeaving(items[k])) continue;   // released, at its place already: its carrier takes it from there
                    var at = PlaceOf(lane, store ? theBank.PlaceOf(items[k]) : k, slots, out Quaternion r);
                    go.transform.SetPositionAndRotation(at, r);
                }
            }
        }

        void IVElement.ReportState(string msg) => Reposition();
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item vItem) => Reposition();
        void IVElement.UnloadItem(Item vItem) => Reposition();

        public override void ClearViews()
        {
            derivedView?.Clear();
            if (theBank == null) return;
            for (int lane = 0; lane < theBank.Lanes; lane++)
                foreach (Item it in new List<Item>(theBank.ItemsOnLane(lane)))
                    if (it.vItem is GameObject g && g != null) UnityCompat.DestroyObject(g);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.9f, 0.6f, 0.1f, 0.8f);
            var m = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            float len = Mathf.Max(1, laneCapacity) * pitch;
            for (int i = 0; i < Mathf.Max(1, lanes); i++)
                Gizmos.DrawWireCube(new Vector3(-len / 2f + pitch / 2f, 0.05f, -i * laneSpacing), new Vector3(len, 0.1f, laneSpacing * 0.8f));
            Gizmos.matrix = m;
        }
    }
}
