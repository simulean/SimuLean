using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The Model Check window's list and the SimuLean menu it opens from.</summary>
    public class ModelProblemsTests
    {
        [Test]
        public void AProblemPointsAtTheObjectItNames()
        {
            GameObject mill = new GameObject("Mill"), mill2 = new GameObject("Mill 2");
            try
            {
                var names = new Dictionary<string, GameObject> { ["Mill"] = mill, ["Mill 2"] = mill2, ["Twice"] = null };
                Assert.AreSame(mill2, ModelProblems.ObjectOf("Element 'Mill 2' has no capacity.", names), "the whole name, not its beginning");
                Assert.AreSame(mill, ModelProblems.ObjectOf("Mill: its condition reads 'Mill 2'.", names), "the first one named");
                Assert.IsNull(ModelProblems.ObjectOf("Milling takes no time.", names), "a word that begins like a name");
                Assert.IsNull(ModelProblems.ObjectOf("'Twice' is set twice.", names), "a name of several objects");
            }
            finally { Object.DestroyImmediate(mill); Object.DestroyImmediate(mill2); }
        }

        [Test]
        public void TheListHoldsWhatTheInspectorOfAnElementSays()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var queue = new GameObject("Lonely").AddComponent<UnityQueue>();

            var ofQueue = ModelProblems.Collect().Where(p => p.Object == queue.gameObject).ToList();

            Assert.IsTrue(ofQueue.Any(p => p.Severity == MessageType.Warning && p.Fix != null), "it sends its items nowhere, with its fix");
            Assert.IsTrue(ofQueue.Any(p => p.Severity == MessageType.Info), "nothing sends items to it");
        }

        [Test]
        public void ErrorsComeBeforeWarningsAndNotes()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Warned").AddComponent<UnityQueue>();
            new GameObject("Wrong").AddComponent<UnityQueue>().sendTo = SElement.SendMode.List;

            var order = ModelProblems.Collect().Select(p => p.Severity).ToList();

            Assert.AreEqual(MessageType.Error, order.First());
            CollectionAssert.AreEqual(order.OrderByDescending(s => (int)s).ToList(), order);
        }

        [Test]
        public void TheSimuLeanMenuIsInTheMenuBarAndNowhereElse()
        {
            var items = TypeCache.GetMethodsWithAttribute<MenuItem>()
                .SelectMany(m => m.GetCustomAttributes(typeof(MenuItem), false).Cast<MenuItem>()).ToList();

            Assert.IsEmpty(items.Where(i => i.menuItem.StartsWith("Tools/SimuLean")).Select(i => i.menuItem));
            foreach (string name in new[] { "Model Check", "Model Map", "Set Up Scene", "Fit Floor to Model", "Organize Hierarchy", "Tutorials/First Model" })
                Assert.IsTrue(items.Any(i => i.menuItem == SimuLeanMenu.Root + name), name);
            Assert.IsFalse(items.Any(i => i.menuItem.StartsWith(SimuLeanMenu.Root + "Import")), "what comes from a file is in the Build tab");
            Assert.IsTrue(items.Where(i => i.menuItem.StartsWith(SimuLeanMenu.Checks))
                               .All(i => i.priority >= SimuLeanMenu.Maintenance), "maintenance last");
        }
    }
}
