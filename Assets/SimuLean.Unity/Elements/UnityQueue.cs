using SimuLean;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>How items are visually distributed in the queue.</summary>
    public enum QueueLayoutMode
    {
        /// <summary>One column of items stacked upwards from the queue's top surface.</summary>
        Stack = 0,

        /// <summary>
        /// Items fill a grid centred on the queue's footprint (its mesh, in its own axes), front row first; when the
        /// footprint is full the next items form a layer on top.
        /// </summary>
        Grid = 1,

        /// <summary>
        /// A single file (a waiting line): the head at the item position, the others behind it along the queue's −X,
        /// all facing the head (the flow, +X: the model frame). With a <c>lineLength</c> the line folds back
        /// beside itself when it reaches that length (a serpentine, as at an airport desk) instead of growing further.
        /// </summary>
        // 2 was the seats layout: chairs are occupant places now, taken by the service rule whatever the layout
        Line = 3
    }

    /// <summary>
    /// Unity Component for ItemsQueue Element.
    /// Supports input validation through configurable InputStrategy.
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Buffers, "Queue", Description = "FIFO buffer with capacity", Prefab = "Queue.prefab", Order = 0)]
    public class UnityQueue : SElement, IVElement, IViewState, IItemRestPlace
    {

        ItemsQueue theQueue;

        // ── Queue Configuration ────────────────────────────────────────────
        [Tooltip("Most items the queue holds at once (default 100).")]
        public int capacity = 100;   // a buffer that holds one item surprises users

        [Tooltip("How the held items are offered downstream. FIFO: only the first (a refused first item holds the rest back). " +
                 "Any Accepted: each item, oldest first, until a receiver accepts one — the receiver chooses with its input " +
                 "strategy (e.g. a Combiner's pull mode: the sub-block of its own block).")]
        public SimuLean.OfferOrder offerOrder = SimuLean.OfferOrder.FIFO;
        [Tooltip("The order the held items are offered in (empty = oldest first): order keys 'key [desc], key ...', each a label " +
                 "or an expression over the item and the queue, e.g. 'priority desc, due' or 'item.prio * 10 + age desc'. FIFO " +
                 "offers only the best item; Any Accepted offers them best first. Ties: the oldest.")]
        public string offerSort = "";
        [Tooltip("Instead of Offer by: a release rule's type name (a class implementing IReleaseRule in Assets/SimuLean.UserLogic) " +
                 "that scores each held item; offered best first, ties by arrival.")]
        public string offerRule = "";
        [Tooltip("The release rule's parameters (its [RuleParameter] fields) and their values.")]
        public System.Collections.Generic.List<RuleParameterValue> ruleParameters = new System.Collections.Generic.List<RuleParameterValue>();
        [Tooltip("Any Accepted: items offered per attempt (0 = every held item). Group By Setup: the items looked through for " +
                 "one the receiver is set up for, too.")]
        [Min(0)] public int offerScan = 0;

        [Tooltip("Offer first the items the receiving station is already set up for (a station with a setup on label change): " +
                 "items of one type follow each other and the station avoids changeovers.")]
        public bool groupBySetup = false;
        [Tooltip("Group By Setup: the most items in a row that may leave ahead of the oldest one, then it goes first (so no item " +
                 "waits for ever). 0 = no limit.")]
        [Min(0)] public int groupLimit = 0;

        [Tooltip("Reneging: the longest an item waits in the queue (a time, or an expression over the item and the queue " +
                 "evaluated when it enters); empty or 0 = no limit.")]
        [SimuLean.Unity.SimuLeanExpression("maxWait")]
        public string maxWait = "";
        [Tooltip("When an item's max wait is over (always counted as a timeout and signalled: WaitTimedOut). Keep Waiting: only " +
                 "record it. Reroute / Give Up: the item leaves by the Timeout Target (a Sink = a lost customer); while the target " +
                 "is full it keeps its place in the line. Needs plain Next Elements (not a list or a transport team).")]
        public SimuLean.TimeoutAction onTimeout = SimuLean.TimeoutAction.KeepWaiting;
        [Tooltip("Where items that waited too long go (Reroute / Give Up), e.g. a Sink for the lost ones. Not one of the Next " +
                 "Elements: the normal routing never sends items there.")]
        public SElement timeoutTarget;

        [Tooltip("Items leave only when released: a reaction's Release action (orders every period, a kanban: one per item " +
                 "leaving the station) or the Release button in Play. A release not used yet is kept for the next items.")]
        public bool gated = false;
        [Tooltip("Optional: the item label that names the item's own place among this element's Work Nodes (e.g. bay): an " +
                 "item whose label holds a work node's id is set down, worked on and collected at that node by its carriers " +
                 "and operators. Empty = none (the element's location). Needs Work Nodes.")]
        public string slotLabel = "";

        [Header("Riding on a crane")]
        [Tooltip("The team member this buffer rides on (a crane's platform): carriers drop and take its items at the Ride Node " +
                 "nearest to that member, and drive on when it moved meanwhile. Empty = it stays at its location.")]
        public string ridesOn = "";
        [Tooltip("The places it can be at while it rides (e.g. one Transport Node per bay along the crane's rail).")]
        public System.Collections.Generic.List<UnityTransportNode> rideNodes = new System.Collections.Generic.List<UnityTransportNode>();
        [Tooltip("Riding: the items are drawn on these sockets of the member's model, in order — item 1 on the first, those beyond " +
                 "the last stacked on it — and follow the member as it moves (a quay crane's platform: BackreachSlot_1..3 for one " +
                 "buffer, _4..6 for the other). Empty = the layout below, at this queue. View only.")]
        public System.Collections.Generic.List<string> rideSockets = new System.Collections.Generic.List<string>();
        [Tooltip("Riding on sockets: how the carriers' hand-overs here are drawn. Set Down: a carrier's load rises from its deck " +
                 "to its socket over the unload time (a quay crane's portal trolley lifting the box off the AGV), so the carrier " +
                 "is seen to wait under the crane until the load is up. Pick Up: it comes down from its socket to the deck over the " +
                 "load time. Off: it appears on the socket at the hand-over. View only: the times are the model's.")]
        public RideHandOver rideHandOver = RideHandOver.Off;
        [Tooltip("Riding on sockets, hand-overs drawn: the part of the member's model that lifts the loads (a quay crane's " +
                 "PortalTrolley: its head block and spreader go down on ropes). It travels over the carrier's deck, the load " +
                 "hangs from it on its way to the socket, and it is hoisted clear; the reverse for a pick-up. Its children " +
                 "ending in Head, Ropes and HookSocket go down, stretch and carry the load. Empty = the load moves alone. View only.")]
        public string rideLifter = "";
        private readonly RideSocketLayout rideLayout = new RideSocketLayout();
        /// <summary>Where it draws its items when riding on sockets (<see cref="rideSockets"/>).</summary>
        public RideSocketLayout RideLayout => rideLayout;

        /// <summary>Released on command: lets <paramref name="quantity"/> more items go (Play mode).</summary>
        public void ReleaseItems(int quantity)
        {
            if (theQueue != null && theQueue.Gated && quantity > 0) theQueue.ReleaseItems(quantity);
        }

        /// <summary>Releases not used yet (released on command).</summary>
        public int PendingRelease => theQueue?.PendingRelease ?? 0;




        // ── Visual Configuration ────────────────────────────────────────────
        [Tooltip("Grid: a grid centred on the queue's footprint, layers on top when full. Stack: one column upwards.")]
        public QueueLayoutMode layoutMode = QueueLayoutMode.Grid;

        [Tooltip("Distance between item centres. 0 = automatic, from the size of the items (a small gap between them).")]
        public float separation = 0f;

        [Tooltip("Grid area (width X, depth Z, in the queue's axes). 0 = the queue's footprint (its mesh).")]
        public Vector2 gridArea = Vector2.zero;

        [Tooltip("Where the items go: the centre of the grid / the base of the stack / the head of the line. Empty = the top of the queue's footprint.")]
        public Transform itemPosition;

        [Tooltip("Line layout: length of one run of the line (m) before it folds back beside itself. 0 = one straight line.")]
        [Min(0f)] public float lineLength = 0f;

        [Tooltip("Show the queue's own model (its pad). Off for a waiting line or a waiting list drawn by other means; the " +
                 "footprint still sizes the grid, and the items stand on its base (the floor), not on the hidden pad.")]
        public bool showFootprint = true;

        /// <summary>True when the queue's own pad is hidden by <see cref="showFootprint"/> (no station model owns it; one
        /// that stands at its own size leaves the pad to its switch): its
        /// footprint sizes the layout, but the items stand on the pad's base, not on its top.</summary>
        public bool PadHidden => !showFootprint && (GetComponent<StationModel>() is StationModel sm && sm != null ? sm.AtItsSize : true);

        private void OnValidate()
        {
            ApplyFootprintVisibility();
#if UNITY_EDITOR
            // a waiting line's floor marking follows its length when it is edited (visual only, after the change is applied)
            UnityEditor.EditorApplication.delayCall += () => { if (this != null && !Application.isPlaying) FitLineMarking(); };
#endif
        }
        private void Awake() => ApplyFootprintVisibility();

        /// <summary>Default length of a waiting line's floor marking when the line has no <see cref="lineLength"/> (m).</summary>
        public const float DefaultMarkedLine = 4f;

        /// <summary>Fits the queue's floor marking (a child <see cref="UnityLaneMarking"/>, the Waiting Line preset)
        /// to its line: from a little ahead of the head (the item position) back along −X over <see cref="lineLength"/>
        /// (else <see cref="DefaultMarkedLine"/>), the exit chevron at the head. Visual only.</summary>
        public void FitLineMarking()
        {
            const float ahead = 0.4f;
            var marking = GetComponentInChildren<UnityLaneMarking>(true);
            if (marking == null) return;
            float length = (lineLength > 0f ? lineLength : DefaultMarkedLine) + 2f * ahead;
            marking.FitTo(length, 0f);
            Vector3 head = itemPosition != null && itemPosition != transform ? transform.InverseTransformPoint(itemPosition.position) : Vector3.zero;
            marking.transform.localPosition = new Vector3(head.x + ahead, marking.transform.localPosition.y, head.z);
        }

        /// <summary>Shows or hides the pad per <see cref="showFootprint"/>: the renderers of this GameObject only, never the
        /// items or the children (chairs, decor).</summary>
        public void ApplyFootprintVisibility()
        {
            var sm = GetComponent<StationModel>();
            bool show = sm != null ? StationModel.OwnModelShown(sm.look, gameObject) : showFootprint;   // one owner
            foreach (var r in GetComponents<Renderer>())
                if (r.enabled != show) r.enabled = show;
        }

        public int Capacity { get => capacity; set => capacity = value; }
        public int Content { get => theQueue.GetQueueLength(); }

        protected override void OnBound(Element built)
        {
            theQueue = (ItemsQueue)built;
            StopKeeping();
            theQueue.ItemExited += KeepUntilPutAway;
            rideLayout.Reset();
            ServiceRule.Reset(this);
            // riding on sockets: a crane setting a load down here is told where on its platform the load will rest; with an item
            // position of its own (a rack's place), where its layout will draw the load
            if ((rideSockets.Count > 0 && theQueue.Ride != null) || HasOwnItemPosition) ItemRestPlaces.Register(this);
            else ItemRestPlaces.Unregister(this);
        }

        private void OnDisable() => ItemRestPlaces.Unregister(this);

        /// <summary>Where a load set down at <paramref name="node"/> will rest: on its socket of the member's model, when
        /// this buffer rides on sockets and the load is meant for it (<see cref="RideSocketLayout.RestOf"/>).</summary>
        public bool RestOf(Item item, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (theQueue == null) return false;
            if (rideSockets.Count > 0) return rideLayout.RestOf(theQueue, item, node, carrier, out pivot);
            // a queue with its own item position (a rack's arms): where its layout draws the load set down at its point, so a
            // carrier lowers it onto that place (a lifting AGV's deck goes on down, the load staying on the arms)
            // only its own load: one it holds (lifted off it), or one the carrier's task brings into it (a rack's In and Out
            // places share the rack's point)
            if (!HasOwnItemPosition || node == null || node != theQueue.ArrivalNodeFor(item)) return false;
            bool held = false;
            foreach (var it in theQueue.GetItems()) if (ReferenceEquals(it, item)) { held = true; break; }
            if (!held && !ItemRestPlaces.DeliversInto(carrier, theQueue)) return false;
            return ItemLayout.PivotOf(this, Standing(), item, layoutMode, separation, gridArea, itemPosition, out pivot, lineLength);
        }

        // an item position other than the queue itself: the scene put its items somewhere (a rack's Place socket)
        private bool HasOwnItemPosition => itemPosition != null && itemPosition != transform;

        // riding on sockets: the items follow the member's view as it moves (only then written again)
        private void LateUpdate()
        {
            if (!Application.isPlaying || rideSockets.Count == 0) return;
            StepRide();
            if (rideHandOver != RideHandOver.Off && theQueue != null && UnitySimClock.Instance?.clock != null)
                rideLayout.StepHandOver(theQueue, rideHandOver, UnitySimClock.Instance.clock.GetSimulationTime(), rideLifter);
        }

        /// <summary>Draws the items on the member's sockets (<see cref="rideSockets"/>) as the member's view stands now; false
        /// when they are not drawn there (no ride, no view, no socket found).</summary>
        public bool StepRide() => theQueue != null && rideLayout.Place(this, theQueue, rideSockets, search: false);

        void IVElement.ReportState(string msg)    => RepositionAllItems();
        object IVElement.GenerateItem(int type)     => null;
        void IVElement.LoadItem(Item vItem)         => RepositionAllItems();
        void IVElement.UnloadItem(Item vItem)       => RepositionAllItems();

        // ── loads handed to a storage that still stand here ─────────────────

        // A storage whose put-aways a team carries out takes the next load while that load still stands in this buffer (at
        // once, when it has room at its inbound point): it is drawn here, ahead of the held ones, until a member loads it.
        private readonly List<Item> awaitingPutAway = new List<Item>();
        private readonly HashSet<SimuLean.Storage.StorageSystem> storages = new HashSet<SimuLean.Storage.StorageSystem>();

        private void KeepUntilPutAway(Element queue, Item item)
        {
            if (!(theQueue?.GetOutput() is GeneralLink link)) return;
            foreach (Element output in link.Outputs)
            {
                if (!(output is SimuLean.Storage.StorageSystem storage) || !storage.AwaitsPutAway(item)) continue;
                if (storages.Add(storage)) storage.PutAwayLoaded += PutAwayLoaded;
                awaitingPutAway.Add(item);
                RepositionAllItems();
                return;
            }
        }

        private void PutAwayLoaded(Item item)
        {
            if (awaitingPutAway.Remove(item)) RepositionAllItems();
        }

        private void StopKeeping()
        {
            foreach (var storage in storages) storage.PutAwayLoaded -= PutAwayLoaded;
            storages.Clear();
            awaitingPutAway.Clear();
        }

        // the items drawn here, in order: those waiting to be put away, then the held ones
        private IEnumerable<Item> Standing()
        {
            if (awaitingPutAway.Count == 0) return theQueue.GetItems();
            var all = new List<Item>(awaitingPutAway);
            all.AddRange(theQueue.GetItems());
            return all;
        }

        // ── Layout (shared with the other holding elements: ItemLayout) ─────

        private void RepositionAllItems()
        {
            if (rideSockets.Count > 0 && rideLayout.Place(this, theQueue, rideSockets, search: true)) return;
            ItemLayout.Arrange(this, Standing(), layoutMode, separation, gridArea, itemPosition, lineLength);
        }

        /// <summary>The queue's seats: the sitting occupant places of its models, in the order the service rule takes them.</summary>
        public List<Transform> Seats()
        {
            var seats = new List<Transform>();
            foreach (var u in ServiceRule.Of(this).Units) if (u.Pose == PlacePose.Sit && u.Point.gameObject.activeInHierarchy) seats.Add(u.Point);
            return seats;
        }

        /// <summary>The cells of one grid layer (columns × rows) for an item of the given size (zero = unknown).</summary>
        public Vector2Int GridCells(Vector3 itemSize) => ItemLayout.GridCells(this, separation, gridArea, itemSize);

        /// <summary>How the queue draws its items now: the layout, a grid's cells per layer and the layers used (for the
        /// first item's size), the line's length, the seats; the item position as a place. Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            view.Set("layout", layoutMode.ToString());
            if (UnityElementLabel.HidesItemsOf(this)) view.Set("hiddenByLabel", true);
            view.Place(itemPosition != null && itemPosition != transform ? itemPosition : null);
            ItemLayout.DescribeArea(view, transform, layoutMode, gridArea, itemPosition, lineLength);   // its grid / line area
            ServiceRule.Describe(view, this);   // its places, when its models have them
            if (ServiceRule.Applies(this)) view.Set("places", ServiceRule.Of(this).Units.Count);
            if (rideSockets.Count > 0 && rideLayout.MemberView != null && rideLayout.Sockets.Count > 0)
            {
                // drawn on the member's sockets: those are its places
                view.Set("rideSockets", rideLayout.Sockets.Count);
                if (rideHandOver != RideHandOver.Off) view.Set("rideHandOver", rideHandOver.ToString());
                if (rideLayout.Lifter != null) view.Set("rideLifter", rideLayout.Lifter.Part.name);
                foreach (var socket in rideLayout.Sockets) view.Place(socket);
                return;
            }
            if (theQueue == null) return;
            int n = theQueue.GetQueueLength();
            switch (layoutMode)
            {
                case QueueLayoutMode.Line:
                    if (lineLength > 0f) view.Set("lineLength", lineLength);
                    break;
                default:
                    Vector3 size = Vector3.zero;
                    foreach (Item it in theQueue.GetItems())
                        if (it.vItem is GameObject g && g != null) { size = ItemVisuals.SizeOf(g); break; }
                    if (size == Vector3.zero) break;
                    Vector2Int cells = GridCells(size);
                    int perLayer = layoutMode == QueueLayoutMode.Stack ? 1 : Mathf.Max(1, cells.x * cells.y);
                    view.Set("cellsPerLayer", perLayer);
                    view.Set("layers", (n + perLayer - 1) / perLayer);
                    break;
            }
        }

        public override void ClearViews()
        {
            ItemRestPlaces.Unregister(this);   // the run is over (bound again by the next run)
            theQueue.ItemExited -= KeepUntilPutAway;
            StopKeeping();   // the storage clears the views of the loads it has taken in
            var items = new List<Item>(theQueue.GetItems());
            int i = 0;

            foreach (Item it in items)
            {
                UnityCompat.DestroyObject((GameObject)it.vItem);
                i++;
            }

        }
    }
}
