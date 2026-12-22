using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Results.Live;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The runtime HUD through the MCP: <c>simulean_hud</c> reads and sets the scene's <see cref="SimHud"/> profile — preset,
    /// model kind, panels, pins, theme, state dots, the bottleneck mark — and the clock's KPI display records, and answers
    /// what the HUD will show: its panels, the tiles, and the pins or records that do not resolve. Undoable as one step.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_hud", "The scene's runtime HUD. No argument = what it shows: preset, model kind (auto: read from " +
                                    "the model in Play), panels on / off, pinned KPIs and elements, theme, state dots, the bottleneck " +
                                    "mark, the clock's KPI display records and the problems (a pin or a record naming what the model " +
                                    "does not have); in Play also live: each KPI tile's current value, text, target and status " +
                                    "(Good, Warn, Bad). preset (Standard, Minimal, Analyst, Presentation), kind (Auto, Basic, Manufacturing, " +
                                    "Logistics, Service), panels 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, " +
                                    "legend, charts, names, connections), pins 'oee;Exit.output' (the KPI strip's tiles, in that order; 'element:Name' pins " +
                                    "an element), display 'oee: label=OEE format=P1 target=0.85;…' (the KPI display records, replaced; " +
                                    "append=true adds), theme (Dark, Light), badges (None, Stations, All), bottleneck (Auto, On, Off); " +
                                    "levers 'path: label=… min=… max=…;…' (the parameters the runtime interface lets its user change), " +
                                    "scenarios (a JSON array of the study's scenario objects plus title, description, base), replications " +
                                    "(a comparison's starting replications) — the answer checks each lever and scenario against the model " +
                                    "and counts the comparison's runs. Undoable as one step.", Tags = new[] { Tag })]
        public static object Hud(
            [CliArg("preset", "Standard, Minimal, Analyst or Presentation (sets the panels and the rows; pins, theme and what is drawn over the model are kept).")] string preset = "",
            [CliArg("kind", "The model kind the panels are laid out for: Auto (from the model), Basic, Manufacturing, Logistics, Service.")] string kind = "",
            [CliArg("panels", "Panels on / off: 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections).")] string panels = "",
            [CliArg("pins", "KPI names or metric paths the KPI strip shows, in that order ('oee;Exit.output'; none = chosen automatically); 'element:Name' pins an element; '-' clears.")] string pins = "",
            [CliArg("display", "KPI display records 'name: key=value …' separated by ';' (replace the clock's list; with append=true, add).")] string display = "",
            [CliArg("append", "With display, levers or scenarios: add the records instead of replacing the list (a lever of the same path, a scenario of the same name is replaced).")] bool append = false,
            [CliArg("theme", "Dark or Light.")] string theme = "",
            [CliArg("badges", "State dots over the model: None, Stations or All.")] string badges = "",
            [CliArg("bottleneck", "Mark the likely bottleneck: Auto (Manufacturing models), On, Off.")] string bottleneck = "",
            [CliArg("levers", "Lever records separated by ';': 'path: label=\"…\" unit=… min=… max=… step=… group=…' (a number), " +
                              "'path: options=a|b' (a choice), 'data:Table.from: options=Table|Table_B' (a data set), 'data:Table: load=true' " +
                              "(a table the user may replace); path = a study factor path. Replaces the list (append=true adds); '-' clears.")] string levers = "",
            [CliArg("scenarios", "The model's named scenarios, a JSON array: [{\"name\": \"winter\", \"title\": \"Winter peak\", " +
                                 "\"description\": \"one line\", \"base\": false, \"data:Arrivals.from\": \"Arrivals_Winter\", \"team:Nurses.members\": 9}] " +
                                 "(every other key a factor path and its value, as simulean_run_headless scenarios). Replaces the list (append=true adds or replaces by name); '-' clears.")] string scenarios = "",
            [CliArg("replications", "Replications a comparison of scenarios starts with (0 = 10, at most 100; -1 = unchanged).")] int replications = -1)
            => AgentReply.Of(() => HudOf(preset, kind, panels, pins, display, append, theme, badges, bottleneck, levers, scenarios, replications));

        private static T EnumArg<T>(string arg, string value) where T : struct
        {
            if (Enum.TryParse(value.Trim(), true, out T v) && Enum.IsDefined(typeof(T), v)) return v;
            throw new ArgumentException($"{arg}: '{value}' is not one of {string.Join(", ", Enum.GetNames(typeof(T)))}.");
        }

        private static object HudOf(string preset, string kind, string panels, string pins, string display, bool append,
                                    string theme, string badges, string bottleneck, string levers = "", string scenarios = "",
                                    int replications = -1)
        {
            var scene = SceneManager.GetActiveScene();
            var hud = UnityCompat.FindInScene<SimHud>(scene)
                      ?? throw new ArgumentException("The scene has no runtime HUD: Tools ▸ SimuLean ▸ Set Up Scene adds it with the clock.");
            var clock = hud.simClock != null ? hud.simClock : UnityCompat.FindInScene<UnitySimClock>(scene);
            bool change = new[] { preset, kind, panels, pins, display, theme, badges, bottleneck, levers, scenarios }.Any(a => !string.IsNullOrWhiteSpace(a))
                          || replications >= 0;
            bool experiment = !string.IsNullOrWhiteSpace(levers) || !string.IsNullOrWhiteSpace(scenarios) || replications >= 0;
            if (experiment && clock == null) throw new ArgumentException("levers / scenarios / replications: the scene has no simulation clock to keep them on.");
            // every record is read before anything changes: a malformed one fails naming it, and nothing is set
            List<string> leverRecords = string.IsNullOrWhiteSpace(levers) || levers.Trim() == "-" ? null : SplitRecords(levers);
            if (leverRecords != null) SimuLean.Optimization.LeverRecord.ParseAll(leverRecords);
            List<ScenarioRecord> scenarioRecords = string.IsNullOrWhiteSpace(scenarios) || scenarios.Trim() == "-" ? null : ScenarioRecordsOf(scenarios);
            if (replications > SimuLean.Optimization.ExperimentCheck.MaxReplications)
                throw new ArgumentException($"replications: at most {SimuLean.Optimization.ExperimentCheck.MaxReplications} (0 = {SimuLean.Serialization.ScenarioConfig.DefaultReplications}).");
            if (change)
            {
                Undo.RecordObjects(clock != null ? new Object[] { hud, clock } : new Object[] { hud }, "SimuLean HUD");
                var p = hud.profile;
                if (!string.IsNullOrWhiteSpace(preset)) p.Apply(EnumArg<HudPreset>("preset", preset));
                if (!string.IsNullOrWhiteSpace(kind)) p.kind = EnumArg<HudKind>("kind", kind);
                if (!string.IsNullOrWhiteSpace(theme)) p.theme = EnumArg<HudTheme>("theme", theme);
                if (!string.IsNullOrWhiteSpace(badges)) p.badges = EnumArg<HudBadges>("badges", badges);
                if (!string.IsNullOrWhiteSpace(bottleneck)) p.bottleneck = EnumArg<HudBottleneck>("bottleneck", bottleneck);
                foreach (string part in (panels ?? "").Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    int eq = part.IndexOf('=');
                    if (eq <= 0) throw new ArgumentException($"panels: '{part}' is not panel=on|off.");
                    string panel = part.Substring(0, eq).Trim(), v = part.Substring(eq + 1).Trim().ToLowerInvariant();
                    bool on = v == "on" || v == "true" || v == "1";
                    if (!on && v != "off" && v != "false" && v != "0") throw new ArgumentException($"panels: '{part}': on or off.");
                    SetPanel(p, panel, on);
                }
                if (!string.IsNullOrWhiteSpace(pins))
                {
                    p.pinnedKpis.Clear(); p.pinnedElements.Clear();
                    if (pins.Trim() != "-")
                        foreach (string pin in pins.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                            if (pin.StartsWith("element:", StringComparison.OrdinalIgnoreCase)) p.pinnedElements.Add(pin.Substring(8).Trim());
                            else p.pinnedKpis.Add(pin);
                }
                if (!string.IsNullOrWhiteSpace(display))
                {
                    if (clock == null) throw new ArgumentException("display: the scene has no simulation clock to keep the records on.");
                    var records = display.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    KpiDisplay.ParseAll(records);   // a malformed record fails here, naming it
                    if (!append) clock.KpiDisplay.Clear();
                    clock.KpiDisplay.AddRange(records);
                    EditorUtility.SetDirty(clock);
                }
                if (!string.IsNullOrWhiteSpace(levers))
                {
                    if (leverRecords == null || !append) clock.Levers.Clear();
                    if (leverRecords != null)
                    {
                        if (append) clock.Levers.RemoveAll(r => leverRecords.Any(n => SameLeverPath(n, r)));   // a lever of the same path is replaced
                        clock.Levers.AddRange(leverRecords);
                    }
                    EditorUtility.SetDirty(clock);
                }
                if (!string.IsNullOrWhiteSpace(scenarios))
                {
                    if (scenarioRecords == null || !append) clock.Scenarios.Clear();
                    if (scenarioRecords != null)
                        foreach (var r in scenarioRecords)
                        {
                            int i = clock.Scenarios.FindIndex(x => x != null && x.name == r.name);
                            if (i >= 0) clock.Scenarios[i] = r; else clock.Scenarios.Add(r);
                        }
                    EditorUtility.SetDirty(clock);
                }
                if (replications >= 0) { clock.ExperimentReplications = replications; EditorUtility.SetDirty(clock); }
                EditorUtility.SetDirty(hud);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            return Describe(hud, clock);
        }

        // records separated by ';' outside double quotes (a label may hold one)
        internal static List<string> SplitRecords(string text)
        {
            var list = new List<string>();
            var sb = new System.Text.StringBuilder();
            bool quoted = false;
            foreach (char ch in text ?? "")
            {
                if (ch == '"') quoted = !quoted;
                if (ch == ';' && !quoted)
                {
                    if (sb.ToString().Trim().Length > 0) list.Add(sb.ToString().Trim());
                    sb.Clear();
                    continue;
                }
                sb.Append(ch);
            }
            if (sb.ToString().Trim().Length > 0) list.Add(sb.ToString().Trim());
            return list;
        }

        private static bool SameLeverPath(string a, string b)
        {
            try { return SimuLean.Optimization.LeverRecord.Parse(a).Path == SimuLean.Optimization.LeverRecord.Parse(b).Path; }
            catch (FormatException) { return false; }
        }

        /// <summary>The scenario records of a JSON array (or an object by name): name, title, description, base, and every
        /// other key a factor path with its value (a number in the invariant culture).</summary>
        internal static List<ScenarioRecord> ScenarioRecordsOf(string json)
        {
            object parsed;
            try { parsed = SimuLean.Data.MiniJson.Parse(json.Trim()); }
            catch (FormatException e)
            {
                throw new ArgumentException("scenarios: not valid JSON (" + e.Message + "). Expected e.g. " +
                                            "[{\"name\": \"winter\", \"title\": \"Winter peak\", \"Buffer.capacity\": 2}].", e);
            }
            var items = new List<(string key, Dictionary<string, object> o)>();
            if (parsed is List<object> array)
                foreach (var item in array)
                    items.Add((null, item as Dictionary<string, object>
                                     ?? throw new ArgumentException("scenarios: each item is an object (name, title, description, base and factor paths).")));
            else if (parsed is Dictionary<string, object> byName)
                foreach (var kv in byName)
                    items.Add((kv.Key, kv.Value as Dictionary<string, object> ?? throw new ArgumentException($"scenarios: '{kv.Key}' is not an object.")));
            else throw new ArgumentException("scenarios: a JSON array of objects.");
            var records = new List<ScenarioRecord>();
            foreach (var (key, o) in items)
            {
                var r = new ScenarioRecord { name = key ?? "" };
                if (o.TryGetValue("name", out object n)) r.name = n as string ?? throw new ArgumentException("scenarios: a name is a text.");
                foreach (var kv in o)
                {
                    string what = $"scenarios: '{r.name}': '{kv.Key}'";
                    switch (kv.Key)
                    {
                        case "name": break;
                        case "title": r.title = kv.Value as string ?? throw new ArgumentException(what + " is a text."); break;
                        case "description": r.description = kv.Value as string ?? throw new ArgumentException(what + " is a text."); break;
                        case "base": r.isBase = kv.Value is bool b ? b : throw new ArgumentException(what + " is true or false."); break;
                        case "replications":
                            throw new ArgumentException(what + ": a comparison runs every scenario the same number of times (give replications=).");
                        default: r.values.Add(kv.Key.Trim() + "=" + SimuLean.Optimization.StudyInputs.LevelText(kv.Value, what)); break;
                    }
                }
                if (string.IsNullOrWhiteSpace(r.name)) throw new ArgumentException($"scenarios: item {records.Count + 1} has no name.");
                if (records.Exists(x => x.name == r.name)) throw new ArgumentException($"scenarios: '{r.name}' is given twice.");
                records.Add(r);
            }
            return records;
        }

        /// <summary>The experiment records checked against <paramref name="config"/>: each lever (kind, base value, range or
        /// options, problems), each scenario (title, values, problems), the problems of the whole, and the comparison's size
        /// (counted before anything is enumerated).</summary>
        internal static Dictionary<string, object> ExperimentAnswer(SimuLean.Serialization.SimulationConfig config)
        {
            var report = SimuLean.Optimization.ExperimentCheck.Of(config);
            var answer = new Dictionary<string, object>
            {
                ["levers"] = report.Levers.Select(l => new Dictionary<string, object>
                {
                    ["path"] = l.Lever?.Path ?? l.Record, ["label"] = l.Lever?.Label, ["kind"] = l.Kind.ToString(), ["base"] = l.Base,
                    ["min"] = l.Lever != null && l.Lever.HasRange ? (object)l.Lever.Min : null,
                    ["max"] = l.Lever != null && l.Lever.HasRange ? (object)l.Lever.Max : null,
                    ["step"] = double.IsNaN(l.Step) ? null : (object)l.Step,
                    ["options"] = l.Options.Count > 0 ? l.Options.ToList() : null,
                    ["errors"] = l.Errors, ["warnings"] = l.Warnings,
                }).ToList(),
                ["scenarios"] = report.Scenarios.Select(sc => new Dictionary<string, object>
                {
                    ["name"] = sc.Scenario.Name, ["title"] = sc.Scenario.Title, ["base"] = sc.Scenario.Base,
                    ["values"] = sc.Values.Select(kv => kv.Key + "=" + kv.Value).ToList(),
                    ["errors"] = sc.Errors, ["warnings"] = sc.Warnings,
                }).ToList(),
                ["replications"] = report.Replications,
                ["problems"] = report.General,
            };
            if (report.Scenarios.Count > 0)
                try
                {
                    var study = SimuLean.Optimization.ScenarioComparison.StudyFor(config, null, report.Replications, 1);
                    answer["comparison"] = new Dictionary<string, object>
                    {
                        ["scenarios"] = study.ScenarioCount, ["runs"] = study.RunCount, ["metrics"] = study.Metrics.Select(m => m.Name).ToList(),
                    };
                }
                catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException)
                {
                    answer["comparison"] = new Dictionary<string, object> { ["problem"] = e.Message };
                }
            return answer;
        }

        private static void SetPanel(HudProfile p, string panel, bool on)
        {
            switch (panel.ToLowerInvariant())
            {
                case "topbar": p.topBar = on; break;
                case "kpistrip": case "kpis": p.kpiStrip = on; break;
                case "flow": p.flow = on; break;
                case "queues": p.queues = on; break;
                case "teams": p.teams = on; break;
                case "downtime": p.downtime = on; break;
                case "legend": p.legend = on; break;
                case "charts": p.charts = on; break;
                case "names": p.names = on; break;
                case "connections": p.connections = on; break;
                default:
                    throw new ArgumentException($"panels: '{panel}' is not a panel (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections).");
            }
        }

        /// <summary>The KPI tiles the HUD shows now (Play, after its first refresh), the strip's and its "more" menu's: name,
        /// label, value, the text drawn with its unit, target, status (Good, Warn, Bad, None), warming up (no value before the warm-up's end); null outside Play.</summary>
        internal static List<Dictionary<string, object>> LiveTiles(SimHud hud)
        {
            var summary = UnityEngine.Application.isPlaying ? hud?.Summary : null;
            if (summary == null) return null;
            return summary.Tiles.Select(t => (t, shown: true)).Concat(summary.MoreTiles.Select(t => (t, shown: false))).Select(x => new Dictionary<string, object>
            {
                ["name"] = x.t.Name, ["label"] = x.t.Label,
                ["value"] = double.IsNaN(x.t.Value) || double.IsInfinity(x.t.Value) ? null : (object)x.t.Value,
                ["text"] = (x.t.Text + (x.t.Unit.Length > 0 ? " " + x.t.Unit : "")).Trim(),
                ["target"] = double.IsNaN(x.t.Target) ? null : (object)x.t.Target,
                ["status"] = x.t.Status.ToString(),
                ["warmingUp"] = x.t.WarmingUp,
                ["inStrip"] = x.shown,
            }).ToList();
        }

        // what the HUD will show, and what it cannot resolve (checked against the scene's model, built as a run builds it)
        private static object Describe(SimHud hud, UnitySimClock clock)
        {
            var p = hud.profile;
            var problems = new List<string>();
            var kpiNames = new List<string>();
            SimuLean.Headless.HeadlessModelFactory model = null;
            SimuLean.Serialization.SimulationConfig config = null;
            try
            {
                config = SceneExtractor.Extract(null).Config;
                model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                model.BuildModel(config);
                if (model.Kpis != null) kpiNames.AddRange(model.Kpis.Names);
            }
            catch (Exception e) { problems.Add("the model does not build: " + e.Message); model = null; }
            if (model != null)
            {
                foreach (string pin in p.pinnedKpis)
                {
                    string why = KpiDisplayCheck.Problem(pin, model);
                    if (why != null) problems.Add("pin " + why);
                }
                foreach (string e in p.pinnedElements)
                    if (model.Find(e) == null) problems.Add($"pinned element '{e}': no such element.");
            }
            var panels = new Dictionary<string, bool>
            {
                ["topBar"] = p.topBar, ["kpiStrip"] = p.kpiStrip, ["flow"] = p.flow, ["queues"] = p.queues, ["teams"] = p.teams,
                ["downtime"] = p.downtime, ["legend"] = p.legend, ["charts"] = p.charts, ["names"] = p.names, ["connections"] = p.connections,
            };
            return new
            {
                preset = p.preset.ToString(), kind = p.kind.ToString(), theme = p.theme.ToString(), badges = p.badges.ToString(),
                bottleneck = p.bottleneck.ToString(), panels, rows = new { stations = p.topStations, queues = p.topQueues, tiles = p.maxTiles },
                pins = p.pinnedKpis, pinnedElements = p.pinnedElements, kpis = kpiNames.Where(k => !k.StartsWith("_", StringComparison.Ordinal)).ToList(),
                display = clock != null ? clock.KpiDisplay.ToList() : new List<string>(),
                // the experiment records as the runtime interface will read them, each with its problems
                experiment = config != null ? ExperimentAnswer(config) : null,
                // in Play: what each KPI tile shows now — its value, the text drawn, its target and its state (read-only)
                live = LiveTiles(hud),
                problems,
                note = p.kind == HudKind.Auto ? "kind Auto: the HUD reads the kind from the model when it runs (Manufacturing marks the likely bottleneck)." : null,
            };
        }
    }
}
