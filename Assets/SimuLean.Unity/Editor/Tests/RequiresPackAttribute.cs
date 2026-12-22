using System;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Marks a test (or every test of a fixture) that needs the content of a pack: its models, prefabs or example
    /// scenes. When that pack is not in the project the test is ignored, with the pack as the reason, instead of
    /// failing — a project with only the core must run its tests clean, and the ignored ones must be exactly the marked
    /// ones. Several packs: one attribute each.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
    public sealed class RequiresPackAttribute : NUnitAttribute, IApplyToTest
    {
        public string Pack { get; }

        public RequiresPackAttribute(string pack) { Pack = pack; }

        public void ApplyToTest(Test test)
        {
            if (test.RunState == RunState.NotRunnable || LibraryModels.IsInstalled(Pack)) return;
            test.RunState = RunState.Ignored;
            test.Properties.Set(PropertyNames.SkipReason, Reason(Pack));
        }

        /// <summary>For a test whose cases name models of several packs: ignores the running case when the pack of that
        /// library model or prefab id is not in the project.</summary>
        public static void NeedPackOf(string modelOrPrefabId)
        {
            string pack = LibraryModels.PackOf(modelOrPrefabId);
            if (!LibraryModels.IsInstalled(pack)) Assert.Ignore(Reason(pack));
        }

        /// <summary>The reason an ignored test reports; the core-only run reads it to tell these from any other skip.</summary>
        public static string Reason(string pack) => "needs the " + pack + " pack, which is not in this project";
    }
}
