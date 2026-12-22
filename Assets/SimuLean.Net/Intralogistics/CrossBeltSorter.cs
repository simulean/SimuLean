using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Serialization;

namespace SimuLean.Intralogistics
{
    /// <summary>
    /// A cross-belt (or tilt-tray) sorter as a composition of existing elements: a loop of carriers moving at one speed,
    /// cut into conveying lanes (<see cref="LengthLimitedQueue"/> with an entry pitch) between the points where items get
    /// on (the induction, at ring position 0) or off (the outlets: chutes and the reject chute). Every lane of the ring
    /// has the carriers' pitch and the phase of the first plus its travel, so an item rides one carrier all the way
    /// round; the lane that starts at the induction serves the ring first (merge priority), so the induction loads only
    /// the carriers the ring leaves free. At the end of each lane an item goes into the outlet(s) at that point that admit
    /// it and have room (a chute admits the items whose route label names it), else it stays on its carrier into the next
    /// lane — round again when its chute is full. The induction lane counts the rounds on the item (an entry label); the
    /// reject chute takes the items that made <see cref="CrossBeltSorterSpec.MaxRounds"/> rounds or have no destination.
    /// It adds elements and connections to a model config (one build path): connect the induction to
    /// <see cref="CrossBeltSorterLayout.Induction"/> and the chutes on to what they feed.
    /// </summary>
    public static class CrossBeltSorter
    {
        /// <summary>Adds the sorter of <paramref name="spec"/> to <paramref name="config"/>: the ring's lanes, the chutes and the
        /// reject chute, connected. Throws <see cref="FormatException"/> naming the sorter for a spec that cannot be built.</summary>
        public static CrossBeltSorterLayout AddTo(SimulationConfig config, CrossBeltSorterSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            Validate(spec);
            string n = spec.Name;

            // the points where items leave the ring, by position (several outlets may share one: both sides of the ring)
            var points = new SortedDictionary<double, List<(string name, string condition)>>();
            void AddOutlet(double at, string name, string condition)
            {
                double key = at;
                foreach (double p in points.Keys) if (Math.Abs(p - at) <= 1e-9) { key = p; break; }
                if (!points.TryGetValue(key, out var list)) points[key] = list = new List<(string, string)>();
                list.Add((name, condition));
            }
            var layout = new CrossBeltSorterLayout();
            for (int k = 0; k < spec.Chutes.Count; k++)
            {
                var c = spec.Chutes[k];
                string name = string.IsNullOrWhiteSpace(c.Name) ? $"{n}_Chute{k + 1:00}" : c.Name.Trim();
                string route = string.IsNullOrWhiteSpace(c.Route) ? (k + 1).ToString(CultureInfo.InvariantCulture) : c.Route.Trim();
                AddOutlet(c.Position, name, $"item.{spec.RouteLabel} == {Literal(route)}");
                layout.Chutes.Add(name);
            }
            layout.RejectChute = string.IsNullOrWhiteSpace(spec.RejectName) ? $"{n}_Reject" : spec.RejectName.Trim();
            AddOutlet(spec.RejectPosition, layout.RejectChute,
                      $"(item.{spec.RoundsLabel} ?? 0) >= {spec.MaxRounds} || item.{spec.NoDestinationLabel} == 1");

            // the ring's lanes: from the induction (0) to the first point, point to point, the last one back to 0
            var starts = new List<double> { 0 };
            starts.AddRange(points.Keys);
            for (int i = 0; i < starts.Count; i++) layout.Ring.Add($"{n}_Ring{i:00}");
            layout.Induction = layout.Ring[0];
            for (int i = 0; i < starts.Count; i++)
            {
                double from = starts[i], to = i + 1 < starts.Count ? starts[i + 1] : spec.RingLength;
                var lane = new ElementConfig(layout.Ring[i], "LengthLimitedQueue", layout.Ring[i]);
                lane.Set("laneLengths", new[] { to - from });
                lane.Set("speed", spec.Speed);
                lane.Set("entryPitch", spec.CarrierPitch);
                lane.Set("entryPhase", spec.Phase + from / spec.Speed);
                lane.Set("gap", 0.0);
                if (i == 0)
                {
                    // the ring first: the induction loads only the carriers the ring leaves free; each pass is a round
                    lane.Set("inputStrategy.priority", new List<string> { layout.Ring[starts.Count - 1] });
                    lane.Set("entryLabels", new List<string> { $"{spec.RoundsLabel} = (item.{spec.RoundsLabel} ?? 0) + 1" });
                }
                config.Elements.Add(lane);
            }

            foreach (var kv in points)
                foreach (var (name, condition) in kv.Value)
                {
                    var chute = new ElementConfig(name, "Delay", name);
                    chute.Set("delayStrategy.strategyType", "Constant");
                    chute.Set("delayStrategy.constantValue", name == layout.RejectChute ? spec.RejectTime : spec.ChuteTime);
                    chute.Set("capacity", name == layout.RejectChute ? spec.RejectCapacity : spec.ChuteCapacity);
                    chute.Set("inputStrategy.strategyType", "Condition");
                    chute.Set("inputStrategy.condition", condition);
                    config.Elements.Add(chute);
                }

            // the lane ending at a point offers its item to the outlets there first (connection order), then to the next lane
            for (int i = 0; i < starts.Count; i++)
            {
                string lane = layout.Ring[i], next = layout.Ring[(i + 1) % starts.Count];
                if (i + 1 < starts.Count)
                    foreach (var (name, _) in points[starts[i + 1]])
                        config.Connections.Add(new ConnectionConfig(lane, name));
                config.Connections.Add(new ConnectionConfig(lane, next));
            }
            return layout;
        }

        private static void Validate(CrossBeltSorterSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            string who = string.IsNullOrWhiteSpace(spec.Name) ? "(a cross-belt sorter)" : $"'{spec.Name}'";
            void Fail(string why) => throw new FormatException($"Cross-belt sorter {who}: {why}");
            if (string.IsNullOrWhiteSpace(spec.Name)) Fail("it needs a name (its elements are named after it).");
            if (!(spec.CarrierPitch > 0)) Fail($"the carrier pitch {spec.CarrierPitch} must be > 0.");
            if (!(spec.Speed > 0)) Fail($"the speed {spec.Speed} must be > 0.");
            if (!(spec.RingLength > spec.CarrierPitch)) Fail($"the ring length {spec.RingLength} must be longer than a carrier pitch.");
            if (double.IsNaN(spec.Phase) || double.IsInfinity(spec.Phase)) Fail("the phase must be a finite time.");
            if (spec.MaxRounds < 1) Fail($"the rounds before the reject chute ({spec.MaxRounds}) must be ≥ 1.");
            if (spec.ChuteCapacity < 0 || spec.RejectCapacity < 0) Fail("a chute's capacity must be ≥ 0 (0 = no limit).");
            if (spec.ChuteTime < 0 || spec.RejectTime < 0) Fail("a chute's time must be ≥ 0.");
            foreach (string label in new[] { spec.RouteLabel, spec.RoundsLabel, spec.NoDestinationLabel })
                if (!IsIdentifier(label)) Fail($"the label name '{label}' must be a word of letters, digits and _.");
            if (spec.Chutes == null || spec.Chutes.Count == 0) Fail("it needs at least one chute.");
            void InRing(double at, string what)
            {
                if (!(at > 0 && at < spec.RingLength))
                    Fail($"{what} at {at} must lie on the ring, after the induction (0) and before its length {spec.RingLength}.");
            }
            for (int k = 0; k < spec.Chutes.Count; k++) InRing(spec.Chutes[k].Position, $"chute {k + 1}");
            InRing(spec.RejectPosition, "the reject chute");
            // every element's name once: the chutes', the reject chute's and the ring lanes' (generated)
            var names = new HashSet<string>();
            for (int k = 0; k < spec.Chutes.Count; k++)
            {
                var c = spec.Chutes[k];
                string name = string.IsNullOrWhiteSpace(c.Name) ? $"{spec.Name}_Chute{k + 1:00}" : c.Name.Trim();
                if (!names.Add(name)) Fail($"two chutes are named '{name}'.");
                if (c.Route != null && c.Route.IndexOf('\'') >= 0) Fail($"the route value {c.Route} may not hold a quote.");
            }
            string reject = string.IsNullOrWhiteSpace(spec.RejectName) ? $"{spec.Name}_Reject" : spec.RejectName.Trim();
            if (!names.Add(reject)) Fail($"the reject chute and a chute are both named '{reject}'.");
            foreach (string name in names)
                if (name.StartsWith(spec.Name + "_Ring", StringComparison.Ordinal))
                    Fail($"'{name}' is a name of the ring's lanes ({spec.Name}_RingNN): name the chute otherwise.");
        }

        private static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s) || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
            foreach (char ch in s) if (!(char.IsLetterOrDigit(ch) || ch == '_')) return false;
            return true;
        }

        // a route value in an expression: a number as it is, a text quoted
        private static string Literal(string value)
            => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && !double.IsNaN(x) && !double.IsInfinity(x)
                ? x.ToString("R", CultureInfo.InvariantCulture) : "'" + value + "'";
    }

    /// <summary>What <see cref="CrossBeltSorter.AddTo"/> builds. Lengths in metres, times in the model's time unit.</summary>
    public sealed class CrossBeltSorterSpec
    {
        /// <summary>The sorter's name: its elements are <c>Name_RingNN</c>, <c>Name_ChuteNN</c>, <c>Name_Reject</c>.</summary>
        public string Name = "Sorter";
        /// <summary>The carriers' loop, measured along the carriers' centres from the induction point.</summary>
        public double RingLength;
        /// <summary>The distance between two carriers' centres.</summary>
        public double CarrierPitch = 0.7;
        /// <summary>The carriers' speed (m per time unit).</summary>
        public double Speed = 1.5;
        /// <summary>A time when a carrier's centre is at the induction point (the ring's phase; a carrier view draws the
        /// carriers from it).</summary>
        public double Phase;
        /// <summary>The chutes, by their position on the ring (from the induction point, in the direction of travel).</summary>
        public List<SorterOutlet> Chutes = new List<SorterOutlet>();
        /// <summary>The reject chute's position on the ring (usually the last point before the induction).</summary>
        public double RejectPosition;
        /// <summary>The reject chute's name (empty = <c>Name_Reject</c>).</summary>
        public string RejectName;
        /// <summary>The rounds an item makes before the reject chute takes it (its chute full every time it passed).</summary>
        public int MaxRounds = 3;
        /// <summary>The item labels read: the chute it goes to, the rounds made (written at the induction), no destination (1).</summary>
        public string RouteLabel = "route", RoundsLabel = "rounds", NoDestinationLabel = "nodest";
        /// <summary>A chute's items at once (0 = no limit) and the time an item takes down it.</summary>
        public int ChuteCapacity = 3;
        public double ChuteTime = 2.5;
        /// <summary>The reject chute's items at once (0 = no limit) and its time.</summary>
        public int RejectCapacity = 3;
        public double RejectTime = 2.5;
    }

    /// <summary>A chute of a <see cref="CrossBeltSorterSpec"/>.</summary>
    public sealed class SorterOutlet
    {
        /// <summary>Its name (empty = <c>Name_ChuteNN</c>, NN its number in the list).</summary>
        public string Name;
        /// <summary>Where its carriers discharge, along the ring from the induction point.</summary>
        public double Position;
        /// <summary>The route label value of its items (a number or a text; empty = its number in the list, from 1).</summary>
        public string Route;

        public SorterOutlet() { }
        public SorterOutlet(double position, string name = null, string route = null) { Position = position; Name = name; Route = route; }
    }

    /// <summary>The element names of a sorter built by <see cref="CrossBeltSorter.AddTo"/>.</summary>
    public sealed class CrossBeltSorterLayout
    {
        /// <summary>The ring's lanes in the direction of travel, the first one starting at the induction.</summary>
        public readonly List<string> Ring = new List<string>();
        /// <summary>The lane to connect the induction to (the first of <see cref="Ring"/>).</summary>
        public string Induction;
        /// <summary>The chutes, in the order of the spec.</summary>
        public readonly List<string> Chutes = new List<string>();
        public string RejectChute;
    }
}
