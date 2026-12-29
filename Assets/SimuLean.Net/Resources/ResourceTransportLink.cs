using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>
    /// Output link of an element whose items are <b>carried by resources</b> (operators, vehicles) to the next
    /// elements — the "transport" use of a resource, next to "process". Abstract
    /// carriers take a transport time per move; <b>spatial</b> carriers (vehicles on the network) first travel
    /// empty to the origin's <see cref="Element.Location"/>, load, travel to the destination's location with their
    /// travel model (unless <see cref="TravelTime"/> is set) and unload.
    /// <list type="bullet">
    /// <item>When the origin offers an item, a destination with room is chosen (the origin's output strategy among
    /// the destinations that can take it, counting the items already on their way to each — over every link and carrier
    /// into it: the room is promised on the destination (<see cref="Element.PromiseRoom"/>), not per link), a transport
    /// request is made to the dispatcher and the origin keeps the item (refused send → BLOCKED, as with a full
    /// destination).</item>
    /// <item>When a resource is assigned it loads the item: the origin hands it over (<see cref="Element.SendHeldItem"/>)
    /// and the item leaves it (<c>OnExit</c>); it travels for the transport time, unloads and delivers it to the
    /// destination (<c>Receive</c>, <c>OnEntry</c>) — statistics stay link-driven. If the destination cannot take
    /// it then (another element filled it), the resource waits, HELD, until it can.</item>
    /// <item>Resources are released at the delivery (task type Transport) — or, with <see cref="Release"/>
    /// <see cref="TransportRelease.WhenItemLeaves"/>, the carrier stays with its load while it is in a next element that carries
    /// it on with the same team, and carries it on itself from there (no new request; <see cref="CarrierHolds"/>).</item>
    /// </list>
    /// </summary>
    public sealed class ResourceTransportLink : ILink
    {
        private readonly Element origin;
        private readonly List<Element> destinations = new List<Element>();
        private readonly Dictionary<Item, Element> onTheWay = new Dictionary<Item, Element>();   // item → its destination
        private readonly HashSet<Item> requested = new HashSet<Item>();
        private readonly TransportMoves moves;

        /// <summary>The moves of its items (requests, carriers, times).</summary>
        internal TransportMoves Moves => moves;
        private readonly List<Element> candidates = new List<Element>();                 // refilled on every choice
        private readonly OutputStrategyContext context = new OutputStrategyContext();

        public ResourceTransportLink(Element origin, StationResources transport)
        {
            this.origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Transport = transport ?? throw new ArgumentNullException(nameof(transport));
            moves = new TransportMoves(origin, transport) { CarriesOn = CarriesOn };
        }

        /// <summary>When its carriers are released: at the delivery (default) or kept with the item while it is in a next
        /// element that carries it on with the same team (<see cref="TransportRelease.WhenItemLeaves"/>; moves of one
        /// carrier).</summary>
        public TransportRelease Release { get => moves.Release; set => moves.Release = value; }

        private bool CarriesOn(Element destination) => CarriesOnWith(destination, Transport.Dispatcher);

        /// <summary>True when <paramref name="element"/> carries the items it receives on with one member of
        /// <paramref name="team"/>, so a carrier of that team delivering there may stay with its load: the element sends on
        /// the item it received (a queue, a delay, a Multi-Server, a single-job / picking station, a combiner's main item, a
        /// separator's emptied container), does not need that team for its own work (its process resources), and its output —
        /// or one of its outbound ports, the separator's <c>empties</c> — is a transport by that team asking one member, any
        /// member. Elements that keep, gather or absorb items (a sink, a stacker, an assembly station, a combiner's part port)
        /// never keep a carrier: it would wait under an item that does not move on by itself.</summary>
        public static bool CarriesOnWith(Element element, ResourceDispatcher team)
        {
            // a port whose items leave again whole by another port (a picking station's source containers: stock port →
            // returns port): carried on when that port's transport is by the team
            if (element is SkuStockPort stock && stock.PassesTo != null)
                return ByOneMember(stock.PassesTo.GetOutput(), team);
            if (element == null || team == null || !PassesItemsOn(element)) return false;
            if (element is IResourceUser user && user.Resources != null && Uses(user.Resources, team)) return false;
            if (ByOneMember(element.GetOutput(), team)) return true;
            if (element is IPortedElement ported)
            {
                var ports = ported.Ports;
                for (int i = 0; i < ports.Count; i++)
                    if (ports[i].Value is OutboundPort port && ByOneMember(port.GetOutput(), team)) return true;
            }
            return false;
        }

        private static bool PassesItemsOn(Element e)
            => e is ItemsQueue || e is LengthLimitedQueue || e is Delay || e is MultiServer || e is SingleJobStation
               || e is Combiner || e is Separator;

        // the element's own work draws on the team: a member kept under the load could be the one it waits for
        private static bool Uses(StationResources r, ResourceDispatcher team)
        {
            if (r.Dispatcher == team) return true;
            var reqs = r.Requirements;
            for (int i = 0; i < reqs.Count; i++) if (reqs[i].Team == team) return true;
            return false;
        }

        // a transport by the team that any one member can do: the kept member is a member it would take
        private static bool ByOneMember(ILink link, ResourceDispatcher team)
        {
            if (!(link is ResourceTransportLink t) || t.Transport.Dispatcher != team) return false;
            var reqs = t.Transport.Requirements;
            if (reqs.Count == 0) return true;
            if (reqs.Count != 1) return false;
            var q = reqs[0];
            return q.Count == 1 && (q.Team == null || q.Team == team) && (q.Query == null || !q.Query.HasFilter);
        }

        /// <summary>Dispatcher, requirements and priority of the transport requests.</summary>
        public StationResources Transport { get; }

        // A move takes load + travel + unload, defined separately: the travel leg is what the transport network
        // will compute for spatial resources; loading and unloading stay as defined here or by the resource.

        /// <summary>Travel time of a move (item, destination); null = 0 for abstract carriers and the carrier's travel
        /// model for spatial ones (set, it overrides the model's time; the carrier still ends at the destination).</summary>
        public Func<Item, Element, double> TravelTime { get => moves.TravelTime; set => moves.TravelTime = value; }

        /// <summary>Load time per item; null = the resource's own <see cref="TaskExecutor.LoadTime"/>.</summary>
        public Func<Item, double> LoadTime { get => moves.LoadTime; set => moves.LoadTime = value; }

        /// <summary>Unload time per item; null = the resource's own <see cref="TaskExecutor.UnloadTime"/>.</summary>
        public Func<Item, double> UnloadTime { get => moves.UnloadTime; set => moves.UnloadTime = value; }

        public IReadOnlyList<Element> Destinations => destinations;

        /// <summary>The element whose items it carries.</summary>
        public Element Origin => origin;

        /// <summary>Items on their way (requested, loaded or waiting at a full destination).</summary>
        public int InTransit => onTheWay.Count;

        /// <summary>The items a carrier was asked for that have not been loaded yet.</summary>
        internal int Requested => requested.Count;

        /// <summary>True when a carrier was requested for <paramref name="item"/> and has not loaded it yet.</summary>
        public bool IsRequested(Item item) => item != null && requested.Contains(item);

        /// <summary>Creates the link from <paramref name="origin"/> to <paramref name="destinations"/> (sets the
        /// origin's output and the destinations' input, resolving combiner ports).</summary>
        public static ResourceTransportLink Create(Element origin, IEnumerable<Element> destinations, StationResources transport)
        {
            var link = new ResourceTransportLink(origin, transport);
            origin.SetOutput(link);
            foreach (var d in destinations)
            {
                Element port = d.ResolveInputFor(origin);
                if (!link.destinations.Contains(port)) link.destinations.Add(port);
                port.SetInput(link);
            }
            return link;
        }

        /// <summary>Forgets requests, items on their way and waiting deliveries (new run).</summary>
        public void Reset()
        {
            foreach (var kv in onTheWay) kv.Value.ForgetPromise(kv.Key);
            onTheWay.Clear(); requested.Clear(); moves.Reset();
        }

        // ── origin side ──────────────────────────────────────────────────────

        public bool SendItem(Item theItem, Element source)
        {
            if (moves.TakeLoading(theItem))
            {
                // The assigned resource loads it now: it leaves the origin. Only now is it no longer "requested": the
                // hand-over may come after the load (deferred), and an offer meanwhile must not request a second
                // carrier.
                requested.Remove(theItem);
                (source.GetOutputStrategy() as IRoutingMemory)?.Forget(theItem);   // a per-item choice is spent
                ItemHandOver.Exit(source, theItem);
                source.StatsCollector.OnExit(theItem);
                return true;
            }
            if (requested.Contains(theItem) || source.IsOutputBlocked) return false;

            // a place reserved before its job: the same promise is taken over (PromiseRoom is per item: no double count)
            Element reserved = source.ReservedExitOf(theItem);
            Element dest = reserved ?? ChooseDestination(theItem, source);
            if (dest == null)                                // no room anywhere: the origin stays blocked
            {
                Element.OfferForEntry(destinations, theItem, source, source.GetOutputStrategy());   // a station may prepare
                return false;
            }
            source.ExitHandedOver(theItem);

            dest.PromiseRoom(theItem);                       // its place there, over every link into it
            if (reserved == null) dest.SetsOffFor(theItem);
            onTheWay[theItem] = dest;
            requested.Add(theItem);
            // a carrier kept with it here carries it on: no request (here, or in the port it came through whole)
            var hold = moves.HeldIn(theItem, source)
                       ?? (source is ReturnsPort back && back.ReceivesFrom != null ? moves.HeldIn(theItem, back.ReceivesFrom) : null);
            if (hold != null) { moves.Withdraw(theItem); moves.CarryOn(hold, theItem, dest, Deliver); }
            else moves.Request(theItem, dest, Deliver);
            return false;                                    // stays in the origin until loaded
        }

        /// <summary>The team's planner wants to know of loads before they are ready (<see cref="AnnouncedWork"/>).</summary>
        internal bool LooksAhead => Transport.Dispatcher?.Planning?.LooksAhead == true;

        /// <summary>A load that will leave the origin is expected to be ready in <paramref name="readyIn"/>, at
        /// <paramref name="place"/> (null = where the origin's loads are). A load whose carrier stays with it needs no other.</summary>
        internal void Announce(Item item, Func<double> readyIn, string place, Func<bool> isComing)
        {
            if (item == null || requested.Contains(item) || moves.HeldIn(item, origin) != null) return;
            moves.Announce(item, destinations.Count == 1 ? destinations[0] : null, readyIn, place, isComing);
        }

        /// <summary>A load left the origin (with its carrier, or another way).</summary>
        internal void Left(Item item) => moves.Withdraw(item);

        private Element ChooseDestination(Item item, Element source)
        {
            // A routing by rule (an expression on the item's labels) names the destination over all of them: the item goes
            // there or waits — its index is over the destinations, not over those with room (else a full named
            // destination would send the item to the first one with room).
            if (source.GetOutputStrategy() is IRuleRouting rule)
            {
                int r = rule.Route(destinations, item, source);
                return r >= 0 && destinations[r].HasRoomFor(item, source, this) ? destinations[r] : null;
            }
            candidates.Clear();
            foreach (var d in destinations)
                if (d.HasRoomFor(item, source, this)) candidates.Add(d);
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];
            int i = source.GetOutputStrategy().SelectOutput(candidates, item, source, context.Set(source, candidates));
            return i >= 0 && i < candidates.Count ? candidates[i] : null;   // none chosen: it waits
        }

        // ── delivery (the carrier unloaded) ──────────────────────────────────

        private bool Deliver(Item item, Element d)
        {
            if (d.IsInputBlocked || !d.CheckAvailability(item) || !d.ValidateInput(item, origin) || !ItemHandOver.Receive(null, d, item))
            {
                d.PrepareForEntry(item, origin);   // its resources may be missing (taken by another item)
                return false;
            }
            d.StatsCollector.OnEntry(item);
            origin.Counters.Handed(destinations, destinations.IndexOf(d), item);   // read-only counter (logic viewer)
            onTheWay.Remove(item);
            d.ReleaseRoom(item, this);
            // The room promised to this item is no longer counted: items still waiting in the origin may go now
            // (the destination itself may never notify, e.g. a queue passing items straight through).
            origin.GetSimClock().Schedule(() => { if (!origin.IsOutputBlocked) origin.NotifyUnblock(); }, 0);
            return true;
        }

        // ── destination side ─────────────────────────────────────────────────

        /// <summary>A destination has room: first a resource waiting there delivers, else the origin may send again.</summary>
        public bool NotifyAvailable(Element source)
        {
            bool? waited = moves.DeliverWaiting(source);
            if (waited.HasValue) return waited.Value;
            if (origin.IsOutputBlocked) return false;
            return origin.NotifyUnblock();
        }
    }
}
