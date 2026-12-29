using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    // The work asked for that has a due time or an opening time and has not ended: what is overdue at the end of a run, and the
    // times that no team could keep.
    public sealed partial class ResourceDispatcher
    {
        /// <summary>One piece of work asked for that has not ended.</summary>
        internal sealed class OpenWork
        {
            public double Due = double.NaN, NotBefore = double.NaN;
            public Item Item;
            public Element From, To;
            /// <summary>It could not be done by its due time; and that time had gone before there was anything to do.</summary>
            public bool Impossible, DueBeforeItWas;
        }

        // by the work itself: the same when it is asked for again (its member taken, its wait given up)
        private readonly Dictionary<object, OpenWork> open = new Dictionary<object, OpenWork>();

        /// <summary>Work whose due time was looked at when it was first asked for, and how much of it could not be done by
        /// then, whatever the team did (without what ended on time after all).</summary>
        internal int DueLookedAt { get; private set; }
        internal int DueImpossible { get; private set; }
        /// <summary>How many of those were due before they were asked for and before their item was made: a time allowed, written as
        /// a time of the run.</summary>
        internal int DueBeforeItWas { get; private set; }
        /// <summary>The first of those that were (<paramref name="dueBeforeItWas"/>), or of the others: when it was asked for, its due
        /// time and the soonest it could end.</summary>
        internal (Item item, Element from, double asked, double due, double soonest) FirstImpossible(bool dueBeforeItWas) => firstImpossible[dueBeforeItWas ? 1 : 0];
        private readonly (Item item, Element from, double asked, double due, double soonest)[] firstImpossible = new (Item, Element, double, double, double)[2];

        internal IEnumerable<OpenWork> Open => open.Values;

        /// <summary>How much of the work asked for is past its due time now and has not ended.</summary>
        internal int Overdue(double now)
        {
            int n = 0;
            foreach (var w in open.Values) if (Lateness.IsLate(now, w.Due)) n++;
            return n;
        }

        /// <summary>A piece of work is asked for (<paramref name="first"/>: its due time is looked at now; not when it is asked for
        /// again, nor before its item is known). Told by who asks for it, not read from the requests: one job may make several (a
        /// team each, a member in place of a lost one).</summary>
        internal void WorkAsked(ResourceRequest r, bool first, Item item = null)
        {
            item ??= r.Item;
            var w = WorkAsked(r.Work, r.DueTime, r.NotBefore, item, r.Requester, r.Destination);
            if (w == null || !first || double.IsNaN(w.Due)) return;
            DueLookedAt++;
            double now = Clock.GetSimulationTime(), soonest = SoonestEnd(r, now);
            if (!Lateness.IsLate(soonest, w.Due)) return;
            // due already when it is asked for: its item may have waited its turn, which is the lateness of who made it wait. It
            // could not be done when not even from the moment the item came into the model
            if (w.Due < now && item != null && !Lateness.IsLate(soonest - (now - item.GetCreationTime()), w.Due)) return;
            w.Impossible = true;
            w.DueBeforeItWas = w.Due < now && !(item != null && w.Due >= item.GetCreationTime());
            if ((w.DueBeforeItWas ? DueBeforeItWas : DueImpossible - DueBeforeItWas) == 0) firstImpossible[w.DueBeforeItWas ? 1 : 0] = (item, r.Requester, now, w.Due, soonest);
            DueImpossible++;
            if (w.DueBeforeItWas) DueBeforeItWas++;
        }

        internal OpenWork WorkAsked(object work, double due, double notBefore, Item item, Element from, Element to)
        {
            if (work == null) return null;
            if (double.IsNaN(due) && double.IsNaN(notBefore)) { WorkGone(work); return null; }
            if (!open.TryGetValue(work, out var w)) open[work] = w = new OpenWork();
            w.Due = due; w.NotBefore = notBefore; w.Item = item; w.From = from; w.To = to;
            return w;
        }

        /// <summary>The work is not wanted any more.</summary>
        internal void WorkGone(object work) { if (open.Count > 0) open.Remove(work); }

        private void WorkClosed(object work, double due)
        {
            if (open.Count == 0 || !open.TryGetValue(work, out var w)) return;
            open.Remove(work);
            if (!w.Impossible || Lateness.IsLate(Clock.GetSimulationTime(), due)) return;
            DueImpossible--;   // its times were random
            if (w.DueBeforeItWas) DueBeforeItWas--;
        }

        private void ForgetOpenWork()
        {
            open.Clear();
            DueLookedAt = DueImpossible = DueBeforeItWas = 0;
        }

        // The soonest the work can end, by expected times: with a member free at its place already, the fastest of them. What is
        // not known counts nothing: these times are only looked at, maybe before the labels they read are there.
        private double SoonestEnd(ResourceRequest r, double now)
        {
            double Known(double t) => t > 0 && !double.IsInfinity(t) ? t : 0;
            if (r.Estimate == null) return now;
            double? Look(Func<double?> time)
            {
                bool given = true;
                double v = Clock.Context.Look(() => { var t = time(); given = t.HasValue; return t ?? 0; });
                return given ? v : (double?)null;
            }
            if (r.TaskType != TaskType.Transport) return now + Known(Look(() => r.Estimate.Work) ?? 0);
            double? load = Look(() => r.Estimate.Load), travel = Look(() => r.Estimate.Travel), unload = Look(() => r.Estimate.Unload);
            string to = travel == null ? r.Estimate.EndPlace : null;
            double soonest = double.PositiveInfinity;
            foreach (var m in members)
            {
                double at = now + Known(load ?? m.LoadTime) + Known(travel ?? m.TravelTime(r.Location, to, true));
                if (r.NotBefore > at) at = r.NotBefore;
                soonest = Math.Min(soonest, at + Known(unload ?? m.UnloadTime));
                if (!Lateness.IsLate(soonest, r.DueTime)) break;
            }
            return members.Count > 0 ? soonest : now;
        }
    }
}
