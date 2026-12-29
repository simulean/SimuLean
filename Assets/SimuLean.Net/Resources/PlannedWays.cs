using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>The ways a team's planner chose for one piece of work: the nodes to its start and, with the load, to its
    /// end (null: the shortest). A way that does not go from where the member is to where the move goes is not taken.</summary>
    public sealed class PlannedWays
    {
        public PlannedWays(IReadOnlyList<string> empty, IReadOnlyList<string> loaded) { Empty = empty; Loaded = loaded; }

        public IReadOnlyList<string> Empty { get; }
        public IReadOnlyList<string> Loaded { get; }

        /// <summary>A move took one of them, or could not and took the shortest way.</summary>
        internal Action<bool> Taken { get; set; }
    }

    public partial class TaskExecutor
    {
        // what its planner chose for the task it was given; each way is for one move
        private PlannedWays ways;
        private bool emptyWayUsed, loadedWayUsed;

        internal void TakeWays(PlannedWays planned)
        {
            ways = planned;
            emptyWayUsed = loadedWayUsed = false;
        }

        /// <summary>From its next node on, its move goes by <paramref name="way"/>, to the same end (see
        /// <c>TrafficControl.TryWay</c>). <paramref name="done"/>: told whether it did.</summary>
        internal void ChangeWay(IReadOnlyList<string> way, Action<bool> done)
        {
            var move = (TravelModel as TrafficNetworkTravel)?.Traffic.MoverOf(this);
            if (move?.Path == null) done(false);
            else move.ChangeWay(way, done);
        }

        // The way chosen for the move this task makes now, or would make next (null: none).
        private IReadOnlyList<string> WayOf(TaskSequence task, bool loaded)
        {
            if (task == ownTask) return ownWork != null && ownWork.Kind == OwnWorkKind.Ahead ? aheadWay : null;
            if (ways == null || task == homeTrip) return null;
            return loaded ? loadedWayUsed ? null : ways.Loaded : emptyWayUsed ? null : ways.Empty;
        }

        // The move from its place to `node` along the way chosen for it (null: none, or it cannot be taken: the shortest).
        private TravelPlan? PlanAlongWay(string node)
        {
            bool loaded = carried.Count > 0;
            var way = WayOf(CurrentTask, loaded);
            if (way == null) return null;
            var plan = (TravelModel as TrafficNetworkTravel)?.PlanAlong(way, Location, node, loaded);
            if (CurrentTask == ownTask) return plan;
            if (loaded) loadedWayUsed = true; else emptyWayUsed = true;
            ways.Taken?.Invoke(plan != null);
            return plan;
        }
    }
}
