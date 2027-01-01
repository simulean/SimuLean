using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using SimuLean.Serialization;
using SimuLean.Testing;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// EditMode layer of the regression net: what needs Unity:
    /// the reference models, built by the Unity-compiled engine, match the same baselines as the
    /// dotnet runner (StandaloneTests/referencemodels/baselines). The scenes
    /// of the tutorials are extracted and run in <see cref="GuidedTourTests"/>. Batch mode:
    /// <c>Unity.exe -batchmode -runTests -projectPath . -testPlatform EditMode -testResults results.xml</c>
    /// </summary>
    [Timeout(600000)]   // ms: the largest models take a minute, more on a slow or busy computer (Unity's own limit is 180 s)
    public class ReferenceModelEditModeTests
    {
        static string BaselineDir =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StandaloneTests", "referencemodels", "baselines"));

        static IEnumerable<string> ModelNames() => ReferenceModels.All().Select(m => m.Key);

        [TestCaseSource(nameof(ModelNames))]
        public void ReferenceModelMatchesBaseline(string model)
        {
            string file = Path.Combine(BaselineDir, model + ".json");
            Assert.That(File.Exists(file), $"no baseline {file} (run the dotnet runner with --update and commit it)");
            SimulationConfig cfg = ReferenceModels.All().First(m => m.Key == model).Value;
            var diffs = ReferenceModelRunner.Compare(File.ReadAllText(file), ReferenceModelRunner.Run(model, cfg));
            Assert.IsEmpty(diffs, string.Join("\n", diffs));
        }
    }
}
