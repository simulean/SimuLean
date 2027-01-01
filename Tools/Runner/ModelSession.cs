using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using SimuLean.Data;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;

namespace SimuLean.Runner
{
    /// <summary>
    /// The model that a session (<c>simulean serve</c>) keeps loaded for a program that asks for evaluations — the Python
    /// module of <c>Tools/Python</c>: <c>load</c> reads a model file, <c>describe</c> lists what can be set and read,
    /// <c>evaluate</c> runs points (values by path) and answers every replication's metrics, <c>save</c> runs points with all
    /// their statistics and writes the results file that the editor opens.
    /// <para>Each point is a study of its own, so its values are read without the others': in one study a parameter's range
    /// is that of all the values given, and a value that does not fit would depend on what it was sent with. The runs of all
    /// the points go through one <see cref="StudyBatch"/>, as the editor's.</para>
    /// </summary>
    internal sealed class ModelSession
    {
        // points applied at a time: each holds a copy of the model until its runs end
        private const int PointsAtOnce = 256;

        private SimulationConfig model;
        private string checkedShape;   // the paths, metrics and settings last checked: an optimiser asks for the same ones again and again

        public Dictionary<string, object> Load(Dictionary<string, object> request)
        {
            string file = Text(request, "file") ?? throw new ArgumentException("load: give the model's \"file\".");
            string text = File.ReadAllText(file);
            var loaded = StudySpec.Deserialize(text).model;
            // opening a database that is not there makes an empty one, and the message is then about its tables
            foreach (var e in loaded.Elements)
                if (e.TryGet("tableSource", out object source) && source is string sql && sql.StartsWith("sql:", StringComparison.OrdinalIgnoreCase)
                    && e.TryGet("tableDatabase", out object db) && db is string database && database.Length > 0 && !File.Exists(database))
                    throw new ArgumentException($"'{e.Name}' reads its table from the database {Path.GetFullPath(database)}, which is not there.");
            model = loaded;
            checkedShape = null;
            var root = (Dictionary<string, object>)MiniJson.Parse(text);
            return new Dictionary<string, object>
            {
                ["elements"] = model.Elements.Count,
                ["horizon"] = new Study(model).EffectiveRunTime,
                ["warmup"] = model.WarmupTime,
                ["timeUnit"] = StudySpec.Settings(new Study(model))["timeUnit"],
                // the engine of the editor that wrote the file (null: a file written by hand, or before it was kept)
                ["writtenBy"] = Text(root, "engine"),
                ["madeWith"] = SimuLeanVersion.Of(root),
            };
        }

        // ── what can be set and read ─────────────────────────────────────────

        public Dictionary<string, object> Describe(CancellationToken token)
        {
            var study = new Study(Model);
            var parameters = new List<object>();
            void Add(ParameterScope scope, string prefix, string owner)
            {
                if (string.IsNullOrEmpty(owner)) return;
                foreach (var p in ModelParameterCatalog.For(study.Model, scope, owner))
                {
                    var d = new Dictionary<string, object> { ["path"] = prefix + owner + "." + p.Key, ["label"] = p.Label, ["kind"] = KindOf(p), ["value"] = p.CurrentText };
                    if ((p.Kind == VariableKind.Integer || p.Kind == VariableKind.Real) && p.IsNumber && p.Length <= 1 && !p.IsList) d["value"] = p.Current;   // exact, the text is rounded
                    if (p.Length > 1 || p.IsList) d["length"] = p.Length;
                    if (p.Options.Count > 0) d["options"] = p.Options.Cast<object>().ToList();
                    if (p.IsNumber) { d["min"] = p.Min; d["max"] = p.Max; }
                    parameters.Add(d);
                }
            }
            foreach (var e in study.Model.Elements) Add(ParameterScope.Element, "", e.Name);
            foreach (var t in study.Model.ResourceTeams) Add(ParameterScope.Team, "team:", t.Name ?? t.Id);
            foreach (var d in study.Model.Downtimes) Add(ParameterScope.Downtime, "downtime:", d.Id);
            foreach (var r in study.Model.Reactions) Add(ParameterScope.Reaction, "reaction:", r.Id);
            foreach (var l in study.Model.Lists) Add(ParameterScope.List, "list:", l.Name);
            foreach (string n in ModelParameterCatalog.NetworkOwners(study.Model)) Add(ParameterScope.Network, "network:", n);

            // the statistics are those that a run of the model reports: some exist only once something has happened (a tally's splits)
            var set = study.Run(token);
            var run = set.Runs.FirstOrDefault(r => r != null);
            if (run == null) throw new OperationCanceledException();
            if (run.Error != null) throw new ArgumentException("The model does not run as it is: " + run.Error);
            var metrics = new List<object>();
            foreach (var o in run.Results.Objects)
            {
                string owner = o.Scope == ResultScope.Model ? "model" : o.Scope == ResultScope.Traffic ? "traffic" : o.Scope == ResultScope.Element ? o.Name
                             : o.Scope == ResultScope.Downtime || o.Scope == ResultScope.Reaction ? o.Scope.ToString().ToLowerInvariant() + ":" + o.Id
                             : o.Scope == ResultScope.Team || o.Scope == ResultScope.List ? o.Scope.ToString().ToLowerInvariant() + ":" + o.Name : null;
                if (owner == null) continue;   // a slot, a member: read through its element or team
                foreach (var m in o.Metrics) metrics.Add(new Dictionary<string, object> { ["path"] = owner + "." + m.Key, ["value"] = m.Value });
            }
            return new Dictionary<string, object> { ["parameters"] = parameters, ["metrics"] = metrics };
        }

        private static string KindOf(ParameterInfo p)
            => p.IsText ? "text" : p.Kind == VariableKind.Integer ? "integer" : p.Kind == VariableKind.Real ? "real" : p.Kind == VariableKind.Binary ? "bool" : "choice";

        // ── evaluating ───────────────────────────────────────────────────────

        /// <summary>Runs the request's points; <paramref name="answer"/> gets one message per run, as each ends. What concerns
        /// them all (an unknown path, a metric the model does not have) refuses the request; what concerns one (a value it
        /// cannot take, a run that fails) is that point's error.</summary>
        public Dictionary<string, object> Evaluate(Dictionary<string, object> request, Action<Dictionary<string, object>> answer, CancellationToken token)
        {
            var ask = new Request(request);
            var warnings = Check(ask);
            RefuseTooMany(ask);
            // half-width of a mean = this x its standard error, by the quantile the engine's own summaries use; with each run,
            // since a request cut short has no last message
            double t = ask.Replications > 1 ? StatSummary.TQuantile(ask.Confidence, ask.Replications - 1) : double.NaN;
            for (int from = 0; from < ask.Points.Count && !token.IsCancellationRequested; from += PointsAtOnce)
            {
                var batch = BatchOf(ask, Enumerable.Range(from, Math.Min(PointsAtOnce, ask.Points.Count - from)), out var points);
                batch.Run(token, null, (k, run) =>
                {
                    var message = RunMessage(ask, points[k / ask.Replications], run);
                    message["t"] = t;
                    answer(message);
                    run.Results = null;   // answered: not kept until the last point ends
                });
            }
            return new Dictionary<string, object> { ["warnings"] = warnings.Cast<object>().ToList() };
        }

        private static Dictionary<string, object> RunMessage(Request ask, int point, ResultRun run)
        {
            var d = new Dictionary<string, object> { ["point"] = point, ["replication"] = run.Replication, ["seed"] = run.Seed };
            if (run.Error != null) { d["error"] = run.Error; return d; }
            d["values"] = ask.Metrics.Select(m => (object)(run.Metrics.TryGetValue(m.Key, out double v) ? v : double.NaN)).ToList();
            d["end"] = run.Results?.Info.EndReason;
            // items left waiting for good count as well when the run went on to its horizon
            var whole = run.Results?.Of(ResultScope.Model).FirstOrDefault();
            bool Flag(string name) => whole != null && whole.TryGet(name, out double v) && v > 0;
            if (run.Results != null && run.Results.Info.Deadlocked || Flag(ResultMetrics.Deadlocked)) d["deadlocked"] = true;
            if (Flag(ResultMetrics.Stalled)) d["stalled"] = true;
            return d;
        }

        /// <summary>Runs the points with every statistic recorded and writes the results file (<see cref="ResultExport.ToJson"/>).
        /// The seeds are the evaluation's, so the numbers are too.</summary>
        public Dictionary<string, object> Save(Dictionary<string, object> request, CancellationToken token)
        {
            var ask = new Request(request);
            string file = Text(request, "file") ?? throw new ArgumentException("save: give the \"file\" to write.");
            var warnings = Check(ask);
            RefuseTooMany(ask);
            var batch = BatchOf(ask, Enumerable.Range(0, ask.Points.Count), out _);
            batch.Name = Path.GetFileNameWithoutExtension(file);
            var set = batch.Run(token);
            token.ThrowIfCancellationRequested();   // never a file with part of the runs
            set.Model = Text(request, "model") ?? "";
            ResultSet.EngineVersion = EngineBuild.Fingerprint;
            File.WriteAllText(file, ResultExport.ToJson(set));
            return new Dictionary<string, object> { ["file"] = file, ["runs"] = set.Runs.Count, ["warnings"] = warnings.Cast<object>().ToList() };
        }

        // the points applied to the model, each by itself; those that cannot be keep their error
        private StudyBatch BatchOf(Request ask, IEnumerable<int> of, out List<int> points)
        {
            points = of.ToList();
            var all = new StudyBatch
            {
                Replications = ask.Replications, BaseSeed = ask.Seed, Threads = ask.Threads, Confidence = ask.Confidence, MaxRuns = long.MaxValue,
                RunTime = StudyOf(ask, null).EffectiveRunTime,
                Metrics = ask.Metrics.Select(m => Metric(m.Key, m.Value)).ToList(),
            };
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (int i in points)
            {
                StudyBatch.Scenario sc;
                try
                {
                    CheckValues(ask.Points[i]);
                    sc = StudyOf(ask, ask.Points[i]).Batch().Scenarios[0];
                }
                catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException || e is IOException)
                {
                    sc = new StudyBatch.Scenario { Error = e.Message, Replications = ask.Replications };
                    sc.Parameters.AddRange(ask.Points[i]);
                }
                string name = i < ask.Names.Count ? ask.Names[i] : ask.Points[i].Count == 0 ? "Baseline" : string.Join(" · ", ask.Points[i].Select(v => v.Key + "=" + v.Value));
                sc.Name = name;
                for (int n = 2; !names.Add(sc.Name); n++) sc.Name = $"{name} ({n})";   // the same point asked for twice
                all.Scenarios.Add(sc);
            }
            return all;
        }

        private ModelMetric Metric(string name, string path)
        {
            var study = new Study(Model);
            study.Metric(name, path);
            return study.Metrics[0];
        }

        private Study StudyOf(Request ask, List<KeyValuePair<string, string>> values)
        {
            var study = new Study(Model) { Threads = ask.Threads, Confidence = ask.Confidence }.WithReplications(ask.Replications).WithSeed(ask.Seed);
            if (ask.Horizon > 0) study.WithRunTime(ask.Horizon);
            if (ask.Warmup >= 0) study.WithWarmup(ask.Warmup);
            foreach (var v in values ?? new List<KeyValuePair<string, string>>()) study.Factor(v.Key, v.Value);
            foreach (var m in ask.Metrics) study.Metric(m.Key, m.Value);
            return study;
        }

        // ── checking ─────────────────────────────────────────────────────────

        /// <summary>What the points have in common, checked once per set of paths, metrics and settings: an unknown path or
        /// metric refuses the request here, instead of failing in every run.</summary>
        private List<string> Check(Request ask)
        {
            if (ask.Points.Count == 0) throw new ArgumentException("No points to run.");
            var paths = ask.Points.SelectMany(p => p).Select(v => v.Key).Distinct().ToList();
            string shape = string.Join("\n", paths) + "\n\n" + string.Join("\n", ask.Metrics.Select(m => m.Key + "=" + m.Value)) +
                           string.Format(CultureInfo.InvariantCulture, "\n\n{0} {1}", ask.Horizon, ask.Warmup);
            if (shape == checkedShape) return new List<string>();
            foreach (string path in paths)
            {
                // a distribution's key is not in the model until its type is: when the points give the type too, each says what is wrong with it
                if (paths.Contains(path.Substring(0, path.LastIndexOf('.') + 1) + "strategyType")) continue;
                var study = new Study(Model);
                // read with the value the model has: a value that does not suit the parameter is the point's error
                string value = study.CurrentLevel(path) ?? ask.Points.SelectMany(p => p).First(v => v.Key == path).Value;
                try { study.ParameterOf(path, value); }
                catch (FormatException) { }
            }
            var check = Checked(ask, ask.Points[0]);
            if (check == null || !check.Ok)
            {
                // the first point's own trouble, or everyone's? The model as it is, with the same metrics, tells
                check = Checked(ask, null);
                if (!check.Ok) throw new ArgumentException(string.Join(" | ", check.Errors));
            }
            checkedShape = shape;
            return check.Warnings;
        }

        private StudyCheck Checked(Request ask, List<KeyValuePair<string, string>> values)
        {
            try
            {
                if (values != null) CheckValues(values);
                return StudyOf(ask, values).Check();
            }
            catch (Exception e) when (values != null && (e is ArgumentException || e is FormatException || e is InvalidOperationException)) { return null; }
        }

        /// <summary>A study rounds a value to a whole-number parameter; asked for 2.7 it would answer for 3 as if it were 2.7,
        /// and an optimiser would believe it.</summary>
        private void CheckValues(List<KeyValuePair<string, string>> values)
        {
            foreach (var v in values)
            {
                bool whole = false, yesNo = false;
                var (scopeText, owner, key) = Study.Split(v.Key, Model);
                if (Study.TryScope(scopeText, out ParameterScope scope) && scope != ParameterScope.Data)
                {
                    if (scope == ParameterScope.Team && key.StartsWith(ModelParameterCatalog.TeamMembers + "[", StringComparison.Ordinal)) whole = true;
                    else
                        try
                        {
                            var kind = ConfigParameter.Of(Model, scope, owner, key).Info.Kind;
                            whole = kind == VariableKind.Integer;
                            yesNo = kind == VariableKind.Binary;
                        }
                        catch (ArgumentException) { }   // a text, a table: the study reads it, and says what is wrong with it
                }
                if (!whole && !yesNo) continue;
                foreach (string part in v.Value.Trim('[', ']').Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) continue;
                    if (whole && d != Math.Floor(d)) throw new ArgumentException($"'{v.Key}' takes whole numbers: {part.Trim()} is not one.");
                    if (yesNo && d != 0 && d != 1) throw new ArgumentException($"'{v.Key}' is a yes / no: give true or false, not {part.Trim()}.");
                }
            }
        }

        private SimulationConfig Model => model ?? throw new InvalidOperationException("No model is loaded: send a load request first.");

        // ── the request ──────────────────────────────────────────────────────

        private sealed class Request
        {
            public readonly List<List<KeyValuePair<string, string>>> Points = new List<List<KeyValuePair<string, string>>>();
            public readonly List<string> Names;
            public readonly List<KeyValuePair<string, string>> Metrics = new List<KeyValuePair<string, string>>();
            public readonly int Replications, Seed, Threads;
            public readonly double Horizon, Warmup, Confidence;

            public Request(Dictionary<string, object> r)
            {
                foreach (object p in r.TryGetValue("points", out object ps) && ps is List<object> list ? list : new List<object>())
                    Points.Add((p as Dictionary<string, object> ?? throw new ArgumentException("A point is an object {path: value}."))
                               .Select(v => new KeyValuePair<string, string>(v.Key, Level(v.Key, v.Value))).ToList());
                if (r.TryGetValue("metrics", out object ms) && ms is Dictionary<string, object> named)
                    foreach (var m in named) Metrics.Add(new KeyValuePair<string, string>(m.Key, m.Value as string ?? throw new ArgumentException($"Metric '{m.Key}': its path is a text.")));
                Names = r.TryGetValue("names", out object ns) && ns is List<object> given ? given.Select(n => n as string ?? "").ToList() : new List<string>();
                Replications = (int)r.GetDouble("replications", 1);
                double seed = r.GetDouble("seed", 1);
                if (!(seed >= int.MinValue && seed + Replications - 1 <= int.MaxValue))   // cut to the limit they would all be the same run
                    throw new ArgumentException($"seed: the seeds of the replications go from {int.MinValue} to {int.MaxValue}.");
                Seed = (int)seed;
                Threads = (int)r.GetDouble("threads", 0);
                Horizon = r.GetDouble("horizon", -1);
                Warmup = r.GetDouble("warmup", -1);
                Confidence = r.GetDouble("confidence", 0.95);
                if (Replications < 1) throw new ArgumentException("replications: at least 1.");
            }

            // a value as a study writes its levels
            private static string Level(string path, object v)
            {
                switch (v)
                {
                    case null: throw new ArgumentException($"'{path}': no value.");
                    case bool b: return b ? "true" : "false";
                    case string s: return s;
                    case List<object> l: return string.Join(",", l.Select(x => Level(path, x)));
                    case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                    default: return Convert.ToString(v, CultureInfo.InvariantCulture);
                }
            }
        }

        private static void RefuseTooMany(Request ask)
        {
            long runs = (long)ask.Points.Count * ask.Replications;
            if (runs > StudyLimits.DefaultMaxRuns)
                throw new ArgumentException($"{runs} runs ({ask.Points.Count} points x {ask.Replications} replications) are more than the {StudyLimits.DefaultMaxRuns} " +
                                            "of one request: send them in parts.");
        }

        private static string Text(Dictionary<string, object> o, string key) => o.TryGetValue(key, out object v) ? v as string : null;
    }
}
