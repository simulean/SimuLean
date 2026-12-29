using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using SimuLean.Data;
using SimuLean.Results;
using SimuLean.Results.Charts;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Results tab as a page to send, print or keep: the view shown — its blocks, their order and columns, the scenario and the one it is
    /// compared with — in one <c>.html</c> file that needs nothing else. The charts are drawings in the page, the tables are sorted by their
    /// headings, and it prints on white paper as it is seen.
    /// </summary>
    public partial class SimuLeanWindow
    {
        private const int ReportRows = 25, ReportOthers = 2000, ReportSegments = 4000;

        private void SaveReport()
        {
            if (SaveAs("report", "html", ReportPage) is string path) EditorUtility.OpenWithDefaultApp(path);
        }

        private void SaveTex() => SaveAs("tables", "tex", TexTables);

        // asks where, writes it and says so; null: not written
        private string SaveAs(string what, string extension, Func<string> text)
        {
            string folder = ResultsOutput.Folder(ResultsOutput.ProjectRoot);
            Directory.CreateDirectory(folder);
            string path = EditorUtility.SaveFilePanel("Save the " + what, folder, ResultExport.FileName(resultsDoc.Title) + "." + extension, extension);
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                File.WriteAllText(path, text(), new UTF8Encoding(false));
                told.Say("Saved: " + Path.GetFileName(path), MessageType.Info, path);
                return path;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { told.Say($"Could not save the {what}: " + e.Message, MessageType.Error); return null; }
        }

        /// <summary>The tables of the tab — the metrics by scenario, the objects of the view, the best candidates — to paste in a LaTeX document.</summary>
        internal string TexTables()
        {
            TakeView();
            resScenarios = resultsDoc.Scenarios;
            string unit = resultsDoc.TimeUnit;
            var tex = new StringBuilder("% " + resultsDoc.Title.Replace('\n', ' ') + "\n% \\usepackage{booktabs,longtable}\n");
            var t = resultsDoc.Table("metric_summary");
            if (resultsDoc.Metrics.Length > 0)
            {
                var by = MetricFigures(t);
                TexTable(tex, $"Metrics by scenario: mean ± {resultsDoc.Confidence * 100:0.#} % confidence interval", new[] { "Scenario" }.Concat(resultsDoc.Metrics).ToList(),
                    Distinct(t, "scenario").Select(s => new[] { s }.Concat(resultsDoc.Metrics.Select(m => by.TryGetValue((s, m), out var v) ? Written(m, v) : "")).ToArray()).ToList());
            }
            if (resScenarios.Length > 0)
                foreach (var kind in view.tables)
                {
                    var (columns, list, _) = TableOf(kind, objectFilter);
                    if (list.Count == 0 || columns.Count == 0) continue;
                    TexTable(tex, $"{Head(kind.scope)}s" + (resScenarios.Length > 1 ? ", scenario " + Scenario : ""),
                        new[] { "Name" }.Concat(columns.Select(c => Head(c) + (Times.Contains(c) && unit != null ? $" ({unit})" : ""))).ToList(),
                        list.Select(o => new[] { o.name }.Concat(columns.Select(c => kind.scope == "element" && ElementBlank(o.type, c) || !Shown.Values.TryGetValue((kind.scope, o.name, c), out var v)
                            ? "" : (Written(c, v.mean) + " " + Interval(c, v)).Trim())).ToArray()).ToList());
                }
            if (SeveralAlgorithms)
            {
                var (names, algorithms) = AlgorithmRows();
                TexTable(tex, "The algorithms: " + resultsDoc.About("compared"), names.Select(n => n.name).ToList(), algorithms);
            }
            var (heads, rows) = Candidates();
            if (rows.Count > 0) TexTable(tex, rows.Count > ReportRows ? $"The best {ReportRows} of {rows.Count} candidates" : "The candidates, best first", heads, rows.Take(ReportRows).ToList());
            return tex.ToString();
        }

        private static void TexTable(StringBuilder tex, string caption, List<string> heads, List<string[]> rows)
        {
            // a column of figures is set to the right
            bool Figures(int c) => c > 0 && rows.All(r => c >= r.Length || string.IsNullOrEmpty(r[c]) || char.IsDigit(r[c].TrimStart('-', '−', '+', '±', ' ').FirstOrDefault()));
            tex.Append("\n\\begin{longtable}{").Append(string.Concat(Enumerable.Range(0, heads.Count).Select(c => Figures(c) ? "r" : "l"))).Append("}\n\\caption{").Append(Tex(caption)).Append("}\\\\\n\\toprule\n")
               .Append(string.Join(" & ", heads.Select(Tex))).Append(" \\\\\n\\midrule\n\\endhead\n\\bottomrule\n\\endfoot\n");
            foreach (var row in rows) tex.Append(string.Join(" & ", row.Select(Tex))).Append(" \\\\\n");
            tex.Append("\\end{longtable}\n");
        }

        /// <summary>A text as LaTeX writes it.</summary>
        internal static string Tex(string text)
        {
            var s = new StringBuilder();
            foreach (char c in text ?? "")
                switch (c)
                {
                    case '\\': s.Append("\\textbackslash{}"); break;
                    case '~': s.Append("\\textasciitilde{}"); break;
                    case '^': s.Append("\\textasciicircum{}"); break;
                    case '&': case '%': case '$': case '#': case '_': case '{': case '}': s.Append('\\').Append(c); break;
                    case '<': s.Append("$<$"); break;
                    case '>': s.Append("$>$"); break;
                    case '±': s.Append("$\\pm$"); break;
                    case '×': s.Append("$\\times$"); break;
                    case '−': s.Append("$-$"); break;
                    case '·': s.Append("$\\cdot$"); break;
                    case '→': s.Append("$\\to$"); break;
                    case '\n': case '\r': s.Append(' '); break;
                    default: s.Append(c); break;
                }
            return s.ToString();
        }

        private static string H(string text) => WebUtility.HtmlEncode(text ?? "");

        /// <summary>What the tab shows, as a page.</summary>
        internal string ReportPage()
        {
            TakeView();
            resScenarios = resultsDoc.Scenarios;
            if (!resScenarios.Contains(resCompare) || resCompare == Scenario) resCompare = "";
            double conf = resultsDoc.Confidence;
            string unit = resultsDoc.TimeUnit;
            var page = new StringBuilder();
            page.Append("<header><p class='brand'>SimuLean</p><h1>").Append(H(resultsDoc.Title)).Append("</h1><p>").Append(H(Headline())).Append("</p>");
            if (resultsDoc.Layouts.Count > 0) page.Append("<p>").Append(H("Layouts: " + string.Join(", ", resultsDoc.Layouts.Select(l => l.name)))).Append("</p>");
            if (resScenarios.Length > 0)
            {
                if (resScenarios.Length > 1) page.Append("<p class='shown'>").Append(H("Scenario: " + Scenario + (resCompare.Length > 0 ? " · compared with " + resCompare : ""))).Append("</p>");
                page.Append("<p>").Append(H(RunLine())).Append("</p>");
            }
            page.Append("</header>\n");
            if (view.blocks.Contains(ResultsView.Search)) ReportAlgorithms(page);
            foreach (string block in view.blocks) ReportBlock(page, block, conf, unit);
            ReportAbout(page);
            return ReportTemplate.Replace("@ROWS@", ReportRows.ToString(CultureInfo.InvariantCulture)).Replace("@TITLE@", H(resultsDoc.Title)).Replace("@BODY@", page.ToString());
        }

        private void ReportAlgorithms(StringBuilder page)
        {
            if (!SeveralAlgorithms) return;
            var (heads, rows) = AlgorithmRows();
            Section(page, "The algorithms", resultsDoc.About("compared"));
            ReportChart(page, AlgorithmsChart());
            ReportTable(page, heads, rows.Select(r => r.Select(x => (x, H(x))).ToArray()).ToList(), 1);
            page.Append("<p class='note'>").Append(H(AlgorithmsTold())).Append("</p></section>\n");
        }

        private void ReportBlock(StringBuilder page, string block, double conf, string unit)
        {
            var f = Shown;
            switch (block)
            {
                case ResultsView.Figures:
                    var figures = FigureKeys();
                    if (figures.Count == 0) return;
                    page.Append("<section class='cards'>");
                    foreach (var k in figures)
                    {
                        var (note, good) = Verdict(k.scope, k.name, k.metric);
                        page.Append("<div><span>").Append(H($"{k.name} · {InWords(k.metric)}")).Append("</span><b>").Append(H(Written(k.metric, f.Values[k]) + (Times.Contains(k.metric) && unit != null ? " " + unit : ""))).Append("</b>");
                        if (note.Length > 0) page.Append("<i").Append(good == null ? "" : good.Value ? " class='good'" : " class='bad'").Append('>').Append(H(note)).Append("</i>");
                        page.Append("</div>");
                    }
                    page.Append("</section>\n");
                    return;
                case ResultsView.Metrics:
                    if (resultsDoc.Metrics.Length == 0) return;
                    Section(page, "Metrics by scenario", $"mean ± {conf * 100:0.#} % confidence interval");
                    ReportMetrics(page);
                    foreach (string m in resultsDoc.Metrics) ReportChart(page, ChartBuilder.Build(MetricQuery(m, conf), resultsDoc.Tables));
                    break;
                case ResultsView.Search:
                    var (columns, rows) = Candidates();
                    if (rows.Count == 0) return;
                    Section(page, SeveralAlgorithms ? "The best search" : "The search", rows.Count == 1 ? "1 candidate" : rows.Count + " candidates");
                    if (SearchTold() is string told) page.Append("<p class='note'>").Append(H(told)).Append("</p>");
                    if (resultsDoc.Table("history")?.RowCount > 1) ReportChart(page, SearchChart());
                    ReportTable(page, columns.Select(c => (c, c)).ToList(), rows.Select(r => r.Select(x => (x, H(x))).ToArray()).ToList(), 0);
                    break;
                case ResultsView.Objects:
                    if (f.Objects.Count == 0) return;
                    Section(page, "By element", resCompare.Length > 0 ? $"mean ± interval, and the difference from {resCompare}" : f.Runs > 1 ? "mean ± interval" : null);
                    foreach (var t in view.tables) ReportObjects(page, t, unit);
                    break;
                case ResultsView.Statistic:
                    var kinds = StatisticKinds(f);
                    if (kinds.Length == 0) return;
                    string kind = kinds.Contains(statScope) ? statScope : kinds[0];
                    var stats = StatisticsOf(f, kind, statName);
                    Section(page, "Statistics by object", null);
                    ReportChart(page, ChartBuilder.Build(StatisticQuery(kind, stats.Contains(statName) ? statName : stats[0], conf, out string left), resultsDoc.Tables), left);
                    break;
                case ResultsView.States:
                    if (StateKinds(f).Length == 0) return;
                    Section(page, "Time per state", null);
                    string scope = StateKinds(f)[Mathf.Clamp(resStateScope, 0, StateKinds(f).Length - 1)];
                    ReportChart(page, ChartBuilder.Build(StatesQuery(scope, out string rest), resultsDoc.Tables), rest);
                    break;
                case ResultsView.Series:
                    ReportSeries(page, unit);
                    return;
                case ResultsView.Timeline:
                    // the picture that is on the tab, or that it would open with
                    if (!(resultsDoc.Table("timeline")?.RowCount > 0)) return;
                    var kept = resultsDoc.Timeline;
                    string run = kept.scenarios[Mathf.Clamp(resGanttScenario, 0, kept.scenarios.Length - 1)];
                    var reps = kept.replications[run];
                    var query = TimelineQuery(TimelineKinds(), run, int.TryParse(reps[Mathf.Clamp(resGanttRep, 0, reps.Length - 1)], out int rep) ? rep : 0);
                    Section(page, "Timeline", kept.scenarios.Length > 1 || reps.Length > 1 ? $"{run}, run {rep}" : null);
                    ReportChart(page, ChartBuilder.Build(query, resultsDoc.Tables));
                    break;
                case ResultsView.Other:
                    var others = Others();
                    if (others.Count == 0) return;
                    page.Append("<section><details><summary>Other measures (").Append(others.Count).Append(")</summary>");
                    ReportTable(page, new List<(string, string)> { ("Object", ""), ("Kind", ""), ("Statistic", ""), ("Value", "") },
                        others.Take(ReportOthers).Select(k => new[] { (k.name, H(k.name)), (k.scope, H(k.scope)), (k.metric, H(Head(k.metric))), Cell(k.scope, k.name, k.metric) }).ToList(), 3);
                    if (others.Count > ReportOthers) page.Append("<p class='note'>").Append(others.Count - ReportOthers).Append(" more are in the exported data.</p>");
                    page.Append("</details>");
                    break;
                case ResultsView.Charts:
                    var drawn = SavedCharts().Where(d => d.source != ChartDataSource.StoredSets).Select(d => (d, data: d.Build(resultsDoc.Tables, ResultsOutput.ProjectRoot))).Where(d => !d.data.IsEmpty && string.IsNullOrEmpty(d.data.Message) && !AllZero(d.data)).ToList();
                    if (drawn.Count == 0) return;
                    Section(page, "Charts", null);
                    foreach (var (_, data) in drawn) ReportChart(page, data);
                    break;
                default: return;
            }
            page.Append("</section>\n");
        }

        // a chart of the library that fits this model only by its names (a queue of patients) says nothing in its report
        private static bool AllZero(ChartData d) => d.Series.Count > 0 && d.Series.All(s => s.Points.Count == 0 && s.Boxes.Length == 0 && s.Values.Length > 0 && s.Values.All(v => v == 0 || double.IsNaN(v)));

        private static void Section(StringBuilder page, string title, string note)
        {
            page.Append("<section><h2>").Append(H(title));
            if (!string.IsNullOrEmpty(note)) page.Append(" <small>").Append(H(note)).Append("</small>");
            page.Append("</h2>");
        }

        private static void ReportChart(StringBuilder page, ChartData data, string left = null)
        {
            if (data.IsEmpty) { page.Append("<p class='note'>").Append(H(data.Message)).Append("</p>"); return; }
            const int width = 900;
            int height = data.Kind == ChartKind.Gantt || data.Kind == ChartKind.JobGantt || data.Kind == ChartKind.TaskGantt ? Mathf.Clamp(110 + data.Categories.Count * 20, 260, 900) : 380;
            page.Append("<figure>");
            // a long timeline has more bars than a page can hold as shapes: a picture of it, then
            if (data.Segments.Count > ReportSegments)
                page.Append("<img alt='").Append(H(data.Title)).Append("' src='data:image/png;base64,").Append(Convert.ToBase64String(ChartRenderer.Render(data, width * 2, height * 2, ChartTheme.Light, 2).ToPng())).Append("'>");
            else
            {
                string svg = ChartRenderer.ToSvg(data, width, height, ChartTheme.Light);
                page.Append(svg.Substring(Math.Max(0, svg.IndexOf("<svg", StringComparison.Ordinal))));
            }
            if (!string.IsNullOrEmpty(left)) page.Append("<figcaption>").Append(H(left)).Append("</figcaption>");
            page.Append("</figure>");
        }

        private static Dictionary<(string, string), (double, double)> MetricFigures(ResultTable t)
        {
            var by = new Dictionary<(string, string), (double, double)>();
            foreach (var r in Rows(t)) by[(S(r, "scenario"), S(r, "metric"))] = (D(r, "mean"), D(r, "n") > 1 ? D(r, "ci_high") - D(r, "mean") : double.NaN);
            return by;
        }

        // every metric in every scenario, in figures
        private void ReportMetrics(StringBuilder page)
        {
            var t = resultsDoc.Table("metric_summary");
            var by = MetricFigures(t);
            var heads = new List<(string, string)> { ("Scenario", "") };
            heads.AddRange(resultsDoc.Metrics.Select(m => (m, "")));
            ReportTable(page, heads, Distinct(t, "scenario").Select(s => new[] { (s, H(s)) }.Concat(resultsDoc.Metrics.Select(m =>
                by.TryGetValue((s, m), out var v) ? (Raw(v.Item1), H(Written(m, v))) : ("", "—"))).ToArray()).ToList(), 1);
        }

        private static string Raw(double v) => double.IsNaN(v) ? "" : v.ToString("R", CultureInfo.InvariantCulture);

        // a figure of the scenario shown: what it is sorted by, and how it is written
        private (string raw, string html) Cell(string scope, string name, string metric)
        {
            if (!Shown.Values.TryGetValue((scope, name, metric), out var v)) return ("", "");
            string interval = Interval(metric, v), d = Difference(scope, name, metric), small = string.Join(" · ", new[] { interval, d }.Where(x => x.Length > 0));
            return (Raw(v.mean), H(Written(metric, v.mean)) + (small.Length > 0 ? "<small>" + H(small) + "</small>" : ""));
        }

        private void ReportObjects(StringBuilder page, ResultsView.Table t, string unit)
        {
            var f = Shown;
            var (columns, list, states) = TableOf(t, objectFilter);
            if (list.Count == 0 || columns.Count == 0) return;
            var heads = new List<(string, string)> { ($"{Head(t.scope)}s ({list.Count})", "") };
            heads.AddRange(columns.Select(c => (Head(c) + (Times.Contains(c) && unit != null ? $" ({unit})" : ""), c)));
            if (states.Count > 0) heads.Add(("Time per state", ""));
            var seen = SeenStates(t.scope);
            ReportTable(page, heads, list.Select(o =>
            {
                var row = new List<(string, string)> { (o.name, H(o.name) + "<em>" + H(o.type) + "</em>") };
                row.AddRange(columns.Select(c => t.scope == "element" && ElementBlank(o.type, c) ? ("", "") : Cell(t.scope, o.name, c)));
                if (states.Count > 0) row.Add(("", t.scope == "element" && ResultMetrics.IsFlowOnly(o.type) ? "" : ReportBar(f, t.scope, o.name, seen)));
                return row.ToArray();
            }).ToList(), 1, states.Count > 0);
            if (states.Count == 0 || seen.Count == 0) return;
            page.Append("<p class='legend'>");
            foreach (string m in seen) page.Append("<span><i style='background:").Append(Hex(StateOf(m))).Append("'></i>").Append(H(Head(m))).Append("</span>");
            page.Append("</p>");
        }

        private static string Hex(string state) => "#" + ChartPalette.StateColor(state).ToString("x6", CultureInfo.InvariantCulture);

        private static string ReportBar(ScenarioFigures f, string scope, string name, List<string> states)
        {
            var bar = new StringBuilder();
            var said = new List<string>();
            foreach (string m in states)
            {
                double share = f.Mean(scope, name, m);
                if (double.IsNaN(share) || share < 0.0005) continue;
                bar.Append("<i style='width:").Append((share * 100).ToString("0.##", CultureInfo.InvariantCulture)).Append("%;background:").Append(Hex(StateOf(m))).Append("'></i>");
                said.Add($"{Head(m)} {Written(m, share)}");
            }
            return "<div class='bar' title='" + H(string.Join(", ", said)) + "'>" + bar + "</div>";
        }

        /// <param name="textColumns">The first ones that are words; the rest are numbers.</param>
        private static void ReportTable(StringBuilder page, List<(string text, string tip)> heads, List<(string raw, string html)[]> rows, int textColumns, bool lastIsBar = false)
        {
            // a column of options or of errors is text, wherever it is
            bool Text(int c) => c < textColumns || rows.Any(r => c < r.Length && r[c].raw.Length > 0 && !double.TryParse(r[c].raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
            var text = Enumerable.Range(0, heads.Count).Select(Text).ToArray();
            string Kind(int c) => text[c] ? "" : lastIsBar && c == heads.Count - 1 ? " class='b'" : " class='n'";
            page.Append("<div class='wide'><table><thead><tr>");
            for (int c = 0; c < heads.Count; c++) page.Append("<th").Append(Kind(c)).Append(" title='").Append(H(heads[c].tip)).Append("'>").Append(H(heads[c].text)).Append("</th>");
            page.Append("</tr></thead><tbody>");
            foreach (var row in rows)
            {
                page.Append("<tr>");
                for (int c = 0; c < row.Length; c++) page.Append("<td").Append(Kind(c)).Append(" data-v='").Append(H(row[c].raw)).Append("'>").Append(row[c].html).Append("</td>");
                page.Append("</tr>");
            }
            page.Append("</tbody></table></div>");
            if (rows.Count > ReportRows) page.Append("<button class='all'>Show all ").Append(rows.Count).Append("</button>");
        }

        private void ReportSeries(StringBuilder page, string unit)
        {
            var index = resultsDoc.Series;
            if (index.Count == 0) return;
            string of = SeriesObject(index), metric = SeriesMetric(index[of].Keys.ToArray());
            var runs = index[of][metric];
            double k = IsShare(metric) ? 100 : 1;
            var data = new ChartData { Kind = ChartKind.Line, Title = $"{of} · {InWords(metric)}", Subtitle = "mean of the runs", XLabel = unit ?? "time", YLabel = Head(metric) + (k > 1 ? " (%)" : "") };
            foreach (string s in new[] { Scenario, resCompare }.Where(s => s.Length > 0))
            {
                var line = MeanOf(runs.Where(r => !resultsDoc.ScenarioOfRun.TryGetValue(r.run, out string its) || its == s).Select(r => r.points).ToList());
                if (line.Count > 1) data.Series.Add(new ChartSeries { Name = s, Points = line.Select(p => (p.t, p.v * k)).ToList() });
            }
            if (data.Series.Count == 0) return;
            Section(page, "Over time", null);
            ReportChart(page, data);
            page.Append("</section>\n");
        }

        // what is needed to run it again: the scenarios' values and the set-up
        private void ReportAbout(StringBuilder page)
        {
            page.Append("<section><details><summary>How these results were made</summary>");
            foreach (string name in new[] { "scenarios", "metadata" })
                if (resultsDoc.Table(name) is ResultTable t && t.RowCount > 0)
                    ReportTable(page, t.Columns.Select(c => (Head(c), "")).ToList(), t.Rows.Select(r => r.Select(v => (Str(v), H(Str(v)))).ToArray()).ToList(), t.Columns.Count);
            page.Append("</details></section>\n");
        }

        private const string ReportTemplate = @"<!DOCTYPE html>
<html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>@TITLE@</title>
<style>
*{box-sizing:border-box}
body{margin:0 auto;max-width:1000px;padding:28px 24px 60px;font:14px/1.45 Inter,'Segoe UI',Helvetica,Arial,sans-serif;background:#fff;color:#1d1f21}
header{border-bottom:3px solid #0f6e57;padding-bottom:12px;margin-bottom:20px}header p{margin:2px 0;color:#565b60;overflow-wrap:anywhere}
.brand{font-weight:700;color:#0f6e57!important}h1{font-size:24px;line-height:1.25;margin:2px 0 6px;overflow-wrap:anywhere}.shown{font-weight:600;color:#1d1f21!important}
h2{font-size:17px;margin:32px 0 10px}h2 small{font-weight:400;font-size:12px;color:#565b60;margin-left:6px}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:12px}.cards div{background:#eef0f1;border-radius:6px;padding:10px 14px}
.cards span{display:block;font-size:12px;color:#565b60;overflow-wrap:anywhere}.cards b{font-size:20px}.cards i{display:block;font-style:normal;font-size:12px;color:#565b60}.cards .good{color:#0f6e57}.cards .bad{color:#a8261f}
figure{margin:10px 0 18px;break-inside:avoid}figure svg,figure img{display:block;width:100%;height:auto;border:1px solid #dfe2e4;border-radius:4px}figcaption,.note{font-size:12px;color:#565b60}
.wide{overflow-x:auto}table{border-collapse:collapse;width:100%;margin:6px 0;font-variant-numeric:tabular-nums}
th{font-size:12px;text-align:left;vertical-align:bottom;border-bottom:1px solid #8b9196;padding:4px 8px;cursor:pointer}th[aria-sort=ascending]::after{content:' ▲'}th[aria-sort=descending]::after{content:' ▼'}
td{border-bottom:1px solid #e4e6e8;padding:5px 8px;vertical-align:top;overflow-wrap:break-word}.n{text-align:right;white-space:nowrap}td small{display:block;color:#565b60;font-size:11px}td em{display:block;font-style:normal;color:#767c81;font-size:11px}
.b{width:22%;cursor:default}.bar{display:flex;height:11px;margin-top:4px;min-width:110px}.bar i{height:100%}tr.more{display:none}.open tr.more{display:table-row}
.legend span{display:inline-block;margin-right:14px;font-size:12px}.legend i{display:inline-block;width:11px;height:11px;margin-right:5px;vertical-align:-1px}
button{font:inherit;font-size:12px;border:1px solid #b9bec2;background:#fff;color:inherit;border-radius:4px;padding:3px 10px;cursor:pointer}summary{cursor:pointer;font-weight:600;margin-top:24px}
:focus-visible{outline:2px solid #0f6e57;outline-offset:1px}
@media print{body{max-width:none;padding:0;-webkit-print-color-adjust:exact;print-color-adjust:exact}button{display:none}tr.more{display:table-row}tr{break-inside:avoid}h2{break-after:avoid}details:not([open]){display:none}}
</style></head><body>
@BODY@<script>
document.querySelectorAll('table').forEach(t=>{const b=t.tBodies[0],n=@ROWS@,cut=()=>[...b.rows].forEach((r,i)=>r.classList.toggle('more',i>=n));cut();
const all=t.parentNode.nextElementSibling;if(all&&all.className=='all'){const text=all.textContent;all.onclick=()=>{all.textContent=t.classList.toggle('open')?'The first '+n+' only':text}}
[...t.tHead.rows[0].cells].forEach((h,c)=>{if(h.className=='b')return;h.tabIndex=0;const sort=()=>{const down=h.getAttribute('aria-sort')!='descending',num=h.className=='n';
[...t.tHead.rows[0].cells].forEach(o=>o.removeAttribute('aria-sort'));h.setAttribute('aria-sort',down?'descending':'ascending');
const v=r=>{const x=r.cells[c].dataset.v;return num?(x===''||isNaN(x)?-Infinity:+x):x};
[...b.rows].sort((x,y)=>{const p=v(x),q=v(y),o=num?(p>q)-(p<q):p.localeCompare(q,undefined,{numeric:true});return down?-o:o}).forEach(r=>b.append(r));cut()};
h.onclick=sort;h.onkeydown=e=>{if(e.key=='Enter'||e.key==' '){e.preventDefault();sort()}}})});
</script></body></html>
";
    }
}
