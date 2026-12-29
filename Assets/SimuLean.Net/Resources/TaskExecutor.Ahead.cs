using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    // A free member kept by its team's planner for work that is not ready yet: it goes to the pick-up and waits there, IDLE.
    // It goes on being free: any request takes it, on the way too.
    public partial class TaskExecutor
    {
        /// <summary>The work it is kept for (null: none).</summary>
        internal object KeptFor { get; private set; }

        /// <summary>Kept, while free, for <paramref name="work"/>, which starts at <paramref name="node"/>: it drives there (a spatial member)
        /// and waits. <paramref name="way"/>: the one its planner chose (null: the shortest).</summary>
        internal void KeepFor(object work, string node, IReadOnlyList<string> way = null)
        {
            if (!IsAvailable) return;
            KeptFor = work;
            if (Mode != ResourceMode.Spatial || node == null || aheadTo == node) return;   // on its way there already
            bool own = CurrentTask != null;
            if (!own && !draining && Location == node) return;
            if (own) YieldOwnWork();
            Parking?.Release(this);
            aheadTo = node;
            aheadWay = way;
            ownWork = new OwnWork(OwnWorkKind.Ahead, true);
            ownTask = new TaskSequence(TaskType.Other, null, "Go ahead") { Interruption = ownWork, Preemptable = false }.Travel(node);
            Execute(ownTask);
        }
        private string aheadTo;   // where it is driving ahead of its work (null: it is not)
        private IReadOnlyList<string> aheadWay;

        /// <summary>Kept no longer: what a free member does by itself (home, parking, an opportunity charge). On its way, it
        /// gets there first.</summary>
        internal void KeepNoMore()
        {
            if (KeptFor == null) return;
            KeptFor = null;
            if (CurrentTask == null && !draining && IsAvailable) OnItsOwn();
        }

        private void OnItsOwn()
        {
            if (ReturnHome && Mode == ResourceMode.Spatial && !ParkWhenIdle) AfterTask();
            else StartIdleWork();
        }

        /// <summary>Where it could start a task given now, and when it would be there: on its way on work that gives way, the
        /// next node of its route.</summary>
        internal string PlaceIfTaken(out double at)
        {
            double now = simClock.GetSimulationTime();
            at = now;
            if (Mode != ResourceMode.Spatial) return null;
            var leg = CurrentLeg;
            if (leg == null) return Location;
            if (draining) { at = double.IsNaN(StepEndTime) ? now : Math.Max(now, StepEndTime); return Location; }
            if (TravelModel is TrafficNetworkTravel t && t.Traffic.MoverOf(this) is TrafficMover move && move.Path != null)
            {
                if (move.AtNode) return move.Path.Ids[move.Index];
                at = double.IsNaN(leg.PausedAt) ? move.StopsWhen() : double.NaN;
                return move.Path.Ids[move.StopsAt];
            }
            if (pending == null || !(now > leg.StartTime)) return Location;
            NextNode(leg, now, out string node, out at, out _, out _);
            return node ?? Location;
        }

        /// <summary>Where it goes while it is given nothing, once it is free at <paramref name="place"/> (null: it stays there).</summary>
        /// <param name="afterWork">it will have done more work until then, so the parking place it has now is given back</param>
        internal string IdlePlaceFrom(string place, bool afterWork = false)
            => !ParkWhenIdle || Parking == null || Mode != ResourceMode.Spatial || place == null ? null
             : (afterWork ? null : Parking.NodeOf(this)) ?? Parking.Nearest(this, place);

        /// <summary>Free at <paramref name="place"/> since <paramref name="since"/> and given nothing: where a task given at
        /// <paramref name="due"/> would find it, and when it would be there — parked, or at the next node of its drive to its parking.</summary>
        /// <param name="to">where it parks (<see cref="IdlePlaceFrom"/>)</param>
        internal string PlaceIfIdle(string place, string to, double since, double due, out double at)
        {
            at = due;
            if (KeptFor != null) to = null;
            if (to == null || to == place) return place;
            var net = TravelModel as NetworkTravel ?? (TravelModel as TrafficNetworkTravel)?.Network;
            if (net != null)
            {
                foreach (var (node, after) in net.Passes(place, to))
                    if (since + after >= due) { at = since + after; return node; }
                return to;
            }
            double there = since + TravelTime(place, to, false);
            if (double.IsNaN(there) || double.IsInfinity(there)) return place;
            if (there > due) at = there;
            return to;
        }
    }
}
