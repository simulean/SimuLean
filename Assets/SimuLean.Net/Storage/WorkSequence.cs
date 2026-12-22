using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Collections;
using SimuLean.Resources;

namespace SimuLean.Storage
{
    /// <summary>What one step of a work sequence does.</summary>
    public enum SequenceStepKind
    {
        /// <summary>Take the load out (a discharge): to the member's riding buffer, else its I/O node.</summary>
        Retrieve,
        /// <summary>Put a load in (a load move): it comes in from upstream when its step is due.</summary>
        Store,
        /// <summary>Move a stored load to another lane (a hatch cover to its park and back).</summary>
        Relocate,
        /// <summary>The member waits a time (a lashing pause).</summary>
        Pause,
    }

    /// <summary>One step of a storage's work sequence: which member does it, in which order, on which load.</summary>
    public sealed class SequenceStep
    {
        public SequenceStep(double order, string member, SequenceStepKind kind, string id, string lane = null, double time = 0)
        {
            if (string.IsNullOrWhiteSpace(member)) throw new ArgumentException("A sequence step needs its member.", nameof(member));
            Order = order; Member = member.Trim(); Kind = kind;
            Id = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
            Lane = string.IsNullOrWhiteSpace(lane) ? null : lane.Trim();
            Time = time;
            if (kind != SequenceStepKind.Pause && Id == null)
                throw new ArgumentException($"A {kind} step of '{Member}' (order {order}) needs the id of its load.", nameof(id));
            if (kind == SequenceStepKind.Relocate && Lane == null)
                throw new ArgumentException($"A Relocate step of '{Member}' (order {order}) needs the lane it moves '{Id}' to.", nameof(lane));
            if (kind == SequenceStepKind.Pause && !(time >= 0))
                throw new ArgumentException($"A Pause step of '{Member}' (order {order}) needs a time ≥ 0.", nameof(time));
        }

        /// <summary>Its place in the member's sequence (steps of one member run by ascending order; ties: as given).</summary>
        public double Order { get; }
        /// <summary>The team member that does it.</summary>
        public string Member { get; }
        public SequenceStepKind Kind { get; }
        /// <summary>The load's identifier: the value of the storage's <see cref="StorageSystem.SequenceLabel"/> label.</summary>
        public string Id { get; }
        /// <summary>The lane a Store puts the load in (null: the location policy chooses) or a Relocate moves it to.</summary>
        public string Lane { get; }
        /// <summary>A Pause's time.</summary>
        public double Time { get; }

        public override string ToString() => $"{Order.ToString(CultureInfo.InvariantCulture)} {Member} {Kind} {Id ?? ""}{(Lane != null ? " → " + Lane : "")}";

        /// <summary>The kind a table names: <c>retrieve</c>, <c>store</c>, <c>relocate</c> or <c>pause</c> (any case).</summary>
        public static bool TryKind(string text, out SequenceStepKind kind)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "retrieve": kind = SequenceStepKind.Retrieve; return true;
                case "store": kind = SequenceStepKind.Store; return true;
                case "relocate": kind = SequenceStepKind.Relocate; return true;
                case "pause": kind = SequenceStepKind.Pause; return true;
            }
            kind = default;
            return false;
        }

        /// <summary>A load identifier as compared: a number in one canonical form (so <c>7</c> and <c>7.0</c> match), any
        /// other text trimmed.</summary>
        internal static string Key(string id)
        {
            if (id == null) return null;
            id = id.Trim();
            return double.TryParse(id, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v.ToString("R", CultureInfo.InvariantCulture) : id;
        }
    }

    /// <summary>
    /// The work sequence of a storage served by cranes (a ship's discharge / load list per quay crane): each member of its
    /// <see cref="Transport"/> team works its own steps one at a time, in order (see <see cref="SetWorkSequence"/>).
    /// </summary>
    public partial class StorageSystem
    {
        private List<SequenceStep> sequence;
        private readonly Dictionary<string, MemberWork> crews = new Dictionary<string, MemberWork>(StringComparer.Ordinal);
        private readonly List<MemberWork> crewOrder = new List<MemberWork>();
        // pending Store steps by load id (the gate of Receive), and their loads that an upstream element has offered
        private readonly Dictionary<string, SequenceStep> pendingStores = new Dictionary<string, SequenceStep>(StringComparer.Ordinal);
        private readonly HashSet<string> offered = new HashSet<string>(StringComparer.Ordinal);
        // a retrieved load of the sequence and the member that took it out (its riding buffer takes it)
        private readonly Dictionary<Item, string> retrievedBy = new Dictionary<Item, string>();
        private readonly Dictionary<string, Item> stockById = new Dictionary<string, Item>(StringComparer.Ordinal);
        private bool stockIndexed;   // stockById is kept up to date from its first lookup
        private readonly List<StorageSystem> watchedSources = new List<StorageSystem>();
        private bool wakeScheduled;
        private int sequenceRun;
        private SequenceRouting sequenceRouting;
        private readonly List<StorageSystem> lookAheadFrom = new List<StorageSystem>();

        /// <summary>True when it has a work sequence.</summary>
        public bool HasWorkSequence => sequence != null && sequence.Count > 0;

        /// <summary>Its work sequence (null = none), as given.</summary>
        public IReadOnlyList<SequenceStep> WorkSequence => sequence;

        /// <summary>The load label whose value a step's <see cref="SequenceStep.Id"/> names (default <c>id</c>).</summary>
        public string SequenceLabel { get; set; } = DefaultSequenceLabel;

        /// <summary>Default <see cref="SequenceLabel"/>.</summary>
        public const string DefaultSequenceLabel = "id";

        /// <summary>Dual cycling: after a retrieve a member takes the first store of its sequence whose load is already
        /// offered — before its next relocate or pause, and not into a lane an earlier retrieve still has to empty — so its
        /// trip back carries a load; after a store, its first retrieve. Off: every member works its steps strictly in order.</summary>
        public bool DualCycle { get; set; }

        /// <summary>A member whose next step must wait before it starts (a retrieve while its platform is full, a store
        /// while its load is not there) waits where that step starts — the retrieve's lane, the store's lane when the step
        /// names it —: it travels there empty at once (its rail's rules hold), then waits in STARVED_VEHICLE. Off by default:
        /// it waits where it is.</summary>
        public bool ApproachBeforeStart { get; set; }

        /// <summary>How many of each member's next store loads are asked for ahead (0 = none): each is retrieved from the
        /// first storage of <see cref="LookAheadFrom"/> that holds it (its output carries it on).</summary>
        public int LookAhead { get; set; }

        /// <summary>The storages a look-ahead asks for the store loads (a terminal's yard blocks).</summary>
        public IList<StorageSystem> LookAheadFrom => lookAheadFrom;

        /// <summary>Steps done since the warm-up: retrieves and stores (<c>moves</c>), stores whose member came straight from a
        /// retrieve (<c>dual_cycles</c>), relocates (<c>hatch_moves</c>).</summary>
        public int SequenceMoves { get; private set; }
        public int DualCycles { get; private set; }
        public int HatchMoves { get; private set; }

        /// <summary>When the run started the sequence and when its last step ended (NaN until every step is done).</summary>
        public double SequenceStartTime { get; private set; } = double.NaN;
        public double SequenceEndTime { get; private set; } = double.NaN;

        /// <summary>The time the whole sequence took (<c>ship_turn</c>); NaN until every step is done.</summary>
        public double SequenceTurnTime => SequenceEndTime - SequenceStartTime;

        /// <summary>The steps of one member not done yet (its current one first), for views and tests.</summary>
        public IReadOnlyList<SequenceStep> PendingSteps(string member)
        {
            if (!crews.TryGetValue(member ?? "", out MemberWork mw)) return Array.Empty<SequenceStep>();
            var list = new List<SequenceStep>();
            if (mw.Current != null) list.Add(mw.Current);
            list.AddRange(mw.Pending);
            return list;
        }

        /// <summary>
        /// Sets the work sequence (null or empty = none). Each member of the <see cref="Transport"/> team named by a step
        /// works its steps one at a time, by ascending <see cref="SequenceStep.Order"/>:
        /// <list type="bullet">
        /// <item><b>Retrieve</b>: the load is taken out by that member — its blockers re-homed by it too — and delivered to the
        /// buffer of the output that rides on the member (<see cref="Element.Ride"/>; else its I/O node), where it leaves
        /// through the output link. The member starts only when that buffer has room, and waits in
        /// <see cref="ResourceStates.STARVED_VEHICLE"/> meanwhile (its platform is full: the vehicles have not taken the loads).</item>
        /// <item><b>Store</b>: the load is let in only when its step is due (an upstream element offering it earlier keeps it:
        /// an <c>AnyAccepted</c> queue offers the others); the member waits in STARVED_VEHICLE until it is there, then takes it
        /// at the riding buffer it came from (else the I/O node) to its lane (the step's, else the location policy's).</item>
        /// <item><b>Relocate</b>: <see cref="Relocate(Item, string, Action{Item})"/> by that member.</item>
        /// <item><b>Pause</b>: the member waits the step's time (WAITING).</item>
        /// </list>
        /// A step whose load is not there yet waits for it (a warning names it once). The sequence restarts with the run.
        /// </summary>
        public void SetWorkSequence(IEnumerable<SequenceStep> steps)
        {
            sequence = steps == null ? null : new List<SequenceStep>(steps);
            if (sequence != null && sequence.Count == 0) sequence = null;
        }

        /// <summary>The members its sequence names (for the build's checks).</summary>
        public IEnumerable<string> SequenceMembers
        {
            get
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                if (sequence != null) foreach (var s in sequence) if (seen.Add(s.Member)) yield return s.Member;
            }
        }

        // One member's part of the sequence.
        private sealed class MemberWork
        {
            public string Member;
            public readonly List<SequenceStep> Pending = new List<SequenceStep>();
            public SequenceStep Current;
            public bool Started;                 // the current step's work was asked for
            public bool DualNow;                 // the current store came straight after a retrieve
            public SequenceStepKind? Last;       // the kind of the last step done
            public TaskExecutor Executor;        // the member, once it got a task of the sequence
            public TaskSequence Task;            // its current task of the sequence
            public Item Arrived;                 // the current store's load, in the storage
            public StorageLane ArrivedLane;
            public StoredItem ArrivedRecord;
            public readonly HashSet<SequenceStep> Asked = new HashSet<SequenceStep>();   // look-ahead requested
            public readonly HashSet<SequenceStep> Warned = new HashSet<SequenceStep>();
        }

        // ── run ──────────────────────────────────────────────────────────────

        private void StartSequence()
        {
            sequenceRun++;
            crews.Clear(); crewOrder.Clear(); pendingStores.Clear(); offered.Clear(); retrievedBy.Clear(); stockById.Clear();
            stockIndexed = false;
            // a load reaching a look-ahead source wakes the sequence: a member may be waiting for exactly that load
            foreach (StorageSystem w in watchedSources) w.Stocked -= SourceStocked;
            watchedSources.Clear();
            if (HasWorkSequence && LookAhead > 0)
                foreach (StorageSystem source in lookAheadFrom) { source.Stocked += SourceStocked; watchedSources.Add(source); }
            wakeScheduled = false;
            SequenceMoves = 0; DualCycles = 0; HatchMoves = 0;
            SequenceStartTime = simClock.GetSimulationTime();
            SequenceEndTime = double.NaN;
            if (!HasWorkSequence) return;
            // each member's steps by ascending order, ties as given (a stable sort)
            var indexed = new List<KeyValuePair<int, SequenceStep>>();
            for (int i = 0; i < sequence.Count; i++) indexed.Add(new KeyValuePair<int, SequenceStep>(i, sequence[i]));
            indexed.Sort((a, b) => { int c = a.Value.Order.CompareTo(b.Value.Order); return c != 0 ? c : a.Key.CompareTo(b.Key); });
            foreach (var kv in indexed)
            {
                SequenceStep s = kv.Value;
                if (!crews.TryGetValue(s.Member, out MemberWork mw))
                {
                    mw = new MemberWork { Member = s.Member };
                    crews[s.Member] = mw;
                    crewOrder.Add(mw);
                }
                mw.Pending.Add(s);
                if (s.Kind == SequenceStepKind.Store) pendingStores[SequenceStep.Key(s.Id)] = s;
            }
            int thisRun = sequenceRun;
            // after the run's start: an initial stock placed at the start is in its lanes
            simClock.Schedule(() =>
            {
                if (thisRun != sequenceRun) return;
                foreach (MemberWork mw in crewOrder) { Advance(mw); LookAheadFor(mw); }
            }, 0);
        }

        // The member's next step, when it has none under way.
        private void Advance(MemberWork mw)
        {
            if (mw.Current != null) { TryStart(mw); return; }
            if (mw.Pending.Count == 0) { CheckFinished(); return; }
            SequenceStep step = Choose(mw);
            mw.Pending.Remove(step);
            mw.Current = step;
            mw.Started = false;
            mw.DualNow = step.Kind == SequenceStepKind.Store && mw.Last == SequenceStepKind.Retrieve;
            if (step.Kind == SequenceStepKind.Store)
            {
                // a load offered earlier may have gone elsewhere: the input is asked again, and one still there comes in
                offered.Remove(SequenceStep.Key(step.Id));
                GetInputLater();
            }
            TryStart(mw);
        }

        private SequenceStep Choose(MemberWork mw)
        {
            if (!DualCycle) return mw.Pending[0];
            // alternate within the stretch before the next relocate or pause
            int barrier = 0;
            while (barrier < mw.Pending.Count && (mw.Pending[barrier].Kind == SequenceStepKind.Retrieve || mw.Pending[barrier].Kind == SequenceStepKind.Store))
                barrier++;
            SequenceStepKind want = mw.Last == SequenceStepKind.Retrieve ? SequenceStepKind.Store : SequenceStepKind.Retrieve;
            for (int i = 0; i < barrier; i++)
            {
                SequenceStep s = mw.Pending[i];
                if (s.Kind != want) continue;
                if (want == SequenceStepKind.Store && !StoreReady(s)) continue;
                return s;
            }
            return mw.Pending[0];
        }

        // A store taken ahead of its turn: its load is offered upstream now, and no earlier retrieve still has to empty its lane.
        private bool StoreReady(SequenceStep store)
        {
            if (!offered.Contains(SequenceStep.Key(store.Id))) return false;
            if (store.Lane == null) return true;
            foreach (MemberWork other in crewOrder)
            {
                if (IsEarlierRetrieveIn(other.Current, store, store.Lane)) return false;
                foreach (SequenceStep s in other.Pending)
                    if (IsEarlierRetrieveIn(s, store, store.Lane)) return false;
            }
            return true;
        }

        private bool IsEarlierRetrieveIn(SequenceStep s, SequenceStep store, string laneId)
        {
            if (s == null || s.Kind != SequenceStepKind.Retrieve || !(s.Order < store.Order)) return false;
            Item item = FindStored(s.Id);
            return item != null && records.TryGetValue(item, out StoredItem rec) && rec.LaneId == laneId;
        }

        // Starts the current step's work if it can start now (otherwise it is tried again when the storage changes).
        private void TryStart(MemberWork mw)
        {
            SequenceStep step = mw.Current;
            if (step == null || mw.Started) return;
            switch (step.Kind)
            {
                case SequenceStepKind.Retrieve: StartRetrieve(mw, step); break;
                case SequenceStepKind.Store: StartStore(mw, step); break;
                case SequenceStepKind.Relocate: StartRelocate(mw, step); break;
                case SequenceStepKind.Pause: StartPause(mw, step); break;
            }
        }

        private MoveOptions OptionsOf(MemberWork mw) => new MoveOptions
        {
            Member = mw.Member,
            Assigned = (executor, task) => { mw.Executor = executor; mw.Task = task; },
            Approach = ApproachBeforeStart,
        };

        private void StartRetrieve(MemberWork mw, SequenceStep step)
        {
            Item item = FindStored(step.Id);
            if (item == null || !records.TryGetValue(item, out StoredItem target)) { NotThere(mw, step); return; }
            MoveOptions options = OptionsOf(mw);
            options.StartWhen = () => OutputHasRoom(item, mw.Member);
            options.EndWhen = () => !IsOutbound(item);
            string laneNode = NodeOf(GetLane(target.LaneId));
            string drop = DropPoint(item, mw.Member, laneNode) ?? IoNodeFor(item);
            CheckZone(mw.Member, step, laneNode, drop);
            retrievedBy[item] = mw.Member;
            if (!TryRetrieve(target, left => Done(mw, step), drop, options))
            {
                retrievedBy.Remove(item);
                return;   // its lane is busy or a blocker has no home: tried again when the storage changes
            }
            mw.Started = true;
        }

        private void StartRelocate(MemberWork mw, SequenceStep step)
        {
            Item item = FindStored(step.Id);
            if (item == null) { NotThere(mw, step); return; }
            if (GetLane(step.Lane) == null)
                throw new InvalidOperationException($"Storage '{Name}': the work sequence moves '{step.Id}' to lane '{step.Lane}', which it does not have.");
            if (records.TryGetValue(item, out StoredItem at)) CheckZone(mw.Member, step, NodeOf(GetLane(at.LaneId)), NodeOf(GetLane(step.Lane)));
            if (Relocate(item, step.Lane, moved => Done(mw, step), OptionsOf(mw))) mw.Started = true;
        }

        private void StartPause(MemberWork mw, SequenceStep step)
        {
            mw.Started = true;
            var task = new TaskSequence(TaskType.Other, this, "Pause " + mw.Member) { Preemptable = false };
            task.Delay(step.Time).Callback(() => Done(mw, step));
            AskMember(mw, task);
        }

        private void StartStore(MemberWork mw, SequenceStep step)
        {
            mw.Started = true;
            var task = new TaskSequence(TaskType.Transport, this, "Store " + step.Id) { Preemptable = false };
            // it waits for its load where it is (starved for a vehicle), then takes it to its lane
            string approach = ApproachBeforeStart && step.Lane != null && GetLane(step.Lane) != null ? NodeOf(GetLane(step.Lane)) : null;
            task.HoldUntil(() => mw.Arrived != null, ResourceStates.STARVED_VEHICLE, approach)
                .Expand(t => StoreSteps(t, mw, step));
            AskMember(mw, task);
        }

        /// <summary>The place a step of <paramref name="member"/> picks up at or drops at that lies outside the member's rail
        /// zone (a rail team with <c>assignByZone</c>), or null when both lie inside (or the team has no zones). The list
        /// names the member and the zone would never offer it the work: a model error, never a wait.</summary>
        internal string OutsideZone(string member, string from, string to)
        {
            RailZone rail = Transport?.Dispatcher.Rail;
            if (rail == null || !rail.AssignByZone) return null;
            TaskExecutor executor = null;
            foreach (TaskExecutor m in Transport.Dispatcher.Members) if (m.Name == member) { executor = m; break; }
            if (executor == null) return null;
            if (from != null && !rail.Serves(executor, new ResourceRequest(this, TaskType.Transport, Probe) { Location = from })) return from;
            if (to != null && !rail.Serves(executor, new ResourceRequest(this, TaskType.Transport, Probe) { Location = to })) return to;
            return null;
        }

        // a request only asked whether a member's zone holds a place; never sent
        private static void Probe(ResourceRequest r, IReadOnlyList<TaskExecutor> got) { }

        private void CheckZone(string member, SequenceStep step, string from, string to)
        {
            string outside = OutsideZone(member, from, to);
            if (outside == null) return;
            var (zf, zt) = Transport.Dispatcher.Rail.ZoneOf(FindMember(member));
            throw new InvalidOperationException($"Storage '{Name}': work sequence step ({step}) takes crane '{member}' to '{outside}', outside " +
                                                $"its rail zone ({zf.ToString(CultureInfo.InvariantCulture)} to {zt.ToString(CultureInfo.InvariantCulture)} " +
                                                $"along {Transport.Dispatcher.Rail.Axis}): with rail.assignByZone it would never be given the move. " +
                                                "Give the step to the crane whose zone holds it, or widen the zone.");
        }

        private TaskExecutor FindMember(string member)
        {
            foreach (TaskExecutor m in Transport.Dispatcher.Members) if (m.Name == member) return m;
            return null;
        }

        private void AskMember(MemberWork mw, TaskSequence task)
        {
            var request = new ResourceRequest(this, task.Type, (r, got) =>
            {
                mw.Executor = got[0]; mw.Task = task;
                got[0].Execute(task);
            }, new ResourceRequirement(1, ListQuery.All.Where("name", ListOp.Equal, mw.Member), mw.Member));
            request.Location = mw.Executor?.Location;
            Transport.Dispatcher.Request(request);
        }

        private void StoreSteps(TaskSequence task, MemberWork mw, SequenceStep step)
        {
            Item item = mw.Arrived;
            StorageLane lane = mw.ArrivedLane;
            StoredItem record = mw.ArrivedRecord;
            string to = NodeOf(lane), from = PickUpPoint(item, mw.Member, to) ?? IoNodeFor(item);
            CheckZone(mw.Member, step, from, to);
            Func<double> load = MoveLoadTime != null ? () => MoveLoadTime(item) : (Func<double>)null;
            Func<double> unload = MoveUnloadTime != null ? () => MoveUnloadTime(item) : (Func<double>)null;
            if (from != null) task.Travel(from);
            task.Load(item, load);
            if (to != null) task.Travel(to);
            task.Unload(item, unload).Callback(() =>
            {
                putAwaysInProgress--;
                record.StoredTime = simClock.GetSimulationTime();
                lane.PlaceReserved(record);
                Listed(item);
                Published(item);
                mw.Arrived = null; mw.ArrivedLane = null; mw.ArrivedRecord = null;
                Done(mw, step);
            });
        }

        // A step whose load is not in the storage (not yet, or never): it waits; said once.
        private void NotThere(MemberWork mw, SequenceStep step)
        {
            // at the run's start the initial stock may still be coming in (its arrivals at time 0)
            if (simClock.GetSimulationTime() > SequenceStartTime && mw.Warned.Add(step))
                SimLog.Warning($"[SimuLean] Storage '{Name}': the work sequence of '{mw.Member}' waits for load '{step.Id}' " +
                               $"({step.Kind}), which is not stored here now; the member waits until it is.");
        }

        private void Done(MemberWork mw, SequenceStep step)
        {
            if (mw.Current != step) return;
            switch (step.Kind)
            {
                case SequenceStepKind.Retrieve: SequenceMoves++; break;
                case SequenceStepKind.Store:
                    SequenceMoves++;
                    if (mw.DualNow) DualCycles++;
                    pendingStores.Remove(SequenceStep.Key(step.Id));
                    break;
                case SequenceStepKind.Relocate: HatchMoves++; break;
            }
            mw.Last = step.Kind;
            mw.Current = null;
            mw.Started = false;
            mw.DualNow = false;
            int thisRun = sequenceRun;
            // the next step after this event (never inside the member's task step): a whole sequence without a team takes
            // no time, and would otherwise nest every step in the one before
            simClock.Schedule(() =>
            {
                if (thisRun != sequenceRun) return;
                Advance(mw);
                foreach (MemberWork other in crewOrder) LookAheadFor(other);
                WakeSequence();
            }, 0);
        }

        private void CheckFinished()
        {
            if (!double.IsNaN(SequenceEndTime)) return;
            foreach (MemberWork mw in crewOrder) if (mw.Current != null || mw.Pending.Count > 0) return;
            SequenceEndTime = simClock.GetSimulationTime();
        }

        // ── waking: a hold whose condition holds now goes on; a step that could not start is tried again ──

        private void WakeLater()
        {
            if (!HasWorkSequence || wakeScheduled) return;
            wakeScheduled = true;
            int thisRun = sequenceRun;
            simClock.Schedule(() => { wakeScheduled = false; if (thisRun == sequenceRun) WakeSequence(); }, 0);
        }

        private void SourceStocked() => WakeLater();

        private void WakeSequence()
        {
            foreach (MemberWork mw in crewOrder) LookAheadFor(mw);
            foreach (MemberWork mw in crewOrder)
            {
                TaskExecutor ex = mw.Executor;
                TaskStep st = ex?.CurrentStep;
                if (st != null && st.Kind == StepKind.Hold && st.Ready != null && ex.CurrentTask == mw.Task && st.Ready())
                    ex.Continue();
                if (mw.Current != null && !mw.Started) TryStart(mw);
            }
        }

        private void GetInputLater()
        {
            int thisRun = sequenceRun;
            simClock.Schedule(() => { if (thisRun == sequenceRun) GetInput()?.NotifyAvailable(this); }, 0);
        }

        // ── the gate of Receive: a load of a store step comes in only when that step is due ──

        private enum Gate { NotInSequence, Refuse, Take }

        private Gate SequenceGate(Item item, out MemberWork taker)
        {
            taker = null;
            string id = ItemKey(item);
            if (id == null || !pendingStores.TryGetValue(id, out SequenceStep step)) return Gate.NotInSequence;
            offered.Add(id);
            if (!crews.TryGetValue(step.Member, out MemberWork mw) || mw.Current != step || mw.Arrived != null) return Gate.Refuse;
            StorageLane lane = step.Lane != null ? GetLane(step.Lane) : null;
            if (step.Lane != null ? lane == null || !Accepts(lane, item) : StoreLane(item, step) == null) return Gate.Refuse;
            taker = mw;
            return Gate.Take;
        }

        // The lane the location policy gives a store's load, never one that still holds the load of an earlier retrieve (it
        // would be buried under the new one).
        private StorageLane StoreLane(Item item, SequenceStep step)
        {
            var candidates = new List<StorageLane>();
            foreach (StorageLane lane in lanes)
                if (Accepts(lane, item) && !HoldsEarlierRetrieve(lane, step) && PassesFilter(lane, item, IoNodeFor(item))) candidates.Add(lane);
            if (candidates.Count == 0) return null;
            return locationPolicy.SelectLane(candidates, item, BuildContext(IoNodeFor(item)));
        }

        private bool HoldsEarlierRetrieve(StorageLane lane, SequenceStep store)
        {
            foreach (MemberWork other in crewOrder)
            {
                if (IsEarlierRetrieveIn(other.Current, store, lane.LaneId)) return true;
                foreach (SequenceStep s in other.Pending)
                    if (IsEarlierRetrieveIn(s, store, lane.LaneId)) return true;
            }
            return false;
        }

        // A load of a due store step comes in: its place is reserved and its member, waiting for it, takes it there.
        private bool ReceiveStep(Item item, MemberWork mw)
        {
            SequenceStep step = mw.Current;
            StorageLane lane = step.Lane != null ? GetLane(step.Lane) : StoreLane(item, step);
            lane.Reserve(item);
            var record = new StoredItem { Item = item, StoredTime = simClock.GetSimulationTime() };
            records[item] = record;   // in no lane while it travels
            putAwaysInProgress++;
            mw.Arrived = item; mw.ArrivedLane = lane; mw.ArrivedRecord = record;
            offered.Remove(SequenceStep.Key(step.Id));
            WakeLater();
            return true;
        }

        // ── where the member puts down and picks up: the buffer that rides on it ──
        // The buffer's place where it will be when the member works the lane (`at`), not where the member stands as the step
        // starts: a crane starting a bay's first move from elsewhere (its start point, the bay before) picks the load at that
        // bay and sets it down on its platform there.

        private string DropPoint(Item item, string member, string at)
        {
            if (GetOutput() is GeneralLink link)
                foreach (Element d in link.Outputs)
                    if (d.Ride != null && d.Ride.Member.Name == member) return d.Ride.NearestTo(at);
            return null;
        }

        // the riding input among the storage's links in: a storage fed by several elements (a platform riding on each crane)
        // has one link per element, gathered in a fan-in
        private string PickUpPoint(Item item, string member, string at)
        {
            ILink input = GetInput();
            if (input is InputFanIn fan)
            {
                foreach (ILink link in fan.Links)
                    if (PickUpPoint(link, item, member, at) is string node) return node;
                return null;
            }
            return PickUpPoint(input, item, member, at);
        }

        private static string PickUpPoint(ILink input, Item item, string member, string at)
        {
            if (input is GeneralLink link)
                foreach (Element o in link.Origins)
                    if (o.Ride != null && o.Ride.Member.Name == member) return o.Ride.NearestTo(at);
            return null;
        }

        private Element RidingOutput(string member)
        {
            if (GetOutput() is GeneralLink link)
                foreach (Element d in link.Outputs)
                    if (d.Ride != null && d.Ride.Member.Name == member) return d;
            return null;
        }

        // Room for one more load where the member puts it down: its riding buffer, else any destination of the output.
        private bool OutputHasRoom(Item item, string member)
        {
            if (!(GetOutput() is GeneralLink link)) return true;
            if (IsOutputBlocked) return false;
            Element riding = RidingOutput(member);
            if (riding != null) return riding.CanAccept(item, this) && !HasOutboundFor(member);
            return link.CouldTake(item, this);
        }

        private bool HasOutboundFor(string member)
        {
            foreach (var kv in outbound)
                if (retrievedBy.TryGetValue(kv.Key, out string m) && m == member) return true;
            return false;
        }

        private bool IsOutbound(Item item)
        {
            foreach (var kv in outbound) if (kv.Key == item) return true;
            return false;
        }

        /// <summary>The routing of a storage with a work sequence: a load it retrieved for a member goes to the output that
        /// rides on that member (or waits for it); any other load as the storage's own routing says.</summary>
        private sealed class SequenceRouting : IOutputStrategy, IRoutingMemory
        {
            // the storage's own routing keeps its per-item choices until the item leaves
            public void Forget(Item item) => (owner.OwnOutputStrategy() as IRoutingMemory)?.Forget(item);

            private readonly StorageSystem owner;
            public SequenceRouting(StorageSystem owner) { this.owner = owner; }

            public int SelectOutput(List<Element> outputs, Item item, Element source, OutputStrategyContext context)
            {
                if (item != null && owner.retrievedBy.TryGetValue(item, out string member))
                    for (int i = 0; i < outputs.Count; i++)
                        if (outputs[i].Ride != null && outputs[i].Ride.Member.Name == member)
                            return outputs[i].CanAccept(item, source) ? i : -1;
                return owner.OwnOutputStrategy().SelectOutput(outputs, item, source, context);
            }
        }

        private IOutputStrategy OwnOutputStrategy() => base.GetOutputStrategy();

        /// <summary>With a work sequence and a plain output link, a load it retrieved goes to the buffer riding on the member
        /// that took it out; otherwise its routing.</summary>
        public override IOutputStrategy GetOutputStrategy()
            => HasWorkSequence && GetOutput() is GeneralLink ? (sequenceRouting ?? (sequenceRouting = new SequenceRouting(this))) : base.GetOutputStrategy();

        // ── look-ahead: the next store loads asked for from the storages that hold them ──

        private void LookAheadFor(MemberWork mw)
        {
            if (LookAhead <= 0 || lookAheadFrom.Count == 0) return;
            int n = 0;
            if (mw.Current != null && mw.Current.Kind == SequenceStepKind.Store) { n++; AskAhead(mw, mw.Current); }
            foreach (SequenceStep s in mw.Pending)
            {
                if (n >= LookAhead) break;
                if (s.Kind != SequenceStepKind.Store) continue;
                n++;
                AskAhead(mw, s);
            }
        }

        private void AskAhead(MemberWork mw, SequenceStep step)
        {
            if (mw.Asked.Contains(step)) return;
            foreach (StorageSystem source in lookAheadFrom)
            {
                Item item = source.FindStoredBy(SequenceLabel, step.Id);
                if (item == null) continue;
                if (source.RequestRetrieval(ListQuery.All.Where(e => e.Item == item), null)) mw.Asked.Add(step);
                return;   // held there: asked now, or tried again at the next step
            }
        }

        // ── finding a stored load by its id ──

        private string ItemKey(Item item) => item == null ? null : SequenceStep.Key(item.GetLabelText(SequenceLabel));

        /// <summary>A load of this storage's stock, in a lane and not being fetched, whose <paramref name="label"/> is
        /// <paramref name="id"/> (null: none).</summary>
        internal Item FindStoredBy(string label, string id)
        {
            string key = SequenceStep.Key(id);
            if (key == null) return null;
            if (label == SequenceLabel)
            {
                if (!stockIndexed) IndexStock();
                return stockById.TryGetValue(key, out Item indexed) && indexed != null && IsFree(indexed) ? indexed : null;
            }
            foreach (var kv in records)
                if (IsFree(kv.Key) && SequenceStep.Key(kv.Key.GetLabelText(label)) == key) return kv.Key;
            return null;
        }

        private Item FindStored(string id) => FindStoredBy(SequenceLabel, id);

        private bool IsFree(Item item)
            => records.TryGetValue(item, out StoredItem rec) && rec.LaneId != null && !retrieving.Contains(item) && !waitingPulls.Contains(item) && IsUnreserved(item);

        // the stock by id, kept from then on as loads join and leave it
        private void IndexStock()
        {
            foreach (var kv in records) IndexAdd(kv.Key);
            stockIndexed = true;
        }

        private void IndexAdd(Item item)
        {
            string key = ItemKey(item);
            if (key != null) stockById[key] = item;
        }

        private void IndexRemove(Item item)
        {
            string key = ItemKey(item);
            if (key != null && stockById.TryGetValue(key, out Item had) && had == item) stockById.Remove(key);
        }
    }
}
