using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The size a study may reach through the commands (<c>simulean_validate</c>, <c>simulean_run_headless</c>): a study of
    /// 32 two-level factors is refused at once with its count, a raised limit lets a larger study through; and
    /// <c>simulean_params</c> lists the structural keys apart.
    /// </summary>
    public class StudyLimitCommandsTests : SceneTestFixture
    {
        private const string Root = "LimitModel";
        protected override string RootName => Root;

        private static JObject J(object answer) => (JObject)(answer is System.Threading.Tasks.Task<object> t ? t.Result : answer);

        [Test]
        public void ValidateRefusesThirtyTwoTwoLevelFactorsAtOnceWithTheCount()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("L", Root));
            string factors = string.Join(";", Enumerable.Range(0, 32).Select(i => (i % 2 == 0 ? "LBuf" : "LSrv") + ".capacity=1|2"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var check = J(SimuLeanCommands.Validate(factors: factors, root: Root));
            Assert.Less(watch.ElapsedMilliseconds, 10000, "refused before anything is enumerated");
            Assert.IsFalse((bool)check["ok"], check.ToString());
            Assert.AreEqual(4294967296L, (long)check["scenarios"], "the count, counted");
            Assert.IsTrue(check["errors"].Any(e => ((string)e).Contains("4,294,967,296 scenarios") && ((string)e).Contains("maxScenarios")), check.ToString());
            var e2 = Assert.Throws<ArgumentException>(() => SimuLeanCommands.RunHeadless(10, 1, 1, factors, "", Root));
            StringAssert.Contains("too large", e2.Message);
        }

        [Test]
        public void ARaisedLimitLetsALargerStudyThrough()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("R", Root));
            var refused = J(SimuLeanCommands.Validate(factors: "RBuf.capacity=1|2|3;RSrv.capacity=1|2", root: Root, maxScenarios: 4));
            Assert.IsFalse((bool)refused["ok"], refused.ToString());
            var raised = J(SimuLeanCommands.Validate(factors: "RBuf.capacity=1|2|3;RSrv.capacity=1|2", root: Root, maxScenarios: 6));
            Assert.IsTrue((bool)raised["ok"], raised.ToString());
            Assert.AreEqual(6, (long)raised["scenarios"]);
        }
    }
}
