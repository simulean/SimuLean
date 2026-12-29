using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Experimentation.Editor;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Experimenter's design as a table: the run total, which values differ from the base scenario, the
    /// tab-separated text exchanged with Excel (round trip, quoting, validation, merge with the current scenarios) and the
    /// scenario × metric summary of the results.
    /// </summary>
    public class ExperimentTableTests
    {
        private static readonly string[] Names = { "servers", "speed", "rule" };

        private static List<ScenarioRow> Design() => new List<ScenarioRow>
        {
            new ScenarioRow("Base", 5, new[] { "2", "1.5", "FIFO" }),
            new ScenarioRow("More servers", 5, new[] { "3", "1.5", "FIFO" }),
            new ScenarioRow("Fast", 3, new[] { "2", "2", "SPT" }),
        };

        [Test]
        public void AFileInUtf16IsReadAsSuch()
            => Assert.AreEqual("Café\t1", ExperimentTable.TextOf(System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("Café\t1")).ToArray()));

        [Test]
        public void ANumberWithADecimalCommaIsReadWhereOneNumberGoes()
        {
            var one = new ParameterInfo { Kind = VariableKind.Real };
            Assert.AreEqual("1.5", ExperimentTable.DecimalPoint(one, "1,5"));
            Assert.AreEqual("-0.25", ExperimentTable.DecimalPoint(one, " -0,25 "));
            Assert.AreEqual("1,500", ExperimentTable.DecimalPoint(one, "1,500"), "it may be a thousand and a half");
            Assert.AreEqual("1,5", ExperimentTable.DecimalPoint(new ParameterInfo { Kind = VariableKind.Real, Length = 2 }, "1,5"), "two numbers");
            Assert.AreEqual("1,5", ExperimentTable.DecimalPoint(new ParameterInfo { Encoding = ValueEncoding.Text }, "1,5"), "a text");
        }

        [Test]
        public void ANewParameterDoesNotTakeTheValuesOfTheOneBefore()
        {
            var go = new UnityEngine.GameObject("Experimenter");
            try
            {
                var so = new UnityEditor.SerializedObject(go.AddComponent<SimuLean.Experimentation.Controller.Experimenter>());
                so.FindProperty("scenarios").arraySize = 1;
                var values = so.FindProperty("scenarios").GetArrayElementAtIndex(0).FindPropertyRelative("parameterValues");
                values.arraySize = 1;
                values.GetArrayElementAtIndex(0).stringValue = "2";
                ExperimenterEditor.OneValueEach(values, 2);
                Assert.AreEqual("2", values.GetArrayElementAtIndex(0).stringValue);
                Assert.AreEqual("", values.GetArrayElementAtIndex(1).stringValue);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void RunTotalIsEveryScenariosReplicationsAndOneBaselineWithoutScenarios()
        {
            Assert.AreEqual(13, ExperimentTable.RunTotal(Design().Select(r => r.Replications)));
            Assert.AreEqual(3, ExperimentTable.RunTotal(new[] { 0, 1, -4 }), "at least one run per scenario");
            Assert.AreEqual(1, ExperimentTable.RunTotal(new int[0]), "no scenario: the one baseline run");
        }

        [Test]
        public void ACsvFileIsReadAsWhatIsPasted()
        {
            var paste = ExperimentTable.ParsePaste(ExperimentTable.FromCsv("Scenario;Replications;speed;rule\r\nBase;5;1.5;\"FIFO; then\"\r\nFast;3;2;SPT\r\n"), Names);
            Assert.IsTrue(paste.Ok, string.Join("; ", paste.Errors));
            CollectionAssert.AreEqual(new[] { "Base", "Fast" }, paste.Scenarios.Select(s => s.Name));
            Assert.AreEqual(3, paste.Scenarios[1].Replications);
            CollectionAssert.AreEqual(new[] { 1, 2 }, paste.PastedParameters);
            Assert.IsTrue(ExperimentTable.ParsePaste(ExperimentTable.FromCsv("Scenario,Replications,servers\nBase,5,2\n"), Names).Ok, "commas too");
        }

        [Test]
        public void AccentsAreReadFromAFileInUtf8AndFromExcelsPlainCsv()
        {
            const string text = "Scenario;Café";
            Assert.AreEqual(text, ExperimentTable.TextOf(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.AreEqual(text, ExperimentTable.TextOf(System.Text.Encoding.GetEncoding("iso-8859-1").GetBytes(text)));
        }

        [Test]
        public void ValuesDifferFromTheBaseByMeaningNotByText()
        {
            var rows = Design();
            Assert.IsTrue(ExperimentTable.DiffersFromBase(rows[0].Values, rows[1].Values, 0));
            Assert.IsFalse(ExperimentTable.DiffersFromBase(rows[0].Values, rows[1].Values, 1));
            Assert.IsTrue(ExperimentTable.SameValue("2", "2.0"));
            Assert.IsTrue(ExperimentTable.SameValue("1, 2,3", "1,2,3"));
            Assert.IsTrue(ExperimentTable.SameValue("True", "true"));
            Assert.IsTrue(ExperimentTable.SameValue("1", "true"), "yes / no: 1 is true");
            Assert.IsTrue(ExperimentTable.SameValue("false", "0"), "yes / no: 0 is false");
            Assert.IsFalse(ExperimentTable.SameValue("1", "false"));
            Assert.IsTrue(ExperimentTable.SameValue(" FIFO ", "FIFO"));
            Assert.IsFalse(ExperimentTable.SameValue("FIFO", "fifo"), "an option is matched exactly");
            Assert.IsFalse(ExperimentTable.SameValue("1,2", "1,2,3"));
            Assert.IsTrue(ExperimentTable.DiffersFromBase(new[] { "1" }, new string[0], 0), "a missing value is empty");
        }

        [Test]
        public void TsvRoundTripKeepsNamesReplicationsAndValues()
        {
            string tsv = ExperimentTable.ToTsv(Names, Design());
            StringAssert.StartsWith("Scenario\tReplications\tservers\tspeed\trule\r\n", tsv);
            var paste = ExperimentTable.ParsePaste(tsv, Names);
            Assert.IsTrue(paste.Ok, string.Join("; ", paste.Errors));
            Assert.AreEqual(new[] { "Base", "More servers", "Fast" }, paste.Scenarios.Select(s => s.Name).ToArray());
            Assert.AreEqual(3, paste.Scenarios[2].Replications);
            CollectionAssert.AreEqual(new[] { "2", "2", "SPT" }, paste.Scenarios[2].Values);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, paste.PastedParameters);
        }

        [Test]
        public void CellsWithTabsLineBreaksOrQuotesAreQuotedAsExcelDoes()
        {
            var rows = new[] { new ScenarioRow("Tricky", 1, new[] { "a\tb", "say \"hi\"", "line1\nline2" }) };
            string tsv = ExperimentTable.ToTsv(Names, rows);
            var cells = ExperimentTable.ParseCells(tsv);
            Assert.AreEqual(2, cells.Count);
            CollectionAssert.AreEqual(new[] { "Tricky", "1", "a\tb", "say \"hi\"", "line1\nline2" }, cells[1]);
            Assert.AreEqual(2, ExperimentTable.ParseCells("a\tb\n\n\t\nc\td\n").Count, "empty lines and lines of empty cells are no rows");
        }

        [Test]
        public void PasteMatchesColumnsByNameInAnyOrderAndReportsUnknownOnes()
        {
            string text = "rule\tSCENARIO\tnotes\tservers\nSPT\tA\twhatever\t4\n";
            var paste = ExperimentTable.ParsePaste(text, Names);
            Assert.IsTrue(paste.Ok, string.Join("; ", paste.Errors));
            Assert.AreEqual("A", paste.Scenarios[0].Name);
            Assert.IsNull(paste.Scenarios[0].Replications, "no Replications column: not pasted");
            CollectionAssert.AreEqual(new[] { "4", null, "SPT" }, paste.Scenarios[0].Values, "speed has no column");
            CollectionAssert.AreEqual(new[] { "notes" }, paste.IgnoredColumns);
        }

        [Test]
        public void PasteIsRefusedWithEveryProblemAndNothingApplied()
        {
            var infos = new[]
            {
                new ParameterInfo { Key = "servers", Kind = VariableKind.Integer },
                new ParameterInfo { Key = "speed", Kind = VariableKind.Real },
                new ParameterInfo { Key = "rule", Kind = VariableKind.Choice, Options = new[] { "FIFO", "SPT" } },
            };
            string text = "Scenario\tReplications\tservers\tspeed\trule\n" +
                          "A\t2\t2.5\t1,5\tLIFO\n" +
                          "A\t0\t2\t1.5\tFIFO\n" +
                          "\t1\t2\t1.5\tFIFO\n";
            var paste = ExperimentTable.ParsePaste(text, Names, (p, v) => ExperimentTable.CheckValue(infos[p], v));
            Assert.IsFalse(paste.Ok);
            string all = string.Join("\n", paste.Errors);
            StringAssert.Contains("'2.5' is not an integer", all);
            StringAssert.Contains("'LIFO' is not an option", all);
            StringAssert.Contains("appears twice", all);
            StringAssert.Contains("replications '0'", all);
            StringAssert.Contains("no scenario name", all);
            StringAssert.Contains("use a decimal point '.'", all, "a comma-decimal number pasted into a single number");

            var noHeader = ExperimentTable.ParsePaste("A\t1\t2\n", Names);
            Assert.IsFalse(noHeader.Ok);
            StringAssert.Contains("header", noHeader.Errors[0]);
        }

        [Test]
        public void CheckValueAcceptsWhatTheKindAcceptsAndEmptyAndTexts()
        {
            var binary = new ParameterInfo { Kind = VariableKind.Binary };
            Assert.IsNull(ExperimentTable.CheckValue(binary, "TRUE"));
            Assert.IsNull(ExperimentTable.CheckValue(binary, "1"));
            Assert.IsNotNull(ExperimentTable.CheckValue(binary, "yes"));
            Assert.IsNotNull(ExperimentTable.CheckValue(binary, "0,1"), "one yes / no takes one value");
            Assert.IsNull(ExperimentTable.CheckValue(new ParameterInfo { Kind = VariableKind.Binary, Length = 3 }, "0,1,true"));
            Assert.IsNull(ExperimentTable.CheckValue(new ParameterInfo { Kind = VariableKind.Integer }, ""), "empty: the current setting");
            Assert.IsNull(ExperimentTable.CheckValue(new ParameterInfo { Kind = VariableKind.Integer, Encoding = ValueEncoding.Text }, "prio desc"));
            Assert.IsNull(ExperimentTable.CheckValue(null, "anything"));
        }

        [Test]
        public void CheckValueWantsTheParametersCountOfNumbers()
        {
            var real = new ParameterInfo { Kind = VariableKind.Real };
            Assert.IsNull(ExperimentTable.CheckValue(real, "1.5"));
            StringAssert.Contains("use a decimal point '.'", ExperimentTable.CheckValue(real, "1,5"), "a comma-decimal paste");
            StringAssert.Contains("takes one", ExperimentTable.CheckValue(real, "1;2;3"));
            var vector = new ParameterInfo { Kind = VariableKind.Real, Length = 3 };
            Assert.IsNull(ExperimentTable.CheckValue(vector, "1, 2.5, 3"));
            Assert.IsNull(ExperimentTable.CheckValue(vector, "1|2|3"));
            StringAssert.Contains("takes 3", ExperimentTable.CheckValue(vector, "1,2"));
            StringAssert.Contains("takes 3", ExperimentTable.CheckValue(new ParameterInfo { Kind = VariableKind.Integer, Length = 3 }, "1,2,3,4"));
            StringAssert.Contains("not a number", ExperimentTable.CheckValue(vector, "1,x,3"), "a bad part is named before the count");
        }

        [Test]
        public void MergeKeepsWhatThePasteDoesNotGiveAndCountsTheChanges()
        {
            string text = "Scenario\tspeed\nFast\t9\nNew one\t4\n";
            var paste = ExperimentTable.ParsePaste(text, Names);
            Assert.IsTrue(paste.Ok, string.Join("; ", paste.Errors));
            var merge = ExperimentTable.Merge(paste, Design(), Names.Length);
            Assert.AreEqual(new[] { "Fast", "New one" }, merge.Rows.Select(r => r.Name).ToArray(), "the paste's order");
            Assert.AreEqual(3, merge.Rows[0].Replications, "an existing scenario keeps its replications");
            CollectionAssert.AreEqual(new[] { "2", "9", "SPT" }, merge.Rows[0].Values);
            Assert.AreEqual(1, merge.Rows[1].Replications);
            CollectionAssert.AreEqual(new[] { "2", "4", "FIFO" }, merge.Rows[1].Values, "a new one takes the rest from the base scenario");
            Assert.AreEqual((1, 1, 2), (merge.Updated, merge.Added, merge.Removed));
            StringAssert.Contains("1 updated, 1 added, 2 removed", ExperimentTable.Describe(paste, merge));
        }

        [Test]
        public void DuplicateNamesAndSearchMatchEveryWord()
        {
            Assert.AreEqual("Base copy", ExperimentTable.UniqueName("Base", new[] { "Base" }));
            Assert.AreEqual("Base copy 3", ExperimentTable.UniqueName("Base", new[] { "Base", "Base copy", "Base copy 2" }));
            Assert.IsTrue(ExperimentTable.Matches("", "x"));
            Assert.IsTrue(ExperimentTable.Matches("drill cap", "Drill.capacity", "capacity"));
            Assert.IsFalse(ExperimentTable.Matches("drill speed", "Drill.capacity", null));
        }

        [Test]
        public void ResultsAreSummarisedPerScenarioAndMetricOverItsReplications()
        {
            ResultRun Run(string s, int rep, double tp, string error = null)
            {
                var r = new ResultRun { Scenario = s, Replication = rep, Error = error };
                if (error == null) r.Metrics["throughput"] = tp;
                return r;
            }
            var runs = new[] { Run("B", 1, 10), Run("A", 1, 4), Run("A", 2, 6), Run("A", 3, 0, "failed"), Run("Old", 1, 1) };
            var table = ExperimentTable.Summarise(runs, new[] { "A", "B", "Added later" }, new[] { "throughput", "wip" });
            Assert.AreEqual(new[] { "A", "B", "Old" }, table.Select(t => t.Scenario).ToArray(),
                            "the design's order, then scenarios only the runs name; none without runs");
            Assert.AreEqual((3, 1), (table[0].Runs, table[0].Failed));
            Assert.AreEqual(2, table[0].Metrics[0].N, "a failed run measures nothing");
            Assert.AreEqual(5, table[0].Metrics[0].Mean, 1e-12);
            Assert.IsTrue(table[0].Metrics[0].HasInterval);
            Assert.IsFalse(table[1].Metrics[0].HasInterval, "one replication: no interval");
            Assert.AreEqual(0, table[0].Metrics[1].N);
            Assert.AreEqual("—", ExperimentTable.Format(table[0].Metrics[1]));
            Assert.AreEqual("10", ExperimentTable.Format(table[1].Metrics[0]));
            StringAssert.StartsWith("5 ± ", ExperimentTable.Format(table[0].Metrics[0]));

            string tsv = ExperimentTable.ResultsTsv(table, new[] { "throughput" });
            StringAssert.StartsWith("Scenario\tRuns\tFailed\tthroughput mean\tthroughput ±\r\nA\t3\t1\t5\t", tsv);
        }
    }
}
