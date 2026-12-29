using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Unity.Editor.Naval;
using SimuLean.Unity.Naval;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The paint hall and the turning positioner drawn from their data: a cell for each slot of the station, as large as its
    /// block, with a door that shuts while it is painted; a block lifted clear of the floor to be turned, and lying on the
    /// floor once it is; and the template that paints the sample hull's blocks.
    /// </summary>
    public class PaintShopTests
    {
        private Scene scene;
        private bool temporary;

        [SetUp]
        public void SetUp()
        {
            var active = SceneManager.GetActiveScene();
            temporary = !string.IsNullOrEmpty(active.path);
            scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
        }

        [TearDown]
        public void TearDown()
        {
            if (temporary) EditorSceneManager.CloseScene(scene, true);
            else foreach (var go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);
        }

        // the station's view in a scene keeps the item's visual (the headless view drops it)
        private sealed class KeepVisual : IVElement
        {
            public void ReportState(string msg) { }
            public object GenerateItem(int type) => null;
            public void LoadItem(Item vItem) { }
            public void UnloadItem(Item vItem) { }
        }

        private static UnityPaintHall Hall(int cells, float length = 14.4f, float breadth = 12f, float height = 7.2f)
        {
            var go = new GameObject("Painting");
            go.AddComponent<UnityMultiServer>().capacity = cells;
            var hall = go.AddComponent<UnityPaintHall>();
            (hall.blockLength, hall.blockBreadth, hall.blockHeight) = (length, breadth, height);
            hall.Fit();
            return hall;
        }

        private static MultiServer Station(int capacity, double time, SimClock clock)
        {
            var ms = new MultiServer(Enumerable.Range(0, capacity).Select(_ => (IRandomSampler)new ConstantRandomProcess(time)).ToArray(),
                                     "Station", clock, vElement: new KeepVisual());
            ms.Start();
            return ms;
        }

        private static GameObject Block(Vector3 size)
        {
            // its pivot under its middle, as the library's blocks have it
            var block = new GameObject("Block");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            body.SetParent(block.transform, false);
            body.localScale = size;
            body.localPosition = Vector3.up * size.y / 2f;
            return block;
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [TestCase(1, 14.4f, 12f, 7.2f)]
        [TestCase(3, 9f, 6f, 3f)]
        public void AHallHasACellForEachSlotAsLargeAsItsBlockNeeds(int cells, float length, float breadth, float height)
        {
            var hall = Hall(cells, length, breadth, height);
            var station = hall.GetComponent<UnityMultiServer>();
            Assert.AreEqual(length + 2f * hall.clearance, station.separation, 1e-3f, "the slots stand a cell apart");
            Assert.AreEqual(cells * (length + 2f * hall.clearance), hall.Length, 1e-3f);
            ItemVisuals.Bounds(hall.transform.Find(ModularKit.GeneratedName).gameObject, out Bounds box);
            Assert.AreEqual(hall.Length, box.size.x, 3.5f, "its walls (and the duct's end)");
            Assert.Greater(box.max.y, UnityBerth.KeelHeight + height + 1f, "higher than the block on its supports");
            Assert.AreEqual(2 * cells, ServicePlaces.Of(station).Of(PlaceRole.Staff).Count, "two people in each cell");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheHallFollowsItsStationsCapacity()
        {
            var hall = Hall(3);
            var station = hall.GetComponent<UnityMultiServer>();
            station.capacity = 1;
            Assert.IsTrue(hall.Stale);
            hall.Fit();
            Assert.IsFalse(hall.Stale);
            Assert.AreEqual(hall.CellLength, hall.Length, 1e-3f);
            Assert.AreEqual(2, ServicePlaces.Of(station).Of(PlaceRole.Staff).Count, "the places of the other cells went with them");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ACellsDoorIsShutWhileItsBlockIsPainted()
        {
            var hall = Hall(2);
            var clock = new SimClock(1);
            var ms = Station(2, 10, clock);
            Assert.IsTrue(ms.Receive(new Item(0) { vItem = Block(Vector3.one) }));
            hall.MoveDoors(ms, hall.doorTime / 2f);
            Assert.AreEqual(0.5f, hall.DoorOpen(0), 1e-3f, "on its way");
            hall.MoveDoors(ms, hall.doorTime);
            Assert.AreEqual(0f, hall.DoorOpen(0), 1e-3f);
            Assert.AreEqual(1f, hall.DoorOpen(1), 1e-3f, "the empty cell stays open");
            clock.AdvanceClock(20);
            hall.MoveDoors(ms, hall.doorTime);
            Assert.AreEqual(1f, hall.DoorOpen(0), 1e-3f, "done: it opens for the block to leave");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ABlockIsLiftedClearOfTheFloorToBeTurned()
        {
            var go = new GameObject("Turning");
            go.AddComponent<UnityMultiServer>();
            var view = go.AddComponent<BlockTurnView>();
            var turner = go.AddComponent<UnityBlockTurner>();
            turner.Fit();
            var ms = Station(1, 10, new SimClock(1));
            var block = Block(new Vector3(14.4f, 1.8f, 12f));
            block.transform.position = Vector3.up * UnityBlockTurner.Rest;
            Assert.IsTrue(ms.Receive(new Item(0) { vItem = block }));

            for (int i = 0; i <= 40; i++)
            {
                view.Turn(ms, i * 0.25f, 1f);
                ItemVisuals.Bounds(block, out Bounds box);
                Assert.Greater(box.min.y, i % 40 == 0 ? UnityBlockTurner.Rest - 1e-3f : 0f, $"at {i * 0.25f} of 10");
                Assert.AreEqual(box.center.y, turner.SlideHeight, 0.05f, "the towers hold it by its middle");
                if (i == 20) Assert.AreEqual(turner.AxisHeight, box.center.y, 1e-2f, "on the axis while it rolls");
            }
            Assert.AreEqual(-1f, block.transform.up.y, 1e-3f, "turned over");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ABlockLeftAskewIsTurnedSquareBetweenTheTowers()
        {
            var go = new GameObject("Turning");
            go.AddComponent<UnityMultiServer>();
            var view = go.AddComponent<BlockTurnView>();
            var turner = go.AddComponent<UnityBlockTurner>();
            turner.Fit();
            var ms = Station(1, 10, new SimClock(1));
            var block = Block(new Vector3(14.4f, 0.6f, 6f));
            block.transform.SetPositionAndRotation(new Vector3(0.4f, UnityBlockTurner.Rest + 0.5f, -0.3f), Quaternion.Euler(0f, 15f, 0f));   // as the crane left it
            Assert.IsTrue(ms.Receive(new Item(0) { vItem = block }));

            for (int i = 0; i <= 40; i++)
            {
                view.Turn(ms, i * 0.25f, 1f);
                ItemVisuals.Bounds(block, out Bounds box);
                Assert.AreEqual(14.4f, box.size.x, 1e-2f, "square to the towers");
                Assert.AreEqual(0f, box.center.x, 1e-2f, "between them");
                Assert.AreEqual(0f, box.center.z, 1e-2f);
            }
            var claws = turner.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Claw_")).ToList();
            Assert.AreEqual(8, claws.Count);
            foreach (var claw in claws) Assert.Less(Mathf.Abs(claw.position.z), 3f, "the claws are on the block, narrower than the largest");
        }

        [Test]
        public void ATurnedBlockLiesOnWhatWasItsTop()
        {
            var block = Block(new Vector3(8f, 2f, 6f));
            Assert.AreEqual(0f, ItemVisuals.PivotHeight(block), 1e-3f);
            block.transform.rotation = Quaternion.Euler(180f, 0f, 0f);
            Assert.AreEqual(2f, ItemVisuals.PivotHeight(block), 1e-3f, "upside down its pivot is on top");
            block.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(180f, 0f, 0f);
            Assert.AreEqual(2f, ItemVisuals.PivotHeight(block), 1e-3f, "whatever its heading");
            block.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
            Assert.AreEqual(0f, ItemVisuals.PivotHeight(block), 1e-3f, "one still pitched by the slope it came along is laid level");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void APaintedBlockShowsItsCoat()
        {
            var block = Object.Instantiate(LibraryModels.Load(LibraryPresets.Items + "Block.prefab"));
            var look = block.GetComponentInChildren<ParametricBlockLook>();
            var item = new Item(0) { vItem = block };
            item.SetLabelValue("kind", "flat");
            look.Bind(item);
            Assert.IsFalse(look.Look.GetComponentInChildren<Renderer>().HasPropertyBlock(), "in primer: the model's own colours");
            item.SetLabelValue("coat", "painted");
            look.Bind(item);
            Assert.IsTrue(look.Look.GetComponentInChildren<Renderer>().HasPropertyBlock());
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ThePaintShopTemplatePaintsTheSampleHullsBlocks()
        {
            string db = Path.Combine(Path.GetTempPath(), "simulean_paint_" + System.Guid.NewGuid().ToString("N") + ".db");
            try
            {
                var root = NavalPresets.PaintShop(null, db);
                root.GetComponentInChildren<UnitySink>().keepItems = true;
                var clock = new SimClock(7);
                var model = new SimuLean.Headless.HeadlessModelFactory(clock);
                var cfg = SceneExtractor.Extract(root).Config;
                Assert.IsTrue(cfg.Elements.First(e => e.Type == "MultiServer").Has("processBy.holdFor"), "the painters are free while it cures");
                cfg.MaxSimulationTime = 5000;
                model.BuildModel(cfg);
                model.StartModel();
                clock.AdvanceClock(5000);         // without a scene clock its unit is the second: the transporter needs them
                var painted = ((Sink)model.Find("To Erection")).Kept;
                Assert.AreEqual(4, painted.Count);
                Assert.IsTrue(painted.All(b => b.GetLabelText("coat") == "painted"));
            }
            finally
            {
                SimuLean.Data.ProjectDatabaseRegistry.CloseAll();
                if (File.Exists(db)) File.Delete(db);
            }
        }
    }
}
