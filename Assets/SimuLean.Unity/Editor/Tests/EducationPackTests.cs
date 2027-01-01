using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The practicals of the Education pack: every one has its statement and its solution, a student does not come upon a
    /// solution by accident, and the solution models give the figures their documents print — a lecturer marks with them.
    /// </summary>
    [Timeout(600000)]
    public class EducationPackTests
    {
        private const string Pack = "Assets/SimuLean.Packs/Education/";
        private const string Line = Pack + "Solutions/Variability/Variability_Line.unity";
        private const string Buffers = Pack + "Solutions/Variability/Variability_Buffers.unity";
        private const string Hall = Pack + "Solutions/Packing_Hall/Packing_Hall.unity";

        private static string[] Folders(string of) =>
            Directory.GetDirectories(Pack + of).Select(Path.GetFileName).OrderBy(n => n, System.StringComparer.Ordinal).ToArray();

        /// <summary>The runs of the scene's own experiment, by scenario.</summary>
        private static Dictionary<string, List<ResultRun>> Experiment(string scene)
        {
            using (var iso = new IsolatedScene(scene))
            {
                var experimenter = iso.Root.scene.GetRootGameObjects()
                    .SelectMany(g => g.GetComponentsInChildren<SimuLean.Experimentation.Controller.Experimenter>(true)).Single();
                Assert.IsNull(experimenter.Validate(), "the experiment is ready to run");
                var runs = experimenter.RunHeadlessNow();
                Assert.IsEmpty(runs.Where(r => r.Error != null).Select(r => r.Error), "every run ends");
                return runs.GroupBy(r => r.Scenario).ToDictionary(g => g.Key, g => g.ToList());
            }
        }

        private static double Mean(List<ResultRun> runs, string metric) => runs.Average(r => r.Metrics[metric]);

        /// <summary>Parts an hour: the experiment counts ten hours.</summary>
        private static double PerHour(List<ResultRun> runs) => Mean(runs, "finished") / 10;

        /// <summary>The money of a shift, with the costs of the statement, for a scenario named "4 packers, 2 places".</summary>
        private static double Profit(Dictionary<string, List<ResultRun>> by, int packers, int places)
        {
            var runs = by[$"{packers} packers, {places} place{(places == 1 ? "" : "s")}"];
            return 2 * Mean(runs, "boxes") - Mean(runs, "rejected") - 110 * packers - 3 * 2 * places;
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void EveryPracticalHasItsStatementItsSolutionAndItsPlaceInTheList()
        {
            CollectionAssert.AreEqual(Folders("Practicals"), Folders("Solutions"), "a solution for each practical");
            string list = File.ReadAllText(Pack + "README.md");
            foreach (string name in Folders("Practicals"))
            {
                StringAssert.Contains($"Practicals/{name}/Statement.md", list, "the list of the pack");
                string statement = File.ReadAllText(Pack + "Practicals/" + name + "/Statement.md");
                foreach (string part in new[] { "## Objective", "## The system", "## Data", "## Settings", "## New in this practical", "## What is asked", "## What to hand in", "**Time:**", "**Tutorials to do first:**" })
                    StringAssert.Contains(part, statement, name);
                string solution = File.ReadAllText(Pack + "Solutions/" + name + "/Solution.md");
                foreach (string part in new[] { "## Expected figures", "## Typical mistakes", "## Marking guide", "## Make it yours" })
                    StringAssert.Contains(part, solution, name);
            }
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void AStudentDoesNotComeUponASolution()
        {
            foreach (string name in Folders("Practicals"))
                StringAssert.DoesNotContain("Solution", File.ReadAllText(Pack + "Practicals/" + name + "/Statement.md"), name);
            foreach (var card in AssetDatabase.FindAssets("t:SimuLeanModelCard", new[] { Pack + "Scenes" }).Select(AssetDatabase.GUIDToAssetPath))
                StringAssert.DoesNotContain("olution", File.ReadAllText(card), "the card of a start model");
            var solutions = AssetDatabase.FindAssets("t:Scene", new[] { Pack + "Solutions" }).Select(AssetDatabase.GUIDToAssetPath).ToList();
            foreach (string name in Folders("Solutions"))
                Assert.IsTrue(solutions.Any(s => s.StartsWith(Pack + "Solutions/" + name + "/", System.StringComparison.Ordinal)), "the solution model of " + name);
            Assert.IsEmpty(SimuLeanModels.Examples().Select(e => e.ScenePath).Intersect(solutions), "solutions among the examples of the Models tab");
            Assert.IsEmpty(PackContents.Read().assets.Select(a => a.path).Intersect(solutions), "solutions in the table of the packs");
        }

        /// <summary>A machine is told by its look: in every model of the pack two steps of one line never share one, except
        /// the machines that are of one kind, and no machine is missing its model.</summary>
        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void EachMachineLooksLikeWhatItIs()
        {
            GameObject ModelOf(UnityMultiServer s) => s.TryGetComponent<StationModel>(out var look) && look.Instance != null ? look.Chosen : null;
            var alike = new[] { new[] { "Till 1", "Till 2", "Till 3" }, new[] { "Classic Benches", "Gift Benches" } };
            var generic = new[] { "Polish" };       // the library's workstation
            foreach (string scene in AssetDatabase.FindAssets("t:Scene", new[] { Pack.TrimEnd('/') }).Select(AssetDatabase.GUIDToAssetPath))
                using (var iso = new IsolatedScene(scene))
                {
                    var roots = iso.Root.scene.GetRootGameObjects();
                    var stations = roots.SelectMany(g => g.GetComponentsInChildren<UnityMultiServer>(true)).ToList();
                    foreach (var s in stations.Where(s => !generic.Contains(s.name)))
                        Assert.IsTrue(ModelOf(s) != null, $"{scene}: {s.name} has no model of its own");
                    foreach (var same in stations.GroupBy(ModelOf).Where(g => g.Count() > 1))
                        Assert.IsTrue(alike.Any(a => same.All(s => a.Contains(s.name))), $"{scene}: {string.Join(", ", same.Select(s => s.name))} look the same");
                }
        }

        /// <summary>The settings table of a statement names fields as the screen does: a label in quotes in an editor's source
        /// (its unit, in parentheses, is written apart there), or the field that Unity names by itself.</summary>
        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheSettingsOfAStatementAreOnTheScreen()
        {
            string source = string.Join("\n", new[] { "Assets/SimuLean.Unity/Editor/Inspectors", "Assets/SimuLean.Experimentation/Editor", "Assets/SimuLean.Optimization/Editor" }
                .SelectMany(folder => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)).Select(File.ReadAllText));
            foreach (string name in Folders("Practicals"))
            {
                string statement = File.ReadAllText(Pack + "Practicals/" + name + "/Statement.md");
                string table = statement.Substring(statement.IndexOf("## Settings", System.StringComparison.Ordinal));
                table = table.Substring(0, table.IndexOf("\n## ", System.StringComparison.Ordinal));
                var labels = table.Split('\n').Where(l => l.StartsWith("| ")).Select(l => l.Split('|')[2])
                    .SelectMany(cell => Regex.Matches(cell, @"\*([^*]+)\*").Cast<Match>().Select(m => m.Groups[1].Value)).Distinct().ToList();
                Assert.Greater(labels.Count, 4, name);
                foreach (string label in labels)
                {
                    string bare = Regex.Replace(label, @" \(.*\)$", "");
                    string field = char.ToLowerInvariant(bare[0]) + bare.Substring(1).Replace(" ", "");
                    Assert.IsTrue(new[] { $"\"{bare}\"", $"\"{bare} (", $"\"{field}\"" }.Any(source.Contains), $"{name}: no editor shows '{label}'");
                }
            }
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheLineWithoutBuffersLosesWhatItsSolutionSays()
        {
            var by = Experiment(Line);
            void Makes(string scenario, double perHour) => Assert.AreEqual(perHour, PerHour(by[scenario]), 0.05, scenario);
            Makes("Constant", 60);
            Makes("Lognormal, CV 0.5", 43.3);
            Makes("Exponential", 34.1);
            Makes("Lognormal, CV 1.5", 31.7);
            Makes("Check: two machines, exponential", 40.2);
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void ThreePlacesAreTheFirstThatMakeFortyFiveAnHour()
        {
            var by = Experiment(Buffers);
            Assert.AreEqual(44.4, PerHour(by["2 places"]), 0.05);
            Assert.AreEqual(46.6, PerHour(by["3 places"]), 0.05);
            Assert.AreEqual(56.0, PerHour(by["20 places"]), 0.05);
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheStartOfThePackingHallFillsBoxes()
        {
            using (var iso = new IsolatedScene(Pack + "Scenes/Packing_Hall_Start.unity"))
            {
                var run = SceneStudy.Of(iso.Root).WithReplications(1).Metric("boxes", "Packed.input").Metric("jars", "Jars.output")
                                    .Metric("lost", "Rejected.input").Run().Runs.Single();
                Assert.IsNull(run.Error);
                Assert.Greater(run.Metrics["boxes"], 1100, "about 1150 boxes a shift");
                Assert.LessOrEqual(10 * run.Metrics["boxes"] + run.Metrics["lost"], run.Metrics["jars"], "ten jars a box");
            }
        }

        [RequiresPack(SimuLeanPacks.Education)]
        [Test]
        public void TheBestChoiceOfThePackingHallIsTheOneItsSolutionGives()
        {
            var by = Experiment(Hall);
            Assert.AreEqual(15, by.Count, "three teams by five sizes of buffer");
            var choices = (from packers in new[] { 3, 4, 5 } from places in new[] { 1, 2, 4, 6, 8 } select (packers, places)).ToList();
            Assert.AreEqual((4, 4), choices.OrderByDescending(c => Profit(by, c.packers, c.places)).First());
            Assert.AreEqual(1829.9, Profit(by, 4, 4), 0.5, "profit of a shift");
            Assert.AreEqual(1804.0, Profit(by, 4, 2), 0.5);
            Assert.AreEqual(1721, Profit(by, 5, 4), 1, "a fifth packer costs more than the jars it saves");
            Assert.Less(Profit(by, 3, 8), 0, "three packers cannot keep up");
        }
    }
}
