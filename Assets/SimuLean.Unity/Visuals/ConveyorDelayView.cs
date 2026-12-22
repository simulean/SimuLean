using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A Delay drawn as a conveyor (<see cref="DelayItemView.Conveyor"/>; a dip tank, a curing oven, any timed conveyor): its
    /// items travel one behind the other, in the order they came, along a path through the element's own model —
    /// <list type="bullet">
    /// <item>the path: the entry (its <c>Way_In</c>, else the −X end of its footprint at item level), the
    /// <c>Path_n</c> points of its pieces — each direct child a piece, the pieces in hierarchy order (the order a kit chains
    /// them from entry to exit, never sorted along a line: a U-turn works), a piece's points in their number order —, then
    /// the waypoints, and the exit (its <c>Way_Out</c>, else the +X end);</item>
    /// <item>each item as far along as its stay is elapsed (<see cref="Delay.Progress"/>), a gap behind the one ahead; a
    /// finished item that cannot leave waits at the exit, those behind stop a gap short and, when it goes, catch up at
    /// twice their pace (faster only to still reach the exit in their stay, <see cref="PathTravel.CatchUp"/>);</item>
    /// <item>facing the way they go (the chord over their length: smooth through a corner), pitched on a slope; with
    /// <see cref="ConveyorViewSettings.reverse"/> they travel the path from its last point to its first facing the way it
    /// was drawn — backing in, as a truck reverses into its lane along the path it drives out on; with
    /// <see cref="ConveyorViewSettings.backFrom"/> they drive forward up to that point of the path and back along the rest,
    /// facing the way they came (turned to it over their own length, never a snap) — a truck driving past its lane and
    /// backing in;</item>
    /// <item>a piece with a turning part (<see cref="ConveyorViewSettings.tablePart"/>: an <c>Oven_Turn</c>, a Skid
    /// Turntable) is a turntable: the table stands aligned with the incoming leg when an item comes, the item stops centred,
    /// table and item turn, the item rolls off and the table turns back — all inside the item's stay, one item per table,
    /// the next waiting off it (<see cref="PathTravel.TableTurn"/>).</item>
    /// </list>
    /// An item coming in is taken over where it was left: drawn on the path, or before its entry along the way in (a lane's
    /// waiting head, a transfer's exit short of or past this one's entry), it goes on along the path from there
    /// (<see cref="JoinAt"/>), its timing kept to the model's; drawn anywhere else (a station's exit) it rides from that pose
    /// to the path's entry and along it to its place, in model time, at twice its pace (at most a quarter of its stay): the
    /// hand-over never jumps. An item the visual stage drives is not drawn here. Items ride on their carrier
    /// (it is a child of the item's visual: measured with it, so the carrier stands on the path). Drawing only; a frame
    /// allocates nothing and searches no scene (the path is built once, again when a setting or the element's scale
    /// changes).
    /// </summary>
    public class ConveyorDelayView : DelayView
    {
        public ConveyorDelayView(UnityDelay owner) : base(owner) { }

        public override DelayItemView Kind => DelayItemView.Conveyor;

        private ConveyorViewSettings Settings => Owner.conveyor ?? (Owner.conveyor = new ConveyorViewSettings());

        /// <summary>A ride in lasts at most this share of the item's stay.</summary>
        public const double RideShareOfStay = 0.25;
        /// <summary>A ride in goes at least this fast (metres per model time unit).</summary>
        public const double RideMinSpeed = 1.0;
        /// <summary>An item coming in drawn this close to the path, or to its straight way back from the entry (metres), is
        /// taken over there (<see cref="JoinAt"/>): it goes on along the path from where it was handed over, with no ride, no
        /// surge and no step back; what is left of its offset fades over its way to the module centre.</summary>
        public const float HandOverReach = 0.1f;

        // the most a taken-over item's way in may differ from the path's (degrees) for its heading to turn from it
        private const float MaxJoinTurn = 45f;
        /// <summary>A path point that turns the way by at least this much (degrees) is a transfer's module centre, where a
        /// conveyor transfer's item stands for the lift and turn.</summary>
        public const float CentreTurnDegrees = 30f;

        // ── the run's state ─────────────────────────────────────────────────
        private readonly List<Item> order = new List<Item>();
        private readonly Dictionary<Item, double> stays = new Dictionary<Item, double>();
        private readonly Dictionary<GameObject, (float span, float lift, int children, PersonAnimator person)> measured =
            new Dictionary<GameObject, (float, float, int, PersonAnimator)>();
        private readonly List<float> desired = new List<float>(), gaps = new List<float>(), travel = new List<float>(),
                                     spans = new List<float>(), lifts = new List<float>(), ceilings = new List<float>();
        private readonly List<PersonAnimator> persons = new List<PersonAnimator>();
        private readonly HashSet<Item> known = new HashSet<Item>();
        private readonly Dictionary<Item, (float travel, float desired)> drawn = new Dictionary<Item, (float, float)>();
        private double drawnAt = double.NaN;
        private float paceSeen;

        private struct Ride
        {
            public bool Started, ViaEntry;
            public double From, Duration;
            public Vector3 Offset, Start;
            public Quaternion Rotation;
        }
        private readonly Dictionary<Item, Ride> rides = new Dictionary<Item, Ride>();
        // a transfer's items: the conveying speed each one moves at (none: spread evenly over its stay), and the lanes
        // feeding this element (looked up once per run)
        private readonly Dictionary<Item, float> paces = new Dictionary<Item, float>();
        // where each item was taken over: its travel on the path (negative: before the entry), the way it faced and how far
        // off the path it was (in the travel frame)
        private struct Join
        {
            public float At;
            public Vector3 Facing, Offset;
        }
        private readonly Dictionary<Item, Join> joins = new Dictionary<Item, Join>();
        private List<UnityLengthLimitedQueue> feeds;
        private float pauseAt;

        // ── the path ────────────────────────────────────────────────────────
        private PathTravel path;
        private Vector3 pathScale;
        private bool pathSpanPending, reversed;
        private int backFrom;
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<int> turnPoints = new List<int>();
        private readonly HashSet<int> turnSet = new HashSet<int>();
        private readonly List<Transform> tables = new List<Transform>();
        private readonly Dictionary<Transform, Quaternion> tableRest = new Dictionary<Transform, Quaternion>();
        private readonly List<float> tableAlign = new List<float>(), tableTurned = new List<float>();
        private readonly List<PathTravel.TableState> tableState = new List<PathTravel.TableState>();

        /// <summary>The path built (null until the first step; built again after a setting changed).</summary>
        public PathTravel Path => path;
        /// <summary>How many times the path has been built.</summary>
        public int PathBuilds { get; private set; }
        /// <summary>The path's points in the element's travel frame (its position and rotation, not its scale), in the
        /// order the items travel them (from the last to the first when <see cref="ConveyorViewSettings.reverse"/>; the
        /// reversing point <see cref="ConveyorViewSettings.backFrom"/> counts in this order).</summary>
        public IReadOnlyList<Vector3> PathPoints => points;
        /// <summary>The turning part of each turntable on the path, in path order (null: a turntable without a part).</summary>
        public IReadOnlyList<Transform> Tables => tables;
        /// <summary>The held items in the order they came (the first the front one).</summary>
        public IReadOnlyList<Item> TravelOrder => order;

        /// <summary>How far turntable <paramref name="k"/> is turned from its rest pose about the element's up (degrees, as
        /// last drawn; NaN before it is drawn).</summary>
        public float TableAngle(int k) => k >= 0 && k < tableTurned.Count ? tableTurned[k] : float.NaN;

        // ── lifecycle ───────────────────────────────────────────────────────

        public override void Bound(Delay model)
        {
            base.Bound(model);
            ClearRun();
        }

        public override void Entered(Item item, double now)
        {
            if (item == null || Model == null) return;
            double stay = Model.KnownStay(item);
            stays[item] = double.IsNaN(stay) ? 0.0 : stay;
            order.Remove(item);      // an item coming back goes to the back again
            order.Add(item);
            rides[item] = default;   // taken over, or ridden in, from where it is drawn (seen at its first step)
            joins.Remove(item);
            float pace = TransferSpeed(item);
            if (pace > 0f) paces[item] = pace; else paces.Remove(item);
        }

        /// <summary>The travel along the path at which a transfer's item stands for the rest of its time (the module centre:
        /// the path's sharpest turn, else its middle; set when the path is built).</summary>
        public float PauseAt => pauseAt;

        /// <summary>
        /// How far along the path (travel) an item is drawn <paramref name="progress"/> (0 … 1) through a stay of
        /// <paramref name="stay"/> on a path of <paramref name="travelLength"/>: moving at <paramref name="speed"/> and
        /// standing at <paramref name="pauseAt"/> for the time the move leaves over (a pop-up transfer's lift and turn) —
        /// with no speed, or a stay too short to move at it, evenly over the stay (a through transfer at the lane's speed
        /// just flows).
        /// </summary>
        public static float TravelAt(double progress, double stay, float travelLength, float speed, float pauseAt)
        {
            progress = Math.Max(0.0, Math.Min(1.0, progress));
            if (!(speed > 0f) || !(stay > 0.0) || !(travelLength > 0f)) return (float)progress * travelLength;
            double move = travelLength / speed;
            if (move >= stay) return (float)progress * travelLength;
            double c = Math.Max(0.0, Math.Min(travelLength, pauseAt));
            double t = progress * stay, t1 = c / speed, t2 = t1 + (stay - move);
            if (t <= t1) return (float)(t * speed);
            if (t <= t2) return (float)c;
            return (float)Math.Min(travelLength, c + (t - t2) * speed);
        }

        // a transfer (one item at a time, no turntable) moves its item at the conveying speed of the lane it comes from —
        // the one whose exit it was drawn nearest, else the first lane it feeds; 0 = no lane: spread over the stay
        private float TransferSpeed(Item item)
        {
            if (Owner.capacity != 1) return 0f;
            if (feeds == null)
            {
                feeds = new List<UnityLengthLimitedQueue>();
                foreach (var lane in UnityCompat.FindAll<UnityLengthLimitedQueue>())
                    if (lane != null && lane.nextElements != null && lane.nextElements.Contains(Owner) && lane.DrawsByCentre) feeds.Add(lane);
            }
            UnityLengthLimitedQueue from = null;
            if (feeds.Count == 1) from = feeds[0];
            else if (feeds.Count > 1 && item.vItem is GameObject go && go != null)
            {
                float best = float.PositiveInfinity;
                foreach (var lane in feeds)
                {
                    float d = (lane.ReleaseWorld() - go.transform.position).sqrMagnitude;
                    if (d < best) { best = d; from = lane; }
                }
            }
            if (from == null)
                foreach (var next in Owner.nextElements)
                    if (next is UnityLengthLimitedQueue lane && lane.DrawsByCentre) { from = lane; break; }
            if (from == null) return 0f;
            return from.Queue != null ? (float)from.Queue.Speed : from.speed;
        }

        // the module centre: the interior point that turns the way most (at least CentreTurnDegrees), else the middle
        private float FindPauseAt(PathTravel p)
        {
            int best = -1;
            float sharpest = CentreTurnDegrees, arc = 0f, bestArc = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                arc += Vector3.Distance(points[i - 1], points[i]);
                if (i + 1 >= points.Count) break;
                Vector3 a = points[i] - points[i - 1], b = points[i + 1] - points[i];
                a.y = 0f; b.y = 0f;
                if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) continue;
                float turn = Vector3.Angle(a, b);
                if (turn >= sharpest) { sharpest = turn; best = i; bestArc = arc; }
            }
            return best > 0 ? p.TravelOf(bestArc) : p.TravelLength * 0.5f;
        }

        public override void Forget() => path = null;

        public override void ClearRun()
        {
            RestoreTables();
            tableState.Clear();
            order.Clear();
            stays.Clear();
            rides.Clear();
            paces.Clear();
            joins.Clear();
            feeds = null;
            measured.Clear();
            drawn.Clear();
            drawnAt = double.NaN;
            paceSeen = 0f;
            path = null;
        }

        // ── the path's points ───────────────────────────────────────────────

        /// <summary>Whether the path built is still the one to draw (no setting changed, the element not rescaled, the way
        /// round the same).</summary>
        private bool PathCurrent => path != null && Owner.transform.lossyScale == pathScale && reversed == Settings.reverse &&
                                   backFrom == Settings.backFrom;

        /// <summary>
        /// The path through its points (built on first use with <paramref name="itemSpan"/> as the automatic turn length; again
        /// when a setting changes or the element is rescaled, and once more for the first item's span when built empty).
        /// </summary>
        public PathTravel EnsurePath(float itemSpan)
        {
            if (PathCurrent && !(pathSpanPending && itemSpan > 0f)) return path;
            pathScale = Owner.transform.lossyScale;
            PathBuilds++;
            RestoreTables();
            points.Clear(); turnPoints.Clear(); tables.Clear();
            BuildPoints(points, turnPoints, tables);
            if (reversed != Settings.reverse) tableState.Clear();   // the tables now come the other way round
            reversed = Settings.reverse;
            if (reversed) Reverse(points, turnPoints, tables);
            backFrom = Settings.backFrom;
            pathSpanPending = Settings.turnLength <= 0f && itemSpan <= 0f;
            float turnLength = Settings.turnLength > 0f ? Settings.turnLength : Mathf.Max(0.1f, itemSpan);
            turnSet.Clear();
            foreach (int k in turnPoints) turnSet.Add(k);
            // the reversing point: an interior point of the path, counted in travel order
            int cusp = backFrom > 0 && backFrom < points.Count - 1 ? backFrom : -1;
            path = PathTravel.Build(points, turnSet, Settings.cornerRadius, turnLength, cusp);
            pauseAt = FindPauseAt(path);
            drawn.Clear();   // where the items stood on the old path says nothing
            SetUpTables();
            return path;
        }

        /// <summary>
        /// The path's points in the element's travel frame: <paramref name="pts"/> the entry, the interior points, the exit;
        /// <paramref name="turns"/> the indices of the turntable points (interior, increasing) and <paramref name="tbls"/>
        /// their turning parts in the same order.
        /// </summary>
        private void BuildPoints(List<Vector3> pts, List<int> turns, List<Transform> tbls)
        {
            OwnEnds(out Vector3 a, out Vector3 b);
            pts.Add(a);
            AddPieces(pts, turns, tbls);
            AddWaypoints(pts);
            pts.Add(b);
        }

        /// <summary>The path travelled the other way (<see cref="ConveyorViewSettings.reverse"/>): its points from the last to
        /// the first, the turntable indices and parts with them (still increasing, in travel order).</summary>
        private static void Reverse(List<Vector3> pts, List<int> turns, List<Transform> tbls)
        {
            pts.Reverse();
            int last = pts.Count - 1;
            for (int i = 0; i < turns.Count; i++) turns[i] = last - turns[i];
            turns.Reverse();
            tbls.Reverse();
        }

        /// <summary>The waypoints (local, the element's scale applying) in the travel frame.</summary>
        private void AddWaypoints(List<Vector3> pts)
        {
            var list = Settings.waypoints;
            if (list == null) return;
            var t = Owner.transform;
            foreach (var w in list) pts.Add(Local(t.TransformPoint(w)));
        }

        // a numbered path node of a piece: Path_n (Blender's duplicate suffix Path_1.001 allowed), group 1 the number
        private static readonly Regex PathName = new Regex(@"^Path_(\d+)(\.\d+)?$");

        // the pieces' Path_n points in piece order (each direct child a piece, hierarchy order), each piece's in number order
        private void AddPieces(List<Vector3> pts, List<int> turns, List<Transform> tbls)
        {
            var t = Owner.transform;
            string tableName = Settings.tablePart;
            var piecePoints = new List<(int n, int order, Vector3 p)>();
            for (int c = 0; c < t.childCount; c++)
            {
                var piece = t.GetChild(c);
                if (Generated(piece) || piece.GetComponent<SElement>() != null) continue;
                piecePoints.Clear();
                Transform table = null, work = null;
                int k = 0;
                foreach (var node in piece.GetComponentsInChildren<Transform>(true))
                {
                    if (!OwnPart(node)) continue;
                    var m = PathName.Match(node.name);
                    if (m.Success) piecePoints.Add((int.Parse(m.Groups[1].Value), k++, Local(node.position)));
                    else if (table == null && !string.IsNullOrEmpty(tableName) && node.name == tableName) table = node;
                    else if (work == null && ServicePlaces.Is(node, PlaceRole.Occupant)) work = node;   // a turntable's deck centre
                }
                // a turntable without points of its own: its deck centre
                if (piecePoints.Count == 0 && table != null) piecePoints.Add((0, 0, Local((work != null ? work : table).position)));
                if (piecePoints.Count == 0) continue;
                piecePoints.Sort((x, y) => x.n != y.n ? x.n.CompareTo(y.n) : x.order.CompareTo(y.order));
                // a piece run backwards (in at its last point): its points the other way
                Vector3 prev = pts[pts.Count - 1];
                bool reversed = piecePoints.Count > 1 &&
                                (piecePoints[piecePoints.Count - 1].p - prev).sqrMagnitude < (piecePoints[0].p - prev).sqrMagnitude;
                int tableAt = -1;
                if (table != null)
                {
                    // the turntable point: the piece's point nearest the table's axis
                    Vector3 axis = Local(table.position);
                    float best = float.PositiveInfinity;
                    for (int i = 0; i < piecePoints.Count; i++)
                    {
                        Vector3 d = piecePoints[i].p - axis;
                        d.y = 0f;
                        if (d.sqrMagnitude < best) { best = d.sqrMagnitude; tableAt = i; }
                    }
                }
                for (int j = 0; j < piecePoints.Count; j++)
                {
                    int i = reversed ? piecePoints.Count - 1 - j : j;
                    pts.Add(piecePoints[i].p);
                    if (i == tableAt) { turns.Add(pts.Count - 1); tbls.Add(table); }
                }
            }
        }

        /// <summary>Its own entry and exit in its travel frame: its sockets, else the ends of its oriented footprint at item
        /// level (the item position's height, else the element's origin: the floor).</summary>
        private void OwnEnds(out Vector3 a, out Vector3 b)
        {
            var t = Owner.transform;
            var entry = Socket(Owner, ServicePlaces.WayInName);
            var exit = Socket(Owner, ServicePlaces.WayOutName);
            if (entry != null && exit != null) { a = Local(entry.position); b = Local(exit.position); return; }
            float level = Owner.itemPosition != null && Owner.itemPosition != t ? Local(Owner.itemPosition.position).y : 0f;
            if (OrientedBounds(out Vector3 min, out Vector3 max))
            {
                float z = 0.5f * (min.z + max.z);
                a = new Vector3(min.x, level, z); b = new Vector3(max.x, level, z);
            }
            else { a = new Vector3(-1f, level, 0f); b = new Vector3(1f, level, 0f); }
            if (entry != null) a = Local(entry.position);
            if (exit != null) b = Local(exit.position);
        }

        /// <summary>A world point in the element's travel frame (position and rotation, not scale).</summary>
        protected Vector3 Local(Vector3 world) => Quaternion.Inverse(Owner.transform.rotation) * (world - Owner.transform.position);
        /// <summary>A point of the travel frame in world space.</summary>
        protected Vector3 World(Vector3 local) => Owner.transform.position + Owner.transform.rotation * local;

        /// <summary>An object generated at run or edit time (never saved): never a piece of the element's model.</summary>
        protected static bool Generated(Transform t) => t != null && (t.gameObject.hideFlags & HideFlags.DontSave) != 0;

        // a part of this element, not of an element nested in it, nor generated
        private bool OwnPart(Transform c) => c.GetComponentInParent<SElement>(true) == Owner && !UnderGenerated(c);

        private bool UnderGenerated(Transform c)
        {
            for (; c != null && c != Owner.transform; c = c.parent) if (Generated(c)) return true;
            return false;
        }

        /// <summary>An element's socket of that name: a direct child or its station model's, else the first in hierarchy order
        /// under it (a kit piece's), never a nested element's nor a generated object's; or null.</summary>
        public static Transform Socket(SElement element, string name)
        {
            var direct = StationModel.Position(element, name);
            if (direct != null && !Generated(direct)) return direct;
            foreach (var c in element.GetComponentsInChildren<Transform>(true))
            {
                if (c == element.transform || c.name != name || c.GetComponentInParent<SElement>(true) != element) continue;
                bool generated = false;
                for (var p = c; p != null && p != element.transform && !generated; p = p.parent) generated = Generated(p);
                if (!generated) return c;
            }
            return null;
        }

        // the box of the element's own renderers in its travel frame (not nested elements', not generated ones)
        private bool OrientedBounds(out Vector3 min, out Vector3 max)
        {
            min = Vector3.positiveInfinity; max = Vector3.negativeInfinity;
            bool any = false;
            foreach (var r in Owner.GetComponentsInChildren<Renderer>())
            {
                if (!OwnPart(r.transform)) continue;
                Bounds lb = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = Local(r.transform.TransformPoint(corner));
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                any = true;
            }
            return any;
        }

        // ── the step ────────────────────────────────────────────────────────

        public override void Step(double now)
        {
            if (Model == null) return;
            SyncOrder(now);   // also while hidden: the items gone are let go
            if (Application.isPlaying && UnityElementLabel.HidesItemsOf(Owner)) return;   // hidden by a label
            int n = order.Count;
            Measure();
            var p = EnsurePath(n > 0 ? spans[0] : 0f);
            TakeOver(p);
            desired.Clear(); gaps.Clear(); travel.Clear();
            float separation = Owner.separation;
            for (int i = 0; i < n; i++)
            {
                // a transfer's item moves at its lane's speed and stands at the module centre for the rest of its time, from
                // where it was taken over
                var it = order[i];
                double progress = Math.Max(0.0, Model.Progress(it, now));
                float from = JoinAt(it), rest = p.TravelLength - from;
                desired.Add(from + (p.Turntables == 0 && paces.TryGetValue(it, out float pace) && stays.TryGetValue(it, out double stay)
                    ? TravelAt(progress, stay, rest, pace, Mathf.Max(pauseAt, from) - from)
                    : (float)progress * rest));
                gaps.Add(i == 0 ? 0f : separation > 0f ? separation : 0.5f * (spans[i - 1] + spans[i]) * 1.15f);
                travel.Add(0f);
            }
            CatchUpCeilings(p, now);
            p.Space(desired, gaps, travel, spans, ceilings);
            for (int i = 0; i < n; i++) drawn[order[i]] = (travel[i], desired[i]);
            drawnAt = now;

            var t = Owner.transform;
            for (int i = 0; i < n; i++)
            {
                var it = order[i];
                // an item a member carries or holds is drawn on that member, one a visual reaction drives by the stage
                if (!(it.vItem is GameObject go) || go == null || UnityVehicleAnimator.DrawsOnCarrier(it)) continue;
                if (VisualStage.Drives(it, Owner))
                {
                    rides[it] = default;   // when the stage lets it go it rides on from where the stage left it
                    continue;
                }
                p.Pose(travel[i], spans[i] * 0.5f, out Vector3 local, out Vector3 heading, out _, out _);
                heading = Heading(p, it, i, now, heading);
                if (joins.TryGetValue(it, out var join)) local += join.Offset * OffsetLeft(join, travel[i], spans[i]);
                if (persons[i] != null) persons[i].pose = PersonAnimator.Pose.Stand;
                Vector3 pos = t.position + t.rotation * local + t.up * lifts[i];
                Quaternion rot = t.rotation * Quaternion.LookRotation(Facing(p, travel[i], spans[i] * 0.5f, heading), Vector3.up);
                var tr = go.transform;
                tr.GetPositionAndRotation(out Vector3 was, out Quaternion wasRot);
                if (rides.TryGetValue(it, out var ride)) RideIn(it, ride, p, i, now, was, wasRot, ref pos, ref rot);
                // an item standing still (queued at the exit) is not written again: a write moves its whole hierarchy
                if ((was - pos).sqrMagnitude > 1e-10f || Mathf.Abs(Quaternion.Dot(wasRot, rot)) < 0.9999999f) tr.SetPositionAndRotation(pos, rot);
            }
            PoseTables(p);
        }

        // coming in: from the pose it was drawn in onto its place on the path, in model time, turning to its heading on the way
        private void RideIn(Item it, Ride ride, PathTravel p, int i, double now, Vector3 was, Quaternion wasRot, ref Vector3 pos, ref Quaternion rot)
        {
            float u = travel[i];
            if (!ride.Started)
            {
                double stay = stays.TryGetValue(it, out double s) ? s : 0.0;
                // from wherever it was drawn (an item a reaction left mid-way in the element before): a placement at once
                // would jump; only an item without a stay to ride in is placed
                if (Vector3.Distance(was, pos) < 1e-4f || !(stay > 0.0)) { rides.Remove(it); return; }
                // onto the path at its entry (where the element before releases it: a station's exit), then along it
                bool via = u > 0f;
                float d = via ? Vector3.Distance(was, PathPose(p, i, 0f, out _)) + u : Vector3.Distance(was, pos);
                double pace = p.TravelLength / stay;
                // twice its pace, at least RideMinSpeed (a slow transfer's item clears the station it leaves), at most a
                // quarter of its stay
                double speed = Math.Max(2.0 * pace, RideMinSpeed);
                double duration = Math.Min(RideShareOfStay * stay, d / speed);
                ride = new Ride { Started = true, ViaEntry = via, From = now, Duration = duration, Offset = was - pos, Start = was, Rotation = wasRot };
                rides[it] = ride;
            }
            float f = ride.Duration > 0.0 ? (float)Math.Max(0.0, Math.Min(1.0, (now - ride.From) / ride.Duration)) : 1f;
            if (f >= 1f) { rides.Remove(it); return; }
            float e = f * f * (3f - 2f * f);
            if (ride.ViaEntry && u > 0f)
            {
                // the distance ridden: a share of the way to the entry plus the path up to its place (which moves on)
                Vector3 entry = PathPose(p, i, 0f, out Quaternion entryRot);
                float lead = Vector3.Distance(ride.Start, entry), sAt = e * (lead + u);
                if (sAt < lead)
                {
                    float k = lead > 1e-5f ? sAt / lead : 1f;
                    pos = Vector3.Lerp(ride.Start, entry, k);
                    rot = Quaternion.Slerp(ride.Rotation, entryRot, k);
                }
                else pos = PathPose(p, i, sAt - lead, out rot);
                return;
            }
            pos += ride.Offset * (1f - e);
            rot = Quaternion.Slerp(ride.Rotation, rot, e);
        }

        /// <summary>The travel at which <paramref name="item"/> was taken over (its start on the path: negative before the
        /// entry, positive when handed over past it); 0 for an item ridden in or not seen yet.</summary>
        public float JoinAt(Item item) => item != null && joins.TryGetValue(item, out var j) ? j.At : 0f;

        // the items seen for the first time: one drawn on the path, or before its entry along the way in, is taken over
        // there (no ride); any other rides in (RideIn)
        private void TakeOver(PathTravel p)
        {
            var t = Owner.transform;
            for (int i = 0; i < order.Count; i++)
            {
                var it = order[i];
                if (!rides.TryGetValue(it, out var ride) || ride.Started || joins.ContainsKey(it)) continue;
                if (!(it.vItem is GameObject go) || go == null || UnityVehicleAnimator.DrawsOnCarrier(it) || VisualStage.Drives(it, Owner)) continue;
                // its pivot on the path's level (the path is at the items' bottom, the pivot a lift above it)
                Vector3 q = Local(go.transform.position) - Vector3.up * lifts[i];
                float at = p.Project(q, out Vector3 closest);
                if ((q - closest).magnitude > HandOverReach || at < -Mathf.Max(1f, 1.5f * spans[i]) || at > p.TravelLength) continue;
                // the way it went as it was handed over (its facing; on a reversed path the opposite), turned from only when
                // it came in roughly along the path — an item drawn facing elsewhere takes the path's way at once
                Vector3 facing = Quaternion.Inverse(t.rotation) * go.transform.forward;
                if (reversed) facing = -facing;
                Vector3 way = p.ChordWithin(Mathf.Max(0f, at), spans[i] * 0.5f, float.NegativeInfinity, float.PositiveInfinity);
                if (Vector3.Angle(new Vector3(facing.x, 0f, facing.z), new Vector3(way.x, 0f, way.z)) > MaxJoinTurn) facing = way;
                joins[it] = new Join { At = at, Facing = facing, Offset = q - closest };
                rides.Remove(it);
            }
        }

        // the share of a taken-over item's offset from the path still drawn at travel u: it fades over its way to the
        // module centre (else over its own length), so a hand-over a little off the path never snaps
        private float OffsetLeft(Join j, float u, float span)
        {
            float over = pauseAt - j.At;
            if (!(over > 0.05f)) over = Mathf.Max(0.05f, span);
            return 1f - Mathf.Clamp01((u - j.At) / over);
        }

        /// <summary>
        /// The way item <paramref name="i"/> faces at its travel: a transfer's item (moving at its lane's speed, standing the
        /// rest of its time at the module centre) keeps the way in until it gets to the centre, turns there while it stands —
        /// from the way it faces then, the one it was handed over with when taken over at the centre — and leaves along the way
        /// out; with no time to stand, or not a transfer, the chord over its span (<paramref name="chord"/>). A taken-over item
        /// turns from the way it was handed over with, so the hand-over never snaps its heading either.
        /// </summary>
        private Vector3 Heading(PathTravel p, Item it, int i, double now, Vector3 chord)
        {
            float u = travel[i], half = spans[i] * 0.5f;
            bool joined = joins.TryGetValue(it, out var join);
            float from = joined ? join.At : 0f;
            Vector3 facing = joined ? join.Facing : chord;
            if (p.Turntables == 0 && paces.TryGetValue(it, out float pace) && stays.TryGetValue(it, out double stay) && stay > 0.0)
            {
                float centre = Mathf.Max(pauseAt, from);
                double move = (p.TravelLength - from) / pace, pause = stay - move;
                if (pause > 1e-6)
                {
                    const float Tol = 1e-4f;
                    if (u < centre - Tol)
                    {
                        Vector3 way = p.ChordWithin(u, half, float.NegativeInfinity, centre);
                        float k = centre - from > Tol ? Mathf.Clamp01((u - from) / (centre - from)) : 1f;
                        return joined ? Turned(facing, way, Ease(k)) : way;
                    }
                    Vector3 wayOut = p.ChordWithin(u, half, centre, float.PositiveInfinity);
                    if (u > centre + Tol) return wayOut;
                    double t = Math.Max(0.0, Model.Progress(it, now)) * stay, standFrom = (centre - from) / pace;
                    float f = (float)Math.Max(0.0, Math.Min(1.0, (t - standFrom) / pause));
                    Vector3 wayIn = joined && centre - from <= Tol ? facing : p.ChordWithin(centre, half, float.NegativeInfinity, centre);
                    return Turned(wayIn, wayOut, Ease(f));
                }
            }
            if (!joined) return chord;
            return Turned(facing, chord, Ease(Mathf.Clamp01((u - from) / Mathf.Max(0.05f, spans[i]))));
        }

        private static float Ease(float f) => f * f * (3f - 2f * f);

        // a heading turned from `from` to `to` by the share t of the yaw between them (level), the pitch interpolated
        private static Vector3 Turned(Vector3 from, Vector3 to, float t)
        {
            if (t <= 0f) return from;
            if (t >= 1f) return to;
            Vector3 a = new Vector3(from.x, 0f, from.z), b = new Vector3(to.x, 0f, to.z);
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) return Vector3.Slerp(from, to, t).normalized;
            float yaw = Vector3.SignedAngle(a, b, Vector3.up);
            Vector3 flat = Quaternion.AngleAxis(yaw * t, Vector3.up) * a.normalized;
            float y = Mathf.Lerp(from.y, to.y, t);
            return (flat * Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)) + Vector3.up * y).normalized;
        }

        // the way an item faces for its heading along the travel: the way it goes, or back along it past the reversing point
        // (PathTravel.Facing); the other way round on a reversed path (facing the way the path was drawn)
        private Vector3 Facing(PathTravel p, float at, float halfSpan, Vector3 heading)
        {
            Vector3 f = p.Facing(at, halfSpan, heading);
            return reversed ? -f : f;
        }

        // item i's pose (world) at a travel along the path
        private Vector3 PathPose(PathTravel p, int i, float at, out Quaternion rot)
        {
            var t = Owner.transform;
            p.Pose(at, spans[i] * 0.5f, out Vector3 local, out Vector3 heading, out _, out _);
            rot = t.rotation * Quaternion.LookRotation(Facing(p, at, spans[i] * 0.5f, heading), Vector3.up);
            return t.position + t.rotation * local + t.up * lifts[i];
        }

        // how far each item may get this step: one held back catches up continuously, never jumping when what held it goes
        private void CatchUpCeilings(PathTravel p, double now)
        {
            ceilings.Clear();
            float dt = double.IsNaN(drawnAt) ? 0f : (float)Math.Max(0.0, now - drawnAt);
            for (int i = 0; i < order.Count; i++)
            {
                if (!drawn.TryGetValue(order[i], out var was)) { ceilings.Add(float.PositiveInfinity); continue; }
                if (dt > 0f) paceSeen = Mathf.Max(paceSeen, (desired[i] - was.desired) / dt);
                ceilings.Add(p.CatchUp(was.travel, was.desired, desired[i], paceSeen * dt));
            }
        }

        // the held items in the order they came: the ones gone dropped (the next element's view draws them from where they
        // were left), any not seen entering appended
        private void SyncOrder(double now)
        {
            for (int i = order.Count - 1; i >= 0; i--)
            {
                var it = order[i];
                if (Model.Progress(it, now) >= 0) continue;
                order.RemoveAt(i);
                stays.Remove(it);
                paces.Remove(it);
                joins.Remove(it);
                drawn.Remove(it);
                rides.Remove(it);
                if (it.vItem is GameObject g && g != null) measured.Remove(g);
            }
            if (order.Count == Model.GetQueueLength()) return;
            known.Clear();
            foreach (var it in order) known.Add(it);
            foreach (var it in Model.Items)
                if (known.Add(it))
                {
                    order.Add(it);
                    if (!stays.ContainsKey(it)) stays[it] = 0.0;
                }
        }

        // each item's span (its length on the floor, its carrier included) and the lift that puts its bottom on the path;
        // measured once per visual (again when a carrier is mounted)
        private void Measure()
        {
            spans.Clear(); lifts.Clear(); persons.Clear();
            foreach (var it in order)
            {
                var go = it.vItem as GameObject;
                if (go == null) { spans.Add(spans.Count > 0 ? spans[spans.Count - 1] : 1f); lifts.Add(0f); persons.Add(null); continue; }
                int children = go.transform.childCount;
                if (!measured.TryGetValue(go, out var m) || m.children != children)
                {
                    var size = ItemVisuals.SizeOf(go);
                    float span = Mathf.Max(size.x, size.z);
                    var person = go.GetComponent<PersonAnimator>();
                    m = (span > 0f ? span : 1f, person != null ? 0f : ItemVisuals.PivotHeight(go), children, person);
                    measured[go] = m;
                }
                spans.Add(m.span);
                lifts.Add(m.lift);
                persons.Add(m.person);
            }
        }

        // ── turntables ──────────────────────────────────────────────────────

        private void SetUpTables()
        {
            int count = path.Turntables;
            // kept across a rebuild (a setting changed mid-run): a table an item turned on stays at its way out
            while (tableState.Count < count) tableState.Add(default);
            if (tableState.Count > count) tableState.RemoveRange(count, tableState.Count - count);
            tableAlign.Clear(); tableTurned.Clear();
            var t = Owner.transform;
            for (int k = 0; k < count; k++)
            {
                tableAlign.Add(0f);
                tableTurned.Add(float.NaN);
                var table = k < tables.Count ? tables[k] : null;
                if (table == null) continue;
                if (!tableRest.ContainsKey(table)) tableRest[table] = table.localRotation;
                // its rails along its local Z at rest (the node contract), aligned with the way in either way round
                tableAlign[k] = AlignToWayIn(table, tableRest[table], Vector3.forward, t.rotation * path.WayIn(k), t.up);
            }
        }

        /// <summary>
        /// The angle (degrees about <paramref name="up"/>) that turns a turning part from its rest pose
        /// (<paramref name="restLocal"/>) so that its rail axis (<paramref name="railLocal"/>, in its own frame) lies along
        /// <paramref name="wayIn"/> (world), either way round (a table is symmetric), so at most 90°.
        /// </summary>
        public static float AlignToWayIn(Transform table, Quaternion restLocal, Vector3 railLocal, Vector3 wayIn, Vector3 up)
        {
            var parent = table.parent;
            Quaternion rest = parent != null ? parent.rotation * restLocal : restLocal;
            Vector3 rail = Vector3.ProjectOnPlane(rest * railLocal, up), way = Vector3.ProjectOnPlane(wayIn, up);
            if (rail.sqrMagnitude < 1e-8f || way.sqrMagnitude < 1e-8f) return 0f;
            float delta = Vector3.SignedAngle(rail, way, up);
            if (delta > 90f) delta -= 180f;
            else if (delta < -90f) delta += 180f;
            return delta;
        }

        // each table: aligned with the way in at rest and for each item coming, turning with the item on it to the way out and
        // waiting there, then back (PathTravel.TableTurn); where a table stands is kept between steps (tableState)
        private void PoseTables(PathTravel p)
        {
            var up = Owner.transform.up;
            for (int k = 0; k < p.Turntables && k < tableState.Count; k++)
            {
                var state = tableState[k];
                float s = p.TableTurn(k, travel, spans, ref state);
                tableState[k] = state;
                float angle = tableAlign[k] + p.TurnAngle(k, p.TurnLength * 0.5f) * s;
                if (angle == tableTurned[k]) continue;   // standing as last drawn: not written again
                tableTurned[k] = angle;
                var table = k < tables.Count ? tables[k] : null;
                if (table == null || !tableRest.TryGetValue(table, out Quaternion rest)) continue;
                table.localRotation = rest;
                table.rotation = Quaternion.AngleAxis(angle, up) * table.rotation;
            }
        }

        private void RestoreTables()
        {
            foreach (var kv in tableRest) if (kv.Key != null) kv.Key.localRotation = kv.Value;
            tableRest.Clear();
            for (int k = 0; k < tableTurned.Count; k++) tableTurned[k] = float.NaN;
        }

        // ── the view checks ─────────────────────────────────────────────────

        public override void Describe(ViewState view)
        {
            view.Set("layout", Kind.ToString());
            if (path == null) EnsurePath(0f);
            float length = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                Vector3 a = World(points[i - 1]), b = World(points[i]);
                float l = Vector3.Distance(a, b);
                length += l;
                view.Place((a + b) * 0.5f, l * 0.5f + 0.5f);
            }
            view.Set("pathLength", length);
            if (path != null && path.Turntables > 0) view.Set("turntables", path.Turntables);
            // an item that does not fit on the path yet waits before its entry, where the view draws it
            foreach (var kv in drawn)
                if (kv.Value.travel < 0f && kv.Key.vItem is GameObject wg && wg != null) view.Place(wg.transform.position, 1f);
            // an item riding onto the path: where it is drawn on its way
            foreach (var kv in rides)
                if (kv.Value.Started && kv.Key.vItem is GameObject rg && rg != null) view.Place(rg.transform.position, 1f);
            view.Order = ItemOrder.Sequence;   // the items keep the order they came in
        }
    }
}
