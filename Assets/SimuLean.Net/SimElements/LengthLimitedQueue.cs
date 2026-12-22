using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Accumulation lane(s) limited by <b>length</b> instead of item count: roller or chain
    /// conveyor buffers, floor lanes, gravity lanes. Each item occupies its own length plus
    /// a <see cref="Gap"/> to the item in front; one element can model several parallel
    /// lanes that share an entry and an exit (e.g. a multi-lane accumulation buffer).
    ///
    /// <para><b>Item length.</b> Taken, in this order, from <see cref="ItemLength"/> (a strategy
    /// delegate), the numeric item label <see cref="LengthLabel"/> (default <c>"length"</c>), or
    /// <see cref="DefaultItemLength"/>. Units are whatever the model uses (metres by convention).</para>
    ///
    /// <para><b>Entry.</b> An item goes to the first lane (lowest index) where the occupied
    /// length + <see cref="Gap"/> + its length fits the lane length. With
    /// <see cref="AcceptOversizeOnEmptyLane"/> (default true) an empty lane always takes one item,
    /// however long, so an item longer than every lane cannot deadlock the flow.
    /// <see cref="MaxItems"/> adds an optional count limit. With a <see cref="Speed"/> a lane also needs its entry
    /// clear: the last item that entered it has moved its own length + <see cref="Gap"/> (stops pause that move);
    /// until then the item waits upstream and the input is told when the entry clears (<see cref="EntryClear"/>).
    /// With an <see cref="EntryPitch"/> the lane is a chain of carriers instead: an item enters only when a free carrier
    /// passes the entry (the clock's phase and the pitch), one item per carrier.</para>
    ///
    /// <para><b>Exit.</b> Global FIFO. Each lane is FIFO and items are assigned in arrival
    /// order, so the oldest item is always at the front of its lane: global FIFO equals the
    /// physical per-lane order. An item that can pass straight through (lane empty and the
    /// downstream element accepts it) never occupies a lane, as in <see cref="ItemsQueue"/>.</para>
    ///
    /// <para><b>Statistics</b> are driven by the Link layer only (every item crosses the
    /// element's input/output links); the element only sets its state (IDLE / PROCESSING when
    /// holding items / BLOCKED when the output refused its head item). There is no transit
    /// time unless <see cref="Speed"/> is set: then each item takes its lane's length ÷ speed to reach the end and
    /// leaves only once there and at the front of its lane (a conveyor).
    /// Engine-pure (no Unity dependency). See docs/architecture.md §3.13.</para>
    ///
    /// <para><b>Slot lane</b> (<see cref="SlotLane"/>, no speed): fixed slots where items stay where set, each with an
    /// optional network node; see <c>LengthLimitedQueue.Slots.cs</c>.</para>
    /// </summary>
    public partial class LengthLimitedQueue : Element, IRouteLength
    {
        private readonly double[] laneLength;
        private readonly double[] used;
        private readonly int[] count;
        private readonly List<Item> items = new List<Item>();
        // each lane's items, front first (the same order as in items): the exit reads only the lane fronts
        private readonly List<Item>[] laneItems;
        private readonly IReadOnlyList<Item>[] laneView;   // read-only wrappers handed out by ItemsOnLane
        // the order of entry, to break ties between lane fronts that reached the end at the same time (oldest first)
        private readonly Dictionary<Item, long> entrySeq = new Dictionary<Item, long>();
        private long nextSeq;
        private readonly Dictionary<Item, int> laneOf = new Dictionary<Item, int>();
        private readonly Dictionary<Item, double> lengthOf = new Dictionary<Item, double>();
        // Conveying (Speed > 0): items still travelling to the end of their lane, and when each one reached it.
        private readonly HashSet<Item> inTransit = new HashSet<Item>();
        private readonly Dictionary<Item, double> arrivedAt = new Dictionary<Item, double>();
        private readonly Dictionary<Item, double> enteredAt = new Dictionary<Item, double>();
        private readonly Dictionary<Item, double> dueAt = new Dictionary<Item, double>();   // when its last scheduled arrival is due
        // Conveying: per lane, the last item that entered while it still covers the entry (null: the entry is clear).
        private readonly Item[] entryHolder;
        private double speed;

        /// <summary>Conveying speed (length units per time unit). 0 (default) = an accumulation lane with no transit time;
        /// &gt; 0 = a conveyor: an item takes its lane's length ÷ speed to reach the end (paused by stops: it is
        /// the element's work) and leaves once there and at the front of its lane — the lanes in order of arrival at
        /// their end. No item passes straight through.</summary>
        public double Speed
        {
            get => speed;
            set => speed = value >= 0 && !double.IsInfinity(value) ? value : throw new ArgumentOutOfRangeException(nameof(Speed), "The speed must be ≥ 0 (0 = no transit time).");
        }

        /// <summary>True while <paramref name="item"/> is travelling to the end of its lane (never with no speed).</summary>
        public bool InTransit(Item item) => item != null && inTransit.Contains(item);

        /// <summary>Distance from the lane exit to the leading edge of <paramref name="item"/> — its place in the
        /// accumulation (<see cref="OffsetFromExit"/>), or, while it is still travelling, how far it still has to go at
        /// <see cref="Speed"/> from coming in whole (stops not subtracted), whichever is further. The move-up reads it; a
        /// conveyor's view draws items by their centre instead (<see cref="CentreTravelLeft"/>).</summary>
        public double DistanceToExit(Item item) => DistanceToExit(item, OffsetFromExit(item));

        /// <summary><see cref="DistanceToExit(Item)"/> with the item's <see cref="OffsetFromExit"/> already known (a view
        /// walking a lane front to back adds the lengths and gaps as it goes: one pass per lane).</summary>
        public double DistanceToExit(Item item, double offsetFromExit)
        {
            if (Slotted && TrySlotOffset(item, out double atSlot)) return atSlot;   // a slot lane: where it was set
            double off = offsetFromExit;
            if (!InTransit(item) || !enteredAt.TryGetValue(item, out double t0)) return off;
            double left = laneLength[LaneOf(item)] - LengthOf(item) - (simClock.GetSimulationTime() - t0) * speed;
            return Math.Max(off, left);
        }

        /// <summary>For views of a conveyor: while <paramref name="item"/> travels, how far its <b>centre</b> still is from the
        /// exit on its way — its speed × the time until its arrival is due, so its centre is at the entry when it comes in and
        /// at the exit when the model lets it leave (stops not subtracted: a view only); 0 when it is not travelling. Read
        /// only: nothing in the model uses it.</summary>
        public double CentreTravelLeft(Item item)
        {
            if (!InTransit(item) || !(speed > 0)) return 0;
            double now = simClock.GetSimulationTime();
            if (dueAt.TryGetValue(item, out double due)) return Math.Max(0, (due - now) * speed);
            return enteredAt.TryGetValue(item, out double t0) ? Math.Max(0, laneLength[LaneOf(item)] - (now - t0) * speed) : 0;
        }

        /// <summary>Free space kept between two consecutive items on a lane.</summary>
        public double Gap { get; set; } = 0.2;

        /// <summary>Length used when neither <see cref="ItemLength"/> nor <see cref="LengthLabel"/> give a positive value,
        /// and the reference length of <see cref="GetFreeCapacity"/>.</summary>
        public double DefaultItemLength { get; set; } = 1.0;

        /// <summary>Numeric item label read as the item length (null/empty = not used).</summary>
        public string LengthLabel { get; set; } = "length";

        /// <summary>Optional length strategy; a non-positive result falls back to the label / default.</summary>
        public Func<Item, double> ItemLength { get; set; }

        /// <summary>Optional count limit on top of the length rule (default unlimited).</summary>
        public int MaxItems { get; set; } = int.MaxValue;

        /// <summary>An empty lane takes one item even if it is longer than the lane (default true: no deadlock).</summary>
        public bool AcceptOversizeOnEmptyLane { get; set; } = true;

        /// <summary>With a <see cref="Speed"/>: an item standing in the accumulation rolls up at the speed when the item ahead
        /// of it leaves, and leaves itself only once it has reached the end (default false: it is at its new place at once,
        /// so the next item may leave the moment the one ahead has gone).</summary>
        public bool MoveUpAtSpeed { get; set; }

        /// <summary>With a <see cref="Speed"/> (opt-in, default false): the place of the item at the front of each lane — the
        /// next to leave — counts as free for an item still on its way here. An upstream element reserving a place (a
        /// <see cref="Transfer"/> at its centre, a station with <c>ReserveExit</c>) or choosing ahead
        /// (<see cref="Element.ChoosingAhead"/>) sets its item off while that front item runs to the end and off, as a moving
        /// belt frees its room; the item set off waits at the hand-over until the front item has left and the entry is
        /// clear, so the lane never holds more than its room. Off: only a place free now counts. Free-length lanes only (no
        /// slots, no carriers).</summary>
        public bool AdmitWhileLeaving { get; set; }

        /// <param name="laneLengths">Length of each lane (at least one lane, each &gt; 0).</param>
        public LengthLimitedQueue(string name, SimClock clock, double[] laneLengths,
                                  InputStrategy inputStrategy = null, IVElement vElement = null)
            : base(name, clock, vElement)
        {
            if (laneLengths == null || laneLengths.Length == 0)
                throw new ArgumentException("At least one lane is needed.", nameof(laneLengths));
            foreach (double l in laneLengths)
                if (!(l > 0)) throw new ArgumentException("Lane lengths must be positive.", nameof(laneLengths));
            laneLength = (double[])laneLengths.Clone();
            used = new double[laneLength.Length];
            count = new int[laneLength.Length];
            laneItems = new List<Item>[laneLength.Length];
            laneView = new IReadOnlyList<Item>[laneLength.Length];
            entryHolder = new Item[laneLength.Length];
            for (int i = 0; i < laneItems.Length; i++) { laneItems[i] = new List<Item>(); laneView[i] = laneItems[i].AsReadOnly(); }
            this.inputStrategy = inputStrategy;
        }

        /// <summary>Single-lane convenience constructor.</summary>
        public LengthLimitedQueue(string name, SimClock clock, double laneLength,
                                  InputStrategy inputStrategy = null, IVElement vElement = null)
            : this(name, clock, new[] { laneLength }, inputStrategy, vElement) { }

        // ── read-only views (reports, inspectors, visuals) ───────────────────

        public int LaneCount => laneLength.Length;
        public IReadOnlyList<double> LaneLengths => laneLength;

        /// <summary>Sum of the lane lengths.</summary>
        public double TotalLength { get { double s = 0; foreach (var l in laneLength) s += l; return s; } }

        /// <summary>Destination routing (<see cref="TowardDestinationStrategy"/>): an item travels the length of the lane it
        /// enters; with parallel lanes, the shortest (it may take any of them).</summary>
        double IRouteLength.RouteLength(Element from, Element to)
        {
            double shortest = laneLength.Length > 0 ? laneLength[0] : 0;
            foreach (var l in laneLength) shortest = Math.Min(shortest, l);
            return Math.Max(0, shortest);
        }

        /// <summary>Length occupied on a lane (item lengths + gaps between them).</summary>
        public double UsedLength(int lane) => used[lane];

        /// <summary>Length occupied over all lanes.</summary>
        public double TotalUsedLength { get { double s = 0; foreach (var u in used) s += u; return s; } }

        /// <summary>Free length summed over the lanes (an empty lane counts its full length; a gap is reserved otherwise).</summary>
        public double FreeLength
        {
            get
            {
                double f = 0;
                for (int i = 0; i < laneLength.Length; i++)
                    f += count[i] == 0 ? laneLength[i] : Math.Max(0, laneLength[i] - used[i] - Gap);
                return f;
            }
        }

        /// <summary>Items held, front (oldest) first.</summary>
        public IReadOnlyList<Item> Items => items;

        /// <summary>Number of items on a lane.</summary>
        public int CountOnLane(int lane) => count[lane];

        /// <summary>Lane holding <paramref name="item"/> (−1 if not held).</summary>
        public int LaneOf(Item item) => item != null && laneOf.TryGetValue(item, out int l) ? l : -1;

        /// <summary>Length the item occupies (as resolved when it entered, or now if not held).</summary>
        public double LengthOf(Item item) => item != null && lengthOf.TryGetValue(item, out double l) ? l : ResolveLength(item);

        /// <summary>Items on a lane, front first (a live read-only view: copy it before moving items while walking it).</summary>
        public IReadOnlyList<Item> ItemsOnLane(int lane) => laneView[lane];

        /// <summary>
        /// Distance from the lane exit to the leading edge of <paramref name="item"/>: 0 for the front item,
        /// otherwise the lengths + gaps of the items ahead of it on its lane. For visuals (items drawn end to end).
        /// </summary>
        public double OffsetFromExit(Item item)
        {
            if (Slotted && TrySlotOffset(item, out double atSlot)) return atSlot;
            int lane = LaneOf(item);
            if (lane < 0) return 0;
            double off = 0;
            foreach (var it in laneItems[lane])
            {
                if (it == item) return off;
                off += lengthOf[it] + Gap;
            }
            return off;
        }

        // ── Element contract ─────────────────────────────────────────────────

        public override void Start()
        {
            items.Clear(); laneOf.Clear(); lengthOf.Clear(); inTransit.Clear(); arrivedAt.Clear(); enteredAt.Clear(); dueAt.Clear();
            foreach (var l in laneItems) l.Clear();
            entrySeq.Clear(); nextSeq = 0;
            Array.Clear(used, 0, used.Length);
            Array.Clear(count, 0, count.Length);
            Array.Clear(entryHolder, 0, entryHolder.Length);
            ResetSlots();
            ResetPitch();
            ResetSensors();
            base.Start();
        }

        /// <summary>Length of an item by the configured rule (strategy → label → default).</summary>
        public double ResolveLength(Item item)
        {
            double l = 0;
            if (item != null)
            {
                if (ItemLength != null) l = ItemLength(item);
                if (!(l > 0) && !string.IsNullOrEmpty(LengthLabel)) l = item.GetLabelOrDefault(LengthLabel, 0);
            }
            return l > 0 ? l : DefaultItemLength;
        }

        /// <summary>True when nothing covers the entry of <paramref name="lane"/>: with a <see cref="Speed"/>, the last item
        /// that entered it has moved its own length + <see cref="Gap"/> away from the entry (a stop pauses that move).
        /// Always true with no speed (items take their place in the accumulation at once).</summary>
        public bool EntryClear(int lane) => entryHolder[lane] == null;

        /// <summary>First lane where an item of length <paramref name="len"/> fits now (−1: none): its entry is clear and
        /// the length rule holds. While an upstream element chooses ahead (<see cref="Element.ChoosingAhead"/>: the item
        /// arrives only after its out-leg) a covered entry is not asked; its hand-over still waits for the entry.</summary>
        public int FindLane(double len)
        {
            for (int i = 0; i < laneLength.Length; i++)
            {
                if (EntryPitch > 0) { if (CarrierFreeAtEntry(i)) return i; continue; }   // carriers: one item per carrier passing the entry
                if (entryHolder[i] != null && !ChoosingAhead) continue;   // the last item still covers the entry
                if (count[i] == 0)
                {
                    if (AcceptOversizeOnEmptyLane || len <= laneLength[i] + 1e-9) return i;
                    continue;
                }
                if (used[i] + Gap + len <= laneLength[i] + 1e-9) return i;
            }
            return -1;
        }

        /// <summary>True if the item fits a lane now (length and count rules; input strategy not checked).</summary>
        public bool Fits(Item item)
        {
            // an item on its way (chosen ahead): the leaving front items' room counts (AdmitWhileLeaving)
            if (ChoosingAhead && CreditLeaving(out double[] taken, out int[] held, out int credited))
                return items.Count - credited < MaxItems && LaneByLength(ResolveLength(item), taken, held) >= 0;
            if (items.Count >= MaxItems) return false;
            if (Slotted) return FindSlot(item, out _, out _);   // a slot lane (no speed, so no carriers): a free slot
            if (FindLane(ResolveLength(item)) >= 0) return true;
            if (EntryPitch > 0) WakeAtNextCarrier();   // refused between carriers: the waiting item is offered at the next one
            return false;
        }

        public override bool CheckAvailability(Item theItem) => Fits(theItem);

        // a lane of free-length places (no slots, no carriers) has room by the item's length, not by a count of
        // default-length places: an upstream reservation asks HasPlaceFor alone
        protected internal override bool RoomByItem => !Slotted && !(EntryPitch > 0);

        /// <summary>True when <paramref name="item"/> fits by length after the items promised here (on their way, reserved
        /// upstream) have taken their places — the room a reservation can count on. The entry's clearance is not asked: a
        /// reserved place is for when the item arrives.</summary>
        public override bool HasPlaceFor(Item item) => PlaceFor(item, true);

        // an item entering now takes real room: the leaving front item's place is not its to take (it would take a place
        // reserved for another, whose own way may be through that front item)
        protected internal override bool HasPlaceNowFor(Item item) => PlaceFor(item, false);

        private bool PlaceFor(Item item, bool onItsWay)
        {
            if (!RoomByItem) return true;
            int promised = 0;
            double[] taken = null; int[] held = null; int credited = 0;
            if (onItsWay) CreditLeaving(out taken, out held, out credited);
            foreach (var p in PromisedItems)
            {
                if (p == item) continue;
                promised++;
                taken ??= (double[])used.Clone();
                held ??= (int[])count.Clone();
                int at = LaneByLength(ResolveLength(p), taken, held);
                if (at < 0) return false;
                taken[at] += (held[at] > 0 ? Gap : 0) + ResolveLength(p);
                held[at]++;
            }
            if (items.Count - credited + promised >= MaxItems) return false;
            return LaneByLength(ResolveLength(item), taken ?? used, held ?? count) >= 0;
        }

        // the item at the front of `lane` (it leaves next), counted as gone for an item on its way here with
        // AdmitWhileLeaving; null when the option is off, the lane does not move, is stopped or empty, or the front item
        // is not leaving: it has reached the end and was refused (BLOCKED), so its place may stay taken indefinitely
        private Item LeavingFront(int lane)
        {
            if (!AdmitWhileLeaving || !(speed > 0) || !RoomByItem || IsDown) return null;
            var onLane = laneItems[lane];
            if (onLane.Count == 0) return null;
            Item front = onLane[0];
            return inTransit.Contains(front) || CurrentState != ElementState.BLOCKED ? front : null;
        }

        // the room taken and items held per lane with each lane's leaving front item taken as gone (as Remove would leave
        // them); `credited` = how many; false when none is credited (the lane's own arrays apply)
        private bool CreditLeaving(out double[] taken, out int[] held, out int credited)
        {
            taken = null; held = null; credited = 0;
            for (int i = 0; i < laneLength.Length; i++)
            {
                Item front = LeavingFront(i);
                if (front == null) continue;
                taken ??= (double[])used.Clone();
                held ??= (int[])count.Clone();
                held[i]--;
                taken[i] = held[i] == 0 ? 0 : Math.Max(0, taken[i] - lengthOf[front] - Gap);
                credited++;
            }
            return credited > 0;
        }

        // the first lane an item of length len fits by the length rule alone, given the room taken and items held per lane
        private int LaneByLength(double len, double[] taken, int[] held)
        {
            for (int i = 0; i < laneLength.Length; i++)
            {
                if (held[i] == 0) { if (AcceptOversizeOnEmptyLane || len <= laneLength[i] + 1e-9) return i; continue; }
                if (taken[i] + Gap + len <= laneLength[i] + 1e-9) return i;
            }
            return -1;
        }

        // In its own method: a closure that captures a parameter is allocated at every call, used or not
        //.
        private void ScheduleArrival(Item theItem, double time)
        {
            double due = simClock.GetSimulationTime() + time;
            dueAt[theItem] = due;
            var work = ScheduleWork(new ActionEvent(() => Arrived(theItem, due)), time);
            if (sensors != null) TrackArrival(theItem, work);
        }

        // The item enters with its leading edge at the entry: the entry is covered until it has moved its length + the
        // gap (work of the element, so a stop pauses it). One event per item, none while nothing is offered.
        private void HoldEntry(int lane, Item theItem, double len)
        {
            double clearance = len + Gap;
            if (!(clearance > 0)) return;   // zero-length items with no gap never cover the entry
            entryHolder[lane] = theItem;
            ScheduleWork(new ActionEvent(() => EntryCleared(lane, theItem)), clearance / speed);
        }

        private void EntryCleared(int lane, Item theItem)
        {
            if (entryHolder[lane] != theItem) return;   // left already (an item longer than the lane) or a new run
            entryHolder[lane] = null;
            if (!IsInputBlocked) NotifyInput();         // the item waiting upstream is offered again
        }

        public override bool Receive(Item theItem)
        {
            if (Slotted) return ReceiveInSlot(theItem);
            double len = ResolveLength(theItem);
            int lane = items.Count < MaxItems ? FindLane(len) : -1;
            if (lane < 0)
            {
                if (EntryPitch > 0 && items.Count < MaxItems) WakeAtNextCarrier();
                return false;
            }

            // Pass straight through only when nobody is waiting (FIFO; items waiting for their carrier were offered
            // already), otherwise join a lane.
            if (speed <= 0 && !HasItemToOffer() && GetOutput() != null && SendOut(theItem))
                return true;

            used[lane] += (count[lane] > 0 ? Gap : 0) + len;
            count[lane]++;
            items.Add(theItem);
            laneItems[lane].Add(theItem);
            entrySeq[theItem] = nextSeq++;
            laneOf[theItem] = lane;
            lengthOf[theItem] = len;
            vElement.LoadItem(theItem);
            SetState(ElementState.PROCESSING);   // holding items
            if (speed > 0)
            {
                inTransit.Add(theItem);
                enteredAt[theItem] = simClock.GetSimulationTime();
                ScheduleArrival(theItem, laneLength[lane] / speed - CarrierLag());   // paused by stops
                if (EntryPitch > 0) TakeCarrier(lane);   // its carrier carries it: the next item takes the next carrier
                else HoldEntry(lane, theItem, len);
                if (sensors != null) UpdateSensors();
                return true;
            }
            arrivedAt[theItem] = simClock.GetSimulationTime();
            if (sensors != null) UpdateSensors();
            // Pushing to a list: every item is advertised, not only the head.
            if (GetOutput() is IAdvertisingLink list) list.Advertise(theItem, this);
            return true;
        }

        // A conveyed item reached the end of its lane: it may leave now (advertised to a list, or offered).
        private void Arrived(Item item, double due)
        {
            if (dueAt.TryGetValue(item, out double last) && last != due) return;   // moved up since: a later arrival is due
            if (!inTransit.Remove(item) || !laneOf.ContainsKey(item)) return;
            dueAt.Remove(item);
            arrivedAt[item] = simClock.GetSimulationTime();
            if (sensors != null) { ForgetArrival(item); UpdateSensors(); }
            if (GetOutput() is IAdvertisingLink list) list.Advertise(item, this);
            else if (!IsOutputBlocked) Unblock();
        }

        // The next item to leave: the oldest (global FIFO) with no speed; with a speed, among the lane fronts that reached
        // the end, the first to arrive there — at the same time, the one that entered first (null: none is there yet).
        private Item NextToLeave()
        {
            if (items.Count == 0) return null;
            if (Slotted) return OldestNextOfLanes();
            if (speed <= 0) return items[0];
            Item best = null;
            foreach (var lane in laneItems)
            {
                if (lane.Count == 0) continue;
                var it = lane[0];
                if (inTransit.Contains(it)) continue;
                if (best == null || arrivedAt[it] < arrivedAt[best] || (arrivedAt[it] == arrivedAt[best] && entrySeq[it] < entrySeq[best]))
                    best = it;
            }
            return best;
        }

        /// <summary>Hands over a specific held item (pulled from a list), whichever lane holds it.</summary>
        public override bool SendHeldItem(Item item)
        {
            if (!laneOf.ContainsKey(item) || inTransit.Contains(item) || GetOutput() == null || !SendOut(item))
                return false;
            Remove(item);
            vElement.ReportState("Exit");
            SetState(items.Count == 0 ? ElementState.IDLE : ElementState.PROCESSING);
            NotifyFreedPlace();
            if (Slotted) OfferNextLater();   // a slot lane's next item asks for its carrier
            return true;
        }

        /// <summary>
        /// Releases items from the front, in FIFO order, <b>while the output accepts them</b> (not only one:
        /// after a stop ends, or behind an always-free element such as a sink, the whole lane drains), then
        /// wakes the input. Returns true if at least one item left.
        /// </summary>
        public override bool Unblock()
        {
            if (items.Count == 0) return false;
            bool any = false, refused = false;
            if (OutputRequestsCarriers)
            {
                // Every held item gets its own carrier, in order; one refused keeps the rest waiting.
                foreach (Item it in new List<Item>(items))
                {
                    if (!laneOf.ContainsKey(it) || AwaitsCarrier(it) || inTransit.Contains(it)) continue;
                    if (Slotted && !MayAskCarrier(it)) continue;   // a slot lane: one carrier per lane, for its next item
                    if (SendOut(it)) { Remove(it); vElement.ReportState("Exit"); any = true; continue; }
                    if (!laneOf.ContainsKey(it)) { any = true; continue; }   // loaded inside its own request
                    if (!AwaitsCarrier(it)) { refused = true; break; }
                }
                if (!any)
                {
                    SetState(ElementState.BLOCKED);
                    return false;
                }
                SetState(items.Count == 0 ? ElementState.IDLE : ElementState.BLOCKED);
                NotifyFreedPlace();
                return true;
            }
            while (items.Count > 0)
            {
                Item head = NextToLeave();
                if (head == null) break;   // conveyed items not at the end yet: nothing to offer
                if (GetOutput() == null || !SendOut(head)) { refused = true; break; }
                Remove(head);
                vElement.ReportState("Exit");
                any = true;
            }
            if (!any)
            {
                SetState(refused ? ElementState.BLOCKED : ElementState.PROCESSING);   // refused, or nothing at the end yet
                return false;
            }
            SetState(items.Count == 0 ? ElementState.IDLE : refused ? ElementState.BLOCKED : ElementState.PROCESSING);
            NotifyFreedPlace();
            return true;
        }

        // An earlier item still to be offered; items waiting for their carrier have been offered already.
        private bool HasItemToOffer()
        {
            if (!OutputRequestsCarriers) return items.Count > 0;
            foreach (Item it in items) if (!AwaitsCarrier(it) && (!Slotted || MayAskCarrier(it))) return true;
            return false;
        }

        private void Remove(Item it)
        {
            int lane = laneOf[it];
            if (Slotted) FreeSlotOf(it);
            // an item listed for a puller or with a carrier on its way stays where it is (its hand-over is promised)
            List<(Item item, double offset)> standing = MoveUpAtSpeed && speed > 0 && !(GetOutput() is IAdvertisingLink) && !OutputRequestsCarriers
                ? Standing(lane, it) : null;
            if (items.Count > 0 && items[0] == it) items.RemoveAt(0); else items.Remove(it);
            var onLane = laneItems[lane];
            if (onLane.Count > 0 && onLane[0] == it) onLane.RemoveAt(0); else onLane.Remove(it);
            double len = lengthOf[it];
            laneOf.Remove(it); lengthOf.Remove(it); arrivedAt.Remove(it); inTransit.Remove(it); enteredAt.Remove(it); entrySeq.Remove(it);
            count[lane]--;
            if (entryHolder[lane] == it) entryHolder[lane] = null;   // its callers wake the input
            used[lane] = count[lane] == 0 ? 0 : Math.Max(0, used[lane] - len - Gap);
            dueAt.Remove(it);
            if (standing != null) MoveUp(standing);
            if (sensors != null) { ForgetArrival(it); UpdateSensors(); }
        }

        // the items of `lane` behind `gone` standing in the accumulation, with how far each stands from the exit now; those
        // ahead of it do not move. An item still travelling that has caught up with the accumulation stands too (drawn at
        // its place in it, DistanceToExit): it rolls on from there, not from where its travel alone would have taken it
        private List<(Item, double)> Standing(int lane, Item gone)
        {
            List<(Item, double)> list = null;
            double off = 0;
            bool behind = false;
            foreach (var x in laneItems[lane])
            {
                if (behind && (!inTransit.Contains(x) || DistanceToExit(x, off) <= off + SimTime.Epsilon))
                    (list ?? (list = new List<(Item, double)>())).Add((x, off));
                if (x == gone) behind = true;
                off += lengthOf[x] + Gap;
            }
            return list;
        }

        // the items that stood behind the one gone roll on from where they stood, at the speed: travelling again, each
        // reaches the end that far later (its place, as drawn, follows DistanceToExit)
        private void MoveUp(List<(Item item, double offset)> standing)
        {
            double now = simClock.GetSimulationTime();
            foreach (var (x, offset) in standing)
            {
                if (!laneOf.TryGetValue(x, out int lane) || !(offset > 0)) continue;
                inTransit.Add(x);
                arrivedAt.Remove(x);
                enteredAt[x] = now - (laneLength[lane] - lengthOf[x] - offset) / speed;
                ScheduleArrival(x, offset / speed);
                // the lane's last item rolling up still covers the entry until its rear is its own length + the gap past
                // it, as an item that has just come in does: a new one would otherwise come in on top of it
                var onLane = laneItems[lane];
                if (onLane.Count > 0 && onLane[onLane.Count - 1] == x)
                {
                    double rearFromEntry = laneLength[lane] - offset - lengthOf[x];
                    double toClear = lengthOf[x] + Gap - rearFromEntry;
                    if (toClear > 1e-9)
                    {
                        entryHolder[lane] = x;
                        ScheduleWork(new ActionEvent(() => EntryCleared(lane, x)), toClear / speed);
                    }
                }
            }
        }

        public override int GetQueueLength() => items.Count;

        /// <summary>
        /// Estimate of how many more items of <see cref="DefaultItemLength"/> would fit (used by
        /// capacity-based output strategies and views); the exact admission rule is <see cref="Fits"/>.
        /// </summary>
        public override int GetFreeCapacity()
        {
            if (Slotted) return FreeSlotCount();
            long free = 0;
            double unit = DefaultItemLength + Gap;
            for (int i = 0; i < laneLength.Length; i++)
            {
                if (EntryPitch > 0) { free += Math.Max(0, CarriersOn(i) - count[i]); continue; }
                if (entryHolder[i] != null && !ChoosingAhead) continue;   // takes nothing until its entry clears
                double room = count[i] == 0 ? laneLength[i] + Gap : laneLength[i] - used[i];
                int n = unit > 0 ? (int)Math.Floor((room + 1e-9) / unit) : 0;
                if (count[i] == 0 && n < 1 && AcceptOversizeOnEmptyLane) n = 1;
                free += Math.Max(0, n);
            }
            return (int)Math.Min(free, (long)MaxItems - items.Count);
        }
    }
}
