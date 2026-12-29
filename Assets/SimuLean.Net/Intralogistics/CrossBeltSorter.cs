using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Serialization;

namespace SimuLean.Intralogistics
{
    /// <summary>
    /// A cross-belt (or tilt-tray) sorter as a composition of existing elements: a loop of carriers moving at one speed,
    /// cut into conveying lanes (<see cref="LengthLimitedQueue"/> with an entry pitch) between the points where items get
    /// on (the induction, at ring position 0) or off (the outlets, each with a chute or straight into the next element). Every lane of the ring
    /// has the carriers' pitch and the phase of the first plus its travel, so an item rides one carrier all the way
    /// round; the lane that starts at the induction serves the ring first (merge priority), so the induction loads only
    /// the carriers the ring leaves free. At the end of each lane an item goes into the outlet(s) at that point that admit
    /// it and have room (a chute admits the items whose route label names it), else it stays on its carrier into the next
    /// lane — round again when its chute is full. The induction lane counts the rounds on the item (an entry label); the
    /// reject chute takes the items that made <see cref="CrossBeltSorterSpec.MaxRounds"/> rounds or have no destination.
    /// It adds elements and connections to a model config (one build path): connect the induction to
    /// <see cref="CrossBeltSorterLayout.Induction"/> and each outlet on to what it feeds (<see cref="CrossBeltSorterLayout.Connect"/>).
    /// </summary>
    public static class CrossBeltSorter
    {
        /// <summary>The item label a ring lane writes when an outlet at its end has no chute: the element the item is to leave
        /// into there (empty = none, it stays on the ring). The lane's destination routing reads it.</summary>
        public const string OutletLabel = "sorterOutlet";

        /// <summary>Adds the sorter of <paramref name="spec"/> to <paramref name="config"/>: the ring's lanes, the chutes and the
        /// reject chute, connected. Throws <see cref="FormatException"/> naming the sorter for a spec that cannot be built.</summary>
        public static CrossBeltSorterLayout AddTo(SimulationConfig config, CrossBeltSorterSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            Validate(spec);
            string n = spec.Name;

            // the points where items leave the ring, by position (several outlets may share one: both sides of the ring)
            var points = new SortedDictionary<double, List<SorterExit>>();
            var layout = new CrossBeltSorterLayout { Name = n };
            void AddOutlet(double at, string name, string admits, string condition, double length)
            {
                double key = at;
                foreach (double p in points.Keys) if (Math.Abs(p - at) <= 1e-9) { key = p; break; }
                if (!points.TryGetValue(key, out var list)) points[key] = list = new List<SorterExit>();
                var exit = new SorterExit { Name = name, Order = layout.Exits.Count, Admits = admits, Condition = condition, Length = length, Chute = length > 0 ? name : null };
                list.Add(exit);
                layout.Exits.Add(exit);
            }
            for (int k = 0; k < spec.Chutes.Count; k++)
            {
                var c = spec.Chutes[k];
                string name = string.IsNullOrWhiteSpace(c.Name) ? $"{n}_Chute{k + 1:00}" : c.Name.Trim();
                string route = string.IsNullOrWhiteSpace(c.Route) ? (k + 1).ToString(CultureInfo.InvariantCulture) : c.Route.Trim();
                // an item without a destination is the reject chute's, whatever its route says
                string admits = $"item.{spec.RouteLabel} == {Literal(route)} && (item.{spec.NoDestinationLabel} ?? 0) != 1";
                AddOutlet(c.Position, name, admits, string.IsNullOrWhiteSpace(c.Condition) ? admits : $"{admits} && ({c.Condition.Trim()})", c.Length ?? spec.ChuteLength);
            }
            string rejected = $"(item.{spec.RoundsLabel} ?? 0) >= {spec.MaxRounds} || (item.{spec.NoDestinationLabel} ?? 0) == 1";
            AddOutlet(spec.RejectPosition, string.IsNullOrWhiteSpace(spec.RejectName) ? $"{n}_Reject" : spec.RejectName.Trim(), rejected, rejected, spec.RejectLength);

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

            foreach (var at in points.Values)
                foreach (var exit in at)
                {
                    if (exit.Chute == null) continue;
                    // a slide: as many items as fit in its length, standing at its foot until what it feeds takes them
                    var chute = new ElementConfig(exit.Chute, "LengthLimitedQueue", exit.Chute);
                    chute.Set("laneLengths", new[] { exit.Length });
                    chute.Set("speed", spec.ChuteSpeed);
                    chute.Set("gap", spec.ChuteGap);
                    chute.Set("defaultItemLength", spec.ItemLength);
                    chute.Set("lengthLabel", spec.LengthLabel);
                    chute.Set("inputStrategy.strategyType", "Condition");
                    chute.Set("inputStrategy.condition", exit.Condition);
                    config.Elements.Add(chute);
                }

            // the lane ending at a point offers its item to the outlets there first (connection order), then to the next lane
            for (int i = 0; i < starts.Count; i++)
            {
                string lane = layout.Ring[i], next = layout.Ring[(i + 1) % starts.Count];
                if (i + 1 < starts.Count)
                    foreach (var exit in points[starts[i + 1]])
                    {
                        exit.Lane = lane;
                        if (exit.Chute != null) config.Connections.Add(new ConnectionConfig(lane, exit.Chute));
                    }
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
            bool Length(double x) => x >= 0 && !double.IsInfinity(x);
            if (!Length(spec.ChuteLength) || !Length(spec.RejectLength)) Fail($"the chutes' length ({spec.ChuteLength}) and the reject chute's ({spec.RejectLength}) must be ≥ 0 (0 = no chute).");
            if (!(spec.ChuteSpeed > 0)) Fail($"the chutes' speed {spec.ChuteSpeed} must be > 0.");
            if (!(spec.ChuteGap >= 0)) Fail($"the gap between items on a chute ({spec.ChuteGap}) must be ≥ 0.");
            if (!(spec.ItemLength > 0)) Fail($"the item length {spec.ItemLength} must be > 0.");
            if (!IsIdentifier(spec.LengthLabel)) Fail($"the label name '{spec.LengthLabel}' must be a word of letters, digits and _.");
            foreach (string label in new[] { spec.RouteLabel, spec.RoundsLabel, spec.NoDestinationLabel })
                if (!IsIdentifier(label)) Fail($"the label name '{label}' must be a word of letters, digits and _.");
                else if (label == OutletLabel) Fail($"the label name '{label}' is the one its ring lanes write.");
            if (spec.Chutes == null || spec.Chutes.Count == 0) Fail("it needs at least one chute.");
            void InRing(double at, string what)
            {
                if (!(at > 0 && at < spec.RingLength))
                    Fail($"{what} at {at} must lie on the ring, after the induction (0) and before its length {spec.RingLength}.");
            }
            for (int k = 0; k < spec.Chutes.Count; k++)
            {
                InRing(spec.Chutes[k].Position, $"chute {k + 1}");
                if (spec.Chutes[k].Length is double own && !Length(own)) Fail($"the length of chute {k + 1} ({own}) must be ≥ 0 (0 = no chute).");
                if ((spec.Chutes[k].Length ?? spec.ChuteLength) > 0 || string.IsNullOrWhiteSpace(spec.Chutes[k].Condition)) continue;
                // read at the ring for want of a chute: what an admission condition reads of its own element would be another's
                List<string> reads = null;
                try { reads = Expressions.Expression.Parse(spec.Chutes[k].Condition, Expressions.ExpressionContext.Admission).Reads(); }
                catch (FormatException e) { Fail($"the condition of outlet {k + 1}: {e.Message}"); }
                string other = reads.Find(r => r == "random" || r.StartsWith("element.", StringComparison.Ordinal) || r.StartsWith("origin.", StringComparison.Ordinal));
                if (other != null)
                    Fail($"the condition of outlet {k + 1} reads {other}, but the outlet has no chute (length 0): read the item, or name an element (get('Name', 'content')).");
            }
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
        /// <summary>The chutes are slides: an item takes length ÷ speed down one, as many stand on it as fit in its length, the
        /// first at its foot. The length of a chute and of the reject chute (0 = no chute: the items go from the carrier straight
        /// into the next element), the items' speed down them and the gap between two standing items.</summary>
        public double ChuteLength = 3, RejectLength = 3, ChuteSpeed = 1.2, ChuteGap = 0.05;
        /// <summary>The item label with its length, and the length of one without it.</summary>
        public string LengthLabel = "length";
        public double ItemLength = 0.6;
    }

    /// <summary>A chute of a <see cref="CrossBeltSorterSpec"/>.</summary>
    public sealed class SorterOutlet
    {
        /// <summary>Its name (empty = <c>Name_ChuteNN</c>, NN its number in the list).</summary>
        public string Name;
        /// <summary>Where its carriers discharge, along the ring from the induction point.</summary>
        public double Position;
        /// <summary>Its length (null = the spec's <see cref="CrossBeltSorterSpec.ChuteLength"/>; 0 = no chute: its items go from
        /// the carrier straight into the next element).</summary>
        public double? Length;
        /// <summary>The route label value of its items (a number or a text; empty = its number in the list, from 1).</summary>
        public string Route;
        /// <summary>What else an item must meet to go down it (an admission condition; empty = nothing).</summary>
        public string Condition;

        public SorterOutlet() { }
        public SorterOutlet(double position, string name = null, string route = null) { Position = position; Name = name; Route = route; }
    }

    /// <summary>A way out of a sorter built by <see cref="CrossBeltSorter.AddTo"/>.</summary>
    public sealed class SorterExit
    {
        /// <summary>Its name: its chute's, when it has one.</summary>
        public string Name { get; internal set; }
        /// <summary>The element of its chute; null when its items go from the carrier straight into the next element.</summary>
        public string Chute { get; internal set; }
        /// <summary>The ring lane that ends at it.</summary>
        public string Lane { get; internal set; }
        /// <summary>What an item must meet to leave by it.</summary>
        public string Condition { get; internal set; }
        /// <summary>The length of its chute (0 = none).</summary>
        public double Length { get; internal set; }
        /// <summary>The element its items leave the sorter from.</summary>
        public string From => Chute ?? Lane;
        internal int Order;
        // the condition without what its chute alone can judge (the chute's own admission condition)
        internal string Admits;
    }

    /// <summary>The element names of a sorter built by <see cref="CrossBeltSorter.AddTo"/>.</summary>
    public sealed class CrossBeltSorterLayout
    {
        internal string Name;
        /// <summary>The ring's lanes in the direction of travel, the first one starting at the induction.</summary>
        public readonly List<string> Ring = new List<string>();
        /// <summary>The lane to connect the induction to (the first of <see cref="Ring"/>).</summary>
        public string Induction;
        /// <summary>The ways out: the outlets in the order of the spec, the reject one last.</summary>
        public readonly List<SorterExit> Exits = new List<SorterExit>();
        /// <summary>The way out of the items that made their rounds or have no destination.</summary>
        public SorterExit Reject => Exits[Exits.Count - 1];

        // the outlets without a chute connected so far, and the name of the element each leads to
        private readonly Dictionary<SorterExit, (string id, string name)> direct = new Dictionary<SorterExit, (string, string)>();

        /// <summary>Connects the way out <paramref name="exit"/> to the element <paramref name="target"/> (its id, in
        /// <paramref name="config"/> already). Without a chute the ring lane itself is connected and routes by destination
        /// (<see cref="TowardDestinationStrategy"/>): on entering it an item gets the element it is to leave into as its
        /// destination, and it leaves its carrier when that element can take it, else it goes on round the ring.</summary>
        public void Connect(SimulationConfig config, SorterExit exit, string target)
        {
            if (exit.Chute != null) { config.Connections.Add(new ConnectionConfig(exit.Chute, target)); return; }
            string name = config.Elements.Find(e => e?.Id == target)?.Name;
            if (string.IsNullOrEmpty(name)) name = target;
            void Fail(string why) => throw new FormatException($"Cross-belt sorter '{Name}': its outlet '{exit.Name}' has no chute and leads to '{name}', {why}");
            if (string.IsNullOrEmpty(name)) Fail("no element.");
            if (name.IndexOf('\'') >= 0) Fail("whose name may not hold a quote.");
            // a destination is known by its name, and the routing takes the first element of it
            if (config.Elements.FindAll(e => e?.Name == name).Count > 1) Fail("a name that several elements have: rename them apart.");
            // with its own element full, an item would take the way through the neighbour's, if there is one
            foreach (var other in direct)
                if (other.Key != exit && other.Key.Lane == exit.Lane && other.Value.id != target
                    && (LeadsTo(config, target, other.Value.id) || LeadsTo(config, other.Value.id, target)))
                    Fail($"at the place of '{other.Key.Name}' (to '{other.Value.name}'), and one of the two leads on to the other: set them apart, or give one a chute.");
            direct[exit] = (target, name);

            // the lane's connections: what follows its outlets in their order, chute or not, then the next lane
            var here = Exits.FindAll(e => e.Lane == exit.Lane && (e.Chute != null || direct.ContainsKey(e)));
            string next = Ring[(Ring.IndexOf(exit.Lane) + 1) % Ring.Count];
            var targets = new List<string>();
            foreach (var e in here)
            {
                string to = e.Chute ?? direct[e].id;
                if (!targets.Contains(to)) targets.Add(to);   // two outlets into one element (both sides of the ring) share it
            }
            targets.Add(next);
            int at = config.Connections.FindIndex(k => k.SourceId == exit.Lane);
            config.Connections.RemoveAll(k => k.SourceId == exit.Lane);
            config.Connections.InsertRange(at, targets.ConvertAll(to => new ConnectionConfig(exit.Lane, to)));

            // the reject outlet first: an outlet at the same place, full every round, would keep its items for ever
            string outlet = "''";
            for (int i = here.Count - 1; i >= 0; i--) if (here[i] != Reject) outlet = Choice(here[i], outlet);
            if (here.Contains(Reject)) outlet = Choice(Reject, outlet);
            var lane = config.Elements.Find(e => e.Id == exit.Lane);
            var labels = lane.Get<List<string>>("entryLabels") ?? new List<string>();
            labels.RemoveAll(r => r.StartsWith(CrossBeltSorter.OutletLabel + " =", StringComparison.Ordinal));
            labels.Add($"{CrossBeltSorter.OutletLabel} = {outlet}");   // after the rounds, which it reads
            lane.Set("entryLabels", labels);
            lane.Set("outputStrategy.strategyType", "TowardDestination");
            lane.Set("outputStrategy.destinationLabel", CrossBeltSorter.OutletLabel);
            lane.Set("outputStrategy.requireRoom", true);
            lane.Set("outputStrategy.fallbackOutput", targets.Count - 1);
        }

        private static bool LeadsTo(SimulationConfig config, string from, string to)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { from };
            var open = new Queue<string>(seen);
            while (open.Count > 0)
            {
                string at = open.Dequeue();
                foreach (var k in config.Connections)
                {
                    if (k?.SourceId != at || k.TargetId == null || !seen.Add(k.TargetId)) continue;
                    if (k.TargetId == to) return true;
                    open.Enqueue(k.TargetId);
                }
            }
            return false;
        }

        private string Choice(SorterExit e, string otherwise)
            => e.Chute != null ? $"({e.Admits}) ? '{e.Chute}' : {otherwise}" : $"({e.Condition}) ? '{direct[e].name}' : {otherwise}";
    }
}
