using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SimuLean.Unity.Editor.Naval;
using SimuLean.Unity.Naval;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The bays of a block shop drawn from their data, the assembly a part belongs to, and points told apart by their names.
    /// </summary>
    public class BlockShopTests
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

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ThereIsABayForEachAssemblyAsLargeAsItsBlock()
        {
            var go = new GameObject("Bays");
            var combiner = go.AddComponent<UnityCombiner>();
            combiner.capacity = 3;
            var bays = go.AddComponent<UnityBlockBays>();
            bays.Fit();
            Assert.AreEqual(3, bays.Cells);
            Assert.AreEqual(bays.CellLength, combiner.assemblySpacing, 1e-4f);
            Assert.AreEqual(UnityBlockBays.StoolTop, combiner.itemPosition.localPosition.y, 1e-4f);
            Assert.AreEqual(6, go.transform.Cast<Transform>().Count(t => t.name.StartsWith("Place_Staff_Work_")), "two people a bay");
            float three = Width(go);

            combiner.capacity = 1;
            bays.Fit();
            Assert.AreEqual(2, go.transform.Cast<Transform>().Count(t => t.name.StartsWith("Place_Staff_Work_")));
            Assert.AreEqual(2f * bays.CellLength, three - Width(go), 0.05f, "two bays fewer");
        }

        private static float Width(GameObject go)
        {
            var all = go.GetComponentsInChildren<Renderer>();
            Assert.IsNotEmpty(all, "the bays are drawn");
            var b = all[0].bounds;
            foreach (var r in all) b.Encapsulate(r.bounds);
            return b.size.x;
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheCraneOfTheTemplateHasAPointOfItsOwnAtEachStation()
        {
            string db = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean_blockshop_" + System.Guid.NewGuid().ToString("N") + ".db");
            try
            {
                var first = NavalPresets.BlockShop(null, db);
                var second = NavalPresets.BlockShop(null, db);
                second.transform.position = new Vector3(0f, 0f, 100f);
                var ids = UnityCompat.FindAll<UnityTransportNode>(true).Where(n => n.gameObject.scene == scene).Select(n => n.NodeId).ToList();
                Assert.GreaterOrEqual(ids.Count, 6);
                CollectionAssert.AllItemsAreUnique(ids, "two copies of the template");
                Assert.AreNotEqual(first, second);
            }
            finally
            {
                SimuLean.Data.ProjectDatabaseRegistry.CloseAll();
                if (System.IO.File.Exists(db)) System.IO.File.Delete(db);
            }
        }

        [Test]
        public void PointsInDifferentPlacesWithOneNameAreReported()
        {
            var root = new GameObject("Model");
            foreach (float x in new[] { 0f, 10f })
            {
                var point = new GameObject("Crane Point");
                point.transform.SetParent(root.transform, false);
                point.transform.localPosition = new Vector3(x, 0f, 0f);
                point.AddComponent<UnityTransportNode>();
            }
            LogAssert.Expect(LogType.Warning, new Regex("share a name: 'Crane Point'"));
            var nodes = SceneExtractor.Extract(root).Config.Network.Nodes;
            Assert.AreEqual(1, nodes.Count);
        }
    }
}
