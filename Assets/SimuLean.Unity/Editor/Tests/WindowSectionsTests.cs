using System.Linq;
using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What the SimuLean window's sections say of a long list: the pack of an example, the length of a run, whose a table is.</summary>
    public class WindowSectionsTests
    {
        /// <summary>A showcase carries the colour of its field, so each must have one; two packs never share theirs.</summary>
        [Test]
        public void EveryShowcaseIsOfAPackWithItsOwnColour()
        {
            foreach (string scene in PackContents.ScenesOf(SimuLeanPacks.Showcases))
                CollectionAssert.Contains(SimuLeanPacks.Optional, SimuLeanModels.FieldOf(scene), scene);
            var colours = SimuLeanPacks.Optional.Where(p => p != SimuLeanPacks.Showcases).Append(SimuLeanPacks.Core).Select(SimuLeanPacks.ColorOf).ToList();
            CollectionAssert.AllItemsAreUnique(colours);
            Assert.AreEqual(SimuLeanPacks.Core, SimuLeanModels.FieldOf("Assets/Scenes/Tutorials/01_MM1.unity"));
        }

        [TestCase(28800, 1, "28800 s (8 h)")]
        [TestCase(90, 1, "90 s")]
        [TestCase(480, 60, "480 min (8 h)")]
        [TestCase(5, 3600, "5 h")]
        [TestCase(72, 3600, "72 h (3 days)")]
        [TestCase(10000, 1, "10000 s (≈ 2.8 h)")]
        public void ALongTimeIsAlsoSaidInHoursOrDays(double time, double unit, string said) => Assert.AreEqual(said, SimuLeanGUI.Duration(time, unit));

        [Test]
        public void TheTablesOfTheSavedResultsAreToldFromTheUsers()
        {
            Assert.IsTrue(SimuLeanWindow.IsKeptResults("rs_runs"));
            Assert.IsFalse(SimuLeanWindow.IsKeptResults("service_times"));
            CollectionAssert.AreEquivalent(new[] { "metadata", "runs", "results" }, SimuLeanWindow.ExportedResults(new[] { "metadata", "runs", "results", "service_times" }));
            Assert.IsEmpty(SimuLeanWindow.ExportedResults(new[] { "tasks", "runs" }), "with no export, they are the user's");
        }
    }
}
