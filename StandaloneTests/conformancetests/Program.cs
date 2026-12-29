// Conformance of everything a model can hold and report, driven by the registries — never by hand-kept lists: every
// configuration key of every element type, team, downtime, reaction, list and the transport network has a decided
// parameter kind, is accepted as a study factor when its kind says so and refused naming why when structural, and every
// inspector field of a Library entry has a tooltip; every statistic name of ResultMetrics is in the vocabulary, is
// produced by a reference model, resolves as a study metric and a KPI display path, appears in the full-detail answer and
// survives the result-set export. A failure names the offender. Known offenders are listed, with their reason, in
// known-exceptions.txt (the backlog): an offender listed there is reported, not failed; an entry that no longer fails is
// a failure (remove it). The runner's side (same values out of process, the prebuilt runner's engine) is runnertests'.
// Run: dotnet run  (from StandaloneTests/conformancetests)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;
    static readonly Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.Ordinal);
    static readonly HashSet<string> knownSeen = new HashSet<string>(StringComparer.Ordinal);
    static readonly List<string> knownHit = new List<string>();

    static int Main(string[] args)
    {
        LoadKnown();
        Run("Parameter kinds: every declared setting of every element type, team, downtime, reaction and the network is decided", TestKindsDecided);
        Run("Lists: every list setting is a factor scope or structural", TestListKeys);
        Run("Factors: every catalog key of every reference model is a study factor at its current value; structural keys are refused naming why", TestFactors);
        Run("Tooltips: every inspector field of a Library entry (element or tool) has a tooltip", TestTooltips);
        Run("Statistics: every name of ResultMetrics is in the vocabulary", TestStatisticsInVocabulary);
        Run("Statistics: every one is produced by a reference model, resolves as a study metric and a KPI path, is in the full answer and the export", TestStatisticsEndToEnd);
        Run("Experiment records: every reference model's records resolve; every catalog key is a possible lever, a structural one is refused naming why; every data table is its own data set", TestExperimentRecords);
        foreach (var k in known.Keys.Where(k => !knownSeen.Contains(k)))
        { failed++; Console.WriteLine($"  FAIL: stale known exception (it no longer fails: remove it from known-exceptions.txt): {k}"); }
        Console.WriteLine();
        if (knownHit.Count > 0)
        {
            Console.WriteLine($"{knownHit.Count} known exception(s) (known-exceptions.txt, the backlog){(args.Contains("--list") ? ":" : "; --list shows them")}");
            if (args.Contains("--list")) foreach (string k in knownHit) Console.WriteLine("  " + k);
        }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception e) { failed++; Console.WriteLine("  FAIL (exception): " + e); }
    }

    /// <summary>A check of one offender: passes, or fails naming it — unless known-exceptions.txt lists it.</summary>
    static void Check(bool ok, string check, string offender, string why)
    {
        string key = check + " | " + offender;
        if (known.ContainsKey(key))
        {
            // still failing: reported, not failed; passing everywhere it is checked: never seen, so the stale entry fails
            // at the end
            if (!ok) { knownSeen.Add(key); knownHit.Add(key); }
            return;
        }
        if (ok) passed++;
        else { failed++; Console.WriteLine($"  FAIL [{check}] {offender}: {why}"); }
    }

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "CLAUDE.md"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Repository root (CLAUDE.md) not found.");
    }

    // known-exceptions.txt: '<check> | <offender> | <reason>' per line, '#' comments
    static void LoadKnown()
    {
        string file = Path.Combine(RepoRoot(), "StandaloneTests", "conformancetests", "known-exceptions.txt");
        if (!File.Exists(file)) return;
        foreach (string raw in File.ReadAllLines(file))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var parts = line.Split('|').Select(p => p.Trim()).ToArray();
            if (parts.Length < 3 || parts[2].Length == 0) { failed++; Console.WriteLine($"  FAIL: known-exceptions.txt: '{line}' is not '<check> | <offender> | <reason>'."); continue; }
            known[parts[0] + " | " + parts[1]] = parts[2];
        }
    }

    // ── keys ─────────────────────────────────────────────────────────────

    static void TestKindsDecided()
    {
        var types = ElementSettings.TypeNames.Select(n => (n, ElementSettings.TypeFor(n)))
            .Concat(new[] { ("team", typeof(ResourceTeamConfig)), ("downtime", typeof(DowntimeSettings)), ("reaction", typeof(ReactionSettings)) });
        foreach (var (name, type) in types)
        {
            var open = ParameterSchema.Undecided(type);
            Check(open.Count == 0, "kind", name, "undecided settings (declare their role): " + string.Join(", ", open));
        }
        // the network's keys, on a model that has every kind of owner (the network, a node, a track, a zone, a class of tracks)
        var model = new SimulationConfig { Network = new NetworkConfig() };
        model.Network.Nodes.Add(NetworkNodeConfig.Of("a", 0, 0, 0));
        model.Network.Nodes.Add(NetworkNodeConfig.Of("b", 1, 0, 0));
        model.Network.Tracks.Add(NetworkTrackConfig.Of("a", "b", -1, true, SimuLean.Transport.TrackType.TravelPath));
        model.Network.Zones.Add(NetworkZoneConfig.Of("z", 1, "a", "b"));
        model.Network.Profiles.Add(NetworkProfileConfig.Of("slow", 1));
        var undecided = ModelParameterCatalog.Undecided(model);
        Check(undecided.Count == 0, "kind", "network", "undecided keys: " + string.Join(", ", undecided));
        // every public member of the network records is a key the network scope knows (a new field must be decided there)
        foreach (var (owner, t, keys) in new[] { ("network", typeof(NetworkConfig), ModelParameterCatalog.ForNetwork(model).Select(p => p.Key)),
                                                 ("node", typeof(NetworkNodeConfig), ModelParameterCatalog.ForNetwork(model, "a").Select(p => p.Key).Concat(new[] { "x", "y", "z", "id" })),
                                                 ("track", typeof(NetworkTrackConfig), ModelParameterCatalog.ForNetwork(model, "a-b").Select(p => p.Key).Concat(new[] { "from", "to", "profile" })),
                                                 ("zone", typeof(NetworkZoneConfig), ModelParameterCatalog.ForNetwork(model, "z").Select(p => p.Key).Concat(new[] { "id", "nodes" })),
                                                 ("profile", typeof(NetworkProfileConfig), ModelParameterCatalog.ForNetwork(model, "slow").Select(p => p.Key).Concat(new[] { "id" })) })
        {
            var known = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase) { "nodes", "tracks", "zones", "profiles" };
            foreach (string m in t.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name)
                                  .Concat(t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite).Select(p => p.Name)))
                Check(known.Contains(m), "kind", $"{owner}.{m}", "a member of the network records the network scope does not decide (ModelParameterCatalog.NetworkBag)");
        }
    }

    static void TestListKeys()
    {
        // every list setting is a factor of the list scope or structural (its id, name and fields)
        var known = new HashSet<string>(new[] { nameof(ListConfig.Id), nameof(ListConfig.Name), nameof(ListConfig.Fields),
                                                nameof(ListConfig.DefaultOrderBy), nameof(ListConfig.DefaultDescending) });
        var model = new SimulationConfig();
        model.Lists.Add(new ListConfig { Id = "l", Name = "l" });
        var keys = ModelParameterCatalog.ForList(model, "l").Select(p => p.Key).ToList();
        Check(keys.Contains("orderBy") && keys.Contains("descending"), "factor-scope", "list", "a list's default order is a factor (list:L.orderBy, list:L.descending)");
        foreach (var p in typeof(ListConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
            Check(known.Contains(p.Name), "factor-scope", "list." + p.Name, "a list setting the list scope does not decide (ModelParameterCatalog.ListBag)");
    }

    static void TestFactors()
    {
        foreach (var (name, model) in ReferenceModels.All())
        {
            var owners = new List<(ParameterScope scope, string owner, string prefix)>();
            owners.AddRange(model.Elements.Select(e => (ParameterScope.Element, e.Name, "")));
            owners.AddRange(model.ResourceTeams.Select(t => (ParameterScope.Team, t.Name ?? t.Id, "team:")));
            owners.AddRange(model.Downtimes.Select(d => (ParameterScope.Downtime, d.Id, "downtime:")));
            owners.AddRange(model.Reactions.Select(r => (ParameterScope.Reaction, r.Id, "reaction:")));
            owners.AddRange(ModelParameterCatalog.NetworkOwners(model).Select(o => (ParameterScope.Network, o, "network:")));
            foreach (var (scope, owner, prefix) in owners)
            {
                foreach (var p in ModelParameterCatalog.For(model, scope, owner))
                {
                    string path = prefix + owner + "." + p.Key;
                    string level = p.IsText ? p.CurrentText : p.CurrentText.Contains(",") ? "[" + p.CurrentText + "]" : p.CurrentText;
                    if (p.IsText && level.Length == 0) continue;   // an unset text setting: nothing to apply as its current value
                    string problem;
                    try { problem = new Study(model).Factor(path, level).Validate(); }
                    catch (Exception e) { problem = e.Message; }
                    Check(problem == null, "factor", $"{name}/{path}", $"a catalog key refused as a factor at its current value '{level}': {problem}");
                }
                if (scope != ParameterScope.Element) continue;
                var element = model.Elements.Find(e => e.Name == owner);
                foreach (var (key, _) in element.Values())
                {
                    if (!ModelParameterCatalog.IsStructural(element, key) || key.Contains("[")) continue;
                    string problem = new Study(model).Factor(owner + "." + key, "x").Validate();
                    Check(problem != null && problem.Contains("is structural"), "structural", $"{element.Type}.{key}",
                          "a structural key is not refused naming why: " + (problem ?? "accepted"));
                }
            }
        }
    }

    // every catalog key a study accepts as a factor can be a lever of the runtime interface: a number with a range around
    // its value (the catalog's bounds when it has them), a choice with its options, a declared text with its value as the
    // option; a structural key is refused naming why; every data table accepts itself as a data set (data:T.from=T)
    static void TestExperimentRecords()
    {
        string Num(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (name, model) in ReferenceModels.All())
        {
            var own = ExperimentCheck.Of(model);
            Check(own.Ok && ExperimentCheck.BuildProblems(model, own).Count == 0, "experiment", name,
                  "the model's own experiment records do not resolve: " + string.Join("; ", own.Errors.Concat(ExperimentCheck.BuildProblems(model, own))));
            var owners = new List<(ParameterScope scope, string owner, string prefix)>();
            owners.AddRange(model.Elements.Select(e => (ParameterScope.Element, e.Name, "")));
            owners.AddRange(model.ResourceTeams.Select(t => (ParameterScope.Team, t.Name ?? t.Id, "team:")));
            owners.AddRange(model.Downtimes.Select(d => (ParameterScope.Downtime, d.Id, "downtime:")));
            owners.AddRange(model.Reactions.Select(r => (ParameterScope.Reaction, r.Id, "reaction:")));
            owners.AddRange(ModelParameterCatalog.NetworkOwners(model).Select(o => (ParameterScope.Network, o, "network:")));
            var records = new List<(string path, string record)>();
            foreach (var (scope, owner, prefix) in owners)
                foreach (var p in ModelParameterCatalog.For(model, scope, owner))
                {
                    string path = prefix + owner + "." + p.Key;
                    if (p.Length > 1) continue;                               // a lever sets one value: an array is a study's
                    if (p.IsNumber)
                    {
                        double v = p.Current, lo = p.Min < p.Max ? p.Min : v - 1, hi = p.Min < p.Max ? p.Max : v + 1;
                        if (p.Kind == VariableKind.Integer) { lo = Math.Max(0, Math.Floor(Math.Min(lo, v))); hi = Math.Ceiling(Math.Max(hi, v)); if (hi <= lo) hi = lo + 1; }
                        records.Add((path, $"{path}: min={Num(lo)} max={Num(hi)}"));
                    }
                    else if (p.Kind == VariableKind.Binary || p.Kind == VariableKind.Choice && p.Options.Count > 0) records.Add((path, path + ":"));
                    // a free text (an expression, an order): its value as the one option; an unset one has nothing to offer
                    else if (p.IsText && p.CurrentText.Length > 0 && p.CurrentText.IndexOfAny(new[] { '"', '|' }) < 0)
                        records.Add((path, $"{path}: options=\"{p.CurrentText}\""));
                }
            foreach (var t in model.Tables) records.Add(("data:" + t.Name + ".from", $"data:{t.Name}.from: options=\"{t.Name}\""));
            // each key alone: the model's own levers would claim their paths, and its own scenarios (checked above, with
            // them) would be checked again at every key — most of this suite's time
            var c = model.Clone();
            c.Scenarios.Clear();
            foreach (var (path, record) in records)
            {
                c.Levers.Clear();
                c.Levers.Add(record);
                var lever = ExperimentCheck.Of(c).Levers[0];
                Check(lever.Ok, "lever", $"{name}/{path}", $"a catalog key refused as a lever ({record}): {string.Join("; ", lever.Errors)}");
            }
            foreach (var element in model.Elements)
                foreach (var (key, _) in element.Values())
                {
                    if (!ModelParameterCatalog.IsStructural(element, key) || key.Contains("[")) continue;
                    c.Levers.Clear();
                    c.Levers.Add($"{element.Name}.{key}: options=x|y");
                    var lever = ExperimentCheck.Of(c).Levers[0];
                    Check(!lever.Ok && lever.Errors.Any(e => e.Contains("is structural")), "structural lever", $"{element.Type}.{key}",
                          "a structural key is not refused as a lever naming why: " + (lever.Ok ? "accepted" : string.Join("; ", lever.Errors)));
                }
        }
    }

    // the inspector fields of every Library entry: the classes marked [SimuLeanElement] / [SimuLeanTool] (the registries of
    // the SimuLean window), read from their sources (this suite has no Unity)
    static void TestTooltips()
    {
        string root = Path.Combine(RepoRoot(), "Assets");
        var field = new Regex(@"^\s*(?:\[[^\]]*\]\s*)*(?:public|\[SerializeField\]\s*(?:private|protected|internal))\s+(?!static\b|const\b|override\b|abstract\b|virtual\b|event\b|class\b|enum\b|struct\b|interface\b|readonly\b|partial\b|sealed\b|delegate\b)([\w<>\[\],\.\? ]+?)\s+(\w+)\s*(=[^>]|;)");
        foreach (string file in Directory.GetFiles(Path.Combine(root, "SimuLean.Unity"), "*.cs", SearchOption.AllDirectories)
                                         .Concat(Directory.GetFiles(Path.Combine(root, "SimuLean.Experimentation"), "*.cs", SearchOption.AllDirectories))
                                         .Concat(Directory.GetFiles(Path.Combine(root, "SimuLean.Optimization"), "*.cs", SearchOption.AllDirectories)))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "Editor" + Path.DirectorySeparatorChar)) continue;
            var lines = File.ReadAllLines(file);
            string text = string.Join("\n", lines);
            if (!text.Contains("[SimuLeanElement(") && !text.Contains("[SimuLean.Unity.SimuLeanElement(") && !text.Contains("SimuLeanTool(")) continue;
            int depth = 0, classDepth = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                // only the members of the Library class itself (its depth), not of nested helpers or methods
                if (classDepth < 0 && Regex.IsMatch(trimmed, @"\bclass\s+\w+\s*:\s*") && Window(lines, i).Contains("SimuLean")) classDepth = depth + 1;
                var m = depth == classDepth ? field.Match(line) : Match.Empty;
                depth += line.Count(c => c == '{') - line.Count(c => c == '}');
                if (!m.Success || line.Contains("=>") || line.Contains("(") && !line.Contains("Tooltip(") && line.IndexOf('(') < line.IndexOf(m.Groups[2].Value, StringComparison.Ordinal)) continue;
                string attributes = Attributes(lines, i);
                if (Regex.IsMatch(attributes, @"HideInInspector|NonSerialized|SerializeReference\b")) continue;
                string name = Path.GetFileNameWithoutExtension(file) + "." + m.Groups[2].Value;
                Check(attributes.Contains("Tooltip(") || attributes.Contains("SimuLeanHelp("), "tooltip", name, "an inspector field without a [Tooltip] (what it does, its unit, its default)");
            }
        }
    }

    // the attribute block of a member: its own line and the attribute / continuation lines above it
    static string Attributes(string[] lines, int i)
    {
        var block = new List<string> { lines[i] };
        for (int k = i - 1; k >= 0; k--)
        {
            string t = lines[k].Trim();
            if (t.StartsWith("[") || t.StartsWith("\"") || t.EndsWith("+") || t.EndsWith(")]") || t.EndsWith("\",") || t.StartsWith("//")) block.Add(t);
            else break;
        }
        return string.Join("\n", block);
    }

    static string Window(string[] lines, int i) => string.Join("\n", lines.Skip(Math.Max(0, i - 6)).Take(7));

    // ── statistics ───────────────────────────────────────────────────────

    static void TestStatisticsInVocabulary()
    {
        var section = SimuLean.Data.MiniJson.Serialize(Vocabulary.Statistics());
        foreach (string s in Vocabulary.DeclaredStatistics())
            Check(section.Contains("\"" + s + "\""), "vocabulary", s, "a statistic of ResultMetrics missing from simulean_vocabulary section=statistics");
    }

    static readonly ResultScope[] MetricScopes = { ResultScope.Model, ResultScope.Element, ResultScope.Team, ResultScope.List, ResultScope.Downtime, ResultScope.Traffic, ResultScope.Reaction };

    static void TestStatisticsEndToEnd()
    {
        var produced = new HashSet<string>(StringComparer.Ordinal);
        var checkedPath = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, model) in ReferenceModels.All())
        {
            // a study keeps the walk grids' footfall with its runs' detail only: asked for where there is a grid
            var study = new Study(model) { Threads = 1, RecordTimeline = model.WalkGrids.Count > 0 };
            ResultSet set;
            try { set = study.Run(); }
            catch (Exception e) { Check(false, "run", name, e.Message); continue; }
            var run = set.Runs.FirstOrDefault(r => r.Error == null && r.Results != null);
            if (run == null) { Check(false, "run", name, "no run with results: " + set.Runs.FirstOrDefault()?.Error); continue; }
            var results = run.Results;
            var built = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            built.BuildModel(model);
            var answer = StudySpec.Answer(set, true, new List<string>(), null, model);
            var scenario = (Dictionary<string, object>)((List<object>)answer["scenarios"])[0];
            var exported = ResultSetJson.FromJson(ResultSetJson.ToJson(set)).Runs[0].Results;
            foreach (ResultScope scope in Enum.GetValues(typeof(ResultScope)))
                foreach (var o in results.Of(scope))
                    foreach (var kv in o.Metrics)
                    {
                        string stat = kv.Key;
                        if (ResultMetrics.IsTally(stat)) produced.Add(stat.Substring(stat.LastIndexOf(':') + 1));   // a tally's statistic
                        if (ResultMetrics.IsZone(stat)) produced.Add(stat.Substring(stat.LastIndexOf(':') + 1));    // a traffic zone's
                        if (ResultMetrics.IsState(stat) || ResultMetrics.IsField(stat) || stat.StartsWith(ResultMetrics.KpiPrefix, StringComparison.Ordinal)) continue;
                        if (!ResultMetrics.IsTally(stat)) produced.Add(stat);
                        // once per scope and statistic (a tally's by its full name, each split value apart): the paths
                        // resolve, the full answer and the export carry it
                        if (!checkedPath.Add(scope + "/" + stat)) continue;
                        Check(exported.Find(scope, o.Id)?.TryGet(stat, out _) ?? exported.Find(scope, o.Name)?.TryGet(stat, out _) ?? false,
                              "export", $"{scope.ToString().ToLowerInvariant()}.{stat}", $"{name}: lost by the result-set export (ResultSetJson)");
                        string path = PathOf(scope, o, stat);
                        if (path != null)
                        {
                            string problem;
                            try { problem = MetricCatalog.Problem(Study.MetricOf("m", path), results, built); }
                            catch (Exception e) { problem = e.Message; }
                            Check(problem == null, "metric", $"{scope.ToString().ToLowerInvariant()}.{stat}", $"{name}: '{path}' is not a study metric: {problem}");
                            string kpi = SimuLean.Results.Live.KpiDisplayCheck.Problem(path, built);
                            Check(kpi == null, "kpi", $"{scope.ToString().ToLowerInvariant()}.{stat}", $"{name}: '{path}' is not a KPI display path: {kpi}");
                        }
                        Check(InFullAnswer(scenario, scope, o, stat), "full-answer", $"{scope.ToString().ToLowerInvariant()}.{stat}",
                              $"{name}: missing from the detail=full answer ({o.Name})");
                    }
            CheckPortPaths(name, results, built);
            // the tracks' traffic is a table of its own (one row per track), not a metric of an object
            if (results.Segments.Count > 0)
            {
                if (results.Segments.Any(x => x.Traversals > 0)) produced.Add(ResultMetrics.Traversals);
                if (results.Segments.Any(x => x.OccupancyAvg > 0)) produced.Add(ResultMetrics.OccupancyAvg);
                Check(exported.Segments.Count == results.Segments.Count
                      && exported.Segments.Sum(x => x.Traversals) == results.Segments.Sum(x => x.Traversals),
                      "export", "segments", $"{name}: the tracks' traffic lost by the result-set export (ResultSetJson)");
                Check(results.ToSegmentsTable().Rows.Count == results.Segments.Count, "export", "segments", $"{name}: the segments table");
            }
            // the walk grids' footfall: a table of its own too (a row per grid, walker and footfall cell walked)
            if (results.Footfall.Count > 0)
            {
                produced.Add(ResultMetrics.Passes);
                if (results.Footfall.Any(x => x.OccupancyAvg > 0)) produced.Add(ResultMetrics.OccupancyAvg);
                Check(exported.Footfall.Count == results.Footfall.Count
                      && exported.Footfall.Sum(x => x.Passes) == results.Footfall.Sum(x => x.Passes)
                      && Math.Abs(exported.Footfall.Sum(x => x.OccupancyAvg) - results.Footfall.Sum(x => x.OccupancyAvg)) < 1e-9,
                      "export", "footfall", $"{name}: the walk grids' footfall lost by the result-set export (ResultSetJson)");
                Check(results.ToFootfallTable().Rows.Count == results.Footfall.Count, "export", "footfall", $"{name}: the footfall table");
            }
        }
        foreach (string s in Vocabulary.DeclaredStatistics())
            Check(produced.Contains(s), "exercised", s, "no reference model produces it: add one (ReferenceModels) that exercises it");
    }

    // every named port's statistics by its path name Owner.Port (whatever the port element calls itself): a study metric
    // reading the port object's value, a KPI display path and a stat() name
    static void CheckPortPaths(string model, RunResults results, HeadlessModelFactory built)
    {
        foreach (var owner in results.Of(ResultScope.Element).Where(o => string.IsNullOrEmpty(o.Group)).ToList())
            foreach (string port in results.PortNames(owner))
            {
                var o = results.FindPort(port);
                Check(o != null, "port", port, $"{model}: the results do not find the port by its path name");
                if (o == null) continue;
                var element = built.Clock.Context.FindElement(port);
                Check(element != null, "port", port, $"{model}: stat() / content() do not find the port by its path name");
                foreach (var kv in o.Metrics)
                {
                    string stat = kv.Key, path = port + "." + stat;
                    if (ResultMetrics.IsTally(stat) || stat.StartsWith(ResultMetrics.KpiPrefix, StringComparison.Ordinal)) continue;
                    var metric = Study.MetricOf("m", path);
                    string problem;
                    double read = double.NaN;
                    try { problem = MetricCatalog.Problem(metric, results, built); if (problem == null) read = MetricCatalog.Read(metric, results, built); }
                    catch (Exception e) { problem = e.Message; }
                    Check(problem == null && (read == kv.Value || (double.IsNaN(read) && double.IsNaN(kv.Value))), "port-metric", $"port.{stat}",
                          $"{model}: '{path}' is not a study metric reading the port's value: {problem ?? read + " != " + kv.Value}");
                    string kpi = SimuLean.Results.Live.KpiDisplayCheck.Problem(path, built);
                    Check(kpi == null, "port-kpi", $"port.{stat}", $"{model}: '{path}' is not a KPI display path: {kpi}");
                    if (element != null && !ResultMetrics.IsState(stat))
                        Check(ElementMetrics.IsKnown(element, stat), "port-stat", $"port.{stat}", $"{model}: stat('{port}', '{stat}') is refused");
                }
            }
    }

    static string PathOf(ResultScope scope, ResultObject o, string stat)
    {
        switch (scope)
        {
            case ResultScope.Model: return "model." + stat;
            case ResultScope.Element: return o.Name + "." + stat;
            case ResultScope.Team: return "team:" + o.Name + "." + stat;
            case ResultScope.List: return "list:" + o.Name + "." + stat;
            case ResultScope.Downtime: return "downtime:" + o.Name + "." + stat;
            case ResultScope.Reaction: return "reaction:" + o.Name + "." + stat;
            case ResultScope.Traffic: return "traffic." + stat;
            default: return null;   // a member, a slot: read through their team / element, not a study metric
        }
    }

    // the detail=full answer gives: the model block whole; an element its type's KPIs, its own statistics and its item
    // statistics (tallies) — the common ones a type leaves out are left out by design: a sink's utilisation; a member, a
    // team, a list and the traffic
    static bool InFullAnswer(Dictionary<string, object> scenario, ResultScope scope, ResultObject o, string stat)
    {
        bool Has(object block) => block is Dictionary<string, object> d && d.ContainsKey(stat);
        object Named(string key, Func<Dictionary<string, object>, bool> which)
            => (scenario.TryGetValue(key, out object list) ? list as List<object> : null)?.Cast<Dictionary<string, object>>().FirstOrDefault(which)?["stats"];
        switch (scope)
        {
            case ResultScope.Model: return Has(scenario.TryGetValue("model", out object m) ? m : null);
            case ResultScope.Element:
                if (ResultMetrics.Element.Contains(stat) || ResultMetrics.TimeInSystem.Contains(stat) || ResultMetrics.QueueStay.Contains(stat)) return true;
                if (Has(Named("elements", d => (string)d["name"] == o.Name))) return true;
                // a split value past StudySpec.MaxTallySplits is counted under the element's tallySplitsLeftOut instead
                int open = stat.IndexOf('[');
                var element = (scenario.TryGetValue("elements", out object all) ? all as List<object> : null)?.Cast<Dictionary<string, object>>().FirstOrDefault(d => (string)d["name"] == o.Name);
                return ResultMetrics.IsTally(stat) && open > 0 && element != null && element.TryGetValue("tallySplitsLeftOut", out object left)
                       && ((Dictionary<string, object>)left).ContainsKey(stat.Substring(ResultMetrics.TallyPrefix.Length, open - ResultMetrics.TallyPrefix.Length));
            case ResultScope.Resource: return Has(Named("resources", d => (string)d["name"] == o.Name));
            case ResultScope.Team: return Has(Named("teams", d => (string)d["name"] == o.Name));
            case ResultScope.List: return Has(Named("lists", d => (string)d["name"] == o.Name));
            case ResultScope.Traffic: return Has(scenario.TryGetValue("traffic", out object t) ? t : null);
            default: return true;   // slots, downtimes and reactions are read as metrics (downtime:Id.stops), not in the answer's blocks
        }
    }
}
