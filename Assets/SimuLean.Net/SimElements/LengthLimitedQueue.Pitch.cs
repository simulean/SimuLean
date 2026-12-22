using System;

namespace SimuLean
{
    /// <summary>
    /// Entry by pitch: a conveying lane whose items ride carriers (the trays of a sorter, the carriers of a chain conveyor,
    /// the hooks of an overhead line) passing its entry at a fixed <see cref="EntryPitch"/>. An item enters only at the
    /// moment a carrier is at the entry and no item took that carrier, so items on the lane stay whole carriers apart
    /// and a lane fed with carrier-aligned items hands them on still aligned.
    /// </summary>
    public partial class LengthLimitedQueue
    {
        private double entryPitch, entryPhase;
        // per lane, the number of the last carrier an item took (long.MinValue: none yet)
        private long[] lastCarrier;
        private EventHandle carrierWake;
        private double carrierWakeAt = double.NaN;

        /// <summary>The distance between two carriers (length units; 0 = no carriers, the default: an item enters when the
        /// entry is clear). Needs a <see cref="Speed"/>: carriers pass the entry every <c>EntryPitch ÷ Speed</c>, the first
        /// one at <see cref="EntryPhase"/>. An item takes a carrier only as it passes, one item per carrier; between two
        /// carriers the item waits upstream and is offered again when the next carrier comes. The item's length and
        /// <see cref="Gap"/> do not space the items (the carriers do): a lane holds as many items as carriers on it,
        /// ⌈length ÷ pitch⌉.</summary>
        public double EntryPitch
        {
            get => entryPitch;
            set => entryPitch = value >= 0 && !double.IsInfinity(value) ? value : throw new ArgumentOutOfRangeException(nameof(EntryPitch), "The entry pitch must be ≥ 0 (0 = no carriers).");
        }

        /// <summary>A time when a carrier is at the entry (time units; default 0): carriers pass at
        /// <c>EntryPhase + k × EntryPitch ÷ Speed</c> for every whole k. A lane downstream of another one of the same carrier
        /// chain has the phase of the first plus the travel between their entries.</summary>
        public double EntryPhase
        {
            get => entryPhase;
            set => entryPhase = !double.IsNaN(value) && !double.IsInfinity(value) ? value : throw new ArgumentOutOfRangeException(nameof(EntryPhase), "The entry phase must be a finite time.");
        }

        /// <summary>The time between two carriers at the entry (<see cref="EntryPitch"/> ÷ <see cref="Speed"/>; 0 without
        /// carriers).</summary>
        public double CarrierInterval => entryPitch > 0 && Speed > 0 ? entryPitch / Speed : 0;

        /// <summary>The carriers on a lane at once: ⌈lane length ÷ pitch⌉ (the most items it holds with carriers).</summary>
        public int CarriersOn(int lane)
        {
            if (!(entryPitch > 0)) return 0;
            return Math.Max(1, (int)Math.Ceiling(laneLength[lane] / entryPitch - 1e-9));
        }

        /// <summary>The number of the carrier at the entry now (k of <c>EntryPhase + k × interval</c>), or null when no
        /// carrier is at the entry (between two of them; within the clock's time tolerance).</summary>
        public long? CarrierAtEntry()
        {
            double interval = CarrierInterval;
            if (!(interval > 0)) return null;
            double now = simClock.GetSimulationTime();
            double k = Math.Round((now - entryPhase) / interval);
            return Math.Abs(now - (entryPhase + k * interval)) <= SimTime.ToleranceAt(now) ? (long)k : (long?)null;
        }

        /// <summary>When the next carrier reaches the entry after now (a carrier at the entry now is not counted).</summary>
        public double NextCarrierTime()
        {
            double interval = CarrierInterval;
            if (!(interval > 0)) return double.NaN;
            double now = simClock.GetSimulationTime();
            double k = Math.Floor((now - entryPhase) / interval) + 1;
            double t = entryPhase + k * interval;
            if (t - now <= SimTime.ToleranceAt(now)) t += interval;   // the one at the entry now
            return t;
        }

        // a carrier is at the entry, no item of this lane took it and the lane has a carrier free
        private bool CarrierFreeAtEntry(int lane)
        {
            if (!(Speed > 0)) return false;
            long? k = CarrierAtEntry();
            if (k == null) return false;
            if (lastCarrier != null && lastCarrier[lane] >= k.Value) return false;
            return count[lane] < CarriersOn(lane);
        }

        // How long after its carrier passed the entry an item entered (an item woken just after the carrier): its arrival
        // is the carrier's, so it reaches the next lane of the chain exactly as its carrier does, before that lane's own
        // wake. 0 without carriers.
        private double CarrierLag()
        {
            if (!(entryPitch > 0)) return 0;
            long? k = CarrierAtEntry();
            if (k == null) return 0;
            double lag = simClock.GetSimulationTime() - (entryPhase + k.Value * CarrierInterval);
            return lag > 0 ? lag : 0;
        }

        private void TakeCarrier(int lane)
        {
            long? k = CarrierAtEntry();
            if (k == null) return;
            if (lastCarrier == null) { lastCarrier = new long[laneLength.Length]; ResetCarriers(); }
            lastCarrier[lane] = k.Value;
        }

        // An item was refused for want of a carrier: the input is offered again when the next one passes. Just after it (by
        // half the time tolerance), so an item that reaches the entry at that very moment from upstream takes it first,
        // whatever the order of the two events; one wake pending at a time, none while nothing waits.
        private void WakeAtNextCarrier()
        {
            if (!(CarrierInterval > 0) || !AnyCarrierLeft()) return;   // every lane full: an exit offers the place (NotifyFreedPlace)
            double t = NextCarrierTime();
            if (double.IsNaN(t)) return;
            double now = simClock.GetSimulationTime();
            if (carrierWake != null && !double.IsNaN(carrierWakeAt) && carrierWakeAt > now && carrierWakeAt <= t + SimTime.ToleranceAt(t)) return;
            carrierWake?.Cancel();
            carrierWakeAt = t + SimTime.ToleranceAt(t) / 2;
            carrierWake = simClock.ScheduleEvent(new ActionEvent(CarrierPassed), carrierWakeAt - now);
        }

        // A place freed: the input is offered it now, or, with a carrier at the entry, just after it (as for a wake at the
        // next carrier), so the item reaching the entry at that moment from upstream keeps its carrier whichever of the two
        // events comes first.
        private void NotifyFreedPlace()
        {
            long? k = CarrierAtEntry();
            if (k == null) { NotifyInput(); return; }
            double now = simClock.GetSimulationTime();
            double t = entryPhase + k.Value * CarrierInterval;
            double at = t + SimTime.ToleranceAt(t) / 2;
            if (at <= now) { NotifyInput(); return; }   // past that moment already
            if (carrierWake != null && !double.IsNaN(carrierWakeAt) && carrierWakeAt >= now && carrierWakeAt <= at) return;
            carrierWake?.Cancel();   // a wake at the next carrier: this one comes first and offers the place again
            carrierWakeAt = at;
            carrierWake = simClock.ScheduleEvent(new ActionEvent(CarrierPassed), at - now);
        }

        private void CarrierPassed()
        {
            carrierWake = null;
            carrierWakeAt = double.NaN;
            if (!IsInputBlocked) NotifyInput();
        }

        // a lane holds fewer items than it has carriers: a passing carrier may take the waiting item
        private bool AnyCarrierLeft()
        {
            for (int i = 0; i < laneLength.Length; i++) if (count[i] < CarriersOn(i)) return true;
            return false;
        }

        private void ResetCarriers()
        {
            if (lastCarrier != null) for (int i = 0; i < lastCarrier.Length; i++) lastCarrier[i] = long.MinValue;
        }

        private void ResetPitch()
        {
            if (entryPitch > 0 && !(Speed > 0))
                throw new InvalidOperationException($"'{Name}': an entry pitch needs a speed (the carriers pass the entry at the lane's speed).");
            ResetCarriers();
            carrierWake?.Cancel();
            carrierWake = null;
            carrierWakeAt = double.NaN;
        }
    }
}
