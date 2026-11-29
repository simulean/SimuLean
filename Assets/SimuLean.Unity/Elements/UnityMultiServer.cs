using SimuLean;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity Component for MultiServer (infinite servers) Element.
    /// Supports input validation through configurable InputStrategy.
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Processors, "Multi-Server", Description = "Workstation with N parallel slots, per-slot statistics, optional operators", Prefab = "Multiserver.prefab", Order = 0)]
    public class UnityMultiServer : SElement, IVElement, IProcessResourceUser, ISetupUser, IViewState, IStagePlaces
    {
        [Tooltip("Setup (changeover) before an item's process: when, how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;

        IRandomSampler[] cycleTime;
        MultiServer theWorkstation;

        // where items are shown: one slot per server, side by side (in = start, out = end of the processing path)
        [Tooltip("Centre of the slots (where processing starts). Empty = the top of the element's footprint.")]
        public Transform inItemPosition;
        [Tooltip("Optional: each item moves from its slot towards here (same slot offset) while it is processed.")]
        public Transform outItemPosition;
        [Tooltip("Distance between the slots. 0 = automatic, from the size of the items.")]
        public float separation = 0f;

        // ── Delay Strategy ────────────────────────────────────────────
        [Tooltip("Delay strategy configuration - supports multiple distributions and label-based expressions")]
        public RandomProcessConfig delayStrategy = new RandomProcessConfig();

        [Tooltip("Number of servers (capacity)")]
        public int capacity = 1;

        [Tooltip("The look of the items it processes: an instance of this prefab replaces the item's visual when its " +
                 "processing starts — e.g. a plate kit becomes a panel. Empty = the item keeps its look.")]
        public GameObject outputItemPrefab;

        [Tooltip("How the held items are offered downstream. FIFO: only the first (a refused first item holds the rest back). " +
                 "Any Accepted: each item, oldest first, until a receiver accepts one — the receiver chooses with its input " +
                 "strategy (e.g. a Combiner's pull mode: the sub-block of its own block).")]
        public SimuLean.OfferOrder offerOrder = SimuLean.OfferOrder.FIFO;
        [Tooltip("Any Accepted: items offered per attempt (0 = every held item).")]
        [Min(0)] public int offerScan = 0;
        [Tooltip("Reserve room downstream before a job starts: the job waits (BLOCKED, its item inside, no resource taken) until " +
                 "a place at its next element can be promised, so the item never waits blocked after its process. A routing rule " +
                 "is evaluated at the start and kept. Behind a general, carrier or walk link (not a list).")]
        public bool reserveExit;




        // optional animator: "WorkInProgress" while a slot processes
        public Animator serverAnimator;

        // the items here at the last frame: a new one comes in through the entry (a box's door), one gone leaves by it
        private readonly HashSet<Item> present = new HashSet<Item>(), stillHere = new HashSet<Item>();

        // every frame after the clock's Update (it was FixedUpdate: 50 Hz, items stepping at higher frame rates)
        void LateUpdate()
        {
            if (theWorkstation == null)
                return;
            bool anyProcessing = PlaceItems();
            if (serverAnimator != null)
            {
                bool simPaused = UnitySimClock.Instance != null && UnitySimClock.Instance.SimPaused;
                serverAnimator.speed = simPaused ? 0f : 1f;
                serverAnimator.SetBool("WorkInProgress", anyProcessing);
            }
        }

        /// <summary>
        /// Places every item the server holds in its slot (the view's frame step; views only): those processing or blocked
        /// and those loaded but still waiting for their resources or setting up — they stood where they came from (at the
        /// buffer or the source) until their operator arrived. True when a slot is processing or blocked.
        /// </summary>
        public bool PlaceItems()
        {
            if (theWorkstation == null) return false;
            stillHere.Clear();

            // in process (or blocked), then those waiting for their resources or setting up — by index, nothing allocated
            bool anyProcessing = false;
            var working = theWorkstation.workInProgress;
            for (int i = 0; i < working.Count; i++) anyProcessing |= PlaceSlot(working[i]);
            var awaiting = theWorkstation.AwaitingResource;
            for (int i = 0; i < awaiting.Count; i++) anyProcessing |= PlaceSlot(awaiting[i]);

            // the ones gone: a person out through the door too (its walk starts from here)
            foreach (var it in present)
                if (!stillHere.Contains(it) && it.vItem is GameObject g && g != null && g.GetComponent<PersonAnimator>() is PersonAnimator leaving)
                {
                    var entry = Entry;
                    if (entry != null) leaving.LeaveVia(entry.position);
                }
            present.Clear();
            present.UnionWith(stillHere);
            return anyProcessing;
        }

        // the station model's entry (a box's door): looked up only when a person comes in or leaves
        private Transform Entry => StationModel.Position(this, StationModel.EntrySocket);

        // one slot's item to its place; true when the slot processes or is blocked
        private bool PlaceSlot(ServerProcess sProcess)
        {
            ElementState state = sProcess.GetState();
            bool processing = state == ElementState.PROCESSING || state == ElementState.BLOCKED;
            // != null: the items of a restarted run are destroyed (ClearViews) before the new model is bound
            if (!(sProcess?.theItem?.vItem is GameObject go) || go == null || stillHere.Contains(sProcess.theItem)) return processing;
            // an item a member carries or holds is drawn on that member, never by the place that lists it
            if (UnityVehicleAnimator.DrawsOnCarrier(sProcess.theItem)) return processing;
            stillHere.Add(sProcess.theItem);
            // a visual reaction's chain draws it now (the visual stage): its slot waits until the stage lets it go
            if (VisualStage.Drives(sProcess.theItem, this)) return processing;
            var m = Measured(go);
            if (m.person != null)
            {
                if (!present.Contains(sProcess.theItem))
                {
                    var entry = Entry;
                    if (entry != null) m.person.WalkVia(entry.position);   // in through the door, not the wall
                }
                // a patient at the couch of a consultation model lies on it (the people clips)
                m.person.pose = inItemPosition != null && inItemPosition.name == "PatientSocket" ? PersonAnimator.Pose.Lie : PersonAnimator.Pose.Stand;
            }
            Vector3 slot = SlotPosition(sProcess.Index, m.span, m.pivot);
            Vector3 target;
            if (state == ElementState.PROCESSING && outItemPosition != null && serverAnimator == null)
            {
                // default animation: from the slot towards the out position (smooth sim-time lerp, pause-aware)
                float now = UnitySimClock.Instance.SmoothSimTime;
                float p = sProcess.lastDelay > 0
                    ? Mathf.Clamp01((now - (float)sProcess.loadTime) / (float)sProcess.lastDelay)
                    : 1f;
                target = Vector3.Lerp(slot, slot + (outItemPosition.position - WorkPoint()), p);
            }
            else if (state == ElementState.BLOCKED && outItemPosition != null)
                target = slot + (outItemPosition.position - WorkPoint());
            else target = slot;
            // an item standing where it is drawn is not written again (a write moves its whole hierarchy)
            var tr = go.transform;
            if ((tr.position - target).sqrMagnitude > 1e-12f) tr.position = target;
            return processing;
        }

        void IStagePlaces.PlaceItems(Item item) => PlaceItems();

        /// <summary>Where <paramref name="item"/>'s slot puts it (its bottom on the work point), read only — nothing placed,
        /// no walk started: the visual stage's <c>MySlot</c>. False when the server does not hold it.</summary>
        public bool SlotOf(Item item, out Vector3 position)
        {
            position = default;
            if (theWorkstation == null || item == null || !(item.vItem is GameObject go) || go == null) return false;
            ServerProcess found = null;
            var working = theWorkstation.workInProgress;
            for (int i = 0; i < working.Count && found == null; i++) if (working[i].theItem == item) found = working[i];
            var awaiting = theWorkstation.AwaitingResource;
            for (int i = 0; i < awaiting.Count && found == null; i++) if (awaiting[i].theItem == item) found = awaiting[i];
            if (found == null) return false;
            var m = Measured(go);
            position = SlotPosition(found.Index, m.span, m.pivot);
            return true;
        }

        // each item's span, pivot height and person animator, measured again only when its look, carrier, tilt or scale
        // changes: a renderer walk per item and frame was the station's cost, and a slot does not depend on where the item
        // stands
        private readonly Dictionary<GameObject, (int children, Vector3 up, Vector3 scale, float span, float pivot, PersonAnimator person)> measures =
            new Dictionary<GameObject, (int, Vector3, Vector3, float, float, PersonAnimator)>();

        private (float span, float pivot, PersonAnimator person) Measured(GameObject go)
        {
            var t = go.transform;
            int children = t.childCount;
            Vector3 up = t.up, scale = t.lossyScale;
            if (!measures.TryGetValue(go, out var m) || m.children != children || m.up != up || m.scale != scale)
            {
                if (!measures.ContainsKey(go) && measures.Count > 4 * Mathf.Max(1, capacity) + 16) measures.Clear();   // views gone downstream
                Vector3 size = ItemVisuals.SizeOf(go);
                m = (children, up, scale, Mathf.Max(size.x, size.z), ItemVisuals.PivotHeight(go), go.GetComponent<PersonAnimator>());
                measures[go] = m;
            }
            return (m.span, m.pivot, m.person);
        }

        /// <summary>Centre of the slots: <see cref="inItemPosition"/> when set, else the top of the footprint.</summary>
        private Vector3 WorkPoint()
        {
            if (inItemPosition != null && inItemPosition != transform) return inItemPosition.position;
            // the footprint measured once per run, in the element's axes (~15 µs per call, per item and frame)
            if (workLocal == null)
            {
                ItemVisuals.Footprint(this, out _, out Vector3 top);
                workLocal = transform.InverseTransformPoint(top);
            }
            return transform.TransformPoint(workLocal.Value);
        }
        private Vector3? workLocal;

        /// <summary>Where slot <paramref name="index"/>'s item stands (its bottom on the work point): the slots in a
        /// row along the element's X, centred, spaced by the item's size (or <see cref="separation"/>); more than
        /// <see cref="MaxSlotsInARow"/> in a square-ish grid (a heat treatment of 253 slots
        /// stretched its items 100 m across the line).</summary>
        private Vector3 SlotPosition(int index, float span, float pivot)
        {
            float step = separation > 0f ? separation : span * 1.15f;
            Vector2 cell = SlotCell(index, capacity);
            return WorkPoint() + transform.right * (cell.x * step) + transform.forward * (cell.y * step) + transform.up * pivot;
        }

        /// <summary>How the server draws its items now: its slots (a row, or columns × rows), the work point with the
        /// slots' reach and the output point as places. Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            int n = Mathf.Max(1, capacity);
            int cols = n <= MaxSlotsInARow ? n : Mathf.CeilToInt(Mathf.Sqrt(n));
            int rows = (n + cols - 1) / cols;
            view.Set("slots", rows == 1 ? $"{n} in a row" : $"{cols} × {rows}");
            float step = separation;
            if (theWorkstation != null && step <= 0f)
                foreach (Item it in theWorkstation.GetItems())
                    if (it.vItem is GameObject g && g != null) { Vector3 s = ItemVisuals.SizeOf(g); step = Mathf.Max(s.x, s.z) * 1.15f; break; }
            float reach = 0.5f + 0.5f * Mathf.Max(0f, step) * Mathf.Sqrt(cols * cols + rows * rows);
            view.Order = ItemOrder.Parallel;   // its slots work side by side: a quicker item leaves first
            view.Places.Add((WorkPoint(), reach));
            if (outItemPosition != null) view.Places.Add((outItemPosition.position, reach));
        }

        /// <summary>Slots shown in a single row up to this capacity.</summary>
        public const int MaxSlotsInARow = 8;

        /// <summary>Offset of slot <paramref name="index"/> from the centre, in steps (x along the element's X, y along
        /// its Z): one centred row up to <see cref="MaxSlotsInARow"/> slots, else ⌈√n⌉ columns, the first row towards +Z.</summary>
        public static Vector2 SlotCell(int index, int capacity)
        {
            int n = Mathf.Max(1, capacity);
            int cols = n <= MaxSlotsInARow ? n : Mathf.CeilToInt(Mathf.Sqrt(n));
            int rows = (n + cols - 1) / cols;
            int col = index % cols, row = index / cols;
            return new Vector2(col - (cols - 1) * 0.5f, (rows - 1) * 0.5f - row);
        }

        // ------------------------------------------------------------
        // VElement (explicit): views only, nothing in headless runs
        // ------------------------------------------------------------

        protected override void OnBound(Element built)
        {
            theWorkstation = (MultiServer)built;
            present.Clear();
            measures.Clear();
        }

        void IVElement.ReportState(string msg)
        {
        }

        object IVElement.GenerateItem(int type)
        {
            return null;
        }

        void IVElement.LoadItem(Item vItem)
        {
            // placed by LateUpdate in its server's slot
        }

        void IVElement.UnloadItem(Item vItem)
        {
            // processing starts: the item takes the station's output look
            if (outputItemPrefab != null) ItemVisuals.ReplaceLook(vItem, outputItemPrefab, outputItemPrefab.name + vItem.GetId());
        }

        /// <summary>
        /// Returns the mean actual service time observed during the last simulation run.
        /// Read by the Experimenter / Optimizer as an observation metric.
        /// </summary>
        public double GetMeanServiceTime() => theWorkstation?.GetMeanServiceTime() ?? 0.0;

        /// <summary>Mean per-slot fraction of time spent processing (see MultiServer.GetUtilization).</summary>
        public double GetUtilization() => theWorkstation?.GetUtilization() ?? 0.0;

        /// <summary>
        /// Returns the fraction of simulation time the server spent in the PROCESSING state
        /// (= empirical utilisation ρ). This is the correct metric for M/M/1 validation.
        /// </summary>
        public double GetProcessingRatio() =>
            theWorkstation?.GetStateRatio(SimuLean.ElementState.PROCESSING) ?? 0.0;

        public override void ClearViews()
        {
            workLocal = null;
            present.Clear();
            var items = theWorkstation.GetItems();
            foreach (Item it in items)
                UnityCompat.DestroyObject((GameObject)it.vItem);

            if (serverAnimator != null)
            {
                serverAnimator.speed = 1f;
                serverAnimator.SetBool("WorkInProgress", false);
            }
        }
    }
}
