using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>
    /// The moves of the items of one element carried by resources (its <c>transportBy</c>): the request to the
    /// dispatcher, then the carrier's task — travel empty to the origin's location (spatial carriers), load (the origin
    /// hands the item over: <see cref="Element.SendHeldItem"/>, the link sees <see cref="TakeLoading"/> and fires
    /// <c>OnExit</c>), travel loaded to the destination, unload, deliver (the link's delivery: <c>Receive</c>,
    /// <c>OnEntry</c>); if the destination cannot take it then, the carrier waits, HELD, until
    /// <see cref="DeliverWaiting"/>. Shared by the direct transport link (<see cref="ResourceTransportLink"/>) and the
    /// list link (the holder's transport carries the items the list hands to a puller).
    /// </summary>
    public sealed class TransportMoves
    {
        private readonly Element origin;
        private readonly List<Arrival> waiting = new List<Arrival>();
        private Item loadingNow;
        private readonly List<Action<Element, StopToken>> waitingForResume = new List<Action<Element, StopToken>>();

        // One move: its state, read by the carrier's task steps through these methods (no closures).
        // The move's times are read when the step runs.
        private sealed class Arrival : ITaskInterruption, IRideFollower, IWorkEstimate, IStepEstimate, IRoundLoad
        {
            // the riding origin / destination it follows now (its team follows riders), and the one it follows after loading
            public ElementRide Following, FollowAfterLoad;
            public void PlaceChanged(ElementRide ride, string node)
            {
                if (ride == Following) Executor?.Retarget(node);
            }
            public void StopFollowing()
            {
                Following?.Unfollow(this);
                Following = null;
            }
            public void FollowOn(ElementRide ride)
            {
                StopFollowing();
                Following = ride;
                ride?.Follow(this);
            }
            public TransportMoves Moves; public Item Item; public Element Destination; public TaskExecutor Executor; public bool Delivered;
            public double Due = double.NaN, NotBefore = double.NaN, Size = 1; public bool Asked;   // read when it is asked for; the same when it asks again
            public bool WaitingForOrigin;   // loaded while the origin was stopped: the hand-over waits for its resume
            public Func<Item, Element, bool> Deliver;
            public bool Keep;            // the carrier stays with the item in the destination (WhenItemLeaves, carried on there)
            public CarrierHold Hold;     // its hold, once it delivers with Keep (or the hold it carries the item on from)

            public void OnAssigned(ResourceRequest r, IReadOnlyList<TaskExecutor> got) => Moves.Start(this, r, got);
            public void HandOver() => Moves.Loaded(Item, this);
            public bool HoldReady() => Hold.Ready();
            public void HoldNext(TaskSequence task) => Hold.RunNext(task);
            public void CarryOnSteps(TaskSequence task) => Moves.AppendCarryOn(task, this);
            public void EndHold() => Moves.Transport.Dispatcher.Holds.End(Hold);
            public void LeadIs(TaskExecutor lead) => Executor = lead;
            public void Counted() => Moves.Interruptions++;
            public double LoadTime() => Moves.LoadTime?.Invoke(Item) ?? Executor.LoadTime;
            public void OnLoaded(Item it) => Moves.Loaded(it, this);
            public bool OriginReady() => !WaitingForOrigin;
            public double TravelTime() => Moves.TravelTime(Item, Destination);
            public double UnloadTime() => Moves.UnloadTime?.Invoke(Item) ?? Executor.UnloadTime;
            public void TryDeliver() => Moves.TryDeliver(this);
            // a riding origin / destination (a crane's platform) may have moved while the carrier drove there: it drives on
            // to the place where it is now, as often as it moved
            public void FollowPickUp(TaskSequence task)
            {
                if (Following == Moves.origin.Ride) StopFollowing();   // there
                Follow(task, Moves.origin.DepartureNodeFor(Item), FollowPickUp);
            }
            public void FollowDrop(TaskSequence task)
            {
                if (Following == Destination.Ride) StopFollowing();
                Follow(task, Destination.ArrivalNodeFor(Item), FollowDrop);
            }
            private void Follow(TaskSequence task, string now, Action<TaskSequence> again)
            {
                if (now == null || Executor == null || now == Executor.Location) return;
                task.Travel(now).Expand(again);
            }
            public bool IsDelivered() => Delivered;

            // what it is expected to take (read by a planner: nothing drawn, no place reserved)
            string IWorkEstimate.EndPlace => Destination?.ExpectedArrivalNodeFor(Item);
            double? IWorkEstimate.Load => Moves.LoadTime == null ? (double?)null : Expected(Moves.ExpectedLoadTime);
            double? IWorkEstimate.Unload => Destination != null && Moves.Keeps(Destination) ? 0   // it stays with the load on
                                          : Moves.UnloadTime == null ? (double?)null : Expected(Moves.ExpectedUnloadTime);
            double? IWorkEstimate.Travel => Moves.TravelTime == null ? (double?)null : ExpectedTravel();
            double IWorkEstimate.Work => double.NaN;
            double IStepEstimate.ExpectedOf(TaskStep step)
                => step.Kind == StepKind.Load ? (Moves.LoadTime == null ? Executor.LoadTime : Expected(Moves.ExpectedLoadTime))
                 : step.Kind == StepKind.Unload ? (Moves.UnloadTime == null ? Executor.UnloadTime : Expected(Moves.ExpectedUnloadTime))
                 : step.Kind == StepKind.Travel ? ExpectedTravel() : double.NaN;
            private double ExpectedTravel() => Moves.ExpectedTravelTime?.Invoke(Item, Destination) ?? double.NaN;
            private double Expected(Func<Item, double> time) => time?.Invoke(Item) ?? double.NaN;

            // a carrier on its way, empty, to the pick-up (a move of one carrier, not loaded yet; a timed or an
            // open-ended move) can be taken; the move asks for a carrier again. Loaded, it delivers. A move of several
            // carriers is a CarrierGroup.
            public bool Alone;
            public bool CanInterrupt(TaskSequence task, TaskStep step, PreemptMode mode)
                => mode != PreemptMode.Abort && Alone && step.Kind == StepKind.Travel && task.CurrentStep == 0;
            public bool InterruptsOnStop(TaskSequence task, TaskStep step) => false;   // a stop pauses its travel
            public void Interrupted(TaskSequence task, TaskExecutor executor, PreemptMode mode, bool byStop)
            {
                StopFollowing();
                AskAgain();
            }
            public void Paused(TaskSequence task, TaskExecutor executor, bool paused) { }
            public void AskAgain()
            {
                Executor = null;
                Moves.Interruptions++;
                Moves.Ask(this);
            }

            // ── one of the loads of a round ──
            public bool InRound;
            public int Carriers = 1;
            public string PickUp, Drop;
            bool IRoundLoad.CanShare => Moves.TravelTime == null && Moves.origin.Ride == null && Destination.Ride == null && !Moves.Keeps(Destination);
            string IRoundLoad.ExpectedDrop => Destination.ExpectedArrivalNodeFor(Item);
            void IRoundLoad.Join(TaskExecutor carrier)
            {
                Executor = carrier;
                InRound = true;
                Moves.PlacesOf(this, out PickUp, out Drop);
            }
            string IRoundLoad.PickUp => PickUp;
            string IRoundLoad.Drop => Drop;
            double IRoundLoad.NotBefore => NotBefore;
            double IRoundLoad.Priority => Moves.Transport.Priority?.Invoke(Item) ?? 1;
            bool IRoundLoad.Preemptable => Moves.Transport.Preemptable;
            double IRoundLoad.ExpectedOf(TaskStep step) => step.Item == Item ? ((IStepEstimate)this).ExpectedOf(step) : double.NaN;
            void IRoundLoad.AppendLoad(TaskSequence task) => TransportMoves.AppendLoad(task, this);
            void IRoundLoad.AppendDelivery(TaskSequence task) => TransportMoves.AppendDelivery(task, this);
            void IRoundLoad.SetOff() => Destination.AnnounceArrival(Item, Executor);
        }

        /// <summary>Carriers taken from this element's moves (on their way, empty, to the pick-up, or waiting there for
        /// the rest of their group) by requests of higher priority or by their stop.</summary>
        public int Interruptions { get; private set; }

        public TransportMoves(Element origin, StationResources transport)
        {
            this.origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>Loads that no element and no carrier's load counts: unloaded, and their destination does not take them yet.</summary>
        internal int AtTheDoor => waiting.Count - waiting.FindAll(a => a.Keep).Count;   // (a carrier that stays with its load has it on still)

        /// <summary>Loads counted twice: on a carrier, and still in their stopped origin.</summary>
        internal int LoadedInOrigin => waitingForResume.Count;

        /// <summary>Dispatcher, requirements and priority of the transport requests.</summary>
        public StationResources Transport { get; }
        public Element Origin => origin;

        /// <summary>Travel time of a move (item, destination); null = 0 for abstract carriers and the carrier's travel
        /// model for spatial ones (set, it overrides the model's time; the carrier still ends at the destination).</summary>
        public Func<Item, Element, double> TravelTime { get; set; }
        /// <summary>Load time per item; null = the resource's own <see cref="TaskExecutor.LoadTime"/>.</summary>
        public Func<Item, double> LoadTime { get; set; }
        /// <summary>Unload time per item; null = the resource's own <see cref="TaskExecutor.UnloadTime"/>.</summary>
        public Func<Item, double> UnloadTime { get; set; }

        /// <summary>The expected values of <see cref="TravelTime"/>, <see cref="LoadTime"/> and <see cref="UnloadTime"/>, for
        /// whoever plans the team's work: they draw nothing (null = unknown when that time is set).</summary>
        public Func<Item, Element, double> ExpectedTravelTime { get; set; }
        public Func<Item, double> ExpectedLoadTime { get; set; }
        public Func<Item, double> ExpectedUnloadTime { get; set; }

        /// <summary>Called when the carrier has loaded the item (before the origin hands it over).</summary>
        public Action<Item> Loading { get; set; }

        /// <summary>When the carrier is released: at the delivery (default) or, <see cref="TransportRelease.WhenItemLeaves"/>,
        /// kept with the item in a destination that <see cref="CarriesOn"/> (moves of one carrier).</summary>
        public TransportRelease Release { get; set; }

        /// <summary>True when a destination carries its items on with this team (the direct transport link sets it); null =
        /// none does, the carrier is always released at the delivery.</summary>
        public Func<Element, bool> CarriesOn { get; set; }

        private bool Keeps(Element dest) => Release == TransportRelease.WhenItemLeaves && CarriesOn != null && CarriesOn(dest);

        /// <summary>The carrier kept with <paramref name="item"/> while it is in <paramref name="element"/> (null: none).</summary>
        public CarrierHold HeldIn(Item item, Element element) => Transport.Dispatcher?.Holds.HeldIn(item, element);

        public void Reset()
        {
            waiting.Clear(); loadingNow = null; announced.Clear();
            foreach (var h in waitingForResume) origin.Resumed -= h;   // carriers waiting for a stopped origin: a new run
            waitingForResume.Clear();
        }

        /// <summary>Requests a carrier for <paramref name="item"/> to <paramref name="dest"/>; <paramref name="deliver"/>
        /// puts it into the destination (false = it cannot take it now: the carrier waits).</summary>
        public void Request(Item item, Element dest, Func<Item, Element, bool> deliver)
        {
            if (announced.TryGetValue(item, out var a)) announced.Remove(item);   // the work announced: the same, asked for now
            else a = new Arrival { Moves = this, Item = item };
            a.Destination = dest;
            a.Deliver = deliver;
            Ask(a);
        }

        private readonly Dictionary<Item, Arrival> announced = new Dictionary<Item, Arrival>();   // not asked for yet

        /// <summary>Tells the team of the move of <paramref name="item"/> before it is asked for (<see cref="AnnouncedWork"/>);
        /// told again, its time and place are the new ones. <paramref name="dest"/>: null while it is not chosen.</summary>
        internal void Announce(Item item, Element dest, Func<double> readyIn, string place, Func<bool> isComing)
        {
            if (!announced.TryGetValue(item, out var a)) announced[item] = a = new Arrival { Moves = this, Item = item };
            a.Destination = dest;
            var request = RequestOf(a, true);
            if (place != null) request.Location = place;
            Transport.Dispatcher.Announce(new AnnouncedWork(request, readyIn, isComing, a.Asked ? null : renew ?? (renew = Renew)));
        }

        private Action<ResourceRequest> renew;
        private void Renew(ResourceRequest request)
        {
            request.DueTime = Transport.DueTime?.Invoke(request.Item) ?? double.NaN;
            request.Priority = PriorityOf(request.Item, true);
        }

        // A random priority is not drawn for work that is only announced.
        private double PriorityOf(Item item, bool announced) => announced && Transport.PriorityDraws ? 1 : Transport.Priority?.Invoke(item) ?? 1;

        /// <summary><paramref name="item"/> left without being asked for: what was announced of it is withdrawn.</summary>
        internal void Withdraw(Item item)
        {
            if (!announced.TryGetValue(item, out var a)) return;
            announced.Remove(item);
            Transport.Dispatcher.WithdrawAnnounced(a);
        }

        private void Ask(Arrival arrival)
        {
            bool first = !arrival.Asked;
            var request = RequestOf(arrival, false);
            Transport.Dispatcher.WorkAsked(request, first);
            Transport.Dispatcher.Request(request);
        }

        private ResourceRequest RequestOf(Arrival arrival, bool announced)
        {
            if (!arrival.Asked)
            {
                arrival.Due = Transport.DueTime?.Invoke(arrival.Item) ?? double.NaN;
                arrival.NotBefore = Transport.NotBefore?.Invoke(arrival.Item) ?? double.NaN;
                arrival.Size = SizeOf(arrival.Item);
                arrival.Asked = !announced;
            }
            var request = new ResourceRequest(origin, TaskType.Transport, arrival.OnAssigned, Transport.Requirements);
            request.Priority = PriorityOf(arrival.Item, announced);
            request.DueTime = arrival.Due;
            request.NotBefore = arrival.NotBefore;
            request.Size = arrival.Size;
            request.Preempt = Transport.Preempt;
            request.Location = origin.DepartureNodeFor(arrival.Item);   // "nearest vehicle" rules measure to the pick-up
            request.Item = arrival.Item;                                 // item.x / destination.x of request orders
            Transport.Dispatcher.CheckSize(request);
            request.Destination = arrival.Destination;
            request.Work = arrival;                                      // the same move when it asks again
            request.Estimate = arrival;
            // a rail team's zones read the drop: the destination's location (a lane chosen at set-off is not known yet)
            if (Transport.Dispatcher.Rail != null) request.DropLocation = arrival.Destination?.Location;
            return request;
        }

        private double SizeOf(Item item)
        {
            double size = Transport.LoadSize?.Invoke(item) ?? 1;
            if (double.IsNaN(size)) return 1;
            if (!(size > 0)) throw new InvalidOperationException($"'{origin.Name}': transportBy.loadSize gives {size} for the item '{item.GetId()}': a size is above 0.");
            return size;
        }

        /// <summary>True (once) when <paramref name="item"/> is the item being handed over to its carrier: the link lets
        /// it leave the origin.</summary>
        public bool TakeLoading(Item item)
        {
            if (item == null || item != loadingNow) return false;
            loadingNow = null;
            return true;
        }

        /// <summary>A destination has room: the first carrier waiting there delivers. Null = none waits there; false = it
        /// still cannot take the item.</summary>
        public bool? DeliverWaiting(Element dest)
        {
            for (int i = 0; i < waiting.Count; i++)
            {
                var a = waiting[i];
                if (a.Destination != dest) continue;
                // Out of the queue before delivering: the delivery can notify the destination's input again, which
                // re-enters here and delivers other waiting carriers; the queue then changes under this index.
                waiting.RemoveAt(i);
                if (!DeliverNow(a))
                {
                    waiting.Insert(Math.Min(i, waiting.Count), a);
                    return false;
                }
                Delivered(a);
                a.Executor.Continue();
                return true;
            }
            return null;
        }

        // ── the move ─────────────────────────────────────────────────────────

        private void Start(Arrival arrival, ResourceRequest request, IReadOnlyList<TaskExecutor> got)
        {
            if (got.Count > 1) { StartGroup(arrival, request, got); return; }
            var carrier = got[0];
            if (Transport.Dispatcher.StartRound(request, carrier)) return;
            arrival.InRound = false;
            arrival.Executor = carrier;
            arrival.Alone = got.Count == 1;
            Item item = arrival.Item; Element dest = arrival.Destination;
            var lead = new TaskSequence(TaskType.Transport, origin, "Transport " + item.GetId())
            {
                Priority = Transport.Priority?.Invoke(item) ?? 1, Preemptable = Transport.Preemptable,
            };
            lead.Interruption = arrival;
            bool spatial = carrier.Mode == ResourceMode.Spatial;
            // the pick-up and drop points of this item (an element's location unless it answers per item)
            string from = null, to = null;
            if (spatial)
            {
                PlacesOf(arrival, out from, out to);
                if (origin.Ride != null && carrier.FollowRiders)
                {
                    // to where it is when it sets off, re-planned on the way when its member moves
                    var ride = origin.Ride;
                    lead.Travel(ride.CurrentNode, from);
                    arrival.FollowOn(ride);
                }
                else lead.Travel(from);                      // empty, to the pick-up
                if (origin.Ride != null) lead.Expand(arrival.FollowPickUp).Passing();   // it moved meanwhile: on to where it is now
            }
            AppendLoad(lead, arrival);
            if (TravelTime != null) lead.Travel(arrival.TravelTime, to);
            else if (spatial && dest.Ride != null && carrier.FollowRiders)
            {
                lead.Travel(dest.Ride.CurrentNode, to);
                arrival.FollowAfterLoad = dest.Ride;   // from when it has the load on
            }
            else if (spatial) lead.Travel(to);
            if (spatial && TravelTime == null && dest.Ride != null) lead.Expand(arrival.FollowDrop).Passing();
            arrival.Keep = Keeps(dest);
            AppendDelivery(lead, arrival);
            got[0].Execute(lead);
            if (!arrival.Keep) dest.AnnounceArrival(item, carrier);
        }

        private void PlacesOf(Arrival a, out string from, out string to)
        {
            from = origin.DepartureNodeFor(a.Item);
            to = a.Destination.ArrivalNodeFor(a.Item);
            if (from == null || to == null)
                throw new InvalidOperationException($"Transport by '{a.Executor.Name}' from '{origin.Name}' to '{a.Destination.Name}': " +
                                                    "both elements need a location (network node) for a spatial carrier.");
        }

        private static void AppendLoad(TaskSequence task, Arrival a)
            => task.Load(a.Item, a.LoadTime, a.OnLoaded)
                   .HoldUntil(a.OriginReady).Passing();   // no hold unless the origin is stopped

        private static void AppendOpening(TaskSequence task, Arrival a)
        {
            if (!double.IsNaN(a.NotBefore)) task.WaitUntil(a.NotBefore, ResourceStates.WAITING);
        }

        // The end of a move at its destination: unload and deliver (released when the task ends; a hold carried this far
        // ends with the delivery) or, kept with the item, deliver it with the load still on and hold until the item moves on
        // (carried on, or left where it is).
        private static void AppendDelivery(TaskSequence task, Arrival a)
        {
            AppendOpening(task, a);
            if (!a.Keep) task.Unload(a.Item, a.UnloadTime);
            task.Callback(a.TryDeliver).HoldUntil(a.IsDelivered).Passing();
            if (a.Keep) task.HoldUntil(a.HoldReady, ResourceStates.HELD).Expand(a.HoldNext);
            else if (a.Hold != null) task.Callback(a.EndHold);
        }

        /// <summary>Carries <paramref name="item"/> from the origin to <paramref name="dest"/> with the carrier kept with it
        /// there (<paramref name="hold"/>) — no request: the carrier takes the item (no load time: it is on it) and
        /// travels; at <paramref name="dest"/> it is kept again or unloads and is released, by this element's own release.</summary>
        public void CarryOn(CarrierHold hold, Item item, Element dest, Func<Item, Element, bool> deliver)
        {
            var holds = Transport.Dispatcher.Holds;
            var a = new Arrival { Moves = this, Item = item, Destination = dest, Deliver = deliver, Executor = hold.Carrier, Hold = hold, Alone = true };
            a.Keep = Keeps(dest);
            a.Due = Transport.DueTime?.Invoke(item) ?? double.NaN;
            a.NotBefore = Transport.NotBefore?.Invoke(item) ?? double.NaN;
            Transport.Dispatcher.WorkAsked(a, a.Due, a.NotBefore, item, origin, dest);
            holds.Place(hold, null);         // on its way: the item's exit from here is this move's
            hold.Then(a.CarryOnSteps);
        }

        private void AppendCarryOn(TaskSequence task, Arrival a)
        {
            Element dest = a.Destination;
            bool spatial = a.Executor.Mode == ResourceMode.Spatial;
            // the drop point of this item (the destination's location unless it answers per item)
            string to = spatial ? dest.ArrivalNodeFor(a.Item) : null;
            if (spatial && (origin.DepartureNodeFor(a.Item) == null || to == null))
                throw new InvalidOperationException($"Transport by '{a.Executor.Name}' from '{origin.Name}' to '{dest.Name}': " +
                                                    "both elements need a location (network node) for a spatial carrier.");
            task.Callback(a.HandOver).HoldUntil(a.OriginReady).Passing();
            if (TravelTime != null) task.Travel(a.TravelTime, to);
            else if (spatial && dest.Ride != null && a.Executor.FollowRiders)
            {
                task.Travel(dest.Ride.CurrentNode, to);
                a.FollowOn(dest.Ride);
            }
            else if (spatial) task.Travel(to);
            if (spatial && TravelTime == null && dest.Ride != null) task.Expand(a.FollowDrop).Passing();
            AppendDelivery(task, a);
        }

        // Several carriers move the item together (CarrierGroup): they gather at the pick-up, then the lead loads, carries
        // and unloads it, the others with it.
        private void StartGroup(Arrival arrival, ResourceRequest request, IReadOnlyList<TaskExecutor> got)
        {
            Item item = arrival.Item; Element dest = arrival.Destination;
            bool anySpatial = false;
            foreach (var c in got) anySpatial |= c.Mode == ResourceMode.Spatial;
            // the pick-up and drop points of this item, asked once for the group
            string from = origin.DepartureNodeFor(item), to = anySpatial ? dest.ArrivalNodeFor(item) : dest.Location;
            foreach (var c in got)
                if (c.Mode == ResourceMode.Spatial && (from == null || to == null))
                    throw new InvalidOperationException($"Transport by '{c.Name}' from '{origin.Name}' to '{dest.Name}': " +
                                                        "both elements need a location (network node) for a spatial carrier.");
            arrival.Alone = false;
            arrival.Carriers = got.Count;
            var group = new CarrierGroup(origin, request, Transport.Dispatcher, Transport.Preemptable, from,
                                         "Transport " + item.GetId(), "Help " + item.GetId(), (lead, carrier) =>
                                         {
                                             bool spatial = carrier.Mode == ResourceMode.Spatial;
                                             lead.Load(item, arrival.LoadTime, arrival.OnLoaded).HoldUntil(arrival.OriginReady);
                                             if (TravelTime != null) lead.Travel(arrival.TravelTime, spatial ? to : null);
                                             else if (spatial) lead.Travel(to);
                                             AppendOpening(lead, arrival);
                                             lead.Unload(item, arrival.UnloadTime).Callback(arrival.TryDeliver).HoldUntil(arrival.IsDelivered);
                                         }, arrival.LeadIs, arrival.Counted);
            group.Start(got);
        }

        private void Loaded(Item item, Arrival arrival)
        {
            // loaded: it follows the riding destination from now on
            if (arrival.FollowAfterLoad != null) { arrival.FollowOn(arrival.FollowAfterLoad); arrival.FollowAfterLoad = null; }
            Loading?.Invoke(item);
            if (origin.IsOutputBlocked) { WaitForOrigin(item, arrival); return; }
            HandOverOrRetry(item);
        }

        // A stopped origin keeps its items (downtime blocking is not bypassed): the carrier waits, HELD,
        // and takes the item when the stop ends.
        // In its own method: a closure that captures a parameter is allocated at every call, used or not.
        private void WaitForOrigin(Item item, Arrival arrival)
        {
            arrival.WaitingForOrigin = true;
            Action<Element, StopToken> onResumed = null;
            onResumed = (e, token) =>
            {
                if (origin.IsOutputBlocked) return;
                origin.Resumed -= onResumed;
                waitingForResume.Remove(onResumed);
                arrival.WaitingForOrigin = false;
                HandOverOrRetry(item);
                arrival.Executor.Continue();
            };
            origin.Resumed += onResumed;
            waitingForResume.Add(onResumed);
        }

        private void HandOverOrRetry(Item item)
        {
            if (HandOver(item)) return;
            HandOverLater(item);
        }

        // Loaded inside the origin's own send (a free resource, no load time): the origin has not finished its bookkeeping
        // yet — hand the item over after the current event, at the same time.
        // In its own method: a closure that captures a parameter is allocated at every call, used or not.
        private void HandOverLater(Item item)
        {
            origin.GetSimClock().Schedule(() =>
            {
                if (!HandOver(item))
                    throw new InvalidOperationException($"'{origin.Name}' did not hand item {item.GetId()} over to its transporter.");
            }, 0);
        }

        private bool HandOver(Item item)
        {
            loadingNow = item;
            if (!origin.SendHeldItem(item) && loadingNow == item) origin.NotifyUnblock();
            bool done = loadingNow != item;
            loadingNow = null;
            return done;
        }

        private void Delivered(Arrival a)
        {
            a.Delivered = true;
            var team = Transport.Dispatcher;
            team.WorkEnded(a, a.Due);
            // a trip of its own; not a load its carrier stays with, whose trip goes on from place to place
            if (team.Capacity > 0 && !a.InRound && !a.Keep && a.Hold == null) team.RoundEnded(1, a.Size / a.Carriers, a.Executor.CurrentTask);
        }

        private void TryDeliver(Arrival a)
        {
            if (DeliverNow(a)) { Delivered(a); return; }
            waiting.Add(a);                                   // waits, HELD, until the destination has room
        }

        // Kept with the item: its hold is placed in the destination before the delivery — the destination may send the item
        // on (or elsewhere) while it receives it.
        private bool DeliverNow(Arrival a)
        {
            if (!a.Keep) return a.Deliver(a.Item, a.Destination);
            var holds = Transport.Dispatcher.Holds;
            bool first = a.Hold == null;
            if (first) a.Hold = holds.Begin(a.Item, a.Executor);
            holds.Place(a.Hold, a.Destination);
            if (a.Deliver(a.Item, a.Destination))
            {
                holds.Delivered(a.Hold, origin.GetSimClock().GetSimulationTime());
                return true;
            }
            holds.Place(a.Hold, null);
            if (first) { holds.Withdraw(a.Hold); a.Hold = null; }
            return false;
        }
    }
}
