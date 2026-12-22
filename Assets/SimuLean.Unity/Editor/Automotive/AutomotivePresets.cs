using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Automotive
{
    /// <summary>
    /// The Automotive pack's presets (GameObject → SimuLean → Automotive, the window's Presets): the pieces of a car plant
    /// built only from existing elements and settings, as the example <c>Automotive_Plant</c> uses them — a dip tank and a
    /// curing oven (Delays drawn with the pieces of their kit, roofs open), a body paint booth and a paint
    /// inspection on the paint tunnel (roof and glazing hidden), skid conveyors and turntables, the body-shop and final-line
    /// buffers (bodies in a line on their skids), the paced final assembly line (skillets and hangers, the fitted parts
    /// hidden in the body), a part sequencer and a selectivity bank. Times are seconds converted to the scene clock's unit;
    /// lengths are metres. The general transfer conveyor is Core (<see cref="LibraryPresets"/>).
    /// </summary>
    public static class AutomotivePresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Automotive + "/";

        public const string DipEntry = "DipTank/DipTank_Entry.fbx", DipModule = "DipTank/DipTank_Module.fbx", DipExit = "DipTank/DipTank_Exit.fbx";
        public const string OvenEntry = "CuringOven/Oven_Entry.fbx", OvenExit = "CuringOven/Oven_Exit.fbx", OvenModule = "CuringOven/Oven_Module_6m.fbx",
                            OvenDoor = "CuringOven/Oven_Module_6m_Door.fbx", OvenWindow = "CuringOven/Oven_Module_6m_Window.fbx",
                            OvenTurn = "CuringOven/Oven_Turn.fbx";
        public const string Tunnel = "PaintTunnel/PaintTunnel.fbx", Skid = "SkidConveyor/Skid.fbx", Turntable = "SkidConveyor/Turntable.fbx",
                            RollerBed = "SkidConveyor/RollerBed_6m.fbx";
        public const string Skillet = "AssemblyCarriers/Skillet.fbx", Hanger = "AssemblyCarriers/OverheadHanger.fbx";
        /// <summary>The seats of one car as fitted (both front seats and the rear bench, one model) and the CarBody node it
        /// goes on: the front row's centre on the cabin floor.</summary>
        public const string SeatSet = "JisSeats/SeatSet.fbx", SeatSocket = "SeatSocket";
        public const string StoreBay = "BodyStore/BodyStore_Bay.fbx", StoreEnd = "BodyStore/BodyStore_End.fbx",
                            StoreRail = "BodyStore/BodyStore_Rail.fbx", StoreCrane = "BodyStore/BodyStore_Crane.fbx";

        /// <summary>A body store bay's length along the aisle (m): one compartment per level on each wall.</summary>
        public const float StoreBayLength = 5.4f;
        /// <summary>Compartments of a body store bay (4 levels × 2 walls): a selectivity bank lane per bay.</summary>
        public const int StoreBaySlots = 8;
        /// <summary>The store rail's segment length (m).</summary>
        public const float StoreRailLength = 6f;
        /// <summary>Where the crane stands to take a body in or hand it out: this far beyond the store's frames (m).</summary>
        public const float StoreApron = 4f;
        /// <summary>The store's level 1 seat, the conveyor's roller top (m): the height of the infeed and outfeed.</summary>
        public const float StoreSeat = 0.5f;
        /// <summary>The child that holds the body store's pieces (the bank's slots root), the bank's crane team (a child of the
        /// bank) and the points where the crane takes bodies in and hands them out (children of the bank).</summary>
        public const string StoreRoot = "Body Store", StoreCraneName = "Store Crane", StoreInfeedPoint = "Store Infeed",
                            StoreOutfeedPoint = "Store Outfeed";
        /// <summary>The body store crane's travel along the aisle (m/s; Straight travel, its lift included) and the time its
        /// shuttle takes to take or set down a body (s): the team's speed and its member's load / unload times.</summary>
        public const float StoreCraneSpeed = 3f, StoreCraneForkTime = 6f;

        /// <summary>The kits' module length (m): a dip tank or oven module tiles 6 m of the run.</summary>
        public const float ModuleLength = 6f;
        /// <summary>Modules of a placed dip tank (13: a 78 m bath between its entry and exit slopes).</summary>
        public const int DipModules = 13;
        /// <summary>Modules in each of a placed oven's two rows (11: 66 m out, a U-turn, 66 m back).</summary>
        public const int OvenRowModules = 11;
        /// <summary>Distance between the oven's two rows (m): its two crossover modules (12 m) span the rows' outer walls.</summary>
        public const float OvenRowGap = 8.1f;
        /// <summary>Half the width of the oven outside its walls (m): the crossover's centre line beyond a row's end.</summary>
        public const float OvenHalfWidth = 1.95f;
        /// <summary>The Oven_Turn piece: half its 6.8 m square, and its table centre's (<c>Path_1</c>) distance along its
        /// local +Z from its pivot.</summary>
        public const float OvenTurnHalf = 3.4f, OvenTurnPath = 3.1f;
        /// <summary>A body on its skid takes 6 m of a conveyor (the skid gap): the bodies' separation.</summary>
        public const float SkidGap = 6f;
        /// <summary>Parts a roofed kit piece and a tunnel hide so the bodies inside show from above.</summary>
        public static readonly string[] OpenRoof = { "Roof" };
        public static readonly string[] OpenTunnel = { "Roof", "Glazing" };
        /// <summary>The name of the child a paced line's stations show as the fitted parts: an empty object, so the parts
        /// fitted into a body (powertrain, kits) are hidden in it instead of sticking out.</summary>
        public const string FittedHidden = "Fitted Parts Hidden";

        // ------------------------------------------------------------------ the presets

        [SimuLeanPresetIcon(DipModule)]
        [SimuLeanVariantOf(typeof(UnityDelay))]
        [SimuLeanPresetDescription("Pretreatment dip tank: a Delay of 600 s drawn with its kit (13 modules, roof open), " +
                                   "holding as many bodies as its kit takes a skid gap apart (15).")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Dip Tank", false, 10)]
        private static void DipTankMenu(MenuCommand cmd) => DipTank(cmd, "Dip Tank", DipModules);

        [SimuLeanPresetIcon(OvenWindow)]
        [SimuLeanVariantOf(typeof(UnityDelay))]
        [SimuLeanPresetDescription("Curing oven: a Delay of 900 s drawn with a U-turn oven (2 rows of 11 modules, " +
                                   "crossover, roofs open), its bodies 5.4 m apart.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Curing Oven", false, 12)]
        private static void CuringOvenMenu(MenuCommand cmd) => CuringOven(cmd, "Curing Oven", OvenRowModules);

        [SimuLeanPresetIcon(Tunnel)]
        [SimuLeanVariantOf(typeof(UnityMultiServer))]
        [SimuLeanPresetDescription("Body paint booth: a Multi-Server (38-42-48 s) in the paint tunnel, roof and glazing hidden, a " +
                                   "setup on a colour change (20 s) and a reaction painting each body its colour as it enters.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Body Paint Booth", false, 11)]
        private static void PaintBoothMenu(MenuCommand cmd) => BodyPaintBooth(cmd, "Body Paint Booth");

        [SimuLeanPresetIcon("InspectionStation/InspectionStation.fbx")]
        [SimuLeanVariantOf(typeof(UnityMultiServer))]
        [SimuLeanPresetDescription("Paint inspection: a Multi-Server (30 s) in the paint tunnel, roof and glazing hidden; about 5 % " +
                                   "are marked defect = 1 and sent to output 1 (sanding), the rest to output 0.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Paint Inspection", false, 13)]
        private static void InspectionMenu(MenuCommand cmd) => PaintInspection(cmd, "Paint Inspection");

        [SimuLeanPresetIcon(RollerBed)]
        [SimuLeanVariantOf(typeof(UnityLengthLimitedQueue))]
        [SimuLeanPresetDescription("Skid conveyor: a Conveyor (12 m, 0.25 m/s) of bodies a skid gap apart on roller beds.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Skid Conveyor", false, 15)]
        private static void SkidConveyorMenu(MenuCommand cmd) => SkidConveyor(cmd, "Skid Conveyor", 12f);

        [SimuLeanPresetIcon(Turntable)]
        [SimuLeanVariantOf(typeof(UnityMultiServer))]
        [SimuLeanPresetDescription("Skid turntable: a one-body Multi-Server (12 s) whose deck turns the body 90°.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Skid Turntable", false, 16)]
        private static void SkidTurntableMenu(MenuCommand cmd) => SkidTurntable(cmd, "Skid Turntable");

        [SimuLeanPresetIcon(Skid)]
        [SimuLeanVariantOf(typeof(UnityQueue))]
        [SimuLeanPresetDescription("Body-shop buffer: a Queue of 6 bodies in a line 5 m apart; " +
                                   "each body is put on a skid as it enters and keeps it downstream.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Body Buffer", false, 1)]
        private static void BodyBufferMenu(MenuCommand cmd) => BodyBuffer(cmd, "Body Buffer");

        [SimuLeanPresetIcon(Skid)]
        [SimuLeanVariantOf(typeof(UnityQueue))]
        [SimuLeanPresetDescription("Final-line buffer: a Queue of 3 bodies in a line 5.5 m apart, " +
                                   "in front of the final assembly line.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Line Buffer", false, 2)]
        private static void LineBufferMenu(MenuCommand cmd) => LineBuffer(cmd, "Line Buffer");

        [SimuLeanPresetIcon(Skillet)]
        [SimuLeanVariantOf(typeof(UnityPacedLine))]
        [SimuLeanRequires(SimuLeanPacks.Manufacturing)]
        [SimuLeanPresetDescription("Final assembly: a Paced Line of 20 positions 6 m apart, takt 60 s, six stations (trim, wiring, " +
                                   "marriage, glazing, seats, wheels), skillets with a hanger section, fitted parts hidden.")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Final Assembly Line", false, 30)]
        private static void FinalLineMenu(MenuCommand cmd) => FinalAssemblyLine(cmd, "Final Assembly Line");

        [SimuLeanPresetIcon("BufferBox/BufferBox.fbx")]
        [SimuLeanVariantOf(typeof(UnityResequencingBuffer))]
        [SimuLeanRequires(SimuLeanPacks.Manufacturing)]
        [SimuLeanPresetDescription("Part sequencer: 4 lanes of 3 putting a supplier's parts back in vehicle order for a line station.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Part Sequencer", false, 32)]
        private static void SequencerMenu(MenuCommand cmd) => PartSequencer(cmd, "Part Sequencer");

        [SimuLeanPresetIcon(StoreCrane)]
        [SimuLeanVariantOf(typeof(UnityResequencingBuffer))]
        [SimuLeanRequires(SimuLeanPacks.Manufacturing)]
        [SimuLeanPresetDescription("Selectivity bank: 6 lanes of 8 painted bodies restoring the sequence; a high-bay store " +
                                   "with its stacker crane team.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Selectivity Bank", false, 20)]
        private static void BankMenu(MenuCommand cmd) => SelectivityBank(cmd, "Selectivity Bank");

        [SimuLeanPresetIcon(RollerBed)]
        [SimuLeanVariantOf(typeof(UnityResequencingBuffer))]
        [SimuLeanRequires(SimuLeanPacks.Manufacturing)]
        [SimuLeanPresetDescription("Colour bank: conveyor lanes forming colour runs.")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Colour Bank", false, 22)]
        private static void ColourBankMenu(MenuCommand cmd) => ColourBank(cmd, "Colour Bank");

        [SimuLeanPresetIcon(StoreCrane)]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Cranes")]
        [SimuLeanPresetDescription("Body store crane: one stacker crane carrying a body store's bodies.")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Body Store Cranes", false, 21)]
        private static void StoreCraneMenu(MenuCommand cmd) => BodyStoreCrane(cmd, "Body Store Cranes");

        // ------------------------------------------------------------------ builders (public: tests and agents' recipes)

        /// <summary>
        /// A dip tank: a Delay of 600 s drawn with its kit — the entry slope, <paramref name="modules"/> straight modules and
        /// the exit slope, in a row along +X ending 3 m past the element (the scene's layout) — its items in a line a skid gap
        /// apart. Each kit piece hides its <c>Roof</c>. Its capacity is the bodies its kit holds a skid gap apart
        /// (<see cref="CapacityOfKit"/>).
        /// </summary>
        public static GameObject DipTank(MenuCommand cmd, string name, int modules)
        {
            var go = NewElement<UnityDelay>(cmd, name, out var d);
            d.delayStrategy = Constant(600);
            d.layoutMode = QueueLayoutMode.Line;
            d.separation = SkidGap;
            d.itemView = DelayItemView.Conveyor;   // the bodies ride the kit's Path_n down into the bath, along its floor and out
            OwnLook(go);
            float start = ModuleLength * 0.5f - ModuleLength * modules;   // the last module ends at +3, the exit slope after it
            KitPiece(go, "Dip Tank Entry", DipEntry, new Vector3(start, 0f, 0f), 90f);
            for (int i = 0; i < modules; i++)
                KitPiece(go, $"Dip Tank Module {i + 1}", DipModule, new Vector3(start + ModuleLength * i, 0f, 0f), 90f);
            KitPiece(go, "Dip Tank Exit", DipExit, new Vector3(start + ModuleLength * modules, 0f, 0f), 90f);
            d.capacity = CapacityOfKit(modules, d.separation);
            Done(go);
            return go;
        }

        /// <summary>
        /// A U-turn curing oven: a Delay of 900 s drawn with a kit of two rows of <paramref name="rowModules"/> modules — the
        /// entry row behind the element (−Z, <see cref="OvenRowGap"/> away), a crossover at the far end, the exit row on the
        /// element's —, its items in a line 5.4 m apart folding back after a row. The entry row has a door module
        /// and an inspection window, the exit row windows; every piece hides its <c>Roof</c>. No capacity (every body its own
        /// cure).
        /// </summary>
        public static GameObject CuringOven(MenuCommand cmd, string name, int rowModules)
        {
            var go = NewElement<UnityDelay>(cmd, name, out var d);
            d.delayStrategy = Constant(900);
            d.layoutMode = QueueLayoutMode.Line;
            d.separation = 5.4f;
            d.lineLength = rowModules * d.separation;   // the plain layout, if the conveyor view is switched off
            d.itemView = DelayItemView.Conveyor;          // the bodies ride the pieces' Path_n in chain order, turning on the tables
            d.conveyor.tablePart = "Table";
            OwnLook(go);
            float end = ModuleLength * 0.5f;                        // the rows' open end, where the vestibules are
            float west = end - ModuleLength * rowModules;           // the rows' far end, where the turning chambers are
            float turnX = west - OvenTurnHalf;                      // the turning chambers' table centres
            // the pieces in chain order (the conveyor view follows the children's Path_n in hierarchy order):
            // the entry row (-Z), running along -X
            KitPiece(go, "Oven Entry", OvenEntry, new Vector3(end, 0f, -OvenRowGap), -90f);
            for (int i = 0; i < rowModules; i++)
            {
                string model = i == rowModules / 2 ? OvenDoor : i == rowModules / 2 + 2 ? OvenWindow : OvenModule;
                KitPiece(go, $"Oven Module N{i + 1}", model, new Vector3(end - ModuleLength * i, 0f, -OvenRowGap), -90f);
            }
            // two turning chambers at the far end: their tables turn each body from the entry row across to the exit row
            KitPiece(go, "Oven Turn 1", OvenTurn, new Vector3(turnX + OvenTurnPath, 0f, -OvenRowGap), -90f);
            KitPiece(go, "Oven Turn 2", OvenTurn, new Vector3(turnX - OvenTurnPath, 0f, 0f), 90f);
            // the rails across the gap between the two chambers (a roller bed stretched to it: no path point of its own)
            OvenCrossover(go.transform, turnX);
            // the exit row (the element's), running along +X, windows where the camera passes
            for (int i = 0; i < rowModules; i++)
                KitPiece(go, $"Oven Module S{i + 1}", OvenWindow, new Vector3(west + ModuleLength * i, 0f, 0f), 90f);
            KitPiece(go, "Oven Exit", OvenExit, new Vector3(end, 0f, 0f), 90f);
            Done(go);
            return go;
        }

        /// <summary>The child of a curing oven that lays rails across the gap between its two turning chambers.</summary>
        public const string OvenCrossoverName = "Oven Crossover";

        // the crossover rails: a roller bed strip along the element's +Z from the entry-row chamber's wall to the exit-row one's
        private static void OvenCrossover(Transform oven, float turnX)
        {
            var go = new GameObject(OvenCrossoverName);
            go.transform.SetParent(oven, false);
            go.transform.localPosition = new Vector3(turnX, 0f, -OvenRowGap + OvenTurnHalf);
            var strip = go.AddComponent<UnityModularStrip>();
            strip.segment = Load(RollerBed);
            strip.segmentLength = ModuleLength;
            strip.combine = false;
            strip.length = OvenRowGap - 2f * OvenTurnHalf;
            strip.Rebuild();
        }

        /// <summary>A body paint booth: a Multi-Server of one body, triangular 38-42-48 s, in the paint tunnel with its roof and
        /// glazing hidden; a setup of 20 s when the <c>colour</c> label changes (not the first); and a reaction (a child, its
        /// name unique among the scene's reactions) that sets each body's look to its <c>colour</c> as it enters (Immediate),
        /// so the body is painted inside the booth.</summary>
        public static GameObject BodyPaintBooth(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityMultiServer>(cmd, name, out var m);
            m.capacity = 1;
            m.delayStrategy = Triangular(38, 42, 48);
            m.setup.when = SetupWhen.LabelChange;
            m.setup.label = "colour";
            m.setup.setupFirst = false;
            m.setup.time = Constant(20);
            TunnelLook(go, ("Paint booth", "PaintBooth/PaintBooth.fbx"));
            go.AddComponent<MachineStateView>();
            ColourReaction(go, m);
            RideReactions(go, m, "Booth");
            Done(go);
            return go;
        }

        /// <summary>A paint inspection: a Multi-Server of one body, 30 s, in the paint tunnel with its roof and glazing hidden;
        /// each body gets <c>defect = pick(95, 0, 5, 1)</c> as it enters and leaves by output 1 when defective (sanding),
        /// else output 0.</summary>
        public static GameObject PaintInspection(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityMultiServer>(cmd, name, out var m);
            m.capacity = 1;
            m.delayStrategy = Constant(30);
            m.entryLabels = new List<string> { "defect = pick(95, 0, 5, 1)" };
            m.outputStrategy.strategyType = OutputStrategyType.Expression;
            m.outputStrategy.routingExpression = "item.defect == 1 ? 1 : 0";
            TunnelLook(go, ("Vision inspection", "InspectionStation/InspectionStation.fbx"));
            go.AddComponent<MachineStateView>();
            RideReactions(go, m, "Inspection");
            Done(go);
            return go;
        }

        /// <summary>A body's length on its skid (m): the item length of a skid conveyor; with <see cref="SkidConveyorGap"/> a skid gap.</summary>
        public const float SkidBodyLength = 4.9f, SkidConveyorGap = SkidGap - SkidBodyLength;
        /// <summary>A body's pivot above the floor on a skid conveyor (m): the roller top plus the body above its skid's root.</summary>
        public const float SkidConveyorItemHeight = StoreSeat + 0.19f;
        /// <summary>The child of a skid conveyor that draws its roller beds (fitted to the lane's length).</summary>
        public const string SkidRails = "Skid Rails";
        /// <summary>The skid turntable's turn time (s), the time its deck takes to turn back to the incoming rails (s) and the
        /// share of the turn time a body takes to ride onto the deck.</summary>
        public const float TurntableTime = 12f, TurntableReturn = 1f, TurntableRideIn = 0.35f;

        /// <summary>
        /// A skid conveyor: a Conveyor (<see cref="UnityLengthLimitedQueue"/>, one lane of <paramref name="length"/> m) at
        /// 0.25 m/s for bodies on skids — each 4.9 m long and a skid gap (6 m) from the next, so the length sets how many it
        /// holds — drawn as the skid roller beds (<see cref="SkidRails"/>, a strip of <see cref="RollerBed"/> modules stretched
        /// to the lane, refitted when the lane's length changes). Its origin is the lane's exit, the flow along its +X.
        /// </summary>
        public static GameObject SkidConveyor(MenuCommand cmd, string name, float length)
        {
            var go = NewElement<UnityLengthLimitedQueue>(cmd, name, out var q);
            q.laneLengths = new List<float> { length };
            q.speed = 0.25f;
            q.defaultItemLength = SkidBodyLength;
            q.gap = SkidConveyorGap;
            q.lengthLabel = "";
            q.itemHeight = SkidConveyorItemHeight;
            var rails = new GameObject(SkidRails);
            rails.transform.SetParent(go.transform, false);
            var strip = rails.AddComponent<UnityModularStrip>();
            strip.segment = Load(RollerBed);
            strip.segmentLength = ModuleLength;
            strip.combine = false;
            q.FitLaneViews();
            Done(go);
            return go;
        }

        /// <summary>
        /// A skid turntable: a Multi-Server of one body, <see cref="TurntableTime"/> s, drawn as the library's skid turntable
        /// (its deck's rails along the element's +X at rest, the flow coming in), the body put on the deck's
        /// <c>Place_Occupant_Stand_0</c>. One view-only reaction under it, on <c>ProcessStarted</c> (<see cref="TurnReaction"/>): once the
        /// body before it has rolled off the deck (it leaves on the conveyor after it, its rear over the deck for a while), the
        /// deck turns back to the incoming rails as the body starts to ride on, then the body is attached and turned 90° (to
        /// the right; a negative amount turns left) over the rest of the turn time and let go there. The deck stays turned
        /// after a body leaves — never turning under a body still on it — until the next one comes. A body on the table keeps
        /// it, so the conveyor before it waits.
        /// </summary>
        public static GameObject SkidTurntable(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityMultiServer>(cmd, name, out var m);
            m.capacity = 1;
            m.delayStrategy = Constant(TurntableTime);
            var sm = go.AddComponent<StationModel>();
            var model = LibraryModels.LoadOrWarn(Turntable, "automotive presets");
            if (model != null) sm.options.Add(new StationModel.Option { name = "Skid turntable", model = model });
            sm.selected = 0;
            sm.modelYaw = 90f;   // the deck's rails (its local Z) along the element's +X: in line with the conveyor coming in
            sm.Rebuild();
            m.inItemPosition = sm.Instance != null ? Part(sm.Instance, "Place_Occupant_Stand_0") : null;
            TurntableReactions(go, m, 90f);
            Done(go);
            return go;
        }

        /// <summary>The name of a skid turntable's turn reaction (made unique among the scene's reactions when placed).</summary>
        public const string TurnReaction = "Turntable Turn";

        // the turntable's view-only reaction on ProcessStarted: the deck back with the body's ride on — both waiting until the
        // body before it has cleared the deck's work socket —, then the turn with the body
        private static void TurntableReactions(GameObject table, UnityMultiServer m, float degrees)
        {
            UnityReaction Make(string what, SimuLean.Signals.SignalKind signal)
            {
                var go = new GameObject(FreeReactionName(what));
                go.transform.SetParent(table.transform, false);
                var r = go.AddComponent<UnityReaction>();
                r.sources = new List<SElement> { m };
                r.signal = signal;
                r.timing = SimuLean.Signals.SignalDelivery.Immediate;
                return r;
            }
            var K = new { Move = SimuLean.Signals.ReactionActionKind.MoveItem, Animate = SimuLean.Signals.ReactionActionKind.AnimatePart };
            Make(TurnReaction, SimuLean.Signals.SignalKind.ProcessStarted).actions = new List<UnityReaction.ActionSpec>
            {
                // the ride on waits until the body before it has cleared the work socket (it rolls off on the conveyor after
                // it); the deck turns back with it, quickly (the body is still at the deck's edge), never under the one before
                new UnityReaction.ActionSpec { kind = K.Move, place = "Place_Occupant_Stand_0",
                                               durationMode = SimuLean.Signals.VisualDuration.Fraction, duration = TurntableRideIn },
                new UnityReaction.ActionSpec { kind = K.Animate, part = "Table", motion = SimuLean.Signals.VisualMotion.ToPlace, place = "Rest",
                                               durationMode = SimuLean.Signals.VisualDuration.Seconds, duration = Seconds(TurntableReturn),
                                               withPrevious = true },
                new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.AttachItem, part = "Table" },
                new UnityReaction.ActionSpec { kind = K.Animate, part = "Table", motion = SimuLean.Signals.VisualMotion.Rotate, amount = degrees,
                                               axis = SimuLean.Signals.VisualAxis.Y, durationMode = SimuLean.Signals.VisualDuration.Rest },
                new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.DetachItem, part = "Table" },
            };
        }

        private static Transform Part(Transform root, string name)
            => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        /// <summary>A body-shop buffer: a Queue of 6 bodies in a line 5 m apart, each
        /// body put on a skid as it enters (<see cref="ItemCarrier"/>), kept on the elements that follow.</summary>
        public static GameObject BodyBuffer(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityQueue>(cmd, name, out var q);
            BodyLine(q, 6, 5f);
            var carrier = go.AddComponent<ItemCarrier>();
            carrier.itemCarrier = Load(Skid);
            carrier.itemCarrierAction = ItemCarrier.CarrierAction.Mount;
            Done(go);
            return go;
        }

        /// <summary>A final-line buffer: a Queue of 3 bodies in a line 5.5 m apart; the
        /// bodies keep the carrier they came on.</summary>
        public static GameObject LineBuffer(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityQueue>(cmd, name, out var q);
            BodyLine(q, 3, 5.5f);
            Done(go);
            return go;
        }

        /// <summary>
        /// The final assembly line: a Paced Line of 20 positions 6 m apart, takt 60 s, vehicles numbered on <c>vehicle</c>;
        /// stations Trim (2), Wiring (5), Glazing (10) and Wheels (16) each fit one kit from line side (8 held) after their
        /// work (triangular 40-47-58 s); Marriage (8) and Seats (12) fit the part of their own vehicle (match <c>vehicle</c>,
        /// 3 held), called off by the line as the vehicle enters. The vehicles ride on skillets (an <see cref="ItemCarrier"/>
        /// from the line on) with an overhead-hanger section from position 6 to 9 (1.66 m up, the operators under them).
        /// Every station but Seats shows its fitted parts as the empty <see cref="FittedHidden"/> child, so they are hidden in
        /// the body; Seats shows the vehicle's seat set (<see cref="SeatSet"/>) on the body's <see cref="SeatSocket"/>. Feeders,
        /// operators and the call-off destinations are the scene's to wire.
        /// </summary>
        public static GameObject FinalAssemblyLine(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityPacedLine>(cmd, name, out var line);
            var hidden = new GameObject(FittedHidden);
            hidden.transform.SetParent(go.transform, false);
            line.positions = 20;
            line.takt = Constant(60);
            line.sequenceLabel = "vehicle";
            line.componentsToVehicle = true;
            line.pitchLength = 6f;
            line.vehicleHeight = 0.27f;
            line.indexMotionFraction = 0.25f;
            line.partsSideOffset = 2.5f;
            line.operatorSideOffset = 4f;
            line.partSpacing = 2.2f;
            var skillet = Load(Skillet);
            line.sections = new List<LineViewSection>
            {
                new LineViewSection { fromPosition = 0, itemCarrier = skillet, setHeight = true, vehicleHeight = 0.27f },
                new LineViewSection { fromPosition = 6, itemCarrier = Load(Hanger), setHeight = true, vehicleHeight = 1.66f },
                new LineViewSection { fromPosition = 10, itemCarrier = skillet, setHeight = true, vehicleHeight = 0.27f },
            };
            LineStationDef Work(string station, int position) => new LineStationDef
            {
                name = station, position = position, portCapacity = 8, fitsParts = true, hasWork = true,
                workTime = Triangular(40, 47, 58), family = new CallOffFamilyDef { name = "" }, fittedPrefab = hidden,
            };
            LineStationDef Matched(string station, int position, string family, string orderType, string socket, GameObject fitted) =>
                new LineStationDef
                {
                    name = station, position = position, matchLabel = "vehicle", portCapacity = 3, fitsParts = true,
                    family = new CallOffFamilyDef { name = family, orderType = orderType }, callOffAtLine = true, callOffPosition = 0,
                    vehicleSocket = socket, fittedPrefab = fitted,
                };
            line.stations = new List<LineStationDef>
            {
                Work("Trim", 2), Work("Wiring", 5), Matched("Marriage", 8, "powertrain", "Powertrain", "ConsoleSocket", hidden),
                Work("Glazing", 10), Matched("Seats", 12, "seats", "SeatSet", SeatSocket, Load(SeatSet)), Work("Wheels", 16),
            };
            var carrier = go.AddComponent<ItemCarrier>();
            carrier.itemCarrier = skillet;
            carrier.itemCarrierAction = ItemCarrier.CarrierAction.Mount;
            Done(go);
            return go;
        }

        /// <summary>A part sequencer: a Resequencing Bank of 4 lanes of 3 that releases a supplier's parts in vehicle order
        /// (<c>SequenceFit</c> on <c>vehicle</c> from 1, no time limit: it waits for the expected part until it is full).</summary>
        public static GameObject PartSequencer(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityResequencingBuffer>(cmd, name, out var b);
            b.lanes = 4;
            b.laneCapacity = 3;
            b.laneRule = SimuLean.ResequencingLaneRule.SequenceFit;
            b.sequenceLabel = "vehicle";
            b.groupLabel = "";
            b.firstSequence = 1;
            b.maxWait = 0f;
            b.pitch = 2f;
            b.laneSpacing = 1.1f;
            b.itemHeight = 0.3f;
            LibraryPresets.AddModel(go, ("Buffer box", "BufferBox/BufferBox.fbx"));
            Done(go);
            return go;
        }

        /// <summary>A selectivity bank (painted-body store): a Resequencing Bank of 6 lanes of 8 that restores the planned
        /// sequence (<c>seq</c> from 1) and keeps colour blocks together (<c>SameGroupTail</c> on <c>colour</c>); the oldest
        /// lane front waits at most 900 s for the expected body. Drawn as a body store (<see cref="BodyStoreLook"/>); the
        /// straight lanes (3 m apart, bodies 5 m apart) only for positions beyond its compartments. Its stacker crane is a
        /// resource (<see cref="AddStoreCrane"/>): the bank's output is carried by it, and so is the put-away of an infeed lane
        /// whose transport is the same team.</summary>
        public static GameObject SelectivityBank(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityResequencingBuffer>(cmd, name, out var b);
            b.lanes = 6;
            b.laneCapacity = StoreBaySlots;
            b.laneRule = SimuLean.ResequencingLaneRule.SameGroupTail;
            b.sequenceLabel = "seq";
            b.groupLabel = "colour";
            b.firstSequence = 1;
            b.maxWait = (float)Seconds(900);
            b.pitch = 5f;
            b.laneSpacing = 3f;
            b.itemHeight = 0.19f;   // a body's pivot above its skid's root (the Skid's BodySocket)
            // registered before the store look records its own undo steps on it: reverting them after the creation's
            // brought the bank back, without its parent
            Undo.RegisterCreatedObjectUndo(go, "Create " + go.name);
            BodyStoreLook(b);
            AddStoreCrane(b);
            Selection.activeObject = go;
            return go;
        }

        /// <summary>The colour bank's lane speed (m/s): a skid conveyor's.</summary>
        public const float ColourBankLaneSpeed = 0.5f;

        /// <summary>A colour bank (paint queue): a Resequencing Bank of 4 lanes of 4 bodies that forms colour runs (Group Runs on
        /// <c>colour</c>, at most 10 of one colour in a row, a front waiting 600 s goes first; Same Group Tail joins the lane
        /// ending in the body's colour), its lanes skid conveyors a skid gap per body and 3 m apart, drawn as conveyors
        /// (<see cref="ResequencingLaneDrawing.Conveyor"/>: bodies roll on to their places and come in square to the lanes) on
        /// roller beds.</summary>
        public static GameObject ColourBank(MenuCommand cmd, string name)
        {
            var go = NewElement<UnityResequencingBuffer>(cmd, name, out var b);
            b.lanes = 4;
            b.laneCapacity = 4;
            b.laneRule = SimuLean.ResequencingLaneRule.SameGroupTail;
            b.releaseRule = SimuLean.ResequencingReleaseRule.GroupRuns;
            b.maxRun = 10;
            b.sequenceLabel = "seq";
            b.groupLabel = "colour";
            b.firstSequence = 1;
            b.maxWait = (float)Seconds(600);
            b.pitch = SkidGap;
            b.laneSpacing = 3f;
            b.itemHeight = SkidConveyorItemHeight;
            b.laneView = ResequencingLaneDrawing.Conveyor;
            b.laneSpeed = (float)(ColourBankLaneSpeed / Seconds(1));   // metres per model time unit
            // a roller bed under each lane, from behind its tail to its front
            float length = b.laneCapacity * b.pitch;
            for (int lane = 0; lane < b.lanes; lane++)
            {
                var bed = new GameObject($"Lane {lane + 1} Rollers");
                bed.transform.SetParent(go.transform, false);
                bed.transform.localPosition = new Vector3(-length + b.pitch * 0.5f, 0f, -lane * b.laneSpacing);
                bed.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                var strip = bed.AddComponent<UnityModularStrip>();
                strip.segment = Load(RollerBed);
                strip.segmentLength = ModuleLength;
                strip.combine = false;
                strip.length = length;
                strip.Rebuild();
            }
            Done(go);
            return go;
        }

        /// <summary>A body store crane team (<see cref="ConfigureStoreCrane"/>) on its own, its aisle along its +Z: the
        /// transport of an infeed lane and of a resequencing bank drawn as a body store.</summary>
        public static GameObject BodyStoreCrane(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            ConfigureStoreCrane(go.AddComponent<UnityResourceTeam>());
            Done(go);
            return go;
        }

        /// <summary>A team of one body store crane: the crane model as its member (its view, <see cref="StackerCraneView"/>,
        /// runs along the aisle the team stands on, its +Z), Straight travel at <see cref="StoreCraneSpeed"/> m/s and
        /// <see cref="StoreCraneForkTime"/> s to take or set down a body (Physical units: parameters of the team and its
        /// member).</summary>
        public static void ConfigureStoreCrane(UnityResourceTeam team)
        {
            team.travel = TeamTravel.Straight;
            team.units = SimuLean.Serialization.ResourceUnits.Physical;
            team.speed = StoreCraneSpeed;
            team.speedLoaded = 0f;
            team.memberPrefab = LibraryModels.LoadOrWarn(StoreCrane, "automotive presets");
            team.members.Clear();
            team.AddMembers(1);
            team.members[0].loadTime = StoreCraneForkTime;
            team.members[0].unloadTime = StoreCraneForkTime;
        }

        /// <summary>
        /// The stacker crane of <paramref name="bank"/>, drawn as a body store (<see cref="BodyStoreLook"/>), as a resource: a
        /// body store crane team (<see cref="StoreCraneName"/>, a child of the bank, <see cref="ConfigureStoreCrane"/>) at rest
        /// at the infeed, its aisle along the bank's +X; the bank's output carried by it (each body taken from its compartment,
        /// the slots being points of the model); and the points where it takes a body in and hands one out
        /// (<see cref="StoreInfeedPoint"/> at the <c>Way_In</c>, <see cref="StoreOutfeedPoint"/> at the <c>Way_Out</c>) —
        /// the Location of the infeed lane (capacity 1, carried by the same team into the bank) and of the outfeed. Applied
        /// again, the bank's crane and points are kept (what refers to them stays wired), set up and moved to the sockets.
        /// Returns the team.
        /// </summary>
        public static UnityResourceTeam AddStoreCrane(UnityResequencingBuffer bank)
        {
            var go = bank.gameObject;
            var entry = go.transform.Find(ServicePlaces.WayInName);
            var exit = go.transform.Find(ServicePlaces.WayOutName);
            Vector3 entryAt = entry != null ? entry.localPosition : Vector3.zero, exitAt = exit != null ? exit.localPosition : Vector3.zero;

            var team = Own<UnityResourceTeam>(go.transform, StoreCraneName);
            if (team == null)
            {
                var craneGo = new GameObject(FreeName(StoreCraneName, UnityCompat.FindAll<UnityResourceTeam>(true).Where(t => t != null).Select(t => t.gameObject.name)));
                craneGo.transform.SetParent(go.transform, false);
                Undo.RegisterCreatedObjectUndo(craneGo, "Body store crane");
                team = craneGo.AddComponent<UnityResourceTeam>();
            }
            else
            {
                Undo.RecordObject(team, "Body store crane");
                Undo.RecordObject(team.transform, "Body store crane");
            }
            team.transform.localPosition = new Vector3(entryAt.x, 0f, entryAt.z);   // on the floor at the infeed
            team.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);           // its aisle (+Z) along the bank's +X
            ConfigureStoreCrane(team);

            var nodes = UnityCompat.FindAll<UnityTransportNode>(true).Where(n => n != null).Select(n => n.NodeId).ToList();
            Point(go.transform, StoreInfeedPoint, nodes, entryAt);
            Point(go.transform, StoreOutfeedPoint, nodes, exitAt);

            Undo.RecordObject(bank, "Body store crane");
            bank.transportBy.team = team;
            return team;
        }

        // the bank's own child of that kind whose name starts with 'name' (null: none)
        private static T Own<T>(Transform owner, string name) where T : Component
        {
            foreach (Transform c in owner)
                if (c.name.StartsWith(name, System.StringComparison.Ordinal) && c.GetComponent<T>() is T found) return found;
            return null;
        }

        // a point of the model under the bank (the crane's hand-over place): the bank's own, moved there, else a new one
        private static void Point(Transform owner, string name, List<string> taken, Vector3 local)
        {
            var node = Own<UnityTransportNode>(owner, name);
            if (node != null)
            {
                Undo.RecordObject(node.transform, "Body store crane");
                node.transform.localPosition = local;
                return;
            }
            var t = new GameObject(FreeName(name, taken)).transform;
            t.SetParent(owner, false);
            t.localPosition = local;
            t.gameObject.AddComponent<UnityTransportNode>();
            Undo.RegisterCreatedObjectUndo(t.gameObject, "Body store crane");
        }

        // a name none of 'taken' is ('wanted', else 'wanted 2', 'wanted 3'…)
        private static string FreeName(string wanted, IEnumerable<string> taken)
        {
            var set = new HashSet<string>(taken);
            if (!set.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!set.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        // half the crane's length along the aisle, with the rail's end stops beyond it (m)
        private const float StoreCraneReach = 3.85f;

        /// <summary>
        /// Draws <paramref name="bank"/> as a high-bay body store, without touching its model parameters: one bay per lane (a
        /// lane's positions are its bay's compartments, <c>Slot_1..8</c>: wall A bottom up, then wall B; positions beyond
        /// <see cref="StoreBaySlots"/> stay on the straight lanes) in a row along the element's +X that ends
        /// <see cref="StoreApron"/> before the element's origin; there the outfeed (<c>Way_Out</c>), as far before the first
        /// bay the infeed (<c>Way_In</c>), both at <see cref="StoreSeat"/>; the floor rail under the whole aisle. The
        /// pieces go under the <see cref="StoreRoot"/> child, the bank's slots root. The crane is not drawn here: it is the
        /// member of the bank's crane team (<see cref="AddStoreCrane"/>). An earlier store look of the bank (its root and
        /// sockets) is replaced; its own model (a station model) is switched off. Returns the store root.
        /// </summary>
        public static Transform BodyStoreLook(UnityResequencingBuffer bank)
        {
            var go = bank.gameObject;
            foreach (Transform c in go.transform.Cast<Transform>().ToList())
                if (c.name == StoreRoot || c.name == ServicePlaces.WayInName || c.name == ServicePlaces.WayOutName)
                    Undo.DestroyObjectImmediate(c.gameObject);
            var sm = go.GetComponent<StationModel>();
            if (sm == null) sm = Undo.AddComponent<StationModel>(go);
            else Undo.RecordObject(sm, "Body store look");
            sm.look = StationModel.Look.None;
            sm.Rebuild();
            Undo.RecordObject(bank, "Body store look");

            var root = new GameObject(StoreRoot).transform;
            root.SetParent(go.transform, false);
            Undo.RegisterCreatedObjectUndo(root.gameObject, "Body store look");
            int bays = Mathf.Max(1, bank.lanes);
            float first = -StoreApron - StoreBayLength * bays;      // the first bay's start frame, the store's row along +X
            for (int i = 0; i < bays; i++)
                StorePiece(root, $"Bay {i + 1}", StoreBay, new Vector3(first + StoreBayLength * i, 0f, 0f));
            StorePiece(root, "Bay End", StoreEnd, new Vector3(-StoreApron, 0f, 0f));
            float entry = first - StoreApron;
            float from = entry - StoreCraneReach, to = StoreCraneReach;
            int rails = Mathf.CeilToInt((to - from) / StoreRailLength - 1e-4f);
            float railStart = (from + to) * 0.5f - rails * StoreRailLength * 0.5f;
            for (int i = 0; i < rails; i++)
                StorePiece(root, $"Rail {i + 1}", StoreRail, new Vector3(railStart + StoreRailLength * i, 0f, 0f));
            Socket(go.transform, ServicePlaces.WayInName, new Vector3(entry, StoreSeat, 0f));
            Socket(go.transform, ServicePlaces.WayOutName, new Vector3(0f, StoreSeat, 0f));
            bank.slotsRoot = root;
            return root;
        }

        // a body store piece under the store root: the kit's run (its +Z) along the element's +X
        private static void StorePiece(Transform root, string name, string path, Vector3 local)
        {
            var asset = LibraryModels.LoadOrWarn(path, "automotive presets");
            if (asset == null) return;
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            piece.name = name;
            piece.transform.SetParent(root, false);
            piece.transform.localPosition = local;
            piece.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
        }

        private static void Socket(Transform owner, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(owner, false);
            t.localPosition = local;
            Undo.RegisterCreatedObjectUndo(t.gameObject, "Body store look");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>The bodies a dip tank's kit holds <paramref name="gap"/> apart (a skid gap when 0): its
        /// <paramref name="modules"/> and its entry and exit slopes, one module length each, at least 1.</summary>
        public static int CapacityOfKit(int modules, float gap)
        {
            if (gap <= 0f) gap = SkidGap;
            return Mathf.Max(1, Mathf.FloorToInt((modules + 2) * ModuleLength / gap + 1e-4f));
        }

        // a kit-drawn element shows no model of its own (the kit pieces are its look); a model chosen later
        // shows with its roof and glazing hidden, as the paint tunnel stations
        private static void OwnLook(GameObject go)
        {
            var sm = go.AddComponent<StationModel>();
            sm.look = StationModel.Look.None;
            sm.hiddenParts = new List<string>(OpenTunnel);
            sm.Rebuild();
        }

        // the paint tunnel (roof and glazing hidden: the body inside shows from above), the station's own model as the other option
        private static void TunnelLook(GameObject go, (string label, string path) other)
        {
            var sm = go.AddComponent<StationModel>();
            foreach (var (label, path) in new[] { ("Paint tunnel", Tunnel), other })
            {
                var model = LibraryModels.LoadOrWarn(path, "automotive presets");
                if (model != null) sm.options.Add(new StationModel.Option { name = label, model = model });
            }
            sm.selected = 0;
            sm.hiddenParts = new List<string>(OpenTunnel);
            sm.Rebuild();
        }

        // a kit piece under the element (decoration that moves with it), turned about the vertical, its roof hidden
        private static void KitPiece(GameObject owner, string name, string path, Vector3 local, float yaw)
        {
            var asset = LibraryModels.LoadOrWarn(path, "automotive presets");
            if (asset == null) return;
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            piece.name = name;
            piece.transform.SetParent(owner.transform, false);
            piece.transform.localPosition = local;
            piece.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var hp = piece.AddComponent<HiddenModelParts>();
            hp.hiddenParts = new List<string>(OpenRoof);
            hp.Apply();
        }

        // bodies in a line
        private static void BodyLine(UnityQueue q, int capacity, float separation)
        {
            q.capacity = capacity;
            q.layoutMode = QueueLayoutMode.Line;
            q.separation = separation;
            q.showFootprint = false;
        }

        // the booth's colour reaction: each body takes the look of its colour label as it enters
        private static void ColourReaction(GameObject booth, UnityMultiServer m)
        {
            // named for what it does, not after the booth (renamed when placed): unique among the scene's reactions
            var go = new GameObject(FreeReactionName("Paint Colour"));
            go.transform.SetParent(booth.transform, false);
            var r = go.AddComponent<UnityReaction>();
            r.sources = new List<SElement> { m };
            r.signal = SimuLean.Signals.SignalKind.ItemEntered;
            r.timing = SimuLean.Signals.SignalDelivery.Immediate;
            r.actions = new List<UnityReaction.ActionSpec>
            {
                new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.SetItemLook, value = "item.colour" },
            };
        }

        // a tunnel station's ride-in reaction (view only): a body rides in to the Place_Occupant_Stand_0 in 8 s turning to the flow over 6 s
        // (fixed times: its stay is not known at entry when a setup comes first); it leaves from there (the next element takes it from where it is drawn)
        private static void RideReactions(GameObject station, UnityMultiServer m, string label)
        {
            UnityReaction Make(string what, SimuLean.Signals.SignalKind signal)
            {
                var go = new GameObject(FreeReactionName(label + " " + what));
                go.transform.SetParent(station.transform, false);
                var r = go.AddComponent<UnityReaction>();
                r.sources = new List<SElement> { m };
                r.signal = signal;
                r.timing = SimuLean.Signals.SignalDelivery.Immediate;
                return r;
            }
            Make("Ride In", SimuLean.Signals.SignalKind.ItemEntered).actions = new List<UnityReaction.ActionSpec>
            {
                new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.MoveItem, place = "Place_Occupant_Stand_0",
                                               durationMode = SimuLean.Signals.VisualDuration.Seconds, duration = Seconds(8) },
                new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.TurnItem, place = "Place_Occupant_Stand_0",
                                               durationMode = SimuLean.Signals.VisualDuration.Seconds, duration = Seconds(6), withPrevious = true },
            };
        }

        // a reaction name no reaction of the open scenes has (a reaction's name is its id in the model)
        private static string FreeReactionName(string wanted)
            => FreeName(wanted, UnityCompat.FindAll<UnityReaction>(true).Where(r => r != null).Select(r => r.gameObject.name));

        private static GameObject NewElement<T>(MenuCommand cmd, string name, out T element) where T : SElement
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            element = LibraryPresets.AddElement<T>(go);
            return go;   // registered for Undo once complete (Done): undo removes it whole, kit pieces and children with it
        }

        // the preset is complete: one undo step, and selected (the window's Place takes the selection as the created object)
        private static void Done(GameObject go)
        {
            Undo.RegisterCreatedObjectUndo(go, "Create " + go.name);
            Selection.activeObject = go;
        }

        // seconds in the scene clock's unit
        private static double Seconds(double seconds)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return seconds / unit;
        }

        private static RandomProcessConfig Constant(double seconds)
            => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = Seconds(seconds) };

        private static RandomProcessConfig Triangular(double min, double mode, double max) => new RandomProcessConfig
        {
            strategyType = RandomProcessType.Triangular, triangularMin = Seconds(min), triangularMode = Seconds(mode), triangularMax = Seconds(max),
        };

        private static GameObject Load(string path) => LibraryModels.Load(path);
    }
}
