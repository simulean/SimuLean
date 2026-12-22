using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Unity.Editor.Automotive;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Automotive pack's presets (<see cref="AutomotivePresets"/>) and the general pieces beside them (the Core Transfer
    /// Conveyor, the Manufacturing Line-Side Rack): each is in its pack with its own description, folded under the element it
    /// sets, places that element with the settings the car-plant example uses (paths along the kits, roofs open, fitted parts
    /// hidden, vehicle order restored), is reachable through the commands, every key it sets is decided for the optimiser,
    /// and a paint shop built from them runs.
    /// </summary>
    public class AutomotivePresetsTests : SceneTestFixture
    {
        private static readonly (string name, System.Type variantOf)[] Presets =
        {
            ("Dip Tank", typeof(UnityDelay)), ("Curing Oven", typeof(UnityDelay)), ("Body Paint Booth", typeof(UnityMultiServer)),
            ("Paint Inspection", typeof(UnityMultiServer)),
            ("Body Buffer", typeof(UnityQueue)), ("Line Buffer", typeof(UnityQueue)), ("Final Assembly Line", typeof(UnityPacedLine)),
            ("Part Sequencer", typeof(UnityResequencingBuffer)), ("Selectivity Bank", typeof(UnityResequencingBuffer)),
            ("Skid Conveyor", typeof(UnityLengthLimitedQueue)), ("Skid Turntable", typeof(UnityMultiServer)),
            ("Colour Bank", typeof(UnityResequencingBuffer)),
        };

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSkidConveyorConveysBodiesASkidGapApartOnRailsFittedToItsLength()
        {
            var q = Place("Skid Conveyor").GetComponent<UnityLengthLimitedQueue>();
            Assert.Greater(q.speed, 0f, "a conveyor: its bodies take its length over its speed");
            Assert.AreEqual(AutomotivePresets.SkidGap, q.defaultItemLength + q.gap, 1e-5f, "a body and its gap take a skid gap");
            Assert.AreEqual("", q.lengthLabel, "every body the same length");
            var strip = q.transform.Find(AutomotivePresets.SkidRails).GetComponent<UnityModularStrip>();
            Assert.AreEqual(q.laneLengths[0], strip.length, 1e-4f, "the rails run the lane's length");
            Assert.AreEqual(-q.laneLengths[0], strip.transform.localPosition.x, 1e-4f, "from the lane's entry to its exit (the origin)");
            Assert.IsTrue(strip.HasGenerated, "its roller beds are built as it is placed, at its default length");
            Assert.Greater(strip.transform.Find(ModularKit.GeneratedName).GetComponentsInChildren<Renderer>().Length, 0,
                           "the beds are drawn: the strip built before its bed piece was assigned is built again");
            q.laneLengths[0] = 20f;
            q.FitLaneViews();
            Assert.AreEqual(20f, strip.length, 1e-4f, "a new length refits the rails");
            Assert.AreEqual(-20f, strip.transform.localPosition.x, 1e-4f);
            Assert.IsTrue(strip.HasGenerated, "rebuilt");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSkidTurntableTurnsEachBodyOnItsDeckAndTurnsBackOnlyForTheNext()
        {
            var go = Place("Skid Turntable");
            var m = go.GetComponent<UnityMultiServer>();
            Assert.AreEqual(1, m.capacity, "one body on the deck: the conveyor before it waits");
            Assert.AreEqual(AutomotivePresets.TurntableTime, m.delayStrategy.constantValue, 1e-9);
            Assert.IsNotNull(m.inItemPosition, "the body stands on the deck's work socket");
            Assert.AreEqual("Place_Occupant_Stand_0", m.inItemPosition.name);
            Assert.IsNotNull(Part(go.transform, "Table"), "the deck the reactions turn");
            var reactions = go.GetComponentsInChildren<UnityReaction>();
            var turn = reactions.Single();
            Assert.AreEqual(SimuLean.Signals.SignalKind.ProcessStarted, turn.signal, "one reaction: the turn");
            var kinds = turn.actions.Select(a => a.kind).ToList();
            CollectionAssert.AreEqual(new[]
            {
                SimuLean.Signals.ReactionActionKind.MoveItem, SimuLean.Signals.ReactionActionKind.AnimatePart,
                SimuLean.Signals.ReactionActionKind.AttachItem, SimuLean.Signals.ReactionActionKind.AnimatePart,
                SimuLean.Signals.ReactionActionKind.DetachItem,
            }, kinds, "rides on with the deck turning back, attached, turned, let go");
            Assert.AreEqual("Place_Occupant_Stand_0", turn.actions[0].place, "the ride on waits for the deck's work socket to be clear");
            Assert.AreEqual("Rest", turn.actions[1].place);
            Assert.IsTrue(turn.actions[1].withPrevious, "the deck turns back only with the next body's ride on");
            Assert.AreEqual(90f, turn.actions[3].amount, 1e-6f, "a right turn by default");
            Assert.AreEqual(SimuLean.Signals.VisualDuration.Rest, turn.actions[3].durationMode, "over the rest of the turn time");
            Assert.IsTrue(reactions.All(r => r.actions.All(a => a.kind != SimuLean.Signals.ReactionActionKind.SetItemLabel)),
                          "view only: the turn changes no result");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheCuringOvenLaysRailsAcrossTheGapBetweenItsTurningChambers()
        {
            var go = Place("Curing Oven");
            var crossover = go.transform.Find(AutomotivePresets.OvenCrossoverName);
            Assert.IsNotNull(crossover, "rails between the two chambers");
            var strip = crossover.GetComponent<UnityModularStrip>();
            Assert.AreEqual(AutomotivePresets.OvenRowGap - 2f * AutomotivePresets.OvenTurnHalf, strip.length, 1e-4f, "the whole gap");
            Assert.IsTrue(strip.HasGenerated);
            Assert.IsFalse(crossover.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Path_")),
                           "no point of the oven's path of its own");
        }


        private static SimuLeanWindow.Entry Entry(string name) =>
            SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name) ?? throw new AssertionException($"No Library entry '{name}'.");

        private static GameObject Place(string name)
        {
            var go = SimuLeanWindow.Place(Entry(name), Vector3.zero);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        private static Transform Part(Transform root, string name)
            => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        // the kit pieces placed under an element: each hides its Roof (every level of detail with it)
        // the station's colour reaction (the one that sets the item's look), or null
        private static UnityReaction Painter(Component station) => station.GetComponentsInChildren<UnityReaction>()
            .FirstOrDefault(r => r.actions.Any(a => a.kind == SimuLean.Signals.ReactionActionKind.SetItemLook));

        [Test]
        public void TheTunnelStationsRideTheirBodiesInToTheWorkSocketTurningToTheFlow()
        {
            foreach (var preset in new[] { "Body Paint Booth", "Paint Inspection" })
            {
                var station = Place(preset).GetComponent<UnityMultiServer>();
                var reactions = station.GetComponentsInChildren<UnityReaction>();
                var rideIn = reactions.Single(r => r.signal == SimuLean.Signals.SignalKind.ItemEntered
                                                   && r.actions.Any(a => a.kind == SimuLean.Signals.ReactionActionKind.MoveItem));
                Assert.AreEqual("Place_Occupant_Stand_0", rideIn.actions[0].place, preset);
                Assert.AreEqual(SimuLean.Signals.VisualDuration.Seconds, rideIn.actions[0].durationMode, $"{preset}: a fixed time, the stay is not known at entry");
                Assert.AreEqual(SimuLean.Signals.ReactionActionKind.TurnItem, rideIn.actions[1].kind, $"{preset}: turned to the flow");
                Assert.IsTrue(rideIn.actions[1].withPrevious, $"{preset}: turning while it rides in");
                Assert.IsFalse(reactions.Any(r => r.signal == SimuLean.Signals.SignalKind.ProcessEnded),
                               $"{preset}: no ride out (the next element takes the body as soon as it is done)");
            }
        }

        private static void AssertKitRoofsOpen(GameObject go, int pieces)
        {
            var kit = go.GetComponentsInChildren<HiddenModelParts>(true);
            Assert.AreEqual(pieces, kit.Length, $"{go.name}: one kit piece each with its hidden parts");
            foreach (var hp in kit)
            {
                CollectionAssert.AreEqual(new[] { "Roof" }, hp.hiddenParts, hp.name);
                var roof = Part(hp.transform, "Roof");
                Assert.IsNotNull(roof, $"{hp.name}: the kit piece has a Roof part");
                Assert.IsFalse(roof.gameObject.activeSelf, $"{hp.name}: its roof is open");
            }
        }

        [Test]
        public void EveryPresetIsInTheAutomotivePackWithItsOwnDescription()
        {
            CollectionAssert.Contains(SimuLeanPacks.Optional, SimuLeanPacks.Automotive, "a pack that can be hidden");
            CollectionAssert.DoesNotContain(SimuLeanPacks.DefaultShown, SimuLeanPacks.Automotive, "a sector pack: shown on demand");
            foreach (var (name, variantOf) in Presets)
            {
                var e = Entry(name);
                Assert.AreEqual("Presets", e.Group, name);
                Assert.AreEqual(SimuLeanPacks.Automotive, e.Pack, $"{name}: drawn in the pack's block");
                Assert.AreEqual(variantOf, e.VariantOf, $"{name}: folded under its element");
                Assert.IsFalse(e.Visual, $"{name}: it simulates");
                StringAssert.DoesNotStartWith("Creates a ready", e.Description, $"{name}: its own one-line description");
                Assert.Less(e.Description.Length, 240, $"{name}: one line");
            }
            var types = JObject.FromObject(SimuLeanCommands.Types(pack: SimuLeanPacks.Automotive))["types"];
            foreach (var (name, _) in Presets)
                Assert.IsTrue(types.Any(t => (string)t["name"] == name), $"simulean_types pack=Automotive lists {name}");
            Assert.AreEqual(SimuLeanPacks.Core, Entry("Transfer Conveyor").Pack, "a transfer conveyor is general");
            Assert.AreEqual(typeof(UnityDelay), Entry("Transfer Conveyor").VariantOf);
            Assert.AreEqual(SimuLeanPacks.Intralogistics, Entry("Line-Side Rack").Pack, "line-side supply of any assembly line");
            Assert.AreEqual(typeof(UnitySeparator), Entry("Line-Side Rack").VariantOf);
        }

        [Test]
        public void TheTransferConveyorIsADelayWithATransferTimeAndACapacity()
        {
            var d = Place("Transfer Conveyor").GetComponent<UnityDelay>();
            Assert.IsNotNull(d, "a Delay");
            Assert.AreEqual(2, d.capacity);
            Assert.AreEqual(60.0, d.delayStrategy.constantValue, 1e-9, "60 s in a clock of seconds");
        }

        [Test]
        public void TheAutomotivePackHasNoSkidTransferConveyor()
        {
            // bodies between two areas ride Skid Conveyors and Skid Turntables (each with its own blocking), not a timed Delay
            Assert.IsFalse(SimuLeanWindow.CollectEntries().Any(e => e.Name == "Skid Transfer Conveyor"), "the Delay-based skid transfer is gone");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheDipTankHoldsWhatItsKitTakesASkidGapApart()
        {
            var go = Place("Dip Tank");
            var d = go.GetComponent<UnityDelay>();
            Assert.AreEqual(600.0, d.delayStrategy.constantValue, 1e-9);
            AssertKitRoofsOpen(go, AutomotivePresets.DipModules + 2);

            Assert.AreEqual(AutomotivePresets.CapacityOfKit(AutomotivePresets.DipModules, d.separation), d.capacity,
                            "its capacity is what its kit holds a skid gap apart");
            Assert.AreEqual(15, d.capacity, "the example's pretreatment: 15 bodies");
            Assert.AreEqual(DelayItemView.Conveyor, d.itemView, "the bodies ride the kit's path into the bath");
            Assert.AreEqual(StationModel.Look.None, go.GetComponent<StationModel>().look, "the kit is its look");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheCuringOvenIsAUTurnKitWithItsRoofsOpen()
        {
            var go = Place("Curing Oven");
            var d = go.GetComponent<UnityDelay>();
            Assert.AreEqual(900.0, d.delayStrategy.constantValue, 1e-9);
            Assert.AreEqual(5.4f, d.separation, 1e-6f);
            Assert.AreEqual(0, d.capacity, "every body its own cure");
            Assert.AreEqual(DelayItemView.Conveyor, d.itemView, "the bodies ride the oven's path");
            var pieces = go.GetComponentsInChildren<HiddenModelParts>(true).Select(h => h.name).ToList();
            int turn1 = pieces.IndexOf("Oven Turn 1"), turn2 = pieces.IndexOf("Oven Turn 2");
            Assert.AreEqual(pieces.IndexOf($"Oven Module N{AutomotivePresets.OvenRowModules}") + 1, turn1,
                            "the turning chambers follow the entry row in chain order");
            Assert.AreEqual(turn1 + 1, turn2);
            Assert.AreEqual(turn2 + 1, pieces.IndexOf("Oven Module S1"), "then the exit row");
            AssertKitRoofsOpen(go, 2 * AutomotivePresets.OvenRowModules + 4);
            CollectionAssert.AreEqual(new[] { "Roof", "Glazing" }, go.GetComponent<StationModel>().hiddenParts);
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheBoothAndTheInspectionOpenTheTunnelAndTheBoothPaintsOnEntry()
        {
            var booth = Place("Body Paint Booth").GetComponent<UnityMultiServer>();
            var insp = Place("Paint Inspection").GetComponent<UnityMultiServer>();
            foreach (var station in new[] { booth, insp })
            {
                string name = station.name;
                var sm = station.GetComponent<StationModel>();
                CollectionAssert.AreEqual(new[] { "Roof", "Glazing" }, sm.hiddenParts, name);
                Assert.AreEqual("PaintTunnel", sm.Chosen.name, $"{name}: on the paint tunnel");
                Assert.IsFalse(Part(sm.Instance, "Roof").gameObject.activeSelf, $"{name}: roof hidden");
                Assert.IsFalse(Part(sm.Instance, "Glazing").gameObject.activeSelf, $"{name}: glazing hidden");
                Assert.IsNotNull(station.GetComponent<MachineStateView>(), name);
            }
            Assert.IsNull(Painter(insp), "the inspection paints nothing");
            Assert.AreEqual(SetupWhen.LabelChange, booth.setup.when);
            Assert.AreEqual("colour", booth.setup.label);
            var r = Painter(booth);
            CollectionAssert.AreEqual(new SElement[] { booth }, r.sources, "it listens to its booth");
            Assert.AreEqual(SimuLean.Signals.SignalKind.ItemEntered, r.signal, "painted as it enters, not as it leaves");
            Assert.AreEqual(SimuLean.Signals.SignalDelivery.Immediate, r.timing);
            Assert.AreEqual(1, r.actions.Count);
            Assert.AreEqual(SimuLean.Signals.ReactionActionKind.SetItemLook, r.actions[0].kind);
            Assert.AreEqual("item.colour", r.actions[0].value);

            Assert.AreEqual(OutputStrategyType.Expression, insp.outputStrategy.strategyType);
            Assert.AreEqual("item.defect == 1 ? 1 : 0", insp.outputStrategy.routingExpression);
            CollectionAssert.AreEqual(new[] { "defect = pick(95, 0, 5, 1)" }, insp.entryLabels);

            var second = Painter(Place("Body Paint Booth").GetComponent<UnityMultiServer>());
            Assert.AreNotEqual(r.gameObject.name, second.gameObject.name, "two booths, two reactions of their own names");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheBuffersLineTheirBodiesUpAndTheBodyBufferPutsThemOnSkids()
        {
            var body = Place("Body Buffer").GetComponent<UnityQueue>();
            Assert.AreEqual(6, body.capacity);
            Assert.AreEqual(QueueLayoutMode.Line, body.layoutMode);
            Assert.AreEqual(5f, body.separation, 1e-6f);
            var carrier = body.GetComponent<ItemCarrier>();
            Assert.IsNotNull(carrier, "the bodies ride on a carrier from here on");
            Assert.AreEqual(ItemCarrier.CarrierAction.Mount, carrier.itemCarrierAction);
            Assert.AreEqual("Skid", carrier.itemCarrier.name);

            var line = Place("Line Buffer").GetComponent<UnityQueue>();
            Assert.AreEqual(3, line.capacity);
            Assert.AreEqual(QueueLayoutMode.Line, line.layoutMode);
            Assert.IsNull(line.GetComponent<ItemCarrier>(), "the bodies keep the skid they came on");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheFinalLineHidesTheFittedPartsInTheBody()
        {
            var go = Place("Final Assembly Line");
            var line = go.GetComponent<UnityPacedLine>();
            Assert.AreEqual(20, line.positions);
            Assert.AreEqual(60.0, line.takt.constantValue, 1e-9);
            Assert.AreEqual(6f, line.pitchLength, 1e-6f);
            CollectionAssert.AreEqual(new[] { "Trim", "Wiring", "Marriage", "Glazing", "Seats", "Wheels" }, line.stations.Select(s => s.name));
            CollectionAssert.AreEqual(new[] { 2, 5, 8, 10, 12, 16 }, line.stations.Select(s => s.position));
            var hidden = go.transform.Find(AutomotivePresets.FittedHidden);
            Assert.IsNotNull(hidden, "the empty model the fitted parts are shown as");
            Assert.AreEqual(0, hidden.GetComponentsInChildren<Renderer>(true).Length, "it draws nothing");
            foreach (var s in line.stations.Where(s => s.name != "Seats"))
                Assert.AreEqual(hidden.gameObject, s.fittedPrefab, $"{s.name}: fitted parts hidden in the body");
            var seats = line.stations.Single(s => s.name == "Seats");
            Assert.AreEqual("SeatSocket", seats.vehicleSocket, "the seat set on the front row's centre");
            Assert.IsNotNull(seats.fittedPrefab, "the seats shown as fitted");
            Assert.AreEqual("SeatSet", seats.fittedPrefab.name, "both front seats and the rear bench, one model per vehicle");
            var marriage = line.stations.Single(s => s.name == "Marriage");
            Assert.AreEqual("vehicle", marriage.matchLabel, "the powertrain of its own vehicle");
            Assert.IsTrue(marriage.callOffAtLine);
            Assert.AreEqual("Skillet", go.GetComponent<ItemCarrier>().itemCarrier.name, "the vehicles mount a skillet on the line");
            Assert.AreEqual("OverheadHanger", line.sections.Single(s => s.fromPosition == 6).itemCarrier.name, "the chassis section on hangers");
        }

        [Test]
        public void TheSequencersRestoreTheVehicleOrder()
        {
            var seq = Place("Part Sequencer").GetComponent<UnityResequencingBuffer>();
            Assert.AreEqual(ResequencingLaneRule.SequenceFit, seq.laneRule);
            Assert.AreEqual("vehicle", seq.sequenceLabel);
            Assert.AreEqual(0f, seq.maxWait, "no time limit: the expected part is waited for");
            Assert.AreEqual(4, seq.lanes);
            Assert.AreEqual(3, seq.laneCapacity);

            var bank = Place("Selectivity Bank").GetComponent<UnityResequencingBuffer>();
            Assert.AreEqual(ResequencingLaneRule.SameGroupTail, bank.laneRule);
            Assert.AreEqual("seq", bank.sequenceLabel);
            Assert.AreEqual("colour", bank.groupLabel);
            Assert.AreEqual(900f, bank.maxWait, 1e-3f);
            Assert.AreEqual(6, bank.lanes);
            Assert.AreEqual(8, bank.laneCapacity);
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSelectivityBankIsABodyStoreWithItsCraneTeam()
        {
            var go = Place("Selectivity Bank");
            var bank = go.GetComponent<UnityResequencingBuffer>();
            Assert.AreEqual(StationModel.Look.None, go.GetComponent<StationModel>().look, "the store is its look");
            var store = go.transform.Find(AutomotivePresets.StoreRoot);
            Assert.AreEqual(store, bank.slotsRoot, "the store's compartments are the bank's slots");
            var slots = bank.Slots();
            Assert.AreEqual(bank.lanes * bank.laneCapacity, slots.Count, "a bay of 8 compartments per lane");
            for (int lane = 0; lane < bank.lanes; lane++)
                for (int k = 0; k < bank.laneCapacity; k++)
                    Assert.AreEqual($"Bay {lane + 1}", slots[lane * bank.laneCapacity + k].parent.name, $"lane {lane}'s positions are its bay's");

            var entry = go.transform.Find(ServicePlaces.WayInName);
            var exit = go.transform.Find(ServicePlaces.WayOutName);
            Assert.IsNotNull(entry, "a transfer into the bank ends at its infeed");
            Assert.IsNotNull(exit, "a transfer from the bank starts at its outfeed");
            void Near(Vector3 want, Vector3 got, string what) => Assert.Less(Vector3.Distance(want, got), 1e-3f, $"{what}: {got} for {want}");
            Near(new Vector3(0f, AutomotivePresets.StoreSeat, 0f), exit.localPosition, "the outfeed at the element's origin");
            float bays = bank.lanes * AutomotivePresets.StoreBayLength;
            Near(new Vector3(-bays - 2 * AutomotivePresets.StoreApron, AutomotivePresets.StoreSeat, 0f), entry.localPosition, "the infeed before the bays");

            Assert.IsNull(store.Find(AutomotivePresets.StoreCraneName), "no crane drawn in the store: the team's member is the crane");
            CollectionAssert.IsEmpty(go.GetComponentsInChildren<UnityReaction>(), "no view-only crane reactions");
            var team = go.GetComponentInChildren<UnityResourceTeam>();
            Assert.IsNotNull(team, "the crane is a team under the bank");
            Assert.AreSame(team, bank.transportBy.team, "it carries the bank's bodies out");
            Assert.AreEqual(1, team.members.Count);
            Assert.AreEqual(entry.position.x, team.transform.position.x, 1e-3f, "at rest at the infeed");
            Near(go.transform.right, team.transform.forward, "its aisle along the bank's +X");
            var member = Object.Instantiate(team.memberPrefab, team.transform.position, team.transform.rotation);
            try
            {
                var forks = Part(member.transform, "Shuttle");
                Near(entry.position, forks.position, "its forks under a body taken in");
                Near(forks.position, Part(member.transform, "Lift").position, "the lift pivoted at the carry point");
            }
            finally { Object.DestroyImmediate(member); }
            Near(entry.position, go.transform.Find(AutomotivePresets.StoreInfeedPoint).position, "the infeed point at the infeed");
            Near(exit.position, go.transform.Find(AutomotivePresets.StoreOutfeedPoint).position, "the outfeed point at the outfeed");

            AutomotivePresets.BodyStoreLook(bank);
            AutomotivePresets.AddStoreCrane(bank);
            Assert.AreEqual(1, go.transform.Cast<Transform>().Count(t => t.name == AutomotivePresets.StoreRoot), "applied again: replaced");
            Assert.AreEqual(1, go.GetComponentsInChildren<UnityResourceTeam>().Length, "with one crane, not two");
            Assert.AreEqual(2, go.GetComponentsInChildren<UnityTransportNode>().Length, "and its two points");
            Near(go.transform.Find(ServicePlaces.WayInName).position, go.transform.Find(AutomotivePresets.StoreInfeedPoint).position, "the same points, at the infeed");
            Assert.AreSame(team, bank.transportBy.team, "the same crane kept: what refers to it stays wired");
            Assert.AreEqual(1, go.transform.Cast<Transform>().Count(t => t.name == ServicePlaces.WayOutName));
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void EveryPresetReactionNamesOnlyPartsAndPlacesOfItsElement()
        {
            foreach (var (name, _) in Presets)
                foreach (var r in Place(name).GetComponentsInChildren<UnityReaction>())
                    CollectionAssert.IsEmpty(r.UnresolvedNames(), $"{name} › {r.name}");
        }

        [Test]
        public void TheLineSideRackSplitsEachBinIntoItsKits()
        {
            var s = Place("Line-Side Rack").GetComponent<UnitySeparator>();
            Assert.AreEqual(SeparatorMode.Split, s.mode);
            Assert.AreEqual(2, s.capacity);
            Assert.AreEqual(4.0, s.splitQuantity.constantValue, 1e-9);
        }

        [Test, RequiresPack(SimuLeanPacks.Automotive)]
        public void ThePresetsArePlacedByTheCommands()
        {
            foreach (var name in Presets.Select(p => p.name).Concat(new[] { "Transfer Conveyor", "Line-Side Rack" }))
            {
                // a command that fails throws; what it logged comes back as errors
                var answer = (JObject)SimuLeanCommands.AddElement(name);
                Assert.IsFalse(answer["errors"] is JArray errors && errors.Count > 0, $"{name}: {answer}");
            }
        }

        [Test]
        public void EveryKeyThePresetsSetIsDecided()
        {
            var root = Test.Root;
            foreach (var name in Presets.Select(p => p.name).Concat(new[] { "Transfer Conveyor", "Line-Side Rack" }))
                Place(name).transform.SetParent(root.transform, true);
            var cfg = SceneExtractor.Extract(root).Config;
            var undecided = ModelParameterCatalog.Undecided(cfg);
            Assert.IsEmpty(undecided, "keys no schema decides: " + string.Join(", ", undecided));
            Assert.IsTrue(cfg.Reactions.Any(), "the booth's colour reaction is part of the model");
        }

        // A paint shop only from the presets: orders → body buffer → dip tank → skid conveyor → booth → oven → inspection →
        // (0) selectivity bank → line buffer → shipping, (1) sanding (a sink here).
        [Test]
        public void APaintShopFromThePresetsRuns()
        {
            var root = Test.Root;
            T Under<T>(GameObject go) where T : Component { go.transform.SetParent(root.transform, true); return go.GetComponent<T>(); }
            T New<T>(string name) where T : Component => Under<T>(new GameObject(name, typeof(T)));
            var orders = New<UnitySource>("Orders");
            orders.mode = SourceMode.InterArrival;
            orders.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 58 };
            orders.exitLabels = new List<string> { "seq = id + 1", "colour = pick(50, 'white', 50, 'black')" };
            var buffer = Under<UnityQueue>(AutomotivePresets.BodyBuffer(null, "Body Buffer"));
            var dip = Under<UnityDelay>(AutomotivePresets.DipTank(null, "Dip Tank", AutomotivePresets.DipModules));
            var transfer = Under<UnityLengthLimitedQueue>(AutomotivePresets.SkidConveyor(null, "Skid Conveyor", 12f));
            var booth = Under<UnityMultiServer>(AutomotivePresets.BodyPaintBooth(null, "Booth"));
            var oven = Under<UnityDelay>(AutomotivePresets.CuringOven(null, "Oven", AutomotivePresets.OvenRowModules));
            var insp = Under<UnityMultiServer>(AutomotivePresets.PaintInspection(null, "Inspection"));
            var bank = Under<UnityResequencingBuffer>(AutomotivePresets.SelectivityBank(null, "Bank"));
            var lineBuffer = Under<UnityQueue>(AutomotivePresets.LineBuffer(null, "Line Buffer"));
            var shipping = New<UnitySink>("Shipping");
            var sandingSink = New<UnitySink>("Sanding");
            orders.nextElements.Add(buffer); buffer.nextElements.Add(dip); dip.nextElements.Add(transfer);
            transfer.nextElements.Add(booth); booth.nextElements.Add(oven); oven.nextElements.Add(insp);
            insp.nextElements.Add(bank); insp.nextElements.Add(sandingSink); bank.nextElements.Add(lineBuffer);
            lineBuffer.nextElements.Add(shipping);

            var cfg = SceneExtractor.Extract(root).Config;
            cfg.MaxSimulationTime = 4 * 3600;
            cfg.UseFixedSeed = true;
            var clock = new SimClock(11);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(cfg);
            f.StartModel();
            clock.AdvanceClock(4 * 3600);

            double shipped = f.Find("Shipping").GetStatsInputCount(), sanded = f.Find("Sanding").GetStatsInputCount();
            Assert.Greater(shipped, 60, "painted bodies reach the line buffer's exit");
            Assert.Greater(sanded, 0, "about 5 % go to sanding");
            // the bank's crane is a team: a body it has taken out of the bank and not yet set down is in neither
            double onCrane = f.Teams.Values.SelectMany(t => t.Members).Sum(m => m.Carried.Count);
            Assert.AreEqual(f.Find("Inspection").GetStatsOutputCount(),
                            shipped + sanded + f.Find("Bank").GetStatsContentCurrent() + f.Find("Line Buffer").GetStatsContentCurrent() + onCrane, 1e-9,
                            "every inspected body is shipped, sanded, still in the bank or the buffer, or on the bank's crane");
            Assert.LessOrEqual(f.Find("Dip Tank").GetStatsContentMax(), dip.capacity, "the dip tank holds what its path takes");
        }
    }
}
