using System.Collections.Generic;
using SimuLean.Gis.Editor;
using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The presets of the Roads pack (GameObject → SimuLean → Roads): the lorries, a network with the classes of road to draw on,
    /// and a road transport already wired (<i>Road Deliveries</i>): an invented network of a
    /// motorway, main roads and streets with real lengths and limits, a depot with orders, three customers and the lorries
    /// that serve them by the fastest way. The start of a model whose roads are drawn by hand; those of a real area come
    /// from its map (<see cref="RoadImporter"/>).
    /// </summary>
    public static class RoadPresets
    {
        /// <summary>Metres of road in a metre of the scene.</summary>
        private const float Scale = 250f;
        private const string Site = "SinkStation/SinkStation.fbx";

        private const string Resources = SimuLeanRoles.MenuRoot + SimuLeanPacks.Roads + "/" + SimuLeanRoles.Resources;

        [SimuLeanPresetIcon("Prefabs/ResourceMembers/Lorry.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Lorries at their size, at up to 80 km/h, that take the fastest way of the scene's network " +
                                   "(straight lines while there is none: placed before the network, give them travel = Network).")]
        [MenuItem(Resources + "/Lorries", false, 10)]
        private static void LorriesMenu(MenuCommand cmd) => Lorries(cmd, "Lorries", "lorry");

        [SimuLeanPresetIcon("Prefabs/ResourceMembers/MapLorry.prefab")]
        [SimuLeanVariantOf(typeof(UnityResourceTeam), "Vehicles")]
        [SimuLeanPresetDescription("Lorries drawn at a quarter of their size, for the roads of a map; otherwise as Lorries.")]
        [MenuItem(Resources + "/Map Lorries", false, 11)]
        private static void MapLorriesMenu(MenuCommand cmd) => Lorries(cmd, "Map Lorries", "map lorry");

        [SimuLeanPresetIcon("Prefabs/ResourceMembers/MapLorry.prefab")]
        [SimuLeanVariantOf(typeof(UnityTransportNetwork))]
        [SimuLeanPresetDescription("A network with the classes of road and their limits — motorway 90 km/h, main 70, street 30 — painted " +
                                   "by class, and a first road of 5 km between two places: add nodes and tracks, or import a map on it.")]
        [MenuItem(Resources + "/Road Network", false, 20)]
        private static void RoadNetworkMenu(MenuCommand cmd) => RoadNetwork(cmd, "Road Network");

        private static UnityResourceTeam Lorries(MenuCommand cmd, string name, string kind)
        {
            var team = LibraryPresets.Team(cmd, name, kind).GetComponent<UnityResourceTeam>();
            team.routeBy = RouteCriterion.Time;
            team.network = UnityCompat.FindAny<UnityTransportNetwork>();
            if (team.network != null) team.travel = TeamTravel.Network;
            return team;
        }

        public static UnityTransportNetwork RoadNetwork(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(root, "Create " + name);
            var roads = root.AddComponent<UnityTransportNetwork>();
            Classes(roads);
            foreach (var (id, x) in new[] { ("Place A", -10f), ("Place B", 10f) })
                roads.nodes.Add(Child(root, id, new Vector3(x, 0f, 0f)).AddComponent<UnityTransportNode>());
            Road(roads, roads.nodes[0], roads.nodes[1], "main");
            RoadImporter.Markings(roads);
            Selection.activeObject = root;
            return roads;
        }

        private static void Classes(UnityTransportNetwork roads)
        {
            Profile(roads, "motorway", 90);
            Profile(roads, "main", 70);
            Profile(roads, "street", 30);
        }

        [SimuLeanPresetIcon("Prefabs/ResourceMembers/MapLorry.prefab")]
        [SimuLeanPresetDescription("Deliveries by road: a depot with an order every 10 min, three customers, four lorries that take " +
                                   "the fastest way, and a network of a motorway (90 km/h), main roads (70) and streets (30) drawn at 1:250.")]
        [MenuItem(SimuLeanRoles.MenuRoot + SimuLeanPacks.Roads + "/" + SimuLeanRoles.Templates + "/Road Deliveries", false, 62)]
        private static void RoadDeliveriesMenu(MenuCommand cmd) => RoadDeliveries(cmd, "Road Deliveries");

        /// <summary>The whole of it under one plain group; from the depot (−X) to the customers.</summary>
        public static GameObject RoadDeliveries(MenuCommand cmd, string name)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(root, "Create " + name);
            PresetGroup.Mark(root);

            var roads = Child(root, "Roads", Vector3.zero).AddComponent<UnityTransportNetwork>();
            Classes(roads);
            Profile(roads, "yard", 10);
            UnityTransportNode Node(string id, float x, float z)
            {
                var n = Child(roads.gameObject, id, new Vector3(x, 0f, z)).AddComponent<UnityTransportNode>();
                roads.nodes.Add(n);
                return n;
            }
            var depot = Node("Depot", -20, -6);
            var west = Node("West Junction", -14, -2);
            var east = Node("East Junction", 14, -2);
            var town = Node("Town", 0, 6);
            var north = Node("North", 4, 11);
            var far = Node("East", 20, 3);
            var south = Node("South", 4, -10);
            Road(roads, depot, west, "main");
            Road(roads, west, east, "motorway");
            Road(roads, west, town, "main");
            Road(roads, town, east, "main");
            Road(roads, town, north, "street");
            Road(roads, east, far, "main");
            Road(roads, east, south, "main");
            Road(roads, west, south, "street");   // the shortest way to the south, not the fastest
            var lorries = LibraryPresets.Team(new MenuCommand(root), "Lorries", "map lorry").GetComponent<UnityResourceTeam>();
            lorries.transform.localPosition = new Vector3(-20f, 0f, -19f);
            lorries.AddMembers(4);
            lorries.travel = TeamTravel.Network;
            lorries.network = roads;
            lorries.routeBy = RouteCriterion.Time;
            lorries.homeNode = depot;
            lorries.returnHome = true;
            // a bay each behind the depot, so those waiting are seen side by side
            for (int i = 0; i < 4; i++)
            {
                var bay = Node("Bay " + (i + 1), -26, -9f - 2.5f * i);
                roads.edges.Add(new UnityTransportNetwork.EdgeDefinition { nodeA = depot, nodeB = bay, profile = "yard", manualLength = 50 });
                lorries.parkingNodes.Add(bay);
            }

            var orders = Element<UnitySource>(root, "Orders", new Vector3(-27f, 0f, -3f), null, "SourceStation/SourceStation.fbx");
            orders.mode = SourceMode.InterArrival;
            orders.interArrivalDistribution = Minutes(10);
            var stock = Element<UnityQueue>(root, "Depot Stock", new Vector3(-23f, 0f, -3f), depot, "BufferPosition/BufferPosition.fbx");
            stock.capacity = 100;
            stock.outputStrategy.strategyType = OutputStrategyType.RoundRobin;
            stock.transportBy = new TransportResourceUse { team = lorries };
            orders.nextElements = new List<SElement> { stock };
            stock.nextElements = new List<SElement>
            {
                Element<UnitySink>(root, "Customer North", new Vector3(4f, 0f, 13.5f), north, Site),
                Element<UnitySink>(root, "Customer East", new Vector3(23f, 0f, 3f), far, Site),
                Element<UnitySink>(root, "Customer South", new Vector3(4f, 0f, -13f), south, Site),
            };
            RoadImporter.Markings(roads);
            Selection.activeObject = root;
            return root;
        }

        private static GameObject Child(GameObject parent, string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = at;
            return go;
        }

        private static T Element<T>(GameObject root, string name, Vector3 at, UnityTransportNode location, string model) where T : SElement
        {
            var element = LibraryPresets.AddElement<T>(Child(root, name, at));
            element.location = location;
            LibraryPresets.AddModel(element.gameObject, (System.IO.Path.GetFileNameWithoutExtension(model), model));
            element.gameObject.AddComponent<UnityElementLabel>().text = "{name}";
            return element;
        }

        private static void Profile(UnityTransportNetwork roads, string id, float kmPerHour)
            => roads.profiles.Add(new UnityTransportNetwork.ProfileDefinition { id = id, maxSpeed = kmPerHour / 3.6f });

        private static void Road(UnityTransportNetwork roads, UnityTransportNode a, UnityTransportNode b, string profile)
            => roads.edges.Add(new UnityTransportNetwork.EdgeDefinition
            {
                nodeA = a, nodeB = b, profile = profile,
                manualLength = Mathf.Round(Scale * Vector3.Distance(a.transform.localPosition, b.transform.localPosition)),
            });

        private static RandomProcessConfig Minutes(double minutes)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 60 * minutes / unit };
        }
    }
}
