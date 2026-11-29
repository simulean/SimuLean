using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>When the carrier of an element's items is released (its <c>transportBy.release</c>).</summary>
    public enum TransportRelease
    {
        /// <summary>At the delivery into the next element (the default).</summary>
        AtDelivery = 0,
        /// <summary>The carrier stays with its load: when the next element carries its items on with the same team, the
        /// carrier delivers the item and stays, HELD, while the item is there, then carries it on itself — no new request,
        /// no empty trip. It is released when the item leaves for an element that does not carry it on with that team
        /// (delivered there as at <see cref="AtDelivery"/>), or leaves by another way (taken off where it is).</summary>
        WhenItemLeaves = 1,
    }

    /// <summary>
    /// A carrier kept with the item it delivered (<see cref="TransportRelease.WhenItemLeaves"/>): the item is in an element
    /// for the item flow (<see cref="At"/>), and still on the carrier (<see cref="TaskExecutor.Carried"/>), which stays in
    /// its transport task, HELD, until the item moves on. Views draw the item on its carrier while it is held.
    /// </summary>
    public sealed class CarrierHold
    {
        private Action<TaskSequence> next;
        private bool waiting;

        internal CarrierHold(Item item, TaskExecutor carrier) { Item = item; Carrier = carrier; }

        /// <summary>The load.</summary>
        public Item Item { get; }

        /// <summary>The member under it.</summary>
        public TaskExecutor Carrier { get; }

        /// <summary>The element the item is in now (null while the carrier is moving it, or waits to deliver it).</summary>
        public Element At { get; internal set; }

        /// <summary>When the item was last delivered with its carrier kept (NaN before).</summary>
        public double Since { get; internal set; } = double.NaN;

        /// <summary>Elements it was delivered to with its carrier kept (one per place of the chain).</summary>
        public int Places { get; internal set; }

        internal bool Announced;   // Started raised (the first delivery went through)

        /// <summary>The carrier's hold step: false (and waiting) until what it does next is known.</summary>
        internal bool Ready()
        {
            if (next != null) return true;
            waiting = true;
            return false;
        }

        /// <summary>What the carrier does next (carry the item on, or leave it): it goes on now if it is waiting.</summary>
        internal void Then(Action<TaskSequence> steps)
        {
            next = steps;
            if (!waiting) return;   // still delivering (the item moved on during its own delivery): its hold step passes
            waiting = false;
            Carrier.Continue();
        }

        /// <summary>The carrier's expansion step after the hold: the steps decided.</summary>
        internal void RunNext(TaskSequence task)
        {
            var steps = next;
            next = null;
            steps?.Invoke(task);
        }

        // The item went on without its carrier: taken off where it is (no time); the carrier's task then ends.
        internal void LeaveLoad(TaskSequence task) => task.Unload(Item, Zero);
        private static readonly Func<double> Zero = () => 0;

        public override string ToString() => $"{Carrier?.Name} holds item {Item?.GetId()} at {At?.Name ?? "(moving)"}";
    }

    /// <summary>
    /// The carriers of one team kept with their loads (<see cref="ResourceDispatcher.Holds"/>), by item and by member. A
    /// hold starts when the carrier first delivers the item with its load kept, and ends when it delivers the item to an
    /// element that does not carry it on (it carries it there still held, <see cref="CarrierHold.At"/> null), or when the
    /// item leaves the element it is in by another way (watched through <see cref="Element.ItemExited"/>, the link layer's exit — an item
    /// handed to an outbound port of that element, e.g. an empty container to a separator's <c>empties</c>, keeps its
    /// carrier: it is still there). Read-only for everyone but the transport moves.
    /// </summary>
    public sealed class CarrierHolds
    {
        private readonly Dictionary<Item, CarrierHold> byItem = new Dictionary<Item, CarrierHold>();
        private readonly Dictionary<TaskExecutor, CarrierHold> byCarrier = new Dictionary<TaskExecutor, CarrierHold>();
        private readonly HashSet<Element> watched = new HashSet<Element>();
        private readonly Action<Element, Item> onExited;

        public CarrierHolds() { onExited = OnExited; }

        /// <summary>Carriers kept with their loads now.</summary>
        public int Count => byItem.Count;

        /// <summary>The hold of <paramref name="item"/> (null: no carrier kept with it).</summary>
        public CarrierHold Of(Item item) => item != null && byItem.TryGetValue(item, out var h) ? h : null;

        /// <summary>The hold of <paramref name="carrier"/> (null: it holds no load).</summary>
        public CarrierHold HeldBy(TaskExecutor carrier) => carrier != null && byCarrier.TryGetValue(carrier, out var h) ? h : null;

        /// <summary>Every hold now (no order).</summary>
        public IEnumerable<CarrierHold> All => byItem.Values;

        /// <summary>A carrier starts / stops being kept with its load (views).</summary>
        public event Action<CarrierHold> Started, Ended;

        /// <summary>Registers a carrier about to deliver with its load kept (the destination may send the item on while it
        /// receives it); <see cref="Delivered"/> or <see cref="Withdraw"/> follows.</summary>
        internal CarrierHold Begin(Item item, TaskExecutor carrier)
        {
            var h = new CarrierHold(item, carrier);
            byItem[item] = h;
            byCarrier[carrier] = h;
            return h;
        }

        /// <summary>The item is in the element now: the hold has started (once), unless it already ended meanwhile.</summary>
        internal void Delivered(CarrierHold h, double now)
        {
            if (!IsCurrent(h)) return;
            h.Since = now;
            h.Places++;
            if (h.Announced) return;
            h.Announced = true;
            Started?.Invoke(h);
        }

        /// <summary>The first delivery was refused: no hold yet (the carrier waits with its load as any carrier does).</summary>
        internal void Withdraw(CarrierHold h)
        {
            if (!IsCurrent(h) || h.Announced) return;
            byItem.Remove(h.Item);
            byCarrier.Remove(h.Carrier);
        }

        private bool IsCurrent(CarrierHold h) => h != null && byItem.TryGetValue(h.Item, out var current) && current == h;

        /// <summary>The item is in <paramref name="element"/> now (null: on its way); its exits from there are watched.</summary>
        internal void Place(CarrierHold h, Element element)
        {
            h.At = element;
            if (element != null && watched.Add(element)) element.ItemExited += onExited;
        }

        /// <summary>The hold of <paramref name="item"/> when it is in <paramref name="element"/> (null otherwise).</summary>
        internal CarrierHold HeldIn(Item item, Element element)
        {
            var h = Of(item);
            return h != null && h.At == element && element != null ? h : null;
        }

        internal void End(CarrierHold h)
        {
            if (!IsCurrent(h)) return;
            byItem.Remove(h.Item);
            byCarrier.Remove(h.Carrier);
            h.At = null;
            if (h.Announced) Ended?.Invoke(h);
        }

        /// <summary>A new run: no holds (the elements stay watched; the handler finds nothing).</summary>
        internal void Clear()
        {
            byItem.Clear();
            byCarrier.Clear();
        }

        // The item left the element it was held in, not by its carrier's move (that move set At to null first).
        private void OnExited(Element element, Item item)
        {
            var h = HeldIn(item, element);
            if (h == null) return;
            if (element is IPortedElement ported)
            {
                // handed to one of the element's outbound ports (a DirectLink puts it there before recording the exit): it
                // is still at the element, and the port's output may carry it on
                var ports = ported.Ports;
                for (int i = 0; i < ports.Count; i++)
                    if (ports[i].Value is OutboundPort port && Waits(port, item)) { Place(h, port); return; }
            }
            End(h);
            h.Then(h.LeaveLoad);
        }

        private static bool Waits(OutboundPort port, Item item)
        {
            foreach (var x in port.Pending) if (x == item) return true;
            return false;
        }
    }
}
