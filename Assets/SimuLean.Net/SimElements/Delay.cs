using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// An activity where every item that enters waits its own delay, drawn when it
    /// enters (an expression reads the item, e.g. <c>t_test</c>), all at once — a patient at home, three months
    /// on a therapy, a curing time, a transit. Its cost does not depend on how many items wait (a <see cref="MultiServer"/>
    /// with a huge capacity was the workaround). No limit by default; a <see cref="Capacity"/> bounds the items it holds
    /// (in their delay or waiting to leave) — a tank with a fixed number of hangers, an oven of so many places — and a
    /// freed place asks upstream, as a queue's. The delays are work of the element (<see cref="Element.ScheduleWork"/>):
    /// an Immediate stop pauses them. An item whose delay is over and that cannot leave waits, in the order they finished,
    /// until the output frees (state BLOCKED when nothing else is running).
    /// <para>With <see cref="Element.ReserveExit"/> an item's delay starts only when a place at its next destination can be
    /// reserved (a swap into a station place that starts only once the place is free): until then the item waits at the
    /// start of its delay (progress 0, state BLOCKED when nothing else is running), its delay drawn when it entered; the
    /// waiting items start oldest first, each as soon as its own place can be reserved.</para>
    /// </summary>
    public class Delay : Element
    {
        private readonly IRandomSampler delay;

        /// <summary>Items held at once (in their delay or waiting to leave); 0 or less = no limit.</summary>
        public int Capacity { get; }

        // Items in their delay, each with its pending work; finished items that could not leave, oldest first.
        private readonly Dictionary<Item, WorkHandle> running = new Dictionary<Item, WorkHandle>();
        private readonly LinkedList<Item> finished = new LinkedList<Item>();
        private readonly Dictionary<Item, LinkedListNode<Item>> finishedNodes = new Dictionary<Item, LinkedListNode<Item>>();
        // ReserveExit: items waiting for a place downstream before their delay (oldest first), each with its drawn delay
        private readonly List<KeyValuePair<Item, double>> awaitingExit = new List<KeyValuePair<Item, double>>();
        private readonly HashSet<Item> awaitingSet = new HashSet<Item>();

        /// <param name="delay">The delay of each item (expressions read the item and the element).</param>
        /// <param name="vElement">The view (null = headless).</param>
        /// <param name="capacity">Items held at once; 0 = no limit.</param>
        public Delay(IRandomSampler delay, string name, SimClock clock, InputStrategy inputStrategy = null, IVElement vElement = null,
                     int capacity = 0)
            : base(name, clock, vElement)
        {
            this.delay = delay ?? throw new ArgumentNullException(nameof(delay));
            this.inputStrategy = inputStrategy;
            Capacity = Math.Max(0, capacity);
        }

        public override void Start()
        {
            running.Clear();
            finished.Clear();
            finishedNodes.Clear();
            awaitingExit.Clear();
            awaitingSet.Clear();
            base.Start();
            ForgetExitReservations();
        }

        /// <summary>Items held: waiting for a place downstream (<see cref="Element.ReserveExit"/>), in their delay, finished and
        /// waiting to leave.</summary>
        public override int GetQueueLength() => awaitingExit.Count + running.Count + finished.Count;

        /// <summary>The free places; unbounded (negative), as a sink, without a capacity.</summary>
        public override int GetFreeCapacity() => Capacity > 0 ? Math.Max(0, Capacity - GetQueueLength()) : -1;

        // room; the admission (input strategy) is checked by the link
        public override bool CheckAvailability(Item theItem) => Capacity <= 0 || GetQueueLength() < Capacity;

        /// <summary>It never lacks room for an item (no limit of places): without a capacity.</summary>
        public override bool AlwaysHasRoom => Capacity <= 0;

        // a place freed: upstream may send (without a capacity nothing ever waits for room)
        private void PlaceFreed()
        {
            if (Capacity > 0) NotifyInput();
        }

        /// <summary>Items waiting for a place downstream before their delay (oldest first), in their delay (any order), then
        /// the finished ones waiting to leave (oldest first).</summary>
        public IEnumerable<Item> Items
        {
            get
            {
                foreach (var kv in awaitingExit) yield return kv.Key;
                foreach (var it in running.Keys) yield return it;
                foreach (var it in finished) yield return it;
            }
        }

        /// <summary>Items still in their delay.</summary>
        public int RunningCount => running.Count;

        /// <summary>Items waiting for a place downstream before their delay starts (<see cref="Element.ReserveExit"/>).</summary>
        public int AwaitingExitCount => awaitingExit.Count;

        /// <summary>
        /// How far <paramref name="item"/> is through its delay at <paramref name="now"/>: 0 … 1 while in its delay (a paused
        /// delay keeps its fraction; 0 while it waits for a place downstream, <see cref="Element.ReserveExit"/>), 1 once
        /// finished and waiting to leave, −1 when the item is not held here. Read only: a view draws the items along their
        /// stay with it.
        /// </summary>
        public double Progress(Item item, double now)
        {
            if (item == null) return -1;
            if (awaitingSet.Contains(item)) return 0;
            if (running.TryGetValue(item, out var work))
            {
                if (!(work.Duration > 0)) return 1;
                double left = work.IsPaused ? work.RemainingWhenPaused : work.DueTime - now;
                return Math.Max(0.0, Math.Min(1.0, 1.0 - left / work.Duration));
            }
            return finishedNodes.ContainsKey(item) ? 1 : -1;
        }

        /// <summary>Its items' delays are drawn at entry: an entry's <c>signal.stay</c> is the delay.</summary>
        public override bool KnowsStay => true;

        /// <summary>What is left of the item's delay (a paused delay: its remaining time); 0 once finished and waiting to
        /// leave; NaN when the item is not held here or waits for a place downstream (its stay is not known yet).</summary>
        public override double KnownStay(Item item)
        {
            if (item == null) return double.NaN;
            if (running.TryGetValue(item, out var work)) return work.GetRemaining(simClock.GetSimulationTime());
            return finishedNodes.ContainsKey(item) ? 0 : double.NaN;
        }

        public override bool Receive(Item theItem)
        {
            double d = SimuLean.Expressions.Samplers.Sample(delay, theItem, this);
            if (TryReserveExit(theItem)) Begin(theItem, d);
            else
            {
                awaitingExit.Add(new KeyValuePair<Item, double>(theItem, d));   // its delay starts once a place is reserved
                awaitingSet.Add(theItem);
            }
            vElement.LoadItem(theItem);   // held by now: the view lays it out by its place among the items and its progress
            UpdateState();
            return true;
        }

        private void Begin(Item item, double d) => running[item] = ScheduleWork(new DoneEvent(this, item), d);

        // the items waiting for a place downstream start, oldest first, each as soon as its own place can be reserved
        private bool RetryExits()
        {
            bool any = false;
            for (int i = 0; i < awaitingExit.Count;)
            {
                var kv = awaitingExit[i];
                if (!TryReserveExit(kv.Key)) { i++; continue; }
                awaitingExit.RemoveAt(i);
                awaitingSet.Remove(kv.Key);
                Begin(kv.Key, kv.Value);
                any = true;
            }
            if (any) UpdateState();
            return any;
        }

        private void Done(Item item)
        {
            running.Remove(item);
            RaiseItemReady(item);
            // in order: an item finishing while others wait to leave queues behind them
            bool offered = !HasItemToOffer();
            if (offered && SendOut(item))
            {
                vElement.ReportState("Exit");
                UpdateState();
                PlaceFreed();
                return;
            }
            finishedNodes[item] = finished.AddLast(item);
            if (finished.Count > 1 && GetOutput() is IAdvertisingLink list) list.Advertise(item, this);
            UpdateState();
            if (offered && !AwaitsCarrier(item)) RaiseItemBlocked(item);   // refused (not queued behind others, not waiting for its carrier)
            if (!offered) PrepareLine();
        }

        protected override IEnumerable<Item> LineToOffer()
        {
            foreach (Item it in finished) if (!AwaitsCarrier(it)) yield return it;
        }

        public override bool Unblock()
        {
            bool started = awaitingExit.Count > 0 && RetryExits();
            return SendFinished() || started;
        }

        private bool SendFinished()
        {
            if (finished.Count == 0) return false;
            if (OutputRequestsCarriers)
            {
                // Every finished item gets its own carrier, in order; one refused keeps the rest waiting.
                foreach (Item it in new List<Item>(finished))
                {
                    if (!finishedNodes.ContainsKey(it) || AwaitsCarrier(it)) continue;
                    if (SendHeldItem(it)) return true;
                    if (!finishedNodes.ContainsKey(it)) return true;   // loaded inside its own request
                    if (!AwaitsCarrier(it)) break;
                }
                UpdateState();
                return false;
            }
            Item head = finished.First.Value;
            if (!SendOut(head)) { UpdateState(); return false; }
            Take(head);
            vElement.ReportState("Exit");
            UpdateState();
            PlaceFreed();
            PrepareLine();   // another item is first now
            OfferNext(finished.First?.Value);
            return true;
        }

        // A finished item still to be offered (it leaves first); items waiting for their carrier were offered already.
        private bool HasItemToOffer()
        {
            if (!OutputRequestsCarriers) return finished.Count > 0;
            foreach (Item it in finished) if (!AwaitsCarrier(it)) return true;
            return false;
        }

        /// <summary>Hands over a specific finished item (pulled from a list), wherever it is in the waiting order.</summary>
        public override bool SendHeldItem(Item item)
        {
            if (item == null || !finishedNodes.ContainsKey(item) || !SendOut(item)) return false;
            Take(item);
            vElement.ReportState("Exit");
            UpdateState();
            PlaceFreed();
            return true;
        }

        private void Take(Item item)
        {
            if (finishedNodes.TryGetValue(item, out var node)) { finished.Remove(node); finishedNodes.Remove(item); }
        }

        private void UpdateState()
            => SetState(running.Count > 0 ? ElementState.PROCESSING
                        : finished.Count > 0 || awaitingExit.Count > 0 ? ElementState.BLOCKED : ElementState.IDLE);

        private sealed class DoneEvent : IEvent
        {
            private readonly Delay owner;
            private readonly Item item;
            public DoneEvent(Delay owner, Item item) { this.owner = owner; this.item = item; }
            void IEvent.Execute() => owner.Done(item);
        }
    }
}
