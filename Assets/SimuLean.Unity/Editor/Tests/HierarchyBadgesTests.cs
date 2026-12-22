using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What the Hierarchy says of a row: a SimuLean object's library name, nothing for any other object.</summary>
    public class HierarchyBadgesTests
    {
        private GameObject go;

        [TearDown]
        public void TearDown()
        {
            if (go != null) Object.DestroyImmediate(go);
        }

        [Test]
        public void AnElementsRowShowsItsLibraryName()
        {
            go = new GameObject("CNC");
            var queue = go.AddComponent<UnityQueue>();

            string label = HierarchyBadges.LibraryNameOf(go, out SElement element);

            Assert.AreEqual(typeof(UnityQueue).GetCustomAttribute<SimuLeanElementAttribute>().DisplayName, label);
            Assert.AreSame(queue, element, "the state dot reads the row's element");
        }

        [Test]
        public void AToolsRowShowsItsLibraryNameWithoutAnElement()
        {
            go = new GameObject("Clock");
            go.AddComponent<UnitySimClock>();

            string label = HierarchyBadges.LibraryNameOf(go, out SElement element);

            Assert.AreEqual(typeof(UnitySimClock).GetCustomAttribute<SimuLeanToolAttribute>()?.DisplayName, label);
            Assert.IsNull(element);
        }

        [Test]
        public void AnObjectThatIsNotSimuLeansHasNoBadge()
        {
            go = new GameObject("Lamp");
            go.AddComponent<Light>();

            Assert.IsNull(HierarchyBadges.LibraryNameOf(go, out SElement element));
            Assert.IsNull(element);
        }

        [Test]
        public void AStoppedElementIsNotDrawnAsWorking()
        {
            Assert.AreNotEqual(HierarchyBadges.StateColor("PROCESSING"), HierarchyBadges.StateColor("BREAKDOWN"));
            Assert.AreNotEqual(HierarchyBadges.StateColor("PROCESSING"), HierarchyBadges.StateColor("BLOCKED"));
            Assert.AreNotEqual(HierarchyBadges.StateColor("PROCESSING"), HierarchyBadges.StateColor("IDLE"));
        }
    }
}
