using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity wrapper of <see cref="LengthLimitedQueue"/>: one or more parallel accumulation lanes
    /// limited by the total length of the items on them (roller-conveyor buffers, floor lanes).
    /// Follows the standard <see cref="SElement"/> lifecycle (Start registers, the element is built
    /// in <see cref="InitializeSim"/>, wired by <see cref="SElement.ConnectSim"/>, started in
    /// <see cref="StartSim"/>) and is extracted for headless runs by <c>LengthLimitedQueueHandler</c>.
    ///
    /// <para><b>Layout (the library's element frame).</b> Local +X of <see cref="laneOrigin"/> (default: this
    /// transform) is the flow direction and the origin is the lane <b>exit</b>: items are drawn end to end backwards along
    /// −X with their real lengths and the gap (their +Z along the flow, <see cref="ItemVisuals.AlongFlow"/>), lane <i>i</i>
    /// offset by <c>i × laneSpacing</c> towards the front (−Z). A conveyor (a speed) draws its items by their centre: a
    /// travelling item's centre goes from the entry to the exit over the model's lane length ÷ speed, and the head of the
    /// accumulation stands with its centre at the exit (<see cref="DrawsByCentre"/>); an accumulation lane with no speed
    /// stands its head with its front at the exit. Item GameObjects are only positioned, never scaled. The
    /// lanes are drawn as gizmos. A lane on a shaped bed (<see cref="UnityRollerConveyor.segments"/>: arcs, inclines) draws
    /// its items along the bed's centre line instead, the same share of it as of the model's lane.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Length-Limited Queue")]
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Buffers, "Length-Limited Lane", InLibrary = false, Description = "Accumulation lane(s) limited by the total item length (conveyors); its photo-eyes (Add Photo-Eye) signal blocked, clear and jammed", Order = 2, Icon = "Assets/SimuLean.Unity/Editor/Icons/RollerConveyor.png")]
    public class UnityLengthLimitedQueue : SElement, IVElement, IStageSlots, IItemEnds
    {
        private LengthLimitedQueue theQueue;

        [Header("Lanes")]
        [Tooltip("Length of each parallel lane (model units, metres by convention). One entry = a single lane.")]
        public List<float> laneLengths = new List<float> { 10f };

        [Tooltip("Free space kept between consecutive items on a lane.")]
        public float gap = 0.2f;

        [Tooltip("Length used when an item has no positive length label.")]
        public float defaultItemLength = 1f;

        [Tooltip("Numeric item label holding the item length (empty = always use the default length).")]
        public string lengthLabel = "length";

        [Tooltip("Optional count limit on top of the length rule (0 = unlimited).")]
        public int maxItems = 0;

        [Tooltip("An empty lane always takes one item, even a longer one (avoids deadlocks with oversize items).")]
        public bool acceptOversizeOnEmptyLane = true;

        [Tooltip("Conveying speed (model length units per time unit). 0 = an accumulation lane with no transit time; > 0 = a " +
                 "conveyor: an item takes the lane's length ÷ speed to reach the end, then leaves from the front.")]
        [Min(0f)] public float speed = 0f;

        [Tooltip("With a speed: an item standing in the accumulation rolls up at the conveying speed when the one ahead " +
                 "leaves, and may leave only once it has reached the end. Off: it is at its new place at once (the next item " +
                 "may leave the moment the one ahead has gone).")]
        public bool moveUpAtSpeed = false;

        [Tooltip("With a speed: the place of the item leaving at the front counts as free for an item still on its way here. " +
                 "A Transfer (or a station that reserves its exit) before the lane sets its item off while the front item runs " +
                 "off, as a moving belt frees its room; the item still enters only once there is room. Use it for short zones " +
                 "between Transfers. Off: an item sets off only when a place is free now.")]
        public bool admitWhileLeaving = false;

        [Header("Slot lane")]
        [Tooltip("No speed only: items stand in fixed slots (Default Item Length + Gap apart, slot 0 at the exit) and stay where " +
                 "they are set until they leave — floor staging lanes of pallets or cages, set down and collected by carriers.")]
        public bool slotLane = false;
        [Tooltip("How a carrier reaches the slots: Tail = from the lane's tail through its empty part (a load goes right " +
                 "behind the rearmost one, the head leaves first); Side = sideways from a walkway along the lane (a load takes " +
                 "the free slot nearest the exit, the oldest leaves first).")]
        public SlotLaneAccess slotAccess = SlotLaneAccess.Tail;
        [Tooltip("The Transport Node of each slot, lane by lane, exit first (one per slot, or none): a spatial carrier drops " +
                 "and collects each item at its slot. Empty = the element's location. Place them at the gizmo's slot marks.")]
        public List<UnityTransportNode> slotNodes = new List<UnityTransportNode>();

        [Tooltip("Carriers (a sorter's trays, a chain conveyor's carriers): the distance between two carriers passing the entry. " +
                 "With a speed, an item enters only when a free carrier is at the entry, one item per carrier; between two " +
                 "carriers it waits upstream. 0 = no carriers (an item enters when the entry is clear).")]
        [Min(0f)] public float entryPitch = 0f;

        [Tooltip("With carriers: a model time when a carrier is at the entry (carriers pass every pitch ÷ speed from it). A " +
                 "lane further along the same carrier chain has the phase of the first plus the travel between their entries.")]
        public float entryPhase = 0f;

        [Header("Riding on a crane")]
        [Tooltip("The team member this buffer rides on (a crane's platform): carriers drop and take its items at the Ride Node " +
                 "nearest to that member, and drive on when it moved meanwhile. Empty = it stays at its location.")]
        public string ridesOn = "";
        [Tooltip("The places it can be at while it rides (e.g. one Transport Node per bay along the crane's rail).")]
        public List<UnityTransportNode> rideNodes = new List<UnityTransportNode>();


        [Header("Visualization")]
        [Tooltip("Lane exit and orientation (+X = flow direction). Empty = this transform.")]
        public Transform laneOrigin;
        [Tooltip("Distance between parallel lanes, towards the front (local −Z).")]
        public float laneSpacing = 1.5f;
        [Tooltip("Height of the item pivot above the lane origin (not on a shaped bed: its centre line is at the item level).")]
        public float itemHeight = 0.5f;

        /// <summary>The wrapped engine element (null before <see cref="InitializeSim"/>).</summary>
        public LengthLimitedQueue Queue => theQueue;

        /// <summary>A conveyor's rollers (child <see cref="UnityRollerConveyor"/>, one per lane in order; the Conveyor preset),
        /// a kit strip of bed modules (<see cref="UnityModularStrip"/>: its run along the lane, from the lane's entry to its
        /// exit; the skid conveyor) and an accumulation lane's floor marking (<see cref="UnityLaneMarking"/>) fitted to the
        /// lanes' lengths and spacing. Visual only: the inspector calls it after an edit, and so does <c>simulean_set</c>.</summary>
        public void FitLaneViews()
        {
            int lane = 0;
            foreach (Transform child in transform)
            {
                var rollers = child.GetComponent<UnityRollerConveyor>();
                var strip = child.GetComponent<UnityModularStrip>();
                var marking = child.GetComponent<UnityLaneMarking>();
                if (rollers == null && strip == null && marking == null) continue;
                if (lane >= laneLengths.Count) break;
                if (rollers != null && rollers.IsShaped)
                {
                    // a shaped bed gives its lane the length (the model length the extractor writes)
                    laneLengths[lane] = Mathf.Max(0.1f, rollers.CentreLength);
                    lane++;
                    continue;
                }
                float length = Mathf.Max(0.1f, laneLengths[lane]);
                if (rollers != null) rollers.FitTo(length, lane * laneSpacing);
                else if (strip != null)
                {
                    // a strip runs along its own +Z from its origin: the lane's entry, turned to the flow (+X)
                    child.localPosition = new Vector3(-length, 0f, -lane * laneSpacing);
                    child.localRotation = Quaternion.Euler(0f, 90f, 0f);
                    if (!Mathf.Approximately(strip.length, length) || !strip.HasGenerated)
                    {
                        strip.length = length;
                        strip.Rebuild();
                    }
                }
                else marking.FitTo(length, lane * laneSpacing);
                lane++;
            }
        }

#if UNITY_EDITOR
        // the views follow an inspector edit, after the change is applied
        private void OnValidate()
        {
            tracksBuilt = false;   // the paths follow an edit; each warning stays told once per binding
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null || Application.isPlaying) return;
                FitLaneViews();
            };
        }
#endif

        public int Content => theQueue != null ? theQueue.GetQueueLength() : 0;

        /// <summary>Lane lengths as doubles (invalid entries replaced by 1); a lane on a shaped bed
        /// (<see cref="UnityRollerConveyor.IsShaped"/>) has its centre line's length.</summary>
        public double[] GetLaneLengths()
        {
            if (laneLengths == null || laneLengths.Count == 0) return new[] { 10.0 };
            var a = new double[laneLengths.Count];
            for (int i = 0; i < a.Length; i++)
            {
                var bed = ShapedBed(i);
                a[i] = bed != null ? System.Math.Round(bed.CentreLength, 4) : laneLengths[i] > 0 ? laneLengths[i].AsTyped() : 1.0;
            }
            return a;
        }

        /// <summary>The length of lane <paramref name="lane"/> as drawn and built (m): its shaped bed's centre line, else the
        /// field's.</summary>
        public float LaneLength(int lane)
        {
            var bed = ShapedBed(lane);
            if (bed != null) return Mathf.Max(0.01f, bed.CentreLength);
            return laneLengths != null && lane >= 0 && lane < laneLengths.Count ? Mathf.Max(0.01f, laneLengths[lane]) : 1f;
        }

        /// <summary>Keeps <see cref="laneLengths"/> in step with the shaped beds (a bed rebuilt calls it), so what reads the
        /// field reads the length the run builds.</summary>
        public void SyncShapedLengths()
        {
            for (int i = 0; laneLengths != null && i < laneLengths.Count; i++)
                if (ShapedBed(i) is UnityRollerConveyor bed) laneLengths[i] = Mathf.Max(0.1f, bed.CentreLength);
        }

        /// <summary>The shaped bed of lane <paramref name="lane"/> (its child <see cref="UnityRollerConveyor"/> in lane order
        /// with segments), or null.</summary>
        public UnityRollerConveyor ShapedBed(int lane)
        {
            int i = 0;
            foreach (Transform child in transform)
            {
                bool view = child.GetComponent<UnityRollerConveyor>() != null || child.GetComponent<UnityModularStrip>() != null
                            || child.GetComponent<UnityLaneMarking>() != null;
                if (!view) continue;
                if (i == lane)
                {
                    var bed = child.GetComponent<UnityRollerConveyor>();
                    return bed != null && bed.IsShaped ? bed : null;
                }
                i++;
            }
            return null;
        }

        protected override void OnBound(Element built)
        {
            theQueue = (LengthLimitedQueue)built;
            if (laneOrigin == null) laneOrigin = transform;
            ResetPaths();
            laid.Clear();
            laidBefore.Clear();
            pending.Clear();
            laidTime = double.NaN;
            neighbours = null;
        }

        public override void ClearViews()
        {
            if (theQueue != null)
                foreach (Item it in theQueue.Items)
                    if (it.vItem is GameObject go) UnityCompat.DestroyObject(go);
        }

        // ── VElement (visual only) ───────────────────────────────────────────

        // an item left (the engine reports its exit as a state): lay the lane out again, also twice at one time
        void IVElement.ReportState(string msg) { layoutDirty = true; Reposition(); }
        object IVElement.GenerateItem(int type) => null;
        // a conveyor takes a new item over where it is now and draws it there at once, so the next element finds it there
        // even when it leaves in the same frame (the model starts its travel only after telling the view: it is laid out
        // from there at the next frame)
        void IVElement.LoadItem(Item vItem)
        {
            layoutDirty = true;
            if (!DrawsByCentre || theQueue == null) { Reposition(); return; }
            int lane = theQueue.LaneOf(vItem);
            if (lane < 0) return;
            Transform o = laneOrigin != null ? laneOrigin : transform;
            double laneLength = System.Math.Max(1e-6, theQueue.LaneLengths[lane]);
            var d = TakeOver(o, lane, vItem, laneLength);
            d.FromExit = laneLength - d.Ahead;
            d.Fade = 1;
            pending[vItem] = d;
            if (vItem.vItem is GameObject go && go != null && !VisualStage.Drives(vItem, this))
            {
                PoseAt(o, lane, d.FromExit, theQueue.LengthOf(vItem), out Vector3 p, out Quaternion r);
                go.transform.SetPositionAndRotation(p + d.Offset, r);
            }
        }
        void IVElement.UnloadItem(Item vItem) { layoutDirty = true; Reposition(); }

        // A conveyor (speed > 0): the items move along the lane every frame (read-only, as every view).
        private void Update()
        {
            if (theQueue != null && theQueue.Speed > 0 && theQueue.GetQueueLength() > 0) Reposition();
        }

        private void Reposition()
        {
            if (theQueue == null) return;
            Layout();
            Transform o = laneOrigin != null ? laneOrigin : transform;
            for (int lane = 0; lane < theQueue.LaneCount; lane++)
                foreach (Item it in theQueue.ItemsOnLane(lane))
                    if (it.vItem is GameObject go && go != null && !VisualStage.Drives(it, this))   // a visual reaction draws it (the visual stage): its place waits
                    {
                        Pose(o, lane, it, out Vector3 p, out Quaternion r);
                        go.transform.SetPositionAndRotation(p, r);
                    }
        }

        /// <summary>Whether the lane draws its items by their centre (a conveyor: a speed, not a slot lane): an item's centre
        /// travels from the entry to the exit over the model's lane length ÷ speed, the head of the accumulation stands with
        /// its centre at the exit — so the lane's ends are where a transfer's path and the next lane take the item, with no
        /// stop and no jump. Otherwise (an accumulation or floor lane) the head stands with its front at the exit.</summary>
        public bool DrawsByCentre => theQueue != null ? theQueue.Speed > 0 && !theQueue.Slotted : speed > 0f && !slotLane;

        // ── where each item is drawn (once per clock time) ───────────────────

        /// <summary>How far from the lane (metres) a conveyor still takes an item over where the element before it left it:
        /// the same reach as a transfer's (<see cref="ConveyorDelayView.HandOverReach"/>).</summary>
        public const float HandOverReach = ConveyorDelayView.HandOverReach;

        /// <summary>How far from a lane's exit (metres) the next element stands for a waiting head to keep out of it while
        /// it is busy.</summary>
        public const float NeighbourReach = 2.5f;

        // An item's drawn place: its centre `FromExit` before the exit; on a conveyor, how far ahead of the entry it was
        // taken over (`Ahead`) and its offset from the lane there (`Offset`, faded out by `Fade` as it travels).
        private struct Laid
        {
            public double FromExit, Ahead, Fade, Length;
            public Vector3 Offset;
            public int Lane;
        }

        private readonly Dictionary<Item, Laid> pending = new Dictionary<Item, Laid>();   // taken over, not laid out yet
        private readonly Dictionary<int, (Item item, double length)> leftLast = new Dictionary<int, (Item, double)>();   // per lane, the last item that left it

        private Dictionary<Item, Laid> laid = new Dictionary<Item, Laid>(), laidBefore = new Dictionary<Item, Laid>();
        private double laidTime = double.NaN;
        private bool layoutDirty;

        // Lays every item out for the clock's time. A conveyor takes an item over where the element before it left it (a
        // transfer's exit, a lane's end): it travels from there to the exit in its model travel time, so it never jumps
        // or rolls back; it never overtakes the one ahead (on the lane, or the one that just left it while still in line
        // with it), never moves backwards, and rolls up behind a leaving one at most at twice the speed. A head waits with
        // its front at the exit while the next element is busy.
        private void Layout()
        {
            if (theQueue == null) return;
            double now = theQueue.GetSimClock().GetSimulationTime();
            if (now == laidTime && !layoutDirty) return;
            bool rerun = !(now >= laidTime);   // first layout, or a new run
            double dt = rerun ? 0 : now - laidTime;
            laidTime = now;
            layoutDirty = false;
            var swap = laidBefore;
            laidBefore = laid;
            laid = swap;
            laid.Clear();
            if (rerun) { laidBefore.Clear(); leftLast.Clear(); }
            var taken = pending.Count > 0 ? new Dictionary<Item, Laid>(pending) : null;
            pending.Clear();
            foreach (var kv in laidBefore)
                if (theQueue.LaneOf(kv.Key) < 0) leftLast[kv.Value.Lane] = (kv.Key, kv.Value.Length);
            Transform o = laneOrigin != null ? laneOrigin : transform;
            bool centre = DrawsByCentre;
            for (int lane = 0; lane < theQueue.LaneCount; lane++)
            {
                double offset = 0, aheadAt = 0, aheadLength = 0, laneLength = System.Math.Max(1e-6, theQueue.LaneLengths[lane]);
                bool first = true;
                foreach (Item it in theQueue.ItemsOnLane(lane))
                {
                    double length = theQueue.LengthOf(it);
                    Laid d;
                    if (!centre) d = new Laid { FromExit = theQueue.DistanceToExit(it, offset) + length / 2.0, Length = length, Lane = lane };
                    else
                    {
                        // a new entry (taken over at LoadItem) wins over a place from before: the item may have left and
                        // come back since the last layout
                        bool seen = false;
                        if (taken == null || !taken.TryGetValue(it, out d))
                        {
                            seen = laidBefore.TryGetValue(it, out d);
                            if (!seen) d = TakeOver(o, lane, it, laneLength);
                        }
                        double left = theQueue.CentreTravelLeft(it);
                        double own = left > 0 ? left - d.Ahead * (left / laneLength) : 0;
                        double place = first ? BehindLeft(o, lane, length) : aheadAt + (aheadLength + length) / 2.0 + theQueue.Gap;
                        double at = System.Math.Max(place, own);
                        if (seen) at = System.Math.Min(d.FromExit, System.Math.Max(at, d.FromExit - 2.0 * theQueue.Speed * dt));
                        if (first && at < length / 2.0) at = Clear(length, at, seen ? d.FromExit : double.NaN);
                        d.FromExit = at;
                        // the take-over offset only fades (a move-up after its arrival would bring it back)
                        d.Fade = System.Math.Min(d.Fade, System.Math.Max(0.0, left / laneLength));
                        d.Length = length;
                        d.Lane = lane;
                        aheadAt = at;
                        aheadLength = length;
                    }
                    laid[it] = d;
                    offset += length + theQueue.Gap;
                    first = false;
                }
            }
        }

        // the nearest a lane's head may be drawn to its exit behind the item that last left the lane, while that one is
        // still in line with it (in the next module, before it turns away): its length and gap behind it
        private double BehindLeft(Transform o, int lane, double length)
        {
            // (one back on a lane of this queue is laid out with it, not kept clear of)
            if (!leftLast.TryGetValue(lane, out var last) || !(last.item.vItem is GameObject go) || go == null || !go.activeInHierarchy
                || theQueue.LaneOf(last.item) >= 0)
                return 0;
            double reach = (last.length + length) / 2.0;
            double fromExit = Nearest(o, lane, go.transform.position, out Vector3 onLane);
            Vector3 aside = go.transform.position - onLane;
            aside.y = 0f;
            if (aside.magnitude >= reach || fromExit > theQueue.LaneLengths[lane]) return 0;
            return System.Math.Max(0, fromExit + reach + theQueue.Gap);
        }

        // an item seen on a conveyor for the first time: where the element before it left it, when that is on the lane's
        // line near its entry (within the hand-over reach, a little before or behind it); else from the entry, as the
        // model has it
        private Laid TakeOver(Transform o, int lane, Item it, double laneLength)
        {
            var d = new Laid { Fade = 1 };
            if (!(it.vItem is GameObject go) || go == null || VisualStage.Drives(it, this)) return d;
            double length = theQueue.LengthOf(it), window = System.Math.Max(1.0, 1.5 * length);
            double fromExit = Nearest(o, lane, go.transform.position, out Vector3 onLane);
            Vector3 offset = go.transform.position - onLane;
            if (offset.magnitude > HandOverReach || System.Math.Abs(fromExit - laneLength) > window) return d;
            d.Ahead = laneLength - fromExit;
            d.Offset = offset;
            return d;
        }

        // the drawn point of lane `lane` nearest `q` (its first stretch extended back behind the entry, its last on past the
        // exit), and how far before the exit it is (negative past it)
        private double Nearest(Transform o, int lane, Vector3 q, out Vector3 onLane)
        {
            var track = TrackOf(lane);
            if (track == null)
            {
                double fromExit = -o.InverseTransformPoint(q).x;
                PoseAt(o, lane, fromExit, defaultItemLength, out onLane, out _);
                return fromExit;
            }
            var pts = track.Path.Points;
            float best = float.PositiveInfinity, bestS = 0f, s0 = 0f;
            onLane = pts.Count > 0 ? pts[0] : q;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 a = pts[i - 1], seg = pts[i] - a;
                float len = seg.magnitude;
                if (len < 1e-6f) continue;
                float t = Vector3.Dot(q - a, seg) / (len * len);
                if (i > 1) t = Mathf.Max(t, 0f);                      // behind the entry: along the first stretch
                if (i < pts.Count - 1) t = Mathf.Min(t, 1f);          // past the exit: along the last one

                Vector3 c = a + seg * t;
                float dist = (q - c).sqrMagnitude;
                if (dist < best) { best = dist; bestS = s0 + t * len; onLane = c; }
                s0 += len;
            }
            float k = track.Path.Length / ModelLength(lane);
            return (track.Path.Length - bestS) / k;
        }

        // an item's drawn pose: its laid place, its take-over offset faded as it travels
        private void Pose(Transform o, int lane, Item it, out Vector3 position, out Quaternion rotation)
        {
            double length = theQueue.LengthOf(it);
            if (!laid.TryGetValue(it, out Laid d))
                d = new Laid { FromExit = DrawsByCentre ? System.Math.Max(theQueue.CentreTravelLeft(it), 0) : theQueue.DistanceToExit(it) + length / 2.0 };
            PoseAt(o, lane, d.FromExit, length, out position, out rotation);
            position += d.Offset * (float)d.Fade;
        }

        // ── a waiting head stays out of a busy module ────────────────────────

        private List<SElement> neighbours;

        // the head's centre `at` before the exit would reach past it while the element it goes to next holds an item (a
        // transfer busy with another tote): it waits with its front at the exit instead; one already reaching in stays
        // (`last`, NaN = first seen: it never moves backwards)
        private double Clear(double length, double at, double last)
        {
            EnsureNeighbours();
            bool busy = false;
            foreach (var e in neighbours)
            {
                var inside = e == null ? null : e.GetElement()?.StatsCollector?.ItemsInside;
                if (inside != null && inside.Count > 0) { busy = true; break; }
            }
            if (!busy) return at;
            double front = length / 2.0;
            if (!double.IsNaN(last) && last < front) return System.Math.Max(at, last);
            return System.Math.Max(at, front);
        }

        // the elements this lane sends to that stand at its exits (once per binding): the modules a head would reach into
        private void EnsureNeighbours()
        {
            if (neighbours != null) return;
            neighbours = new List<SElement>();
            var exits = new List<Vector3>();
            for (int lane = 0; lane < theQueue.LaneCount; lane++) exits.Add(LanePoint(lane, 0f));
            if (nextElements == null) return;
            foreach (var e in nextElements)
            {
                if (e == null || e == this || e.GetElement() == null || neighbours.Contains(e)) continue;
                foreach (var x in exits)
                    if ((e.transform.position - x).sqrMagnitude <= NeighbourReach * NeighbourReach) { neighbours.Add(e); break; }
            }
        }

        // ── the drawn path (a shaped bed) ──────────────────────────────────────

        /// <summary>One lane's drawn path.</summary>
        private sealed class Track
        {
            public PolylinePath Path;
        }

        private Track[] tracks;   // one per lane (lane 0 the path, the others offset from it); null = straight
        private bool tracksBuilt;

        // bound: the paths are built once per binding; editing: built at each use (the bed may change)
        private void ResetPaths()
        {
            tracks = null;
            tracksBuilt = false;
        }

        /// <summary>The path the first lane's items are drawn along (world space, its shaped bed's centre line), or null: the
        /// lane is drawn straight.</summary>
        public PolylinePath DrawnPath => TrackOf(0)?.Path;

        // lane `lane`'s track, or null (straight)
        private Track TrackOf(int lane)
        {
            if (!tracksBuilt || theQueue == null)
            {
                tracksBuilt = true;
                tracks = ShapedTracks();
            }
            return tracks != null && lane < tracks.Length ? tracks[lane] : null;
        }

        private int DrawnLanes => theQueue != null ? theQueue.LaneCount : Mathf.Max(1, laneLengths != null ? laneLengths.Count : 1);

        // the lanes' tracks from shaped beds: each lane on a shaped bed along its centre line, a lane without
        // one offset from a shaped first lane, else straight (a null track); null when no lane has a shaped bed
        private Track[] ShapedTracks()
        {
            var result = new Track[DrawnLanes];
            var bed0 = ShapedBed(0);
            var pts = bed0 != null ? bed0.CentreLineWorld() : null;
            bool any = false;
            for (int lane = 0; lane < result.Length; lane++)
            {
                var bed = lane == 0 ? bed0 : ShapedBed(lane);
                if (bed != null) result[lane] = MakeTrack(bed.CentreLineWorld());
                else if (pts != null) result[lane] = MakeTrack(Offset(pts, lane * laneSpacing));
                any |= result[lane] != null;
            }
            return any ? result : null;
        }

        // `pts` shifted by `offset` to the right of the flow (mitred at corners, so the spacing is kept)
        private static List<Vector3> Offset(List<Vector3> pts, float offset)
        {
            var shifted = new List<Vector3>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 rIn = RightOf(i > 0 ? pts[i] - pts[i - 1] : Vector3.zero);
                Vector3 rOut = RightOf(i + 1 < pts.Count ? pts[i + 1] - pts[i] : Vector3.zero);
                Vector3 r = rIn + rOut;
                if (r.sqrMagnitude < 1e-8f) r = rIn.sqrMagnitude > 0f ? rIn : rOut;
                r = r.sqrMagnitude > 0f ? r.normalized : Vector3.zero;
                float cos = Vector3.Dot(r, rIn.sqrMagnitude > 0f ? rIn : rOut);   // a corner's mitre keeps the spacing
                shifted.Add(pts[i] + r * (offset / Mathf.Max(0.2f, cos)));
            }
            return shifted;
        }

        // the horizontal right of a direction (zero for none or a vertical one)
        private static Vector3 RightOf(Vector3 d)
        {
            d.y = 0f;
            return d.sqrMagnitude > 1e-10f ? Vector3.Cross(Vector3.up, d).normalized : Vector3.zero;
        }

        private static Track MakeTrack(List<Vector3> pts) => new Track { Path = PolylinePath.Build(pts) };

        // a lane's model length (the bound element's, else the field's)
        private float ModelLength(int lane)
        {
            if (theQueue != null && lane < theQueue.LaneCount) return Mathf.Max(0.01f, (float)theQueue.LaneLengths[lane]);
            return LaneLength(lane);
        }

        // the frame whose +X is the flow direction `dir` (as the lane origin's); on a vertical stretch `fallbackUp` is up
        private static Quaternion FlowFrame(Vector3 dir, Vector3 fallbackUp)
        {
            if (dir.sqrMagnitude < 1e-10f) return Quaternion.identity;
            Vector3 up = Mathf.Abs(Vector3.Dot(dir.normalized, Vector3.up)) < 0.999f ? Vector3.up : fallbackUp;
            return Quaternion.LookRotation(dir, up) * Quaternion.Euler(0f, -90f, 0f);
        }

        // an item's pivot and heading on lane `lane`, its centre `fromExit` before the exit, `length` long: straight from the
        // lane origin, or along the lane's drawn path at the item level of its points (the same share of it, facing along
        // the chord over the item's length)
        private void PoseAt(Transform o, int lane, double fromExit, double length, out Vector3 position, out Quaternion rotation)
        {
            var track = TrackOf(lane);
            if (track == null)
            {
                position = o.TransformPoint(new Vector3(-(float)fromExit, itemHeight, -lane * laneSpacing));
                rotation = o.rotation * ItemVisuals.AlongFlow;
                return;
            }
            var path = track.Path;
            float k = path.Length / ModelLength(lane);
            float s = path.Length - (float)fromExit * k;
            float half = Mathf.Max(0.01f, (float)length * 0.5f * k);
            position = path.Sample(s, out Vector3 dir);
            Vector3 chord = path.PointAt(s + half) - path.PointAt(s - half);
            if (chord.sqrMagnitude > 1e-8f) dir = chord.normalized;
            rotation = FlowFrame(dir, o.rotation * Vector3.right) * ItemVisuals.AlongFlow;
        }

        /// <summary>Where the lane draws <paramref name="item"/> now (its place in the accumulation, or on its way to it on a
        /// conveyor), read only — nothing placed: the visual stage's <c>MySlot</c>, read every frame by a ride-in onto a
        /// moving conveyor. False when the lane does not hold it.</summary>
        public bool SlotOf(Item item, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            int lane = theQueue != null ? theQueue.LaneOf(item) : -1;
            if (lane < 0) return false;
            Layout();
            Pose(laneOrigin != null ? laneOrigin : transform, lane, item, out position, out rotation);
            return true;
        }

        /// <summary>Where the first lane draws an item that comes in: on a conveyor (<see cref="DrawsByCentre"/>) its centre
        /// at the lane's entry, where it starts its travel; with no speed, a default-length item at the tail of the
        /// accumulation (its front at the exit when the lane is empty; a lane shorter than the item: its front at the exit).
        /// What a reaction's <c>Next.Take</c> on the element before it, and a ride-in onto it, aim at — the conveyor's middle
        /// made a body roll off a turntable and then jump to its entry. The lane's item height is read as the item's bottom
        /// (library items stand on their pivot).</summary>
        public Vector3 TakeWorld()
        {
            if (DrawsByCentre) return LanePoint(0, FirstLane);
            // no transit: an item goes straight to the tail of the accumulation (at the exit when the lane is empty)
            float tail = theQueue != null && theQueue.CountOnLane(0) > 0 ? (float)(theQueue.UsedLength(0) + theQueue.Gap) : 0f;
            return LanePoint(0, Mathf.Min(Mathf.Max(0f, FirstLane - defaultItemLength), tail) + defaultItemLength / 2f);
        }

        /// <summary>Where the first lane draws the item at its front, about to leave: on a conveyor its centre at the exit,
        /// else its front at the exit.</summary>
        public Vector3 ReleaseWorld() => LanePoint(0, DrawsByCentre ? 0f : defaultItemLength / 2f);

        private float FirstLane => laneLengths != null && laneLengths.Count > 0 ? LaneLength(0) : 0f;

        /// <summary>The pose on lane <paramref name="lane"/> <paramref name="fromExit"/> metres before its exit, at the items'
        /// height, facing along the flow (along the drawn path when there is one): where a photo-eye's marker stands.</summary>
        public void PoseOnLane(int lane, float fromExit, out Vector3 position, out Quaternion rotation)
        {
            Transform o = laneOrigin != null ? laneOrigin : transform;
            PoseAt(o, lane, fromExit, defaultItemLength, out position, out rotation);
        }

        /// <summary>Adds a photo-eye (<see cref="UnityLaneSensor"/>) halfway along the first lane.</summary>
        [ContextMenu("Add Photo-Eye")]
        public UnityLaneSensor AddPhotoEye()
        {
            var go = new GameObject("Eye " + (GetComponentsInChildren<UnityLaneSensor>(true).Length + 1));
            go.transform.SetParent(transform, false);
            var eye = go.AddComponent<UnityLaneSensor>();
            eye.sensorName = go.name;
            eye.distance = FirstLane / 2f;
            eye.Snap();
            return eye;
        }

        // a point on lane `lane`, `fromExit` metres before its exit, at the items' height (along the drawn path when set)
        private Vector3 LanePoint(int lane, float fromExit)
        {
            Transform o = laneOrigin != null ? laneOrigin : transform;
            PoseAt(o, lane, fromExit, defaultItemLength, out Vector3 p, out _);
            return p;
        }

        // ── authoring gizmos ─────────────────────────────────────────────────

        private void OnDrawGizmos()
        {
            Transform o = laneOrigin != null ? laneOrigin : transform;
            if (laneLengths == null) return;
            Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.8f);
            var m = Gizmos.matrix;
            Gizmos.matrix = o.localToWorldMatrix;
            for (int i = 0; i < laneLengths.Count; i++)
            {
                if (ShapedBed(i) != null) continue;   // a shaped bed draws its lane itself
                float len = Mathf.Max(0.01f, laneLengths[i]);
                float z = -i * laneSpacing;
                Gizmos.DrawWireCube(new Vector3(-len / 2f, 0.02f, z), new Vector3(len, 0.04f, Mathf.Max(0.1f, laneSpacing * 0.8f)));
                Gizmos.DrawLine(new Vector3(-0.3f, 0.05f, z + 0.2f), new Vector3(0f, 0.05f, z));   // exit arrow
                Gizmos.DrawLine(new Vector3(-0.3f, 0.05f, z - 0.2f), new Vector3(0f, 0.05f, z));
                if (slotLane && speed <= 0f && defaultItemLength + gap > 0f)   // a slot lane: a mark at each slot's centre
                {
                    float pitch = defaultItemLength + gap;
                    int slots = Mathf.Max(1, Mathf.FloorToInt((len + gap) / pitch + 1e-5f));   // the engine's count (SlotCount)
                    for (int k = 0; k < slots; k++)
                    {
                        float x = -(k * pitch + defaultItemLength / 2f);
                        Gizmos.DrawLine(new Vector3(x, 0.05f, z - 0.25f), new Vector3(x, 0.05f, z + 0.25f));
                    }
                }
            }
            Gizmos.matrix = m;
            // the drawn paths the items follow (in a run the bound ones; while editing, as the pieces stand now)
            var drawn = theQueue != null ? (tracksBuilt ? tracks : null) : ShapedTracks();
            if (drawn != null)
                foreach (var track in drawn)
                    for (int i = 1; track != null && i < track.Path.Points.Count; i++)
                        Gizmos.DrawLine(track.Path.Points[i - 1], track.Path.Points[i]);
        }
    }
}
