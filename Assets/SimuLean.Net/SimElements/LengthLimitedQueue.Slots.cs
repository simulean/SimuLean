using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>How a carrier reaches the slots of a slot lane (<see cref="LengthLimitedQueue.SlotLane"/>).</summary>
    public enum SlotLaneAccess
    {
        /// <summary>From the lane's tail, through its empty part (a pallet truck driving in): a load goes right behind the
        /// rearmost one — the lane fills from the head back with no gap — and the head (the load nearest the exit) leaves
        /// first. A slot freed in front of the loads is reached again only once the lane has emptied.</summary>
        Tail,
        /// <summary>Sideways, from a walkway along the lane (a cage pushed in from a cage aisle): every slot is reachable; a
        /// load goes into the free slot nearest the head, and the loads leave in the order they came.</summary>
        Side,
    }

    /// <summary>
    /// Slot lanes: a <see cref="LengthLimitedQueue"/> with no speed whose items stand in fixed slots — floor staging lanes
    /// of pallets or roll cages, set down and collected by carriers. Off by default (<see cref="SlotLane"/>).
    /// <list type="bullet">
    /// <item><b>Slots.</b> Each lane has <see cref="SlotCount"/> slots of <see cref="SlotPitch"/> (the default item length +
    /// the gap), slot 0 at the head (the exit). Every item takes one slot, whatever its length, and stays there until it
    /// leaves: nothing moves up.</item>
    /// <item><b>Entry.</b> The first lane (lowest index) with a reachable free slot, by <see cref="SlotAccess"/>: from the
    /// tail, right behind the rearmost item; sideways, the free slot nearest the head. <see cref="LengthLimitedQueue.MaxItems"/>
    /// still applies.</item>
    /// <item><b>Carriers.</b> With <see cref="SlotNodes"/> (a node per slot) a spatial carrier delivering here drives to the
    /// slot chosen for its load when it sets off (<see cref="ArrivalNodeFor"/>; the slot is kept for it while its room here
    /// is promised) and collects an item at its own slot (<see cref="DepartureNodeFor"/>). From the tail a load is set right
    /// behind the rearmost one when it comes — a carrier that is late gives its kept slot to the one that came first, and a
    /// lane that emptied meanwhile is filled from the head again — so the carriers keep their routes and a load may be drawn
    /// a pitch or more from where its carrier stopped.</item>
    /// <item><b>Exit.</b> Per lane, the next to leave is its head (from the tail) or its oldest item (sideways); the oldest
    /// of those leaves first. An output carried by a team asks one carrier per lane at a time, for that item, and for the
    /// lane's next one once it has been loaded. A list output still advertises every item.</item>
    /// </list>
    /// Statistics stay with the links (the element only places items). See docs/architecture.md §3.13.
    /// </summary>
    public partial class LengthLimitedQueue
    {
        private Item[][] slotItem;       // per lane, per slot: the item standing there (null = free)
        private Item[][] slotHeld;       // per lane, per slot: the item on its way there (its carrier set off)
        private readonly Dictionary<Item, (int lane, int slot)> slotOf = new Dictionary<Item, (int, int)>();
        private readonly Dictionary<Item, (int lane, int slot)> slotHeldFor = new Dictionary<Item, (int, int)>();
        private readonly List<Item> staleHolds = new List<Item>();
        private bool frontOfferPending;

        /// <summary>Items stand in fixed slots (see the class remarks); only with no <see cref="Speed"/> (default false).</summary>
        public bool SlotLane { get; set; }

        /// <summary>How a carrier reaches the slots (default <see cref="SlotLaneAccess.Tail"/>).</summary>
        public SlotLaneAccess SlotAccess { get; set; } = SlotLaneAccess.Tail;

        /// <summary>The location (network node) of each slot, lane by lane, head first (null / empty = none: the element's
        /// own location). Set, a spatial carrier drops and collects each item at its slot.</summary>
        public IReadOnlyList<string> SlotNodes { get; set; }

        /// <summary>True when the slot rules apply: <see cref="SlotLane"/> and no speed.</summary>
        public bool Slotted => SlotLane && speed <= 0;

        /// <summary>The distance between two slots: <see cref="DefaultItemLength"/> + <see cref="Gap"/>.</summary>
        public double SlotPitch => DefaultItemLength + Gap;

        /// <summary>The slots of <paramref name="lane"/>: as many items of <see cref="DefaultItemLength"/> with the gap
        /// between them as fit its length (at least one).</summary>
        public int SlotCount(int lane)
        {
            double pitch = SlotPitch;
            if (!(pitch > 0)) return 1;
            // the margin absorbs lengths typed as single-precision numbers (3.8 + 0.1 over 1.3 is 2.9999998 from floats)
            return Math.Max(1, (int)Math.Floor((laneLength[lane] + Gap) / pitch + 1e-5));
        }

        /// <summary>The slots of every lane.</summary>
        public int TotalSlotCount { get { int n = 0; for (int l = 0; l < laneLength.Length; l++) n += SlotCount(l); return n; } }

        /// <summary>The slot <paramref name="item"/> stands in (−1: not held, or not a slot lane).</summary>
        public int SlotOf(Item item) => item != null && slotOf.TryGetValue(item, out var p) ? p.slot : -1;

        /// <summary>The node of a slot (null when none is given).</summary>
        public string SlotNode(int lane, int slot)
        {
            var nodes = SlotNodes;
            if (nodes == null || lane < 0 || lane >= laneLength.Length || slot < 0 || slot >= SlotCount(lane)) return null;
            int i = slot;
            for (int l = 0; l < lane; l++) i += SlotCount(l);
            return i < nodes.Count && !string.IsNullOrWhiteSpace(nodes[i]) ? nodes[i].Trim() : null;
        }

        /// <summary>The item standing in a slot (null: free, or not a slot lane).</summary>
        public Item ItemInSlot(int lane, int slot)
        {
            if (!Slotted || slotItem == null) return null;
            return lane >= 0 && lane < slotItem.Length && slot >= 0 && slot < slotItem[lane].Length ? slotItem[lane][slot] : null;
        }

        /// <summary>With slot nodes, the node of the slot chosen for <paramref name="item"/> on its way here — chosen when its
        /// carrier sets off and kept for it while its room here is promised (the same answer when asked again); else, or with
        /// no slot free, the element's location.</summary>
        public override string ArrivalNodeFor(Item item)
        {
            if (!Slotted || item == null) return base.ArrivalNodeFor(item);
            EnsureSlots();
            if (!slotHeldFor.TryGetValue(item, out var kept))
            {
                // only a load whose room is promised here (on its way) keeps a slot: an observer asking changes nothing
                if (!IsRoomPromised(item) || !FindSlot(item, out int lane, out int slot)) return base.ArrivalNodeFor(item);
                kept = (lane, slot);
                slotHeld[lane][slot] = item;
                slotHeldFor[item] = kept;
            }
            return SlotNode(kept.lane, kept.slot) ?? base.ArrivalNodeFor(item);
        }

        /// <summary>The node of the slot already kept for <paramref name="item"/>, else the element's location.</summary>
        public override string ExpectedArrivalNodeFor(Item item)
            => Slotted && item != null && slotHeldFor.TryGetValue(item, out var kept)
               ? SlotNode(kept.lane, kept.slot) ?? base.ExpectedArrivalNodeFor(item) : base.ExpectedArrivalNodeFor(item);

        /// <summary>With slot nodes, the node of the slot <paramref name="item"/> stands in (its carrier collects it there).</summary>
        public override string DepartureNodeFor(Item item)
        {
            if (Slotted && item != null && slotOf.TryGetValue(item, out var p))
                return SlotNode(p.lane, p.slot) ?? base.DepartureNodeFor(item);
            return base.DepartureNodeFor(item);
        }

        internal override IReadOnlyList<string> KnownPlaces(bool collected) => Slotted ? null : base.KnownPlaces(collected);

        // ── internals (called by the hooks of LengthLimitedQueue.cs) ──────────

        private void EnsureSlots()
        {
            if (slotItem != null) return;
            slotItem = new Item[laneLength.Length][];
            slotHeld = new Item[laneLength.Length][];
            for (int l = 0; l < laneLength.Length; l++)
            {
                slotItem[l] = new Item[SlotCount(l)];
                slotHeld[l] = new Item[slotItem[l].Length];
            }
        }

        // a new run: the slots are sized again (the pitch may have changed)
        private void ResetSlots()
        {
            slotItem = null; slotHeld = null;
            slotOf.Clear(); slotHeldFor.Clear();
            frontOfferPending = false;
        }

        private bool TrySlotOffset(Item item, out double offset)
        {
            offset = 0;
            if (item == null || !slotOf.TryGetValue(item, out var p)) return false;
            offset = p.slot * SlotPitch;
            return true;
        }

        // a slot kept for a load whose room here is no longer promised (its move was dropped) is free again
        private void DropStaleHolds()
        {
            if (slotHeldFor.Count == 0) return;
            staleHolds.Clear();
            foreach (var kv in slotHeldFor) if (!IsRoomPromised(kv.Key)) staleHolds.Add(kv.Key);
            foreach (var it in staleHolds)
            {
                var p = slotHeldFor[it];
                slotHeldFor.Remove(it);
                if (slotHeld[p.lane][p.slot] == it) slotHeld[p.lane][p.slot] = null;
            }
        }

        // The slot of `item`: the one kept for it, else the first lane's reachable free slot not kept for another (false:
        // none).
        private bool FindSlot(Item item, out int lane, out int slot)
        {
            EnsureSlots();
            if (item != null && slotHeldFor.TryGetValue(item, out var kept)) { lane = kept.lane; slot = kept.slot; return true; }
            DropStaleHolds();
            for (lane = 0; lane < slotItem.Length; lane++)
            {
                slot = FreeSlotIn(lane);
                if (slot >= 0) return true;
            }
            lane = slot = -1;
            return false;
        }

        // The rearmost occupied slot of a lane (−1: empty).
        private int RearOf(int lane)
        {
            var at = slotItem[lane];
            for (int s = at.Length - 1; s >= 0; s--) if (at[s] != null) return s;
            return -1;
        }

        // A lane's reachable free slot not kept for another load (−1: none): from the tail the first one behind the rearmost
        // item, sideways the first one from the head.
        private int FreeSlotIn(int lane)
        {
            var at = slotItem[lane]; var held = slotHeld[lane];
            int from = SlotAccess == SlotLaneAccess.Tail ? RearOf(lane) + 1 : 0;
            for (int s = from; s < at.Length; s++) if (at[s] == null && held[s] == null) return s;
            return -1;
        }

        // Free slots a load could take, the slots kept for loads on their way counted as free (their room is promised, and
        // whoever asks subtracts the promised room): from the tail every slot behind the rearmost item, sideways every free one.
        private int FreeSlotCount()
        {
            EnsureSlots();
            long free = 0;
            for (int l = 0; l < slotItem.Length; l++)
            {
                if (SlotAccess == SlotLaneAccess.Tail) { free += slotItem[l].Length - (RearOf(l) + 1); continue; }
                foreach (var it in slotItem[l]) if (it == null) free++;
            }
            return (int)Math.Min(free, (long)MaxItems - items.Count);
        }

        private bool ReceiveInSlot(Item theItem)
        {
            if (items.Count >= MaxItems || !FindSlot(theItem, out int lane, out int slot)) return false;
            bool waiting = HasItemToOffer();   // an earlier item to offer first (FIFO)

            if (slotHeldFor.Remove(theItem)) slotHeld[lane][slot] = null;
            if (SlotAccess == SlotLaneAccess.Tail) slot = BehindTheRearmost(lane, slot);
            slotItem[lane][slot] = theItem;
            slotOf[theItem] = (lane, slot);
            var onLane = laneItems[lane];
            int at = 0;
            // the lane's items in slot order, head first (an item there from before the lane was slotted counts as the head)
            while (at < onLane.Count && (slotOf.TryGetValue(onLane[at], out var o) ? o.slot : -1) < slot) at++;
            onLane.Insert(at, theItem);

            double len = ResolveLength(theItem);
            used[lane] += (count[lane] > 0 ? Gap : 0) + len;
            count[lane]++;
            items.Add(theItem);
            entrySeq[theItem] = nextSeq++;
            laneOf[theItem] = lane;
            lengthOf[theItem] = len;
            arrivedAt[theItem] = simClock.GetSimulationTime();
            vElement.LoadItem(theItem);
            SetState(ElementState.PROCESSING);   // holding items
            if (sensors != null) UpdateSensors();

            if (GetOutput() is IAdvertisingLink list) { list.Advertise(theItem, this); return true; }
            // the next of its lane with nothing waiting before it: offered at once (it passes on, or its carrier is asked
            // for — its slot is known now)
            if (!waiting && GetOutput() != null && IsNextOfLane(theItem) && (!OutputRequestsCarriers || MayAskCarrier(theItem))
                && SendOut(theItem) && laneOf.ContainsKey(theItem))
            {
                Remove(theItem);
                vElement.ReportState("Exit");
                SetState(items.Count == 0 ? ElementState.IDLE : ElementState.PROCESSING);
            }
            return true;
        }

        // From the tail a lane fills from the head back with no gap: a load goes right behind the rearmost one when it comes,
        // wherever its carrier was sent (a carrier that is late gives its kept slot to the one that came first; a lane that
        // emptied meanwhile fills from the head again). A slot kept there for a late load moves to the one this load leaves.
        private int BehindTheRearmost(int lane, int slot)
        {
            int target = RearOf(lane) + 1;
            if (target >= slot) return slot;
            var held = slotHeld[lane];
            Item late = held[target];
            if (late != null)
            {
                held[target] = null;
                held[slot] = late;
                slotHeldFor[late] = (lane, slot);
            }
            return target;
        }

        // The next of its lane to leave: its head from the tail, its oldest item sideways (every slot is reachable).
        private bool IsNextOfLane(Item item)
        {
            if (!laneOf.TryGetValue(item, out int lane)) return false;
            return NextOfLane(lane) == item;
        }

        private Item NextOfLane(int lane)
        {
            var onLane = laneItems[lane];
            if (onLane.Count == 0) return null;
            if (SlotAccess == SlotLaneAccess.Tail) return onLane[0];
            Item oldest = onLane[0];
            for (int i = 1; i < onLane.Count; i++) if (entrySeq[onLane[i]] < entrySeq[oldest]) oldest = onLane[i];
            return oldest;
        }

        // One carrier per lane at a time, for its next item: none while another item of the lane waits for its carrier.
        private bool MayAskCarrier(Item item)
        {
            if (!laneOf.TryGetValue(item, out int lane)) return false;
            foreach (var other in laneItems[lane]) if (other != item && AwaitsCarrier(other)) return false;
            return NextOfLane(lane) == item;
        }

        // the next items of the lanes, the one that entered first
        private Item OldestNextOfLanes()
        {
            Item best = null;
            for (int l = 0; l < laneItems.Length; l++)
            {
                var it = NextOfLane(l);
                if (it != null && (best == null || entrySeq[it] < entrySeq[best])) best = it;
            }
            return best;
        }

        private void FreeSlotOf(Item item)
        {
            if (!slotOf.TryGetValue(item, out var p)) return;
            slotOf.Remove(item);
            if (slotItem != null && slotItem[p.lane][p.slot] == item) slotItem[p.lane][p.slot] = null;
        }

        // An item was loaded by its carrier: the lane's next one asks for its own, after the current event (not inside the
        // carrier's hand-over) — the element's work, paused while it is stopped.
        private void OfferNextLater()
        {
            if (!OutputRequestsCarriers || frontOfferPending || items.Count == 0) return;
            frontOfferPending = true;
            ScheduleWork(new ActionEvent(OfferNext), 0);
        }

        private void OfferNext()
        {
            frontOfferPending = false;
            if (items.Count > 0 && !IsOutputBlocked && HasItemToOffer()) NotifyUnblock();
        }
    }
}
