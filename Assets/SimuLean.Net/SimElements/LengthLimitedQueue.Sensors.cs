using System;
using System.Collections.Generic;
using SimuLean.Signals;

namespace SimuLean
{
    /// <summary>A photo-eye on a lane (<see cref="LengthLimitedQueue.AddSensor"/>): a point at <see cref="Distance"/> from the
    /// entry of one of its lanes, <b>blocked</b> while an item's body covers it, clear otherwise. Read only for the model: no
    /// capacity, no item movement, no statistic of its own.</summary>
    public sealed class LaneSensor
    {
        /// <summary>Its name (unique on the lane).</summary>
        public string Name { get; }
        /// <summary>Distance from the lane's entry (length units).</summary>
        public double Distance { get; }
        /// <summary>The parallel lane it watches (0 = the first).</summary>
        public int Lane { get; }
        /// <summary>Blocked this long without a break = jammed (time units; 0 = no jam signal).</summary>
        public double JamTime { get; }

        /// <summary>True while an item covers the point.</summary>
        public bool Blocked { get; internal set; }
        /// <summary>True once it has been blocked for <see cref="JamTime"/> without a break, until it clears.</summary>
        public bool Jammed { get; internal set; }
        /// <summary>The item covering it (null when clear).</summary>
        public Item Blocker { get; internal set; }
        /// <summary>When it was last blocked (NaN: not since the run started).</summary>
        public double BlockedSince { get; internal set; } = double.NaN;

        internal WorkHandle Pending;   // the next crossing (element work: a stop pauses it, as the items' travel)
        internal long Period;          // one per blocked period: a jam check of an earlier one does nothing
        internal EventHandle Jam;      // the jam check: it goes with the blocked period (a run that ends when nothing is left does not wait for it)

        internal LaneSensor(string name, double distance, int lane, double jamTime)
        {
            Name = name; Distance = distance; Lane = lane; JamTime = jamTime;
        }

        internal void Reset()
        {
            Blocked = false; Jammed = false; Blocker = null; BlockedSince = double.NaN;
            Pending?.Cancel(); Pending = null; Period++;
            Jam?.Cancel(); Jam = null;
        }
    }

    /// <summary>
    /// Photo-eye sensors on a lane: points that raise <see cref="SignalKind.EyeBlocked"/> when an item's front reaches them,
    /// <see cref="SignalKind.EyeCleared"/> when its back has passed and <see cref="SignalKind.EyeJammed"/> when one stays
    /// blocked for its jam time; <c>eye('Lane', 'PE1')</c> reads one (1 blocked, 0 clear).
    /// <para><b>Positions are the lane's own</b>, never a view's: an item's front travels from the entry at the speed (its
    /// arrival work's remaining time, so a stop shifts the crossings as it shifts the arrivals) until it reaches its place in
    /// the accumulation (the exit for the head, else the item ahead's back + the gap); without a speed — and on a slot lane —
    /// items stand at their place at once. The place changes only at the lane's events (an entry, an exit, a move-up, an
    /// arrival), so at each one the lane recomputes the states and keeps one pending event per sensor, at its next crossing
    /// (element work, paused by a stop). A lane with no sensors computes and schedules nothing: every other model's events and
    /// draws are unchanged.</para>
    /// </summary>
    public partial class LengthLimitedQueue
    {
        private List<LaneSensor> sensors;
        private Dictionary<Item, WorkHandle> arrivalWork;   // only with sensors: the travel read for the crossings

        /// <summary>A sensor changed (index, the item, the kind: <see cref="SignalKind.EyeBlocked"/>,
        /// <see cref="SignalKind.EyeCleared"/> or <see cref="SignalKind.EyeJammed"/>). The signal table hooks it.</summary>
        public event Action<LengthLimitedQueue, int, Item, SignalKind> SensorChanged;

        /// <summary>The lane's photo-eyes, in the order added.</summary>
        public IReadOnlyList<LaneSensor> Sensors => (IReadOnlyList<LaneSensor>)sensors ?? Array.Empty<LaneSensor>();

        /// <summary>Adds a photo-eye <paramref name="name"/> at <paramref name="distance"/> from the entry of lane
        /// <paramref name="lane"/>; blocked for <paramref name="jamTime"/> (&gt; 0) it signals a jam. Before the run starts.</summary>
        public LaneSensor AddSensor(string name, double distance, int lane = 0, double jamTime = 0)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"'{Name}': a sensor needs a name.");
            name = name.Trim();
            if (SensorIndex(name) >= 0) throw new ArgumentException($"'{Name}': two sensors are called '{name}'.");
            if (lane < 0 || lane >= LaneCount) throw new ArgumentOutOfRangeException(nameof(lane), $"'{Name}': sensor '{name}' watches lane {lane}; the lanes are 0 to {LaneCount - 1}.");
            if (!(distance >= 0) || distance > laneLength[lane] + 1e-9)
                throw new ArgumentOutOfRangeException(nameof(distance), $"'{Name}': sensor '{name}' at {distance} is not on lane {lane} (0 to {laneLength[lane]} from the entry).");
            if (!(jamTime >= 0) || double.IsInfinity(jamTime)) throw new ArgumentOutOfRangeException(nameof(jamTime), $"'{Name}': sensor '{name}': the jam time must be ≥ 0 (0 = none).");
            var s = new LaneSensor(name, distance, lane, jamTime);
            (sensors ??= new List<LaneSensor>()).Add(s);
            arrivalWork ??= new Dictionary<Item, WorkHandle>();
            return s;
        }

        /// <summary>The index of the sensor <paramref name="name"/> (−1: none).</summary>
        public int SensorIndex(string name)
        {
            if (sensors == null || name == null) return -1;
            for (int i = 0; i < sensors.Count; i++) if (string.Equals(sensors[i].Name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>The name of sensor <paramref name="index"/> (null: none).</summary>
        public string SensorName(int index) => sensors != null && index >= 0 && index < sensors.Count ? sensors[index].Name : null;

        /// <summary>True while sensor <paramref name="index"/> is blocked.</summary>
        public bool EyeBlocked(int index) => sensors != null && index >= 0 && index < sensors.Count && sensors[index].Blocked;

        private void ResetSensors()
        {
            if (sensors == null) return;
            arrivalWork.Clear();
            foreach (var s in sensors) s.Reset();
        }

        // the travel of an item still on its way, for the crossings (kept only with sensors)
        private void TrackArrival(Item item, WorkHandle work)
        {
            if (arrivalWork != null) arrivalWork[item] = work;
        }

        private void ForgetArrival(Item item) => arrivalWork?.Remove(item);

        // The front of an item (its distance from the entry) now: where its travel has taken it, but never past its place.
        private double FrontOf(Item item, int lane, double placeFront, double now)
        {
            if (!inTransit.Contains(item) || !(speed > 0)) return placeFront;
            double left;
            if (arrivalWork != null && arrivalWork.TryGetValue(item, out var w)) left = w.GetRemaining(now);
            else left = dueAt.TryGetValue(item, out double due) ? Math.Max(0, due - now) : 0;
            return Math.Min(placeFront, laneLength[lane] - speed * left);
        }

        private const double EyeTolerance = 1e-7;

        // The state of a sensor now — blocked and by which item — and how long until it next changes if nothing else
        // happens on the lane (infinity: not before the next lane event).
        private void Observe(LaneSensor s, double now, out Item cover, out double next)
        {
            cover = null; next = double.PositiveInfinity;
            double x = s.Distance, length = laneLength[s.Lane], off = 0;
            // a stopped lane's crossings are computed as if it ran: their work starts paused and the travel read is paused too
            bool moving = speed > 0;
            foreach (var it in laneItems[s.Lane])
            {
                double len = lengthOf[it];
                double place = length - (Slotted ? OffsetFromExit(it) : off);
                double front = FrontOf(it, s.Lane, place, now);
                bool covers = front > x - EyeTolerance && front - len < x - EyeTolerance;
                if (covers && cover == null) cover = it;
                if (moving && inTransit.Contains(it) && front < place - EyeTolerance)
                {
                    // travelling at the speed until it reaches its place
                    if (front <= x - EyeTolerance && place > x - EyeTolerance) next = Math.Min(next, (x - front) / speed);
                    else if (covers && place - len >= x - EyeTolerance) next = Math.Min(next, (x + len - front) / speed);
                }
                off += len + Gap;
            }
        }

        // The lane changed (an entry, an exit, a move-up, an arrival) or a crossing is due: each sensor's state now, its
        // signals, and its next crossing.
        private void UpdateSensors()
        {
            if (sensors == null) return;
            double now = simClock.GetSimulationTime();
            for (int k = 0; k < sensors.Count; k++)
            {
                var s = sensors[k];
                Observe(s, now, out Item cover, out double next);
                if (s.Blocked && cover != s.Blocker)
                {
                    // the item that covered it is gone or another one covers it now (items end to end): it cleared first
                    Item gone = s.Blocker;
                    s.Blocked = false; s.Jammed = false; s.Blocker = null; s.Period++;
                    s.Jam?.Cancel(); s.Jam = null;
                    SensorChanged?.Invoke(this, k, gone, SignalKind.EyeCleared);
                }
                if (!s.Blocked && cover != null)
                {
                    s.Blocked = true; s.Blocker = cover; s.BlockedSince = now; s.Period++;
                    SensorChanged?.Invoke(this, k, cover, SignalKind.EyeBlocked);
                    if (s.JamTime > 0 && s.Blocked && s.Blocker == cover) s.Jam = ScheduleJamCheck(k, s.Period, s.JamTime);
                }
                Reschedule(s, k, now, next);
            }
        }

        // one pending event per sensor, kept when its time has not changed
        private void Reschedule(LaneSensor s, int k, double now, double next)
        {
            if (s.Pending != null)
            {
                if (!double.IsInfinity(next) && Math.Abs(s.Pending.GetRemaining(now) - next) <= SimTime.Epsilon) return;
                s.Pending.Cancel();
                s.Pending = null;
            }
            if (double.IsInfinity(next)) return;
            var crossing = new CrossingEvent(this, s);
            s.Pending = crossing.Handle = ScheduleWork(crossing, Math.Max(0, next));
        }

        private void Crossing(LaneSensor s)
        {
            s.Pending = null;
            UpdateSensors();
        }

        // A jam is a time the beam stays blocked, as a controller's timer counts it — whether the lane runs or is stopped —
        // so it is a clock event, not the lane's work.
        private EventHandle ScheduleJamCheck(int k, long period, double after)
            => simClock.ScheduleEvent(new ActionEvent(() => JamCheck(k, period)), after);

        private void JamCheck(int k, long period)
        {
            if (sensors == null || k >= sensors.Count) return;
            var s = sensors[k];
            if (!s.Blocked || s.Jammed || s.Period != period) return;
            s.Jammed = true;
            SensorChanged?.Invoke(this, k, s.Blocker, SignalKind.EyeJammed);
        }

        private sealed class CrossingEvent : IEvent
        {
            private readonly LengthLimitedQueue owner;
            private readonly LaneSensor sensor;
            public WorkHandle Handle;
            public CrossingEvent(LengthLimitedQueue owner, LaneSensor sensor) { this.owner = owner; this.sensor = sensor; }
            void IEvent.Execute() { if (sensor.Pending == Handle) owner.Crossing(sensor); }
        }
    }
}
