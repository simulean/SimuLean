using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Ports
{
    /// <summary>
    /// The Ports pack's presets (GameObject → SimuLean → Ports, the window's Presets): the pieces of an automated container
    /// terminal built only from existing elements and settings, with the values of the headless reference model
    /// <c>container_terminal</c> (<see cref="SimuLean.Testing.ReferenceModels.ContainerTerminal"/>, synthetic data) — each
    /// preset reads them from that model, so the scene and the reference model agree. Positions are the reference model's
    /// (metres, +X from the sea to the land, +Z along the quay), measured from each preset's own origin. A preset places its
    /// elements and the points they work at; wiring one preset to another (the ship to its cranes, the platforms to the AGVs,
    /// the blocks to the gate) and the AGVs' network are the scene's. Times are seconds converted to the scene clock's unit.
    /// The pack's 3D models are used when they are in the library, else a stand-in (Goliath crane, SPMT, robot charger).
    /// </summary>
    public static class PortsPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Ports + "/";
        private const string Members = LibraryPresets.Members;

        /// <summary>The pack's own models (library model names, resolved as the library does: <see cref="LibraryModel"/>) and
        /// their library stand-ins.</summary>
        public const string StsCraneModel = "StsCrane", AgvModel = "ContainerAgv", ChargerModel = "ContainerAgvCharger",
                            ShipModel = "ContainerShip", AscModel = "StackingCrane";
        /// <summary>The lifting AGVs' container rack (the Quay kit's) and its socket where a box rests.</summary>
        public const string RackModel = "QuayKit/AgvRack.fbx", RackPlace = "Place";
        public const string StsStandIn = "GoliathCrane.prefab", AgvStandIn = "SPMT.prefab", ChargerStandIn = "RobotCharger/RobotCharger.fbx";

        /// <summary>The quay crane's size (m, the reference pack's values; the model's spec <c>Tools/Blender/specs/StsCrane.json</c>
        /// has the same): the rail gauge, the outreach beyond the sea-side rail and the back-reach beyond the land-side rail.</summary>
        public const float StsRailGauge = 30.5f, StsOutreach = 62f, StsBackreach = 16f;

        /// <summary>The quay crane's trolley travel along its girder, in the crane model's frame (local X, m, from / to): the
        /// origin midway between the rails, the sea on +X — from the back-reach end over the platform, −(gauge / 2 +
        /// back-reach), to the outreach end over the ship, gauge / 2 + outreach. Its boom is raised (degrees about its hinge,
        /// local Z) when the crane has stood idle 10 min.</summary>
        public static readonly Vector2 StsTrolleyRange =
            new Vector2(-(StsRailGauge / 2f + StsBackreach), StsRailGauge / 2f + StsOutreach);
        public const float BoomRaise = 80f, BoomIdleSeconds = 600f, BoomTurnSeconds = 120f;
        public const string BoomPart = "Boom";

        /// <summary>The quay crane's platform: the places of its discharge side (out to the AGVs) and of its load side (in
        /// from them) on the model, and the portal trolley that lifts the boxes between them and the AGVs below.</summary>
        public static readonly string[] PlatformOutSockets = { "BackreachSlot_1", "BackreachSlot_2", "BackreachSlot_3" };
        public static readonly string[] PlatformInSockets = { "BackreachSlot_4", "BackreachSlot_5", "BackreachSlot_6" };
        public const string PortalTrolleyPart = "PortalTrolley";

        /// <summary>The container AGV's lifting deck: the part and its stroke (m) — up while it loads a box, down while it sets
        /// it down (reactions on the team's members).</summary>
        public const string DeckPart = "Deck";
        public const float DeckLift = 0.3f;
        public const string DeckUp = "AGV Deck Up", DeckDown = "AGV Deck Down";

        /// <summary>An ISO container's height (8 ft 6 in): the tier pitch the stacks are drawn with.</summary>
        public const float ContainerHeight = 2.591f;

        /// <summary>Added to a truck lane's point: the reference names the lane's element and its point alike, a scene needs
        /// each name once (copies of a block are renamed by name).</summary>
        public const string BaySuffix = " Bay";

        /// <summary>The children that hold a preset's lanes parent (empty: the lanes are the grids) and its points.</summary>
        public const string LanesChild = "Lanes", PointsChild = "Points";

        // ------------------------------------------------------------------ the presets

        [SimuLeanPresetIcon(Members + StsStandIn)]
        [SimuLeanVariantOf(typeof(UnityStorageSystem))]
        [SimuLeanPresetDescription("Container ship at its berth: a storage of 23 bays of deck and hold stacks (19 / 17 rows, " +
                                   "Lifo of 9), two hatch covers per bay with their apron park lanes, lane points, its bay plan.")]
        [MenuItem(Menu + SimuLeanRoles.Storage + "/Container Ship", false, 10)]
        private static void ShipMenu(MenuCommand cmd) => ContainerShip(cmd, ShipName);

        /// <summary>The ship preset's name (a Quay Sequence placed without a storage as its context goes to the scene's only
        /// storage so named).</summary>
        public const string ShipName = "Container Ship";

        [SimuLeanPresetIcon(Members + StsStandIn)]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Cranes")]
        [SimuLeanPresetDescription("Quay cranes: 6 ship-to-shore cranes on one rail (axes 3.67 / 1.5 / 0.75 m/s, 30 s per " +
                                   "lift), each over its bays with two riding platforms; fixed geometry, boom up when idle.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/STS Cranes", false, 11)]
        private static void StsMenu(MenuCommand cmd) => StsCranes(cmd, "STS Cranes");

        [SimuLeanPresetIcon(Members + StsStandIn)]
        [SimuLeanPresetDescription("Quay sequence: the cranes' work list (deck discharge, covers off, hold discharge and load, " +
                                   "covers on, deck load, lashing) as a table; set on the ship with a look-ahead of 5.")]
        [MenuItem(Menu + SimuLeanRoles.Data + "/Quay Sequence", false, 12)]
        private static void SequenceMenu(MenuCommand cmd) => QuaySequence(cmd, "Quay Sequence");

        [SimuLeanPresetIcon(Members + AgvStandIn)]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Container AGVs: 16 lifting AGVs on the network under traffic (Avoid), 5 / 4 m/s, nearest " +
                                   "first, 150 kWh batteries, parked when idle; the deck lifts 0.3 m as each box is loaded.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Container AGV Fleet", false, 20)]
        private static void AgvMenu(MenuCommand cmd) => ContainerAgvFleet(cmd, "Container AGV Fleet");

        [SimuLeanPresetIcon(ChargerStandIn)]
        [SimuLeanVariantOf(typeof(UnityTransportNode))]
        [SimuLeanPresetDescription("Container AGV charger: the AGVs' charging point (a node with the charger model); put it under " +
                                   "the network and list it in the fleet's energy.chargers.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Container AGV Charger", false, 21)]
        private static void ChargerMenu(MenuCommand cmd) => ContainerAgvCharger(cmd, "Container AGV Charger");

        [SimuLeanPresetIcon(Members + StsStandIn)]
        [SimuLeanVariantOf(typeof(UnityStorageSystem))]
        [SimuLeanPresetDescription("Yard block: 20 slots × 9 rows of stacks of 4 as a sea half and a land half on one rail, " +
                                   "twin stacking cranes, three sea-side racks, two truck lanes, 65 % full.")]
        [MenuItem(Menu + SimuLeanRoles.Storage + "/ASC Block", false, 30)]
        private static void BlockMenu(MenuCommand cmd) => AscBlock(cmd, "ASC Block");

        [SimuLeanPresetIcon("TruckTrailer/TractorUnit.fbx")]
        [SimuLeanPresetDescription("Truck gate: a pre-gate queue, 4 in-gate lanes (90–360 s), 2 out-gate lanes (30–120 s) " +
                                   "and the truck exit.")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Truck Gate", false, 40)]
        private static void GateMenu(MenuCommand cmd) => TruckGate(cmd, "Truck Gate");

        [SimuLeanPresetIcon("TruckTrailer/TractorUnit.fbx")]
        [SimuLeanPresetDescription("Truck appointments: a day of 1 210 trucks by appointment (peaks of 85 an hour), half " +
                                   "picking up an import, half delivering an export loaded at arrival.")]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Truck Appointments", false, 41)]
        private static void AppointmentsMenu(MenuCommand cmd) => TruckAppointments(cmd, "Truck Appointments");

        // ------------------------------------------------------------------ the reference model

        private static SimulationConfig reference;

        /// <summary>The reference model the presets read their values from (built once per editor session).</summary>
        public static SimulationConfig Reference => reference ?? (reference = SimuLean.Testing.ReferenceModels.ContainerTerminal());

        private static ElementConfig El(string id)
            => Reference.Elements.Find(e => e.Id == id) ?? throw new InvalidOperationException($"container_terminal has no element '{id}'.");

        private static ResourceTeamConfig TeamConfig(string id)
            => Reference.ResourceTeams.Find(t => t.Id == id) ?? throw new InvalidOperationException($"container_terminal has no team '{id}'.");

        private static Vector3 NodeAt(string id)
        {
            var n = Reference.Network.Nodes.Find(x => x.Id == id) ?? throw new InvalidOperationException($"container_terminal has no node '{id}'.");
            return new Vector3((float)n.X, (float)n.Y, (float)n.Z);
        }

        private static DataTableConfig TableConfig(string name)
            => Reference.Tables.Find(t => t.Name == name) ?? throw new InvalidOperationException($"container_terminal has no table '{name}'.");

        private static string Text(ElementConfig e, string path) => e.TryGet(path, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        // ------------------------------------------------------------------ builders (public: tests and agents' recipes)

        /// <summary>
        /// The container ship at its berth: the reference's <c>Ship</c> — 23 bays (12.5 m apart from the stern, the bridge's
        /// 15 m after bay 14) of deck stacks (19 rows, 2.54 m apart, 24 m up) and hold stacks (17 rows, 4 m up), each a Lifo
        /// lane of 9, the two hatch-cover seats of each bay and their park lanes on the apron (one cover each), all as lane
        /// grids with lane points; its location the berth node at its origin. Its bay plan (<c>Ship Bay Plan</c>: 1 500
        /// imports and 46 covers) is a child table, its stock at the start. The cranes that work it (its transport), its work
        /// sequence (<see cref="QuaySequence"/>) and the platforms are the scene's to wire.
        /// </summary>
        public static GameObject ContainerShip(MenuCommand cmd, string name)
        {
            var cfg = El("Ship");
            var s = cfg.SettingsAs<StorageSystemSettings>();
            Vector3 origin = NodeAt(Text(cfg, "location"));
            var go = NewElement<UnityStorageSystem>(cmd, name, out var ship);
            Storage(ship, s, origin);
            ship.location = Node(go.transform, "Ship Berth", origin, origin);
            ship.contentsFrom = Table(go.transform, s.ContentsFrom);
            ModelIfAny(go, ("Container ship", ShipModel));
            Done(go);
            return go;
        }

        /// <summary>
        /// The quay cranes: the reference's team <c>STS</c> — 6 ship-to-shore cranes (Axes travel 3.67 m/s trolley, 1.5 m/s
        /// hoist, 0.75 m/s gantry, one axis after the other; 30 s to lift or set down a box) on one rail along the quay (Z, a
        /// 25 m gap, from 20 to 400 m), each with its home and its zone of 3–5 bays. Under each crane its two platforms riding
        /// on it (<c>ridesOn</c>, a place per bay of its zone): <i>Out</i> (3 boxes discharged, to the AGVs: the fullest
        /// platform first, waits for the best) and <i>In</i> (5 boxes loaded from the AGVs: only its crane's), drawn on the
        /// model's platform places (<see cref="PlatformOutSockets"/>, <see cref="PlatformInSockets"/>), the boxes lifted
        /// between them and the AGVs by the <see cref="PortalTrolleyPart"/> over the AGVs' unload / load time. The view keeps the
        /// crane's modelled size (<see cref="CraneViewOptions.fixedGeometry"/>), its trolley over −31.25 … 77.25 m (sea on +X), the boom raised
        /// after 10 minutes idle. Origin: the quay at z 0, on the cranes' home line.
        /// </summary>
        public static GameObject StsCranes(MenuCommand cmd, string name)
        {
            var tc = TeamConfig("STS");
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            var team = go.AddComponent<UnityResourceTeam>();
            Vector3 origin = NodeAt(tc.Members[0].HomeNode);
            origin.z = 0f;
            Axes(team, tc);
            team.memberPrefab = Prefab(StsCraneModel, Members + StsStandIn);
            team.craneView = new CraneViewOptions
            {
                fixedGeometry = true, followRail = true, trolleyRange = StsTrolleyRange, idlePart = BoomPart, idleRotation = new Vector3(0f, 0f, BoomRaise),
                idleAfter = Seconds(BoomIdleSeconds), idleTurnTime = Seconds(BoomTurnSeconds),
            };
            RailOf(team, tc, origin);
            var points = Child(go.transform, PointsChild);
            for (int k = 0; k < tc.Members.Count; k++)
            {
                var m = tc.Members[k];
                var spec = Member(m, origin, team.rail.axis);
                spec.homeNode = Node(points, m.HomeNode.Replace("home:", "") + " Home", NodeAt(m.HomeNode), origin);
                team.members.Add(spec);
                // its platforms, riding on it: a place per bay of its zone (the hand-over nodes under its back-reach)
                foreach (string side in new[] { " Platform Out", " Platform In" })
                {
                    var pc = El(m.Name + side);
                    var qs = pc.SettingsAs<QueueSettings>();
                    var pgo = new GameObject(m.Name + side);
                    pgo.transform.SetParent(go.transform, false);
                    var q = LibraryPresets.AddElement<UnityQueue>(pgo);
                    q.capacity = qs.Capacity;
                    q.ridesOn = qs.RidesOn;
                    q.offerOrder = qs.OfferOrder;
                    q.layoutMode = QueueLayoutMode.Line;
                    // drawn on the platform's places, the boxes lifted to / from the AGVs by the portal trolley
                    bool discharge = side == " Platform Out";
                    q.rideSockets = new List<string>(discharge ? PlatformOutSockets : PlatformInSockets);
                    q.rideHandOver = discharge ? RideHandOver.PickUp : RideHandOver.SetDown;
                    q.rideLifter = PortalTrolleyPart;
                    foreach (string node in qs.RideNodes) q.rideNodes.Add(Node(points, node, NodeAt(node), origin, reuse: true));
                    pgo.transform.localPosition = q.rideNodes[0].transform.localPosition;
                    Strategies(q, pc);
                }
            }
            Done(go);
            return go;
        }

        /// <summary>
        /// The quay sequence: the cranes' work list as a table (<c>Stowage Plan</c>, the reference's synthetic call: per bay
        /// deck discharge, covers off, hold discharge, hold load, covers on, deck load and a 60 s lashing pause; columns
        /// seq, member, kind, id, lane, time). Placed with a storage as the menu's context (or with the scene's only
        /// <see cref="ShipName"/>), it becomes that storage's work sequence with the reference's look-ahead (5 load boxes) and dual
        /// cycling (off).
        /// </summary>
        public static GameObject QuaySequence(MenuCommand cmd, string name)
        {
            var s = El("Ship").SettingsAs<StorageSystemSettings>();
            var ship = (cmd?.context as GameObject)?.GetComponent<UnityStorageSystem>();
            var go = new GameObject(name);
            // beside a storage given as the context, never under it (a storage's children may be its lanes)
            GameObjectUtility.SetParentAndAlign(go, ship != null ? ship.transform.parent?.gameObject : cmd?.context as GameObject);
            var table = go.AddComponent<UnityDataTable>();
            Fill(table, TableConfig(s.WorkSequence));
            if (ship == null)
            {
                var ships = UnityCompat.FindAll<UnityStorageSystem>(true).Where(x => x != null && x.name.StartsWith(ShipName, StringComparison.Ordinal)).ToList();
                if (ships.Count == 1) ship = ships[0];
            }
            if (ship != null)
            {
                Undo.RecordObject(ship, "Quay sequence");
                ship.workSequence = table.TableName;
                ship.sequenceLabel = s.SequenceLabel;
                ship.dualCycle = s.DualCycle;
                ship.lookAhead = s.LookAhead;
            }
            Done(go);
            return go;
        }

        /// <summary>
        /// The container AGVs, from the Core AGV Fleet: the reference's team <c>AGV</c> — 16 lifting AGVs on the transport
        /// network under traffic with Avoid, 5 m/s empty and 4 m/s loaded, 5 s per quarter turn, 30 s to lift or set down a
        /// box, the nearest free vehicle first (resource first, <c>|distance</c>), parked when idle, batteries of 150 kWh (2 kW
        /// idle, 15 kW busy, 200 kW chargers; charge below 30 % to 80 %, opportunity below 50 %, released above 40 %). Two
        /// view-only reactions on the team's members lift the <see cref="DeckPart"/> <see cref="DeckLift"/> m while a box is
        /// loaded and lower it while it is set down. The parking spurs and chargers are nodes of the scene's network: list
        /// them in its parking nodes and <c>energy.chargers</c>.
        /// </summary>
        public static GameObject ContainerAgvFleet(MenuCommand cmd, string name)
        {
            var tc = TeamConfig("AGV");
            var go = LibraryPresets.Team(cmd, name, "agv");
            var team = go.GetComponent<UnityResourceTeam>();
            team.memberPrefab = Prefab(AgvModel, Members + AgvStandIn);
            team.travel = TeamTravel.Network;
            team.units = ResourceUnits.Physical;
            team.speed = (float)tc.Speed;
            team.speedLoaded = (float)tc.SpeedLoaded;
            team.turnTime = (float)tc.TurnTime;
            team.bidirectional = tc.Bidirectional;   // backs out of a rack bay, never turning round under it
            team.traffic = tc.Traffic;
            team.trafficDeadlocks = tc.TrafficDeadlocks;
            team.assignment = tc.Assignment;
            team.resourceOrderName = tc.ResourceOrder;
            team.parkWhenIdle = tc.ParkWhenIdle;
            team.returnHome = tc.ReturnHome;
            var e = tc.Energy;
            team.useEnergy = e != null;
            if (e != null)
                team.energy = new TeamEnergySpec
                {
                    capacity = (float)e.Capacity, initial = (float)e.Initial, usePerHourIdle = (float)e.UsePerHourIdle,
                    usePerHourBusy = (float)e.UsePerHourBusy, chargeRate = (float)e.ChargeRate, chargeBelow = (float)e.ChargeBelow,
                    chargeTo = (float)e.ChargeTo, opportunityBelow = (float)e.OpportunityBelow, releaseAbove = (float)e.ReleaseAbove,
                    usePerDistanceEmpty = (float)e.UsePerDistanceEmpty, usePerDistanceLoaded = (float)e.UsePerDistanceLoaded,
                };
            team.members.Clear();
            foreach (var m in tc.Members)
                team.members.Add(new ResourceMemberSpec { name = m.Name, loadTime = (float)m.LoadTime, unloadTime = (float)m.UnloadTime });
            DeckReactions(team);
            Selection.activeObject = go;
            return go;
        }

        /// <summary>The deck reactions of a lifting-AGV team (view only, children of the team): on <c>Loading</c> the deck goes
        /// up <see cref="DeckLift"/> m over the load's time, on <c>Unloading</c> back to its rest over the unload's.</summary>
        public static void DeckReactions(UnityResourceTeam team)
        {
            UnityReaction Make(string what, SimuLean.Signals.SignalKind signal, UnityReaction.ActionSpec action)
            {
                var go = new GameObject(FreeName(what, UnityCompat.FindAll<UnityReaction>(true).Where(r => r != null).Select(r => r.gameObject.name)));
                go.transform.SetParent(team.transform, false);
                var r = go.AddComponent<UnityReaction>();
                r.sourceTeam = team;
                r.signal = signal;
                r.actions = new List<UnityReaction.ActionSpec> { action };
                return r;
            }
            Make(DeckUp, SimuLean.Signals.SignalKind.Loading, new UnityReaction.ActionSpec
            {
                kind = SimuLean.Signals.ReactionActionKind.AnimatePart, part = DeckPart, motion = SimuLean.Signals.VisualMotion.Translate,
                amount = DeckLift, axis = SimuLean.Signals.VisualAxis.Y, durationMode = SimuLean.Signals.VisualDuration.Fraction, duration = 1,
            });
            Make(DeckDown, SimuLean.Signals.SignalKind.Unloading, new UnityReaction.ActionSpec
            {
                kind = SimuLean.Signals.ReactionActionKind.AnimatePart, part = DeckPart, motion = SimuLean.Signals.VisualMotion.ToPlace,
                place = SimuLean.Signals.VisualAction.RestPlace, durationMode = SimuLean.Signals.VisualDuration.Fraction, duration = 1,
            });
        }

        /// <summary>A container AGV charger: a Transport Node (the AGV's charging point) with the charger model, its dock on the
        /// node. The charge rate is the fleet's (<c>energy.chargeRate</c>).</summary>
        public static GameObject ContainerAgvCharger(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            go.AddComponent<UnityTransportNode>();
            var asset = LibraryModel(ChargerModel) ?? LibraryModels.LoadOrWarn(ChargerStandIn, "ports presets");
            if (asset != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                model.transform.SetParent(go.transform, false);
                var dock = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "DockSocket");
                if (dock != null)
                {
                    Vector3 offset = go.transform.InverseTransformPoint(dock.position);
                    model.transform.localPosition = new Vector3(-offset.x, 0f, -offset.z);
                }
            }
            Done(go);
            return go;
        }

        /// <summary>
        /// A yard block, the reference's <c>Block 01</c>: 20 slots (12.5 m) × 9 rows (2.54 m) of Lifo stacks of 4 as two
        /// storages on one rail — the sea half (8 slots: the call's exports at the start and its imports as they come; an
        /// import on an empty stack or one of imports) and the land half (12 slots: the boxes the trucks pick up and deliver, a
        /// truck taking its own box; its stock published to a list) — each 65 % full from its child stock table. Their twin
        /// stacking cranes (team <c>ASC</c>, a child: Axes 3.33 / 1.0 / 1.5 m/s, 30 s a lift, the nearest first, on a rail
        /// along X with a 29 m gap, the sea crane's zone over the sea half, the land crane's over the land half). Three
        /// sea-side racks (an In place for the AGVs' imports of this block, an Out place for its exports) and the land side's
        /// two truck lanes (a pickup combiner pulling an import from the stock list, a delivery separator unpacking an export
        /// into the land half, 300–1 200 s in the lane) with their roads from the gate (backing into the lane) and to the gate;
        /// the box is drawn on the truck's chassis in both lanes (set down on it, lifted off it) and keeps the heading the
        /// cranes lifted it with (along the block: lay the lanes along it).
        /// Each block a sea half and a land half on one rail: a storage either publishes its stock or delivers by connection,
        /// not both. Origin: the sea end of the cranes' rail, on the block's centre line. The racks' AGVs and the roads' gate
        /// are the scene's to wire.
        /// </summary>
        public static GameObject AscBlock(MenuCommand cmd, string name)
        {
            const string Block = "Block 01", Asc = "ASC 01";
            var tc = TeamConfig(Asc);
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            Vector3 origin = NodeAt("home:" + Asc + " Sea");
            origin.x = (float)tc.Rail.From;
            var points = Child(root.transform, PointsChild);

            // the twin stacking cranes, on one rail
            var teamGo = new GameObject(Asc);
            teamGo.transform.SetParent(root.transform, false);
            teamGo.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);   // the cranes' runways (local Z) along the rail (X)
            var team = teamGo.AddComponent<UnityResourceTeam>();
            Axes(team, tc);
            team.resourceOrderName = tc.ResourceOrder;
            team.memberPrefab = Prefab(AscModel, Members + StsStandIn);
            // modelled to size, across the block; a box keeps the heading it had in the stack (along the block) on a truck
            team.craneView = new CraneViewOptions { fixedGeometry = true, followRail = true, loadKeepsHeading = true };
            RailOf(team, tc, origin);
            foreach (var m in tc.Members)
            {
                var spec = Member(m, origin, team.rail.axis);
                spec.homeNode = Node(points, m.Name + " Home", NodeAt(m.HomeNode), origin);
                team.members.Add(spec);
            }

            // the two halves
            var halves = new Dictionary<string, UnityStorageSystem>();
            foreach (string half in new[] { Block + " Sea", Block + " Land" })
            {
                var cfg = El(half);
                var s = cfg.SettingsAs<StorageSystemSettings>();
                var go = new GameObject(half);
                go.transform.SetParent(root.transform, false);
                var store = LibraryPresets.AddElement<UnityStorageSystem>(go);
                Storage(store, s, origin);
                store.location = Node(points, Text(cfg, "location"), NodeAt(Text(cfg, "location")), origin);
                store.transportBy.team = team;
                store.contentsFrom = Table(go.transform, s.ContentsFrom);
                halves[half] = store;
            }
            var land = halves[Block + " Land"];
            var listGo = new GameObject(Block + " Land Stock");
            listGo.transform.SetParent(root.transform, false);
            var stock = listGo.AddComponent<UnitySimList>();
            land.sendTo = SElement.SendMode.List;
            land.pushToList = stock;

            // the sea-side racks: each an In bay (the AGVs' imports of this block) and an Out bay (its exports to the AGVs) side
            // by side, each with its own arms (a rack model) and its own point
            for (int i = 1; i <= 3; i++)
            {
                string rack = "Rack 01." + i.ToString(CultureInfo.InvariantCulture);
                foreach (bool input in new[] { true, false })
                {
                    var cfg = El(rack + (input ? " In" : " Out"));
                    string node = Text(cfg, "location");
                    var at = Node(points, node, NodeAt(node), origin);
                    // the rack's arms, along the spur (the model's length, local Z, on the block's X): its box rests on them
                    Transform place = null;
                    var rackAsset = LibraryModels.LoadOrWarn(RackModel, "ports presets");
                    if (rackAsset != null)
                    {
                        var model = (GameObject)PrefabUtility.InstantiatePrefab(rackAsset);
                        model.name = node + " Model";
                        model.transform.SetParent(root.transform, false);
                        model.transform.localPosition = at.transform.localPosition;
                        model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                        place = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == RackPlace);
                    }
                    var q = Queue(root.transform, cfg, at);
                    q.itemPosition = place;
                    if (input)
                    {
                        q.transportBy.team = team;
                        q.nextElements.Add(halves[Block + " Sea"]);
                    }
                    else halves[Block + " Sea"].nextElements.Add(q);
                }
            }

            // the truck lanes and their roads
            Delay(root.transform, El("Road 01 Pickup"), out var roadPickup);
            Delay(root.transform, El("Road 01 Delivery"), out var roadDelivery);
            Delay(root.transform, El("Road 01 Out"), out var roadOut);
            // two trucks side by side, each a combiner of its own at its own place: the crane sets each box on its own truck
            foreach (string id in new[] { "Lane 01 Pickup", "Lane 01 Pickup 2" })
            {
                var pc = El(id);
                var cs = pc.SettingsAs<CombinerSettings>();
                var pickup = NewChild<UnityCombiner>(root.transform, pc.Id);
                pickup.requirements = (int[])cs.Requirements.Clone();
                pickup.batchMode = cs.BatchMode;
                pickup.capacity = cs.Capacity;
                pickup.delayStrategy = Sampler(cs.DelayStrategy);
                pickup.location = Node(points, Text(pc, "location") + BaySuffix, NodeAt(Text(pc, "location")), origin);
                // the box set down by the stacking crane straight onto the truck's chassis (its LoadSocket), where it stays
                pickup.componentLayout = UnityCombiner.ComponentLayout.OnLoad;
                pickup.visualMode = UnityCombiner.VisualMode.Attach;
                pickup.transform.localPosition = pickup.location.transform.localPosition;
                pickup.inputOrder = new List<SElement> { roadPickup };
                var pull = Reference.Connections.First(c => c.TargetId == pc.Id && c.ConnectionType == "PullFromList");
                pickup.listInputs.Add(new UnityCombiner.ListInput
                {
                    input = pull.Input ?? 1, list = stock, query = SimuLean.Collections.ListQuerySpec.Decode(pull.Query),
                });
                roadPickup.nextElements.Add(pickup);
                pickup.nextElements.Add(roadOut);
            }
            var dc = El("Lane 01 Delivery");
            var ds = dc.SettingsAs<SeparatorSettings>();
            var delivery = NewChild<UnitySeparator>(root.transform, dc.Id);
            delivery.capacity = ds.Capacity;
            delivery.useProcessTime = ds.ProcessTime != null;
            if (ds.ProcessTime != null) delivery.processTime = Sampler(ds.ProcessTime);
            delivery.location = Node(points, Text(dc, "location") + BaySuffix, NodeAt(Text(dc, "location")), origin);
            // two trucks side by side across the lane, each keeping its place: the crane lifts each box off its own truck
            delivery.slotNodes.Clear();
            delivery.slotNodes.Add(delivery.location);
            var places = ds.SlotNodes ?? new List<string>();
            for (int k = 1; k < places.Count; k++)
                delivery.slotNodes.Add(Node(points, Text(dc, "location") + BaySuffix + " " + (k + 1).ToString(CultureInfo.InvariantCulture),
                                            NodeAt(places[k]), origin));
            if (places.Count > 1) delivery.slotStep = NodeAt(places[1]) - NodeAt(places[0]);
            delivery.transform.localPosition = delivery.location.transform.localPosition;
            delivery.animateSeparation = false;   // the box stays on the truck's chassis until the stacking crane lifts it
            delivery.transportBy.team = team;
            delivery.emptiesDestination = roadOut;
            delivery.nextElements.Add(land);
            roadDelivery.nextElements.Add(delivery);
            PresetGroup.Mark(root);
            Done(root);
            return root;
        }

        /// <summary>
        /// The truck gate: the reference's pre-gate queue (1 000 trucks outside the terminal: a count, not drawn), the gate
        /// lanes on the access road (two lanes of four trucks by length, the queue the in-gate serves), in-gate (4 lanes: documents, the OCR portal, seal and
        /// damage checks, triangular 90 / 180 / 360 s), out-gate (2 lanes, 30 / 60 / 120 s: the box checked against the order)
        /// and the truck exit, whose time in system is the truck turn. The in-gate sends each truck to its block's road and
        /// the roads out end at the out-gate: the scene's to wire (the blocks' roads).
        /// </summary>
        public static GameObject TruckGate(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            var preCfg = El("Pre-Gate");
            var pre = NewChild<UnityQueue>(root.transform, preCfg.Id);
            pre.capacity = preCfg.SettingsAs<QueueSettings>().Capacity;
            // the trucks outside the terminal: counted, not drawn
            var label = pre.gameObject.AddComponent<UnityElementLabel>();
            label.text = "{n} trucks waiting outside";
            label.hideItems = true;
            // the visible queue on the access road: lanes of trucks by length
            var lanesCfg = El("Gate Lanes");
            var ls = lanesCfg.SettingsAs<LengthLimitedQueueSettings>();
            var lanes = NewChild<UnityLengthLimitedQueue>(root.transform, lanesCfg.Id);
            lanes.laneLengths = ls.LaneLengths.Select(l => (float)l).ToList();
            lanes.defaultItemLength = (float)ls.DefaultItemLength;
            lanes.gap = (float)ls.Gap;
            lanes.laneSpacing = 6f;
            lanes.itemHeight = 0f;
            var inGate = Server(root.transform, El("In-Gate"));
            var outGate = Server(root.transform, El("Out-Gate"));
            var exit = NewChild<UnitySink>(root.transform, El("Truck Exit").Id);
            pre.nextElements.Add(lanes);
            lanes.nextElements.Add(inGate);
            outGate.nextElements.Add(exit);
            PresetGroup.Mark(root);
            Done(root);
            return root;
        }

        /// <summary>
        /// The truck appointments: the reference's day of 1 210 trucks (20 an hour at night, 85 at the peaks, each at a fixed
        /// spread point of its hour; pickups and deliveries in turn, the blocks in rotation) as three sources on schedules
        /// (<c>Pickup Trucks</c>, <c>Delivery Trucks</c>, <c>Delivery Boxes</c>, each with its table; labels <c>kind</c>,
        /// <c>block</c>, a box's <c>id</c>) and the zero-time combiner that loads each delivery truck with its box as it
        /// arrives. The pickup trucks and the loaded delivery trucks go on to the gate's pre-gate: the scene's to wire.
        /// </summary>
        public static GameObject TruckAppointments(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            var sources = new Dictionary<string, UnitySource>();
            foreach (string id in new[] { "Pickup Trucks", "Delivery Trucks", "Delivery Boxes" })
            {
                var src = NewChild<UnitySource>(root.transform, id);
                src.mode = SourceMode.Schedule;
                src.createLabels = new List<string>();
                src.dataTable = Table(src.transform, Text(El(id), "dataTable"));
                sources[id] = src;
            }
            var lc = El("Truck Loading");
            var cs = lc.SettingsAs<CombinerSettings>();
            var loading = NewChild<UnityCombiner>(root.transform, lc.Id);
            loading.requirements = (int[])cs.Requirements.Clone();
            loading.batchMode = cs.BatchMode;
            loading.capacity = cs.Capacity;
            loading.inputOrder = cs.InputOrder.Select(i => (SElement)sources[i]).ToList();
            // a combiner draws its main item with its own heading (a truck's length along its local Z): turned a quarter so
            // the loaded truck keeps facing along the flow, as the sources draw the trucks; a truck that passes the gate's
            // queue in no time keeps the heading it was made with
            loading.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            sources["Delivery Trucks"].nextElements.Add(loading);
            sources["Delivery Boxes"].nextElements.Add(loading);
            PresetGroup.Mark(root);
            Done(root);
            return root;
        }

        // ------------------------------------------------------------------ helpers

        // a storage's lanes as grids in its own frame (the reference's grids and single lanes), Lifo stacks drawn a container
        // high apart; its placement and relocation policies and scores
        private static void Storage(UnityStorageSystem store, StorageSystemSettings s, Vector3 origin)
        {
            store.lanesParent = Child(store.transform, LanesChild);   // its children are no lanes: the grids are
            store.laneGrids.Clear();
            foreach (var g in s.LaneGrids ?? new List<StorageLaneGridSettings>())
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = g.Pattern, origin = new Vector3((float)g.X, (float)g.Y, (float)g.Z) - origin, countX = g.CountX, countZ = g.CountZ,
                    pitchX = (float)g.PitchX, pitchZ = (float)g.PitchZ, yaw = (float)g.Yaw, capacity = g.Capacity, access = g.Access, sku = g.Sku,
                    countY = g.CountY, pitchY = (float)g.PitchY, level = g.Level, properties = g.Properties ?? "",
                });
            foreach (var l in s.Lanes ?? new List<StorageLaneSettings>())
                store.laneGrids.Add(new StorageLaneGridDefinition
                {
                    pattern = l.Id, origin = new Vector3((float)l.X, (float)l.Y, (float)l.Z) - origin, capacity = l.Capacity, access = l.Access, sku = l.Sku,
                    level = l.Level, properties = l.Properties ?? "",
                });
            store.lanePoints = s.LanePoints;
            store.putAwayByTransport = s.PutAwayByTransport;   // the scene's default (on) is not the engine's (off)
            store.deliverToLane = s.DeliverToLane;   // a crane carries a load straight to its stack and from it
            store.itemStackSeparation = ContainerHeight;
            if (Enum.TryParse(s.LocationPolicy, out StoragePolicyKind location)) store.locationPolicy = location;
            if (Enum.TryParse(s.RelocationPolicy, out RelocationPolicyKind relocation)) store.relocationPolicy = relocation;
            store.placementScore = s.PlacementScore ?? "";
            store.retrievalScore = s.RetrievalScore ?? "";
            store.scorePulls = s.ScorePulls;
        }

        // an axes team in physical units as the reference's
        private static void Axes(UnityResourceTeam team, ResourceTeamConfig tc)
        {
            team.travel = TeamTravel.Axes;
            team.units = ResourceUnits.Physical;
            team.axisSpeed = new Vector3((float)tc.AxisSpeed[0], (float)tc.AxisSpeed[1], (float)tc.AxisSpeed[2]);
            team.axesSequential = tc.AxesSequential;
        }

        // the reference's rail, measured from the preset's origin along its axis
        private static void RailOf(UnityResourceTeam team, ResourceTeamConfig tc, Vector3 origin)
        {
            var r = tc.Rail;
            team.useRail = r != null;
            if (r == null) return;
            float o = Along(origin, r.Axis);
            team.rail = new TeamRailSpec { axis = r.Axis, gap = (float)r.Gap, from = (float)r.From - o, to = (float)r.To - o, assignByZone = r.AssignByZone, startInZone = r.StartInZone, laneKey = r.LaneKey ?? "" };
        }

        private static ResourceMemberSpec Member(ResourceMemberConfig m, Vector3 origin, SimuLean.Resources.RailAxis axis)
        {
            float o = Along(origin, axis);
            return new ResourceMemberSpec
            {
                name = m.Name, loadTime = (float)m.LoadTime, unloadTime = (float)m.UnloadTime,
                zoneFrom = m.ZoneTo > m.ZoneFrom ? (float)m.ZoneFrom - o : 0f, zoneTo = m.ZoneTo > m.ZoneFrom ? (float)m.ZoneTo - o : 0f,
            };
        }

        private static float Along(Vector3 p, SimuLean.Resources.RailAxis axis)
            => axis == SimuLean.Resources.RailAxis.X ? p.x : axis == SimuLean.Resources.RailAxis.Y ? p.y : p.z;

        // a queue of the reference under the root, at its location's node
        private static UnityQueue Queue(Transform root, ElementConfig cfg, UnityTransportNode at)
        {
            var q = NewChild<UnityQueue>(root, cfg.Id);
            q.capacity = cfg.SettingsAs<QueueSettings>().Capacity;
            q.location = at;
            q.transform.localPosition = at.transform.localPosition;
            Strategies(q, cfg);
            return q;
        }

        // the admission and routing a queue of the reference has
        private static void Strategies(SElement e, ElementConfig cfg)
        {
            if (Text(cfg, "inputStrategy.strategyType") == "Condition")
            {
                e.inputStrategy.strategyType = InputStrategyType.Condition;
                e.inputStrategy.condition = Text(cfg, "inputStrategy.condition");
            }
            if (Text(cfg, "outputStrategy.strategyType") == "BestScore")
            {
                e.outputStrategy.strategyType = OutputStrategyType.BestScore;
                e.outputStrategy.scoreExpression = Text(cfg, "outputStrategy.scoreExpression");
                if (Enum.TryParse(Text(cfg, "outputStrategy.whenBestFull"), out BestScoreFull full)) e.outputStrategy.whenBestFull = full;
            }
        }

        private static void Delay(Transform root, ElementConfig cfg, out UnityDelay d)
        {
            d = NewChild<UnityDelay>(root, cfg.Id);
            d.delayStrategy = Sampler(cfg.SettingsAs<DelaySettings>().DelayStrategy);
            d.capacity = cfg.SettingsAs<DelaySettings>().Capacity;
            Strategies(d, cfg);
        }

        private static UnityMultiServer Server(Transform root, ElementConfig cfg)
        {
            var m = NewChild<UnityMultiServer>(root, cfg.Id);
            var s = cfg.SettingsAs<MultiServerSettings>();
            m.capacity = s.Capacity;
            m.delayStrategy = Sampler(s.DelayStrategy);
            return m;
        }

        // an engine sampler (seconds) as the scene's: constant or triangular, in the clock's unit
        private static RandomProcessConfig Sampler(SamplerSettings s)
        {
            if (s != null && s.StrategyType == "Triangular")
                return new RandomProcessConfig
                {
                    strategyType = RandomProcessType.Triangular, triangularMin = Seconds(s.TriangularMin ?? 0),
                    triangularMode = Seconds(s.TriangularMode ?? 0), triangularMax = Seconds(s.TriangularMax ?? 0),
                };
            return new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = Seconds(s?.ConstantValue ?? 0) };
        }

        // a data table of the reference as an inline table under the parent (its name unique in the scene)
        private static UnityDataTable Table(Transform parent, string tableName)
        {
            if (string.IsNullOrWhiteSpace(tableName)) return null;
            var go = new GameObject(FreeName(tableName, UnityCompat.FindAll<UnityDataTable>(true).Where(t => t != null).Select(t => t.TableName)));
            go.transform.SetParent(parent, false);
            var table = go.AddComponent<UnityDataTable>();
            Fill(table, TableConfig(tableName));
            return table;
        }

        private static void Fill(UnityDataTable table, DataTableConfig source)
        {
            table.source = DataSourceKind.Inline;
            table.Rows = source.Columns.ToDictionary(kv => kv.Key, kv => new List<string>(kv.Value));
        }

        // a point of the model under the preset: a Transport Node at the reference's position, from the origin (reuse: the
        // one of that name already placed)
        private static UnityTransportNode Node(Transform parent, string id, Vector3 world, Vector3 origin, bool reuse = false)
        {
            if (reuse)
                foreach (Transform c in parent)
                    if (c.name == id && c.GetComponent<UnityTransportNode>() is UnityTransportNode found) return found;
            var go = new GameObject(id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = world - origin;
            return go.AddComponent<UnityTransportNode>();
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static T NewChild<T>(Transform parent, string name) where T : SElement
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return LibraryPresets.AddElement<T>(go);
        }

        private static GameObject NewElement<T>(MenuCommand cmd, string name, out T element) where T : SElement
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            element = LibraryPresets.AddElement<T>(go);
            return go;   // registered for Undo once complete (Done)
        }

        /// <summary>A library model by name, as the library resolves it (its folder's <c>&lt;Name&gt;.fbx</c>, else its only
        /// model; <see cref="LibraryModels.Path"/>); null when the library has none.</summary>
        public static GameObject LibraryModel(string model) => LibraryModels.Load(model);

        // the pack's model when the library has it, else the stand-in
        private static GameObject Prefab(string own, string standIn)
            => LibraryModel(own) ?? LibraryModels.Load(standIn);

        // the station model, only when the library has it (the element is still seen without: its stacks)
        private static void ModelIfAny(GameObject go, (string label, string model) model)
        {
            var asset = LibraryModel(model.model);
            string path = asset != null ? AssetDatabase.GetAssetPath(asset) : null;
            if (LibraryModels.IsLibraryPath(path)) LibraryPresets.AddModel(go, (model.label, LibraryModels.IdOf(path)));
        }

        private static string FreeName(string wanted, IEnumerable<string> taken)
        {
            var set = new HashSet<string>(taken);
            if (!set.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!set.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        // the preset is complete: one undo step, and selected (the window's Place takes the selection as the created object)
        private static void Done(GameObject go)
        {
            Undo.RegisterCreatedObjectUndo(go, "Create " + go.name);
            Selection.activeObject = go;
        }

        // seconds in the scene clock's unit
        private static float Seconds(double seconds)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return (float)(seconds / unit);
        }
    }
}
