using System;
using SimuLean.Resources;

namespace SimuLean
{
    // Tells the team that carries this element's loads away of a load that is not ready to leave yet. Only for a team whose
    // planner looks ahead: for any other nothing is done here.
    public abstract partial class Element
    {
        /// <summary>The team that carries its loads away wants to know of them before they are ready.</summary>
        internal bool AnnouncesOutput => output is ResourceTransportLink link && link.LooksAhead;

        /// <summary><paramref name="item"/>, here or on its way here, is expected to be ready to leave in
        /// <paramref name="readyIn"/> (NaN = not known at that moment; null = it is ready), to be collected at <paramref name="place"/> (null = where
        /// this element's loads are).</summary>
        private void AnnounceOutput(Item item, Func<double> readyIn, Func<bool> isComing = null, string place = null)
        {
            if (output is ResourceTransportLink link && link.LooksAhead) link.Announce(item, readyIn, place, isComing);
        }

        /// <summary>It has started to work on <paramref name="item"/>: told by its expected time, never by the one drawn.</summary>
        private void AnnounceWork(Item item)
        {
            if (!double.IsNaN(ExpectedWorkTime(item))) AnnounceOutput(item, () => ExpectedWorkTime(item), () => WorksOn(item));
        }

        /// <summary>True while <paramref name="item"/> is in work here, also while that work is stopped.</summary>
        internal virtual bool WorksOn(Item item) => !double.IsNaN(KnownStay(item)) || !double.IsNaN(ExpectedWorkTime(item));

        /// <summary><paramref name="carrier"/> brings <paramref name="item"/>, which this element hands on as soon as it is put
        /// down (at <paramref name="place"/>).</summary>
        internal void AnnounceBrought(Item item, TaskExecutor carrier, string place = null)
            => AnnounceOutput(item, () => carrier.ExpectedUnloadIn(item), () => carrier.WillUnload(item), place);

        /// <summary><paramref name="item"/> is ready to leave. If it is not asked for at once, it is because where it goes is
        /// full.</summary>
        internal void AnnounceReady(Item item) => AnnounceOutput(item, null);

        /// <summary><paramref name="carrier"/> sets off with <paramref name="item"/> for this element, which hands on what it is
        /// given: it can leave as soon as it is put down.</summary>
        internal void AnnounceArrival(Item item, TaskExecutor carrier, string place = null)
        {
            if (this is ItemsQueue && AnnouncesOutput) AnnounceBrought(item, carrier, place);
        }
    }
}
