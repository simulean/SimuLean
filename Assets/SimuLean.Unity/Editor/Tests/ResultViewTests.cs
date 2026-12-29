using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Data;
using SimuLean.Optimization;
using SimuLean.Results;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The views of the Results tab: what each kind of model opens with, and that no view hides a measure for good.</summary>
    public class ResultViewTests
    {
        private static SimuLeanWindow.ScenarioFigures Figures(params (string scope, string name, string type, string metric, double mean)[] rows)
        {
            var t = new ResultTable("summary", "scenario", "scope", "name", "type", "metric", "n", "mean", "ci_high");
            foreach (var r in rows) t.Add("Base", r.scope, r.name, r.type, r.metric, 1, r.mean, null);
            return SimuLeanWindow.ScenarioFigures.Of(t, "Base");
        }

        private static readonly (string, string, string, string, double)[] Line =
        {
            ("element", "Orders", "Source", ResultMetrics.Output, 40),
            ("element", "Buffer", "Queue", ResultMetrics.ContentAvg, 2),
            ("element", "Cut", "MultiServer", ResultMetrics.Utilization, 0.5),
            ("element", "Paint", "MultiServer", ResultMetrics.Utilization, 0.9),
            ("element", "Out", "Sink", ResultMetrics.Input, 38),
            ("element", "Out", "Sink", ResultMetrics.TisAvg, 12),
        };

        [Test]
        public void AViewIsProposedFromWhatTheModelHas()
        {
            Assert.AreEqual(ResultsView.Manufacturing, SimuLeanWindow.ProposeView(Figures(Line)), "stations in a flow");
            Assert.AreEqual(ResultsView.Logistics, SimuLeanWindow.ProposeView(Figures(
                ("team", "Forklifts", "TransportTeam", ResultMetrics.StatePrefix + "TRAVEL_LOADED", 0.4), ("element", "Dock", "Queue", ResultMetrics.ContentAvg, 1))), "a team that travels, few stations");
            Assert.AreEqual(ResultsView.Service, SimuLeanWindow.ProposeView(Figures(("element", "Bookings", "Agenda", ResultMetrics.Output, 10))), "an agenda");
            Assert.AreEqual(ResultsView.General, SimuLeanWindow.ProposeView(Figures()), "nothing known");
        }

        [Test]
        public void ManufacturingStartsWithTheTableAndTheTableWithTheStations()
        {
            var v = ResultsView.Make(ResultsView.Manufacturing);
            Assert.Less(v.blocks.IndexOf(ResultsView.Objects), v.blocks.IndexOf(ResultsView.States));
            string[] Rows(bool stationsFirst) => new[] { "Source", "ItemsQueue", "PriorityQueue", "MultiServer", "Sink" }.OrderBy(t => SimuLeanWindow.RowRank(t, stationsFirst)).ToArray();
            CollectionAssert.AreEqual(new[] { "MultiServer", "ItemsQueue", "PriorityQueue", "Source", "Sink" }, Rows(v.stationsFirst));
            CollectionAssert.AreEqual(new[] { "Source", "ItemsQueue", "PriorityQueue", "MultiServer", "Sink" }, Rows(ResultsView.Make(ResultsView.General).stationsFirst), "in the flow's order");
            Assert.IsTrue(v.Copy("Mine").stationsFirst);
        }

        [Test]
        public void EveryViewHasEveryBlockAndChangingACopyLeavesItAsItWas()
        {
            foreach (string name in ResultsView.BuiltIn)
                CollectionAssert.AreEquivalent(ResultsView.Blocks.Select(b => b.id), ResultsView.Make(name).blocks, name);
            var saved = ResultsView.Make(ResultsView.General);
            var mine = saved.Copy("Mine");
            mine.tables[0].columns.Clear();
            mine.blocks.Clear();
            Assert.IsNotEmpty(saved.tables[0].columns);
            Assert.IsNotEmpty(saved.blocks);
        }

        [Test]
        public void ADifferenceIsCalledBetterOrWorseOnlyWhenItIsLargerThanTheIntervals()
        {
            Assert.AreEqual(true, SimuLeanWindow.Compared(ResultMetrics.Input, (120, 5), (100, 5), 10).good, "more comes out");
            Assert.AreEqual(false, SimuLeanWindow.Compared(ResultMetrics.TisAvg, (30, 1), (20, 1), 10).good, "it takes longer");
            Assert.IsNull(SimuLeanWindow.Compared(ResultMetrics.Input, (103, 5), (100, 5), 10).good, "within the intervals");
            StringAssert.Contains("not conclusive", SimuLeanWindow.Compared(ResultMetrics.Input, (120, double.NaN), (100, double.NaN), 1).text);
            var busier = SimuLeanWindow.Compared(ResultMetrics.Utilization, (0.9, 0.01), (0.5, 0.01), 10);
            Assert.IsNull(busier.good, "busier is neither better nor worse");
            StringAssert.StartsWith("+40", busier.text);
        }

        [Test]
        public void AFigureKeptAtTheTopMayBeOfAnObjectWithABarInItsName()
        {
            Assert.AreEqual(("element", "A|B", "output"), SimuLeanWindow.PinOf("element|A|B|output"));
            Assert.AreEqual(("", "", ""), SimuLeanWindow.PinOf("odd"));
        }

        [Test]
        public void TheMeanOverTimeHoldsTheLastValueOfEachRun()
        {
            var mean = SimuLeanWindow.MeanOf(new System.Collections.Generic.List<System.Collections.Generic.List<(double, double)>>
            {
                new System.Collections.Generic.List<(double, double)> { (0, 2), (10, 4) },
                new System.Collections.Generic.List<(double, double)> { (0, 4), (5, 8) },
            });
            CollectionAssert.AreEqual(new[] { (0d, 3d), (5d, 5d), (10d, 6d) }, mean);
        }

        [Test]
        public void WhatTheTableDoesNotShowIsAmongTheOthers()
        {
            var f = Figures(Line.Append(("element", "Paint", "MultiServer", "colour_changes", 7)).Append(("planner", "Dispatch", "Planner", "plans", 3)).ToArray());
            var view = ResultsView.Make(ResultsView.General);
            var others = SimuLeanWindow.OtherFigures(f, view);
            CollectionAssert.Contains(others, ("element", "Paint", "colour_changes"), "a measure no view names");
            CollectionAssert.Contains(others, ("planner", "Dispatch", "plans"), "a kind of object no view names");
            CollectionAssert.DoesNotContain(others, ("element", "Paint", ResultMetrics.Utilization), "in the table already");
            view.tables[0].columns.Add("colour_changes");
            CollectionAssert.DoesNotContain(SimuLeanWindow.OtherFigures(f, view), ("element", "Paint", "colour_changes"));
        }

        [Test]
        public void AnIntervalIsWrittenWithTheDecimalsOfItsMean()
        {
            Assert.AreEqual("964.3 ± 66.4", SimuLeanWindow.Written(ResultMetrics.Input, (964.333, 66.391)));
            Assert.AreEqual("75.1 ± 5 %", SimuLeanWindow.Written(ResultMetrics.Utilization, (0.7512, 0.0498)));
            Assert.AreEqual("12", SimuLeanWindow.Written(ResultMetrics.Input, (12, 0)), "no zero interval");
            Assert.AreEqual("—", SimuLeanWindow.Written(ResultMetrics.Input, (double.NaN, double.NaN)));
        }

        [Test]
        public void AFigureOfTheTabIsWorkedOutOnceForItsScenario()
        {
            var f = Figures(Line);
            int times = 0;
            int Work() => ++times;
            Assert.AreEqual(1, f.Once("a", Work));
            Assert.AreEqual(1, f.Once("a", Work), "kept");
            Assert.AreEqual(2, f.Once("b", Work), "another question");
        }

        [Test]
        public void TheReportIsOnePageWithWhatTheTabShows()
        {
            string page = ReportOf(7.5, 7.5);
            StringAssert.StartsWith("<!DOCTYPE html>", page.TrimStart());
            StringAssert.Contains("Line &lt;A&gt;", page);
            StringAssert.DoesNotContain("Line <A>", page);
            StringAssert.Contains("The search", page);
            StringAssert.Contains("Every candidate gave the same fitness", page);
            StringAssert.DoesNotContain("@BODY@", page);
            StringAssert.DoesNotContain("http://", page.Replace("http://www.w3.org", ""), "it needs nothing from outside");
        }

        [Test]
        public void CandidatesThatDifferLittleAreNotAllAlike()
            => StringAssert.DoesNotContain("the same fitness", ReportOf(-1234567.1, -1234567.9));

        [Test]
        public void TheTablesForLatexAreWhole()
        {
            string tex = ReportOf(7.5, 6.25, w => w.TexTables());
            StringAssert.Contains(@"\begin{longtable}", tex);
            StringAssert.Contains(@"\end{longtable}", tex);
            StringAssert.Contains("servers", tex);
            StringAssert.Contains("7.5", tex);
            Assert.AreEqual(@"50\% $\pm$ 2 \& a\_b\textbackslash{}", SimuLeanWindow.Tex(@"50% ± 2 & a_b\"));
        }

        [Test]
        public void ExportAsksForTheFormatAndAFileOnlyOffersWhatItHas()
        {
            int data = new ToldStrip().ExportMenu(null, null).GetItemCount();
            int withTables = new ToldStrip().ExportMenu(null, m => m.AddItem(new UnityEngine.GUIContent("Tables"), false, () => { })).GetItemCount();
            Assert.AreEqual(data + 2, withTables, "a line and the entry");
            Assert.GreaterOrEqual(new ToldStrip().ExportMenu(new ResultSet { Name = "a" }, null).GetItemCount(), 4);
            Assert.Greater(new ToldStrip().ExportMenu(null, null, m => m.AddItem(new UnityEngine.GUIContent("Report"), false, () => { })).GetItemCount(), data, "the report is one more");
        }

        /// <summary>A comparison of algorithms that minimise, read back from a file: the least mean first, and how sure that order is.</summary>
        [Test]
        public void AComparisonOfAlgorithmsOpensTheReport()
        {
            string Page(double worstOfTheFirst) => ReportOf(7.5, 6.25, null, set =>
            {
                set.Metadata.Add(new KeyValuePair<string, string>(StudySpec.GoalKey, StudySpec.Minimise));
                var t = new ResultTable(AlgorithmComparison.SummaryTable, "algorithm", "searches", "mean_best", "best", "worst", "evaluations", "evaluations_to_best", "elapsed_s");
                t.Add("Tabu search", 3, 5.0, 4.0, worstOfTheFirst, 30.0, 12.0, 0.5);
                t.Add("Random search", 3, 9.0, 8.0, 10.0, 30.0, 20.0, 0.5);
                var h = new ResultTable(AlgorithmComparison.HistoryTable, "algorithm", "evaluations", "mean_best", "best", "worst");
                h.Add("Tabu search", 1, 9.0, 8.0, 10.0); h.Add("Tabu search", 30, 5.0, 4.0, worstOfTheFirst); h.Add("Random search", 1, 9.0, 8.0, 10.0); h.Add("Random search", 30, 9.0, 8.0, 10.0);
                set.Extra.Add(t); set.Extra.Add(h);
            });
            string page = Page(6);
            Assert.Less(page.IndexOf("The algorithms"), page.IndexOf("The best search"));
            StringAssert.Contains("Tabu search did better in every search", page);
            StringAssert.Contains("the best fitness of all, 4", page);
            StringAssert.Contains("How far each algorithm is", page);
            StringAssert.Contains("Tabu search did best on average, but not in every search", Page(9));
        }

        private static string ReportOf(double one, double other, System.Func<SimuLeanWindow, string> page = null, System.Action<ResultSet> more = null)
        {
            var set = new ResultSet { Name = "Line <A>", Source = "optimization", Model = "Line <A>" };
            set.Extra.Add(new ResultTable("candidates", "candidate", "iteration", "fitness", "servers", "error"));
            set.Extra[0].Add(1, 0, one, 2, null);
            set.Extra[0].Add(2, 0, other, 3, null);
            more?.Invoke(set);
            string file = System.IO.Path.GetTempFileName();
            var window = UnityEngine.ScriptableObject.CreateInstance<SimuLeanWindow>();
            try
            {
                System.IO.File.WriteAllText(file, ResultExport.ToJson(set));
                window.ShowFile(file);
                return page != null ? page(window) : window.ReportPage();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                System.IO.File.Delete(file);
            }
        }

        [Test]
        public void TheFiguresAtTheTopAreWhatCameOutHowLongItTookAndWhoWorksMost()
        {
            var figures = SimuLeanWindow.ProposedFigures(Figures(Line));
            CollectionAssert.AreEqual(new[] { ("element", "Out", ResultMetrics.Input), ("element", "Out", ResultMetrics.TisAvg), ("element", "Paint", ResultMetrics.Utilization) }, figures);
        }
    }
}
