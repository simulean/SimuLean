using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Serialization;

namespace SimuLean.Unity
{
    /// <summary>
    /// A resource team's config for the engine (<see cref="ResourceTeamConfig"/>): the scene's team read as the headless
    /// model needs it. The travel decisions are <see cref="ExtractionRules"/>' (tested headless); this class reads the
    /// component and the scene objects it points at.
    /// </summary>
    public static class UnityResourceTeamExtractor
    {
        /// <summary>The team for the headless model (<paramref name="id"/> = unique id the elements refer to).</summary>
        /// <param name="sceneRun">True for a run in the scene: Unity physics times the moves (external travel); false
        /// (headless): the calibration of the measured times.</param>
        public static ResourceTeamConfig Extract(UnityResourceTeam team, string id, string matrixId = null, string gridId = null, bool sceneRun = false)
        {
            var travel = team.travel;
            var tc = new ResourceTeamConfig
            {
                Id = id, Name = team.TeamName,
                RequestOrder = !string.IsNullOrWhiteSpace(team.requestOrderName) ? team.requestOrderName.Trim() : OrderSpec(team.requestOrder),
                ResourceOrder = !string.IsNullOrWhiteSpace(team.resourceOrderName) ? team.resourceOrderName.Trim() : OrderSpec(team.resourceOrder),
                NamedOrders = NamedOrders(team.namedOrders),
                Rule = RuleParameterValue.Merge(null, team.ruleParameters),
                Travel = ExtractionRules.EngineTravel(travel), Speed = team.speed, SpeedLoaded = team.speedLoaded,
                HomeNode = ExtractionRules.HomeNode(travel, team.homeNode != null ? team.homeNode.NodeId : null, id),
                ReturnHome = travel != TeamTravel.Abstract && team.returnHome,
                Matrix = ExtractionRules.UsesMatrix(travel, team.physicsEstimate) ? matrixId : null,
                WalkGrid = ExtractionRules.UsesWalkGrid(travel, team.physicsEstimate) ? gridId : null,
                Traffic = travel == TeamTravel.Network && team.traffic,
                TrafficDeadlocks = team.trafficDeadlocks, TurnTime = team.turnTime,
                Bidirectional = travel == TeamTravel.Network && team.bidirectional,
                VehicleLength = travel == TeamTravel.Network ? team.vehicleLength : 0,
                VehicleGap = travel == TeamTravel.Network ? team.vehicleGap : 0,
                RerouteAtCrossings = travel == TeamTravel.Network && team.rerouteAtCrossings,
                RerouteRetry = travel == TeamTravel.Network ? team.rerouteRetry : 0,
                AxisSpeed = new double[] { team.axisSpeed.x, team.axisSpeed.y, team.axisSpeed.z },
                AxisAccel = new double[] { team.axisAccel.x, team.axisAccel.y, team.axisAccel.z },
                AxesSequential = team.axesSequential,
                Units = team.units,
                JobOnMemberStop = team.jobOnMemberStop,
                Assignment = team.assignment,
                BatchPeriod = team.assignment == SimuLean.Resources.AssignmentMode.Batch ? team.batchPeriod : 0,
                AssignmentRule = team.assignment == SimuLean.Resources.AssignmentMode.Batch && !string.IsNullOrWhiteSpace(team.assignmentRule)
                    ? team.assignmentRule.Trim() : "",
                ParkingNodes = OnNodes(travel) ? ParkingNodes(team.parkingNodes) : null,
                ParkWhenIdle = OnNodes(travel) && team.parkWhenIdle,
                ApproachBeforeStart = travel != TeamTravel.Abstract && team.approachBeforeStart,
                FollowRiders = travel != TeamTravel.Abstract && team.followRiders,
                Energy = team.useEnergy ? Energy(team.energy, OnNodes(travel)) : null,
            };
            if (travel == TeamTravel.UnityPhysics && sceneRun)
            {
                tc.Travel = TravelKind.External;
                tc.CalibrationBase = ExtractionRules.EstimateTravel(team.physicsEstimate);
            }
            else if (travel == TeamTravel.UnityPhysics)
            {
                // Unity decides the times: headless runs need the measured times, fitted.
                if (team.calibration == null || team.calibration.IsEmpty)
                    throw new SceneNotHeadlessException(
                        $"Resource team '{team.TeamName}' moves with Unity physics and has no calibration: it cannot run headless. " +
                        "Run the scene, then use Travel Calibration ▸ Fit from this run.");
                team.calibration.ApplyTo(tc, ExtractionRules.EstimateTravel(team.physicsEstimate));
            }
            if (team.useTurnaround && team.turnaround != null) tc.Turnaround = team.turnaround.ToSettings();
            if (team.useRail && team.rail != null)
            {
                var r = team.rail;
                tc.Rail = new RailSettings { Axis = r.axis, Gap = r.gap, AssignByZone = r.assignByZone, StartInZone = r.startInZone, Crossings = ParkingNodes(r.crossings), Legs = Numbers(r.legs),
                                             LaneKey = string.IsNullOrWhiteSpace(r.laneKey) ? null : r.laneKey.Trim() };
                if (r.to > r.from) { tc.Rail.From = RailOrigin(team) + r.from; tc.Rail.To = RailOrigin(team) + r.to; }
            }
            for (int i = 0; i < team.members.Count; i++)
            {
                var m = team.members[i];
                var mc = new ResourceMemberConfig
                {
                    Name = ExtractionRules.MemberName(m?.name, team.TeamName, i),
                    LoadTime = m?.loadTime ?? 0, UnloadTime = m?.unloadTime ?? 0,
                    HomeNode = ExtractionRules.MemberHomes(travel) && m?.homeNode != null ? m.homeNode.NodeId : null,
                    VehicleLength = travel == TeamTravel.Network && m != null ? m.vehicleLength : 0,
                    Legs = tc.Rail != null ? Numbers(m?.legs) : null,
                };
                if (tc.Rail != null && m != null && m.zoneTo > m.zoneFrom)
                {
                    mc.ZoneFrom = RailOrigin(team) + m.zoneFrom;
                    mc.ZoneTo = RailOrigin(team) + m.zoneTo;
                }
                if (m?.properties != null)   // name = expression records (LabelAssignments)
                    foreach (var l in m.properties)
                        if (!string.IsNullOrWhiteSpace(l)) mc.Properties.Add(l.Trim());
                tc.Members.Add(mc);
            }
            return tc;
        }

        // where the team stands along its rail's axis: the rail's and the zones' positions are measured from there
        private static double RailOrigin(UnityResourceTeam team)
        {
            var p = team.transform.position;
            return team.rail.axis == SimuLean.Resources.RailAxis.X ? p.x : team.rail.axis == SimuLean.Resources.RailAxis.Y ? p.y : p.z;
        }

        // a list of numbers as the engine reads it (null: none)
        private static double[] Numbers(float[] values)
        {
            if (values == null || values.Length == 0) return null;
            var d = new double[values.Length];
            for (int i = 0; i < values.Length; i++) d[i] = values[i];
            return d;
        }

        // the travels whose members go between transport nodes (their homes and parking places are nodes)
        private static bool OnNodes(TeamTravel travel) => travel == TeamTravel.Network || travel == TeamTravel.Straight;

        private static List<string> ParkingNodes(List<UnityTransportNode> nodes)
        {
            if (nodes == null || nodes.Count == 0) return null;
            var ids = new List<string>();
            foreach (var n in nodes) if (n != null) ids.Add(n.NodeId);
            return ids.Count > 0 ? ids : null;
        }

        // The energy group as the engine reads it (chargers: node ids, only for a team on nodes).
        private static EnergySettings Energy(TeamEnergySpec e, bool onNodes)
        {
            e = e ?? new TeamEnergySpec();
            return new EnergySettings
            {
                Capacity = e.capacity, Initial = e.initial,
                UsePerDistanceEmpty = e.usePerDistanceEmpty, UsePerDistanceLoaded = e.usePerDistanceLoaded,
                UsePerHourIdle = e.usePerHourIdle, UsePerHourBusy = e.usePerHourBusy, ChargeRate = e.chargeRate,
                ChargeBelow = e.chargeBelow, ChargeTo = e.chargeTo, OpportunityBelow = e.opportunityBelow, ReleaseAbove = e.releaseAbove,
                Chargers = onNodes ? ParkingNodes(e.chargers) : null,
            };
        }

        private static List<NamedOrderSettings> NamedOrders(List<NamedOrder> namedOrders)
        {
            if (namedOrders == null || namedOrders.Count == 0) return null;
            var list = new List<NamedOrderSettings>();
            foreach (var o in namedOrders)
                if (o != null && !string.IsNullOrWhiteSpace(o.name)) list.Add(NamedOrderSettings.Of(o.name.Trim(), (o.query ?? "").Trim()));
            return list;
        }

        // Only the order part is used (filters make no sense for a team's order).
        private static string OrderSpec(ListQuerySpec spec)
            => spec == null || string.IsNullOrEmpty(spec.orderBy) ? "" : new ListQuerySpec { orderBy = spec.orderBy, descending = spec.descending }.Encode();
    }
}
