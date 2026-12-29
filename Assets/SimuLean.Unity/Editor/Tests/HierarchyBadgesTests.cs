using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SimuLean.Results.Charts;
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
            foreach (string state in new[] { "BREAKDOWN", "BLOCKED", "IDLE" })
            {
                Assert.AreNotEqual(ChartPalette.StateColor("PROCESSING"), ChartPalette.StateColor(state));
                Assert.AreNotEqual(ChartPalette.StateSymbol("PROCESSING"), ChartPalette.StateSymbol(state));
            }
        }

        [Test]
        public void EveryStateOfTheEngineAndItsModulesHasAColourAndASymbol()
        {
            var missing = System.AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name.StartsWith("SimuLean."))
                .SelectMany(a => a.GetTypes())
                .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(f => f.IsInitOnly && f.FieldType == typeof(ElementState))
                .Select(f => ((ElementState)f.GetValue(null)).Name)
                .Where(n => n != null && ChartPalette.StateSymbol(n) == "").Distinct().ToList();

            Assert.IsEmpty(missing, "states without a row in ChartPalette");
        }
    }
}
