using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The one rule by which every service element (Multi-Server, Queue, Delay, the Agenda's station, and the work point
    /// of Assembly / Combiner / Separator stations) draws the items it holds and the staff who serve there, from the places
    /// of its models (<see cref="ServicePlaces"/>):
    /// <list type="bullet">
    /// <item>an arriving item takes the first free occupant place (lowest order) and keeps it until it leaves; an item
    /// with a <c>slotLabel</c> value takes the place that value names (a work node with a model at it, a place or model
    /// of that name, or an order number) when it is free;</item>
    /// <item>it is drawn at the place at once, turned by the places' convention (<see cref="Facing"/>, <see cref="HeadOf"/>)
    /// and in its pose (sit, lie, stand): the move into a place takes no model time, so none is drawn; an item on a carrier
    /// has the carrier on the place's carrier place (or under its lying place) and rides it, lying or seated;</item>
    /// <item>when it leaves it is drawn where the model puts it next (a person with
    /// <see cref="PersonAnimator.animatePlaceMoves"/> walks in by the way in and out by the way out instead);</item>
    /// <item>items beyond the places stand in a spaced block in front of the element, in rows, never stacked;</item>
    /// <item>staff take the free staff places, one member each.</item>
    /// </list>
    /// An element whose models have no occupant place keeps its own layout. A view: read-only for the model.
    /// </summary>
    public static class ServiceRule
    {
        /// <summary>How far from its work node a model's place may stand to be a slot's place (a node at a bay's entry,
        /// ~1.7 m from its centre, finds its own bay and not the next one, ~3 m away).</summary>
        public const float SlotReach = 2f;
        /// <summary>The least spacing (m) of the overflow block in front of an element.</summary>
        public const float OverflowSpacing = 0.6f;
        /// <summary>Where a sitting person's feet stand, in front of the seat point (m; the SitIdle clip moves the pelvis
        /// back over the seat).</summary>
        public const float SeatSitOffset = 0.12f;
        /// <summary>Above this clock speed (model seconds per real second) pose changes are drawn at once, not cross-faded.</summary>
        public const double SnapSpeed = 60.0;

        /// <summary>One place an item can take: a model's occupant place, or a carrier place of a model that has none (a
        /// bay), or a slot's work node with no model at it.</summary>
        public sealed class Unit
        {
            public Transform Point;
            public PlacePose Pose;
            /// <summary>Where the carrier of an item at this place parks (the nearest carrier place of its model), or null.</summary>
            public Transform Carrier;
            /// <summary>The place is itself a carrier place (or a work node): a carrier stands on it, anyone else stands there.</summary>
            public bool CarrierSpot;
            /// <summary>The model the place belongs to (its way in / out, its frame).</summary>
            public Transform Group;
            public Transform WayIn, WayOut;
            /// <summary>The slot work node's id the place stands at, or null.</summary>
            public string Node;
        }

        /// <summary>The places of an element under the rule.</summary>
        public sealed class Places
        {
            public readonly List<Unit> Units = new List<Unit>();
            public readonly List<Transform> Staff = new List<Transform>();
            public Transform WayIn, WayOut;
            /// <summary>The bays' own parked trolleys (<see cref="ItemCarrier.OwnCarriersOf"/>), when no carrier view of the
            /// element shows them.</summary>
            public List<(Transform part, Transform socket)> Own;
        }

        private sealed class State
        {
            public Places Places;
            public readonly Dictionary<Item, int> UnitOf = new Dictionary<Item, int>();
            public readonly HashSet<Item> Present = new HashSet<Item>();
            public readonly HashSet<Item> Now = new HashSet<Item>();
            public readonly Dictionary<Item, (int index, float step)> OverflowOf = new Dictionary<Item, (int, float)>();
        }

        private static readonly ConditionalWeakTable<SElement, State> states = new ConditionalWeakTable<SElement, State>();

        private static State StateOf(SElement owner) => states.GetOrCreateValue(owner);

        /// <summary>A new run (the element is bound): its places read again, every kept place and presence forgotten.</summary>
        public static void Reset(SElement owner)
        {
            if (owner == null) return;
            var st = StateOf(owner);
            st.UnitOf.Clear();
            st.Present.Clear();
            st.Places = null;
            if (Application.isPlaying) st.Places = Read(owner);
            // the members' staff places at this element are taken again from scratch each run
            var stale = new List<object>();
            foreach (var kv in staffClaims) if (kv.Value.element == owner || !IsAlive(kv.Key) || kv.Value.element == null) stale.Add(kv.Key);
            foreach (var k in stale) staffClaims.Remove(k);
            stale.Clear();
            foreach (var kv in staffBeyond) if (kv.Value.element == owner || !IsAlive(kv.Key) || kv.Value.element == null) stale.Add(kv.Key);
            foreach (var k in stale) staffBeyond.Remove(k);
            stale.Clear();
            foreach (var kv in restClaims) if (!IsAlive(kv.Key)) stale.Add(kv.Key);
            foreach (var k in stale) restClaims.Remove(k);
        }

        /// <summary>The element's places: read once per run while playing (when it is bound, before its items exist), fresh
        /// in edit mode.</summary>
        public static Places Of(SElement owner)
        {
            if (owner == null) return new Places();
            if (!Application.isPlaying) return Read(owner);
            var st = StateOf(owner);
            return st.Places ?? (st.Places = Read(owner));
        }

        /// <summary>True for the elements whose held items the rule draws (Multi-Server, Queue, Delay, Agenda): their models'
        /// occupant places are taken by the items, never bound to an item position.</summary>
        public static bool DrawsItemsOf(Component element)
            => element is UnityMultiServer || element is UnityQueue || element is UnityDelay || element is UnityAgenda;

        /// <summary>True when the element draws its items by the rule (its models have an occupant place).</summary>
        public static bool Applies(SElement owner) => owner != null && Of(owner).Units.Count > 0;

        /// <summary>The first occupant place of the element's models (its work point), or null.</summary>
        public static Transform FirstOccupant(SElement owner)
        {
            var ps = Of(owner);
            foreach (var u in ps.Units) if (!u.CarrierSpot) return u.Point;
            return null;
        }

        // ── reading the places ──────────────────────────────────────────────────────────────────────────────────────────

        private static Places Read(SElement owner)
        {
            var ps = new Places();
            var own = ServicePlaces.Of(owner);
            ps.WayIn = own.WayIn;
            ps.WayOut = own.WayOut;
            var groups = new List<(Transform root, List<Place> places, string node)>();
            var seen = new HashSet<Transform>();

            // the element's own nodes, its shown model, the models under it and those it lists
            var direct = new List<Place>();
            foreach (Transform c in owner.transform)
                if (ServicePlaces.TryGet(c, out var p)) { direct.Add(p); seen.Add(c); }
            if (direct.Count > 0) groups.Add((owner.transform, direct, null));
            var sm = owner.GetComponent<StationModel>();
            var inst = sm != null ? sm.Instance : null;
            if (inst != null) AddGroup(groups, seen, inst, null);
            foreach (Transform c in owner.transform)
            {
                if (c == inst || seen.Contains(c) || c.name == StationModel.VirtualChild) continue;
                if (c.GetComponent<SElement>() != null || IsItemView(c)) continue;
                AddGroup(groups, seen, c, null);
            }
            if (owner.placeModels != null)
                foreach (var m in owner.placeModels) if (m != null) AddGroup(groups, seen, m, null);

            // the models at its work nodes: with a slot label any model with an occupant or carrier place (a bay), else the
            // node itself; without one only models with occupant places (rooms, couches), never a bare node (industrial
            // work nodes are where resources stand)
            var element = owner.GetElement();
            bool bySlot = element?.SlotLabel != null || !string.IsNullOrEmpty(SlotLabelField(owner));
            var nodeUnits = new List<Unit>();
            // a place belongs to the work node nearest to it, within reach: bays side by side are one per node
            var nodes = owner.workNodes != null ? owner.workNodes.FindAll(x => x != null) : new List<UnityTransportNode>();
            bool AtNode(Place sp, UnityTransportNode n)
            {
                if (sp.Role != PlaceRole.Occupant && (sp.Role != PlaceRole.Carrier || !bySlot)) return false;
                float d = Flat(sp.Point.position - n.transform.position);
                if (d > SlotReach) return false;
                foreach (var o in nodes) if (o != n && Flat(sp.Point.position - o.transform.position) < d) return false;
                return true;
            }
            if (DrawsItemsOf(owner) || bySlot)
                foreach (var n in nodes)
                {
                    bool found = false;
                    for (int gi = 0; gi < groups.Count; gi++)
                    {
                        var g = groups[gi];
                        if (!g.places.Exists(gp => AtNode(gp, n))) continue;
                        found = true;
                        // a listed or child bay model at the node is that node's bay: a slot label naming the node finds it
                        if (g.node == null && g.root != owner.transform) groups[gi] = (g.root, g.places, n.NodeId);
                    }
                    var near = new Dictionary<Transform, List<Place>>();
                    if (!found)
                        foreach (var sp in ServicePlaces.InScene())
                        {
                            if (sp.Point == null || seen.Contains(sp.Point) || ItemCarrier.NotAPlace(sp.Point) || IsItemView(sp.Point)) continue;
                            if (!AtNode(sp, n)) continue;
                            var root = ModelRoot(sp.Point);
                            if (seen.Contains(root)) continue;
                            if (!near.TryGetValue(root, out var list)) near[root] = list = new List<Place>();
                            list.Add(sp);
                        }
                    foreach (var kv in near)
                    {
                        // the whole model at the node: its staff and carrier places too, not only those within reach
                        AddGroup(groups, seen, kv.Key, n.NodeId);
                        found = true;
                    }
                    if (!found && bySlot)
                        nodeUnits.Add(new Unit { Point = n.transform, Pose = PlacePose.Stand, CarrierSpot = true, Group = n.transform, Node = n.NodeId });
                }

            // units: each model's occupant places, else its carrier places; ordered by order (hierarchy between equals)
            var units = new List<(Unit unit, int order, int index)>();
            foreach (var g in groups)
            {
                var groupWays = g.root == owner.transform ? own : ServicePlaces.Of(g.root);
                Transform wayIn = groupWays.WayIn != null ? groupWays.WayIn : ps.WayIn;
                Transform wayOut = groupWays.WayOut != null ? groupWays.WayOut : groupWays.WayIn != null ? null : ps.WayOut;
                bool anyOccupant = g.places.Exists(x => x.Role == PlaceRole.Occupant);
                foreach (var p in g.places)
                {
                    if (p.Role == PlaceRole.Staff) { ps.Staff.Add(p.Point); continue; }
                    bool unit = anyOccupant ? p.Role == PlaceRole.Occupant : p.Role == PlaceRole.Carrier;
                    if (!unit) continue;
                    var u = new Unit
                    {
                        Point = p.Point, Pose = p.Role == PlaceRole.Carrier ? PlacePose.Stand : p.Pose, CarrierSpot = p.Role == PlaceRole.Carrier,
                        Group = g.root, WayIn = wayIn, WayOut = wayOut, Node = g.node,
                    };
                    if (!u.CarrierSpot) u.Carrier = NearestCarrier(g.places, p.Point.position);
                    units.Add((u, p.Order, units.Count));
                }
            }
            units.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.index.CompareTo(b.index));
            foreach (var u in units) ps.Units.Add(u.unit);
            ps.Units.AddRange(nodeUnits);
            if (owner.GetComponent<ItemCarrier>() == null)
            {
                var trolleys = ItemCarrier.OwnCarriersOf(owner, owner.transform);
                if (trolleys.Count > 0) ps.Own = trolleys;
            }
            return ps;
        }

        // the slot label set on the wrapper (edit mode: no built element to ask)
        private static string SlotLabelField(SElement owner)
        {
            var f = owner.GetType().GetField("slotLabel");
            return f != null && f.FieldType == typeof(string) ? (string)f.GetValue(owner) : null;
        }

        private static void AddGroup(List<(Transform, List<Place>, string)> groups, HashSet<Transform> seen, Transform root, string node)
        {
            var list = new List<Place>();
            foreach (var p in ServicePlaces.Of(root).All)
            {
                if (p.Point == null || seen.Contains(p.Point) || ItemCarrier.NotAPlace(p.Point)) continue;
                list.Add(p);
                seen.Add(p.Point);
            }
            if (list.Count > 0) groups.Add((root, list, node));
        }

        private static Transform NearestCarrier(List<Place> places, Vector3 near)
        {
            Transform best = null;
            float bestD = float.MaxValue;
            foreach (var p in places)
            {
                if (p.Role != PlaceRole.Carrier) continue;
                float d = Flat(p.Point.position - near);
                if (d < bestD - 1e-4f) { best = p.Point; bestD = d; }
            }
            return best;
        }

        // the model a scene place belongs to: its nearest ancestor with levels of detail (a library model's root), else its parent
        private static Transform ModelRoot(Transform t)
        {
            for (var p = t.parent; p != null; p = p.parent) if (p.GetComponent<LODGroup>() != null) return p;
            return t.parent != null ? t.parent : t;
        }

        // an item's visual parented under an element (a person, a bed item): no part of the element
        private static bool IsItemView(Transform t)
        {
            for (var q = t; q != null; q = q.parent)
                if (q.GetComponent<PersonAnimator>() != null || q.name == ItemCarrier.CarrierChild) return true;
            return false;
        }

        private static float Flat(Vector3 d) { d.y = 0f; return d.magnitude; }

        // ── facing ─────────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Where a person at <paramref name="place"/> looks (flat): the place's −Z, the front of everything in the library
        /// (the model orientation rule: flow along local +X, front at local −Z). An unturned place faces its model's
        /// front (a chair row, a desk's staff, a waiting spot); a place turned in its model faces where it is turned (a
        /// nurse beside a bed, a worker at a bench, a patient at a reception desk). Nothing is searched.
        /// </summary>
        public static Vector3 Facing(Transform place)
        {
            Vector3 f = -place.forward; f.y = 0f;
            return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.back;
        }

        /// <summary>Which way the head of a person lying at <paramref name="place"/> points (flat): a lying place lies along
        /// its Z, the head at its +Z — for an unturned place its model's back (a bay's head-wall, a couch's head end, a
        /// table's head, the gantry), the convention a parked carrier follows too (<see cref="ItemCarrier.SocketPose"/>).</summary>
        public static Vector3 HeadOf(Transform place)
        {
            Vector3 head = place.forward; head.y = 0f;
            return head.sqrMagnitude > 1e-6f ? head.normalized : Vector3.forward;
        }

        /// <summary>How a person lying at <paramref name="place"/> is turned: along the place's Z, head (the person's −Z, as
        /// the lying clip lays it) towards <see cref="HeadOf"/>.</summary>
        public static Quaternion LyingRotation(Transform place)
            => Quaternion.LookRotation(-HeadOf(place), Vector3.up);

        /// <summary>Model seconds per real second of the run drawn now (0 without a clock).</summary>
        public static float ModelSecondsPerSecond
        {
            get
            {
                var c = UnitySimClock.Instance;
                return c != null ? (float)(c.ViewSpeed * c.TimeUnitSeconds) : 0f;
            }
        }

        /// <summary>True while poses are drawn at once (the clock runs faster than <see cref="SnapSpeed"/>).</summary>
        public static bool SnapsPoses
        {
            get
            {
                var c = UnitySimClock.Instance;
                return c != null && c.ViewSpeed * c.TimeUnitSeconds > SnapSpeed;
            }
        }

        // ── the items ──────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Draws the items <paramref name="owner"/> holds by the rule; false (nothing drawn) when its models have
        /// no occupant place: its own layout draws them.</summary>
        public static bool Arrange(SElement owner, IEnumerable<Item> items)
        {
            var ps = Of(owner);
            if (ps.Units.Count == 0) return false;
            var st = StateOf(owner);
            Assign(owner, ps, st, items);
            bool hidden = Application.isPlaying && UnityElementLabel.HidesItemsOf(owner);
            int overflow = 0;
            // the block's spacing fits its largest item (a bed among people on foot)
            float step = 0f;
            foreach (Item it in items)
                if (it != null && !st.UnitOf.ContainsKey(it) && it.vItem is GameObject og && og != null) step = Mathf.Max(step, Span(og) * 1.15f);
            Vector3 spacing = Vector3.one * Mathf.Max(OverflowSpacing, step);
            st.OverflowOf.Clear();
            foreach (Item it in items)
            {
                if (!(it?.vItem is GameObject g) || g == null) continue;
                bool newcomer = !st.Present.Contains(it);
                if (hidden || UnityVehicleAnimator.DrawsOnCarrier(it) || ItemCarrier.DrawsItem(it) || VisualStage.Drives(it, owner)) continue;
                var person = g.GetComponent<PersonAnimator>();
                if (st.UnitOf.TryGetValue(it, out int k))
                {
                    var u = ps.Units[k];
                    if (newcomer && person != null && person.animatePlaceMoves && u.WayIn != null) person.WalkVia(u.WayIn.position);
                    Pose(owner, ps, u, g, person, out Vector3 pos, out Quaternion rot, out PersonAnimator.Pose pose);
                    Write(g, pos, rot);
                    if (person != null) { PersonAnimator.SetPose(g, pose, owner); person.NoteFloor(FloorY(u) + ItemVisuals.PivotHeight(g)); }
                }
                else
                {
                    st.OverflowOf[it] = (overflow, spacing.x);
                    OverflowPose(owner, overflow++, spacing.x, g, out Vector3 pos, out Quaternion rot);
                    Write(g, pos, rot);
                    if (person != null) { PersonAnimator.SetPose(g, PersonAnimator.Pose.Stand, owner); person.NoteFloor(pos.y); }
                }
            }
            st.Present.Clear();
            st.Present.UnionWith(st.Now);
            if (Application.isPlaying && ps.Own != null) ItemCarrier.ShowOwnCarriers(ps.Own, owner.GetElement());
            return true;
        }

        // the kept places refreshed: the items gone leave (stand up, out through the way out), the newcomers take the
        // place their slot names or the first free one
        private static void Assign(SElement owner, Places ps, State st, IEnumerable<Item> items)
        {
            st.Now.Clear();
            foreach (Item it in items) if (it != null) st.Now.Add(it);
            foreach (var it in st.Present)
            {
                if (st.Now.Contains(it)) continue;
                if (st.UnitOf.TryGetValue(it, out int k) && it.vItem is GameObject g && g != null && g.GetComponent<PersonAnimator>() is PersonAnimator leaving)
                {
                    var u = ps.Units[k];
                    var way = u.WayOut != null ? u.WayOut : u.WayIn;
                    // the element it went to may have posed it this frame already (a theatre lays it on its table)
                    if (!leaving.PosedThisFrameByOther(owner)) leaving.pose = PersonAnimator.Pose.Stand;
                    if (way != null && leaving.animatePlaceMoves) leaving.LeaveVia(way.position);
                }
            }
            var gone = new List<Item>();
            foreach (var kv in st.UnitOf) if (!st.Now.Contains(kv.Key) || kv.Value >= ps.Units.Count) gone.Add(kv.Key);
            foreach (var it in gone) st.UnitOf.Remove(it);
            var used = new HashSet<int>(st.UnitOf.Values);
            var element = owner.GetElement();
            var carrierView = owner.GetComponent<ItemCarrier>();
            bool takesOff = carrierView != null && carrierView.itemCarrierAction == ItemCarrier.CarrierAction.TakeOff;
            foreach (Item it in items)
            {
                if (it == null || st.UnitOf.ContainsKey(it)) continue;
                // a person who brings a carrier (a wheelchair, a bed) takes no seat: a chair is not where it stops —
                // unless the element takes the carriers off (a discharge lounge: it is seated once off its bed)
                bool rides = !takesOff && it.vItem is GameObject rg && rg != null && ItemCarrier.Of(rg) != null;
                int k = BySlot(ps, element, it, used);
                if (k < 0) for (int i = 0; i < ps.Units.Count; i++)
                        if (!used.Contains(i) && !(rides && ps.Units[i].Pose == PlacePose.Sit && !ps.Units[i].CarrierSpot)) { k = i; break; }
                if (k < 0) continue;   // overflow
                st.UnitOf[it] = k;
                used.Add(k);
            }
        }

        // the free place the item's slot label names: a work node's id, a place's or model's name, or an order number
        private static int BySlot(Places ps, Element element, Item item, HashSet<int> used)
        {
            string v = element?.SlotLabel != null ? element.SlotNodeOf(item) : null;
            if (string.IsNullOrEmpty(v)) return -1;
            for (int i = 0; i < ps.Units.Count; i++)
                if (!used.Contains(i) && ps.Units[i].Node == v) return i;
            for (int i = 0; i < ps.Units.Count; i++)
            {
                var u = ps.Units[i];
                if (!used.Contains(i) && (u.Point.name == v || (u.Group != null && u.Group.name == v))) return i;
            }
            if (int.TryParse(v, out int n) && n >= 0 && n < ps.Units.Count && !used.Contains(n)) return n;
            return -1;
        }

        /// <summary>The place <paramref name="item"/> keeps at <paramref name="owner"/> now, or null (not held, overflow, or
        /// the element not under the rule).</summary>
        public static Unit PlaceOf(SElement owner, Item item)
        {
            if (owner == null || item == null) return null;
            var ps = Of(owner);
            var st = StateOf(owner);
            return st.UnitOf.TryGetValue(item, out int k) && k < ps.Units.Count ? ps.Units[k] : null;
        }

        /// <summary>Where the rule draws <paramref name="item"/>'s pivot (its kept place, or its overflow spot when it is
        /// held without one); false when the rule does not draw it here. Nothing is written.</summary>
        public static bool PivotOf(SElement owner, Item item, out Vector3 pivot)
        {
            pivot = default;
            if (owner == null || item == null || !(item.vItem is GameObject g) || g == null) return false;
            var u = PlaceOf(owner, item);
            if (u == null)
            {
                if (!StateOf(owner).OverflowOf.TryGetValue(item, out var o)) return false;
                OverflowPose(owner, o.index, o.step, g, out pivot, out _);
                return true;
            }
            Pose(owner, Of(owner), u, g, g.GetComponent<PersonAnimator>(), out pivot, out _, out _);
            return true;
        }

        private static float Span(GameObject g)
        {
            Vector3 s = ItemVisuals.SizeOf(g);
            return Mathf.Max(s.x, s.z);
        }

        private static void Write(GameObject g, Vector3 pos, Quaternion rot)
        {
            var t = g.transform;
            if ((t.position - pos).sqrMagnitude > 1e-12f || Quaternion.Angle(t.rotation, rot) > 0.01f) t.SetPositionAndRotation(pos, rot);
        }

        private static float FloorY(Unit u) => Mathf.Min(u.Point.position.y, u.Group != null ? u.Group.position.y : u.Point.position.y);

        /// <summary>A wheelchair beside a couch: from the couch's place, this far (m) across it and toward its foot.</summary>
        private const float BesideAcross = 0.8f, BesideDown = 0.45f;

        /// <summary>Who comes in a wheelchair to place <paramref name="u"/> stops beside it: a lying place (a couch, a table)
        /// whose model says no carrier place.</summary>
        public static bool StopsBeside(Unit u) => u.Pose == PlacePose.Lie && !u.CarrierSpot && u.Carrier == null;

        /// <summary>Where a wheelchair stops beside the couch <paramref name="u"/> (<see cref="StopsBeside"/>), on the floor: on the
        /// side of its model's middle (a couch along a wall), for one in the middle away from its nearest staff place; along
        /// the couch, looking toward the staff.</summary>
        public static (Vector3 position, Quaternion rotation) Beside(Places ps, Unit u)
        {
            Vector3 couch = u.Point.position, head = HeadOf(u.Point), across = Vector3.Cross(Vector3.up, head);
            Transform staff = null;
            foreach (var s in ps.Staff)
                if (s != null && Flat(s.position - couch) < SlotReach && (staff == null || Flat(s.position - couch) < Flat(staff.position - couch))) staff = s;
            float side = u.Group != null ? Vector3.Dot(u.Group.position - couch, across) : 0f;
            if (Mathf.Abs(side) < 0.2f) side = staff != null ? -Vector3.Dot(staff.position - couch, across) : 1f;
            Vector3 at = couch + across * (side < 0f ? -BesideAcross : BesideAcross) - head * BesideDown;
            at.y = FloorY(u);
            bool toHead = staff == null || Vector3.Dot(staff.position - at, head) >= 0f;
            return (at, Quaternion.LookRotation(toHead ? head : -head, Vector3.up));
        }

        /// <summary>Where an item at place <paramref name="u"/> is drawn and its person's pose (see the class summary).</summary>
        private static void Pose(SElement owner, Places ps, Unit u, GameObject g, PersonAnimator person,
                                 out Vector3 pos, out Quaternion rot, out PersonAnimator.Pose pose)
        {
            Vector3 face = Facing(u.Point);
            Quaternion facing = Quaternion.LookRotation(face, Vector3.up);
            var carrier = ItemCarrier.Of(g);
            pose = PersonAnimator.Pose.Stand;
            if (carrier != null)
            {
                // the carrier on its place (a bay's, a room's beside the table), under a lying place, else on the place
                // keeping the place's facing; the item on it
                Vector3 at; Quaternion turn;
                if (person != null && StopsBeside(u) && ItemCarrier.LyingSocket(carrier) == null) (at, turn) = Beside(ps, u);
                else if (u.Carrier != null) (at, turn) = ItemCarrier.SocketPose(u.Carrier);
                else if (u.CarrierSpot) (at, turn) = (u.Point.position, ServicePlaces.TryGet(u.Point, out _)
                                                          ? ItemCarrier.SocketPose(u.Point).rotation : carrier.rotation);   // a bare work node keeps the heading
                else (at, turn) = (new Vector3(u.Point.position.x, FloorY(u), u.Point.position.z), ItemCarrier.SocketPose(u.Point).rotation);
                rot = turn * Quaternion.Inverse(carrier.localRotation);
                pos = at - rot * Vector3.Scale(g.transform.lossyScale, carrier.localPosition);
                // riding a lying carrier the person lies (its animator reads it); a wheelchair is sat in
                pose = ItemCarrier.LyingSocket(carrier) != null ? PersonAnimator.Pose.Lie : PersonAnimator.Pose.Sit;
                return;
            }
            float lift = ItemVisuals.PivotHeight(g);
            if (person == null)
            {
                // a part, a box: its bottom on the place, along the model's flow
                pos = u.Point.position + Vector3.up * lift;
                Quaternion along = (u.Group != null ? u.Group.rotation : owner.transform.rotation) * ItemVisuals.AlongFlow;
                rot = ItemHeading.InPlace(g, along);
                return;
            }
            Vector3 floor = new Vector3(u.Point.position.x, FloorY(u), u.Point.position.z);
            switch (u.Pose)
            {
                case PlacePose.Lie:
                    pos = u.Point.position + Vector3.up * lift;
                    rot = LyingRotation(u.Point);
                    pose = PersonAnimator.Pose.Lie;
                    break;
                case PlacePose.Sit:
                    pos = floor + face * SeatSitOffset + Vector3.up * lift;
                    rot = facing;
                    pose = PersonAnimator.Pose.Sit;
                    break;
                default:
                    pos = floor + Vector3.up * lift;
                    rot = facing;
                    break;
            }
        }

        /// <summary>The <paramref name="k"/>-th spot of the overflow block: in front of the element (its −Z), rows across its
        /// width <paramref name="step"/> apart (at least <see cref="OverflowSpacing"/>), each row further out; facing it.</summary>
        public static Vector3 OverflowSpot(SElement owner, int k, float step)
        {
            ItemVisuals.Footprint(owner, out Vector3 size, out _);
            Transform t = owner.transform;
            Vector3 front = -t.forward; front.y = 0f;
            if (front.sqrMagnitude < 1e-6f) front = Vector3.back;
            front.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, front);
            step = Mathf.Max(OverflowSpacing, step);
            int cols = Mathf.Max(2, Mathf.FloorToInt(Mathf.Max(size.x, 1.2f) / step));
            int row = k / cols, col = k % cols;
            float x = (col - (cols - 1) * 0.5f) * step;
            float depth = Mathf.Max(size.z, 0.5f);
            return new Vector3(t.position.x, t.position.y, t.position.z) + front * (depth * 0.5f + step * (row + 1)) + right * x;
        }

        private static void OverflowPose(SElement owner, int k, float step, GameObject g, out Vector3 pos, out Quaternion rot)
        {
            pos = OverflowSpot(owner, k, step) + Vector3.up * ItemVisuals.PivotHeight(g);
            Vector3 back = owner.transform.forward; back.y = 0f;
            rot = Quaternion.LookRotation(back.sqrMagnitude > 1e-6f ? back.normalized : Vector3.forward, Vector3.up);
        }

        /// <summary>The element's places as places of its view (the view checks): each occupant place, and the overflow
        /// block's first row.</summary>
        public static void Describe(ViewState view, SElement owner)
        {
            var ps = Of(owner);
            foreach (var u in ps.Units) view.Place(u.Point.position, 0.75f);
        }

        // ── staff ──────────────────────────────────────────────────────────────────────────────────────────────────────

        // each member's staff place: the element and the place it took
        private static readonly Dictionary<object, (Component element, Transform place)> staffClaims =
            new Dictionary<object, (Component, Transform)>();
        // each member beyond an element's staff places: its spot in the row in front, kept while it stays
        private static readonly Dictionary<object, (Component element, int index)> staffBeyond =
            new Dictionary<object, (Component, int)>();

        /// <summary>The staff places of <paramref name="element"/> (its models' under the rule), lowest order first.</summary>
        public static List<Transform> StaffPlacesOf(Component element)
        {
            if (element is SElement se) return Of(se).Staff;
            var list = ServicePlaces.Of(element).Of(PlaceRole.Staff);
            return list;
        }

        /// <summary>
        /// Where a person works at <paramref name="element"/>: the staff place <paramref name="member"/> keeps there, else
        /// the first free one (one member each), else in front of the element (its −Z, half its depth plus 0.6 m from its
        /// centre, members beyond the places side by side). <paramref name="face"/> is a point the person looks towards.
        /// Without a member, the first staff place. With <paramref name="near"/> (the work node a member serves at, a bay's)
        /// the free place nearest to it instead of the first.
        /// </summary>
        public static Vector3 StaffPosition(Component element, object member, out Vector3 face, Vector3? near = null)
        {
            face = element.transform.position;
            var places = StaffPlacesOf(element);
            if (places.Count > 0)
            {
                Transform place = null;
                if (member == null) place = places[0];
                else
                {
                    if (staffClaims.TryGetValue(member, out var claim) && claim.element == element && places.Contains(claim.place)) place = claim.place;
                    else
                    {
                        var taken = new HashSet<Transform>();
                        foreach (var kv in staffClaims)
                            if (!ReferenceEquals(kv.Key, member) && kv.Value.element == element && IsAlive(kv.Key)) taken.Add(kv.Value.place);
                        float best = float.MaxValue;
                        foreach (var p in places)
                        {
                            if (taken.Contains(p)) continue;
                            if (near == null) { place = p; break; }
                            float d = Flat(p.position - near.Value);
                            if (d < best) { best = d; place = p; }
                        }
                        if (place != null) { staffClaims[member] = (element, place); staffBeyond.Remove(member); }
                        else staffClaims.Remove(member);
                    }
                }
                if (place != null)
                {
                    face = place.position + Facing(place);
                    return place.position;
                }
            }
            ItemVisuals.Footprint(element, out Vector3 size, out _);
            float depth = Mathf.Max(size.z, 0.5f);
            Vector3 front = -element.transform.forward; front.y = 0f;
            if (front.sqrMagnitude < 1e-6f) front = Vector3.back;
            front.Normalize();
            // members beyond the places (or at an element with none) stand side by side in rows, not on one spot
            int extra = 0;
            if (member != null)
            {
                if (staffBeyond.TryGetValue(member, out var spot) && spot.element == element) extra = spot.index;
                else
                {
                    var used = new HashSet<int>();
                    foreach (var kv in staffBeyond)
                        if (!ReferenceEquals(kv.Key, member) && kv.Value.element == element && IsAlive(kv.Key)) used.Add(kv.Value.index);
                    extra = places.Count;
                    while (used.Contains(extra)) extra++;
                    staffBeyond[member] = (element, extra);
                }
            }
            Vector3 right = Vector3.Cross(Vector3.up, front);
            int col = extra % BeyondColumns, row = extra / BeyondColumns;
            return element.transform.position + front * (depth * 0.5f + 0.6f + OverflowSpacing * row) + right * (OverflowSpacing * col);
        }

        // members beyond an element's staff places: a row this many wide, then the next row further out
        private const int BeyondColumns = 8;

        // ── idle members ──────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>How far from the node an idle member waits at a staff place (m, on the floor).</summary>
        public const float RestReach = 5f;
        /// <summary>The spacing of the block idle members stand in when no staff place is free (m).</summary>
        public const float RestSpacing = 0.7f;

        // each idle member's waiting spot: the node it waits at, and the staff place it took or its spot in the block
        private static readonly Dictionary<object, (string node, Transform place, Vector3 spot)> restClaims =
            new Dictionary<object, (string, Transform, Vector3)>();
        // two people closer than this stand on each other (the view check's pile distance, with a margin)
        private const float RestClear = 0.5f;

        /// <summary>
        /// Where an idle member waits at node <paramref name="nodeId"/> (at <paramref name="at"/>): the free staff place nearest
        /// the node within <see cref="RestReach"/> — of <paramref name="station"/> (the element at the node, if any) or any model
        /// of the scene there (a staff base, a nurses' station, a rest room) — kept while it waits; a place a working member
        /// claims is given up for the next free one. Else a spot of a spaced block, clear of every staff place and of the people
        /// standing there: in front of the station in rows when the scene has no walk grid, else round the node, ring by ring, on
        /// the grid's free cells. <paramref name="face"/> is a point to look at, or null (keep the heading). View only.
        /// </summary>
        public static Vector3 RestPosition(object member, string nodeId, Vector3 at, Component station, out Vector3? face)
        {
            face = null;
            if (member == null) return at;
            if (restClaims.TryGetValue(member, out var c) && c.node == nodeId
                && (c.place != null ? !HeldByOther(c.place, member) : SpotClear(c.spot, member, true)))
                return RestSpot(c, station, out face);
            var held = new HashSet<Transform>();
            foreach (var kv in staffClaims) if (!ReferenceEquals(kv.Key, member) && IsAlive(kv.Key) && kv.Value.place != null) held.Add(kv.Value.place);
            foreach (var kv in restClaims) if (!ReferenceEquals(kv.Key, member) && IsAlive(kv.Key) && kv.Value.place != null) held.Add(kv.Value.place);
            Transform best = null;
            float bestD = RestReach;
            void Consider(Transform p)
            {
                if (p == null || held.Contains(p) || !p.gameObject.activeInHierarchy || Mathf.Abs(p.position.y - at.y) > 1.5f) return;
                // a place the walk grid blocks (beside a bay's bed, behind a wall) is for working there, not for waiting
                if (SceneWalkPaths.Blocked(p.position)) return;
                if (!SpotClear(p.position, member, false)) return;
                float d = Flat(p.position - at);
                if (d < bestD) { bestD = d; best = p; }
            }
            if (station != null) foreach (var p in StaffPlacesOf(station)) Consider(p);
            foreach (var p in ServicePlaces.InScene()) if (p.Role == PlaceRole.Staff) Consider(p.Point);
            c = best != null ? (nodeId, best, best.position) : (nodeId, null, FreeSpot(member, at, station));
            restClaims[member] = c;
            return RestSpot(c, station, out face);
        }

        private static bool HeldByOther(Transform place, object member)
        {
            if (place == null || !place.gameObject.activeInHierarchy) return true;
            foreach (var kv in staffClaims) if (!ReferenceEquals(kv.Key, member) && IsAlive(kv.Key) && kv.Value.place == place) return true;
            return false;
        }

        // nobody else stands or waits within RestClear of p: no other idle member's spot, no person drawn there who is not
        // waiting (a worker at a node or a place); in the block (block = true) no place either — a staff place is kept for
        // the workers, and a patient's (lying, seated, carrier) is where an item is drawn
        private static bool SpotClear(Vector3 p, object member, bool block)
        {
            float clear2 = RestClear * RestClear;
            foreach (var kv in restClaims)
            {
                if (ReferenceEquals(kv.Key, member) || !IsAlive(kv.Key)) continue;
                Vector3 d = kv.Value.spot - p; d.y = 0f;
                if (d.sqrMagnitude < clear2) return false;
            }
            foreach (var a in UnityVehicleAnimator.Active)
            {
                // someone walking past does not take the spot: only those standing (a worker at a node or a place)
                if (a == null || ReferenceEquals(a, member) || restClaims.ContainsKey(a) || !a.isActiveAndEnabled) continue;
                if (a.Executor != null && a.Executor.CurrentLeg != null) continue;
                Vector3 d = a.transform.position - p; d.y = 0f;
                if (d.sqrMagnitude < clear2 && Mathf.Abs(a.transform.position.y - p.y) < 1.5f) return false;
            }
            if (block)
                foreach (var s in ServicePlaces.InScene())
                {
                    if (s.Point == null) continue;
                    Vector3 d = s.Point.position - p; d.y = 0f;
                    if (d.sqrMagnitude < clear2) return false;
                }
            return true;
        }

        private static Vector3 RestSpot((string node, Transform place, Vector3 spot) c, Component station, out Vector3? face)
        {
            face = null;
            if (c.place != null)
            {
                face = c.place.position + Facing(c.place);
                return c.place.position;
            }
            if (station != null) face = station.transform.position;
            return c.spot;
        }

        // the first clear spot of the block: without a walk grid, in front of the station in rows; on a grid (or with no
        // station), round the node ring by ring, the cells the grid blocks skipped
        private static Vector3 FreeSpot(object member, Vector3 at, Component station)
        {
            if (station is SElement element && !SceneWalkPaths.Covers(at))
            {
                for (int k = 0; k < 400; k++)
                {
                    Vector3 s = OverflowSpot(element, k, RestSpacing);
                    s.y = at.y;
                    if (SpotClear(s, member, true)) return s;
                }
                return at;
            }
            for (int r = 0; r <= 12; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                        Vector3 p = at + new Vector3(dx * RestSpacing, 0f, dz * RestSpacing);
                        if (!SceneWalkPaths.Blocked(p) && SpotClear(p, member, true)) return p;
                    }
            return at;
        }

        /// <summary>The pose of the staff place an idle member waits at now (Sit at a desk), or null.</summary>
        public static PlacePose? RestPose(object member)
        {
            if (member == null || !restClaims.TryGetValue(member, out var c) || c.place == null) return null;
            return ServicePlaces.TryGet(c.place, out var p) ? p.Pose : (PlacePose?)null;
        }

        /// <summary>The member no longer waits (it walks off or works): its waiting spot is free.</summary>
        public static void ReleaseRest(object member)
        {
            if (member != null) restClaims.Remove(member);
        }

        /// <summary>The member leaves the staff place it works at (it waits there idle now), keeping any waiting spot.</summary>
        public static void ReleaseWork(object member)
        {
            if (member == null) return;
            staffClaims.Remove(member);
            staffBeyond.Remove(member);
        }

        /// <summary>The pose of the staff place <paramref name="member"/> keeps now (Sit at a desk), or null.</summary>
        public static PlacePose? StaffPose(object member)
        {
            if (member == null || !staffClaims.TryGetValue(member, out var c) || c.place == null) return null;
            return ServicePlaces.TryGet(c.place, out var p) ? p.Pose : (PlacePose?)null;
        }

        /// <summary>The member leaves its staff place and its waiting spot (it walks off).</summary>
        public static void ReleaseStaff(object member)
        {
            if (member == null) return;
            staffClaims.Remove(member);
            staffBeyond.Remove(member);
            restClaims.Remove(member);
        }

        private static bool IsAlive(object member) => !(member is Object o) || o != null;
    }
}
