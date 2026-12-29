using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Collections;
using SimuLean.Resources;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Builds the resource side of a <see cref="SimulationConfig"/>: teams (a <see cref="ResourceDispatcher"/> and its
    /// <see cref="TaskExecutor"/> members) and the process / transport resource use of elements
    /// (their <c>processBy</c> / <c>transportBy</c> settings). Used by the headless factory; the Unity wrappers build the same objects.
    /// </summary>
    /// <summary>Where things can be in a model: the network's nodes and the travel matrices' locations.</summary>
    public sealed class ModelSpace
    {
        public SimuLean.Transport.TransportNetwork Network { get; set; }
        public Dictionary<string, DistanceMatrix> Matrices { get; } = new Dictionary<string, DistanceMatrix>();
        public Dictionary<string, WalkGrid> Grids { get; } = new Dictionary<string, WalkGrid>();
        /// <summary>Traffic on the network (shared by every team with <c>Traffic</c>).</summary>
        public TrafficControl Traffic { get; set; }

        public bool IsLocation(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (Network != null && Network.GetNode(id) != null) return true;
            foreach (var m in Matrices.Values) if (m.Locations.Contains(id)) return true;
            return false;
        }
    }

    /// <summary>Units of a team's speeds, accelerations and load / unload times (<see cref="ResourceTeamConfig.Units"/>).</summary>
    public enum ResourceUnits
    {
        /// <summary>Model units: distance per model time unit, model time units (the clock's unit).</summary>
        Model,
        /// <summary>Physical units: distance per second (m/s), distance per second² and seconds, whatever the clock's unit.</summary>
        Physical,
    }

    public static class ResourceBuild
    {
        /// <summary>The ride of a buffer (<c>ridesOn</c> + <c>rideNodes</c>) on a member of one of <paramref name="teams"/>;
        /// null when it does not ride. Fails the build naming what is wrong: an unknown or ambiguous member, no places, a
        /// place that is not a location of the model.</summary>
        internal static ElementRide RideOf(string owner, string ridesOn, IReadOnlyList<string> rideNodes,
                                           IReadOnlyDictionary<string, ResourceDispatcher> teams, ModelSpace space)
        {
            if (string.IsNullOrWhiteSpace(ridesOn)) return null;
            string name = ridesOn.Trim();
            TaskExecutor member = null;
            foreach (var team in teams.Values)
                foreach (var m in team.Members)
                    if (m.Name == name)
                    {
                        if (member != null && member != m)
                            throw new FormatException($"{owner}: ridesOn '{name}' names members of several teams; give the members distinct names.");
                        member = m;
                    }
            if (member == null)
                throw new FormatException($"{owner}: ridesOn '{name}' is not a member of any team." +
                                          SimuLean.Serialization.NameSuggestions.DidYouMean(name, AllMembers(teams)));
            var nodes = new List<string>();
            foreach (var n in rideNodes ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                if (space != null && !space.IsLocation(n.Trim()))
                    throw new FormatException($"{owner}: ride node '{n.Trim()}' is neither a network node nor in a travel matrix.");
                nodes.Add(n.Trim());
            }
            if (nodes.Count == 0)
                throw new FormatException($"{owner}: it rides on '{name}' but has no places (rideNodes): give the nodes it can be at.");
            return new ElementRide(member, nodes);
        }

        /// <summary>Pass 1: a riding buffer's places are locations of the model (the member is resolved with the teams).</summary>
        internal static void CheckRideNodes(string owner, string ridesOn, IReadOnlyList<string> rideNodes, ModelSpace space)
        {
            if (string.IsNullOrWhiteSpace(ridesOn) || space == null) return;
            foreach (var n in rideNodes ?? new List<string>())
                if (!string.IsNullOrWhiteSpace(n) && !space.IsLocation(n.Trim()))
                    throw new FormatException($"{owner}: ride node '{n.Trim()}' is neither a network node nor in a travel matrix.");
        }

        private static List<string> AllMembers(IReadOnlyDictionary<string, ResourceDispatcher> teams)
        {
            var names = new List<string>();
            foreach (var team in teams.Values) foreach (var m in team.Members) names.Add(m.Name);
            return names;
        }

        /// <summary>The team's config in model units: with <see cref="ResourceUnits.Physical"/>, speeds × seconds per unit,
        /// accelerations × its square, load / unload times ÷ it. A copy; the config is not changed. A travel
        /// calibration is measured in model time already and is left as it is.</summary>
        public static ResourceTeamConfig InModelUnits(ResourceTeamConfig tc, double secondsPerUnit)
        {
            if (!IsPhysical(tc) || secondsPerUnit == 1.0) return tc;
            if (!(secondsPerUnit > 0)) throw new ArgumentOutOfRangeException(nameof(secondsPerUnit));
            var c = ConfigCloner.DeepClone(tc);
            double u = secondsPerUnit;
            c.Speed = tc.Speed * u;
            c.SpeedLoaded = tc.SpeedLoaded * u;
            c.TurnTime = tc.TurnTime / u;
            c.RerouteRetry = tc.RerouteRetry / u;
            var vs = Triple(tc.AxisSpeed, tc.Id); var acc = Triple(tc.AxisAccel, tc.Id);
            c.AxisSpeed = new[] { vs[0] * u, vs[1] * u, vs[2] * u };
            c.AxisAccel = new[] { acc[0] * u * u, acc[1] * u * u, acc[2] * u * u };
            c.BatchPeriod = tc.BatchPeriod / u;
            c.LongestWait = tc.LongestWait / u;
            c.PlanLatency = tc.PlanLatency / u;
            c.FillWait = tc.FillWait / u;
            foreach (var m in c.Members) { m.LoadTime /= u; m.UnloadTime /= u; }
            return c;
        }

        /// <summary>True when the team's values are in physical units.</summary>
        /// <summary>The team's name as the built team has it (its id when unnamed).</summary>
        public static string TeamName(ResourceTeamConfig tc) => string.IsNullOrEmpty(tc?.Name) ? tc?.Id : tc.Name;

        /// <summary>The name of member <paramref name="number"/> (1-based) of a team: its own, else <c>&lt;Team&gt;_&lt;n&gt;</c> — the
        /// name its statistics and a downtime on it (<c>downtime:Id@&lt;member&gt;</c>) carry.</summary>
        public static string MemberName(string teamName, ResourceMemberConfig m, int number)
            => string.IsNullOrEmpty(m?.Name) ? teamName + "_" + number : m.Name;

        public static bool IsPhysical(ResourceTeamConfig tc) => tc != null && tc.Units == ResourceUnits.Physical;

        /// <summary>A team from its config; its members are appended to <paramref name="executors"/>. Spatial
        /// travel needs the model's locations (<paramref name="space"/>: network, matrices). A planner is given to it apart
        /// (<c>FleetPlanning.Of</c>): this namespace does not know the planners.</summary>
        public static ResourceDispatcher BuildTeam(ResourceTeamConfig tc, SimClock clock, List<TaskExecutor> executors,
                                                   ModelSpace space = null)
        {
            space = space ?? new ModelSpace();
            foreach (var (key, value) in new[] { ("turnTime", tc.TurnTime), ("rerouteRetry", tc.RerouteRetry), ("speedLoaded", tc.SpeedLoaded) })
                if (!(value >= 0)) throw new ArgumentException($"Resource team '{TeamName(tc)}': {key} must be 0 or more.");
            tc = InModelUnits(tc, clock.Context.Calendar.SecondsPerUnit);
            ITravelModel travel = TravelOf(tc, space);
            bool onNetwork = travel != null;
            // no home node: the network's first node (a Network team without one failed the build
            // with "home '' is not a location"); simulean_validate says which node it is (Study.Check, info)
            string home = string.IsNullOrEmpty(tc.HomeNode) && onNetwork ? DefaultHome(space) : tc.HomeNode;
            if (onNetwork && (string.IsNullOrEmpty(home) || !space.IsLocation(home)))
                throw new ArgumentException("Resource team '" + (tc.Name ?? tc.Id) + "': " + (string.IsNullOrEmpty(home)
                    ? "it travels spatially but the model has no node to start at: set its homeNode to a Transport Node of the network."
                    : "home '" + home + "' is not a location of the model: set its homeNode to a Transport Node of the network."));
            string requestOrder = NamedOrder(tc);
            string requestRule = SimuLean.Rules.ChoiceRules.OrderRule(requestOrder);
            var d = new ResourceDispatcher(TeamName(tc), clock);
            if (requestRule == null) d.RequestOrder = RequestOrderOf(requestOrder, d, $"Resource team '{tc.Id}', request order");
            ApplyAssignment(tc, d, requestOrder);
            ApplyRounds(tc, d, onNetwork);
            string assignmentRule = d.Assignment == AssignmentMode.Batch && !string.IsNullOrWhiteSpace(tc.AssignmentRule) ? tc.AssignmentRule.Trim() : null;
            // an assignment rule kept while a study runs another mode keeps its records: they are not stray
            var ownerRules = SimuLean.Rules.ChoiceRules.NamedBy(tc);
            string owner = "Resource team '" + d.Name + "'";
            if (requestRule != null)
            {
                // a dispatch rule: it scores the pending requests
                var rule = (SimuLean.Rules.IDispatchRule)SimuLean.Rules.ChoiceRules.Create(requestRule, SimuLean.Rules.RuleSite.Dispatch, tc.Rule, ownerRules, owner, tc.RuleParametersOf);
                d.RequestRule = new SimuLean.Rules.RuleRequestOrder(rule, d.Name);
            }
            if (assignmentRule != null)
            {
                // an assignment rule: it scores the pairs of a batch
                var rule = (SimuLean.Rules.IAssignmentRule)SimuLean.Rules.ChoiceRules.Create(assignmentRule, SimuLean.Rules.RuleSite.Assignment, tc.Rule, ownerRules, owner, tc.RuleParametersOf);
                d.AssignmentRule = new SimuLean.Rules.RuleAssignment(rule, d.Name);
            }
            // nor are those of a rule a study replaced by none
            if (ownerRules.Count == 0 && tc.Rule != null && tc.Rule.Count > 0)
            {
                var replaced = SimuLean.Rules.ChoiceRules.ParameterNames(tc.RuleParametersOf);
                var stray = tc.Rule.FindAll(r => !replaced.Contains((r?.Name ?? "").Trim()));
                if (stray.Count > 0)
                    throw new ArgumentException($"Resource team '{tc.Name ?? tc.Id}': rule parameters ({string.Join(", ", stray.ConvertAll(r => r?.Name))}) but no rule " +
                                            "(requestOrder = rule:Type, or assignment = Batch with an assignmentRule).");
            }
            var parking = onNetwork && tc.ParkingNodes != null && tc.ParkingNodes.Count > 0 ? new ParkingPool(tc.ParkingNodes, home) : null;
            if (parking != null)
                foreach (var n in parking.Nodes)
                    if (!space.IsLocation(n))
                        throw new ArgumentException($"Resource team '{tc.Name ?? tc.Id}': parking node '{n}' is not a location of the model: " +
                                                    "set its parkingNodes to Transport Nodes of the network.");
            if (tc.ParkWhenIdle && parking == null)
                throw new ArgumentException($"Resource team '{tc.Name ?? tc.Id}': parkWhenIdle needs parkingNodes on a network (a free member drives to the nearest free one).");
            var energy = EnergyOf(tc, space, onNetwork);
            double secondsPerUnit = clock.Context.Calendar.SecondsPerUnit;
            int i = 0, parked = 0;
            foreach (var m in tc.Members)
            {
                i++;
                // its own home, else the next parking node, else the team's
                string memberHome = !onNetwork ? null
                                  : !string.IsNullOrWhiteSpace(m.HomeNode) ? m.HomeNode.Trim()
                                  : parking != null && parked < parking.Nodes.Count ? parking.Nodes[parked++]
                                  : home;
                if (onNetwork && !space.IsLocation(memberHome))
                    throw new ArgumentException($"Resource team '{tc.Name ?? tc.Id}': home '{memberHome}' of member '{MemberName(d.Name, m, i)}' " +
                                                "is not a location of the model: set its homeNode to a Transport Node of the network.");
                var ex = new TaskExecutor(MemberName(d.Name, m, i), clock,
                                          onNetwork ? ResourceMode.Spatial : ResourceMode.Abstract)
                {
                    LoadTime = m.LoadTime, UnloadTime = m.UnloadTime,
                    HomeNode = memberHome, TravelModel = travel, ReturnHome = onNetwork && tc.ReturnHome, Parking = parking,
                    RecordMoves = travel is ExternalTravel,   // moves timed outside: the calibration's input
                    OnStop = StopPolicyOf(tc),
                    ParkWhenIdle = tc.ParkWhenIdle,
                    ApproachBeforeStart = onNetwork && tc.ApproachBeforeStart,
                    FollowRiders = onNetwork && tc.FollowRiders,
                };
                if (energy != null)
                {
                    var e = tc.Energy;
                    double perHour = secondsPerUnit / 3600.0;   // the rates are per hour; the clock counts its time units
                    ex.Battery = new Battery(clock, e.Capacity, ex.Name)
                    {
                        Initial = e.Initial,
                        UsePerDistanceEmpty = e.UsePerDistanceEmpty, UsePerDistanceLoaded = e.UsePerDistanceLoaded,
                        UsePerTimeIdle = e.UsePerHourIdle * perHour, UsePerTimeBusy = e.UsePerHourBusy * perHour,
                        ChargePerTime = e.ChargeRate * perHour,
                    };
                    ex.Energy = energy;
                }
                // name = expression, evaluated once now (the one label syntax: skill = 'weld', level = 3)
                LabelAssignments.Parse(m.Properties, $"Resource '{ex.Name}' of team '{d.Name}'", "property", ownerIsDescribed: true)?.ApplyTo(ex);
                d.Add(ex);
                executors.Add(ex);
                if (travel is TrafficNetworkTravel tt)
                {
                    tt.Traffic.AddMember(ex);   // it stands on its home node from the start
                    if (double.IsNaN(m.VehicleLength) || m.VehicleLength < 0)
                        throw new ArgumentException($"Resource team '{d.Name}': members[{i - 1}].vehicleLength of '{ex.Name}' must be 0 or more.");
                    double length = m.VehicleLength > 0 ? m.VehicleLength : tc.VehicleLength;
                    if (double.IsNaN(length) || length < 0 || double.IsNaN(tc.VehicleGap) || tc.VehicleGap < 0)
                        throw new ArgumentException($"Resource team '{d.Name}': vehicleLength and vehicleGap must be 0 or more.");
                    if (length > 0 || tc.VehicleGap > 0) tt.Traffic.SetBody(ex, length, tc.VehicleGap);
                }
            }
            if (tc.Rail != null) d.Rail = RailOf(tc, d, travel, space);
            clock.Context.RegisterTeam(d.Name, d);
            clock.Context.RegisterTeam(tc.Id, d);
            // a member order reads the members' fields and properties: known once they are built
            d.ResourceOrder = OrderOf(NamedMemberOrder(tc), MemberFieldNames(d), ListFields.MemberRoots, $"Resource team '{tc.Id}', resource order");
            return d;
        }

        private static void ApplyRounds(ResourceTeamConfig tc, ResourceDispatcher d, bool spatial)
        {
            string team = "Resource team '" + d.Name + "'";
            if (!(tc.Capacity >= 0) || double.IsInfinity(tc.Capacity)) throw new ArgumentException($"{team}: capacity must be a finite number, 0 or more (0 = one load per trip).");
            if (!(tc.FillWait >= 0) || double.IsInfinity(tc.FillWait)) throw new ArgumentException($"{team}: fillWait must be a finite time, 0 or more.");
            d.Capacity = tc.Capacity;
            d.FillWait = tc.FillWait;
            d.WaitAtEachPickUp = tc.WaitAtEachPickUp;
            d.DropOrder = tc.DropOrder;
            d.OneDrop = tc.OneDrop;
            if (double.IsNaN(tc.MaxDetour) || double.IsInfinity(tc.MaxDetour)) throw new ArgumentException($"{team}: maxDetour must be a finite distance (0 = only what is on the way; -1 = nothing is collected once it delivers).");
            d.MaxDetour = tc.MaxDetour;
            d.Rounds = tc.Rounds;
            if (tc.Assignment == AssignmentMode.Batch && !string.IsNullOrWhiteSpace(tc.Planner))
            {
                var unused = new List<string>();
                if (tc.Rounds != RoundRule.None) unused.Add($"rounds = {tc.Rounds}");
                if (tc.MaxDetour >= 0) unused.Add("maxDetour");
                if (tc.FillWait > 0) unused.Add("fillWait");
                if (tc.WaitAtEachPickUp) unused.Add("waitAtEachPickUp");
                if (unused.Count > 0)
                    d.Clock.Context.Warn($"[SimuLean] {team}: {string.Join(", ", unused)} not used with a planner: the planner makes the rounds and orders their stops, if it can " +
                                         "(one load per trip if it cannot), and is not told of these. A comparison of their values under it shows no difference.");
            }
            if (tc.Rounds == RoundRule.None) return;
            if (!(tc.Capacity > 0)) throw new ArgumentException($"{team}: rounds = {tc.Rounds} needs a capacity above 0 (how much a member carries, in the unit of transportBy.loadSize).");
            if (!spatial) throw new ArgumentException($"{team}: rounds = {tc.Rounds} needs members that travel (travel = Network, Matrix, Straight…): a round visits places.");
            if (tc.Rail != null) throw new ArgumentException($"{team}: rounds = {tc.Rounds} is not for members on a rail.");
        }

        /// <summary>The team's rail (<c>rail.*</c>): its members, their zones and two give-way points each (points of the
        /// model's network without tracks, <c>rail:&lt;team&gt;:&lt;member&gt;:a</c> / <c>:b</c>, at the member's home). Fails
        /// on a team that does not travel by axes or in straight lines, a negative gap and rail ends out of order.</summary>
        public static RailZone RailOf(ResourceTeamConfig tc, ResourceDispatcher d, ITravelModel travel, ModelSpace space)
        {
            var r = tc.Rail;
            string team = "Resource team '" + d.Name + "'";
            if (!(travel is AxisTravel) && !(travel is StraightTravel))
                throw new ArgumentException($"{team}: a rail (rail.*) needs travel = Axes or Straight (its members' positions are points of the model).");
            if (double.IsNaN(r.Gap) || double.IsInfinity(r.Gap) || r.Gap < 0)
                throw new ArgumentException($"{team}: rail.gap must be 0 or more (the smallest distance between two neighbours).");
            bool ends = r.To > r.From;
            var rail = new RailZone(d.Name, space.Network, r.Axis, r.Gap, ends ? r.From : double.NaN, ends ? r.To : double.NaN)
            {
                AssignByZone = r.AssignByZone, StartInZone = r.StartInZone,
            };
            for (int i = 0; i < d.Members.Count; i++)
            {
                var ex = d.Members[i];
                var m = i < tc.Members.Count ? tc.Members[i] : null;
                var home = space.Network.GetNode(ex.HomeNode);
                string a = "rail:" + d.Name + ":" + ex.Name + ":a", b = "rail:" + d.Name + ":" + ex.Name + ":b";
                foreach (var id in new[] { a, b })
                {
                    if (space.Network.GetNode(id) != null)
                        throw new ArgumentException($"{team}: the give-way point '{id}' of its rail is already a node of the model.");
                    space.Network.AddNode(id, home?.X ?? 0, home?.Y ?? 0, home?.Z ?? 0);
                }
                double zf = m?.ZoneFrom ?? 0, zt = m?.ZoneTo ?? 0;
                rail.Add(ex, a, b, zt > zf ? zf : double.NaN, zt > zf ? zt : double.NaN);
                // its own stream for the start point, only when drawn (off: no stream, seeded results unchanged)
                if (r.StartInZone) rail.SetStartDraw(ex, d.Clock.Context.CreateRandomStream(ex.Name, "start").NextDouble);
                if (m?.Legs != null && m.Legs.Length > 0) rail.SetLegs(ex, m.Legs);
                if (!string.IsNullOrWhiteSpace(r.LaneKey))
                {
                    // its lane: the value of the named property (members on different lanes never meet)
                    string key = r.LaneKey.Trim(), lane = ex.GetPropertyText(key);
                    if (string.IsNullOrWhiteSpace(lane))
                        throw new ArgumentException($"{team}: rail.laneKey is '{key}', but member '{ex.Name}' has no property '{key}' " +
                                                    $"(members[{i}].properties, e.g. {key} = 1): every member needs its lane.");
                    rail.SetLane(ex, lane);
                }
                ex.Rail = rail;
            }
            rail.SetLegs(r.Legs);
            if (r.Crossings != null)
                foreach (var id in r.Crossings)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (space.Traffic == null || space.Network.GetNode(id.Trim()) == null)
                        throw new ArgumentException($"{team}: level crossing '{id.Trim()}' (rail.crossings) is not a node of the network.");
                    rail.AddCrossing(space.Traffic.DeclareCrossing(id.Trim()));
                }
            return rail;
        }

        /// <summary>The team's charging policy (null without an <c>energy</c> group). Fails on a capacity or a charge rate not
        /// above 0, a threshold outside 0–1, a charge that would end below where it starts (<c>chargeTo</c> under
        /// <c>chargeBelow</c> or <c>opportunityBelow</c>), an opportunity charge yielding above where it ends, and a charger that
        /// is not a location of a spatial team.</summary>
        public static EnergyPolicy EnergyOf(ResourceTeamConfig tc, ModelSpace space, bool spatial)
        {
            var e = tc?.Energy;
            if (e == null) return null;
            string team = "Resource team '" + (tc.Name ?? tc.Id) + "'";
            if (!(e.Capacity > 0)) throw new ArgumentException($"{team}: energy.capacity must be above 0.");
            if (!(e.ChargeRate > 0)) throw new ArgumentException($"{team}: energy.chargeRate must be above 0 (energy gained per hour at a charger).");
            foreach (var (key, v) in new[] { ("initial", e.Initial), ("chargeBelow", e.ChargeBelow), ("chargeTo", e.ChargeTo),
                                             ("opportunityBelow", e.OpportunityBelow), ("releaseAbove", e.ReleaseAbove) })
                if (double.IsNaN(v) || v < 0 || v > 1) throw new ArgumentException($"{team}: energy.{key} is a fraction of the capacity, 0 to 1 (got {v}).");
            foreach (var (key, v) in new[] { ("usePerDistanceEmpty", e.UsePerDistanceEmpty), ("usePerDistanceLoaded", e.UsePerDistanceLoaded),
                                             ("usePerHourIdle", e.UsePerHourIdle), ("usePerHourBusy", e.UsePerHourBusy) })
                if (double.IsNaN(v) || v < 0) throw new ArgumentException($"{team}: energy.{key} must be 0 or more.");
            if (e.ChargeTo < e.ChargeBelow)
                throw new ArgumentException($"{team}: energy.chargeTo ({e.ChargeTo}) is under chargeBelow ({e.ChargeBelow}): a charge would end below where it starts.");
            if (e.OpportunityBelow > e.ChargeTo)
                throw new ArgumentException($"{team}: energy.opportunityBelow ({e.OpportunityBelow}) is above chargeTo ({e.ChargeTo}): an opportunity charge would never end.");
            if (e.OpportunityBelow > 0 && e.ReleaseAbove > e.ChargeTo)
                throw new ArgumentException($"{team}: energy.releaseAbove ({e.ReleaseAbove}) is above chargeTo ({e.ChargeTo}): an opportunity charge would never yield.");
            var policy = new EnergyPolicy(e.Chargers)
            {
                ChargeBelow = e.ChargeBelow, ChargeTo = e.ChargeTo, OpportunityBelow = e.OpportunityBelow, ReleaseAbove = e.ReleaseAbove,
            };
            if (spatial && policy.Chargers != null)
                foreach (var n in policy.Chargers.Nodes)
                    if (!space.IsLocation(n))
                        throw new ArgumentException($"{team}: charger '{n}' is not a location of the model: set its energy.chargers to Transport Nodes of the network.");
            return policy;
        }

        // The team's assignment mode and batch: a batch period below 0, or a request order reading the request field "distance"
        // when no member is matched with the requests (only ResourceFirst does), fail. The batch period and the assignment rule
        // are only read by a batch (a study comparing the modes keeps them while it runs the others).
        private static void ApplyAssignment(ResourceTeamConfig tc, ResourceDispatcher d, string requestOrder)
        {
            string team = tc.Name ?? tc.Id;
            d.Assignment = tc.Assignment;
            if (double.IsNaN(tc.BatchPeriod) || tc.BatchPeriod < 0)
                throw new ArgumentException($"Resource team '{team}': batchPeriod must be 0 (a batch at every dispatch) or more.");
            d.BatchPeriod = tc.Assignment == AssignmentMode.Batch ? tc.BatchPeriod : 0;
            if (tc.Assignment == AssignmentMode.ResourceFirst || string.IsNullOrWhiteSpace(requestOrder) || SimuLean.Rules.ChoiceRules.OrderRule(requestOrder) != null) return;
            var q = ListQuerySpec.Decode(requestOrder);
            bool readsDistance = false;
            foreach (var k in q.OrderKeys())
                if (k.Key == "distance" || (ListQuerySpec.IsExpression(k.Key) && ReadsDistance(k.Key))) readsDistance = true;
            foreach (var c in q.conditions ?? new List<ListCondition>()) if (c != null && c.field == "distance") readsDistance = true;
            if (readsDistance)
                throw new ArgumentException($"Resource team '{team}': its request order '{requestOrder}' reads 'distance', which is measured from the member a " +
                                            "request is matched with: only assignment = ResourceFirst matches each free member with the requests " +
                                            "(TaskFirst: order the members by '|distance' with resourceOrder; Batch: the batch minimises the distance itself).");
        }

        /// <summary>
        /// The home of a spatial team without <see cref="ResourceTeamConfig.HomeNode"/>: the network's first node — a node of
        /// the modeller's (its id has no <c>:</c>; the scene's automatic points <c>pos:</c> / <c>home:</c> / <c>work:</c> are
        /// skipped), else the first of all; null without a network (a matrix's locations have no order: its team needs one).
        /// </summary>
        public static string DefaultHome(ModelSpace space)
        {
            if (space?.Network != null)
            {
                string first = null;
                foreach (var n in space.Network.Nodes)
                {
                    if (first == null) first = n.Id;
                    if (n.Id != null && n.Id.IndexOf(':') < 0) return n.Id;
                }
                if (first != null) return first;
            }
            return null;
        }

        /// <summary>The team's <see cref="ResourceTeamConfig.JobOnMemberStop"/> (no team = hand over).</summary>
        public static ResourceStopPolicy StopPolicyOf(ResourceTeamConfig tc) => tc?.JobOnMemberStop ?? ResourceStopPolicy.HandOver;


        /// <summary>The repair crew of a downtime's generator on <paramref name="target"/> (null when the downtime has no
        /// <c>repairBy.team</c>): team, requirements, priority (an expression over the element), mode and preemptable — a
        /// repair is not preemptable unless <c>repairBy.preemptable</c> says so.</summary>
        public static StationResources RepairUse(DowntimeConfig cfg, IReadOnlyDictionary<string, ResourceDispatcher> teams, Element target)
        {
            string owner = "Downtime '" + cfg.Id + "'";
            teams = teams ?? new Dictionary<string, ResourceDispatcher>();
            var r = cfg.Settings?.RepairBy;
            if (r == null) return null;
            var use = Use(owner, r.Team ?? "", Requirements(r.Requirements, teams, owner), r.Priority ?? "",
                          "priority:repairBy.priority", teams, target, r.Preemption, r.Preemptable, r.Acquire);
            // the crew's max wait: the stream of each downtime's limit is its own (several downtimes on one target)
            ApplyMaxWait(use, r.MaxWait ?? "", r.OnTimeout ?? "", owner, "repairBy.onTimeout", "repairBy.maxWait:" + cfg.Id, target);
            return use;
        }

        /// <summary>The team's turnaround (<c>turnaround.*</c>, <see cref="MemberTurnaround"/>) on each member: its time drawn
        /// from the member's own stream (purpose <c>turnaround</c>), its crew a use of its own per member, asking for members
        /// at the member (an abstract member with a home: there). Built once every team exists (the crew's may come later in
        /// the list). Fails, naming the team, on a crew without a time and on a crew of the team itself (its last
        /// free members would wait for each other).</summary>
        public static void ApplyTurnaround(ResourceTeamConfig tc, ResourceDispatcher d, IReadOnlyDictionary<string, ResourceDispatcher> teams,
                                           SimClock clock)
        {
            var t = tc?.Turnaround;
            if (t == null || d == null) return;
            string owner = "Resource team '" + d.Name + "'";
            bool crew = IsActive(t.Team, t.Requirements);
            if (t.Time == null)
            {
                if (crew || (t.Requirements != null && t.Requirements.Count > 0))
                    throw new FormatException(owner + ": a turnaround crew (turnaround.team / turnaround.requirements) needs a turnaround " +
                                              "time (turnaround.time); without one there is no turnaround.");
                return;
            }
            foreach (var m in d.Members)
            {
                var sampler = ElementBuildHelpers.SamplerOf(t.Time, clock, m.Name, "turnaround", "turnaround.time");
                StationResources use = null;
                if (crew)
                {
                    var reqs = Requirements(t.Requirements, teams, owner + ", turnaround");
                    use = Use(owner + ", turnaround", t.Team ?? "", reqs, t.Priority ?? "", "priority:turnaround.priority", teams, m,
                              PreemptMode.None, false, AcquireOrder.AllAtOnce);
                    if (use.Dispatcher == d || reqs.Exists(r => r.Team == d))
                        throw new FormatException(owner + ": its turnaround crew is a team of its own; a member turned round by members " +
                                                  "of its own team can wait for ever when every member is turning round. Use another team.");
                    if (m.Mode == ResourceMode.Abstract && !string.IsNullOrEmpty(m.HomeNode)) use.WorkAt = m.HomeNode;
                }
                m.Turnaround = new MemberTurnaround(sampler.NextValue, use);
            }
        }

        /// <summary>How the items of an element walk by themselves (<c>walkBy.speed</c> &gt; 0), or null: the resources'
        /// travel model (network — the default —, walk grid or matrix) at the walking speed, given in m/s and converted to
        /// model units as a physical team's speed.</summary>
        public static ITravelModel WalkTravel(ElementConfig ec, ModelSpace space, double secondsPerUnit)
        {
            var w = ec.Settings?.WalkBy;
            double speed = w?.Speed ?? 0.0;
            if (!(speed > 0)) return null;
            string route = w.Route ?? "";
            route = string.IsNullOrWhiteSpace(route) ? "Network" : route.Trim();
            TravelKind kind;
            if (route.Equals("Network", StringComparison.OrdinalIgnoreCase)) kind = TravelKind.Network;
            else if (route.Equals("Grid", StringComparison.OrdinalIgnoreCase)) kind = TravelKind.Grid;
            else if (route.Equals("Matrix", StringComparison.OrdinalIgnoreCase)) kind = TravelKind.Matrix;
            else throw new ArgumentException($"Element '{ec.Name}': items walk on the Network, a Grid or a Matrix, not '{route}'.");
            var tc = new ResourceTeamConfig
            {
                Id = ec.Name, Travel = kind, Speed = speed, Units = ResourceUnits.Physical,
                WalkGrid = w.Grid ?? "", Matrix = w.Matrix ?? "",
            };
            var travel = TravelOf(InModelUnits(tc, secondsPerUnit), space ?? new ModelSpace());
            if (travel is GridTravel walk) walk.WalkerKind = WalkGridFootfall.Items;   // the footfall of its items, by its name
            return travel;
        }

        private static void WarnOfLimits(ResourceTeamConfig tc, ModelSpace space, TravelKind estimate, string why)
        {
            if (estimate == TravelKind.Network && !double.IsPositiveInfinity(space.Network?.LowestLimit ?? double.PositiveInfinity))
                SimLog.Warning($"[SimuLean] Resource team '{tc.Id}': {why}, so the speed limits of the network's tracks do not change them.");
        }

        // The team's travel model (null = abstract).
        private static ITravelModel TravelOf(ResourceTeamConfig tc, ModelSpace space) => TravelOf(tc, space, tc.Travel);

        private static ITravelModel TravelOf(ResourceTeamConfig tc, ModelSpace space, TravelKind kind)
        {
            switch (kind)
            {
                case TravelKind.Abstract: return null;
                case TravelKind.External:
                {
                    // Moves timed outside the engine (Unity physics in a scene run): the estimate model gives distances.
                    var baseKind = tc.CalibrationBase;
                    if (baseKind == null || baseKind == TravelKind.Abstract || baseKind == TravelKind.External || baseKind == TravelKind.Calibrated)
                        throw new ArgumentException("Resource team '" + tc.Id + "': external travel needs an estimate model (Network, Matrix or Grid).");
                    WarnOfLimits(tc, space, baseKind.Value, "its moves are timed outside the engine");
                    return new ExternalTravel(TravelOf(tc, space, baseKind.Value));
                }
                case TravelKind.Calibrated:
                {
                    var baseKind = tc.CalibrationBase;
                    if (baseKind == null || baseKind == TravelKind.Abstract || baseKind == TravelKind.Calibrated)
                        throw new ArgumentException("Resource team '" + tc.Id + "': calibrated travel needs an estimate model (Network, Matrix or Grid).");
                    var estimate = TravelOf(tc, space, baseKind.Value);
                    WarnOfLimits(tc, space, baseKind.Value, "its travel times are calibrated from measured moves");
                    var abc = Triple(tc.CalibrationFit, tc.Id);
                    var cal = new CalibratedTravel(estimate, abc[0], abc[1], abc[2], tc.CalibrationMinSamples);
                    foreach (var pair in tc.CalibrationPairs ?? new List<CalibrationPairSettings>())
                        if (pair != null) cal.AddPair(pair.ToStat());
                    return cal;
                }
                case TravelKind.Network:
                {
                    if (space.Network == null)
                        throw new ArgumentException("Resource team '" + tc.Id + "' travels on the network, but the model has none.");
                    var nt = new NetworkTravel(space.Network, tc.Speed) { SpeedLoaded = tc.SpeedLoaded, RouteBy = tc.RouteBy };
                    if (!tc.Traffic) return nt;
                    if (space.Traffic == null) space.Traffic = new TrafficControl(space.Network);
                    return new TrafficNetworkTravel(nt, space.Traffic)
                    {
                        Deadlocks = tc.TrafficDeadlocks, TurnTime = Math.Max(0, tc.TurnTime), Bidirectional = tc.Bidirectional,
                        Reroute = tc.RerouteAtCrossings, RerouteRetry = Math.Max(0, tc.RerouteRetry),
                    };
                }
                case TravelKind.Matrix:
                    if (tc.Matrix == null || !space.Matrices.TryGetValue(tc.Matrix, out DistanceMatrix m))
                        throw new ArgumentException("Resource team '" + tc.Id + "': travel matrix '" + tc.Matrix + "' does not exist.");
                    return new MatrixTravel(m, tc.Speed) { SpeedLoaded = tc.SpeedLoaded };
                case TravelKind.Grid:
                    if (string.IsNullOrEmpty(tc.WalkGrid))
                        throw new ArgumentException("Resource team '" + (string.IsNullOrEmpty(tc.Name) ? tc.Id : tc.Name) + "' travels on a walk grid (travel = Grid), " +
                                                    "but has none: add a Walk Grid and bake it, or give the team another travel.");
                    if (tc.WalkGrid == null || !space.Grids.TryGetValue(tc.WalkGrid, out WalkGrid grid))
                        throw new ArgumentException("Resource team '" + tc.Id + "': walk grid '" + tc.WalkGrid + "' does not exist.");
                    if (space.Network == null)
                        throw new ArgumentException("Resource team '" + tc.Id + "' walks between points, but the model has none.");
                    return new GridTravel(grid, space.Network, tc.Speed) { SpeedLoaded = tc.SpeedLoaded, Walker = string.IsNullOrEmpty(tc.Name) ? tc.Id : tc.Name };
                case TravelKind.Straight:
                    if (space.Network == null)
                        throw new ArgumentException("Resource team '" + tc.Id + "' travels in straight lines between points, but the model has none.");
                    return new StraightTravel(space.Network, tc.Speed) { SpeedLoaded = tc.SpeedLoaded };
                case TravelKind.Axes:
                    if (space.Network == null)
                        throw new ArgumentException("Resource team '" + tc.Id + "' travels by axes between points, but the model has none.");
                    return new AxisTravel(space.Network, Triple(tc.AxisSpeed, tc.Id), Triple(tc.AxisAccel, tc.Id), tc.AxesSequential);
            }
            throw new ArgumentException("Resource team '" + tc.Id + "': unknown travel '" + kind + "'.");
        }

        // x, y, z (missing values are 0; more than three fail)
        private static double[] Triple(double[] values, string team)
        {
            var v = new double[3];
            if (values == null) return v;
            if (values.Length > 3) throw new FormatException("Resource team '" + team + "': " + values.Length + " axis values (expected x, y, z).");
            Array.Copy(values, v, values.Length);
            return v;
        }

        /// <summary>A matrix from its config (typed entries).</summary>
        public static DistanceMatrix BuildMatrix(TravelMatrixConfig mc)
        {
            var m = new DistanceMatrix(mc.Symmetric);
            foreach (var e in mc.Entries ?? new List<TravelMatrixEntryConfig>())
            {
                if (e == null) continue;
                if (string.IsNullOrWhiteSpace(e.From) || string.IsNullOrWhiteSpace(e.To))
                    throw new FormatException("Travel matrix '" + mc.Id + "': an entry without both locations.");
                m.Set(e.From.Trim(), e.To.Trim(), e.Distance);
            }
            return m;
        }

        /// <summary>A request priority given by an expression over the item and the element (a bare name = the item's
        /// label, e.g. <c>prio</c>; or <c>item.prio * 10 + item.age</c>).</summary>
        public static Func<Item, double> PriorityOf(string expression, Element element, string purpose = "priority")
        {
            var ex = SimuLean.Expressions.Expression.Parse(expression, SimuLean.Expressions.ExpressionContext.Priority, element?.Name, purpose);
            var scope = new SimuLean.Expressions.EntityScope();
            // its own stream (CLAUDE.md: one stream per use): it drew from the element's fallback <element>/expr
            return item =>
            {
                scope.RandomStream = element?.GetSimClock() != null ? element.RandomStreamFor(purpose) : null;
                return ex.Number(scope.Set(item, element));
            };
        }

        /// <summary>The due time of an item's work by an expression over it and the element (NaN: what it reads is missing).</summary>
        public static Func<Item, double> DueTimeOf(string expression, Element element)
            => NumberOf(expression, SimuLean.Expressions.ExpressionContext.DueTime, element);

        // A number of an item by an expression over it and the element (NaN: what it reads is missing; null: no expression).
        private static Func<Item, double> NumberOf(string expression, SimuLean.Expressions.ExpressionContext context, Element element)
        {
            if (string.IsNullOrWhiteSpace(expression)) return null;
            var ex = SimuLean.Expressions.Expression.Parse(expression, context, element?.Name, context.Key);
            var scope = new SimuLean.Expressions.EntityScope();
            return item =>
            {
                var v = ex.Evaluate(scope.Set(item, element));
                return v.Missing ? double.NaN : ex.NumberOf(v, scope);
            };
        }

        /// <summary>A job's crew given by an expression over the item and the element: the members' names, separated by ';'
        /// (a number is read as its text; nothing = the requirements).</summary>
        public static Func<Item, string> CrewOf(string expression, Element element, string purpose = "crew")
        {
            var ex = SimuLean.Expressions.Expression.Parse(expression, SimuLean.Expressions.ExpressionContext.Crew, element?.Name, purpose);
            var scope = new SimuLean.Expressions.EntityScope();
            return item =>
            {
                scope.RandomStream = element?.GetSimClock() != null ? element.RandomStreamFor(purpose) : null;
                var v = ex.Evaluate(scope.Set(item, element));
                return v.Missing ? "" : v.ToString();
            };
        }

        public static WalkGrid BuildGrid(WalkGridConfig gc)
        {
            var grid = WalkGrid.FromRows(gc.OriginX, gc.OriginZ, gc.CellSize, gc.Rows, gc.Y);
            grid.UseFootfallCell(gc.FootfallCellSize);
            return grid;
        }

        /// <summary>A team's request order as a query text: one of its named orders by name, else the text written in
        /// place. A plain name that is none of the named orders fails, naming them.</summary>
        public static string NamedOrder(ResourceTeamConfig tc) => Named(tc, tc.RequestOrder, "request order", rules: true);

        /// <summary>A team's member order as a query text: one of its named orders by name, else the text written in
        /// place; a plain name that is none of them fails, naming them.</summary>
        public static string NamedMemberOrder(ResourceTeamConfig tc) => Named(tc, tc.ResourceOrder, "resource order", rules: false);

        private static string Named(ResourceTeamConfig tc, string order, string what, bool rules)
        {
            string text = (order ?? "").Trim();
            if (text.Length == 0) return text;
            var names = new List<string>();
            foreach (var o in tc.NamedOrders ?? new List<NamedOrderSettings>())
            {
                if (o == null || string.IsNullOrWhiteSpace(o.Name)) continue;
                if (o.Name.Trim() == text) return (o.Query ?? "").Trim();
                names.Add(o.Name.Trim());
            }
            if (names.Count > 0 && text.IndexOf('|') < 0 && !text.Contains(" ") && (!rules || SimuLean.Rules.ChoiceRules.OrderRule(text) == null))
                throw new ArgumentException($"Resource team '{tc.Name ?? tc.Id}': {what} '{text}' is not one of its named orders " +
                                            $"({string.Join(", ", names)}) nor a query ('{(rules ? "|priority desc" : "|distance")}')." + NameSuggestions.DidYouMean(text, names));
            return text;
        }

        // an order key / query over a team's requests or members: its fields are checked now
        // Its keys may be formulas over the request (priority * 10 + age): fields of the team's own list, as in any list.
        private static ListQuery RequestOrderOf(string spec, ResourceDispatcher d, string where)
        {
            if (string.IsNullOrWhiteSpace(spec)) return null;
            var q = ListQuerySpec.Decode(spec);
            ListFields.Check(q, spec, ListFields.Request, ListFields.RequestRoots, false, where, SimuLean.Expressions.ExpressionContext.RequestOrder);
            d.Requests.FieldContext = SimuLean.Expressions.ExpressionContext.RequestOrder;
            d.Requests.DefineExpressionKeys(q, "request order");
            return q.ToQuery();
        }

        private static bool ReadsDistance(string formula)
        {
            foreach (string r in SimuLean.Expressions.Expression.Parse(formula, SimuLean.Expressions.ExpressionContext.RequestOrder).References)
                if (r == "distance" || r == "entry.distance") return true;
            return false;
        }

        private static ListQuery OrderOf(string spec, IEnumerable<string> known, IReadOnlyList<string> roots, string where)
        {
            if (string.IsNullOrWhiteSpace(spec)) return null;
            var q = ListQuerySpec.Decode(spec);
            ListFields.Check(q, spec, known, roots, false, where);
            return q.ToQuery();
        }

        /// <summary>What a query over the members of <paramref name="d"/> may read: their fields and properties.</summary>
        public static List<string> MemberFieldNames(ResourceDispatcher d)
        {
            var names = new List<string>(ListFields.Member);
            foreach (var m in d.Members)
                if (m.HasProperties) foreach (string p in m.Properties.Names) if (!names.Contains(p)) names.Add(p);
            return names;
        }

        /// <summary>The element's process resources (its <c>processBy</c>; null when it has no process team).</summary>
        public static StationResources ProcessUse(ElementConfig ec, IReadOnlyDictionary<string, ResourceDispatcher> teams, Element element = null,
                                                  SimClock clock = null)
        {
            var p = ec.Settings?.ProcessBy;
            if (p == null) return null;
            string owner = "Element '" + ec.Name + "'";
            var use = Use(owner, p.Team, Requirements(p.Requirements, teams, owner), p.Priority, "priority:processBy.priority", teams,
                          element, p.Preemption, p.Preemptable, p.Acquire, p.DueTime);
            if (use != null)
            {
                use.Release = p.Release;
                if (!string.IsNullOrWhiteSpace(p.Crew)) use.Crew = CrewOf(p.Crew, element, "crew:processBy.crew");
                use.HoldFor = Sampler(p.HoldFor, ec.Name, "processHoldFor", clock);
                use.AcquireBeforeEntry = p.AcquireBeforeEntry;
            }
            ApplyMaxWait(use, p.MaxWait, p.OnTimeout, owner, "processBy.onTimeout", "processBy.maxWait", element, rerouteAllowed: true);
            return use;
        }

        /// <summary>
        /// A use's max wait: <paramref name="maxWait"/> (a number or an expression; empty / ≤ 0 = none) and
        /// <paramref name="onTimeout"/> (<see cref="TimeoutAction"/>, named <paramref name="onTimeoutKey"/> in errors). The
        /// element (the station, or a downtime's target) then reports its <c>timeouts</c>. Reroute only for a process use (the
        /// Multi-Server checks its target at the build). <paramref name="purpose"/> keys the limit's random stream.
        /// </summary>
        private static void ApplyMaxWait(StationResources use, string maxWait, string onTimeout, string owner,
                                         string onTimeoutKey, string purpose, Element element, bool rerouteAllowed = false)
        {
            var action = WaitLimit.ActionOf(onTimeout ?? "", owner);
            var limit = WaitLimit.Parse(maxWait ?? "", action, owner, purpose);
            if (limit == null || use == null) return;
            if (action == TimeoutAction.Reroute && !rerouteAllowed)
                throw new FormatException($"{owner}: {onTimeoutKey} = Reroute is for a station's process (its item leaves by the " +
                                          "timeout target); a crew's wait can KeepWaiting or GiveUp.");
            use.MaxWait = limit;
            element?.DeclareWaitLimit(WaitKind.Resource);
        }

        /// <summary>
        /// The station's setup (its <c>setup</c>; null when absent or <c>setup.when</c> = None, so models without one are built
        /// exactly as without it). The setup time gets its own random stream (owner = the element, purpose <c>setup</c>): the
        /// process draws are unchanged. The crew is a use of a team as the
        /// process's (requests and tasks of type Setup). <c>setup.keepForProcess</c> applies only when the setup team is the process
        /// team: then no crew of its own is built — the process's resources are asked once, set up and process; otherwise it
        /// is ignored with a warning. An unknown rule, a LabelChange without a label or an element type that does not set up
        /// fail the build.
        /// </summary>
        public static StationSetup SetupOf(ElementConfig ec, IReadOnlyDictionary<string, ResourceDispatcher> teams, Element element,
                                           SimClock clock = null)
        {
            var s = ec.Settings?.Setup;
            if (s == null || s.When == SetupWhen.None) return null;
            SetupWhen w = s.When;
            if (element != null && !(element is ISetupStation))
                throw new FormatException($"Element '{ec.Name}' has a setup (setup.when = {w}), but its type does not set up " +
                                          "(Multi-Server, Combiner, Picking Station, Assembly Station, Stacker and Erection Dock do).");
            string label = (s.Label ?? "").Trim();
            if (w == SetupWhen.LabelChange && label.Length == 0)
                throw new FormatException($"'{ec.Name}': a setup on label change needs the label (setup.label).");
            var setup = new StationSetup { When = w, Label = label, First = s.SetupFirst };
            setup.Time = Sampler(s.Time, ec.Name, "setup", clock);
            string matrix = (s.Matrix ?? "").Trim();
            CheckTurn(ec, s, w, matrix, element);
            setup.After = s.After;
            setup.ReadyAhead = s.After ? s.ReadyAhead : 0;
            if (matrix.Length > 0)
            {
                // a time per from → to pair, from a data table of the model (its snapshot); each cell its own stream
                if (clock == null || !clock.Context.Data.TryGet(matrix, out var table))
                    throw new FormatException($"'{ec.Name}': no data table '{matrix}' in the model for its setup matrix " +
                                              $"(tables: {(clock == null || clock.Context.Data.Count == 0 ? "none" : string.Join(", ", clock.Context.Data.Names))}).");
                setup.Matrix = SetupMatrix.From(table, ec.Name, (cell, purpose) => SamplerSpec.Decode(cell, clock, ec.Name, purpose));
            }

            var crew = s.SetupBy;
            string setupTeam = (crew?.Team ?? "").Trim();
            if (s.KeepForProcess && element != null && !StationSetup.CanKeepForProcess(element))
                SimLog.Warning($"[SimuLean] '{ec.Name}': its type asks its process resources per task / cycle, so they cannot stay " +
                               "from the setup to the process ('keep the setup's resources for the process' ignored).");
            else if (s.KeepForProcess)
            {
                string processTeam = (ec.Settings.ProcessBy?.Team ?? "").Trim();
                if (setupTeam.Length > 0 && setupTeam == processTeam)
                {
                    setup.KeepForProcess = true;   // the process's resources do it: no crew of its own
                    return setup;
                }
                SimLog.Warning($"[SimuLean] '{ec.Name}': 'keep the setup's resources for the process' needs the setup and the process " +
                               "done by the same team; ignored.");
            }
            if (crew == null) return setup;
            string crewOwner = "Element '" + ec.Name + "' (setup)";
            setup.Resources = Use(crewOwner, crew.Team, Requirements(crew.Requirements, teams, crewOwner), crew.Priority,
                                  "priority:setup.setupBy.priority", teams, element, crew.Preemption, crew.Preemptable, crew.Acquire);
            if (setup.Resources != null) setup.Resources.Task = TaskType.Setup;
            // a turn is the tail of the job that ended: its crew comes while the station is stopped too (an AfterCurrent
            // stop waits for the turn, so a crew kept away by that stop would never come)
            if (setup.Resources != null && setup.After) setup.Resources.ServeWhileDown = true;
            ApplyMaxWait(setup.Resources, crew.MaxWait, crew.OnTimeout, crewOwner, "setup.setupBy.onTimeout", "setup.setupBy.maxWait", element);
            return setup;
        }

        // A setup after the item (setup.after, setup.readyAhead): EachItem, no matrix, no keepForProcess (the next item is
        // unknown when the turn starts, and no process job is there to keep), a Multi-Server or a Combiner.
        private static void CheckTurn(ElementConfig ec, SetupSettings s, SetupWhen w, string matrix, Element element)
        {
            if (!s.After)
            {
                if (s.ReadyAhead != 0)
                    throw new FormatException($"'{ec.Name}': setup.readyAhead = {s.ReadyAhead.ToString(CultureInfo.InvariantCulture)} needs a " +
                                              "setup after the item (setup.after = true).");
                return;
            }
            string why = w != SetupWhen.EachItem ? $"setup.when = {w} (a setup after the item runs after each item: EachItem)"
                       : matrix.Length > 0 ? "a setup matrix (setup.matrix: the next item is not known when the turn starts)"
                       : s.KeepForProcess ? "setup.keepForProcess (no process follows the turn to keep the crew for)"
                       : element != null && !(element is MultiServer) && !(element is Combiner)
                           ? $"its type {element.GetType().Name} (a setup after the item: Multi-Server or Combiner)"
                       : s.ReadyAhead < 0 ? "a negative setup.readyAhead"
                       : null;
            if (why != null)
                throw new FormatException($"'{ec.Name}': a setup after the item (setup.after) cannot have {why}.");
        }

        /// <summary>
        /// The own resources of an assembly station's tasks (each task's <c>tasks[i].requirements</c>, records
        /// <c>count#query#label#team</c>): each task with requirements gets a use of its own — its requirements, the
        /// station's process use for the rest (its team as the default team, priority, preemption, release, acquisition
        /// order, own time). A task without a team of its own needs the station's process team.
        /// </summary>
        /// <summary>The operators of a paced line's stations (<c>stations[i].processBy</c>): a team (its own, else its first
        /// requirement's), the requirements, priority, preemption, acquire order and max wait of each station's work.</summary>
        public static void LineStationUses(ElementConfig ec, IReadOnlyDictionary<string, ResourceDispatcher> teams, PacedLine line)
        {
            var stations = ec.SettingsAs<PacedLineSettings>()?.Stations;
            if (stations == null || line == null) return;
            for (int i = 0; i < stations.Count && i < line.Stations.Count; i++)
            {
                var own = stations[i]?.ProcessBy;
                if (own == null || !own.Any) continue;
                var st = line.Stations[i];
                string owner = "Paced line '" + ec.Name + "', station '" + st.Name + "'";
                if (st.WorkTime == null)
                    throw new FormatException(owner + ": it has operators (processBy) but no work time (workTime).");
                var reqs = Requirements(own.Requirements, teams, owner);
                ResourceDispatcher team = null;
                if (!string.IsNullOrWhiteSpace(own.Team) && !teams.TryGetValue(own.Team.Trim(), out team))
                    throw new ArgumentException(owner + ": resource team '" + own.Team + "' does not exist.");
                team = team ?? (reqs.Count > 0 ? reqs[0].Team : null)
                       ?? throw new FormatException(owner + ": its processBy names no team.");
                WarnTooFewMembers(owner, reqs, team);
                var use = new StationResources(team, reqs.ToArray());
                string key = "stations[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                if (!string.IsNullOrWhiteSpace(own.Priority)) use.Priority = PriorityOf(own.Priority, line, "priority:station:" + st.Name);
                if (own.Preemption != null) use.Preempt = own.Preemption.Value;
                if (own.Preemptable != null) use.Preemptable = own.Preemptable.Value;
                if (own.Acquire != null) use.Order = own.Acquire.Value;
                ApplyMaxWait(use, own.MaxWait, own.OnTimeout, owner, key + ".processBy.onTimeout", "maxWait:station:" + st.Name, line);
                use.WorkAt = st.WorkLocation;   // its operators work beside its pitch, not at the line's location
                st.Resources = use;
            }
        }

        public static void AssemblyTaskUses(ElementConfig ec, IReadOnlyList<AssemblyTaskSettings> tasks, IReadOnlyDictionary<string, ResourceDispatcher> teams,
                                            AssemblyStation station, StationResources stationUse)
        {
            if (tasks == null || station == null) return;
            string owner = "Assembly station '" + ec.Name + "'";
            var specs = new Dictionary<string, AssemblyTaskSpec>();
            foreach (var x in station.Tasks) specs[x.Id] = x;
            for (int i = 0; i < tasks.Count; i++)
            {
                var t = tasks[i];
                if (t == null || string.IsNullOrWhiteSpace(t.Id) || !specs.TryGetValue(t.Id.Trim(), out var spec)) continue;
                // the station's use too, for a task with a place of its own: its members go there
                var own = t.ProcessBy ?? new TaskUseSettings();
                if (!own.Any && ((spec.At == null && spec.Turn == 0) || stationUse == null)) continue;
                string id = spec.Id;
                string taskOwner = owner + ", task '" + id + "'";
                var reqs = Requirements(own.Requirements, teams, taskOwner);
                ResourceDispatcher team = null;
                if (!string.IsNullOrWhiteSpace(own.Team) && !teams.TryGetValue(own.Team.Trim(), out team))
                    throw new ArgumentException(taskOwner + ": resource team '" + own.Team + "' does not exist.");
                team = team ?? stationUse?.Dispatcher ?? (reqs.Count > 0 ? reqs[0].Team : null);
                if (team == null)
                    throw new FormatException(owner + ": task '" + id + "' names no team and the station has no process team.");
                bool asStation = reqs.Count == 0 && stationUse != null && team == stationUse.Dispatcher;
                if (asStation) reqs.AddRange(stationUse.Requirements);
                WarnTooFewMembers(taskOwner, reqs, team);
                var use = new StationResources(team, reqs.ToArray()) { WorkAt = spec.At, Crew = asStation ? stationUse.Crew : null };
                // the station's process use, then the task's own settings over it
                if (stationUse != null)
                {
                    use.Priority = stationUse.Priority; use.DueTime = stationUse.DueTime; use.Preempt = stationUse.Preempt; use.Preemptable = stationUse.Preemptable;
                    use.Release = stationUse.Release; use.Order = stationUse.Order; use.HoldFor = stationUse.HoldFor;
                    use.ReleaseAt = stationUse.ReleaseAt; use.MaxWait = stationUse.MaxWait;
                }
                else
                {
                    // no station team: the tasks' uses still take the Process block's settings when given
                    var p = ec.Settings.ProcessBy ?? new ProcessUseSettings();
                    if (!string.IsNullOrWhiteSpace(p.Priority)) use.Priority = PriorityOf(p.Priority, station, "priority:task:" + id);
                    use.DueTime = DueTimeOf(p.DueTime, station);
                    use.Preempt = p.Preemption;
                    use.Preemptable = p.Preemptable;
                    use.Order = p.Acquire;
                    ApplyMaxWait(use, p.MaxWait, p.OnTimeout, owner, "processBy.onTimeout", "processBy.maxWait", station);
                }
                if (!string.IsNullOrWhiteSpace(own.Priority)) use.Priority = PriorityOf(own.Priority, station, "priority:task:" + id);
                if (own.Preemption != null) use.Preempt = own.Preemption.Value;
                if (own.Preemptable != null) use.Preemptable = own.Preemptable.Value;
                if (own.Acquire != null) use.Order = own.Acquire.Value;
                if (own.MaxWait != null || own.OnTimeout != null)
                {
                    // a task's own max wait and action; the one it does not give is the station's
                    var p = ec.Settings.ProcessBy;
                    use.MaxWait = null;
                    ApplyMaxWait(use, own.MaxWait ?? p?.MaxWait, own.OnTimeout ?? p?.OnTimeout, taskOwner,
                                 "tasks[" + i.ToString(CultureInfo.InvariantCulture) + "].processBy.onTimeout", "maxWait:task:" + id, station);
                }
                spec.Resources = use;
            }
            // once every task has its use: a crew that stays while it waits for a load can hold what another load waits for
            foreach (var t in tasks)
                if (t != null && !string.IsNullOrWhiteSpace(t.Id) && specs.TryGetValue(t.Id.Trim(), out var spec)) TaskLoadUses(ec, t, spec, teams, station, stationUse);
            WarnLoadsByCrews(owner, station, stationUse);
            if (station.HasTurns) TakeTurns(owner, station, stationUse);
        }

        // The turns of the tasks count where they wait: in the teams. A team without an order of its own takes this one, in which the
        // requests of others at equal priority (turn 0) go first, and among them the one made first.
        private static void TakeTurns(string owner, AssemblyStation station, StationResources stationUse)
        {
            const string byTurns = "|priority desc, turn";
            var teams = new HashSet<ResourceDispatcher>();
            foreach (var s in station.Tasks)
            {
                if (s.Resources != null) s.Resources.Turn = s.Turn;
                foreach (var l in s.Loads ?? new List<AssemblyLoadSpec>()) { l.Resources.Turn = s.Turn; teams.UnionWith(TeamsOf(l.Resources)); }
                teams.UnionWith(TeamsOf(s.Resources ?? stationUse));
            }
            var inTurn = new List<ResourceDispatcher>();
            foreach (var d in teams)
            {
                if (d.RequestOrder == null && d.RequestRule == null) d.RequestOrder = RequestOrderOf(byTurns, d, owner);
                if (d.RequestOrder != null && d.RequestOrder.Same(byTurns)) inTurn.Add(d);
                else if (d.RequestRule == null && !d.RequestOrder.Reads("turn"))
                    d.Clock.Context.Warn($"[SimuLean] {owner}: the turns of its tasks do not count for team '{d.Name}', which has a request order of its own. " +
                                         $"Leave that order empty, or add the turn to it ('{byTurns}').");
            }
            station.TurnTeams = inTurn;
        }

        private static IEnumerable<ResourceDispatcher> TeamsOf(StationResources use)
        {
            if (use == null) yield break;
            if (use.Requirements.Count == 0) yield return use.Dispatcher;
            foreach (var r in use.Requirements) yield return r.Team ?? use.Dispatcher;
        }

        private static void WarnLoadsByCrews(string owner, AssemblyStation station, StationResources stationUse)
        {
            var lifting = new List<ResourceDispatcher>();
            foreach (var s in station.Tasks)
                foreach (var l in s.Loads ?? new List<AssemblyLoadSpec>())
                    foreach (var d in TeamsOf(l.Resources)) if (!lifting.Contains(d)) lifting.Add(d);
            foreach (var d in lifting)
            {
                var crews = new List<string>();
                foreach (var s in station.Tasks)
                    if (System.Linq.Enumerable.Contains(TeamsOf(s.Resources ?? stationUse), d)) crews.Add("'" + s.Id + "'");
                if (crews.Count == 0) continue;
                string who = string.Join(", ", crews.GetRange(0, Math.Min(5, crews.Count))) + (crews.Count > 5 ? $" and {crews.Count - 5} more" : "");
                d.Clock.Context.Warn($"[SimuLean] {owner}: team '{d.Name}' brings loads and is also in the crew of {who}: a crew stays while its task waits for a load, " +
                                     "so the tasks may end up waiting for each other for ever. Bring the loads with a team of its own.");
            }
        }

        // Who brings the loads of a task: at its place, and with the terms of its own requests (else the station's), but for a
        // priority of theirs. Not with its max wait: its crew may leave and ask again, a load it needs is needed all the same.
        private static void TaskLoadUses(ElementConfig ec, AssemblyTaskSettings t, AssemblyTaskSpec spec, IReadOnlyDictionary<string, ResourceDispatcher> teams,
                                         AssemblyStation station, StationResources stationUse)
        {
            for (int k = 0; k < (t.Loads?.Count ?? 0); k++)
            {
                var l = t.Loads[k];
                string owner = "Assembly station '" + ec.Name + "', task '" + spec.Id + "', loads of '" + l.Team + "'";
                if (l.Members < 1) throw new FormatException(owner + ": " + l.Members.ToString(CultureInfo.InvariantCulture) + " members for a load: at least 1.");
                var req = Requirements(new List<RequirementSettings> { RequirementSettings.Of(l.Members, team: l.Team.Trim()) }, teams, owner)[0];
                // its crew stays while it waits for a load: of one team, there must be members for both
                var crew = spec.Resources ?? stationUse;
                var needed = new List<ResourceRequirement>();
                if (crew != null) foreach (var r in crew.Requirements) if ((r.Team ?? crew.Dispatcher) == req.Team) needed.Add(r);
                if (crew != null && crew.Requirements.Count == 0 && crew.Dispatcher == req.Team) needed.Add(new ResourceRequirement(1));
                needed.Add(req);
                WarnTooFewMembers(owner + (needed.Count > 1 ? " and its own work" : ""), needed, req.Team);

                var own = t.ProcessBy;
                var p = ec.Settings.ProcessBy;
                string priority = !string.IsNullOrWhiteSpace(l.Priority) ? l.Priority : !string.IsNullOrWhiteSpace(own?.Priority) ? own.Priority : p?.Priority;
                spec.Loads[k].Resources = new StationResources(req.Team, req)
                {
                    WorkAt = spec.At, HoldFor = spec.Loads[k].Time,
                    Priority = string.IsNullOrWhiteSpace(priority) ? null : PriorityOf(priority, station, "priority:load:" + spec.Id + "/" + k.ToString(CultureInfo.InvariantCulture)),
                    DueTime = DueTimeOf(p?.DueTime, station),
                    Preempt = own?.Preemption ?? p?.Preemption ?? PreemptMode.None,
                    Preemptable = own?.Preemptable ?? p?.Preemptable ?? true,
                };
            }
        }

        /// <summary>The element's transport resources (its <c>transportBy</c>; null when its items are not carried by resources).</summary>
        public static StationResources TransportUse(ElementConfig ec, IReadOnlyDictionary<string, ResourceDispatcher> teams, Element element = null)
        {
            var t = ec.Settings?.TransportBy;
            if (t == null) return null;
            string owner = "Element '" + ec.Name + "'";
            var use = Use(owner, t.Team, Requirements(t.Requirements, teams, owner), t.Priority, "priority:transportBy.priority", teams,
                          element, t.Preemption, t.Preemptable, acquire: null, dueTime: t.DueTime);
            if (use == null) return null;
            use.LoadSize = NumberOf(t.LoadSize, SimuLean.Expressions.ExpressionContext.LoadSize, element);
            use.NotBefore = NumberOf(t.NotBefore, SimuLean.Expressions.ExpressionContext.NotBefore, element);
            return use;
        }

        /// <summary>Refuses a load size known as it is written that no member of the team could carry: the run would stop at its first
        /// load (<see cref="ResourceDispatcher.CheckSize"/>).</summary>
        public static void CheckLoadSize(Element element, ElementConfig ec, StationResources use)
        {
            string text = ec.Settings?.TransportBy?.LoadSize;
            if (!(use.Dispatcher.Capacity > 0) || string.IsNullOrWhiteSpace(text)) return;
            double? size = SimuLean.Expressions.Expression.Parse(text, SimuLean.Expressions.ExpressionContext.LoadSize).ConstantNumber;
            int members = 0;
            foreach (var r in use.Requirements) members += Math.Max(1, r.Count);
            double most = use.Dispatcher.Capacity * Math.Max(1, members);
            if (size > most * (1 + 1e-9))
                throw new FormatException($"'{element.Name}': its transportBy.loadSize is {text.Trim()}, more than the team '{use.Dispatcher.Name}' carries at a time " +
                                          $"({most.ToString("0.###", CultureInfo.InvariantCulture)}): no load would leave. Raise the team's capacity or lower the size.");
        }

        /// <summary>Says which settings of its transport have no part in the moves that an element makes by itself (a storage's between
        /// its lanes, a milk run's tours).</summary>
        public static void WarnUnusedByOwnMoves(Element element, ElementConfig ec, string moves, SimClock clock)
        {
            var t = ec.Settings?.TransportBy;
            if (t == null) return;
            var unused = new List<string>();
            if (!string.IsNullOrWhiteSpace(t.DueTime)) unused.Add("transportBy.dueTime");
            if (!string.IsNullOrWhiteSpace(t.NotBefore)) unused.Add("transportBy.notBefore");
            if (!string.IsNullOrWhiteSpace(t.LoadSize)) unused.Add("transportBy.loadSize");
            if (unused.Count > 0) clock.Context.Warn($"[SimuLean] '{element.Name}': {string.Join(", ", unused)} not used: they are of the transports from one element to another, not of {moves}.");
        }

        // the move's samplers of an element's transport use (one stream each; the purposes keep the names of the sampler keys they replace)
        private static (IRandomSampler load, IRandomSampler travel, IRandomSampler unload) MoveTimes(ElementConfig ec, SimClock clock)
        {
            var t = ec.Settings?.TransportBy;
            if (t == null) return (null, null, null);
            return (Sampler(t.LoadTime, ec.Name, "transportLoad", clock), Sampler(t.TravelTime, ec.Name, "transportTravel", clock),
                    Sampler(t.UnloadTime, ec.Name, "transportUnload", clock));
        }

        /// <summary>Sets the move times of a transport link from the element's sampler specs (one stream each).</summary>
        public static void ApplyTransportTimes(ResourceTransportLink link, ElementConfig ec, SimClock clock)
            => ApplyTransportTimes(link.Moves, ec, clock);

        /// <summary>The same for the moves of a list holder.</summary>
        public static void ApplyTransportTimes(TransportMoves link, ElementConfig ec, SimClock clock)
        {
            var (load, travel, unload) = MoveTimes(ec, clock);
            var origin = link.Origin;
            if (load != null) link.LoadTime = item => SimuLean.Expressions.Samplers.Sample(load, item, origin);
            if (unload != null) link.UnloadTime = item => SimuLean.Expressions.Samplers.Sample(unload, item, origin);
            if (travel != null) link.TravelTime = (item, dest) => SimuLean.Expressions.Samplers.Sample(travel, item, origin);
            if (load != null) link.ExpectedLoadTime = item => SimuLean.Expressions.Samplers.Expected(load, item, origin);
            if (unload != null) link.ExpectedUnloadTime = item => SimuLean.Expressions.Samplers.Expected(unload, item, origin);
            if (travel != null) link.ExpectedTravelTime = (item, dest) => SimuLean.Expressions.Samplers.Expected(travel, item, origin);
        }

        /// <summary>The load / unload times of a storage's moves from its transport load / unload samplers (one stream each).</summary>
        public static void ApplyStorageMoveTimes(SimuLean.Storage.StorageSystem storage, ElementConfig ec, SimClock clock)
        {
            var (load, _, unload) = MoveTimes(ec, clock);
            storage.MoveLoadTime = load != null ? item => SimuLean.Expressions.Samplers.Sample(load, item, storage) : (Func<Item, double>)null;
            storage.MoveUnloadTime = unload != null ? item => SimuLean.Expressions.Samplers.Sample(unload, item, storage) : (Func<Item, double>)null;
        }

        // a distribution (null = none) with its own stream: owner = the element, purpose as given
        private static IRandomSampler Sampler(SamplerSettings s, string owner, string purpose, SimClock clock)
            => ElementBuildHelpers.SamplerOf(s, clock, owner, purpose, purpose);

        // One use of a team (an element's process / transport, a setup crew, a downtime's repair crew): its team (empty = no
        // use), requirements (already decoded, checked after the team), priority (an expression; its stream keyed by
        // priorityPurpose), preemption and acquisition order. acquire null = a transport use: its requirements must all be of
        // its own team (a joint move gathers one team).
        //
        // The use's team is a switch and the default team. Empty, with requirements that name their own teams,
        // the use is active (its first requirement's team stands for it); a requirement without a team then has none to
        // take its members from — a build error that says what to set (it was silently ignored: no resources at all).
        private static StationResources Use(string owner, string team, List<ResourceRequirement> reqs, string priority, string priorityPurpose,
                                            IReadOnlyDictionary<string, ResourceDispatcher> teams, Element element,
                                            PreemptMode preempt, bool preemptable, AcquireOrder? acquire, string dueTime = null)
        {
            ResourceDispatcher d;
            if (string.IsNullOrWhiteSpace(team))
            {
                if (reqs == null || reqs.Count == 0) return null;
                string group = UseGroup(priorityPurpose);
                int missing = reqs.FindIndex(r => r.Team == null);
                if (missing >= 0)
                    throw new FormatException(owner + ": " + group + ".requirements[" + missing.ToString(CultureInfo.InvariantCulture) +
                                              "] names no team and " + group + ".team is empty: set " + group + ".team (the team of every " +
                                              "requirement without one) or the requirement's team.");
                d = reqs[0].Team;
            }
            else if (!teams.TryGetValue(team, out d))
                throw new ArgumentException(owner + ": resource team '" + team + "' does not exist.");
            if (acquire == null)
                foreach (var r in reqs)
                    if (r.Team != null && r.Team != d)
                        throw new FormatException(owner + ": a transport's requirements are all of its own team (a move of several " +
                                                  "carriers gathers members of one team); requirement team '" + r.Team.Name + "' is not '" + d.Name + "'.");
            CheckRequestTerms(owner, reqs, d, element, UseGroup(priorityPurpose) == "transportBy");
            CheckMemberQueries(owner, reqs, d);
            WarnTooFewMembers(owner, reqs, d);
            var use = new StationResources(d, reqs.ToArray());
            if (acquire != null) use.Order = acquire.Value;
            if (!string.IsNullOrWhiteSpace(priority)) use.Priority = PriorityOf(priority, element, priorityPurpose);
            use.PriorityDraws = !string.IsNullOrWhiteSpace(priority) && SimuLean.Expressions.Expression.Parse(priority, SimuLean.Expressions.ExpressionContext.Priority).IsRandom;
            use.DueTime = DueTimeOf(dueTime, element);
            use.Preempt = preempt;
            use.Preemptable = preemptable;
            return use;
        }

        // "priority:processBy.priority" → "processBy" (the use's key group, for messages)
        private static string UseGroup(string priorityPurpose)
        {
            string g = priorityPurpose ?? "";
            if (g.StartsWith("priority:", StringComparison.Ordinal)) g = g.Substring("priority:".Length);
            if (g.EndsWith(".priority", StringComparison.Ordinal)) g = g.Substring(0, g.Length - ".priority".Length);
            return g;
        }

        /// <summary>True when a use is active: its team is set, or one of its requirements names a team.</summary>
        public static bool IsActive(string team, List<RequirementSettings> requirements)
            => !string.IsNullOrWhiteSpace(team) || (requirements != null && requirements.Exists(r => r != null && !string.IsNullOrWhiteSpace(r.Team)));

        /// <summary><c>count#query#label</c> (query = <see cref="ListQuerySpec"/> text).</summary>
        public static string EncodeRequirement(int count, string query, string label)
            => count.ToString(CultureInfo.InvariantCulture) + "#" + (query ?? "") + "#" + (label ?? "");

        /// <summary><c>count#query#label#team</c>: a requirement of another team (its id; empty = the use's team).</summary>
        public static string EncodeRequirement(int count, string query, string label, string team)
            => string.IsNullOrEmpty(team) ? EncodeRequirement(count, query, label) : EncodeRequirement(count, query, label) + "#" + team;

        /// <summary>The acquisition order of a use (empty = AllAtOnce); an unknown one fails the build naming the owner.</summary>
        public static AcquireOrder AcquireOf(IConfigValues parameters, string owner, string key)
        {
            string s = parameters.Get(key, "");
            if (string.IsNullOrWhiteSpace(s)) return AcquireOrder.AllAtOnce;
            if (!Enum.TryParse(s.Trim(), true, out AcquireOrder o) || !Enum.IsDefined(typeof(AcquireOrder), o))
                throw new FormatException($"{owner}: unknown acquisition order '{s}' (AllAtOnce or InOrder).");
            return o;
        }

        /// <summary>A requirement record with its team resolved among <paramref name="teams"/> (a fourth field; an unknown
        /// team fails the build naming <paramref name="owner"/>).</summary>
        /// <summary>An element use's typed requirements (<see cref="RequirementSettings"/>; none = an empty list).</summary>
        public static List<ResourceRequirement> Requirements(List<RequirementSettings> typed,
                                                             IReadOnlyDictionary<string, ResourceDispatcher> teams, string owner)
            => RequirementsOf(typed, teams, owner);

        /// <summary>Typed requirements resolved among <paramref name="teams"/>.</summary>
        public static List<ResourceRequirement> RequirementsOf(List<RequirementSettings> typed, IReadOnlyDictionary<string, ResourceDispatcher> teams, string owner)
        {
            var reqs = new List<ResourceRequirement>();
            foreach (var r in typed ?? new List<RequirementSettings>()) if (r != null) reqs.Add(DecodeRequirement(r, teams, owner));
            return reqs;
        }

        /// <summary>A typed requirement (count &gt;= 1; its query checked against the members' fields of its team).</summary>
        public static ResourceRequirement DecodeRequirement(RequirementSettings r, IReadOnlyDictionary<string, ResourceDispatcher> teams, string owner)
            => DecodeRequirement(EncodeRequirement(r.Count, r.Query, r.Label, r.Team), teams, owner);

        public static ResourceRequirement DecodeRequirement(string rec, IReadOnlyDictionary<string, ResourceDispatcher> teams, string owner)
        {
            var r = DecodeRequirement(rec);
            string[] p = rec.Split('#');
            string team = p.Length > 3 ? p[3].Trim() : "";
            if (team.Length == 0) return r;
            // the id, or the name: a table that a person or a program wrote names the team, and a scene's id is not its name
            ResourceDispatcher d = null;
            if (teams == null || (!teams.TryGetValue(team, out d) && (d = teams.Values.FirstOrDefault(t => t.Name == team)) == null))
                throw new ArgumentException(owner + ": the requirement '" + rec + "' names resource team '" + team + "', which does not exist.");
            string q = rec.Split('#').Length > 1 ? rec.Split('#')[1] : "";
            SplitRequestTerms(ref q);   // what is left reads the members only
            if (!string.IsNullOrWhiteSpace(q))
                ListFields.Check(ListQuerySpec.Decode(q), q, MemberFieldNames(d), ListFields.MemberRoots, false, owner + ", requirement '" + rec + "'");
            var resolved = new ResourceRequirement(r.Count, r.Query, r.Label, d) { QueryText = r.QueryText };
            foreach (var t in r.RequestTerms) resolved.WithRequestTerm(t);
            return resolved;
        }

        public static ResourceRequirement DecodeRequirement(string rec)
        {
            string[] p = rec.Split('#');
            int count;
            if (!int.TryParse(p[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1)
                throw new FormatException("Resource requirement '" + rec + "': expected 'count#query#label' with count >= 1.");
            string q = p.Length > 1 ? p[1] : "";
            string label = p.Length > 2 ? p[2] : null;
            var terms = SplitRequestTerms(ref q);
            var requirement = new ResourceRequirement(count, string.IsNullOrWhiteSpace(q) ? null : ListQuerySpec.Decode(q).ToQuery(),
                                                      string.IsNullOrEmpty(label) ? null : label);
            foreach (var t in terms) requirement.WithRequestTerm(t);
            if (!string.IsNullOrWhiteSpace(q)) requirement.QueryText = q.Trim();
            return requirement;
        }

        // The member conditions of the requirements that take their members from the use's own team, checked against its
        // members' fields as those of another team are when decoded: a field no member has, or an expression ('a || b'),
        // matches no member and the requests would wait for ever with nothing to say why.
        private static void CheckMemberQueries(string owner, List<ResourceRequirement> reqs, ResourceDispatcher d)
        {
            if (reqs == null) return;
            foreach (var r in reqs)
                if (r.Team == null && !string.IsNullOrWhiteSpace(r.QueryText))
                    ListFields.Check(ListQuerySpec.Decode(r.QueryText), r.QueryText, MemberFieldNames(d), ListFields.MemberRoots, false,
                                     owner + ", requirement '" + r.QueryText + "' of team '" + d.Name + "'");
        }

        // Work that asks for more members at a time than its team has never starts, and its items wait for ever. A warning, not
        // an error: the size of a team is a study's factor, and a reaction may change the members' properties.
        private static void WarnTooFewMembers(string owner, List<ResourceRequirement> reqs, ResourceDispatcher d)
        {
            void Warn(ResourceDispatcher team, int needed, int has, string which)
                => d.Clock.Context.Warn($"[SimuLean] {owner}: it needs {needed} member{(needed == 1 ? "" : "s")} of team '{team.Name}'{which} at a time " +
                                        $"and the team has {has}: its work never starts. Ask for fewer or add members.");
            if (reqs == null || reqs.Count == 0) { if (d.Members.Count == 0) Warn(d, 1, 0, ""); return; }
            foreach (var ofTeam in System.Linq.Enumerable.GroupBy(reqs, r => r.Team ?? d))
            {
                int needed = 0;
                foreach (var r in ofTeam) needed += r.Count;
                if (needed > ofTeam.Key.Members.Count) { Warn(ofTeam.Key, needed, ofTeam.Key.Members.Count, ""); continue; }
                foreach (var alike in System.Linq.Enumerable.GroupBy(ofTeam, r => r.QueryText ?? ""))
                {
                    if (string.IsNullOrWhiteSpace(alike.Key)) continue;
                    // a field that changes during the run says nothing now
                    if (System.Linq.Enumerable.Any(ListQuerySpec.Decode(alike.Key).conditions, c => c != null && DowntimeBuilder.IsLive(c.field))) continue;
                    int count = 0;
                    ResourceRequirement first = null;
                    foreach (var r in alike) { count += r.Count; first = first ?? r; }
                    int match = ofTeam.Key.MembersWhere(first.Query).Count;
                    if (count > match) Warn(ofTeam.Key, count, match, $" with '{alike.Key}'");
                }
            }
        }

        // A term whose member field no member has never holds (its moves would wait for ever), a lane term where no move has a
        // lane never applies, and a lane field the storage's lanes do not have never holds: each an error at build.
        private static void CheckRequestTerms(string owner, List<ResourceRequirement> reqs, ResourceDispatcher d, Element element,
                                              bool transport)
        {
            if (reqs == null) return;
            foreach (var r in reqs)
                foreach (var t in r.RequestTerms)
                {
                    var names = MemberFieldNames(r.Team ?? d);
                    if (!names.Contains(t.MemberField))
                        throw new FormatException($"{owner}: the requirement condition '{t}' reads '{t.MemberField}', which no member of team " +
                                                  $"'{(r.Team ?? d).Name}' has (fields: {string.Join(", ", names)}); give its members that property " +
                                                  $"(members[i].properties: {t.MemberField} = …).");
                    if (!t.RequestField.StartsWith("lane.", StringComparison.Ordinal) || element == null) continue;
                    if (!transport || !(element is SimuLean.Storage.StorageSystem storage))
                        throw new FormatException($"{owner}: the requirement condition '{t}' reads the move's lane, which only a storage's " +
                                                  "moves have (the transportBy of a storage).");
                    string field = t.RequestField.Substring(5);
                    if (!SimuLean.Storage.StorageLane.HasField(storage.Lanes, field))
                        throw new FormatException($"{owner}: the requirement condition '{t}' reads '{field}', which is neither a lane field " +
                                                  $"({string.Join(", ", SimuLean.Storage.StorageLane.Fields)}) nor a property of its lanes.");
                }
        }

        // a condition comparing a member's field with an unquoted rooted field of the request (`level == lane.level`)
        private static readonly System.Text.RegularExpressions.Regex RequestTermPattern =
            new System.Text.RegularExpressions.Regex(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*(==|!=|<=|>=|=|<|>)\s*((?:origin|item|destination|lane)\.[A-Za-z_][A-Za-z0-9_]*)\s*$");

        private static readonly System.Text.RegularExpressions.Regex RootedName =
            new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z0-9_.])(?:origin|item|destination|lane)\.[A-Za-z_]");
        private static readonly System.Text.RegularExpressions.Regex Quoted =
            new System.Text.RegularExpressions.Regex(@"'[^']*'|""[^""]*""");

        /// <summary>The conditions of a requirement's query that read the request (<see cref="RequestTerm"/>), taken out of
        /// <paramref name="query"/>, which keeps the others and its order.</summary>
        internal static List<RequestTerm> SplitRequestTerms(ref string query)
        {
            var terms = new List<RequestTerm>();
            if (string.IsNullOrWhiteSpace(query)) return terms;
            var halves = ListQuerySpec.SplitTop(query, '|');
            var kept = new List<string>();
            foreach (string cond in ListQuerySpec.SplitTop(halves[0], ';'))
            {
                var m = RequestTermPattern.Match(cond);
                if (m.Success && ListQuerySpec.TryParseOp(m.Groups[2].Value, out ListOp op))
                    terms.Add(new RequestTerm(m.Groups[1].Value, op, m.Groups[3].Value));
                else if (cond.Trim().Length > 0)
                {
                    // a rooted name left in a member condition would be compared as literal text: the members never match
                    if (RootedName.IsMatch(Quoted.Replace(cond, "")))
                        throw new FormatException($"Resource requirement condition '{cond.Trim()}': a condition that reads the request is " +
                                                  "one whole condition 'field op root.name' (root origin, item, destination or lane), " +
                                                  "separated from the others by ';' (e.g. 'level == lane.level; aisle == lane.aisle').");
                    kept.Add(cond);
                }
            }
            if (terms.Count == 0) return terms;
            query = string.Join(";", kept) + (halves.Count > 1 ? "|" + string.Join("|", halves.GetRange(1, halves.Count - 1)) : "");
            if (kept.Count == 0 && halves.Count == 1) query = "";
            return terms;
        }
    }
}
