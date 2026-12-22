using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What <see cref="SimuLeanTestRunner"/> keeps of a run across a domain reload, and when it calls a run that
    /// crossed one gone.</summary>
    public class TestRunnerReloadTests
    {
        private static string Saved(params string[] parts)
            => System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(string.Join("\u0001", parts)));

        [Test]
        public void ARunSavedBeforeAReloadComesBackWithItsCountsAndFailures()
        {
            string saved = Saved("Conveyor", "638000000000000000", "fp-1", "4", "1", "2", "0", "A.B: expected \"x\"\nbut was y", "C.D: left 'Box'");
            var run = SimuLeanTestRunner.Collector.Restore(saved);
            Assert.IsNotNull(run);
            Assert.AreEqual("Conveyor", run.Filter);
            Assert.IsFalse(run.Full);
            Assert.AreEqual(638000000000000000L, run.StartedUtc);
            Assert.AreEqual("", run.TreeFp, "the commit gate does not count a run that crossed a reload");
            Assert.AreEqual((4, 1, 2), (run.Passed, run.Failed, run.Skipped));
            Assert.AreEqual(2, run.Failures.Count);
            Assert.IsTrue(run.Running && run.Executing && !run.Finishing, "it is still Unity's runner's to finish");
            Assert.AreEqual(Saved("Conveyor", "638000000000000000", "", "4", "1", "2", "0", "A.B: expected \"x\"\nbut was y", "C.D: left 'Box'"), run.Save(),
                            "saved again it is the same run");

            var full = SimuLeanTestRunner.Collector.Restore(Saved("", "1", "fp", "0", "0", "0", "1"));
            Assert.IsTrue(full.Full && full.Finishing && full.Failures.Count == 0, "a full run that had ended, without failures");
        }

        [Test]
        public void ATextThatIsNotASavedRunRestoresNothing()
        {
            Assert.IsNull(SimuLeanTestRunner.Collector.Restore(""));
            Assert.IsNull(SimuLeanTestRunner.Collector.Restore(null));
            Assert.IsNull(SimuLeanTestRunner.Collector.Restore("running"));
            Assert.IsNull(SimuLeanTestRunner.Collector.Restore(Saved("f", "not a time", "fp", "0", "0", "0", "0")));
            Assert.IsNull(SimuLeanTestRunner.Collector.Restore(Saved("f", "1", "fp")));
        }

        [Test]
        public void ARunThatCrossedAReloadIsGoneOnlyWhenUnitysRunnerDroppedIt()
        {
            Assert.IsTrue(SimuLeanTestRunner.StillRunning(true, false, 60), "Unity's runner goes on with it after a recompile");
            Assert.IsFalse(SimuLeanTestRunner.StillRunning(false, false, 0), "Unity's runner has no run any more");
            Assert.IsFalse(SimuLeanTestRunner.StillRunning(true, true, 0), "Play mode ends an EditMode run");
            Assert.IsFalse(SimuLeanTestRunner.StillRunning(true, false, SimuLeanTestRunner.StuckSeconds + 1), "listed, but silent for too long");
            Assert.IsTrue(SimuLeanTestRunner.StillRunning(null, false, SimuLeanTestRunner.NoCallbackSeconds - 1), "it cannot be asked: a recent callback is the sign");
            Assert.IsFalse(SimuLeanTestRunner.StillRunning(null, false, SimuLeanTestRunner.NoCallbackSeconds + 1));
        }

        [Test]
        public void UnitysRunnerCanBeAskedWhetherItHasARun()
        {
            Assert.IsNotNull(SimuLeanTestRunner.RunActive(), "this version of the test framework answers (a run that crossed a reload relies on it)");
        }
    }
}
