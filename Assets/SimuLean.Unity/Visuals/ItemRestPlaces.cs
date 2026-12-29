using System.Collections.Generic;
using UnityEngine;
using SimuLean.Resources;

namespace SimuLean.Unity
{
    /// <summary>
    /// An element view that says where a load set down at one of its points will rest — a storage lane's next tier, on top
    /// of what is stacked there; a buffer riding on a crane, its free socket on the crane's platform; a combiner, its
    /// main item's work point and, laying its parts on the main item's load, the place on that load. Read only and cheap: a carrier's view
    /// (<see cref="CraneResourceView"/>) asks it while it lowers the load, so the load goes down onto the stack (over it, at
    /// its height) instead of through it or onto the ground.
    /// </summary>
    public interface IItemRestPlace
    {
        /// <summary>The world position the view will draw <paramref name="item"/>'s pivot at once it is set down at the
        /// network point <paramref name="node"/> by <paramref name="carrier"/> (null: not known); false when the view has no
        /// single place there for it.</summary>
        bool RestOf(Item item, string node, TaskExecutor carrier, out Vector3 pivot);
    }

    /// <summary>The views that answer <see cref="IItemRestPlace"/>; a carrier's view asks them where it unloads.</summary>
    public static class ItemRestPlaces
    {
        private static readonly List<IItemRestPlace> places = new List<IItemRestPlace>();

        /// <summary>True when <paramref name="carrier"/>'s task delivers into <paramref name="element"/>: its requester's output
        /// reaches it, through a connection or carried by a team (the storage a crane works for, the platform an AGV serves,
        /// the rack a stacking crane sets an export down on), or, with no requester, the carrier is the
        /// member the element rides on. An unknown carrier (null) is taken as delivering there.</summary>
        public static bool DeliversInto(TaskExecutor carrier, SimuLean.Element element)
        {
            if (element == null) return false;
            if (carrier == null) return true;
            SimuLean.Element requester = carrier.CurrentTask?.Requester;
            if (requester == null) return element.Ride != null && ReferenceEquals(carrier, element.Ride.Member);
            if (ReferenceEquals(requester, element)) return false;
            if (requester.GetOutput() is SimuLean.GeneralLink link)
                foreach (SimuLean.Element d in link.Outputs) if (ReferenceEquals(d, element)) return true;
            // an output carried by a team (a storage whose crane takes a box from its stack to a rack)
            if (requester.GetOutput() is SimuLean.Resources.ResourceTransportLink carried)
                foreach (SimuLean.Element d in carried.Destinations) if (ReferenceEquals(d, element)) return true;
            return false;
        }

        /// <summary>Registers a view (when it is bound); unregister it when it goes.</summary>
        public static void Register(IItemRestPlace p) { if (p != null && !places.Contains(p)) places.Add(p); }
        public static void Unregister(IItemRestPlace p) => places.Remove(p);

        /// <summary>Where the first registered view with a place at <paramref name="node"/> will rest the item that
        /// <paramref name="carrier"/> sets down there; false when none answers (the carrier then sets it down on the point
        /// itself).</summary>
        public static bool Find(Item item, string node, TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (item == null || node == null) return false;
            for (int i = places.Count - 1; i >= 0; i--)
            {
                var p = places[i];
                if (p == null || (p is Object o && o == null)) { places.RemoveAt(i); continue; }
                if (p.RestOf(item, node, carrier, out pivot)) return true;
            }
            return false;
        }
    }
}
