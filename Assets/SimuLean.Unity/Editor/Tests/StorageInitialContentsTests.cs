using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using SimuLean.Serialization;
using SimuLean.Storage;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A storage's stock at time 0 from a scene data table: the table and its column names reach the engine with the
    /// storage, and the built model starts with the loads in their lanes.
    /// </summary>
    public class StorageInitialContentsTests
    {
        private Scene scene;
        private readonly List<GameObject> created = new List<GameObject>();

        [SetUp]
        public void SetUp() => scene = EditorSceneManager.NewPreviewScene();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
            created.Clear();
            EditorSceneManager.ClosePreviewScene(scene);
        }

        private GameObject New(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent == null) { SceneManager.MoveGameObjectToScene(go, scene); created.Add(go); }
            else go.transform.SetParent(parent);
            return go;
        }

        [Test]
        public void TheSceneStorageStartsWithTheTablesLoadsInTheirLanes()
        {
            var root = New("Model");
            var rack = New("Yard", root.transform).AddComponent<UnityStorageRack>();
            rack.style = StorageRackStyle.FloorStorage;
            rack.bays = 2; rack.slotsPerBay = 1; rack.levels = 1; rack.depth = 1;
            rack.Rebuild();
            var lanes = rack.ResolveLanes();
            Assert.GreaterOrEqual(lanes.Count, 2, "two floor lanes");
            string a = lanes[0].LaneId, b = lanes[1].LaneId;

            var table = New("Stock", root.transform).AddComponent<UnityDataTable>();
            table.tableName = "yard stock";
            table.Rows = new Dictionary<string, List<string>>
            {
                ["slot"] = new List<string> { a, b },
                ["kind"] = new List<string> { "C40", "C20" },
                ["pod"] = new List<string> { "VLC", "ALG" },
            };
            rack.contentsFrom = table;
            rack.contentsLaneColumn = "slot";
            rack.contentsTypeColumn = "kind";

            var config = SceneExtractor.Extract(root).Config;
            var yard = config.Elements.Single(e => e.Name == "Yard");
            var s = yard.SettingsAs<StorageSystemSettings>();
            Assert.AreEqual("yard stock", s.ContentsFrom, "the table by name");
            Assert.AreEqual("slot", s.ContentsLaneColumn);
            Assert.AreEqual(StorageContents.DefaultPositionColumn, s.ContentsPositionColumn, "an unset column keeps its default");

            var factory = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
            factory.BuildModel(config);
            factory.StartModel();
            var built = (StorageSystem)factory.GetElement(yard.Id);
            Assert.AreEqual(2, built.StoredItems.Count, "two loads at time 0");
            Assert.AreEqual("C40", built.GetLane(a).Contents[0].Item.Name);
            Assert.AreEqual("ALG", built.GetLane(b).Contents[0].Item.GetLabelText("pod"));
            Assert.AreEqual(2.0, built.GetStatsContentCurrent(), 1e-12, "content counts them from time 0");
        }

        [Test]
        public void ATableThatDoesNotFitTheLanesStopsTheBuild()
        {
            var root = New("Model");
            var rack = New("Yard", root.transform).AddComponent<UnityStorageRack>();
            rack.style = StorageRackStyle.FloorStorage;
            rack.bays = 1; rack.slotsPerBay = 1; rack.levels = 1; rack.depth = 1;
            rack.Rebuild();
            var table = New("Stock", root.transform).AddComponent<UnityDataTable>();
            table.Rows = new Dictionary<string, List<string>> { ["lane"] = new List<string> { "nowhere" } };
            rack.contentsFrom = table;

            var config = SceneExtractor.Extract(root).Config;
            var e = Assert.Throws<System.FormatException>(() => new SimuLean.Headless.HeadlessModelFactory(new SimClock(1)).BuildModel(config));
            StringAssert.Contains("row 1: no lane 'nowhere'", e.Message);
        }
    }
}
