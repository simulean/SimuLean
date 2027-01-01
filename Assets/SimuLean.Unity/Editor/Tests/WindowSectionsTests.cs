using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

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
            var colours = SimuLeanPacks.Optional.Append(SimuLeanPacks.Education).Append(SimuLeanPacks.Core).Select(SimuLeanPacks.ColorOf).ToList();
            CollectionAssert.AllItemsAreUnique(colours);
            Assert.AreEqual(SimuLeanPacks.Core, SimuLeanModels.FieldOf(SimuLeanModels.ExamplesFolder + "/Line.unity"));
        }

        [TestCase(28800, 1, "28800 s (8 h)")]
        [TestCase(90, 1, "90 s")]
        [TestCase(480, 60, "480 min (8 h)")]
        [TestCase(5, 3600, "5 h")]
        [TestCase(72, 3600, "72 h (3 days)")]
        [TestCase(10000, 1, "10000 s (≈ 2.8 h)")]
        public void ALongTimeIsAlsoSaidInHoursOrDays(double time, double unit, string said) => Assert.AreEqual(said, SimuLeanGUI.Duration(time, unit));

        private static SimuLeanModels.Model Model(string name, string tutorial = "")
        {
            var card = ScriptableObject.CreateInstance<SimuLeanModelCard>();
            card.displayName = name;
            card.tutorial = tutorial;
            return new SimuLeanModels.Model { Name = name, ScenePath = "Assets/" + name + ".unity", Card = card };
        }

        [Test]
        public void TheModelsTabBeginsWithTheTutorialsUntilThereIsAModelOfOnesOwn()
        {
            Assert.AreEqual("Tutorials", SimuLeanWindow.FirstModelsPage(new SimuLeanModels.Model[0]));
            Assert.AreEqual("Tutorials", SimuLeanWindow.FirstModelsPage(new[] { Model("Lists", "Lists") }));
            Assert.AreEqual("My models", SimuLeanWindow.FirstModelsPage(new[] { Model("Lists", "Lists"), Model("Workshop") }));
        }

        [Test]
        public void ASearchCountsWhatTheOtherPagesHave()
        {
            var models = new[] { Model("Warehouse"), Model("Vehicles_and_Network", "Vehicles and Network"), Model("Clinic") };
            var examples = new[] { new SimuLeanModels.Example { Name = "AMR_Warehouse", Category = "Showcases" }, new SimuLeanModels.Example { Name = "Road_Map", Category = "Packs" } };
            List<(string, int)> Elsewhere(string page, string text) => SimuLeanWindow.FoundElsewhere(page, text, models, examples);
            // the tutorial Vehicles and Network says "a small warehouse" in what is learnt
            CollectionAssert.AreEqual(new[] { ("My models", 1), ("Examples", 1) }, Elsewhere("Tutorials", "warehouse"));
            CollectionAssert.AreEqual(new[] { ("My models", 1), ("Tutorials", 1) }, Elsewhere("Examples", "WAREHOUSE"));
            Assert.IsEmpty(Elsewhere("Examples", ""));
            Assert.IsEmpty(Elsewhere("My models", "nothing has this"));
        }

        /// <summary>What is published has no scene of tests: its group is not there, and none is offered to install.</summary>
        [Test]
        public void TheExamplesOfThePacksComeFirstAndTheScenesOfTestsLast()
        {
            string[] order = { "Basics", "Packs", "Showcases", "Tests" };
            var all = SimuLeanModels.ExamplesWithNotInstalled();
            var groups = all.Select(e => e.Category).Distinct().ToList();
            CollectionAssert.AreEqual(order.Where(groups.Contains), groups);
            Assert.IsEmpty(all.Where(e => e.Category == "Tests" && !e.InProject).Select(e => e.ScenePath));
        }

        [Test]
        public void AnOpenedExampleKeepsThePageAndSaysWhereTheCopyIs()
        {
            string last = SimuLeanWindow.LastTab, page = SessionState.GetString("SimuLean.Page.0", "");
            var window = ScriptableObject.CreateInstance<SimuLeanWindow>();
            try
            {
                window.Take(SimuLeanWindow.TabIndex("Examples"));
                window.SayCopyOpened(Model("Clinic"));
                Assert.AreEqual("Examples", SimuLeanWindow.LastTab);
                Assert.AreEqual("Assets/Clinic.unity", window.CopyTold);
                window.ShowModel("Assets/Clinic.unity");
                Assert.AreEqual("My models", SimuLeanWindow.LastTab);
                Assert.IsNull(window.CopyTold, "it has been answered");
            }
            finally
            {
                Object.DestroyImmediate(window);
                SimuLeanWindow.LastTab = last;
                SessionState.SetString("SimuLean.Page.0", page);
            }
        }

        /// <summary>The models folder may stop being usable while the window is open; a notice that comes between the layout and the drawing is written by Unity on the console, not as an error.</summary>
        [Test]
        public void AModelsFolderThatIsNoLongerUsableIsToldWithoutAnErrorOfDrawing()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("nothing is drawn without graphics");
            string last = SimuLeanWindow.LastTab, page = SessionState.GetString("SimuLean.Page.0", ""), folder = SimuLeanModels.ModelsFolderOverride;
            var window = ScriptableObject.CreateInstance<SimuLeanWindow>();
            var console = System.Console.Out;
            var written = new System.IO.StringWriter();
            System.Console.SetOut(written);
            try
            {
                window.Take(SimuLeanWindow.TabIndex("My models"));
                window.ShowPopup();
                InspectorCapture.Redraw(window);
                Assert.IsNull(window.ModelsError);
                SimuLeanModels.ModelsFolderOverride = "Elsewhere/Models";
                InspectorCapture.Redraw(window);
                StringAssert.Contains("Elsewhere/Models", window.ModelsError);
                SimuLeanModels.ModelsFolderOverride = folder;
                InspectorCapture.Redraw(window);
                Assert.IsNull(window.ModelsError, "it has been put right");
                StringAssert.DoesNotContain("LayoutGroup", written.ToString());
            }
            finally
            {
                System.Console.SetOut(console);
                SimuLeanModels.ModelsFolderOverride = folder;
                window.Close();
                SimuLeanWindow.LastTab = last;
                SessionState.SetString("SimuLean.Page.0", page);
            }
        }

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
