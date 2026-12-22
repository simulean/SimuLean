using System.Collections.Generic;
using System.Linq;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// What an item rides on from an element on: every item that enters the element gets <see cref="itemCarrier"/> (a skid, a
    /// skillet, a hanger, a pallet — a prefab or a library model) under its visual, and keeps it on the elements that follow
    /// until one mounts another or takes it off (<see cref="CarrierAction.TakeOff"/>). The carrier is a child of the item's
    /// visual, so it travels with it and the item stands on it (an item's layout measures the carrier too). Where it holds the
    /// item: its <c>BodySocket</c> at the item's pivot when it has one, else a hanger's <c>HangSocket</c>
    /// at the item's top centre, else its top under the item's bottom.
    /// <para>A pushed carrier (one with a <see cref="DriverSocket"/>: a bed, a stretcher) leads with its foot end; an element
    /// with <see cref="carrierLead"/> = Head has the carriers brought into it lead with their head end, the person pushing at
    /// the foot end (<see cref="UnityVehicleAnimator"/>). <see cref="CarrierAction.Park"/> leaves an entering item's carrier
    /// standing at the element's carrier place while the item is there (a patient slid onto a table), moves it to
    /// <see cref="exitPark"/> while the case runs and mounts it again when the item is done (at <see cref="remountAt"/>, by
    /// way of <see cref="transferAt"/>) — each drawn at once, as the model spends no time on these moves
    /// (<see cref="animateTransfers"/> rolls the carrier and slides the item across instead). A bay model's own parked
    /// <c>Trolley</c> is hidden while an item that brings its own
    /// carrier (ridden or parked) stands on the carrier place beside it (<see cref="ShowOwnCarriers"/>: this view's element,
    /// and every element the service rule draws).</para>
    /// <para>A view only: it hears the element's entries, process ends and exits as immediate signals (nothing scheduled,
    /// nothing read by the model), so a run gives the same results with or without carriers.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Item Carrier")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(110)]   // after the places (and the people's walks) have drawn the items this frame
    public sealed class ItemCarrier : MonoBehaviour, ISignalSink
    {
        public enum CarrierAction { Mount, TakeOff, Park }

        /// <summary>Which end of a pushed carrier goes first on the moves into an element.</summary>
        public enum CarrierLead { Foot, Head }

        /// <summary>The fields the agent commands set on an element (the component is added the first time).</summary>
        public static readonly string[] Fields =
        {
            nameof(itemCarrier), nameof(itemCarrierAction), nameof(carrierLead), nameof(parkAt), nameof(exitPark),
            nameof(transferAt), nameof(remountAt), nameof(animateTransfers),
        };

        /// <summary>The child an item's carrier is.</summary>
        public const string CarrierChild = "Carrier";
        /// <summary>The socket of a hanging carrier where the item hangs (the carrier is then above the item).</summary>
        public const string HangSocket = "HangSocket";
        /// <summary>Where a carrier holds its item's root (a skid's or skillet's <c>BodySocket</c>): when the carrier has one,
        /// the item's pivot goes exactly there — its parts below the seat (wheel arches) do not lift or lower it.</summary>
        public const string SeatSocket = "BodySocket";
        /// <summary>Where the person pushing a carrier stands (behind its head end: a bed, a stretcher, a wheelchair).</summary>
        public const string DriverSocket = "DriverSocket";
        /// <summary>Where a person rides a carrier (a bed, a stretcher, a wheelchair), hips there. Not a place: it moves with
        /// the carrier.</summary>
        public const string RiderSocket = "RiderSocket";
        /// <summary>A carrier at least this long (m, along its Z) with a <see cref="RiderSocket"/> is lain on (a bed, a
        /// stretcher, a trolley); a shorter one (a wheelchair) is not.</summary>
        public const float LyingLength = 1.5f;
        /// <summary>How far (m) in front of a wheelchair's <see cref="RiderSocket"/> a seated rider's feet stand (as at a chair).</summary>
        public const float SeatFeet = 0.12f;
        /// <summary>A bay model's own parked carrier, beside the carrier place it stands on (<see cref="ShowOwnCarriers"/>).</summary>
        public const string OwnCarrierPart = "Trolley";
        /// <summary>How far from the item (m) a carrier place of another model than the element's own is looked for.</summary>
        public const float SocketReach = 5f;
        /// <summary>A bay's slot is taken while an item of the element stands this close (m, on the floor) to its place.</summary>
        public const float SlotReach = 1f;
        /// <summary>With <see cref="animateTransfers"/>: how long (s, real time) a parked carrier takes to roll to its next
        /// place, and a patient to slide across.</summary>
        public const float GlideSeconds = 1.2f;

        [Tooltip("What the items ride on from this element on (a skid, a skillet, a hanger, a pallet): a prefab or a library " +
                 "model. Kept on the elements that follow until one mounts another or takes it off. View only.")]
        public GameObject itemCarrier;
        [Tooltip("Mount: the items get the carrier as they enter. Take Off: the items leave their carrier here. Park: the " +
                 "carrier stands at this element's carrier place while its item is here (Park At), and is mounted again when the " +
                 "item is done (Remount At). View only.")]
        public CarrierAction itemCarrierAction = CarrierAction.Mount;
        [Tooltip("Which end of a pushed carrier (a bed, a stretcher: one with a DriverSocket) goes first on the moves into this " +
                 "element. Foot (default): the person pushes from the DriverSocket behind the head end. Head: the head end " +
                 "goes first (into a bay whose head-wall is ahead), the person at the foot end. View only.")]
        public CarrierLead carrierLead = CarrierLead.Foot;
        [Tooltip("Park: the node of the element's model (or of a model next to the item) the carrier stands at while its " +
                 "item is here, head end towards its +Z. Empty = the model's first carrier place (Place_Carrier_0, then _1…).")]
        public string parkAt = "";
        [Tooltip("Park: a scene object the parked carrier then rolls to while the item is here (an exit-bay park), head end " +
                 "towards its +Z. None = it stays at the park socket.")]
        public GameObject exitPark;
        [Tooltip("Park: a node (a carrier place) the carrier first rolls to when the item is done, where the item slides onto it (a transfer " +
                 "place beside a table); the two then move to Remount At. Empty = none.")]
        public string transferAt = "";
        [Tooltip("Park: the node (a carrier place) where the item is mounted on its carrier again when it is done, and waits there to leave " +
                 "(a bed on the exit door's axis). Empty = mounted under the item where it is, as it leaves.")]
        public string remountAt = "";
        [Tooltip("Custom animation, off by default: Park's carrier rolls to its places and the item slides across onto it, " +
                 "instead of being drawn there at once. Invented motion: the model spends no time on these moves. View only.")]
        public bool animateTransfers;

        private SElement owner;
        private Element element;

        // the elements whose carriers the views ask about this run (lead, parks)
        private static readonly List<ItemCarrier> running = new List<ItemCarrier>();

        /// <summary>Hooks the element's entries for this run (the clock calls it once the model is built and bound).</summary>
        public void OnRunStarted()
        {
            var se = GetComponent<SElement>();
            OnRunStarted(se != null ? se.GetElement() : null);
        }

        /// <summary>As <see cref="OnRunStarted()"/> for the element this view draws (a model built without a scene: tests).</summary>
        public void OnRunStarted(Element boundTo)
        {
            ClearParked();
            owner = GetComponent<SElement>();
            element = boundTo;
            if (!running.Contains(this)) running.Add(this);
            running.RemoveAll(c => c == null);
            ownCarriers = null;
            if (element == null) return;
            var signals = element.GetSimClock().Context.Signals;
            if (itemCarrierAction == CarrierAction.Park)
            {
                signals.Subscribe(element, SignalKind.ItemEntered, this, SignalDelivery.Immediate);
                signals.Subscribe(element, SignalKind.ProcessEnded, this, SignalDelivery.Immediate);
                signals.Subscribe(element, SignalKind.ItemReady, this, SignalDelivery.Immediate);   // a Delay's item done
                signals.Subscribe(element, SignalKind.ItemExited, this, SignalDelivery.Immediate);
            }
            else if (itemCarrierAction == CarrierAction.TakeOff || itemCarrier != null)
                signals.Subscribe(element, SignalKind.ItemEntered, this, SignalDelivery.Immediate);
            ownCarriers = OwnCarriers();
        }

        private void OnDisable() => running.Remove(this);

        private void OnDestroy() => ClearParked();

        void ISignalSink.OnSignal(in SignalArgs signal)
        {
            if (this == null || !(signal.Item?.vItem is GameObject visual) || visual == null) return;
            if (itemCarrierAction == CarrierAction.Park)
            {
                if (signal.Kind == SignalKind.ItemEntered) Park(signal.Item, visual);
                else if (signal.Kind == SignalKind.ProcessEnded || signal.Kind == SignalKind.ItemReady) BringBack(signal.Item);
                else if (signal.Kind == SignalKind.ItemExited) Release(signal.Item, visual);
                return;
            }
            if (itemCarrierAction == CarrierAction.TakeOff) TakeOff(visual);
            else if (!Mobility.Decides(signal.Item, visual)) Mount(visual, itemCarrier);   // a person's mobility decides its carrier
        }

        // ── which end leads ─────────────────────────────────────────────────

        /// <summary>The lead of the moves into the element located at <paramref name="node"/> (its location or one of its work
        /// nodes): Foot unless such an element's carrier view says Head.</summary>
        public static CarrierLead LeadInto(string node)
        {
            if (string.IsNullOrEmpty(node)) return CarrierLead.Foot;
            foreach (var c in running)
            {
                if (c == null || c.carrierLead == CarrierLead.Foot || c.element == null) continue;
                if (c.element.Location == node) return c.carrierLead;
                if (c.owner != null && c.owner.workNodes != null)
                    foreach (var n in c.owner.workNodes) if (n != null && n.NodeId == node) return c.carrierLead;
            }
            return CarrierLead.Foot;
        }

        /// <summary>The lead of the element <paramref name="item"/> is in now (its carrier view's <see cref="carrierLead"/>),
        /// Foot when none says Head.</summary>
        public static CarrierLead LeadAt(Item item)
        {
            if (item == null) return CarrierLead.Foot;
            foreach (var c in running)
            {
                if (c == null || c.carrierLead == CarrierLead.Foot || c.element == null) continue;
                var inside = c.element.StatsCollector?.ItemsInside;
                if (inside != null && inside.Contains(item)) return c.carrierLead;
            }
            return CarrierLead.Foot;
        }

        /// <summary>Where the person pushing <paramref name="carrier"/> stands, in the carrier's own frame: its
        /// <see cref="DriverSocket"/> (lead Foot), or the same gap beyond its foot end (lead Head). False without a driver
        /// socket.</summary>
        public static bool DriverPoint(Transform carrier, CarrierLead lead, out Vector3 local)
        {
            local = default;
            var socket = carrier != null ? Find(carrier, DriverSocket) : null;
            if (socket == null) return false;
            local = carrier.InverseTransformPoint(socket.position);
            if (lead == CarrierLead.Foot) return true;
            // the carrier's extent along its own Z (its meshes, in its frame): mirror the driver about its middle
            float min = float.MaxValue, max = float.MinValue;
            foreach (var r in carrier.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                Bounds b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float z = carrier.InverseTransformPoint(r.transform.TransformPoint(corner)).z;
                    min = Mathf.Min(min, z); max = Mathf.Max(max, z);
                }
            }
            if (min > max) { min = max = 0f; }
            local.z = min + max - local.z;
            return true;
        }

        /// <summary>Turns and places <paramref name="visual"/> so that its carrier <paramref name="carrier"/> (its child)
        /// stands at <paramref name="position"/> / <paramref name="rotation"/>.</summary>
        public static void PoseByCarrier(Transform visual, Transform carrier, Vector3 position, Quaternion rotation)
        {
            Quaternion r = rotation * Quaternion.Inverse(carrier.localRotation);
            Vector3 offset = r * Vector3.Scale(visual.lossyScale, carrier.localPosition);
            visual.SetPositionAndRotation(position - offset, r);
        }

        // ── mount / take off ────────────────────────────────────────────────

        /// <summary>Puts <paramref name="carrier"/> under <paramref name="visual"/> (replacing another): its top at the item's
        /// bottom, centred under it; a hanger's <see cref="HangSocket"/> at the item's top.</summary>
        public static void Mount(GameObject visual, GameObject carrier)
        {
            if (visual == null || carrier == null) return;
            var old = visual.transform.Find(CarrierChild);
            if (old != null)
            {
                var tag = old.GetComponent<CarrierSource>();
                if (tag != null && tag.source == carrier) return;   // already on it
                TakeOff(visual);
            }
            if (!ItemBounds(visual, out Bounds item)) return;
            var c = Object.Instantiate(carrier);
            c.name = CarrierChild;
            c.AddComponent<CarrierSource>().source = carrier;
            foreach (var col in c.GetComponentsInChildren<Collider>()) UnityCompat.DestroyObject(col);
            // along the item: the carrier's own axes follow the item's (a library model runs along +X, like the item)
            c.transform.SetPositionAndRotation(visual.transform.position, visual.transform.rotation);
            var seat = c.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == SeatSocket);
            var hang = c.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == HangSocket);
            Vector3 at;
            bool person = visual.GetComponent<PersonAnimator>() != null;
            var lying = person ? LyingSocket(c.transform) : null;
            var sitting = person && lying == null ? Find(c.transform, RiderSocket) : null;
            if (sitting != null)
            {
                // seated: the person faces away from the pusher, its feet SeatFeet in front of the seat, on the floor
                var driver = Find(c.transform, DriverSocket);
                Vector3 front = driver != null ? sitting.position - driver.position : c.transform.forward;
                front.y = 0f;
                Vector3 facing = visual.transform.forward; facing.y = 0f;
                if (front.sqrMagnitude > 1e-6f && facing.sqrMagnitude > 1e-6f)
                {
                    // about the vertical only: FromToRotation tips the chair over when the two are opposite
                    c.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(front, facing, Vector3.up), Vector3.up)
                                           * c.transform.rotation;
                    front = facing;
                }
                front = front.sqrMagnitude > 1e-6f ? front.normalized : Vector3.forward;
                Vector3 feet = new Vector3(sitting.position.x, c.transform.position.y, sitting.position.z) + front * SeatFeet;
                at = visual.transform.position + (c.transform.position - feet);
            }
            else if (lying != null)
                at = visual.transform.position + (c.transform.position - lying.position);   // a person lies with its origin there
            else if (seat != null)
                at = visual.transform.position + (c.transform.position - seat.position);
            else if (hang != null)
                at = new Vector3(item.center.x, item.max.y, item.center.z) + (c.transform.position - hang.position);
            else
            {
                if (!Bounds(c, out Bounds cb)) { UnityCompat.DestroyObject(c); return; }
                at = c.transform.position + new Vector3(item.center.x - cb.center.x, item.min.y - cb.max.y, item.center.z - cb.center.z);
            }
            c.transform.position = at;
            c.transform.SetParent(visual.transform, true);
        }

        /// <summary>Takes an item's carrier off (none: nothing). A carrier someone pushes is handed to that person, empty
        /// (<see cref="UnityVehicleAnimator.TakeEmptyCarrier"/>: the crew walks its stretcher back), else removed.</summary>
        public static void TakeOff(GameObject visual)
        {
            var old = visual != null ? visual.transform.Find(CarrierChild) : null;
            if (old == null) return;
            old.SetParent(null, true);
            if (UnityVehicleAnimator.TakeEmptyCarrier(old)) return;
            UnityCompat.DestroyObject(old.gameObject);
        }

        /// <summary>The carrier an item rides on (its child), or null.</summary>
        public static Transform Of(GameObject visual) => visual != null ? visual.transform.Find(CarrierChild) : null;

        // ── park ────────────────────────────────────────────────────────────

        // A carrier parked by this element: the legs it rolls (each from where it stands to a pose over GlideSeconds, or the
        // item sliding onto it), whether its item rides on it again, and the carrier's pose under the item when taken off
        private sealed class Parked
        {
            public Item Item;
            public Transform Carrier;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public readonly Queue<Leg> Legs = new Queue<Leg>();
            public Leg Current;
            public bool Mounted;     // the item rides on it again (seated at the transfer / remount socket)
            public Vector3 SlideFrom;
            public Quaternion SlideFromRotation;
        }

        private sealed class Leg
        {
            public Vector3 To, From;
            public Quaternion ToRotation, FromRotation;
            public bool Slide;       // the item slides from where its place drew it onto the carrier (which stands still)
            public float Start;      // real time
        }

        private readonly List<Parked> parked = new List<Parked>();
        private static readonly HashSet<Item> drawnByCarriers = new HashSet<Item>();

        /// <summary>True while a carrier view draws <paramref name="item"/> itself (sliding onto its carrier, waiting on it at
        /// the remount socket): its place does not draw it then.</summary>
        public static bool DrawsItem(Item item) => item != null && drawnByCarriers.Contains(item);

        /// <summary>The carriers this element has parked now, not yet under their item again (read-only: tests, checks).</summary>
        public IEnumerable<Transform> ParkedCarriers => parked.Where(p => p.Carrier != null && !p.Mounted).Select(p => p.Carrier);

        private void Park(Item item, GameObject visual)
        {
            var carrier = Of(visual);
            if (carrier == null || parked.Any(x => x.Item == item)) return;
            var socket = ParkPlace(visual.transform.position);
            if (socket == null) return;
            var p = new Parked { Item = item, Carrier = carrier, LocalPosition = carrier.localPosition, LocalRotation = carrier.localRotation };
            carrier.SetParent(null, true);
            carrier.name = CarrierChild + " (parked)";
            parked.Add(p);
            p.Legs.Enqueue(Roll(SocketPose(socket)));
            if (exitPark != null) p.Legs.Enqueue(Roll(SocketPose(exitPark.transform)));
            if (!animateTransfers) Roll(p, 0f, instant: true);
        }

        // the item is done: its carrier comes back for it (to the transfer place, where the item slides across, then to the
        // remount socket); without either the carrier is mounted again only as the item leaves
        private void BringBack(Item item)
        {
            var p = parked.Find(x => x.Item == item);
            if (p == null || p.Mounted || p.Carrier == null) return;
            Vector3 near = item.vItem is GameObject v && v != null ? v.transform.position : p.Carrier.position;
            var transfer = string.IsNullOrEmpty(transferAt) ? null : FindSocket(transferAt, near);
            var remount = string.IsNullOrEmpty(remountAt) ? null : FindSocket(remountAt, near);
            if (transfer == null && remount == null) return;
            p.Legs.Enqueue(Roll(SocketPose(transfer != null ? transfer : remount)));
            p.Legs.Enqueue(new Leg { Slide = true });
            if (transfer != null && remount != null) p.Legs.Enqueue(Roll(SocketPose(remount)));
            if (!animateTransfers) Roll(p, 0f, instant: true);
        }

        // the item leaves: whatever is left of its carrier's legs is done at once, and it rides on its carrier again
        private void Release(Item item, GameObject visual)
        {
            var p = parked.Find(x => x.Item == item);
            if (p == null) return;
            Roll(p, 0f, instant: true);
            parked.Remove(p);
            drawnByCarriers.Remove(item);
            if (p.Carrier == null) return;
            if (!p.Mounted)
            {
                // under the item where it is, as it came (it rides on as it arrived)
                p.Carrier.SetParent(visual.transform, false);
                p.Carrier.localPosition = p.LocalPosition;
                p.Carrier.localRotation = p.LocalRotation;
            }
            p.Carrier.name = CarrierChild;
            Mobility.Apply(item, visual);   // a mobility written while it was parked takes effect now
        }

        // the item on its carrier again: posed by the carrier where it stands, the carrier its child
        private static void SeatOn(Parked p, Transform visual)
        {
            Vector3 at = p.Carrier.position;
            Quaternion r = p.Carrier.rotation;
            p.Carrier.SetParent(visual, false);
            p.Carrier.localPosition = p.LocalPosition;
            p.Carrier.localRotation = p.LocalRotation;
            PoseByCarrier(visual, p.Carrier, at, r);
            p.Carrier.name = CarrierChild;
            p.Mounted = true;
        }

        private static Leg Roll((Vector3 position, Quaternion rotation) to) => new Leg { To = to.position, ToRotation = to.rotation };

        /// <summary>The pose a carrier parked at <paramref name="socket"/> takes: on it, its head end (local −Z) towards the
        /// socket's +Z (a bay's head-wall, a table's head), level.</summary>
        public static (Vector3 position, Quaternion rotation) SocketPose(Transform socket)
        {
            Vector3 f = socket.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            return (socket.position, Quaternion.LookRotation(-f.normalized, Vector3.up));
        }

        // where the carriers roll and the items slide, one frame
        private void LateUpdate() => UpdateView(Time.time);

        /// <summary>The frame's work at real time <paramref name="now"/> (s): the parked carriers' legs, the bays' own
        /// carriers shown or hidden. Callable without a running clock (tests).</summary>
        public void UpdateView(float now)
        {
            foreach (var p in parked) Roll(p, now, instant: !animateTransfers);
            if (ownCarriers != null) ShowOwnCarriers(ownCarriers, element);
        }

        /// <summary>Plays the parked carriers' legs to their end at once (tests; a run captured mid-glide).</summary>
        public void FinishLegs() { foreach (var p in parked) Roll(p, 0f, instant: true); }

        private static void Roll(Parked p, float now, bool instant)
        {
            while (p.Carrier != null)
            {
                if (p.Current == null)
                {
                    if (p.Legs.Count == 0) return;
                    p.Current = p.Legs.Dequeue();
                    if (!Begin(p, p.Current, now)) { p.Current = null; continue; }
                }
                var leg = p.Current;
                float u = instant ? 1f : Mathf.Clamp01((now - leg.Start) / GlideSeconds);
                float s = Mathf.SmoothStep(0f, 1f, u);
                var v = p.Item?.vItem as GameObject;
                if (leg.Slide)
                {
                    if (v != null) v.transform.SetPositionAndRotation(Vector3.Lerp(p.SlideFrom, leg.To, s), Quaternion.Slerp(p.SlideFromRotation, leg.ToRotation, s));
                    if (u >= 1f && v != null) SeatOn(p, v.transform);   // across: it rides on its carrier again
                }
                else
                {
                    Vector3 at = Vector3.Lerp(leg.From, leg.To, s);
                    Quaternion r = Quaternion.Slerp(leg.FromRotation, leg.ToRotation, s);
                    if (p.Mounted && v != null) PoseByCarrier(v.transform, p.Carrier, at, r);
                    else p.Carrier.SetPositionAndRotation(at, r);
                }
                if (u < 1f) return;
                p.Current = null;
            }
        }

        // a leg starts from where the carrier stands; a slide seats the item on it and draws it from where its place left it
        private static bool Begin(Parked p, Leg leg, float now)
        {
            leg.Start = now;
            leg.From = p.Carrier.position;
            leg.FromRotation = p.Carrier.rotation;
            if (!leg.Slide) return true;
            if (!(p.Item?.vItem is GameObject v) || v == null) return false;
            p.SlideFrom = v.transform.position;
            p.SlideFromRotation = v.transform.rotation;
            // where the item lies on its carrier as it stands (the carrier, not yet its child, stays still during the slide)
            leg.ToRotation = p.Carrier.rotation * Quaternion.Inverse(p.LocalRotation);
            leg.To = p.Carrier.position - leg.ToRotation * Vector3.Scale(v.transform.lossyScale, p.LocalPosition);
            drawnByCarriers.Add(p.Item);
            return true;
        }

        private void ClearParked()
        {
            foreach (var p in parked)
            {
                drawnByCarriers.Remove(p.Item);
                if (p.Carrier != null && !p.Mounted && p.Carrier.parent == null) UnityCompat.DestroyObject(p.Carrier.gameObject);
            }
            parked.Clear();
            if (ownCarriers != null) foreach (var o in ownCarriers) if (o.part != null) o.part.gameObject.SetActive(true);
        }

        // ── sockets ─────────────────────────────────────────────────────────

        /// <summary>Where the carrier of an item entering at <paramref name="near"/> parks: <see cref="parkAt"/>, else the
        /// element's own model's carrier place (lowest order, then nearest), else another model's within
        /// <see cref="SocketReach"/>; or null.</summary>
        public Transform ParkPlace(Vector3 near)
        {
            if (!string.IsNullOrEmpty(parkAt)) return FindSocket(parkAt, near);
            var own = ServicePlaces.NearestOf(ServicePlaces.Of(transform).All, near, float.MaxValue, PlaceRole.Carrier, null, NotAPlace);
            return own != null ? own : ServicePlaces.Nearest(near, SocketReach, PlaceRole.Carrier, null, NotAPlace);
        }

        /// <summary>A node that holds no place although it is named as one: under an item's carrier (a bed's own nodes) or
        /// under a bay's own parked <see cref="OwnCarrierPart"/>.</summary>
        public static bool NotAPlace(Transform t) => IsCarrier(t) || UnderPart(t, OwnCarrierPart);

        /// <summary>The socket named <paramref name="name"/> of this element's own model nearest <paramref name="near"/>, else
        /// of another model in the scene within <see cref="SocketReach"/> of it (a bay placed at a work node), or null.</summary>
        public Transform FindSocket(string name, Vector3 near)
        {
            Transform best = Nearest(GetComponentsInChildren<Transform>(true).Where(t => t.name == name && !IsCarrier(t)), near, float.MaxValue);
            return best != null ? best : Nearest(SceneSockets(name), near, SocketReach);
        }

        private static bool UnderPart(Transform t, string part)
        {
            for (var p = t.parent; p != null; p = p.parent) if (p.name == part) return true;
            return false;
        }

        private static readonly Dictionary<string, List<Transform>> sceneSockets = new Dictionary<string, List<Transform>>();
        private static int socketsFrame = -1;

        // the scene's transforms of that name (looked up once a frame at most: entries come in bursts)
        private static IEnumerable<Transform> SceneSockets(string name)
        {
            if (!Application.isPlaying || socketsFrame != Time.frameCount) { sceneSockets.Clear(); socketsFrame = Time.frameCount; }
            if (!sceneSockets.TryGetValue(name, out var list))
                sceneSockets[name] = list = UnityCompat.FindAll<Transform>(false).Where(t => t.name == name && !IsCarrier(t)).ToList();
            return list.Where(t => t != null);
        }

        // a socket of an item's carrier (a bed's own sockets) is never a place to park at
        private static bool IsCarrier(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name.StartsWith(CarrierChild, System.StringComparison.Ordinal)) return true;
            return false;
        }

        private static Transform Nearest(IEnumerable<Transform> sockets, Vector3 near, float reach)
        {
            Transform best = null;
            float bestD = reach * reach;
            foreach (var s in sockets)
            {
                Vector3 d = s.position - near; d.y = 0f;
                if (d.sqrMagnitude <= bestD) { bestD = d.sqrMagnitude; best = s; }
            }
            return best;
        }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var f = Find(c, name);
                if (f != null) return f;
            }
            return null;
        }

        // ── the bays' own carriers ──────────────────────────────────────────

        private List<(Transform part, Transform socket)> ownCarriers;

        /// <summary>The bay models' own parked carriers this element shows while their slot is empty: a <c>Trolley</c> part
        /// beside a carrier place, under the element or within <see cref="ServiceRule.SlotReach"/> of one of its work
        /// nodes (the reach that finds an item's bay for its slot, so the trolley hidden is the one its patient replaces).</summary>
        public List<(Transform part, Transform socket)> OwnCarriers() => OwnCarriersOf(owner != null ? owner : GetComponent<SElement>(), transform);

        /// <summary>The bay models' own parked carriers of the element at <paramref name="at"/> (<see cref="OwnCarriers"/>).</summary>
        public static List<(Transform part, Transform socket)> OwnCarriersOf(SElement owner, Transform at)
        {
            var found = new List<(Transform, Transform)>();
            var points = new List<Vector3> { at.position };
            if (owner != null && owner.workNodes != null)
                points.AddRange(owner.workNodes.Where(n => n != null).Select(n => n.transform.position));
            IEnumerable<Transform> sockets = ServicePlaces.Of(at).Of(PlaceRole.Carrier)
                .Concat(ServicePlaces.InScene().Where(s => s.Role == PlaceRole.Carrier && s.Point != null
                                                           && points.Any(p => Flat(s.Point.position - p) <= ServiceRule.SlotReach)).Select(s => s.Point))
                .Distinct();
            foreach (var s in sockets)
            {
                var part = s.parent != null ? s.parent.Find(OwnCarrierPart) : null;
                if (part == null) continue;
                // one place per part (its lowest order): a room's transfer and exit places stand beside the same trolley
                int i = found.FindIndex(f => f.Item1 == part);
                if (i < 0) found.Add((part, s));
                else if (Order(s) < Order(found[i].Item2)) found[i] = (part, s);
            }
            return found;
        }

        private static float Flat(Vector3 d) { d.y = 0f; return d.magnitude; }

        private static int Order(Transform place) => ServicePlaces.TryGet(place, out var p) ? p.Order : int.MaxValue;

        /// <summary>Hides each bay's own <see cref="OwnCarrierPart"/> while an item of <paramref name="element"/> that brings
        /// its own carrier — ridden (its visual's <see cref="CarrierChild"/>) or parked by a carrier view — stands on the
        /// carrier place beside it, and shows it otherwise: a patient lying on the bay's own trolley keeps it. Several
        /// elements share a bay (assessment, treatment, review at one bed): while playing, a part one of them hides in a
        /// frame stays hidden that frame, whatever the others find.</summary>
        public static void ShowOwnCarriers(List<(Transform part, Transform socket)> own, Element element)
        {
            if (own == null || own.Count == 0) return;
            if (Application.isPlaying && hiddenFrame != Time.frameCount) { hiddenThisFrame.Clear(); hiddenFrame = Time.frameCount; }
            var inside = element?.StatsCollector?.ItemsInside;
            foreach (var (part, socket) in own)
            {
                if (part == null || socket == null) continue;
                bool taken = false;
                if (inside != null)
                    foreach (var item in inside)
                        if (item?.vItem is GameObject v && v != null && v.activeInHierarchy && Flat(v.transform.position - socket.position) <= SlotReach
                            && (Of(v) != null || IsParked(item)))
                        { taken = true; break; }
                if (taken && Application.isPlaying) hiddenThisFrame.Add(part);
                else if (!taken && hiddenThisFrame.Contains(part)) continue;   // another element sharing the bay hid it
                if (part.gameObject.activeSelf == taken) part.gameObject.SetActive(!taken);
            }
        }

        private static readonly HashSet<Transform> hiddenThisFrame = new HashSet<Transform>();
        private static int hiddenFrame = -1;

        // the item's carrier stands parked by a carrier view (it is off the item while the item is served)
        internal static bool IsParked(Item item)
        {
            foreach (var c in running)
                if (c != null)
                    foreach (var p in c.parked) if (p.Item == item && p.Carrier != null) return true;
            return false;
        }

        // ── checks ──────────────────────────────────────────────────────────

        /// <summary>What is wrong with this carrier view's settings (the scene as edited): a park, transfer or remount node
        /// that is not there, park options without Park, an own carrier with no bay to show. Each sentence names the element.</summary>
        public List<string> Problems()
        {
            var problems = new List<string>();
            string who = $"'{name}' (Item Carrier)";
            bool park = itemCarrierAction == CarrierAction.Park;
            if (!park)
            {
                foreach (var (field, set) in new[] { (nameof(parkAt), !string.IsNullOrEmpty(parkAt)), (nameof(exitPark), exitPark != null),
                                                      (nameof(transferAt), !string.IsNullOrEmpty(transferAt)), (nameof(remountAt), !string.IsNullOrEmpty(remountAt)) })
                    if (set) problems.Add($"{who}: {field} applies only with itemCarrierAction = Park.");
            }
            else
            {
                owner = owner != null ? owner : GetComponent<SElement>();
                Vector3 at = transform.position;
                if (ParkPlace(at) == null && !WorkNodes().Any(n => ParkPlace(n) != null))
                    problems.Add($"{who}: no {(string.IsNullOrEmpty(parkAt) ? "carrier place (Place_Carrier_n)" : $"node '{parkAt}'")} on its model " +
                                 $"or within {SocketReach} m of it (set parkAt to a carrier place of the room's model).");
                foreach (var (field, socket) in new[] { (nameof(transferAt), transferAt), (nameof(remountAt), remountAt) })
                    if (!string.IsNullOrEmpty(socket) && FindSocket(socket, at) == null && !WorkNodes().Any(n => FindSocket(socket, n) != null))
                        problems.Add($"{who}: {field} = '{socket}' is no node of its model or within {SocketReach} m of it.");
                // only a Multi-Server leaves the item to its carrier view while it slides across and waits on its carrier
                if ((!string.IsNullOrEmpty(transferAt) || !string.IsNullOrEmpty(remountAt)) && !(owner is UnityMultiServer))
                    problems.Add($"{who}: transferAt / remountAt need a Multi-Server (another element draws its items itself).");
                if (!string.IsNullOrEmpty(transferAt) && string.IsNullOrEmpty(remountAt))
                    problems.Add($"{who}: transferAt needs remountAt (where the carrier takes its item after the transfer).");
            }
            return problems;
        }

        private IEnumerable<Vector3> WorkNodes()
            => owner != null && owner.workNodes != null ? owner.workNodes.Where(n => n != null).Select(n => n.transform.position) : Enumerable.Empty<Vector3>();

        /// <summary>The problems of every carrier view under <paramref name="root"/> (null = the scene): the errors
        /// <c>simulean_validate</c> answers.</summary>
        public static List<string> ProblemsIn(GameObject root)
        {
            var views = root != null ? root.GetComponentsInChildren<ItemCarrier>(true) : UnityCompat.FindAll<ItemCarrier>(true).ToArray();
            return views.SelectMany(v => v.Problems()).ToList();
        }

        // the item's own visual, without a carrier it already has
        private static bool ItemBounds(GameObject visual, out Bounds b)
        {
            b = default;
            bool any = false;
            var carrier = Of(visual);
            foreach (var r in visual.GetComponentsInChildren<Renderer>())
            {
                if (carrier != null && r.transform.IsChildOf(carrier)) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any;
        }

        private static bool Bounds(GameObject go, out Bounds b)
        {
            b = default;
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return false;
            b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return true;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Transform, Transform> lyingSockets =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Transform, Transform>();

        /// <summary>True when <paramref name="carrier"/> is ridden by a person (it has a <see cref="RiderSocket"/>: a bed, a
        /// stretcher, a wheelchair).</summary>
        public static bool HasRiderSocket(Transform carrier) => carrier != null && Find(carrier, RiderSocket) != null;

        /// <summary>The <see cref="RiderSocket"/> of a carrier sat in (one shorter than <see cref="LyingLength"/>: a
        /// wheelchair), or null.</summary>
        public static Transform SeatedSocket(Transform carrier)
            => carrier != null && LyingSocket(carrier) == null ? Find(carrier, RiderSocket) : null;

        /// <summary>The <see cref="RiderSocket"/> of <paramref name="carrier"/> when a person rides it lying (it is at least
        /// <see cref="LyingLength"/> long along its own Z: a bed, a stretcher), else null (a wheelchair, a skid). Measured once
        /// per carrier.</summary>
        public static Transform LyingSocket(Transform carrier)
        {
            if (carrier == null) return null;
            if (lyingSockets.TryGetValue(carrier, out var known)) return known;   // null: measured, not lain on
            Transform socket = null;
            foreach (var t in carrier.GetComponentsInChildren<Transform>(true)) if (t.name == RiderSocket) { socket = t; break; }
            if (socket != null && LengthAlongZ(carrier) < LyingLength) socket = null;
            lyingSockets.Add(carrier, socket);
            return socket;
        }

        // the carrier's extent along its own Z (its renderers' boxes in its frame)
        private static float LengthAlongZ(Transform carrier)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var r in carrier.GetComponentsInChildren<Renderer>(true))
            {
                Bounds lb = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float z = carrier.InverseTransformPoint(r.transform.TransformPoint(corner)).z;
                    min = Mathf.Min(min, z); max = Mathf.Max(max, z);
                }
            }
            return max > min ? (max - min) * carrier.lossyScale.z : 0f;
        }

        /// <summary>Which carrier a mounted carrier was made from (a second mount of the same one changes nothing).</summary>
        [AddComponentMenu("")]
        public sealed class CarrierSource : MonoBehaviour { public GameObject source; }
    }
}
