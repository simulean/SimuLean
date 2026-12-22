using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Unity.Editor.Healthcare;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The walk grid's membership: a room of the hospital wall kit with its door piece is reachable (the library marks
    /// the door passable, opened in the combined wall too), a room with no door is reported unreachable, its walls in the
    /// grid's Exclude list block nothing, an object in its Include list blocks, a bay's curtain is passable while its body
    /// is not, a stale list is baked again, and a zero-time move is drawn round the walls along the grid.
    /// </summary>
    public class WalkGridPassageTests
    {
        private static readonly Vector3 Far = new Vector3(400f, 0f, -400f);   // away from anything else in the scene
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
            SceneWalkPaths.Forget();
        }

        private GameObject Root(string name)
        {
            var root = new GameObject(name);
            root.transform.position = Far;
            made.Add(root);
            return root;
        }

        // a 6 × 4 m room centred on root (door in the front wall, or none) with an element inside
        private SElement Room(GameObject root, bool door)
        {
            GameObject walls;
            if (door) walls = HealthcarePresets.RoomWalls(new MenuCommand(root), "Room", 6f, 4f);
            else
            {
                walls = new GameObject("Closed Room");
                walls.transform.SetParent(root.transform, false);
                var cmd = new MenuCommand(walls);
                void Side(string n, Vector3 at, float yaw, float len)
                {
                    var w = HealthcarePresets.Wall(cmd, n, len, "HospitalWall/HWall_Panel.fbx", null);
                    w.transform.localPosition = at;
                    w.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                    w.GetComponent<UnityModularStrip>().Rebuild();
                }
                Side("Front", new Vector3(-3f, 0f, -2f), 90f, 6f);
                Side("Back", new Vector3(-3f, 0f, 2f), 90f, 6f);
                Side("Left", new Vector3(-3f, 0f, -2f), 0f, 4f);
                Side("Right", new Vector3(3f, 0f, -2f), 0f, 4f);
            }
            var station = new GameObject("Consult");
            station.transform.SetParent(root.transform, false);
            station.transform.localPosition = new Vector3(0f, 0f, 0.5f);
            return station.AddComponent<UnityDelay>();
        }

        private UnityWalkGrid Grid(GameObject root)
        {
            var go = new GameObject("Walk Grid");
            go.transform.SetParent(root.transform, false);
            var g = go.AddComponent<UnityWalkGrid>();
            g.size = new Vector2(14f, 12f);
            g.cellSize = 0.25f;
            g.clearance = 0.15f;
            g.Bake();
            return g;
        }

        private static bool Unreached(UnityWalkGrid g, SElement e) => WalkGridReach.Unreachable(g).Exists(s => s.Element == e);

        [Test]
        public void ARoomWithAKitDoorIsReachable()
        {
            var root = Root("Door Room");
            var station = Room(root, door: true);
            var g = Grid(root);
            Assert.IsFalse(Unreached(g, station), "the door piece of the hospital wall is walked through");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ARoomWithNoDoorIsReportedUnreachable_AndExcludingItsWallsOpensIt()
        {
            var root = Root("Closed Room");
            var station = Room(root, door: false);
            var g = Grid(root);
            Assert.IsTrue(Unreached(g, station), "a room closed on every side cannot be reached");

            g.exclude.Add(root.transform.Find("Closed Room").gameObject);
            Assert.IsTrue(g.NeedsBake, "the rows were baked with other lists");
            g.Build();   // bakes again: the lists changed
            Assert.IsFalse(g.NeedsBake);
            Assert.IsFalse(Unreached(g, station), "excluded walls block nothing");
        }

        [Test]
        public void AnIncludedObjectBlocksItsFootprint()
        {
            var root = Root("Barrier");
            var zone = GameObject.CreatePrimitive(PrimitiveType.Quad);   // flat: below the obstacle band
            Object.DestroyImmediate(zone.GetComponent<Collider>());
            zone.transform.SetParent(root.transform, false);
            zone.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            zone.transform.localScale = new Vector3(2f, 2f, 1f);
            var g = Grid(root);
            var grid = g.Build();
            int cx = grid.Cell(Far.x, grid.OriginX), cz = grid.Cell(Far.z, grid.OriginZ);
            Assert.IsTrue(grid.IsWalkable(cx, cz), "a flat quad lies on the floor");
            g.include.Add(zone);
            grid = g.Build();
            Assert.IsFalse(grid.IsWalkable(cx, cz), "included, it blocks its footprint");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ABaysCurtainIsPassable_ItsBodyIsNot()
        {
            var asset = LibraryModels.LoadOrWarn("EdTreatmentBay", "test");
            Assert.IsNotNull(asset, "the bay model is in the library");
            var bay = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            made.Add(bay);
            bool curtain = false, body = false;
            foreach (var r in bay.GetComponentsInChildren<Renderer>(true))
            {
                bool isCurtain = r.name.StartsWith("Curtain") || (r.transform.parent != null && r.transform.parent.name.StartsWith("Curtain"));
                if (isCurtain) { curtain = true; Assert.IsTrue(LibraryPassages.Passable(r), r.name + " is walked through"); }
                else { body = true; Assert.IsFalse(LibraryPassages.Passable(r), r.name + " blocks"); }
            }
            Assert.IsTrue(curtain && body, "the bay has a curtain and a body");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AZeroTimeMoveGoesRoundAWallAlongTheGrid()
        {
            var root = Root("Wall Between");
            var wall = HealthcarePresets.Wall(new MenuCommand(root), "Partition", 6f, "HospitalWall/HWall_Panel.fbx", null);
            wall.transform.localPosition = new Vector3(0f, 0f, -3f);   // along +Z through the middle
            wall.GetComponent<UnityModularStrip>().Rebuild();
            Grid(root);
            SceneWalkPaths.Forget();
            var corners = new List<Vector3>();
            Vector3 a = Far + new Vector3(-2f, 0f, 0f), b = Far + new Vector3(2f, 0f, 0f);
            Assert.IsTrue(SceneWalkPaths.Corners(a, b, 0f, corners), "the grid joins the two sides round the wall");
            Assert.IsTrue(corners.Exists(c => Mathf.Abs(c.z - Far.z) > 2.9f), "the way goes past the wall's end");
        }
    }
}
