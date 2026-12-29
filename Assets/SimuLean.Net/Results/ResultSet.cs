using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Data;

namespace SimuLean.Results
{
    /// <summary>One run of a result set: a replication of a scenario, its named metrics and its statistics.</summary>
    public sealed class ResultRun
    {
        public string Scenario { get; set; } = "";
        /// <summary>1-based replication number within the scenario.</summary>
        public int Replication { get; set; } = 1;
        public int Seed { get; set; }
        /// <summary>Wall-clock seconds the run took (0 = not measured).</summary>
        public double ElapsedSeconds { get; set; }
        /// <summary>The user's named metrics of the run (Experimenter / Optimizer metrics).</summary>
        public Dictionary<string, double> Metrics { get; } = new Dictionary<string, double>();
        /// <summary>Every statistic of the run (null when not recorded).</summary>
        public RunResults Results { get; set; }
        /// <summary>The planners of its teams (<see cref="RunInfo.Planners"/>), known too when its statistics are not recorded.</summary>
        public List<PlannerUse> Planners { get => planners ?? Results?.Info.Planners ?? new List<PlannerUse>(); set => planners = value; }
        private List<PlannerUse> planners;
        /// <summary>What the model warned about (<see cref="RunInfo.Warnings"/>), known too when its statistics are not recorded.</summary>
        public List<RunWarning> Warnings { get => warnings ?? Results?.Info.Warnings ?? new List<RunWarning>(); set => warnings = value; }
        private List<RunWarning> warnings;
        /// <summary>The random generator of the run (<see cref="RunInfo.Generator"/>), known too when its statistics are not recorded.</summary>
        public string Generator { get => generator ?? Results?.Info.Generator ?? ""; set => generator = value; }
        private string generator;
        /// <summary>Why the run failed (the model could not be built or measured; no metrics then), else null.</summary>
        public string Error { get; set; }

        /// <summary>The run's key in the tables: <c>scenario #replication</c>.</summary>
        public string Id => $"{Scenario} #{Replication}";
    }

    /// <summary>A scenario of a result set: its name and its parameter values (as text, in order).</summary>
    public sealed class ResultScenario
    {
        public string Name { get; set; } = "";
        public List<KeyValuePair<string, string>> Parameters { get; } = new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// Everything an experiment, an optimisation or a single run produced, in one place: the scenarios and
    /// their parameters, the runs (replications) with their metrics and statistics (<see cref="RunResults"/>, with time
    /// series when recorded), metadata and extra tables (e.g. an optimiser's history). Its tables are the stable,
    /// tool-neutral format every exporter writes (<see cref="ResultExport"/>, <see cref="FormatVersion"/>):
    /// <c>metadata</c>, <c>scenarios</c>, <c>runs</c>, <c>warnings</c>, <c>metrics</c>, <c>metric_summary</c>, <c>results</c>,
    /// <c>summary</c>, <c>series</c> — long tables keyed by run / scenario, the statistic names of
    /// <see cref="ResultMetrics"/>.
    /// </summary>
    /// <summary>One evaluated candidate of an optimisation: its iteration, parameter values (text), fitness,
    /// metric means and the error when it failed.</summary>
    public sealed class ResultCandidate
    {
        public int Iteration { get; set; }
        public List<KeyValuePair<string, string>> Parameters { get; } = new List<KeyValuePair<string, string>>();
        public double Fitness { get; set; } = double.NaN;
        public Dictionary<string, double> Metrics { get; } = new Dictionary<string, double>();
        public string Error { get; set; }
    }

    public sealed class ResultSet
    {
        /// <summary>Identifies the table layout; bumped when a table or column changes meaning.</summary>
        public const string FormatVersion = "simulean-results/1";

        /// <summary>The version of SimuLean the exports name. The engine does not know it (its assembly has none): whoever runs it says it.</summary>
        public static string EngineVersion { get; set; }

        /// <summary>Name of the set: the file / folder name of the exports and the <c>set</c> key in a database.</summary>
        public string Name { get; set; } = "Results";
        /// <summary>What produced it: <c>experiment</c>, <c>optimization</c>, <c>run</c>.</summary>
        public string Source { get; set; } = "run";
        public string Model { get; set; } = "";
        public DateTime Created { get; set; } = DateTime.Now;
        /// <summary>Confidence level of the intervals across replications.</summary>
        public double Confidence { get; set; } = 0.95;

        public List<string> MetricNames { get; } = new List<string>();
        public List<ResultScenario> Scenarios { get; } = new List<ResultScenario>();
        public List<ResultRun> Runs { get; } = new List<ResultRun>();
        /// <summary>Extra key / values written to the metadata (settings, algorithm, hyperparameters…).</summary>
        public List<KeyValuePair<string, string>> Metadata { get; } = new List<KeyValuePair<string, string>>();
        /// <summary>Extra tables (e.g. <c>history</c> of an optimisation), exported after the standard ones.</summary>
        public List<ResultTable> Extra { get; } = new List<ResultTable>();
        /// <summary>An optimisation's every evaluated candidate (empty for experiments and runs).</summary>
        public List<ResultCandidate> Candidates { get; } = new List<ResultCandidate>();
        /// <summary>Its id in the results store (<see cref="ResultStore"/>, set by Save and Load); 0 = not stored. Not a table value.</summary>
        public int StoreId { get; set; }

        /// <summary>
        /// Several sets as one, to compare them: every scenario becomes <c>set · scenario</c> (with its parameters
        /// and runs), the metric names are joined; the runs keep their results, so every table and chart compares the sets.
        /// </summary>
        public static ResultSet Compare(IList<ResultSet> sets, string name = null)
        {
            var names = new List<string>();
            foreach (var s in sets) names.Add(s.Name);
            var all = new ResultSet { Name = name ?? "Compare " + string.Join(" vs ", names), Source = "comparison", Created = DateTime.Now };
            var models = new List<string>();
            foreach (var s in sets)
            {
                if (!models.Contains(s.Model ?? "")) models.Add(s.Model ?? "");
                all.Confidence = s.Confidence;
                all.Metadata.Add(new KeyValuePair<string, string>("compared", $"{s.Name} ({s.Source}, {s.Created:yyyy-MM-dd HH:mm})"));
                foreach (string m in s.MetricNames) if (!all.MetricNames.Contains(m)) all.MetricNames.Add(m);
                string Prefix(string scenario) => sets.Count == 1 ? scenario : $"{s.Name} · {scenario}";
                foreach (var sc in s.ScenarioOrder())
                {
                    var copy = new ResultScenario { Name = Prefix(sc.Name) };
                    copy.Parameters.AddRange(sc.Parameters);
                    all.Scenarios.Add(copy);
                }
                foreach (var r in s.Runs)
                {
                    var run = new ResultRun { Scenario = Prefix(r.Scenario), Replication = r.Replication, Seed = r.Seed, ElapsedSeconds = r.ElapsedSeconds, Results = r.Results, Planners = r.Planners, Warnings = r.Warnings, Generator = r.Generator };
                    foreach (var kv in r.Metrics) run.Metrics[kv.Key] = kv.Value;
                    all.Runs.Add(run);
                }
            }
            all.Model = string.Join(", ", models);
            return all;
        }

        /// <summary>The scenarios in run order (a scenario named by the runs but not listed comes last, without parameters).</summary>
        public List<ResultScenario> ScenarioOrder()
        {
            var list = new List<ResultScenario>(Scenarios);
            var known = new HashSet<string>();
            foreach (var s in Scenarios) known.Add(s.Name);
            foreach (var r in Runs) if (known.Add(r.Scenario)) list.Add(new ResultScenario { Name = r.Scenario });
            return list;
        }

        public List<ResultRun> RunsOf(string scenario) => Runs.FindAll(r => r.Scenario == scenario);

        /// <summary>The statistics of a scenario across its replications (null when no run recorded them).</summary>
        public ResultSummary SummaryOf(string scenario)
        {
            var list = new List<RunResults>();
            foreach (var r in RunsOf(scenario)) if (r.Results != null) list.Add(r.Results);
            return list.Count > 0 ? ResultSummary.Of(list, Confidence) : null;
        }

        // ── the standard tables ──────────────────────────────────────────────

        public ResultTable MetadataTable()
        {
            var t = new ResultTable("metadata", "key", "value");
            var info = FirstInfo();
            t.Add("format", FormatVersion);
            t.Add("name", Name);
            t.Add("source", Source);
            t.Add("model", Model);
            t.Add("created", Created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            t.Add("engine", string.IsNullOrWhiteSpace(EngineVersion) ? "unknown" : EngineVersion);
            t.Add("confidence", Text(Confidence));
            t.Add("scenarios", ScenarioOrder().Count.ToString(CultureInfo.InvariantCulture));
            t.Add("runs", Runs.Count.ToString(CultureInfo.InvariantCulture));
            if (info != null)
            {
                t.Add("end_time", Text(info.EndTime));
                t.Add("warmup", Text(info.WarmupTime));
                t.Add("time_unit_seconds", TimeUnits());
            }
            foreach (var kv in Metadata) t.Add(kv.Key, kv.Value ?? "");
            return t;
        }

        public ResultTable ScenariosTable()
        {
            var t = new ResultTable("scenarios", "scenario", "parameter", "value");
            foreach (var s in ScenarioOrder())
                foreach (var p in s.Parameters) t.Add(s.Name, p.Key, p.Value ?? "");
            return t;
        }

        public ResultTable RunsTable()
        {
            var t = new ResultTable("runs", "run", "scenario", "replication", "seed", "end_time", "warmup", "elapsed_s", "end_reason", "deadlocked", "generator");
            foreach (var r in Runs)
                t.Add(r.Id, r.Scenario, r.Replication, r.Seed, r.Results?.Info.EndTime, r.Results?.Info.WarmupTime, r.ElapsedSeconds,
                      r.Results?.Info.EndReason, r.Results == null ? null : (object)(r.Results.Info.Deadlocked ? 1 : 0), r.Generator);
            return t;
        }

        public ResultTable MetricsTable()
        {
            var t = new ResultTable("metrics", "run", "scenario", "replication", "metric", "value");
            foreach (var r in Runs)
                foreach (string m in MetricNames)
                    if (r.Metrics.TryGetValue(m, out double v)) t.Add(r.Id, r.Scenario, r.Replication, m, Num(v));
            return t;
        }

        /// <summary>The values of a metric in some runs, without those that had none (a share of nothing, a makespan not reached).</summary>
        internal static List<double> ValuesOf(IEnumerable<ResultRun> runs, string metric)
        {
            var values = new List<double>();
            foreach (var r in runs) if (r.Metrics.TryGetValue(metric, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) values.Add(v);
            return values;
        }

        public ResultTable MetricSummaryTable()
        {
            var t = new ResultTable("metric_summary", "scenario", "metric", "n", "mean", "std", "min", "max", "ci_low", "ci_high");
            foreach (var s in ScenarioOrder())
            {
                var runs = RunsOf(s.Name);
                foreach (string m in MetricNames)
                {
                    if (!runs.Exists(r => r.Metrics.ContainsKey(m))) continue;
                    var values = ValuesOf(runs, m);
                    var st = StatSummary.Of(values, Confidence);
                    t.Add(s.Name, m, st.N, Num(st.Mean), Num(st.StdDev), Num(st.Min), Num(st.Max), Ci(st, true), Ci(st, false));
                }
            }
            return t;
        }

        public ResultTable ResultsTable()
        {
            var t = new ResultTable("results", "run", "scenario", "replication", "scope", "name", "type", "group", "metric", "value");
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var o in r.Results.Objects)
                    foreach (var m in o.Metrics)
                        t.Add(r.Id, r.Scenario, r.Replication, Scope(o.Scope), o.Name, o.Type, o.Group, m.Key, Num(m.Value));
            }
            return t;
        }

        public ResultTable SummaryTable()
        {
            var t = new ResultTable("summary", "scenario", "scope", "name", "type", "group", "metric",
                                    "n", "mean", "std", "min", "max", "ci_low", "ci_high");
            foreach (var s in ScenarioOrder())
            {
                var summary = SummaryOf(s.Name);
                if (summary == null) continue;
                foreach (var o in summary.Objects)
                    foreach (string m in RunResults.Order(o.Metrics, o.Scope))
                    {
                        var st = o[m];
                        t.Add(s.Name, Scope(o.Scope), o.Name, o.Type, o.Group, m,
                              st.N, Num(st.Mean), Num(st.StdDev), Num(st.Min), Num(st.Max), Ci(st, true), Ci(st, false));
                    }
            }
            return t;
        }

        public ResultTable SeriesTable()
        {
            var t = new ResultTable("series", "run", "scenario", "replication", "scope", "name", "metric", "time", "value");
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var ts in r.Results.Series)
                    for (int i = 0; i < ts.Times.Count; i++)
                        t.Add(r.Id, r.Scenario, r.Replication, Scope(ts.Scope), ts.Name, ts.Metric, ts.Times[i], Num(ts.Values[i]));
            }
            return t;
        }

        /// <summary>The planners of the runs' teams: <c>run, scenario, replication, team, planner, version, source, solving_s</c>
        /// (the real time the run waited for its plans).</summary>
        public ResultTable PlannersTable()
        {
            var t = new ResultTable("planners", "run", "scenario", "replication", "team", "planner", "version", "source", "solving_s");
            foreach (var r in Runs)
                foreach (var p in r.Planners) t.Add(r.Id, r.Scenario, r.Replication, p.Team, p.Planner, p.Version, p.SourceHash, p.SolvingSeconds);
            return t;
        }

        /// <summary>What the model warned about in each run: <c>run, scenario, replication, warning, times</c> (<c>times</c> = the
        /// items or draws it happened to; empty = not counted). It travels with the figures it qualifies.</summary>
        public ResultTable WarningsTable()
        {
            var t = new ResultTable("warnings", "run", "scenario", "replication", "warning", "times");
            foreach (var r in Runs)
                foreach (var w in r.Warnings) t.Add(r.Id, r.Scenario, r.Replication, w.Text, w.Times > 0 ? (object)w.Times : null);
            return t;
        }

        /// <summary>The state intervals of the runs that recorded a timeline: <c>run, scenario, replication, scope,
        /// name, state, start, end</c>.</summary>
        public ResultTable TimelineTable()
        {
            var t = new ResultTable("timeline", "run", "scenario", "replication", "scope", "name", "state", "start", "end");
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var e in r.Results.Timeline) t.Add(r.Id, r.Scenario, r.Replication, Scope(e.Scope), e.Name, e.State, e.Start, e.End);
            }
            return t;
        }

        /// <summary>Where each item was and when: <c>run, scenario, replication, item, element, start, end</c>.</summary>
        public ResultTable JobsTable()
        {
            var t = new ResultTable("jobs", "run", "scenario", "replication", "item", "element", "start", "end");
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var j in r.Results.Jobs) t.Add(r.Id, r.Scenario, r.Replication, j.Item, j.Element, j.Start, j.End);
            }
            return t;
        }

        /// <summary>The tasks of the assembly stations' jobs: <c>run, scenario, replication</c>, then the task's columns —
        /// <c>element, item, task, at, crew, cause, after, held, critical_cause, loads, visit, ready, supplied, called, started, worked, ended,
        /// critical, critical_work, critical_wait, wait_loads</c> (<see cref="TaskEntry"/>) — and its waits <c>wait_materials, wait_worker, wait_resources</c>.</summary>
        public ResultTable TasksTable()
        {
            var t = new ResultTable("tasks", new[] { "run", "scenario", "replication" }.Concat(TaskColumns.Texts.Select(c => c.Name)).Concat(TaskColumns.Numbers.Select(c => c.Name))
                                                                                       .Concat(new[] { "wait_materials", "wait_worker", "wait_resources" }).ToArray());
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var e in r.Results.Tasks)
                    t.Add(new object[] { r.Id, r.Scenario, r.Replication }.Concat(TaskColumns.Texts.Select(c => (object)c.Get(e))).Concat(TaskColumns.Numbers.Select(c => Num(c.Get(e))))
                                                                          .Concat(new[] { Num(e.WaitMaterials), Num(e.WaitWorker), Num(e.WaitResources) }).ToArray());
            }
            return t;
        }

        /// <summary>Each task over the replications of its scenario: in how many runs it ended (<c>runs</c>) and in how many its job did (<c>jobs</c>); the
        /// share of the latter in which its work fixed the end (<c>critical</c>), with its part in the path; when it starts and ends (mean, and the times by
        /// which 1 in 10 and 9 in 10 of the runs where it ended have) and its mean waits. A job that comes back has rows for each visit.</summary>
        public ResultTable TaskSummaryTable()
        {
            var t = new ResultTable("task_summary", "scenario", "element", "item", "visit", "task", "at", "runs", "jobs", "critical", "critical_work", "critical_wait", "started_avg",
                                    "started_p10", "started_p90", "ended_avg", "ended_p10", "ended_p90", "wait_materials", "wait_worker", "wait_resources", "wait_loads");
            var all = new Dictionary<(string, string, string, int, string), (List<TaskEntry> ended, List<TaskEntry> over)>();
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                var open = new HashSet<(string, string, int)>(r.Results.Tasks.Where(e => double.IsNaN(e.Ended)).Select(e => (e.Element, e.Item, e.Visit)));
                foreach (var e in r.Results.Tasks)
                {
                    var key = (r.Scenario, e.Element, e.Item, e.Visit, e.Task);
                    if (!all.TryGetValue(key, out var l)) all[key] = l = (new List<TaskEntry>(), new List<TaskEntry>());
                    if (!double.IsNaN(e.Ended)) l.ended.Add(e);
                    if (!open.Contains((e.Element, e.Item, e.Visit))) l.over.Add(e);   // a job under way has no path yet
                }
            }
            foreach (var kv in all)   // (in the order they first come)
            {
                var l = kv.Value.ended;
                object Mean(Func<TaskEntry, double> of) => l.Count == 0 ? null : Num(l.Average(of));
                object Path(Func<TaskEntry, double> of) => kv.Value.over.Count == 0 ? null : Num(kv.Value.over.Average(of));
                object By(Func<TaskEntry, double> of, double share)
                {
                    if (l.Count == 0) return null;
                    var v = l.Select(of).OrderBy(x => x).ToList();
                    double at = share * (v.Count - 1);
                    int k = (int)at;
                    return Num(k + 1 < v.Count ? v[k] + (at - k) * (v[k + 1] - v[k]) : v[k]);
                }
                t.Add(kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, kv.Key.Item4, kv.Key.Item5, l.Count > 0 ? l[0].At : "", l.Count, kv.Value.over.Count, Path(e => e.Critical ? 1 : 0), Path(e => e.CriticalWork), Path(e => e.CriticalWait),
                      Mean(e => e.Started), By(e => e.Started, 0.1), By(e => e.Started, 0.9), Mean(e => e.Ended), By(e => e.Ended, 0.1), By(e => e.Ended, 0.9),
                      Mean(e => e.WaitMaterials), Mean(e => e.WaitWorker), Mean(e => e.WaitResources), Mean(e => e.WaitLoads));
            }
            return t;
        }

        /// <summary>The traffic of each track of the network: <c>run, scenario, replication, from, to, capacity,
        /// traversals, waits, wait_total, occupancy_avg</c> (the tracks a vehicle entered or waited for).</summary>
        public ResultTable SegmentsTable()
        {
            var t = new ResultTable("segments", "run", "scenario", "replication", "from", "to", "capacity", ResultMetrics.Traversals,
                                    ResultMetrics.Waits, ResultMetrics.WaitTotal, ResultMetrics.OccupancyAvg);
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var s in r.Results.Segments)
                    t.Add(r.Id, r.Scenario, r.Replication, s.From, s.To, s.Capacity, s.Traversals, s.Waits, Num(s.WaitTotal), Num(s.OccupancyAvg));
            }
            return t;
        }

        /// <summary>The walk grids' footfall: <c>run, scenario, replication, grid, kind, walker, x, z, center_x, center_z,
        /// cell_size, passes, occupancy_avg</c> (the footfall cells some walk crossed, in the runs that kept them).</summary>
        public ResultTable FootfallTable()
        {
            var t = new ResultTable("footfall", "run", "scenario", "replication", "grid", "kind", "walker", "x", "z", "center_x", "center_z",
                                    "cell_size", ResultMetrics.Passes, ResultMetrics.OccupancyAvg);
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                foreach (var c in r.Results.Footfall)
                    t.Add(r.Id, r.Scenario, r.Replication, c.Grid, c.Kind, c.Walker, c.X, c.Z, Num(c.CenterX), Num(c.CenterZ), Num(c.CellSize),
                          c.Passes, Num(c.OccupancyAvg));
            }
            return t;
        }

        /// <summary>The optimisation's candidates: <c>candidate, iteration, fitness, error</c>, a column per parameter and per
        /// metric.</summary>
        public ResultTable CandidatesTable()
        {
            var parameters = new List<string>();
            var metrics = new List<string>();
            foreach (var c in Candidates)
            {
                foreach (var p in c.Parameters) if (!parameters.Contains(p.Key)) parameters.Add(p.Key);
                foreach (var m in c.Metrics.Keys) if (!metrics.Contains(m)) metrics.Add(m);
            }
            var columns = new List<string> { "candidate", "iteration", "fitness", "error" };
            columns.AddRange(parameters);
            columns.AddRange(metrics);
            var t = new ResultTable("candidates", columns.ToArray());
            for (int i = 0; i < Candidates.Count; i++)
            {
                var c = Candidates[i];
                var row = new List<object> { i + 1, c.Iteration, Num(c.Fitness), c.Error ?? "" };
                foreach (string p in parameters) { string v = null; foreach (var kv in c.Parameters) if (kv.Key == p) v = kv.Value; row.Add(v ?? ""); }
                foreach (string m in metrics) row.Add(c.Metrics.TryGetValue(m, out double v) ? Num(v) : null);
                t.Add(row.ToArray());
            }
            return t;
        }

        /// <summary>Every table of the set in export order (the standard ones that have rows, then <see cref="Extra"/>).</summary>
        public List<ResultTable> Tables()
        {
            var list = StandardTables().FindAll(t => t.RowCount > 0);
            list.AddRange(Extra);
            return list;
        }

        /// <summary>The standard tables in export order, the empty ones too.</summary>
        internal List<ResultTable> StandardTables() => Makers().ConvertAll(m => m.make());

        private List<(string name, Func<ResultTable> make)> Makers() => new List<(string, Func<ResultTable>)>
        {
            ("metadata", MetadataTable), ("scenarios", ScenariosTable), ("runs", RunsTable), ("warnings", WarningsTable), ("planners", PlannersTable), ("metrics", MetricsTable),
            ("metric_summary", MetricSummaryTable), ("results", ResultsTable), ("summary", SummaryTable), ("series", SeriesTable), ("timeline", TimelineTable), ("jobs", JobsTable),
            ("tasks", TasksTable), ("task_summary", TaskSummaryTable), ("segments", SegmentsTable), ("footfall", FootfallTable), ("candidates", CandidatesTable),
        };

        /// <summary>The tables of <see cref="Tables"/> by name, each made the first time it is asked for and kept: a chart reads one or two, and
        /// the timeline of a long run is most of the set. For a set that no longer changes, and for one thread.</summary>
        public IReadOnlyDictionary<string, ResultTable> TablesOnDemand() => new OnDemand(this);

        private sealed class OnDemand : IReadOnlyDictionary<string, ResultTable>
        {
            private readonly Dictionary<string, Func<ResultTable>> makers = new Dictionary<string, Func<ResultTable>>();
            private readonly Dictionary<string, ResultTable> made = new Dictionary<string, ResultTable>();   // null = it has no rows
            private readonly List<string> order = new List<string>();

            public OnDemand(ResultSet set)
            {
                foreach (var (name, make) in set.Makers()) { makers[name] = make; order.Add(name); }
                foreach (var t in set.Extra) { if (!makers.ContainsKey(t.Name)) order.Add(t.Name); makers[t.Name] = () => t; made[t.Name] = t; }
            }

            public bool TryGetValue(string key, out ResultTable value)
            {
                if (!made.TryGetValue(key, out value) && makers.TryGetValue(key, out var make)) { value = make(); made[key] = value = value.RowCount > 0 ? value : null; }
                return value != null;
            }

            public ResultTable this[string key] => TryGetValue(key, out var t) ? t : throw new KeyNotFoundException(key);
            public bool ContainsKey(string key) => TryGetValue(key, out _);
            public IEnumerable<string> Keys => order.Where(ContainsKey);
            public IEnumerable<ResultTable> Values => Keys.Select(k => this[k]);
            public int Count => Keys.Count();
            public IEnumerator<KeyValuePair<string, ResultTable>> GetEnumerator() => Keys.Select(k => new KeyValuePair<string, ResultTable>(k, this[k])).GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        /// <summary>The seconds of the runs' time unit as the metadata gives them: one number, "unknown" when it was not kept with
        /// the result, or each of them when the runs do not share one (results of several models compared).</summary>
        private string TimeUnits()
        {
            var units = new List<string>();
            foreach (var r in Runs)
            {
                if (r.Results == null) continue;
                double s = r.Results.Info.TimeUnitSeconds;
                string text = double.IsNaN(s) ? ResultMetrics.UnknownTimeUnit : Text(s);
                if (!units.Contains(text)) units.Add(text);
            }
            return string.Join("; ", units);
        }

        private RunInfo FirstInfo()
        {
            foreach (var r in Runs) if (r.Results != null) return r.Results.Info;
            return null;
        }

        internal static string Scope(ResultScope s) => s.ToString().ToLowerInvariant();
        private static string Text(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        // missing / undefined numbers are empty cells (null), never NaN text
        internal static object Num(double v) => double.IsNaN(v) || double.IsInfinity(v) ? null : (object)v;
        private static object Ci(StatSummary st, bool low) => st.HasInterval ? (object)(low ? st.Lower : st.Upper) : null;
    }
}
