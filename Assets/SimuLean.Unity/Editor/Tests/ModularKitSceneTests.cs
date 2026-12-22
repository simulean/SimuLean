using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A modular kit's generated pieces stay out of the scene file and come back when the scene is opened: a hall's scene
    /// stays small, and the open scene keeps its pieces through the save.
    /// </summary>
    public class ModularKitSceneTests
    {
        private const string Temp = "Assets/__ModularKitSceneTest__";
        private bool hosted;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            // a scene is made beside the open ones, which needs no untitled one (the test runner's is): save it here
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            hosted = string.IsNullOrEmpty(active.path);
            if (hosted) Assert.IsTrue(EditorSceneManager.SaveScene(active, Temp + "/Host.unity"));
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (s.path.StartsWith(Temp + "/") && UnityEngine.SceneManagement.SceneManager.sceneCount > 1
                    && !(hosted && s.path == Temp + "/Host.unity"))
                    EditorSceneManager.CloseScene(s, true);
            }
            if (hosted) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
        }

        [Test]
        public void AWallIsSavedWithoutItsGeneratedPiecesAndRebuiltWhenOpened()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var go = new GameObject("Wall");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            var wall = go.AddComponent<UnityModularWall>();
            wall.length = 24f;
            wall.Rebuild();
            Assume.That(wall.HasGenerated, "the kit's pieces are in the project");
            string path = Temp + "/Wall.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
            Assert.IsTrue(wall.HasGenerated, "the open scene keeps its pieces");
            Assert.AreEqual(HideFlags.None, wall.transform.Find(ModularKit.GeneratedName).gameObject.hideFlags, "unmarked after the save");
            string text = File.ReadAllText(path);
            StringAssert.DoesNotContain("SimuLeanCombined", text, "no combined mesh in the file");
            StringAssert.DoesNotContain("m_Name: " + ModularKit.GeneratedName, text, "no generated container in the file");

            EditorSceneManager.CloseScene(scene, true);
            var opened = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            UnityModularWall back = null;
            foreach (var root in opened.GetRootGameObjects()) back = back ?? root.GetComponentInChildren<UnityModularWall>();
            Assert.IsNotNull(back);
            Assert.IsTrue(back.HasGenerated, "rebuilt when the scene is opened");
            Assert.IsFalse(opened.isDirty, "opening it does not mark it modified");
        }

        [Test]
        public void AnOpenDoorStaysOpenWhenTheSceneIsOpenedAgain()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var go = new GameObject("Wall");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            var wall = go.AddComponent<UnityModularWall>();
            wall.length = 12f;
            wall.openings.Add(new UnityModularWall.Opening { cell = 1, open = 1f });
            wall.openings.Add(new UnityModularWall.Opening { cell = 4 });
            wall.Rebuild();
            Assume.That(wall.HasGenerated, "the kit's pieces are in the project");
            Assert.IsTrue(wall.Doors[0].IsOpen, "built open");
            Assert.IsTrue(wall.Doors[1].IsClosed, "the other one closed");
            string path = Temp + "/DoorWall.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));

            EditorSceneManager.CloseScene(scene, true);
            var opened = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            UnityModularWall back = null;
            foreach (var root in opened.GetRootGameObjects()) back = back ?? root.GetComponentInChildren<UnityModularWall>();
            Assert.IsNotNull(back);
            var doors = back.Doors;
            Assert.AreEqual(2, doors.Length);
            Assert.IsTrue(doors[0].IsOpen, "still open: its state is kept with the opening, not with the rebuilt door");
            Transform leaf = doors[0].transform.Find("Leaf"), shut = doors[1].transform.Find("Leaf");
            if (leaf != null && shut != null)
                Assert.AreEqual(shut.localPosition.y + UnityIndustrialDoor.SectionalTravel, leaf.localPosition.y, 0.01f, "its leaf raised");
            Assert.IsTrue(doors[1].IsClosed);
        }
    }
}
