using System;

namespace SimuLean.Resources
{
    // When a busy member is expected to be free, and where: read by its team's planner. It walks the rest of the member's
    // task with expected times only, never with a time already drawn (what is left of a random time under way counts from
    // when it started), and changes nothing.
    public partial class TaskExecutor
    {
        /// <summary>When (absolute time) and where its present work is expected to leave it free. False when it is not known:
        /// some step's time has no expected value, it is stopped, or it goes on to work of its own (a charge, a turnaround, a
        /// shared parking place).</summary>
        internal bool ExpectFree(out double at, out string place)
        {
            double now = simClock.GetSimulationTime();
            at = now;
            place = Location;
            if (IsDown || IsInputBlocked || Frozen || draining) return false;
            var task = CurrentTask;
            if (task != null)
            {
                if (task.CurrentStep < 0) return false;
                int on = carried.Count;
                for (int i = task.CurrentStep; i < task.Steps.Count; i++)
                {
                    var step = task.Steps[i];
                    double t = i == task.CurrentStep ? LeftOf(task, step, now, on > 0, ref place) : TimeOf(task, step, at, on > 0, ref place);
                    if (double.IsNaN(t) || double.IsInfinity(t)) return false;
                    at += t;
                    if (step.Kind == StepKind.Load) on++;
                    else if (step.Kind == StepKind.Unload) on--;
                }
                if (task == ownTask || task == homeTrip) return true;
            }
            // what it does before it is free again
            if (Turnaround != null || NeedsCharge()) return false;
            if (ReturnHome && Mode == ResourceMode.Spatial && !ParkWhenIdle)
            {
                if (Parking != null) return false;
                double back = HomeNode == null ? 0 : TravelTime(place, HomeNode, false);
                if (double.IsNaN(back) || double.IsInfinity(back)) return false;
                at += back;
                place = HomeNode ?? place;
            }
            return true;
        }

        /// <summary>The time until the task under way puts <paramref name="item"/> down (NaN = not known, or it carries it no
        /// more).</summary>
        internal double ExpectedUnloadIn(Item item)
        {
            var task = CurrentTask;
            if (task == null || task.CurrentStep < 0 || IsDown || Frozen || draining) return double.NaN;
            string place = Location;
            int on = carried.Count;
            double left = 0, now = simClock.GetSimulationTime();
            for (int i = task.CurrentStep; i < task.Steps.Count; i++)
            {
                var step = task.Steps[i];
                double t = i == task.CurrentStep ? LeftOf(task, step, now, on > 0, ref place) : TimeOf(task, step, now + left, on > 0, ref place);
                if (double.IsNaN(t) || double.IsInfinity(t)) return double.NaN;
                left += t;
                if (step.Kind == StepKind.Load) on++;
                if (step.Kind != StepKind.Unload) continue;
                on--;
                if (step.Item == item) return left;
            }
            return double.NaN;
        }

        /// <summary>The task it is on still has to put <paramref name="item"/> down.</summary>
        internal bool WillUnload(Item item)
        {
            var task = CurrentTask;
            if (task == null) return false;
            for (int i = Math.Max(0, task.CurrentStep); i < task.Steps.Count; i++)
                if (task.Steps[i].Kind == StepKind.Unload && task.Steps[i].Item == item) return true;
            return false;
        }

        // The time a step still to come, begun at `at`, is expected to take; a travel moves the place.
        private double TimeOf(TaskSequence task, TaskStep step, double at, bool loaded, ref string place)
        {
            if (step.PassesAtOnce) return 0;
            switch (step.Kind)
            {
                case StepKind.Callback:
                    return step.Expansion == null ? 0 : Told(task, step);
                case StepKind.Travel:
                {
                    string to = Mode != ResourceMode.Spatial ? null : step.Target != null ? step.Target() ?? step.Node : step.Node;
                    double t = step.Duration != null ? Told(task, step) : MoveTime(task, place, to, loaded);
                    if (to != null) place = to;
                    return t;
                }
                case StepKind.Load: return step.Duration != null ? Told(task, step) : Math.Max(0, LoadTime);
                case StepKind.Unload: return step.Duration != null ? Told(task, step) : Math.Max(0, UnloadTime);
                case StepKind.Hold: return double.IsNaN(step.Until) ? Told(task, step) : Math.Max(0, step.Until - at);
                default: return step.Duration == null ? 0 : Told(task, step);
            }
        }

        // What is left of the step under way; a move under way ends at its own destination.
        private double LeftOf(TaskSequence task, TaskStep step, double now, bool loaded, ref string place)
        {
            switch (step.Kind)
            {
                case StepKind.Callback: return double.NaN;   // in the middle of its own hand-over: not known from here
                case StepKind.Hold: return step.PassesAtOnce ? double.NaN : TimeOf(task, step, now, loaded, ref place);
                case StepKind.Travel when CurrentLeg != null && step.Duration == null:
                {
                    var leg = CurrentLeg;
                    double end = !leg.IsOpenEnded ? leg.EndTime
                               : leg.StartTime + (TravelModel is TrafficNetworkTravel t && leg.Route != null ? t.Network.TimeAlong(leg.Route, leg.Distance, loaded) : TravelTime(leg.From, leg.To, loaded));
                    place = leg.To ?? place;
                    string to = step.Node;   // (sent aside on its rail first: from there on to where it goes)
                    double on = to == null || to == place ? 0 : TravelTime(place, to, loaded);
                    if (to != null) place = to;
                    return Math.Max(0, end - now) + on;
                }
                case StepKind.Travel when CurrentLeg == null: return TimeOf(task, step, now, loaded, ref place);   // waits for its rail
                default:
                {
                    double whole = TimeOf(task, step, now, loaded, ref place);
                    return double.IsNaN(StepStartTime) ? whole : Math.Max(0, StepStartTime + whole - now);
                }
            }
        }

        private static double Told(TaskSequence task, TaskStep step)
        {
            double t = step.IsTold ? step.Expected?.Invoke() ?? step.ExpectedTime
                     : (task.Interruption as IStepEstimate)?.ExpectedOf(step) ?? double.NaN;
            return t < 0 ? 0 : t;
        }

        // a move still to come: along the way chosen for it when it fits, else the shortest
        private double MoveTime(TaskSequence task, string from, string to, bool loaded)
        {
            var way = WayOf(task, loaded);
            var along = way != null && from != to ? (TravelModel as TrafficNetworkTravel)?.PlanAlong(way, from, to, loaded) : null;
            return along != null ? ((TrafficNetworkTravel)TravelModel).Network.TimeAlong(along.Value.Route, along.Value.Distance, loaded) : TravelTime(from, to, loaded);
        }

        /// <summary>The expected time of a move of this member between two locations, without other traffic (NaN = unknown).</summary>
        internal double TravelTime(string from, string to, bool loaded)
            => Mode != ResourceMode.Spatial || to == null || from == to ? 0
             : from == null ? double.NaN
             : TravelModel is ITravelTimes known ? known.TimeOf(from, to, loaded) : double.NaN;
    }
}
