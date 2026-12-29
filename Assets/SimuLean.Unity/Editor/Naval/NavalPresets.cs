using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Data;
using SimuLean.Naval;
using SimuLean.Unity.Naval;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Naval
{
    /// <summary>
    /// The naval library's ready-made objects (GameObject → SimuLean → Shipbuilding, the window's Presets), built on the
    /// existing elements: the shop stations of a block process (plate cutting, panel line, sub-assembly,
    /// sub-block welding, turning, block assembly, outfitting, blasting and painting), the yards, the erection docks and
    /// the launch, each visible in the scene when placed. The templates — <i>Panel Line</i> (made from its list of stations),
    /// <i>Block Shop</i>, <i>Paint Shop</i> and <i>Erection Berth</i> — place several elements already connected under one parent.
    /// </summary>
    // The Library folds them in families: Steel (Steel Stockyard ▾ Profile Rack), Workshops (Plate Cutting ▾
    // Sub-Assembly Cell, Turning, Outfitting, Blasting & Painting), Assembly (Block Assembly Bay ▾ Sub-Block Welding),
    // Yards (Block Yard ▾ Sub-Block Yard), the docks under the Erection Dock element, Templates (Panel Line, Block Shop, Paint Shop, Erection Berth).
    public static class NavalPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Shipbuilding + "/";
        private const string Workspace = "FlatBlockBays/BlockWorkspace_FlatBlock.fbx";
        private const string CuttingTable = "ShipyardShop/PlasmaCuttingTable.fbx";
        private const string SteelRack = "ShipyardShop/ProfileRack.fbx";
        private const string Positioner = "WeldPositioner/WeldPositioner.fbx";
        private const string SinkModel = "SinkStation/SinkStation.fbx";
        private const string Icon = Workspace;
        private const string Icons = "Assets/SimuLean.Unity/Editor/Icons/Shipbuilding/";   // the Shipbuilding icons
        private const string ShipItems = LibraryPresets.Items;

        /// <summary>The project database table the templates read (the generic sample hull when it is missing).</summary>
        public const string SampleHullTable = "sample_hull";

        private static readonly (string, string) WorkspaceModel = ("Block workspace", Workspace);

        // ------------------------------------------------------------------ steel preparation

        [SimuLeanPresetIcon(Icons + "SteelStockyard.png")]
        [SimuLeanVariantOf(typeof(UnityStorageRack), "Steel")]
        [MenuItem(Menu + SimuLeanRoles.Storage + "/Steel Stockyard", false, 1)]
        private static void SteelStockyard(MenuCommand cmd)
        {
            var go = new GameObject("Steel Stockyard");
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create Steel Stockyard");
            var yard = go.AddComponent<UnityStorageRack>();
            if (go.GetComponent<SElementConnectionGizmo>() == null) go.AddComponent<SElementConnectionGizmo>();
            yard.style = StorageRackStyle.FloorStorage;
            yard.bays = 4; yard.slotsPerBay = 2; yard.stackHeight = 6;
            yard.bayWidth = 3.2f; yard.slotWidth = 3f; yard.slotDepth = 12.5f; yard.stackPitch = 0.1f;
            yard.Rebuild();
            Selection.activeObject = go;
        }

        [SimuLeanPresetIcon(Icons + "ProfileRack.png")]
        [SimuLeanVariantOf(typeof(UnityStorageRack), "Steel")]
        [MenuItem(Menu + SimuLeanRoles.Storage + "/Profile Rack", false, 2)]
        private static void ProfileRack(MenuCommand cmd) =>
            LibraryPresets.Station<UnityQueue>(cmd, "Profile Rack", q => { q.capacity = 40; q.offerOrder = OfferOrder.AnyAccepted; },
                                               ("Profile rack", SteelRack));

        [SimuLeanPresetIcon(Icons + "PlateCutting.png")]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Workshops")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Plate Cutting", false, 3)]
        private static void PlateCutting(MenuCommand cmd) =>
            OnItsPlace(LibraryPresets.Station<UnityMultiServer>(cmd, "Plate Cutting", s => Time(s.delayStrategy, "has(t_cut) ? t_cut : 2"),
                                                                ("Cutting table", CuttingTable)), "PlatePoint");

        [SimuLeanPresetIcon(Icons + "PanelLine.png")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Panel Line", false, 41)]
        private static void PanelLine(MenuCommand cmd)
        {
            var line = Group(cmd, "Panel Line").AddComponent<UnityPanelLine>();
            line.stations = UnityPanelLine.DefaultStations();
            PanelLineBuilder.Build(line);
            Selection.activeObject = line.gameObject;
        }

        // ------------------------------------------------------------------ sub-blocks and blocks

        [SimuLeanPresetIcon(Icons + "SubAssemblyCell.png")]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Workshops")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Sub-Assembly Cell", false, 10)]
        private static void SubAssemblyCell(MenuCommand cmd) =>
            LibraryPresets.Station<UnityMultiServer>(cmd, "Sub-Assembly Cell", s => { SubAssembly(s); Bays(s, 0, 3f); });

        [SimuLeanPresetIcon(Icons + "SubBlockWelding.png")]
        [SimuLeanVariantOf(typeof(UnityCombiner), "Assembly")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Sub-Block Welding", false, 14)]
        private static void SubBlockWelding(MenuCommand cmd) =>
            LibraryPresets.Station<UnityCombiner>(cmd, "Sub-Block Welding", c =>
            {
                c.requirements = new[] { 1 };                       // the panel (main) + its profile kit
                Time(c.delayStrategy, "has(t_sbw) ? t_sbw : 6");
                RouteOnTurn(c);
                c.processBy.requirements.Add(Skill(1, "welder"));
            }, WorkspaceModel, ("Weld positioner", Positioner));

        [SimuLeanPresetIcon(Icons + "TurningStation.png")]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Workshops")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Turning Station", false, 12)]
        private static void TurningStation(MenuCommand cmd) =>
            LibraryPresets.Station<UnityMultiServer>(cmd, "Turning Station", Turning);

        [SimuLeanPresetIcon(Icons + "SubBlockYard.png")]
        [SimuLeanVariantOf(typeof(UnityQueue), "Yards")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Sub-Block Yard", false, 17)]
        private static void SubBlockYard(MenuCommand cmd) =>
            LibraryPresets.Station<UnityQueue>(cmd, "Sub-Block Yard", q => Yard(q, 8), WorkspaceModel);

        [SimuLeanPresetIcon(Icons + "BlockAssemblyBay.png")]
        [SimuLeanVariantOf(typeof(UnityCombiner), "Assembly")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Block Assembly Bay", false, 11)]
        private static void BlockAssemblyBay(MenuCommand cmd) =>
            LibraryPresets.Station<UnityCombiner>(cmd, "Block Assembly Bay", c => { BlockBays(c, 3); Bays(c, 1, 7.2f); });

        [SimuLeanPresetIcon(Icons + "OutfittingStation.png")]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Workshops")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Outfitting Station", false, 15)]
        private static void OutfittingStation(MenuCommand cmd) =>
            LibraryPresets.Station<UnityMultiServer>(cmd, "Outfitting Station", s => { Outfitting(s); Bays(s, 1, 7.2f); });

        [SimuLeanPresetIcon(Icons + "BlastingPaintingHall.png")]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Workshops")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Blasting & Painting Hall", false, 16)]
        private static void PaintingHall(MenuCommand cmd) =>
            LibraryPresets.Station<UnityMultiServer>(cmd, "Blasting & Painting Hall", s => Painting(s, 1));

        [SimuLeanPresetIcon(Icons + "BlockYard.png")]
        [SimuLeanVariantOf(typeof(UnityQueue), "Yards")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Block Yard", false, 13)]
        private static void BlockYard(MenuCommand cmd) =>
            LibraryPresets.Station<UnityQueue>(cmd, "Block Yard", q => Yard(q, 6), WorkspaceModel);

        // ------------------------------------------------------------------ erection and launch

        [SimuLeanPresetIcon(Icons + "Slipway.png")]
        [SimuLeanVariantOf(typeof(UnityErectionDock))]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Slipway", false, 20)]
        private static void Slipway(MenuCommand cmd) =>
            LibraryPresets.Station<UnityErectionDock>(cmd, "Slipway", d => OnBerth(d, BerthKind.Slipway));

        [SimuLeanPresetIcon(Icons + "BuildingDock.png")]
        [SimuLeanVariantOf(typeof(UnityErectionDock))]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Building Dock", false, 21)]
        private static void BuildingDock(MenuCommand cmd) =>
            LibraryPresets.Station<UnityErectionDock>(cmd, "Building Dock", d => OnBerth(d, BerthKind.BuildingDock));

        [SimuLeanPresetIcon(Icons + "Launch.png")]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Launch", false, 22)]
        private static void Launch(MenuCommand cmd) =>
            LibraryPresets.Station<UnitySink>(cmd, "Launch", s => s.keepItems = true, ("Launch", SinkModel));

        /// <summary>
        /// The erection of a hull: its blocks (the breakdown's, the sample hull when there is none) come to a yard, the crane
        /// takes each to its place on the berth when the erection rule accepts it, the welders join it, and the complete ship
        /// is launched. The berth's length, breadth and kind are data of its <see cref="UnityBerth"/>.
        /// </summary>
        [SimuLeanPresetIcon(Icons + "ErectionBerth.png")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Erection Berth", false, 44)]
        private static void ErectionBerth(MenuCommand cmd) => ErectionBerth(cmd, null);

        /// <summary>The template with its breakdown on <paramref name="databasePath"/> (null = the project database).</summary>
        public static GameObject ErectionBerth(MenuCommand cmd, string databasePath)
        {
            var root = Group(cmd, "Erection Berth");
            PresetGroup.Mark(root);
            var slipway = Place<UnityErectionDock>(root, "Slipway", Vector3.zero, d =>
            {
                OnBerth(d, BerthKind.Slipway);
                Time(d.delayStrategy, "has(t_erect) ? t_erect : 8 + 0.1 * weight");
                d.processBy.requirements.Add(Skill(2, "welder"));
                d.hoistHeight = 0f;                                     // the crane sets the block down on its place
            });
            var berth = slipway.GetComponent<UnityBerth>();
            berth.hullLength = 28.8f;                                   // the sample hull's
            berth.railRunUp = 44f;                                      // past the yard
            berth.sea = berth.hullLength + 12f;                         // the ship's own length and a little more
            FitBerth(berth);
            var yard = Place<UnityQueue>(root, "Block Yard", new Vector3(berth.Start - 24f, 0f, 0f), q =>
            {
                Yard(q, 4);
                q.gridArea = new Vector2(36f, 36f);                     // two by two, a block's length apart
            });
            var blocks = Place<UnitySource>(root, "Blocks", new Vector3(berth.Start - 56f, 0f, 0f), s => s.itemPrefab = Item("Block"),
                                            ("Source", "SourceStation/SourceStation.fbx"));
            var launch = Place<UnitySink>(root, "Launch", berth.AfloatPoint, s => s.keepItems = true);   // the ship itself, afloat
            Connect(blocks, yard);
            Connect(yard, slipway);
            Connect(slipway, launch);

            var crane = LibraryPresets.Team(new MenuCommand(root), "Slipway Crane", "level luffing crane").GetComponent<UnityResourceTeam>();
            crane.transform.localPosition = new Vector3(berth.Start - 6f, 0f, berth.CraneLine);
            crane.transform.localRotation = ItemVisuals.AlongFlow;
            if (crane.members.Count == 0) crane.AddMembers(1);
            crane.homeNode = Point(crane.transform, "Crane Home");      // it waits at the berth's landward end
            crane.travel = TeamTravel.Axes;
            crane.units = SimuLean.Serialization.ResourceUnits.Physical;
            crane.axisSpeed = new Vector3(0.5f, 0.5f, 0.5f);
            yard.transportBy.team = crane;
            yard.transportBy.overrideLoadTimes = true;
            yard.transportBy.loadTime = Constant(0.5f);                 // the block is slung, and held until it is fitted up
            yard.transportBy.unloadTime = Constant(1f);
            var welders = Team(root, "Welders", "Welder.prefab", 2, "welder");
            LibraryPresets.ApplyKind(welders, LibraryPresets.KindOf("welder"));     // they walk in m/s, whatever the clock's unit
            welders.transform.localPosition = berth.WorkPoint(2f);
            slipway.processBy.team = welders;

            var breakdown = new GameObject("Block Breakdown");
            Undo.RegisterCreatedObjectUndo(breakdown, "Create Block Breakdown");
            breakdown.transform.SetParent(root.transform, false);
            var bd = breakdown.AddComponent<UnityBlockBreakdown>();
            bd.table = SampleHullTable;
            bd.databasePath = databasePath ?? "";
            bd.blockInterval = 12;
            bd.blockOrderSource = blocks;
            EnsureSampleHull(bd.DatabasePath());
            bd.ApplyToSources();
            slipway.expectedBlocks = SafeBlockCount(bd);

            Selection.activeObject = root;
            return root;
        }

        /// <summary>
        /// A paint shop: the blocks (the breakdown's, the sample hull when there is none) wait in a yard, a transporter takes
        /// each into a free cell of the hall, painters blast and paint it and leave it to cure, and it goes to the yard of
        /// painted blocks. The number of cells is the hall's capacity and their size the block's, data of its
        /// <see cref="UnityPaintHall"/>.
        /// </summary>
        [SimuLeanPresetIcon(Icons + "PaintShop.png")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Paint Shop", false, 43)]
        private static void PaintShop(MenuCommand cmd) => PaintShop(cmd, null);

        /// <summary>The template with its breakdown on <paramref name="databasePath"/> (null = the project database).</summary>
        public static GameObject PaintShop(MenuCommand cmd, string databasePath)
        {
            var root = Group(cmd, "Paint Shop");
            PresetGroup.Mark(root);
            var painting = Place<UnityMultiServer>(root, "Painting", Vector3.zero, m => Painting(m, 2));
            var hall = painting.GetComponent<UnityPaintHall>();
            float front = -hall.Depth / 2f - 24f;                       // the yards lie before the doors, with room to turn
            var yard = Place<UnityQueue>(root, "Blocks to Paint", new Vector3(-hall.CellLength, 0f, front), q => PaintYard(q, 4));
            var painted = Place<UnityQueue>(root, "Painted Blocks", new Vector3(hall.CellLength, 0f, front), q => PaintYard(q, 4));
            var blocks = Place<UnitySource>(root, "Blocks", new Vector3(-hall.CellLength - 32f, 0f, front), s => s.itemPrefab = Item("Block"),
                                            ("Source", "SourceStation/SourceStation.fbx"));
            var erection = Place<UnitySink>(root, "To Erection", new Vector3(hall.CellLength + 32f, 0f, front), s => { }, ("Sink", SinkModel));
            Connect(blocks, yard);
            Connect(yard, painting);
            Connect(painting, painted);
            Connect(painted, erection);

            var transporter = LibraryPresets.Team(new MenuCommand(root), "Block Transporter", "spmt").GetComponent<UnityResourceTeam>();
            transporter.transform.localPosition = new Vector3(0f, 0f, front);
            if (transporter.members.Count == 0) transporter.AddMembers(1);
            transporter.homeNode = Point(transporter.transform, "Transporter Park");   // it waits between the yards, never in a cell
            transporter.returnHome = true;
            foreach (var from in new SElement[] { yard, painting, painted })
            {
                from.transportBy.team = transporter;
                from.transportBy.overrideLoadTimes = true;
                from.transportBy.loadTime = Constant(0.25f);
                from.transportBy.unloadTime = Constant(0.25f);
            }
            var painters = Team(root, "Painters", "Painter.prefab", 2, "painter");
            LibraryPresets.ApplyKind(painters, LibraryPresets.KindOf("painter"));   // they walk in m/s, whatever the clock's unit
            painters.transform.localPosition = new Vector3(0f, 0f, -hall.Depth / 2f - 4f);
            painting.processBy.team = painters;
            painting.processBy.requirements.Add(Skill(2, "painter"));

            var breakdown = new GameObject("Block Breakdown");
            Undo.RegisterCreatedObjectUndo(breakdown, "Create Block Breakdown");
            breakdown.transform.SetParent(root.transform, false);
            var bd = breakdown.AddComponent<UnityBlockBreakdown>();
            bd.table = SampleHullTable;
            bd.databasePath = databasePath ?? "";
            bd.blockInterval = 6;
            bd.blockOrderSource = blocks;
            EnsureSampleHull(bd.DatabasePath());
            bd.ApplyToSources();

            Selection.activeObject = root;
            return root;
        }

        private static void PaintYard(UnityQueue q, int places)
        {
            Yard(q, places);
            q.gridArea = new Vector2(36f, 36f);                         // two by two, a block's length apart
        }

        // a berth drawn from its data under the dock, and the usual rule of its kind: a slipway is built from one block on, a
        // dock on several fronts
        private static void OnBerth(UnityErectionDock dock, BerthKind kind)
        {
            dock.erectionRule = kind == BerthKind.Slipway ? ErectionDock.ErectionRule.Sequence : ErectionDock.ErectionRule.Precedence;
            dock.capacity = kind == BerthKind.Slipway ? 1 : 2;
            foreach (string place in BerthStaff) new GameObject(place).transform.SetParent(dock.transform, false);
            var berth = dock.gameObject.AddComponent<UnityBerth>();
            berth.kind = kind;
            FitBerth(berth);
        }

        private static readonly string[] BerthStaff =
            { ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0), ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 1) };

        /// <summary>Draws the berth again, with the places of its staff on its floor, beside the hull. The crane on its track and
        /// the sink at its afloat point go with them; one the user stood elsewhere stays.</summary>
        public static void FitBerth(UnityBerth berth)
        {
            if (berth.LastDrawn(out float craneLine, out Vector3 afloat)) MoveWithBerth(berth, craneLine, afloat);
            for (int i = 0; i < BerthStaff.Length; i++)
            {
                var staff = berth.transform.Find(BerthStaff[i]);
                if (staff == null) continue;
                Undo.RecordObject(staff, "Berth");
                staff.localPosition = berth.WorkPoint(berth.hullLength / 2f + 3f * i);
                staff.localRotation = Quaternion.Euler(0f, berth.cranesOnTheOtherSide ? 0f : 180f, 0f);   // facing the hull
            }
            berth.Rebuild();
        }

        private static void MoveWithBerth(UnityBerth berth, float craneLine, Vector3 afloat)
        {
            const float here = 0.05f;
            var t = berth.transform;
            if (berth.TryGetComponent(out UnityErectionDock dock))
                foreach (var next in dock.nextElements)
                    if (next is UnitySink && Vector3.Distance(t.InverseTransformPoint(next.transform.position), afloat) < here)
                    {
                        Undo.RecordObject(next.transform, "Berth");
                        next.transform.position = t.TransformPoint(berth.AfloatPoint);
                    }
            foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (team.travel != TeamTravel.Axes || team.gameObject.scene != berth.gameObject.scene) continue;
                Vector3 at = t.InverseTransformPoint(team.transform.position);
                if (Mathf.Abs(at.z - craneLine) > here || at.x < berth.Start - berth.railRunUp - here || at.x > berth.End + here) continue;
                Undo.RecordObject(team.transform, "Berth");
                team.transform.position = t.TransformPoint(at.x, at.y, berth.CraneLine);
            }
        }

        // ------------------------------------------------------------------ teams (resources of the yard)

        [SimuLeanPresetIcon(LibraryPresets.Members + "GoliathCrane.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Cranes")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Goliath Cranes", false, 60)]
        private static void GoliathCrane(MenuCommand cmd) => LibraryPresets.Team(cmd, "Goliath Cranes", "goliath crane");

        [SimuLeanPresetIcon("OverheadCrane/Trolley.fbx")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Cranes")]
        [MenuItem(SimuLeanRoles.MenuRoot + SimuLeanRoles.Resources + "/Hall Cranes", false, 22)]   // a general crane: core resources, not the naval pack
        private static void HallCrane(MenuCommand cmd) => LibraryPresets.Team(cmd, "Hall Cranes", "hall crane");

        [SimuLeanPresetIcon(LibraryPresets.Members + "LevelLuffingCrane.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Cranes")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Level-Luffing Cranes", false, 62)]
        private static void LuffingCrane(MenuCommand cmd) => LibraryPresets.Team(cmd, "Level-Luffing Cranes", "level luffing crane");

        [SimuLeanPresetIcon(LibraryPresets.Members + "SPMT.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/SPMT Transporters", false, 63)]
        private static void Spmt(MenuCommand cmd) => LibraryPresets.Team(cmd, "SPMT Transporters", "spmt");

        [SimuLeanPresetIcon(LibraryPresets.Members + "WeldingGantry.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Robots")]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Welding Gantries", false, 64)]
        private static void WeldingGantry(MenuCommand cmd) => LibraryPresets.Team(cmd, "Welding Gantries", "welding gantry");


        // ------------------------------------------------------------------ the block shop (template)

        /// <summary>
        /// A block shop: a yard of sub-blocks and the bays where the hall's crane lays each block's own sub-blocks and welders
        /// join them. The number of bays is the capacity of the station and their size the block's, data of its
        /// <see cref="UnityBlockBays"/>. What comes before and after differs from yard to yard: sub-assembly, turning and
        /// outfitting are stations of the library, to be put where they belong.
        /// </summary>
        [SimuLeanPresetIcon(Icons + "BlockShop.png")]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Block Shop", false, 42)]
        private static void BlockShop(MenuCommand cmd) => BlockShop(cmd, null);

        /// <summary>The template with its breakdown on <paramref name="databasePath"/> (null = the project database).</summary>
        public static GameObject BlockShop(MenuCommand cmd, string databasePath)
        {
            var root = Group(cmd, "Block Shop");
            PresetGroup.Mark(root);
            const float bay = 20.4f, aisle = 12f;                       // a bay for a block of 14.4 m with its floor round it; room for one more
            float x = 0f;
            Vector3 Next(float length) { var p = new Vector3(x + length / 2f, 0f, 0f); x += length + aisle; return p; }

            var kits = Place<UnitySource>(root, "Sub-Blocks", new Vector3(-10f, 0f, 0f), s => s.itemPrefab = Item("SubBlock"),
                                          ("Source", "SourceStation/SourceStation.fbx"));
            var yard = Place<UnityQueue>(root, "Sub-Block Yard", Next(YardArea.x), q => { Yard(q, 4); q.gridArea = YardArea; });
            var bays = Place<UnityCombiner>(root, "Block Assembly", Next(2f * bay), c => { BlockBays(c, 2); Bays(c, 1, 7.2f); });
            var exit = Place<UnitySink>(root, "Finished Blocks", Next(16f), s => { }, ("Sink", SinkModel));
            var orders = Place<UnitySource>(root, "Block Orders", bays.transform.localPosition + new Vector3(0f, 0f, -20f),
                                            s => s.itemPrefab = Item("OrderFootprint"), ("Source", "SourceStation/SourceStation.fbx"));
            var zone = new GameObject("Yard Floor").AddComponent<UnityFloorZone>();
            zone.transform.SetParent(yard.transform, false);
            zone.size = YardArea;
            zone.label = "Sub-Blocks";
            zone.Rebuild();

            Connect(kits, yard);
            Connect(orders, bays);
            Connect(yard, bays);
            bays.inputOrder = new List<SElement> { orders, yard };      // main = the block's order
            Connect(bays, exit);

            var crane = LibraryPresets.Team(new MenuCommand(root), "Hall Crane", "hall crane").GetComponent<UnityResourceTeam>();
            crane.transform.localPosition = yard.transform.localPosition;
            crane.travel = TeamTravel.Axes;
            crane.units = SimuLean.Serialization.ResourceUnits.Physical;
            crane.axisSpeed = new Vector3(0.5f, 0.2f, 0.5f);
            crane.craneView.loadGear = LibraryModels.Load(CraneLoadGear.Library[0].model);
            crane.craneView.railHeight = CraneRail;                     // a block passes over the one in the next bay
            if (crane.members.Count == 0) crane.AddMembers(1);
            foreach (var from in new SElement[] { yard, bays })
            {
                from.transportBy.team = crane;
                from.transportBy.overrideLoadTimes = true;
                from.transportBy.loadTime = Constant(0.25f);
                from.transportBy.unloadTime = Constant(0.25f);
            }
            // the crane goes to the middle of each, not to where its people stand
            foreach (var e in new SElement[] { yard, bays, exit }) e.location = Point(e.transform, e.name + " Crane Point");

            var welders = Team(root, "Welders", "Welder.prefab", 4, "welder");
            LibraryPresets.ApplyKind(welders, LibraryPresets.KindOf("welder"));     // they walk in m/s, whatever the clock's unit
            welders.transform.localPosition = bays.transform.localPosition + new Vector3(0f, 0f, -14f);
            bays.processBy.team = welders;
            bays.processBy.requirements.Clear();
            bays.processBy.requirements.Add(Skill(2, "welder"));

            var breakdown = new GameObject("Block Breakdown");
            Undo.RegisterCreatedObjectUndo(breakdown, "Create Block Breakdown");
            breakdown.transform.SetParent(root.transform, false);
            var bd = breakdown.AddComponent<UnityBlockBreakdown>();
            bd.table = SampleHullTable;
            bd.databasePath = databasePath ?? "";
            bd.blockInterval = 12;
            bd.subBlockSource = kits;
            bd.blockOrderSource = orders;
            EnsureSampleHull(bd.DatabasePath());
            bd.ApplyToSources();

            Selection.activeObject = root;
            return root;
        }

        private const float CraneRail = 22f;
        private static readonly Vector2 YardArea = new Vector2(34f, 28f);     // two by two sub-blocks

        // the bays of a block shop round a station, one for each of its slots
        private static void Bays(SElement station, int scaffoldLevels, float blockHeight)
        {
            var bays = station.gameObject.AddComponent<UnityBlockBays>();
            bays.scaffoldLevels = scaffoldLevels;
            bays.blockHeight = blockHeight;
            bays.Fit();
        }

        /// <summary>Writes the generic sample hull to the project database's <see cref="SampleHullTable"/> when it is not
        /// there yet (an existing table is never overwritten).</summary>
        public static bool EnsureSampleHull(string databasePath)
        {
            try
            {
                var db = ProjectDatabaseRegistry.GetOrOpen(databasePath);
                if (db.TableExists(SampleHullTable)) return false;
                SimuLean.Testing.ReferenceModels.SampleHull().Save(db, SampleHullTable);
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[SimuLean] Sample hull not written to {databasePath}: {ex.Message}");
                return false;
            }
        }

        // ------------------------------------------------------------------ behaviour shared by the presets

        /// <summary>The library's ship items (the Shipbuilding pack's Prefabs/Items): PlateKit, SteelPlate, ProfileBundle, SubBlock,
        /// Block, BlockOrder.</summary>
        private static GameObject Item(string name) => LibraryModels.Load(ShipItems + name + ".prefab");

        // the item lies on a named node of the station's model: a table whose portal stands higher than the bed
        private static void OnItsPlace(GameObject station, string node)
        {
            var server = station.GetComponent<UnityMultiServer>();
            foreach (var t in station.GetComponentsInChildren<Transform>(true))
                if (t.name == node) { server.inItemPosition = t; return; }
        }

        // the block is lifted, rolled over and set down between the towers of a positioner made to its size
        private static void Turning(UnityMultiServer s)
        {
            Time(s.delayStrategy, "has(t_turn) ? t_turn : 2");
            s.gameObject.AddComponent<BlockTurnView>();
            s.gameObject.AddComponent<UnityBlockTurner>().Fit();
        }

        private static void SubAssembly(UnityMultiServer s)
        {
            s.outputItemPrefab = Item("SubBlock");                      // the kit leaves as a sub-block (its labels size it)
            s.capacity = 3;
            Time(s.delayStrategy, "has(t_sba) ? t_sba : 6");
            s.processBy.requirements.Add(Skill(1, "fitter"));
        }

        private static void Outfitting(UnityMultiServer s)
        {
            s.capacity = 2;
            Time(s.delayStrategy, "has(t_out) ? t_out : 8");
            s.exitLabels = new List<string> { "stage = 'outfitted'" };  // the block leaves with its pipes and fittings (its look)
        }

        // blasted, painted and cured in one of the hall's cells, as many as the station's capacity
        private static void Painting(UnityMultiServer s, int cells)
        {
            s.capacity = cells;
            Time(s.delayStrategy, "has(t_paint) ? t_paint : 10");
            HoldFor(s.processBy, 6);                                    // painters for the painting part, not the curing
            s.exitLabels = new List<string> { "coat = 'painted'" };    // the block leaves in its colour
            s.gameObject.AddComponent<UnityPaintHall>().Fit();
        }

        private static void BlockBays(UnityCombiner c, int bays)
        {
            c.visualMode = UnityCombiner.VisualMode.NewItem;            // the order and its sub-blocks become the block
            c.combinedItemPrefab = Item("Block");
            c.componentLayout = UnityCombiner.ComponentLayout.OnLoad;   // each sub-block goes to its place in the bay
            c.capacity = bays;
            c.requirements = new[] { 1 };
            c.pullModeType = UnityCombiner.PullModeType.SingleLabel;    // a block's own sub-blocks
            c.singleLabelName = "block";
            c.singleLabelValue = "";
            c.updateRequirements = true;                                // as many as the order's nsub
            c.updateLabels = new[] { "nsub" };
            Time(c.delayStrategy, "has(t_ba) ? t_ba : 16");
        }

        private static void Yard(UnityQueue q, int places)
        {
            q.capacity = places;
            q.offerOrder = OfferOrder.AnyAccepted;                    // whichever block the next station takes
        }

        private static void RouteOnTurn(SElement e)
        {
            e.outputStrategy.strategyType = OutputStrategyType.Expression;
            e.outputStrategy.routingExpression = "item.turn == 1 ? 0 : 1";
        }

        private static void Time(RandomProcessConfig r, string expression)
        {
            r.strategyType = RandomProcessType.Expression;
            r.expression = expression;
        }

        private static RandomProcessConfig Constant(float value) =>
            new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = value };

        // the team stays for this part of the process only
        private static void HoldFor(ProcessResourceUse use, float time)
        {
            use.holdForOwnTime = true;
            use.holdFor = Constant(time);
        }

        private static ResourceRequirementSpec Skill(int count, string skill)
        {
            var r = new ResourceRequirementSpec { count = count, label = skill };
            r.query.conditions.Add(new ListCondition("skill", ListOp.Equal, skill));
            return r;
        }

        private static int SafeBlockCount(UnityBlockBreakdown bd)
        {
            try { return bd.Load().BlockCount; }
            catch (System.Exception) { return 0; }
        }

        private static GameObject Group(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            return go;
        }

        private static T Place<T>(GameObject parent, string name, Vector3 at, System.Action<T> setup, params (string, string)[] models)
            where T : SElement
        {
            var go = LibraryPresets.Station(new MenuCommand(parent), name, setup, models);
            go.transform.localPosition = at;
            return go.GetComponent<T>();
        }

        // a point under owner; points are told apart by their names, so it gets one no other point of the scene has
        private static UnityTransportNode Point(Transform owner, string name)
        {
            var taken = new HashSet<string>();
            foreach (var n in UnityCompat.FindAll<UnityTransportNode>(true)) taken.Add(n.NodeId);
            string free = name;
            for (int k = 2; taken.Contains(free); k++) free = $"{name} {k}";
            var go = new GameObject(free);
            go.transform.SetParent(owner, false);
            return go.AddComponent<UnityTransportNode>();
        }

        private static void Connect(SElement from, SElement to)
        {
            if (from == null || to == null) return;
            if (from.nextElements == null) from.nextElements = new List<SElement>();
            from.nextElements.Add(to);
        }

        private static UnityResourceTeam Team(GameObject parent, string name, string memberPrefab, int members, string skill)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.transform.SetParent(parent.transform, false);
            var team = go.AddComponent<UnityResourceTeam>();
            team.teamName = name;
            team.memberPrefab = LibraryModels.Load(LibraryPresets.Members + memberPrefab);
            team.AddMembers(members);
            if (skill != null)
                foreach (var m in team.members) m.properties.Add($"skill = '{skill}'");
            return team;
        }
    }
}
