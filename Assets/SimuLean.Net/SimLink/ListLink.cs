using System;
using System.Collections.Generic;
using SimuLean.Collections;

namespace SimuLean
{
    /// <summary>
    /// Connects elements to a <see cref="SimList"/>: it is the output link of
    /// the elements that <b>push</b> their items to the list and the input link of the elements that
    /// <b>pull</b> from it.
    /// <list type="bullet">
    /// <item><b>Push.</b> Every distinct item an origin offers (<see cref="SendItem"/>) — whatever the
    /// element — is advertised once in the list and stays in the origin, which sees a refused send and
    /// keeps it (blocked, as with a full destination). Offering an advertised item again (the origin
    /// retrying, e.g. after a stop) re-evaluates the pending pulls. Entries of a stopped origin are not
    /// matched until it resumes.</item>
    /// <item><b>Pull.</b> A puller with free capacity registers a pull with its query (plus its input
    /// strategy); when an entry matches, the item is reserved for it and its origin hands over that very
    /// item (<see cref="Element.SendHeldItem"/>, after the current event), which transfers it.</item>
    /// </list>
    /// The transfer fires <c>OnExit</c> / <c>OnEntry</c> like <see cref="GeneralLink"/>, so statistics stay
    /// link-driven. Call <see cref="Start"/> after the elements' own <c>Start</c> (registers the first pulls).
    /// <para><b>Transport.</b> When the holder carries its items with resources (<see cref="SetTransport"/>,
    /// its <c>transportBy</c>), the reserved item is not handed over at once: a carrier
    /// is requested (<see cref="Resources.TransportMoves"/>), travels to the holder, loads (the item leaves the holder),
    /// travels to the puller and delivers (the item enters it). The reservation keeps the puller from pulling another
    /// item meanwhile ("in transit") — unless it may have several pulls under way (<see cref="SetPullsInTransit"/>).</para>
    /// <para><b>Room promised.</b> A reserved item holds a place at its puller
    /// (<see cref="Element.PromiseRoom"/>) until it enters or is listed again, and a puller pulls only while a place is
    /// left after the promises of every link into it (a transport link, a milk run, another list).</para>
    /// <para><b>Publishers.</b> An origin may advertise its items here while its output is another link
    /// (<see cref="AddPublisher"/>: a storage publishing its stock and delivering by its output connection). A reserved item
    /// of a publisher is sent on by the publisher itself (<see cref="Dispatch"/>) and reaches its puller by other links; its
    /// place stays promised and it counts as a pull under way until it enters the puller.</para>
    /// <para><b>Max wait of a puller.</b> A puller may carry a limit (<see cref="SetPullLimit"/>): its wait runs
    /// from its pull until an entry matches (re-registering a pull does not restart it; a puller that stops pulling — full,
    /// stopped, a transfer under way — ends it; with several pulls in transit the next pull's wait starts at its match). On a timeout the puller counts it (<c>timeouts:list_pull</c>) and signals it;
    /// the pull goes on (KeepWaiting: a puller holds nothing to give back, and no item to send elsewhere).</para>
    /// </summary>
    public sealed class ListLink : IAdvertisingLink
    {
        public SimList List { get; }

        private readonly List<Element> origins = new List<Element>();
        private readonly Dictionary<Element, ListQuery> pullers = new Dictionary<Element, ListQuery>();
        private readonly List<Element> pullerOrder = new List<Element>();

        private readonly Dictionary<Item, ListEntry> entries = new Dictionary<Item, ListEntry>();
        private readonly Dictionary<Item, Element> reserved = new Dictionary<Item, Element>();   // item → puller
        private readonly Dictionary<Element, ListPull> pending = new Dictionary<Element, ListPull>();
        private readonly Dictionary<Item, Element> entryOwners = new Dictionary<Item, Element>();   // reserved item → origin
        private readonly Dictionary<Element, Resources.TransportMoves> transports = new Dictionary<Element, Resources.TransportMoves>();
        private readonly HashSet<Item> moving = new HashSet<Item>();   // a carrier is requested / on its way

        public ListLink(SimList list)
        {
            List = list ?? throw new System.ArgumentNullException(nameof(list));
        }

        /// <summary>Makes <paramref name="origin"/> push its items to the list (sets its output link).</summary>
        public void AddOrigin(Element origin)
        {
            if (!origins.Contains(origin)) origins.Add(origin);
            origin.SetOutput(this);
        }

        /// <summary>Makes <paramref name="origin"/> advertise its items in the list while its output stays its own (a storage
        /// publishing its stock and delivering through its output connection): an item a pull or a call reserves is sent
        /// on by the origin itself, which tells the link so (<see cref="Dispatch"/>); it does not leave through the list.</summary>
        public void AddPublisher(Element origin)
        {
            if (origin == null || origins.Contains(origin)) return;
            origins.Add(origin);
            origin.Resumed += PublisherResumed;
            origin.ItemEntered += PublisherEntered;
        }

        // A pull matched while the publisher was stopped waited for its hand-over (SendFromHolder); a publisher never sends
        // to the list, which would ask again (SendItem): ask when it resumes.
        private void PublisherResumed(Element origin, StopToken token) => ResendReserved(origin);

        // A dispatched item came back into its publisher without reaching its puller (routed elsewhere and returned): the
        // place promised there is given back, so the puller is not left waiting for it.
        private void PublisherEntered(Element origin, Item item)
        {
            Element puller = DispatchedTo(item);
            if (puller != null) DispatchedEntered(puller, item);
        }

        /// <summary>True when <paramref name="element"/> pushes or publishes its items here.</summary>
        public bool HasOrigin(Element element) => element != null && origins.Contains(element);

        // ── items a publisher sent on by its own output: reserved for their puller until they enter it ──
        private Dictionary<Item, Element> dispatched;
        private HashSet<Element> watched;

        /// <summary>
        /// A publisher (<see cref="AddPublisher"/>) sends the reserved <paramref name="item"/> on by its own output: the item
        /// leaves the list and its reservation becomes a pull under way — the place promised at its puller is kept, and the
        /// puller's pulls under way count it (<see cref="PullsUnderWay"/>) — until the item enters the puller, by whatever
        /// link brings it there. Returns the puller (null: the item was not reserved, nothing changes).
        /// </summary>
        public Element Dispatch(Item item)
        {
            if (item == null || !reserved.TryGetValue(item, out Element puller)) return null;
            reserved.Remove(item);
            entryOwners.Remove(item);
            entries.Remove(item);
            moving.Remove(item);
            (dispatched ?? (dispatched = new Dictionary<Item, Element>()))[item] = puller;
            if ((watched ?? (watched = new HashSet<Element>())).Add(puller)) puller.ItemEntered += DispatchedEntered;
            return puller;
        }

        /// <summary>The puller a dispatched item (<see cref="Dispatch"/>) is on its way to, or null.</summary>
        public Element DispatchedTo(Item item)
            => item != null && dispatched != null && dispatched.TryGetValue(item, out Element puller) ? puller : null;

        // a dispatched item entered its puller: its pull is done, its place no longer promised
        private void DispatchedEntered(Element puller, Item item)
        {
            if (dispatched == null || item == null || !dispatched.TryGetValue(item, out Element to) || to != puller) return;
            dispatched.Remove(item);
            puller.ReleaseRoom(item, this);
            if (pullers.ContainsKey(puller)) RequestPullLater(puller);   // the next pull may go (after this entry, not inside it)
        }

        /// <summary>Makes <paramref name="puller"/> pull from the list with <paramref name="query"/> (sets its input link).</summary>
        public void AddPuller(Element puller, ListQuery query = null)
        {
            if (!pullers.ContainsKey(puller)) pullerOrder.Add(puller);
            pullers[puller] = PullQuery(puller, query ?? ListQuery.All);
            puller.SetInput(this);
        }

        // The puller's query with the test of what it can take now (read live at each match): built once per puller, not
        // at every pull request. Only entries the puller can take now: its availability
        // (e.g. a combiner port accepts components only while a main item is being assembled) and its input strategy
        // with the origin, and a place not promised to another load on its way.
        private ListQuery PullQuery(Element puller, ListQuery query)
            => query.Where(e => e.Item != null && e.Owner != null && !e.Owner.IsOutputBlocked && !puller.IsInputBlocked
                                && puller.CheckAvailability(e.Item) && puller.ValidateInput(e.Item, e.Owner)
                                && (puller.RoomPromised == 0 || puller.HasRoomBeyondPromises(this)));

        /// <summary>Registers the pullers' first pulls (after the elements' Start).</summary>
        public void Start()
        {
            foreach (var p in pullerOrder) RequestPull(p);
        }

        // ── max wait of the pullers ──
        private Dictionary<Element, WaitLimit> pullLimits;
        private Dictionary<Element, WaitTimer> pullTimers;

        /// <summary>The max wait of <paramref name="puller"/>'s pulls (null = none). Only KeepWaiting: the timeout is counted
        /// and signalled, the pull goes on.</summary>
        public void SetPullLimit(Element puller, WaitLimit limit)
        {
            if (puller == null) return;
            if (limit != null && limit.OnTimeout != TimeoutAction.KeepWaiting)
                throw new System.ArgumentException($"'{puller.Name}': a list pull's max wait can only keep waiting (it holds nothing to give " +
                                                   $"back and no item to send elsewhere), not {limit.OnTimeout}.");
            if (pullLimits == null) pullLimits = new Dictionary<Element, WaitLimit>();
            puller.TimeoutListenersSwitched -= WatchPullTimer;
            if (limit == null) { pullLimits.Remove(puller); return; }
            pullLimits[puller] = limit;
            puller.TimeoutListenersSwitched += WatchPullTimer;
        }

        // ── calls: entries chosen for a puller by someone else (a station calling the container its lines need) ──
        private HashSet<Element> callOnly;

        /// <summary>Makes <paramref name="puller"/> receive only what is called for it (<see cref="Call"/>): it registers no
        /// pull of its own. <see cref="CallerRoom"/> tells when it has room again.</summary>
        public void SetCallOnly(Element puller)
        {
            if (puller != null) (callOnly ?? (callOnly = new HashSet<Element>())).Add(puller);
        }

        /// <summary>A call-only puller has room again (its input was notified): a caller may call now.</summary>
        public event Action<Element> CallerRoom;

        /// <summary>An item was listed and no pending pull took it: a caller that found nothing to call may call now (a
        /// container back in its storage).</summary>
        public event Action<Item> Listed;

        /// <summary>
        /// Reserves for <paramref name="puller"/> the best listed entry <paramref name="match"/> accepts — the highest
        /// <paramref name="score"/>, then the highest <paramref name="tieBreak"/>, then the list's order — as a pull of it would (its place promised at the puller, the
        /// origin hands it over: a storage retrieves it, a carrier brings it). Nothing is reserved when no entry matches
        /// or the puller has no room now (null; else the item reserved). The entries of a stopped origin are not candidates.
        /// <para><paramref name="beyondRoom"/>: the caller bounds what it has on its way itself (a station's
        /// <c>callAhead</c>), so a call does not need a free place at the puller now — the item's carrier arrives and waits,
        /// held under its load, until the puller has room (carriers waiting at one puller deliver in their arrival order).
        /// The place is still promised: no pull of another link takes it.</para>
        /// </summary>
        public Item Call(Element puller, Func<ListEntry, bool> match, Func<ListEntry, double> score, Func<ListEntry, double> tieBreak = null,
                         bool beyondRoom = false)
        {
            if (puller == null || match == null || puller.IsInputBlocked) return null;
            if (!beyondRoom)
            {
                if (puller.GetFreeCapacity() <= 0) return null;
                if (puller.RoomPromised > 0 && !puller.HasRoomBeyondPromises(this)) return null;
            }
            ListEntry best = null;
            double bestScore = double.NegativeInfinity, bestTie = double.NegativeInfinity;
            foreach (var e in List.Ordered())
            {
                if (e.Item == null || e.Owner == null || e.Owner.IsOutputBlocked || !match(e)) continue;
                if (!puller.CheckAvailability(e.Item) || !puller.ValidateInput(e.Item, e.Owner)) continue;
                double s = score != null ? score(e) : 0, t = tieBreak != null ? tieBreak(e) : 0;
                if (double.IsNaN(s)) s = double.NegativeInfinity;
                if (double.IsNaN(t)) t = double.NegativeInfinity;
                if (best == null || s > bestScore || (s == bestScore && t > bestTie)) { best = e; bestScore = s; bestTie = t; }
            }
            if (best == null || !List.Take(best)) return null;
            Matched(puller, best);
            return best.Item;
        }

        // ── pulls under way per puller ──
        private Dictionary<Element, int> inTransitLimits;

        /// <summary>How many of <paramref name="puller"/>'s pulls may be under way at once (matched, the item not arrived
        /// yet); ≤ 1 = one (the default): the next pull waits for the item to arrive. Each pull under way holds a place at
        /// the puller (its room promised), so it never pulls more than it has room for.</summary>
        public void SetPullsInTransit(Element puller, int count)
        {
            if (puller == null) return;
            if (count <= 1) { inTransitLimits?.Remove(puller); return; }
            (inTransitLimits ?? (inTransitLimits = new Dictionary<Element, int>()))[puller] = count;
        }

        /// <summary>The pulls under way at once allowed to <paramref name="puller"/> (1 unless set).</summary>
        public int PullsInTransit(Element puller)
            => puller != null && inTransitLimits != null && inTransitLimits.TryGetValue(puller, out int n) ? n : 1;

        /// <summary>The pulls of <paramref name="puller"/> under way now (items reserved for it, or dispatched to it by a
        /// publisher, not arrived).</summary>
        public int PullsUnderWay(Element puller)
        {
            int n = 0;
            foreach (var p in reserved.Values) if (p == puller) n++;
            if (dispatched != null) foreach (var p in dispatched.Values) if (p == puller) n++;
            return n;
        }

        // A pull is registered (or not): the puller's wait starts if none runs, or ends when it does not pull any more.
        private void PullWaitCheck(Element puller)
        {
            if (!pullLimits.TryGetValue(puller, out var limit)) return;
            if (!pending.ContainsKey(puller)) { PullWaitEnds(puller); return; }
            if (pullTimers != null && pullTimers.ContainsKey(puller)) return;
            var t = WaitTimer.Start(puller.GetSimClock(), limit, null, puller, puller, PullTimedOut);
            if (t == null) return;
            (pullTimers ?? (pullTimers = new Dictionary<Element, WaitTimer>()))[puller] = t;
            WatchPullTimer(puller);
        }

        // It only counts the wait: a run that ends when nothing is left does not wait for it, unless a reaction would hear it.
        private void WatchPullTimer(Element puller)
        {
            if (pullTimers != null && pullTimers.TryGetValue(puller, out var t)) t.Handle.SetBackground(!puller.HasTimeoutListeners);
        }

        private void PullWaitEnds(Element puller)
        {
            if (pullTimers == null || !pullTimers.TryGetValue(puller, out var t)) return;
            t.Cancel();
            pullTimers.Remove(puller);
        }

        private void PullTimedOut(WaitTimer t)
        {
            var puller = (Element)t.Token;
            if (pullTimers == null || !pullTimers.TryGetValue(puller, out var mine) || mine != t) return;
            pullTimers.Remove(puller);
            puller.RecordTimeout(WaitKind.ListPull, null, puller.GetSimClock().GetSimulationTime() - t.Started, TimeoutAction.KeepWaiting);
        }

        /// <summary>Forgets advertised items, reservations and pending pulls (new run; the list itself is reset by its owner).</summary>
        public void Reset()
        {
            if (pullTimers != null) { foreach (var t in pullTimers.Values) t.Cancel(); pullTimers.Clear(); }
            foreach (var pull in pending.Values) pull.Cancel();
            foreach (var kv in reserved) kv.Value.ForgetPromise(kv.Key);
            if (dispatched != null) { foreach (var kv in dispatched) kv.Value.ForgetPromise(kv.Key); dispatched.Clear(); }
            pending.Clear(); entries.Clear(); reserved.Clear(); entryOwners.Clear();
            foreach (var m in transports.Values) m.Reset();
            moving.Clear();
        }

        /// <summary>The moves by carriers of the items pulled from it.</summary>
        internal IEnumerable<Resources.TransportMoves> Moves => transports.Values;

        /// <summary>The items <paramref name="origin"/> hands to the pullers are carried by <paramref name="transport"/>; returns the moves (to set their load / travel / unload times).</summary>
        public Resources.TransportMoves SetTransport(Element origin, Resources.StationResources transport)
        {
            var moves = new Resources.TransportMoves(origin, transport);
            transports[origin] = moves;
            return moves;
        }

        // ── origin side ──────────────────────────────────────────────────────

        public bool SendItem(Item theItem, Element source)
        {
            if (reserved.TryGetValue(theItem, out Element puller))
                return transports.TryGetValue(source, out var moves) ? TransferCarried(theItem, source, puller, moves)
                                                                     : Transfer(theItem, source, puller);

            ResendReserved(source);                     // e.g. after the origin resumed from a stop
            if (entries.ContainsKey(theItem))
            {
                // Already advertised: the origin is retrying (it resumed, or was asked to offer again).
                // Its entries may be matchable now, which pending pulls would not notice by themselves.
                RefreshPulls();
                return false;
            }
            var listed = List.PushItem(theItem, source);   // null: a pending pull matched it at once
            entries[theItem] = listed;
            if (listed != null) Listed?.Invoke(theItem);
            return false;                               // the item stays in its origin until pulled
        }

        /// <summary>
        /// Advertises an item an origin holds behind the one it offers (e.g. the rest of a queue), without
        /// trying to send it. Idempotent: an item already listed is left as it is.
        /// </summary>
        public void Advertise(Item item, Element origin)
        {
            if (item == null || entries.ContainsKey(item) || reserved.ContainsKey(item)) return;
            var listed = List.PushItem(item, origin);
            entries[item] = listed;
            if (listed != null) Listed?.Invoke(item);
        }

        /// <summary>The puller an item is reserved for (a pull matched it, the hand-over is under way), or null. An origin
        /// whose hand-over takes time (a storage publishing its stock: the item is retrieved and carried to the puller's
        /// location first) uses it to know where the item goes.</summary>
        public Element ReservedFor(Item item)
            => item != null && reserved.TryGetValue(item, out Element puller) ? puller : null;

        /// <summary>Withdraws an advertised (not reserved) item from the list, e.g. it left its origin by another path.
        /// False when it was not listed or is reserved.</summary>
        public bool Withdraw(Item item)
        {
            if (item == null || reserved.ContainsKey(item) || !entries.TryGetValue(item, out ListEntry entry)) return false;
            entries.Remove(item);
            if (entry != null) List.Remove(entry);
            return true;
        }

        // Re-registers every pending pull so the entries already listed are evaluated again.
        private bool refreshing;
        private void RefreshPulls()
        {
            if (refreshing) return;
            refreshing = true;
            try
            {
                foreach (var p in pullerOrder)
                {
                    if (!pending.TryGetValue(p, out ListPull old)) continue;
                    pending.Remove(p);
                    old.Cancel();
                    RequestPull(p);
                }
            }
            finally { refreshing = false; }
        }

        // Reserved items of an origin whose send had to wait (its output was blocked): try them again.
        private void ResendReserved(Element source)
        {
            if (source.IsOutputBlocked) return;
            foreach (var kv in reserved)
                if (entryOwners.TryGetValue(kv.Key, out Element owner) && owner == source && !moving.Contains(kv.Key))   // a carrier is on its way: nothing to resend
                {
                    Item item = kv.Key;
                    source.GetSimClock().Schedule(() => SendFromHolder(source, item), 0);
                }
        }

        private bool Transfer(Item item, Element source, Element puller)
        {
            if (source.IsOutputBlocked) return false;   // keeps the reservation; resent when the origin resumes

            // The item leaves the list before the hand-over: a puller that also pushes to this list offers it again
            // while receiving it, and that offer must find it unlisted (it recursed or was lost).
            Forget(item);
            bool received = false;
            if (!puller.IsInputBlocked && puller.CheckAvailability(item) && puller.ValidateInput(item, source))
            {
                source.EnterSend();
                try { received = ItemHandOver.Receive(source, puller, item); }   // exit / entry labels first
                finally { source.ExitSend(); }
            }

            if (!received)
            {
                // The puller cannot take it any more: advertise it again, the puller asks again later.
                SendItem(item, source);
                RequestPullLater(puller);
                return false;
            }

            source.StatsCollector.OnExit(item);
            puller.StatsCollector.OnEntry(item);
            RequestPull(puller);   // the puller may have more room
            return true;
        }

        // Ask again after this event (an immediate retry could match the same entry forever).
        // In its own method: a closure that captures a parameter is allocated at every call, used or not.
        private void RequestPullLater(Element puller) => puller.GetSimClock().Schedule(() => RequestPull(puller), 0);

        // A reserved item of a holder that carries its items: request a carrier; the item leaves the holder when loaded.
        private bool TransferCarried(Item item, Element source, Element puller, Resources.TransportMoves moves)
        {
            if (moves.TakeLoading(item))
            {
                ItemHandOver.Exit(source, item);
                source.StatsCollector.OnExit(item);   // loaded: it left the holder (the reservation stays until delivered)
                return true;
            }
            if (moving.Contains(item) || source.IsOutputBlocked) return false;
            moving.Add(item);
            RequestCarrier(item, source, puller, moves);
            return false;                             // stays in the holder until the carrier loads it
        }

        // In its own method: a closure that captures a parameter is allocated at every call, used or not.
        private void RequestCarrier(Item item, Element source, Element puller, Resources.TransportMoves moves)
            => moves.Request(item, puller, (it, dest) => DeliverCarried(it, source, dest));

        // The carrier unloaded at the puller: it enters (false = it cannot take it now, the carrier waits).
        private bool DeliverCarried(Item item, Element origin, Element puller)
        {
            if (puller.IsInputBlocked || !puller.CheckAvailability(item) || !puller.ValidateInput(item, origin)) return false;
            // As in Transfer: unlisted before it enters, in case the puller pushes it back to this list.
            entries.TryGetValue(item, out ListEntry entry);
            Forget(item);
            if (!ItemHandOver.Receive(null, puller, item))
            {
                reserved[item] = puller; entryOwners[item] = origin; entries[item] = entry; moving.Add(item);   // the carrier waits
                puller.PromiseRoom(item);
                return false;
            }
            puller.StatsCollector.OnEntry(item);
            RequestPull(puller);   // the puller may have more room
            return true;
        }

        // The item is no longer listed, reserved or being carried.
        private void Forget(Item item)
        {
            if (reserved.TryGetValue(item, out Element puller)) puller.ReleaseRoom(item, this);
            reserved.Remove(item);
            entryOwners.Remove(item);
            entries.Remove(item);
            moving.Remove(item);
        }

        // ── puller side ──────────────────────────────────────────────────────

        /// <summary>
        /// A puller has room or changed state: its pull is registered again, so the entries already in the
        /// list are re-evaluated against what it can accept now (a pending pull is only matched by new pushes).
        /// </summary>
        public bool NotifyAvailable(Element source)
        {
            if (!pullers.ContainsKey(source)) return false;
            foreach (var moves in transports.Values)
            {
                bool? delivered = moves.DeliverWaiting(source);   // a carrier waiting at this puller delivers first
                if (delivered.HasValue) return delivered.Value;
            }
            if (callOnly != null && callOnly.Contains(source)) { CallerRoom?.Invoke(source); return false; }
            if (pending.TryGetValue(source, out ListPull old))
            {
                pending.Remove(source);
                old.Cancel();
            }
            RequestPull(source);
            return false;   // transfers happen through the origin, never synchronously here
        }

        private void RequestPull(Element puller)
        {
            RequestPullNow(puller);
            if (pullLimits != null) PullWaitCheck(puller);   // its max wait starts, goes on or ends
        }

        private void RequestPullNow(Element puller)
        {
            if (pending.ContainsKey(puller) || puller.IsInputBlocked || puller.GetFreeCapacity() == 0) return;
            if (callOnly != null && callOnly.Contains(puller)) return;   // it receives what is called for it
            if (inTransitLimits == null)
            {
                foreach (var p in reserved.Values) if (p == puller) return;   // a transfer to it is already under way
                if (dispatched != null) foreach (var p in dispatched.Values) if (p == puller) return;   // or a publisher's item
            }
            else if (PullsUnderWay(puller) >= PullsInTransit(puller)) return;   // as many under way as it may have
            if (puller.RoomPromised > 0 && !puller.HasRoomBeyondPromises(this)) return;   // its room is promised
            Pull(puller);
        }

        // The pull itself, once it is due.
        // In its own method: a closure that captures a parameter is allocated at every call, used or not.
        private void Pull(Element puller)
        {
            ListPull pull = null;
            pull = List.Pull(pullers[puller], entry =>
            {
                if (pull != null) pending.Remove(puller);
                Matched(puller, entry);
            });
            if (pull != null) pending[puller] = pull;
        }

        private void Matched(Element puller, ListEntry entry)
        {
            Item item = entry.Item;
            Element owner = entry.Owner;
            if (pullTimers != null) PullWaitEnds(puller);   // an entry matched: its wait ended
            reserved[item] = puller;
            entryOwners[item] = owner;
            puller.PromiseRoom(item);                   // its place at the puller, until it enters
            // The origin hands over this very item (it may not be its first), after the current event.
            owner.GetSimClock().Schedule(() => SendFromHolder(owner, item), 0);
            // a puller allowed several pulls under way asks for the next one now (after this event: not inside the match)
            if (inTransitLimits != null && inTransitLimits.ContainsKey(puller)) RequestPullLater(puller);
        }

        private void SendFromHolder(Element owner, Item item)
        {
            if (!reserved.ContainsKey(item) || owner.IsOutputBlocked || moving.Contains(item)) return;   // done already / waits for resume / being carried
            // Elements holding one outgoing item use the default (false): they offer it again on Unblock.
            if (!owner.SendHeldItem(item)) owner.NotifyUnblock();
        }

    }
}
