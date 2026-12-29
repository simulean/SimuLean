using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Entry preparation: a station that secures its resources before it takes an item (a Multi-Server's
    /// <c>processBy.acquireBeforeEntry</c>) is told of the items that wait for it — the one a link could not hand over and
    /// those behind it — and asks for one job's resources for each, as far as it has free places. The people who come wait
    /// there HELD, so they are asked only for items that can use them: an item behind others asks only where all of those
    /// could enter too, and what turns out not to be needed is given back.
    /// </summary>
    public abstract partial class Element
    {
        // ── the station ──

        /// <summary>True when the element secures resources before it takes an item (a Multi-Server's
        /// <c>processBy.acquireBeforeEntry</c>): a link that cannot hand it an item tells it (<see cref="PrepareForEntry"/>).</summary>
        public virtual bool PreparesForEntry => false;

        /// <summary>Step 1 of entry preparation: a link could not hand <paramref name="theItem"/> over to this element.
        /// An element that prepares for entry and admits the item — its admission first — asks for its resources now and
        /// returns true, also when it asked for this item before; false when it does not admit it now, or its free places are
        /// all asked for already. The item is offered again when the resources are there. Never called from a state check:
        /// <see cref="CanAccept"/>, <c>CheckAvailability</c> and <see cref="GeneralLink.CouldTake"/> have no side effects.
        /// <paramref name="further"/>: the item waits behind another, or another station was its first choice — its resources
        /// are given back when it no longer needs them, while the others wait for the next item.</summary>
        public virtual bool PrepareForEntry(Item theItem, Element origin, bool further = false) => false;

        /// <summary>True when this element has asked for resources for <paramref name="item"/>, which waits to enter.</summary>
        public virtual bool IsPreparingFor(Item item) => false;

        /// <summary>The jobs whose resources this element asked for, there or not, that no item has entered with yet.</summary>
        internal virtual int EntryAsks => 0;

        /// <summary>Those asked for items waiting in <paramref name="origin"/>.</summary>
        internal virtual int EntryAsksFrom(Element origin) => 0;

        // the items on their way here that set off because this element took them then: with an entry preparation, each counts on
        // the resources of one job (a place reserved before the item was ready counts on none)
        private HashSet<Item> comingIn;
        internal int ComingIn => comingIn?.Count ?? 0;
        internal bool IsComingIn(Item item) => comingIn != null && comingIn.Contains(item);

        /// <summary>A link: <paramref name="item"/>, whose place here is promised, sets off as this element takes it now.</summary>
        internal void SetsOffFor(Item item) => (comingIn ??= new HashSet<Item>()).Add(item);

        /// <summary>The items waiting in <paramref name="origin"/> that can use what is asked for them are
        /// <paramref name="usable"/>: what is asked for its others is given back.</summary>
        internal virtual void KeepEntryAsks(Element origin, HashSet<Item> usable) { }

        /// <summary><paramref name="item"/> does not come here any more: what is asked for it is given back.</summary>
        internal virtual void DropEntryAsk(Item item) { }

        // ── the element the items wait in ──

        /// <summary>The items that wait here to leave, in the order they will: none can pass the one before it. Null = no more
        /// is known than the item it offers (or each item is offered by itself).</summary>
        protected virtual IEnumerable<Item> LineToOffer() => null;

        /// <summary>The order of <see cref="LineToOffer"/> may change while the items wait (a new one may go first).</summary>
        protected virtual bool LineReorders => false;

        /// <summary>How many items may leave now, whoever takes them (a gate's credits).</summary>
        protected virtual int MayLeave => int.MaxValue;

        /// <summary>The next stations that prepare for entry are told of the items waiting here, in order, as far as they have
        /// places. An item asks only where every item before it could enter as well: with resources secured where the first one
        /// cannot go, they would wait for an item that cannot pass it, and it maybe for them. Loads that wait for carriers ask only
        /// when they are offered: people held for one that still needs a carrier could be the ones the loaded carriers wait for.
        /// <paramref name="offered"/>: an item just offered, which may not be in the line yet; <paramref name="offeredTo"/>: the
        /// station a routing rule names for it.</summary>
        protected void PrepareLine(Item offered = null, Element offeredTo = null)
        {
            if (IsOutputBlocked) return;
            var next = ExitDestinations();
            if (next == null || !AnyPrepares(next)) return;
            var line = LineToOffer();
            if (line == null) return;

            bool asking = false;
            foreach (var d in next)
            {
                int free = d.GetFreeCapacity();
                if (d.PreparesForEntry && (free < 0 || free > d.EntryAsks)) asking = true;
            }
            if (OutputRequestsCarriers) asking = false;
            else if (!asking && !LineReorders) return;   // every place is asked for: nothing to add

            var destinations = next as List<Element> ?? new List<Element>(next);
            var rule = GetOutputStrategy() as IRuleRouting;
            var open = new List<Element>();         // where every item so far could enter
            foreach (var d in destinations) if (d.PreparesForEntry) open.Add(d);
            int unseen = AsksOf(next);
            var usable = new Dictionary<Element, HashSet<Item>>();   // per station, what is asked there and can go there
            foreach (var d in open)
            {
                usable[d] = new HashSet<Item>();
                if (offered != null && (offeredTo == null || offeredTo == d)) usable[d].Add(offered);
            }
            foreach (Item item in line)
            {
                if (rule != null)
                {
                    int r = item == offered && offeredTo != null ? destinations.IndexOf(offeredTo) : rule.Route(destinations, item, this);
                    Element to = r >= 0 && r < destinations.Count ? destinations[r] : PreparingFor(open, item);
                    if (to == null || !open.Contains(to)) break;
                    if (open.Count > 1) { open.Clear(); open.Add(to); }
                }
                if (PreparingFor(next, item) != null) unseen--;
                var at = PreparingFor(open, item);
                if (at != null) usable[at].Add(item);
                else if (asking)
                {
                    asking = false;
                    foreach (var d in open) if (d.PrepareForEntry(item, this, true)) { asking = true; usable[d].Add(item); break; }
                }
                if (rule == null) open.RemoveAll(d => !d.ValidateInput(item, this));
                if (open.Count == 0 || (!asking && unseen <= 0)) break;
            }
            foreach (var kv in usable) kv.Key.KeepEntryAsks(this, kv.Value);
        }

        private int AsksOf(IReadOnlyList<Element> destinations)
        {
            int n = 0;
            foreach (var d in destinations) n += d.EntryAsksFrom(this);
            return n;
        }

        private static bool AnyPrepares(IReadOnlyList<Element> destinations)
        {
            for (int i = 0; i < destinations.Count; i++) if (destinations[i].PreparesForEntry) return true;
            return false;
        }

        private static Element PreparingFor(IReadOnlyList<Element> destinations, Item item)
        {
            foreach (var d in destinations) if (d.IsPreparingFor(item)) return d;
            return null;
        }

        // ── the link ──

        /// <summary>A link could not hand <paramref name="theItem"/> over to any of <paramref name="destinations"/>: the one its
        /// routing rule names (a rule routing), else the first in order that prepares for entry and admits it, is told
        /// (<see cref="PrepareForEntry"/>) — one station, so an item has resources secured at one station only — and then of the
        /// items behind it (<see cref="PrepareLine"/>).</summary>
        internal static void OfferForEntry(List<Element> destinations, Item theItem, Element origin, IOutputStrategy routing)
        {
            if (!AnyPrepares(destinations)) return;
            if (PreparingFor(destinations, theItem) == null && origin.MayLeave <= origin.AsksOf(destinations)) return;
            origin.PrepareLine(theItem, PrepareOne(destinations, theItem, origin, routing));
        }

        // returns the station a routing rule names (null = no rule, or none now)
        private static Element PrepareOne(List<Element> destinations, Item theItem, Element origin, IOutputStrategy routing)
        {
            if (routing is IRuleRouting rule)
            {
                int r = rule.Route(destinations, theItem, origin);
                if (r < 0 || r >= destinations.Count) return null;
                destinations[r].PrepareForEntry(theItem, origin);
                foreach (var d in destinations) if (d != destinations[r]) d.DropEntryAsk(theItem);   // the rule named it before
                return destinations[r];
            }
            var at = PreparingFor(destinations, theItem);
            if (at != null && !at.IsInputBlocked) { at.PrepareForEntry(theItem, origin); return null; }   // it may wait elsewhere now
            bool further = false;
            foreach (var d in destinations)
            {
                if (!d.PreparesForEntry) continue;
                if (d.PrepareForEntry(theItem, origin, further)) return null;
                further |= d.EntryAsks > 0;
            }
            return null;
        }
    }
}
