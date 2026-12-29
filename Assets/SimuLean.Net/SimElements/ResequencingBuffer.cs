using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>How a <see cref="ResequencingBuffer"/> picks the lane of an entering item.</summary>
    public enum ResequencingLaneRule
    {
        /// <summary>A lane whose last item has the item's group label value (colour blocks), else a lane that keeps the
        /// order (as <see cref="SequenceFit"/>), else an empty lane, else the shortest with room.</summary>
        SameGroupTail,
        /// <summary>The lane whose last item has the highest sequence number below the item's (the order kept per lane),
        /// else an empty lane, else the shortest with room.</summary>
        SequenceFit,
        /// <summary>The shortest lane with room (the lowest index on a tie).</summary>
        Shortest,
    }

    /// <summary>How a <see cref="ResequencingBuffer"/> picks the lane front that leaves next.</summary>
    public enum ResequencingReleaseRule
    {
        /// <summary>Restores the planned sequence: the expected number (and any front behind it) leaves at once; otherwise
        /// the bank waits until it is full or the oldest front has waited <see cref="ResequencingBuffer.MaxWait"/>, then
        /// keeps the last group, else the lowest number.</summary>
        Sequence,
        /// <summary>Forms blocks of one group (colour sorting before a paint booth): whenever the output takes an item, the
        /// front of the last released group leaves (the run goes on) up to <see cref="ResequencingBuffer.MaxRun"/> items, else
        /// the front that starts the longest next run; a front that has waited <see cref="ResequencingBuffer.MaxWait"/> leaves
        /// first. With <see cref="ResequencingBuffer.MinStock"/> 0 the bank never holds back an item the output could take;
        /// above 0 it starts a new run only once it holds that many items (a stock to sort from).</summary>
        GroupRuns,
    }

    /// <summary>
    /// A resequencing bank (an automotive selectivity bank / painted-body store): <see cref="Lanes"/> FIFO lanes of
    /// <see cref="LaneCapacity"/> items that restore a planned sequence. An entering item takes a lane by the
    /// <see cref="LaneRule"/>. The bank releases the lane front carrying the expected sequence number
    /// (<see cref="SequenceLabel"/>, starting at <see cref="FirstSequence"/>), and at once any front already behind it (a
    /// late item). Otherwise it waits — until the bank is full (no lane could take another item) or the oldest front has
    /// waited <see cref="MaxWait"/> (0 = no time limit) — then releases the front of the same group as the last one
    /// released (<see cref="GroupLabel"/>), else the lowest sequence number, and the expected number moves past it. A
    /// full bank always releases, so it cannot deadlock.
    /// <para><b>Colour sorting</b> (<see cref="ReleaseRule"/> = <see cref="ResequencingReleaseRule.GroupRuns"/>): the bank
    /// releases whenever its output takes an item — the front of the group last released while the run is shorter than
    /// <see cref="MaxRun"/> (0 = no limit; the lowest sequence number among such fronts), else the front that starts the
    /// longest next run (a group's run: the items of that group at the lane fronts and right behind them, summed over its
    /// lanes and capped at <see cref="MaxRun"/>; on a tie the lowest sequence number; the group that just completed a block
    /// of <see cref="MaxRun"/> only when no other group is at a front); a front that has waited <see cref="MaxWait"/> leaves
    /// first (the longest waiting; the wait counts from when it reached its front, time the output was busy included, so
    /// set it above the usual wait or blocks break up). With <see cref="ResequencingLaneRule.SameGroupTail"/> an item of a
    /// group with no lane ending in it takes an empty lane before mixing groups. With <see cref="MinStock"/> the bank keeps a
    /// stock to sort from: a run goes on (its next item of the same group leaves at once), but a new run starts only once the bank holds <see cref="MinStock"/>
    /// items, is full, or a front has waited <see cref="MaxWait"/> (set it, or the last items of a run may wait for more to
    /// come). <see cref="SpreadEmptyLanes"/> gives an item that needs an empty lane the one empty the longest (the least
    /// recently joined) instead of the first, so the lanes share the work. The counters keep their meaning:
    /// <c>released_in_sequence</c> counts the expected number leaving, so a colour bank's adherence is low by design and
    /// <c>group_run_avg</c> measures its blocks.</para>
    /// <para><b>Statistics:</b> item flow from the links; its own counters (<see cref="IElementMetrics"/>):
    /// <c>released_in_sequence</c>, <c>out_of_sequence</c>, <c>sequence_adherence</c> (the share in sequence),
    /// <c>group_runs</c> (blocks of one group value released one after another), <c>group_run_avg</c> (items per block) and
    /// per lane <c>lane_entries:&lt;lane&gt;</c> (the items that took it, lanes from 0), restarted at the warm-up.</para>
    /// <para><b>Places:</b> an item keeps the place of its lane it was given when it came (the first free one,
    /// <see cref="PlaceOf"/>) for its whole stay — a body store's compartment. <b>Carried by a team</b> (a stacker crane):
    /// with an output by resources a released front waits in its place for its carrier (<see cref="SendHeldItem"/> hands it
    /// over when the carrier loads it) and the next decision waits until it has left, so the order the bank decides is the
    /// order that leaves; with <see cref="SlotNodes"/> a spatial carrier takes an item from its place and brings one to the
    /// place its lane gives it, chosen and kept when the carrier sets off (<see cref="ArrivalNodeFor"/> /
    /// <see cref="DepartureNodeFor"/>) — the item keeps its turn in the lane from then.</para>
    /// </summary>
    public class ResequencingBuffer : Element, IElementMetrics
    {
        private readonly List<Item>[] lanes;
        private readonly Dictionary<Item, double> frontSince = new Dictionary<Item, double>();   // when it reached its lane front
        private double expected;
        private bool releasing, releaseScheduled;
        private string lastGroup;
        private int runLength;                                                            // items of lastGroup released one after another
        private bool anyReleased;
        private readonly Dictionary<Item, int> laneOf = new Dictionary<Item, int>();      // an item here or on its way to a place → its lane
        private readonly Dictionary<Item, int> placeOf = new Dictionary<Item, int>();     // → its place in that lane
        private readonly List<Item>[] arriving;                                           // per lane: items on their way to a place there
        private readonly HashSet<Item> leaving = new HashSet<Item>();                     // the released front waiting for its carrier
        private readonly Dictionary<Item, long> joined = new Dictionary<Item, long>();    // when it took its turn in its lane
        private long joins;
        private readonly HashSet<int> usedPlaces = new HashSet<int>();                    // refilled on every place given
        private readonly long[] lastJoin;                                                 // per lane: the last turn taken there (0 = never)
        private readonly int[] laneEntries;                                               // per lane: items that took it (statistic)

        public ResequencingBuffer(string name, SimClock clock, int lanes, int laneCapacity, InputStrategy inputStrategy = null,
                                  IVElement vElement = null)
            : base(name, clock, vElement)
        {
            if (lanes < 1) throw new ArgumentException($"Resequencing bank '{name}': it needs at least one lane.", nameof(lanes));
            if (laneCapacity < 1) throw new ArgumentException($"Resequencing bank '{name}': a lane holds at least one item.", nameof(laneCapacity));
            this.lanes = new List<Item>[lanes];
            arriving = new List<Item>[lanes];
            lastJoin = new long[lanes];
            laneEntries = new int[lanes];
            for (int i = 0; i < lanes; i++) { this.lanes[i] = new List<Item>(); arriving[i] = new List<Item>(); }
            LaneCapacity = laneCapacity;
            this.inputStrategy = inputStrategy;
        }

        public int Lanes => lanes.Length;
        public int LaneCapacity { get; }
        public ResequencingLaneRule LaneRule { get; set; } = ResequencingLaneRule.SequenceFit;
        /// <summary>How the front that leaves next is picked (default <see cref="ResequencingReleaseRule.Sequence"/>).</summary>
        public ResequencingReleaseRule ReleaseRule { get; set; } = ResequencingReleaseRule.Sequence;
        /// <summary>With <see cref="ResequencingReleaseRule.GroupRuns"/>, the most items of one group released one after another
        /// while another group waits at a front (a block size; 0 = no limit).</summary>
        public int MaxRun { get; set; }
        /// <summary>The numeric item label of the planned sequence (default <c>seq</c>); an item without it is late at once.</summary>
        public string SequenceLabel { get; set; } = "seq";
        /// <summary>The item label of the groups (a colour; empty = none): <see cref="ResequencingLaneRule.SameGroupTail"/>
        /// and the release out of sequence keep a group together.</summary>
        public string GroupLabel { get; set; } = "";
        /// <summary>The first expected sequence number (default 1).</summary>
        public double FirstSequence { get; set; } = 1;
        /// <summary>How long the oldest front may wait for the expected number before the bank gives up on it (0 = until
        /// the bank is full).</summary>
        public double MaxWait { get; set; }
        /// <summary>The location (network node) of each place, lane by lane (index lane × <see cref="LaneCapacity"/> + place;
        /// null / empty = none: the bank's own <see cref="Element.Location"/>). Set, a spatial carrier goes to the item's place.</summary>
        public IReadOnlyList<string> SlotNodes { get; set; }

        /// <summary>The time an item takes to roll from the bank's entry to a lane's front (a lane's length over its
        /// conveyor's speed): a front leaves only that long after it came in (0 = at once). The release rule still chooses
        /// the front; a chosen front that has not rolled down yet is released when it has.</summary>
        public double LaneTravelTime { get; set; }

        /// <summary>With <see cref="ResequencingReleaseRule.GroupRuns"/>: the items the bank holds before it starts a new run
        /// (a selectivity bank keeps a stock to sort from; 0 = never waits). The run of the last group goes on below it; a full
        /// bank or a front past <see cref="MaxWait"/> releases at once.</summary>
        public int MinStock { get; set; }

        /// <summary>An item that needs an empty lane takes the one empty the longest (the least recently joined; on a tie the
        /// lowest index) instead of the first: the lanes share the work (false = the first empty lane).</summary>
        public bool SpreadEmptyLanes { get; set; }

        /// <summary>The items that took lane <paramref name="lane"/> since the start or the warm-up.</summary>
        public int EntriesOfLane(int lane) => laneEntries[lane];

        private readonly Dictionary<Item, double> cameIn = new Dictionary<Item, double>();   // when it came in (lane travel)
        private double travelAt = double.PositiveInfinity;   // the release retried then for a front still rolling down

        public int ReleasedInSequence { get; private set; }
        public int OutOfSequence { get; private set; }
        public int GroupRuns { get; private set; }

        /// <summary>The expected sequence number now.</summary>
        public double Expected => expected;

        /// <summary>Items on a lane, front first.</summary>
        public IReadOnlyList<Item> ItemsOnLane(int lane) => lanes[lane].AsReadOnly();

        /// <summary>How many items lane <paramref name="lane"/> holds (a view's frame reads it without allocating).</summary>
        public int CountOnLane(int lane) => lanes[lane].Count;

        /// <summary>The <paramref name="k"/>-th item of lane <paramref name="lane"/>, front first.</summary>
        public Item ItemOnLane(int lane, int k) => lanes[lane][k];

        /// <summary>The place of <paramref name="item"/> in its lane (0 .. <see cref="LaneCapacity"/> − 1), given when it came
        /// or, carried to its place, when its carrier set off, and kept for its stay; −1 when it is neither here nor on its
        /// way to a place.</summary>
        public int PlaceOf(Item item) => item != null && placeOf.TryGetValue(item, out int k) ? k : -1;

        /// <summary>The lane of <paramref name="item"/> (here or on its way to a place); −1 otherwise.</summary>
        public int LaneOf(Item item) => item != null && laneOf.TryGetValue(item, out int l) ? l : -1;

        /// <summary>True when <paramref name="item"/> was released and waits in its place for the carrier of the output.</summary>
        public bool IsLeaving(Item item) => item != null && leaving.Contains(item);

        public override void Start()
        {
            foreach (var l in lanes) l.Clear();
            foreach (var l in arriving) l.Clear();
            frontSince.Clear(); frontWaits.Clear(); laneOf.Clear(); placeOf.Clear(); leaving.Clear(); joined.Clear(); joins = 0;
            cameIn.Clear(); travelAt = double.PositiveInfinity;
            expected = FirstSequence;
            releasing = false; releaseScheduled = false; lastGroup = null; anyReleased = false; runLength = 0;
            ReleasedInSequence = OutOfSequence = GroupRuns = 0;
            Array.Clear(lastJoin, 0, lastJoin.Length);
            Array.Clear(laneEntries, 0, laneEntries.Length);
            base.Start();
        }

        public override void ResetStatistics()
        {
            base.ResetStatistics();
            ReleasedInSequence = OutOfSequence = GroupRuns = 0;
            Array.Clear(laneEntries, 0, laneEntries.Length);
            anyReleased = false;   // the first block after the warm-up counts as a run
        }

        public override int GetQueueLength()
        {
            int n = 0;
            foreach (var l in lanes) n += l.Count;
            return n;
        }

        public override int GetFreeCapacity() => lanes.Length * LaneCapacity - GetQueueLength();

        // an item on its way to a place has it; any other needs a place no item on its way was given
        public override bool CheckAvailability(Item theItem) => IsArriving(theItem) || GetFreeCapacity() - Arriving > 0;

        private bool Full => GetFreeCapacity() <= 0;

        private int Arriving
        {
            get { int n = 0; foreach (var l in arriving) n += l.Count; return n; }
        }

        private bool IsArriving(Item item) => item != null && laneOf.TryGetValue(item, out int l) && arriving[l].Contains(item);

        private int Taken(int lane) => lanes[lane].Count + arriving[lane].Count;

        // the last item to take its turn in a lane, counting those on their way there
        private Item Tail(int lane)
        {
            Item tail = null;
            foreach (var it in lanes[lane]) if (tail == null || joined[it] > joined[tail]) tail = it;
            foreach (var it in arriving[lane]) if (tail == null || joined[it] > joined[tail]) tail = it;
            return tail;
        }

        private double Seq(Item item) => item.GetLabelOrDefault(SequenceLabel, double.NegativeInfinity);
        private string Group(Item item) => string.IsNullOrEmpty(GroupLabel) || !item.HasLabel(GroupLabel) ? null : item.GetLabelText(GroupLabel);

        public override bool Receive(Item theItem)
        {
            int lane, at;
            if (IsArriving(theItem))
            {
                // its place waits for it, and its turn: ahead of the items that took theirs after it (another carrier, a
                // direct entry came first), never ahead of a front already released
                lane = laneOf[theItem];
                arriving[lane].Remove(theItem);
                var l = lanes[lane];
                at = l.Count;
                while (at > 0 && joined[l[at - 1]] > joined[theItem] && !(at == 1 && leaving.Contains(l[0]))) at--;
            }
            else
            {
                lane = LaneFor(theItem);
                if (lane < 0) return false;
                placeOf[theItem] = FreePlace(lane);
                laneOf[theItem] = lane;
                joined[theItem] = lastJoin[lane] = ++joins;
                at = lanes[lane].Count;
            }
            laneEntries[lane]++;
            Item was = null;
            if (at == 0 && lanes[lane].Count > 0) { was = lanes[lane][0]; frontSince.Remove(was); }   // no longer the front
            lanes[lane].Insert(at, theItem);
            double now = simClock.GetSimulationTime();
            if (at == 0) frontSince[theItem] = now;
            if (LaneTravelTime > 0) cameIn[theItem] = now;
            vElement.LoadItem(theItem);
            if (at == 0) StartFrontWait(theItem);
            if (was != null) EndFrontWait(was);
            // released in a same-time event: not inside the hand-over that brought the item (no re-entry upstream)
            if (!releaseScheduled) { releaseScheduled = true; ScheduleWork(new ActionEvent(() => { releaseScheduled = false; Release(); }), 0); }
            UpdateState();
            return true;
        }

        private readonly Dictionary<Item, WorkHandle> frontWaits = new Dictionary<Item, WorkHandle>();

        // its wait at the front may run out: the release is tried then
        private void StartFrontWait(Item front)
        {
            if (MaxWait > 0) frontWaits[front] = ScheduleWork(new ActionEvent(() => Release()), MaxWait);
        }

        // It is not the front any more: its wait is over, and no work in hand that a stop would wait for. Called once the wait of the
        // front after it has started, which is.
        private void EndFrontWait(Item item)
        {
            if (!frontWaits.TryGetValue(item, out var wait)) return;
            frontWaits.Remove(item);
            wait.Cancel();
        }

        // The lane an entering item takes by the rule (−1: the bank is full).
        private int LaneFor(Item item)
        {
            int shortest = -1, empty = -1;
            for (int i = 0; i < lanes.Length; i++)
            {
                if (Taken(i) >= LaneCapacity) continue;
                // an empty lane: the first, or spread, the one joined the longest ago
                if (Taken(i) == 0 && (empty < 0 || (SpreadEmptyLanes && lastJoin[i] < lastJoin[empty]))) empty = i;
                if (shortest < 0 || Taken(i) < Taken(shortest)) shortest = i;
            }
            if (shortest < 0) return -1;
            if (LaneRule == ResequencingLaneRule.Shortest) return shortest;
            if (LaneRule == ResequencingLaneRule.SameGroupTail)
            {
                string g = Group(item);
                if (g != null)
                    for (int i = 0; i < lanes.Length; i++)
                        if (Taken(i) > 0 && Taken(i) < LaneCapacity && Group(Tail(i)) == g) return i;
                // sorting by colour: a new lane for its group before mixing groups
                if (g != null && ReleaseRule == ResequencingReleaseRule.GroupRuns && empty >= 0) return empty;
            }
            // the lane whose tail is the highest sequence number below the item's
            double s = Seq(item);
            int fit = -1; double fitTail = double.NegativeInfinity;
            for (int i = 0; i < lanes.Length; i++)
            {
                if (Taken(i) == 0 || Taken(i) >= LaneCapacity) continue;
                double tail = Seq(Tail(i));
                if (tail < s && tail > fitTail) { fit = i; fitTail = tail; }
            }
            if (fit >= 0) return fit;
            return empty >= 0 ? empty : shortest;
        }

        // The first place of a lane no item there or on its way there has (one exists: the lane has room).
        private int FreePlace(int lane)
        {
            usedPlaces.Clear();
            foreach (var it in lanes[lane]) usedPlaces.Add(placeOf[it]);
            foreach (var it in arriving[lane]) usedPlaces.Add(placeOf[it]);
            int k = 0;
            while (usedPlaces.Contains(k)) k++;
            return k;
        }

        private string NodeOf(int lane, int place)
        {
            var nodes = SlotNodes;
            int i = lane * LaneCapacity + place;
            return nodes != null && place >= 0 && i < nodes.Count && !string.IsNullOrEmpty(nodes[i]) ? nodes[i] : Location;
        }

        /// <summary>With <see cref="SlotNodes"/>, the node of the place the item's lane gives it — chosen now, when its carrier
        /// sets off, by the lane rule, and kept for it until it comes (the same answer when asked again); else, or with no lane
        /// free, the bank's <see cref="Element.Location"/>.</summary>
        public override string ArrivalNodeFor(Item item)
        {
            if (item == null || SlotNodes == null || SlotNodes.Count == 0) return Location;
            if (laneOf.TryGetValue(item, out int known)) return NodeOf(known, placeOf[item]);
            int lane = LaneFor(item);
            if (lane < 0) return Location;
            placeOf[item] = FreePlace(lane);
            laneOf[item] = lane;
            joined[item] = lastJoin[lane] = ++joins;
            arriving[lane].Add(item);
            return NodeOf(lane, placeOf[item]);
        }

        /// <summary>The node of the place already kept for <paramref name="item"/>, else the bank's location.</summary>
        public override string ExpectedArrivalNodeFor(Item item)
            => item == null || SlotNodes == null || !laneOf.TryGetValue(item, out int lane) ? Location : NodeOf(lane, placeOf[item]);

        /// <summary>With <see cref="SlotNodes"/>, the node of the item's place (its carrier takes it there); else the bank's
        /// <see cref="Element.Location"/>.</summary>
        public override string DepartureNodeFor(Item item)
        {
            if (item == null || SlotNodes == null || !laneOf.TryGetValue(item, out int lane)) return PickupLocation ?? Location;
            return NodeOf(lane, placeOf[item]);
        }

        internal override IReadOnlyList<string> KnownPlaces(bool collected) => SlotNodes != null && SlotNodes.Count > 0 ? null : base.KnownPlaces(collected);

        /// <summary>The carrier of the output loads <paramref name="item"/>, a released front: it leaves now.</summary>
        public override bool SendHeldItem(Item item)
        {
            if (item == null || IsArriving(item) || !laneOf.TryGetValue(item, out int lane) || lanes[lane].Count == 0 || lanes[lane][0] != item)
                return false;
            if (!SendOut(item)) return false;
            // released before (it waited for its carrier), or loaded within its own offer (a free carrier, no time): the
            // decision is taken now — it is the expected number or behind / past it, as the release chose
            if (!leaving.Remove(item)) Commit(item, Seq(item) == expected);
            Remove(lane, item);
            UpdateState();
            NotifyInput();
            // the next decision, now that it has left (a same-time event: not inside its carrier's hand-over)
            if (!releaseScheduled) { releaseScheduled = true; ScheduleWork(new ActionEvent(() => { releaseScheduled = false; Release(); }), 0); }
            return true;
        }

        /// <summary>Retries the release (the output may take an item now).</summary>
        public override bool Unblock() => Release();

        // Releases what may leave now, while the output takes it. True if at least one item left.
        private bool Release()
        {
            if (releasing) return false;
            releasing = true;
            bool any = false;
            try
            {
                while (true)
                {
                    int lane = NextLane(out bool inSequence);
                    if (lane < 0) break;
                    Item item = lanes[lane][0];
                    if (GetOutput() == null) break;
                    if (!RolledDown(item)) break;
                    if (SendOut(item))
                    {
                        Commit(item, inSequence);
                        Remove(lane, item);
                        any = true;
                        continue;
                    }
                    // carried by resources: released now, it waits in its place for its carrier (SendHeldItem), the next
                    // decision once it has left; loaded within the offer, it has left already (the next is scheduled)
                    if (AwaitsCarrier(item) && lanes[lane].Count > 0 && lanes[lane][0] == item)
                    {
                        Commit(item, inSequence);
                        leaving.Add(item);
                    }
                    break;
                }
            }
            finally { releasing = false; }
            UpdateState();
            if (any) NotifyInput();
            return any;
        }

        // true when the item has rolled down its lane (LaneTravelTime after it came in); else the release is retried then
        private bool RolledDown(Item item)
        {
            if (!(LaneTravelTime > 0) || !cameIn.TryGetValue(item, out double t)) return true;
            double left = t + LaneTravelTime - simClock.GetSimulationTime();
            if (left <= SimTime.Epsilon) return true;
            double at = simClock.GetSimulationTime() + left;
            if (at < travelAt - SimTime.Epsilon)
            {
                travelAt = at;
                ScheduleWork(new ActionEvent(() => { if (travelAt <= at + SimTime.Epsilon) travelAt = double.PositiveInfinity; Release(); }), left);
            }
            return false;
        }

        // The lane whose front leaves next (−1: none may leave now); inSequence: it is the expected one or behind it.
        private int NextLane(out bool inSequence)
        {
            inSequence = true;
            if (leaving.Count > 0) return -1;   // a released front still waits for its carrier: one decision at a time
            if (ReleaseRule == ResequencingReleaseRule.GroupRuns) return NextLaneByGroup(out inSequence);
            int expectedLane = -1, late = -1;
            for (int i = 0; i < lanes.Length; i++)
            {
                if (lanes[i].Count == 0) continue;
                double s = Seq(lanes[i][0]);
                if (s == expected && expectedLane < 0) expectedLane = i;
                else if (s < expected && (late < 0 || s < Seq(lanes[late][0]))) late = i;
            }
            if (late >= 0) { inSequence = false; return late; }   // already behind: no reason to hold it
            if (expectedLane >= 0) return expectedLane;
            if (!Full && !OldestFrontTimedOut()) return -1;     // wait for the expected number
            // give up on it: the same group as the last released, else the lowest sequence number
            inSequence = false;
            int best = -1;
            for (int pass = 0; pass < 2 && best < 0; pass++)
                for (int i = 0; i < lanes.Length; i++)
                {
                    if (lanes[i].Count == 0) continue;
                    if (pass == 0 && (lastGroup == null || Group(lanes[i][0]) != lastGroup)) continue;
                    if (best < 0 || Seq(lanes[i][0]) < Seq(lanes[best][0])) best = i;
                }
            return best;
        }

        // Colour sorting: the longest-waiting front past its max wait, else the front that extends the run, else the front
        // that starts the longest next run (−1: the bank is empty).
        private int NextLaneByGroup(out bool inSequence)
        {
            inSequence = false;
            int pick = -1;
            if (MaxWait > 0)
            {
                double now = simClock.GetSimulationTime(), since = double.PositiveInfinity;
                for (int i = 0; i < lanes.Length; i++)
                    if (lanes[i].Count > 0 && frontSince.TryGetValue(lanes[i][0], out double t) && now - t >= MaxWait - SimTime.Epsilon && t < since)
                    { pick = i; since = t; }
            }
            bool runFull = MaxRun > 0 && runLength >= MaxRun;
            if (pick < 0 && lastGroup != null && !runFull)
                for (int i = 0; i < lanes.Length; i++)
                    if (lanes[i].Count > 0 && Group(lanes[i][0]) == lastGroup && (pick < 0 || Seq(lanes[i][0]) < Seq(lanes[pick][0]))) pick = i;
            // a new run: with a minimum stock, only once the bank holds it (or is full)
            if (pick < 0 && MinStock > 0 && GetQueueLength() < MinStock && !Full) return -1;
            if (pick < 0)
            {
                // a group's next run: its items at the fronts and right behind them, over all its lanes (capped at a block)
                promise.Clear();
                bool otherGroup = false;
                for (int i = 0; i < lanes.Length; i++)
                {
                    if (lanes[i].Count == 0) continue;
                    string g = Group(lanes[i][0]);
                    if (g != lastGroup) otherGroup = true;
                    if (g == null) continue;
                    int n = 0;
                    while (n < lanes[i].Count && Group(lanes[i][n]) == g) n++;
                    promise[g] = (promise.TryGetValue(g, out int p) ? p : 0) + n;
                }
                bool skipLast = runFull && lastGroup != null && otherGroup;   // the block is complete: change group
                int bestPromise = 0;
                for (int i = 0; i < lanes.Length; i++)
                {
                    if (lanes[i].Count == 0) continue;
                    string g = Group(lanes[i][0]);
                    if (skipLast && g == lastGroup) continue;
                    int p = g == null ? 1 : promise[g];
                    if (MaxRun > 0) p = Math.Min(p, MaxRun);
                    if (pick < 0 || p > bestPromise || (p == bestPromise && Seq(lanes[i][0]) < Seq(lanes[pick][0]))) { pick = i; bestPromise = p; }
                }
            }
            if (pick >= 0) inSequence = Seq(lanes[pick][0]) == expected;
            return pick;
        }

        private readonly Dictionary<string, int> promise = new Dictionary<string, int>();

        private bool OldestFrontTimedOut()
        {
            if (!(MaxWait > 0)) return false;
            double now = simClock.GetSimulationTime();
            foreach (var l in lanes)
                if (l.Count > 0 && frontSince.TryGetValue(l[0], out double t) && now - t >= MaxWait - SimTime.Epsilon) return true;
            return false;
        }

        // The release decision: the counters, the expected number and the group move on (when the item leaves, or when its
        // carrier is asked for).
        private void Commit(Item item, bool inSequence)
        {
            double s = Seq(item);
            if (inSequence) ReleasedInSequence++; else OutOfSequence++;
            if (s >= expected) expected = s + 1;   // a late item leaves the expected number where it is
            string g = Group(item);
            if (!anyReleased || g != lastGroup) GroupRuns++;
            runLength = runLength > 0 && g != null && g == lastGroup ? runLength + 1 : 1;
            lastGroup = g; anyReleased = true;
        }

        // The front leaves its lane and its place: the next front's wait starts.
        private void Remove(int lane, Item item)
        {
            lanes[lane].RemoveAt(0);
            frontSince.Remove(item);
            laneOf.Remove(item); placeOf.Remove(item); joined.Remove(item); cameIn.Remove(item);
            double now = simClock.GetSimulationTime();
            if (lanes[lane].Count > 0)
            {
                frontSince[lanes[lane][0]] = now;
                StartFrontWait(lanes[lane][0]);
            }
            vElement.UnloadItem(item);
            vElement.ReportState("Exit");
            EndFrontWait(item);
        }

        private void UpdateState()
            => SetState(GetQueueLength() == 0 ? ElementState.IDLE : ElementState.BLOCKED);

        public void ReportMetrics(Action<string, double> set)
        {
            int released = ReleasedInSequence + OutOfSequence;
            set(Results.ResultMetrics.ReleasedInSequence, ReleasedInSequence);
            set(Results.ResultMetrics.OutOfSequence, OutOfSequence);
            set(Results.ResultMetrics.SequenceAdherence, released > 0 ? (double)ReleasedInSequence / released : 0);
            set(Results.ResultMetrics.GroupRuns, GroupRuns);
            set(Results.ResultMetrics.GroupRunAvg, GroupRuns > 0 ? (double)released / GroupRuns : 0);
            for (int i = 0; i < laneEntries.Length; i++) set(Results.ResultMetrics.LaneEntries(i), laneEntries[i]);
        }
    }
}
