using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Signals;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Airport
{
    /// <summary>
    /// The Airport pack's presets (GameObject → SimuLean → Airport, the window's Presets): the pieces of a departures
    /// baggage hall, built only from existing elements and settings — a check-in desk (a Multi-Server), an in-line
    /// screening machine (a Conveyor with a fixed distance between bags), a make-up carousel (the cross-belt sorter with plates),
    /// the baggage tractors and trains (Resource Teams) and a two-level screening line (machine, belts and reactions).
    /// Values are generic: a desk's time is a synthetic estimate, the machine's speed and pitch a typical in-line unit's.
    /// Times are given in seconds and converted to the scene clock's unit.
    /// </summary>
    public static class AirportPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Airport + "/";
        public const string DeskModel = "CheckInDesk/CheckInDesk.fbx", ScreenerModel = "BaggageScreener/BaggageScreener.fbx",
                            TractorModel = "BaggageTrain/BaggageTractor.fbx", TrainModel = LibraryPresets.Members + "BaggageTrain.prefab",
                            ReviewModel = "ReceptionDesk/ReceptionDesk.fbx";

        /// <summary>A party's time at a desk (s): mean and standard deviation of a log-normal.</summary>
        public const double DeskTimeMean = 110, DeskTimeSd = 45;

        /// <summary>The screening machine's belt (m, the model's: from its <c>Way_In</c> to its <c>Way_Out</c>), its speed (m/s)
        /// and the distance between the fronts of two bags (m), which sets its capacity: 0.30 / 1.60 is 675 bags an hour.</summary>
        public const float ScreenerLength = 5.5f, ScreenerSpeed = 0.30f, ScreenerPitch = 1.60f, ScreenerBeltHeight = 0.80f;
        /// <summary>The length of a bag that carries no <c>length</c> label (m).</summary>
        public const float BagLength = 0.75f;
        /// <summary>The item label with the machine's result, 1 = the bag needs another look, and the share of bags that get it
        /// (a synthetic estimate).</summary>
        public const string AlarmLabel = "alarm";
        public const string AlarmRecord = AlarmLabel + " = rand() < 0.2";
        public const string LampClear = "Lamp_Clear", LampAlarm = "Lamp_Alarm";

        /// <summary>The carousel (m, m/s): its straights, the radius of its ends and its plates, which close a loop of
        /// <see cref="CarouselPlaces"/> places; where the bags land, the two pick-up points and the way out for left-overs,
        /// each a distance along the loop from the start of its first straight.</summary>
        public const float CarouselStraight = 10.716815f, CarouselRadius = 2f, CarouselPitch = 1f, CarouselSpeed = 0.5f, CarouselDeck = 0.45f,
                           CarouselLanding = 2.7f, CarouselFarPickUp = 22f, CarouselNearPickUp = 7f, CarouselLeftOver = 29f;
        public const int CarouselPlaces = 34;
        /// <summary>The bags on the carousel at which its slide admits no more. A loop with a bag on every place cannot turn, so some
        /// must stay free.</summary>
        public const int CarouselFull = 30;
        /// <summary>The label with the pick-up point of a bag, 0 or 1.</summary>
        public const string SideLabel = "side";

        /// <summary>A baggage train: the carts behind its tractor and its length (m).</summary>
        public const int TrainCarts = 3;
        public const float TrainLength = 16.1f;

        /// <summary>The second level: the time an operator has to clear a bag (s), while it travels the decision belt; the mean and
        /// standard deviation of a review (s, log-normal), the share of the bags cleared (synthetic estimates) and the
        /// operators.</summary>
        public const double DecisionTime = 44, ReviewMean = 22, ReviewSd = 8;
        public const string ClearedShare = "0.6";
        public const int ReviewOperators = 2;
        /// <summary>The belts after the machine: their speed (m/s) and the length of the decision belt (m), on which a bag travels a
        /// little longer than <see cref="DecisionTime"/>.</summary>
        public const float BeltSpeed = 0.5f, DecisionBelt = 23.5f;

        // ------------------------------------------------------------------ the presets

        [SimuLeanPresetIcon(DeskModel)]
        [SimuLeanVariantOf(typeof(UnityMultiServer))]
        [SimuLeanPresetDescription("Check-in desk with its weigh belt: a Multi-Server of one party (log-normal, 110 s, SD 45 s); " +
                                   "the desks of a row stand 2 m apart. Add the agents' team in processBy.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Check-In Desk", false, 10)]
        private static void DeskMenu(MenuCommand cmd) => CheckInDesk(cmd, "Check-In Desk");

        [SimuLeanPresetIcon(ScreenerModel)]
        [SimuLeanVariantOf(typeof(UnityLengthLimitedQueue))]
        [SimuLeanPresetDescription("In-line baggage screening: a 5.5 m Conveyor at 0.30 m/s that takes a bag every 1.60 m (675 " +
                                   "an hour) and marks 20 % with alarm = 1 as they enter; its lamp turns red when one of them leaves.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Baggage Screening Machine", false, 11)]
        private static void ScreenerMenu(MenuCommand cmd) => ScreeningMachine(cmd, "Baggage Screening Machine");

        [SimuLeanPresetIcon(TractorModel)]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Baggage trains: a Resource Team of tractors with three carts, 2 m/s, a load on each cart (up to " +
                                   "three from one place a trip); the carts follow the tractor through the bends of a network.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Baggage Trains", false, 21)]
        private static void TrainsMenu(MenuCommand cmd) => BaggageTrains(cmd, "Baggage Trains");

        [SimuLeanPresetIcon("Suitcases/Suitcase_Large.fbx")]
        [SimuLeanRequires(SimuLeanPacks.Intralogistics)]
        [SimuLeanPresetDescription("Make-up carousel: a loop of 34 plates at 0.5 m/s with its slide. A bag circles until the pick-up " +
                                   "point of its side label takes it: 0 the far one, 22 m along the loop, 1 the near one, 7 m; Reject To takes the bags left over.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Make-Up Carousel", false, 15)]
        private static void CarouselMenu(MenuCommand cmd) => MakeUpCarousel(cmd, "Make-Up Carousel");

        [SimuLeanPresetIcon(ScreenerModel)]
        [SimuLeanPresetDescription("Screening in two levels: the machine marks 20 % of the bags; each travels on while an operator reviews " +
                                   "its image. Cleared in time it goes back to the line, else to the next check.")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Two-Level Screening", false, 40)]
        private static void TwoLevelsMenu(MenuCommand cmd) => TwoLevelScreening(cmd, "Two-Level Screening");

        [SimuLeanPresetIcon(TractorModel)]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Baggage tractors: a Resource Team drawn as electric tractors, 2 m/s; set its travel to Network " +
                                   "for the roads of the apron.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Baggage Tractors", false, 20)]
        private static void TractorsMenu(MenuCommand cmd) => BaggageTractors(cmd, "Baggage Tractors");

        // ------------------------------------------------------------------ builders (public: tests and agents' recipes)

        /// <summary>A check-in desk: a Multi-Server of one party, log-normal of <see cref="DeskTimeMean"/> s (SD
        /// <see cref="DeskTimeSd"/>), the party on the model's occupant place and the agent on its staff place.</summary>
        public static GameObject CheckInDesk(MenuCommand cmd, string name)
        {
            // the log-normal's parameters from its mean and standard deviation, in the clock's unit
            double variance = Math.Log(1 + DeskTimeSd * DeskTimeSd / (DeskTimeMean * DeskTimeMean));
            return LibraryPresets.Station<UnityMultiServer>(cmd, name, m =>
            {
                m.capacity = 1;
                m.delayStrategy = new RandomProcessConfig
                {
                    strategyType = RandomProcessType.LogNormal,
                    logNormalMu = Math.Log(Seconds(DeskTimeMean)) - variance / 2, logNormalSigma = Math.Sqrt(variance),
                };
            }, ("Check-in desk", DeskModel));
        }

        /// <summary>
        /// An in-line screening machine: a Conveyor (<see cref="UnityLengthLimitedQueue"/>) of one lane as long as the model's
        /// belt, which takes a bag only every <see cref="ScreenerPitch"/> m (<c>entryPitch</c>). The element stands at the
        /// machine's centre and its lane ends at the model's exit. Each bag gets its result as it enters
        /// (<see cref="AlarmRecord"/>); one view-only reaction shows the last bag's on the lamps: <see cref="LampAlarm"/> when
        /// it leaves with the label at 1, else <see cref="LampClear"/> (lit until the first bag leaves: the other starts hidden).
        /// </summary>
        public static GameObject ScreeningMachine(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            var lane = LibraryPresets.AddElement<UnityLengthLimitedQueue>(go);
            lane.laneLengths = new List<float> { ScreenerLength };
            lane.speed = Speed(ScreenerSpeed);
            lane.entryPitch = ScreenerPitch;
            lane.defaultItemLength = BagLength;
            lane.itemHeight = ScreenerBeltHeight;
            lane.entryLabels = new List<string> { AlarmRecord };
            var exit = new GameObject("Belt Exit");
            exit.transform.SetParent(go.transform, false);
            exit.transform.localPosition = new Vector3(ScreenerLength / 2f, 0f, 0f);
            lane.laneOrigin = exit.transform;
            LibraryPresets.AddModel(go, ("Baggage screening machine", ScreenerModel));
            var look = go.GetComponent<StationModel>();
            look.hiddenParts = new List<string> { LampAlarm };
            look.Rebuild();
            Lamps(go, lane, "Screening Result", (LampAlarm, $"item.{AlarmLabel} != 1"), (LampClear, $"item.{AlarmLabel} == 1"));
            Undo.RegisterCreatedObjectUndo(go, "Create " + go.name);
            Selection.activeObject = go;
            return go;
        }

        /// <summary>The baggage tractors: the team of the library's tow tractors with the airport's model.</summary>
        public static GameObject BaggageTractors(MenuCommand cmd, string name)
        {
            var go = LibraryPresets.Team(cmd, name, "tugger");
            var model = LibraryModels.LoadOrWarn(TractorModel, "airport presets");
            if (model != null) go.GetComponent<UnityResourceTeam>().memberPrefab = model;
            return go;
        }

        /// <summary>The baggage trains: a team whose members are a tractor with its carts, a place for a load on each
        /// (<c>capacity</c> and <c>rounds</c>). On a network with traffic
        /// control, its <c>vehicleLength</c> is <see cref="TrainLength"/>: without traffic a length is ignored, so it is not set.</summary>
        public static GameObject BaggageTrains(MenuCommand cmd, string name)
        {
            var go = LibraryPresets.Team(cmd, name, "baggage train");
            var team = go.GetComponent<UnityResourceTeam>();
            team.capacity = TrainCarts;
            team.rounds = SimuLean.Resources.RoundRule.SamePickUp;
            return go;
        }

        /// <summary>
        /// A make-up carousel: the cross-belt sorter (<see cref="UnityCrossBeltSorter"/>) with a carousel's sizes, plates and speed,
        /// its two pick-up points without a chute, and the slide that feeds it. A bag circles, with no limit of rounds, until
        /// what stands at the point of its <see cref="SideLabel"/> takes it: Next Elements are the two points, <c>rejectTo</c> the
        /// left-over shelf, which takes a bag whose <c>nodest</c> is set to 1 as it circles. The slide admits a bag while the carousel holds fewer than
        /// <see cref="CarouselFull"/>.
        /// </summary>
        public static GameObject MakeUpCarousel(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var sorter = Child<UnityCrossBeltSorter>(root, "Loop", Vector3.zero);
            sorter.straightLength = CarouselStraight;
            sorter.curveRadius = CarouselRadius;
            sorter.carrierPitch = CarouselPitch;
            sorter.speed = Speed(CarouselSpeed);
            sorter.inductionPosition = CarouselLanding;
            sorter.chutePositions = new List<float> { CarouselFarPickUp, CarouselNearPickUp };
            sorter.chuteRoutes = new List<string> { "0", "1" };
            sorter.chuteLength = 0f;
            sorter.rejectPosition = CarouselLeftOver;
            sorter.rejectLength = 0f;
            sorter.maxRounds = 1000000;
            sorter.routeLabel = SideLabel;
            sorter.defaultItemLength = BagLength;
            sorter.carrier = SorterCarrier.Plate;
            sorter.deckHeight = CarouselDeck;
            sorter.beltWidth = 1f;
            sorter.Rebuild();

            // the slide lands along the way the plates move
            const float turn = 45f, length = 4f, rise = 1.6f;
            Vector3 along = Quaternion.Euler(0f, -turn, 0f) * Vector3.right;
            float edge = (sorter.beltWidth / 2f + CrossBeltSorterMesh.RailOffset) / Mathf.Sin(turn * Mathf.Deg2Rad);
            var slide = Belt(root, "Slide", new Vector3(CarouselLanding, 0f, 0f) - along * (edge + length), -turn, 1f, CarouselDeck + rise,
                             ConveyorSegment.Incline(length, -rise));
            slide.inputStrategy.strategyType = InputStrategyType.Condition;
            slide.inputStrategy.condition = string.Join(" + ", sorter.PartNames().Prepend(slide.name).Select(n => $"content('{n.Replace("'", "''")}')")) + $" < {CarouselFull}";
            // no bag lands as a left-over, whatever the sorter it comes from wrote on it
            slide.entryLabels = new List<string> { sorter.noDestinationLabel + " = 0" };
            slide.nextElements.Add(sorter);
            return Done(root);
        }

        /// <summary>
        /// Screening in two levels, the second while the bag travels. The machine marks the bags to look at
        /// (<see cref="AlarmLabel"/>); a Separator sends a copy of each — its image — to the operators and the bag to the decision
        /// belt. The operator's decision is a message with the bag's own <c>shown</c> time, for which the bag waits as it travels: at
        /// the belt's end a bag whose clearance came in time joins the clear ones, any other goes on to the next check. An image not
        /// taken in time is dropped. Feed the machine and connect <i>Clear Bags</i> and <i>To Next Check</i>.
        /// </summary>
        public static GameObject TwoLevelScreening(MenuCommand cmd, string name)
        {
            var root = Root(cmd, name);
            var machine = ScreeningMachine(new MenuCommand(root), Free(name + " Machine")).GetComponent<UnityLengthLimitedQueue>();
            float exit = ScreenerLength / 2f, start = exit + 1f, end = start + DecisionBelt;
            string limit = Num(Seconds(DecisionTime));

            // the image is the split's copy: made at the split, after the bag was shown there
            var split = Child<UnitySeparator>(root, "Image Split", new Vector3(exit + 0.5f, 0f, 0f));
            split.mode = SeparatorMode.Split;
            split.splitQuantity = new RandomProcessConfig { strategyType = RandomProcessType.Expression, expression = $"item.{AlarmLabel} == 1 ? 2 : 1" };
            split.entryLabels = new List<string> { "shown = now()", $"limit = now() + {limit}", $"review = {LogNormal(ReviewMean, ReviewSd)}",
                                                   $"ok = rand() < {ClearedShare} ? 1 : 0", "cleared = 0" };
            Route(split, $"item.created >= item.shown ? 2 : item.{AlarmLabel} == 1 ? 1 : 0");

            var decision = Belt(root, "Decision Belt", new Vector3(start, 0f, 0f), 0f, BeltSpeed, ScreenerBeltHeight, ConveyorSegment.Straight(DecisionBelt));
            const float aside = 3f, radius = 1f;
            // the turns at the end of the decision belt and where the cleared bags come back to the line
            var divert = Corner(root, "Divert", new Vector3(end + 0.5f, 0f, 0f));
            Route(divert, "item.cleared == 1 ? 0 : 1");
            var merge = Corner(root, "Merge", new Vector3(end + 0.5f, 0f, aside));
            var line = Belt(root, "Clear Line", new Vector3(exit + 0.5f, 0f, 0.5f), -90f, BeltSpeed, ScreenerBeltHeight,
                            ConveyorSegment.Straight(aside - 0.5f - radius), ConveyorSegment.Arc(radius, 90f, true),
                            ConveyorSegment.Straight(DecisionBelt + 0.5f - radius));
            var back = Belt(root, "Cleared Belt", new Vector3(end + 0.5f, 0f, 0.5f), -90f, BeltSpeed, ScreenerBeltHeight, ConveyorSegment.Straight(aside - 1f));
            var clear = Belt(root, "Clear Bags", new Vector3(end + 1f, 0f, aside), 0f, BeltSpeed, ScreenerBeltHeight, ConveyorSegment.Straight(3f));
            var next = Belt(root, "To Next Check", new Vector3(end + 1f, 0f, 0f), 0f, BeltSpeed, ScreenerBeltHeight, ConveyorSegment.Straight(3f));

            var images = Child<UnityQueue>(root, "Images", new Vector3(exit + 1f, 0f, -4f));
            images.capacity = 1000;
            images.maxWait = "limit - now()";
            images.onTimeout = SimuLean.TimeoutAction.Reroute;
            Count(images, "{n} images waiting");
            var review = Child<UnityMultiServer>(root, "Image Review", new Vector3(exit + 8f, 0f, -4f));
            review.capacity = ReviewOperators;
            // a review ends at the limit: the bag is at the end of its belt by then
            review.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Expression, expression = "min(review, max(0, limit - now()))" };
            LibraryPresets.AddModel(review.gameObject, ("Review desk", ReviewModel));
            Count(review, "{n} images in review");
            var seen = Child<UnitySink>(root, "Images Reviewed", new Vector3(exit + 11f, 0f, -4f));
            var dropped = Child<UnitySink>(root, "Images Dropped", new Vector3(exit + 1f, 0f, -7f));
            images.timeoutTarget = dropped;

            machine.nextElements.Add(split);
            split.nextElements.AddRange(new SElement[] { line, decision, images });
            images.nextElements.Add(review);
            review.nextElements.Add(seen);
            decision.nextElements.Add(divert);
            Join(divert, decision, false, 0f);
            Join(divert, back, true, -90f);
            Join(divert, next, true, 0f);
            line.nextElements.Add(merge);
            back.nextElements.Add(merge);
            Join(merge, line, false, 0f);
            Join(merge, back, false, -90f);
            Join(merge, clear, true, 0f);
            divert.RebuildBody();
            merge.RebuildBody();

            // named after an element, whose name is its own: two of these never clear each other's bags
            string message = decision.name + " Cleared";
            var decided = Reaction(root, "Decided", review, SignalKind.ProcessEnded, "item.ok == 1 && now() < item.limit");
            decided.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SendMessage, message = message, value = "item.shown" });
            var await = Reaction(root, "Await Decision", decision, SignalKind.ItemEntered, "");
            await.actions.Add(new UnityReaction.ActionSpec
            {
                kind = ReactionActionKind.WaitForSignal, waitSignal = SignalKind.Message, message = message, until = "signal.value == item.shown",
                duration = Seconds(DecisionTime),
            });
            await.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemLabel, name = "cleared", value = "1", onlyIf = "signal.timedOut != 1" });
            return Done(root);
        }

        // ------------------------------------------------------------------ helpers

        private static GameObject Root(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            return root;   // registered for undo once complete (Done)
        }

        private static GameObject Done(GameObject root)
        {
            PresetGroup.Mark(root);
            Undo.RegisterCreatedObjectUndo(root, "Create " + root.name);
            Selection.activeObject = root;
            return root;
        }

        // an element of the preset: its name starts with the preset's, a second one gets a number
        private static T Child<T>(GameObject root, string name, Vector3 at, float yaw = 0f) where T : SElement
        {
            var go = new GameObject(Free($"{root.name} {name}"));
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return LibraryPresets.AddElement<T>(go);
        }

        // a belt that starts at a point and heads along the element's X
        private static UnityLengthLimitedQueue Belt(GameObject root, string name, Vector3 start, float yaw, float metresPerSecond, float height,
                                                    params ConveyorSegment[] segments)
        {
            // a plain straight bed is drawn back from its element, one of several pieces on from its own start
            bool shaped = ConveyorShape.IsShaped(segments);
            float length = ConveyorShape.Length(segments);
            var lane = Child<UnityLengthLimitedQueue>(root, name, shaped ? start : start + Quaternion.Euler(0f, yaw, 0f) * Vector3.right * length, yaw);
            lane.laneLengths = new List<float> { length };
            lane.speed = Speed(metresPerSecond);
            lane.defaultItemLength = BagLength;
            lane.gap = 0.3f;
            var go = new GameObject("Belt");
            go.transform.SetParent(lane.transform, false);
            var bed = go.AddComponent<UnityRollerConveyor>();
            bed.surface = ConveyorSurface.Belt;
            bed.width = 1f;
            bed.bedHeight = height;
            lane.itemHeight = height;
            if (shaped)
            {
                go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);   // a bed runs along its Z
                bed.segments = segments.ToList();
            }
            lane.FitLaneViews();
            bed.Rebuild();
            return lane;
        }

        // a turning deck as wide as the belts it joins
        private static UnityTransfer Corner(GameObject root, string name, Vector3 at)
        {
            var t = Child<UnityTransfer>(root, name, at);
            t.moduleLength = t.moduleWidth = 1f;
            t.bedHeight = ScreenerBeltHeight;
            t.speed = Speed(BeltSpeed);
            t.liftTime = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = Seconds(global::SimuLean.Transfer.DefaultLiftTime) };
            return t;
        }

        private static void Join(UnityTransfer corner, SElement belt, bool output, float heading)
        {
            corner.ports.Add(new TransferPort { element = belt, output = output, heading = heading, width = 1f });
            if (output) corner.nextElements.Add(belt);
        }

        private static void Route(SElement element, string expression)
        {
            element.outputStrategy.strategyType = OutputStrategyType.Expression;
            element.outputStrategy.routingExpression = expression;
        }

        // items counted, not drawn: an image is no thing on the floor
        private static void Count(SElement element, string text)
        {
            var label = element.gameObject.AddComponent<UnityElementLabel>();
            label.text = text;
            label.hideItems = true;
        }

        private static UnityReaction Reaction(GameObject root, string name, SElement source, SignalKind signal, string condition)
        {
            var go = new GameObject(FreeReactionName($"{root.name} {name}"));
            go.transform.SetParent(root.transform, false);
            var r = go.AddComponent<UnityReaction>();
            r.sources = new List<SElement> { source };
            r.signal = signal;
            r.condition = condition;
            r.actions = new List<UnityReaction.ActionSpec>();
            return r;
        }

        private static string Free(string wanted)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<SElement>(true).Where(e => e != null).Select(e => e.name));
            if (!taken.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        // a log-normal by its mean and standard deviation (s) as an expression in the clock's unit
        private static string LogNormal(double mean, double sd)
        {
            double variance = Math.Log(1 + sd * sd / (mean * mean));
            return $"exp(normal({Num(Math.Log(Seconds(mean)) - variance / 2)}, {Num(Math.Sqrt(variance))}))";
        }

        private static string Num(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        private static float Speed(double metresPerSecond) => (float)(metresPerSecond / Seconds(1));

        // a view-only reaction of the machine: as a bag leaves, each lamp is hidden when its condition holds, else shown
        private static void Lamps(GameObject machine, SElement source, string name, params (string lamp, string hiddenIf)[] lamps)
        {
            var go = new GameObject(FreeReactionName(name));
            go.transform.SetParent(machine.transform, false);
            var r = go.AddComponent<UnityReaction>();
            r.sources = new List<SElement> { source };
            r.signal = SignalKind.ItemExited;
            r.timing = SignalDelivery.Immediate;
            r.actions = new List<UnityReaction.ActionSpec>();
            foreach (var (lamp, hiddenIf) in lamps)
            {
                r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.ShowPart, part = lamp });
                r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.HidePart, part = lamp, onlyIf = hiddenIf });
            }
        }

        private static string FreeReactionName(string wanted)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<UnityReaction>(true).Where(r => r != null).Select(r => r.gameObject.name));
            if (!taken.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        private static double Seconds(double seconds)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return seconds / unit;
        }
    }
}
