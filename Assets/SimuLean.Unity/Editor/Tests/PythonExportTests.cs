using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Data;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What *Export for Python* writes: a model any runner reads, and a script that works as it is.</summary>
    public class PythonExportTests
    {
        private static readonly string Example = Path.Combine(ResultsOutput.ProjectRoot, "Tools", "Python", "examples", "flow_line.json");
        private string folder;

        [SetUp] public void MakeTheFolder() => Directory.CreateDirectory(folder = Path.Combine(Path.GetTempPath(), "simulean ñ " + Guid.NewGuid().ToString("N")));
        [TearDown] public void RemoveTheFolder() => Directory.Delete(folder, true);

        private static SimulationConfig Model() => ConfigJson.Deserialize(File.ReadAllText(Example));

        [Test]
        public void TheModelFileSaysWhichEngineWroteItAndIsReadAsAnyOther()
        {
            var model = Model();
            string text = PythonExport.ModelText(model, "abc");
            Assert.AreEqual("abc", ((Dictionary<string, object>)MiniJson.Parse(text))["engine"]);
            Assert.AreEqual(ConfigJson.Serialize(model), ConfigJson.Serialize(ConfigJson.Deserialize(text)));
        }

        [Test]
        public void ExportingAgainKeepsTheScriptOfTheUser()
        {
            string file = Path.Combine(folder, "my line.json"), script = PythonExport.Write(Model(), file, ResultsOutput.ProjectRoot);
            FileAssert.Exists(Path.Combine(folder, PythonExport.Module));
            StringAssert.Contains("Cutting.capacity", File.ReadAllText(script));
            File.WriteAllText(script, "mine");
            File.Delete(file);
            PythonExport.Write(Model(), file, ResultsOutput.ProjectRoot);
            FileAssert.Exists(file);
            Assert.AreEqual("mine", File.ReadAllText(script));
        }

        [Test]
        public void TheScriptRunsAsItIsAndTheResultsTabOpensWhatItSaves()
        {
            string python = TeamPlannerSceneTests.Python();
            if (python == null) Assert.Ignore("no Python 3 on this computer");
            if (Application.isBatchMode) ExternalRunner.EnsureBuilt().Wait(TimeSpan.FromMinutes(4));
            var runner = ExternalRunner.Prepare(force: true);
            if (runner.RunnerPath == null) Assert.Inconclusive("No runner on this machine yet: " + runner.Note);
            string script = PythonExport.Write(Model(), Path.Combine(folder, "line.json"), ResultsOutput.ProjectRoot);
            var start = new System.Diagnostics.ProcessStartInfo(python, "-X utf8 -W error \"" + script + "\"")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(start))
            {
                var errors = p.StandardError.ReadToEndAsync();
                string said = p.StandardOutput.ReadToEnd();
                Assert.IsTrue(p.WaitForExit(60000), "it ends");
                Assert.AreEqual(0, p.ExitCode, errors.Result);
                Assert.AreEqual(3, said.Split('\n').Count(l => l.Contains(" ok ")), said);
            }
            var tables = SimuLeanWindow.LoadJson(Path.Combine(folder, "line_results.json")).Tables;
            Assert.AreEqual(15, tables["runs"].Rows.Count, "three values, five replications each");
            Assert.IsTrue(tables.ContainsKey("results") && tables.ContainsKey("summary"), string.Join(", ", tables.Keys));
        }
    }
}
