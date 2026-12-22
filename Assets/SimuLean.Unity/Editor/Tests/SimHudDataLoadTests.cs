using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The runtime HUD's Data workspace loading a table from a file: only a table the model exposes, read, checked on a
    /// worker, used from the next reset and back to bundled; a data set marked as the table it replaces; Excel cells read
    /// in the invariant culture whatever the machine's.
    /// </summary>
    public class SimHudDataLoadTests : SceneTestFixture
    {
        private const string Root = "HudDataLoadModel";
        protected override string RootName => Root;

        private UnitySimClock clock;
        private SimHud hud;
        private GameObject hudHost;
        private string folder;

        [SetUp]
        public void SetUp()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("X", Root));
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            clock = UnityCompat.FindInScene<UnitySimClock>(scene);
            if (clock == null) clock = new GameObject("Clock").AddComponent<UnitySimClock>();
            Clear();
            hudHost = new GameObject("hud test");
            hud = hudHost.AddComponent<SimHud>();
            hud.simClock = clock;
            folder = Path.Combine(Path.GetTempPath(), "simulean_hud_load_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void TearDown()
        {
            Clear();
            if (hudHost != null) UnityEngine.Object.DestroyImmediate(hudHost);
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }

        private void Clear()
        {
            clock.Levers.Clear();
            clock.Scenarios.Clear();
            clock.ExperimentReplications = 0;
            clock.Selection = null;
        }

        // a table the model exposes (Speeds), and a data set of it a scenario picks (SpeedsFast)
        private void Tables(bool loadable = true)
        {
            var speeds = Test.Make<UnityDataTable>("Speeds");
            speeds.Rows = new Dictionary<string, List<string>> { ["station"] = new List<string> { "a" }, ["speed"] = new List<string> { "1" } };
            var fast = Test.Make<UnityDataTable>("SpeedsFast");
            fast.Rows = new Dictionary<string, List<string>> { ["station"] = new List<string> { "a" }, ["speed"] = new List<string> { "3" } };
            clock.Levers.Add(loadable ? "data:Speeds: label=Speeds load=true" : "XBuf.capacity: min=1 max=4");
            clock.Scenarios.Add(new ScenarioRecord { name = "today", title = "Today", isBase = true });
            clock.Scenarios.Add(new ScenarioRecord { name = "fast", title = "Fast", values = { "data:Speeds.from=SpeedsFast" } });
        }

        private string File(string name, string text)
        {
            string path = Path.Combine(folder, name);
            System.IO.File.WriteAllText(path, text);
            return path;
        }

        private VisualElement Build() => hud.BuildInto(new VisualElement());

        [Test]
        public void AnExposedTableIsReadCheckedAndUsedFromTheNextReset()
        {
            Tables();
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Data);
            Assert.IsTrue(root.Query<Label>().ToList().Any(l => l.text == "data set of Speeds"), "a scenario's data set is marked");

            hud.ReadTableFile("Speeds", File("mine.csv", "station,speed\na,2.5\nb,4\n"));
            Assert.IsTrue(hud.WaitTableCheck(30000), "the check ends");
            CollectionAssert.IsEmpty(hud.TableCheckProblems, string.Join("; ", hud.TableCheckProblems ?? new string[0]));
            Assert.IsNotNull(root.Q("load-use"), "a checked file can be used");
            Assert.IsNull(clock.Selection, "nothing used before Use this table");

            hud.UseCheckedTable();
            Assert.IsNotNull(clock.Selection);
            Assert.AreEqual("Loaded from mine.csv", clock.Selection.Tables["Speeds"].Origin);
            var config = clock.ExtractWithSelection();
            CollectionAssert.AreEqual(new[] { "2.5", "4" }, config.Tables.Find(t => t.Name == "Speeds").Columns["speed"], "the next run builds with the file's rows");
            Assert.IsTrue(root.Query<Label>().ToList().Any(l => l.text == "loaded"), "the table is marked loaded");
            StringAssert.Contains("1 change", hud.Experiment.Describe());

            hud.BackToBundled("Speeds");
            CollectionAssert.IsEmpty(clock.Selection.Tables, "back to the model's own rows");
            CollectionAssert.AreEqual(new[] { "1" }, clock.ExtractWithSelection().Tables.Find(t => t.Name == "Speeds").Columns["speed"]);
        }

        [Test]
        public void AFileThatCannotBeUsedSaysWhy()
        {
            Tables();
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Data);
            hud.ReadTableFile("Speeds", File("empty.csv", ""));
            hud.WaitTableCheck(30000);
            Assert.IsTrue(hud.TableCheckProblems.Any(p => p.Contains("no rows") || p.Contains("could not be read")), string.Join("; ", hud.TableCheckProblems));
            Assert.IsNull(root.Q("load-use"), "a file with a problem cannot be used");

            hud.ReadTableFile("Speeds", Path.Combine(folder, "missing.csv"));
            hud.WaitTableCheck(30000);
            StringAssert.Contains("No such file", hud.TableCheckProblems.Single());

            hud.ReadTableFile("SpeedsFast", File("other.csv", "station,speed\na,1\n"));
            hud.WaitTableCheck(30000);
            StringAssert.Contains("not a table this model lets you load", hud.TableCheckProblems.Single());
            hud.UseCheckedTable();
            Assert.IsNull(clock.Selection, "nothing used");
        }

        [Test]
        public void AModelThatExposesNoTableKeepsTheLoadBoxLocked()
        {
            Tables(loadable: false);
            var root = Build();
            hud.ShowWorkspace(HudWorkspace.Data);
            var box = root.Q("data-load");
            Assert.IsTrue(box.ClassListContains("sl-locked"));
            Assert.IsTrue(box.Query<Label>().ToList().Any(l => l.text.Contains("exposes no table")));
        }

        [Test]
        public void ExcelCellsAreReadInTheInvariantCulture()
        {
            var culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES");
                Assert.AreEqual("2.5", TableFiles.CellText(2.5), "a point, never a comma");
                Assert.AreEqual("1234.5", TableFiles.CellText(1234.5), "no thousands separator");
                Assert.AreEqual("2025-03-01", TableFiles.CellText(new DateTime(2025, 3, 1)));
                Assert.AreEqual("2025-03-01 08:30:00", TableFiles.CellText(new DateTime(2025, 3, 1, 8, 30, 0)));
                Assert.AreEqual("", TableFiles.CellText(DBNull.Value));
                Assert.AreEqual("text", TableFiles.CellText("text"));
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
        }
    }
}
