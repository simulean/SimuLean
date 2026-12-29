using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Serialization;
using R = SimuLean.Serialization.SettingRole;
using L = SimuLean.Serialization.LogicSite;
using F = SimuLean.Serialization.LogicForm;

namespace SimuLean.Intralogistics
{
    /// <summary>The engine side of the Intralogistics pack's own element types (<see cref="EngineModule"/>).</summary>
    public sealed class IntralogisticsModule : EngineModule
    {
        /// <inheritdoc/>
        public override string Name => "Intralogistics";
        /// <inheritdoc/>
        public override IEnumerable<IElementHandler> Handlers() { yield return new CrossBeltSorterHandler(); }
        /// <inheritdoc/>
        public override IEnumerable<KeyValuePair<string, Type>> SettingsTypes()
        {
            yield return new KeyValuePair<string, Type>("CrossBeltSorter", typeof(CrossBeltSorterSettings));
        }
    }

    /// <summary>
    /// The settings of a cross-belt (or tilt-tray) sorter given by its size: a loop of two straights and two half-turns with
    /// carriers at one pitch, its chutes and a reject chute. The model is built from its parts (ring lanes and chutes,
    /// <see cref="CrossBeltSorterHandler"/>), which all follow these settings. A position is measured along the loop from the
    /// start of the first straight, in the direction of travel.
    /// </summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class CrossBeltSorterSettings : ElementSettings
    {
        /// <summary>The length of each of the two straights.</summary>
        [Setting("Straight length", Units = "m", Min = 0.000001)] public double StraightLength = 16.1;
        /// <summary>The radius of the two half-turns, at the carriers' centres.</summary>
        [Setting("Curve radius", Units = "m", Min = 0.000001)] public double CurveRadius = 4.0;
        /// <summary>The distance wanted between two carriers; the loop holds a whole number of them, so the real one is the
        /// nearest that closes it.</summary>
        [Setting("Carrier pitch", Units = "m", Min = 0.000001)] public double CarrierPitch = 0.7;
        /// <summary>The carriers' speed.</summary>
        [Setting("Carrier speed", Units = "m/time", Min = 0.000001)] public double Speed = 1.5;
        /// <summary>A time when a carrier is at the induction.</summary>
        [Setting("Time a carrier is at the induction (phase)", Units = "time")] public double Phase;
        /// <summary>Where items get on.</summary>
        [Setting("Induction position", Units = "m", Min = 0)] public double InductionPosition = 1.05;
        /// <summary>The chutes on each straight, when <see cref="ChutePositions"/> is not given.</summary>
        [Setting("Chutes on each straight", Min = 1)] public int ChutesPerStraight = 11;
        /// <summary>The first chute of each straight, from the start of that straight, and the distance between two.</summary>
        [Setting("First chute", Units = "m", Min = 0)] public double FirstChute = 2.45;
        /// <summary>See <see cref="FirstChute"/>.</summary>
        [Setting("Distance between chutes", Units = "m", Min = 0.000001)] public double ChuteSpacing = 1.2;
        /// <summary>The position of each chute (absent = <see cref="ChutesPerStraight"/> on each straight); two may share one
        /// (both sides of the loop).</summary>
        [Setting("Chute positions", Units = "m", Min = 0)] public double[] ChutePositions;
        /// <summary>The chutes' names, in order (absent or empty = <c>Name_ChuteNN</c>).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> ChuteNames;
        /// <summary>The route label's value for each chute, in order (absent or empty = its number, from 1).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> ChuteRoutes;
        /// <summary>What else an item must meet to go down each chute, in order (an expression; one alone = every chute's).</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, Form = F.Expression, Context = "admission")] public List<string> ChuteConditions;
        /// <summary>The length of a chute: it holds the items that fit. 0 = no chutes: the items go from the carrier straight into
        /// the next element.</summary>
        [Setting("Chute length (0 = no chute)", Units = "m", Min = 0)] public double ChuteLength = 3;
        /// <summary>The length of each chute, in order, 0 = none there (absent, or past its end = <see cref="ChuteLength"/>).</summary>
        [Setting("Length of each chute (0 = none)", Units = "m", Min = 0)] public double[] ChuteLengths;
        /// <summary>The items' speed down the chutes.</summary>
        [Setting("Speed down the chutes", Units = "m/time", Min = 0.000001)] public double ChuteSpeed = 1.2;
        /// <summary>The gap between two items standing on a chute.</summary>
        [Setting("Gap on the chutes", Units = "m", Min = 0)] public double ChuteGap = 0.05;
        /// <summary>The reject chute's position (absent = 1 m before the end of the second straight).</summary>
        [Setting("Reject chute position", Units = "m", Min = 0)] public double? RejectPosition;
        /// <summary>The reject chute's length; 0 = no chute, as <see cref="ChuteLength"/>.</summary>
        [Setting("Reject chute length (0 = no chute)", Units = "m", Min = 0)] public double RejectLength = 3;
        /// <summary>The rounds an item makes before the reject chute takes it.</summary>
        [Setting("Rounds before the reject chute", Min = 1)] public int MaxRounds = 3;
        /// <summary>The length of an item without the length label.</summary>
        [Setting("Default item length", Units = "m", Min = 0.000001)] public double DefaultItemLength = 0.6;
        /// <summary>The item labels it reads: the length, the route, no destination (1); and the one where it counts the rounds.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string LengthLabel = "length", NoDestinationLabel = "nodest", RoundsLabel = "rounds";
        /// <summary>The item label with the chute it goes to.</summary>
        [Setting(Role = R.Structural, Logic = L.Routing, Form = F.Label, LogicDefault = "route")] public string RouteLabel = "route";

        /// <summary>The loop and outlets of the sorter <paramref name="name"/> with these settings, positions from the induction;
        /// fails with a <see cref="FormatException"/> naming it when it cannot be built.</summary>
        public CrossBeltSorterSpec ToSpec(string name) => CrossBeltSorterHandler.SpecOf(name, this);
    }

    /// <summary>
    /// A cross-belt sorter as one element of the configuration (<see cref="CrossBeltSorterSettings"/>): its loop is worked out
    /// from the straights and the radius, and its ring lanes and chutes are those of <see cref="CrossBeltSorter.AddTo"/>, the
    /// chutes as slides; an outlet without a chute hands its items from the carrier to the next element. What is connected into it goes to the induction; it leaves by the ports <c>1</c>, <c>2</c>… (the
    /// chutes, also by name) and <c>reject</c>. A downtime of the sorter stops its whole ring.
    /// </summary>
    internal sealed class CrossBeltSorterHandler : ElementHandlerBase, ICompositeHandler
    {
        /// <summary>The port of the reject chute.</summary>
        public const string PortReject = "reject";

        // positions closer than this (m) are one: computed ones carry rounding
        private const double Tolerance = 1e-9;

        public override string TypeName => "CrossBeltSorter";

        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
            => throw new InvalidOperationException($"Cross-belt sorter '{config.Name}': it is built from its parts (CompositeExpansion).");

        public CompositeParts Expand(ElementConfig element, SimulationConfig config)
        {
            var s = element.SettingsAs<CrossBeltSorterSettings>();
            CheckShared(element.Name, s);
            var spec = SpecOf(element.Name, s);
            var layout = CrossBeltSorter.AddTo(config, spec);
            var parts = new CompositeParts { Input = layout.Induction, PortHint = $"1 to {layout.Exits.Count - 1}, a chute's name, or {PortReject}" };
            var exits = new Dictionary<string, SorterExit>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < layout.Exits.Count - 1; k++) exits[(k + 1).ToString(CultureInfo.InvariantCulture)] = layout.Exits[k];
            exits[PortReject] = layout.Reject;
            // a port has one meaning: a name that is another chute's number (or the reject port) would send items elsewhere
            foreach (var exit in layout.Exits)
            {
                if (exit == layout.Reject) continue;
                if (exits.TryGetValue(exit.Name, out var other) && other != exit)
                    throw new FormatException($"Cross-belt sorter '{element.Name}': a chute is named '{exit.Name}', which is the port of '{other.Name}'; name it otherwise.");
                exits[exit.Name] = exit;
            }
            foreach (var port in exits) parts.Outputs[port.Key] = port.Value.From;
            parts.Connected = (c, left) =>
            {
                foreach (var (port, connection) in left)
                {
                    if (exits[port].Chute != null) continue;
                    // it learns of an item only from one with nowhere else to go, and on a ring there is always the next lane
                    var use = c.Elements.Find(e => e?.Id == connection.TargetId)?.Settings?.ProcessBy;
                    if (use != null && use.AcquireBeforeEntry && ResourceBuild.IsActive(use.Team, use.Requirements))
                        throw new FormatException($"Cross-belt sorter '{element.Name}': its outlet '{exits[port].Name}' has no chute and leads to '{connection.TargetId}', which secures " +
                                                  "its resources before the part (processBy.acquireBeforeEntry) and would never take one: give the outlet a chute, or put a Queue between.");
                    c.Connections.Remove(connection);
                    layout.Connect(c, exits[port], connection.TargetId);
                }
            };
            parts.Stops.AddRange(layout.Ring);
            parts.Built = (elements, clock) => WatchLostItems(element.Name, spec, elements[layout.Induction], clock);
            return parts;
        }

        /// <summary>The rounds after which an item whose route is no chute's is told of: it had time to be given another.</summary>
        internal const int RoundsBeforeTold = 5;

        // An item for a chute there is not rides on until its rounds are made, and a loop that never rejects fills up with them.
        private static void WatchLostItems(string name, CrossBeltSorterSpec spec, Element induction, SimClock clock)
        {
            if (spec.MaxRounds <= RoundsBeforeTold) return;   // the reject chute takes them soon: that is its work
            var routes = new List<string>();
            for (int k = 0; k < spec.Chutes.Count; k++)
                routes.Add(string.IsNullOrWhiteSpace(spec.Chutes[k].Route) ? (k + 1).ToString(CultureInfo.InvariantCulture) : spec.Chutes[k].Route.Trim());
            bool Number(string text, out double x) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out x);
            bool IsRoute(string value) => routes.Exists(r => r == value || (Number(r, out double a) && Number(value, out double b) && a == b));
            var told = new Dictionary<string, ModelWarning>(StringComparer.Ordinal);
            induction.ItemEntered += (e, item) =>
            {
                if (item.GetLabelOrDefault(spec.RoundsLabel, 0) < RoundsBeforeTold || item.GetLabelOrDefault(spec.NoDestinationLabel, 0) == 1) return;
                string value = item.GetLabelText(spec.RouteLabel) ?? "";
                if (IsRoute(value)) return;
                if (told.TryGetValue(value, out var before)) { before.CountItem(item); return; }
                string t = clock.GetSimulationTime().ToString("0.###", CultureInfo.InvariantCulture);
                told[value] = clock.Context.Warn($"[SimuLean] t={t} Sorter '{name}': item {item.GetId()} has gone round {RoundsBeforeTold} times and no chute is for it: " +
                                   (value.Length == 0 ? $"it has no label '{spec.RouteLabel}'" : $"its '{spec.RouteLabel}' is '{value}'") +
                                   $", and the chutes take {string.Join(", ", routes)}. It rides on until it has made {spec.MaxRounds} rounds, and so will the next ones " +
                                   $"like it (warned once per value). Correct the label, add a chute, or send it to the reject chute ({spec.NoDestinationLabel} = 1).");
                told[value].CountItem(item);
            };
        }

        /// <summary>The sorter's loop and outlets worked out from its settings; fails naming the sorter.</summary>
        internal static CrossBeltSorterSpec SpecOf(string name, CrossBeltSorterSettings s)
        {
            void Fail(string why) => throw new FormatException($"Cross-belt sorter '{name}': {why}");
            bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
            if (!(s.StraightLength > 0) || !Finite(s.StraightLength)) Fail($"straightLength {s.StraightLength} must be > 0.");
            if (!(s.CurveRadius > 0) || !Finite(s.CurveRadius)) Fail($"curveRadius {s.CurveRadius} must be > 0.");
            if (!(s.CarrierPitch > 0) || !Finite(s.CarrierPitch)) Fail($"carrierPitch {s.CarrierPitch} must be > 0.");
            double halfTurn = Math.PI * s.CurveRadius, loop = 2 * (s.StraightLength + halfTurn);
            // a whole number of carriers closes the loop: with any other pitch an item would miss its carrier after a round
            double carriers = Math.Round(loop / s.CarrierPitch);
            if (carriers < 2) Fail($"its loop of {loop:0.##} m holds less than 2 carriers at a pitch of {s.CarrierPitch}.");

            double OnRing(double at, string what)
            {
                if (!(at >= 0 && at < loop)) Fail($"{what} at {at} is not on its loop of {loop:0.##} m.");
                double d = at - s.InductionPosition;
                if (Math.Abs(d) <= Tolerance) return 0;
                return d < 0 ? d + loop : d;
            }
            OnRing(s.InductionPosition, "the induction");
            var positions = new List<double>();
            if (s.ChutePositions != null && s.ChutePositions.Length > 0) positions.AddRange(s.ChutePositions);
            else
            {
                if (s.ChutesPerStraight < 1) Fail($"chutesPerStraight {s.ChutesPerStraight} must be ≥ 1.");
                if (!(s.ChuteSpacing > 0)) Fail($"chuteSpacing {s.ChuteSpacing} must be > 0.");
                double last = s.FirstChute + (s.ChutesPerStraight - 1) * s.ChuteSpacing;
                if (!(s.FirstChute >= 0) || !(last <= s.StraightLength + Tolerance))
                    Fail($"its {s.ChutesPerStraight} chutes on each straight run from {s.FirstChute} to {last:0.##} m, off a straight of {s.StraightLength} m.");
                foreach (double from in new[] { 0, s.StraightLength + halfTurn })
                    for (int k = 0; k < s.ChutesPerStraight; k++) positions.Add(from + s.FirstChute + k * s.ChuteSpacing);
            }
            foreach (var (list, key) in new[] { (s.ChuteNames, "chuteNames"), (s.ChuteRoutes, "chuteRoutes"), (s.ChuteConditions, "chuteConditions") })
                if (list != null && list.Count > positions.Count) Fail($"{key} has {list.Count} entries for {positions.Count} chutes.");
            if (s.ChuteLengths != null && s.ChuteLengths.Length > positions.Count) Fail($"chuteLengths has {s.ChuteLengths.Length} entries for {positions.Count} chutes.");

            var spec = new CrossBeltSorterSpec
            {
                Name = name, RingLength = loop, CarrierPitch = loop / carriers, Speed = s.Speed, Phase = s.Phase, MaxRounds = s.MaxRounds,
                RouteLabel = s.RouteLabel, RoundsLabel = s.RoundsLabel, NoDestinationLabel = s.NoDestinationLabel, LengthLabel = s.LengthLabel,
                ChuteLength = s.ChuteLength, RejectLength = s.RejectLength, ChuteSpeed = s.ChuteSpeed, ChuteGap = s.ChuteGap,
                ItemLength = s.DefaultItemLength, RejectPosition = OnRing(s.RejectPosition ?? loop - halfTurn - 1, "the reject chute"),
            };
            if (spec.RejectPosition <= 0) Fail("the reject chute is at the induction.");
            string At(List<string> list, int k) => list != null && k < list.Count ? list[k] : null;
            for (int k = 0; k < positions.Count; k++)
            {
                double at = OnRing(positions[k], $"chute {k + 1}");
                if (at <= 0) Fail($"chute {k + 1} is at the induction ({s.InductionPosition}).");
                spec.Chutes.Add(new SorterOutlet(at, At(s.ChuteNames, k), At(s.ChuteRoutes, k))
                    { Length = s.ChuteLengths != null && k < s.ChuteLengths.Length ? s.ChuteLengths[k] : (double?)null, Condition = s.ChuteConditions?.Count == 1 ? s.ChuteConditions[0] : At(s.ChuteConditions, k) });
            }
            return spec;
        }

        // what any element may have but a sorter's parts would not know where to put
        private static void CheckShared(string name, CrossBeltSorterSettings s)
        {
            bool Any(System.Collections.ICollection c) => c != null && c.Count > 0;
            string key = !string.IsNullOrEmpty(s.Location) ? "location" : !string.IsNullOrEmpty(s.PickupLocation) ? "pickupLocation" : Any(s.WorkNodes) ? "workNodes" : Any(s.Properties) ? "properties"
                       : Any(s.Rule) ? "rule" : Any(s.EntryLabels) ? "entryLabels" : Any(s.ExitLabels) ? "exitLabels"
                       : Any(s.Tallies) ? "tallies" : !string.IsNullOrEmpty(s.TallySplit) ? "tallySplit" : null;
            if (key != null)
                throw new FormatException($"Cross-belt sorter '{name}': it has no {key}; set it on the element before its induction or after a chute.");
        }
    }
}
