using System.Collections.Generic;
using SimuLean;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Handler for <see cref="StorageSystem"/> → <see cref="SimuLean.Storage.StorageSystem"/>.
    ///
    /// Lanes are extracted through the wrapper's <c>ResolveLanes()</c> (the
    /// same resolution InitializeSim uses), so scene and headless models see
    /// identical lanes. The optional transport binding travels as a
    /// "TransportSystem" connection carrying the home node id.
    /// </summary>
    internal sealed class StorageSystemHandler : ElementHandlerBase
    {
        public override string TypeName => "StorageSystem";

        // its internal moves (relocations, retrievals to its location) use its transport team; its setup and process
        // resources are read as any element's
        internal override bool ConfigureTransport(Element element, ElementConfig config,
            IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams, SimClock clock)
        {
            var storage = (SimuLean.Storage.StorageSystem)element;
            storage.Transport = ResourceBuild.TransportUse(config, teams, element);
            if (storage.Transport != null) ResourceBuild.ApplyStorageMoveTimes(storage, config, clock);
            // a pull of its published stock keeps its carrier in the puller as a direct transport link would
            storage.Release = config.Settings?.TransportBy?.Release ?? SimuLean.Resources.TransportRelease.AtDelivery;
            // a lane without a node uses the storage's location: its moves take the travel to the rack and the
            // load / unload times — none at all without a location, or with no load / unload time either
            if (storage.Transport != null)
            {
                StorageMoveWarning(storage);
                ResourceBuild.WarnUnusedByOwnMoves(storage, config, "a storage's own moves, which go one load at a time", clock);
            }
            if (storage.HasWorkSequence) CheckWorkSequence(storage);
            return true;
        }

        // a work sequence names members of its transport team and lanes of the storage
        private static void CheckWorkSequence(SimuLean.Storage.StorageSystem storage)
        {
            if (storage.Transport == null)
                throw new System.FormatException($"Storage '{storage.Name}': its work sequence is worked by the members of its transport team " +
                                                 "(transportBy): give it one.");
            var members = new List<string>();
            foreach (var m in storage.Transport.Dispatcher.Members) members.Add(m.Name);
            foreach (string member in storage.SequenceMembers)
                if (!members.Contains(member))
                    throw new System.FormatException($"Storage '{storage.Name}': its work sequence names '{member}', which is not a member of " +
                                                     $"team '{storage.Transport.Dispatcher.Name}'." + NameSuggestions.DidYouMean(member, members));
            foreach (var step in storage.WorkSequence)
            {
                if (step.Lane == null) continue;
                var lane = storage.GetLane(step.Lane);
                if (lane == null)
                    throw new System.FormatException($"Storage '{storage.Name}': its work sequence ({step}) names lane '{step.Lane}', which it does not have.");
                // on a rail with zones the list must give each lane to a crane whose zone holds it (else it waits for good)
                string outside = storage.OutsideZone(step.Member, storage.NodeOf(lane), null);
                if (outside != null)
                    throw new System.FormatException($"Storage '{storage.Name}': its work sequence ({step}) takes crane '{step.Member}' to lane " +
                                                     $"'{step.Lane}' ('{outside}'), outside its rail zone (rail.assignByZone): give the step to the " +
                                                     "crane whose zone holds the lane, or widen the zone.");
            }
        }

        // the storages its look-ahead asks for the store loads, by name
        internal override void PrepareWiring(Element element, ElementConfig config, IReadOnlyDictionary<string, Element> created)
        {
            var storage = (SimuLean.Storage.StorageSystem)element;
            storage.LookAheadFrom.Clear();
            var names = config.SettingsAs<StorageSystemSettings>().LookAheadFrom;
            if (names == null) return;
            foreach (string n in names)
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                SimuLean.Storage.StorageSystem source = created.TryGetValue(n.Trim(), out Element byId) ? byId as SimuLean.Storage.StorageSystem : null;
                var known = new List<string>();
                foreach (var e in created.Values)
                    if (e is SimuLean.Storage.StorageSystem st)
                    {
                        known.Add(st.Name);
                        if (source == null && st.Name == n.Trim()) source = st;
                    }
                if (source == null)
                    throw new System.FormatException($"Storage '{config.Name}': lookAheadFrom '{n.Trim()}' is not a storage of the model." +
                                                     NameSuggestions.DidYouMean(n.Trim(), known));
                if (source.HasWorkSequence && source.SequenceLabel != storage.SequenceLabel)
                    throw new System.FormatException($"Storage '{config.Name}': lookAheadFrom '{source.Name}' names its loads by '{source.SequenceLabel}', " +
                                                     $"this one by '{storage.SequenceLabel}': use one sequence label.");
                source.SequenceLabel = storage.SequenceLabel;   // its stock is found by the same id
                storage.LookAheadFrom.Add(source);
            }
        }

        // its own retrieval carries an item pushed to a list to the puller
        internal override bool ListPushesByTransport => false;

        // with a work sequence its member puts each retrieved load down on the buffer that rides on it, and with reserveExit
        // on the element its routing reserved (a level's out-buffer): a plain link hands it over there (its team does not
        // carry it again)
        internal override bool OutputByTransport(ElementConfig config)
            => string.IsNullOrWhiteSpace(config.SettingsAs<StorageSystemSettings>().WorkSequence) && config.Settings?.ReserveExit != true;

        // its I/O nodes are locations of the model; lane distances (scores) follow the network's routes and nodes
        internal override void Place(Element element, ElementConfig config, ModelSpace space)
        {
            var storage = (SimuLean.Storage.StorageSystem)element;
            foreach (var io in storage.IoNodes)
                if (!space.IsLocation(io.Node))
                    throw new System.FormatException($"Storage '{config.Name}': I/O node '{io.Node}' is neither a network node nor in a travel matrix.");
            var net = space.Network;
            if (storage.LanePoints) AddLanePoints(storage, config, net);
            if (net == null) return;
            var travel = new[] { SimuLean.Transport.TrackType.TravelPath };
            storage.NodeDistance = (a, b) => net.GetNode(a) == null || net.GetNode(b) == null ? double.PositiveInfinity : net.GetDistance(a, b, travel);
            storage.NodePoint = id => net.GetNode(id) is SimuLean.Transport.TransportNode n
                ? new SimuLean.Storage.Coordinate(n.X, n.Y, n.Z) : (SimuLean.Storage.Coordinate?)null;
        }

        // every lane without a node: a point of the model at the lane's position (no tracks; the travel by axes or in straight
        // lines reads its coordinates), its node from now on
        private static void AddLanePoints(SimuLean.Storage.StorageSystem storage, ElementConfig config, SimuLean.Transport.TransportNetwork net)
        {
            if (net == null)
                throw new System.FormatException($"Storage '{config.Name}': lanePoints adds a point per lane to the model's network, but the model has " +
                                                 "none: give it at least one Transport Node (the team's home).");
            foreach (var lane in storage.Lanes)
            {
                if (lane.NodeId != null) continue;
                string id = storage.LanePointId(lane);
                if (net.GetNode(id) != null)
                    throw new System.FormatException($"Storage '{config.Name}': the point '{id}' of lane '{lane.LaneId}' is already a node of the model.");
                net.AddNode(id, lane.Coordinate.X, lane.Coordinate.Y, lane.Coordinate.Z);
                lane.NodeId = id;
            }
        }

        // a storage whose moves by its team would take no time: lanes without a node and no location;
        // or lanes at the storage's location (their own node, or none) with no load / unload time — a move then takes only
        // the team's travel to the rack, none while a member waits there
        private static void StorageMoveWarning(SimuLean.Storage.StorageSystem storage)
        {
            int noNode = 0, atLocation = 0;
            foreach (var l in storage.Lanes)
            {
                if (l.NodeId == null) noNode++;
                if (storage.Location != null && storage.NodeOf(l) == storage.Location) atLocation++;
            }
            if (storage.Location == null)
            {
                if (noNode > 0)
                    SimLog.Warning($"[SimuLean] Storage '{storage.Name}': {noNode} of its {storage.Lanes.Count} lane(s) have no node and the storage " +
                                   "has no location node: their moves by the transport team are instantaneous. Give the storage a location " +
                                   "(a Transport Node) or each lane a node (lanes[i].node).");
                return;
            }
            if (atLocation == 0) return;
            bool handling = storage.MoveLoadTime != null || storage.MoveUnloadTime != null;
            foreach (var m in storage.Transport.Dispatcher.Members) handling |= m.LoadTime > 0 || m.UnloadTime > 0;
            if (!handling)
                SimLog.Warning($"[SimuLean] Storage '{storage.Name}': {atLocation} of its {storage.Lanes.Count} lane(s) are at the storage's " +
                               $"location '{storage.Location}' (their node, or none) and no load / unload time is set: a move takes only the " +
                               "team's travel to the rack, none while a member waits there. Give the lanes nodes of their own " +
                               "(lanes[i].node) or the moves a load / unload time (transportBy.loadTime, the members' load time). " +
                               "If instantaneous handling is intended, set transportBy.loadTime = 0 explicitly (with transportBy.overrideLoadTimes; " +
                               "simulean_set turns it on): an explicit time, even 0, silences this warning.");
        }



        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
            => TransportStorageBuilders.BuildStorageSystem(config, clock, vElement);
    }
}
