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
    /// item: its <c>BodySocket</c> / <c>ItemSocket</c> at the item's pivot when it has one, else a hanger's <c>HangSocket</c>
    /// at the item's top centre, else its top under the item's bottom.
    /// <para>A view only: it hears the element's entries as an immediate signal (nothing scheduled, nothing read by the
    /// model), so a run gives the same results with or without carriers.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Item Carrier")]
    [DisallowMultipleComponent]
    public sealed class ItemCarrier : MonoBehaviour, ISignalSink
    {
        public enum CarrierAction { Mount, TakeOff }

        /// <summary>The fields the agent commands set on an element (the component is added the first time).</summary>
        public static readonly string[] Fields = { nameof(itemCarrier), nameof(itemCarrierAction) };

        /// <summary>The child an item's carrier is.</summary>
        public const string CarrierChild = "Carrier";
        /// <summary>The socket of a hanging carrier where the item hangs (the carrier is then above the item).</summary>
        public const string HangSocket = "HangSocket";
        /// <summary>Where a carrier holds its item's root (a skid's or skillet's <c>BodySocket</c>): when the carrier has one,
        /// the item's pivot goes exactly there — its parts below the seat (wheel arches) do not lift or lower it.</summary>
        public static readonly string[] SeatSockets = { "BodySocket", "ItemSocket" };

        [Tooltip("What the items ride on from this element on (a skid, a skillet, a hanger, a pallet): a prefab or a library " +
                 "model. Kept on the elements that follow until one mounts another or takes it off. View only.")]
        public GameObject itemCarrier;
        [Tooltip("Mount: the items get the carrier as they enter. Take Off: the items leave their carrier here.")]
        public CarrierAction itemCarrierAction = CarrierAction.Mount;

        private SElement owner;

        /// <summary>Hooks the element's entries for this run (the clock calls it once the model is built and bound).</summary>
        public void OnRunStarted()
        {
            owner = GetComponent<SElement>();
            var element = owner != null ? owner.GetElement() : null;
            if (element == null) return;
            if (itemCarrierAction == CarrierAction.Mount && itemCarrier == null) return;
            element.GetSimClock().Context.Signals.Subscribe(element, SignalKind.ItemEntered, this, SignalDelivery.Immediate);
        }

        void ISignalSink.OnSignal(in SignalArgs signal)
        {
            if (this == null || !(signal.Item?.vItem is GameObject visual) || visual == null) return;
            if (itemCarrierAction == CarrierAction.TakeOff) TakeOff(visual);
            else Mount(visual, itemCarrier);
        }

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
            var seat = c.GetComponentsInChildren<Transform>().FirstOrDefault(t => SeatSockets.Contains(t.name));
            var hang = c.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == HangSocket);
            Vector3 at;
            if (seat != null)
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

        /// <summary>Takes an item's carrier off (none: nothing).</summary>
        public static void TakeOff(GameObject visual)
        {
            var old = visual != null ? visual.transform.Find(CarrierChild) : null;
            if (old == null) return;
            old.SetParent(null, false);
            UnityCompat.DestroyObject(old.gameObject);
        }

        /// <summary>The carrier an item rides on (its child), or null.</summary>
        public static Transform Of(GameObject visual) => visual != null ? visual.transform.Find(CarrierChild) : null;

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

        /// <summary>Which carrier a mounted carrier was made from (a second mount of the same one changes nothing).</summary>
        [AddComponentMenu("")]
        public sealed class CarrierSource : MonoBehaviour { public GameObject source; }
    }
}
