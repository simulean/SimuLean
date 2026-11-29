using System.Collections.Generic;
using System.Linq;
using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Warehousing
{
    /// <summary>
    /// The Warehousing pack's goods-to-person presets (GameObject → SimuLean → Warehousing, the window's Presets), built only
    /// from the existing elements and settings: shelf pods (a Source of pods carrying their stock on labels), a field of
    /// single-pod storage cells (a Storage System whose lanes of capacity 1 stand on their own nodes), a goods-to-person
    /// picking station (the Picking Station in source-container mode), a pod replenishment station (a Multi-Server that
    /// refills the pods' stock labels), a mobile robot fleet (a Resource Team of AGVs on the network with traffic control,
    /// batteries and parking) and a robot charger (a Transport Node with the charger model docked on it). The pods'
    /// SKUs and stock are shared by the presets that read or write them (<see cref="Skus"/>, <see cref="UnitsPerSku"/>).
    /// Times are given in seconds and converted to the scene clock's unit.
    /// </summary>
    public static class WarehousingPresets
    {
        private const string Menu = "GameObject/SimuLean/Warehousing/";
        private const string Models = LibraryPresets.Models;
        public const string PodModel = "ShelfPod/ShelfPod.fbx";
        public const string ChargerModel = "RobotCharger/RobotCharger.fbx";

        /// <summary>The SKUs a placed pod holds (stock labels <c>stock_&lt;SKU&gt;</c>, the Picking Station's default prefix).</summary>
        public static readonly string[] Skus = { "A", "B", "C", "D" };
        /// <summary>Units of each SKU in a full pod.</summary>
        public const int UnitsPerSku = 20;
        /// <summary>A pod cell's score for a returning pod and for a retrieval: the nearest cell along the network (from the
        /// pod's I/O node; for a retrieval, from where the pod is delivered).</summary>
        public const string DefaultPlacementScore = "-lane.distance";
        public const string DefaultRetrievalScore = "-lane.distance";
        /// <summary>The cell grid of a placed field (rows along Z, columns along X — the flow) and its pitch in metres: one
        /// pod (1.2 m) per cell with 0.3 m between pods.</summary>
        public const int FieldRows = 2, FieldColumns = 6;
        public const float CellPitch = 1.5f;
        /// <summary>The robot's centre at the charger, in front of it (−Z): the model's <c>DockSocket</c> when it has one.</summary>
        public const float DockDistance = 0.76f;

        // ------------------------------------------------------------------ the presets

        [SimuLeanPresetIcon(Models + PodModel)]
        [SimuLeanVariantOf(typeof(UnitySource))]
        [SimuLeanPresetDescription("Shelf pods at the start of the run: a Source of 24 pods (1.20 × 2.20 × 1.20 m, CarrySocket " +
                                   "0.42 m) with stock_A…stock_D = 20 and face = 1; connect it to a Pod Storage Field.")]
        [MenuItem(Menu + "Shelf Pods", false, 30)]
        private static void ShelfPodsMenu(MenuCommand cmd) => ShelfPods(cmd, "Shelf Pods", 24);

        [SimuLeanPresetIcon(Models + "ShelfPod/ShelfPod_Sparse.fbx")]
        [SimuLeanVariantOf(typeof(UnityStorageSystem))]
        [SimuLeanPresetDescription("Single-pod storage cells: a Storage System of 2 × 6 lanes of capacity 1, each on its own node " +
                                   "(1.5 m pitch), deliverToLane, score placement / retrieval -lane.distance; put it under the network.")]
        [MenuItem(Menu + "Pod Storage Field", false, 31)]
        private static void PodStorageFieldMenu(MenuCommand cmd) => PodStorageField(cmd, "Pod Storage Field", FieldRows, FieldColumns);

        [SimuLeanPresetIcon(Models + "PickingStation/PickingStation.fbx")]
        [SimuLeanVariantOf(typeof(UnityPickingStation))]
        [SimuLeanPresetDescription("Goods-to-person picking: a Picking Station in source-container mode, one pod at the bay, 4 " +
                                   "faces (turn 1 s + 1 s per quarter), 9 s per line, 6 s order exchange.")]
        [MenuItem(Menu + "Goods-to-Person Picking Station", false, 32)]
        private static void GoodsToPersonMenu(MenuCommand cmd) => GoodsToPersonStation(cmd, "Goods-to-Person Picking Station");

        [SimuLeanVariantOf(typeof(UnityQueue))]
        [SimuLeanPresetIcon(Models + PodModel)]
        [SimuLeanPresetDescription("A place for one pod in front of a goods-to-person bay, its robot kept under it (release " +
                                   "WhenItemLeaves); chain two or more before the station's stock input, the first one its callTo.")]
        [MenuItem(Menu + "Pod Approach Cell", false, 36)]
        private static void ApproachCellMenu(MenuCommand cmd)
        {
            var go = NewElement<UnityQueue>(cmd, "Pod Approach Cell", out var q);
            ApproachCell(q);
            Selection.activeObject = go;
        }

        [SimuLeanPresetIcon(Models + "UnpackingStation/UnpackingStation.fbx")]
        [SimuLeanVariantOf(typeof(UnityMultiServer))]
        [SimuLeanPresetDescription("Pod replenishment: a Multi-Server (one pod, 60 s) that refills stock_A…stock_D to 20 as the " +
                                   "pod leaves; route the pods running low to it.")]
        [MenuItem(Menu + "Pod Replenishment Station", false, 33)]
        private static void ReplenishmentMenu(MenuCommand cmd) => ReplenishmentStation(cmd, "Pod Replenishment Station");

        [SimuLeanPresetIcon(LibraryPresets.Members + "AGV.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Shelf-lifting robots: AGVs on the network with traffic control (Avoid), 1.5 / 1.2 m/s, 1.5 s " +
                                   "per quarter turn, lift 4 s, batteries (charge under 25 % to 85 %), parking, the pod keeps its heading.")]
        [MenuItem(Menu + "Mobile Robot Fleet", false, 34)]
        private static void FleetMenu(MenuCommand cmd) => MobileRobotFleet(cmd, "Mobile Robot Fleet");

        [SimuLeanPresetIcon(Models + ChargerModel)]
        [SimuLeanVariantOf(typeof(UnityTransportNode))]
        [SimuLeanPresetDescription("A robot charger (0.45 × 0.60 × 0.30 m cabinet, Lamp) on its dock node, 0.76 m in front " +
                                   "(DockSocket); put it under the network and list it in the fleet's energy.chargers.")]
        [MenuItem(Menu + "Robot Charger", false, 35)]
        private static void ChargerMenu(MenuCommand cmd) => RobotCharger(cmd, "Robot Charger");

        // ------------------------------------------------------------------ builders (public: composites and tests)

        /// <summary>A Source of <paramref name="pods"/> shelf pods at time 0 (a schedule in its own inline data table), each
        /// with its stock per SKU (<c>stock_&lt;SKU&gt; = </c><see cref="UnitsPerSku"/>) and the face it presents (<c>face = 1</c>).</summary>
        public static GameObject ShelfPods(MenuCommand cmd, string name, int pods)
        {
            var go = NewElement<UnitySource>(cmd, name, out var src);
            var pod = Load(PodModel);
            if (pod != null) src.itemPrefab = pod;
            else Debug.LogWarning($"[SimuLean] Library model {Models + PodModel} not found.");
            src.separation = 1.5f;
            src.mode = SourceMode.Schedule;
            src.createLabels = Skus.Select(s => $"{SimuLean.PickingStation.DefaultStockLabelPrefix}{s} = {UnitsPerSku}").ToList();
            src.createLabels.Add($"{SimuLean.PickingStation.DefaultFaceLabel} = 1");
            var holder = new GameObject(FreeTableName(name + " fill"));
            holder.transform.SetParent(go.transform, false);
            var table = holder.AddComponent<UnityDataTable>();
            table.source = SimuLean.Serialization.DataSourceKind.Inline;
            table.Rows = new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "POD" },
                ["Q"] = new List<string> { pods.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            };
            src.dataTable = table;
            Selection.activeObject = go;
            return go;
        }

        /// <summary>
        /// A field of single-pod cells: a Storage System with one lane of capacity 1 per cell, each lane on its own Transport
        /// Node (children of the field, named <c>PF&lt;k&gt;_R&lt;row&gt;C&lt;column&gt;</c>, unique in the scene), rows along
        /// Z and columns along X at <see cref="CellPitch"/>. Carriers deliver to the cell chosen when they set off
        /// (<c>deliverToLane</c>); a returning pod goes to the cell of best <see cref="DefaultPlacementScore"/>, a retrieval
        /// takes the pod of best <see cref="DefaultRetrievalScore"/>; the pods placed at the start go in at once
        /// (<c>putAwayByTransport</c> off). The nodes join the network when the field is placed under it.
        /// </summary>
        public static GameObject PodStorageField(MenuCommand cmd, string name, int rows, int columns)
        {
            var go = NewElement<UnityStorageSystem>(cmd, name, out var s);
            s.defaultKind = StorageLaneKind.Selective;
            s.defaultCapacity = 1;
            s.deliverToLane = true;
            s.putAwayByTransport = false;
            s.locationPolicy = StoragePolicyKind.Score;
            s.placementScore = DefaultPlacementScore;
            s.retrievalScore = DefaultRetrievalScore;
            s.itemStackSeparation = 0f;
            s.laneHeading = true;   // a pod stands with its cell's heading until a robot lifts it (then it keeps its own)
            // a pod pulled from the field keeps its robot (one request per visit: cell → approach → bay → cell), and a pull
            // takes the pod nearest the puller
            s.transportBy.release = TransportRelease.WhenItemLeaves;
            s.scorePulls = true;
            string prefix = FreeNodePrefix();
            var cells = new GameObject("Cells");
            cells.transform.SetParent(go.transform, false);
            s.lanesParent = cells.transform;
            s.lanes = new List<StorageLaneDefinition>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    var cell = new GameObject($"{prefix}_R{r}C{c}");
                    cell.transform.SetParent(cells.transform, false);
                    cell.transform.localPosition = new Vector3((c - (columns - 1) * 0.5f) * CellPitch, 0f, (r - (rows - 1) * 0.5f) * CellPitch);
                    var node = cell.AddComponent<UnityTransportNode>();
                    s.lanes.Add(new StorageLaneDefinition
                    {
                        laneId = cell.name, anchor = cell.transform, kind = StorageLaneKind.Selective, capacity = 1, node = node,
                    });
                }
            Selection.activeObject = go;
            return go;
        }

        /// <summary>A Picking Station in source-container mode: the pods come in by its stock input (one at the bay), each
        /// line of its open orders (a put wall of <see cref="DefaultOpenOrders"/>) is picked from a pod present after turning
        /// it to the line's face.</summary>
        public static GameObject GoodsToPersonStation(MenuCommand cmd, string name) =>
            LibraryPresets.Station<UnityPickingStation>(cmd, name, p =>
            {
                p.sourceContainers = true;
                p.faces = 4;
                p.faceTurnBaseTime = Seconds(1);     // a quarter turn 2 s, a half turn 3 s
                p.faceTurnTime = Seconds(1);
                p.lineTime = Constant(9);
                p.delayStrategy = Constant(6);       // the order tote's exchange once its lines are picked
                p.stockCapacity = 1;
                p.returnLeftovers = false;
                // the robots carry the pods only: the order totes leave on a plain link (a conveyor)
                p.transportOrders = false;
                // it calls the pods its lines need, up to 4 on their way (two approach cells and two on the network);
                // callFrom / callTo / waitingOrders are the scene's to wire
                p.callAhead = DefaultCallAhead;
                // a put wall of order totes on the model's bins: every open line the pod at the bay holds is picked
                p.openOrders = DefaultOpenOrders;
                // the pod goes back to a cell and its robot is released there
                p.transportBy.release = TransportRelease.AtDelivery;
            }, ("Picking station", "PickingStation/PickingStation.fbx"));

        /// <summary>The pods a goods-to-person station has called and not yet presented, at most (<c>callAhead</c>).</summary>
        public const int DefaultCallAhead = 4;

        /// <summary>The orders a goods-to-person station holds open at once (<c>openOrders</c>): a put wall of 8 order totes,
        /// on 8 of the PickingStation model's 12 bins.</summary>
        public const int DefaultOpenOrders = 8;

        /// <summary>A queue cell in front of a goods-to-person bay: one pod, its robot kept under it (<c>transportBy.release
        /// = WhenItemLeaves</c>); the team and its location are the scene's to give.</summary>
        public static void ApproachCell(UnityQueue cell)
        {
            cell.capacity = 1;
            cell.transportBy.release = TransportRelease.WhenItemLeaves;
        }

        /// <summary>A Multi-Server taking one pod at a time for 60 s that refills each SKU's stock label as the pod leaves
        /// (<c>replenished</c> counts the pod's visits).</summary>
        public static GameObject ReplenishmentStation(MenuCommand cmd, string name) =>
            LibraryPresets.Station<UnityMultiServer>(cmd, name, m =>
            {
                m.capacity = 1;
                m.delayStrategy = Constant(60);
                m.exitLabels = Skus.Select(s => $"{SimuLean.PickingStation.DefaultStockLabelPrefix}{s} = {UnitsPerSku}").ToList();
                m.exitLabels.Add("replenished = (replenished ?? 0) + 1");
            }, ("Replenishment bench", "UnpackingStation/UnpackingStation.fbx"));

        /// <summary>
        /// A fleet of shelf-lifting robots: the AGV look, Network travel under traffic control with deadlock avoidance,
        /// 1.5 m/s empty and 1.2 m/s loaded, 1.5 s per quarter turn at a node, 4 s to lift and to lower, batteries (100 % =
        /// the capacity; 0.5 % a minute working, 0.1 % idle, 5 % a minute charging; under 25 % after a task it charges to
        /// 85 %, a free robot under 60 % charges while available and yields above 35 %), parking while free, the load
        /// keeping its heading and the battery bars shown. Its chargers and parking nodes are the scene's to give.
        /// </summary>
        public static GameObject MobileRobotFleet(MenuCommand cmd, string name)
        {
            var go = LibraryPresets.Team(cmd, name, "agv");
            var t = go.GetComponent<UnityResourceTeam>();
            t.travel = TeamTravel.Network;
            t.traffic = true;
            t.trafficDeadlocks = TrafficDeadlocks.Avoid;
            t.turnTime = 1.5f;
            t.speed = 1.5f;
            t.speedLoaded = 1.2f;
            t.parkWhenIdle = true;
            t.useEnergy = true;
            t.energy = new TeamEnergySpec
            {
                capacity = 100f, initial = 1f, usePerHourBusy = 30f, usePerHourIdle = 6f, chargeRate = 300f,
                chargeBelow = 0.25f, chargeTo = 0.85f, opportunityBelow = 0.6f, releaseAbove = 0.35f,
            };
            t.loadKeepsHeading = true;
            t.showBatteries = true;
            t.AddMembers(1);
            t.members[0].loadTime = 4f;
            t.members[0].unloadTime = 4f;
            Selection.activeObject = go;
            return go;
        }

        /// <summary>A Transport Node with the charger model docked on it: the model stands in front of the node so that its
        /// <c>DockSocket</c> (where the robot's centre stops, nose towards the charger) is on the node and its <c>Lamp</c>
        /// within reach of the battery view. The node is a charger once it is in the network and in the team's
        /// <c>energy.chargers</c>.</summary>
        public static GameObject RobotCharger(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.AddComponent<UnityTransportNode>();
            var asset = Load(ChargerModel);
            if (asset == null)
            {
                Debug.LogWarning($"[SimuLean] Library model {Models + ChargerModel} not found.");
                Selection.activeObject = go;
                return go;
            }
            var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            model.transform.SetParent(go.transform, false);
            model.transform.localRotation = asset.transform.localRotation;
            model.transform.localScale = asset.transform.localScale;
            model.transform.localPosition = Vector3.zero;
            var dock = FindDeep(model.transform, "DockSocket");
            Vector3 offset = dock != null ? go.transform.InverseTransformPoint(dock.position) : new Vector3(0f, 0f, -DockDistance);
            model.transform.localPosition = new Vector3(-offset.x, 0f, -offset.z);
            Selection.activeObject = go;
            return go;
        }

        // ------------------------------------------------------------------ helpers

        private static GameObject NewElement<T>(MenuCommand cmd, string name, out T element) where T : SElement
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            element = LibraryPresets.AddElement<T>(go);
            return go;
        }

        // seconds in the scene clock's unit
        private static float Seconds(double seconds)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return (float)(seconds / unit);
        }

        private static RandomProcessConfig Constant(double seconds)
            => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = Seconds(seconds) };

        // the first PF<k> no node of the open scenes starts with: the cells of two fields never share an id
        private static string FreeNodePrefix()
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<UnityTransportNode>(true).Where(n => n != null).Select(n => n.NodeId));
            for (int k = 1; ; k++)
            {
                string p = "PF" + k;
                if (!taken.Any(id => id.StartsWith(p + "_", System.StringComparison.Ordinal))) return p;
            }
        }

        // a data table name no table of the open scenes has (tables are found by name)
        private static string FreeTableName(string wanted)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<UnityDataTable>(true).Where(t => t != null).Select(t => t.TableName));
            if (!taken.Contains(wanted)) return wanted;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{wanted} {k}")) return $"{wanted} {k}";
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(Models + path);
    }
}
