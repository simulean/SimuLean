using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Room reserved downstream before a job starts. A station
    /// with <see cref="ReserveExit"/> starts a job only when a place at its next destination can be promised: the place is
    /// held in the destination's promised-room ledger (<see cref="PromiseRoom"/>) and marked <b>reserved</b> — a reserved
    /// place is honoured by every link, a <see cref="GeneralLink"/> too (<see cref="CanAccept"/> refuses other items when
    /// the free room is reserved) — until the item enters it. The job's item is then sent to that destination; a carrier or
    /// walk link takes the same promise over (no double count). Defaults keep the behaviour before: nothing is reserved.
    /// </summary>
    public abstract partial class Element
    {
        // ── receiving side: places reserved by upstream jobs (a subset of the promised room) ──
        private HashSet<Item> reservedRoom;

        /// <summary>Places reserved here by upstream jobs (<see cref="ReserveExit"/>), not entered yet.</summary>
        public int RoomReserved => reservedRoom?.Count ?? 0;

        /// <summary>The items a place here is reserved for (read-only; any order).</summary>
        public IEnumerable<Item> ReservedItems => (IEnumerable<Item>)reservedRoom ?? System.Array.Empty<Item>();

        /// <summary>Promises a place here to <paramref name="item"/> and marks it reserved: every link, a general one too,
        /// keeps it for that item (idempotent).</summary>
        public void ReserveRoom(Item item)
        {
            if (item == null) return;
            PromiseRoom(item);
            (reservedRoom ??= new HashSet<Item>()).Add(item);
        }

        /// <summary>True when a place here is reserved for <paramref name="item"/> (by an upstream job, not entered yet).</summary>
        public bool IsRoomReservedFor(Item item) => item != null && reservedRoom != null && reservedRoom.Contains(item);

        /// <summary>True when <paramref name="item"/> may not take a place here because the free room is reserved for other
        /// items (only when something is reserved; unlimited elements never refuse).</summary>
        public bool RoomReservedForOthers(Item item)
        {
            if (reservedRoom == null || reservedRoom.Count == 0 || (item != null && reservedRoom.Contains(item))) return false;
            if (RoomByItem) return !HasPlaceNowFor(item);
            int free = GetFreeCapacity();
            return free >= 0 && free - reservedRoom.Count <= 0;
        }

        // the reservation ends with the promise (the item entered, or its move was dropped)
        private void UnreserveRoom(Item item) => reservedRoom?.Remove(item);

        // ── sending side: the destination reserved for each job's item ──
        private Dictionary<Item, Element> exitReservations;
        private readonly List<Element> exitCandidates = new List<Element>();
        private readonly OutputStrategyContext exitContext = new OutputStrategyContext();

        /// <summary>A job starts only when a place at its next destination can be reserved (default false). Applies to
        /// the Multi-Server, the Combiner, the single-job stations (Picking Station), the Delay (an item's delay) and a storage's
        /// retrievals (StorageSystem: its carrier takes the load to the reserved element) behind a general, carrier or walk
        /// link; a list or milk-run output has no destination to reserve (the job starts without a reservation).</summary>
        public bool ReserveExit { get; set; }

        /// <summary>The destination reserved for <paramref name="item"/> (null = none).</summary>
        public Element ReservedExitOf(Item item)
            => exitReservations != null && item != null && exitReservations.TryGetValue(item, out var d) ? d : null;

        /// <summary>The item's place was handed to the link that moves it (it keeps the same promise) or the item entered.</summary>
        internal void ExitHandedOver(Item item) => exitReservations?.Remove(item);

        /// <summary>Reserves a place for <paramref name="item"/> at the next destination (true; also true when nothing is to
        /// be reserved). The destination: a routing by rule (expression, probability, code) names it over every destination
        /// and the choice is kept — the item waits for room there; any other strategy chooses among the destinations with room
        /// beyond the promised ones. False = no place now: the job waits (told when the downstream frees a place, through its
        /// output link's notification, i.e. <see cref="Unblock"/>).</summary>
        protected bool TryReserveExit(Item item) => ReserveExitFor(item, true, out _);

        /// <summary>Reserves a place for <paramref name="item"/> at <paramref name="dest"/>, a destination the element chose
        /// itself (a <see cref="Transfer"/> decides its route when the item enters and keeps it): true when reserved there (now
        /// or before), false when it has no place for the item now — the element is told when it frees one (its output link's
        /// notification, i.e. <see cref="Unblock"/>, or a promise released there). Independent of <see cref="ReserveExit"/>.</summary>
        protected bool TryReserveExitAt(Item item, Element dest)
        {
            if (item == null || dest == null) return false;
            if (exitReservations != null && exitReservations.TryGetValue(item, out var held)) return held == dest;
            if (!ExitHasRoom(dest, item)) return false;
            dest.ReserveRoom(item);
            (exitReservations ??= new Dictionary<Item, Element>()).Add(item, dest);
            return true;
        }

        // True while an element chooses the output of an item that reaches it only later (one call to its strategy).
        [System.ThreadStatic] private static bool choosingAhead;

        /// <summary>True while an upstream element chooses the output of an item that reaches it only later (a
        /// <see cref="Transfer"/>, its out-leg still to run; a job that reserves its exit before it starts): an element whose entry is
        /// covered only for a moment — a lane whose last item has not yet moved its own length + gap off the entry — answers
        /// by its place, not by that cover.
        /// The hand-over itself still waits for the entry (the link's check at the hand-over). It is visible to everything
        /// the strategy reads during that one call (every output's <c>CanAccept</c> / <c>CheckAvailability</c>, its
        /// <c>Fits</c> and anything they ask in turn), so only room answers that hold for an item arriving later may read
        /// it; it is thread-static and restored when the call ends.</summary>
        protected static bool ChoosingAhead => choosingAhead;

        // True while the choice ahead is made by the places alone (the second question of SelectOutputAhead).
        [System.ThreadStatic] private static bool choosingByPlace;

        /// <summary>True when no output takes the item with what it has now, and the choice is made again by the places: a
        /// station that secures its resources before the part, which nobody has asked it for yet, answers by its free
        /// places.</summary>
        protected static bool ChoosingByPlace => choosingByPlace;

        /// <summary>The strategy's choice for an item that reaches the chosen output only later (<see cref="ChoosingAhead"/>
        /// while it chooses): one that takes it with what it has now, else, when some secure their resources before the part, by
        /// their places (<see cref="ChoosingByPlace"/>).</summary>
        protected int SelectOutputAhead(IOutputStrategy strategy, List<Element> outputs, Item item, OutputStrategyContext context)
        {
            int i = SelectAhead(strategy, outputs, item, context);
            if (i >= 0 || !AnyPrepares(outputs)) return i;
            bool was = choosingByPlace;
            choosingByPlace = true;
            try { return SelectAhead(strategy, outputs, item, context); }
            finally { choosingByPlace = was; }
        }

        private int SelectAhead(IOutputStrategy strategy, List<Element> outputs, Item item, OutputStrategyContext context)
        {
            bool was = choosingAhead;
            choosingAhead = true;
            try { return strategy.SelectOutput(outputs, item, this, context); }
            finally { choosingAhead = was; }
        }

        /// <summary>The same check without reserving (a station securing its resources first, asks it before).</summary>
        protected bool CouldReserveExit(Item item) => ReserveExitFor(item, false, out _);

        /// <summary>The same check among the destinations <paramref name="with"/> agrees with, and the one the place would be at
        /// (null = nothing is to be reserved).</summary>
        protected bool CouldReserveExit(Item item, System.Predicate<Element> with, out Element at) => ReserveExitFor(item, false, out at, with);

        /// <summary>True when <see cref="ReserveExit"/> reserves a place for each item: the output names its destinations (not
        /// a list or a milk run, where nothing is reserved).</summary>
        protected bool ReservesExitPlaces => ReserveExit && ExitDestinations()?.Count > 0;

        private IReadOnlyList<Element> ExitDestinations()
            => output is GeneralLink g ? g.Outputs
             : output is Resources.ResourceTransportLink t ? t.Destinations
             : output is WalkLink w ? w.Destinations : null;

        private bool ReserveExitFor(Item item, bool reserve, out Element dest, System.Predicate<Element> with = null)
        {
            dest = null;
            if (!ReserveExit || item == null) return true;
            if (exitReservations != null && exitReservations.ContainsKey(item)) return true;
            IReadOnlyList<Element> dests = ExitDestinations();
            if (dests == null || dests.Count == 0) return true;   // a list / milk run: nothing to reserve
            var strategy = GetOutputStrategy();
            if (strategy is IRuleRouting rule)
            {
                var all = dests as List<Element> ?? new List<Element>(dests);
                int r = rule.Route(all, item, this);
                if (r >= 0 && r < dests.Count && ExitHasRoom(dests[r], item) && (with == null || with(dests[r]))) dest = dests[r];
            }
            else
            {
                exitCandidates.Clear();
                foreach (var d in dests) if (ExitHasRoom(d, item) && (with == null || with(d))) exitCandidates.Add(d);
                if (exitCandidates.Count == 1) dest = exitCandidates[0];
                else if (exitCandidates.Count > 1)
                {
                    int i = strategy.SelectOutput(exitCandidates, item, this, exitContext.Set(this, exitCandidates));
                    // none takes it now, only as their resources are asked for when an item comes: chosen by their places
                    if (i < 0 && AnyPrepares(exitCandidates))
                        i = SelectOutputAhead(strategy, exitCandidates, item, exitContext.Set(this, exitCandidates));
                    if (i >= 0 && i < exitCandidates.Count) dest = exitCandidates[i];
                }
            }
            if (dest == null) return false;
            if (!reserve) return true;
            dest.ReserveRoom(item);
            (exitReservations ??= new Dictionary<Item, Element>()).Add(item, dest);
            return true;
        }

        // A place free at d beyond the promised ones (its capacity: not its CheckAvailability, which a station securing its
        // resources first answers only once they are there), that d admits for this item; a stopped destination still
        // counts (the reservation is for later). Refused only for promised room, this station is told when another owner
        // releases one. A place d already promised to this item (a list pull that matched it, its puller fed by this
        // output) is its own: it does not count against it.
        private bool ExitHasRoom(Element d, Item item)
        {
            if (d.IsRoomPromised(item)) return d.ValidateInput(item, this);   // a place promised to this item already
            if (d.RoomByItem)
            {
                // room by the item's length (a lane): its place, after the promised ones, is the whole question
                if (!d.ValidateInput(item, this)) return false;
                if (d.HasPlaceFor(item)) return true;
                if (d.RoomPromised > 0) d.WaitForPromisedRoom(this);
                return false;
            }
            if (d.GetFreeCapacity() == 0 || !d.ValidateInput(item, this)) return false;
            // the item's own place taken (by an item there or promised one): told when a promise there is released
            if (!d.HasPlaceFor(item)) { d.WaitForPromisedRoom(this); return false; }
            return d.HasRoomBeyondPromises(this);
        }

        /// <summary>True when one of its free places can take <paramref name="item"/> in particular (default: any can) — an
        /// element whose places are addressed (a picking station putting each order on the cell its label names) answers
        /// for the item's own place, counting the items promised one. Read-only; <see cref="CheckAvailability"/> and an
        /// upstream exit reservation both ask it.</summary>
        public virtual bool HasPlaceFor(Item item) => true;

        /// <summary><see cref="HasPlaceFor"/> for an item entering now rather than one a place is reserved for: an element
        /// that counts room about to free for items on their way (a lane with <c>AdmitWhileLeaving</c>) answers by the room
        /// free now. Default: the same answer.</summary>
        protected internal virtual bool HasPlaceNowFor(Item item) => HasPlaceFor(item);

        /// <summary>True when its room depends on the item (a lane filled by the items' length): a count of free places
        /// (<see cref="GetFreeCapacity"/>, an estimate in default-length items) does not say whether this item fits, so an
        /// upstream reservation and the reserved-room check ask <see cref="HasPlaceFor"/> (promised room counted) instead.</summary>
        protected internal virtual bool RoomByItem => false;

        /// <summary>The place reserved for <paramref name="item"/> is given back (its job gave up and the item leaves by another
        /// way: a max wait's Reroute).</summary>
        protected void DropExitReservation(Item item)
        {
            if (exitReservations == null || item == null || !exitReservations.TryGetValue(item, out var d)) return;
            exitReservations.Remove(item);
            d.ReleaseRoom(item, this);
        }

        /// <summary>A new run: the places reserved for this station's items are dropped.</summary>
        protected void ForgetExitReservations()
        {
            if (exitReservations == null) return;
            foreach (var kv in exitReservations) kv.Value.ForgetPromise(kv.Key);
            exitReservations.Clear();
        }

        /// <summary>Tells the input link, after the current event, that this element may take an item (it could not when it
        /// was offered one: its resources were not there yet).</summary>
        internal void NotifyInputLater() => simClock.Schedule(() => { if (!IsInputBlocked) NotifyInput(); }, 0);
    }
}
