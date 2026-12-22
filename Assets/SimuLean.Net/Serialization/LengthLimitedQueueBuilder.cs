using System;
using System.Collections.Generic;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Headless build of a <see cref="LengthLimitedQueue"/> from its typed settings (<see cref="LengthLimitedQueueSettings"/>);
    /// the <c>LengthLimitedQueueHandler</c> delegates here, so the exact build path is tested without Unity.
    /// </summary>
    public static class LengthLimitedQueueBuilder
    {
        /// <summary>Builds the element (input/output strategies included) from <paramref name="config"/>.</summary>
        public static LengthLimitedQueue Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<LengthLimitedQueueSettings>();
            var lanes = LaneLengths(config.Name, s);
            var queue = new LengthLimitedQueue(config.Name, clock, lanes.ToArray(),
                                               ElementBuildHelpers.BuildInputStrategy(config), vElement)
            {
                Gap                       = s.Gap,
                DefaultItemLength         = s.DefaultItemLength,
                LengthLabel               = s.LengthLabel ?? "",
                AcceptOversizeOnEmptyLane = s.AcceptOversizeOnEmptyLane,
                Speed                     = s.Speed,
                MoveUpAtSpeed             = s.MoveUpAtSpeed,
                AdmitWhileLeaving         = s.AdmitWhileLeaving,
                SlotLane                  = s.SlotLane,
                SlotAccess                = s.SlotAccess,
                SlotNodes                 = s.SlotNodes != null && s.SlotNodes.Count > 0 ? s.SlotNodes.ToArray() : null,
            };
            if (s.SlotLane && s.Speed > 0)
                throw new FormatException($"'{config.Name}': a slot lane has no conveying speed (items stay where set); set speed 0 or turn slotLane off.");
            if (queue.Slotted && queue.SlotNodes != null && queue.SlotNodes.Count != queue.TotalSlotCount)
                throw new FormatException($"'{config.Name}': {queue.SlotNodes.Count} slot nodes for {queue.TotalSlotCount} slots " +
                                          "(one per slot, lane by lane, head first; the slots are the default item length + the gap apart).");
            if (double.IsNaN(s.EntryPitch) || double.IsInfinity(s.EntryPitch))
                throw new FormatException($"'{config.Name}': the carrier pitch at the entry must be a finite length (0 = no carriers).");
            if (double.IsNaN(s.EntryPhase) || double.IsInfinity(s.EntryPhase))
                throw new FormatException($"'{config.Name}': the carriers' phase at the entry must be a finite time.");
            if (s.EntryPitch > 0)
            {
                if (!(s.Speed > 0)) throw new FormatException($"'{config.Name}': a carrier pitch at the entry ({s.EntryPitch}) needs a conveying speed above 0.");
                queue.EntryPitch = s.EntryPitch;
                queue.EntryPhase = s.EntryPhase;
            }
            else if (s.EntryPitch < 0) throw new FormatException($"'{config.Name}': the carrier pitch at the entry must be ≥ 0.");
            queue.MaxItems = s.MaxItems > 0 ? s.MaxItems : int.MaxValue;
            foreach (var sensor in s.Sensors ?? new List<LaneSensorSettings>())
            {
                if (sensor == null) continue;
                try { queue.AddSensor(sensor.Name, sensor.Distance, sensor.Lane, sensor.JamTime); }
                catch (ArgumentException e) { throw new FormatException(e.Message); }
            }
            ElementBuildHelpers.ApplyOutputStrategy(queue, config);
            return queue;
        }

        /// <summary>The lane lengths (absent / empty = one lane of 10). A length that is not a positive number fails, naming
        /// it.</summary>
        public static List<double> LaneLengths(string owner, LengthLimitedQueueSettings s)
        {
            var result = new List<double>();
            foreach (double v in s.LaneLengths ?? new double[0])
            {
                if (!(v > 0)) throw new FormatException($"'{owner}': lane length '{v}' is not a positive number.");
                result.Add(v);
            }
            if (result.Count == 0) result.Add(10.0);
            return result;
        }
    }
}
