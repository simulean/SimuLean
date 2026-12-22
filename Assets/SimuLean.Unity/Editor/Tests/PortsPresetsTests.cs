using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Unity.Editor.Ports;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Ports pack's presets (<see cref="PortsPresets"/>): each is in its pack with its own description, places its
    /// elements with the reference model <c>container_terminal</c>'s values (lanes, rails and zones, platforms, energy,
    /// stock), the AGVs lift their deck on their own load / unload signals, the quay cranes keep their modelled size, and
    /// every key they set is decided for the optimiser.
    /// </summary>
    public class PortsPresetsTests : SceneTestFixture
    {
        private static readonly string[] Presets =
        {
            "Container Ship", "STS Cranes", "Quay Sequence", "Container AGV Fleet", "Container AGV Charger", "ASC Block", "Truck Gate",
            "Truck Appointments",
        };

        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name && e.Pack == SimuLeanPacks.Ports)
            ?? throw new AssertionException($"No Ports entry '{name}'.");

        private GameObject Place(string name)
        {
            // under the model's root through the Library's own (undo-recorded) parenting: a plain SetParent after Place
            // moved it into its hierarchy group would not be recorded, and reverting the test's undo then corrupts the
            // transform hierarchy
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero, Test.Root.transform);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        private static SimulationConfig Reference => PortsPresets.Reference;

        [Test]
        public void EveryPresetIsInThePortsPackWithItsOwnDescription()
        {
            CollectionAssert.Contains(SimuLeanPacks.Optional, SimuLeanPacks.Ports, "a pack that can be hidden");
            CollectionAssert.DoesNotContain(SimuLeanPacks.DefaultShown, SimuLeanPacks.Ports, "a sector pack: shown on demand");
            foreach (var name in Presets)
            {
                var e = Entry(name);
                Assert.AreEqual("Presets", e.Group, name);
                Assert.AreEqual(SimuLeanPacks.Ports, e.Pack, $"{name}: drawn in the pack's block");
                Assert.IsFalse(e.Visual, $"{name}: it simulates");
                StringAssert.DoesNotStartWith("Creates a ready", e.Description, $"{name}: its own one-line description");
                Assert.Less(e.Description.Length, 240, $"{name}: one line");
            }
            var types = JObject.FromObject(SimuLeanCommands.Types(pack: SimuLeanPacks.Ports))["types"];
            foreach (var name in Presets)
                Assert.IsTrue(types.Any(t => (string)t["name"] == name), $"simulean_types pack=Ports lists {name}");
        }

        [Test]
        public void TheContainerShipHasTheReferenceBaysCoversAndBayPlan()
        {
            var ship = Place("Container Ship").GetComponent<UnityStorageSystem>();
            var refShip = Reference.Elements.First(e => e.Id == "Ship").SettingsAs<StorageSystemSettings>();
            Assert.AreEqual(refShip.LaneGrids.Count + refShip.Lanes.Count, ship.laneGrids.Count, "every bay's grids and every cover lane");
            Assert.IsTrue(ship.lanePoints, "a point per stack: the cranes go to each");
            Assert.IsEmpty(ship.ResolveLanes(), "no child of the ship is a lane: the grids are");
            Assert.IsNotNull(ship.location, "its berth");
            Assert.IsNotNull(ship.contentsFrom, "its bay plan");
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var built = cfg.Elements.Single(e => e.Type == "StorageSystem").SettingsAs<StorageSystemSettings>();
            int lanes = built.LaneGrids.Sum(g => g.CountX * g.CountZ * System.Math.Max(1, g.CountY));
            int refLanes = refShip.LaneGrids.Sum(g => g.CountX * g.CountZ * System.Math.Max(1, g.CountY)) + refShip.Lanes.Count;
            Assert.AreEqual(refLanes, lanes, "the reference ship's lanes");
            var deck = built.LaneGrids.First(g => g.Pattern == "B01D{x:2}");
            var refDeck = refShip.LaneGrids.First(g => g.Pattern == "B01D{x:2}");
            var berth = Reference.Network.Nodes.First(n => n.Id == "Ship Berth");
            Assert.AreEqual(refDeck.X - berth.X, deck.X, 1e-3, "from its berth as in the reference (the preset at the origin)");
            Assert.AreEqual(refDeck.Z - berth.Z, deck.Z, 1e-3);
            Assert.AreEqual(refDeck.Capacity, deck.Capacity);
            Assert.AreEqual(refDeck.Access, deck.Access);
        }

        /// <summary>The quay crane's trolley range is the model's own reach, in its frame: from the back-reach end to the
        /// outreach end about the gauge centre, the sea on +X (the spec <c>Tools/Blender/specs/StsCrane.json</c> the model is
        /// built from: rail gauge, outreach beyond the sea-side rail, back-reach beyond the land-side rail).</summary>
        [Test]
        public void TheQuayCranesTrolleyRangeIsTheModelsBackreachToOutreach()
        {
            string path = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName,
                                                 "Tools", "Blender", "specs", "StsCrane.json");
            var values = (JObject)JObject.Parse(System.IO.File.ReadAllText(path))["values"];
            float V(string key) => (float)values[key][0];
            float half = V("rail_gauge") / 2f;
            Assert.AreEqual(-(half + V("backreach")), PortsPresets.StsTrolleyRange.x, 1e-3f, "the back-reach end (land, −X)");
            Assert.AreEqual(half + V("outreach"), PortsPresets.StsTrolleyRange.y, 1e-3f, "the outreach end (sea, +X)");
        }

        [Test]
        public void TheQuayCranesShareOneRailWithTheReferenceZonesAndRidingPlatforms()
        {
            var team = Place("STS Cranes").GetComponent<UnityResourceTeam>();
            var refTeam = Reference.ResourceTeams.First(t => t.Id == "STS");
            Assert.AreEqual(TeamTravel.Axes, team.travel);
            Assert.AreEqual(refTeam.Members.Count, team.members.Count, "six cranes");
            Assert.IsTrue(team.useRail, "one rail");
            Assert.IsTrue(team.craneView.fixedGeometry, "modelled to size");
            Assert.IsTrue(team.craneView.followRail, "each crane drawn where it is along the quay");
            Assert.AreEqual(PortsPresets.StsTrolleyRange, team.craneView.trolleyRange, "outreach and back-reach");
            Assert.AreEqual(PortsPresets.BoomPart, team.craneView.idlePart, "the boom raised when idle");
            var platforms = team.GetComponentsInChildren<UnityQueue>();
            Assert.AreEqual(2 * refTeam.Members.Count, platforms.Length, "two platforms per crane");
            Assert.IsTrue(platforms.All(q => team.members.Any(m => m.name == q.ridesOn) && q.rideNodes.Count > 0), "riding on their crane");
            foreach (var q in platforms)
            {
                bool discharge = q.name.EndsWith(" Platform Out");
                CollectionAssert.AreEqual(discharge ? PortsPresets.PlatformOutSockets : PortsPresets.PlatformInSockets, q.rideSockets,
                                          $"{q.name}: on its side of the platform");
                Assert.AreEqual(discharge ? RideHandOver.PickUp : RideHandOver.SetDown, q.rideHandOver, $"{q.name}: the AGVs' hand-overs drawn");
                Assert.AreEqual(PortsPresets.PortalTrolleyPart, q.rideLifter, $"{q.name}: lifted by the portal trolley");
            }

            var tc = SceneExtractor.Extract(Test.Root).Config.ResourceTeams.Single();
            Assert.IsTrue(tc.Members.All(m => !string.IsNullOrEmpty(m.HomeNode)), "each crane starts at its own home on the rail");
            Assert.AreEqual(refTeam.Rail.Axis, tc.Rail.Axis);
            Assert.AreEqual(refTeam.Rail.Gap, tc.Rail.Gap, 1e-4);
            Assert.AreEqual(refTeam.Rail.From, tc.Rail.From, 1e-3, "the rail's ends as in the reference (the quay at z 0)");
            Assert.AreEqual(refTeam.Rail.To, tc.Rail.To, 1e-3);
            for (int k = 0; k < refTeam.Members.Count; k++)
            {
                Assert.AreEqual(refTeam.Members[k].ZoneFrom, tc.Members[k].ZoneFrom, 1e-3, $"crane {k + 1}'s zone");
                Assert.AreEqual(refTeam.Members[k].ZoneTo, tc.Members[k].ZoneTo, 1e-3);
                Assert.AreEqual(refTeam.Members[k].LoadTime, tc.Members[k].LoadTime, 1e-6);
            }
        }

        [Test]
        public void TheContainerAgvsLiftTheirDeckOnTheirOwnLoadAndUnload()
        {
            var team = Place("Container AGV Fleet").GetComponent<UnityResourceTeam>();
            var refTeam = Reference.ResourceTeams.First(t => t.Id == "AGV");
            Assert.AreEqual(TeamTravel.Network, team.travel);
            Assert.AreEqual(refTeam.Members.Count, team.members.Count);
            Assert.IsTrue(team.traffic);
            Assert.AreEqual(refTeam.TrafficDeadlocks, team.trafficDeadlocks);
            Assert.IsTrue(team.useEnergy);
            Assert.AreEqual(refTeam.Energy.Capacity, team.energy.capacity, 1e-4);
            Assert.AreEqual(refTeam.Energy.ChargeBelow, team.energy.chargeBelow, 1e-4);
            var reactions = team.GetComponentsInChildren<UnityReaction>();
            var up = reactions.Single(r => r.signal == SimuLean.Signals.SignalKind.Loading);
            var down = reactions.Single(r => r.signal == SimuLean.Signals.SignalKind.Unloading);
            foreach (var r in new[] { up, down })
            {
                Assert.AreEqual(team, r.sourceTeam, "listens to the team's members");
                Assert.AreEqual(PortsPresets.DeckPart, r.actions.Single().part);
                Assert.AreEqual(SimuLean.Signals.VisualDuration.Fraction, r.actions.Single().durationMode, "over the load's time");
            }
            Assert.AreEqual(PortsPresets.DeckLift, up.actions[0].amount, 1e-6f);
            Assert.AreEqual(SimuLean.Signals.VisualAction.RestPlace, down.actions[0].place);
            var rc = SceneExtractor.Extract(Test.Root).Config.Reactions;
            Assert.AreEqual(2, rc.Count);
            Assert.IsTrue(rc.All(c => !string.IsNullOrEmpty(c.Settings.SourceTeam)), "extracted with their team");
        }

        [Test]
        public void TheAscBlockStartsWithItsStockOnTwoHalvesOfOneRail()
        {
            var root = Place("ASC Block");
            var halves = root.GetComponentsInChildren<UnityStorageSystem>();
            Assert.AreEqual(2, halves.Length, "a sea half and a land half");
            var team = root.GetComponentInChildren<UnityResourceTeam>();
            Assert.IsTrue(halves.All(h => h.transportBy.team == team), "one team of twin cranes");
            Assert.AreEqual(2, team.members.Count);
            Assert.IsTrue(team.useRail);
            Assert.AreEqual(1, halves.Count(h => h.sendTo == SElement.SendMode.List), "the land half publishes its stock");

            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var refTeam = Reference.ResourceTeams.First(t => t.Id == "ASC 01");
            var tc = cfg.ResourceTeams.Single();
            Assert.AreEqual(refTeam.Rail.To - refTeam.Rail.From, tc.Rail.To - tc.Rail.From, 1e-3, "the rail's length");
            Assert.AreEqual(refTeam.Members[1].ZoneFrom - refTeam.Rail.From, tc.Members[1].ZoneFrom - tc.Rail.From, 1e-3, "the land crane's zone");
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            model.BuildModel(cfg);
            model.StartModel();
            int stock = 0;
            foreach (var e in cfg.Elements.Where(x => x.Type == "StorageSystem"))
                stock += ((SimuLean.Storage.StorageSystem)model.GetElement(e.Id)).StoredItems.Count();
            int refStock = Reference.Tables.Where(t => t.Name.StartsWith("Block 01 ")).Sum(t => t.Columns["lane"].Count);
            Assert.AreEqual(refStock, stock, "65 % full from its stock tables");
        }

        [Test]
        public void TheStoragesPutAwayAsTheReferenceModelDoes()
        {
            Place("Container Ship");
            Place("ASC Block");
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var stores = cfg.Elements.Where(e => e.Type == "StorageSystem").ToList();
            Assert.AreEqual(3, stores.Count, "the ship and the block's two halves");
            foreach (var e in stores)
            {
                string refId = e.Name == PortsPresets.ShipName ? "Ship" : e.Name;   // an extracted id is type_name_object
                var refStore = Reference.Elements.First(x => x.Id == refId).SettingsAs<StorageSystemSettings>();
                Assert.AreEqual(refStore.PutAwayByTransport, e.SettingsAs<StorageSystemSettings>().PutAwayByTransport,
                                $"{e.Name}: put-away as the reference (the scene component's own default differs)");
                Assert.AreEqual(refStore.DeliverToLane, e.SettingsAs<StorageSystemSettings>().DeliverToLane,
                                $"{e.Name}: loads carried straight to their lane as the reference");
            }
        }

        [Test]
        public void EveryElementAndPointOfTheAscBlockHasItsOwnName()
        {
            var root = Place("ASC Block");
            var names = root.GetComponentsInChildren<SElement>(true).Select(e => e.name)
                .Concat(root.GetComponentsInChildren<UnityTransportNode>(true).Select(n => n.name))
                .Concat(root.GetComponentsInChildren<UnityResourceTeam>(true).Select(t => t.name))
                .Concat(root.GetComponentsInChildren<UnitySimList>(true).Select(l => l.name)).ToList();
            var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.IsEmpty(twice, "names used twice (a copy of the block could not be renamed): " + string.Join(", ", twice));
            Assert.IsNotNull(root.GetComponentsInChildren<UnityTransportNode>().FirstOrDefault(n => n.name == "Lane 01 Pickup" + PortsPresets.BaySuffix),
                             "the pickup lane's point");
        }

        [RequiresPack(SimuLeanPacks.Ports)]
        [Test]
        public void ThePresetsUseThePacksOwnLibraryModels()
        {
            foreach (var (model, file) in new[] { (PortsPresets.StsCraneModel, "StsCrane/StsCrane.fbx"), (PortsPresets.AgvModel, "ContainerAgv/ContainerAgv.fbx"),
                                                  (PortsPresets.AscModel, "StackingCrane/StackingCrane.fbx"), (PortsPresets.ChargerModel, "ContainerAgvCharger/ContainerAgvCharger.fbx"),
                                                  (PortsPresets.ShipModel, "ContainerShip/ContainerShip.fbx") })
                Assert.AreEqual(LibraryModels.Path(file), UnityEditor.AssetDatabase.GetAssetPath(PortsPresets.LibraryModel(model)), $"{model}: resolved as the library does");
            Assert.AreEqual(PortsPresets.LibraryModel(PortsPresets.StsCraneModel), Place("STS Cranes").GetComponent<UnityResourceTeam>().memberPrefab, "the quay crane");
            Assert.AreEqual(PortsPresets.LibraryModel(PortsPresets.AgvModel), Place("Container AGV Fleet").GetComponent<UnityResourceTeam>().memberPrefab, "the container AGV");
            Assert.AreEqual(PortsPresets.LibraryModel(PortsPresets.AscModel), Place("ASC Block").GetComponentInChildren<UnityResourceTeam>().memberPrefab, "the stacking crane");
            // the cranes' models as they are in the library: driven as travelling gantries
            foreach (var model in new[] { PortsPresets.StsCraneModel, PortsPresets.AscModel })
            {
                var go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(PortsPresets.LibraryModel(model), Test.Root.transform);   // gone with the root
                Assert.IsInstanceOf<TravelingGantryRig>(UnityResourceTeam.CraneRigOf(go), model);
            }
        }

        // Reverted (racks as bare queues): an AGV set its box down on the ground of the rack bay and the stacking crane lifted
        // it from there; a rack's In and Out places shared one bay, their boxes drawn in each other; two trucks in a delivery
        // or pickup lane stood one behind the other, the second in the first one's way out, or got their box at one point.
        [RequiresPack(SimuLeanPacks.Ports)]
        [Test]
        public void TheAscBlocksRacksHoldEachBoxOnItsOwnBaysArmsAndItsTrucksStandSideBySide()
        {
            var root = Place("ASC Block");
            for (int i = 1; i <= 3; i++)
            {
                string rack = "Rack 01." + i;
                var queues = root.GetComponentsInChildren<UnityQueue>().Where(q => q.name.StartsWith(rack + " ")).ToList();
                Assert.AreEqual(2, queues.Count, rack + ": an In place and an Out place");
                foreach (var q in queues)
                {
                    var place = q.itemPosition;
                    Assert.IsNotNull(place, q.name + ": its box rests on a rack model");
                    Assert.AreEqual(PortsPresets.RackPlace, place.name);
                    Assert.AreEqual(1.93f, place.position.y - q.location.transform.position.y, 0.01f,
                                    q.name + ": the arms just under a lifting AGV's raised deck");
                }
                Assert.AreNotSame(queues[0].itemPosition, queues[1].itemPosition, rack + ": the In and Out places are two bays");
                Assert.AreNotSame(queues[0].location, queues[1].location, rack + ": each bay its own point");
                Vector3 apart = queues[1].location.transform.position - queues[0].location.transform.position;
                Assert.GreaterOrEqual(Mathf.Abs(apart.z), 4.4f, rack + ": side by side, a rack frame apart");
            }
            var delivery = root.GetComponentsInChildren<UnitySeparator>().Single();
            Assert.AreEqual(2, delivery.slotNodes.Count, "a place per truck");
            Vector3 across = delivery.slotNodes[1].transform.position - delivery.slotNodes[0].transform.position;
            Assert.AreEqual(5f, Mathf.Abs(across.z), 1e-3f, "side by side across the lane (the lane runs along the block, X)");
            Assert.AreEqual(0f, across.x, 1e-3f, "neither in the other's way out");
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var sep = cfg.Elements.Single(e => e.Type == "Separator").SettingsAs<SeparatorSettings>();
            Assert.AreEqual(2, sep.SlotNodes?.Count ?? 0, "extracted with its places");
            var pickups = root.GetComponentsInChildren<UnityCombiner>().ToList();
            Assert.AreEqual(2, pickups.Count, "a pickup place per truck");
            Vector3 pickApart = pickups[1].location.transform.position - pickups[0].location.transform.position;
            Assert.AreEqual(5f, Mathf.Abs(pickApart.z), 1e-3f, "side by side across the pickup lane");
            Assert.AreEqual(0f, pickApart.x, 1e-3f, "neither in the other's way out");
        }

        // Reverted (one pre-gate queue drawn): the day's waiting trucks were drawn as one long pile in front of the gate, in
        // each other.
        [Test]
        public void TheTruckGateDrawsItsQueueAsLanesOfTrucksAndCountsTheRest()
        {
            var root = Place("Truck Gate");
            var pre = root.GetComponentsInChildren<UnityQueue>().Single(q => q.name == "Pre-Gate");
            var label = pre.GetComponent<UnityElementLabel>();
            Assert.IsNotNull(label, "the trucks outside the terminal are counted");
            Assert.IsTrue(label.hideItems, "and not drawn");
            var lanes = root.GetComponentsInChildren<UnityLengthLimitedQueue>().Single();
            Assert.AreEqual(1, pre.nextElements.Count);
            Assert.AreSame(lanes, pre.nextElements[0], "the pre-gate feeds the visible lanes");
            Assert.AreEqual("In-Gate", lanes.nextElements.Single().name, "which the in-gate serves");
            Assert.GreaterOrEqual(lanes.laneSpacing, 3f, "trucks in two lanes stand clear of each other");
            Assert.AreEqual(8, lanes.laneLengths.Sum(l => Mathf.FloorToInt((l + lanes.gap) / (lanes.defaultItemLength + lanes.gap))),
                            "eight trucks in view");
        }

        // Reverted (the combiner's own heading): a loaded delivery truck was drawn across the flow, and one that passed the
        // gate's queue in no time drove into the gate and out onto the road sideways.
        [Test]
        public void TheTruckAppointmentsMakeEveryTruckFacingAlongTheFlow()
        {
            var root = Place("Truck Appointments");
            var loading = root.GetComponentsInChildren<UnityCombiner>().Single();
            var trucks = root.GetComponentsInChildren<UnitySource>().Single(s => s.name == "Delivery Trucks");
            // a truck's length runs along its local Z: the combiner's heading turns it, the source's turns it along the flow
            Vector3 loaded = loading.transform.rotation * Vector3.forward;
            Vector3 made = trucks.FlowHeading * Vector3.forward;
            Assert.Less(Vector3.Angle(loaded, made), 0.5f, "the loaded truck faces as the source made it");
            Assert.Less(Vector3.Angle(made, root.transform.right), 0.5f, "along the flow (the group's +X)");
        }

        // Reverted (the lanes' default views): the stacking crane sets the box on the ground beside the truck, the box moves
        // to the truck by itself and turns to the lane, and a delivery's box slides off the truck to a worktop place.
        [Test]
        public void TheAscBlocksTruckLanesDrawTheBoxOnTheTrucksChassisWithTheCranesHeading()
        {
            var root = Place("ASC Block");
            foreach (var pickup in root.GetComponentsInChildren<UnityCombiner>())
            {
                Assert.AreEqual(UnityCombiner.ComponentLayout.OnLoad, pickup.componentLayout, "the box set down on the truck's load");
                Assert.AreEqual(UnityCombiner.VisualMode.Attach, pickup.visualMode, "and carried away on it");
            }
            Assert.IsFalse(root.GetComponentsInChildren<UnitySeparator>().Single().animateSeparation, "a delivery's box stays on the truck");
            Assert.IsTrue(root.GetComponentInChildren<UnityResourceTeam>().craneView.loadKeepsHeading, "the box keeps the heading it had in the stack");
        }

        // Reverted (the model without its portal trolley): the platform's boxes would move between the AGVs and the platform
        // alone in the air.
        [RequiresPack(SimuLeanPacks.Ports)]
        [Test]
        public void TheQuayCranesModelHasThePortalTrolleyThatLiftsThePlatformsBoxes()
        {
            var go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(PortsPresets.LibraryModel(PortsPresets.StsCraneModel), Test.Root.transform);
            var lifter = LifterRig.Find(go.transform, PortsPresets.PortalTrolleyPart);
            Assert.IsNotNull(lifter, "the portal trolley");
            Assert.IsNotNull(lifter.Head, "its head block goes down on its ropes");
            var slot = go.GetComponentsInChildren<Transform>().First(t => t.name == PortsPresets.PlatformOutSockets[0]);
            Assert.Greater(lifter.HookWorld.y, slot.position.y + PortsPresets.ContainerHeight + 0.5f,
                           "hoisted, a box hanging from it clears the boxes on the platform");
            Assert.IsTrue(go.GetComponentsInChildren<Transform>().Any(t => t.name == "Head") &&
                          go.GetComponentsInChildren<Transform>().Count(t => t.name == "Head") == 1, "the main trolley's head keeps its own name");
        }

        [Test]
        public void TheAscBlocksTwinCranesStandAcrossTheBlockEachAtItsHomeOnTheRail()
        {
            var root = Place("ASC Block");
            var team = root.GetComponentInChildren<UnityResourceTeam>();
            Assert.IsTrue(team.craneView.followRail && team.craneView.fixedGeometry, "modelled to size, on the rail");
            TeamMemberPreviews.EnsureAll();   // the editor's preview stands each crane as the run starts it
            var holder = team.transform.Find(TeamMemberPreviews.Child);
            Assert.IsNotNull(holder, "the team has its preview");
            Assert.AreEqual(2, holder.childCount, "twin cranes");
            for (int i = 0; i < 2; i++)
            {
                var rig = holder.GetChild(i).GetComponent<TravelingGantryRig>();
                Assert.IsNotNull(rig, "a travelling gantry");
                Assert.IsTrue(rig.FollowsRail);
                Assert.Greater(Mathf.Abs(Vector3.Dot(rig.transform.forward, Vector3.right)), 0.999f, "its bridge travels along the block's rail (X)");
                var legs = rig.GetComponentsInChildren<Transform>().Where(t => t.name == "Leg_W" || t.name == "Leg_E").ToList();
                if (legs.Count == 2)
                    Assert.Greater(Mathf.Abs(Vector3.Dot((legs[1].position - legs[0].position).normalized, Vector3.forward)), 0.999f,
                                   "its legs span across the block (Z)");
                Vector3 home = team.members[i].homeNode.transform.position;
                Assert.AreEqual(home.x, ((ICraneRig)rig).CupWorld.x, 0.05f, $"crane {i + 1} at its own home along the rail");
                Assert.AreEqual(home.z, ((ICraneRig)rig).CupWorld.z, 0.05f, $"crane {i + 1} over the block's centre line");
            }
        }

        [Test]
        public void EveryKeyThePresetsSetIsDecided()
        {
            foreach (var name in Presets) Place(name);
            var cfg = SceneExtractor.Extract(Test.Root).Config;
            var undecided = ModelParameterCatalog.Undecided(cfg);
            Assert.IsEmpty(undecided, "keys no schema decides: " + string.Join(", ", undecided));
        }
    }
}
