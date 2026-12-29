using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SimuLean.Expressions;
using SimuLean.Results;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>
    /// The one key vocabulary of the agent interface, as data built from the code — what
    /// <c>simulean_vocabulary</c> answers and the runner / the tests can read: the argument concepts of the commands, the
    /// factor / metric / result scopes, the path grammar with one example per form, the statistics per scope, the state
    /// names, the expression roots / built-ins / functions, the option enums and the catalog keys with their rule.
    /// Nothing here is a second list to keep in step: each part reads the list the code itself uses, except the argument
    /// concepts and the path grammar, which are the vocabulary's definition (an EditMode test fails when a command has an
    /// argument no concept covers).
    /// </summary>
    public static class Vocabulary
    {
        /// <summary>An argument concept: its meaning and the argument names that carry it (every command argument is in
        /// exactly one concept).</summary>
        public sealed class Concept
        {
            public string Name { get; }
            public string Meaning { get; }
            public IReadOnlyList<string> Arguments { get; }
            public Concept(string name, string meaning, params string[] arguments) { Name = name; Meaning = meaning; Arguments = arguments; }
        }

        /// <summary>The argument concepts of the agent commands. One name per concept, no aliases: <see cref="Retired"/> lists
        /// the names that were replaced.</summary>
        public static readonly IReadOnlyList<Concept> Concepts = new[]
        {
            new Concept("object", "A SimuLean object by GameObject name or hierarchy path (objects: a list 'A;B'); from / to: the two ends of a connection (material — a pipe — between two flow elements of the Continuous module, items otherwise); group: the objects a repeat copies; parent: where a new object goes; root: the model root; optimizer / experimenter / recorder: a scene component by name.",
                        "object", "objects", "from", "to", "group", "parent", "root", "optimizer", "experimenter", "recorder"),
            new Concept("naming", "name: a new object's name (or a stored result set's); newName: a rename's new name; names: a pattern for copies.",
                        "name", "newName", "names"),
            new Concept("project", "model: a project model; asset: a library 3D asset; example: an example scene (maintain=true: its maintainer opens it in place and may save it, instead of working on a copy); missing=true: the scene objects whose prefab asset no longer exists (simulean_remove); scene: a scene to record; file / path / sheet / table / column: files and tables (a run command's file: the CSV it writes every item's stay to); timeline: the CSV a run command writes every element's and resource's state intervals to; compare: a recorded history (CSV / Excel) a run command compares its runs with.",
                        "model", "asset", "example", "maintain", "missing", "scene", "file", "path", "sheet", "table", "column", "timeline", "compare"),
            new Concept("study", "factors: catalog overrides / decision variables 'path=v1|v2;…' or JSON; metrics: named metric paths; compareTo: the scenario the others are compared with (paired differences on common seeds); design: how the scenarios are picked from the factors (full, fractional[:III|IV|V], lhs:n); the run settings — horizon (run length), timeUnit (a new model's time unit: s, min, h, d or seconds per unit), until (a diagnosis' stop time; simulean_capture's end of a check over a span of the run), warmup, noProgress (stall window), replications, seed, threads; omitted or -1 = the model's (or the component's) value; in simulean_hud, scenarios are the model's named scenarios (the same JSON objects plus title, a one-line description and base: the one the others are compared with) and replications a comparison's starting replications (0 = 10); maxScenarios / maxRuns: the size a study (a search: one iteration's candidates, all its runs) may reach before it is refused, counted before anything is enumerated (0 = the project's limits, 10,000 scenarios and 100,000 runs by default; raise them on purpose).",
                        "factors", "metrics", "scenarios", "where", "derived", "confidence", "detail", "compareTo", "design", "horizon", "timeUnit", "until", "warmup", "noProgress",
                        "replications", "seed", "threads", "all", "maxScenarios", "maxRuns"),
            new Concept("optimisation", "The search: its fitness expression, the algorithm, its settings and the budget.",
                        "fitness", "algorithm", "algorithmSettings", "maxEvaluations", "maxSeconds"),
            new Concept("editing", "What is placed or changed: an element type, a field (key / value), a model card field, a bulk edit list, copies, a team; next: an element's Next Elements in a new order; parameters / section: what simulean_model answers (with or without the parameters; section model, logic — the decision sites —, layout — where each object stands and the layout's problems —, view — in Play, what the run's views show and their problems — or conveyors — the conveyors and their joints) — section is also the part of simulean_vocabulary answered (its index without); offset: the step between a repeat's copies (also the first part of a page of a large simulean_model answer, and a study answer's first scenario on a page: see results); fields: the field paths simulean_types / simulean_params list (detail: compact or full; a list item whole by its index, stations[3], or one of its fields, stations[3].vehicleSocket), or the row fields of simulean_model section=layout; pack: the Library entries simulean_types lists (a pack, a group or a module; all = every one); validateOnly: a bulk edit list checked, not applied; itemView: how a Delay placed draws its items (Conveyor; empty = its layout) — view only, results unchanged; remove: take out what is named instead of setting it — simulean_set's list items chosen by the key's last index (a number, an id or pattern, or field=pattern: edges[nodeA=In 1a.*|nodeB=In 1a.*]), a camera view, a Recorder shot.",
                        "type", "key", "value", "field", "fields", "operations", "validateOnly", "next", "count", "offset", "connectFrom", "connectTo", "members", "travel",
                        "action", "readAtRun", "open", "parameters", "section", "pack", "itemView", "remove"),
            new Concept("placement", "World position, rotation about the vertical axis and scale; box: a placeholder box's size 'L,W,H' in metres (asset=Box) and colour its colour; instead: the placed objects of a name a model takes the place of, at their position, turn and parent; hiddenParts: parts of the placed model hidden by name (as a station's hiddenParts).",
                        "x", "y", "z", "rotY", "scale", "box", "colour", "instead", "hiddenParts"),
            new Concept("results", "resultSet: a stored result set ('last', an id or a name); kind: a chart's kind (simulean_add_team: the members' kind — operator, agv, forklift… —, their 3D model and speed); a chart's axes (xAxis / yAxis), grouping; title: a chart's title or a shot's caption; export formats; a large study answer's page — top: how many scenarios, sort: the metric they are sorted by (-metric or 'metric desc' descending), offset: the first one (from 0); changedSince: whether the layouts a set ran give another model now.",
                        "resultSet", "formats", "kind", "xAxis", "yAxis", "groupBy", "title", "sort", "changedSince"),
            new Concept("data", "The project database and distribution fitting (top: how many ranked fits; also the scenarios of a study answer's page: see results); append: add instead of replacing (an import's rows to the table, a value after a model card field's text).", "sql", "import", "append", "maxRows", "values", "criterion", "top", "into", "pick"),
            new Concept("camera", "Pictures, videos and the scene camera's views: framing, camera angles, sizes (size: thumb, small or full), shots and takes; view: a camera view's name (keys 1–9), initial: the reset view (key R), apply=main: the main camera put at a view; check: the visibility check of a framing (or of the Recorder's shots) as text instead of a picture (with at=: the check of what the run's views show); at: the model time or date of a picture or a view check (simulean_capture enters Play and drives the run there), every: the model time between two samples of a check over a span (until=); shots: many Recorder shots in one call (records with the fields of one shot), replace: they become the whole list; auto=tour: shots built from the model, focus: the element it orbits; force: record a take despite the shot check's problems; fit: lengthen the shots whose glides or orbits move too fast; connections: the connection groups a picture draws; follow: what a tracking shot follows in the run (a team member's name, or item@Element).",
                        "elevation", "azimuth", "distance", "fov", "width", "height", "size", "shot", "framing", "orbit", "lookHeight", "position", "rotation",
                        "pose", "fromView", "seconds", "glide", "glideSeconds", "clockSpeed", "subtitle", "index", "startAt", "fps", "exitPlay",
                        "quality", "bitrateMbps", "connections", "view", "initial", "apply", "check", "shots", "replace", "auto", "focus", "force", "fit", "at", "every", "follow", "screen"),
            new Concept("layout", "Several layouts of one model are made with simulean_layout (each kept as edits of the scene as saved, the base); layouts: the ones a run or validation compares, 'base; U-line' or all, as the levels of the factor layout. The layout read as data (simulean_model section=layout; section=view the same for the run's views): problems = only (the summary and every problem, no rows) or none; aisle: the narrowest clear gap in metres between two elements the flow does not link that is not a problem (0 = no gap check), and the gap simulean_move action=arrange leaves between footprints. The layout by parameters: style (line, u or grid), origin ('x,z' where the line starts), keep (objects left in place), rotate (turn the elements to the flow), preview (answer the moves, change nothing); near (place beside this object), side (front, back, left, right, upstream or downstream in its own frame), gap (metres clear of it), align (center, front, back, upstream or downstream), step (metres between a row's copies; count: how many). The dressing (simulean_place_model action=dress): kits (floor, building, cranes, markings, decor, lighting), margin (metres the floor and the hall leave round the model), clear (remove what dressing made), roofBeams (false: the hall without roof beams, for views from above), hall (the hall's inside size 'X,Z' instead of fitted to the model; origin is then its south-west inside corner), doors (the hall's doors 'wall:position[:type];…' instead of one per source and exit); its height= is the hall's in metres (the camera's word).",
                        "layouts", "problems", "aisle", "style", "origin", "keep", "rotate", "preview", "near", "side", "gap", "align", "step", "along", "kits", "margin", "clear", "roofBeams", "hall", "doors"),
            new Concept("conveyor", "Conveyor lanes and the conveyor kit's pieces: route: a conveyor lane's centre line 'x,z;x,z;…' (a straight per segment, a corner piece at each 90° turn); laneWidth: its width (0.76 carton, 0.56 tote; on simulean_connect the width the lanes a piece joins are set to first); piece: what simulean_connect lays where two conveyor lanes, or a lane and a transfer's Delay (its pop-up module), meet (auto, none, curve, transfer, merge). simulean_model section=conveyors reads where they meet.",
                        "route", "piece", "laneWidth", "oneWay"),
            new Concept("roads", "Roads from a map (simulean_import_roads, simulean_download_roads) and what is drawn round them: answers = what the data mean, assume = agree with the proposals; tag = the OpenStreetMap tag of the points that are places; area, around (km), streets = what is downloaded; picture = the map drawn under them.",
                        "tag", "answers", "assume", "area", "around", "streets", "picture"),
            new Concept("jobs", "Background jobs and tests: wait (seconds, at most 55), cancel, a test name filter.", "wait", "cancel", "filter"),
            new Concept("hud", "The runtime HUD (simulean_hud): preset (Standard, Minimal, Analyst, Presentation), panels on / off ('flow=off;teams=on'), pins (KPI names or metric paths shown first; 'element:Name' pins an element), display (KPI display records: label, unit, format, target, warn, better, trend, show), theme (Dark, Light), badges (state dots: None, Stations, All), bottleneck (Auto, On, Off), levers (the parameters the runtime interface lets its user change: records 'path: label= unit= min= max= step= options= group= load=', a study factor path each; checked against the model); its kind is the model kind (Auto, Basic, Manufacturing, Logistics, Service, a word of results). A Recorder shot's HUD (simulean_record_shot): hud (a preset or none), kpis (shown first in its tiles), charts (trend charts: KPI names or metric paths), focus (the elements it is about), views (optional views switched for the shot only: 'Congestion Heat Map' shown, '-Name' hidden; put back after it).",
                        "preset", "panels", "pins", "display", "theme", "badges", "bottleneck", "levers", "hud", "kpis", "charts", "views"),
            new Concept("rules", "Choice rules (simulean_rule_*): why = the declarative form tried first (a BestScore expression, an offerSort, a request order, a reaction) and why it is not enough; a rule without it is refused. The site is the kind (routing, release, dispatch) and the class the name.",
                        "why"),
        };

        /// <summary>Names replaced by the one vocabulary → their name now: arguments, answer keys, file keys and
        /// table columns. They are not accepted.</summary>
        public static readonly IReadOnlyDictionary<string, string> Retired = new Dictionary<string, string>
        {
            ["element"] = "object", ["source"] = "object", ["targets"] = "objects", ["target"] = "object",
            ["rename.name"] = "newName", ["models.name"] = "model", ["place_model.model"] = "asset",
            ["set"] = "factors", ["optimize_start.parameters"] = "factors", ["results.set"] = "resultSet",
            ["maxTime"] = "horizon", ["runTime"] = "horizon", ["diagnose.time"] = "until",
            ["x / y (results)"] = "xAxis / yAxis", ["Owner.fileName (factor)"] = "Owner.table",
            ["element (answers)"] = "object", ["set (result-set files, runner answer)"] = "resultSet",
            ["set / set_id (data-table columns)"] = "result_set / result_set_id",
            ["metric:NAME / stat:SCOPE:OBJECTS:STATISTIC / param:PATH (chart axes)"] = "NAME / [scope:]OBJECTS.statistic / PATH (as in a study)",
        };

        /// <summary>The concept of an argument name (null = none: a new argument must be given one).</summary>
        public static Concept ConceptOf(string argument) => Concepts.FirstOrDefault(c => c.Arguments.Contains(argument));

        /// <summary>The forms of a factor / metric path, each with an example.</summary>
        public static readonly IReadOnlyList<(string form, string meaning, string example)> PathGrammar = new[]
        {
            ("[scope:]Owner.key", "A catalog key of an element (no scope), a team, a downtime, a reaction, a data table or the transport network (factors); a statistic of an element, team, list, reaction or downtime (metrics). The key is the field path simulean_set writes (it may hold dots); the owner is the longest name of the model followed by a dot.", "Buffer.capacity"),
            ("Owner.field.distributionField", "A number of a distribution: its field (a flat distribution, or a distribution spec's number).", "Srv.delayStrategy.constantValue"),
            ("model.statistic", "A statistic of the whole run.", "model.makespan"),
            ("model.kpi:NAME", "A KPI of the model (the clock's Model KPIs, name = expression).", "model.kpi:oee"),
            ("traffic.statistic", "The network's traffic, one for the model: no team in front.", "traffic.deadlocks_resolved"),
            ("Owner.tally:NAME:statistic", "A tally's statistic (the values recorded per item).", "Exit.tally:time_in_system:p90"),
            ("Owner.tally:NAME[label]:statistic", "A tally split by an item label (one value per label value).", "Exit.tally:time_in_system[priority]:mean"),
            ("…[*]…", "Expanded after the runs into one metric per label value (name[value]).", "Exit.tally:tis[*]:mean"),
            ("team:T.members[label=value]", "The number of a team's members carrying a label (extra ones copy the last of them).", "team:Welders.members[skill=weld]"),
            ("downtime:Id@Target.statistic", "A downtime with several targets: one target's statistic (the bare id: all of them together).", "downtime:machineFail@M1.repairs"),
            ("Owner.state:STATE", "The share of time in a state.", "Srv.state:BLOCKED"),
            ("Owner.Port.statistic", "A statistic of a named port of an element (a paced line's station input or call-off port, a separator's or a pick face's empties): the owner, a dot, the port's name; the same name in KPI displays and stat('Owner.Port', 'statistic').", "line.seats.input"),
            ("list:L.field:NAME:statistic", "A list field's statistic.", "list:orders.field:weight:push_avg"),
            ("list:L.orderBy / list:L.descending", "A list's default order as a factor: a field or expression (empty = push order, first in first out; pushTime with descending = last in first out) and its direction.", "list:orders.orderBy"),
            ("data:Table.file / data:Table.sql", "A data table's source per level.", "data:arrivals.file"),
            ("network:network.key / network:Node.capacity / network:From-To.key / network:Profile.key", "The transport network's own keys (segmentCapacity, nodeCapacity, trafficPatience), a node's capacity (by its id), a track's capacity, length, bidirectional, type or maxSpeed (by its ends), the maxSpeed or speedFactor of a class of tracks (by its id).", "network:network.nodeCapacity"),
            ("Owner.table", "A schedule source's arrivals file per level.", "Orders.table"),
        };

        /// <summary>The whole vocabulary as plain data (dictionaries and lists). With <paramref name="model"/>, the state
        /// names its built model registers are added (a model that does not build is reported, not thrown).</summary>
        public static Dictionary<string, object> Describe(SimulationConfig model = null)
        {
            var d = new Dictionary<string, object>
            {
                ["arguments"] = Concepts.Select(c => (object)new Dictionary<string, object>
                    { ["concept"] = c.Name, ["meaning"] = c.Meaning, ["arguments"] = c.Arguments.ToList() }).ToList(),
                ["retired"] = Retired.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                ["scopes"] = new Dictionary<string, object>
                {
                    ["factor"] = Names<ParameterScope>(),
                    ["metric"] = Names<MetricScope>(),
                    ["result"] = Names<ResultScope>(),
                },
                ["paths"] = PathGrammar.Select(p => (object)new Dictionary<string, object>
                    { ["form"] = p.form, ["meaning"] = p.meaning, ["example"] = p.example }).ToList(),
                ["statistics"] = Statistics(),
                ["states"] = States(model),
                ["expressions"] = new Dictionary<string, object>
                {
                    ["roots"] = Expression.Roots.ToList(),
                    ["item"] = EntityScope.ItemBuiltIns.ToList(),
                    ["element"] = EntityScope.ElementBuiltIns.ToList(),
                    // where an expression is written: the roots it reads there, a bare name, the function families
                    ["contexts"] = ExpressionContext.All.Select(c => (object)new Dictionary<string, object>
                    {
                        ["key"] = c.Key, ["place"] = c.Name, ["bare"] = c.Bare,
                        ["roots"] = c.Roots.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                        ["random"] = c.Random, ["model"] = c.Model, ["data"] = c.Data,
                    }).ToList(),
                    ["stat"] = SimuLean.Results.ElementMetrics.Names.Concat(new[] { "state:X", "tally:NAME:STAT" }).ToList(),
                    ["team"] = SimuLean.Results.TeamMetrics.Names.ToList(),
                    ["list"] = SimuLean.Results.ListMetrics.Names.ToList(),
                    ["missing"] = "a value not set is missing (0 / ''): has(x) tests it (any expression), x ?? v gives v instead; an " +
                                  "item label read but not set warns once at run time. Names of elements, tables, columns and element " +
                                  "properties are checked when the model is built; a name computed from a label (content(item.dest)) too " +
                                  "when every write of the label is known then, else when it is read.",
                    ["rules"] = "names are case-sensitive (functions and roots lower-case); a condition is a number or true / false, " +
                                "never a text (compare it, or has()); a value that is NaN or infinite (a division by zero, sqrt(-1)) " +
                                "stops the run, naming the time, the element, the field and the expression.",
                    ["functions"] = Expression.FunctionArities.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .Select(kv => (object)new Dictionary<string, object> { ["name"] = kv.Key, ["min"] = kv.Value.min, ["max"] = kv.Value.max }).ToList(),
                },
                ["options"] = new Dictionary<string, object>
                {
                    ["samplers"] = ParameterSchema.SamplerTypes.ToList(),
                    ["routing"] = Enum.GetNames(typeof(HeadlessOutputStrategyType)).ToList(),
                    // the destination concept of the TowardDestination routing
                    ["destination"] = "TowardDestination routing: the item label outputStrategy.destinationLabel (default " +
                                      TowardDestinationStrategy.DefaultLabel + ") names the element the item is going to (an element's " +
                                      "name, or Owner.Port); each item goes to the output on the shortest route there over the " +
                                      "connections — a conveyor lane counts its length, other elements 0 — plus loadWeight metres per " +
                                      "item on the output; ties by connection order. requireRoom: only outputs with room now, else " +
                                      "fallbackOutput (a recirculation; -1 = none); off: the item waits for the best output. No route " +
                                      "at all: fallbackOutput, else the item waits and the model is warned.",
                    ["input"] = Enum.GetNames(typeof(HeadlessInputStrategyType)).ToList(),
                    ["preemptMode"] = Enum.GetNames(typeof(SimuLean.Resources.PreemptMode)).ToList(),
                    ["processRelease"] = Enum.GetNames(typeof(SimuLean.Resources.ProcessRelease)).ToList(),
                    ["runEndReason"] = Enum.GetNames(typeof(RunEndReason)).ToList(),
                },
                ["catalog"] = new Dictionary<string, object>
                {
                    ["rule"] = "Numbers, bools and number arrays are offered by their type; a text or list key is declared — " +
                               "structural (not a parameter), choice (one of its options), sampler (a distribution spec), " +
                               "numberList / numbers, properties (the user properties), file (a file per level).",
                    ["common"] = Catalog(ParameterSchema.Common),
                    ["team"] = Catalog(ParameterSchema.Team),
                    ["downtime"] = Catalog(ParameterSchema.Downtime),
                    ["reaction"] = Catalog(ParameterSchema.Reaction),
                    ["network"] = Catalog(ParameterSchema.Network),
                    ["list"] = Catalog(ParameterSchema.List),
                },
            };
            return d;
        }

        /// <summary>The sections of <see cref="Describe"/>, in its order, with what each holds: <c>simulean_vocabulary</c>
        /// answers an index of them by default and one or several by <c>section=</c> (the whole is over the size an agent's
        /// tool reads).</summary>
        public static readonly IReadOnlyList<(string name, string holds)> Sections = new[]
        {
            ("arguments", "every command argument under its concept (with its meaning) and the commands that take it"),
            ("retired", "the names that were replaced and their name now (not accepted)"),
            ("scopes", "the factor / metric / result scopes"),
            ("paths", "the factor and metric path grammar, an example per form"),
            ("statistics", "the statistic names per scope (element, team, list, downtime, tally, state…)"),
            ("states", "the state names: declared, and the scene model's"),
            ("expressions", "the expression roots, item / element built-ins, contexts, statistics, functions and rules"),
            ("options", "the option enums: samplers, routing (and what a destination routing does), input, preemption, process release, run end reasons"),
            ("catalog", "the catalog keys a study varies (factors), with their rule"),
        };

        /// <summary>
        /// The index of a vocabulary (<paramref name="whole"/>, as <see cref="Describe"/> gives it): each section's name,
        /// what it holds and its size in characters (indented, as an agent's tool shows it); a section over
        /// <paramref name="maxChars"/> also lists its parts (<c>section=name.part</c>), and <c>ask</c> says how to read them.
        /// </summary>
        public static Dictionary<string, object> Index(Dictionary<string, object> whole, int maxChars = AnswerPages.MaxChars)
        {
            var sections = new List<object>();
            foreach (string name in whole.Keys)
            {
                var e = new Dictionary<string, object>
                {
                    ["section"] = name,
                    ["holds"] = Sections.FirstOrDefault(s => s.name == name).holds ?? "",
                    ["size"] = AnswerPages.SizeOf(new Dictionary<string, object> { [name] = whole[name] }),
                };
                if ((int)e["size"] > maxChars) e["parts"] = PartsOf(whole[name]).Select(p => (object)p.name).ToList();
                sections.Add(e);
            }
            int size = AnswerPages.SizeOf(whole);
            return new Dictionary<string, object>
            {
                ["sections"] = sections,
                ["ask"] = "simulean_vocabulary section=<name> answers a section (several: section=paths,statistics; a part of a large " +
                          "one: section=arguments.study); section=all answers the whole vocabulary " +
                          $"(~{size / 1000} KB{(size > maxChars ? $", over the ~{maxChars / 1000} KB a tool answer holds" : "")}).",
            };
        }

        /// <summary>
        /// Sections of a vocabulary (<paramref name="whole"/>): <paramref name="section"/> = a section name, several
        /// comma-separated, a part of one (<c>arguments.study</c>: a concept; <c>expressions.functions</c>: a key) or
        /// <c>all</c> (the whole). The answer keeps the vocabulary's shape (<c>{"paths": […]}</c>, a part inside its section),
        /// so the sections together are the whole. An unknown name fails, naming the sections.
        /// </summary>
        public static Dictionary<string, object> Section(Dictionary<string, object> whole, string section)
        {
            var asked = (section ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (asked.Count == 0 || asked.Any(a => string.Equals(a, "all", StringComparison.OrdinalIgnoreCase))) return whole;
            var answer = new Dictionary<string, object>();
            foreach (string a in asked)
            {
                int dot = a.IndexOf('.');
                string name = dot < 0 ? a : a.Substring(0, dot), part = dot < 0 ? null : a.Substring(dot + 1).Trim();
                string key = whole.Keys.FirstOrDefault(k => k == name) ?? whole.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
                if (key == null)
                    throw new ArgumentException($"section: no section '{name}' — one of {string.Join(", ", whole.Keys)}, or all." +
                                                NameSuggestions.DidYouMean(name, whole.Keys.ToList()));
                if (part == null) { answer[key] = whole[key]; continue; }
                var parts = PartsOf(whole[key]);
                var hit = parts.FirstOrDefault(p => p.name == part);
                if (hit.name == null) hit = parts.FirstOrDefault(p => string.Equals(p.name, part, StringComparison.OrdinalIgnoreCase));
                if (hit.name == null)
                    throw new ArgumentException($"section: '{key}' has no part '{part}' — " +
                                                (parts.Count == 0 ? "it has no parts: ask it whole." : $"one of {string.Join(", ", parts.Select(p => p.name))}.") +
                                                NameSuggestions.DidYouMean(part, parts.Select(p => p.name).ToList()));
                if (whole[key] is Dictionary<string, object>)
                {
                    var into = answer.TryGetValue(key, out object had) && had is Dictionary<string, object> h ? h : new Dictionary<string, object>();
                    into[hit.name] = hit.value;
                    answer[key] = into;
                }
                else
                {
                    var into = answer.TryGetValue(key, out object had) && had is List<object> l ? l : new List<object>();
                    into.Add(hit.value);
                    answer[key] = into;
                }
            }
            return answer;
        }

        // the parts of a section: a dictionary's keys, or a list's records by their first text (a concept, a form)
        private static List<(string name, object value)> PartsOf(object section)
        {
            var parts = new List<(string, object)>();
            if (section is Dictionary<string, object> d)
                foreach (var kv in d) parts.Add((kv.Key, kv.Value));
            else if (section is IEnumerable<object> list)
                foreach (var item in list)
                    if (item is Dictionary<string, object> r && r.Values.OfType<string>().FirstOrDefault() is string n)
                        parts.Add((n, item));
            return parts;
        }

        private static List<object> Names<T>() where T : struct, Enum
            => Enum.GetNames(typeof(T)).Select(n => (object)n.ToLowerInvariant()).ToList();

        /// <summary>The picking station's own statistics (from source containers).</summary>
        public static readonly IReadOnlyList<string> Picking =
            new[] { ResultMetrics.Picks, ResultMetrics.PickLines, ResultMetrics.SourceContainers, ResultMetrics.FaceTurns };
        /// <summary>A storage system's own statistics.</summary>
        public static readonly IReadOnlyList<string> Storage = new[] { ResultMetrics.Relocations }.Concat(ResultMetrics.StorageCounters).ToList();
        /// <summary>The traffic's statistics (the model's one traffic object): what a metric reads (<see cref="MetricCatalog.TrafficStatistics"/>).</summary>
        public static IReadOnlyList<string> TrafficStatistics => MetricCatalog.TrafficStatistics;
        /// <summary>A team's statistics: what a team metric reads (<see cref="MetricCatalog.TeamMetricStatistics"/>: its own,
        /// preemption, its members' fleet distances summed and its energy).</summary>
        public static IReadOnlyList<string> TeamStatistics => MetricCatalog.TeamMetricStatistics;
        /// <summary>A member's (resource's) statistics: its own, its fleet distances and its energy.</summary>
        public static readonly IReadOnlyList<string> MemberStatistics = ResultMetrics.Resource.Concat(ResultMetrics.Fleet).Concat(ResultMetrics.Energy)
            .Concat(ResultMetrics.Rerouting).Concat(ResultMetrics.Following).Distinct().ToList();

        /// <summary>
        /// The statistic names per scope and per kind of element, from <see cref="ResultMetrics"/>: the fixed ones of each
        /// result scope, the groups of the elements and teams that report more, and under <c>more</c> every other statistic
        /// name <see cref="ResultMetrics"/> declares (by reflection), so a statistic added there is never missing here.
        /// </summary>
        public static Dictionary<string, object> Statistics()
        {
            var s = new Dictionary<string, object>();
            foreach (ResultScope scope in Enum.GetValues(typeof(ResultScope)))
            {
                var names = scope == ResultScope.Traffic ? TrafficStatistics : scope == ResultScope.Team ? TeamStatistics
                          : scope == ResultScope.Resource ? MemberStatistics : ResultMetrics.Of(scope);
                if (names.Count > 0) s[scope.ToString().ToLowerInvariant()] = names.ToList();
            }
            s["segment"] = new List<string> { ResultMetrics.Traversals, ResultMetrics.OccupancyAvg, ResultMetrics.Waits, ResultMetrics.WaitTotal };
            s["footfall"] = new List<string> { ResultMetrics.Passes, ResultMetrics.OccupancyAvg };   // a walk grid's footfall cell, per walker
            s["repair"] = ResultMetrics.Repair.ToList();
            s["preemption"] = ResultMetrics.Preemption.ToList();
            s["setup"] = ResultMetrics.Setup.ToList();
            s["timeout"] = ResultMetrics.Timeout.ToList();   // an element with a max wait
            s["source"] = new List<string> { ResultMetrics.LostArrivals };   // a source that loses its arrivals while stopped
            s["queue"] = ResultMetrics.QueueStay.ToList();       // a Queue's stay percentile
            s["sink"] = ResultMetrics.TimeInSystem.ToList();     // a Sink's time in system
            s["storage"] = Storage.ToList();
            s["picking"] = Picking.ToList();
            s["tally"] = new Dictionary<string, object> { ["prefix"] = ResultMetrics.TallyPrefix, ["statistics"] = ResultMetrics.TallyStatistics.ToList() };
            s["state"] = new Dictionary<string, object> { ["prefix"] = ResultMetrics.StatePrefix };
            s["field"] = new Dictionary<string, object> { ["prefix"] = ResultMetrics.FieldPrefix };
            foreach (var module in EngineModules.All)   // an engine module's own, under its name
            {
                var own = module.Statistics().Distinct().ToList();
                if (own.Count > 0) s["module:" + module.Name] = own;
            }
            var listed = new HashSet<string>(Flatten(s), StringComparer.Ordinal);
            var more = DeclaredStatistics().Where(n => !listed.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (more.Count > 0) s["more"] = more;   // the element types' own (agenda, milk run, paced line, separator…)
            return s;
        }

        /// <summary>Every statistic name <see cref="ResultMetrics"/> declares (its public string constants but the prefixes,
        /// and the names of its public lists), then the engine modules' (<see cref="EngineModule.Statistics"/>).</summary>
        public static List<string> DeclaredStatistics()
        {
            var names = new List<string>();
            foreach (var f in typeof(ResultMetrics).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.IsLiteral && f.FieldType == typeof(string) && !f.Name.EndsWith("Prefix", StringComparison.Ordinal)) names.Add((string)f.GetValue(null));
                else if (f.GetValue(null) is IEnumerable<string> list) names.AddRange(list);
            }
            foreach (var module in EngineModules.All) names.AddRange(module.Statistics());
            return names.Distinct().ToList();
        }

        // every text in a section of nested dictionaries and lists
        private static IEnumerable<string> Flatten(object o)
        {
            if (o is string text) { yield return text; yield break; }
            if (o is Dictionary<string, object> d) { foreach (var v in d.Values) foreach (string x in Flatten(v)) yield return x; yield break; }
            if (o is System.Collections.IEnumerable list) foreach (var v in list) foreach (string x in Flatten(v)) yield return x;
        }

        /// <summary>The state names declared in the engine and its modules (every public static <see cref="ElementState"/>
        /// field).</summary>
        public static List<string> DeclaredStates()
            => new[] { typeof(ElementState).Assembly }.Concat(EngineModules.All.Select(m => m.GetType().Assembly)).Distinct()
                .SelectMany(AssemblyScan.TypesOf)
                .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(ElementState)))
                .Select(f => ((ElementState)f.GetValue(null)).Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();

        private static Dictionary<string, object> States(SimulationConfig model)
        {
            var declared = DeclaredStates();
            var d = new Dictionary<string, object> { ["declared"] = declared };
            if (model == null) return d;
            try
            {
                new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(model);
                d["model"] = ElementState.KnownNames.Except(declared).OrderBy(n => n, StringComparer.Ordinal).ToList();
            }
            catch (Exception e) { d["modelError"] = e.Message; }
            return d;
        }

        private static List<object> Catalog(ParameterSchema schema)
        {
            var list = new List<object>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, rule, options, label) in schema.Declarations)
            {
                string k = key;   // a list's records once: actions[].kind
                if (!seen.Add(k)) continue;
                var e = new Dictionary<string, object> { ["key"] = k, ["rule"] = rule };
                if (options != null) e["options"] = options.ToList();
                if (label != null) e["label"] = label;
                list.Add(e);
            }
            return list;
        }

    }
}
